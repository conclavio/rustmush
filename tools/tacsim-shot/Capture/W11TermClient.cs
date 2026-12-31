using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Capture;

public sealed record W11TermInstance(int Pid, string PipePath);

public sealed record W11TermSession(
    int Pid,
    int Id,
    int WindowId,
    int TabId,
    string Label,
    string Title,
    string? PaneName,
    string? TabTitle,
    int Cols,
    int Rows,
    bool Visible,
    bool Active,
    long ConnectionGeneration,
    string Status)
{
    public string DisplayName
    {
        get
        {
            string primary = !string.IsNullOrWhiteSpace(PaneName)
                ? PaneName!
                : (!string.IsNullOrWhiteSpace(Title) ? Title : Label);
            string tag = Active ? "★ " : string.Empty;
            return $"{tag}#{Id} {primary} ({Cols}×{Rows})";
        }
    }
}

public sealed record W11TermTextSnapshot(
    long Generation,
    List<string> Lines,
    string Text,
    bool AlternateScreen,
    long ConnectionGeneration = 0);

public sealed record W11TermInspectSnapshot(
    int PaneId,
    long ConnectionGeneration,
    int Cols,
    int Rows,
    int PixelWidth,
    int PixelHeight,
    uint Dpi,
    bool AlternateScreen,
    string? ReportedDirectory);

public sealed record W11TermScreenshotResult(
    int PaneId,
    long Generation,
    string Path,
    int Width,
    int Height);

/// <summary>
/// Parameters for <c>w11term</c>'s <c>wait-for-rustmush-tui</c> Named Pipe verb:
/// waits on the active SSH connection until an RFC 6901 JSON Pointer inside the server's
/// <c>tui snapshot</c> equals the specified JSON scalar (<c>string</c>, <c>number</c>,
/// <c>boolean</c>, or <c>null</c>).
/// </summary>
public sealed record W11TermTuiWaitSpec(
    string Pointer,
    JsonNode? EqualsValue,
    int TimeoutSeconds = 30,
    int RenderSettleMs = 120)
{
    public const int MaxPointerBytes = 1024;
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 3600;
    public const int MaxRenderSettleMs = 5000;

    public static W11TermTuiWaitSpec FromString(
        string pointer,
        string equalsText,
        int timeoutSeconds = 30,
        int renderSettleMs = 120)
    {
        ArgumentNullException.ThrowIfNull(equalsText);
        var spec = new W11TermTuiWaitSpec(pointer, JsonValue.Create(equalsText), timeoutSeconds, renderSettleMs);
        spec.Validate();
        return spec;
    }

    public static W11TermTuiWaitSpec FromJsonScalar(
        string pointer,
        string equalsJson,
        int timeoutSeconds = 30,
        int renderSettleMs = 120)
    {
        ArgumentNullException.ThrowIfNull(equalsJson);
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(equalsJson);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid JSON scalar '{equalsJson}': {ex.Message}", nameof(equalsJson), ex);
        }

        if (parsed is JsonArray or JsonObject)
            throw new ArgumentException("Expected a JSON scalar (string, number, boolean, or null), not an array or object.", nameof(equalsJson));

        var spec = new W11TermTuiWaitSpec(pointer, parsed, timeoutSeconds, renderSettleMs);
        spec.Validate();
        return spec;
    }

    public void Validate()
    {
        if (string.IsNullOrEmpty(Pointer) || !Pointer.StartsWith('/') || Encoding.UTF8.GetByteCount(Pointer) > MaxPointerBytes)
            throw new ArgumentException($"JSON Pointer must start with '/' and fit in {MaxPointerBytes} UTF-8 bytes.", nameof(Pointer));

        for (int i = 0; i < Pointer.Length; i++)
        {
            if (Pointer[i] == '~')
            {
                if (i + 1 >= Pointer.Length || (Pointer[i + 1] != '0' && Pointer[i + 1] != '1'))
                    throw new ArgumentException("JSON Pointer must escape '~' as '~0' and '/' as '~1'.", nameof(Pointer));
                i++;
            }
        }

        if (EqualsValue is JsonArray or JsonObject)
            throw new ArgumentException("Expected value must be a JSON string, number, boolean, or null.", nameof(EqualsValue));

        if (TimeoutSeconds < MinTimeoutSeconds || TimeoutSeconds > MaxTimeoutSeconds)
            throw new ArgumentException($"Timeout must be between {MinTimeoutSeconds} and {MaxTimeoutSeconds} seconds.", nameof(TimeoutSeconds));

        if (RenderSettleMs < 0 || RenderSettleMs > MaxRenderSettleMs)
            throw new ArgumentException($"Render settle delay must be between 0 and {MaxRenderSettleMs} ms.", nameof(RenderSettleMs));
    }

    internal JsonObject ToPipeRequest(int paneId, long? connectionGeneration)
    {
        if (paneId <= 0)
            throw new ArgumentOutOfRangeException(nameof(paneId), "Provide a positive pane ID.");
        Validate();

        var req = new JsonObject
        {
            ["verb"] = "wait-for-rustmush-tui",
            ["pane"] = paneId,
            ["pointer"] = Pointer,
            ["equals"] = EqualsValue?.DeepClone(),
            ["timeout_seconds"] = TimeoutSeconds
        };
        if (connectionGeneration is > 0)
            req["connection_generation"] = connectionGeneration.Value;
        return req;
    }
}

