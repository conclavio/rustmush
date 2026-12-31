using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Pipes;
using System.Text;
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
    public void W11TermSnapshotGate_SpendsZeroProbesWhileIdle_CoalescesBursts_AndHandlesReconnects()
    {
        var gate = new W11TermSnapshotGate(new W11TermGatePolicy(
            TextSettleMs: 300,
            MinProbeIntervalMs: 1200,
            MaxDirtyDeferMs: 2000,
            NullProbeBackoffMs: 5000));
        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var pane = new W11TermPaneKey(Pid: 1001, PaneId: 4, ConnectionGeneration: 2);
        var obsA = new StateObservation("room.a", "Port Watch", [], new Dictionary<string, string>(), "Station");
        var obsB = new StateObservation("room.a", "Port Watch", ["trade"], new Dictionary<string, string> { ["trade"] = "Market" }, "Station");

        // 1. Initial call probes once to establish baseline
        var d0 = gate.Decide(pane, textGeneration: 10, text: "Port Watch", alternateScreen: true, t0);
        Assert.That(d0.ShouldProbe, Is.True);
        gate.RecordProbeResult(pane, obsA, t0);
        Assert.That(gate.ProbeCount, Is.EqualTo(1));

        // 2. Idle polls (same gen OR bumped gen with identical text) spend 0 probes and return cached observation
        for (int i = 1; i <= 40; i++)
        {
            long gen = i % 5 == 0 ? 10 + i : 10; // simulate cursor-blink redraws with unchanged text
            var idle = gate.Decide(pane, gen, "Port Watch", alternateScreen: true, t0.AddSeconds(i));
            Assert.That(idle.ShouldProbe, Is.False);
            Assert.That(idle.CachedObservation, Is.EqualTo(obsA));
        }
        Assert.That(gate.ProbeCount, Is.EqualTo(1));

        // 3. Rapid multi-packet redraw burst coalesces until text settles for TextSettleMs
        var tBurst = t0.AddSeconds(60);
        Assert.That(gate.Decide(pane, 100, "Port Watch [Frame 1]", true, tBurst).ShouldProbe, Is.False);
        Assert.That(gate.Decide(pane, 101, "Port Watch [Trade Desk]", true, tBurst.AddMilliseconds(150)).ShouldProbe, Is.False);
        Assert.That(gate.Decide(pane, 101, "Port Watch [Trade Desk]", true, tBurst.AddMilliseconds(350)).ShouldProbe, Is.False); // only 200ms stable

        var settled = gate.Decide(pane, 101, "Port Watch [Trade Desk]", true, tBurst.AddMilliseconds(500)); // 350ms stable
        Assert.That(settled.ShouldProbe, Is.True);
        gate.RecordProbeResult(pane, obsB, tBurst.AddMilliseconds(500));
        Assert.That(gate.ProbeCount, Is.EqualTo(2));

        // 4. Subsequent idle ticks return cached obsB so StateTransitionTracker debounce completes with 0 SSH channels
        var postIdle = gate.Decide(pane, 101, "Port Watch [Trade Desk]", true, tBurst.AddMilliseconds(1200));
        Assert.That(postIdle.ShouldProbe, Is.False);
        Assert.That(postIdle.CachedObservation, Is.EqualTo(obsB));

        // 5. Continuous scrolling chat never starves probing past MaxDirtyDeferMs, nor floods faster than MinProbeIntervalMs
        var tSpam = tBurst.AddSeconds(10);
        int spamProbes = 0;
        for (int step = 0; step < 20; step++) // 20 * 250ms = 5s of nonstop text changes
        {
            var now = tSpam.AddMilliseconds(step * 250);
            var d = gate.Decide(pane, 200 + step, $"Chat line {step}", true, now);
            if (d.ShouldProbe)
            {
                spamProbes++;
                gate.RecordProbeResult(pane, obsB, now);
            }
        }
        Assert.That(spamProbes, Is.InRange(1, 3), "Continuous text scroll should probe at bounded cadence.");

        // 6. Welcome/non-RustMUSH pane backs off null probes, but entering alternate screen resets backoff immediately
        var welcomePane = new W11TermPaneKey(Pid: 1001, PaneId: 9, ConnectionGeneration: 1);
        var tWel = tSpam.AddSeconds(20);
        Assert.That(gate.Decide(welcomePane, 1, "Welcome to RustMUSH", false, tWel).ShouldProbe, Is.True);
        gate.RecordProbeResult(welcomePane, null, tWel);
        Assert.That(gate.Decide(welcomePane, 2, "connect player", false, tWel.AddSeconds(1)).ShouldProbe, Is.False);
        Assert.That(gate.Decide(welcomePane, 2, "connect player", false, tWel.AddSeconds(2)).ShouldProbe, Is.False); // still in 5s null backoff

        // Character connects -> enters TUI alternate screen -> backoff cleared -> probes after settle + MinProbeIntervalMs
        Assert.That(gate.Decide(welcomePane, 3, "TUI Frame", true, tWel.AddSeconds(2.5)).ShouldProbe, Is.False);
        Assert.That(gate.Decide(welcomePane, 3, "TUI Frame", true, tWel.AddSeconds(3.0)).ShouldProbe, Is.True);
        gate.RecordProbeResult(welcomePane, obsA, tWel.AddSeconds(3.0));

        // 7. Reconnect (ConnectionGeneration incremented) resets that pane immediately without thrashing sibling panes
        var reconnected = pane with { ConnectionGeneration = 3 };
        Assert.That(gate.Decide(reconnected, 1, "Reconnected", true, tWel.AddSeconds(5)).ShouldProbe, Is.True);
        Assert.That(gate.Decide(welcomePane, 3, "TUI Frame", true, tWel.AddSeconds(5.1)).ShouldProbe, Is.False);
    }

    [Test]
    public async Task StateTransitionWatcher_PollW11TermInstance_GatedByLocalGetTextOverNamedPipe()
    {
        string pipeName = $"w11term-autosnap-gate-{Guid.NewGuid():N}";
        string pipePath = $@"\\.\pipe\{pipeName}";

        int snapshotCalls = 0;
        int getTextCalls = 0;
        long currentTextGen = 1;
        string currentText = "PORT WATCH ARRIVALS";
        bool modalOpen = false;

        using var serverCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var serverTask = Task.Run(async () =>
        {
            while (!serverCts.IsCancellationRequested)
            {
                await using var srv = new NamedPipeServerStream(
                    pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                try { await srv.WaitForConnectionAsync(serverCts.Token); }
                catch (OperationCanceledException) { break; }

                using var sr = new StreamReader(srv, Encoding.UTF8, false, leaveOpen: true);
                using var sw = new StreamWriter(srv, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

                string? line = await sr.ReadLineAsync(serverCts.Token);
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var doc = JsonDocument.Parse(line);
                string verb = doc.RootElement.GetProperty("verb").GetString()!;

                string reply;
                switch (verb)
                {
                    case "list":
                        reply = """{"ok":true,"result":{"sessions":[{"id":4,"window_id":1,"tab_id":1,"label":"ssh","title":"RustMUSH","cols":160,"rows":50,"visible":true,"active":true,"connection_generation":9,"status":"available"}]}}""";
                        break;
                    case "get-text":
                        Interlocked.Increment(ref getTextCalls);
                        reply = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            result = new
                            {
                                generation = Volatile.Read(ref currentTextGen),
                                connection_generation = 9,
                                lines = new[] { currentText },
                                text = currentText,
                                alternate_screen = true
                            }
                        });
                        break;
                    case "rustmush-tui-snapshot":
                        Interlocked.Increment(ref snapshotCalls);
                        reply = modalOpen
                            ? """{"ok":true,"result":{"pane":4,"connection_generation":9,"snapshot":{"mode":"tui","activeScreen":"Station","hud":{"roomId":"room.arrivals","locationText":"Port Watch Arrivals","modals":[{"id":"exchange_desk","isOpen":true,"activeTab":"Order Book"}]}}}}"""
                            : """{"ok":true,"result":{"pane":4,"connection_generation":9,"snapshot":{"mode":"tui","activeScreen":"Station","hud":{"roomId":"room.arrivals","locationText":"Port Watch Arrivals","modals":[]}}}}""";
                        break;
                    default:
                        reply = """{"ok":false,"error":"unexpected verb"}""";
                        break;
                }
                await sw.WriteLineAsync(reply);
            }
        });

        try
        {
            var inst = new W11TermInstance(Environment.ProcessId, pipePath);
            var gate = new W11TermSnapshotGate(new W11TermGatePolicy(TextSettleMs: 300, MinProbeIntervalMs: 1000));
            var tracker = new StateTransitionTracker(new StateTransitionPolicy(DebounceMs: 650, MinCaptureIntervalMs: 1000));
            var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

            // Baseline + 3 idle polls -> only 1 SSH snapshot open
            for (int i = 0; i < 4; i++)
            {
                var now = t0.AddMilliseconds(i * 350);
                var obs = await StateTransitionWatcher.PollW11TermInstanceAsync(inst, gate, now, serverCts.Token);
                Assert.That(obs, Is.Not.Null);
                Assert.That(tracker.Evaluate(obs!, now).ShouldCapture, Is.False);
            }
            Assert.That(snapshotCalls, Is.EqualTo(1));

            // Player opens Exchange Desk -> text updates once, then stays static while debounce finishes
            modalOpen = true;
            currentText = "PORT WATCH ARRIVALS — EXCHANGE DESK";
            Interlocked.Increment(ref currentTextGen);

            bool captured = false;
            string? reason = null;
            for (int i = 0; i < 6; i++)
            {
                var now = t0.AddMilliseconds(2000 + i * 350);
                var obs = await StateTransitionWatcher.PollW11TermInstanceAsync(inst, gate, now, serverCts.Token);
                Assert.That(obs, Is.Not.Null);
                var dec = tracker.Evaluate(obs!, now);
                if (dec.ShouldCapture)
                {
                    captured = true;
                    reason = dec.Reason;
                }
            }

            Assert.That(captured, Is.True, "Auto-Snap tracker should still settle and fire after a gated w11term text change.");
            Assert.That(reason, Does.Contain("exchange_desk"));
            Assert.That(getTextCalls, Is.EqualTo(10));
            Assert.That(snapshotCalls, Is.EqualTo(2), "10 polls across 1 transition should spend only 2 SSH snapshot channels (baseline + transition).");
        }
        finally
        {
            serverCts.Cancel();
            try { await serverTask; } catch { }
        }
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
