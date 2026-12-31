using System.Drawing;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.Capture;
using TacSimShot.Catalog;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class WebAndW11TermTests
{
    [Test]
    public void TerminalCellRenderer_ResolvesAnsi16_256_AndRgbColors()
    {
        var fallback = Color.FromArgb(0xCC, 0xCC, 0xCC);
        Assert.That(TerminalCellRenderer.ResolveColor("Reset", fallback), Is.EqualTo(fallback));
        Assert.That(TerminalCellRenderer.ResolveColor(null, fallback), Is.EqualTo(fallback));

        var ansiRed = TerminalCellRenderer.ResolveColor("Red", fallback);
        Assert.That(ansiRed.R, Is.GreaterThan(150));
        Assert.That(ansiRed.G, Is.LessThan(60));

        var idx256 = TerminalCellRenderer.ResolveColor("196", fallback);
        Assert.That(idx256, Is.EqualTo(Color.FromArgb(255, 0, 0)));

        var gray256 = TerminalCellRenderer.ResolveColor("244", fallback);
        Assert.That(gray256.R, Is.EqualTo(gray256.G));
        Assert.That(gray256.G, Is.EqualTo(gray256.B));

        var rgb = TerminalCellRenderer.ResolveColor("#0cb4f5", fallback);
        Assert.That(rgb, Is.EqualTo(Color.FromArgb(12, 180, 245)));
    }

    [Test]
    public void TerminalCellRenderer_RendersCellsJsonWithStylesAndPixelBoxToValidPng()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"tacsim_term_render_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string cellsJson = """
            {
              "id": "trade-exchange",
              "size": "40x12",
              "width": 40,
              "height": 12,
              "cursor": [2, 1],
              "picture": [20, 2, 18, 6],
              "rows": [
                [
                  [0, "TRADE ", "Cyan", "Reset", "b"],
                  [6, "DESK", "#38bdf8", "17", "bu"]
                ],
                [
                  [0, "> ", "Yellow", "Reset", "d"],
                  [2, "buy", "White", "Blue", "r"]
                ]
              ]
            }
            """;

            using var doc = JsonDocument.Parse(cellsJson);
            string outPng = Path.Combine(tmpDir, "trade.png");
            var (w, h) = TerminalCellRenderer.RenderScreenToPng(doc.RootElement, outPng);

            Assert.That(File.Exists(outPng), Is.True);
            Assert.That(w, Is.EqualTo(400));
            Assert.That(h, Is.EqualTo(240));

            using var bmp = new Bitmap(outPng);
            Assert.That(bmp.Width, Is.EqualTo(w));
            Assert.That(bmp.Height, Is.EqualTo(h));

            // Verify non-background pixels were painted (text, colored cells, cursor, and picture frame)
            int lit = 0;
            for (int y = 0; y < bmp.Height; y += 3)
            {
                for (int x = 0; x < bmp.Width; x += 3)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.R > 30 || px.G > 30 || px.B > 40) lit++;
                }
            }
            Assert.That(lit, Is.GreaterThan(40), "Rendered terminal PNG should contain visible text/UI pixels.");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Test]
    public void TerminalCatalogRunner_NormalizesPixelAndGridSizesAndReportsAvailability()
    {
        var gridsFromPixels = TerminalCatalogRunner.NormalizeTerminalGridSizes([CatalogResolution.Board1600x900, new CatalogResolution(1280, 800)]);
        Assert.That(gridsFromPixels, Is.EqualTo(new[] { new CatalogResolution(160, 50), new CatalogResolution(120, 36) }));

        var explicitGrids = TerminalCatalogRunner.NormalizeTerminalGridSizes([new CatalogResolution(140, 42)]);
        Assert.That(explicitGrids, Is.EqualTo(new[] { new CatalogResolution(140, 42) }));

        var parsedGrids = CatalogResolution.ParseList("120x36, 160x50", allowTerminalGrid: true);
        Assert.That(parsedGrids, Is.EqualTo(new[] { new CatalogResolution(120, 36), new CatalogResolution(160, 50) }));

        string? repoRoot = ScreenCatalog.FindRepoRoot();
        Assert.That(repoRoot, Is.Not.Null);
        var runner = new TerminalCatalogRunner();
        var avail = runner.CheckAvailability(repoRoot!);
        Assert.That(avail.Available, Is.True, avail.Summary);
    }

    [Test]
    public void WebCatalogRunner_LoadsWebScreensFromCatalogAndFindsEdgeIfInstalled()
    {
        string? repoRoot = ScreenCatalog.FindRepoRoot();
        Assert.That(repoRoot, Is.Not.Null);

        var catalog = ScreenCatalog.Load(repoRoot!);
        var webScreens = catalog.ForClient("web");
        var termScreens = catalog.ForClient("terminal");
        Assert.That(webScreens.Count, Is.GreaterThan(100));
        Assert.That(termScreens.Count, Is.GreaterThan(100));

        // CheckAvailability should never throw even when web/node_modules is not installed in a fresh worktree
        var runner = new WebCatalogRunner();
        var avail = runner.CheckAvailability(repoRoot!);
        Assert.That(avail.Summary, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task W11TermClient_SpeaksProtocolV1OverNamedPipe()
    {
        string pipeName = $"w11term-test-{Guid.NewGuid():N}";
        string pipePath = $@"\\.\pipe\{pipeName}";
        string tmpPng = Path.Combine(Path.GetTempPath(), $"w11term_mock_{Guid.NewGuid():N}.png");

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = Task.Run(async () =>
        {
            for (int reqCount = 0; reqCount < 5; reqCount++)
            {
                await using var srv = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await srv.WaitForConnectionAsync(serverCts.Token);

                using var sr = new StreamReader(srv, Encoding.UTF8, false, leaveOpen: true);
                using var sw = new StreamWriter(srv, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                string? line = await sr.ReadLineAsync(serverCts.Token);
                Assert.That(line, Is.Not.Null);
                using var doc = JsonDocument.Parse(line!);
                string verb = doc.RootElement.GetProperty("verb").GetString()!;

                string reply = verb switch
                {
                    "list" => """{"ok":true,"result":{"sessions":[{"id":7,"window_id":1,"tab_id":2,"label":"ssh","title":"Ceres Freeport","pane_name":"rustmush-tui","tab_title":"MUSH","cols":160,"rows":50,"visible":true,"active":true,"connection_generation":42,"status":"available"}]}}""",
                    "get-text" => """{"ok":true,"result":{"generation":42,"lines":["PORT WATCH ARRIVALS","You see Maren Halvorsen."],"text":"PORT WATCH ARRIVALS\nYou see Maren Halvorsen.","alternate_screen":true}}""",
                    "inspect" => """{"ok":true,"result":{"pane":7,"connection_generation":42,"cols":160,"rows":50,"pixel_width":1440,"pixel_height":900,"dpi":144,"alternate_screen":true,"reported_directory":"C:\\work"}}""",
                    "screenshot" => BuildMockScreenshotReply(doc.RootElement.GetProperty("path").GetString()!),
                    "rustmush-tui-snapshot" => """{"ok":true,"result":{"pane":7,"connection_generation":42,"snapshot":{"schemaVersion":1,"client":"terminal","mode":"tui","activeScreen":"Station","hud":{"locationText":"Port Watch Arrivals"},"panels":{"advertisedPanels":["tacsim.quests"],"panelFeeds":{"tacsim.quests":{"active":[]}}}}}}""",
                    _ => """{"ok":false,"error":"unexpected verb"}"""
                };
                await sw.WriteLineAsync(reply);
            }
        });

        try
        {
            var inst = new W11TermInstance(Environment.ProcessId, pipePath);

            var sessions = await W11TermClient.ListSessionsAsync(inst, serverCts.Token);
            Assert.That(sessions, Has.Count.EqualTo(1));
            Assert.That(sessions[0].Id, Is.EqualTo(7));
            Assert.That(sessions[0].PaneName, Is.EqualTo("rustmush-tui"));
            Assert.That(sessions[0].Cols, Is.EqualTo(160));
            Assert.That(sessions[0].Active, Is.True);

            var txt = await W11TermClient.GetTextAsync(inst, 7, serverCts.Token);
            Assert.That(txt.AlternateScreen, Is.True);
            Assert.That(txt.Lines, Is.EqualTo(new[] { "PORT WATCH ARRIVALS", "You see Maren Halvorsen." }));

            var insp = await W11TermClient.TryInspectPaneAsync(inst, 7, serverCts.Token);
            Assert.That(insp, Is.Not.Null);
            Assert.That(insp!.Dpi, Is.EqualTo(144u));
            Assert.That(insp.PixelWidth, Is.EqualTo(1440));
            Assert.That(insp.ReportedDirectory, Is.EqualTo(@"C:\work"));

            var shot = await W11TermClient.ScreenshotPaneAsync(inst, 7, tmpPng, serverCts.Token);
            Assert.That(shot.PaneId, Is.EqualTo(7));
            Assert.That(shot.Width, Is.EqualTo(32));
            Assert.That(shot.Height, Is.EqualTo(24));
            Assert.That(File.Exists(tmpPng), Is.True);

            using var tuiSnap = await W11TermClient.TryGetRustmushTuiSnapshotAsync(inst, 7, 42, serverCts.Token);
            Assert.That(tuiSnap, Is.Not.Null);
            Assert.That(tuiSnap!.RootElement.GetProperty("mode").GetString(), Is.EqualTo("tui"));
            Assert.That(tuiSnap.RootElement.GetProperty("hud").GetProperty("locationText").GetString(), Is.EqualTo("Port Watch Arrivals"));

            await serverTask;
        }
        finally
        {
            try { if (File.Exists(tmpPng)) File.Delete(tmpPng); } catch { }
        }
    }

    [Test]
    public void W11TermTuiWaitSpec_ValidatesPointersScalarsAndSerializesTypedWirePayload()
    {
        var strSpec = W11TermTuiWaitSpec.FromString("/mode", "true", timeoutSeconds: 10);
        string strWire = strSpec.ToPipeRequest(paneId: 4, connectionGeneration: 2).ToJsonString();
        using (var doc = JsonDocument.Parse(strWire))
        {
            var r = doc.RootElement;
            Assert.That(r.GetProperty("verb").GetString(), Is.EqualTo("wait-for-rustmush-tui"));
            Assert.That(r.GetProperty("pane").GetInt32(), Is.EqualTo(4));
            Assert.That(r.GetProperty("connection_generation").GetInt64(), Is.EqualTo(2));
            Assert.That(r.GetProperty("pointer").GetString(), Is.EqualTo("/mode"));
            Assert.That(r.GetProperty("equals").ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(r.GetProperty("equals").GetString(), Is.EqualTo("true"));
            Assert.That(r.GetProperty("timeout_seconds").GetInt32(), Is.EqualTo(10));
        }

        // Explicit JSON null must serialize as "equals":null and omit non-positive connection_generation
        var nullSpec = W11TermTuiWaitSpec.FromJsonScalar("/~0a~1b/0", "null");
        string nullWire = nullSpec.ToPipeRequest(paneId: 5, connectionGeneration: null).ToJsonString();
        using (var doc = JsonDocument.Parse(nullWire))
        {
            var r = doc.RootElement;
            Assert.That(r.TryGetProperty("connection_generation", out _), Is.False);
            Assert.That(r.TryGetProperty("equals", out var eqEl), Is.True);
            Assert.That(eqEl.ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(r.GetProperty("timeout_seconds").GetInt32(), Is.EqualTo(30));
        }

        var numSpec = W11TermTuiWaitSpec.FromJsonScalar("/panels/connection/panelFeedCount", "2", timeoutSeconds: 15);
        using (var doc = JsonDocument.Parse(numSpec.ToPipeRequest(4, 0).ToJsonString()))
        {
            Assert.That(doc.RootElement.GetProperty("equals").GetInt32(), Is.EqualTo(2));
            Assert.That(doc.RootElement.TryGetProperty("connection_generation", out _), Is.False);
        }

        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromString("no-leading-slash", "x"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromString("/bad~", "x"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromString("/bad~2", "x"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromString("/" + new string('x', 1024), "x"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromJsonScalar("/a", "[]"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromJsonScalar("/a", "{}"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromJsonScalar("/a", "unquoted"));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromString("/a", "x", timeoutSeconds: 0));
        Assert.Throws<ArgumentException>(() => W11TermTuiWaitSpec.FromString("/a", "x", timeoutSeconds: 3601));
        Assert.Throws<ArgumentOutOfRangeException>(() => strSpec.ToPipeRequest(paneId: 0, connectionGeneration: 1));
    }

    [Test]
    public async Task W11TermClient_CapturePaneWithWait_UsesWaitVerbAndSkipsRedundantSnapshotChannel()
    {
        string pipeName = $"w11term-wait-test-{Guid.NewGuid():N}";
        string pipePath = $@"\\.\pipe\{pipeName}";
        string sessionDir = Path.Combine(Path.GetTempPath(), $"tacsim_w11wait_{Guid.NewGuid():N}");

        var seenVerbs = new List<string>();
        long textGeneration = 10;
        bool waitCompleted = false;

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = Task.Run(async () =>
        {
            while (!serverCts.IsCancellationRequested)
            {
                await using var srv = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                try
                {
                    await srv.WaitForConnectionAsync(serverCts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                using var sr = new StreamReader(srv, Encoding.UTF8, false, leaveOpen: true);
                using var sw = new StreamWriter(srv, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                string? line = await sr.ReadLineAsync(serverCts.Token);
                if (string.IsNullOrWhiteSpace(line)) continue;

                using var doc = JsonDocument.Parse(line);
                var req = doc.RootElement;
                string verb = req.GetProperty("verb").GetString()!;
                lock (seenVerbs) seenVerbs.Add(verb);

                string reply;
                switch (verb)
                {
                    case "wait-for-rustmush-tui":
                        Assert.That(req.GetProperty("pane").GetInt32(), Is.EqualTo(7));
                        Assert.That(req.GetProperty("connection_generation").GetInt64(), Is.EqualTo(42));
                        Assert.That(req.GetProperty("pointer").GetString(), Is.EqualTo("/hud/roomId"));
                        Assert.That(req.GetProperty("equals").GetString(), Is.EqualTo("room.c03_arrivals"));
                        Assert.That(req.GetProperty("timeout_seconds").GetInt32(), Is.EqualTo(12));
                        waitCompleted = true;
                        textGeneration = 11; // simulate PTY redraw arriving right after TUI state matches
                        reply = """{"ok":true,"result":{"pane":7,"connection_generation":42,"samples":3,"snapshot":{"schemaVersion":1,"client":"terminal","mode":"tui","activeScreen":"Station","hud":{"locationText":"Port Watch Arrivals","roomId":"room.c03_arrivals","modals":[{"id":"quests","isOpen":true,"activeTab":"Active"}]},"panels":{"advertisedPanels":["tacsim.quests"],"panelFeeds":{"tacsim.quests":{"active":[]}}}}}}""";
                        break;
                    case "get-text":
                        reply = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            result = new
                            {
                                generation = textGeneration,
                                connection_generation = 42,
                                lines = waitCompleted ? new[] { "PORT WATCH ARRIVALS", "[Quests]" } : new[] { "LOADING..." },
                                text = waitCompleted ? "PORT WATCH ARRIVALS\n[Quests]" : "LOADING...",
                                alternate_screen = true
                            }
                        });
                        break;
                    case "inspect":
                        reply = """{"ok":true,"result":{"pane":7,"connection_generation":42,"cols":160,"rows":50,"pixel_width":1440,"pixel_height":900,"dpi":144,"alternate_screen":true}}""";
                        break;
                    case "screenshot":
                        reply = BuildMockScreenshotReply(req.GetProperty("path").GetString()!);
                        break;
                    default:
                        reply = $$"""{"ok":false,"error":"unexpected verb {{verb}}"}""";
                        break;
                }
                await sw.WriteLineAsync(reply);
            }
        });

        try
        {
            var store = new SessionStore(sessionDir, "Wait Test");
            var inst = new W11TermInstance(Environment.ProcessId, pipePath);
            var pane = new W11TermSession(
                Pid: Environment.ProcessId, Id: 7, WindowId: 1, TabId: 2,
                Label: "ssh", Title: "Ceres Freeport", PaneName: "rustmush-tui", TabTitle: "MUSH",
                Cols: 160, Rows: 50, Visible: true, Active: true, ConnectionGeneration: 42, Status: "available");

            var waitSpec = W11TermTuiWaitSpec.FromString("/hud/roomId", "room.c03_arrivals", timeoutSeconds: 12, renderSettleMs: 120);
            var shot = await W11TermClient.CapturePaneOnInstanceAsync(
                store, inst, pane, region: null, enableOcr: false, waitForTui: waitSpec, ct: serverCts.Token);

            Assert.That(File.Exists(shot.FilePath), Is.True);
            Assert.That(shot.Meta.RoomId, Is.EqualTo("room.c03_arrivals"));
            Assert.That(shot.Meta.Location, Is.EqualTo("Port Watch Arrivals"));
            Assert.That(shot.Meta.OpenModals, Does.Contain("quests"));
            Assert.That(shot.Meta.ActiveTabs["quests"], Is.EqualTo("Active"));
            Assert.That(shot.Meta.Diagnostics.MemoryStatus, Does.Contain("SSH tui wait (/hud/roomId, 3 sample(s)"));

            lock (seenVerbs)
            {
                Assert.That(seenVerbs, Does.Contain("wait-for-rustmush-tui"));
                Assert.That(seenVerbs, Does.Contain("screenshot"));
                Assert.That(seenVerbs, Does.Not.Contain("rustmush-tui-snapshot"),
                    "Capture with wait-for-rustmush-tui must reuse the returned snapshot instead of opening a second SSH channel.");
            }
        }
        finally
        {
            serverCts.Cancel();
            try { await serverTask; } catch { }
            try { if (Directory.Exists(sessionDir)) Directory.Delete(sessionDir, recursive: true); } catch { }
        }
    }

    [Test]
    public async Task WebBridgeServer_ServesCorsPnaStatusBookmarkletAndCaptureCallback()
    {
        WebBridgeCapturePayload? received = null;
        using var bridge = new WebBridgeServer(
            preferredPort: 48910,
            getSessionName: () => "design-web-test",
            onCapture: (payload, _) =>
            {
                received = payload;
                return Task.FromResult(new WebBridgeCaptureResult(true, 14, "014_web_port-watch.png", "Web — Port Watch"));
            });

        Assert.That(bridge.IsListening, Is.True, bridge.StartupError);

        using var http = new HttpClient();

        // 0. Unauthenticated and untrusted-origin requests are rejected
        using (var unauthReq = new HttpRequestMessage(HttpMethod.Get, $"{bridge.BaseUrl}/api/status"))
        {
            using var resp = await http.SendAsync(unauthReq);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }
        using (var evilReq = new HttpRequestMessage(HttpMethod.Options, $"{bridge.BaseUrl}/api/web-capture"))
        {
            evilReq.Headers.Add("Origin", "https://evil.example");
            evilReq.Headers.Add("Access-Control-Request-Private-Network", "true");
            using var resp = await http.SendAsync(evilReq);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(resp.Headers.Contains("Access-Control-Allow-Origin"), Is.False);
            Assert.That(resp.Headers.Contains("Access-Control-Allow-Private-Network"), Is.False);
        }

        // 1. GET /api/status (authorized + allowed origin)
        using (var statusReq = new HttpRequestMessage(HttpMethod.Get, $"{bridge.BaseUrl}/api/status"))
        {
            statusReq.Headers.Add("Origin", "https://conclav.io");
            statusReq.Headers.Add("X-TacSim-Token", bridge.AuthToken);
            using var resp = await http.SendAsync(statusReq);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(resp.Headers.GetValues("Access-Control-Allow-Origin"), Does.Contain("https://conclav.io"));
            Assert.That(resp.Headers.GetValues("Access-Control-Allow-Private-Network"), Does.Contain("true"));

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("session").GetString(), Is.EqualTo("design-web-test"));
        }

        // 2. OPTIONS preflight with PNA on allowed origin
        using (var optReq = new HttpRequestMessage(HttpMethod.Options, $"{bridge.BaseUrl}/api/web-capture"))
        {
            optReq.Headers.Add("Origin", "https://dev1.conclav.io");
            optReq.Headers.Add("Access-Control-Request-Private-Network", "true");
            using var resp = await http.SendAsync(optReq);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(resp.Headers.GetValues("Access-Control-Allow-Private-Network"), Does.Contain("true"));
            Assert.That(resp.Headers.GetValues("Access-Control-Allow-Methods"), Does.Contain("GET, POST, OPTIONS"));
        }

        // 3. GET /bookmarklet install page has NO CORS headers (local-only)
        using (var bmResp = await http.GetAsync(bridge.BookmarkletPageUrl))
        {
            Assert.That(bmResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(bmResp.Headers.Contains("Access-Control-Allow-Origin"), Is.False);
            string html = await bmResp.Content.ReadAsStringAsync();
            Assert.That(html, Does.Contain("javascript:(()=&gt;{"));
            Assert.That(html, Does.Contain("design-web-test"));
            Assert.That(html, Does.Contain(bridge.AuthToken));
        }

        // 4. POST /api/web-capture (requires X-TacSim-Token)
        string bodyJson = """
        {
          "pageTitle": "Ceres Freeport — Conclavio",
          "url": "https://conclav.io/play",
          "viewport": { "screenX": 0, "screenY": 0, "innerWidth": 1600, "innerHeight": 900, "outerWidth": 1600, "outerHeight": 980, "devicePixelRatio": 1.5 },
          "state": { "schemaVersion": 1, "hud": { "locationText": "Port Watch Arrivals" } },
          "domSummary": { "heading": "Port Watch Arrivals", "openDialogs": ["Trade"] }
        }
        """;
        using (var postReq = new HttpRequestMessage(HttpMethod.Post, $"{bridge.BaseUrl}/api/web-capture"))
        {
            postReq.Headers.Add("X-TacSim-Token", bridge.AuthToken);
            postReq.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
            using var postResp = await http.SendAsync(postReq);
            Assert.That(postResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var doc = JsonDocument.Parse(await postResp.Content.ReadAsStringAsync());
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("sequence").GetInt32(), Is.EqualTo(14));
            Assert.That(doc.RootElement.GetProperty("fileName").GetString(), Is.EqualTo("014_web_port-watch.png"));
        }

        Assert.That(received, Is.Not.Null);
        Assert.That(received!.PageTitle, Is.EqualTo("Ceres Freeport — Conclavio"));
        Assert.That(received.Viewport?.DevicePixelRatio, Is.EqualTo(1.5));
        Assert.That(received.DomSummary?.OpenDialogs, Does.Contain("Trade"));
        Assert.That(received.State.HasValue, Is.True);
    }

    [Test]
    public void WebBridgeServer_BookmarkletUriHasNoRawHashFragmentAndTargetsLoopback()
    {
        string uri = WebBridgeServer.BuildBookmarkletUri(47832, "deadbeef01234567");
        Assert.That(uri, Does.StartWith("javascript:"));
        Assert.That(uri, Does.Contain("http://127.0.0.1:47832/api/web-capture"));
        Assert.That(uri, Does.Contain("__tacsimShotSnapshot"));
        Assert.That(uri, Does.Contain("'X-TacSim-Token':'deadbeef01234567'"));
        Assert.That(uri, Does.Not.Contain("#"), "Bookmarklet URI must not contain literal '#' so Edge favorites never truncate it.");
    }

    [Test]
    public void CaptureRegion_ResolveForClient_HandlesTiny1pxWindowWithoutThrowing()
    {
        var region = CaptureRegion.FromClientRect(100, 100, 400, 300, 1600, 900);
        var tiny = region.ResolveForClient(1, 1, evenAlign: true);
        Assert.That(tiny.X, Is.EqualTo(0));
        Assert.That(tiny.Y, Is.EqualTo(0));
        Assert.That(tiny.Width, Is.EqualTo(1));
        Assert.That(tiny.Height, Is.EqualTo(1));
    }

    [Test]
    public void SessionStore_WriteIndexHtml_EscapesHtmlScriptBreakoutVariants()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"tacsim_xss_test_{Guid.NewGuid():N}");
        try
        {
            var store = new SessionStore(tmpDir, "XSS Test");
            store.RecordShot(new SessionShotEntry
            {
                Sequence = 1,
                FileName = "001_test.png",
                InferredTitle = "Test </script ><script>alert(1)</script>",
                Location = "Port <!-- breakout -->"
            });
            string html = File.ReadAllText(Path.Combine(tmpDir, "index.html"));
            Assert.That(html, Does.Not.Contain("</script ><script>"));
            Assert.That(html, Does.Contain("\\u003c/script \\u003e\\u003cscript\\u003e"));
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    [Test]
    public void ManualCaptureSource_ParsesAndPersistsThroughAppSettings()
    {
        Assert.That(WindowCapture.ParseManualCaptureSource("w11term"), Is.EqualTo(ManualCaptureSource.W11Term));
        Assert.That(WindowCapture.ParseManualCaptureSource("terminal"), Is.EqualTo(ManualCaptureSource.W11Term));
        Assert.That(WindowCapture.ParseManualCaptureSource("edge"), Is.EqualTo(ManualCaptureSource.Edge));
        Assert.That(WindowCapture.ParseManualCaptureSource("web"), Is.EqualTo(ManualCaptureSource.Edge));
        Assert.That(WindowCapture.ParseManualCaptureSource("auto"), Is.EqualTo(ManualCaptureSource.Auto));
        Assert.That(WindowCapture.ParseManualCaptureSource("unknown"), Is.EqualTo(ManualCaptureSource.Unity));

        var saved = new AppSettings { ManualCaptureSource = "W11Term", WebBridgePort = 47840 };
        var cloned = saved.Clone();
        Assert.That(cloned.ManualCaptureSource, Is.EqualTo("W11Term"));
        Assert.That(cloned.WebBridgePort, Is.EqualTo(47840));

        var overrides = new SettingsOverrides { ManualCaptureSource = "Edge", WebBridgePort = 47900 };
        var effective = overrides.ApplyTo(saved);
        Assert.That(effective.ManualCaptureSource, Is.EqualTo("Edge"));
        Assert.That(effective.WebBridgePort, Is.EqualTo(47900));
        Assert.That(saved.ManualCaptureSource, Is.EqualTo("W11Term"));
    }

    private static string BuildMockScreenshotReply(string path)
    {
        using (var bmp = new Bitmap(32, 24))
            bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        return JsonSerializer.Serialize(new
        {
            ok = true,
            result = new { pane = 7, generation = 42, path, width = 32, height = 24 }
        });
    }
}
