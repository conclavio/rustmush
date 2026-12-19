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
        public string FullPath = string.Empty;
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

    public sealed class StudioSuggestedPrMetadata
    {
        public string Title = "feat(content): Content Studio update";
        public string BranchSlug = "content-update";
        public readonly List<string> Families = new List<string>();
    }

    public sealed class StudioPrReadinessReport
    {
        public string Verdict = "ready"; // "ready" | "needs_review" | "blocked"
        public string HighestRisk = "low";
        public int Score = 100;
        public int BlockCount;
        public int WarnCount;
        public long TotalBytes;
        public int PayloadFileCount;
        public int HistoricalSnapshotCount;
        public readonly List<string> DuplicatePaths = new List<string>();
        public readonly List<string> InvalidContentPaths = new List<string>();
        public readonly List<string> UnchangedFileIds = new List<string>();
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

            var wireFiles = TacSimContentPrCoordinator.BuildStagedPrFiles(files);
            report.PayloadFileCount = wireFiles.Count;
            report.HistoricalSnapshotCount = Math.Max(0, wireFiles.Count - count);

            int oversizedFiles = 0;
            int nearLimitFiles = 0;
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            var serializedFilesArr = JsonNode.NewArray();
            for (int w = 0; w < wireFiles.Count; w++)
            {
                string wp = wireFiles[w].path;
                string wc = wireFiles[w].content ?? string.Empty;
                int bLen = Encoding.UTF8.GetByteCount(wc);
                if (bLen > MaxPrFileBytes) oversizedFiles++;
                else if (bLen > MaxPrFileBytes * 3 / 4) nearLimitFiles++;
                if (!seenPaths.Add(wp) && !report.DuplicatePaths.Contains(wp))
                    report.DuplicatePaths.Add(wp);
                string contentErr = ValidateWireFileContent(wp, wc);
                if (!string.IsNullOrEmpty(contentErr))
                    report.InvalidContentPaths.Add($"{wp} ({contentErr})");
                var fileNode = JsonNode.NewObject();
                fileNode["path"] = JsonNode.FromString(wp);
                fileNode["content"] = JsonNode.FromString(wc);
                serializedFilesArr.Add(fileNode);
            }
            // B-113: measure the serialized JSON request body (including escaping overhead) against the 4 MiB server body cap.
            long totalBytes = 0;
            if (wireFiles.Count > 0)
            {
                var reqEnvelope = JsonNode.NewObject();
                reqEnvelope["branch_slug"] = JsonNode.FromString("content-update");
                reqEnvelope["title"] = JsonNode.FromString("feat(content): Content Studio update");
                reqEnvelope["body"] = JsonNode.FromString(string.Empty);
                reqEnvelope["base_branch"] = JsonNode.FromString("main");
                reqEnvelope["dry_run"] = JsonNode.FromBool(false);
                reqEnvelope["files"] = serializedFilesArr;
                totalBytes = Encoding.UTF8.GetByteCount(reqEnvelope.ToJson());
            }

            for (int i = 0; i < count; i++)
            {
                var f = files[i];
                if (f.Refusals.Count > 0) refused++;
                if (!f.IsChecked) unsignedFiles++;

                JsonNode beforeDoc = !string.IsNullOrEmpty(f.BaselinePrettyJson)
                    ? JsonNode.Parse(f.BaselinePrettyJson)
                    : null;
                JsonNode afterDoc = f.SignedDoc ?? f.CurrentDoc;
                string fullPath = TacSimContentPrCoordinator.FullRepoPath(f.RepoPath);
                int fileBytes = afterDoc != null
                    ? Encoding.UTF8.GetByteCount(TacSimContentPrCoordinator.FormatStagedFileContent(f.RepoPath, afterDoc))
                    : 0;
                var sem = TacSimSemanticDiffModel.Compute(beforeDoc, afterDoc, 60);

                var fr = new StudioFileRiskSummary
                {
                    Id = f.Id,
                    RepoPath = f.RepoPath,
                    FullPath = fullPath,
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

                if (sem.Truncated)
                    Elevate("high", "Large diff truncated beyond 60 semantic changes");

                if (fr.CodeBoundTouched.Count > 0)
                    Elevate("high", $"Touches code-bound actor(s): {string.Join(", ", fr.CodeBoundTouched)}");
                else if (nonProse && fr.Risk == "low")
                    Elevate("medium", "Numeric or structural gameplay fields modified");

                if (meaningful == 0)
                {
                    emptyDiffs++;
                    report.UnchangedFileIds.Add(f.Id);
                }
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

            if (preflight == null)
            {
                AddGate(report, "preflight", "Source Drift", "warn", "Preflight drift check not yet run against target base branch.");
            }
            else if (preflight.HasConflicts || preflight.HasErrors)
            {
                AddGate(report, "preflight", "Source Drift", "block", $"Upstream drift or error detected against {preflight.BaseBranch} @ {preflight.BaseSha}.");
            }
            else
            {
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
            string snapSuffix = report.HistoricalSnapshotCount > 0
                ? $" incl. {report.HistoricalSnapshotCount} historical snapshot(s)"
                : string.Empty;
            if (report.DuplicatePaths.Count > 0)
                AddGate(report, "payload", "Payload Budget", "block", $"Duplicate output repo path(s) detected: {string.Join(", ", report.DuplicatePaths)}.");
            else if (report.InvalidContentPaths.Count > 0)
                AddGate(report, "payload", "Payload Budget", "block", $"Invalid staged payload content: {report.InvalidContentPaths[0]}.");
            else if (report.PayloadFileCount > MaxPrFiles || oversizedFiles > 0 || totalBytes > MaxPrTotalBytes)
                AddGate(report, "payload", "Payload Budget", "block", $"{totalKib:0.0} KiB across {report.PayloadFileCount} file(s){snapSuffix} exceeds coordinator limits (32 files, 1 MiB/file, 4 MiB total).");
            else if (nearLimitFiles > 0 || totalBytes > MaxPrTotalBytes * 3 / 4)
                AddGate(report, "payload", "Payload Budget", "warn", $"{totalKib:0.0} KiB across {report.PayloadFileCount} file(s){snapSuffix} is above 75% of coordinator cap.");
            else
                AddGate(report, "payload", "Payload Budget", "pass", $"{totalKib:0.0} KiB across {report.PayloadFileCount} file(s){snapSuffix} (within 1 MiB/file, 4 MiB PR cap).");

            report.Verdict = report.BlockCount > 0 ? "blocked" : report.WarnCount > 0 ? "needs_review" : "ready";
            report.Score = Math.Max(0, 100 - report.BlockCount * 30 - report.WarnCount * 10);
            return report;
        }

        public static StudioSuggestedPrMetadata SuggestPrMetadata(IReadOnlyList<StagedContentFile> files)
        {
            var result = new StudioSuggestedPrMetadata();
            if (files == null || files.Count == 0) return result;

            bool allNew = true;
            for (int i = 0; i < files.Count; i++)
            {
                string fam = ClassifyRepoFamily(files[i].RepoPath);
                if (!result.Families.Contains(fam)) result.Families.Add(fam);
                if (!string.IsNullOrEmpty(files[i].BaselinePrettyJson)) allNew = false;
            }

            string verb = allNew ? "add" : "update";
            string primaryStem = CleanFileStem(files[0].RepoPath);
            string primaryFamily = result.Families.Count > 0 ? result.Families[0] : "content";

            if (files.Count == 1)
            {
                result.Title = $"feat({primaryFamily}): {verb} {primaryStem}";
                result.BranchSlug = SanitizeBranchSlug($"{primaryFamily}-{primaryStem}-{verb}");
                return result;
            }

            int extra = files.Count - 1;
            string scope = result.Families.Count == 1 ? primaryFamily : "content";
            result.Title = $"feat({scope}): {verb} {primaryStem} and {extra} other file{(extra == 1 ? string.Empty : "s")}";
            string rawSlug = result.Families.Count == 1
                ? $"{primaryFamily}-{primaryStem}-batch-{files.Count}"
                : $"{primaryStem}-{result.Families[0]}-{result.Families[1]}";
            result.BranchSlug = SanitizeBranchSlug(rawSlug);
            return result;
        }

        public static string ComposeStructuredPrBody(IReadOnlyList<StagedContentFile> files, StudioPrReadinessReport report)
        {
            var sb = new StringBuilder();
            string verdictLabel = report.Verdict == "ready" ? "Ready" : report.Verdict == "blocked" ? "Blocked" : "Needs Review";
            sb.AppendLine("## Content Studio Change Summary");
            sb.AppendLine();
            sb.AppendLine($"- **Readiness:** {verdictLabel} ({report.Score}%)");
            sb.AppendLine($"- **Highest Risk:** {report.HighestRisk.ToUpperInvariant()}");
            sb.AppendLine($"- **Staged Files:** {(files != null ? files.Count : 0)}");
            if (report.PublishOrder.Count > 0)
            {
                var quoted = new List<string>(report.PublishOrder.Count);
                for (int i = 0; i < report.PublishOrder.Count; i++) quoted.Add($"`{report.PublishOrder[i]}`");
                sb.AppendLine($"- **Publish Order:** {string.Join(" -> ", quoted)}");
            }
            sb.AppendLine();
            sb.AppendLine("### File Risk & Semantic Changes");
            sb.AppendLine();
            sb.AppendLine("| Repo Path | Risk | Changes (+/~/-) | Highlights |");
            sb.AppendLine("| :--- | :---: | :---: | :--- |");
            for (int i = 0; i < report.FileRisks.Count; i++)
            {
                var fr = report.FileRisks[i];
                string highlights = fr.SampleChanges.Count > 0
                    ? string.Join("; ", fr.SampleChanges).Replace("|", "/")
                    : string.Join("; ", fr.Reasons).Replace("|", "/");
                string path = !string.IsNullOrEmpty(fr.FullPath)
                    ? fr.FullPath
                    : TacSimContentPrCoordinator.FullRepoPath(fr.RepoPath);
                sb.AppendLine($"| `{path}` | {fr.Risk} | +{fr.AddedCount} / ~{fr.ChangedCount} / -{fr.RemovedCount} | {highlights} |");
            }
            sb.AppendLine();
            sb.AppendLine("### Automated Readiness Checklist");
            sb.AppendLine();
            for (int i = 0; i < report.Gates.Count; i++)
            {
                var g = report.Gates[i];
                sb.AppendLine($"- [{(g.Status == "pass" ? "x" : " ")}] **{g.Label}** ({g.Status}): {g.Detail}");
            }
            return sb.ToString().TrimEnd();
        }

        private static string ValidateWireFileContent(string path, string content)
        {
            if (content.IndexOf('\0') >= 0) return "contains NUL byte";
            string trimmed = content.Trim();
            if (path.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(trimmed)) return "empty Rhai script";
                if (trimmed.StartsWith("{", StringComparison.Ordinal))
                {
                    try
                    {
                        var parsed = JsonNode.Parse(trimmed);
                        if (parsed != null && parsed.IsObject)
                            return "contains serialized JSON object instead of raw Rhai";
                    }
                    catch
                    {
                        // Regular Rhai source that happens to open with `{` block
                    }
                }
                return null;
            }
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                JsonNode parsed;
                try
                {
                    parsed = JsonNode.Parse(content);
                }
                catch
                {
                    return "invalid JSON syntax";
                }
                if (parsed == null || !parsed.IsObject) return "JSON root must be an object";
                if (parsed.ContainsKey("manifest"))
                {
                    var manifest = parsed["manifest"];
                    if (manifest == null || !manifest.IsObject)
                        return "manifest must be an object with a non-empty string id";
                    string mid = manifest.Str("id", string.Empty);
                    if (string.IsNullOrWhiteSpace(mid)) return "manifest.id must be a non-empty string";
                    if (manifest.ContainsKey("version"))
                    {
                        var ver = manifest["version"];
                        if (ver == null || ver.Kind != JsonKind.Int || ver.AsLong(0) < 1)
                            return "manifest.version must be a positive integer";
                    }
                }
            }
            return null;
        }

        private static string ClassifyRepoFamily(string repoPath)
        {
            string norm = (repoPath ?? string.Empty).Replace('\\', '/');
            if (norm.IndexOf("world/", StringComparison.Ordinal) >= 0 || norm.IndexOf("atlas/neighborhood.", StringComparison.Ordinal) >= 0) return "station";
            if (norm.IndexOf("cast/", StringComparison.Ordinal) >= 0 || norm.IndexOf("crew/", StringComparison.Ordinal) >= 0 || norm.IndexOf("passengers/", StringComparison.Ordinal) >= 0) return "cast";
            if (norm.IndexOf("quests/", StringComparison.Ordinal) >= 0) return "quest";
            if (norm.IndexOf("units/", StringComparison.Ordinal) >= 0) return "unit";
            if (norm.IndexOf("looks/", StringComparison.Ordinal) >= 0) return "look";
            if (norm.IndexOf("minds/", StringComparison.Ordinal) >= 0) return "mind";
            if (norm.IndexOf("proving/", StringComparison.Ordinal) >= 0 || norm.IndexOf("field/", StringComparison.Ordinal) >= 0) return "encounter";
            if (norm.IndexOf("lane/", StringComparison.Ordinal) >= 0 || norm.IndexOf("atlas/", StringComparison.Ordinal) >= 0 || norm.IndexOf("relays/", StringComparison.Ordinal) >= 0 || norm.IndexOf("sky/", StringComparison.Ordinal) >= 0) return "corridor";
            if (norm.IndexOf("market/", StringComparison.Ordinal) >= 0 || norm.IndexOf("industry/", StringComparison.Ordinal) >= 0) return "economy";
            if (norm.IndexOf("weapons/", StringComparison.Ordinal) >= 0 || norm.IndexOf("sensors/", StringComparison.Ordinal) >= 0 || norm.IndexOf("space/", StringComparison.Ordinal) >= 0 || norm.IndexOf("ammunition/", StringComparison.Ordinal) >= 0 || norm.IndexOf("plants/", StringComparison.Ordinal) >= 0 || norm.IndexOf("tools/", StringComparison.Ordinal) >= 0 || norm.IndexOf("hardware/", StringComparison.Ordinal) >= 0) return "component";
            return "content";
        }

        private static string CleanFileStem(string repoPath)
        {
            string norm = (repoPath ?? string.Empty).Replace('\\', '/');
            int slash = norm.LastIndexOf('/');
            string name = slash >= 0 ? norm.Substring(slash + 1) : norm;
            if (name.EndsWith(".envelope.json", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 14);
            else if (name.EndsWith(".manifest.json", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 14);
            else if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 5);
            else if (name.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 5);
            if (name.StartsWith("neighborhood.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(13);
            else if (name.StartsWith("region.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(7);
            return string.IsNullOrEmpty(name) ? "pack" : name;
        }

        private static string SanitizeBranchSlug(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "content-update";
            var sb = new StringBuilder();
            bool prevDash = false;
            for (int i = 0; i < raw.Length && sb.Length < 48; i++)
            {
                char c = char.ToLowerInvariant(raw[i]);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    sb.Append(c);
                    prevDash = false;
                }
                else if (sb.Length > 0 && !prevDash)
                {
                    sb.Append('-');
                    prevDash = true;
                }
            }
            string s = sb.ToString().Trim('-');
            return string.IsNullOrEmpty(s) ? "content-update" : s;
        }

        private static void AddGate(StudioPrReadinessReport rep, string id, string label, string status, string detail)
        {
            rep.Gates.Add(new StudioPrReadinessGate { Id = id, Label = label, Status = status, Detail = detail });
            if (status == "block") rep.BlockCount++;
            else if (status == "warn") rep.WarnCount++;
        }
    }
}
