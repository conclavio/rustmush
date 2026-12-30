using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using TacSimShot.Memory;
using TacSimShot.Models;
using TacSimShot.Naming;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Capture;

public sealed record VideoRecordOptions(
    string ProcessName = "RustMUSH_TacSim",
    string WindowTitleFilter = "TacSim 3D",
    bool EnableMemory = true,
    bool EnableOcr = true,
    CaptureRegion? Region = null,
    int TargetFps = 24,
    ManualCaptureSource Source = ManualCaptureSource.Unity);

public sealed record CompletedVideo(
    string FilePath,
    MetaChunk Meta,
    SessionShotEntry Entry,
    long FinalizeMs);

public sealed record LiveRecordingStats(
    TimeSpan Elapsed,
    int FrameCount,
    double CurrentFps,
    int Width,
    int Height,
    bool IsRegionMode);

/// <summary>
/// Live background H.264 MP4 video recorder for TacSim 3D in either full-window or
/// selected-rectangle mode. Uses GPU-accelerated Windows.Graphics.Capture (D3D11) with
/// automatic GDI fallback and an overlapped capture/encode pipeline so H.264 encoding
/// does not stall frame capture, while collecting start-of-clip memory HUD/panel state,
/// OCR/CV telemetry, and a poster frame.
/// </summary>
public sealed class VideoRecorder : IDisposable
{
    private readonly record struct EncodedFramePacket(byte[] Pixels, long TimeHns, long DurationHns);

    private readonly VideoRecordOptions _options;
    private readonly WindowCapture.FoundTacSimWindow _window;
    private readonly SessionStore _store;
    private readonly CaptureRegion? _appliedRegion;
    private readonly string _tempMp4Path;
    private readonly int _width;
    private readonly int _height;
    private readonly uint _dpi;
    private readonly string _capturedAtUtc;

    private readonly Task<MemoryExtractionResult> _memTask;
    private readonly Task<VisionAnalysisResult> _visTask;
    private readonly byte[] _posterPngBytes;
    private readonly Stopwatch _stopwatch = new();
    private readonly ManualResetEventSlim _stopSignal = new(false);
    private readonly ManualResetEventSlim _encoderReadySignal = new(false);
    private readonly BlockingCollection<EncodedFramePacket> _encodeQueue = new(boundedCapacity: 3);
    private readonly ConcurrentBag<byte[]> _bufferPool = new();

    private readonly Thread _captureThread;
    private readonly Thread _encoderThread;

    private volatile int _frameCount;
    private volatile bool _stopped;
    private volatile bool _usingWgc;
    private volatile bool _usingHardwareEncoder;
    private volatile bool _usedScreenFallback;
    private string? _wgcFallbackReason;
    private Exception? _workerError;
    private Exception? _encoderInitError;
    private bool _disposed;

    public WindowCapture.FoundTacSimWindow TargetWindow => _window;
    public CaptureRegion? AppliedRegion => _appliedRegion;
    public int Width => _width;
    public int Height => _height;
    public bool IsRecording => !_stopped && !_disposed;

    public LiveRecordingStats GetLiveStats()
    {
        TimeSpan elapsed = _stopwatch.Elapsed;
        int frames = _frameCount;
        double fps = elapsed.TotalSeconds > 0.2 ? frames / elapsed.TotalSeconds : 0.0;
        return new LiveRecordingStats(elapsed, frames, fps, _width, _height, _appliedRegion != null);
    }

    private VideoRecorder(
        SessionStore store,
        VideoRecordOptions options,
        WindowCapture.FoundTacSimWindow window,
        WindowCaptureResult firstCapture,
        int evenWidth,
        int evenHeight,
        CaptureRegion? appliedRegion,
        byte[] posterPngBytes,
        Task<MemoryExtractionResult> memTask,
        Task<VisionAnalysisResult> visTask,
        string tempMp4Path)
    {
        _store = store;
        _options = options;
        _window = window;
        _width = evenWidth;
        _height = evenHeight;
        _dpi = firstCapture.Info.Dpi;
        _appliedRegion = appliedRegion;
        _posterPngBytes = posterPngBytes;
        _memTask = memTask;
        _visTask = visTask;
        _tempMp4Path = tempMp4Path;
        _capturedAtUtc = DateTime.UtcNow.ToString("O");

        int frameBytes = _width * _height * 4;
        for (int i = 0; i < 4; i++)
            _bufferPool.Add(new byte[frameBytes]);

        var firstFrameBytes = RentBuffer(frameBytes);
        if (firstCapture.Bitmap.Width == _width && firstCapture.Bitmap.Height == _height)
        {
            WindowCapture.CopyBitmapToBgraBytes(firstCapture.Bitmap, firstFrameBytes);
        }
        else
        {
            using var resized = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(resized))
                g.DrawImage(firstCapture.Bitmap, 0, 0, _width, _height);
            WindowCapture.CopyBitmapToBgraBytes(resized, firstFrameBytes);
        }

