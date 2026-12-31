using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacSimShot.Catalog;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Audit;

public enum AuditSeverity
{
    Error,
    Warning,
    Info
}

public sealed record AuditOptions(
    double MaxGameplayUiCoverageRatio = 0.62,
    double MinReadableOcrHeightPx = 11.0,
    double MinTextContrastRatio = 3.0,
    double DuplicateMaxChannelDelta = 2.5,
    bool EnablePixelContrastCheck = true,
    bool EnableDuplicateDetection = true,
    string? RepoRootPath = null);

public sealed record AuditFinding(
    int Sequence,
    string FileName,
    string RuleId,
    AuditSeverity Severity,
    string Title,
    string Detail,
    NormalizedRect? HighlightRect = null);

public sealed record SessionAuditReport(
    string SessionName,
    string AuditedAtUtc,
    int TotalShots,
    int ShotsWithIssues,
    int ErrorCount,
    int WarningCount,
    int InfoCount,
    int HealthScore,
    string? CatalogClientId,
    int CatalogExpectedCount,
    List<string> MissingCatalogScreens,
    List<AuditFinding> Findings);

/// <summary>
/// Automated QA &amp; UI Regression linter operating over a captured session's PNG iTXt metadata
/// (`tacsim.meta`, `tacsim.hud`, `tacsim.panels`, `tacsim.vision`), raw pixels, and screen catalog.
/// </summary>
public static class SessionAuditEngine
{
    public static SessionAuditReport AuditSession(
        string sessionName,
        string sessionDir,
        IReadOnlyList<SessionShotEntry> shots,
        AuditOptions? options = null,
        CancellationToken ct = default)
    {
        var opts = options ?? new AuditOptions();
        var findings = new List<AuditFinding>();
        var imageShots = shots.Where(s => !s.IsVideo).OrderBy(s => s.Sequence).ToList();

        // Track previous shot thumbnail fingerprint for duplicate consecutive frame detection
        byte[]? prevLuma16 = null;
        string? prevClient = null;
        (int W, int H) prevSize = (0, 0);
        int prevSeq = 0;

        var clientCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var capturedScreens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var shot in imageShots)
        {
            ct.ThrowIfCancellationRequested();
            if (!SessionStore.IsSafeBareFileName(shot.FileName)) continue;
            string pngPath = Path.Combine(sessionDir, shot.FileName);
            var chunks = ReadChunksSafe(pngPath);
            var meta = TryDeserialize<MetaChunk>(chunks, PngChunkKeywords.Meta);
            var hud = TryDeserialize<HudChunk>(chunks, PngChunkKeywords.Hud);
            var vision = TryDeserialize<VisionChunk>(chunks, PngChunkKeywords.Vision);
            var panelsNode = TryParseNode(chunks, PngChunkKeywords.Panels);

            string clientKind = ShotComparisonEngine.DetectClientKind(shot, chunks);
            clientCounts[clientKind] = clientCounts.GetValueOrDefault(clientKind) + 1;
            if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
                capturedScreens.Add(shot.ActiveScreen.Trim());

            // 1. Capture diagnostics warnings
            if (meta?.Diagnostics?.Warnings is { Count: > 0 } warnings)
            {
                foreach (string w in warnings)
                {
                    findings.Add(new AuditFinding(
                        shot.Sequence, shot.FileName, "CaptureDiagnosticsWarning",
                        AuditSeverity.Warning, "Capture diagnostic warning", w));
                }
            }

            // 2. Stale / Loading / Refused / NoAnswer visible portFeeds
            AuditPortFeeds(shot, panelsNode, findings);

            // 3. UI viewport coverage budget (only on Unity non-modal gameplay screens)
            bool hasModal = (shot.OpenModals?.Count ?? 0) > 0
                || (hud?.Modals?.Any(m => m.IsOpen) == true)
                || hud?.IsLoginOverlayVisible == true
                || vision?.HasVisualModalOverlay == true;
            if (clientKind == "unity" && !hasModal && vision != null && vision.UiCoverageRatio > opts.MaxGameplayUiCoverageRatio)
            {
                findings.Add(new AuditFinding(
                    shot.Sequence, shot.FileName, "ExcessiveUiCoverage",
                    AuditSeverity.Warning,
                    $"High HUD coverage ({vision.UiCoverageRatio:P0})",
                    $"Gameplay viewport has {vision.UiCoverageRatio:P1} UI panel coverage (budget: ≤ {opts.MaxGameplayUiCoverageRatio:P0}) with no modal open."));
            }

            // 4. OCR readability (tiny text) & 5. Edge-clipped OCR text
            if (vision?.OcrLines is { Count: > 0 } ocrLines)
            {
                AuditOcrLayout(shot, vision, ocrLines, opts, findings);
            }

            // 6. Local pixel contrast inside OCR text boxes + 7. Consecutive duplicate detection
            if (File.Exists(pngPath) && (opts.EnablePixelContrastCheck || opts.EnableDuplicateDetection))
            {
                Bitmap? bmp = null;
                try { bmp = ShotComparisonEngine.LoadBitmapUnlocked(pngPath); }
                catch { }

                if (bmp != null)
                {
                    using (bmp)
                    {
                        if (opts.EnablePixelContrastCheck && vision?.OcrLines is { Count: > 0 })
                        {
                            try { AuditOcrTextContrast(shot, bmp, vision.OcrLines, opts, findings); }
                            catch { }
                        }

                        if (opts.EnableDuplicateDetection)
                        {
                            try
                            {
                                byte[] luma16 = ComputeLuma16x16(bmp);
                                if (prevLuma16 != null &&
                                    string.Equals(prevClient, clientKind, StringComparison.OrdinalIgnoreCase) &&
                                    prevSize == (bmp.Width, bmp.Height))
                                {
                                    double meanDelta = MeanByteDelta(prevLuma16, luma16);
                                    if (meanDelta <= opts.DuplicateMaxChannelDelta)
                                    {
                                        findings.Add(new AuditFinding(
                                            shot.Sequence, shot.FileName, "DuplicateConsecutiveFrame",
                                            AuditSeverity.Info,
                                            $"Near-identical to #{prevSeq:D3}",
                                            $"Mean 16×16 luma delta is only {meanDelta:0.00} vs previous shot #{prevSeq:D3} (possible duplicate capture or stuck modal transition)."));
                                    }
                                }
                                prevLuma16 = luma16;
                                prevClient = clientKind;
                                prevSize = (bmp.Width, bmp.Height);
                                prevSeq = shot.Sequence;
                            }
                            catch { }
                        }
                    }
                }
            }
        }