public sealed record W11TermTuiWaitResult(
    int PaneId,
    long ConnectionGeneration,
    int Samples,
    JsonDocument Snapshot) : IDisposable
{
    public void Dispose() => Snapshot.Dispose();
}

/// <summary>
/// Direct Windows Named Pipe v1 client for <c>conclavio/w11term</c> (<c>\\.\pipe\w11term-&lt;pid&gt;</c>).
/// Discovers running instances via <c>%LOCALAPPDATA%\w11term\instances\&lt;pid&gt;.json</c> and
/// captures immutable Direct2D/DirectWrite pane PNGs (with Kitty/Sixel graphics, zero chrome,
/// works even for covered/background panes) plus exact live terminal text and parser metadata.
/// </summary>
public static partial class W11TermClient
{
    private const int ConnectTimeoutMs = 2500;
    private const int ReplyTimeoutMs = 15000;

    public static string InstancesDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "w11term", "instances");

    public static List<W11TermInstance> DiscoverInstances()
    {
        var results = new List<W11TermInstance>();
        string dir = InstancesDirectory;
        if (!Directory.Exists(dir)) return results;

        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                int pid = root.TryGetProperty("pid", out var pidEl) ? pidEl.GetInt32() : 0;
                string? pipe = root.TryGetProperty("pipe", out var pipeEl) ? pipeEl.GetString() : null;
                if (pid <= 0 || string.IsNullOrWhiteSpace(pipe)) continue;
                string expectedPipe = $@"\\.\pipe\w11term-{pid}";
                if (!pipe.Equals(expectedPipe, StringComparison.OrdinalIgnoreCase)) continue;

                // Ignore stale crash records whose PID no longer exists or was reused by another executable
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (p.HasExited) continue;
                    if (!p.ProcessName.Equals("w11term", StringComparison.OrdinalIgnoreCase)) continue;
                }
                catch
                {
                    continue;
                }

                results.Add(new W11TermInstance(pid, pipe));
            }
            catch { }
        }

        return results.OrderBy(i => i.Pid).ToList();
    }

    public static async Task<List<W11TermSession>> ListAllSessionsAsync(CancellationToken ct = default)
    {
        var all = new List<W11TermSession>();
        foreach (var inst in DiscoverInstances())
        {
            try
            {
                var sessions = await ListSessionsAsync(inst, ct);
                all.AddRange(sessions);
            }
            catch { }
        }
        return all;
    }

    public static async Task<List<W11TermSession>> ListSessionsAsync(W11TermInstance instance, CancellationToken ct = default)
    {
        using var reply = await SendCommandAsync(instance.PipePath, new { verb = "list" }, ct);
        var result = RequireOkResult(reply, "list");
        var list = new List<W11TermSession>();
        if (!result.TryGetProperty("sessions", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var s in arr.EnumerateArray())
        {
            list.Add(new W11TermSession(
                Pid: instance.Pid,
                Id: GetInt(s, "id"),
                WindowId: GetInt(s, "window_id"),
                TabId: GetInt(s, "tab_id"),
                Label: GetStr(s, "label") ?? "pane",
                Title: GetStr(s, "title") ?? string.Empty,
                PaneName: GetStr(s, "pane_name"),
                TabTitle: GetStr(s, "tab_title"),
                Cols: GetInt(s, "cols"),
                Rows: GetInt(s, "rows"),
                Visible: GetBool(s, "visible"),
                Active: GetBool(s, "active"),
                ConnectionGeneration: GetLong(s, "connection_generation"),
                Status: GetStr(s, "status") ?? "available"));
        }
        return list;
    }

    public static async Task<W11TermScreenshotResult> ScreenshotPaneAsync(
        W11TermInstance instance,
        int paneId,
        string absolutePngPath,
        CancellationToken ct = default)
    {
        string fullPath = Path.GetFullPath(absolutePngPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        using var reply = await SendCommandAsync(
            instance.PipePath,
            new { verb = "screenshot", pane = paneId, path = fullPath },
            ct);
        var result = RequireOkResult(reply, "screenshot");

        return new W11TermScreenshotResult(
            PaneId: GetInt(result, "pane", paneId),
            Generation: GetLong(result, "generation"),
            Path: GetStr(result, "path") ?? fullPath,
            Width: GetInt(result, "width"),
            Height: GetInt(result, "height"));
    }

    public static async Task<W11TermTextSnapshot> GetTextAsync(W11TermInstance instance, int paneId, CancellationToken ct = default)
    {
        using var reply = await SendCommandAsync(instance.PipePath, new { verb = "get-text", pane = paneId }, ct);
        var result = RequireOkResult(reply, "get-text");

        var lines = new List<string>();
        if (result.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in arr.EnumerateArray())
                lines.Add(l.GetString() ?? string.Empty);
        }

        return new W11TermTextSnapshot(
            Generation: GetLong(result, "generation"),
            Lines: lines,
            Text: GetStr(result, "text") ?? string.Join('\n', lines),
            AlternateScreen: GetBool(result, "alternate_screen"),
            ConnectionGeneration: GetLong(result, "connection_generation"));
    }

    public static async Task<W11TermInspectSnapshot?> TryInspectPaneAsync(W11TermInstance instance, int paneId, CancellationToken ct = default)
    {
        try
        {
            using var reply = await SendCommandAsync(instance.PipePath, new { verb = "inspect", pane = paneId }, ct);
            var result = RequireOkResult(reply, "inspect");
            return new W11TermInspectSnapshot(
                PaneId: GetInt(result, "pane", paneId),
                ConnectionGeneration: GetLong(result, "connection_generation"),
                Cols: GetInt(result, "cols"),
                Rows: GetInt(result, "rows"),
                PixelWidth: GetInt(result, "pixel_width"),
                PixelHeight: GetInt(result, "pixel_height"),
                Dpi: (uint)Math.Max(96, GetInt(result, "dpi", 96)),
                AlternateScreen: GetBool(result, "alternate_screen"),
                ReportedDirectory: GetStr(result, "reported_directory"));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Attempts to fetch structured RustMUSH TUI HUD &amp; panel state over <c>w11term</c>'s
    /// side-channel SSH exec verb (<c>rustmush-tui-snapshot</c> → <c>exec "tui snapshot"</c>),
    /// returning <c>null</c> cleanly if the pane is not connected to RustMUSH or runs an older
    /// server/w11term build.
    /// </summary>
    public static async Task<JsonDocument?> TryGetRustmushTuiSnapshotAsync(
        W11TermInstance instance,
        int paneId,
        long? connectionGeneration = null,
        CancellationToken ct = default)
    {
        try
        {
            object req = connectionGeneration is > 0
                ? new { verb = "rustmush-tui-snapshot", pane = paneId, connection_generation = connectionGeneration.Value }
                : new { verb = "rustmush-tui-snapshot", pane = paneId };
            using var reply = await SendCommandAsync(instance.PipePath, req, ct);
            var result = RequireOkResult(reply, "rustmush-tui-snapshot");
            if (result.TryGetProperty("snapshot", out var snapEl) && snapEl.ValueKind == JsonValueKind.Object)
                return JsonDocument.Parse(snapEl.GetRawText());
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Waits on an active RustMUSH SSH pane via <c>w11term</c>'s <c>wait-for-rustmush-tui</c>
    /// verb until the JSON Pointer inside the server's <c>tui snapshot</c> matches the expected
    /// scalar value, returning the first matching snapshot, connection generation, and sample count.
    /// </summary>
    public static async Task<W11TermTuiWaitResult> WaitForRustmushTuiAsync(
        W11TermInstance instance,
        int paneId,
        W11TermTuiWaitSpec waitSpec,
        long? connectionGeneration = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(waitSpec);

        var req = waitSpec.ToPipeRequest(paneId, connectionGeneration);
        int pipeTimeoutMs = Math.Max(ReplyTimeoutMs, (waitSpec.TimeoutSeconds + 15) * 1000);
        using var reply = await SendCommandAsync(instance.PipePath, req, ct, pipeTimeoutMs);
        var result = RequireOkResult(reply, "wait-for-rustmush-tui");

        if (!result.TryGetProperty("snapshot", out var snapEl) || snapEl.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("w11term 'wait-for-rustmush-tui' succeeded but returned no snapshot object.");

        return new W11TermTuiWaitResult(
            PaneId: GetInt(result, "pane", paneId),
            ConnectionGeneration: GetLong(result, "connection_generation", connectionGeneration ?? 0),
            Samples: GetInt(result, "samples", 1),
            Snapshot: JsonDocument.Parse(snapEl.GetRawText()));
    }

    internal static async Task SettleTerminalRenderAsync(
        W11TermInstance instance,
        int paneId,
        long? baselineTextGeneration,
        int settleMs,
        CancellationToken ct)
    {
        if (settleMs <= 0) return;

        if (!baselineTextGeneration.HasValue)
        {
            await Task.Delay(settleMs, ct);
            return;
        }

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < settleMs)
        {
            try
            {
                var snap = await GetTextAsync(instance, paneId, ct);
                if (snap.Generation != baselineTextGeneration.Value)
                {
                    int paintCommitMs = Math.Min(40, settleMs);
                    if (paintCommitMs > 0)
                        await Task.Delay(paintCommitMs, ct);
                    return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                break;
            }

            int remaining = settleMs - (int)sw.ElapsedMilliseconds;
            if (remaining <= 0) break;
            await Task.Delay(Math.Min(30, remaining), ct);
        }
    }

    /// <summary>
    /// Captures a live <c>w11term</c> pane (immutable Direct2D grid screenshot + live text + parser inspection),
    /// optionally waiting first for a RustMUSH TUI snapshot field via <c>wait-for-rustmush-tui</c>,
    /// embeds all 5 RFC 2083 PNG <c>iTXt</c> metadata chunks, and saves it into the Studio session.
    /// </summary>
    public static async Task<CompletedShot> CapturePaneAsync(
        SessionStore store,
        int? preferredPid = null,
        int? preferredPaneId = null,
        CaptureRegion? region = null,
        bool enableOcr = true,
        W11TermTuiWaitSpec? waitForTui = null,
        CancellationToken ct = default)
    {
        waitForTui?.Validate();

        var instances = DiscoverInstances();
        if (instances.Count == 0)
            throw new InvalidOperationException(
                "No running w11term instance found. Start w11term.exe (publishes %LOCALAPPDATA%\\w11term\\instances\\<pid>.json) and try again.");

        W11TermInstance? chosenInst = null;
        W11TermSession? chosenPane = null;

        foreach (var inst in instances)
        {
            if (preferredPid.HasValue && inst.Pid != preferredPid.Value) continue;
            List<W11TermSession> sessions;
            try { sessions = await ListSessionsAsync(inst, ct); }
            catch { continue; }

            if (sessions.Count == 0) continue;

            if (preferredPaneId.HasValue)
            {
                var exact = sessions.FirstOrDefault(s => s.Id == preferredPaneId.Value);
                if (exact != null)
                {
                    chosenInst = inst;
                    chosenPane = exact;
                    break;
                }
                continue;
            }

            var active = sessions.FirstOrDefault(s => s.Active);
            if (active != null)
            {
                chosenInst = inst;
                chosenPane = active;
                break;
            }

            chosenInst ??= inst;
            chosenPane ??= sessions.FirstOrDefault(s => s.Visible) ?? sessions[0];
        }

        if (chosenInst == null || chosenPane == null)
        {
            throw new InvalidOperationException(preferredPaneId.HasValue
                ? $"w11term pane #{preferredPaneId.Value} was not found in any running w11term instance."
                : "Connected to w11term, but no terminal pane is currently open.");
        }

        return await CapturePaneOnInstanceAsync(store, chosenInst, chosenPane, region, enableOcr, waitForTui, ct);
    }

    internal static async Task<CompletedShot> CapturePaneOnInstanceAsync(
        SessionStore store,
        W11TermInstance chosenInst,
        W11TermSession chosenPane,
        CaptureRegion? region = null,
        bool enableOcr = true,
        W11TermTuiWaitSpec? waitForTui = null,
        CancellationToken ct = default)
    {
        waitForTui?.Validate();
        var totalSw = Stopwatch.StartNew();

        string tempPng = Path.Combine(Path.GetTempPath(), $"w11term_shot_{Guid.NewGuid():N}.png");
        W11TermTuiWaitResult? waitResult = null;
        try
        {
            var memSw = Stopwatch.StartNew();
            if (waitForTui != null)
            {
                long? preWaitTextGen = null;
                if (waitForTui.RenderSettleMs > 0)
                {
                    try
                    {
                        var preSnap = await GetTextAsync(chosenInst, chosenPane.Id, ct);
                        preWaitTextGen = preSnap.Generation;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch { }
                }

                waitResult = await WaitForRustmushTuiAsync(
                    chosenInst,
                    chosenPane.Id,
                    waitForTui,
                    chosenPane.ConnectionGeneration > 0 ? chosenPane.ConnectionGeneration : null,
                    ct);

                // Side-channel state arrives independently of the PTY redraw; give the terminal
                // frame counter a brief chance to advance so we don't screenshot the prior frame.
                await SettleTerminalRenderAsync(chosenInst, chosenPane.Id, preWaitTextGen, waitForTui.RenderSettleMs, ct);
            }
            memSw.Stop();

            var capSw = Stopwatch.StartNew();
            var shotRes = await ScreenshotPaneAsync(chosenInst, chosenPane.Id, tempPng, ct);
            capSw.Stop();

            memSw.Start();
            var textTask = GetTextAsync(chosenInst, chosenPane.Id, ct);
            var inspectTask = TryInspectPaneAsync(chosenInst, chosenPane.Id, ct);
            // Reuse the snapshot returned by wait-for-rustmush-tui instead of spending a second SSH channel.
            Task<JsonDocument?> tuiSnapTask = waitResult != null
                ? Task.FromResult<JsonDocument?>(null)
                : TryGetRustmushTuiSnapshotAsync(
                    chosenInst,
                    chosenPane.Id,
                    chosenPane.ConnectionGeneration > 0 ? chosenPane.ConnectionGeneration : null,
                    ct);
            try
            {
                await Task.WhenAll(textTask, inspectTask, tuiSnapTask);
            }
            catch
            {
                if (tuiSnapTask.IsCompletedSuccessfully)
                    tuiSnapTask.Result?.Dispose();
                throw;
            }
            var textSnap = textTask.Result;
            var inspectSnap = inspectTask.Result;
            using var fetchedTuiSnapDoc = tuiSnapTask.Result;
            var tuiSnapDoc = waitResult?.Snapshot ?? fetchedTuiSnapDoc;
            memSw.Stop();

            byte[] pngBytes;
            CaptureRegion? appliedRegion = null;
            int finalW, finalH;
            VisionAnalysisResult vis;

            using (var origBmp = new Bitmap(shotRes.Path))
            {
                Bitmap workingBmp = origBmp;
                Bitmap? croppedBmp = null;
                try
                {
                    if (region != null)
                    {
                        var r = region.ResolveForClient(origBmp.Width, origBmp.Height, evenAlign: false);
                        croppedBmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
                        using (var g = Graphics.FromImage(croppedBmp))
                            g.DrawImage(origBmp, new Rectangle(0, 0, r.Width, r.Height), new Rectangle(r.X, r.Y, r.Width, r.Height), GraphicsUnit.Pixel);
                        appliedRegion = CaptureRegion.FromClientRect(r.X, r.Y, r.Width, r.Height, origBmp.Width, origBmp.Height);
                        workingBmp = croppedBmp;
                    }

                    finalW = workingBmp.Width;
                    finalH = workingBmp.Height;
                    vis = await ScreenVisionAnalyzer.AnalyzeAsync(workingBmp, enableOcr);

                    using var ms = new MemoryStream();
                    workingBmp.Save(ms, ImageFormat.Png);
                    pngBytes = ms.ToArray();
                }
                finally
                {
                    croppedBmp?.Dispose();
                }
            }

            HudChunk? sideHud = null;
            PanelsChunk? sidePanels = null;
            string? sideScreenName = null;
            if (tuiSnapDoc != null)
            {
                try
                {
                    var root = tuiSnapDoc.RootElement;
                    sideScreenName = GetStr(root, "activeScreen");
                    if (root.TryGetProperty("hud", out var hudEl) && hudEl.ValueKind == JsonValueKind.Object)
                        sideHud = JsonSerializer.Deserialize<HudChunk>(hudEl.GetRawText(), TacSimJsonOptions.Pretty);
                    if (root.TryGetProperty("panels", out var panEl) && panEl.ValueKind == JsonValueKind.Object)
                        sidePanels = JsonSerializer.Deserialize<PanelsChunk>(panEl.GetRawText(), TacSimJsonOptions.Pretty);
                }
                catch { }
            }
            bool hasSidePanels = sideHud != null || sidePanels != null;
            if (sideHud != null)
            {
                sideHud.Modals ??= new();
                sideHud.RecentChatLog ??= new();
            }
            if (sidePanels != null)
            {
                sidePanels.AdvertisedPanels ??= new();
                sidePanels.PanelFeeds ??= new();
                sidePanels.PortFeeds ??= new();
                sidePanels.PortFeedAnswers ??= new();
            }

            string capturedAtUtc = DateTime.UtcNow.ToString("O");
            int seq = store.ReserveNextSequence();
            string headerLine = !string.IsNullOrWhiteSpace(sideHud?.LocationText)
                ? sideHud!.LocationText!.Trim()
                : InferHeaderLine(chosenPane, textSnap.Lines);

            var openModals = new List<string>();
            var activeTabs = new Dictionary<string, string>();
            if (sideHud != null)
            {
                foreach (var modal in sideHud.Modals.Where(m => m != null && m.IsOpen))
                {
                    if (string.IsNullOrWhiteSpace(modal.Id)) continue;
                    openModals.Add(modal.Id);
                    if (!string.IsNullOrWhiteSpace(modal.ActiveTab))
                        activeTabs[modal.Id] = modal.ActiveTab!;
                }
            }

            string slugBase = openModals.Count > 0 ? $"{headerLine}_{openModals[0]}" : headerLine;
            string slug = Slugify(slugBase);
            if (appliedRegion != null) slug += "_region";
            string fileName = $"{seq:D3}_w11term_{slug}.png";
            string title = $"w11term — {headerLine}"
                + (openModals.Count > 0 ? $" [{string.Join(", ", openModals)}]" : string.Empty)
                + (appliedRegion != null ? $" ({appliedRegion.FormatBadge()})" : string.Empty);

            var hud = sideHud ?? new HudChunk
            {
                LocationText = headerLine,
                StageLabel = textSnap.AlternateScreen ? "Terminal TUI (Alternate Screen)" : "Terminal Shell",
                NetBadgeText = $"{chosenPane.Cols}×{chosenPane.Rows}",
                RecentChatLog = textSnap.Lines
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .TakeLast(30)
                    .Select(l => new ChatLogEntrySnapshot { Tab = "Terminal", Line = l })
                    .ToList()
            };

            var paneObj = new JsonObject
            {
                ["pid"] = chosenInst.Pid,
                ["paneId"] = chosenPane.Id,
                ["windowId"] = chosenPane.WindowId,
                ["tabId"] = chosenPane.TabId,
                ["label"] = chosenPane.Label,
                ["title"] = chosenPane.Title,
                ["paneName"] = chosenPane.PaneName,
                ["tabTitle"] = chosenPane.TabTitle,
                ["cols"] = inspectSnap?.Cols ?? chosenPane.Cols,
                ["rows"] = inspectSnap?.Rows ?? chosenPane.Rows,
                ["dpi"] = inspectSnap?.Dpi ?? 96,
                ["alternateScreen"] = textSnap.AlternateScreen,
                ["generation"] = textSnap.Generation,
                ["reportedDirectory"] = inspectSnap?.ReportedDirectory,
                ["lines"] = new JsonArray(textSnap.Lines.Select(l => JsonValue.Create(l)).ToArray())
            };

            var panels = sidePanels ?? new PanelsChunk
            {
                Connection = new ConnectionSnapshot
                {
                    ConnectedServer = chosenPane.Label,
                    State = chosenPane.Status,
                    ActiveCharacterName = chosenPane.PaneName ?? chosenPane.Title,
                    PanelFeedCount = 1
                }
            };
            panels.PanelFeeds["w11term.pane"] = paneObj;

            var chunkNames = new List<string>
            {
                PngChunkKeywords.Schema,
                PngChunkKeywords.Meta,
                PngChunkKeywords.Hud,
                PngChunkKeywords.Panels,
                PngChunkKeywords.Vision
            };

            var tags = new List<string> { "w11term", "terminal" };
            if (textSnap.AlternateScreen) tags.Add("tui");
            if (hasSidePanels) tags.Add("ssh-sidechannel");
            if (appliedRegion != null) tags.Add("region");
            foreach (string m in openModals) tags.Add(Slugify(m));
            tags = tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var meta = new MetaChunk
            {
                Sequence = seq,
                FileName = fileName,
                CapturedAtUtc = capturedAtUtc,
                InferredTitle = title,
                InferredSlug = $"w11term_{slug}",
                Location = headerLine,
                RoomId = hud.RoomId,
                Stage = hud.StageLabel,
                ActiveScreen = sideScreenName ?? (textSnap.AlternateScreen ? "terminal-tui" : "terminal-shell"),
                OpenModals = openModals,
                ActiveTabs = activeTabs,
                Tags = tags,
                NamingSource = hasSidePanels ? "w11term-ssh-sidechannel" : "w11term-pipe",
                MediaKind = "image",
                CaptureRegion = appliedRegion,
                Window = new WindowCaptureInfo
                {
                    ProcessId = chosenInst.Pid,
                    ProcessName = "w11term",
                    WindowTitle = string.IsNullOrWhiteSpace(chosenPane.Title) ? chosenPane.Label : chosenPane.Title,
                    WindowClass = "w11term",
                    Width = finalW,
                    Height = finalH,
                    Dpi = inspectSnap?.Dpi ?? 96,
                    CaptureMethod = "w11term NamedPipe Direct2D"
                },
                PanelFeedKeys = panels.FeedKeys(),
                AdvertisedPanelCount = panels.AdvertisedPanels.Count,
                Diagnostics = new CaptureDiagnostics
                {
                    MemoryAttached = true,
                    MemoryStatus = waitResult != null && waitForTui != null
                        ? $"w11term pipe v1 + SSH tui wait ({waitForTui.Pointer}, {waitResult.Samples} sample(s); {panels.FeedKeys().Count} panel feeds, {panels.PortFeeds.Count} port sections)"
                        : (hasSidePanels
                            ? $"w11term pipe v1 + SSH tui snapshot side-channel ({panels.FeedKeys().Count} panel feeds, {panels.PortFeeds.Count} port sections)"
                            : $"w11term pipe v1 (PID {chosenInst.Pid}, pane #{chosenPane.Id}, gen {shotRes.Generation})"),
                    MemoryReadMs = memSw.ElapsedMilliseconds,
                    CaptureMs = capSw.ElapsedMilliseconds,
                    VisionMs = vis.ElapsedMs,
                    OcrLineCount = vis.Vision.OcrLines.Count,
                    UiCoverageRatio = vis.Vision.UiCoverageRatio
                }
            };

            var schema = new SchemaChunk
            {
                Version = 1,
                Generator = "tacsim-shot",
                Chunks = chunkNames,
                Description = "w11term Direct2D terminal pane capture with embedded terminal grid text, parser metadata, and CV/OCR telemetry."
            };

            var chunks = new List<PngTextChunk>
            {
                new(PngChunkKeywords.Schema, JsonSerializer.Serialize(schema, TacSimJsonOptions.Pretty), Compressed: false),
                new(PngChunkKeywords.Meta, JsonSerializer.Serialize(meta, TacSimJsonOptions.Pretty), Compressed: false),
                new(PngChunkKeywords.Hud, JsonSerializer.Serialize(hud, TacSimJsonOptions.Compact), Compressed: true),
                new(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), Compressed: true),
                new(PngChunkKeywords.Vision, JsonSerializer.Serialize(vis.Vision, TacSimJsonOptions.Compact), Compressed: true)
            };

            byte[] annotatedPng = PngMetadataCodec.InjectItxtChunks(pngBytes, chunks);
            var entry = new SessionShotEntry
            {
                Sequence = seq,
                FileName = fileName,
                MediaKind = "image",
                CapturedAtUtc = capturedAtUtc,
                InferredTitle = title,
                Location = headerLine,
                RoomId = meta.RoomId,
                Stage = hud.StageLabel,
                ActiveScreen = meta.ActiveScreen,
                OpenModals = openModals,
                ActiveTabs = activeTabs,
                Tags = tags,
                Width = finalW,
                Height = finalH,
                FileSizeBytes = annotatedPng.LongLength,
                MemoryAttached = true,
                PanelFeedKeys = meta.PanelFeedKeys,
                ChunksPresent = chunkNames,
                CaptureRegion = appliedRegion
            };

            string savedPath = store.SaveShot(entry, annotatedPng);
            totalSw.Stop();
            return new CompletedShot(savedPath, meta, entry, totalSw.ElapsedMilliseconds);
        }
        finally
        {
            waitResult?.Dispose();
            try { if (File.Exists(tempPng)) File.Delete(tempPng); } catch { }
        }
    }

    internal static async Task<JsonDocument> SendCommandAsync(
        string pipePath,
        object request,
        CancellationToken ct,
        int replyTimeoutMs = ReplyTimeoutMs)
    {
        // NamedPipeClientStream takes the bare pipe name after "\\.\pipe\"
        const string prefix = @"\\.\pipe\";
        string pipeName = pipePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? pipePath[prefix.Length..]
            : pipePath;

        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(ConnectTimeoutMs, ct);

        using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ioCts.CancelAfter(replyTimeoutMs);

        string jsonLine = JsonSerializer.Serialize(request) + "\n";
        byte[] reqBytes = Encoding.UTF8.GetBytes(jsonLine);
        await pipe.WriteAsync(reqBytes, ioCts.Token);
        await pipe.FlushAsync(ioCts.Token);

        using var sr = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        string? replyLine = await sr.ReadLineAsync(ioCts.Token);
        if (string.IsNullOrWhiteSpace(replyLine))
            throw new IOException($"w11term pipe '{pipeName}' closed without replying.");

        return JsonDocument.Parse(replyLine);
    }

    private static JsonElement RequireOkResult(JsonDocument doc, string verb)
    {
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        if (!ok)
        {
            string err = GetStr(root, "error") ?? "unknown error";
            throw new InvalidOperationException($"w11term '{verb}' failed: {err}");
        }
        return root.TryGetProperty("result", out var resEl) ? resEl : root;
    }

    private static string InferHeaderLine(W11TermSession pane, List<string> lines)
    {
        if (!string.IsNullOrWhiteSpace(pane.PaneName)) return pane.PaneName!.Trim();
        if (!string.IsNullOrWhiteSpace(pane.Title)) return pane.Title.Trim();
        foreach (string line in lines.Take(4))
        {
            string stripped = BoxCharsRegex().Replace(line, " ").Trim();
            if (stripped.Length >= 4)
                return stripped.Length > 64 ? stripped[..64].Trim() : stripped;
        }
        return pane.Label;
    }

    private static string Slugify(string raw)
    {
        string s = NonSlugRegex().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');
        if (s.Length > 42) s = s[..42].TrimEnd('-');
        return s.Length > 0 ? s : "pane";
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int GetInt(JsonElement el, string prop, int fallback = 0) =>
        el.TryGetProperty(prop, out var v) && v.TryGetInt32(out int n) ? n : fallback;

    private static long GetLong(JsonElement el, string prop, long fallback = 0) =>
        el.TryGetProperty(prop, out var v) && v.TryGetInt64(out long n) ? n : fallback;

    private static bool GetBool(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();

    [GeneratedRegex(@"[─│┌┐└┘├┤┬┴┼═║╔╗╚╝╠╣╦╩╬■▪•]+")]
    private static partial Regex BoxCharsRegex();
}