        // Start encoder thread first and wait until MF SinkWriter is ready so cold-start
        // initialization time does not eat into the recorded clip's duration or FPS.
        _encoderThread = new Thread(RunEncoderLoop)
        {
            Name = "TacSimShot.VideoEncoder",
            IsBackground = true
        };
        _encoderThread.SetApartmentState(ApartmentState.MTA);
        _encoderThread.Start();

        bool encoderReady = _encoderReadySignal.Wait(TimeSpan.FromSeconds(10));
        if (!encoderReady || _encoderInitError != null)
        {
            _stopped = true;
            _stopSignal.Set();
            try { _encodeQueue.CompleteAdding(); } catch (ObjectDisposedException) { }
            bool joined = _encoderThread.Join(TimeSpan.FromSeconds(5));
            TryDeleteTemp();
            if (joined)
            {
                _stopSignal.Dispose();
                _encoderReadySignal.Dispose();
                _encodeQueue.Dispose();
            }
            if (_encoderInitError != null)
                throw new InvalidOperationException($"Video encoder failed to initialize: {_encoderInitError.Message}", _encoderInitError);
            throw new TimeoutException("Video encoder failed to initialize within 10 seconds.");
        }

        _stopwatch.Start();
        _captureThread = new Thread(() => RunCaptureLoop(firstFrameBytes))
        {
            Name = "TacSimShot.VideoCapture",
            IsBackground = true
        };
        _captureThread.SetApartmentState(ApartmentState.MTA);
        _captureThread.Start();
    }

    public static VideoRecorder Start(SessionStore store, VideoRecordOptions options)
    {
        var win = WindowCapture.FindTargetWindow(options.Source, options.ProcessName, options.WindowTitleFilter)
            ?? throw new InvalidOperationException(options.Source switch
            {
                ManualCaptureSource.W11Term => "Could not find a visible w11term window. Is w11term running?",
                ManualCaptureSource.Edge => "Could not find a visible Microsoft Edge window. Is Edge open?",
                ManualCaptureSource.Auto => "Could not find a visible TacSim 3D, w11term, or Microsoft Edge window.",
                _ => $"Could not find a visible '{options.WindowTitleFilter}' ({options.ProcessName}) window. Is TacSim 3D running?"
            });

        var geom = WindowCapture.GetClientGeometry(win);

        // Resolve even dimensions required by H.264 YUV 4:2:0
        CaptureRegion? evenRegion = null;
        int targetW, targetH;
        if (options.Region != null)
        {
            var r = options.Region.ResolveForClient(geom.ClientWidth, geom.ClientHeight, evenAlign: true);
            evenRegion = CaptureRegion.FromClientRect(r.X, r.Y, r.Width, r.Height, geom.ClientWidth, geom.ClientHeight);
            targetW = r.Width;
            targetH = r.Height;
        }
        else
        {
            targetW = Math.Max(16, geom.ClientWidth & ~1);
            targetH = Math.Max(16, geom.ClientHeight & ~1);
        }

        if (targetW < 16 || targetH < 16)
            throw new InvalidOperationException($"Selected capture area ({targetW}×{targetH}) is too small for H.264 video (minimum 16×16).");

        using var firstCapture = WindowCapture.CaptureClientArea(win, evenRegion);

        // Encode poster frame immediately from first frame
        byte[] posterPng;
        using (var ms = new MemoryStream())
        {
            firstCapture.Bitmap.Save(ms, ImageFormat.Png);
            posterPng = ms.ToArray();
        }

        bool isUnityWin = WindowCapture.IsGame(win.ProcessId, win.ProcessName, win.WindowTitle, win.WindowClass, options.ProcessName, options.WindowTitleFilter);

        // Kick off memory + OCR analysis on the starting frame asynchronously while video records
        Task<MemoryExtractionResult> memTask = options.EnableMemory && isUnityWin
            ? Task.Run(() => TacSimStateExtractor.Extract(win.ProcessId, win.ExecutablePath))
            : Task.FromResult(new MemoryExtractionResult
            {
                Attached = false,
                Status = isUnityWin ? "Disabled by --no-memory" : $"Non-Unity target ({win.ProcessName})"
            });

        // Clone bitmap for async OCR task since firstCapture is disposed upon return
        var ocrBmp = (Bitmap)firstCapture.Bitmap.Clone();
        Task<VisionAnalysisResult> visTask = Task.Run(async () =>
        {
            try { return await ScreenVisionAnalyzer.AnalyzeAsync(ocrBmp, options.EnableOcr); }
            finally { ocrBmp.Dispose(); }
        });

        Directory.CreateDirectory(store.OutputDirectory);
        string tempMp4 = Path.Combine(store.OutputDirectory, $".recording_{Guid.NewGuid():N}.mp4");

        return new VideoRecorder(
            store, options, win, firstCapture,
            targetW, targetH, evenRegion, posterPng,
            memTask, visTask, tempMp4);
    }

    private byte[] RentBuffer(int size) => _bufferPool.TryTake(out var buf) && buf.Length == size ? buf : new byte[size];

    private void ReturnBuffer(byte[] buf)
    {
        if (_bufferPool.Count < 6)
            _bufferPool.Add(buf);
    }

    private void RunEncoderLoop()
    {
        int targetFps = Math.Clamp(_options.TargetFps, 5, 60);
        MediaFoundationVideoWriter? writer = null;

        try
        {
            writer = new MediaFoundationVideoWriter(_tempMp4Path, _width, _height, targetFps);
            _usingHardwareEncoder = writer.UsingHardwareEncoder;
        }
        catch (Exception ex)
        {
            _encoderInitError = ex;
            try { _encoderReadySignal.Set(); } catch (ObjectDisposedException) { }
            return;
        }

        try { _encoderReadySignal.Set(); } catch (ObjectDisposedException) { }

        try
        {
            foreach (var packet in _encodeQueue.GetConsumingEnumerable())
            {
                try
                {
                    writer.WriteFrameBgra(packet.Pixels, packet.TimeHns, packet.DurationHns);
                    Interlocked.Increment(ref _frameCount);
                }
                finally
                {
                    ReturnBuffer(packet.Pixels);
                }
            }

            writer.Finish();
        }
        catch (Exception ex)
        {
            _workerError ??= ex;
        }
        finally
        {
            writer.Dispose();
        }
    }

    private void RunCaptureLoop(byte[] initialFrameBgra)
    {
        int targetFps = Math.Clamp(_options.TargetFps, 5, 60);
        double frameIntervalMs = 1000.0 / targetFps;
        long defaultDurHns = 10_000_000L / targetFps;
        int frameBytes = _width * _height * 4;

        WgcWindowCaptureSession? wgc = null;
        Bitmap? scratchWin = null;
        Bitmap? scratchFrame = null;
        byte[]? lastValidFrame = null;

        try
        {
            // Keep a copy of the latest frame so static screens still produce smooth keepalive frames
            lastValidFrame = new byte[frameBytes];
            Buffer.BlockCopy(initialFrameBgra, 0, lastValidFrame, 0, frameBytes);

            // Enqueue t=0 initial frame
            if (!_encodeQueue.TryAdd(new EncodedFramePacket(initialFrameBgra, 0, defaultDurHns)))
                ReturnBuffer(initialFrameBgra);

            wgc = WgcWindowCaptureSession.TryCreate(_window.Handle, out string? wgcErr);
            if (wgc != null)
            {
                _usingWgc = true;
            }
            else
            {
                _wgcFallbackReason = wgcErr;
            }

            long prevTimeHns = 0;
            long lastStaticEmitMs = 0;
            double nextTickMs = frameIntervalMs;
            int wgcConsecutiveMisses = 0;
            bool wgcDeliveredAnyFrame = false;

            while (!_stopSignal.IsSet && _workerError == null)
            {
                double waitMs = nextTickMs - _stopwatch.Elapsed.TotalMilliseconds;
                if (waitMs > 1.0)
                {
                    if (_stopSignal.Wait((int)Math.Min(waitMs, 25)))
                        break;
                    continue;
                }

                long nowHns = _stopwatch.ElapsedTicks * 10_000_000L / Stopwatch.Frequency;
                long nowMs = _stopwatch.ElapsedMilliseconds;
                var buf = RentBuffer(frameBytes);
                bool captured = false;

                if (wgc != null && !wgc.IsWindowClosed)
                {
                    captured = wgc.TryCopyLatestFrameBgra(
                        _width,
                        _height,
                        _appliedRegion,
                        buf,
                        waitTimeoutMs: Math.Clamp((int)(frameIntervalMs * 0.5), 4, 25));

                    if (captured)
                    {
                        wgcDeliveredAnyFrame = true;
                        wgcConsecutiveMisses = 0;
                        Buffer.BlockCopy(buf, 0, lastValidFrame, 0, frameBytes);
                    }
                    else
                    {
                        wgcConsecutiveMisses++;
                        if (!wgcDeliveredAnyFrame && wgcConsecutiveMisses > targetFps * 2)
                        {
                            // If WGC never delivered even one frame after ~2s, switch cleanly to GDI fallback
                            wgc.Dispose();
                            wgc = null;
                            _usingWgc = false;
                            _wgcFallbackReason = "WGC produced no frames; fell back to PrintWindow.";
                        }
                        else if (nowMs - lastStaticEmitMs >= Math.Max(frameIntervalMs, 100.0))
                        {
                            // When the game window is static (no DWM updates), emit keepalive frames from
                            // the last captured surface so clip length stays exact and smooth.
                            Buffer.BlockCopy(lastValidFrame, 0, buf, 0, frameBytes);
                            captured = true;
                            lastStaticEmitMs = nowMs;
                        }
                    }
                }
                else
                {
                    captured = WindowCapture.TryCaptureFrameBgra(
                        _window,
                        _appliedRegion,
                        _width,
                        _height,
                        buf,
                        ref scratchWin,
                        ref scratchFrame,
                        out bool usedFallback);

                    if (usedFallback) _usedScreenFallback = true;
                    if (captured)
                        Buffer.BlockCopy(buf, 0, lastValidFrame, 0, frameBytes);
                }

                if (captured)
                {
                    long durHns = Math.Clamp(nowHns - prevTimeHns, 10_000, 2_000_000);
                    // Non-blocking enqueue: drop only if the H.264 encoder queue is full so memory stays bounded
                    if (_encodeQueue.TryAdd(new EncodedFramePacket(buf, nowHns, durHns)))
                        prevTimeHns = nowHns;
                    else
                        ReturnBuffer(buf);
                }
                else
                {
                    ReturnBuffer(buf);
                }

                // Advance cadence without drifting when slightly behind
                double elapsedMs = _stopwatch.Elapsed.TotalMilliseconds;
                nextTickMs += frameIntervalMs;
                if (nextTickMs < elapsedMs)
                    nextTickMs = elapsedMs + frameIntervalMs;
            }
        }
        catch (Exception ex)
        {
            _workerError ??= ex;
        }
        finally
        {
            wgc?.Dispose();
            scratchWin?.Dispose();
            scratchFrame?.Dispose();
            try { _encodeQueue.CompleteAdding(); } catch (ObjectDisposedException) { }
        }
    }

    public async Task<CompletedVideo> StopAndSaveAsync()
    {
        if (_stopped)
            throw new InvalidOperationException("Video recording has already been stopped.");

        var finSw = Stopwatch.StartNew();
        _stopped = true;
        _stopSignal.Set();

        bool encoderJoined = false;
        await Task.Run(() =>
        {
            _captureThread.Join(TimeSpan.FromSeconds(10));
            try { _encodeQueue.CompleteAdding(); } catch (ObjectDisposedException) { }
            encoderJoined = _encoderThread.Join(TimeSpan.FromSeconds(30));
        }).ConfigureAwait(false);
        _stopwatch.Stop();

        if (!encoderJoined)
            throw new TimeoutException("Video encoder did not finish finalizing the MP4 within 30 seconds.");

        if (_workerError != null)
        {
            TryDeleteTemp();
            throw new InvalidOperationException($"Video encoding failed: {_workerError.Message}", _workerError);
        }

        if (!File.Exists(_tempMp4Path) || new FileInfo(_tempMp4Path).Length < 32)
        {
            TryDeleteTemp();
            throw new InvalidOperationException("Recorded MP4 video was empty.");
        }

        await Task.WhenAll(_memTask, _visTask).ConfigureAwait(false);
        var mem = _memTask.Result;
        var vis = _visTask.Result;
        if (_usedScreenFallback)
            mem.Warnings.Add("One or more video frames fell back to ScreenBitBlt because PrintWindow returned false.");
        if (!_usingWgc && !string.IsNullOrWhiteSpace(_wgcFallbackReason))
            mem.Warnings.Add($"Video capture fell back from WGC to GDI: {_wgcFallbackReason}");

        double durationSec = Math.Round(_stopwatch.Elapsed.TotalSeconds, 2);
        int frames = _frameCount;
        double avgFps = durationSec > 0.05 ? Math.Round(frames / durationSec, 1) : _options.TargetFps;

        int seq = _store.ReserveNextSequence();
        var naming = ScreenshotNamer.Infer(seq, mem.Hud, vis.Vision, _appliedRegion, isVideo: true);
        var panelFeedKeys = mem.Panels?.FeedKeys() ?? new List<string>();

        string codecLabel = _usingHardwareEncoder ? "H.264/MP4 (HW)" : "H.264/MP4 (SW)";
        var videoInfo = new VideoCaptureInfo
        {
            DurationSeconds = durationSec,
            FrameCount = frames,
            TargetFps = _options.TargetFps,
            AverageFps = avgFps,
            Codec = codecLabel
        };

        string captureMethod = _usingWgc
            ? "Windows.Graphics.Capture (D3D11)"
            : (_usedScreenFallback ? "PrintWindow+ScreenBitBlt" : "PrintWindow");

        var meta = new MetaChunk
        {
            Sequence = seq,
            FileName = naming.FileName,
            CapturedAtUtc = _capturedAtUtc,
            InferredTitle = naming.HumanTitle,
            InferredSlug = naming.Slug,
            Location = naming.Location,
            RoomId = naming.RoomId,
            Stage = naming.Stage,
            ActiveScreen = naming.ActiveScreen,
            OpenModals = naming.OpenModals,
            ActiveTabs = naming.ActiveTabs,
            Tags = naming.Tags,
            NamingSource = naming.NamingSource,
            MediaKind = "video",
            CaptureRegion = _appliedRegion,
            Video = videoInfo,
            Window = new WindowCaptureInfo
            {
                ProcessId = _window.ProcessId,
                ProcessName = _window.ProcessName,
                WindowTitle = _window.WindowTitle,
                WindowClass = _window.WindowClass,
                Width = _width,
                Height = _height,
                Dpi = _dpi,
                CaptureMethod = captureMethod,
                ExecutablePath = _window.ExecutablePath
            },
            Build = mem.Build,
            PanelFeedKeys = panelFeedKeys,
            AdvertisedPanelCount = mem.Panels?.AdvertisedPanels.Count ?? 0,
            Diagnostics = new CaptureDiagnostics
            {
                MemoryAttached = mem.Attached,
                MemoryStatus = mem.Status,
                MemoryReadMs = mem.ElapsedMs,
                CaptureMs = (long)_stopwatch.ElapsedMilliseconds,
                VisionMs = vis.ElapsedMs,
                OcrLineCount = vis.Vision.OcrLines.Count,
                UiCoverageRatio = vis.Vision.UiCoverageRatio,
                Warnings = mem.Warnings
            }
        };

        var sidecar = new VideoMetadataSidecar
        {
            SchemaVersion = 1,
            Meta = meta,
            Hud = mem.Hud,
            Panels = mem.Panels,
            Vision = vis.Vision
        };

        var entry = new SessionShotEntry
        {
            Sequence = seq,
            FileName = naming.FileName,
            MediaKind = "video",
            CapturedAtUtc = _capturedAtUtc,
            InferredTitle = naming.HumanTitle,
            Location = naming.Location,
            RoomId = naming.RoomId,
            Stage = naming.Stage,
            ActiveScreen = naming.ActiveScreen,
            OpenModals = naming.OpenModals,
            ActiveTabs = naming.ActiveTabs,
            Tags = naming.Tags,
            Width = _width,
            Height = _height,
            MemoryAttached = mem.Attached,
            WarningCount = mem.Warnings.Count,
            PanelFeedKeys = panelFeedKeys,
            CaptureRegion = _appliedRegion,
            DurationSeconds = durationSec,
            FrameCount = frames,
            AverageFps = avgFps
        };

        string savedPath = _store.SaveVideo(entry, _tempMp4Path, _posterPngBytes, sidecar);
        finSw.Stop();
        return new CompletedVideo(savedPath, meta, entry, finSw.ElapsedMilliseconds);
    }

    public void CancelAndDiscard()
    {
        if (!_stopped)
        {
            _stopped = true;
            _stopSignal.Set();
            _captureThread?.Join(TimeSpan.FromSeconds(5));
            try { _encodeQueue.CompleteAdding(); } catch (ObjectDisposedException) { }
            _encoderThread?.Join(TimeSpan.FromSeconds(5));
            _stopwatch.Stop();
        }
        TryDeleteTemp();
    }

    private void TryDeleteTemp()
    {
        try
        {
            if (File.Exists(_tempMp4Path))
                File.Delete(_tempMp4Path);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelAndDiscard();
        // Only dispose sync primitives when both worker threads have exited; otherwise
        // leave GC to reclaim them so a slow thread cannot crash with ObjectDisposedException.
        if (_captureThread?.IsAlive != true && _encoderThread?.IsAlive != true)
        {
            _stopSignal.Dispose();
            _encoderReadySignal.Dispose();
            _encodeQueue.Dispose();
        }
    }
}
