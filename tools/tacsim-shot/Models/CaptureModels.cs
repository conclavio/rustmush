using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace TacSimShot.Models;

public static class TacSimJsonOptions
{
    public static readonly JsonSerializerOptions Pretty = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static readonly JsonSerializerOptions Compact = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

public static class PngChunkKeywords
{
    public const string Schema = "tacsim.schema";
    public const string Meta = "tacsim.meta";
    public const string Hud = "tacsim.hud";
    public const string Panels = "tacsim.panels";
    public const string Vision = "tacsim.vision";
    public const string Annotations = "tacsim.annotations";
}

public sealed class SchemaChunk
{
    public int Version { get; set; } = 1;
    public string Generator { get; set; } = "tacsim-shot";
    public List<string> Chunks { get; set; } = new();
    public string Description { get; set; } =
        "TacSim 3D design-review screenshot with embedded HUD, client panel state, and CV/OCR metadata.";
}

public sealed class MetaChunk
{
    public int Sequence { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string CapturedAtUtc { get; set; } = string.Empty;
    public string InferredTitle { get; set; } = string.Empty;
    public string InferredSlug { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public string? RoomId { get; set; }
    public string? Stage { get; set; }
    public string? ActiveScreen { get; set; }
    public List<string> OpenModals { get; set; } = new();
    public Dictionary<string, string> ActiveTabs { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public string NamingSource { get; set; } = string.Empty;
    public string? DesignNote { get; set; }
    public string? TriageStatus { get; set; }
    public string MediaKind { get; set; } = "image";
    public CaptureRegion? CaptureRegion { get; set; }
    public VideoCaptureInfo? Video { get; set; }
    public WindowCaptureInfo Window { get; set; } = new();
    public BuildManifestInfo? Build { get; set; }
    public CaptureDiagnostics Diagnostics { get; set; } = new();
    public List<string> PanelFeedKeys { get; set; } = new();
    public int AdvertisedPanelCount { get; set; }
}

public sealed class WindowCaptureInfo
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public string WindowClass { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public uint Dpi { get; set; }
    public string CaptureMethod { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
}

public sealed class BuildManifestInfo
{
    public string? Product { get; set; }
    public string? Target { get; set; }
    public string? Commit { get; set; }
    public string? ShortCommit { get; set; }
    public string? Branch { get; set; }
    public string? UnityVersion { get; set; }
    public string? BuiltAtUtc { get; set; }
}

public sealed class CaptureDiagnostics
{
    public bool MemoryAttached { get; set; }
    public string MemoryStatus { get; set; } = string.Empty;
    public long MemoryReadMs { get; set; }
    public long CaptureMs { get; set; }
    public long VisionMs { get; set; }
    public int OcrLineCount { get; set; }
    public double? UiCoverageRatio { get; set; }
    public List<string> Warnings { get; set; } = new();
}

public sealed class HudChunk
{
    public string? LocationText { get; set; }
    public string? ContextFocusText { get; set; }
    public string? StageLabel { get; set; }
    public string? RoomId { get; set; }
    public string? ShipAndClockText { get; set; }
    public string? NetBadgeText { get; set; }
    public string? ActiveHullRef { get; set; }
    public string? ActivePortHint { get; set; }
    public string? ActiveChatTab { get; set; }
    public bool IsLoginOverlayVisible { get; set; }
    public string? LoginSubScreen { get; set; }
    public bool IsCinematicHudActive { get; set; }
    public bool IsArrivalWelcomeVisible { get; set; }
    public string? ArrivalWelcomeNpcId { get; set; }
    public string? ArrivalWelcomeQuestKey { get; set; }
    public bool IsRoomQuestBannerVisible { get; set; }
    public string? RoomQuestBannerText { get; set; }
    public string? RoomQuestBannerNpcId { get; set; }
    public string? RoomQuestBannerKey { get; set; }
    public bool IsInteractBannerVisible { get; set; }
    public string? InteractTitle { get; set; }
    public string? InteractSubtitle { get; set; }
    public bool IsHelmFlightBarVisible { get; set; }
    public string? HelmStatus { get; set; }
    public string? HelmPrimarySummary { get; set; }
    public bool IsDockingHudVisible { get; set; }
    public string? DockingTelemetry { get; set; }
    public List<string> QuickActionSlots { get; set; } = new();
    public List<string> RoomNpcNames { get; set; } = new();
    public List<string> RoomAllActorNames { get; set; } = new();
    public List<ModalSnapshot> Modals { get; set; } = new();
    public List<ChatLogEntrySnapshot> RecentChatLog { get; set; } = new();
}

public sealed class ModalSnapshot
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsOpen { get; set; }
    public string? ActiveTab { get; set; }
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    public string? SecondaryHeader { get; set; }
    public string? BodyPreview { get; set; }
    public Dictionary<string, object?>? Extra { get; set; }
}

public sealed class ChatLogEntrySnapshot
{
    public string Tab { get; set; } = string.Empty;
    public string Line { get; set; } = string.Empty;
}

public sealed class PanelsChunk
{
    public ConnectionSnapshot? Connection { get; set; }
    public List<string> AdvertisedPanels { get; set; } = new();
    public Dictionary<string, JsonNode?> PanelFeeds { get; set; } = new();
    /// <summary>The sections of the port feeds that the client holds. The ones that a window shows come first.</summary>
    public List<PortFeedSnapshot> PortFeeds { get; set; } = new();
    /// <summary>The headers of the answers that the sections came in, by <see cref="PortFeedSnapshot.Answer"/>.</summary>
    public Dictionary<string, JsonNode?> PortFeedAnswers { get; set; } = new();
    public JsonNode? RoomView { get; set; }
    public JsonNode? QuestsPanel { get; set; }
    public JsonNode? TradeAndShipState { get; set; }
    /// <summary>What the offer buttons are drawn from: the offers, and the ids that the player dismissed.</summary>
    public JsonNode? Offers { get; set; }
    /// <summary>The sailing plan that is about to be filed, with the server's answer to it.</summary>
    public JsonNode? PlanDraft { get; set; }
    /// <summary>The question that the server waits for an answer to.</summary>
    public JsonNode? ServerRequest { get; set; }
    /// <summary>Who is online, the open mail folder and the chosen channel.</summary>
    public JsonNode? Social { get; set; }
    /// <summary>The mind workshop: the library, the loaded draft, the diagnostics and the reports.</summary>
    public JsonNode? MindWorkshop { get; set; }

    /// <summary>The feeds with data in this capture: each panel feed, and `feed/section` of the port feeds.</summary>
    public List<string> FeedKeys() =>
        (PanelFeeds?.Keys ?? Enumerable.Empty<string>())
            .Concat((PortFeeds ?? Enumerable.Empty<PortFeedSnapshot>()).Where(p => p?.Data != null).Select(p => p.Key))
            .Distinct()
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
}

/// <summary>One section of a port feed, as the client's PortFeedStore holds it.</summary>
public sealed class PortFeedSnapshot
{
    public string Feed { get; set; } = string.Empty;
    /// <summary>Null for a feed without sections: then the data is the whole answer.</summary>
    public string? Section { get; set; }
    public JsonNode? Params { get; set; }
    /// <summary>How many windows show it.</summary>
    public int Shown { get; set; }
    /// <summary>Loading, NoAnswer, Refused, NotHere or Data.</summary>
    public string? State { get; set; }
    /// <summary>It may have changed since it was sent.</summary>
    public bool Old { get; set; }
    public string? Trouble { get; set; }
    public JsonNode? Data { get; set; }
    /// <summary>The key of the answer's header in <see cref="PanelsChunk.PortFeedAnswers"/>.</summary>
    public string? Answer { get; set; }

    [JsonIgnore]
    public string Key => string.IsNullOrEmpty(Section) ? Feed : $"{Feed}/{Section}";
}

public sealed class ConnectionSnapshot
{
    public string? ConnectedServer { get; set; }
    public string? BaseHttpUrl { get; set; }
    public string? State { get; set; }
    public ulong LastSeq { get; set; }
    public string? ActiveCharacterId { get; set; }
    public string? ActiveCharacterName { get; set; }
    public int PanelFeedCount { get; set; }
}

public sealed class VisionChunk
{
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public bool OcrAvailable { get; set; }
    public string? OcrLanguage { get; set; }
    public string? InferredLocationOcr { get; set; }
    public string? InferredContextStripOcr { get; set; }
    public string? InferredModalTitleOcr { get; set; }
    public bool HasVisualModalOverlay { get; set; }
    public double UiCoverageRatio { get; set; }
    public NormalizedRect? EstimatedModalBounds { get; set; }
    public List<DetectedPanelBox> DetectedUiRegions { get; set; } = new();
    public List<OcrLineInfo> OcrLines { get; set; } = new();
}

public sealed class OcrLineInfo
{
    public string Text { get; set; } = string.Empty;
    public string Zone { get; set; } = string.Empty;
    public PixelRect PixelBounds { get; set; } = new();
    public NormalizedRect NormalizedBounds { get; set; } = new();
}

public sealed class DetectedPanelBox
{
    public string RegionKind { get; set; } = string.Empty;
    public double FillDensity { get; set; }
    public PixelRect PixelBounds { get; set; } = new();
    public NormalizedRect NormalizedBounds { get; set; } = new();
}

public sealed class PixelRect
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed class NormalizedRect
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>
/// A user-selected rectangular subsection of the TacSim 3D client area, stored in both
/// client pixels and normalized [0,1] coordinates so it survives window resizes cleanly.
/// </summary>
public sealed class CaptureRegion
{
    public PixelRect ClientPixels { get; set; } = new();
    public NormalizedRect Normalized { get; set; } = new();
    public int SourceClientWidth { get; set; }
    public int SourceClientHeight { get; set; }

    public static CaptureRegion FromClientRect(int x, int y, int width, int height, int clientWidth, int clientHeight)
    {
        clientWidth = Math.Max(1, clientWidth);
        clientHeight = Math.Max(1, clientHeight);
        int cx = Math.Clamp(x, 0, Math.Max(0, clientWidth - 1));
        int cy = Math.Clamp(y, 0, Math.Max(0, clientHeight - 1));
        int cw = Math.Clamp(width, 1, clientWidth - cx);
        int ch = Math.Clamp(height, 1, clientHeight - cy);
        return new CaptureRegion
        {
            ClientPixels = new PixelRect { X = cx, Y = cy, Width = cw, Height = ch },
            Normalized = new NormalizedRect
            {
                X = Math.Round(cx / (double)clientWidth, 5),
                Y = Math.Round(cy / (double)clientHeight, 5),
                Width = Math.Round(cw / (double)clientWidth, 5),
                Height = Math.Round(ch / (double)clientHeight, 5)
            },
            SourceClientWidth = clientWidth,
            SourceClientHeight = clientHeight
        };
    }

    public PixelRect ResolveForClient(int clientWidth, int clientHeight, bool evenAlign = false)
    {
        clientWidth = Math.Max(1, clientWidth);
        clientHeight = Math.Max(1, clientHeight);

        int x, y, w, h;
        if (SourceClientWidth == clientWidth && SourceClientHeight == clientHeight && ClientPixels.Width > 0 && ClientPixels.Height > 0)
        {
            x = ClientPixels.X;
            y = ClientPixels.Y;
            w = ClientPixels.Width;
            h = ClientPixels.Height;
        }
        else
        {
            x = (int)Math.Round(Normalized.X * clientWidth);
            y = (int)Math.Round(Normalized.Y * clientHeight);
            w = (int)Math.Round(Normalized.Width * clientWidth);
            h = (int)Math.Round(Normalized.Height * clientHeight);
        }

        x = Math.Clamp(x, 0, Math.Max(0, clientWidth - 2));
        y = Math.Clamp(y, 0, Math.Max(0, clientHeight - 2));
        int maxW = Math.Max(1, clientWidth - x);
        int maxH = Math.Max(1, clientHeight - y);
        w = Math.Clamp(w, Math.Min(2, maxW), maxW);
        h = Math.Clamp(h, Math.Min(2, maxH), maxH);

        if (evenAlign)
        {
            if (clientWidth >= 2) w = Math.Max(2, w & ~1);
            if (clientHeight >= 2) h = Math.Max(2, h & ~1);
            if (x + w > clientWidth) x = Math.Max(0, clientWidth - w);
            if (y + h > clientHeight) y = Math.Max(0, clientHeight - h);
        }

        return new PixelRect { X = x, Y = y, Width = w, Height = h };
    }

    public string FormatBadge() => $"{ClientPixels.Width}×{ClientPixels.Height}";
}

public sealed class VideoCaptureInfo
{
    public double DurationSeconds { get; set; }
    public int FrameCount { get; set; }
    public int TargetFps { get; set; }
    public double AverageFps { get; set; }
    public string Codec { get; set; } = "H.264/MP4";
    public string? PosterFileName { get; set; }
    public string? MetadataSidecarFileName { get; set; }
}

/// <summary>
/// Periodic state snapshot captured along a video or instant-replay timeline so frame-to-shot
/// extraction carries the live HUD/panel state closest to the playhead.
/// </summary>
public sealed class VideoStateTimelineSample
{
    public double OffsetSeconds { get; set; }
    public string? Location { get; set; }
    public string? RoomId { get; set; }
    public string? StageLabel { get; set; }
    public List<string> OpenModals { get; set; } = new();
    public Dictionary<string, string> ActiveTabs { get; set; } = new();
    public HudChunk? Hud { get; set; }
    public PanelsChunk? Panels { get; set; }
}

/// <summary>
/// Full metadata bundle saved beside an MP4 video clip (mirroring the PNG iTXt chunks).
/// </summary>
public sealed class VideoMetadataSidecar
{
    public int SchemaVersion { get; set; } = 1;
    public required MetaChunk Meta { get; set; }
    public HudChunk? Hud { get; set; }
    public PanelsChunk? Panels { get; set; }
    public VisionChunk? Vision { get; set; }
    public List<VideoStateTimelineSample>? StateTimeline { get; set; }
}

public sealed class SessionManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string SessionName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string CreatedAtUtc { get; set; } = string.Empty;
    public string UpdatedAtUtc { get; set; } = string.Empty;
    public int NextSequence { get; set; } = 1;
    public List<SessionShotEntry> Shots { get; set; } = new();
}

public sealed class SessionShotEntry
{
    public int Sequence { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string MediaKind { get; set; } = "image";
    public string CapturedAtUtc { get; set; } = string.Empty;
    public string InferredTitle { get; set; } = string.Empty;
    public string? DesignNote { get; set; }
    public string? TriageStatus { get; set; }
    public string Location { get; set; } = string.Empty;
    public string? RoomId { get; set; }
    public string? Stage { get; set; }
    public string? ActiveScreen { get; set; }
    public List<string> OpenModals { get; set; } = new();
    public Dictionary<string, string> ActiveTabs { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public int Width { get; set; }
    public int Height { get; set; }
    public long FileSizeBytes { get; set; }
    public bool MemoryAttached { get; set; }
    /// <summary>How many warnings the capture has in its diagnostics.</summary>
    public int WarningCount { get; set; }
    public int AnnotationCount { get; set; }
    public List<string> PanelFeedKeys { get; set; } = new();
    public List<string> ChunksPresent { get; set; } = new();
    public CaptureRegion? CaptureRegion { get; set; }
    public double? DurationSeconds { get; set; }
    public int? FrameCount { get; set; }
    public double? AverageFps { get; set; }
    public string? PosterFileName { get; set; }
    public string? MetadataSidecarFileName { get; set; }

    [JsonIgnore]
    public bool IsVideo => string.Equals(MediaKind, "video", StringComparison.OrdinalIgnoreCase)
                           || FileName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
}
