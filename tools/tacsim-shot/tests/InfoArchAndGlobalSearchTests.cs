using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Audit;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class InfoArchAndGlobalSearchTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_ia_search_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void InfoArchAnalyzer_DetectsCrossZoneDuplicates_UnrenderedFields_AndOverload()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "ia_session"), "IA Session");

        // Build an overloaded screen where "Vesta Spindle 80" and "14,798.15cr" repeat across 3 HUD zones,
        // and server sends unrendered fields ("insuranceRate", "dockingPermitDays") not found in OCR.
        var ocrLines = new List<OcrLineInfo>
        {
            MakeOcr("VESTA SPINDLE 80 — BRIDGE", "TopBar", 0.02, 0.02),
            MakeOcr("Vesta Spindle 80 · Fuel 80/80t · 14,798.15cr", "LeftRail", 0.02, 0.16),
            MakeOcr("Pilot Dossier — Vesta Spindle 80", "CenterModal", 0.32, 0.24),
            MakeOcr("Available Credits: 14,798.15cr", "CenterModal", 0.32, 0.42),
            MakeOcr("Active Route: Ceres Freeport", "RightRail", 0.78, 0.22)
        };
        // Push OCR lines past overload threshold (45+) with numeric readouts
        for (int i = 0; i < 44; i++)
            ocrLines.Add(MakeOcr($"Telemetry Stat {i}: {100 + i} km/s", "CenterModal", 0.35, 0.30 + (i % 10) * 0.04));

        var hud = new HudChunk
        {
            LocationText = "VESTA SPINDLE 80 [Dray-P]",
            ActiveHullRef = "Vesta Spindle 80",
            ShipAndClockText = "04:00 IC | Vesta Spindle 80 | Ceres Freeport",
            QuickActionSlots = ["Ship Deck", "Sailing Plan", "Depart / Undock"],
            Modals = [new ModalSnapshot { Id = "character_sheet", DisplayName = "Pilot Dossier", IsOpen = true, ActiveTab = "Pilot" }]
        };

        var panels = new PanelsChunk
        {
            PanelFeeds = new Dictionary<string, JsonNode?>
            {
                ["tacsim.ship"] = new JsonObject
                {
                    ["hullName"] = "Vesta Spindle 80",
                    ["credits"] = 14798.15,
                    ["homePort"] = "Ceres Freeport",
                    ["insuranceRate"] = "Premium Hull Waiver",
                    ["dockingPermitDays"] = 145
                }
            }
        };

        var vision = new VisionChunk
        {
            ImageWidth = 320,
            ImageHeight = 180,
            OcrAvailable = true,
            UiCoverageRatio = 0.74,
            HasVisualModalOverlay = true,
            OcrLines = ocrLines
        };

        byte[] png = CreateAnnotatedShotPng(320, 180, hud, panels, vision,
            new AnnotationsChunk
            {
                Items = [new CanvasAnnotation { Id = "p1", Kind = AnnotationKind.Pin, Number = 1, Severity = AnnotationSeverity.Clutter, Label = "Duplicate credits readout", Note = "Remove from side rail when modal open" }]
            });

        store.SaveShot(new SessionShotEntry
        {
            Sequence = 1,
            FileName = "001_bridge_sheet-pilot.png",
            InferredTitle = "Vesta Spindle 80 — Pilot Dossier",
            ActiveScreen = "sheet-pilot",
            Location = "Vesta Spindle 80",
            RoomId = "bridge",
            Stage = "Space Helm",
            OpenModals = ["character_sheet"],
            ActiveTabs = new Dictionary<string, string> { ["character_sheet"] = "Pilot" },
            PanelFeedKeys = ["tacsim.ship"],
            DesignNote = "Too many numbers visible simultaneously.",
            Width = 320,
            Height = 180
        }, png);

        var sessionReport = InfoArchAnalyzer.AnalyzeSession(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots);
        Assert.That(sessionReport.TotalShots, Is.EqualTo(1));
        Assert.That(sessionReport.OverloadedScreenCount, Is.EqualTo(1));
        Assert.That(sessionReport.ScreensWithDuplicatesCount, Is.EqualTo(1));

        var scr = sessionReport.Screens[0];
        Assert.That(scr.IsOverloaded, Is.True);
        Assert.That(scr.DuplicatedValues.Any(d => d.Value.Contains("Vesta Spindle 80", StringComparison.OrdinalIgnoreCase) && d.Zones.Count >= 3), Is.True,
            "Ship name appearing in TopBar, LeftRail, and CenterModal should be flagged as 3-zone duplicate.");
        Assert.That(scr.DuplicatedValues.Any(d => d.Value.Contains("14798.15", StringComparison.OrdinalIgnoreCase) || d.Value.Contains("14,798.15", StringComparison.OrdinalIgnoreCase)), Is.True,
            "Credits repeated in LeftRail and CenterModal should be flagged.");

        Assert.That(scr.RenderedFields.Any(f => f.FieldPath == "hullName"), Is.True);
        Assert.That(scr.RenderedFields.Any(f => f.FieldPath == "credits"), Is.True);
        Assert.That(scr.UnrenderedFields.Any(f => f.FieldPath == "insuranceRate"), Is.True);
        Assert.That(scr.UnrenderedFields.Any(f => f.FieldPath == "dockingPermitDays"), Is.True);
        Assert.That(scr.DataSurfacingRatio, Is.InRange(0.4, 0.8));

        // Verify 1-click Redesign Brief Generator includes data contract, duplicates, redlines, and parity targets
        string brief = InfoArchAnalyzer.BuildRedesignBrief(store, store.Manifest.Shots);
        Assert.That(brief, Does.Contain("# UI Redesign Brief"));
        Assert.That(brief, Does.Contain("Duplicate credits readout"));
        Assert.That(brief, Does.Contain("insuranceRate"));
        Assert.That(brief, Does.Contain("1600×900"));
        Assert.That(brief, Does.Contain("2560×1080"));
        Assert.That(brief, Does.Contain("2560×1440"));
        Assert.That(brief, Does.Contain("3-Client Parity"));
        Assert.That(brief, Does.Contain("Ship Deck"));
    }

    [Test]
    public void GlobalSessionSearch_QueriesAcrossMultipleSessionsByPrefixFreeTextNegationAndAuditRules()
    {
        var mgr = new SessionManager(_tempDir);
        var sUnity = mgr.CreateSession("Unity Sweep", "Main 3D sweep");
        var sTerm = mgr.CreateSession("Terminal Pass", "w11term TUI sweep");

        // Unity shot #1: trade modal, port.trade feed, NeedsRedesign, high gameplay coverage, OCR text
        var unityPanels = new PanelsChunk
        {
            PanelFeeds = new Dictionary<string, JsonNode?>
            {
                ["port.trade"] = new JsonObject { ["commodity"] = "Refined Titanium" }
            }
        };
        var unityVision = new VisionChunk
        {
            ImageWidth = 320,
            ImageHeight = 180,
            OcrAvailable = true,
            UiCoverageRatio = 0.78, // triggers ExcessiveUiCoverage when no modal (we'll put a separate shot for rule test!)
            OcrLines = [MakeOcr("Ceres Commodity Exchange — Titanium", "CenterModal", 0.25, 0.30)]
        };
        byte[] uPng1 = CreateAnnotatedShotPng(320, 180,
            new HudChunk { LocationText = "Ceres Exchange", Modals = [new ModalSnapshot { Id = "trade", IsOpen = true }] },
            unityPanels, unityVision, null);
        sUnity.SaveShot(new SessionShotEntry
        {
            Sequence = 1,
            FileName = "001_exchange_trade.png",
            InferredTitle = "Ceres Exchange — Trade Desk",
            ActiveScreen = "trade-exchange",
            Location = "Ceres Exchange",
            RoomId = "room.exchange",
            OpenModals = ["trade"],
            PanelFeedKeys = ["port.trade"],
            TriageStatus = "NeedsRedesign",
            DesignNote = "Split buy/sell columns cleanly",
            Width = 320,
            Height = 180
        }, uPng1);

        // Unity shot #2: Approved gameplay screen exceeding UI coverage budget (triggers ExcessiveUiCoverage rule)
        var unityVision2 = new VisionChunk
        {
            ImageWidth = 320,
            ImageHeight = 180,
            OcrAvailable = true,
            UiCoverageRatio = 0.74,
            OcrLines = [MakeOcr("Port Watch Arrivals", "TopBar", 0.02, 0.02)]
        };
        byte[] uPng2 = CreateAnnotatedShotPng(320, 180, new HudChunk { LocationText = "Port Watch" }, new PanelsChunk(), unityVision2, null);
        sUnity.SaveShot(new SessionShotEntry
        {
            Sequence = 2,
            FileName = "002_arrivals.png",
            InferredTitle = "Port Watch Arrivals",
            ActiveScreen = "station-walk",
            Location = "Port Watch",
            RoomId = "room.c03_arrivals",
            TriageStatus = "Approved",
            Width = 320,
            Height = 180
        }, uPng2);

        // Terminal shot #1 in second session
        var termVision = new VisionChunk
        {
            ImageWidth = 320,
            ImageHeight = 180,
            OcrAvailable = true,
            UiCoverageRatio = 0.90,
            OcrLines = [MakeOcr("MUSH TUI — Quests Journal", "TopBar", 0.02, 0.02)]
        };
        byte[] tPng = CreateAnnotatedShotPng(320, 180, new HudChunk { LocationText = "Quests" }, new PanelsChunk(), termVision, null);
        sTerm.SaveShot(new SessionShotEntry
        {
            Sequence = 1,
            FileName = "001_w11term_quests.png",
            InferredTitle = "w11term — Quests",
            ActiveScreen = "quests-tui",
            Tags = ["w11term", "terminal", "tui"],
            PanelFeedKeys = ["tacsim.quests"],
            TriageStatus = "Bug",
            Width = 320,
            Height = 180
        }, tPng);

        // 1. Combined structured query across sessions
        var r1 = GlobalSessionSearch.SearchAllSessions(mgr, "feed:port.trade modal:trade triage:NeedsRedesign");
        Assert.That(r1.SessionsScanned, Is.EqualTo(2));
        Assert.That(r1.Hits, Has.Count.EqualTo(1));
        Assert.That(r1.Hits[0].SessionName, Is.EqualTo("Unity Sweep"));
        Assert.That(r1.Hits[0].Shot.Sequence, Is.EqualTo(1));

        // 2. Quoted OCR phrase search across all sessions
        var r2 = GlobalSessionSearch.SearchAllSessions(mgr, "ocr:\"Quests Journal\" client:terminal");
        Assert.That(r2.Hits, Has.Count.EqualTo(1));
        Assert.That(r2.Hits[0].SessionName, Is.EqualTo("Terminal Pass"));
        Assert.That(r2.Hits[0].ClientKind, Is.EqualTo("terminal"));

        // 3. Negated filter excludes Approved shots
        var r3 = GlobalSessionSearch.SearchAllSessions(mgr, "session:Unity -triage:Approved");
        Assert.That(r3.Hits, Has.Count.EqualTo(1));
        Assert.That(r3.Hits[0].Shot.Sequence, Is.EqualTo(1));

        // 4. QA audit rule: search finds ExcessiveUiCoverage shot automatically
        var r4 = GlobalSessionSearch.SearchAllSessions(mgr, "rule:ExcessiveUiCoverage");
        Assert.That(r4.Hits, Has.Count.EqualTo(1));
        Assert.That(r4.Hits[0].Shot.Sequence, Is.EqualTo(2));
        Assert.That(r4.Hits[0].MatchedReasons, Does.Contain("rule:ExcessiveUiCoverage"));

        // 5. Bare free-text search matches OCR / notes across both sessions
        var r5 = GlobalSessionSearch.SearchAllSessions(mgr, "\"buy/sell\"");
        Assert.That(r5.Hits, Has.Count.EqualTo(1));
        Assert.That(r5.Hits[0].MatchedReasons, Does.Contain("note"));
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void InfoArchDialog_AndGlobalSearchDialog_LayoutHeadersWithoutVerticalGap()
    {
        var mgr = new SessionManager(_tempDir);
        var store = mgr.CreateSession("Layout Check");

        using (var iaDlg = new InfoArchDialog(store))
        {
            iaDlg.CreateControl();
            iaDlg.ClientSize = new Size(DarkTheme.S(iaDlg, 1300), DarkTheme.S(iaDlg, 840));
            iaDlg.PerformLayout();
            var header = iaDlg.Controls.OfType<DarkTheme.AutoHeightPanel>().Single();
            Assert.That(header.Height, Is.InRange(DarkTheme.S(iaDlg, 40), DarkTheme.S(iaDlg, 80)),
                $"InfoArchDialog header should be a compact single bar, got {header.Height}px.");
        }

        using (var searchDlg = new GlobalSearchDialog(mgr, repoRootPath: null))
        {
            searchDlg.CreateControl();
            searchDlg.ClientSize = new Size(DarkTheme.S(searchDlg, 1180), DarkTheme.S(searchDlg, 740));
            searchDlg.PerformLayout();
            var topHost = searchDlg.Controls.OfType<DarkTheme.AutoHeightPanel>().Single();
            Assert.That(topHost.Height, Is.InRange(DarkTheme.S(searchDlg, 70), DarkTheme.S(searchDlg, 180)),
                $"GlobalSearchDialog top bar should stay compact, got {topHost.Height}px.");
        }
    }

    private static OcrLineInfo MakeOcr(string text, string zone, double nx, double ny) => new()
    {
        Text = text,
        Zone = zone,
        PixelBounds = new PixelRect { X = (int)(nx * 320), Y = (int)(ny * 180), Width = 140, Height = 14 },
        NormalizedBounds = new NormalizedRect { X = nx, Y = ny, Width = 0.42, Height = 0.08 }
    };

    private static byte[] CreateAnnotatedShotPng(
        int w, int h,
        HudChunk hud,
        PanelsChunk panels,
        VisionChunk vision,
        AnnotationsChunk? annotations)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(Color.FromArgb(18, 26, 40));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var chunks = new List<PngTextChunk>
        {
            new(PngChunkKeywords.Hud, JsonSerializer.Serialize(hud, TacSimJsonOptions.Compact), Compressed: true),
            new(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), Compressed: true),
            new(PngChunkKeywords.Vision, JsonSerializer.Serialize(vision, TacSimJsonOptions.Compact), Compressed: true)
        };
        if (annotations != null)
            chunks.Add(new(PngChunkKeywords.Annotations, JsonSerializer.Serialize(annotations, TacSimJsonOptions.Compact), Compressed: true));

        return PngMetadataCodec.InjectItxtChunks(ms.ToArray(), chunks);
    }
}
