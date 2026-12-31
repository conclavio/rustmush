using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Compare;

public enum ShotMatchKind
{
    ExactScreenAndSize,
    ScreenOnly,
    SlugOrName,
    OnlyInA,
    OnlyInB
}

public enum StateDiffKind
{
    Added,
    Removed,
    Changed
}

public enum ClientParityStatus
{
    FullParity,
    Partial,
    SingleClient
}

public sealed record ShotPairMatch(
    string MatchKey,
    string DisplayLabel,
    ShotMatchKind Kind,
    SessionShotEntry? Left,
    string? LeftPath,
    SessionShotEntry? Right,
    string? RightPath);

public sealed record NormalizedRectF(double X, double Y, double Width, double Height);

public sealed class VisualDiffResult : IDisposable
{
    public int LeftWidth { get; init; }
    public int LeftHeight { get; init; }
    public int RightWidth { get; init; }
    public int RightHeight { get; init; }
    public int ComparedWidth { get; init; }
    public int ComparedHeight { get; init; }
    public bool SizeMismatch { get; init; }
    public long TotalPixels { get; init; }
    public long ChangedPixels { get; init; }
    public double ChangedPercent { get; init; }
    public double MeanAbsDiff { get; init; }
    public double SimilarityScore { get; init; }
    public List<NormalizedRectF> ChangedRegions { get; init; } = new();
    public Bitmap? HeatmapBitmap { get; init; }

    public void Dispose() => HeatmapBitmap?.Dispose();
}

public sealed record StateDiffEntry(
    string Chunk,
    string Path,
    StateDiffKind Kind,
    string? LeftValue,
    string? RightValue);

public sealed record StateDiffSummary(
    List<StateDiffEntry> Entries,
    List<string> ModalsAdded,
    List<string> ModalsRemoved,
    List<string> FeedsAdded,
    List<string> FeedsRemoved,
    List<string> FeedsChanged);

public sealed record ClientShotSlot(
    string ClientKind,
    string SessionName,
    SessionShotEntry Entry,
    string FilePath,
    HashSet<string> AdvertisedPanels,
    Dictionary<string, HashSet<string>> FeedFields);

public sealed record ParityFieldRow(
    string Category,
    string Key,
    bool InUnity,
    bool InWeb,
    bool InTerminal,
    ClientParityStatus Status);

public sealed record ScreenParityRow(
    string ScreenId,
    string DisplayTitle,
    ClientShotSlot? Unity,
    ClientShotSlot? Web,
    ClientShotSlot? Terminal,
    List<ParityFieldRow> Fields)
{
    public int ClientCount => (Unity != null ? 1 : 0) + (Web != null ? 1 : 0) + (Terminal != null ? 1 : 0);
    public int GapCount => Fields.Count(f => f.Status != ClientParityStatus.FullParity);
}

public sealed record SessionCompareReport(
    string SessionA,
    string SessionB,
    int MatchedPairs,
    int OnlyInA,
    int OnlyInB,
    int VisuallyChangedPairs,
    int StateChangedPairs,
    List<SessionCompareItemSummary> Items);

public sealed record SessionCompareItemSummary(
    string MatchKey,
    string DisplayLabel,
    string Kind,
    string? LeftFile,
    string? RightFile,
    double? ChangedPercent,
    double? SimilarityScore,
    bool SizeMismatch,
    int StateDiffCount);

