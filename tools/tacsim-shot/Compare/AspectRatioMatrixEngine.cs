using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TacSimShot.Audit;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Compare;

public sealed record AspectBreakpointSlot(
    string BucketKey,
    string ResolutionLabel,
    int Width,
    int Height,
    double AspectRatio,
    bool IsUltrawide,
    string SessionName,
    string FilePath,
    SessionShotEntry Shot,
    double UiCoverageRatio,
    int ClippedOcrCount,
    int TinyOcrCount,
    int OutsideSafeZoneRegionCount,
    double? ModalWidthRatio);

public sealed record ResponsiveFinding(
    string ScreenKey,
    string RuleId,
    AuditSeverity Severity,
    string Breakpoint,
    string Title,
    string Detail);

public sealed record AspectMatrixRow(
    string ScreenKey,
    string DisplayTitle,
    AspectBreakpointSlot? Slot1600x900,
    AspectBreakpointSlot? Slot2560x1080,
    AspectBreakpointSlot? Slot2560x1440,
    List<AspectBreakpointSlot> ExtraSlots,
    List<ResponsiveFinding> Findings)
{
    public int TargetBreakpoints =>
        (Slot1600x900 != null ? 1 : 0) +
        (Slot2560x1080 != null ? 1 : 0) +
        (Slot2560x1440 != null ? 1 : 0);

    public int CapturedBreakpoints => TargetBreakpoints + ExtraSlots.Count;

    public bool HasAllThreeTargets => TargetBreakpoints == 3;
}

public sealed record AspectMatrixReport(
    string AnalyzedAtUtc,
    List<string> SessionsIncluded,
    int TotalScreens,
    int CompleteThreeTargetScreens,
    int ResponsiveIssueCount,
    List<AspectMatrixRow> Rows,
    List<ResponsiveFinding> AllFindings);

/// <summary>
/// Resolution &amp; Aspect-Ratio Matrix analyzer grouping captures of the same screen across
/// <c>1600×900</c> (16:9 baseline), <c>2560×1080</c> (21:9 ultrawide), and <c>2560×1440</c> (16:9 QHD),
/// running responsive regression lints (low-res-only clipping/tiny text, ultrawide 16:9 safe-zone
/// detachment, modal overstretch, and chrome bloat) and rendering labeled Triptych PNGs.
/// </summary>
public static partial class AspectRatioMatrixEngine
{
    public const double MinReadableOcrHeightPx = 11.0;

    /// <summary>
    /// Computes the horizontal normalized bounds <c>[MinX, MaxX]</c> of the central 16:9 safe zone
    /// inside a viewport of dimensions <paramref name="width"/>×<paramref name="height"/>.
    /// For <c>2560×1080</c> (21:9), returns <c>(0.125, 0.875)</c>.
    /// </summary>
    public static (double MinX, double MaxX) Compute16x9SafeZoneX(int width, int height)
    {
        if (width <= 0 || height <= 0) return (0.0, 1.0);
        double aspect = width / (double)height;
        double target16x9 = 16.0 / 9.0;
        if (aspect <= target16x9 + 0.02)
            return (0.0, 1.0);

        double safeFrac = target16x9 / aspect;
        double margin = (1.0 - safeFrac) / 2.0;
        return (Math.Clamp(margin, 0.0, 0.45), Math.Clamp(1.0 - margin, 0.55, 1.0));
    }

    public static string NormalizeScreenKey(SessionShotEntry shot)
    {
        if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
        {
            string stripped = StripResolutionSuffix(shot.ActiveScreen.Trim());
            if (!string.IsNullOrWhiteSpace(stripped))
                return stripped;
        }
        string stem = Path.GetFileNameWithoutExtension(shot.FileName);
        stem = LeadingSeqRegex().Replace(stem, string.Empty);
        string cleanStem = StripResolutionSuffix(stem);
        if (!string.IsNullOrWhiteSpace(cleanStem))
            return cleanStem;
        return !string.IsNullOrWhiteSpace(stem) ? stem : $"shot-{shot.Sequence:D3}";
    }

