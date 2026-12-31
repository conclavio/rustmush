using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Audit;
using TacSimShot.Compare;
using TacSimShot.Export;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class AdversarialReview2547To2553Tests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_adv_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void Dialogs_ShowAndLoadWithoutSplitterCrashOnUnselectedTabs()
    {
        var mgr = new SessionManager(_tempDir);
        var store = mgr.CreateSession("Splitter Load Test");
        SavePngShot(store, 1, "001_bridge.png", "bridge", 200, 120, Color.FromArgb(14, 21, 33));

        // Previously StyleDnaDialog & InfoArchDialog threw InvalidOperationException in Load
        // when setting SplitterDistance on unselected TabPages (tokSplit / hotSplit).
        using (var styleDlg = new StyleDnaDialog(store))
        {
            styleDlg.Show();
            Application.DoEvents();
            styleDlg.Close();
        }

        using (var iaDlg = new InfoArchDialog(store, [1]))
        {
            iaDlg.Show();
            Application.DoEvents();
            iaDlg.Close();
        }

        using (var flowDlg = new FlowGraphDialog(store, repoRootPath: null))
        {
            flowDlg.Show();
            Application.DoEvents();
            flowDlg.Close();
        }

        using (var aspectDlg = new AspectMatrixDialog(mgr, Path.GetFileName(store.OutputDirectory)))
        {
            aspectDlg.Show();
            Application.DoEvents();
            aspectDlg.Close();
        }

        using (var burnDlg = new BurndownDialog(mgr, store, repoRootPath: null))
        {
            burnDlg.Show();
            Application.DoEvents();
            burnDlg.Close();
        }
    }

    [Test]
    public void SessionSecurity_ReservesMockupsEnforcesContainmentAndSanitizesPaths()
    {
        var mgr = new SessionManager(_tempDir);
        var rootStore = new SessionStore(_tempDir, "Root Legacy");
        SavePngShot(rootStore, 1, "001_arrivals.png", "arrivals", 160, 90, Color.FromArgb(18, 26, 40));

        string mockupSrc = Path.Combine(_tempDir, "target.png");
        SaveSolidPng(mockupSrc, 160, 90, Color.FromArgb(58, 210, 159));
        MockupStore.AttachMockup(rootStore, rootStore.Manifest.Shots[0], mockupSrc);

        // RB-02: <Root>\mockups\ must NOT be treated as a real session
        var sessions = mgr.ListSessions();
        Assert.That(sessions.Any(s => s.FolderName.Equals(MockupStore.MockupsFolderName, StringComparison.OrdinalIgnoreCase)), Is.False);

        // RC-02 / RD-02: FindSession must reject traversal and rooted paths
        Assert.That(mgr.FindSession("..\\"), Is.Null);
        Assert.That(mgr.FindSession(Path.GetTempPath()), Is.Null);
        Assert.That(mgr.FindSession("mockups"), Is.Null);

        // RC-02: PinBaseline handles trailing backslash and LoadPinnedBaseline rejects {} & traversal
        var subStore = new SessionStore(Path.Combine(_tempDir, "before") + Path.DirectorySeparatorChar, "Before");
        var pin = RedesignBurndownEngine.PinBaseline(_tempDir, subStore);
        Assert.That(pin.SessionFolder, Is.EqualTo("before"));

        File.WriteAllText(Path.Combine(_tempDir, RedesignBurndownEngine.BaselineFileName), "{}");
        Assert.That(RedesignBurndownEngine.LoadPinnedBaseline(_tempDir), Is.Null);

        File.WriteAllText(Path.Combine(_tempDir, RedesignBurndownEngine.BaselineFileName), "{\"sessionFolder\":\"..\\\\..\\\\Windows\"}");
        Assert.That(RedesignBurndownEngine.LoadPinnedBaseline(_tempDir), Is.Null);

        // RD-01: LoadManifest strips unsafe PosterFileName and MetadataSidecarFileName
        var craftedDir = Path.Combine(_tempDir, "crafted");
        Directory.CreateDirectory(craftedDir);
        File.WriteAllText(Path.Combine(craftedDir, "manifest.json"), """
        {
          "schemaVersion": 1,
          "sessionName": "Crafted",
          "shots": [
            {
              "sequence": 1,
              "fileName": "001_clip.mp4",
              "mediaKind": "video",
              "posterFileName": "https://evil.example/track.png",
              "metadataSidecarFileName": "..\\..\\secret.json"
            }
          ]
        }
        """);
        var readMan = SessionStore.TryReadManifestReadOnly(craftedDir);
        Assert.That(readMan, Is.Not.Null);
        Assert.That(readMan!.Shots[0].PosterFileName, Is.Null);
        Assert.That(readMan.Shots[0].MetadataSidecarFileName, Is.Null);

        // RC-01: SanitizeFileStem neutralizes traversal and empty resolution-only activeScreen
        Assert.That(AspectRatioMatrixEngine.SanitizeFileStem("x\\..\\..\\outside"), Does.Not.Contain(".."));
        Assert.That(AspectRatioMatrixEngine.SanitizeFileStem("x\\..\\..\\outside"), Does.Not.Contain("\\"));
        var emptyKey = AspectRatioMatrixEngine.NormalizeScreenKey(new SessionShotEntry
        {
            Sequence = 3,
            FileName = "003_1600x900.png",
            ActiveScreen = "1600x900"
        });
        Assert.That(string.IsNullOrWhiteSpace(emptyKey), Is.False);
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void PreviewCanvasPanel_SwipeSplitHoverWithoutClickDoesNotDragDivider()
    {
        using var canvas = new PreviewCanvasPanel { Size = new Size(400, 240) };
        var img = new Bitmap(200, 120, PixelFormat.Format32bppArgb);
        var mock = new Bitmap(200, 120, PixelFormat.Format32bppArgb);
        canvas.SetScreenshot(img, null, null);
        canvas.SetTargetMockup(mock);
        canvas.MockupMode = MockupOverlayMode.SwipeSplit;
        canvas.MockupSwipeRatio = 0.50f;

        var onMove = typeof(Control).GetMethod("OnMouseMove", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        onMove.Invoke(canvas, [new MouseEventArgs(MouseButtons.None, 0, 120, 120, 0)]);
        onMove.Invoke(canvas, [new MouseEventArgs(MouseButtons.None, 0, 310, 120, 0)]);

        Assert.That(canvas.MockupSwipeRatio, Is.EqualTo(0.50f).Within(0.001f));
    }

    [Test]
    public void StyleDnaAnalyzer_SanitizesCodeGenAndClassifiesNearWhiteAndDeepNavyNeutrals()
    {
        // RA-04: DarkTheme.Text #E8EFFA & deep navy #050C1C must not misclassify as Blue/Cyan Accents
        Assert.That(StyleDnaAnalyzer.ClassifyColorFamily(232, 239, 250), Is.EqualTo("Text & Highlights"));
        Assert.That(StyleDnaAnalyzer.ClassifyColorFamily(5, 12, 28), Is.EqualTo("Dark Surfaces"));
        Assert.That(StyleDnaAnalyzer.ClassifyColorFamily(160, 210, 40), Is.EqualTo("Green / Success"));

        // RA-03: SessionName comment breakout neutralized in Unity C# and CSS
        var report = new StyleDnaReport(
            SessionName: "UI */ body{color:red} /*\nstatic class Evil {}\u2028//",
            AnalyzedAtUtc: "2026-12-31T00:00:00Z",
            TotalShots: 1,
            OverallScore: 90,
            PaletteScore: 90,
            TypographyScore: 90,
            ChromeScore: 90,
            TotalDistinctSwatches: 1,
            DriftingFamilyCount: 0,
            PaletteFamilies:
            [
                new PaletteFamilySummary("Dark Surfaces", "", 1, false, 1.0,
                    [new PaletteSwatchCluster("#0E1522", 14, 21, 34, "Dark Surfaces", "panel-surface", 1.0, 1, 1, ["hud"])])
            ],
            Typography: new TypographyAuditSummary(0, 0, 0, 0, 0, 0, false, 100, [], [], [new("Body", 14, 14, 14, 1, 1, 1.0)]),
            Chrome: new ChromeBudgetSummary(1, 0, 0, 0, 0.25, 0.25, 0.25, 0.0, 100, []),
            Findings: []);

        string cs = StyleDnaAnalyzer.BuildUnityThemeStub(report);
        Assert.That(cs, Does.Not.Contain("\nstatic class Evil"));
        Assert.That(cs, Does.Contain("TokenPrimary")); // empty TokenPrefix safely handled

        string css = StyleDnaAnalyzer.BuildCssVariables(report);
        Assert.That(css, Does.Not.Contain("*/ body{color:red}"));
    }

    [Test]
    public void MockupStore_AvoidsSlugCollisionsAndReservedWindowsDeviceNames()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "mock_col"), "Mockup Collision");
        var shotA = SavePngShot(store, 1, "001_port_dot.png", "port.trade", 160, 90, Color.FromArgb(14, 21, 33));
        var shotB = SavePngShot(store, 2, "002_port_slash.png", "port/trade", 160, 90, Color.FromArgb(14, 21, 33));
        var shotCon = SavePngShot(store, 3, "003_con.png", "con", 160, 90, Color.FromArgb(14, 21, 33));

        string srcA = Path.Combine(_tempDir, "a.png");
        string srcB = Path.Combine(_tempDir, "b.png");
        SaveSolidPng(srcA, 80, 45, Color.Red);
        SaveSolidPng(srcB, 80, 45, Color.Lime);

        var attA = MockupStore.AttachMockup(store, shotA, srcA);
        var attB = MockupStore.AttachMockup(store, shotB, srcB);
        var attCon = MockupStore.AttachMockup(store, shotCon, srcA);

        Assert.That(attA.FileName, Is.Not.EqualTo(attB.FileName));
        Assert.That(attCon.FileName, Does.StartWith("con-"));
        Assert.That(attCon.FileName, Is.Not.EqualTo("con.png"));

        Assert.That(MockupStore.RemoveMockup(store, shotB), Is.True);
        string? pathA = MockupStore.TryGetMockupPath(store.OutputDirectory, shotA);
        Assert.That(pathA, Is.Not.Null);
        Assert.That(File.Exists(pathA!), Is.True);
    }

    [Test]
    public void GlobalSearch_NegatedSessionAndFilterShotsForBriefWorkAccurately()
    {
        var mgr = new SessionManager(_tempDir);
        var alpha = mgr.CreateSession("Alpha Sweep");
        var beta = mgr.CreateSession("Beta Sweep");
        SavePngShot(alpha, 1, "001_hud_1600x900.png", "hud", 160, 90, Color.FromArgb(14, 21, 33));
        SavePngShot(beta, 1, "001_trade_1600x900.png", "trade", 160, 90, Color.FromArgb(14, 21, 33));
        SavePngShot(beta, 2, "002_map_2560x1080.png", "map", 160, 90, Color.FromArgb(14, 21, 33));
        SavePngShot(beta, 10, "010_comms_1600x900.png", "comms", 160, 90, Color.FromArgb(14, 21, 33));

        // RB-09: -session:Alpha must return Beta's shots, not 0 hits
        var res = GlobalSessionSearch.SearchAllSessions(mgr, "-session:Alpha");
        Assert.That(res.Hits.Count, Is.EqualTo(3));
        Assert.That(res.Hits.All(h => h.SessionName == "Beta Sweep"), Is.True);

        // RB-10: --screens 1,2 must NOT match shot #10 (010_comms_1600x900.png) via substring "1"
        var filtered = Program.FilterShotsForBrief(beta.Manifest.Shots, "1,2");
        Assert.That(filtered.Select(s => s.Sequence).ToList(), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void InfoArchAnalyzer_DetectsPercentageDuplicatesAndDeduplicatesFormattedCredits()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "ia_fix"), "IA Fixes");
        var panels = new PanelsChunk
        {
            PanelFeeds = new Dictionary<string, JsonNode?>
            {
                ["tacsim.ship"] = new JsonObject
                {
                    ["credits"] = 14798.15,
                    ["shortCode"] = "Sol", // 3-char string should not inflate unrendered
                    ["fuelPct"] = 85        // 2-digit number should not inflate unrendered
                }
            }
        };
        var vision = new VisionChunk
        {
            ImageWidth = 320,
            ImageHeight = 180,
            OcrLines =
            [
                new OcrLineInfo { Text = "CREDITS 14,798.15cr | HULL 85%", Zone = "TopLeft", PixelBounds = new PixelRect { X = 10, Y = 10, Width = 140, Height = 14 }, NormalizedBounds = new NormalizedRect { X = 0.03, Y = 0.05, Width = 0.43, Height = 0.08 } },
                new OcrLineInfo { Text = "Available 14,798.15cr | Hull 85%", Zone = "CenterModal", PixelBounds = new PixelRect { X = 90, Y = 70, Width = 140, Height = 14 }, NormalizedBounds = new NormalizedRect { X = 0.28, Y = 0.39, Width = 0.43, Height = 0.08 } }
            ]
        };

        SaveAnnotatedShot(store, 1, "001_sheet.png", "sheet", 320, 180, panels, vision, null);
        var rep = InfoArchAnalyzer.AnalyzeSession(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots);
        var scr = rep.Screens.Single();

        // RB-12: short 3-char string & 2-digit int are not counted as impossible-to-match unrendered fields
        Assert.That(scr.UnrenderedFields, Is.Empty);
        // RB-14: "85%" is detected as duplicated across zones, and 14798.15 / 14,798.15cr is NOT double-counted
        Assert.That(scr.DuplicatedValues.Any(d => d.Value.Contains("85%")), Is.True);
        int creditDupCount = scr.DuplicatedValues.Count(d => d.Value.Contains("14798.15") || d.Value.Contains("14,798.15"));
        Assert.That(creditDupCount, Is.EqualTo(1));
    }

    [Test]
    public void BurndownGate_FailsOnMissingApprovedPngAndSeverityEscalation()
    {
        var baseStore = new SessionStore(Path.Combine(_tempDir, "base_gate"), "Base");
        var curStore = new SessionStore(Path.Combine(_tempDir, "cur_gate"), "Current");

        var baseShot = SavePngShot(baseStore, 1, "001_trade.png", "trade", 160, 90, Color.FromArgb(14, 21, 33));
        baseStore.UpdateShotsTriageAndTags([baseShot.Sequence], setTriageStatus: true, triageStatus: "Approved", addTag: null, removeTag: null);

        var curShot = SavePngShot(curStore, 1, "001_trade.png", "trade", 160, 90, Color.FromArgb(14, 21, 33));
        // Delete current PNG on disk to simulate corrupt/missing approved image
        File.Delete(Path.Combine(curStore.OutputDirectory, curShot.FileName));

        var report = RedesignBurndownEngine.EvaluateAgainstBaseline(baseStore, curStore);
        Assert.That(report.GatePassed, Is.False);
        Assert.That(report.Regressions.Any(r => r.RuleId == "ApprovedImageUnreadable"), Is.True);
    }

    [Test]
    public void ShowcaseAndAspectMatrix_BoundExtremeDimensionsAndCatchTopClip()
    {
        // RC-06: Extreme tall narrow input must not OOM or exceed GIF 65535 limit
        string aPath = Path.Combine(_tempDir, "tall_a.png");
        string bPath = Path.Combine(_tempDir, "tall_b.png");
        string gifPath = Path.Combine(_tempDir, "out", "tall.gif");
        SaveSolidPng(aPath, 40, 1200, Color.FromArgb(14, 21, 33));
        SaveSolidPng(bPath, 40, 1200, Color.FromArgb(58, 210, 159));

        int frames = ShowcaseGenerator.ExportBeforeAfterWipeGif(aPath, bPath, gifPath, sweepSteps: 4);
        Assert.That(frames, Is.GreaterThanOrEqualTo(6));
        Assert.That(File.Exists(gifPath), Is.True);

        // RC-08: Top-edge clipping & ignoring zero-rect bounds on ultrawide
        var store = new SessionStore(Path.Combine(_tempDir, "aspect_fix"), "Aspect Fix");
        var vision1600 = new VisionChunk
        {
            ImageWidth = 1600,
            ImageHeight = 900,
            OcrLines =
            [
                new OcrLineInfo
                {
                    Text = "TOP CLIPPED HEADER",
                    PixelBounds = new PixelRect { X = 100, Y = 0, Width = 200, Height = 16 },
                    NormalizedBounds = new NormalizedRect { X = 0.06, Y = 0.0, Width = 0.125, Height = 0.02 }
                }
            ]
        };
        var vision219 = new VisionChunk
        {
            ImageWidth = 2560,
            ImageHeight = 1080,
            DetectedUiRegions =
            [
                new DetectedPanelBox { RegionKind = "Empty", NormalizedBounds = new NormalizedRect { X = 0, Y = 0, Width = 0, Height = 0 } }
            ]
        };
        SaveAnnotatedShot(store, 1, "001_hud_1600x900.png", "hud", 1600, 900, null, vision1600, null);
        SaveAnnotatedShot(store, 2, "002_hud_2560x1080.png", "hud", 2560, 1080, null, vision219, null);

        var matrix = AspectRatioMatrixEngine.BuildMatrix([(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots)]);
        var row = matrix.Rows.Single();
        Assert.That(row.Slot1600x900!.ClippedOcrCount, Is.EqualTo(1));
        Assert.That(row.Slot2560x1080!.OutsideSafeZoneRegionCount, Is.EqualTo(0));
    }

    [Test]
    public void OfflineReviewAppAndFlowGraph_EmitStringEnumsMaskRedactionsAndSanitizeMermaid()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "review_fix"), "Review Fix");
        var ann = new AnnotationsChunk
        {
            Items =
            [
                new CanvasAnnotation { Id = "p1", Kind = AnnotationKind.Pin, Number = 1, Severity = AnnotationSeverity.Bug, Label = "Overlap", X = 0.2, Y = 0.2 },
                new CanvasAnnotation { Id = "r1", Kind = AnnotationKind.Redact, Severity = AnnotationSeverity.Clutter, Label = "Secret", X = 0.1, Y = 0.1, X2 = 0.4, Y2 = 0.3 }
            ]
        };
        SaveAnnotatedShot(store, 1, "001_arrivals.png", "station-walk", 160, 90, null, null, ann, roomId: "room.arrivals", location: "Port %% | <Bad> `Desk`");
        SaveAnnotatedShot(store, 2, "002_exchange.png", "station-walk", 160, 90, null, null, null, roomId: "room.exchange", location: "Exchange");

        // RD-05: Streaming reader returns only requested keywords
        string pngPath = Path.Combine(store.OutputDirectory, "001_arrivals.png");
        var streamed = PngMetadataCodec.ReadTextChunksStreaming(pngPath, new HashSet<string> { PngChunkKeywords.Annotations });
        Assert.That(streamed.ContainsKey(PngChunkKeywords.Annotations), Is.True);
        Assert.That(streamed.ContainsKey(PngChunkKeywords.Meta), Is.False);

        // RD-03 & RD-11 & RD-12: String enum serialization, redaction overlay, relative mediaBasePath
        string html = OfflineReviewAppBuilder.BuildOfflineReviewHtml(store.Manifest, store.OutputDirectory, mediaBasePath: "../review_fix");
        Assert.That(html, Does.Contain("\"kind\":\"Redact\""));
        Assert.That(html, Does.Contain("\"severity\":\"Bug\""));
        Assert.That(html, Does.Contain("appendRedactionMasks"));
        Assert.That(html, Does.Contain("\"../review_fix\""));
        Assert.That(html, Does.Contain("parsePngItxtChunks"));

        // RD-04 & RD-10: Distinct rooms on same ActiveScreen produce 2 nodes & sanitized Mermaid
        var graph = NavigationFlowAnalyzer.Analyze(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots);
        Assert.That(graph.NodeCount, Is.EqualTo(2));
        string mermaid = NavigationFlowAnalyzer.ToMermaidFlowchart(graph);
        Assert.That(mermaid, Does.Not.Contain("%%"));
        Assert.That(mermaid, Does.Not.Contain("<Bad>"));
        Assert.That(mermaid, Does.Not.Contain("`Desk`"));
    }

    private static SessionShotEntry SavePngShot(SessionStore store, int seq, string file, string screen, int w, int h, Color bg)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(bg);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        var entry = new SessionShotEntry
        {
            Sequence = seq,
            FileName = file,
            InferredTitle = screen,
            ActiveScreen = screen,
            Width = w,
            Height = h
        };
        store.SaveShot(entry, ms.ToArray());
        return entry;
    }

    private static void SaveAnnotatedShot(
        SessionStore store,
        int seq,
        string file,
        string screen,
        int w,
        int h,
        PanelsChunk? panels,
        VisionChunk? vision,
        AnnotationsChunk? annotations,
        string? roomId = null,
        string? location = null)
    {
        using var bmp = new Bitmap(Math.Min(w, 320), Math.Min(h, 180), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(14, 21, 33));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var chunks = new List<PngTextChunk>();
        if (panels != null) chunks.Add(new(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), true));
        if (vision != null) chunks.Add(new(PngChunkKeywords.Vision, JsonSerializer.Serialize(vision, TacSimJsonOptions.Compact), true));
        if (annotations != null) chunks.Add(new(PngChunkKeywords.Annotations, JsonSerializer.Serialize(annotations, TacSimJsonOptions.Compact), true));
        byte[] png = chunks.Count > 0 ? PngMetadataCodec.InjectItxtChunks(ms.ToArray(), chunks) : ms.ToArray();

        store.SaveShot(new SessionShotEntry
        {
            Sequence = seq,
            FileName = file,
            InferredTitle = location ?? screen,
            ActiveScreen = screen,
            RoomId = roomId,
            Location = location ?? screen,
            Width = w,
            Height = h
        }, png);
    }

    private static void SaveSolidPng(string path, int w, int h, Color bg)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(bg);
        bmp.Save(path, ImageFormat.Png);
    }
}