/// <summary>
/// Pure-C# visual pixel-diff, structured PNG iTXt JSON state-diff, session pairing,
/// and 3-client (Unity / Web / Terminal) parity matrix engine.
/// </summary>
public static partial class ShotComparisonEngine
{
    private static readonly HashSet<string> VolatileKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "now_utc", "started_utc", "ask_again_utc", "capturedAtUtc", "captureMs", "visionMs",
        "memoryReadMs", "timestamp", "updatedAtUtc", "createdAtUtc", "processId", "sequence",
        "fileName", "netBadgeText"
    };

    [GeneratedRegex(@"^\d{3,4}_", RegexOptions.Compiled)]
    private static partial Regex SequencePrefixRegex();

    [GeneratedRegex(@"_(?:\d{3,4}x\d{2,4})$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex SizeSuffixRegex();

    /// <summary>
    /// Matches image shots between two sessions by catalog screen ID (and resolution), then slug/stem,
    /// preserving unmatched shots from both sessions.
    /// </summary>
    public static List<ShotPairMatch> MatchSessions(
        string sessionADir,
        IReadOnlyList<SessionShotEntry> leftShots,
        string sessionBDir,
        IReadOnlyList<SessionShotEntry> rightShots)
    {
        var leftImages = leftShots.Where(s => !s.IsVideo).ToList();
        var rightImages = rightShots.Where(s => !s.IsVideo).ToList();
        var usedRight = new HashSet<int>();
        var matches = new List<ShotPairMatch>();

        // Pass 1: exact (activeScreen, width, height)
        var leftMatched = new HashSet<int>();
        for (int i = 0; i < leftImages.Count; i++)
        {
            var l = leftImages[i];
            if (string.IsNullOrWhiteSpace(l.ActiveScreen)) continue;
            int rIdx = FindFirstUnused(rightImages, usedRight, r =>
                string.Equals(r.ActiveScreen, l.ActiveScreen, StringComparison.OrdinalIgnoreCase) &&
                r.Width == l.Width && r.Height == l.Height);
            if (rIdx >= 0)
            {
                leftMatched.Add(i);
                usedRight.Add(rIdx);
                var r = rightImages[rIdx];
                matches.Add(new ShotPairMatch(
                    MatchKey: $"{l.ActiveScreen}@{l.Width}x{l.Height}",
                    DisplayLabel: FormatMatchLabel(l.ActiveScreen!, l.Width, l.Height, r.Width, r.Height),
                    Kind: ShotMatchKind.ExactScreenAndSize,
                    Left: l,
                    LeftPath: Path.Combine(sessionADir, l.FileName),
                    Right: r,
                    RightPath: Path.Combine(sessionBDir, r.FileName)));
            }
        }

        // Pass 2: activeScreen ignoring resolution (great for comparing 1600x900 vs 2560x1080)
        for (int i = 0; i < leftImages.Count; i++)
        {
            if (leftMatched.Contains(i)) continue;
            var l = leftImages[i];
            if (string.IsNullOrWhiteSpace(l.ActiveScreen)) continue;
            int rIdx = FindFirstUnused(rightImages, usedRight, r =>
                string.Equals(r.ActiveScreen, l.ActiveScreen, StringComparison.OrdinalIgnoreCase));
            if (rIdx >= 0)
            {
                leftMatched.Add(i);
                usedRight.Add(rIdx);
                var r = rightImages[rIdx];
                matches.Add(new ShotPairMatch(
                    MatchKey: l.ActiveScreen!,
                    DisplayLabel: FormatMatchLabel(l.ActiveScreen!, l.Width, l.Height, r.Width, r.Height),
                    Kind: ShotMatchKind.ScreenOnly,
                    Left: l,
                    LeftPath: Path.Combine(sessionADir, l.FileName),
                    Right: r,
                    RightPath: Path.Combine(sessionBDir, r.FileName)));
            }
        }

        // Pass 3: normalized filename stem / title slug
        for (int i = 0; i < leftImages.Count; i++)
        {
            if (leftMatched.Contains(i)) continue;
            var l = leftImages[i];
            string lKey = NormalizeShotStem(l);
            int rIdx = FindFirstUnused(rightImages, usedRight, r =>
                string.Equals(NormalizeShotStem(r), lKey, StringComparison.OrdinalIgnoreCase));
            if (rIdx >= 0)
            {
                leftMatched.Add(i);
                usedRight.Add(rIdx);
                var r = rightImages[rIdx];
                matches.Add(new ShotPairMatch(
                    MatchKey: lKey,
                    DisplayLabel: FormatMatchLabel(l.InferredTitle, l.Width, l.Height, r.Width, r.Height),
                    Kind: ShotMatchKind.SlugOrName,
                    Left: l,
                    LeftPath: Path.Combine(sessionADir, l.FileName),
                    Right: r,
                    RightPath: Path.Combine(sessionBDir, r.FileName)));
            }
        }

        // Unmatched left
        for (int i = 0; i < leftImages.Count; i++)
        {
            if (leftMatched.Contains(i)) continue;
            var l = leftImages[i];
            matches.Add(new ShotPairMatch(
                MatchKey: NormalizeShotStem(l),
                DisplayLabel: $"{l.InferredTitle} (Only in A)",
                Kind: ShotMatchKind.OnlyInA,
                Left: l,
                LeftPath: Path.Combine(sessionADir, l.FileName),
                Right: null,
                RightPath: null));
        }

        // Unmatched right
        for (int j = 0; j < rightImages.Count; j++)
        {
            if (usedRight.Contains(j)) continue;
            var r = rightImages[j];
            matches.Add(new ShotPairMatch(
                MatchKey: NormalizeShotStem(r),
                DisplayLabel: $"{r.InferredTitle} (Only in B)",
                Kind: ShotMatchKind.OnlyInB,
                Left: null,
                LeftPath: null,
                Right: r,
                RightPath: Path.Combine(sessionBDir, r.FileName)));
        }

        return matches;
    }

    /// <summary>
    /// Fast LockBits perceptual pixel diff with optional heatmap rendering and coarse changed-region boxes.
    /// When dimensions differ, scales B to A's dimensions (capped at 2560px) while flagging SizeMismatch = true.
    /// </summary>
    public static VisualDiffResult ComputeVisualDiff(
        Bitmap left,
        Bitmap right,
        int channelThreshold = 10,
        bool buildHeatmap = true)
    {
        bool sizeMismatch = left.Width != right.Width || left.Height != right.Height;
        int w = left.Width;
        int h = left.Height;

        Bitmap? ownedLeft = null;
        Bitmap? ownedRight = null;
        Bitmap srcLeft = Ensure32bpp(left, w, h, ref ownedLeft);
        Bitmap srcRight = Ensure32bpp(right, w, h, ref ownedRight);

        try
        {
            int stride = w * 4;
            byte[] bufA = CopyBgraBytes(srcLeft);
            byte[] bufB = CopyBgraBytes(srcRight);
            byte[]? heat = buildHeatmap ? new byte[bufA.Length] : null;

            const int tileSize = 32;
            int tilesX = Math.Max(1, (w + tileSize - 1) / tileSize);
            int tilesY = Math.Max(1, (h + tileSize - 1) / tileSize);
            bool[] dirtyTiles = new bool[tilesX * tilesY];

            long totalPixels = (long)w * h;
            long changedPixels = 0;
            double sumAbsDiff = 0;
            double sumSqError = 0;

            for (int y = 0; y < h; y++)
            {
                int rowOff = y * stride;
                int ty = y / tileSize;
                for (int x = 0; x < w; x++)
                {
                    int off = rowOff + x * 4;
                    int db = Math.Abs(bufA[off] - bufB[off]);
                    int dg = Math.Abs(bufA[off + 1] - bufB[off + 1]);
                    int dr = Math.Abs(bufA[off + 2] - bufB[off + 2]);

                    // Weighted perceptual delta (luma-biased max/avg blend)
                    int maxDelta = Math.Max(dr, Math.Max(dg, db));
                    double weighted = (0.299 * dr + 0.587 * dg + 0.114 * db);
                    sumAbsDiff += weighted;
                    sumSqError += (dr * dr + dg * dg + db * db) / 3.0;

                    bool changed = maxDelta > channelThreshold;
                    if (changed)
                    {
                        changedPixels++;
                        dirtyTiles[ty * tilesX + (x / tileSize)] = true;
                        if (heat != null)
                        {
                            // Vivid magenta-to-yellow heat ramp by delta intensity
                            double t = Math.Clamp((maxDelta - channelThreshold) / (double)Math.Max(1, 255 - channelThreshold), 0.15, 1.0);
                            byte hr = 255;
                            byte hg = (byte)Math.Clamp((int)(40 + 185 * (1.0 - t)), 40, 235);
                            byte hb = (byte)Math.Clamp((int)(180 * t), 20, 220);
                            // Blend 78% heat over 22% right-side luma so structure stays readable
                            byte lum = (byte)((bufB[off + 2] * 30 + bufB[off + 1] * 59 + bufB[off] * 11) / 100);
                            heat[off] = (byte)(hb * 0.78 + lum * 0.22);
                            heat[off + 1] = (byte)(hg * 0.78 + lum * 0.22);
                            heat[off + 2] = (byte)(hr * 0.78 + lum * 0.22);
                            heat[off + 3] = 255;
                        }
                    }
                    else if (heat != null)
                    {
                        // Dimmed desaturated base so changed areas pop unmistakably
                        byte lum = (byte)((bufA[off + 2] * 30 + bufA[off + 1] * 59 + bufA[off] * 11) / 100);
                        byte dimmed = (byte)(lum * 0.34);
                        heat[off] = (byte)Math.Min(255, dimmed + 10);
                        heat[off + 1] = dimmed;
                        heat[off + 2] = dimmed;
                        heat[off + 3] = 255;
                    }
                }
            }

            Bitmap? heatBmp = null;
            if (heat != null)
            {
                heatBmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var rect = new Rectangle(0, 0, w, h);
                var bd = heatBmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int y = 0; y < h; y++)
                        Marshal.Copy(heat, y * stride, bd.Scan0 + y * bd.Stride, stride);
                }
                finally
                {
                    heatBmp.UnlockBits(bd);
                }
            }

            double changedPct = totalPixels > 0 ? (changedPixels * 100.0) / totalPixels : 0;
            double meanAbs = totalPixels > 0 ? sumAbsDiff / totalPixels : 0;
            double rmse = totalPixels > 0 ? Math.Sqrt(sumSqError / totalPixels) : 0;
            double similarity = Math.Clamp(1.0 - (rmse / 255.0), 0.0, 1.0);

            var regions = ClusterDirtyTiles(dirtyTiles, tilesX, tilesY, tileSize, w, h);

            return new VisualDiffResult
            {
                LeftWidth = left.Width,
                LeftHeight = left.Height,
                RightWidth = right.Width,
                RightHeight = right.Height,
                ComparedWidth = w,
                ComparedHeight = h,
                SizeMismatch = sizeMismatch,
                TotalPixels = totalPixels,
                ChangedPixels = changedPixels,
                ChangedPercent = Math.Round(changedPct, 3),
                MeanAbsDiff = Math.Round(meanAbs, 3),
                SimilarityScore = Math.Round(similarity, 4),
                ChangedRegions = regions,
                HeatmapBitmap = heatBmp
            };
        }
        finally
        {
            ownedLeft?.Dispose();
            ownedRight?.Dispose();
        }
    }

    /// <summary>
    /// Computes structured recursive JSON diffs across embedded `tacsim.hud` and `tacsim.panels` PNG chunks.
    /// </summary>
    public static StateDiffSummary ComputeStateDiffFromFiles(
        string? leftPngPath,
        string? rightPngPath,
        bool ignoreVolatileTimestamps = true)
    {
        var leftChunks = ReadChunksSafe(leftPngPath);
        var rightChunks = ReadChunksSafe(rightPngPath);
        return ComputeStateDiff(leftChunks, rightChunks, ignoreVolatileTimestamps);
    }

    public static StateDiffSummary ComputeStateDiff(
        IReadOnlyDictionary<string, PngTextChunk> leftChunks,
        IReadOnlyDictionary<string, PngTextChunk> rightChunks,
        bool ignoreVolatileTimestamps = true)
    {
        var entries = new List<StateDiffEntry>();
        foreach (string chunkKey in new[] { PngChunkKeywords.Hud, PngChunkKeywords.Panels })
        {
            var leftNode = TryParseChunkNode(leftChunks, chunkKey);
            var rightNode = TryParseChunkNode(rightChunks, chunkKey);
            DiffNodes(chunkKey, string.Empty, leftNode, rightNode, ignoreVolatileTimestamps, entries, maxEntries: 500);
        }

        // High-level modal & feed summaries
        var leftModals = ExtractOpenModalIds(TryParseChunkNode(leftChunks, PngChunkKeywords.Hud));
        var rightModals = ExtractOpenModalIds(TryParseChunkNode(rightChunks, PngChunkKeywords.Hud));
        var modalsAdded = rightModals.Except(leftModals, StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList();
        var modalsRemoved = leftModals.Except(rightModals, StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList();

        var leftFeeds = ExtractFeedMap(TryParseChunkNode(leftChunks, PngChunkKeywords.Panels), ignoreVolatileTimestamps);
        var rightFeeds = ExtractFeedMap(TryParseChunkNode(rightChunks, PngChunkKeywords.Panels), ignoreVolatileTimestamps);

        var feedsAdded = rightFeeds.Keys.Except(leftFeeds.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList();
        var feedsRemoved = leftFeeds.Keys.Except(rightFeeds.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(s => s).ToList();
        var feedsChanged = leftFeeds.Keys.Intersect(rightFeeds.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(k => !string.Equals(leftFeeds[k], rightFeeds[k], StringComparison.Ordinal))
            .OrderBy(s => s)
            .ToList();

        return new StateDiffSummary(entries, modalsAdded, modalsRemoved, feedsAdded, feedsRemoved, feedsChanged);
    }

    /// <summary>
    /// Attempts to classify a shot as "unity", "web", or "terminal" from its tags, window metadata,
    /// and panels chunk; returns <c>null</c> when no explicit client signal is present.
    /// </summary>
    public static string? TryDetectClientKind(SessionShotEntry entry, IReadOnlyDictionary<string, PngTextChunk>? chunks = null)
    {
        if (entry.Tags.Any(t => t.Equals("catalog-terminal", StringComparison.OrdinalIgnoreCase) ||
                                t.Equals("w11term", StringComparison.OrdinalIgnoreCase) ||
                                t.Equals("terminal", StringComparison.OrdinalIgnoreCase)))
            return "terminal";
        if (entry.Tags.Any(t => t.Equals("catalog-web", StringComparison.OrdinalIgnoreCase) ||
                                t.Equals("edge-web", StringComparison.OrdinalIgnoreCase) ||
                                t.Equals("web", StringComparison.OrdinalIgnoreCase)))
            return "web";
        if (entry.Tags.Any(t => t.Equals("catalog-unity", StringComparison.OrdinalIgnoreCase) ||
                                t.Equals("unity", StringComparison.OrdinalIgnoreCase)))
            return "unity";

        if (chunks != null)
        {
            if (TryParseChunkNode(chunks, PngChunkKeywords.Meta) is JsonObject metaObj &&
                metaObj["window"] is JsonObject winObj &&
                winObj["processName"] is JsonValue procVal &&
                procVal.TryGetValue<string>(out var proc) &&
                !string.IsNullOrWhiteSpace(proc))
            {
                if (proc.Contains("w11term", StringComparison.OrdinalIgnoreCase) ||
                    proc.Contains("mush-net-ssh", StringComparison.OrdinalIgnoreCase) ||
                    proc.Contains("WindowsTerminal", StringComparison.OrdinalIgnoreCase))
                    return "terminal";
                if (proc.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
                    proc.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                    proc.Contains("playwright", StringComparison.OrdinalIgnoreCase))
                    return "web";
                if (proc.Contains("TacSim", StringComparison.OrdinalIgnoreCase) ||
                    proc.Contains("Unity", StringComparison.OrdinalIgnoreCase))
                    return "unity";
            }
            if (TryParseChunkNode(chunks, PngChunkKeywords.Panels) is JsonObject panelsObj &&
                panelsObj["connection"] is JsonObject connObj &&
                connObj["connectedServer"] is JsonValue srvVal &&
                srvVal.TryGetValue<string>(out var server) &&
                server != null &&
                server.Contains("ssh", StringComparison.OrdinalIgnoreCase))
            {
                return "terminal";
            }
        }

        return null;
    }

    /// <summary>
    /// Classifies a shot as "unity", "web", or "terminal" from its tags, window metadata, and panels chunk.
    /// </summary>
    public static string DetectClientKind(SessionShotEntry entry, IReadOnlyDictionary<string, PngTextChunk>? chunks = null) =>
        TryDetectClientKind(entry, chunks) ?? "unity";

    /// <summary>
    /// Builds a 3-client (Unity / Web / Terminal) parity matrix from one or more sessions,
    /// comparing advertised panels, panelFeeds, portFeeds, and top-level data fields per screen.
    /// </summary>
    public static List<ScreenParityRow> BuildParityMatrix(
        IReadOnlyList<(string SessionName, string SessionDir, IReadOnlyList<SessionShotEntry> Shots)> sources) =>
        BuildParityMatrix(sources.Select(s => (s.SessionName, s.SessionDir, s.Shots, (string?)null)).ToList());

    public static List<ScreenParityRow> BuildParityMatrix(
        IReadOnlyList<(string SessionName, string SessionDir, IReadOnlyList<SessionShotEntry> Shots, string? RoleHint)> sources,
        int? expectedClientsOverride = null)
    {
        var byScreen = new Dictionary<string, (string Title, ClientShotSlot? Unity, ClientShotSlot? Web, ClientShotSlot? Terminal)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var (sessionName, sessionDir, shots, roleHint) in sources)
        {
            foreach (var shot in shots)
            {
                if (shot.IsVideo) continue;
                string filePath = Path.Combine(sessionDir, shot.FileName);
                var chunks = ReadChunksSafe(filePath);
                string? detected = TryDetectClientKind(shot, chunks);
                // When a session was explicitly chosen for a specific client slot, honor that slot's role;
                // when mixed or unassigned, auto-detect from tags/metadata.
                string client = !string.IsNullOrWhiteSpace(roleHint)
                    ? roleHint
                    : (detected ?? "unity");
                string screenId = !string.IsNullOrWhiteSpace(shot.ActiveScreen)
                    ? shot.ActiveScreen.Trim()
                    : NormalizeShotStem(shot);
                if (string.IsNullOrWhiteSpace(screenId)) continue;

                var (advertised, feedFields) = ExtractPanelSchema(TryParseChunkNode(chunks, PngChunkKeywords.Panels));
                var slot = new ClientShotSlot(client, sessionName, shot, filePath, advertised, feedFields);

                byScreen.TryGetValue(screenId, out var cur);
                string title = !string.IsNullOrWhiteSpace(cur.Title) ? cur.Title : shot.InferredTitle;
                switch (client)
                {
                    case "unity" when cur.Unity == null:
                        cur = (title, slot, cur.Web, cur.Terminal);
                        break;
                    case "web" when cur.Web == null:
                        cur = (title, cur.Unity, slot, cur.Terminal);
                        break;
                    case "terminal" when cur.Terminal == null:
                        cur = (title, cur.Unity, cur.Web, slot);
                        break;
                }
                byScreen[screenId] = cur;
            }
        }

        bool hasAnyUnity = byScreen.Values.Any(v => v.Unity != null);
        bool hasAnyWeb = byScreen.Values.Any(v => v.Web != null);
        bool hasAnyTerm = byScreen.Values.Any(v => v.Terminal != null);
        int matrixClients = Math.Max(1,
            expectedClientsOverride ?? ((hasAnyUnity ? 1 : 0) + (hasAnyWeb ? 1 : 0) + (hasAnyTerm ? 1 : 0)));

        var rows = new List<ScreenParityRow>();
        foreach (var kv in byScreen.OrderByDescending(k =>
            (k.Value.Unity != null ? 1 : 0) + (k.Value.Web != null ? 1 : 0) + (k.Value.Terminal != null ? 1 : 0))
            .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var (title, unity, web, term) = kv.Value;
            var fields = BuildParityFields(unity, web, term, matrixClients);
            rows.Add(new ScreenParityRow(kv.Key, title, unity, web, term, fields));
        }

        return rows;
    }

    /// <summary>
    /// Runs a full CLI-friendly batch comparison report between two sessions.
    /// </summary>
    public static SessionCompareReport RunSessionComparisonReport(
        string sessionAName,
        string sessionADir,
        IReadOnlyList<SessionShotEntry> leftShots,
        string sessionBName,
        string sessionBDir,
        IReadOnlyList<SessionShotEntry> rightShots,
        int channelThreshold = 10)
    {
        var pairs = MatchSessions(sessionADir, leftShots, sessionBDir, rightShots);
        var items = new List<SessionCompareItemSummary>();
        int matched = 0, onlyA = 0, onlyB = 0, visChanged = 0, stateChanged = 0;

        foreach (var pair in pairs)
        {
            if (pair.Kind == ShotMatchKind.OnlyInA)
            {
                onlyA++;
                items.Add(new SessionCompareItemSummary(pair.MatchKey, pair.DisplayLabel, pair.Kind.ToString(),
                    pair.Left?.FileName, null, null, null, false, 0));
                continue;
            }
            if (pair.Kind == ShotMatchKind.OnlyInB)
            {
                onlyB++;
                items.Add(new SessionCompareItemSummary(pair.MatchKey, pair.DisplayLabel, pair.Kind.ToString(),
                    null, pair.Right?.FileName, null, null, false, 0));
                continue;
            }

            matched++;
            double? pct = null;
            double? sim = null;
            bool mismatch = false;
            if (pair.LeftPath != null && pair.RightPath != null && File.Exists(pair.LeftPath) && File.Exists(pair.RightPath))
            {
                using var bmpA = LoadBitmapUnlocked(pair.LeftPath);
                using var bmpB = LoadBitmapUnlocked(pair.RightPath);
                using var diff = ComputeVisualDiff(bmpA, bmpB, channelThreshold, buildHeatmap: false);
                pct = diff.ChangedPercent;
                sim = diff.SimilarityScore;
                mismatch = diff.SizeMismatch;
                if (diff.ChangedPixels > 0) visChanged++;
            }

            var stateDiff = ComputeStateDiffFromFiles(pair.LeftPath, pair.RightPath, ignoreVolatileTimestamps: true);
            if (stateDiff.Entries.Count > 0) stateChanged++;

            items.Add(new SessionCompareItemSummary(
                pair.MatchKey,
                pair.DisplayLabel,
                pair.Kind.ToString(),
                pair.Left?.FileName,
                pair.Right?.FileName,
                pct,
                sim,
                mismatch,
                stateDiff.Entries.Count));
        }

        return new SessionCompareReport(sessionAName, sessionBName, matched, onlyA, onlyB, visChanged, stateChanged, items);
    }

    public static Bitmap LoadBitmapUnlocked(string filePath)
    {
        byte[] bytes = File.ReadAllBytes(filePath);
        using var ms = new MemoryStream(bytes);
        using var img = Image.FromStream(ms);
        return new Bitmap(img);
    }

    private static List<ParityFieldRow> BuildParityFields(ClientShotSlot? u, ClientShotSlot? w, ClientShotSlot? t, int expectedClients)
    {
        var allFeeds = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var allAdvertised = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        void Collect(ClientShotSlot? s)
        {
            if (s == null) return;
            foreach (string a in s.AdvertisedPanels) allAdvertised.Add(a);
            foreach (string f in s.FeedFields.Keys) allFeeds.Add(f);
        }
        Collect(u);
        Collect(w);
        Collect(t);

        int activeClients = (u != null ? 1 : 0) + (w != null ? 1 : 0) + (t != null ? 1 : 0);
        int targetClients = Math.Max(activeClients, expectedClients);
        var rows = new List<ParityFieldRow>();

        ClientParityStatus Classify(bool inU, bool inW, bool inT)
        {
            int count = (inU ? 1 : 0) + (inW ? 1 : 0) + (inT ? 1 : 0);
            if (targetClients > 1 && count == targetClients) return ClientParityStatus.FullParity;
            if (count <= 1) return ClientParityStatus.SingleClient;
            return ClientParityStatus.Partial;
        }

        foreach (string feed in allFeeds)
        {
            bool inU = u?.FeedFields.ContainsKey(feed) == true;
            bool inW = w?.FeedFields.ContainsKey(feed) == true;
            bool inT = t?.FeedFields.ContainsKey(feed) == true;
            rows.Add(new ParityFieldRow("Feed", feed, inU, inW, inT, Classify(inU, inW, inT)));

            // Top-level field parity within this feed (evaluate all fields so gaps are never silently dropped)
            var subFields = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (u != null && u.FeedFields.TryGetValue(feed, out var uf)) foreach (var k in uf) subFields.Add(k);
            if (w != null && w.FeedFields.TryGetValue(feed, out var wf)) foreach (var k in wf) subFields.Add(k);
            if (t != null && t.FeedFields.TryGetValue(feed, out var tf)) foreach (var k in tf) subFields.Add(k);
            foreach (string sf in subFields)
            {
                bool su = u != null && u.FeedFields.TryGetValue(feed, out var ufs) && ufs.Contains(sf);
                bool sw = w != null && w.FeedFields.TryGetValue(feed, out var wfs) && wfs.Contains(sf);
                bool st = t != null && t.FeedFields.TryGetValue(feed, out var tfs) && tfs.Contains(sf);
                rows.Add(new ParityFieldRow("Field", $"{feed}.{sf}", su, sw, st, Classify(su, sw, st)));
            }
        }

        foreach (string adv in allAdvertised)
        {
            bool inU = u?.AdvertisedPanels.Contains(adv) == true;
            bool inW = w?.AdvertisedPanels.Contains(adv) == true;
            bool inT = t?.AdvertisedPanels.Contains(adv) == true;
            rows.Add(new ParityFieldRow("Advertised", adv, inU, inW, inT, Classify(inU, inW, inT)));
        }

        return rows;
    }

    private static (HashSet<string> Advertised, Dictionary<string, HashSet<string>> FeedFields) ExtractPanelSchema(JsonNode? panelsNode)
    {
        var adv = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var feeds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        if (panelsNode is not JsonObject root) return (adv, feeds);

        if (root["advertisedPanels"] is JsonArray advArr)
        {
            foreach (var item in advArr)
            {
                string? s = item?.ToString();
                if (!string.IsNullOrWhiteSpace(s)) adv.Add(s);
            }
        }

        if (root["panelFeeds"] is JsonObject pfObj)
        {
            foreach (var kv in pfObj)
            {
                var set = GetOrCreateSet(feeds, kv.Key);
                if (kv.Value is JsonObject payload)
                {
                    foreach (var field in payload)
                        set.Add(field.Key);
                }
            }
        }

        if (root["portFeeds"] is JsonArray portArr)
        {
            foreach (var item in portArr)
            {
                if (item is not JsonObject row) continue;
                string? feedName = row["feed"]?.ToString();
                string? section = row["section"]?.ToString();
                if (string.IsNullOrWhiteSpace(feedName)) continue;
                string fullKey = string.IsNullOrWhiteSpace(section) ? feedName : $"{feedName}/{section}";
                var set = GetOrCreateSet(feeds, fullKey);
                if (row["data"] is JsonObject dataObj)
                {
                    foreach (var field in dataObj)
                        set.Add(field.Key);
                }
            }
        }

        // Standard top-level structured sections
        foreach (string sectionKey in new[] { "roomView", "questsPanel", "tradeAndShipState", "social", "offers" })
        {
            if (root[sectionKey] is JsonObject secObj && secObj.Count > 0)
            {
                var set = GetOrCreateSet(feeds, sectionKey);
                foreach (var f in secObj) set.Add(f.Key);
            }
            else if (root[sectionKey] is JsonArray secArr && secArr.Count > 0)
            {
                GetOrCreateSet(feeds, sectionKey);
            }
        }

        return (adv, feeds);
    }

    private static HashSet<string> GetOrCreateSet(Dictionary<string, HashSet<string>> dict, string key)
    {
        if (!dict.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            dict[key] = set;
        }
        return set;
    }

    private static void DiffNodes(
        string chunk,
        string path,
        JsonNode? left,
        JsonNode? right,
        bool ignoreVolatile,
        List<StateDiffEntry> output,
        int maxEntries)
    {
        if (output.Count >= maxEntries) return;
        if (left == null && right == null) return;
        if (left == null)
        {
            output.Add(new StateDiffEntry(chunk, path, StateDiffKind.Added, null, SummarizeNode(right)));
            return;
        }
        if (right == null)
        {
            output.Add(new StateDiffEntry(chunk, path, StateDiffKind.Removed, SummarizeNode(left), null));
            return;
        }

        if (left is JsonObject lo && right is JsonObject ro)
        {
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var kv in lo) keys.Add(kv.Key);
            foreach (var kv in ro) keys.Add(kv.Key);

            foreach (string key in keys)
            {
                if (ignoreVolatile && VolatileKeys.Contains(key)) continue;
                string childPath = string.IsNullOrEmpty(path) ? key : $"{path}.{key}";
                lo.TryGetPropertyValue(key, out var lv);
                ro.TryGetPropertyValue(key, out var rv);
                DiffNodes(chunk, childPath, lv, rv, ignoreVolatile, output, maxEntries);
                if (output.Count >= maxEntries) return;
            }
            return;
        }

        if (left is JsonArray la && right is JsonArray ra)
        {
            int max = Math.Max(la.Count, ra.Count);
            if (max > 40)
            {
                string ls = CanonicalJson(la, ignoreVolatile);
                string rs = CanonicalJson(ra, ignoreVolatile);
                if (!string.Equals(ls, rs, StringComparison.Ordinal))
                    output.Add(new StateDiffEntry(chunk, path, StateDiffKind.Changed, $"[{la.Count} items]", $"[{ra.Count} items]"));
                return;
            }
            for (int i = 0; i < max; i++)
            {
                string childPath = $"{path}[{i}]";
                DiffNodes(chunk, childPath, i < la.Count ? la[i] : null, i < ra.Count ? ra[i] : null, ignoreVolatile, output, maxEntries);
                if (output.Count >= maxEntries) return;
            }
            return;
        }

        string leftStr = left.ToJsonString();
        string rightStr = right.ToJsonString();
        if (!string.Equals(leftStr, rightStr, StringComparison.Ordinal))
        {
            output.Add(new StateDiffEntry(chunk, path, StateDiffKind.Changed, SummarizeNode(left), SummarizeNode(right)));
        }
    }

    private static string CanonicalJson(JsonNode? node, bool ignoreVolatile)
    {
        if (node == null) return "null";
        if (!ignoreVolatile) return node.ToJsonString();
        return StripVolatile(node)?.ToJsonString() ?? "null";
    }

    private static JsonNode? StripVolatile(JsonNode? node)
    {
        if (node == null) return null;
        if (node is JsonObject obj)
        {
            var clean = new JsonObject();
            foreach (var kv in obj)
            {
                if (VolatileKeys.Contains(kv.Key)) continue;
                clean[kv.Key] = StripVolatile(kv.Value);
            }
            return clean;
        }
        if (node is JsonArray arr)
        {
            var clean = new JsonArray();
            foreach (var item in arr)
                clean.Add(StripVolatile(item));
            return clean;
        }
        return node.DeepClone();
    }

    private static string SummarizeNode(JsonNode? node)
    {
        if (node == null) return "null";
        string raw = node.ToJsonString();
        return raw.Length <= 140 ? raw : raw[..137] + "...";
    }

    private static HashSet<string> ExtractOpenModalIds(JsonNode? hudNode)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (hudNode is JsonObject obj && obj["modals"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is JsonObject m &&
                    m["isOpen"] is JsonValue openVal &&
                    openVal.TryGetValue<bool>(out bool isOpen) &&
                    isOpen)
                {
                    string? id = m["id"]?.ToString() ?? m["displayName"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(id)) set.Add(id);
                }
            }
        }
        return set;
    }

    private static Dictionary<string, string> ExtractFeedMap(JsonNode? panelsNode, bool ignoreVolatile)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (panelsNode is not JsonObject obj) return map;

        if (obj["panelFeeds"] is JsonObject pf)
        {
            foreach (var kv in pf)
                map[kv.Key] = CanonicalJson(kv.Value, ignoreVolatile);
        }
        if (obj["portFeeds"] is JsonArray portArr)
        {
            foreach (var item in portArr)
            {
                if (item is not JsonObject row) continue;
                string? feedName = row["feed"]?.ToString();
                string? section = row["section"]?.ToString();
                if (string.IsNullOrWhiteSpace(feedName)) continue;
                string key = string.IsNullOrWhiteSpace(section) ? feedName : $"{feedName}/{section}";
                map[key] = CanonicalJson(row["data"], ignoreVolatile);
            }
        }
        return map;
    }

    private static Dictionary<string, PngTextChunk> ReadChunksSafe(string? pngPath)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !File.Exists(pngPath))
            return new Dictionary<string, PngTextChunk>(StringComparer.Ordinal);
        try
        {
            return PngMetadataCodec.ReadTextChunksFromFile(pngPath);
        }
        catch
        {
            return new Dictionary<string, PngTextChunk>(StringComparer.Ordinal);
        }
    }

    private static JsonNode? TryParseChunkNode(IReadOnlyDictionary<string, PngTextChunk> chunks, string key)
    {
        if (!chunks.TryGetValue(key, out var chunk) || string.IsNullOrWhiteSpace(chunk.Text))
            return null;
        try { return JsonNode.Parse(chunk.Text); }
        catch { return null; }
    }

    private static int FindFirstUnused(List<SessionShotEntry> list, HashSet<int> used, Func<SessionShotEntry, bool> predicate)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (!used.Contains(i) && predicate(list[i]))
                return i;
        }
        return -1;
    }

    private static string NormalizeShotStem(SessionShotEntry shot)
    {
        string stem = Path.GetFileNameWithoutExtension(shot.FileName);
        stem = SequencePrefixRegex().Replace(stem, string.Empty);
        stem = SizeSuffixRegex().Replace(stem, string.Empty);
        return stem.Trim('_', '-');
    }

    private static string FormatMatchLabel(string name, int lw, int lh, int rw, int rh)
    {
        if (lw > 0 && lh > 0 && rw > 0 && rh > 0)
        {
            return (lw == rw && lh == rh)
                ? $"{name} ({lw}×{lh})"
                : $"{name} ({lw}×{lh} → {rw}×{rh})";
        }
        return name;
    }

    private static Bitmap Ensure32bpp(Bitmap source, int targetW, int targetH, ref Bitmap? owned)
    {
        if (source.Width == targetW && source.Height == targetH && source.PixelFormat == PixelFormat.Format32bppArgb)
            return source;

        var copy = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(copy))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, 0, 0, targetW, targetH);
        }
        owned = copy;
        return copy;
    }

    private static byte[] CopyBgraBytes(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int rowBytes = w * 4;
        byte[] result = new byte[rowBytes * h];
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(bd.Scan0 + y * bd.Stride, result, y * rowBytes, rowBytes);
        }
        finally
        {
            bmp.UnlockBits(bd);
        }
        return result;
    }

    private static List<NormalizedRectF> ClusterDirtyTiles(bool[] dirty, int tilesX, int tilesY, int tileSize, int imgW, int imgH)
    {
        var visited = new bool[dirty.Length];
        var boxes = new List<NormalizedRectF>();
        var queue = new Queue<(int X, int Y)>();

        for (int ty = 0; ty < tilesY; ty++)
        {
            for (int tx = 0; tx < tilesX; tx++)
            {
                int idx = ty * tilesX + tx;
                if (!dirty[idx] || visited[idx]) continue;

                int minX = tx, maxX = tx, minY = ty, maxY = ty;
                visited[idx] = true;
                queue.Enqueue((tx, ty));
                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = cx + dx, ny = cy + dy;
                            if (nx < 0 || nx >= tilesX || ny < 0 || ny >= tilesY) continue;
                            int nIdx = ny * tilesX + nx;
                            if (dirty[nIdx] && !visited[nIdx])
                            {
                                visited[nIdx] = true;
                                queue.Enqueue((nx, ny));
                            }
                        }
                    }
                }

                double px = minX * tileSize;
                double py = minY * tileSize;
                double pw = Math.Min(imgW - px, (maxX - minX + 1) * tileSize);
                double ph = Math.Min(imgH - py, (maxY - minY + 1) * tileSize);
                boxes.Add(new NormalizedRectF(px / imgW, py / imgH, pw / imgW, ph / imgH));
            }
        }

        return boxes
            .OrderByDescending(b => b.Width * b.Height)
            .Take(24)
            .ToList();
    }
}
