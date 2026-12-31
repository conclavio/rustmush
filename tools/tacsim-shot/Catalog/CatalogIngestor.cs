using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Text.RegularExpressions;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Catalog;

/// <summary>
/// Converts a raw screenshot + optional <c>.state.json</c> emitted by any
/// <see cref="IScreenCatalogRunner"/> into a first-class <c>tacsim-shot</c> session entry
/// with WinRT OCR/CV layout telemetry and all 5 RFC 2083 PNG <c>iTXt</c> metadata chunks.
/// </summary>
public static partial class CatalogIngestor
{
    private sealed class ExportedCatalogHeader
    {
        public string? ScreenId { get; set; }
        public string? OpenAt { get; set; }
        public string? Room { get; set; }
        public string? Words { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool ModelsImported { get; set; }
        public string? UnityVersion { get; set; }
    }

    private sealed class ExportedScreenState
    {
        public int SchemaVersion { get; set; } = 1;
        public ExportedCatalogHeader? Catalog { get; set; }
        public HudChunk? Hud { get; set; }
        public PanelsChunk? Panels { get; set; }
    }

    public static async Task<CompletedShot> IngestAsync(
        SessionStore store,
        ScreenCatalogEntry catalogEntry,
        CatalogScreenCapturedEvent captured,
        bool enableOcr,
        bool includeSizeInFileName)
    {
        if (!captured.Ok || string.IsNullOrEmpty(captured.PngPath) || !File.Exists(captured.PngPath))
            throw new InvalidOperationException($"Cannot ingest failed capture for '{catalogEntry.Id}': {captured.Error ?? "PNG missing"}");

        var sw = Stopwatch.StartNew();
        string capturedAtUtc = DateTime.UtcNow.ToString("O");

        byte[] rawPngBytes = await File.ReadAllBytesAsync(captured.PngPath).ConfigureAwait(false);
        int width = captured.Width;
        int height = captured.Height;

        // Parse optional in-process HUD & Panels state JSON
        ExportedScreenState? exported = null;
        var warnings = new List<string>();
        if (!string.IsNullOrEmpty(captured.StateJsonPath) && File.Exists(captured.StateJsonPath))
        {
            try
            {
                string stateText = await File.ReadAllTextAsync(captured.StateJsonPath).ConfigureAwait(false);
                exported = JsonSerializer.Deserialize<ExportedScreenState>(stateText, TacSimJsonOptions.Pretty);
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed reading exported state JSON: {ex.Message}");
            }
        }

        // Run local WinRT OCR + CV UI panel detection on the captured PNG
        VisionAnalysisResult vis;
        using (var ms = new MemoryStream(rawPngBytes))
        using (var bmp = new Bitmap(ms))
        {
            width = bmp.Width;
            height = bmp.Height;
            vis = await ScreenVisionAnalyzer.AnalyzeAsync(bmp, enableOcr).ConfigureAwait(false);
        }

        HudChunk? hud = exported?.Hud;
        PanelsChunk? panels = exported?.Panels;
        if (hud != null)
        {
            hud.Modals ??= new();
            hud.RecentChatLog ??= new();
        }
        if (panels != null)
        {
            panels.AdvertisedPanels ??= new();
            panels.PanelFeeds ??= new();
            panels.PortFeeds ??= new();
            panels.PortFeedAnswers ??= new();
        }
        bool modelsImported = exported?.Catalog?.ModelsImported ?? captured.ModelsImported;
        string? unityVersion = exported?.Catalog?.UnityVersion ?? captured.UnityVersion;

        int seq = store.ReserveNextSequence();
        string idSlug = Slugify(catalogEntry.Id);
        string sizeSuffix = includeSizeInFileName ? $"_{width}x{height}" : string.Empty;
        string fileName = $"{seq:D3}_{idSlug}{sizeSuffix}.png";
        string humanTitle = $"{catalogEntry.Group} — {catalogEntry.Title}";

        var openModals = new List<string>();
        var activeTabs = new Dictionary<string, string>();
        if (hud != null)
        {
            foreach (var modal in hud.Modals.Where(m => m != null && m.IsOpen))
            {
                openModals.Add(modal.Id);
                if (!string.IsNullOrWhiteSpace(modal.ActiveTab))
                    activeTabs[modal.Id] = modal.ActiveTab!;
            }
        }

        var tags = new List<string>
        {
            "catalog",
            Slugify(captured.ClientId),
            Slugify(catalogEntry.Group),
            idSlug
        };
        if (!modelsImported && string.Equals(captured.ClientId, "unity", StringComparison.OrdinalIgnoreCase))
            tags.Add("graybox");
        foreach (string modal in openModals)
            tags.Add(Slugify(modal));
        tags = tags.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var chunkNames = new List<string> { PngChunkKeywords.Schema, PngChunkKeywords.Meta };
        if (hud != null) chunkNames.Add(PngChunkKeywords.Hud);
        if (panels != null) chunkNames.Add(PngChunkKeywords.Panels);
        chunkNames.Add(PngChunkKeywords.Vision);

        var schemaChunk = new SchemaChunk
        {
            Version = 1,
            Generator = "tacsim-shot",
            Chunks = chunkNames,
            Description = $"Catalog screenshot '{catalogEntry.Id}' ({catalogEntry.Group}) with embedded HUD, client panel state, and CV/OCR metadata."
        };

        var panelFeedKeys = panels?.FeedKeys() ?? new List<string>();
        string location = !string.IsNullOrWhiteSpace(hud?.LocationText)
            ? hud!.LocationText!
            : catalogEntry.Group;

        var metaChunk = new MetaChunk
        {
            Sequence = seq,
            FileName = fileName,
            CapturedAtUtc = capturedAtUtc,
            InferredTitle = humanTitle,
            InferredSlug = $"{idSlug}{sizeSuffix}",
            Location = location,
            RoomId = hud?.RoomId ?? exported?.Catalog?.Room,
            Stage = hud?.StageLabel,
            ActiveScreen = catalogEntry.Id,
            OpenModals = openModals,
            ActiveTabs = activeTabs,
            Tags = tags,
            NamingSource = $"catalog:{captured.ClientId}",
            MediaKind = "image",
            Window = new WindowCaptureInfo
            {
                ProcessId = 0,
                ProcessName = captured.RunnerName,
                WindowTitle = $"TacSim 3D — {catalogEntry.Title}",
                WindowClass = "CatalogRunner",
                Width = width,
                Height = height,
                Dpi = 96,
                CaptureMethod = $"{captured.RunnerName} (RecordedPortServer)"
            },
            Build = new BuildManifestInfo
            {
                Product = "TacSim 3D (Fixture Catalog)",
                Target = captured.ClientId,
                UnityVersion = unityVersion
            },
            PanelFeedKeys = panelFeedKeys,
            AdvertisedPanelCount = panels?.AdvertisedPanels.Count ?? 0,
            Diagnostics = new CaptureDiagnostics
            {
                MemoryAttached = hud != null || panels != null,
                MemoryStatus = hud != null || panels != null
                    ? $"Exported in-process via {captured.RunnerName} (RecordedPortServer)"
                    : $"Visual-only catalog capture ({captured.RunnerName})",
                MemoryReadMs = 0,
                CaptureMs = 0,
                VisionMs = vis.ElapsedMs,
                OcrLineCount = vis.Vision.OcrLines.Count,
                UiCoverageRatio = vis.Vision.UiCoverageRatio,
                Warnings = warnings
            }
        };

        var chunksToWrite = new List<PngTextChunk>
        {
            new(PngChunkKeywords.Schema, JsonSerializer.Serialize(schemaChunk, TacSimJsonOptions.Pretty), Compressed: false),
            new(PngChunkKeywords.Meta, JsonSerializer.Serialize(metaChunk, TacSimJsonOptions.Pretty), Compressed: false)
        };
        if (hud != null)
            chunksToWrite.Add(new(PngChunkKeywords.Hud, JsonSerializer.Serialize(hud, TacSimJsonOptions.Compact), Compressed: true));
        if (panels != null)
            chunksToWrite.Add(new(PngChunkKeywords.Panels, JsonSerializer.Serialize(panels, TacSimJsonOptions.Compact), Compressed: true));
        chunksToWrite.Add(new(PngChunkKeywords.Vision, JsonSerializer.Serialize(vis.Vision, TacSimJsonOptions.Compact), Compressed: true));

        byte[] annotatedPng = PngMetadataCodec.InjectItxtChunks(rawPngBytes, chunksToWrite);
        var entry = new SessionShotEntry
        {
            Sequence = seq,
            FileName = fileName,
            MediaKind = "image",
            CapturedAtUtc = capturedAtUtc,
            InferredTitle = humanTitle,
            Location = location,
            RoomId = metaChunk.RoomId,
            Stage = metaChunk.Stage,
            ActiveScreen = catalogEntry.Id,
            OpenModals = openModals,
            ActiveTabs = activeTabs,
            Tags = tags,
            Width = width,
            Height = height,
            FileSizeBytes = annotatedPng.LongLength,
            MemoryAttached = metaChunk.Diagnostics.MemoryAttached,
            WarningCount = warnings.Count,
            PanelFeedKeys = panelFeedKeys,
            ChunksPresent = chunkNames
        };

        string savedPath = store.SaveShot(entry, annotatedPng);
        sw.Stop();
        return new CompletedShot(savedPath, metaChunk, entry, sw.ElapsedMilliseconds);
    }

    private static string Slugify(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "screen";
        string s = NonSlugRegex().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');
        return s.Length > 0 ? s : "screen";
    }

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonSlugRegex();
}
