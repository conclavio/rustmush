using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using TacSimShot.Memory;
using TacSimShot.Models;
using TacSimShot.Naming;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Capture;

public sealed record ReplayFrameEntry(
    byte[] JpegBytes,
    long TimestampMs,
    int Width,
    int Height);

public sealed record ReplayWindowSnapshot(
    List<ReplayFrameEntry> Frames,
    List<VideoStateTimelineSample> Timeline,
    double DurationSeconds);

public sealed record ReplayBufferStats(
    int BufferedFrames,
    double BufferedSeconds,
    long MemoryBytes,
    int TimelineSamples,
    bool IsRunning);

/// <summary>
/// Thread-safe, memory-bounded in-memory ring buffer storing JPEG-compressed window frames
/// and periodic 1-second state snapshots for ShadowPlay-style rolling instant replay.
/// </summary>
public sealed class ReplayRingBuffer
{
    private readonly object _gate = new();
    private readonly Queue<ReplayFrameEntry> _frames = new();
    private readonly Queue<(long TimestampMs, VideoStateTimelineSample Sample)> _samples = new();
    private long _totalBytes;

    public double MaxDurationSeconds { get; }
    public long MaxMemoryBytes { get; }

    public ReplayRingBuffer(double maxDurationSeconds = 15.0, long maxMemoryBytes = 96L * 1024 * 1024)
    {
        MaxDurationSeconds = Math.Clamp(maxDurationSeconds, 3.0, 120.0);
        MaxMemoryBytes = Math.Max(4L * 1024 * 1024, maxMemoryBytes);
    }

    public void PushFrame(byte[] jpegBytes, long timestampMs, int width, int height)
    {
        lock (_gate)
        {
            _frames.Enqueue(new ReplayFrameEntry(jpegBytes, timestampMs, width, height));
            _totalBytes += jpegBytes.Length;
            TrimLocked(timestampMs);
        }
    }

    public void PushStateSample(long timestampMs, VideoStateTimelineSample sample)
    {
        lock (_gate)
        {
            _samples.Enqueue((timestampMs, sample));
            TrimLocked(timestampMs);
        }
    }

    public ReplayBufferStats GetStats(bool isRunning)
    {
        lock (_gate)
        {
            double dur = 0;
            if (_frames.Count >= 2)
                dur = (_frames.Last().TimestampMs - _frames.Peek().TimestampMs) / 1000.0;
            return new ReplayBufferStats(_frames.Count, Math.Max(0, dur), _totalBytes, _samples.Count, isRunning);
        }
    }

    public ReplayWindowSnapshot SnapshotWindow(double? lastSeconds = null)
    {
        lock (_gate)
        {
            if (_frames.Count == 0)
                return new ReplayWindowSnapshot(new(), new(), 0);

            var allFrames = _frames.ToList();
            long endMs = allFrames[^1].TimestampMs;
            long minMs = lastSeconds.HasValue
                ? endMs - (long)(lastSeconds.Value * 1000.0)
                : allFrames[0].TimestampMs;

            var frames = allFrames.Where(f => f.TimestampMs >= minMs).ToList();
            if (frames.Count == 0) frames = allFrames;
            long startMs = frames[0].TimestampMs;

            var timeline = _samples
                .Where(s => s.TimestampMs >= startMs - 1500 && s.TimestampMs <= endMs + 500)
                .Select(s => new VideoStateTimelineSample
                {
                    OffsetSeconds = Math.Round(Math.Max(0, (s.TimestampMs - startMs) / 1000.0), 2),
                    Location = s.Sample.Location,
                    RoomId = s.Sample.RoomId,
                    StageLabel = s.Sample.StageLabel,
                    OpenModals = new List<string>(s.Sample.OpenModals),
                    ActiveTabs = new Dictionary<string, string>(s.Sample.ActiveTabs),
                    Hud = s.Sample.Hud,
                    Panels = s.Sample.Panels
                })
                .ToList();

            double dur = frames.Count >= 2 ? Math.Max(0.1, (frames[^1].TimestampMs - startMs) / 1000.0) : 0.1;
            return new ReplayWindowSnapshot(frames, timeline, Math.Round(dur, 2));
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _frames.Clear();
            _samples.Clear();
            _totalBytes = 0;
        }
    }

