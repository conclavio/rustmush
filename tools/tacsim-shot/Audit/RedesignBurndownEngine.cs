using System.Text;
using System.Text.Json;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.Audit;

public sealed class BaselinePinRecord
{
    public int SchemaVersion { get; set; } = 1;
    public string SessionFolder { get; set; } = string.Empty;
    public string SessionName { get; set; } = string.Empty;
    public string PinnedAtUtc { get; set; } = string.Empty;
    public string? Note { get; set; }
}

public sealed record BurndownOptions(
    double ApprovedMaxPixelDriftPercent = 2.5,
    bool FailOnApprovedPixelDrift = true,
    bool FailOnApprovedNewQaIssue = true,
    bool FailOnApprovedFeedDropped = true,
    string? RepoRootPath = null);

public sealed record SessionScoreSnapshot(
    string SessionName,
    int TotalShots,
    int QaHealthScore,
    int QaErrorCount,
    int QaWarningCount,
    int ContrastIssueCount,
    int StyleScore,
    double MedianGameplayChrome,
    int ApprovedCount,
    int InProgressCount,
    int NeedsRedesignCount,
    int BugCount,
    int UntriagedCount);

public sealed record ApprovedRegressionHit(
    string ScreenKey,
    string DisplayLabel,
    int? BaselineSequence,
    int? CurrentSequence,
    string RuleId,
    string Detail);

public sealed record BurndownReport(
    string EvaluatedAtUtc,
    SessionScoreSnapshot Baseline,
    SessionScoreSnapshot Current,
    int QaHealthDelta,
    int ErrorDelta,
    int WarningDelta,
    int StyleScoreDelta,
    double ChromeDelta,
    double ApprovedRatio,
    bool GatePassed,
    List<ApprovedRegressionHit> Regressions);

/// <summary>
/// Redesign Burndown Dashboard &amp; Baseline Lock engine: pins a "Before Redesign" baseline session
/// under the shots root, computes delta scoreboards across QA Health, Contrast Errors, Style DNA,
/// Chrome density, and Triage approval burndown, and runs a regression gate over <c>Approved</c> screens.
/// </summary>
public static class RedesignBurndownEngine
{
    public const string BaselineFileName = "redesign-baseline.json";

    public static BaselinePinRecord PinBaseline(string rootDir, SessionStore baselineStore, string? note = null)
    {
        string folder = string.Equals(
            Path.GetFullPath(baselineStore.OutputDirectory).TrimEnd('\\', '/'),
            Path.GetFullPath(rootDir).TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase)
            ? "."
            : Path.GetFileName(baselineStore.OutputDirectory);

        var rec = new BaselinePinRecord
        {
            SessionFolder = folder,
            SessionName = baselineStore.Manifest.SessionName,
            PinnedAtUtc = DateTime.UtcNow.ToString("O"),
            Note = note
        };
        AtomicFile.Write(Path.Combine(rootDir, BaselineFileName), JsonSerializer.Serialize(rec, TacSimJsonOptions.Pretty));
        return rec;
    }

