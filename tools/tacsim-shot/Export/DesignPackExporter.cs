using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacSimShot.App;
using TacSimShot.Audit;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Export;

public sealed record DesignPackOptions(
    bool IncludeRawPngs = true,
    bool IncludeAnnotatedPngs = true,
    bool IncludePanelSchemas = true,
    bool IncludeQaAudit = true,
    bool ExportAsZip = false,
    string? FilterTriageStatus = null,
    string? RepoRootPath = null,
    bool IncludeStyleDna = true);

public sealed record PanelFieldSchema(
    string FieldName,
    string ValueKind,
    string? SampleValue);

public sealed record DeduplicatedFeedSchema(
    string FeedKey,
    int SeenInShots,
    List<string> Screens,
    List<PanelFieldSchema> Fields);

public sealed record DesignPackExportResult(
    string OutputPath,
    int ExportedShots,
    int AnnotatedCopiesWritten,
    int UniqueFeedSchemas,
    int AuditFindingCount);

/// <summary>
/// Exports a designer- &amp; AI-ready Design Critique Pack (Markdown brief, deduplicated client
/// panel schema reference, QA audit JSON, raw PNGs, and baked annotated PNGs) as a folder or .zip,
/// plus one-click GitHub Issue / PR comment Markdown snippets.
/// </summary>
public static class DesignPackExporter
{
    private static bool TryResolveSessionFile(string sessionDir, string? fileName, out string fullSrcPath, out string safeName)
    {
        fullSrcPath = string.Empty;
        safeName = string.Empty;
        if (!SessionStore.IsSafeBareFileName(fileName)) return false;
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessionDir)) + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(sessionDir, fileName!));
        if (!candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        fullSrcPath = candidate;
        safeName = fileName!;
        return true;
    }

    public static List<DeduplicatedFeedSchema> BuildDeduplicatedPanelSchemas(
        string sessionDir,
        IReadOnlyList<SessionShotEntry> shots)
    {
        var acc = new Dictionary<string, (int Count, HashSet<string> Screens, Dictionary<string, (string Kind, string? Sample)> Fields)>(
            StringComparer.OrdinalIgnoreCase);

        void RecordFeed(string feedKey, string screenLabel, JsonObject? payload)
        {
            if (!acc.TryGetValue(feedKey, out var entry))
            {
                entry = (0, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    new Dictionary<string, (string, string?)>(StringComparer.OrdinalIgnoreCase));
            }
            entry.Count++;
            if (!string.IsNullOrWhiteSpace(screenLabel))
                entry.Screens.Add(screenLabel);

            if (payload != null)
            {
                foreach (var kv in payload)
                {
                    string kind = DescribeJsonKind(kv.Value);
                    string? sample = SampleJsonScalar(kv.Value);
                    if (!entry.Fields.TryGetValue(kv.Key, out var cur) || cur.Sample == null)
                        entry.Fields[kv.Key] = (kind, sample ?? cur.Sample);
                }
            }
            acc[feedKey] = entry;
        }

        foreach (var shot in shots)
        {
            if (shot.IsVideo) continue;
            if (!TryResolveSessionFile(sessionDir, shot.FileName, out string pngPath, out _) || !File.Exists(pngPath))
                continue;

            try
            {
                var chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
                if (!chunks.TryGetValue(PngChunkKeywords.Panels, out var panelsChunk)) continue;
                if (JsonNode.Parse(panelsChunk.Text) is not JsonObject root) continue;
                string screenLabel = !string.IsNullOrWhiteSpace(shot.ActiveScreen) ? shot.ActiveScreen! : shot.InferredTitle;

                if (root["panelFeeds"] is JsonObject pf)
                {
                    foreach (var kv in pf)
                        RecordFeed(kv.Key, screenLabel, kv.Value as JsonObject);
                }

                if (root["portFeeds"] is JsonArray portArr)
                {
                    foreach (var item in portArr)
                    {
                        if (item is not JsonObject row) continue;
                        string? feed = row["feed"]?.ToString();
                        string? section = row["section"]?.ToString();
                        if (string.IsNullOrWhiteSpace(feed)) continue;
                        string key = string.IsNullOrWhiteSpace(section) ? feed : $"{feed}/{section}";
                        RecordFeed(key, screenLabel, row["data"] as JsonObject);
                    }
                }

                foreach (string topKey in new[] { "roomView", "questsPanel", "tradeAndShipState", "social" })
                {
                    if (root[topKey] is JsonObject topObj && topObj.Count > 0)
                        RecordFeed(topKey, screenLabel, topObj);
                }
            }
            catch { }
        }

        return acc
            .OrderByDescending(kv => kv.Value.Count)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new DeduplicatedFeedSchema(
                FeedKey: kv.Key,
                SeenInShots: kv.Value.Count,
                Screens: kv.Value.Screens.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).Take(12).ToList(),
                Fields: kv.Value.Fields
                    .OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(f => new PanelFieldSchema(f.Key, f.Value.Kind, f.Value.Sample))
                    .ToList()))
            .ToList();
    }

    public static DesignPackExportResult ExportDesignPack(
        SessionStore store,
        string outputPath,
        DesignPackOptions? options = null)
    {
        var opts = options ?? new DesignPackOptions();
        var manifest = store.Manifest;
        var selectedShots = manifest.Shots
            .Where(s => !s.IsVideo)
            .Where(s => string.IsNullOrWhiteSpace(opts.FilterTriageStatus) ||
                        string.Equals(s.TriageStatus, opts.FilterTriageStatus, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Sequence)
            .ToList();

        bool zipMode = opts.ExportAsZip || outputPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        string fullOutPath = Path.GetFullPath(outputPath);
        string sessionNorm = Path.TrimEndingDirectorySeparator(Path.GetFullPath(store.OutputDirectory));
        if (!zipMode)
        {
            string outNorm = Path.TrimEndingDirectorySeparator(fullOutPath);
            if (string.Equals(outNorm, sessionNorm, StringComparison.OrdinalIgnoreCase) ||
                outNorm.StartsWith(sessionNorm + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Cannot export a plain Design Pack folder inside the source session directory.");
            }
        }

        string stagingDir = zipMode
            ? Path.Combine(Path.GetTempPath(), $"tacsim_pack_{Guid.NewGuid():N}")
            : fullOutPath;

        Directory.CreateDirectory(stagingDir);

        try
        {
            string rawDir = Path.Combine(stagingDir, "images");
            string annDir = Path.Combine(stagingDir, "annotated");
            if (opts.IncludeRawPngs) Directory.CreateDirectory(rawDir);

            int annotatedWritten = 0;
            var exportedShots = new List<SessionShotEntry>();
            var annotationsBySeq = new Dictionary<int, AnnotationsChunk>();
            var annotatedWrittenSeqs = new HashSet<int>();

            foreach (var shot in selectedShots)
            {
                if (!TryResolveSessionFile(store.OutputDirectory, shot.FileName, out string srcPath, out string safeName))
                    continue;
                if (!File.Exists(srcPath)) continue;

                exportedShots.Add(shot);
                if (opts.IncludeRawPngs)
                    File.Copy(srcPath, Path.Combine(rawDir, safeName), overwrite: true);

                var ann = SessionStore.ReadCanvasAnnotations(srcPath);
                if (ann.Items.Count > 0)
                {
                    annotationsBySeq[shot.Sequence] = ann;
                    if (opts.IncludeAnnotatedPngs)
                    {
                        Directory.CreateDirectory(annDir);
                        using var raw = ShotComparisonEngine.LoadBitmapUnlocked(srcPath);
                        using var baked = AnnotationRenderer.BakeAnnotatedBitmap(raw, ann);
                        baked.Save(Path.Combine(annDir, safeName), ImageFormat.Png);
                        annotatedWritten++;
                        annotatedWrittenSeqs.Add(shot.Sequence);
                    }
                }
            }

            List<DeduplicatedFeedSchema> schemas = opts.IncludePanelSchemas
                ? BuildDeduplicatedPanelSchemas(store.OutputDirectory, exportedShots)
                : new List<DeduplicatedFeedSchema>();

            if (opts.IncludePanelSchemas)
            {
                File.WriteAllText(
                    Path.Combine(stagingDir, "panel-schemas.json"),
                    JsonSerializer.Serialize(schemas, TacSimJsonOptions.Pretty));
            }

            SessionAuditReport? audit = null;
            if (opts.IncludeQaAudit)
            {
                // Run audit over the full session so catalog coverage & consecutive-frame duplicate
                // checks aren't skewed by a triage filter, then keep findings relevant to exported shots.
                var fullAudit = SessionAuditEngine.AuditSession(
                    manifest.SessionName,
                    store.OutputDirectory,
                    manifest.Shots,
                    new AuditOptions(RepoRootPath: opts.RepoRootPath));
                if (string.IsNullOrWhiteSpace(opts.FilterTriageStatus))
                {
                    audit = fullAudit;
                }
                else
                {
                    var exportedSeqs = exportedShots.Select(s => s.Sequence).ToHashSet();
                    var filteredFindings = fullAudit.Findings
                        .Where(f => f.Sequence == 0 || exportedSeqs.Contains(f.Sequence))
                        .ToList();
                    audit = fullAudit with
                    {
                        TotalShots = exportedShots.Count,
                        ShotsWithIssues = filteredFindings.Where(f => f.Sequence > 0).Select(f => f.Sequence).Distinct().Count(),
                        ErrorCount = filteredFindings.Count(f => f.Severity == AuditSeverity.Error),
                        WarningCount = filteredFindings.Count(f => f.Severity == AuditSeverity.Warning),
                        InfoCount = filteredFindings.Count(f => f.Severity == AuditSeverity.Info),
                        Findings = filteredFindings
                    };
                }
            }

            if (audit != null)
            {
                File.WriteAllText(
                    Path.Combine(stagingDir, "audit-report.json"),
                    JsonSerializer.Serialize(audit, TacSimJsonOptions.Pretty));
            }

            StyleDnaReport? styleDna = null;
            if (opts.IncludeStyleDna && exportedShots.Count > 0)
            {
                styleDna = StyleDnaAnalyzer.AnalyzeSession(manifest.SessionName, store.OutputDirectory, exportedShots);
                StyleDnaAnalyzer.WriteTokenBundle(styleDna, stagingDir);
            }

            string briefMd = BuildDesignBriefMarkdown(manifest, exportedShots, annotationsBySeq, annotatedWrittenSeqs, schemas, audit, styleDna, opts);
            File.WriteAllText(Path.Combine(stagingDir, "DESIGN_BRIEF.md"), briefMd, Encoding.UTF8);

            if (zipMode)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullOutPath)!);
                if (File.Exists(fullOutPath)) File.Delete(fullOutPath);
                ZipFile.CreateFromDirectory(stagingDir, fullOutPath, CompressionLevel.Optimal, includeBaseDirectory: false);
                return new DesignPackExportResult(fullOutPath, exportedShots.Count, annotatedWritten, schemas.Count, audit?.Findings.Count ?? 0);
            }

            return new DesignPackExportResult(stagingDir, exportedShots.Count, annotatedWritten, schemas.Count, audit?.Findings.Count ?? 0);
        }
        finally
        {
            if (zipMode)
            {
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
            }
        }
    }

    public static string FormatGitHubIssueMarkdown(
        SessionShotEntry shot,
        string mediaPath,
        SessionAuditReport? audit = null)
    {
        var sb = new StringBuilder();
        MetaChunk? meta = null;
        AnnotationsChunk annotations = new();

        if (!shot.IsVideo && File.Exists(mediaPath))
        {
            try
            {
                var chunks = PngMetadataCodec.ReadTextChunksFromFile(mediaPath);
                if (chunks.TryGetValue(PngChunkKeywords.Meta, out var mc))
                    meta = JsonSerializer.Deserialize<MetaChunk>(mc.Text, TacSimJsonOptions.Pretty);
                annotations = SessionStore.ReadCanvasAnnotations(mediaPath);
            }
            catch { }
        }

        sb.AppendLine($"### UI Design / QA Note — #{shot.Sequence:D3}: {shot.InferredTitle}");
        sb.AppendLine();
        sb.AppendLine("| Field | Value |");
        sb.AppendLine("| --- | --- |");
        sb.AppendLine($"| **File** | `{shot.FileName}` ({shot.Width}×{shot.Height}) |");
        if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
            sb.AppendLine($"| **Screen ID** | `{shot.ActiveScreen}` |");
        if (!string.IsNullOrWhiteSpace(shot.Location))
            sb.AppendLine($"| **Location** | {shot.Location}{(string.IsNullOrWhiteSpace(shot.RoomId) ? "" : $" (`{shot.RoomId}`)")} |");
        if (shot.OpenModals.Count > 0)
            sb.AppendLine($"| **Open Modals** | {string.Join(", ", shot.OpenModals.Select(m => $"`{m}`"))} |");
        if (!string.IsNullOrWhiteSpace(shot.TriageStatus))
            sb.AppendLine($"| **Triage** | `{shot.TriageStatus}` |");
        if (meta?.Build?.ShortCommit != null)
            sb.AppendLine($"| **Build** | `{meta.Build.ShortCommit}` ({meta.Build.Branch ?? "unknown"}) |");
        if (shot.PanelFeedKeys.Count > 0)
            sb.AppendLine($"| **Available Feeds** | {string.Join(", ", shot.PanelFeedKeys.Take(10).Select(k => $"`{k}`"))}{(shot.PanelFeedKeys.Count > 10 ? $" (+{shot.PanelFeedKeys.Count - 10})" : "")} |");

        if (!string.IsNullOrWhiteSpace(shot.DesignNote))
        {
            sb.AppendLine();
            sb.AppendLine("#### Design Note");
            sb.AppendLine(shot.DesignNote);
        }

        if (annotations.Items.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("#### Redline Markup Callouts");
            foreach (var item in annotations.Items)
            {
                string tag = item.Kind == AnnotationKind.Pin ? $"Pin #{item.Number}" : item.Kind.ToString();
                sb.AppendLine($"- **[{item.Severity}] {tag} — {item.Label}**{(string.IsNullOrWhiteSpace(item.Note) ? "" : $": {item.Note}")}");
            }
        }

        var shotFindings = audit?.Findings.Where(f => f.Sequence == shot.Sequence).ToList();
        if (shotFindings is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("#### Automated QA Findings");
            foreach (var f in shotFindings)
                sb.AppendLine($"- **[{f.Severity}] `{f.RuleId}`**: {f.Title} — {f.Detail}");
        }

        return sb.ToString();
    }

    private static string BuildDesignBriefMarkdown(
        SessionManifest manifest,
        List<SessionShotEntry> shots,
        Dictionary<int, AnnotationsChunk> annotationsBySeq,
        HashSet<int> annotatedWrittenSeqs,
        List<DeduplicatedFeedSchema> schemas,
        SessionAuditReport? audit,
        StyleDnaReport? styleDna,
        DesignPackOptions opts)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Design Critique Pack — {manifest.SessionName}");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(manifest.Description))
        {
            sb.AppendLine($"> {manifest.Description}");
            sb.AppendLine();
        }

        sb.AppendLine($"- **Exported**: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        sb.AppendLine($"- **Screens Included**: {shots.Count}");
        sb.AppendLine($"- **Unique Client Data Feeds**: {schemas.Count}");
        if (audit != null)
            sb.AppendLine($"- **QA Health Score**: **{audit.HealthScore}/100** ({audit.ErrorCount} errors, {audit.WarningCount} warnings, {audit.InfoCount} info)");
        if (styleDna != null)
            sb.AppendLine($"- **Style Consistency**: **{styleDna.OverallScore}/100** (Palette {styleDna.PaletteScore}, Typography {styleDna.TypographyScore}, Chrome {styleDna.ChromeScore} · `design-tokens.json`, `design-tokens.css`, `TacSimDesignTokens.cs`, `style-dna-swatch-card.png`)");
        sb.AppendLine();

        if (styleDna != null)
        {
            sb.AppendLine("## Style DNA & Visual Consistency");
            sb.AppendLine();
            sb.AppendLine("![Style DNA Swatch Card](style-dna-swatch-card.png)");
            sb.AppendLine();
            sb.AppendLine($"- **Palette**: {styleDna.TotalDistinctSwatches} distinct quantized swatches across {styleDna.PaletteFamilies.Count} families ({styleDna.DriftingFamilyCount} drifting).");
            sb.AppendLine($"- **Typography**: {styleDna.Typography.ClusteredStepCount} clustered font sizes ({styleDna.Typography.TotalOcrLines} OCR lines). Recommended ramp: {string.Join(" / ", styleDna.Typography.RecommendedRamp.Select(r => $"{r.Role} `{r.CenterPx}px`"))}.");
            sb.AppendLine($"- **Chrome Budget**: Median gameplay HUD coverage **{styleDna.Chrome.MedianGameplayCoverage:P1}** ({styleDna.Chrome.GameplayOverBudgetCount}/{styleDna.Chrome.GameplayScreenCount} over 45% budget).");
            foreach (var f in styleDna.Findings.Take(6))
                sb.AppendLine($"- **[{f.Severity}] {f.Title}**: {f.Detail}");
            sb.AppendLine();
        }

        sb.AppendLine("## 1. Screen Walkthrough (Tutorial / Capture Order)");
        sb.AppendLine();
        foreach (var shot in shots)
        {
            string? imgRel = annotatedWrittenSeqs.Contains(shot.Sequence)
                ? $"annotated/{shot.FileName}"
                : (opts.IncludeRawPngs ? $"images/{shot.FileName}" : null);
            sb.AppendLine($"### #{shot.Sequence:D3} — {shot.InferredTitle}");
            sb.AppendLine($"- **File**: `{shot.FileName}` ({shot.Width}×{shot.Height}) | **Location**: {shot.Location} | **Screen**: `{shot.ActiveScreen ?? "manual"}`{(string.IsNullOrWhiteSpace(shot.TriageStatus) ? "" : $" | **Status**: `{shot.TriageStatus}`")}");
            if (shot.OpenModals.Count > 0)
                sb.AppendLine($"- **Modals**: {string.Join(", ", shot.OpenModals)}");
            if (shot.PanelFeedKeys.Count > 0)
                sb.AppendLine($"- **Panel Feeds**: `{string.Join("`, `", shot.PanelFeedKeys.Take(14))}`");
            if (!string.IsNullOrWhiteSpace(shot.DesignNote))
                sb.AppendLine($"- **Design Note**: {shot.DesignNote}");
            if (annotationsBySeq.TryGetValue(shot.Sequence, out var ann))
            {
                foreach (var item in ann.Items)
                {
                    string prefix = item.Kind == AnnotationKind.Pin ? $"Pin #{item.Number}" : item.Kind.ToString();
                    sb.AppendLine($"  - **[{item.Severity}] {prefix}**: {item.Label}{(string.IsNullOrWhiteSpace(item.Note) ? "" : $" — {item.Note}")}");
                }
            }
            if (imgRel != null)
                sb.AppendLine($"\n![#{shot.Sequence:D3} {shot.InferredTitle}]({imgRel})\n");
        }

        if (schemas.Count > 0)
        {
            sb.AppendLine("## 2. Deduplicated Client Data Schema (Available to Redesign)");
            sb.AppendLine();
            sb.AppendLine("Every unique `panelFeeds` / `portFeeds` payload observed across this session, deduplicated so designers and AI reviewers know all live client data available without reading repetitive JSON:");
            sb.AppendLine();
            foreach (var feed in schemas)
            {
                sb.AppendLine($"### `{feed.FeedKey}` (seen in {feed.SeenInShots} shot(s))");
                if (feed.Screens.Count > 0)
                    sb.AppendLine($"- **Screens**: {string.Join(", ", feed.Screens)}");
                if (feed.Fields.Count > 0)
                {
                    sb.AppendLine("| Field | Type | Sample |");
                    sb.AppendLine("| --- | --- | --- |");
                    foreach (var f in feed.Fields.Take(28))
                        sb.AppendLine($"| `{f.FieldName}` | `{f.ValueKind}` | {EscapeMd(f.SampleValue ?? "—")} |");
                }
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private static string DescribeJsonKind(JsonNode? node) => node switch
    {
        null => "null",
        JsonObject o => $"object({o.Count})",
        JsonArray a => $"array({a.Count})",
        JsonValue v => v.GetValueKind().ToString().ToLowerInvariant(),
        _ => "unknown"
    };

    private static string? SampleJsonScalar(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        string raw = v.ToJsonString();
        return raw.Length <= 48 ? raw : raw[..45] + "...";
    }

    private static string EscapeMd(string s) => s.Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");
}
