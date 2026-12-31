using System.Drawing;
using System.Drawing.Imaging;
using NUnit.Framework;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class ComparisonAndParityTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_compare_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void ComputeVisualDiff_IdenticalBitmaps_ReportsZeroChangeAndPerfectSimilarity()
    {
        using var bmpA = MakeSolidBitmap(128, 96, Color.FromArgb(20, 35, 55));
        using var bmpB = MakeSolidBitmap(128, 96, Color.FromArgb(20, 35, 55));

        using var diff = ShotComparisonEngine.ComputeVisualDiff(bmpA, bmpB, channelThreshold: 5, buildHeatmap: true);
        Assert.That(diff.SizeMismatch, Is.False);
        Assert.That(diff.ChangedPixels, Is.EqualTo(0));
        Assert.That(diff.ChangedPercent, Is.EqualTo(0.0));
        Assert.That(diff.SimilarityScore, Is.EqualTo(1.0));
        Assert.That(diff.ChangedRegions, Is.Empty);
        Assert.That(diff.HeatmapBitmap, Is.Not.Null);
        Assert.That(diff.HeatmapBitmap!.Width, Is.EqualTo(128));
    }

    [Test]
    public void ComputeVisualDiff_ModifiedRect_DetectsExactDeltaAndBoundingCluster()
    {
        using var bmpA = MakeSolidBitmap(160, 120, Color.FromArgb(16, 22, 34));
        using var bmpB = MakeSolidBitmap(160, 120, Color.FromArgb(16, 22, 34));
        using (var g = Graphics.FromImage(bmpB))
        using (var br = new SolidBrush(Color.FromArgb(245, 190, 40)))
            g.FillRectangle(br, 32, 32, 32, 32); // 1024 of 19200 pixels = 5.333%

        using var diff = ShotComparisonEngine.ComputeVisualDiff(bmpA, bmpB, channelThreshold: 10, buildHeatmap: true);
        Assert.That(diff.ChangedPixels, Is.EqualTo(1024));
        Assert.That(diff.ChangedPercent, Is.InRange(5.2, 5.5));
        Assert.That(diff.ChangedRegions, Has.Count.EqualTo(1));
        var box = diff.ChangedRegions[0];
        Assert.That(box.X, Is.InRange(0.15, 0.25));
        Assert.That(box.Y, Is.InRange(0.20, 0.35));
    }

    [Test]
    public void ComputeVisualDiff_MismatchedResolutions_FlagsSizeMismatchWithoutThrowing()
    {
        using var bmpA = MakeSolidBitmap(160, 90, Color.FromArgb(20, 40, 60));
        using var bmpB = MakeSolidBitmap(256, 108, Color.FromArgb(20, 40, 60));

        using var diff = ShotComparisonEngine.ComputeVisualDiff(bmpA, bmpB, channelThreshold: 10, buildHeatmap: true);
        Assert.That(diff.SizeMismatch, Is.True);
        Assert.That(diff.ComparedWidth, Is.EqualTo(160));
        Assert.That(diff.ComparedHeight, Is.EqualTo(90));
        Assert.That(diff.ChangedPixels, Is.EqualTo(0));
    }

    [Test]
    public void ComputeStateDiff_DetectsAddedRemovedChangedAndFiltersVolatileKeys()
    {
        var leftChunks = new Dictionary<string, PngTextChunk>
        {
            [PngChunkKeywords.Hud] = new(PngChunkKeywords.Hud,
                """{"locationText":"Port Watch","now_utc":100,"modals":[{"id":"trade","isOpen":true}]}""", false),
            [PngChunkKeywords.Panels] = new(PngChunkKeywords.Panels,
                """{"panelFeeds":{"weather":{"sky":"clear","temp":20},"old_feed":{"x":1}}}""", false)
        };
        var rightChunks = new Dictionary<string, PngTextChunk>
        {
            [PngChunkKeywords.Hud] = new(PngChunkKeywords.Hud,
                """{"locationText":"Trade Concourse","now_utc":999,"modals":[{"id":"trade","isOpen":true},{"id":"quests","isOpen":true}]}""", false),
            [PngChunkKeywords.Panels] = new(PngChunkKeywords.Panels,
                """{"panelFeeds":{"weather":{"sky":"storm","temp":20},"new_feed":{"y":2}}}""", false)
        };

        var diff = ShotComparisonEngine.ComputeStateDiff(leftChunks, rightChunks, ignoreVolatileTimestamps: true);
        Assert.That(diff.Entries.Any(e => e.Path.Contains("now_utc", StringComparison.OrdinalIgnoreCase)), Is.False);
        Assert.That(diff.Entries.Any(e => e.Chunk == PngChunkKeywords.Hud && e.Path == "locationText" && e.Kind == StateDiffKind.Changed), Is.True);
        Assert.That(diff.Entries.Any(e => e.Chunk == PngChunkKeywords.Panels && e.Path == "panelFeeds.weather.sky" && e.Kind == StateDiffKind.Changed), Is.True);
        Assert.That(diff.ModalsAdded, Does.Contain("quests"));
        Assert.That(diff.FeedsAdded, Does.Contain("new_feed"));
        Assert.That(diff.FeedsRemoved, Does.Contain("old_feed"));
        Assert.That(diff.FeedsChanged, Does.Contain("weather"));
    }

    [Test]
    public void MatchSessions_MatchesByScreenAndSizeThenScreenThenSlugAndKeepsUnmatched()
    {
        var left = new List<SessionShotEntry>
        {
            new() { Sequence = 1, FileName = "001_trade-exchange_1600x900.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Width = 1600, Height = 900 },
            new() { Sequence = 2, FileName = "002_map_1600x900.png", ActiveScreen = "nav-map", InferredTitle = "Nav Map", Width = 1600, Height = 900 },
            new() { Sequence = 3, FileName = "003_port-watch_welcome.png", InferredTitle = "Welcome", Width = 1600, Height = 900 },
            new() { Sequence = 4, FileName = "004_removed_screen.png", ActiveScreen = "old-screen", InferredTitle = "Old", Width = 1600, Height = 900 }
        };
        var right = new List<SessionShotEntry>
        {
            new() { Sequence = 1, FileName = "001_trade-exchange_1600x900.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Width = 1600, Height = 900 },
            new() { Sequence = 2, FileName = "002_map_2560x1080.png", ActiveScreen = "nav-map", InferredTitle = "Nav Map", Width = 2560, Height = 1080 },
            new() { Sequence = 3, FileName = "009_port-watch_welcome.png", InferredTitle = "Welcome", Width = 1600, Height = 900 },
            new() { Sequence = 4, FileName = "010_new_screen.png", ActiveScreen = "brand-new", InferredTitle = "New", Width = 1600, Height = 900 }
        };

        var pairs = ShotComparisonEngine.MatchSessions(_tempDir, left, _tempDir, right);
        Assert.That(pairs, Has.Count.EqualTo(5));
        Assert.That(pairs.Any(p => p.Kind == ShotMatchKind.ExactScreenAndSize && p.Left!.ActiveScreen == "trade-exchange"), Is.True);
        Assert.That(pairs.Any(p => p.Kind == ShotMatchKind.ScreenOnly && p.Left!.ActiveScreen == "nav-map" && p.Right!.Width == 2560), Is.True);
        Assert.That(pairs.Any(p => p.Kind == ShotMatchKind.SlugOrName && p.Left!.Sequence == 3 && p.Right!.Sequence == 3), Is.True);
        Assert.That(pairs.Any(p => p.Kind == ShotMatchKind.OnlyInA && p.Left!.ActiveScreen == "old-screen"), Is.True);
        Assert.That(pairs.Any(p => p.Kind == ShotMatchKind.OnlyInB && p.Right!.ActiveScreen == "brand-new"), Is.True);
    }

    [Test]
    public void BuildParityMatrix_AlignsUnityWebAndTerminalFeedsAndFlagsParityGaps()
    {
        string dirU = Path.Combine(_tempDir, "unity-sess");
        string dirW = Path.Combine(_tempDir, "web-sess");
        string dirT = Path.Combine(_tempDir, "term-sess");
        Directory.CreateDirectory(dirU);
        Directory.CreateDirectory(dirW);
        Directory.CreateDirectory(dirT);

        WriteShotPng(Path.Combine(dirU, "001_trade.png"),
            """{"advertisedPanels":["port.trade","tacsim.quests"],"panelFeeds":{"port.trade":{"bids":5,"credits":100,"unityOnly":true}}}""");
        WriteShotPng(Path.Combine(dirW, "001_trade.png"),
            """{"advertisedPanels":["port.trade","tacsim.quests"],"panelFeeds":{"port.trade":{"bids":5,"credits":100}}}""");
        WriteShotPng(Path.Combine(dirT, "001_trade.png"),
            """{"advertisedPanels":["port.trade"],"panelFeeds":{"port.trade":{"bids":5}}}""");

        var rows = ShotComparisonEngine.BuildParityMatrix(new[]
        {
            ("Unity", dirU, (IReadOnlyList<SessionShotEntry>)new[] { new SessionShotEntry { Sequence = 1, FileName = "001_trade.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Tags = ["catalog-unity"], Width = 1600, Height = 900 } }),
            ("Web", dirW, (IReadOnlyList<SessionShotEntry>)new[] { new SessionShotEntry { Sequence = 1, FileName = "001_trade.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Tags = ["catalog-web"], Width = 1600, Height = 1000 } }),
            ("Terminal", dirT, (IReadOnlyList<SessionShotEntry>)new[] { new SessionShotEntry { Sequence = 1, FileName = "001_trade.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Tags = ["catalog-terminal"], Width = 1600, Height = 1000 } })
        });

        Assert.That(rows, Has.Count.EqualTo(1));
        var row = rows[0];
        Assert.That(row.ScreenId, Is.EqualTo("trade-exchange"));
        Assert.That(row.ClientCount, Is.EqualTo(3));

        var feedRow = row.Fields.Single(f => f.Category == "Feed" && f.Key == "port.trade");
        Assert.That(feedRow.Status, Is.EqualTo(ClientParityStatus.FullParity));

        var bidsField = row.Fields.Single(f => f.Category == "Field" && f.Key == "port.trade.bids");
        Assert.That(bidsField.Status, Is.EqualTo(ClientParityStatus.FullParity));

        var creditsField = row.Fields.Single(f => f.Category == "Field" && f.Key == "port.trade.credits");
        Assert.That(creditsField.InUnity, Is.True);
        Assert.That(creditsField.InWeb, Is.True);
        Assert.That(creditsField.InTerminal, Is.False);
        Assert.That(creditsField.Status, Is.EqualTo(ClientParityStatus.Partial));

        var unityOnlyField = row.Fields.Single(f => f.Category == "Field" && f.Key == "port.trade.unityOnly");
        Assert.That(unityOnlyField.Status, Is.EqualTo(ClientParityStatus.SingleClient));
    }

    [Test]
    public void RunSessionComparisonReport_ComputesVisualAndStateCountsEndToEnd()
    {
        string dirA = Path.Combine(_tempDir, "sessA");
        string dirB = Path.Combine(_tempDir, "sessB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);

        WriteShotPng(Path.Combine(dirA, "001_trade.png"), """{"panelFeeds":{"port.trade":{"bids":5}}}""", Color.FromArgb(14, 20, 32));
        WriteShotPng(Path.Combine(dirB, "001_trade.png"), """{"panelFeeds":{"port.trade":{"bids":9}}}""", Color.FromArgb(80, 120, 200));

        var report = ShotComparisonEngine.RunSessionComparisonReport(
            "Before", dirA, new[] { new SessionShotEntry { Sequence = 1, FileName = "001_trade.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Width = 64, Height = 48 } },
            "After", dirB, new[] { new SessionShotEntry { Sequence = 1, FileName = "001_trade.png", ActiveScreen = "trade-exchange", InferredTitle = "Trade", Width = 64, Height = 48 } });

        Assert.That(report.MatchedPairs, Is.EqualTo(1));
        Assert.That(report.VisuallyChangedPairs, Is.EqualTo(1));
        Assert.That(report.StateChangedPairs, Is.EqualTo(1));
        Assert.That(report.Items[0].ChangedPercent, Is.GreaterThan(95.0));
        Assert.That(report.Items[0].StateDiffCount, Is.EqualTo(1));
    }

    private static Bitmap MakeSolidBitmap(int w, int h, Color color)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(color);
        return bmp;
    }

    private static void WriteShotPng(string path, string panelsJson, Color? fill = null)
    {
        using var bmp = MakeSolidBitmap(64, 48, fill ?? Color.FromArgb(14, 20, 32));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        byte[] raw = ms.ToArray();
        byte[] withChunks = PngMetadataCodec.InjectItxtChunks(raw, new[]
        {
            new PngTextChunk(PngChunkKeywords.Panels, panelsJson, Compressed: true)
        });
        File.WriteAllBytes(path, withChunks);
    }
}
