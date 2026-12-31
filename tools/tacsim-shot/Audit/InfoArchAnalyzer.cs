using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Audit;

public sealed record InfoArchOptions(
    int OverloadOcrLineThreshold = 45,
    int OverloadDataPointThreshold = 18,
    int OverloadActiveFeedThreshold = 6,
    int MaxFieldsPerFeed = 40);

public sealed record ServerDataField(
    string FeedKey,
    string FieldPath,
    string DisplayValue,
    bool IsRenderedInOcr,
    string? MatchedZone = null);

public sealed record DuplicatedValueHit(
    string Value,
    string SourceHint,
    List<string> Zones,
    List<string> SampleOcrLines);

public sealed record ScreenIaReport(
    int Sequence,
    string FileName,
    string Title,
    string ClientKind,
    string? ActiveScreen,
    string? Location,
    List<string> OpenModals,
    double UiCoverageRatio,
    int OcrLineCount,
    int NumericReadoutCount,
    int ActiveFeedCount,
    int TotalEvaluatedServerFields,
    int RenderedFieldCount,
    int UnrenderedFieldCount,
    double DataSurfacingRatio,
    bool IsOverloaded,
    string OverloadReason,
    int EfficiencyScore,
    List<DuplicatedValueHit> DuplicatedValues,
    List<ServerDataField> RenderedFields,
    List<ServerDataField> UnrenderedFields);

public sealed record AggregatedFieldStat(
    string FeedKey,
    string FieldPath,
    int ScreenCount,
    string SampleValue);

public sealed record AggregatedDuplicateStat(
    string Value,
    int ScreenCount,
    List<string> CommonZones);

public sealed record SessionIaReport(
    string SessionName,
    string AnalyzedAtUtc,
    int TotalShots,
    int AverageEfficiencyScore,
    double AverageSurfacingRatio,
    int OverloadedScreenCount,
    int ScreensWithDuplicatesCount,
    int TotalUnrenderedFieldInstances,
    List<ScreenIaReport> Screens,
    List<AggregatedDuplicateStat> TopDuplicatedValues,
    List<AggregatedFieldStat> TopUnrenderedFields);

public sealed record RedesignBriefOptions(
    bool IncludeStyleDna = true,
    bool IncludeQaFindings = true,
    bool IncludeThreeClientParity = true,
    string[]? TargetResolutions = null);

