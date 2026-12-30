using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Capture;

public sealed class WebDomSummary
{
    public string? Heading { get; set; }
    public List<string> OpenDialogs { get; set; } = new();
    public List<string> VisiblePanels { get; set; } = new();
    public string? TextExcerpt { get; set; }
}

public sealed class WebBridgeCapturePayload
{
    public string? PageTitle { get; set; }
    public string? Url { get; set; }
    public EdgeViewportHint? Viewport { get; set; }
    public JsonElement? State { get; set; }
    public WebDomSummary? DomSummary { get; set; }
}

public sealed record WebBridgeCaptureResult(
    bool Ok,
    int Sequence,
    string FileName,
    string Title,
    string? Error = null);

/// <summary>
/// Loopback-only HTTP bridge (<c>http://127.0.0.1:&lt;port&gt;/</c>) enabling 1-click Microsoft Edge
/// bookmarklet captures. Responds with CORS + Chromium Private Network Access headers
/// (<c>Access-Control-Allow-Private-Network: true</c>) so both <c>https://</c> production/staging
/// tabs and local dev tabs can push live Svelte <c>GameApp</c> state (<c>window.__tacsimShotSnapshot</c>)
/// straight to Studio, which immediately captures native-DPI Edge viewport pixels and embeds all
/// 5 RFC 2083 PNG <c>iTXt</c> metadata chunks.
/// </summary>
public sealed partial class WebBridgeServer : IDisposable
{
    private const int MaxPayloadBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan BodyReadTimeout = TimeSpan.FromSeconds(5);

    private readonly Func<string> _getSessionName;
    private readonly Func<WebBridgeCapturePayload, CancellationToken, Task<WebBridgeCaptureResult>> _onCapture;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _requestGate = new(2, 2);
    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private Task? _acceptLoop;
    private volatile string _authToken;
    private bool _disposed;

    public int Port { get; }
    public bool IsListening { get; }
    public string? StartupError { get; }
    public string AuthToken => _authToken;
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    public string BookmarkletPageUrl => $"{BaseUrl}/bookmarklet";

    public static string GenerateToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public string RotateToken()
    {
        string fresh = GenerateToken();
        _authToken = fresh;
        return fresh;
    }

