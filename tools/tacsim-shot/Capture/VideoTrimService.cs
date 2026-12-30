using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using TacSimShot.Models;
using TacSimShot.Naming;
using TacSimShot.Png;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Capture;

/// <summary>
/// Video post-processing service supporting native Media Foundation MP4 trimming,
/// timeline-aware keyframe extraction to 5-chunk PNG shots, and looping animated GIF export.
/// </summary>
public static class VideoTrimService
{
    public static void TrimMp4(
        string sourceMp4Path,
        string destMp4Path,
        double startSeconds,
        double endSeconds,
        int targetFps = 24)
    {
        using var reader = new MediaFoundationVideoReader(sourceMp4Path);
        int evenW = Math.Max(16, reader.Width & ~1);
        int evenH = Math.Max(16, reader.Height & ~1);
        int fps = Math.Clamp(targetFps > 0 ? targetFps : (int)Math.Round(reader.Fps), 5, 60);

        byte[] bgra = new byte[evenW * evenH * 4];
        MediaFoundationVideoWriter? writer = null;
        DecodedVideoFrame? prev = null;
        long baseHns = 0;

        void WriteFrame(MediaFoundationVideoWriter w, DecodedVideoFrame f, long relHns, long durHns)
        {
            if (f.Bitmap.Width == evenW && f.Bitmap.Height == evenH)
            {
                WindowCapture.CopyBitmapToBgraBytes(f.Bitmap, bgra);
            }
            else
            {
                using var resized = new Bitmap(evenW, evenH, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(resized))
                    g.DrawImage(f.Bitmap, 0, 0, evenW, evenH);
                WindowCapture.CopyBitmapToBgraBytes(resized, bgra);
            }

            w.WriteFrameBgra(bgra, relHns, durHns);
        }

        try
        {
            foreach (var curr in reader.EnumerateFramesInRange(startSeconds, endSeconds, maxFps: fps, maxFrames: null))
            {
                if (prev == null)
                {
                    baseHns = curr.TimestampHns;
                    writer = new MediaFoundationVideoWriter(destMp4Path, evenW, evenH, fps);
                    prev = curr;
                    continue;
                }

                long relHns = Math.Max(0L, prev.TimestampHns - baseHns);
                long durHns = Math.Max(100_000L, curr.TimestampHns - prev.TimestampHns);
                WriteFrame(writer!, prev, relHns, durHns);
                prev.Dispose();
                prev = curr;
            }

            if (prev == null || writer == null)
                throw new InvalidOperationException("No video frames found within the selected trim range.");

            WriteFrame(writer, prev, Math.Max(0L, prev.TimestampHns - baseHns), Math.Max(100_000L, prev.DurationHns));
            writer.Finish();
        }
        catch
        {
            writer?.Dispose();
            writer = null;
            try { if (File.Exists(destMp4Path)) File.Delete(destMp4Path); } catch { }
            throw;
        }
        finally
        {
            prev?.Dispose();
            writer?.Dispose();
        }
    }