/// <summary>
/// Information Architecture &amp; "Data vs. Screen" efficiency analyzer comparing live client
/// <c>tacsim.panels</c>/<c>tacsim.hud</c> payloads against rendered <c>tacsim.vision</c> OCR text
/// to detect cross-zone duplication, cognitive overload / progressive-disclosure candidates,
/// and unrendered server fields — plus a 1-click AI / Designer Redesign Brief generator.
/// </summary>
public static partial class InfoArchAnalyzer
{
    private static readonly HashSet<string> NoiseFieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "schemaVersion", "ok", "ts", "timestamp", "utc", "seq", "lastSeq", "version", "client",
        "mode", "id", "uid", "guid", "key", "token", "hash", "icon", "color", "colour", "url",
        "baseHttpUrl", "path", "shown", "old", "state", "answer", "params", "width", "height",
        "dpi", "pid", "paneId", "windowId", "tabId", "cols", "rows", "generation", "alternateScreen",
        "reportedDirectory", "connectedServer", "panelFeedCount", "isOpen", "twice", "command"
    };

    private static readonly HashSet<string> GenericUiWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "close", "cancel", "save", "reset", "ok", "yes", "no", "back", "next", "prev",
        "open", "help", "options", "menu", "send", "clear", "none", "all", "status",
        "online", "offline", "active", "ready", "loading", "esc", "tab", "enter"
    };

    public static SessionIaReport AnalyzeSession(
        string sessionName,
        string sessionDir,
        IReadOnlyList<SessionShotEntry> shots,
        InfoArchOptions? options = null)
    {
        var opts = options ?? new InfoArchOptions();
        var imageShots = shots.Where(s => !s.IsVideo).OrderBy(s => s.Sequence).ToList();
        var screenReports = new List<ScreenIaReport>();

        var dupAgg = new Dictionary<string, (int Screens, HashSet<string> Zones)>(StringComparer.OrdinalIgnoreCase);
        var unrendAgg = new Dictionary<string, (string Feed, string Path, int Screens, string Sample)>(StringComparer.OrdinalIgnoreCase);

        foreach (var shot in imageShots)
        {
            var rep = AnalyzeSingleShot(sessionDir, shot, opts);
            screenReports.Add(rep);

            foreach (var dup in rep.DuplicatedValues)
            {
                if (!dupAgg.TryGetValue(dup.Value, out var cur))
                    cur = (0, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                cur.Screens++;
                foreach (string z in dup.Zones) cur.Zones.Add(z);
                dupAgg[dup.Value] = cur;
            }

            var seenUnrendOnShot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var uf in rep.UnrenderedFields)
            {
                string k = $"{uf.FeedKey}.{uf.FieldPath}";
                if (!seenUnrendOnShot.Add(k)) continue;
                if (!unrendAgg.TryGetValue(k, out var cur))
                    cur = (uf.FeedKey, uf.FieldPath, 0, uf.DisplayValue);
                cur.Screens++;
                unrendAgg[k] = cur;
            }
        }

        int avgScore = screenReports.Count == 0
            ? 100
            : (int)Math.Round(screenReports.Average(s => s.EfficiencyScore));
        var withFields = screenReports.Where(s => s.TotalEvaluatedServerFields > 0).ToList();
        double avgSurfacing = withFields.Count == 0 ? 1.0 : withFields.Average(s => s.DataSurfacingRatio);

        var topDups = dupAgg
            .OrderByDescending(kv => kv.Value.Screens)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(25)
            .Select(kv => new AggregatedDuplicateStat(
                kv.Key,
                kv.Value.Screens,
                kv.Value.Zones.OrderBy(z => z, StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

        var topUnrend = unrendAgg.Values
            .OrderByDescending(x => x.Screens)
            .ThenBy(x => x.Feed, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Take(40)
            .Select(x => new AggregatedFieldStat(x.Feed, x.Path, x.Screens, x.Sample))
            .ToList();

        return new SessionIaReport(
            SessionName: sessionName,
            AnalyzedAtUtc: DateTime.UtcNow.ToString("O"),
            TotalShots: screenReports.Count,
            AverageEfficiencyScore: avgScore,
            AverageSurfacingRatio: avgSurfacing,
            OverloadedScreenCount: screenReports.Count(s => s.IsOverloaded),
            ScreensWithDuplicatesCount: screenReports.Count(s => s.DuplicatedValues.Count > 0),
            TotalUnrenderedFieldInstances: screenReports.Sum(s => s.UnrenderedFieldCount),
            Screens: screenReports,
            TopDuplicatedValues: topDups,
            TopUnrenderedFields: topUnrend);
    }

    public static ScreenIaReport AnalyzeSingleShot(
        string sessionDir,
        SessionShotEntry shot,
        InfoArchOptions? options = null)
    {
        var opts = options ?? new InfoArchOptions();
        string pngPath = Path.Combine(sessionDir, shot.FileName);
        var chunks = ReadChunksSafe(pngPath);
        var hud = TryDeserialize<HudChunk>(chunks, PngChunkKeywords.Hud);
        var vision = TryDeserialize<VisionChunk>(chunks, PngChunkKeywords.Vision);
        var panelsNode = TryParseNode(chunks, PngChunkKeywords.Panels);
        string clientKind = ShotComparisonEngine.DetectClientKind(shot, chunks);

        var ocrLines = vision?.OcrLines ?? new List<OcrLineInfo>();
        var zonedOcr = ocrLines
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .Select(l => (
                Zone: ResolveCanonicalZone(l),
                Text: l.Text.Trim(),
                Norm: NormalizeSearchText(l.Text),
                Numbers: ExtractNormalizedNumbers(l.Text)))
            .ToList();

        string fullOcrNorm = string.Join(" ", zonedOcr.Select(x => x.Norm));
        var allOcrNumbers = new HashSet<string>(zonedOcr.SelectMany(x => x.Numbers), StringComparer.Ordinal);

        // 1. Extract meaningful server data leaves from tacsim.panels
        var rawLeaves = ExtractServerDataLeaves(panelsNode, opts.MaxFieldsPerFeed);
        var renderedFields = new List<ServerDataField>();
        var unrenderedFields = new List<ServerDataField>();

        foreach (var (feedKey, fieldPath, displayVal) in rawLeaves)
        {
            string? matchedZone = FindInZonedOcr(displayVal, zonedOcr, fullOcrNorm, allOcrNumbers);
            if (matchedZone != null)
                renderedFields.Add(new ServerDataField(feedKey, fieldPath, displayVal, IsRenderedInOcr: true, MatchedZone: matchedZone));
            else
                unrenderedFields.Add(new ServerDataField(feedKey, fieldPath, displayVal, IsRenderedInOcr: false));
        }

        // 2. Detect cross-zone redundant/duplicated values in OCR
        var duplicates = DetectCrossZoneDuplicates(hud, rawLeaves, zonedOcr);

        // 3. Detect cognitive overload / progressive-disclosure candidates
        int numericReadouts = CountNumericReadouts(zonedOcr.Select(x => x.Text));
        int activeFeeds = CountActiveFeeds(panelsNode, shot);
        int openModalsCount = shot.OpenModals.Count > 0
            ? shot.OpenModals.Count
            : (hud?.Modals?.Count(m => m.IsOpen) ?? 0);
        double coverage = vision?.UiCoverageRatio ?? 0.0;

        var overloadReasons = new List<string>();
        if (ocrLines.Count >= opts.OverloadOcrLineThreshold)
            overloadReasons.Add($"{ocrLines.Count} OCR lines (≥ {opts.OverloadOcrLineThreshold})");
        if (numericReadouts >= opts.OverloadDataPointThreshold)
            overloadReasons.Add($"{numericReadouts} simultaneous numeric/stat readouts (≥ {opts.OverloadDataPointThreshold})");
        if (activeFeeds >= opts.OverloadActiveFeedThreshold && ocrLines.Count >= 28)
            overloadReasons.Add($"{activeFeeds} simultaneous active feeds");
        if (openModalsCount == 0 && coverage > 0.50)
            overloadReasons.Add($"gameplay HUD eats {coverage:P0} of viewport");

        bool isOverloaded = overloadReasons.Count > 0;
        string overloadReason = isOverloaded
            ? "Progressive disclosure candidate: " + string.Join("; ", overloadReasons)
            : "Balanced information density";

        int totalEval = renderedFields.Count + unrenderedFields.Count;
        double surfacingRatio = totalEval > 0 ? renderedFields.Count / (double)totalEval : 1.0;

        int penalty = 0;
        penalty += Math.Min(35, duplicates.Count * 10);
        if (isOverloaded) penalty += 15 + Math.Min(20, (overloadReasons.Count - 1) * 8);
        if (totalEval >= 8 && surfacingRatio < 0.35)
            penalty += Math.Min(20, (int)Math.Round((0.35 - surfacingRatio) * 55));

        int score = Math.Clamp(100 - penalty, 0, 100);

        return new ScreenIaReport(
            Sequence: shot.Sequence,
            FileName: shot.FileName,
            Title: shot.InferredTitle,
            ClientKind: clientKind,
            ActiveScreen: shot.ActiveScreen,
            Location: shot.Location,
            OpenModals: shot.OpenModals.ToList(),
            UiCoverageRatio: coverage,
            OcrLineCount: ocrLines.Count,
            NumericReadoutCount: numericReadouts,
            ActiveFeedCount: activeFeeds,
            TotalEvaluatedServerFields: totalEval,
            RenderedFieldCount: renderedFields.Count,
            UnrenderedFieldCount: unrenderedFields.Count,
            DataSurfacingRatio: surfacingRatio,
            IsOverloaded: isOverloaded,
            OverloadReason: overloadReason,
            EfficiencyScore: score,
            DuplicatedValues: duplicates,
            RenderedFields: renderedFields,
            UnrenderedFields: unrenderedFields);
    }

    /// <summary>
    /// Builds a structured, copy-paste-ready AI / Designer Redesign Brief for one screen or a
    /// multi-shot tutorial/task flow, combining live <c>tacsim.panels</c> data contracts, HUD actions/tabs,
    /// IA inefficiency diagnostics, redline notes, target aspect ratios, and 3-client parity constraints.
    /// </summary>
    public static string BuildRedesignBrief(
        SessionStore store,
        IReadOnlyList<SessionShotEntry> selectedShots,
        RedesignBriefOptions? options = null)
    {
        var opts = options ?? new RedesignBriefOptions();
        var targets = opts.TargetResolutions is { Length: > 0 }
            ? opts.TargetResolutions
            : ["1600×900 (16:9 baseline)", "2560×1080 (21:9 ultrawide)", "2560×1440 (16:9 QHD)"];

        var ordered = selectedShots.Where(s => !s.IsVideo).OrderBy(s => s.Sequence).ToList();
        if (ordered.Count == 0)
            return "# Redesign Brief\n\n_No image screenshots selected._";

        string dir = store.OutputDirectory;
        var iaReports = ordered.Select(s => AnalyzeSingleShot(dir, s)).ToList();

        StyleDnaReport? styleDna = null;
        if (opts.IncludeStyleDna)
        {
            try { styleDna = StyleDnaAnalyzer.AnalyzeSession(store.Manifest.SessionName, dir, ordered); }
            catch { }
        }

        SessionAuditReport? qaReport = null;
        if (opts.IncludeQaFindings)
        {
            try
            {
                qaReport = SessionAuditEngine.AuditSession(
                    store.Manifest.SessionName, dir, ordered,
                    new AuditOptions(EnableDuplicateDetection: false));
            }
            catch { }
        }

        var sb = new StringBuilder();
        bool isFlow = ordered.Count > 1;
        sb.AppendLine(isFlow
            ? $"# UI Redesign Brief — {ordered.Count}-Step Flow ({store.Manifest.SessionName})"
            : $"# UI Redesign Brief — #{ordered[0].Sequence:D3}: {ordered[0].InferredTitle}");
        sb.AppendLine();
        sb.AppendLine("Use this specification to redesign the screen(s) below from a cluttered retro utility layout into a cohesive, modern tactical sci-fi interface while preserving every required gameplay action and data contract.");
        sb.AppendLine();

        // 1. Scope & Screen Sequence
        sb.AppendLine("## 1. Scope & Screen Context");
        sb.AppendLine();
        for (int i = 0; i < ordered.Count; i++)
        {
            var shot = ordered[i];
            var ia = iaReports[i];
            string pngPath = Path.Combine(dir, shot.FileName);
            var chunks = ReadChunksSafe(pngPath);
            var hud = TryDeserialize<HudChunk>(chunks, PngChunkKeywords.Hud);
            var ann = File.Exists(pngPath) ? SessionStore.ReadCanvasAnnotations(pngPath) : new AnnotationsChunk();

            sb.AppendLine($"### Step {i + 1}: #{shot.Sequence:D3} — {shot.InferredTitle}");
            sb.AppendLine($"- **File**: `{shot.FileName}` ({shot.Width}×{shot.Height}, client: `{ia.ClientKind}`)");
            if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
                sb.AppendLine($"- **Screen ID**: `{shot.ActiveScreen}`");
            if (!string.IsNullOrWhiteSpace(shot.Location))
                sb.AppendLine($"- **Location / Room**: {shot.Location}{(string.IsNullOrWhiteSpace(shot.RoomId) ? "" : $" (`{shot.RoomId}`)")}");
            if (!string.IsNullOrWhiteSpace(shot.Stage))
                sb.AppendLine($"- **Stage / Mode**: {shot.Stage}");
            if (shot.OpenModals.Count > 0)
            {
                string modalDesc = string.Join(", ", shot.OpenModals.Select(m =>
                    shot.ActiveTabs.TryGetValue(m, out string? tab) ? $"`{m}` (tab: *{tab}*)" : $"`{m}`"));
                sb.AppendLine($"- **Open Modals & Tabs**: {modalDesc}");
            }
            if (hud?.QuickActionSlots is { Count: > 0 } quickSlots)
                sb.AppendLine($"- **Quick Action Slots**: {string.Join(" · ", quickSlots.Where(q => !string.IsNullOrWhiteSpace(q)))}");
            if (!string.IsNullOrWhiteSpace(shot.DesignNote))
                sb.AppendLine($"- **Designer Note**: {shot.DesignNote}");

            if (ann.Items.Count > 0)
            {
                sb.AppendLine("- **Redline Critique Pins**:");
                foreach (var pin in ann.Items)
                    sb.AppendLine($"  - `[{pin.Severity}]` **{pin.Label}**{(string.IsNullOrWhiteSpace(pin.Note) ? "" : $": {pin.Note}")}");
            }

            sb.AppendLine($"- **IA Metrics**: Efficiency **{ia.EfficiencyScore}/100** · HUD Coverage **{ia.UiCoverageRatio:P0}** · {ia.OcrLineCount} OCR lines ({ia.NumericReadoutCount} numeric readouts) · Data surfacing **{ia.DataSurfacingRatio:P0}** ({ia.RenderedFieldCount}/{ia.TotalEvaluatedServerFields} server fields)");
            if (ia.IsOverloaded)
                sb.AppendLine($"- **Overload Alert**: {ia.OverloadReason}");
            if (ia.DuplicatedValues.Count > 0)
            {
                sb.AppendLine("- **Redundant Cross-Zone Values** (consolidate to a single canonical home):");
                foreach (var dup in ia.DuplicatedValues.Take(8))
                    sb.AppendLine($"  - `{dup.Value}` repeated in **{string.Join(" + ", dup.Zones)}** ({dup.SourceHint})");
            }
            sb.AppendLine();
        }

        // 2. Live Data Contract (Rendered vs Available-But-Unrendered)
        sb.AppendLine("## 2. Live Server Data Contract (`tacsim.panels`)");
        sb.AppendLine();
        var renderedByFeed = iaReports
            .SelectMany(r => r.RenderedFields)
            .GroupBy(f => f.FeedKey, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var unrenderedByFeed = iaReports
            .SelectMany(r => r.UnrenderedFields)
            .GroupBy(f => f.FeedKey, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (renderedByFeed.Count > 0)
        {
            sb.AppendLine("### Currently Surfaced on Screen");
            foreach (var grp in renderedByFeed)
            {
                var fields = grp.GroupBy(x => x.FieldPath, StringComparer.OrdinalIgnoreCase)
                    .Select(fg => fg.First())
                    .Take(16)
                    .Select(f => $"`{f.FieldPath}` (e.g. `{Truncate(f.DisplayValue, 32)}`)");
                sb.AppendLine($"- **`{grp.Key}`**: {string.Join(", ", fields)}");
            }
            sb.AppendLine();
        }

        if (unrenderedByFeed.Count > 0)
        {
            sb.AppendLine("### Available in Client State (Currently Unrendered — Progressive Disclosure / Tooltip Candidates)");
            foreach (var grp in unrenderedByFeed)
            {
                var fields = grp.GroupBy(x => x.FieldPath, StringComparer.OrdinalIgnoreCase)
                    .Select(fg => fg.First())
                    .Take(16)
                    .Select(f => $"`{f.FieldPath}` (e.g. `{Truncate(f.DisplayValue, 32)}`)");
                sb.AppendLine($"- **`{grp.Key}`**: {string.Join(", ", fields)}");
            }
            sb.AppendLine();
        }

        // 3. Layout, Style DNA & 3-Client Parity Constraints
        sb.AppendLine("## 3. Layout, Visual System & Parity Constraints");
        sb.AppendLine();
        sb.AppendLine($"- **Target Resolutions & Aspect Ratios**: {string.Join(" · ", targets)}");
        sb.AppendLine("- **Viewport Budget**: Keep non-modal gameplay HUD chrome ≤ 45% of screen area (keep center 3D viewport unobstructed); use collapsible drawers or hover/click progressive disclosure for secondary telemetry.");
        if (opts.IncludeThreeClientParity)
        {
            sb.AppendLine("- **3-Client Parity (Unity 3D · Svelte Web · Terminal TUI)**:");
            sb.AppendLine("  - Every primary action and data section must map cleanly to keyboard-first workflows (hotkeys / command palette) and degrade gracefully to Web (`1600×1000`) and Terminal TUI (`160×50` and `120×36`).");
            sb.AppendLine("  - Never rely solely on hover tooltips for critical state; keep semantic grouping consistent across clients.");
        }
        if (styleDna != null)
        {
            string topSwatches = string.Join(", ", styleDna.PaletteFamilies
                .Where(f => f.Swatches.Count > 0)
                .Take(5)
                .Select(f => $"{f.TokenPrefix}: `{f.Swatches[0].Hex}`"));
            string ramp = string.Join(" / ", styleDna.Typography.RecommendedRamp.Select(r => $"{r.Role} `{r.CenterPx}px`"));
            sb.AppendLine($"- **Current Style DNA Snapshot**: Consistency {styleDna.OverallScore}/100 ({styleDna.TotalDistinctSwatches} swatches, {styleDna.DriftingFamilyCount} drifting families). Anchor tokens: {topSwatches}. Target type ramp: {ramp}.");
        }
        if (qaReport != null && qaReport.Findings.Count > 0)
        {
            sb.AppendLine("- **Existing QA Issues to Resolve in Redesign**:");
            foreach (var f in qaReport.Findings.Where(x => x.Sequence > 0).Take(8))
                sb.AppendLine($"  - `[{f.Severity}]` #{f.Sequence:D3} `{f.RuleId}`: {f.Title}");
        }
        sb.AppendLine();

        // 4. Actionable Prompt Instructions
        sb.AppendLine("## 4. Redesign Deliverables Requested");
        sb.AppendLine("1. **Information Hierarchy**: Group primary live telemetry vs. secondary detail vs. on-demand drawers so zero values repeat across multiple HUD zones.");
        sb.AppendLine("2. **Responsive Wireframe & Component Spec**: Show exact anchor zones at `1600×900` (16:9), `2560×1080` (21:9 ultrawide safe-zone), and `2560×1440`.");
        sb.AppendLine("3. **Visual Polish**: Propose a consolidated dark sci-fi token palette (surfaces, borders, text, semantic status) and 5-step type ramp eliminating ad-hoc colors/sizes.");
        sb.AppendLine("4. **Data Mapping Table**: Confirm which `tacsim.panels` fields are primary, collapsed, or intentionally omitted.");

        return sb.ToString();
    }

    private static List<(string FeedKey, string FieldPath, string DisplayValue)> ExtractServerDataLeaves(
        JsonNode? panelsNode,
        int maxFieldsPerFeed)
    {
        var results = new List<(string, string, string)>();
        if (panelsNode is not JsonObject root) return results;

        void Walk(string feedKey, string prefix, JsonNode? node, int depth, ref int added)
        {
            if (node == null || depth > 4 || added >= maxFieldsPerFeed) return;

            if (node is JsonObject obj)
            {
                foreach (var kv in obj)
                {
                    if (added >= maxFieldsPerFeed) break;
                    if (NoiseFieldNames.Contains(kv.Key)) continue;
                    string path = string.IsNullOrEmpty(prefix) ? kv.Key : $"{prefix}.{kv.Key}";
                    Walk(feedKey, path, kv.Value, depth + 1, ref added);
                }
            }
            else if (node is JsonArray arr)
            {
                int limit = Math.Min(arr.Count, 3);
                for (int i = 0; i < limit && added < maxFieldsPerFeed; i++)
                    Walk(feedKey, $"{prefix}[{i}]", arr[i], depth + 1, ref added);
            }
            else if (node is JsonValue val)
            {
                var kind = val.GetValueKind();
                if (kind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null) return;
                string raw = kind == JsonValueKind.String
                    ? (val.GetValue<string>() ?? string.Empty).Trim()
                    : val.ToJsonString().Trim();
                if (string.IsNullOrWhiteSpace(raw)) return;
                if (kind == JsonValueKind.String)
                {
                    if (raw.Length > 90 || GenericUiWords.Contains(raw)) return;
                    if (NormalizeSearchText(raw).Length < 4) return;
                }
                else if (kind == JsonValueKind.Number)
                {
                    string? normNum = TryNormalizeSingleNumber(raw);
                    if (normNum == null || normNum.TrimStart('-').Length < 3) return;
                }

                results.Add((feedKey, prefix, raw));
                added++;
            }
        }

        if (root["panelFeeds"] is JsonObject pf)
        {
            foreach (var kv in pf)
            {
                if (kv.Key.Equals("w11term.pane", StringComparison.OrdinalIgnoreCase)) continue;
                int count = 0;
                Walk(kv.Key, string.Empty, kv.Value, 0, ref count);
            }
        }

        if (root["portFeeds"] is JsonArray portArr)
        {
            foreach (var item in portArr)
            {
                if (item is not JsonObject row) continue;
                if (!IsPortFeedShown(row)) continue;
                string feed = row["feed"]?.ToString() ?? string.Empty;
                string? section = row["section"]?.ToString();
                if (string.IsNullOrWhiteSpace(feed)) continue;
                string key = string.IsNullOrWhiteSpace(section) ? feed : $"{feed}/{section}";
                int count = 0;
                Walk(key, string.Empty, row["data"], 0, ref count);
            }
        }

        foreach (string topKey in new[] { "roomView", "questsPanel", "tradeAndShipState", "social" })
        {
            if (root[topKey] is JsonObject topObj && topObj.Count > 0)
            {
                int count = 0;
                Walk(topKey, string.Empty, topObj, 0, ref count);
            }
        }

        return results;
    }

    private static string? FindInZonedOcr(
        string displayVal,
        List<(string Zone, string Text, string Norm, HashSet<string> Numbers)> zonedOcr,
        string fullOcrNorm,
        HashSet<string> allOcrNumbers)
    {
        if (zonedOcr.Count == 0) return null;

        string normVal = NormalizeSearchText(displayVal);
        if (normVal.Length >= 4 && fullOcrNorm.Contains(normVal, StringComparison.Ordinal))
        {
            var hit = zonedOcr.FirstOrDefault(x => x.Norm.Contains(normVal, StringComparison.Ordinal));
            return hit.Zone ?? "Viewport";
        }

        // Handle formatted numbers (e.g. server 14798.15 vs OCR "14,798.15cr", negative & trailing-zero decimals)
        string? numTok = TryNormalizeSingleNumber(displayVal);
        if (numTok != null && numTok.TrimStart('-').Length >= 3 && allOcrNumbers.Contains(numTok))
        {
            foreach (var z in zonedOcr)
            {
                if (z.Numbers.Contains(numTok))
                    return z.Zone;
            }
        }

        // Partial multi-word match for longer titles (first 2 significant words)
        if (normVal.Length >= 10)
        {
            var words = normVal.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 4 && !GenericUiWords.Contains(w))
                .Take(2)
                .ToList();
            if (words.Count == 2)
            {
                foreach (var z in zonedOcr)
                {
                    if (z.Norm.Contains(words[0], StringComparison.Ordinal) && z.Norm.Contains(words[1], StringComparison.Ordinal))
                        return z.Zone;
                }
            }
        }

        return null;
    }

    private static List<DuplicatedValueHit> DetectCrossZoneDuplicates(
        HudChunk? hud,
        List<(string FeedKey, string FieldPath, string DisplayValue)> serverLeaves,
        List<(string Zone, string Text, string Norm, HashSet<string> Numbers)> zonedOcr)
    {
        var hits = new List<DuplicatedValueHit>();
        if (zonedOcr.Count < 2) return hits;

        var seenValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void CheckCandidate(string rawValue, string sourceHint)
        {
            string val = rawValue.Trim();
            if (val.Length < 3 || val.Length > 64) return;
            string norm = NormalizeSearchText(val);
            string? numTok = TryNormalizeSingleNumber(val);
            bool hasNumMatch = numTok != null && numTok.TrimStart('-').Length >= 3;
            if (!hasNumMatch && (norm.Length < 4 || GenericUiWords.Contains(norm))) return;
            if (!seenValues.Add(norm)) return;
            if (hasNumMatch && !seenNumbers.Add(numTok!)) return;

            var matchedZones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var z in zonedOcr)
            {
                bool match = (norm.Length >= 4 && !hasNumMatch && z.Norm.Contains(norm, StringComparison.Ordinal))
                    || (hasNumMatch && z.Numbers.Contains(numTok!))
                    || (norm.Length >= 4 && hasNumMatch && !numTok!.StartsWith('-') && z.Norm.Contains(norm, StringComparison.Ordinal));

                if (match && !matchedZones.ContainsKey(z.Zone))
                    matchedZones[z.Zone] = Truncate(z.Text, 56);
            }

            if (matchedZones.Count >= 2)
            {
                hits.Add(new DuplicatedValueHit(
                    Value: val,
                    SourceHint: sourceHint,
                    Zones: matchedZones.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(),
                    SampleOcrLines: matchedZones.Values.Take(4).ToList()));
            }
        }

        // 1. Check high-value HUD anchors (location, ship, quest banner, modals)
        if (!string.IsNullOrWhiteSpace(hud?.LocationText))
            CheckCandidate(StripBracketSuffix(hud.LocationText), "hud.locationText");
        if (!string.IsNullOrWhiteSpace(hud?.ActiveHullRef))
            CheckCandidate(hud.ActiveHullRef, "hud.activeHullRef");
        if (!string.IsNullOrWhiteSpace(hud?.ShipAndClockText))
        {
            foreach (string seg in hud.ShipAndClockText.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                CheckCandidate(seg, "hud.shipAndClockText");
        }
        if (hud?.Modals != null)
        {
            foreach (var m in hud.Modals.Where(x => x.IsOpen && !string.IsNullOrWhiteSpace(x.Title)))
                CheckCandidate(m.Title!, $"modal:{m.Id}");
        }

        // 2. Check meaningful server data values
        foreach (var (feedKey, fieldPath, displayVal) in serverLeaves)
            CheckCandidate(displayVal, $"{feedKey}.{fieldPath}");

        // 3. Also detect exact repeated OCR tokens/figures across 2+ zones (e.g. "14,798.15cr", "0/86t")
        var tokenZones = new Dictionary<string, (string Sample, Dictionary<string, string> Zones)>(StringComparer.OrdinalIgnoreCase);
        foreach (var z in zonedOcr)
        {
            foreach (Match m in DistinctiveFigureRegex().Matches(z.Text))
            {
                string tok = m.Value.Trim();
                if (tok.Length < 3) continue;
                string key = NormalizeSearchText(tok);
                if (!tokenZones.TryGetValue(key, out var entry))
                {
                    entry = (tok, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                    tokenZones[key] = entry;
                }
                if (!entry.Zones.ContainsKey(z.Zone))
                    entry.Zones[z.Zone] = Truncate(z.Text, 56);
            }
        }

        foreach (var kv in tokenZones)
        {
            if (kv.Value.Zones.Count < 2) continue;
            // Skip OCR figures whose core numeric token was already reported from server panels/HUD
            var sampleNums = ExtractNormalizedNumbers(kv.Value.Sample);
            if (sampleNums.Count == 1 && sampleNums.Any(n => seenNumbers.Contains(n)))
                continue;
            if (seenValues.Add(kv.Key))
            {
                foreach (string n in sampleNums) seenNumbers.Add(n);
                hits.Add(new DuplicatedValueHit(
                    Value: kv.Value.Sample,
                    SourceHint: "ocr-figure",
                    Zones: kv.Value.Zones.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(),
                    SampleOcrLines: kv.Value.Zones.Values.Take(4).ToList()));
            }
        }

        return hits.OrderByDescending(h => h.Zones.Count).ThenBy(h => h.Value, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static string ResolveCanonicalZone(OcrLineInfo line)
    {
        if (!string.IsNullOrWhiteSpace(line.Zone))
        {
            string z = line.Zone.Trim();
            if (z.Contains("Top", StringComparison.OrdinalIgnoreCase) || z.Contains("Header", StringComparison.OrdinalIgnoreCase))
                return "TopBar";
            if (z.Contains("Bottom", StringComparison.OrdinalIgnoreCase) || z.Contains("Action", StringComparison.OrdinalIgnoreCase))
                return "BottomBar";
            if (z.Contains("Chat", StringComparison.OrdinalIgnoreCase))
                return "ChatLog";
            if (z.Contains("Left", StringComparison.OrdinalIgnoreCase))
                return "LeftRail";
            if (z.Contains("Right", StringComparison.OrdinalIgnoreCase))
                return "RightRail";
            if (z.Contains("Modal", StringComparison.OrdinalIgnoreCase) || z.Contains("Center", StringComparison.OrdinalIgnoreCase))
                return "CenterModal";
            return z;
        }

        var nb = line.NormalizedBounds;
        double cx = nb.X + nb.Width * 0.5;
        double cy = nb.Y + nb.Height * 0.5;
        if (cy < 0.11) return "TopBar";
        if (cy > 0.86) return "BottomBar";
        if (cx < 0.28 && cy > 0.60) return "ChatLog";
        if (cx < 0.26) return "LeftRail";
        if (cx > 0.74) return "RightRail";
        return "CenterModal";
    }

    private static int CountNumericReadouts(IEnumerable<string> ocrTexts)
    {
        int total = 0;
        foreach (string t in ocrTexts)
            total += NumericReadoutRegex().Matches(t).Count;
        return total;
    }

    private static int CountActiveFeeds(JsonNode? panelsNode, SessionShotEntry shot)
    {
        if (panelsNode is not JsonObject root)
            return shot.PanelFeedKeys.Count;

        int count = 0;
        if (root["panelFeeds"] is JsonObject pf)
            count += pf.Count(kv => !kv.Key.Equals("w11term.pane", StringComparison.OrdinalIgnoreCase));
        if (root["portFeeds"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is JsonObject row && IsPortFeedShown(row))
                    count++;
            }
        }
        return count;
    }

    private static bool IsPortFeedShown(JsonObject row)
    {
        if (row["shown"] is not JsonValue sv) return false;
        if (sv.TryGetValue<int>(out int i)) return i > 0;
        if (sv.TryGetValue<double>(out double d)) return d > 0;
        if (sv.TryGetValue<bool>(out bool b)) return b;
        return false;
    }

    private static string StripBracketSuffix(string s)
    {
        int idx = s.IndexOf('[');
        return idx > 3 ? s[..idx].Trim() : s.Trim();
    }

    private static HashSet<string> ExtractNormalizedNumbers(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in FormattedNumberRegex().Matches(text))
        {
            string? canon = CanonicalizeNumberToken(m.Value);
            if (canon != null && canon.TrimStart('-').Length >= 2)
                set.Add(canon);
        }
        return set;
    }

    private static string? TryNormalizeSingleNumber(string val)
    {
        string trimmed = val.Trim();
        return SingleNumberRegex().IsMatch(trimmed.Replace(",", string.Empty))
            ? CanonicalizeNumberToken(trimmed)
            : null;
    }

    private static string? CanonicalizeNumberToken(string raw)
    {
        string cleaned = raw.Trim().Replace(",", string.Empty);
        if (decimal.TryParse(cleaned, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out decimal dec))
        {
            // Normalize strips insignificant trailing fractional zeros (e.g. 14798.10 -> 14798.1)
            return (dec / 1.000000000000000000000000000000m).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return null;
    }

    private static string NormalizeSearchText(string s)
    {
        string lower = s.ToLowerInvariant();
        return WhitespacePunctRegex().Replace(lower, " ").Trim();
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

    private static JsonNode? TryParseNode(Dictionary<string, PngTextChunk> chunks, string key)
    {
        if (!chunks.TryGetValue(key, out var chunk)) return null;
        try { return JsonNode.Parse(chunk.Text); }
        catch { return null; }
    }

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:-)?\d[\d,]*(?:\.\d+)?")]
    private static partial Regex FormattedNumberRegex();

    [GeneratedRegex(@"^-?\d+(?:\.\d+)?$")]
    private static partial Regex SingleNumberRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex WhitespacePunctRegex();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:-)?\d[\d,\.]*\s*(?:cr|t|km|m/s|%|au|d|h|/\d+[\d,\.]*\s*[a-zA-Z%]*)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex DistinctiveFigureRegex();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:-)?\d[\d,\.]*(?:/\d[\d,\.]*)?(?:\s*(?:cr|t|km|%|d|h|ms))?(?![\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex NumericReadoutRegex();
}