    public WebBridgeServer(
        int preferredPort,
        Func<string> getSessionName,
        Func<WebBridgeCapturePayload, CancellationToken, Task<WebBridgeCaptureResult>> onCapture,
        string? authToken = null)
    {
        _getSessionName = getSessionName;
        _onCapture = onCapture;
        _authToken = string.IsNullOrWhiteSpace(authToken) ? GenerateToken() : authToken.Trim();

        int basePort = Math.Clamp(preferredPort, 1024, 65500);
        string? lastErr = null;
        for (int candidate = basePort; candidate <= Math.Min(65535, basePort + 10); candidate++)
        {
            var probe = new HttpListener();
            try
            {
                probe.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                probe.Start();
                probe.Stop();
                probe.Close();

                _listener.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                _listener.Start();
                Port = candidate;
                IsListening = true;
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
                return;
            }
            catch (Exception ex)
            {
                lastErr = ex.Message;
                try { probe.Close(); } catch { }
                try { _listener.Prefixes.Clear(); } catch { }
            }
        }

        Port = basePort;
        IsListening = false;
        StartupError = lastErr ?? "Could not bind loopback Web Bridge listener.";
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        var req = ctx.Request;
        var resp = ctx.Response;
        bool closed = false;
        bool enteredGate = false;

        async Task SendJsonAsync(int statusCode, object payload)
        {
            await WriteJsonAsync(resp, statusCode, payload, ct).ConfigureAwait(false);
            closed = true;
        }

        try
        {
            resp.Headers["Cache-Control"] = "no-store";
            if (!await _requestGate.WaitAsync(0, ct).ConfigureAwait(false))
            {
                await SendJsonAsync(429, new { ok = false, error = "Bridge is busy; try again shortly." }).ConfigureAwait(false);
                return;
            }
            enteredGate = true;

            string method = req.HttpMethod.ToUpperInvariant();
            string path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (path.Length == 0) path = "/";

            // Install page is local-only: NEVER emit CORS or PNA headers on / or /bookmarklet
            // so untrusted web origins cannot read the embedded token.
            if (method == "GET" && (path == "/bookmarklet" || path == "/"))
            {
                string? pageOrigin = req.Headers["Origin"];
                if (!string.IsNullOrWhiteSpace(pageOrigin) && !IsLoopbackOrigin(pageOrigin))
                {
                    await SendJsonAsync(403, new { ok = false, error = "Cross-origin access to /bookmarklet is forbidden." }).ConfigureAwait(false);
                    return;
                }

                string html = BuildBookmarkletInstallHtml(Port, _getSessionName(), _authToken);
                byte[] bytes = Encoding.UTF8.GetBytes(html);
                resp.StatusCode = 200;
                resp.ContentType = "text/html; charset=utf-8";
                resp.ContentLength64 = bytes.Length;
                await resp.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                resp.Close();
                closed = true;
                return;
            }

            string? origin = req.Headers["Origin"];
            bool originAllowed = IsAllowedApiOrigin(origin);
            if (originAllowed)
                AddCorsAndPnaHeaders(origin, resp);

            if (method == "OPTIONS")
            {
                resp.StatusCode = originAllowed ? 204 : 403;
                resp.Close();
                closed = true;
                return;
            }

            if (!originAllowed)
            {
                await SendJsonAsync(403, new { ok = false, error = "Origin is not allowed to access the local TacSim Shot bridge." }).ConfigureAwait(false);
                return;
            }

            if (!HasValidToken(req.Headers["X-TacSim-Token"]))
            {
                await SendJsonAsync(401, new { ok = false, error = "Missing or invalid X-TacSim-Token. Re-copy the bookmarklet from Studio." }).ConfigureAwait(false);
                return;
            }

            if (method == "GET" && path == "/api/status")
            {
                await SendJsonAsync(200, new
                {
                    ok = true,
                    port = Port,
                    session = _getSessionName(),
                    bridge = "tacsim-shot"
                }).ConfigureAwait(false);
                return;
            }

            if (method == "POST" && path == "/api/web-capture")
            {
                if (req.ContentLength64 > MaxPayloadBytes)
                {
                    await SendJsonAsync(413, new { ok = false, error = "Capture payload exceeds 8 MB limit." }).ConfigureAwait(false);
                    return;
                }

                if (!await _captureGate.WaitAsync(0, ct).ConfigureAwait(false))
                {
                    await SendJsonAsync(429, new { ok = false, error = "A web capture is already in progress." }).ConfigureAwait(false);
                    return;
                }

                try
                {
                    WebBridgeCapturePayload payload;
                    using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    readCts.CancelAfter(BodyReadTimeout);

                    using (var ms = new MemoryStream())
                    {
                        byte[] buf = new byte[16384];
                        int read;
                        int total = 0;
                        try
                        {
                            while ((read = await req.InputStream.ReadAsync(buf, readCts.Token).ConfigureAwait(false)) > 0)
                            {
                                total += read;
                                if (total > MaxPayloadBytes)
                                {
                                    await SendJsonAsync(413, new { ok = false, error = "Capture payload exceeds 8 MB limit." }).ConfigureAwait(false);
                                    return;
                                }
                                ms.Write(buf, 0, read);
                            }
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            await SendJsonAsync(408, new { ok = false, error = "Timed out reading capture payload." }).ConfigureAwait(false);
                            return;
                        }

                        if (total == 0)
                        {
                            payload = new WebBridgeCapturePayload();
                        }
                        else
                        {
                            ms.Position = 0;
                            try
                            {
                                payload = await JsonSerializer.DeserializeAsync<WebBridgeCapturePayload>(ms, TacSimJsonOptions.Pretty, readCts.Token).ConfigureAwait(false)
                                          ?? new WebBridgeCapturePayload();
                            }
                            catch (Exception ex)
                            {
                                await SendJsonAsync(400, new { ok = false, error = $"Invalid JSON payload: {ex.Message}" }).ConfigureAwait(false);
                                return;
                            }
                        }
                    }

                    var result = await _onCapture(payload, ct).ConfigureAwait(false);
                    await SendJsonAsync(result.Ok ? 200 : 500, new
                    {
                        ok = result.Ok,
                        sequence = result.Sequence,
                        fileName = result.FileName,
                        title = result.Title,
                        error = result.Error
                    }).ConfigureAwait(false);
                    return;
                }
                finally
                {
                    _captureGate.Release();
                }
            }

            await SendJsonAsync(404, new { ok = false, error = $"Unknown route: {method} {path}" }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (!closed)
            {
                try { await SendJsonAsync(500, new { ok = false, error = ex.Message }).ConfigureAwait(false); }
                catch { }
            }
        }
        finally
        {
            if (!closed)
            {
                try { resp.Abort(); } catch { }
            }
            if (enteredGate)
            {
                try { _requestGate.Release(); } catch { }
            }
        }
    }

    private bool HasValidToken(string? presented)
    {
        if (string.IsNullOrWhiteSpace(presented)) return false;
        byte[] a = Encoding.UTF8.GetBytes(presented.Trim());
        byte[] b = Encoding.UTF8.GetBytes(_authToken);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    internal static bool IsLoopbackOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        return (uri.Scheme is "http" or "https") && uri.IsLoopback;
    }

    internal static bool IsAllowedApiOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https")) return false;
        if (uri.IsLoopback) return true;
        string host = uri.Host;
        return uri.Scheme == "https" &&
               (host.Equals("conclav.io", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".conclav.io", StringComparison.OrdinalIgnoreCase));
    }

