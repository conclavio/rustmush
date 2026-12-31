using System.Drawing;
using System.Drawing.Imaging;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class MockupGhostOverlayTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_mockup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void MockupStore_AttachesLooksUpComputesDiffAndRemovesSafely()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "sess"), "Mockup Test");
        var shot = new SessionShotEntry
        {
            Sequence = 1,
            FileName = "001_bridge_sheet-pilot.png",
            InferredTitle = "Bridge — Pilot Sheet",
            ActiveScreen = "sheet-pilot",
            Width = 160,
            Height = 90
        };

        string currentPath = Path.Combine(store.OutputDirectory, shot.FileName);
        string srcMockup = Path.Combine(_tempDir, "figma_sheet_pilot.png");
        SaveSolidPng(currentPath, 160, 90, Color.FromArgb(18, 26, 40), Color.FromArgb(78, 168, 255));
        SaveSolidPng(srcMockup, 320, 180, Color.FromArgb(18, 26, 40), Color.FromArgb(247, 185, 85));

        store.RecordShot(shot);

        var att = MockupStore.AttachMockup(store, shot, srcMockup);
        Assert.That(att.ScreenKey, Is.EqualTo("sheet-pilot"));
        Assert.That(att.FileName, Does.EndWith(".png"));

        string? resolved = MockupStore.TryGetMockupPath(store.OutputDirectory, shot);
        Assert.That(resolved, Is.Not.Null);
        Assert.That(File.Exists(resolved!), Is.True);

        // Diff works cleanly even when target mockup has different resolution (320x180 vs 160x90)
        using (var curBmp = new Bitmap(currentPath))
        using (var mockBmp = new Bitmap(resolved!))
        using (var diff = MockupStore.ComputeTargetDiff(curBmp, mockBmp))
        {
            Assert.That(diff.Heatmap.Width, Is.EqualTo(160));
            Assert.That(diff.Heatmap.Height, Is.EqualTo(90));
            Assert.That(diff.ChangedPercent, Is.GreaterThan(5.0));
            Assert.That(diff.SimilarityScore, Is.InRange(0.0, 1.0));
        }

        Assert.That(MockupStore.RemoveMockup(store, shot), Is.True);
        Assert.That(MockupStore.TryGetMockupPath(store.OutputDirectory, shot), Is.Null);
        Assert.That(File.Exists(resolved!), Is.False);
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void LiveGhostOverlayForm_SetsClickThroughLayeredNoActivateStylesAndClampsOpacity()
    {
        string mockupPng = Path.Combine(_tempDir, "ghost_mockup.png");
        SaveSolidPng(mockupPng, 200, 120, Color.FromArgb(14, 21, 33), Color.FromArgb(58, 210, 159));

        using var ghost = new LiveGhostOverlayForm(mockupPng, ManualCaptureSource.Unity, initialOpacity: 0.99);
        Assert.That(ghost.Opacity, Is.EqualTo(0.85).Within(0.001));
        ghost.SetGhostOpacity(0.01);
        Assert.That(ghost.Opacity, Is.EqualTo(0.10).Within(0.001));

        var cpProp = typeof(Control).GetProperty("CreateParams", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var cp = (CreateParams)cpProp.GetValue(ghost)!;
        Assert.That((cp.ExStyle & LiveGhostOverlayForm.WS_EX_TRANSPARENT) != 0, Is.True, "Ghost window must be click-through (WS_EX_TRANSPARENT).");
        Assert.That((cp.ExStyle & LiveGhostOverlayForm.WS_EX_LAYERED) != 0, Is.True, "Ghost window must be layered (WS_EX_LAYERED).");
        Assert.That((cp.ExStyle & LiveGhostOverlayForm.WS_EX_NOACTIVATE) != 0, Is.True, "Ghost window must never steal focus (WS_EX_NOACTIVATE).");
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void PreviewCanvasPanel_AndMockupTrackDialog_RenderOnionSkinSwipeAndDiffCleanly()
    {
        var mgr = new SessionManager(_tempDir);
        var store = mgr.CreateSession("Current Build");
        string shotPath = Path.Combine(store.OutputDirectory, "001_hud.png");
        string mockupSrc = Path.Combine(_tempDir, "target_hud.png");
        SaveSolidPng(shotPath, 240, 140, Color.FromArgb(18, 26, 40), Color.FromArgb(78, 168, 255));
        SaveSolidPng(mockupSrc, 240, 140, Color.FromArgb(18, 26, 40), Color.FromArgb(242, 100, 100));

        var entry = new SessionShotEntry
        {
            Sequence = 1,
            FileName = "001_hud.png",
            InferredTitle = "HUD",
            ActiveScreen = "hud-main",
            Width = 240,
            Height = 140
        };
        store.RecordShot(entry);
        MockupStore.AttachMockup(store, entry, mockupSrc);

        using var canvas = new PreviewCanvasPanel { Size = new Size(320, 200) };
        canvas.SetScreenshot(new Bitmap(shotPath), null, null);
        canvas.SetTargetMockup(new Bitmap(mockupSrc));
        Assert.That(canvas.HasTargetMockup, Is.True);

        foreach (var mode in new[] { MockupOverlayMode.OnionSkin, MockupOverlayMode.SwipeSplit, MockupOverlayMode.DiffHeatmap, MockupOverlayMode.Off })
        {
            canvas.MockupMode = mode;
            using var rendered = new Bitmap(320, 200);
            canvas.DrawToBitmap(rendered, new Rectangle(0, 0, 320, 200));
        }

        using var dlg = new MockupTrackDialog(mgr, store, entry);
        dlg.CreateControl();
        dlg.ClientSize = new Size(DarkTheme.S(dlg, 1420), DarkTheme.S(dlg, 860));
        dlg.PerformLayout();
        var topBar = dlg.Controls.OfType<DarkTheme.WrappingFlowPanel>().Single();
        Assert.That(topBar.Height, Is.InRange(DarkTheme.S(dlg, 36), DarkTheme.S(dlg, 96)));
    }

    private static void SaveSolidPng(string path, int w, int h, Color bg, Color accent)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(bg);
            using var br = new SolidBrush(accent);
            g.FillRectangle(br, w / 4, h / 4, w / 2, h / 2);
        }
        bmp.Save(path, ImageFormat.Png);
    }
}