        // 8. Catalog coverage diff against docs/interface/screens.json
        string? catalogClientId = null;
        int catalogExpected = 0;
        var missingScreens = new List<string>();
        string? repoRoot = ScreenCatalog.FindRepoRoot(opts.RepoRootPath);
        if (repoRoot != null && capturedScreens.Count > 0)
        {
            try
            {
                var catalog = ScreenCatalog.Load(repoRoot);
                catalogClientId = clientCounts.OrderByDescending(kv => kv.Value).FirstOrDefault().Key ?? "unity";
                var supported = catalog.ForClient(catalogClientId);
                catalogExpected = supported.Count;
                foreach (var entry in supported)
                {
                    if (!capturedScreens.Contains(entry.Id))
                        missingScreens.Add(entry.Id);
                }
                if (missingScreens.Count > 0)
                {
                    findings.Add(new AuditFinding(
                        0, "(session)", "CatalogCoverageGap",
                        AuditSeverity.Info,
                        $"Missing {missingScreens.Count}/{catalogExpected} {catalogClientId} catalog screens",
                        $"Uncaptured IDs: {string.Join(", ", missingScreens.Take(12))}{(missingScreens.Count > 12 ? $" (+{missingScreens.Count - 12} more)" : "")}"));
                }
            }
            catch { }
        }

        int errors = findings.Count(f => f.Severity == AuditSeverity.Error);
        int warns = findings.Count(f => f.Severity == AuditSeverity.Warning);
        int infos = findings.Count(f => f.Severity == AuditSeverity.Info);
        int shotsWithIssues = findings.Where(f => f.Sequence > 0).Select(f => f.Sequence).Distinct().Count();
        int penalty = errors * 15 + warns * 4 + infos * 1;
        int health = Math.Clamp(100 - penalty, 0, 100);

