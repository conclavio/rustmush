using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class AspectRatioMatrixTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_aspect_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void AspectRatioMatrixEngine_Computes16x9SafeZoneAndFlagsResponsiveRegressions()
    {
        var (minX, maxX) = AspectRatioMatrixEngine.Compute16x9SafeZoneX(2560, 1080);
        Assert.That(minX, Is.EqualTo(0.125).Within(0.002));
        Assert.That(maxX, Is.EqualTo(0.875).Within(0.002));
        Assert.That(AspectRatioMatrixEngine.Compute16x9SafeZoneX(1600, 900), Is.EqualTo((0.0, 1.0)));

        var mgr = new SessionManager(_tempDir);
        var store = mgr.CreateSession("Multi-Res Sweep");

        // 1600x900: clipped OCR text, tiny 9px text, and bloated HUD coverage (0.58 vs 0.34 at QHD)
        var vis1600 = new VisionChunk
        {
            ImageWidth = 1600,
            ImageHeight = 900,
            OcrAvailable = true,
            UiCoverageRatio = 0.58,
            OcrLines =
            [
                new OcrLineInfo { Text = "Clipped Title Text", PixelBounds = new PixelRect { X = 1520, Y = 10, Width = 80, Height = 16 }, NormalizedBounds = new NormalizedRect { X = 0.95, Y = 0.01, Width = 0.05, Height = 0.02 } },
                new OcrLineInfo { Text = "Tiny Micro Label", PixelBounds = new PixelRect { X = 20, Y = 100, Width = 80, Height = 9 }, NormalizedBounds = new NormalizedRect { X = 0.02, Y = 0.11, Width = 0.05, Height = 0.01 } }
            ]
        };
        SaveResShot(store, 1, "001_trade-exchange_1600x900.png", "trade-exchange", 1600, 900, vis1600);

        // 2560x1080 (21:9): panel stranded in left wing outside 16:9 safe zone + overstretched modal (0.86 width)
        var vis219 = new VisionChunk
        {
            ImageWidth = 2560,
            ImageHeight = 1080,
            OcrAvailable = true,
            UiCoverageRatio = 0.42,
            EstimatedModalBounds = new NormalizedRect { X = 0.07, Y = 0.15, Width = 0.86, Height = 0.70 },
            DetectedUiRegions =
            [
                new DetectedPanelBox { RegionKind = "LeftWingWidget", NormalizedBounds = new NormalizedRect { X = 0.01, Y = 0.10, Width = 0.09, Height = 0.30 } }
            ]
        };
        SaveResShot(store, 2, "002_trade-exchange_2560x1080.png", "trade-exchange", 2560, 1080, vis219);

        // 2560x1440 (QHD): clean baseline
        var vis2560 = new VisionChunk
        {
            ImageWidth = 2560,
            ImageHeight = 1440,
            OcrAvailable = true,
            UiCoverageRatio = 0.34,
            OcrLines =
            [
                new OcrLineInfo { Text = "Clean Title Text", PixelBounds = new PixelRect { X = 40, Y = 20, Width = 180, Height = 20 }, NormalizedBounds = new NormalizedRect { X = 0.02, Y = 0.02, Width = 0.07, Height = 0.014 } }
            ]
        };
        SaveResShot(store, 3, "003_trade-exchange_2560x1440.png", "trade-exchange", 2560, 1440, vis2560);

        var report = AspectRatioMatrixEngine.BuildMatrix([(store.Manifest.SessionName, store.OutputDirectory, store.Manifest.Shots)]);
        Assert.That(report.TotalScreens, Is.EqualTo(1));
        Assert.That(report.CompleteThreeTargetScreens, Is.EqualTo(1));

        var row = report.Rows[0];
        Assert.That(row.HasAllThreeTargets, Is.True);
        var rules = row.Findings.Select(f => f.RuleId).ToList();
        Assert.That(rules, Does.Contain("EdgeClippedAtLowRes"));
        Assert.That(rules, Does.Contain("TinyTextAtLowRes"));
        Assert.That(rules, Does.Contain("LowResChromeBloat"));
        Assert.That(rules, Does.Contain("UltrawidePanelDetachment"));
        Assert.That(rules, Does.Contain("UltrawideModalOverstretch"));

        using var triptych = AspectRatioMatrixEngine.RenderTriptychPng(row, drawUltrawideSafeZone: true);
        Assert.That(triptych.Width, Is.EqualTo(1860));
        Assert.That(triptych.Height, Is.GreaterThan(400));
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void AspectMatrixDialog_TopBarHasCompactHeight()
    {
        var mgr = new SessionManager(_tempDir);
        mgr.CreateSession("Empty");
        using var dlg = new AspectMatrixDialog(mgr);
        dlg.CreateControl();
        dlg.ClientSize = new Size(DarkTheme.S(dlg, 1420), DarkTheme.S(dlg, 860));
        dlg.PerformLayout();

        var topBar = dlg.Controls.OfType<DarkTheme.WrappingFlowPanel>().Single();
        Assert.That(topBar.Height, Is.InRange(DarkTheme.S(dlg, 36), DarkTheme.S(dlg, 90)));
    }

    private static void SaveResShot(SessionStore store, int seq, string file, string screen, int w, int h, VisionChunk vision)
    {
        // Keep test PNG small on disk (160x90) while embedding full logical resolution in manifest + vision chunk
        int bmpW = w == 2560 && h == 1080 ? 256 : 160;
        int bmpH = w == 2560 && h == 1080 ? 108 : 90;
        using var bmp = new Bitmap(bmpW, bmpH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(18, 26, 40));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        byte[] png = PngMetadataCodec.InjectItxtChunks(ms.ToArray(),
            [new PngTextChunk(PngChunkKeywords.Vision, JsonSerializer.Serialize(vision, TacSimJsonOptions.Compact), Compressed: true)]);

        store.SaveShot(new SessionShotEntry
        {
            Sequence = seq,
            FileName = file,
            InferredTitle = $"Trade Exchange ({w}x{h})",
            ActiveScreen = screen,
            Width = w,
            Height = h
        }, png);
    }
}
