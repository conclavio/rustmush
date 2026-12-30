using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Naming;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class RegionClipboardVideoTests
{
    private static byte[] MakeTestPng(int width, int height, Color fill)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(fill);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    [Test]
    public void CaptureRegion_ResolvesExactNormalizedAndEvenAlignedBounds()
    {
        var region = CaptureRegion.FromClientRect(101, 51, 641, 361, 2560, 1440);
        Assert.That(region.FormatBadge(), Is.EqualTo("641×361"));

        // Exact match on same client size
        var exact = region.ResolveForClient(2560, 1440, evenAlign: false);
        Assert.That(exact.X, Is.EqualTo(101));
        Assert.That(exact.Y, Is.EqualTo(51));
        Assert.That(exact.Width, Is.EqualTo(641));
        Assert.That(exact.Height, Is.EqualTo(361));

        // Even-aligned for H.264 MP4 encoding
        var even = region.ResolveForClient(2560, 1440, evenAlign: true);
        Assert.That(even.Width % 2, Is.EqualTo(0));
        Assert.That(even.Height % 2, Is.EqualTo(0));
        Assert.That(even.Width, Is.EqualTo(640));
        Assert.That(even.Height, Is.EqualTo(360));

        // Proportional scaling when client window resizes to 1280x720
        var scaled = region.ResolveForClient(1280, 720, evenAlign: true);
        Assert.That(scaled.X, Is.InRange(49, 52));
        Assert.That(scaled.Y, Is.InRange(24, 27));
        Assert.That(scaled.Width % 2, Is.EqualTo(0));
        Assert.That(scaled.Height % 2, Is.EqualTo(0));
        Assert.That(scaled.Width, Is.InRange(318, 322));
        Assert.That(scaled.Height, Is.InRange(178, 182));
    }

    [Test]
    public void RegionSelector_NormalizeRect_HandlesAllDragDirections()
    {
        var r1 = RegionSelectorForm.NormalizeRect(new Point(100, 50), new Point(400, 300));
        var r2 = RegionSelectorForm.NormalizeRect(new Point(400, 300), new Point(100, 50));
        var r3 = RegionSelectorForm.NormalizeRect(new Point(400, 50), new Point(100, 300));

        Assert.That(r1, Is.EqualTo(new Rectangle(100, 50, 300, 250)));
        Assert.That(r2, Is.EqualTo(r1));
        Assert.That(r3, Is.EqualTo(r1));
    }

    [Test]
    public void ScreenshotNamer_GeneratesRegionAndVideoFilenamesAndTags()
    {
        var hud = new HudChunk
        {
            LocationText = "PORT WATCH ARRIVALS [FLOOR 1]",
            StageLabel = "Station Walk",
            RoomId = "room.c03_arrivals",
            IsArrivalWelcomeVisible = true
        };
        var region = CaptureRegion.FromClientRect(40, 20, 640, 360, 2560, 1440);

        var regionShot = ScreenshotNamer.Infer(4, hud, null, region, isVideo: false);
        Assert.That(regionShot.FileName, Is.EqualTo("004_port-watch-arrivals_welcome-tour_region.png"));
        Assert.That(regionShot.HumanTitle, Does.Contain("640×360"));
        Assert.That(regionShot.Tags, Contains.Item("region"));

        var fullVideo = ScreenshotNamer.Infer(5, hud, null, region: null, isVideo: true);
        Assert.That(fullVideo.FileName, Is.EqualTo("005_port-watch-arrivals_welcome-tour.mp4"));
        Assert.That(fullVideo.HumanTitle, Does.EndWith("[Video]"));
        Assert.That(fullVideo.Tags, Contains.Item("video"));

        var regionVideo = ScreenshotNamer.Infer(6, hud, null, region, isVideo: true);
        Assert.That(regionVideo.FileName, Is.EqualTo("006_port-watch-arrivals_welcome-tour_region.mp4"));
        Assert.That(regionVideo.Tags, Contains.Item("video"));
        Assert.That(regionVideo.Tags, Contains.Item("region"));
    }

    [Test]
    public void MediaFoundationVideoWriter_EncodesValidMp4HeaderAndFrames()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_mf_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        string mp4Path = Path.Combine(tmpDir, "clip.mp4");
        try
        {
            const int w = 320, h = 180, fps = 24;
            long durHns = 10_000_000L / fps;
            byte[] frame = new byte[w * h * 4];

            using (var writer = new MediaFoundationVideoWriter(mp4Path, w, h, fps))
            {
                for (int i = 0; i < 10; i++)
                {
                    byte blue = (byte)(30 + i * 20);
                    for (int p = 0; p < frame.Length; p += 4)
                    {
                        frame[p] = blue;
                        frame[p + 1] = 80;
                        frame[p + 2] = 160;
                        frame[p + 3] = 255;
                    }
                    writer.WriteFrameBgra(frame, i * durHns, durHns);
                }
                writer.Finish();
                Assert.That(writer.FramesWritten, Is.EqualTo(10));
            }

            Assert.That(File.Exists(mp4Path), Is.True);
            byte[] bytes = File.ReadAllBytes(mp4Path);
            Assert.That(bytes.Length, Is.GreaterThan(1024));
            // Standard ISO Base Media File Format signature: 'ftyp' box at offset 4
            Assert.That(Encoding.ASCII.GetString(bytes, 4, 4), Is.EqualTo("ftyp"));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void SessionStore_SaveVideoAnnotationAndUndo_ManagesMp4PosterAndSidecar()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_vid_store_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var store = new SessionStore(tmpDir, "video-session");
            int seq = store.ReserveNextSequence();
            Assert.That(seq, Is.EqualTo(1));

            // Produce a tiny real MP4 temp file
            string tempMp4 = Path.Combine(tmpDir, ".recording_test.mp4.tmp");
            using (var w = new MediaFoundationVideoWriter(tempMp4, 160, 90, 24))
            {
                var px = new byte[160 * 90 * 4];
                w.WriteFrameBgra(px, 0, 416_666);
                w.WriteFrameBgra(px, 416_666, 416_666);
                w.Finish();
            }

            var region = CaptureRegion.FromClientRect(10, 10, 160, 90, 1280, 720);
            var meta = new MetaChunk
            {
                Sequence = seq,
                FileName = "001_arrivals_region.mp4",
                MediaKind = "video",
                InferredTitle = "Arrivals (160×90) [Video]",
                Location = "PORT WATCH ARRIVALS",
                CaptureRegion = region,
                Video = new VideoCaptureInfo { DurationSeconds = 1.5, FrameCount = 2, TargetFps = 24, AverageFps = 24 }
            };
            var sidecar = new VideoMetadataSidecar { Meta = meta, Hud = new HudChunk { LocationText = "PORT WATCH ARRIVALS" } };
            var entry = new SessionShotEntry
            {
                Sequence = seq,
                FileName = meta.FileName,
                MediaKind = "video",
                InferredTitle = meta.InferredTitle,
                Location = meta.Location,
                Width = 160,
                Height = 90,
                CaptureRegion = region,
                DurationSeconds = 1.5,
                FrameCount = 2,
                AverageFps = 24
            };

            string savedMp4 = store.SaveVideo(entry, tempMp4, MakeTestPng(160, 90, Color.DarkSlateBlue), sidecar);
            Assert.That(File.Exists(savedMp4), Is.True);
            Assert.That(File.Exists(Path.Combine(tmpDir, "001_arrivals_region.tacsim.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(store.PostersDirectory, "001_arrivals_region.png")), Is.True);
            Assert.That(File.ReadAllText(store.IndexHtmlPath), Does.Contain("<video"));

            // Next sequence skips the taken MP4 sequence #001
            Assert.That(store.ReserveNextSequence(), Is.EqualTo(2));

            // Updating annotation writes back into .tacsim.json sidecar
            bool updated = store.UpdateShotAnnotation(savedMp4, "Arrivals Clip — Clean Pass", "Check header bounce", out bool savedInFile);
            Assert.That(updated, Is.True);
            Assert.That(savedInFile, Is.True);
            var rereadSidecar = JsonSerializer.Deserialize<VideoMetadataSidecar>(
                File.ReadAllText(Path.Combine(tmpDir, "001_arrivals_region.tacsim.json")),
                TacSimJsonOptions.Pretty)!;
            Assert.That(rereadSidecar.Meta.InferredTitle, Is.EqualTo("Arrivals Clip — Clean Pass"));
            Assert.That(rereadSidecar.Meta.DesignNote, Is.EqualTo("Check header bounce"));

            // Undo moves MP4 + sidecar + poster cleanly to undone/
            var undone = store.UndoLastShot();
            Assert.That(undone, Is.Not.Null);
            Assert.That(File.Exists(savedMp4), Is.False);
            Assert.That(File.Exists(Path.Combine(tmpDir, "001_arrivals_region.tacsim.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(store.PostersDirectory, "001_arrivals_region.png")), Is.False);
            Assert.That(File.Exists(Path.Combine(store.UndoneDirectory, "001_arrivals_region.mp4")), Is.True);
            Assert.That(File.Exists(Path.Combine(store.UndoneDirectory, "001_arrivals_region.tacsim.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(store.UndoneDirectory, "001_arrivals_region.poster.png")), Is.True);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void AppSettings_PersistsClipboardAndVideoOptionsAndRespectsDialogDiff()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "tacsim_cfg_v2_" + Guid.NewGuid().ToString("N"));
        try
        {
            var saved = new AppSettings
            {
                CaptureHotkey = "F4",
                RecordHotkey = "Ctrl+Shift+F4",
                VideoFps = 30,
                AutoCopyToClipboard = true
            };
            saved.Save(tmpRoot);

            var loaded = AppSettings.Load(tmpRoot);
            Assert.That(loaded.RecordHotkey, Is.EqualTo("Ctrl+Shift+F4"));
            Assert.That(loaded.VideoFps, Is.EqualTo(30));
            Assert.That(loaded.AutoCopyToClipboard, Is.True);

            // Command-line override not edited in dialog stays out of saved file
            var overrides = new SettingsOverrides { VideoFps = 15, AutoCopyToClipboard = false };
            var shown = overrides.ApplyTo(loaded);
            var result = shown.Clone();
            result.RecordHotkey = "Ctrl+Shift+R"; // Only changed RecordHotkey in dialog

            var merged = AppSettings.WithDialogChanges(loaded, shown, result);
            Assert.That(merged.RecordHotkey, Is.EqualTo("Ctrl+Shift+R"));
            Assert.That(merged.VideoFps, Is.EqualTo(30));
            Assert.That(merged.AutoCopyToClipboard, Is.True);
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    [Test, Apartment(ApartmentState.STA)]
    public void ClipboardHelper_CopiesPngImageAndReadsBackFromClipboard()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_clip_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        string pngPath = Path.Combine(tmpDir, "shot.png");
        try
        {
            File.WriteAllBytes(pngPath, MakeTestPng(64, 48, Color.CornflowerBlue));
            bool ok = ClipboardHelper.TryCopyImageFile(pngPath, out string? err);
            Assert.That(ok, Is.True, err);
            Assert.That(Clipboard.ContainsImage(), Is.True);
            using var img = Clipboard.GetImage();
            Assert.That(img, Is.Not.Null);
            Assert.That(img!.Width, Is.EqualTo(64));
            Assert.That(img.Height, Is.EqualTo(48));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }
}
