using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Audit;

public sealed record StyleDnaOptions(
    double MaxGameplayChromeRatio = 0.45,
    double MaxModalChromeRatio = 0.75,
    double MergeColorDistance = 16.0,
    int MaxVariantsPerFamily = 3,
    int TargetTypeRampSteps = 5,
    double MinReadableFontPx = 11.0,
    int SampleStridePx = 4);

public sealed record PaletteSwatchCluster(
    string Hex,
    int R,
    int G,
    int B,
    string Family,
    string SemanticRole,
    double PixelShare,
    int ScreenCount,
    int MergedBucketCount,
    List<string> SampleScreens);

public sealed record PaletteFamilySummary(
    string Family,
    string TokenPrefix,
    int DistinctSwatchCount,
    bool HasDrift,
    double TotalPixelShare,
    List<PaletteSwatchCluster> Swatches);

public sealed record TypeRampBucket(
    int HeightPx,
    int LineCount,
    int ScreenCount,
    double Share,
    string AssignedStep);

public sealed record TypeRampStep(
    string Role,
    int CenterPx,
    int MinPx,
    int MaxPx,
    int LineCount,
    int ScreenCount,
    double Share);

public sealed record TypographyAuditSummary(
    int TotalOcrLines,
    int DistinctRawHeights,
    int ClusteredStepCount,
    double SubMinimumRatio,
    int HeaderMinPx,
    int HeaderMaxPx,
    bool HasHeaderSizeDrift,
    int Score,
    List<TypeRampBucket> Histogram,
    List<TypeRampStep> ClusteredSteps,
    List<TypeRampStep> RecommendedRamp);

public sealed record ScreenChromeMetric(
    int Sequence,
    string FileName,
    string Title,
    string ClientKind,
    bool HasModal,
    double UiCoverageRatio,
    int OcrLineCount,
    int DetectedRegionCount,
    bool ExceedsBudget,
    double BudgetThreshold,
    bool HasVisionTelemetry = true);

public sealed record ChromeBudgetSummary(
    int GameplayScreenCount,
    int ModalScreenCount,
    int GameplayOverBudgetCount,
    int ModalOverBudgetCount,
    double MedianGameplayCoverage,
    double P90GameplayCoverage,
    double MaxGameplayCoverage,
    double MedianModalCoverage,
    int Score,
    List<ScreenChromeMetric> RankedScreens);

public sealed record StyleDnaFinding(
    string Category,
    AuditSeverity Severity,
    string Title,
    string Detail,
    List<int> AffectedSequences);

public sealed record StyleDnaReport(
    string SessionName,
    string AnalyzedAtUtc,
    int TotalShots,
    int OverallScore,
    int PaletteScore,
    int TypographyScore,
    int ChromeScore,
    int TotalDistinctSwatches,
    int DriftingFamilyCount,
    List<PaletteFamilySummary> PaletteFamilies,
    TypographyAuditSummary Typography,
    ChromeBudgetSummary Chrome,
    List<StyleDnaFinding> Findings);

/// <summary>
/// Cross-screen Style DNA &amp; visual consistency analyzer. Quantizes UI panel/chrome/text/accent
/// colors to detect palette drift, clusters OCR line heights into a typography ramp histogram,
/// ranks screens against a 3D viewport chrome budget, and emits starter design tokens + a visual
/// swatch card PNG.
/// </summary>
public static class StyleDnaAnalyzer
{
    private static readonly (string Family, string Prefix, string Role)[] OrderedFamilies =
    [
        ("Dark Surfaces", "surface", "panel-surface"),
        ("Borders & Chrome", "chrome", "border-chrome"),
        ("Text & Highlights", "text", "foreground-text"),
        ("Blue / Cyan Accents", "accent", "primary-accent"),
        ("Amber / Gold Warnings", "warning", "status-warning"),
        ("Green / Success", "success", "status-success"),
        ("Red / Danger", "danger", "status-danger"),
        ("Purple / Misc Accents", "accentAlt", "secondary-accent")
    ];

    private sealed class ColorBucketAcc
    {
        public long Count;
        public long SumR;
        public long SumG;
        public long SumB;
        public HashSet<int> Sequences { get; } = new();
        public List<string> SampleScreens { get; } = new();

        public int AvgR => Count > 0 ? (int)Math.Round(SumR / (double)Count) : 0;
        public int AvgG => Count > 0 ? (int)Math.Round(SumG / (double)Count) : 0;
        public int AvgB => Count > 0 ? (int)Math.Round(SumB / (double)Count) : 0;
    }

    private sealed class HeightAcc
    {
        public int LineCount;
        public HashSet<int> Sequences { get; } = new();
    }