    private static void AddCorsAndPnaHeaders(string? origin, HttpListenerResponse resp)
    {
        if (!string.IsNullOrWhiteSpace(origin))
        {
            resp.Headers["Access-Control-Allow-Origin"] = origin;
            resp.Headers["Vary"] = "Origin";
            resp.Headers["Access-Control-Allow-Private-Network"] = "true";
        }
        resp.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
        resp.Headers["Access-Control-Allow-Headers"] = "Content-Type, X-TacSim-Token";
        resp.Headers["Cache-Control"] = "no-store";
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, object payload, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, TacSimJsonOptions.Compact));
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
        resp.Close();
    }

    /// <summary>
    /// Generates a self-contained <c>javascript:</c> bookmarklet URI for Microsoft Edge.
    /// Deliberately avoids literal <c>#</c> characters so dragging the link onto the Edge
    /// Favorites Bar never truncates the bookmarklet at a URL fragment delimiter.
    /// </summary>
    public static string BuildBookmarkletUri(int port, string? authToken = null)
    {
        string safeToken = (authToken ?? string.Empty).Replace("\\", string.Empty).Replace("'", string.Empty).Replace("#", string.Empty);
        string tokenHeader = string.IsNullOrEmpty(safeToken)
            ? string.Empty
            : $",'X-TacSim-Token':'{safeToken}'";

        string js =
            "(()=>{" +
            "const t=(m,err)=>{let e=document.getElementById('tacsim-shot-toast');" +
            "if(e)e.remove();e=document.createElement('div');e.id='tacsim-shot-toast';" +
            "e.textContent=m;Object.assign(e.style,{position:'fixed',top:'14px',right:'14px'," +
            "zIndex:'2147483647',padding:'10px 14px',borderRadius:'6px',font:'600 13px Segoe UI,sans-serif'," +
            "background:err?'rgb(127,29,29)':'rgb(15,23,42)',color:'rgb(241,245,249)'," +
            "border:err?'1px solid rgb(248,113,113)':'1px solid rgb(56,189,248)'," +
            "boxShadow:'0 8px 24px rgba(0,0,0,0.45)',pointerEvents:'none'});" +
            "document.body.appendChild(e);setTimeout(()=>e.remove(),3200);};" +
            "const st=(typeof window.__tacsimShotSnapshot==='function')?window.__tacsimShotSnapshot():null;" +
            "const q=s=>Array.from(document.querySelectorAll(s)).map(n=>(n.getAttribute('aria-label')||n.textContent||'').trim()).filter(Boolean).slice(0,12);" +
            "const p={pageTitle:document.title,url:location.href," +
            "viewport:{screenX:window.screenX,screenY:window.screenY,innerWidth:window.innerWidth," +
            "innerHeight:window.innerHeight,outerWidth:window.outerWidth,outerHeight:window.outerHeight," +
            "devicePixelRatio:window.devicePixelRatio||1}," +
            "state:st," +
            "domSummary:{heading:(document.querySelector('h1,h2,[data-room-name]')?.textContent||'').trim().slice(0,120)," +
            "openDialogs:q('[role=dialog],dialog[open]')," +
            "visiblePanels:q('[data-panel],[data-feed]')," +
            "textExcerpt:(document.body?.innerText||'').trim().slice(0,1200)}};" +
            $"fetch('http://127.0.0.1:{port}/api/web-capture',{{method:'POST',headers:{{'Content-Type':'application/json'{tokenHeader}}},body:JSON.stringify(p)}})" +
            ".then(r=>r.json()).then(d=>{if(d&&d.ok){t('TacSim Shot saved '+d.fileName,false);}else{t('TacSim Shot error: '+(d&&d.error||'unknown'),true);}})" +
            ".catch(e=>t('TacSim Shot Studio not reachable on 127.0.0.1:" + port + " ('+e.message+')',true));" +
            "})();";

        return "javascript:" + js;
    }

    public static string BuildBookmarkletInstallHtml(int port, string sessionName, string? authToken = null)
    {
        string bookmarkletHref = WebUtility.HtmlEncode(BuildBookmarkletUri(port, authToken));
        string safeSession = WebUtility.HtmlEncode(sessionName);
        string safeJsToken = JsonSerializer.Serialize(authToken ?? string.Empty);

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>TacSim Shot — Microsoft Edge Bookmarklet</title>
<style>
  body { background: #0d131f; color: #e2e8f0; font: 15px/1.55 "Segoe UI", system-ui, sans-serif; margin: 0; padding: 36px 24px; }
  .card { max-width: 720px; margin: 0 auto; background: #131c2e; border: 1px solid #26354d; border-radius: 10px; padding: 28px 32px; box-shadow: 0 12px 36px rgba(0,0,0,0.4); }
  h1 { margin: 0 0 8px; font-size: 22px; color: #f8fafc; }
  .sub { color: #94a3b8; margin: 0 0 22px; }
  .status { display: inline-block; padding: 4px 10px; border-radius: 99px; background: #0f291e; color: #4ade80; border: 1px solid #166534; font-size: 13px; font-weight: 600; margin-bottom: 20px; }
  .drag-zone { background: #0b111c; border: 1px dashed #38bdf8; border-radius: 8px; padding: 24px; text-align: center; margin: 18px 0 22px; }
  a.bm { display: inline-block; background: #0284c7; color: #fff; text-decoration: none; font-weight: 700; font-size: 16px; padding: 12px 22px; border-radius: 8px; cursor: grab; box-shadow: 0 4px 16px rgba(2,132,199,0.45); }
  a.bm:hover { background: #0369a1; }
  .hint { color: #94a3b8; font-size: 13px; margin-top: 10px; }
  ol { padding-left: 20px; color: #cbd5e1; }
  li { margin: 8px 0; }
  code { background: #0b111c; padding: 2px 6px; border-radius: 4px; color: #7dd3fc; font-family: Consolas, monospace; font-size: 13px; }
  button { background: #1e293b; color: #e2e8f0; border: 1px solid #334155; padding: 8px 14px; border-radius: 6px; cursor: pointer; font-weight: 600; margin-right: 8px; }
  button:hover { background: #334155; }
  #pingOut { color: #7dd3fc; font-size: 13px; margin-left: 8px; }
</style>
</head>
<body>
  <div class="card">
    <h1>TacSim Shot — Microsoft Edge Web Bridge</h1>
    <p class="sub">Capture native-DPI Edge web client screenshots plus live Svelte HUD &amp; panel state straight into Studio.</p>
    <div class="status">● Studio Bridge Listening on 127.0.0.1:{{port}} · Session: {{safeSession}}</div>

    <div class="drag-zone">
      <a class="bm" href="{{bookmarkletHref}}">📸 TacSim Shot</a>
      <div class="hint">Drag the button above directly onto your Microsoft Edge Favorites Bar (press <code>Ctrl+Shift+B</code> to show it).</div>
    </div>

    <ol>
      <li>Open any RustMUSH web client tab in Microsoft Edge (<code>https://conclav.io</code>, <code>https://dev1.conclav.io</code>, or local Vite dev).</li>
      <li>Click the <strong>📸 TacSim Shot</strong> favorite in your bar.</li>
      <li>The bookmarklet reads live Svelte HUD &amp; panel state via <code>window.__tacsimShotSnapshot()</code> (never tokens or passwords), posts it to <code>127.0.0.1:{{port}}</code>, and Studio captures the Edge viewport with all 5 embedded PNG <code>iTXt</code> chunks!</li>
    </ol>

    <div style="margin-top:20px;">
      <button onclick="copyBm()">Copy Bookmarklet URL</button>
      <button onclick="testBridge()">Ping Studio Bridge</button>
      <span id="pingOut"></span>
    </div>
  </div>
  <script>
    function copyBm() {
      const href = document.querySelector('a.bm').getAttribute('href');
      navigator.clipboard.writeText(href).then(() => {
        document.getElementById('pingOut').textContent = 'Copied bookmarklet URL to clipboard!';
      });
    }
    async function testBridge() {
      try {
        const r = await fetch('http://127.0.0.1:{{port}}/api/status', {
          headers: { 'X-TacSim-Token': {{safeJsToken}} }
        });
        const d = await r.json();
        document.getElementById('pingOut').textContent = d.ok
          ? ('Connected: session "' + d.session + '" on port ' + d.port)
          : ('Failed: ' + (d.error || r.status));
      } catch (e) {
        document.getElementById('pingOut').textContent = 'Failed: ' + e.message;
      }
    }
  </script>
</body>
</html>
""";
    }

    /// <summary>
    /// Captures the active Microsoft Edge window (stripping browser chrome when viewport metrics
    /// were sent by the bookmarklet), parses optional live Svelte <c>GameApp</c> state or DOM
    /// summary, runs WinRT OCR + CV, embeds all 5 RFC 2083 PNG <c>iTXt</c> chunks, and saves to
    /// the Studio session.
    /// </summary>
    public static async Task<CompletedShot> CaptureEdgeToStoreAsync(
        SessionStore store,
        WebBridgeCapturePayload? payload,
        CaptureRegion? region,
        bool enableOcr)
    {
        var totalSw = Stopwatch.StartNew();

        var edgeWin = WindowCapture.FindEdgeWindow(payload?.PageTitle)
            ?? throw new InvalidOperationException("No visible Microsoft Edge window found. Open the web client in Edge and try again.");

        using var cap = WindowCapture.CaptureEdgeWindow(edgeWin, region, payload?.Viewport);

        byte[] rawPng;
        using (var ms = new MemoryStream())
        {
            cap.Bitmap.Save(ms, ImageFormat.Png);
            rawPng = ms.ToArray();
        }

        var vis = await ScreenVisionAnalyzer.AnalyzeAsync(cap.Bitmap, enableOcr);

        HudChunk? hud = null;
        PanelsChunk? panels = null;
        bool hasSvelteState = false;
        var warnings = new List<string>();

        if (payload?.State is { ValueKind: JsonValueKind.Object } stateEl)
        {
            try
            {
                if (stateEl.TryGetProperty("hud", out var hudEl) && hudEl.ValueKind == JsonValueKind.Object)
                    hud = JsonSerializer.Deserialize<HudChunk>(hudEl.GetRawText(), TacSimJsonOptions.Pretty);
                if (stateEl.TryGetProperty("panels", out var panEl) && panEl.ValueKind == JsonValueKind.Object)
                    panels = JsonSerializer.Deserialize<PanelsChunk>(panEl.GetRawText(), TacSimJsonOptions.Pretty);
                hasSvelteState = hud != null || panels != null;
            }
            catch (Exception ex)
            {
                warnings.Add($"Could not parse Svelte state payload: {ex.Message}");
            }
        }

        string pageTitle = !string.IsNullOrWhiteSpace(payload?.PageTitle)
            ? payload!.PageTitle!.Trim()
            : (!string.IsNullOrWhiteSpace(edgeWin.WindowTitle) ? edgeWin.WindowTitle.Trim() : "Edge Web Tab");
        string? url = payload?.Url;

        hud ??= new HudChunk
        {
            LocationText = !string.IsNullOrWhiteSpace(payload?.DomSummary?.Heading)
                ? payload!.DomSummary!.Heading
                : pageTitle,
            StageLabel = "Web Client (Microsoft Edge)",
            NetBadgeText = TryExtractHost(url)
        };
        hud.Modals ??= new();
        hud.RecentChatLog ??= new();

        if (panels == null)
        {
            var webPageObj = new JsonObject
            {
                ["pageTitle"] = pageTitle,
                ["url"] = url,
                ["heading"] = payload?.DomSummary?.Heading,
                ["openDialogs"] = new JsonArray((payload?.DomSummary?.OpenDialogs ?? []).Select(s => JsonValue.Create(s)).ToArray()),
                ["visiblePanels"] = new JsonArray((payload?.DomSummary?.VisiblePanels ?? []).Select(s => JsonValue.Create(s)).ToArray()),
                ["textExcerpt"] = payload?.DomSummary?.TextExcerpt
            };

            panels = new PanelsChunk
            {
                Connection = new ConnectionSnapshot
                {
                    ConnectedServer = TryExtractHost(url),
                    State = "Web",
                    PanelFeedCount = 1
                },
                PanelFeeds = new Dictionary<string, JsonNode?>
                {
                    ["web.page"] = webPageObj
                }
            };
        }
        else
        {
            panels.AdvertisedPanels ??= new();
            panels.PanelFeeds ??= new();
            panels.PortFeeds ??= new();
            panels.PortFeedAnswers ??= new();
            if (!string.IsNullOrWhiteSpace(url))
            {
                panels.PanelFeeds["web.page"] = new JsonObject
                {
                    ["pageTitle"] = pageTitle,
                    ["url"] = url
                };
            }
        }

        var openModals = new List<string>();
        var activeTabs = new Dictionary<string, string>();
        foreach (var modal in hud.Modals.Where(m => m != null && m.IsOpen))
        {
            if (string.IsNullOrWhiteSpace(modal.Id)) continue;
            openModals.Add(modal.Id);
            if (!string.IsNullOrWhiteSpace(modal.ActiveTab))
                activeTabs[modal.Id] = modal.ActiveTab!;
        }
        if (openModals.Count == 0 && payload?.DomSummary?.OpenDialogs is { Count: > 0 } domDialogs)
            openModals.AddRange(domDialogs.Where(s => !string.IsNullOrWhiteSpace(s)).Take(4));

        string location = !string.IsNullOrWhiteSpace(hud.LocationText) ? hud.LocationText! : pageTitle;
        string slugBase = Slugify(openModals.Count > 0 ? $"{location}_{openModals[0]}" : location);
        if (cap.AppliedRegion != null) slugBase += "_region";

        int seq = store.ReserveNextSequence();
        string fileName = $"{seq:D3}_web_{slugBase}.png";
        string humanTitle = $"Web — {location}"
            + (openModals.Count > 0 ? $" [{string.Join(", ", openModals)}]" : string.Empty)
            + (cap.AppliedRegion != null ? $" ({cap.AppliedRegion.FormatBadge()})" : string.Empty);

        var tags = new List<string> { "web", "edge" };
        if (hasSvelteState) tags.Add("svelte-state");
        if (payload != null) tags.Add("bookmarklet");
        if (cap.AppliedRegion != null) tags.Add("region");
        foreach (string m in openModals) tags.Add(Slugify(m));
        tags = tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var chunkNames = new List<string>
        {
            PngChunkKeywords.Schema,
            PngChunkKeywords.Meta,
            PngChunkKeywords.Hud,
            PngChunkKeywords.Panels,
            PngChunkKeywords.Vision
        };

        string capturedAtUtc = DateTime.UtcNow.ToString("O");
        var meta = new MetaChunk
        {
            Sequence = seq,
            FileName = fileName,
            CapturedAtUtc = capturedAtUtc,
            InferredTitle = humanTitle,
            InferredSlug = $"web_{slugBase}",
            Location = location,
            RoomId = hud.RoomId,
            Stage = hud.StageLabel,
            ActiveScreen = openModals.FirstOrDefault() ?? "web-view",
            OpenModals = openModals,
            ActiveTabs = activeTabs,
            Tags = tags,
            NamingSource = hasSvelteState ? "edge-bookmarklet-svelte" : (payload != null ? "edge-bookmarklet-dom" : "edge-manual"),
            MediaKind = "image",
            CaptureRegion = cap.AppliedRegion,
            Window = cap.Info,
            PanelFeedKeys = panels.FeedKeys(),
            AdvertisedPanelCount = panels.AdvertisedPanels.Count,
            Diagnostics = new CaptureDiagnostics
            {
                MemoryAttached = hasSvelteState,
                MemoryStatus = hasSvelteState
                    ? $"Edge bookmarklet Svelte snapshot ({panels.FeedKeys().Count} panel feeds)"
                    : (payload != null ? "Edge bookmarklet DOM summary (no __tacsimShotSnapshot hook on page)" : "Manual Edge window capture (no bookmarklet state)"),
                MemoryReadMs = 0,
                CaptureMs = cap.ElapsedMs,
                VisionMs = vis.ElapsedMs,
                OcrLineCount = vis.Vision.OcrLines.Count,
                UiCoverageRatio = vis.Vision.UiCoverageRatio,
                Warnings = warnings
            }
        };

        var schema = new SchemaChunk
        {
            Version = 1,
            Generator = "tacsim-shot",
            Chunks = chunkNames,
            Description = "Microsoft Edge web client capture with embedded Svelte HUD/panel snapshot and CV/OCR layout telemetry."
        };

        var chunks = new List<PngTextChunk>
        {
            new(PngChunkKeywords.Schema, JsonSerializer.Serialize(schema, TacSimJsonOptions.Pretty), Compressed: false),
            new(PngChunkKeywords.Meta, JsonSerializer.Serialize(meta, TacSimJsonOptions.Pretty), Compressed: false),
            new(PngChunkKeywords.Hud, JsonSerializer.Serialize(hud, TacSimJsonOptions.Compact), Compressed: true),
            new(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), Compressed: true),
            new(PngChunkKeywords.Vision, JsonSerializer.Serialize(vis.Vision, TacSimJsonOptions.Compact), Compressed: true)
        };

        byte[] annotatedPng = PngMetadataCodec.InjectItxtChunks(rawPng, chunks);
        var entry = new SessionShotEntry
        {
            Sequence = seq,
            FileName = fileName,
            MediaKind = "image",
            CapturedAtUtc = capturedAtUtc,
            InferredTitle = humanTitle,
            Location = location,
            RoomId = meta.RoomId,
            Stage = meta.Stage,
            ActiveScreen = meta.ActiveScreen,
            OpenModals = openModals,
            ActiveTabs = activeTabs,
            Tags = tags,
            Width = cap.Info.Width,
            Height = cap.Info.Height,
            FileSizeBytes = annotatedPng.LongLength,
            MemoryAttached = hasSvelteState,
            WarningCount = warnings.Count,
            PanelFeedKeys = meta.PanelFeedKeys,
            ChunksPresent = chunkNames,
            CaptureRegion = cap.AppliedRegion
        };

        string savedPath = store.SaveShot(entry, annotatedPng);
        totalSw.Stop();
        return new CompletedShot(savedPath, meta, entry, totalSw.ElapsedMilliseconds, cap.Warning);
    }

    private static string? TryExtractHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Authority : null;
    }

    private static string Slugify(string raw)
    {
        string s = NonSlugRegex().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');
        if (s.Length > 42) s = s[..42].TrimEnd('-');
        return s.Length > 0 ? s : "page";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        try { if (_listener.IsListening) _listener.Stop(); } catch { }
        try { _listener.Close(); } catch { }
        try { _acceptLoop?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _requestGate.Dispose();
        _captureGate.Dispose();
        _cts.Dispose();
    }

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();
}
