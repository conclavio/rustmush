// Unity Content Studio PR Readiness Gate, Schema Risk Classifier & Structured
// PR Release Notes Composer — parity with web/src/lib/content/pr-readiness.ts (PR 40).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioFileRiskSummary
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public string Risk = "low"; // "low" | "medium" | "high"
        public readonly List<string> Reasons = new List<string>();
        public int AddedCount;
        public int ChangedCount;
        public int RemovedCount;
        public int Bytes;
        public readonly List<string> CodeBoundTouched = new List<string>();
        public readonly List<string> SampleChanges = new List<string>();
    }

    public sealed class StudioPrReadinessGate
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Status = "pass"; // "pass" | "warn" | "block"
        public string Detail = string.Empty;
    }

    public sealed class StudioPrReadinessReport
    {
        public string Verdict = "ready"; // "ready" | "needs_review" | "blocked"
        public string HighestRisk = "low";
        public int Score = 100;
        public int BlockCount;
        public int WarnCount;
        public long TotalBytes;
        public readonly List<string> PublishOrder = new List<string>();
        public readonly List<StudioFileRiskSummary> FileRisks = new List<StudioFileRiskSummary>();
        public readonly List<StudioPrReadinessGate> Gates = new List<StudioPrReadinessGate>();
    }

    public static class TacSimPrReadinessModel
    {
        public const int MaxPrFileBytes = 1024 * 1024;
        public const int MaxPrTotalBytes = 4 * 1024 * 1024;
        public const int MaxPrFiles = 32;

        private static readonly HashSet<string> ProseKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "note", "desc", "short_desc", "label", "prose", "help", "persona",
            "background", "speech_style", "fallback", "introduction", "completion",
            "instructions", "title",
        };

        private static int RiskRank(string r) => r == "high" ? 3 : r == "medium" ? 2 : 1;

        private static string LastSegment(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string[] parts = path.Split('.');
            string last = parts.Length > 0 ? parts[parts.Length - 1] : string.Empty;
            int br = last.IndexOf('[');
            return br >= 0 ? last.Substring(0, br) : last;
        }

        public static StudioPrReadinessReport Evaluate(
            IReadOnlyList<StagedContentFile> files,
            IReadOnlyList<StudioPackSummary> catalogPacks = null,
            IReadOnlyList<string> codeBoundIds = null,
            ContentPrPreflightResponse preflight = null)
        {
            var report = new StudioPrReadinessReport();
            int count = files != null ? files.Count : 0;
            var dag = TacSimPackDependencyDagModel.BuildDag(files, catalogPacks);
            report.PublishOrder.AddRange(dag.PublishOrder);

            var preflightByPath = new Dictionary<string, ContentPrPreflightFileReport>(StringComparer.Ordinal);
            if (preflight != null)
            {
                for (int p = 0; p < preflight.Files.Count; p++)
                    preflightByPath[preflight.Files[p].Path] = preflight.Files[p];
            }

            var cbSet = new HashSet<string>(StringComparer.Ordinal);
            if (codeBoundIds != null)
            {
                for (int i = 0; i < codeBoundIds.Count; i++) cbSet.Add(codeBoundIds[i]);
            }

            var allCodeBound = new HashSet<string>(StringComparer.Ordinal);
            int emptyDiffs = 0;
            int refused = 0;
            int unsignedFiles = 0;
            long totalBytes = 0;
            int oversizedFiles = 0;
            int nearLimitFiles = 0;

            for (int i = 0; i < count; i++)
            {
                var f = files[i];
                if (f.Refusals.Count > 0) refused++;
                if (!f.IsChecked) unsignedFiles++;

                JsonNode beforeDoc = !string.IsNullOrEmpty(f.BaselinePrettyJson)
                    ? JsonNode.Parse(f.BaselinePrettyJson)
                    : null;
                JsonNode afterDoc = f.SignedDoc ?? f.CurrentDoc;
                int fileBytes = afterDoc != null
                    ? TacSimContentPrCoordinator.FormatStagedFileContent(f.RepoPath, afterDoc).Length
                    : 0;
                totalBytes += fileBytes;
                if (fileBytes > MaxPrFileBytes) oversizedFiles++;
                else if (fileBytes > MaxPrFileBytes * 3 / 4) nearLimitFiles++;
                var sem = TacSimSemanticDiffModel.Compute(beforeDoc, afterDoc, 60);

                var fr = new StudioFileRiskSummary
                {
                    Id = f.Id,
                    RepoPath = f.RepoPath,
                    AddedCount = sem.AddedCount,
                    ChangedCount = sem.ChangedCount,
                    RemovedCount = sem.RemovedCount,
                    Bytes = fileBytes,
                };

                void Elevate(string level, string reason)
                {
                    if (RiskRank(level) > RiskRank(fr.Risk)) fr.Risk = level;
                    if (!fr.Reasons.Contains(reason)) fr.Reasons.Add(reason);
                }

                if (f.Refusals.Count > 0)
                    Elevate("high", $"{f.Refusals.Count} server check refusal(s)");

                if (preflightByPath.TryGetValue(TacSimContentPrCoordinator.FullRepoPath(f.RepoPath), out var pf) &&
                    (pf.Status == "upstream_drift" || pf.Status == "invalid"))
                {
                    Elevate("high", $"Preflight {pf.Status}");
                }

                if (f.RepoPath.EndsWith(".rhai", StringComparison.Ordinal)
                    || f.RepoPath == "resolution.json"
                    || f.RepoPath == "hardware/governed_hardware.json")
                {
                    Elevate("high", "Combat doctrine or core rules table");
                }

                bool nonProse = false;
                int meaningful = 0;
                for (int c = 0; c < sem.Changes.Count; c++)
                {
                    var ch = sem.Changes[c];
                    if (ch.Path.StartsWith("manifest.requires", StringComparison.Ordinal) || ch.Path == "manifest.id")
                        Elevate("high", "Manifest dependency or pack identity changed");
                    else if (ch.Path == "manifest.version")
                        Elevate("medium", "Manifest version bumped");

                    if (ch.Kind == SemanticChangeKind.Removed)
                        Elevate("high", "Removes existing schema keys or entries");
                    else if (ch.Kind == SemanticChangeKind.Added)
                        Elevate("medium", "Adds new entries or fields");

                    if (ch.Path != "manifest.digest")
                    {
                        meaningful++;
                        if (fr.SampleChanges.Count < 3) fr.SampleChanges.Add(ch.Summary);
                        if (!ProseKeys.Contains(LastSegment(ch.Path))) nonProse = true;
                    }

                    foreach (string cb in cbSet)
                    {
                        if (ch.Path.IndexOf(cb, StringComparison.Ordinal) >= 0)
                        {
                            if (!fr.CodeBoundTouched.Contains(cb)) fr.CodeBoundTouched.Add(cb);
                            allCodeBound.Add(cb);
                        }
                    }
                }

                if (fr.CodeBoundTouched.Count > 0)
                    Elevate("high", $"Touches code-bound actor(s): {string.Join(", ", fr.CodeBoundTouched)}");
                else if (nonProse && fr.Risk == "low")
                    Elevate("medium", "Numeric or structural gameplay fields modified");

                if (meaningful == 0) emptyDiffs++;
                if (fr.Reasons.Count == 0)
                    fr.Reasons.Add(meaningful == 0 ? "No semantic delta from baseline" : "Prose or label update");

                if (RiskRank(fr.Risk) > RiskRank(report.HighestRisk))
                    report.HighestRisk = fr.Risk;
                report.FileRisks.Add(fr);
            }

            // Gates
            if (count == 0)
                AddGate(report, "signed", "Check & Sign", "warn", "No staged files yet.");
            else if (refused > 0)
                AddGate(report, "signed", "Check & Sign", "block", $"{refused} file(s) failed server schema check.");
            else if (unsignedFiles > 0)
                AddGate(report, "signed", "Check & Sign", "warn", $"{unsignedFiles} file(s) not yet checked/signed.");
            else
                AddGate(report, "signed", "Check & Sign", "pass", $"All {count} file(s) checked and digest-signed.");

            if (dag.CyclePackIds.Count > 0)
                AddGate(report, "dag", "Dependencies", "block", $"Circular manifest dependency detected ({string.Join(", ", dag.CyclePackIds)}).");
            else if (dag.DriftCount > 0 || dag.MissingCount > 0)
                AddGate(report, "dag", "Dependencies", "warn", $"{dag.DriftCount} drifted pin(s), {dag.MissingCount} missing dependency ref(s).");
            else
                AddGate(report, "dag", "Dependencies", "pass", $"Acyclic publish order ({dag.PublishOrder.Count} staged pack(s)).");

            if (preflight != null)
            {
                if (preflight.HasConflicts || preflight.HasErrors)
                    AddGate(report, "preflight", "Source Drift", "block", $"Upstream drift or error detected against {preflight.BaseBranch} @ {preflight.BaseSha}.");
                else
                    AddGate(report, "preflight", "Source Drift", "pass", $"Clean against {preflight.BaseBranch} @ {preflight.BaseSha}.");
            }

            if (allCodeBound.Count > 0)
                AddGate(report, "code_bound", "Code-Bound", "warn", $"Modifies {allCodeBound.Count} code-bound actor(s).");
            else
                AddGate(report, "code_bound", "Code-Bound", "pass", "No code-bound actors altered.");

            if (count > 0 && emptyDiffs > 0)
                AddGate(report, "diffs", "Clean Diffs", "warn", $"{emptyDiffs} staged file(s) have no semantic changes.");
            else
                AddGate(report, "diffs", "Clean Diffs", "pass", "Every staged file carries semantic edits.");

            report.TotalBytes = totalBytes;
            double totalKib = totalBytes / 1024.0;
            if (count > MaxPrFiles || oversizedFiles > 0 || totalBytes > MaxPrTotalBytes)
                AddGate(report, "payload", "Payload Budget", "block", $"{totalKib:0.0} KiB across {count} file(s) exceeds coordinator limits (32 files, 1 MiB/file, 4 MiB total).");
            else if (nearLimitFiles > 0 || totalBytes > MaxPrTotalBytes * 3 / 4)
                AddGate(report, "payload", "Payload Budget", "warn", $"{totalKib:0.0} KiB across {count} file(s) is above 75% of coordinator cap.");
            else
                AddGate(report, "payload", "Payload Budget", "pass", $"{totalKib:0.0} KiB across {count} file(s) (within 1 MiB/file, 4 MiB PR cap).");

            report.Verdict = report.BlockCount > 0 ? "blocked" : report.WarnCount > 0 ? "needs_review" : "ready";
            report.Score = Math.Max(0, 100 - report.BlockCount * 30 - report.WarnCount * 10);
            return report;
        }

        public static string ComposeStructuredPrBody(IReadOnlyList<StagedContentFile> files, StudioPrReadinessReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine("## Content Studio Change Summary");
            sb.AppendLine();
            sb.AppendLine($"- **Readiness:** {report.Verdict} ({report.Score}%)");
            sb.AppendLine($"- **Highest Risk:** {report.HighestRisk.ToUpperInvariant()}");
            sb.AppendLine($"- **Staged Files:** {(files != null ? files.Count : 0)}");
            if (report.PublishOrder.Count > 0)
                sb.AppendLine($"- **Publish Order:** {string.Join(" -> ", report.PublishOrder)}");
            sb.AppendLine();
            sb.AppendLine("### Automated Readiness Checklist");
            for (int i = 0; i < report.Gates.Count; i++)
            {
                var g = report.Gates[i];
                sb.AppendLine($"- [{(g.Status == "pass" ? "x" : " ")}] **{g.Label}** ({g.Status}): {g.Detail}");
            }
            return sb.ToString().TrimEnd();
        }

        private static void AddGate(StudioPrReadinessReport rep, string id, string label, string status, string detail)
        {
            rep.Gates.Add(new StudioPrReadinessGate { Id = id, Label = label, Status = status, Detail = detail });
            if (status == "block") rep.BlockCount++;
            else if (status == "warn") rep.WarnCount++;
        }
    }
}
