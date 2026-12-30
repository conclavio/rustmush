using System.Drawing.Imaging;
using System.Text.Json;
using TacSimShot.Memory;
using TacSimShot.Models;
using TacSimShot.Naming;
using TacSimShot.Png;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Capture;

public sealed record CaptureOptions(
    string ProcessName = "RustMUSH_TacSim",
    string WindowTitleFilter = "TacSim 3D",
    bool EnableMemory = true,
    bool EnableOcr = true,
    CaptureRegion? Region = null);

public sealed record CompletedShot(
    string FilePath,
    MetaChunk Meta,
    SessionShotEntry Entry,
    long TotalMs,
    string? PictureWarning = null);

/// <summary>
/// End-to-end screenshot capture pipeline:
/// 1. Finds the TacSim 3D window and captures full client area (DPI-aware PrintWindow / BitBlt).
/// 2. Interrogates live TacSim Mono memory read-only for HUD chrome, open modals, and all panel feeds.
/// 3. Runs local WinRT OCR + pixel CV layout analysis on the captured frame.
/// 4. Infers ordered tutorial filename and embeds named PNG iTXt chunks directly into the PNG file.
/// 5. Persists sequence order to manifest.json and refreshes index.html.
/// </summary>
public static class CaptureOrchestrator
{
    public static async Task<CompletedShot> CaptureOnceAsync(SessionStore store, CaptureOptions options)
    {
        var totalSw = System.Diagnostics.Stopwatch.StartNew();

        var win = WindowCapture.FindTacSimWindow(options.ProcessName, options.WindowTitleFilter)
            ?? throw new InvalidOperationException(
                $"Could not find a visible '{options.WindowTitleFilter}' ({options.ProcessName}) window. Is TacSim 3D running?");

        using var capture = WindowCapture.CaptureClientArea(win, options.Region);
        string capturedAtUtc = DateTime.UtcNow.ToString("O");

        // Run read-only memory extraction and local CV/OCR in parallel!
        Task<MemoryExtractionResult> memTask = options.EnableMemory
            ? Task.Run(() => TacSimStateExtractor.Extract(win.ProcessId, win.ExecutablePath))
            : Task.FromResult(new MemoryExtractionResult { Attached = false, Status = "Disabled by --no-memory" });

        Task<VisionAnalysisResult> visTask = ScreenVisionAnalyzer.AnalyzeAsync(capture.Bitmap, options.EnableOcr);

        await Task.WhenAll(memTask, visTask);
        var mem = memTask.Result;
        var vis = visTask.Result;
        if (capture.Warning != null) mem.Warnings.Add(capture.Warning);

        int seq = store.ReserveNextSequence();
        var naming = ScreenshotNamer.Infer(seq, mem.Hud, vis.Vision, capture.AppliedRegion, isVideo: false);

        var chunksToWrite = new List<PngTextChunk>();
        var chunkNames = new List<string> { PngChunkKeywords.Schema, PngChunkKeywords.Meta };
        if (mem.Hud != null) chunkNames.Add(PngChunkKeywords.Hud);
        if (mem.Panels != null) chunkNames.Add(PngChunkKeywords.Panels);
        chunkNames.Add(PngChunkKeywords.Vision);

        var schemaChunk = new SchemaChunk
        {
            Version = 1,
            Generator = "tacsim-shot",
            Chunks = chunkNames
        };

        var panelFeedKeys = mem.Panels?.FeedKeys() ?? new List<string>();

        var metaChunk = new MetaChunk
        {
            Sequence = seq,
            FileName = naming.FileName,
            CapturedAtUtc = capturedAtUtc,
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
            MediaKind = "image",
            CaptureRegion = capture.AppliedRegion,
            Window = capture.Info,
            Build = mem.Build,
            PanelFeedKeys = panelFeedKeys,
            AdvertisedPanelCount = mem.Panels?.AdvertisedPanels.Count ?? 0,
            Diagnostics = new CaptureDiagnostics
            {
                MemoryAttached = mem.Attached,
                MemoryStatus = mem.Status,
                MemoryReadMs = mem.ElapsedMs,
                CaptureMs = capture.ElapsedMs,
                VisionMs = vis.ElapsedMs,
                OcrLineCount = vis.Vision.OcrLines.Count,
                UiCoverageRatio = vis.Vision.UiCoverageRatio,
                Warnings = mem.Warnings
            }
        };

        chunksToWrite.Add(new PngTextChunk(
            PngChunkKeywords.Schema,
            JsonSerializer.Serialize(schemaChunk, TacSimJsonOptions.Pretty),
            Compressed: false));

        chunksToWrite.Add(new PngTextChunk(
            PngChunkKeywords.Meta,
            JsonSerializer.Serialize(metaChunk, TacSimJsonOptions.Pretty),
            Compressed: false));

        if (mem.Hud != null)
        {
            chunksToWrite.Add(new PngTextChunk(
                PngChunkKeywords.Hud,
                JsonSerializer.Serialize(mem.Hud, TacSimJsonOptions.Compact),
                Compressed: true));
        }

        if (mem.Panels != null)
        {
            chunksToWrite.Add(new PngTextChunk(
                PngChunkKeywords.Panels,
                JsonSerializer.Serialize(mem.Panels, TacSimJsonOptions.Compact),
                Compressed: true));
        }

        chunksToWrite.Add(new PngTextChunk(
            PngChunkKeywords.Vision,
            JsonSerializer.Serialize(vis.Vision, TacSimJsonOptions.Compact),
            Compressed: true));

        byte[] rawPng;
        using (var ms = new MemoryStream())
        {
            capture.Bitmap.Save(ms, ImageFormat.Png);
            rawPng = ms.ToArray();
        }

        byte[] annotatedPng = PngMetadataCodec.InjectItxtChunks(rawPng, chunksToWrite);
        var entry = new SessionShotEntry
        {
            Sequence = seq,
            FileName = naming.FileName,
            MediaKind = "image",
            CapturedAtUtc = capturedAtUtc,
            InferredTitle = naming.HumanTitle,
            Location = naming.Location,
            RoomId = naming.RoomId,
            Stage = naming.Stage,
            ActiveScreen = naming.ActiveScreen,
            OpenModals = naming.OpenModals,
            ActiveTabs = naming.ActiveTabs,
            Tags = naming.Tags,
            Width = capture.Info.Width,
            Height = capture.Info.Height,
            FileSizeBytes = annotatedPng.LongLength,
            MemoryAttached = mem.Attached,
            WarningCount = mem.Warnings.Count,
            PanelFeedKeys = panelFeedKeys,
            ChunksPresent = chunkNames,
            CaptureRegion = capture.AppliedRegion
        };

        string outPath = store.SaveShot(entry, annotatedPng);
        totalSw.Stop();

        return new CompletedShot(outPath, metaChunk, entry, totalSw.ElapsedMilliseconds, capture.Warning);
    }
}