    private void TrimLocked(long latestMs)
    {
        long cutoffMs = latestMs - (long)(MaxDurationSeconds * 1000.0);
        while (_frames.Count > 1 && (_frames.Peek().TimestampMs < cutoffMs || _totalBytes > MaxMemoryBytes))
        {
            var dropped = _frames.Dequeue();
            _totalBytes -= dropped.JpegBytes.Length;
        }
        while (_samples.Count > 1 && _samples.Peek().TimestampMs < cutoffMs - 2000)
        {
            _samples.Dequeue();
        }
    }
}

/// <summary>
/// Continuous rolling instant-replay background recorder. Keeps the last N seconds of the target
/// window in a lightweight JPEG ring buffer (~15 fps, ~15–25 MB RAM) plus 1-second state timeline
/// snapshots, and flushes straight to a standard H.264 MP4 + timeline `.tacsim.json` sidecar on demand.
/// </summary>
public sealed class InstantReplayRecorder : IDisposable
{
    private readonly ReplayRingBuffer _ring;
    private readonly VideoRecordOptions _options;
    private readonly int _targetFps;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _worker;
    private readonly ImageCodecInfo? _jpegCodec;
    private volatile bool _disposed;

    public InstantReplayRecorder(VideoRecordOptions options, double bufferSeconds = 15.0, int replayFps = 15)
    {
        _options = options;
        _targetFps = Math.Clamp(replayFps, 5, 30);
        _ring = new ReplayRingBuffer(bufferSeconds);
        _jpegCodec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);