        return new SessionAuditReport(
            SessionName: sessionName,
            AuditedAtUtc: DateTime.UtcNow.ToString("O"),
            TotalShots: imageShots.Count,
            ShotsWithIssues: shotsWithIssues,
            ErrorCount: errors,
            WarningCount: warns,
            InfoCount: infos,
            HealthScore: health,
            CatalogClientId: catalogClientId,
            CatalogExpectedCount: catalogExpected,
            MissingCatalogScreens: missingScreens,
            Findings: findings);
    }

    private static void AuditPortFeeds(SessionShotEntry shot, JsonNode? panelsNode, List<AuditFinding> findings)
    {
        if (panelsNode is not JsonObject root || root["portFeeds"] is not JsonArray arr)
            return;

        foreach (var item in arr)
        {
            if (item is not JsonObject row) continue;
            int shown = 0;
            if (row["shown"] is JsonValue sv)
            {
                if (sv.TryGetValue<int>(out int sInt)) shown = sInt;
                else if (sv.TryGetValue<double>(out double sDbl) && double.IsFinite(sDbl)) shown = (int)Math.Round(sDbl);
                else if (sv.TryGetValue<bool>(out bool sBool)) shown = sBool ? 1 : 0;
            }
            if (shown <= 0) continue;

            string feed = row["feed"]?.ToString() ?? "unknown";
            string? section = row["section"]?.ToString();
            string label = string.IsNullOrWhiteSpace(section) ? feed : $"{feed}/{section}";
            string state = row["state"]?.ToString() ?? string.Empty;
            bool isOld = row["old"] is JsonValue ov && ov.TryGetValue<bool>(out bool oVal) && oVal;
            string? trouble = row["trouble"]?.ToString();

            if (state.Equals("Loading", StringComparison.OrdinalIgnoreCase) ||
                state.Equals("NoAnswer", StringComparison.OrdinalIgnoreCase) ||
                state.Equals("Refused", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add(new AuditFinding(
                    shot.Sequence, shot.FileName, "StaleOrBrokenPortFeed",
                    AuditSeverity.Error,
                    $"Visible port feed '{label}' is {state}",
                    $"Section '{label}' (shown={shown}) was captured in state '{state}'{(string.IsNullOrWhiteSpace(trouble) ? "" : $": {trouble}")}."));
            }
            else if (isOld)
            {
                findings.Add(new AuditFinding(
                    shot.Sequence, shot.FileName, "StaleOrBrokenPortFeed",
                    AuditSeverity.Warning,
                    $"Visible port feed '{label}' marked stale",
                    $"Section '{label}' (shown={shown}) has old=true at capture time{(string.IsNullOrWhiteSpace(trouble) ? "" : $" ({trouble})")}."));
            }
        }
    }

    private static void AuditOcrLayout(
        SessionShotEntry shot,
        VisionChunk vision,
        List<OcrLineInfo> lines,
        AuditOptions opts,
        List<AuditFinding> findings)
    {
        int imgH = vision.ImageHeight > 0 ? vision.ImageHeight : Math.Max(1, shot.Height);
        int tinyCount = 0;
        OcrLineInfo? worstTiny = null;
        int clipCount = 0;
        OcrLineInfo? worstClip = null;

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text) || line.Text.Trim().Length < 3) continue;
            double pxHeight = line.PixelBounds.Height > 0
                ? line.PixelBounds.Height
                : line.NormalizedBounds.Height * imgH;

            if (pxHeight > 1 && pxHeight < opts.MinReadableOcrHeightPx)
            {
                tinyCount++;
                worstTiny ??= line;
            }

            var nb = line.NormalizedBounds;
            bool clipped = nb.X <= 0.002 || (nb.X + nb.Width) >= 0.998 || (nb.Y + nb.Height) >= 0.998;
            if (clipped && nb.Width > 0.02)
            {
                clipCount++;
                worstClip ??= line;
            }
        }

        if (tinyCount > 0 && worstTiny != null)
        {
            findings.Add(new AuditFinding(
                shot.Sequence, shot.FileName, "TinyOcrText",
                AuditSeverity.Warning,
                $"{tinyCount} tiny text region(s) (<{opts.MinReadableOcrHeightPx:0}px)",
                $"Example: \"{Truncate(worstTiny.Text, 48)}\" at height {worstTiny.PixelBounds.Height:0.#}px.",
                worstTiny.NormalizedBounds));
        }

        if (clipCount > 0 && worstClip != null)
        {
            findings.Add(new AuditFinding(
                shot.Sequence, shot.FileName, "EdgeClippedOcrText",
                AuditSeverity.Warning,
                $"{clipCount} edge-clipped text region(s)",
                $"Text touches viewport border: \"{Truncate(worstClip.Text, 48)}\".",
                worstClip.NormalizedBounds));
        }
    }

    private static void AuditOcrTextContrast(
        SessionShotEntry shot,
        Bitmap bmp,
        List<OcrLineInfo> lines,
        AuditOptions opts,
        List<AuditFinding> findings)
    {
        int w = bmp.Width, h = bmp.Height;
        if (w < 16 || h < 16) return;

        int lowCount = 0;
        double worstRatio = 99.0;
        OcrLineInfo? worstLine = null;

        int checkedBoxes = 0;
        var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(bd.Stride);
            byte[] pixels = new byte[stride * h];
            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, pixels, 0, pixels.Length);

            foreach (var line in lines)
            {
                if (checkedBoxes >= 35) break;
                if (string.IsNullOrWhiteSpace(line.Text) || line.Text.Trim().Length < 3) continue;

                int rx = Math.Clamp((int)(line.NormalizedBounds.X * w), 0, w - 1);
                int ry = Math.Clamp((int)(line.NormalizedBounds.Y * h), 0, h - 1);
                int rw = Math.Clamp((int)(line.NormalizedBounds.Width * w), 0, w - rx);
                int rh = Math.Clamp((int)(line.NormalizedBounds.Height * h), 0, h - ry);
                if (rw < 8 || rh < 6) continue;
                checkedBoxes++;

                // Sample up to ~64 pixels across the OCR box and compare p10 vs p90 luminance
                var lumas = new List<(double L, Color C)>(64);
                int stepX = Math.Max(1, rw / 12);
                int stepY = Math.Max(1, rh / 5);
                for (int py = ry; py < ry + rh; py += stepY)
                {
                    int rowOff = py * stride;
                    for (int px = rx; px < rx + rw; px += stepX)
                    {
                        int off = rowOff + px * 4;
                        Color c = Color.FromArgb(255, pixels[off + 2], pixels[off + 1], pixels[off]);
                        lumas.Add((DesignCalipersMath.RelativeLuminance(c), c));
                    }
                }
                if (lumas.Count < 6) continue;
                lumas.Sort((a, b) => a.L.CompareTo(b.L));
                Color dark = lumas[(int)(lumas.Count * 0.10)].C;
                Color light = lumas[(int)(lumas.Count * 0.90)].C;
                var contrast = DesignCalipersMath.ComputeContrast(light, dark);
                if (contrast.ContrastRatio < opts.MinTextContrastRatio)
                {
                    lowCount++;
                    if (contrast.ContrastRatio < worstRatio)
                    {
                        worstRatio = contrast.ContrastRatio;
                        worstLine = line;
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(bd);
        }

        if (lowCount > 0 && worstLine != null)
        {
            findings.Add(new AuditFinding(
                shot.Sequence, shot.FileName, "LowTextContrast",
                AuditSeverity.Warning,
                $"{lowCount} low-contrast text box(es) (min {worstRatio:0.0}:1)",
                $"Lowest contrast on \"{Truncate(worstLine.Text, 48)}\" ({worstRatio:0.0}:1 < {opts.MinTextContrastRatio:0.0}:1 AA Large).",
                worstLine.NormalizedBounds));
        }
    }

    private static byte[] ComputeLuma16x16(Bitmap bmp)
    {
        using var tiny = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(tiny))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(bmp, 0, 0, 16, 16);
        }
        var res = new byte[256];
        var bd = tiny.LockBits(new Rectangle(0, 0, 16, 16), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[16 * 4];
            for (int y = 0; y < 16; y++)
            {
                Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, row.Length);
                for (int x = 0; x < 16; x++)
                {
                    int o = x * 4;
                    res[y * 16 + x] = (byte)((row[o + 2] * 30 + row[o + 1] * 59 + row[o] * 11) / 100);
                }
            }
        }
        finally
        {
            tiny.UnlockBits(bd);
        }
        return res;
    }

    private static double MeanByteDelta(byte[] a, byte[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++)
            sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length;
    }

    private static Dictionary<string, PngTextChunk> ReadChunksSafe(string pngPath)
    {
        if (!File.Exists(pngPath)) return new Dictionary<string, PngTextChunk>();
        try { return PngMetadataCodec.ReadTextChunksFromFile(pngPath); }
        catch { return new Dictionary<string, PngTextChunk>(); }
    }

    private static T? TryDeserialize<T>(Dictionary<string, PngTextChunk> chunks, string key) where T : class
    {
        if (!chunks.TryGetValue(key, out var c)) return null;
        try { return JsonSerializer.Deserialize<T>(c.Text, TacSimJsonOptions.Pretty); }
        catch { return null; }
    }

    private static JsonNode? TryParseNode(Dictionary<string, PngTextChunk> chunks, string key)
    {
        if (!chunks.TryGetValue(key, out var c)) return null;
        try { return JsonNode.Parse(c.Text); }
        catch { return null; }
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";
}