    public static BaselinePinRecord? LoadPinnedBaseline(string rootDir)
    {
        string path = Path.Combine(rootDir, BaselineFileName);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<BaselinePinRecord>(File.ReadAllText(path, Encoding.UTF8), TacSimJsonOptions.Pretty);
        }
        catch
        {
            return null;
        }
    }

    public static bool ClearPinnedBaseline(string rootDir)
    {
        string path = Path.Combine(rootDir, BaselineFileName);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public static BurndownReport EvaluateAgainstBaseline(
        SessionStore baselineStore,
        SessionStore currentStore,
        BurndownOptions? options = null)
    {
        var opts = options ?? new BurndownOptions();

        var baseAudit = SessionAuditEngine.AuditSession(
            baselineStore.Manifest.SessionName,
            baselineStore.OutputDirectory,
            baselineStore.Manifest.Shots,
            new AuditOptions(RepoRootPath: opts.RepoRootPath));
        var curAudit = SessionAuditEngine.AuditSession(
            currentStore.Manifest.SessionName,
            currentStore.OutputDirectory,
            currentStore.Manifest.Shots,
            new AuditOptions(RepoRootPath: opts.RepoRootPath));

        var baseStyle = StyleDnaAnalyzer.AnalyzeSession(
            baselineStore.Manifest.SessionName,
            baselineStore.OutputDirectory,
            baselineStore.Manifest.Shots);
        var curStyle = StyleDnaAnalyzer.AnalyzeSession(
            currentStore.Manifest.SessionName,
            currentStore.OutputDirectory,
            currentStore.Manifest.Shots);

        var baseSnap = BuildSnapshot(baselineStore.Manifest, baseAudit, baseStyle);
        var curSnap = BuildSnapshot(currentStore.Manifest, curAudit, curStyle);

        // Regression gate over screens marked Approved
        var regressions = CheckApprovedRegressions(baselineStore, currentStore, baseAudit, curAudit, opts);

        double approvedRatio = curSnap.TotalShots > 0 ? curSnap.ApprovedCount / (double)curSnap.TotalShots : 0.0;

        return new BurndownReport(
            EvaluatedAtUtc: DateTime.UtcNow.ToString("O"),
            Baseline: baseSnap,
            Current: curSnap,
            QaHealthDelta: curSnap.QaHealthScore - baseSnap.QaHealthScore,
            ErrorDelta: curSnap.QaErrorCount - baseSnap.QaErrorCount,
            WarningDelta: curSnap.QaWarningCount - baseSnap.QaWarningCount,
            StyleScoreDelta: curSnap.StyleScore - baseSnap.StyleScore,
            ChromeDelta: curSnap.MedianGameplayChrome - baseSnap.MedianGameplayChrome,
            ApprovedRatio: approvedRatio,
            GatePassed: regressions.Count == 0,
            Regressions: regressions);
    }

    public static string FormatMarkdownSummary(BurndownReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## Redesign Burndown — {report.Baseline.SessionName} → {report.Current.SessionName}");
        sb.AppendLine();
        sb.AppendLine("| Metric | Baseline | Current | Delta |");
        sb.AppendLine("| --- | ---: | ---: | ---: |");
        sb.AppendLine($"| **QA Health** | {report.Baseline.QaHealthScore}/100 | {report.Current.QaHealthScore}/100 | {FormatSigned(report.QaHealthDelta)} |");
        sb.AppendLine($"| **QA Errors** | {report.Baseline.QaErrorCount} | {report.Current.QaErrorCount} | {FormatSigned(report.ErrorDelta)} |");
        sb.AppendLine($"| **Contrast Issues** | {report.Baseline.ContrastIssueCount} | {report.Current.ContrastIssueCount} | {FormatSigned(report.Current.ContrastIssueCount - report.Baseline.ContrastIssueCount)} |");
        sb.AppendLine($"| **Style Consistency** | {report.Baseline.StyleScore}/100 | {report.Current.StyleScore}/100 | {FormatSigned(report.StyleScoreDelta)} |");
        sb.AppendLine($"| **Median Gameplay HUD** | {report.Baseline.MedianGameplayChrome:P0} | {report.Current.MedianGameplayChrome:P0} | {(report.ChromeDelta >= 0 ? "+" : "")}{report.ChromeDelta:P0} |");
        sb.AppendLine($"| **Approved Progress** | {report.Baseline.ApprovedCount}/{report.Baseline.TotalShots} | **{report.Current.ApprovedCount}/{report.Current.TotalShots}** ({report.ApprovedRatio:P0}) | {FormatSigned(report.Current.ApprovedCount - report.Baseline.ApprovedCount)} |");
        sb.AppendLine();
        sb.AppendLine($"**Baseline Regression Gate**: {(report.GatePassed ? "✅ PASSED (0 regressions on Approved screens)" : $"❌ FAILED ({report.Regressions.Count} regression(s) on Approved screens)")}");
        foreach (var r in report.Regressions)
            sb.AppendLine($"- `{r.RuleId}` **{r.DisplayLabel}**: {r.Detail}");
        return sb.ToString();
    }

    private static SessionScoreSnapshot BuildSnapshot(SessionManifest manifest, SessionAuditReport audit, StyleDnaReport style)
    {
        var images = manifest.Shots.Where(s => !s.IsVideo).ToList();
        int approved = images.Count(s => string.Equals(s.TriageStatus, "Approved", StringComparison.OrdinalIgnoreCase));
        int inProg = images.Count(s => string.Equals(s.TriageStatus, "InProgress", StringComparison.OrdinalIgnoreCase));
        int needsRedesign = images.Count(s => string.Equals(s.TriageStatus, "NeedsRedesign", StringComparison.OrdinalIgnoreCase));
        int bugs = images.Count(s => string.Equals(s.TriageStatus, "Bug", StringComparison.OrdinalIgnoreCase));
        int untriaged = images.Count(s => string.IsNullOrWhiteSpace(s.TriageStatus));
        int contrast = audit.Findings.Count(f => f.RuleId.Equals("LowTextContrast", StringComparison.OrdinalIgnoreCase));

        return new SessionScoreSnapshot(
            SessionName: manifest.SessionName,
            TotalShots: images.Count,
            QaHealthScore: audit.HealthScore,
            QaErrorCount: audit.ErrorCount,
            QaWarningCount: audit.WarningCount,
            ContrastIssueCount: contrast,
            StyleScore: style.OverallScore,
            MedianGameplayChrome: style.Chrome.MedianGameplayCoverage,
            ApprovedCount: approved,
            InProgressCount: inProg,
            NeedsRedesignCount: needsRedesign,
            BugCount: bugs,
            UntriagedCount: untriaged);
    }

    private static List<ApprovedRegressionHit> CheckApprovedRegressions(
        SessionStore baselineStore,
        SessionStore currentStore,
        SessionAuditReport baseAudit,
        SessionAuditReport curAudit,
        BurndownOptions opts)
    {
        var regressions = new List<ApprovedRegressionHit>();
        var matches = ShotComparisonEngine.MatchSessions(
            baselineStore.OutputDirectory, baselineStore.Manifest.Shots,
            currentStore.OutputDirectory, currentStore.Manifest.Shots);

        var baseFindingsBySeq = baseAudit.Findings.Where(f => f.Sequence > 0)
            .GroupBy(f => f.Sequence).ToDictionary(g => g.Key, g => g.ToList());
        var curFindingsBySeq = curAudit.Findings.Where(f => f.Sequence > 0)
            .GroupBy(f => f.Sequence).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var pair in matches)
        {
            bool baseApproved = pair.Left != null && string.Equals(pair.Left.TriageStatus, "Approved", StringComparison.OrdinalIgnoreCase);
            bool curApproved = pair.Right != null && string.Equals(pair.Right.TriageStatus, "Approved", StringComparison.OrdinalIgnoreCase);
            if (!baseApproved && !curApproved) continue;

            // 1. Approved screen disappeared completely
            if (baseApproved && pair.Right == null)
            {
                regressions.Add(new ApprovedRegressionHit(
                    pair.MatchKey, pair.DisplayLabel, pair.Left!.Sequence, null,
                    "MissingApprovedScreen",
                    $"Baseline Approved shot #{pair.Left.Sequence:D3} ('{pair.DisplayLabel}') is missing from the current session."));
                continue;
            }

            if (pair.Left == null || pair.Right == null) continue;

            // 2. Unexpected pixel drift on a screen already Approved in baseline
            if (opts.FailOnApprovedPixelDrift && baseApproved &&
                pair.LeftPath != null && pair.RightPath != null &&
                File.Exists(pair.LeftPath) && File.Exists(pair.RightPath))
            {
                try
                {
                    using var bmpA = ShotComparisonEngine.LoadBitmapUnlocked(pair.LeftPath);
                    using var bmpB = ShotComparisonEngine.LoadBitmapUnlocked(pair.RightPath);
                    using var diff = ShotComparisonEngine.ComputeVisualDiff(bmpA, bmpB);
                    if (diff.ChangedPercent > opts.ApprovedMaxPixelDriftPercent)
                    {
                        regressions.Add(new ApprovedRegressionHit(
                            pair.MatchKey, pair.DisplayLabel, pair.Left.Sequence, pair.Right.Sequence,
                            "ApprovedPixelDrift",
                            $"Approved screen shifted by {diff.ChangedPercent:0.00}% pixels (budget: ≤ {opts.ApprovedMaxPixelDriftPercent:0.0}%)."));
                    }
                }
                catch { }
            }

            // 3. New QA Error/Warning introduced on an Approved screen
            if (opts.FailOnApprovedNewQaIssue)
            {
                var baseRules = baseFindingsBySeq.TryGetValue(pair.Left.Sequence, out var bf)
                    ? bf.Where(x => x.Severity != AuditSeverity.Info).Select(x => x.RuleId).ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (curFindingsBySeq.TryGetValue(pair.Right.Sequence, out var cf))
                {
                    foreach (var nf in cf.Where(x => x.Severity != AuditSeverity.Info && !baseRules.Contains(x.RuleId)))
                    {
                        regressions.Add(new ApprovedRegressionHit(
                            pair.MatchKey, pair.DisplayLabel, pair.Left.Sequence, pair.Right.Sequence,
                            "ApprovedNewQaIssue",
                            $"New {nf.Severity} `{nf.RuleId}` on Approved screen: {nf.Title}"));
                    }
                }
            }

            // 4. Dropped client panel feed on an Approved screen
            if (opts.FailOnApprovedFeedDropped && pair.Left.PanelFeedKeys.Count > 0)
            {
                var curSet = new HashSet<string>(pair.Right.PanelFeedKeys, StringComparer.OrdinalIgnoreCase);
                var dropped = pair.Left.PanelFeedKeys.Where(k => !curSet.Contains(k)).ToList();
                if (dropped.Count > 0)
                {
                    regressions.Add(new ApprovedRegressionHit(
                        pair.MatchKey, pair.DisplayLabel, pair.Left.Sequence, pair.Right.Sequence,
                        "ApprovedFeedDropped",
                        $"Dropped {dropped.Count} client panel feed(s): {string.Join(", ", dropped.Take(6))}"));
                }
            }
        }

        return regressions;
    }

    private static string FormatSigned(int n) => n > 0 ? $"+{n}" : n.ToString();
}