        var ct = _cts.Token;
        _worker = new Thread(() => CaptureLoop(ct))
        {
            Name = "TacSimShot.InstantReplay",
            IsBackground = true
        };
        _worker.Start();
    }

    public ReplayBufferStats GetStats() => _ring.GetStats(!_disposed);

    private void CaptureLoop(CancellationToken ct)
    {
        int intervalMs = Math.Max(30, 1000 / _targetFps);
        long lastStateSampleMs = -10_000;
        long lastWindowResolveMs = -10_000;
        WindowCapture.FoundTacSimWindow? cachedWin = null;

        using var jpegParams = new EncoderParameters(1);
        using var qualityParam = new EncoderParameter(Encoder.Quality, 82L);
        jpegParams.Param[0] = qualityParam;

        while (!ct.IsCancellationRequested)
        {
            long tickStart = _clock.ElapsedMilliseconds;
            try
            {
                if (cachedWin == null || tickStart - lastWindowResolveMs >= 1000)
                {
                    cachedWin = WindowCapture.FindTargetWindow(_options.Source, _options.ProcessName, _options.WindowTitleFilter);
                    lastWindowResolveMs = tickStart;
                }

                var win = cachedWin;
                if (win != null)
                {
                    using var cap = WindowCapture.CaptureClientArea(win, _options.Region);
                    if (cap.Bitmap != null)
                    {
                        byte[] jpeg = EncodeJpeg(cap.Bitmap, jpegParams);
                        _ring.PushFrame(jpeg, tickStart, cap.Bitmap.Width, cap.Bitmap.Height);

                        if (_options.EnableMemory &&
                            WindowCapture.IsGame(win.ProcessId, win.ProcessName, win.WindowTitle, win.WindowClass, _options.ProcessName, _options.WindowTitleFilter) &&
                            tickStart - lastStateSampleMs >= 1000)
                        {
                            lastStateSampleMs = tickStart;
                            var mem = TacSimStateExtractor.Extract(win.ProcessId, win.ExecutablePath);
                            if (mem.Attached && mem.Hud != null)
                            {
                                var openModals = mem.Hud.Modals.Where(m => m.IsOpen).Select(m => m.Id).ToList();
                                var activeTabs = mem.Hud.Modals
                                    .Where(m => m.IsOpen && !string.IsNullOrWhiteSpace(m.ActiveTab))
                                    .ToDictionary(m => m.Id, m => m.ActiveTab!);
                                _ring.PushStateSample(tickStart, new VideoStateTimelineSample
                                {
                                    Location = mem.Hud.LocationText,
                                    RoomId = mem.Hud.RoomId,
                                    StageLabel = mem.Hud.StageLabel,
                                    OpenModals = openModals,
                                    ActiveTabs = activeTabs,
                                    Hud = mem.Hud,
                                    Panels = mem.Panels
                                });
                            }
                        }
                    }
                    else
                    {
                        cachedWin = null;
                    }
                }
            }
            catch
            {
                cachedWin = null;
            }

            int sleep = intervalMs - (int)(_clock.ElapsedMilliseconds - tickStart);
            if (sleep > 4)
            {
                try { ct.WaitHandle.WaitOne(sleep); }
                catch { break; }
            }
        }
    }

    public CompletedVideo SaveReplayToSession(SessionStore store, double? lastSeconds = null)
    {
        var snap = _ring.SnapshotWindow(lastSeconds);
        if (snap.Frames.Count < 2)
            throw new InvalidOperationException("Instant replay buffer does not have enough frames yet (wait 1–2 seconds while target window is visible).");

        return EncodeReplaySnapshotToSession(store, snap, _options, _targetFps);
    }

    /// <summary>
    /// Encodes a <see cref="ReplayWindowSnapshot"/> into an H.264 MP4 clip + poster PNG + timeline-enriched
    /// `.tacsim.json` sidecar inside <paramref name="store"/>. Exposed publicly for deterministic testing.
    /// </summary>
    public static CompletedVideo EncodeReplaySnapshotToSession(
        SessionStore store,
        ReplayWindowSnapshot snap,
        VideoRecordOptions options,
        int fps = 15)
    {
        var sw = Stopwatch.StartNew();
        var lastFrame = snap.Frames[^1];
        int evenW = Math.Max(16, lastFrame.Width & ~1);
        int evenH = Math.Max(16, lastFrame.Height & ~1);

        string tempMp4 = Path.Combine(store.OutputDirectory, $".replay-{Guid.NewGuid():N}.mp4");
        byte[] posterPngBytes;
        VisionChunk? vision = null;

        try
        {
            using (var posterMs = new MemoryStream(lastFrame.JpegBytes))
            using (var posterImg = Image.FromStream(posterMs))
            using (var posterBmp = new Bitmap(posterImg))
            {
                using var outPng = new MemoryStream();
                posterBmp.Save(outPng, ImageFormat.Png);
                posterPngBytes = outPng.ToArray();
                if (options.EnableOcr)
                    vision = ScreenVisionAnalyzer.AnalyzeAsync(posterBmp, runOcr: true).GetAwaiter().GetResult().Vision;
            }

            long startMs = snap.Frames[0].TimestampMs;
            byte[] bgraBuf = new byte[evenW * evenH * 4];

            using (var writer = new MediaFoundationVideoWriter(tempMp4, evenW, evenH, fps))
            {
                for (int i = 0; i < snap.Frames.Count; i++)
                {
                    var f = snap.Frames[i];
                    long relMs = Math.Max(0, f.TimestampMs - startMs);
                    long nextRelMs = i + 1 < snap.Frames.Count
                        ? Math.Max(relMs + 16, snap.Frames[i + 1].TimestampMs - startMs)
                        : relMs + (1000 / Math.Max(1, fps));

                    using var fms = new MemoryStream(f.JpegBytes);
                    using var fimg = Image.FromStream(fms);
                    using var fbmp = new Bitmap(evenW, evenH, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(fbmp))
                        g.DrawImage(fimg, 0, 0, evenW, evenH);
                    WindowCapture.CopyBitmapToBgraBytes(fbmp, bgraBuf);
                    writer.WriteFrameBgra(bgraBuf, relMs * 10_000L, Math.Max(100_000L, (nextRelMs - relMs) * 10_000L));
                }
                writer.Finish();
            }

            var latestSample = snap.Timeline.LastOrDefault();
            var hud = latestSample?.Hud;
            var panels = latestSample?.Panels;
            int seq = store.ReserveNextSequence();
            var naming = ScreenshotNamer.Infer(seq, hud, vision, options.Region, isVideo: true);
            var tags = new List<string>(naming.Tags);
            if (!tags.Contains("video")) tags.Add("video");
            if (!tags.Contains("instant-replay")) tags.Add("instant-replay");

            double avgFps = snap.DurationSeconds > 0.05 ? snap.Frames.Count / snap.DurationSeconds : fps;
            string replayFileName = $"{seq:D3}_{naming.Slug}_replay.mp4";
            var meta = new MetaChunk
            {
                Sequence = seq,
                FileName = replayFileName,
                CapturedAtUtc = DateTime.UtcNow.ToString("O"),
                InferredTitle = $"{naming.HumanTitle} [Replay {snap.DurationSeconds:0}s]",
                InferredSlug = $"{naming.Slug}_replay",
                Location = naming.Location,
                RoomId = hud?.RoomId ?? latestSample?.RoomId,
                Stage = naming.Stage,
                OpenModals = latestSample?.OpenModals ?? new(),
                ActiveTabs = latestSample?.ActiveTabs ?? new(),
                Tags = tags,
                NamingSource = "instant-replay",
                MediaKind = "video",
                CaptureRegion = options.Region,
                Window = new WindowCaptureInfo
                {
                    ProcessName = options.ProcessName,
                    Width = evenW,
                    Height = evenH,
                    CaptureMethod = "InstantReplayRing"
                },
                Video = new VideoCaptureInfo
                {
                    DurationSeconds = snap.DurationSeconds,
                    FrameCount = snap.Frames.Count,
                    TargetFps = fps,
                    AverageFps = Math.Round(avgFps, 1)
                },
                Diagnostics = new CaptureDiagnostics
                {
                    MemoryAttached = hud != null,
                    MemoryStatus = hud != null ? $"Replay timeline ({snap.Timeline.Count} samples)" : "No memory state"
                }
            };

            var sidecar = new VideoMetadataSidecar
            {
                Meta = meta,
                Hud = hud,
                Panels = panels,
                Vision = vision,
                StateTimeline = snap.Timeline
            };

            var entry = new SessionShotEntry
            {
                Sequence = seq,
                FileName = replayFileName,
                MediaKind = "video",
                CapturedAtUtc = meta.CapturedAtUtc,
                InferredTitle = meta.InferredTitle,
                Location = meta.Location,
                RoomId = meta.RoomId,
                Stage = meta.Stage,
                ActiveScreen = naming.ActiveScreen,
                OpenModals = meta.OpenModals,
                ActiveTabs = meta.ActiveTabs,
                Tags = tags,
                Width = evenW,
                Height = evenH,
                MemoryAttached = hud != null,
                CaptureRegion = options.Region,
                DurationSeconds = snap.DurationSeconds,
                FrameCount = snap.Frames.Count,
                AverageFps = Math.Round(avgFps, 1)
            };

            string finalPath = store.SaveVideo(entry, tempMp4, posterPngBytes, sidecar);
            return new CompletedVideo(finalPath, meta, entry, sw.ElapsedMilliseconds);
        }
        catch
        {
            try { if (File.Exists(tempMp4)) File.Delete(tempMp4); } catch { }
            throw;
        }
    }

    private byte[] EncodeJpeg(Bitmap bmp, EncoderParameters jpegParams)
    {
        using var ms = new MemoryStream();
        if (_jpegCodec != null) bmp.Save(ms, _jpegCodec, jpegParams);
        else bmp.Save(ms, ImageFormat.Jpeg);
        return ms.ToArray();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { }
        bool exited = false;
        try { exited = _worker.Join(TimeSpan.FromSeconds(2)); } catch { }
        if (exited) _cts.Dispose();
    }
}
