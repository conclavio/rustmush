using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using NUnit.Framework;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class VideoEditorAndGifTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_vid_edit_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public async Task MediaFoundationReader_Trim_ExtractFrameWithTimeline_AndExportAnimatedGif_WorkEndToEnd()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "sess"), "Video Edit Test");
        var ring = new ReplayRingBuffer(maxDurationSeconds: 10.0);

        // 1. Create a 12-frame 1.2s MP4 clip with distinct colors and 2 StateTimeline snapshots
        for (int i = 0; i < 12; i++)
        {
            Color fill = i < 6 ? Color.FromArgb(20, 60, 140) : Color.FromArgb(180, 70, 30);
            ring.PushFrame(MakeJpeg(160, 96, fill), i * 100L, 160, 96);
        }
        ring.PushStateSample(0, new VideoStateTimelineSample
        {
            Location = "Port Watch Arrivals",
            RoomId = "room.arrivals",
            Hud = new HudChunk { LocationText = "Port Watch Arrivals", RoomId = "room.arrivals" },
            Panels = new PanelsChunk { AdvertisedPanels = ["tacsim.quests"] }
        });
        ring.PushStateSample(800, new VideoStateTimelineSample
        {
            Location = "Trade Concourse",
            RoomId = "room.concourse",
            OpenModals = ["trade"],
            Hud = new HudChunk { LocationText = "Trade Concourse", RoomId = "room.concourse" },
            Panels = new PanelsChunk { AdvertisedPanels = ["port.trade", "tacsim.quests"] }
        });

        var replay = InstantReplayRecorder.EncodeReplaySnapshotToSession(
            store, ring.SnapshotWindow(), new VideoRecordOptions(EnableMemory: false, EnableOcr: false), fps: 10);

        // 2. Decode via MediaFoundationVideoReader
        using (var reader = new MediaFoundationVideoReader(replay.FilePath))
        {
            Assert.That(reader.Width, Is.EqualTo(160));
            Assert.That(reader.Height, Is.EqualTo(96));
            Assert.That(reader.DurationSeconds, Is.GreaterThan(0.5));

            using var early = reader.ReadFrameAt(0.1);
            Assert.That(early, Is.Not.Null);
            Assert.That(early!.Bitmap.GetPixel(80, 48).B, Is.GreaterThan(90)); // blue-dominant

            using var late = reader.ReadFrameAt(0.9);
            Assert.That(late, Is.Not.Null);
            Assert.That(late!.Bitmap.GetPixel(80, 48).R, Is.GreaterThan(120)); // orange-dominant

            // 3. Extract late frame into SessionStore as a 5-chunk PNG carrying nearest timeline state (0.8s Trade Concourse)
            var extracted = await VideoTrimService.ExtractFrameAsShotAsync(store, replay.Entry, late.Bitmap, 0.9, runOcr: false);
            Assert.That(File.Exists(extracted.FilePath), Is.True);
            Assert.That(extracted.Meta.RoomId, Is.EqualTo("room.concourse"));
            Assert.That(extracted.Entry.Tags, Does.Contain("extracted-frame"));

            var chunks = PngMetadataCodec.ReadTextChunksFromFile(extracted.FilePath);
            Assert.That(chunks.ContainsKey(PngChunkKeywords.Schema), Is.True);
            Assert.That(chunks.ContainsKey(PngChunkKeywords.Meta), Is.True);
            Assert.That(chunks.ContainsKey(PngChunkKeywords.Hud), Is.True);
            Assert.That(chunks.ContainsKey(PngChunkKeywords.Panels), Is.True);
            Assert.That(chunks.ContainsKey(PngChunkKeywords.Vision), Is.True);
            Assert.That(chunks[PngChunkKeywords.Panels].Text, Does.Contain("port.trade"));
        }

        // 4. Trim clip [0.4s..1.0s] into session
        var trimmed = VideoTrimService.TrimIntoSession(store, replay.Entry, 0.4, 1.0);
        Assert.That(File.Exists(trimmed.FilePath), Is.True);
        Assert.That(trimmed.Entry.Tags, Does.Contain("trimmed"));
        Assert.That(trimmed.Entry.DurationSeconds, Is.LessThan(replay.Entry.DurationSeconds!.Value + 0.1));

        // 5. Export animated GIF89a and verify binary structure + System.Drawing multi-frame decoding
        string gifPath = Path.Combine(_tempDir, "clip.gif");
        int gifFrames = VideoTrimService.ExportAnimatedGif(replay.FilePath, gifPath, 0.0, 1.1, fps: 8, maxWidth: 120);
        Assert.That(gifFrames, Is.GreaterThanOrEqualTo(3));
        Assert.That(File.Exists(gifPath), Is.True);

        byte[] gifBytes = File.ReadAllBytes(gifPath);
        Assert.That(Encoding.ASCII.GetString(gifBytes, 0, 6), Is.EqualTo("GIF89a"));
        Assert.That(gifBytes[^1], Is.EqualTo((byte)0x3B)); // GIF trailer
        Assert.That(Encoding.ASCII.GetString(gifBytes), Does.Contain("NETSCAPE2.0"));

        using var loadedGif = Image.FromFile(gifPath);
        Assert.That(loadedGif.Width, Is.EqualTo(120));
        Assert.That(loadedGif.GetFrameCount(FrameDimension.Time), Is.EqualTo(gifFrames));

        // 6. Verify forward/backward sequential frame stepping on MediaFoundationVideoReader
        using (var stepReader = new MediaFoundationVideoReader(replay.FilePath))
        {
            using var f0 = stepReader.ReadFrameAt(0.0);
            Assert.That(f0, Is.Not.Null);
            using var f1 = stepReader.ReadNextFrameAfter(f0!.TimestampHns);
            Assert.That(f1, Is.Not.Null);
            Assert.That(f1!.TimestampHns, Is.GreaterThan(f0.TimestampHns));
            using var f2 = stepReader.ReadNextFrameAfter(f1.TimestampHns);
            Assert.That(f2, Is.Not.Null);
            Assert.That(f2!.TimestampHns, Is.GreaterThan(f1.TimestampHns));

            using var back = stepReader.ReadFrameBefore(f2.TimestampHns);
            Assert.That(back, Is.Not.Null);
            Assert.That(back!.TimestampHns, Is.LessThan(f2.TimestampHns));
        }
    }

    [Test]
    public void AnimatedGifEncoder_DecodesCleanlyAtLzwCodeSizeEoiBoundary()
    {
        // Construct a 255x1 image of distinct 6x6x6 cube colors so LZW inserts exactly 254 new codes
        // (258..511), leaving nextCode == 512 (== maxCodeForSize) right before EOI.
        using var bmp = new Bitmap(255, 1, PixelFormat.Format32bppArgb);
        for (int x = 0; x < 255; x++)
        {
            int c = x < 216 ? x : (x - 216);
            int r = (c / 36) * 51;
            int g = ((c / 6) % 6) * 51;
            int b = (c % 6) * 51;
            // Shift second cycle pairs so no pair repeats early
            if (x >= 216) { r = (x * 51) % 256; g = ((x / 3) * 51) % 256; b = ((x / 7) * 51) % 256; }
            bmp.SetPixel(x, 0, Color.FromArgb(255, r, g, b));
        }

        using var ms = new MemoryStream();
        using (var enc = new AnimatedGifEncoder(ms, 255, 1, leaveOpen: true))
        {
            enc.AddFrame(bmp, 100);
            enc.Finish();
        }

        ms.Position = 0;
        using var decoded = new Bitmap(ms);
        Assert.That(decoded.Width, Is.EqualTo(255));
        Assert.That(decoded.Height, Is.EqualTo(1));
        Assert.That(decoded.GetPixel(0, 0).R, Is.EqualTo(0));
        Assert.That(decoded.GetPixel(215, 0).R, Is.EqualTo(255));
    }

    private static byte[] MakeJpeg(int w, int h, Color fill)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(fill);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Jpeg);
        return ms.ToArray();
    }
}