    public static string SanitizeFileStem(string? raw, string fallback = "screen")
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string s = UnsafeFileStemRegex().Replace(raw.Trim(), "_").Trim('_', '.', '-');
        if (s.Length > 64) s = s[..64].TrimEnd('_', '.', '-');
        if (string.IsNullOrWhiteSpace(s) || s is "." or "..")
            return fallback;
        return s;
    }

    public static string ClassifyBucket(int width, int height)
    {
        if (width <= 0 || height <= 0) return "unknown";
        double aspect = width / (double)height;
        if (aspect >= 2.0 && width >= 1800) return "2560x1080";
        if (aspect < 2.0 && width is >= 1400 and <= 1760 && height is >= 780 and <= 1000) return "1600x900";
        if (aspect < 2.0 && width >= 2400 && height >= 1300) return "2560x1440";
        return $"{width}x{height}";
    }

    public static AspectMatrixReport BuildMatrix(
        IReadOnlyList<(string SessionName, string SessionDir, IReadOnlyList<SessionShotEntry> Shots)> sources)
    {
        var grouped = new Dictionary<string, (string Title, Dictionary<string, AspectBreakpointSlot> Slots)>(StringComparer.OrdinalIgnoreCase);

        foreach (var (sessionName, sessionDir, shots) in sources)
        {
            foreach (var shot in shots.Where(s => !s.IsVideo && SessionStore.IsSafeBareFileName(s.FileName)).OrderBy(s => s.Sequence))
            {
                string fullPath = Path.Combine(sessionDir, shot.FileName);
                int w = shot.Width, h = shot.Height;
                VisionChunk? vision = null;

                if (File.Exists(fullPath))
                {
                    try
                    {
                        var chunks = PngMetadataCodec.ReadTextChunksFromFile(fullPath);
                        if (chunks.TryGetValue(PngChunkKeywords.Vision, out var vc))
                            vision = JsonSerializer.Deserialize<VisionChunk>(vc.Text, TacSimJsonOptions.Pretty);
                        if ((w <= 0 || h <= 0) && vision is { ImageWidth: > 0, ImageHeight: > 0 })
                        {
                            w = vision.ImageWidth;
                            h = vision.ImageHeight;
                        }
                    }
                    catch { }
                }

                if (w <= 0 || h <= 0) continue;

                string key = NormalizeScreenKey(shot);
                string bucket = ClassifyBucket(w, h);
                var slot = InspectSlot(bucket, w, h, sessionName, fullPath, shot, vision);

                if (!grouped.TryGetValue(key, out var acc))
                {
                    string cleanTitle = StripResolutionSuffix(shot.InferredTitle);
                    acc = (cleanTitle, new Dictionary<string, AspectBreakpointSlot>(StringComparer.OrdinalIgnoreCase));
                    grouped[key] = acc;
                }
                acc.Slots[bucket] = slot; // latest capture wins for that bucket
            }
        }

        var rows = new List<AspectMatrixRow>();
        var allFindings = new List<ResponsiveFinding>();

        foreach (var kv in grouped.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var slots = kv.Value.Slots;
            slots.TryGetValue("1600x900", out var s1600);
            slots.TryGetValue("2560x1080", out var s219);
            slots.TryGetValue("2560x1440", out var s2560);
            var extras = slots
                .Where(s => s.Key is not ("1600x900" or "2560x1080" or "2560x1440"))
                .Select(s => s.Value)
                .OrderBy(s => s.Width)
                .ToList();

            var findings = RunResponsiveLints(kv.Key, s1600, s219, s2560, extras);
            allFindings.AddRange(findings);
            rows.Add(new AspectMatrixRow(kv.Key, kv.Value.Title, s1600, s219, s2560, extras, findings));
        }

        return new AspectMatrixReport(
            AnalyzedAtUtc: DateTime.UtcNow.ToString("O"),
            SessionsIncluded: sources.Select(s => s.SessionName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            TotalScreens: rows.Count,
            CompleteThreeTargetScreens: rows.Count(r => r.HasAllThreeTargets),
            ResponsiveIssueCount: allFindings.Count(f => f.Severity != AuditSeverity.Info),
            Rows: rows.OrderByDescending(r => r.Findings.Count(f => f.Severity != AuditSeverity.Info))
                      .ThenByDescending(r => r.CapturedBreakpoints)
                      .ThenBy(r => r.ScreenKey, StringComparer.OrdinalIgnoreCase)
                      .ToList(),
            AllFindings: allFindings);
    }

    private static AspectBreakpointSlot InspectSlot(
        string bucket,
        int w,
        int h,
        string sessionName,
        string fullPath,
        SessionShotEntry shot,
        VisionChunk? vision)
    {
        double aspect = w / (double)h;
        bool isUltrawide = aspect >= 2.0 && w >= 1800;
        int clipped = 0;
        int tiny = 0;
        int outsideSafe = 0;
        double? modalW = vision?.EstimatedModalBounds?.Width;

        if (vision?.OcrLines is { Count: > 0 } ocrLines)
        {
            foreach (var line in ocrLines)
            {
                if (line == null || string.IsNullOrWhiteSpace(line.Text) || line.Text.Trim().Length < 3) continue;
                double pixH = line.PixelBounds?.Height ?? 0;
                double normH = line.NormalizedBounds?.Height ?? 0;
                double pxH = pixH > 0 ? pixH : normH * h;
                if (double.IsFinite(pxH) && pxH > 1.0 && pxH < MinReadableOcrHeightPx) tiny++;

                var nb = line.NormalizedBounds;
                if (nb != null && nb.Width > 0.02 && nb.Height > 0.005 &&
                    (nb.X <= 0.002 || nb.Y <= 0.002 || (nb.X + nb.Width) >= 0.998 || (nb.Y + nb.Height) >= 0.998))
                    clipped++;
            }
        }

        if (isUltrawide && vision != null)
        {
            var (safeMinX, safeMaxX) = Compute16x9SafeZoneX(w, h);
            double maxWingPanelW = safeMinX + 0.04;
            if (vision.DetectedUiRegions is { Count: > 0 } regions)
            {
                foreach (var r in regions)
                {
                    var nb = r?.NormalizedBounds;
                    if (nb == null || nb.Width <= 0.005 || nb.Height <= 0.005) continue;
                    bool strandedLeft = (nb.X + nb.Width) < safeMinX + 0.02 && nb.Width < maxWingPanelW;
                    bool strandedRight = nb.X > safeMaxX - 0.02 && nb.Width < maxWingPanelW;
                    if (strandedLeft || strandedRight)
                        outsideSafe++;
                }
            }
            else if (vision.OcrLines is { Count: > 0 } lines)
            {
                bool hasLeftWing = lines.Any(l =>
                    l?.NormalizedBounds is { Width: > 0.005, Height: > 0.005 } nb &&
                    !string.IsNullOrWhiteSpace(l.Text) && l.Text.Trim().Length >= 3 &&
                    (nb.X + nb.Width) < safeMinX + 0.015);
                bool hasRightWing = lines.Any(l =>
                    l?.NormalizedBounds is { Width: > 0.005, Height: > 0.005 } nb &&
                    !string.IsNullOrWhiteSpace(l.Text) && l.Text.Trim().Length >= 3 &&
                    nb.X > safeMaxX - 0.015);
                if (hasLeftWing) outsideSafe++;
                if (hasRightWing) outsideSafe++;
            }
        }

        return new AspectBreakpointSlot(
            BucketKey: bucket,
            ResolutionLabel: $"{w}×{h}",
            Width: w,
            Height: h,
            AspectRatio: aspect,
            IsUltrawide: isUltrawide,
            SessionName: sessionName,
            FilePath: fullPath,
            Shot: shot,
            UiCoverageRatio: vision?.UiCoverageRatio ?? 0.0,
            ClippedOcrCount: clipped,
            TinyOcrCount: tiny,
            OutsideSafeZoneRegionCount: outsideSafe,
            ModalWidthRatio: modalW);
    }

    private static List<ResponsiveFinding> RunResponsiveLints(
        string screenKey,
        AspectBreakpointSlot? s1600,
        AspectBreakpointSlot? s219,
        AspectBreakpointSlot? s2560,
        List<AspectBreakpointSlot> extras)
    {
        var findings = new List<ResponsiveFinding>();
        var referenceHigh = s2560
            ?? extras.Where(x => s1600 == null || x.Width > s1600.Width)
                     .OrderByDescending(x => x.Width)
                     .FirstOrDefault();

        // 1. Low-res-only edge clipping at 1600x900
        if (s1600 != null && s1600.ClippedOcrCount > 0)
        {
            bool onlyAtLowRes = referenceHigh == null || referenceHigh.ClippedOcrCount < s1600.ClippedOcrCount;
            if (onlyAtLowRes)
            {
                findings.Add(new ResponsiveFinding(
                    screenKey, "EdgeClippedAtLowRes", AuditSeverity.Warning, "1600×900",
                    $"{s1600.ClippedOcrCount} clipped text region(s) at {s1600.ResolutionLabel}",
                    referenceHigh != null
                        ? $"OCR text touches viewport edge at {s1600.ResolutionLabel} ({s1600.ClippedOcrCount} vs {referenceHigh.ClippedOcrCount} at {referenceHigh.ResolutionLabel})."
                        : $"OCR text touches viewport edge at {s1600.ResolutionLabel}."));
            }
        }

        // 2. Low-res-only sub-11px tiny text
        if (s1600 != null && s1600.TinyOcrCount > 0 && (referenceHigh == null || referenceHigh.TinyOcrCount < s1600.TinyOcrCount))
        {
            findings.Add(new ResponsiveFinding(
                screenKey, "TinyTextAtLowRes", AuditSeverity.Warning, "1600×900",
                $"{s1600.TinyOcrCount} sub-11px text line(s) at {s1600.ResolutionLabel}",
                $"Text drops below readable 11px minimum at {s1600.ResolutionLabel} (higher-res baseline had {referenceHigh?.TinyOcrCount ?? 0})."));
        }

        // 3. Low-res HUD chrome bloat (+12% or more compared to QHD)
        if (s1600 != null && s2560 != null && s1600.UiCoverageRatio > 0 && s2560.UiCoverageRatio > 0)
        {
            double delta = s1600.UiCoverageRatio - s2560.UiCoverageRatio;
            if (delta >= 0.12)
            {
                findings.Add(new ResponsiveFinding(
                    screenKey, "LowResChromeBloat", AuditSeverity.Warning, "1600×900",
                    $"HUD coverage jumps +{delta:P0} at {s1600.ResolutionLabel}",
                    $"UI consumes {s1600.UiCoverageRatio:P0} at {s1600.ResolutionLabel} vs {s2560.UiCoverageRatio:P0} at {s2560.ResolutionLabel} (fixed pixel panels not scaling down)."));
            }
        }

        // 4. Ultrawide panel detachment outside 16:9 safe zone
        if (s219 != null && s219.OutsideSafeZoneRegionCount > 0)
        {
            var (minX, maxX) = Compute16x9SafeZoneX(s219.Width, s219.Height);
            findings.Add(new ResponsiveFinding(
                screenKey, "UltrawidePanelDetachment", AuditSeverity.Warning, s219.ResolutionLabel,
                $"{s219.OutsideSafeZoneRegionCount} HUD panel(s) stranded in ultrawide wings",
                $"Panels sit outside the central 16:9 safe zone ({minX:P1}–{maxX:P1}) on {s219.ResolutionLabel}, leaving dead gaps or excessive eye-travel distance."));
        }

        // 5. Ultrawide modal overstretch (threshold adapts to 21:9, 32:9, etc.)
        if (s219 != null && s219.ModalWidthRatio.HasValue)
        {
            var (minX, maxX) = Compute16x9SafeZoneX(s219.Width, s219.Height);
            double safeWidth = maxX - minX;
            if (s219.ModalWidthRatio.Value > safeWidth + 0.03)
            {
                findings.Add(new ResponsiveFinding(
                    screenKey, "UltrawideModalOverstretch", AuditSeverity.Warning, s219.ResolutionLabel,
                    $"Modal stretches across {s219.ModalWidthRatio.Value:P0} of {s219.ResolutionLabel} width",
                    $"Cap modal max-width inside the central 16:9 safe zone (≤ {safeWidth:P0} of viewport width) to preserve readable line lengths."));
            }
        }

        // 6. Missing breakpoint coverage (informational)
        int present = (s1600 != null ? 1 : 0) + (s219 != null ? 1 : 0) + (s2560 != null ? 1 : 0);
        if (present > 0 && present < 3)
        {
            var missing = new List<string>();
            if (s1600 == null) missing.Add("1600×900");
            if (s219 == null) missing.Add("2560×1080");
            if (s2560 == null) missing.Add("2560×1440");
            findings.Add(new ResponsiveFinding(
                screenKey, "IncompleteBreakpointCoverage", AuditSeverity.Info, string.Join(", ", missing),
                $"Missing {missing.Count}/3 target breakpoint(s)",
                $"Captured {present}/3 target resolutions; missing: {string.Join(", ", missing)}."));
        }

        return findings;
    }

    /// <summary>
    /// Renders a crisp side-by-side Triptych PNG (<c>1600×900</c> | <c>2560×1080</c> | <c>2560×1440</c>)
    /// with optional 16:9 ultrawide safe-zone guides and responsive lint footer.
    /// </summary>
    public static Bitmap RenderTriptychPng(AspectMatrixRow row, bool drawUltrawideSafeZone = true, int width = 1860)
    {
        width = Math.Max(640, width);
        int pad = 22;
        int gap = 14;
        int headerH = 66;
        int footerH = 44 + Math.Min(4, row.Findings.Count) * 20;
        int colW = (width - pad * 2 - gap * 2) / 3;
        int imgBoxH = (int)Math.Round(colW * 9.0 / 16.0);
        int cardH = 34 + imgBoxH + 26;
        int totalH = headerH + pad + cardH + footerH + pad;

        var bmp = new Bitmap(width, totalH, PixelFormat.Format32bppArgb);
        bmp.SetResolution(96f, 96f);

        try
        {
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(11, 16, 25));

            using var titleFont = new Font("Segoe UI Semibold", 14f, FontStyle.Bold);
            using var subFont = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            using var smallFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var surfaceBr = new SolidBrush(Color.FromArgb(18, 26, 40));
            using var borderPen = new Pen(Color.FromArgb(39, 55, 82));
            using var textBr = new SolidBrush(Color.FromArgb(232, 239, 250));
            using var mutedBr = new SolidBrush(Color.FromArgb(143, 164, 194));
            using var accentBr = new SolidBrush(Color.FromArgb(78, 168, 255));
            using var warnBr = new SolidBrush(Color.FromArgb(247, 185, 85));
            using var ellipFmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

            g.FillRectangle(surfaceBr, 0, 0, width, headerH);
            g.DrawLine(borderPen, 0, headerH - 1, width, headerH - 1);
            g.DrawString($"ASPECT-RATIO TRIPTYCH — {row.DisplayTitle} ({row.ScreenKey})", titleFont, textBr, new RectangleF(pad, 14, width - pad * 2, 26), ellipFmt);
            string extraNote = row.ExtraSlots.Count > 0 ? $" (+{row.ExtraSlots.Count} extra)" : string.Empty;
            g.DrawString($"Target breakpoints: {row.TargetBreakpoints}/3{extraNote} · Responsive warnings: {row.Findings.Count(f => f.Severity != AuditSeverity.Info)}",
                smallFont, mutedBr, pad, 42);

            (string Label, AspectBreakpointSlot? Slot)[] panels =
            [
                ("1600×900 (16:9 BASELINE)", row.Slot1600x900),
                ("2560×1080 (21:9 ULTRA-WIDE)", row.Slot2560x1080),
                ("2560×1440 (16:9 QHD)", row.Slot2560x1440)
            ];

            int y0 = headerH + pad;
            for (int i = 0; i < 3; i++)
            {
                int x0 = pad + i * (colW + gap);
                g.FillRectangle(surfaceBr, x0, y0, colW, cardH);
                g.DrawRectangle(borderPen, x0, y0, colW, cardH);
                g.DrawString(panels[i].Label, subFont, accentBr, new RectangleF(x0 + 10, y0 + 8, colW - 20, 22), ellipFmt);

                var imgArea = new RectangleF(x0 + 8, y0 + 34, colW - 16, imgBoxH);
                using (var bg = new SolidBrush(Color.FromArgb(7, 10, 16)))
                    g.FillRectangle(bg, imgArea);

                var slot = panels[i].Slot;
                if (slot != null && File.Exists(slot.FilePath))
                {
                    try
                    {
                        using var src = ShotComparisonEngine.LoadBitmapUnlocked(slot.FilePath);
                        float scale = Math.Min(imgArea.Width / src.Width, imgArea.Height / src.Height);
                        float dw = src.Width * scale;
                        float dh = src.Height * scale;
                        var drawRect = new RectangleF(imgArea.X + (imgArea.Width - dw) / 2f, imgArea.Y + (imgArea.Height - dh) / 2f, dw, dh);
                        g.DrawImage(src, drawRect);

                        if (drawUltrawideSafeZone && slot.IsUltrawide)
                            DrawUltrawideSafeZoneOverlay(g, drawRect, src.Width, src.Height);

                        string meta = $"#{slot.Shot.Sequence:D3} · {slot.ResolutionLabel} · HUD {slot.UiCoverageRatio:P0} · clip={slot.ClippedOcrCount} · tiny={slot.TinyOcrCount}";
                        g.DrawString(meta, smallFont, mutedBr, new RectangleF(x0 + 10, y0 + 34 + imgBoxH + 5, colW - 20, 18), ellipFmt);
                    }
                    catch
                    {
                        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString("Image Load Failed", subFont, warnBr, imgArea, sf);
                    }
                }
                else
                {
                    using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("Not Captured", subFont, mutedBr, imgArea, sf);
                }
            }

            int fy = y0 + cardH + 12;
            if (row.Findings.Count == 0)
            {
                using var okBr = new SolidBrush(Color.FromArgb(58, 210, 159));
                g.DrawString("✓ No responsive regressions detected across breakpoints.", subFont, okBr, pad, fy);
            }
            else
            {
                foreach (var f in row.Findings.Take(4))
                {
                    g.DrawString($"[{f.Severity}] {f.Breakpoint} · {f.RuleId}: {f.Title} — {f.Detail}", smallFont,
                        f.Severity == AuditSeverity.Info ? mutedBr : warnBr, new RectangleF(pad, fy, width - pad * 2, 18), ellipFmt);
                    fy += 20;
                }
            }

            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    public static void DrawUltrawideSafeZoneOverlay(Graphics g, RectangleF imgRect, int imageWidth, int imageHeight)
    {
        var (minX, maxX) = Compute16x9SafeZoneX(imageWidth, imageHeight);
        if (minX <= 0.005) return;

        float leftW = (float)(imgRect.Width * minX);
        float rightX = imgRect.X + (float)(imgRect.Width * maxX);
        float rightW = imgRect.Right - rightX;

        using var wingBrush = new SolidBrush(Color.FromArgb(95, 247, 185, 85));
        g.FillRectangle(wingBrush, imgRect.X, imgRect.Y, leftW, imgRect.Height);
        g.FillRectangle(wingBrush, rightX, imgRect.Y, rightW, imgRect.Height);

        using var pen = new Pen(Color.FromArgb(230, 247, 185, 85), 2f) { DashStyle = DashStyle.Dash };
        g.DrawLine(pen, imgRect.X + leftW, imgRect.Y, imgRect.X + leftW, imgRect.Bottom);
        g.DrawLine(pen, rightX, imgRect.Y, rightX, imgRect.Bottom);

        using var tagBg = new SolidBrush(Color.FromArgb(210, 14, 21, 34));
        using var tagFg = new SolidBrush(Color.FromArgb(247, 185, 85));
        using var font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold);
        const string label = "16:9 SAFE ZONE";
        var sz = g.MeasureString(label, font);
        float pillW = sz.Width + 10f;
        float pillH = sz.Height + 4f;
        float pillX = Math.Clamp(imgRect.X + leftW + 6f, imgRect.X + 4f, Math.Max(imgRect.X + 4f, imgRect.Right - pillW - 4f));
        float pillY = imgRect.Y + 6f;
        if (pillW <= imgRect.Width - 8f && pillH <= imgRect.Height - 8f)
        {
            g.FillRectangle(tagBg, pillX, pillY, pillW, pillH);
            g.DrawString(label, font, tagFg, pillX + 5f, pillY + 2f);
        }
    }

    private static string StripResolutionSuffix(string raw) =>
        ResSuffixRegex().Replace(raw ?? string.Empty, string.Empty).Trim(' ', '-', '_', '—');

    [GeneratedRegex(@"^\d{2,4}_")]
    private static partial Regex LeadingSeqRegex();

    [GeneratedRegex(@"(?:[_\-\s@]+|\()?\d{3,4}[x×]\d{3,4}\)?", RegexOptions.IgnoreCase)]
    private static partial Regex ResSuffixRegex();

    [GeneratedRegex(@"[^a-zA-Z0-9_-]+")]
    private static partial Regex UnsafeFileStemRegex();
}
