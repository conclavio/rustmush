using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Audit;
using TacSimShot.Export;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class BurndownAndShowcaseTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_burndown_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void RedesignBurndownEngine_PinsBaselineComputesDeltasAndFlagsApprovedRegressions()
    {
        var mgr = new SessionManager(_tempDir);
        var baseStore = mgr.CreateSession("Before Redesign");
        var curStore = mgr.CreateSession("After Redesign");

        // Baseline: 1 Approved screen (bridge, feed tacsim.ship) + 1 NeedsRedesign screen (trade)
        SaveShot(baseStore, 1, "001_bridge.png", "bridge", "Approved", ["tacsim.ship", "tacsim.helm"], Color.FromArgb(18, 26, 40), 0.30);
        SaveShot(baseStore, 2, "002_trade.png", "trade", "NeedsRedesign", ["port.trade"], Color.FromArgb(18, 26, 40), 0.72);

        // Pin baseline
        var pin = RedesignBurndownEngine.PinBaseline(_tempDir, baseStore, "Pre-redesign sweep");
        var loadedPin = RedesignBurndownEngine.LoadPinnedBaseline(_tempDir);
        Assert.That(loadedPin, Is.Not.Null);
        Assert.That(loadedPin!.SessionFolder, Is.EqualTo(pin.SessionFolder));

        // Current: bridge (Approved in baseline) regresses visually AND drops tacsim.helm feed!
        // trade improved (now Approved, low chrome coverage 0.35!)
        SaveShot(curStore, 1, "001_bridge.png", "bridge", "Approved", ["tacsim.ship"], Color.FromArgb(190, 40, 40), 0.32);
        SaveShot(curStore, 2, "002_trade.png", "trade", "Approved", ["port.trade"], Color.FromArgb(20, 32, 48), 0.35);

        var report = RedesignBurndownEngine.EvaluateAgainstBaseline(baseStore, curStore);
        Assert.That(report.Baseline.ApprovedCount, Is.EqualTo(1));
        Assert.That(report.Current.ApprovedCount, Is.EqualTo(2));
        Assert.That(report.ApprovedRatio, Is.EqualTo(1.0));
        Assert.That(report.GatePassed, Is.False);
        Assert.That(report.Regressions.Any(r => r.RuleId == "ApprovedPixelDrift"), Is.True);
        Assert.That(report.Regressions.Any(r => r.RuleId == "ApprovedFeedDropped"), Is.True);

        string md = RedesignBurndownEngine.FormatMarkdownSummary(report);
        Assert.That(md, Does.Contain("Redesign Burndown"));
        Assert.That(md, Does.Contain("FAILED"));
        Assert.That(md, Does.Contain("ApprovedPixelDrift"));
    }

    [Test]
    public void ShowcaseGenerator_RendersBeforeAfterPngAndLoopingWipeRevealGif()
    {
        string pathA = Path.Combine(_tempDir, "before.png");
        string pathB = Path.Combine(_tempDir, "after.png");
        SaveSimplePng(pathA, 320, 180, Color.FromArgb(40, 20, 20), Color.FromArgb(242, 100, 100));
        SaveSimplePng(pathB, 320, 180, Color.FromArgb(18, 26, 40), Color.FromArgb(58, 210, 159));

        using (var comp = ShowcaseGenerator.RenderBeforeAfterCompositePng(pathA, pathB, "Trade Desk Redesign", maxPanelWidth: 400))
        {
            Assert.That(comp.Width, Is.GreaterThan(640));
            Assert.That(comp.Height, Is.GreaterThan(220));
        }

        string gifPath = Path.Combine(_tempDir, "wipe.gif");
        int frames = ShowcaseGenerator.ExportBeforeAfterWipeGif(pathA, pathB, gifPath, "Trade Desk", width: 320, sweepSteps: 6);
        Assert.That(frames, Is.EqualTo(12));
        Assert.That(File.Exists(gifPath), Is.True);
        byte[] bytes = File.ReadAllBytes(gifPath);
        Assert.That(Encoding.ASCII.GetString(bytes, 0, 6), Is.EqualTo("GIF89a"));
        Assert.That(bytes.Length, Is.GreaterThan(500));
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void BurndownDialog_TopBarHasCompactHeight()
    {
        var mgr = new SessionManager(_tempDir);
        var store = mgr.CreateSession("Burndown UI");
        using var dlg = new BurndownDialog(mgr, store, repoRootPath: null);
        dlg.CreateControl();
        dlg.ClientSize = new Size(DarkTheme.S(dlg, 1180), DarkTheme.S(dlg, 780));
        dlg.PerformLayout();

        var topBar = dlg.Controls.OfType<DarkTheme.WrappingFlowPanel>().Single();
        Assert.That(topBar.Height, Is.InRange(DarkTheme.S(dlg, 36), DarkTheme.S(dlg, 96)));
    }

    private static void SaveShot(SessionStore store, int seq, string file, string screen, string triage, List<string> feeds, Color bg, double coverage)
    {
        using var bmp = new Bitmap(200, 120, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(bg);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        var vis = new VisionChunk { ImageWidth = 200, ImageHeight = 120, UiCoverageRatio = coverage };
        byte[] png = PngMetadataCodec.InjectItxtChunks(ms.ToArray(),
            [new PngTextChunk(PngChunkKeywords.Vision, JsonSerializer.Serialize(vis, TacSimJsonOptions.Compact), Compressed: true)]);

        store.SaveShot(new SessionShotEntry
        {
            Sequence = seq,
            FileName = file,
            InferredTitle = screen,
            ActiveScreen = screen,
            TriageStatus = triage,
            PanelFeedKeys = feeds,
            Width = 200,
            Height = 120
        }, png);
    }

    private static void SaveSimplePng(string path, int w, int h, Color bg, Color box)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(bg);
            using var br = new SolidBrush(box);
            g.FillRectangle(br, 24, 24, w - 48, h - 48);
        }
        bmp.Save(path, ImageFormat.Png);
    }
}
