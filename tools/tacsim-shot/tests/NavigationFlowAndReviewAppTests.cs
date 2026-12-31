using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Export;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class NavigationFlowAndReviewAppTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_flow_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void NavigationFlowAnalyzer_InfersEdgesDetectsDeepModalChainAndExportsMermaid()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "flow_sess"), "Tutorial Flow");

        // Gameplay -> Modal 1 -> Modal 1 Tab 2 -> Modal 2 -> Modal 3 (depth 4 chain!) -> Dead-end modal
        SaveFlowShot(store, 1, "001_arrivals.png", "station-walk", "Port Watch", "room.arrivals", [], new());
        SaveFlowShot(store, 2, "002_sheet.png", "sheet-pilot", "Port Watch", "room.arrivals", ["character_sheet"], new() { ["character_sheet"] = "Pilot" });
        SaveFlowShot(store, 3, "003_sheet_ship.png", "sheet-ship", "Port Watch", "room.arrivals", ["character_sheet"], new() { ["character_sheet"] = "Ship" });
        SaveFlowShot(store, 4, "004_trade.png", "trade-exchange", "Port Watch", "room.arrivals", ["trade"], new());
        SaveFlowShot(store, 5, "005_order.png", "trade-order", "Port Watch", "room.arrivals", ["trade_order"], new());

        var graph = NavigationFlowAnalyzer.Analyze(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots);
        Assert.That(graph.NodeCount, Is.EqualTo(5));
        Assert.That(graph.EdgeCount, Is.EqualTo(4));
        Assert.That(graph.MaxModalChainDepth, Is.GreaterThanOrEqualTo(4));
        Assert.That(graph.DeadEndCount, Is.GreaterThanOrEqualTo(1));
        Assert.That(graph.Diagnostics.Any(d => d.RuleId == "DeepModalChain"), Is.True);
        Assert.That(graph.Diagnostics.Any(d => d.RuleId == "DeadEndScreen"), Is.True);

        string mermaid = NavigationFlowAnalyzer.ToMermaidFlowchart(graph);
        Assert.That(mermaid, Does.StartWith("flowchart LR"));
        Assert.That(mermaid, Does.Contain("-->|\""));
        Assert.That(mermaid, Does.Contain("character_sheet [Pilot]"));
        Assert.That(mermaid, Does.Contain("classDef modal"));
    }

    [Test]
    public void OfflineReviewAppBuilder_GeneratesSingleFileInteractiveAppWithHotspotsPanelsFlowSwipeAndXssEscaping()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "review_sess"), "Review </script><script>alert(1)</script>");

        var ann = new AnnotationsChunk
        {
            Items = [new CanvasAnnotation { Id = "p1", Kind = AnnotationKind.Pin, Number = 1, Severity = AnnotationSeverity.Clutter, Label = "Trim header", Note = "Use compact pill", X = 0.2, Y = 0.1 }]
        };
        var panels = new PanelsChunk
        {
            PanelFeeds = new Dictionary<string, JsonNode?>
            {
                ["tacsim.quests"] = new JsonObject { ["activeTitle"] = "First Papers </script>" }
            }
        };

        SaveFlowShot(store, 1, "001_arrivals.png", "station-walk", "Port Watch", "room.arrivals", [], new(), ann, panels);
        SaveFlowShot(store, 2, "002_trade.png", "trade-exchange", "Exchange", "room.exchange", ["trade"], new());

        string indexHtml = File.ReadAllText(store.IndexHtmlPath);
        Assert.That(indexHtml, Does.Contain("id=\"flowSvg\""));
        Assert.That(indexHtml, Does.Contain("id=\"swipeRange\""));
        Assert.That(indexHtml, Does.Contain("id=\"jsonSearch\""));
        Assert.That(indexHtml, Does.Contain("Trim header"));
        Assert.That(indexHtml, Does.Contain("tacsim.quests"));
        Assert.That(indexHtml, Does.Not.Contain("</script><script>alert(1)"));
        Assert.That(indexHtml, Does.Contain("\\u003c/script\\u003e"));
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void FlowGraphDialog_TopBarHasCompactHeight()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "flow_ui"), "Flow UI");
        using var dlg = new FlowGraphDialog(store, repoRootPath: null);
        dlg.CreateControl();
        dlg.ClientSize = new Size(DarkTheme.S(dlg, 1240), DarkTheme.S(dlg, 800));
        dlg.PerformLayout();

        var topBar = dlg.Controls.OfType<DarkTheme.WrappingFlowPanel>().Single();
        Assert.That(topBar.Height, Is.InRange(DarkTheme.S(dlg, 36), DarkTheme.S(dlg, 90)));
    }

    private static void SaveFlowShot(
        SessionStore store,
        int seq,
        string file,
        string screen,
        string location,
        string roomId,
        List<string> modals,
        Dictionary<string, string> tabs,
        AnnotationsChunk? annotations = null,
        PanelsChunk? panels = null)
    {
        using var bmp = new Bitmap(160, 90, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(18, 26, 40));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var chunks = new List<PngTextChunk>();
        if (annotations != null)
            chunks.Add(new(PngChunkKeywords.Annotations, JsonSerializer.Serialize(annotations, TacSimJsonOptions.Compact), Compressed: true));
        if (panels != null)
            chunks.Add(new(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), Compressed: true));

        byte[] png = chunks.Count > 0 ? PngMetadataCodec.InjectItxtChunks(ms.ToArray(), chunks) : ms.ToArray();
        store.SaveShot(new SessionShotEntry
        {
            Sequence = seq,
            FileName = file,
            InferredTitle = location,
            ActiveScreen = screen,
            Location = location,
            RoomId = roomId,
            OpenModals = modals,
            ActiveTabs = tabs,
            PanelFeedKeys = panels?.FeedKeys() ?? [],
            Width = 160,
            Height = 90
        }, png);
    }
}
