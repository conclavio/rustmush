using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class AutoCaptureAndReplayTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tacsim_replay_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Test]
    public void StateTransitionTracker_DebouncesRapidChangesAndDescribesModalRoomAndTabTransitions()
    {
        var tracker = new StateTransitionTracker(new StateTransitionPolicy(
            DebounceMs: 500, MinCaptureIntervalMs: 1000));
        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

        // Baseline establishes without firing
        var baseObs = new StateObservation("room.arrivals", "Port Watch", [], new Dictionary<string, string>(), "Station Walk");
        Assert.That(tracker.Evaluate(baseObs, t0).ShouldCapture, Is.False);

        // Opening a modal does not fire immediately (within debounce)
        var modalObs = new StateObservation("room.arrivals", "Port Watch", ["trade"], new Dictionary<string, string> { ["trade"] = "Market" }, "Station Walk");
        Assert.That(tracker.Evaluate(modalObs, t0.AddMilliseconds(200)).ShouldCapture, Is.False);
        Assert.That(tracker.Evaluate(modalObs, t0.AddMilliseconds(500)).ShouldCapture, Is.False);

        // Once settled past 500ms debounce, triggers with accurate reason
        var fire1 = tracker.Evaluate(modalObs, t0.AddMilliseconds(800));
        Assert.That(fire1.ShouldCapture, Is.True);
        Assert.That(fire1.Reason, Does.Contain("trade"));
        Assert.That(tracker.CapturedCount, Is.EqualTo(1));

        // Tab switch settles and respects MinCaptureIntervalMs (1000ms after t0+800ms)
        var tabObs = new StateObservation("room.arrivals", "Port Watch", ["trade"], new Dictionary<string, string> { ["trade"] = "Bids" }, "Station Walk");
        Assert.That(tracker.Evaluate(tabObs, t0.AddMilliseconds(1000)).ShouldCapture, Is.False);
        Assert.That(tracker.Evaluate(tabObs, t0.AddMilliseconds(1600)).ShouldCapture, Is.False); // only 800ms since last capture
        var fire2 = tracker.Evaluate(tabObs, t0.AddMilliseconds(1900));
        Assert.That(fire2.ShouldCapture, Is.True);
        Assert.That(fire2.Reason, Does.Contain("Bids"));
    }

    [Test]
    public void StateTransitionTracker_CancelsTransientBounceBackToBaseline()
    {
        var tracker = new StateTransitionTracker(new StateTransitionPolicy(DebounceMs: 500, MinCaptureIntervalMs: 500));
        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var a = new StateObservation("room.a", "Room A", [], new Dictionary<string, string>(), null);
        var b = new StateObservation("room.b", "Room B", [], new Dictionary<string, string>(), null);

        tracker.Evaluate(a, t0);
        tracker.Evaluate(b, t0.AddMilliseconds(100));
        // Bounced back to A before debounce expired
        Assert.That(tracker.Evaluate(a, t0.AddMilliseconds(300)).ShouldCapture, Is.False);
        Assert.That(tracker.Evaluate(a, t0.AddMilliseconds(900)).ShouldCapture, Is.False);
        Assert.That(tracker.CapturedCount, Is.EqualTo(0));
    }

    [Test]
    public void ReplayRingBuffer_EvictsByDurationAndMemoryAndAlignsStateTimelineOffsets()
    {
        var ring = new ReplayRingBuffer(maxDurationSeconds: 5.0, maxMemoryBytes: 5 * 1024 * 1024);

        for (int i = 0; i <= 10; i++)
        {
            long ts = i * 1000L; // 0s..10s
            ring.PushFrame(new byte[1024], ts, 320, 180);
            ring.PushStateSample(ts, new VideoStateTimelineSample
            {
                Location = $"Room {i}",
                RoomId = $"room.{i}"
            });
        }

        var snap = ring.SnapshotWindow();
        Assert.That(snap.Frames.First().TimestampMs, Is.GreaterThanOrEqualTo(5000L));
        Assert.That(snap.Frames.Last().TimestampMs, Is.EqualTo(10000L));
        Assert.That(snap.DurationSeconds, Is.InRange(4.9, 5.1));
        Assert.That(snap.Timeline.Count, Is.GreaterThanOrEqualTo(5));
        Assert.That(snap.Timeline.First().OffsetSeconds, Is.EqualTo(0.0));
        Assert.That(snap.Timeline.Last().RoomId, Is.EqualTo("room.10"));
    }

    [Test]
    public void InstantReplayRecorder_EncodesSyntheticReplayBufferToValidMp4AndTimelineSidecar()
    {
        var store = new SessionStore(Path.Combine(_tempDir, "replay_sess"), "Replay Test");
        var ring = new ReplayRingBuffer(maxDurationSeconds: 10.0);

        for (int i = 0; i < 8; i++)
        {
            byte[] jpg = MakeTestJpeg(160, 96, Color.FromArgb(20 + i * 20, 40, 80));
            ring.PushFrame(jpg, i * 100L, 160, 96);
        }
        ring.PushStateSample(0, new VideoStateTimelineSample { Location = "Port Watch", RoomId = "room.arrivals", Hud = new HudChunk { LocationText = "Port Watch", RoomId = "room.arrivals" } });
        ring.PushStateSample(500, new VideoStateTimelineSample { Location = "Concourse", RoomId = "room.concourse", OpenModals = ["trade"], Hud = new HudChunk { LocationText = "Concourse", RoomId = "room.concourse" } });

        var snap = ring.SnapshotWindow();
        var completed = InstantReplayRecorder.EncodeReplaySnapshotToSession(
            store, snap, new VideoRecordOptions(EnableMemory: false, EnableOcr: false), fps: 10);

        Assert.That(File.Exists(completed.FilePath), Is.True);
        Assert.That(new FileInfo(completed.FilePath).Length, Is.GreaterThan(256));
        Assert.That(completed.Entry.Tags, Does.Contain("instant-replay"));

        string sidecarPath = Path.Combine(store.OutputDirectory, completed.Entry.MetadataSidecarFileName!);
        Assert.That(File.Exists(sidecarPath), Is.True);
        var sidecar = JsonSerializer.Deserialize<VideoMetadataSidecar>(File.ReadAllText(sidecarPath), TacSimJsonOptions.Pretty)!;
        Assert.That(sidecar.StateTimeline, Is.Not.Null);
        Assert.That(sidecar.StateTimeline!, Has.Count.EqualTo(2));
        Assert.That(sidecar.StateTimeline![1].RoomId, Is.EqualTo("room.concourse"));
    }

    private static byte[] MakeTestJpeg(int w, int h, Color fill)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.Clear(fill);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Jpeg);
        return ms.ToArray();
    }
}