    public static StyleDnaReport AnalyzeSession(
        string sessionName,
        string sessionDir,
        IReadOnlyList<SessionShotEntry> shots,
        StyleDnaOptions? options = null,
        CancellationToken ct = default)
    {
        var opts = options ?? new StyleDnaOptions();
        var imageShots = shots.Where(s => s != null && !s.IsVideo).OrderBy(s => s.Sequence).ToList();
        string normSessionRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessionDir)) + Path.DirectorySeparatorChar;

        var colorBuckets = new Dictionary<int, ColorBucketAcc>();
        long totalColorSamples = 0;

        var heightMap = new Dictionary<int, HeightAcc>();
        var headerHeights = new List<int>();
        var headerHeightSeqs = new Dictionary<int, List<int>>();
        var subMinSeqs = new HashSet<int>();
        int totalOcrLines = 0;
        int subMinOcrLines = 0;

        var chromeMetrics = new List<ScreenChromeMetric>();
        var findings = new List<StyleDnaFinding>();

        foreach (var shot in imageShots)
        {
            ct.ThrowIfCancellationRequested();
            if (!SessionStore.IsSafeBareFileName(shot.FileName)) continue;
            string pngPath = Path.GetFullPath(Path.Combine(sessionDir, shot.FileName));
            if (!pngPath.StartsWith(normSessionRoot, StringComparison.OrdinalIgnoreCase)) continue;

            var chunks = ReadChunksSafe(pngPath);
            var hud = TryDeserialize<HudChunk>(chunks, PngChunkKeywords.Hud);
            var vision = TryDeserialize<VisionChunk>(chunks, PngChunkKeywords.Vision);
            string clientKind = ShotComparisonEngine.DetectClientKind(shot, chunks);
            string title = shot.InferredTitle ?? shot.FileName;
            string screenLabel = !string.IsNullOrWhiteSpace(shot.ActiveScreen) ? shot.ActiveScreen! : title;

            // 1. Typography collection from tacsim.vision OCR boxes
            int imgH = vision?.ImageHeight > 0 ? vision.ImageHeight : Math.Max(1, shot.Height);
            if (vision?.OcrLines is { Count: > 0 } ocrLines)
            {
                foreach (var line in ocrLines)
                {
                    if (line == null || string.IsNullOrWhiteSpace(line.Text) || line.Text.Trim().Length < 2) continue;
                    double pixH = line.PixelBounds?.Height ?? 0;
                    double normH = line.NormalizedBounds?.Height ?? 0;
                    double rawH = pixH > 0 ? pixH : normH * imgH;
                    if (!double.IsFinite(rawH) || rawH < 5.0 || rawH > 96.0) continue;

                    int pxH = (int)Math.Round(rawH);
                    totalOcrLines++;
                    if (rawH < opts.MinReadableFontPx)
                    {
                        subMinOcrLines++;
                        subMinSeqs.Add(shot.Sequence);
                    }

                    if (!heightMap.TryGetValue(pxH, out var acc))
                    {
                        acc = new HeightAcc();
                        heightMap[pxH] = acc;
                    }
                    acc.LineCount++;
                    acc.Sequences.Add(shot.Sequence);

                    bool isTopLeftHeader =
                        string.Equals(line.Zone, "TopLeft", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(line.Zone, "LocationHeader", StringComparison.OrdinalIgnoreCase) ||
                        (line.NormalizedBounds != null && line.NormalizedBounds.Y <= 0.08 && line.NormalizedBounds.X <= 0.38 && line.Text.Trim().Length >= 4);
                    if (isTopLeftHeader)
                    {
                        headerHeights.Add(pxH);
                        if (!headerHeightSeqs.TryGetValue(pxH, out var seqs))
                        {
                            seqs = new List<int>();
                            headerHeightSeqs[pxH] = seqs;
                        }
                        if (!seqs.Contains(shot.Sequence)) seqs.Add(shot.Sequence);
                    }
                }
            }

            // 2. Chrome vs Viewport budget metric (3D gameplay viewport budget applies only to Unity)
            bool hasModal = (shot.OpenModals?.Count ?? 0) > 0
                || (hud?.Modals?.Any(m => m != null && m.IsOpen) == true)
                || hud?.IsLoginOverlayVisible == true
                || vision?.HasVisualModalOverlay == true;

            bool hasVision = vision != null;
            bool isUnity = string.Equals(clientKind, "unity", StringComparison.OrdinalIgnoreCase);
            double coverage = vision?.UiCoverageRatio ?? 0.0;
            double budget = hasModal ? opts.MaxModalChromeRatio : opts.MaxGameplayChromeRatio;
            bool overBudget = hasVision && (hasModal || isUnity) && coverage > budget;

            chromeMetrics.Add(new ScreenChromeMetric(
                Sequence: shot.Sequence,
                FileName: shot.FileName,
                Title: title,
                ClientKind: clientKind,
                HasModal: hasModal,
                UiCoverageRatio: coverage,
                OcrLineCount: vision?.OcrLines?.Count ?? 0,
                DetectedRegionCount: vision?.DetectedUiRegions?.Count ?? 0,
                ExceedsBudget: overBudget,
                BudgetThreshold: budget,
                HasVisionTelemetry: hasVision));

            // 3. Palette pixel quantization over UI chrome/modal/OCR regions
            if (File.Exists(pngPath))
            {
                try
                {
                    using var bmp = ShotComparisonEngine.LoadBitmapUnlocked(pngPath);
                    totalColorSamples += SampleShotPalette(bmp, vision, shot.Sequence, screenLabel, opts, colorBuckets);
                }
                catch { }
            }
        }

        // Build Palette Drift analysis
        var (paletteFamilies, totalDistinctSwatches, driftingFamilies, paletteScore) =
            BuildPaletteAudit(colorBuckets, totalColorSamples, imageShots.Count, opts, findings);

        // Build Typography Ramp analysis
        var typography = BuildTypographyAudit(
            heightMap, totalOcrLines, subMinOcrLines, subMinSeqs, headerHeights, headerHeightSeqs, opts, findings);

        // Build Chrome vs Viewport analysis
        var chrome = BuildChromeAudit(chromeMetrics, opts, findings);

        int overallScore = imageShots.Count == 0
            ? 100
            : (int)Math.Clamp(Math.Round(paletteScore * 0.40 + typography.Score * 0.30 + chrome.Score * 0.30), 0, 100);

        return new StyleDnaReport(
            SessionName: sessionName,
            AnalyzedAtUtc: DateTime.UtcNow.ToString("O"),
            TotalShots: imageShots.Count,
            OverallScore: overallScore,
            PaletteScore: paletteScore,
            TypographyScore: typography.Score,
            ChromeScore: chrome.Score,
            TotalDistinctSwatches: totalDistinctSwatches,
            DriftingFamilyCount: driftingFamilies,
            PaletteFamilies: paletteFamilies,
            Typography: typography,
            Chrome: chrome,
            Findings: findings);
    }

    private static long SampleShotPalette(
        Bitmap bmp,
        VisionChunk? vision,
        int sequence,
        string screenLabel,
        StyleDnaOptions opts,
        Dictionary<int, ColorBucketAcc> buckets)
    {
        int w = bmp.Width, h = bmp.Height;
        if (w < 8 || h < 8) return 0;

        int stridePx = Math.Clamp(opts.SampleStridePx, 1, 16);
        var regions = new List<Rectangle>();

        if (vision?.DetectedUiRegions is { Count: > 0 } detected)
        {
            foreach (var r in detected)
            {
                var rect = ResolveRect(r.NormalizedBounds, w, h);
                if (rect.Width >= 8 && rect.Height >= 8)
                    regions.Add(rect);
            }
        }
        if (vision?.EstimatedModalBounds != null)
        {
            var rect = ResolveRect(vision.EstimatedModalBounds, w, h);
            if (rect.Width >= 16 && rect.Height >= 16)
                regions.Add(rect);
        }

        // If CV detected HUD panels, also include standard HUD perimeter bands (top/bottom bars);
        // otherwise sample the whole screenshot (e.g., Web/Terminal/synthetic shots).
        bool useRegions = regions.Count > 0;
        if (useRegions)
        {
            regions.Add(new Rectangle(0, 0, w, Math.Max(1, (int)(h * 0.08))));
            regions.Add(new Rectangle(0, Math.Max(0, (int)(h * 0.88)), w, Math.Max(1, h - (int)(h * 0.88))));
        }
        else
        {
            regions.Add(new Rectangle(0, 0, w, h));
        }

        long sampled = 0;
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int byteStride = Math.Abs(bd.Stride);
            byte[] pixels = new byte[byteStride * h];
            for (int row = 0; row < h; row++)
                Marshal.Copy(bd.Scan0 + row * bd.Stride, pixels, row * byteStride, byteStride);

            // Track visited sample grid cells so overlapping regions don't double-count pixels
            int gridW = (w + stridePx - 1) / stridePx;
            int gridH = (h + stridePx - 1) / stridePx;
            var visited = new bool[gridW * gridH];

            foreach (var rect in regions)
            {
                int yEnd = Math.Min(h, rect.Bottom);
                int xEnd = Math.Min(w, rect.Right);
                for (int y = Math.Max(0, rect.Top); y < yEnd; y += stridePx)
                {
                    int gy = y / stridePx;
                    int rowOff = y * byteStride;
                    for (int x = Math.Max(0, rect.Left); x < xEnd; x += stridePx)
                    {
                        int gx = x / stridePx;
                        int vIdx = gy * gridW + gx;
                        if (visited[vIdx]) continue;
                        visited[vIdx] = true;

                        int off = rowOff + x * 4;
                        byte b = pixels[off];
                        byte g = pixels[off + 1];
                        byte r = pixels[off + 2];
                        AddColorSample(buckets, r, g, b, sequence, screenLabel);
                        sampled++;
                    }
                }
            }

            // Sample high-contrast foreground text pixels from OCR boxes so text colors are represented
            if (vision?.OcrLines is { Count: > 0 } ocrLines)
            {
                int boxes = 0;
                foreach (var line in ocrLines)
                {
                    if (boxes >= 40) break;
                    var rect = ResolveRect(line.NormalizedBounds, w, h);
                    if (rect.Width < 6 || rect.Height < 6) continue;
                    boxes++;

                    int stepX = Math.Max(1, rect.Width / 10);
                    int stepY = Math.Max(1, rect.Height / 4);
                    var lumas = new List<(double L, byte R, byte G, byte B)>(48);
                    for (int y = rect.Top; y < rect.Bottom; y += stepY)
                    {
                        int rowOff = y * byteStride;
                        for (int x = rect.Left; x < rect.Right; x += stepX)
                        {
                            int off = rowOff + x * 4;
                            byte b = pixels[off];
                            byte g = pixels[off + 1];
                            byte r = pixels[off + 2];
                            double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                            lumas.Add((lum, r, g, b));
                        }
                    }
                    if (lumas.Count < 4) continue;
                    lumas.Sort((a, b) => a.L.CompareTo(b.L));
                    var fg = lumas[(int)(lumas.Count * 0.92)];
                    var bg = lumas[(int)(lumas.Count * 0.10)];
                    if (Math.Abs(fg.L - bg.L) >= 45)
                    {
                        // Pick whichever extreme differs most from dark UI surfaces (typically bright text)
                        var textPx = fg.L >= 120 ? fg : bg;
                        for (int rep = 0; rep < 3; rep++)
                        {
                            AddColorSample(buckets, textPx.R, textPx.G, textPx.B, sequence, screenLabel);
                            sampled++;
                        }
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(bd);
        }

        return sampled;
    }

    private static void AddColorSample(
        Dictionary<int, ColorBucketAcc> buckets,
        byte r, byte g, byte b,
        int sequence,
        string screenLabel)
    {
        // 5-bit per channel quantization (32x32x32 cube -> step of 8)
        int key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
        if (!buckets.TryGetValue(key, out var acc))
        {
            acc = new ColorBucketAcc();
            buckets[key] = acc;
        }
        acc.Count++;
        acc.SumR += r;
        acc.SumG += g;
        acc.SumB += b;
        if (acc.Sequences.Add(sequence) && acc.SampleScreens.Count < 5 && !string.IsNullOrWhiteSpace(screenLabel))
            acc.SampleScreens.Add(screenLabel);
    }

    private sealed class SwatchClusterAcc
    {
        public long Count;
        public long SumR;
        public long SumG;
        public long SumB;
        public int MergedBuckets;
        public HashSet<int> Sequences { get; } = new();
        public List<string> SampleScreens { get; } = new();

        public int R => Count > 0 ? (int)Math.Round(SumR / (double)Count) : 0;
        public int G => Count > 0 ? (int)Math.Round(SumG / (double)Count) : 0;
        public int B => Count > 0 ? (int)Math.Round(SumB / (double)Count) : 0;
    }

    private static (List<PaletteFamilySummary> Families, int TotalSwatches, int DriftingFamilies, int Score) BuildPaletteAudit(
        Dictionary<int, ColorBucketAcc> rawBuckets,
        long totalSamples,
        int totalShots,
        StyleDnaOptions opts,
        List<StyleDnaFinding> findings)
    {
        if (totalSamples <= 0 || rawBuckets.Count == 0)
        {
            return (new List<PaletteFamilySummary>(), 0, 0, 100);
        }

        // Ignore single-pixel anti-aliasing speckles (< 0.08% share)
        long minBucketCount = Math.Max(4, (long)(totalSamples * 0.0008));
        var ordered = rawBuckets.Values
            .Where(b => b.Count >= minBucketCount)
            .OrderByDescending(b => b.Count)
            .ToList();

        // Greedily cluster perceptually close buckets (within MergeColorDistance)
        double mergeDistSq = opts.MergeColorDistance * opts.MergeColorDistance;
        var clusters = new List<SwatchClusterAcc>();

        foreach (var bucket in ordered)
        {
            int br = bucket.AvgR, bg = bucket.AvgG, bb = bucket.AvgB;
            SwatchClusterAcc? best = null;
            double bestDistSq = mergeDistSq;

            foreach (var c in clusters)
            {
                double dr = br - c.R;
                double dg = bg - c.G;
                double db = bb - c.B;
                // Redmean-weighted Euclidean approximation
                double rMean = 0.5 * (br + c.R);
                double dSq = (2.0 + rMean / 256.0) * dr * dr
                           + 4.0 * dg * dg
                           + (2.0 + (255.0 - rMean) / 256.0) * db * db;
                // Normalize weight scale (~9x) back to standard RGB Euclidean scale
                double normDistSq = dSq / 3.0;
                if (normDistSq <= bestDistSq)
                {
                    bestDistSq = normDistSq;
                    best = c;
                }
            }

            if (best == null)
            {
                best = new SwatchClusterAcc();
                clusters.Add(best);
            }

            best.Count += bucket.Count;
            best.SumR += bucket.SumR;
            best.SumG += bucket.SumG;
            best.SumB += bucket.SumB;
            best.MergedBuckets++;
            foreach (int seq in bucket.Sequences) best.Sequences.Add(seq);
            foreach (string scr in bucket.SampleScreens)
            {
                if (best.SampleScreens.Count < 5 && !best.SampleScreens.Contains(scr, StringComparer.OrdinalIgnoreCase))
                    best.SampleScreens.Add(scr);
            }
        }

        // Keep meaningful clusters (>= 0.25% total UI sample share)
        var byFamily = new Dictionary<string, List<(SwatchClusterAcc Acc, PaletteSwatchCluster Swatch)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (fam, _, _) in OrderedFamilies)
            byFamily[fam] = new();

        foreach (var c in clusters.OrderByDescending(x => x.Count))
        {
            double share = c.Count / (double)totalSamples;
            if (share < 0.0025) continue;

            string fam = ClassifyColorFamily(c.R, c.G, c.B);
            string role = OrderedFamilies.FirstOrDefault(f => f.Family == fam).Role ?? "accent";
            string hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            var swatch = new PaletteSwatchCluster(
                Hex: hex,
                R: c.R,
                G: c.G,
                B: c.B,
                Family: fam,
                SemanticRole: role,
                PixelShare: share,
                ScreenCount: c.Sequences.Count,
                MergedBucketCount: c.MergedBuckets,
                SampleScreens: c.SampleScreens);
            byFamily[fam].Add((c, swatch));
        }

        var families = new List<PaletteFamilySummary>();
        int totalDistinct = 0;
        int driftingCount = 0;
        int penalty = 0;

        foreach (var (fam, prefix, _) in OrderedFamilies)
        {
            var items = byFamily[fam];
            if (items.Count == 0) continue;

            var swatches = items.Select(x => x.Swatch).Take(16).ToList();
            bool hasDrift = items.Count > opts.MaxVariantsPerFamily;
            totalDistinct += items.Count;

            if (hasDrift)
            {
                driftingCount++;
                int excess = items.Count - opts.MaxVariantsPerFamily;
                penalty += Math.Min(25, excess * 6);
                var affected = items.SelectMany(x => x.Acc.Sequences).Distinct().OrderBy(s => s).ToList();
                string hexPreview = string.Join(", ", swatches.Take(6).Select(s => s.Hex));
                findings.Add(new StyleDnaFinding(
                    Category: "PaletteDrift",
                    Severity: excess >= 3 ? AuditSeverity.Warning : AuditSeverity.Info,
                    Title: $"{items.Count} distinct '{fam}' shades across {Math.Max(1, totalShots)} screen(s)",
                    Detail: $"Palette drift detected in {fam} (budget: ≤ {opts.MaxVariantsPerFamily} variants). Observed: {hexPreview}{(items.Count > 6 ? $" (+{items.Count - 6} more)" : "")}. Consolidate into shared design tokens.",
                    AffectedSequences: affected));
            }

            families.Add(new PaletteFamilySummary(
                Family: fam,
                TokenPrefix: prefix,
                DistinctSwatchCount: items.Count,
                HasDrift: hasDrift,
                TotalPixelShare: items.Sum(x => x.Swatch.PixelShare),
                Swatches: swatches));
        }

        if (totalDistinct > 18)
        {
            int excessTotal = totalDistinct - 18;
            penalty += Math.Min(20, excessTotal * 2);
            findings.Add(new StyleDnaFinding(
                Category: "PaletteDrift",
                Severity: AuditSeverity.Warning,
                Title: $"High total UI color count ({totalDistinct} distinct swatches)",
                Detail: $"Session UI uses {totalDistinct} distinct quantized color swatches across {families.Count} families. Aim for 10–16 semantic theme tokens.",
                AffectedSequences: new List<int>()));
        }

        int score = Math.Clamp(100 - penalty, 0, 100);
        return (families, totalDistinct, driftingCount, score);
    }

    internal static string ClassifyColorFamily(int r, int g, int b)
    {
        RgbToHsl(r, g, b, out double h, out double s, out double l, out double chroma);

        // Chroma-aware neutral guards avoid HSL saturation blow-up near pure white/black
        // (e.g. DarkTheme.Text #E8EFFA has delta=0.071, l=0.945, s=0.643 -> Text & Highlights).
        if (l < 0.14 || (l < 0.24 && (s < 0.58 || chroma < 0.16)))
            return "Dark Surfaces";
        if ((l >= 0.84 && chroma < 0.20) || (l >= 0.65 && (s < 0.30 || chroma < 0.15)))
            return "Text & Highlights";
        if (s < 0.24 || chroma < 0.09)
            return l < 0.30 ? "Dark Surfaces" : "Borders & Chrome";

        if (h >= 175 && h <= 258)
            return "Blue / Cyan Accents";
        if (h >= 28 && h <= 74)
            return "Amber / Gold Warnings";
        if (h < 28 || h >= 332)
            return "Red / Danger";
        if (h > 74 && h < 175)
            return "Green / Success";
        return "Purple / Misc Accents";
    }

    private static void RgbToHsl(int r, int g, int b, out double h, out double s, out double l, out double chroma)
    {
        double rf = r / 255.0;
        double gf = g / 255.0;
        double bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf));
        double min = Math.Min(rf, Math.Min(gf, bf));
        double delta = max - min;
        chroma = delta;

        l = (max + min) / 2.0;
        if (delta <= 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
        if (Math.Abs(max - rf) < 1e-6)
            h = 60.0 * (((gf - bf) / delta) % 6.0);
        else if (Math.Abs(max - gf) < 1e-6)
            h = 60.0 * (((bf - rf) / delta) + 2.0);
        else
            h = 60.0 * (((rf - gf) / delta) + 4.0);

        if (h < 0) h += 360.0;
    }

    private static TypographyAuditSummary BuildTypographyAudit(
        Dictionary<int, HeightAcc> heightMap,
        int totalOcrLines,
        int subMinOcrLines,
        HashSet<int> subMinSeqs,
        List<int> headerHeights,
        Dictionary<int, List<int>> headerHeightSeqs,
        StyleDnaOptions opts,
        List<StyleDnaFinding> findings)
    {
        if (totalOcrLines == 0 || heightMap.Count == 0)
        {
            return new TypographyAuditSummary(
                TotalOcrLines: 0,
                DistinctRawHeights: 0,
                ClusteredStepCount: 0,
                SubMinimumRatio: 0,
                HeaderMinPx: 0,
                HeaderMaxPx: 0,
                HasHeaderSizeDrift: false,
                Score: 100,
                Histogram: new(),
                ClusteredSteps: new(),
                RecommendedRamp: BuildDefaultRecommendedRamp(14));
        }

        // Greedy peak clustering (±2px merge radius around dominant font sizes)
        var peaks = new List<(int Center, List<int> Members)>();
        foreach (var kv in heightMap.OrderByDescending(x => x.Value.LineCount).ThenBy(x => x.Key))
        {
            int px = kv.Key;
            int bestIdx = -1;
            int bestDiff = 3; // allow ±2px OCR jitter
            for (int i = 0; i < peaks.Count; i++)
            {
                int diff = Math.Abs(peaks[i].Center - px);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIdx = i;
                }
            }
            if (bestIdx >= 0)
                peaks[bestIdx].Members.Add(px);
            else
                peaks.Add((px, new List<int> { px }));
        }

        var orderedPeaks = peaks.OrderBy(p => p.Center).ToList();
        var clusteredSteps = new List<TypeRampStep>();
        var pxToRole = new Dictionary<int, string>();

        for (int i = 0; i < orderedPeaks.Count; i++)
        {
            var p = orderedPeaks[i];
            int minPx = p.Members.Min();
            int maxPx = p.Members.Max();
            int lines = p.Members.Sum(m => heightMap[m].LineCount);
            int screens = p.Members.SelectMany(m => heightMap[m].Sequences).Distinct().Count();
            string role = InferTypeRole(p.Center, i, orderedPeaks.Count);
            foreach (int m in p.Members) pxToRole[m] = role;

            clusteredSteps.Add(new TypeRampStep(
                Role: role,
                CenterPx: p.Center,
                MinPx: minPx,
                MaxPx: maxPx,
                LineCount: lines,
                ScreenCount: screens,
                Share: lines / (double)totalOcrLines));
        }

        var histogram = heightMap
            .OrderBy(kv => kv.Key)
            .Select(kv => new TypeRampBucket(
                HeightPx: kv.Key,
                LineCount: kv.Value.LineCount,
                ScreenCount: kv.Value.Sequences.Count,
                Share: kv.Value.LineCount / (double)totalOcrLines,
                AssignedStep: pxToRole.GetValueOrDefault(kv.Key, $"{kv.Key}px")))
            .ToList();

        // Dominant body size drives the recommended 5-step modular ramp
        var dominantBody = clusteredSteps
            .Where(s => s.CenterPx >= 11 && s.CenterPx <= 20)
            .OrderByDescending(s => s.LineCount)
            .FirstOrDefault() ?? clusteredSteps.OrderByDescending(s => s.LineCount).First();
        var recommendedRamp = BuildDefaultRecommendedRamp(dominantBody.CenterPx);

        double subMinRatio = subMinOcrLines / (double)totalOcrLines;
        int headerMin = headerHeights.Count > 0 ? headerHeights.Min() : 0;
        int headerMax = headerHeights.Count > 0 ? headerHeights.Max() : 0;
        bool hasHeaderDrift = headerHeights.Count >= 2 && (headerMax - headerMin) >= 6;

        int penalty = 0;
        if (clusteredSteps.Count > opts.TargetTypeRampSteps + 1)
        {
            int excess = clusteredSteps.Count - opts.TargetTypeRampSteps;
            penalty += Math.Min(35, excess * 8);
            findings.Add(new StyleDnaFinding(
                Category: "TypographySprawl",
                Severity: excess >= 3 ? AuditSeverity.Warning : AuditSeverity.Info,
                Title: $"Typography sprawl: {clusteredSteps.Count} clustered type sizes ({heightMap.Count} raw heights)",
                Detail: $"Detected {clusteredSteps.Count} distinct font-size clusters ({string.Join(", ", clusteredSteps.Select(s => $"{s.CenterPx}px"))}) vs a clean {opts.TargetTypeRampSteps}-step ramp ({string.Join(" / ", recommendedRamp.Select(r => $"{r.Role} {r.CenterPx}px"))}).",
                AffectedSequences: new List<int>()));
        }

        if (subMinRatio >= 0.05)
        {
            penalty += Math.Min(30, (int)Math.Round(subMinRatio * 120));
            var tinySeqs = subMinSeqs.OrderBy(s => s).ToList();
            findings.Add(new StyleDnaFinding(
                Category: "TypographyReadability",
                Severity: subMinRatio >= 0.15 ? AuditSeverity.Warning : AuditSeverity.Info,
                Title: $"{subMinRatio:P1} of text lines are below {opts.MinReadableFontPx:0}px readable minimum",
                Detail: $"{subMinOcrLines}/{totalOcrLines} OCR lines across {tinySeqs.Count} screen(s) measure smaller than {opts.MinReadableFontPx:0}px tall.",
                AffectedSequences: tinySeqs));
        }

        if (hasHeaderDrift)
        {
            penalty += 12;
            var hdrSeqs = headerHeightSeqs.Values.SelectMany(x => x).Distinct().OrderBy(s => s).ToList();
            findings.Add(new StyleDnaFinding(
                Category: "TypographyDrift",
                Severity: AuditSeverity.Info,
                Title: $"Location header height varies widely ({headerMin}px–{headerMax}px)",
                Detail: $"Top-left header OCR height fluctuates by {headerMax - headerMin}px across screens; lock top-bar titles to a single Heading/Title token.",
                AffectedSequences: hdrSeqs));
        }

        int score = Math.Clamp(100 - penalty, 0, 100);
        return new TypographyAuditSummary(
            TotalOcrLines: totalOcrLines,
            DistinctRawHeights: heightMap.Count,
            ClusteredStepCount: clusteredSteps.Count,
            SubMinimumRatio: subMinRatio,
            HeaderMinPx: headerMin,
            HeaderMaxPx: headerMax,
            HasHeaderSizeDrift: hasHeaderDrift,
            Score: score,
            Histogram: histogram,
            ClusteredSteps: clusteredSteps,
            RecommendedRamp: recommendedRamp);
    }

    private static string InferTypeRole(int px, int index, int total) => px switch
    {
        < 11 => "Micro",
        <= 12 => "Caption",
        <= 15 => "Body",
        <= 19 => "Subhead",
        <= 25 => "Heading",
        <= 34 => "Title",
        _ => index == total - 1 ? "Display" : "Hero"
    };

    private static List<TypeRampStep> BuildDefaultRecommendedRamp(int bodyPx)
    {
        int b = Math.Clamp(bodyPx, 12, 18);
        return
        [
            new("Caption", Math.Max(11, (int)Math.Round(b * 0.85)), 0, 0, 0, 0, 0),
            new("Body", b, 0, 0, 0, 0, 0),
            new("Subhead", (int)Math.Round(b * 1.22), 0, 0, 0, 0, 0),
            new("Heading", (int)Math.Round(b * 1.50), 0, 0, 0, 0, 0),
            new("Title", (int)Math.Round(b * 1.95), 0, 0, 0, 0, 0)
        ];
    }

    private static ChromeBudgetSummary BuildChromeAudit(
        List<ScreenChromeMetric> metrics,
        StyleDnaOptions opts,
        List<StyleDnaFinding> findings)
    {
        var ranked = metrics.OrderByDescending(m => m.UiCoverageRatio).ThenBy(m => m.Sequence).ToList();
        var gameplayMeasured = ranked
            .Where(m => !m.HasModal && m.HasVisionTelemetry && string.Equals(m.ClientKind, "unity", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var modalsMeasured = ranked.Where(m => m.HasModal && m.HasVisionTelemetry).ToList();

        int gpOver = gameplayMeasured.Count(m => m.ExceedsBudget);
        int modOver = modalsMeasured.Count(m => m.ExceedsBudget);

        double medGp = Percentile(gameplayMeasured.Select(m => m.UiCoverageRatio), 0.50);
        double p90Gp = Percentile(gameplayMeasured.Select(m => m.UiCoverageRatio), 0.90);
        double maxGp = gameplayMeasured.Count > 0 ? gameplayMeasured.Max(m => m.UiCoverageRatio) : 0.0;
        double medMod = Percentile(modalsMeasured.Select(m => m.UiCoverageRatio), 0.50);

        int penalty = 0;
        if (gpOver > 0)
        {
            double overRatio = gpOver / (double)Math.Max(1, gameplayMeasured.Count);
            penalty += Math.Min(45, gpOver * 8 + (int)Math.Round(overRatio * 20));
            var seqs = gameplayMeasured.Where(m => m.ExceedsBudget).Select(m => m.Sequence).ToList();
            var worst = gameplayMeasured.First();
            findings.Add(new StyleDnaFinding(
                Category: "ChromeBudget",
                Severity: AuditSeverity.Warning,
                Title: $"{gpOver}/{gameplayMeasured.Count} gameplay screen(s) exceed {opts.MaxGameplayChromeRatio:P0} HUD chrome budget",
                Detail: $"Worst non-modal screen: #{worst.Sequence:D3} '{worst.Title}' at {worst.UiCoverageRatio:P1} UI coverage (median gameplay: {medGp:P1}). Trim peripheral chrome or fold secondary widgets into drawers.",
                AffectedSequences: seqs));
        }

        if (modOver > 0)
        {
            penalty += Math.Min(25, modOver * 5);
            var seqs = modalsMeasured.Where(m => m.ExceedsBudget).Select(m => m.Sequence).ToList();
            var worst = modalsMeasured.First();
            findings.Add(new StyleDnaFinding(
                Category: "ChromeBudget",
                Severity: AuditSeverity.Info,
                Title: $"{modOver}/{modalsMeasured.Count} modal screen(s) exceed {opts.MaxModalChromeRatio:P0} overlay coverage",
                Detail: $"Heaviest modal screen: #{worst.Sequence:D3} '{worst.Title}' at {worst.UiCoverageRatio:P1} UI coverage (median modal: {medMod:P1}).",
                AffectedSequences: seqs));
        }

        int score = Math.Clamp(100 - penalty, 0, 100);
        return new ChromeBudgetSummary(
            GameplayScreenCount: gameplayMeasured.Count,
            ModalScreenCount: modalsMeasured.Count,
            GameplayOverBudgetCount: gpOver,
            ModalOverBudgetCount: modOver,
            MedianGameplayCoverage: medGp,
            P90GameplayCoverage: p90Gp,
            MaxGameplayCoverage: maxGp,
            MedianModalCoverage: medMod,
            Score: score,
            RankedScreens: ranked);
    }

    // ── DESIGN TOKEN & SWATCH CARD EXPORTERS ─────────────────────────

    /// <summary>
    /// Emits W3C Design Tokens Community Group JSON (<c>design-tokens.json</c>) containing
    /// consolidated semantic color tokens, recommended type ramp, and chrome budget targets.
    /// </summary>
    public static string BuildDesignTokensJson(StyleDnaReport report)
    {
        var root = new JsonObject
        {
            ["$description"] = $"Starter Style DNA design tokens extracted from TacSim Shot session '{report.SessionName}' ({report.TotalShots} screens, Style Consistency {report.OverallScore}/100)."
        };

        var colorGroup = new JsonObject();
        foreach (var fam in report.PaletteFamilies)
        {
            var famObj = new JsonObject();
            int take = Math.Min(3, fam.Swatches.Count);
            string[] tierNames = ["primary", "secondary", "tertiary"];
            for (int i = 0; i < take; i++)
            {
                var sw = fam.Swatches[i];
                famObj[tierNames[i]] = new JsonObject
                {
                    ["$type"] = "color",
                    ["$value"] = sw.Hex,
                    ["$description"] = $"{fam.Family} ({sw.PixelShare:P1} UI share across {sw.ScreenCount} screen(s))"
                };
            }
            if (famObj.Count > 0)
                colorGroup[fam.TokenPrefix] = famObj;
        }
        root["color"] = colorGroup;

        var typeGroup = new JsonObject();
        var scaleObj = new JsonObject();
        foreach (var step in report.Typography.RecommendedRamp)
        {
            scaleObj[step.Role.ToLowerInvariant()] = new JsonObject
            {
                ["$type"] = "dimension",
                ["$value"] = $"{step.CenterPx}px",
                ["$description"] = $"Recommended {step.Role} step (derived from {report.Typography.TotalOcrLines} OCR lines)"
            };
        }
        typeGroup["scale"] = scaleObj;
        root["typography"] = typeGroup;

        double gpBudget = ResolveGameplayBudget(report);
        root["layout"] = new JsonObject
        {
            ["gameplayChromeBudget"] = new JsonObject
            {
                ["$type"] = "number",
                ["$value"] = Math.Round(gpBudget, 3),
                ["$description"] = $"Current median gameplay coverage: {report.Chrome.MedianGameplayCoverage:P1}; p90: {report.Chrome.P90GameplayCoverage:P1}"
            }
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Emits starter CSS custom properties for the Web / Svelte client.</summary>
    public static string BuildCssVariables(StyleDnaReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"/* TacSim Style DNA — Starter CSS Tokens ({SanitizeCssComment(report.SessionName)}) */");
        sb.AppendLine($"/* Overall Consistency: {report.OverallScore}/100 · Palette: {report.PaletteScore} · Type: {report.TypographyScore} · Chrome: {report.ChromeScore} */");
        sb.AppendLine(":root {");
        string[] tiers = ["1", "2", "3"];
        foreach (var fam in report.PaletteFamilies)
        {
            sb.AppendLine($"  /* {SanitizeCssComment(fam.Family)}{(fam.HasDrift ? $" — DRIFT: {fam.DistinctSwatchCount} variants consolidated" : "")} */");
            string cssPrefix = SanitizeCssToken(ToKebab(fam.TokenPrefix), "token");
            for (int i = 0; i < Math.Min(3, fam.Swatches.Count); i++)
            {
                var sw = fam.Swatches[i];
                sb.AppendLine($"  --ts-{cssPrefix}-{tiers[i]}: {SanitizeHex(sw.Hex)}; /* {sw.PixelShare:P1}, {sw.ScreenCount} screens */");
            }
        }
        sb.AppendLine();
        sb.AppendLine("  /* Recommended Typography Ramp */");
        foreach (var step in report.Typography.RecommendedRamp)
            sb.AppendLine($"  --ts-font-{SanitizeCssToken(step.Role.ToLowerInvariant(), "step")}: {step.CenterPx}px;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>Emits starter Unity C# <c>Color32</c> + font-size design tokens for UGUI / UI Toolkit.</summary>
    public static string BuildUnityThemeStub(StyleDnaReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// Auto-generated starter Style DNA tokens from TacSim Shot Studio");
        sb.AppendLine($"// Session: {SanitizeCSharpLineComment(report.SessionName)} ({report.TotalShots} screens, Style Score {report.OverallScore}/100)");
        sb.AppendLine("using UnityEngine;");
        sb.AppendLine();
        sb.AppendLine("namespace RustMUSH.TacSim.UI");
        sb.AppendLine("{");
        sb.AppendLine("    public static class TacSimDesignTokens");
        sb.AppendLine("    {");
        string[] tiers = ["Primary", "Secondary", "Tertiary"];
        foreach (var fam in report.PaletteFamilies)
        {
            sb.AppendLine($"        // {SanitizeCSharpLineComment(fam.Family)}{(fam.HasDrift ? $" (consolidated from {fam.DistinctSwatchCount} observed variants)" : "")}");
            string prefix = SanitizeCSharpIdentifier(fam.TokenPrefix, "Token");
            for (int i = 0; i < Math.Min(3, fam.Swatches.Count); i++)
            {
                var sw = fam.Swatches[i];
                sb.AppendLine($"        public static readonly Color32 {prefix}{tiers[i]} = new Color32({sw.R}, {sw.G}, {sw.B}, 255); // {SanitizeHex(sw.Hex)}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("        // Recommended Typography Ramp (px @ 96 DPI baseline)");
        foreach (var step in report.Typography.RecommendedRamp)
            sb.AppendLine($"        public const float Font{SanitizeCSharpIdentifier(step.Role, "Step")}Px = {step.CenterPx}f;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Renders a visual Style DNA Swatch Card PNG showing color families with drift badges,
    /// the OCR typography ramp histogram, and the top chrome-heaviest screens against the gameplay budget.
    /// </summary>
    public static Bitmap RenderSwatchCardPng(StyleDnaReport report, int width = 1400)
    {
        width = Math.Max(900, width);
        int pad = 28;
        int innerW = width - pad * 2;
        int headerH = 92;

        // Calculate dynamic height for palette families
        int swPerRow = 6;
        int swH = 66;
        int paletteH = 44;
        foreach (var fam in report.PaletteFamilies)
        {
            int shown = Math.Min(12, fam.Swatches.Count);
            int rows = Math.Max(1, (shown + swPerRow - 1) / swPerRow);
            paletteH += 28 + rows * (swH + 8) + 12;
        }
        paletteH = Math.Max(paletteH, 110);

        int typeBars = Math.Min(12, Math.Max(1, report.Typography.Histogram.Count));
        int typeH = 54 + typeBars * 24 + 28;

        int chromeBars = Math.Min(10, Math.Max(1, report.Chrome.RankedScreens.Count));
        int chromeH = 54 + chromeBars * 26 + 24;

        int totalH = headerH + paletteH + Math.Max(typeH, chromeH) + pad * 3;
        var bmp = new Bitmap(width, Math.Max(520, totalH), PixelFormat.Format32bppArgb);
        bmp.SetResolution(96f, 96f);

        try
        {
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(11, 16, 25));

            using var titleFont = new Font("Segoe UI Semibold", 17f, FontStyle.Bold);
            using var secFont = new Font("Segoe UI Semibold", 11.5f, FontStyle.Bold);
            using var bodyFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            using var smallFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var monoFont = new Font("Consolas", 8.5f, FontStyle.Bold);
            using var ellipFmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

            using var surfaceBrush = new SolidBrush(Color.FromArgb(18, 26, 40));
            using var cardBrush = new SolidBrush(Color.FromArgb(24, 35, 54));
            using var borderPen = new Pen(Color.FromArgb(39, 55, 82));
            using var textBrush = new SolidBrush(Color.FromArgb(232, 239, 250));
            using var mutedBrush = new SolidBrush(Color.FromArgb(143, 164, 194));
            using var accentBrush = new SolidBrush(Color.FromArgb(78, 168, 255));
            using var warnBrush = new SolidBrush(Color.FromArgb(247, 185, 85));
            using var dangerBrush = new SolidBrush(Color.FromArgb(242, 100, 100));
            using var okBrush = new SolidBrush(Color.FromArgb(58, 210, 159));

            // 1. Header bar (clipped so long session names never collide with score badges)
            g.FillRectangle(surfaceBrush, 0, 0, width, headerH);
            g.DrawLine(borderPen, 0, headerH - 1, width, headerH - 1);
            int headerTextMaxW = Math.Max(200, width - pad * 2 - 466);
            g.DrawString(
                $"STYLE DNA & VISUAL CONSISTENCY — {report.SessionName}",
                titleFont, textBrush, new RectangleF(pad, 16, headerTextMaxW, 34), ellipFmt);
            g.DrawString(
                $"{report.TotalShots} screen(s) · {report.TotalDistinctSwatches} swatches ({report.DriftingFamilyCount} drifting families) · {report.Typography.ClusteredStepCount} type steps · Median gameplay chrome {report.Chrome.MedianGameplayCoverage:P0}",
                bodyFont, mutedBrush, new RectangleF(pad, 54, headerTextMaxW, 24), ellipFmt);

            // Score badges on top-right
            DrawScoreBadge(g, width - pad - 450, 18, 104, 56, "STYLE", report.OverallScore, secFont, smallFont);
        DrawScoreBadge(g, width - pad - 336, 18, 104, 56, "PALETTE", report.PaletteScore, secFont, smallFont);
        DrawScoreBadge(g, width - pad - 222, 18, 104, 56, "TYPE", report.TypographyScore, secFont, smallFont);
        DrawScoreBadge(g, width - pad - 108, 18, 104, 56, "CHROME", report.ChromeScore, secFont, smallFont);

        // 2. Palette Families Section
        int y = headerH + pad;
        g.FillRectangle(surfaceBrush, pad, y, innerW, paletteH);
        g.DrawRectangle(borderPen, pad, y, innerW, paletteH);
        g.DrawString("PALETTE DNA & DRIFT BY SEMANTIC FAMILY", secFont, accentBrush, pad + 16, y + 12);

        int py = y + 40;
        int swGap = 10;
        int swW = (innerW - 32 - swGap * (swPerRow - 1)) / swPerRow;

        if (report.PaletteFamilies.Count == 0)
        {
            g.DrawString("No pixel palette samples available.", bodyFont, mutedBrush, pad + 16, py + 8);
        }
        else
        {
            foreach (var fam in report.PaletteFamilies)
            {
                string famTitle = $"{fam.Family}  ({fam.DistinctSwatchCount} swatch{(fam.DistinctSwatchCount == 1 ? "" : "es")}, {fam.TotalPixelShare:P1} UI share)";
                g.DrawString(famTitle, bodyFont, textBrush, pad + 16, py);
                if (fam.HasDrift)
                    g.DrawString("DRIFT", monoFont, warnBrush, pad + innerW - 72, py + 2);
                py += 24;

                int shown = Math.Min(12, fam.Swatches.Count);
                for (int i = 0; i < shown; i++)
                {
                    var sw = fam.Swatches[i];
                    int col = i % swPerRow;
                    int row = i / swPerRow;
                    int sx = pad + 16 + col * (swW + swGap);
                    int sy = py + row * (swH + 8);

                    g.FillRectangle(cardBrush, sx, sy, swW, swH);
                    g.DrawRectangle(borderPen, sx, sy, swW, swH);
                    using (var swBrush = new SolidBrush(Color.FromArgb(255, sw.R, sw.G, sw.B)))
                        g.FillRectangle(swBrush, sx + 6, sy + 6, 44, swH - 12);
                    g.DrawRectangle(borderPen, sx + 6, sy + 6, 44, swH - 12);

                    g.DrawString(sw.Hex, monoFont, textBrush, sx + 58, sy + 10);
                    g.DrawString($"{sw.PixelShare:P1} · {sw.ScreenCount} scr", smallFont, mutedBrush, sx + 58, sy + 30);
                }

                int rows = Math.Max(1, (shown + swPerRow - 1) / swPerRow);
                py += rows * (swH + 8) + 12;
            }
        }

        // 3. Bottom two cards: Typography Ramp (left) | Chrome Budget (right)
        y += paletteH + pad;
        int bottomH = Math.Max(typeH, chromeH);
        int leftW = (innerW - 18) / 2;
        int rightX = pad + leftW + 18;
        int rightW = innerW - leftW - 18;

        // Left: Typography Ramp Histogram
        g.FillRectangle(surfaceBrush, pad, y, leftW, bottomH);
        g.DrawRectangle(borderPen, pad, y, leftW, bottomH);
        g.DrawString($"TYPOGRAPHY SCALE ({report.Typography.ClusteredStepCount} CLUSTERS · {report.Typography.TotalOcrLines} LINES)", secFont, accentBrush, pad + 16, y + 12);

        int ty = y + 44;
        var topHist = report.Typography.Histogram.OrderByDescending(b => b.LineCount).Take(12).OrderBy(b => b.HeightPx).ToList();
        int maxLines = Math.Max(1, topHist.Count > 0 ? topHist.Max(b => b.LineCount) : 1);
        int barMaxW = leftW - 190;
        foreach (var b in topHist)
        {
            g.DrawString($"{b.HeightPx,2}px", monoFont, textBrush, pad + 16, ty + 2);
            int bw = Math.Max(4, (int)Math.Round(barMaxW * (b.LineCount / (double)maxLines)));
            Brush barBrush = b.HeightPx < 11 ? dangerBrush : accentBrush;
            g.FillRectangle(barBrush, pad + 64, ty + 3, bw, 15);
            g.DrawString($"{b.LineCount} ({b.AssignedStep})", smallFont, mutedBrush, pad + 72 + bw, ty + 2);
            ty += 24;
        }
        string recText = "Target ramp: " + string.Join(" · ", report.Typography.RecommendedRamp.Select(r => $"{r.Role} {r.CenterPx}px"));
        g.DrawString(recText, smallFont, okBrush, pad + 16, y + bottomH - 24);

            // Right: Chrome vs Viewport Budget
            double gpBudget = ResolveGameplayBudget(report);
            g.FillRectangle(surfaceBrush, rightX, y, rightW, bottomH);
            g.DrawRectangle(borderPen, rightX, y, rightW, bottomH);
            g.DrawString($"CHROME VS. VIEWPORT BUDGET ({gpBudget:P0} GAMEPLAY LINE)", secFont, accentBrush, rightX + 16, y + 12);

            int cy = y + 44;
            int labelW = 240;
            int cBarX = rightX + 16 + labelW;
            int cBarMaxW = Math.Max(80, rightW - labelW - 84);

            int budgetX = cBarX + (int)Math.Round(cBarMaxW * Math.Clamp(gpBudget, 0.05, 0.95));
            using (var dashPen = new Pen(Color.FromArgb(180, 247, 185, 85), 1.5f) { DashStyle = DashStyle.Dash })
                g.DrawLine(dashPen, budgetX, cy - 4, budgetX, cy + chromeBars * 26);

            foreach (var scr in report.Chrome.RankedScreens.Take(10))
            {
                string lbl = $"#{scr.Sequence:D3} {Truncate(scr.Title, 28)}";
                g.DrawString(lbl, smallFont, textBrush, rightX + 16, cy + 3);
                int bw = Math.Max(3, (int)Math.Round(cBarMaxW * Math.Clamp(scr.UiCoverageRatio, 0, 1)));
                Brush bBrush = scr.ExceedsBudget ? (scr.HasModal ? warnBrush : dangerBrush) : okBrush;
                g.FillRectangle(bBrush, cBarX, cy + 4, bw, 16);
                string pctText = $"{scr.UiCoverageRatio:P0}{(scr.HasModal ? " M" : "")}";
                g.DrawString(pctText, monoFont, scr.ExceedsBudget ? warnBrush : mutedBrush, cBarX + cBarMaxW + 8, cy + 3);
                cy += 26;
            }

            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    public static void WriteTokenBundle(StyleDnaReport report, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        File.WriteAllText(Path.Combine(outputDir, "style-dna.json"), JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, "design-tokens.json"), BuildDesignTokensJson(report), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, "design-tokens.css"), BuildCssVariables(report), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outputDir, "TacSimDesignTokens.cs"), BuildUnityThemeStub(report), new UTF8Encoding(false));
        using var swatchBmp = RenderSwatchCardPng(report);
        swatchBmp.Save(Path.Combine(outputDir, "style-dna-swatch-card.png"), ImageFormat.Png);
    }

    private static void DrawScoreBadge(Graphics g, int x, int y, int w, int h, string label, int score, Font valFont, Font lblFont)
    {
        Color col = score >= 85 ? Color.FromArgb(58, 210, 159)
            : (score >= 60 ? Color.FromArgb(247, 185, 85) : Color.FromArgb(242, 100, 100));
        using var bg = new SolidBrush(Color.FromArgb(24, 35, 54));
        using var pen = new Pen(col, 1.5f);
        using var vBrush = new SolidBrush(col);
        using var lBrush = new SolidBrush(Color.FromArgb(143, 164, 194));
        g.FillRectangle(bg, x, y, w, h);
        g.DrawRectangle(pen, x, y, w, h);
        g.DrawString(label, lblFont, lBrush, x + 10, y + 6);
        g.DrawString($"{score}/100", valFont, vBrush, x + 10, y + 25);
    }

    private static Rectangle ResolveRect(NormalizedRect nb, int w, int h)
    {
        int x = Math.Clamp((int)Math.Round(nb.X * w), 0, Math.Max(0, w - 1));
        int y = Math.Clamp((int)Math.Round(nb.Y * h), 0, Math.Max(0, h - 1));
        int rw = Math.Clamp((int)Math.Round(nb.Width * w), 0, w - x);
        int rh = Math.Clamp((int)Math.Round(nb.Height * h), 0, h - y);
        return new Rectangle(x, y, rw, rh);
    }

    private static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return 0.0;
        double idx = Math.Clamp(p, 0, 1) * (sorted.Count - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    private static string ToKebab(string camel)
    {
        var sb = new StringBuilder();
        foreach (char c in camel)
        {
            if (char.IsUpper(c) && sb.Length > 0) sb.Append('-');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    private static double ResolveGameplayBudget(StyleDnaReport report)
    {
        var gp = report.Chrome.RankedScreens.FirstOrDefault(s => !s.HasModal && s.BudgetThreshold > 0);
        return gp?.BudgetThreshold ?? 0.45;
    }

    private static string SanitizeCSharpLineComment(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return text
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\u0085", " ", StringComparison.Ordinal)
            .Replace("\u2028", " ", StringComparison.Ordinal)
            .Replace("\u2029", " ", StringComparison.Ordinal)
            .Trim();
    }

    private static string SanitizeCssComment(string? text) =>
        SanitizeCSharpLineComment(text).Replace("*/", "* /", StringComparison.Ordinal);

    private static string SanitizeCSharpIdentifier(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var sb = new StringBuilder(raw.Length);
        bool capNext = true;
        foreach (char c in raw)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                if (sb.Length == 0 && char.IsDigit(c)) sb.Append('_');
                sb.Append(capNext ? char.ToUpperInvariant(c) : c);
                capNext = false;
            }
            else
            {
                capNext = true;
            }
        }
        return sb.Length > 0 ? sb.ToString() : fallback;
    }

    private static string SanitizeCssToken(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '-')
                sb.Append(char.ToLowerInvariant(c));
        }
        string res = sb.ToString().Trim('-');
        return res.Length > 0 ? res : fallback;
    }

    private static string SanitizeHex(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && hex.Length is 4 or 7 or 9 && hex[0] == '#' &&
            hex.Skip(1).All(c => Uri.IsHexDigit(c)))
            return hex;
        return "#000000";
    }

    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Length <= max ? s : s[..Math.Max(1, max - 1)] + "…";
    }

    private static Dictionary<string, PngTextChunk> ReadChunksSafe(string pngPath)
    {
        if (!File.Exists(pngPath)) return new();
        try { return PngMetadataCodec.ReadTextChunksFromFile(pngPath); }
        catch { return new(); }
    }

    private static T? TryDeserialize<T>(Dictionary<string, PngTextChunk> chunks, string key) where T : class
    {
        if (!chunks.TryGetValue(key, out var chunk)) return null;
        try { return JsonSerializer.Deserialize<T>(chunk.Text, TacSimJsonOptions.Pretty); }
        catch { return null; }
    }
}