    public static CompletedVideo TrimIntoSession(
        SessionStore store,
        SessionShotEntry sourceEntry,
        double startSeconds,
        double endSeconds)
    {
        var sw = Stopwatch.StartNew();
        string srcMp4 = Path.Combine(store.OutputDirectory, sourceEntry.FileName);
        var srcSidecar = TryReadSidecar(store.OutputDirectory, sourceEntry);

        string tempMp4 = Path.Combine(store.OutputDirectory, $".trim-{Guid.NewGuid():N}.mp4");
        try
        {
            int fps = srcSidecar?.Meta.Video?.TargetFps ?? (int)Math.Round(sourceEntry.AverageFps ?? 24.0);
            TrimMp4(srcMp4, tempMp4, startSeconds, endSeconds, fps);

            byte[]? posterPng = null;
            int outW = sourceEntry.Width, outH = sourceEntry.Height;
            double outDur = Math.Max(0.1, endSeconds - startSeconds);
            using (var r = new MediaFoundationVideoReader(tempMp4))
            {
                outW = r.Width;
                outH = r.Height;
                if (r.DurationSeconds > 0.05) outDur = Math.Round(r.DurationSeconds, 2);
                using var first = r.ReadFrameAt(0);
                if (first != null)
                {
                    using var ms = new MemoryStream();
                    first.Bitmap.Save(ms, ImageFormat.Png);
                    posterPng = ms.ToArray();
                }
            }

            int seq = store.ReserveNextSequence();
            string baseStem = Path.GetFileNameWithoutExtension(sourceEntry.FileName);
            string trimSlug = baseStem.Length > 4 && char.IsDigit(baseStem[0]) && baseStem[3] == '_' ? baseStem[4..] : baseStem;
            string fileName = $"{seq:D3}_{trimSlug}_trim.mp4";

            var shiftedTimeline = srcSidecar?.StateTimeline?
                .Where(s => s.OffsetSeconds >= startSeconds - 1.0 && s.OffsetSeconds <= endSeconds + 0.5)
                .Select(s => new VideoStateTimelineSample
                {
                    OffsetSeconds = Math.Round(Math.Max(0, s.OffsetSeconds - startSeconds), 2),
                    Location = s.Location,
                    RoomId = s.RoomId,
                    StageLabel = s.StageLabel,
                    OpenModals = new List<string>(s.OpenModals),
                    ActiveTabs = new Dictionary<string, string>(s.ActiveTabs),
                    Hud = s.Hud,
                    Panels = s.Panels
                })
                .ToList();

            var nearestSample = FindNearestSample(srcSidecar?.StateTimeline, startSeconds);
            var tags = new List<string>(sourceEntry.Tags);
            if (!tags.Contains("video")) tags.Add("video");
            if (!tags.Contains("trimmed")) tags.Add("trimmed");

            var meta = new MetaChunk
            {
                Sequence = seq,
                FileName = fileName,
                CapturedAtUtc = DateTime.UtcNow.ToString("O"),
                InferredTitle = $"{sourceEntry.InferredTitle} [Trim {startSeconds:0.0}s–{endSeconds:0.0}s]",
                InferredSlug = $"{trimSlug}_trim",
                Location = nearestSample?.Location ?? sourceEntry.Location,
                RoomId = nearestSample?.RoomId ?? sourceEntry.RoomId,
                Stage = nearestSample?.StageLabel ?? sourceEntry.Stage,
                OpenModals = nearestSample?.OpenModals ?? new List<string>(sourceEntry.OpenModals),
                ActiveTabs = nearestSample?.ActiveTabs ?? new Dictionary<string, string>(sourceEntry.ActiveTabs),
                Tags = tags,
                NamingSource = "video-trim",
                MediaKind = "video",
                CaptureRegion = sourceEntry.CaptureRegion,
                Window = srcSidecar?.Meta.Window ?? new WindowCaptureInfo { Width = outW, Height = outH, CaptureMethod = "VideoTrim" },
                Video = new VideoCaptureInfo
                {
                    DurationSeconds = outDur,
                    FrameCount = Math.Max(1, (int)Math.Round(outDur * fps)),
                    TargetFps = fps,
                    AverageFps = fps
                }
            };

            var sidecar = new VideoMetadataSidecar
            {
                Meta = meta,
                Hud = nearestSample?.Hud ?? srcSidecar?.Hud,
                Panels = nearestSample?.Panels ?? srcSidecar?.Panels,
                Vision = srcSidecar?.Vision,
                StateTimeline = shiftedTimeline
            };

            var entry = new SessionShotEntry
            {
                Sequence = seq,
                FileName = fileName,
                MediaKind = "video",
                CapturedAtUtc = meta.CapturedAtUtc,
                InferredTitle = meta.InferredTitle,
                Location = meta.Location,
                RoomId = meta.RoomId,
                Stage = meta.Stage,
                ActiveScreen = sourceEntry.ActiveScreen,
                OpenModals = meta.OpenModals,
                ActiveTabs = meta.ActiveTabs,
                Tags = tags,
                Width = outW,
                Height = outH,
                MemoryAttached = sidecar.Hud != null,
                CaptureRegion = sourceEntry.CaptureRegion,
                DurationSeconds = outDur,
                FrameCount = meta.Video.FrameCount,
                AverageFps = fps
            };

            string finalPath = store.SaveVideo(entry, tempMp4, posterPng, sidecar);
            return new CompletedVideo(finalPath, meta, entry, sw.ElapsedMilliseconds);
        }
        catch
        {
            try { if (File.Exists(tempMp4)) File.Delete(tempMp4); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Extracts a single video frame into the active session as a full 5-chunk PNG shot,
    /// carrying over the nearest timeline state snapshot (`tacsim.hud` + `tacsim.panels`) and fresh OCR/CV.
    /// </summary>
    public static async Task<CompletedShot> ExtractFrameAsShotAsync(
        SessionStore store,
        SessionShotEntry sourceEntry,
        Bitmap frame,
        double timeSeconds,
        bool runOcr = true)
    {
        var sw = Stopwatch.StartNew();
        var sidecar = TryReadSidecar(store.OutputDirectory, sourceEntry);
        var nearest = FindNearestSample(sidecar?.StateTimeline, timeSeconds);
        var hud = nearest?.Hud ?? sidecar?.Hud;
        var panels = nearest?.Panels ?? sidecar?.Panels;
        var visRes = await ScreenVisionAnalyzer.AnalyzeAsync(frame, runOcr).ConfigureAwait(false);

        int seq = store.ReserveNextSequence();
        var naming = ScreenshotNamer.Infer(seq, hud, visRes.Vision, sourceEntry.CaptureRegion, isVideo: false);
        var tags = new List<string>(naming.Tags);
        if (!tags.Contains("extracted-frame")) tags.Add("extracted-frame");

        string fileName = $"{seq:D3}_{naming.Slug}_t{timeSeconds:0.0}s.png".Replace(',', '.');
        var meta = new MetaChunk
        {
            Sequence = seq,
            FileName = fileName,
            CapturedAtUtc = DateTime.UtcNow.ToString("O"),
            InferredTitle = $"{naming.HumanTitle} (Frame @ {timeSeconds:0.0}s)",
            InferredSlug = naming.Slug,
            Location = nearest?.Location ?? naming.Location,
            RoomId = nearest?.RoomId ?? naming.RoomId,
            Stage = nearest?.StageLabel ?? naming.Stage,
            ActiveScreen = naming.ActiveScreen,
            OpenModals = nearest?.OpenModals ?? naming.OpenModals,
            ActiveTabs = nearest?.ActiveTabs ?? naming.ActiveTabs,
            Tags = tags,
            NamingSource = "video-frame-extract",
            MediaKind = "image",
            CaptureRegion = sourceEntry.CaptureRegion,
            Window = new WindowCaptureInfo
            {
                ProcessName = sidecar?.Meta.Window.ProcessName ?? "video",
                Width = frame.Width,
                Height = frame.Height,
                CaptureMethod = $"ExtractedFrame({sourceEntry.FileName}@{timeSeconds:0.00}s)"
            },
            Build = sidecar?.Meta.Build,
            PanelFeedKeys = panels?.FeedKeys() ?? new(),
            AdvertisedPanelCount = panels?.AdvertisedPanels.Count ?? 0,
            Diagnostics = new CaptureDiagnostics
            {
                MemoryAttached = hud != null,
                MemoryStatus = nearest != null
                    ? $"Timeline snapshot @ {nearest.OffsetSeconds:0.0}s"
                    : (hud != null ? "Video start snapshot" : "No memory snapshot"),
                OcrLineCount = visRes.Vision.OcrLines.Count,
                UiCoverageRatio = visRes.Vision.UiCoverageRatio
            }
        };

        var chunkNames = new List<string> { PngChunkKeywords.Schema, PngChunkKeywords.Meta };
        var chunks = new List<PngTextChunk>();
        if (hud != null)
        {
            chunkNames.Add(PngChunkKeywords.Hud);
            chunks.Add(new PngTextChunk(PngChunkKeywords.Hud, JsonSerializer.Serialize(hud, TacSimJsonOptions.Compact), true));
        }
        if (panels != null)
        {
            chunkNames.Add(PngChunkKeywords.Panels);
            chunks.Add(new PngTextChunk(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), true));
        }
        chunkNames.Add(PngChunkKeywords.Vision);
        chunks.Add(new PngTextChunk(PngChunkKeywords.Vision, JsonSerializer.Serialize(visRes.Vision, TacSimJsonOptions.Compact), true));

        var schema = new SchemaChunk { Chunks = chunkNames };
        chunks.Insert(0, new PngTextChunk(PngChunkKeywords.Meta, JsonSerializer.Serialize(meta, TacSimJsonOptions.Pretty), false));
        chunks.Insert(0, new PngTextChunk(PngChunkKeywords.Schema, JsonSerializer.Serialize(schema, TacSimJsonOptions.Compact), false));

        byte[] rawPng;
        using (var ms = new MemoryStream())
        {
            frame.Save(ms, ImageFormat.Png);
            rawPng = ms.ToArray();
        }
        byte[] finalPng = PngMetadataCodec.InjectItxtChunks(rawPng, chunks);

        var entry = new SessionShotEntry
        {
            Sequence = seq,
            FileName = fileName,
            MediaKind = "image",
            CapturedAtUtc = meta.CapturedAtUtc,
            InferredTitle = meta.InferredTitle,
            Location = meta.Location,
            RoomId = meta.RoomId,
            Stage = meta.Stage,
            ActiveScreen = meta.ActiveScreen,
            OpenModals = meta.OpenModals,
            ActiveTabs = meta.ActiveTabs,
            Tags = tags,
            Width = frame.Width,
            Height = frame.Height,
            FileSizeBytes = finalPng.LongLength,
            MemoryAttached = hud != null,
            PanelFeedKeys = meta.PanelFeedKeys,
            ChunksPresent = chunkNames,
            CaptureRegion = sourceEntry.CaptureRegion
        };

        string savedPath = store.SaveShot(entry, finalPng);
        return new CompletedShot(savedPath, meta, entry, sw.ElapsedMilliseconds);
    }

    public static int ExportAnimatedGif(
        string sourceMp4Path,
        string destGifPath,
        double startSeconds,
        double endSeconds,
        int fps = 10,
        int maxWidth = 960)
    {
        int clampedFps = Math.Clamp(fps, 2, 20);
        int fallbackDelayMs = 1000 / clampedFps;
        using var reader = new MediaFoundationVideoReader(sourceMp4Path);
        double end = endSeconds > startSeconds ? endSeconds : Math.Max(startSeconds + 0.1, reader.DurationSeconds);

        AnimatedGifEncoder? encoder = null;
        DecodedVideoFrame? prev = null;
        int written = 0;

        try
        {
            foreach (var curr in reader.EnumerateFramesInRange(startSeconds, end, maxFps: clampedFps, maxFrames: 300))
            {
                if (prev == null)
                {
                    (int dstW, int dstH) = AnimatedGifEncoder.ComputeScaledDimensions(curr.Bitmap.Width, curr.Bitmap.Height, maxWidth);
                    encoder = new AnimatedGifEncoder(File.Create(destGifPath), dstW, dstH);
                    prev = curr;
                    continue;
                }

                int delay = Math.Clamp((int)Math.Round((curr.TimeSeconds - prev.TimeSeconds) * 1000.0), 30, 1000);
                encoder!.AddFrame(prev.Bitmap, delay);
                written++;
                prev.Dispose();
                prev = curr;
            }

            if (prev == null || encoder == null)
                throw new InvalidOperationException("No video frames could be decoded for GIF export.");

            encoder.AddFrame(prev.Bitmap, fallbackDelayMs);
            written++;
            encoder.Finish();
            return written;
        }
        catch
        {
            encoder?.Dispose();
            encoder = null;
            try { if (File.Exists(destGifPath)) File.Delete(destGifPath); } catch { }
            throw;
        }
        finally
        {
            prev?.Dispose();
            encoder?.Dispose();
        }
    }

    public static VideoMetadataSidecar? TryReadSidecar(string sessionDir, SessionShotEntry entry)
    {
        string sidecarName = !string.IsNullOrEmpty(entry.MetadataSidecarFileName)
            ? entry.MetadataSidecarFileName
            : $"{Path.GetFileNameWithoutExtension(entry.FileName)}.tacsim.json";
        string path = Path.Combine(sessionDir, sidecarName);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<VideoMetadataSidecar>(File.ReadAllText(path), TacSimJsonOptions.Pretty); }
        catch { return null; }
    }

    public static VideoStateTimelineSample? FindNearestSample(List<VideoStateTimelineSample>? timeline, double timeSeconds)
    {
        if (timeline == null || timeline.Count == 0) return null;
        VideoStateTimelineSample best = timeline[0];
        double bestDist = Math.Abs(best.OffsetSeconds - timeSeconds);
        for (int i = 1; i < timeline.Count; i++)
        {
            double d = Math.Abs(timeline[i].OffsetSeconds - timeSeconds);
            if (d < bestDist)
            {
                bestDist = d;
                best = timeline[i];
            }
        }
        return best;
    }
}
