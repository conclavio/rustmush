// Unity Content Studio PR Readiness Gate, Schema Risk Classifier & Structured
// PR Release Notes Composer — parity with web/src/lib/content/pr-readiness.ts (PR 40).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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

    public sealed class StudioPrDomainImpactRow
    {
        public string Domain = string.Empty;
        public int FileCount;
        public int NewFileCount;
        public int HighRiskCount;
        public int AddedCount;
        public int ChangedCount;
        public int RemovedCount;
        public int TotalBytes;
        public readonly List<string> FileIds = new List<string>();
    }

    public sealed class StudioPrCompanionWarning
    {
        public string Code = string.Empty;
        public string Severity = "warn";
        public string Message = string.Empty;
        public readonly List<string> FileIds = new List<string>();
    }

    public sealed class StudioPrRemediationStep
    {
        public string ActionId = string.Empty;
        public string Priority = "recommended"; // "blocker" | "recommended" | "advisory"
        public bool AutoFixable;
        public string Label = string.Empty;
        public string Detail = string.Empty;
        public readonly List<string> TargetFileIds = new List<string>();
    }

    public sealed class StudioPrReleaseImpactReport
    {
        public StudioPrReadinessReport Readiness = new StudioPrReadinessReport();
        public readonly List<StudioPrDomainImpactRow> Domains = new List<StudioPrDomainImpactRow>();
        public readonly List<StudioPrCompanionWarning> CompanionWarnings = new List<StudioPrCompanionWarning>();
        public readonly List<string> RecommendedCommands = new List<string>();
        public readonly List<StudioPrRemediationStep> RemediationSteps = new List<StudioPrRemediationStep>();
        public int BlockerStepCount;
        public int AutoFixableStepCount;
        public readonly List<string> LatchedMissingSnapshotIds = new List<string>();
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

            // A pack loads only with the exact versions that it pins. Of a pack that is not staged the
            // catalog knows what the server was built with. A pin that is older than that is wrong.
            // Whether the base branch has a newer one, or a pack that only the running world has, is for
            // the preflight to say.
            if (dag.CyclePackIds.Count > 0)
                AddGate(report, "dag", "Dependencies", "block", $"Circular manifest dependency detected ({string.Join(", ", dag.CyclePackIds)}).");
            else if (DriftedPins(dag, true) is string stagedDrift)
                AddGate(report, "dag", "Dependencies", "block", $"A pin does not match the staged version: {stagedDrift}. Run Check & Sign All.");
            else if (DriftedPins(dag, false) is string unstagedDrift)
                AddGate(report, "dag", "Dependencies", "block", $"A pin is out of date: {unstagedDrift}. Sync the pins.");
            else if ((preflight == null || !preflight.Ok) && PinsNotInBuild(dag, catalogPacks) is string notInBuild)
                AddGate(report, "dag", "Dependencies", "warn", $"This server's build does not have a pinned version: {notInBuild}. The preflight says whether the base branch has it.");
            else if (dag.MissingCount > 0)
                AddGate(report, "dag", "Dependencies", "warn", $"{dag.MissingCount} missing dependency ref(s).");
            else
                AddGate(report, "dag", "Dependencies", "pass", $"Acyclic publish order ({dag.PublishOrder.Count} staged pack(s)).");

            var stalePins = StaleManifestPins(files);
            if (stalePins.Count > 0)
                AddGate(report, "doctrine", "Doctrine Digests", "block", $"{string.Join("; ", stalePins)}. Correct the digest, publish the changed file, and check the manifest again.");
            else
                AddGate(report, "doctrine", "Doctrine Digests", "pass", "Every staged manifest holds the digests of the files staged with it.");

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

        public static string ComposeStructuredPrBody(
            IReadOnlyList<StagedContentFile> files,
            StudioPrReadinessReport report,
            StudioPrReleaseImpactReport impact = null,
            string qualitySectionMarkdown = null)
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
            if (impact != null)
            {
                string verifyMd = ComposeVerificationMarkdown(impact);
                if (!string.IsNullOrEmpty(verifyMd))
                {
                    sb.AppendLine();
                    sb.AppendLine(verifyMd);
                }
            }
            if (!string.IsNullOrWhiteSpace(qualitySectionMarkdown))
            {
                sb.AppendLine();
                sb.AppendLine(qualitySectionMarkdown.Trim());
            }
            return sb.ToString().TrimEnd();
        }

        private static int? ReadManifestVersionInt(JsonNode doc)
        {
            if (doc == null || !doc.IsObject || !doc.ContainsKey("manifest")) return null;
            var m = doc["manifest"];
            if (m == null || !m.IsObject || !m.ContainsKey("version")) return null;
            var v = m["version"];
            if (v == null || v.Kind != JsonKind.Int) return null;
            long val = v.AsLong(0);
            return val >= 1 ? (int)val : (int?)null;
        }

        public static StudioPrReleaseImpactReport AnalyzeReleaseImpact(
            IReadOnlyList<StagedContentFile> files,
            IReadOnlyList<StudioPackSummary> catalogPacks = null,
            IReadOnlyList<string> codeBoundIds = null,
            ContentPrPreflightResponse preflight = null)
        {
            var readiness = Evaluate(files, catalogPacks, codeBoundIds, preflight);
            var dag = TacSimPackDependencyDagModel.BuildDag(files, catalogPacks);
            var report = new StudioPrReleaseImpactReport { Readiness = readiness };

            var riskById = new Dictionary<string, StudioFileRiskSummary>(StringComparer.Ordinal);
            for (int i = 0; i < readiness.FileRisks.Count; i++)
                riskById[readiness.FileRisks[i].Id] = readiness.FileRisks[i];

            var domainMap = new Dictionary<string, StudioPrDomainImpactRow>(StringComparer.Ordinal);
            var newUnitIds = new List<string>();
            var newStationIds = new List<string>();
            var newRhaiIds = new List<string>();
            bool hasLook = false;
            bool hasCast = false;
            bool hasManifestJson = false;

            int count = files != null ? files.Count : 0;
            for (int i = 0; i < count; i++)
            {
                var file = files[i];
                string domain = ClassifyRepoFamily(file.RepoPath);
                riskById.TryGetValue(file.Id, out var fr);
                bool isNew = string.IsNullOrEmpty(file.BaselinePrettyJson);
                string lowerPath = (file.RepoPath ?? string.Empty).ToLowerInvariant();

                if (!domainMap.TryGetValue(domain, out var row))
                {
                    row = new StudioPrDomainImpactRow { Domain = domain };
                    domainMap[domain] = row;
                }
                row.FileCount++;
                if (isNew) row.NewFileCount++;
                if (fr != null && fr.Risk == "high") row.HighRiskCount++;
                if (fr != null)
                {
                    row.AddedCount += fr.AddedCount;
                    row.ChangedCount += fr.ChangedCount;
                    row.RemovedCount += fr.RemovedCount;
                    row.TotalBytes += fr.Bytes;
                }
                row.FileIds.Add(file.Id);

                if (domain == "look") hasLook = true;
                if (domain == "cast") hasCast = true;
                if (lowerPath.EndsWith(".manifest.json", StringComparison.Ordinal)) hasManifestJson = true;

                if (isNew && domain == "unit") newUnitIds.Add(file.Id);
                if (isNew && domain == "station") newStationIds.Add(file.Id);
                if (isNew && lowerPath.EndsWith(".rhai", StringComparison.Ordinal)) newRhaiIds.Add(file.Id);

                if (file.LatchedVersion.HasValue && !file.PreserveHistorical)
                {
                    int? curVer = ReadManifestVersionInt(file.SignedDoc ?? file.CurrentDoc);
                    if (curVer.HasValue && curVer.Value > file.LatchedVersion.Value)
                        report.LatchedMissingSnapshotIds.Add(file.Id);
                }
            }

            var domainList = new List<StudioPrDomainImpactRow>(domainMap.Values);
            domainList.Sort((a, b) => string.CompareOrdinal(a.Domain, b.Domain));
            report.Domains.AddRange(domainList);

            var domainSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < report.Domains.Count; i++) domainSet.Add(report.Domains[i].Domain);

            if (report.LatchedMissingSnapshotIds.Count > 0)
            {
                var w = new StudioPrCompanionWarning
                {
                    Code = "LATCHED_VERSION_NO_SNAPSHOT",
                    Message = $"{report.LatchedMissingSnapshotIds.Count} latched pack(s) bumped manifest.version without Preserve Historical (-vN) enabled.",
                };
                w.FileIds.AddRange(report.LatchedMissingSnapshotIds);
                report.CompanionWarnings.Add(w);
            }
            if (newUnitIds.Count > 0 && !hasLook)
            {
                var w = new StudioPrCompanionWarning
                {
                    Code = "MISSING_COMPANION_LOOK",
                    Message = "New unit pack(s) staged without a companion look/sprite file in crates/mush-pixel/looks/.",
                };
                w.FileIds.AddRange(newUnitIds);
                report.CompanionWarnings.Add(w);
            }
            if (newStationIds.Count > 0 && !hasCast)
            {
                var w = new StudioPrCompanionWarning
                {
                    Code = "MISSING_COMPANION_CAST",
                    Message = "New station neighborhood staged without a companion cast/storefront pack.",
                };
                w.FileIds.AddRange(newStationIds);
                report.CompanionWarnings.Add(w);
            }
            if (newRhaiIds.Count > 0 && !hasManifestJson)
            {
                var w = new StudioPrCompanionWarning
                {
                    Code = "MISSING_COMPANION_MANIFEST",
                    Message = "New Rhai mind script staged without a companion .manifest.json doctrine manifest.",
                };
                w.FileIds.AddRange(newRhaiIds);
                report.CompanionWarnings.Add(w);
            }

            bool hasContentPackDomain =
                domainSet.Contains("station") ||
                domainSet.Contains("cast") ||
                domainSet.Contains("quest") ||
                domainSet.Contains("corridor") ||
                domainSet.Contains("economy") ||
                domainSet.Contains("encounter");
            if (hasContentPackDomain)
            {
                report.RecommendedCommands.Add("cargo test -p tacsim --test domain_world");
                report.RecommendedCommands.Add("cargo test -p tacsim --test domain_economy");
            }
            if (domainSet.Contains("encounter"))
                report.RecommendedCommands.Add("cargo test -p tacsim --test domain_field");
            if (domainSet.Contains("unit") || domainSet.Contains("component"))
                report.RecommendedCommands.Add("cargo test -p tacsim --test domain_arena definitions");
            if (domainSet.Contains("look"))
                report.RecommendedCommands.Add("cargo test -p mush-pixel");
            if (domainSet.Contains("mind"))
                report.RecommendedCommands.Add("cargo test -p tacsim --test domain_arena minds");
            if (hasContentPackDomain || domainSet.Contains("unit") || domainSet.Contains("look"))
                report.RecommendedCommands.Add("cargo test -p mush-contract-tests --test engine_contracts us_spelling");

            var refusedIds = new List<string>();
            var unsignedIds = new List<string>();
            for (int i = 0; i < count; i++)
            {
                if (files[i].Refusals.Count > 0) refusedIds.Add(files[i].Id);
                else if (!files[i].IsChecked) unsignedIds.Add(files[i].Id);
            }

            if (refusedIds.Count > 0)
            {
                var step = new StudioPrRemediationStep
                {
                    ActionId = "resolve_refusals",
                    Priority = "blocker",
                    AutoFixable = false,
                    Label = "Resolve Server Refusals",
                    Detail = $"{refusedIds.Count} file(s) failed server schema validation and must be fixed before opening a PR.",
                };
                step.TargetFileIds.AddRange(refusedIds);
                report.RemediationSteps.Add(step);
            }

            if (preflight != null && (preflight.HasConflicts || preflight.HasErrors))
            {
                var driftedPaths = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < preflight.Files.Count; i++)
                {
                    if (preflight.Files[i].Status == "upstream_drift" || preflight.Files[i].Status == "invalid")
                        driftedPaths.Add(preflight.Files[i].Path);
                }
                var driftedIds = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    if (driftedPaths.Contains(TacSimContentPrCoordinator.FullRepoPath(files[i].RepoPath)))
                        driftedIds.Add(files[i].Id);
                }
                var step = new StudioPrRemediationStep
                {
                    ActionId = "resolve_upstream_drift",
                    Priority = "blocker",
                    AutoFixable = false,
                    Label = "Reconcile Upstream Drift",
                    Detail = $"Preflight detected conflicts or errors against {preflight.BaseBranch} @ {preflight.BaseSha}.",
                };
                step.TargetFileIds.AddRange(driftedIds);
                report.RemediationSteps.Add(step);
            }

            StudioPrReadinessGate payloadGate = null;
            for (int i = 0; i < readiness.Gates.Count; i++)
                if (readiness.Gates[i].Id == "payload") { payloadGate = readiness.Gates[i]; break; }
            if (payloadGate != null && payloadGate.Status == "block")
            {
                report.RemediationSteps.Add(new StudioPrRemediationStep
                {
                    ActionId = "resolve_payload_errors",
                    Priority = "blocker",
                    AutoFixable = false,
                    Label = "Fix Payload Budget / Format",
                    Detail = payloadGate.Detail,
                });
            }

            if (dag.CyclePackIds.Count > 0)
            {
                var step = new StudioPrRemediationStep
                {
                    ActionId = "resolve_dependency_cycles",
                    Priority = "blocker",
                    AutoFixable = false,
                    Label = "Break Dependency Cycle",
                    Detail = $"Circular manifest.requires cycle detected ({string.Join(", ", dag.CyclePackIds)}).",
                };
                step.TargetFileIds.AddRange(dag.CyclePackIds);
                report.RemediationSteps.Add(step);
            }

            if (dag.DriftCount > 0)
            {
                var driftedFromIds = new List<string>();
                for (int i = 0; i < dag.Edges.Count; i++)
                {
                    if (dag.Edges[i].Status == DependencyEdgeStatus.VersionDrift && !driftedFromIds.Contains(dag.Edges[i].FromPackId))
                        driftedFromIds.Add(dag.Edges[i].FromPackId);
                }
                var step = new StudioPrRemediationStep
                {
                    ActionId = "sync_requires_pins",
                    Priority = "recommended",
                    AutoFixable = true,
                    Label = "Sync Requires Pins",
                    Detail = $"Synchronize {dag.DriftCount} drifted manifest.requires version pin(s).",
                };
                step.TargetFileIds.AddRange(driftedFromIds);
                report.RemediationSteps.Add(step);
            }

            if (report.LatchedMissingSnapshotIds.Count > 0)
            {
                var step = new StudioPrRemediationStep
                {
                    ActionId = "enable_historical_snapshots",
                    Priority = "recommended",
                    AutoFixable = true,
                    Label = "Preserve Historical Snapshots",
                    Detail = $"Enable Keep -vN snapshots on {report.LatchedMissingSnapshotIds.Count} version-bumped latched pack(s).",
                };
                step.TargetFileIds.AddRange(report.LatchedMissingSnapshotIds);
                report.RemediationSteps.Add(step);
            }

            if (readiness.UnchangedFileIds.Count > 0)
            {
                var step = new StudioPrRemediationStep
                {
                    ActionId = "prune_unchanged",
                    Priority = "recommended",
                    AutoFixable = true,
                    Label = "Prune Unchanged Files",
                    Detail = $"Remove {readiness.UnchangedFileIds.Count} staged file(s) carrying zero semantic changes.",
                };
                step.TargetFileIds.AddRange(readiness.UnchangedFileIds);
                report.RemediationSteps.Add(step);
            }

            if (unsignedIds.Count > 0)
            {
                var step = new StudioPrRemediationStep
                {
                    ActionId = "check_and_sign_all",
                    Priority = "recommended",
                    AutoFixable = false,
                    Label = "Check & Sign All",
                    Detail = $"Run server schema check and digest signing on {unsignedIds.Count} modified file(s).",
                };
                step.TargetFileIds.AddRange(unsignedIds);
                report.RemediationSteps.Add(step);
            }

            if (preflight == null && count > 0)
            {
                report.RemediationSteps.Add(new StudioPrRemediationStep
                {
                    ActionId = "run_preflight",
                    Priority = "recommended",
                    AutoFixable = false,
                    Label = "Run Preflight Drift Check",
                    Detail = "Verify staged files cleanly against the target base branch before opening the PR.",
                });
            }

            var nonSnapDetails = new List<string>();
            var nonSnapTargets = new List<string>();
            for (int i = 0; i < report.CompanionWarnings.Count; i++)
            {
                var w = report.CompanionWarnings[i];
                if (w.Code == "LATCHED_VERSION_NO_SNAPSHOT") continue;
                nonSnapDetails.Add(w.Message);
                for (int j = 0; j < w.FileIds.Count; j++)
                    if (!nonSnapTargets.Contains(w.FileIds[j])) nonSnapTargets.Add(w.FileIds[j]);
            }
            if (nonSnapDetails.Count > 0)
            {
                var step = new StudioPrRemediationStep
                {
                    ActionId = "review_companions",
                    Priority = "advisory",
                    AutoFixable = false,
                    Label = "Review Companion Packs",
                    Detail = string.Join(" ", nonSnapDetails),
                };
                step.TargetFileIds.AddRange(nonSnapTargets);
                report.RemediationSteps.Add(step);
            }

            for (int i = 0; i < report.RemediationSteps.Count; i++)
            {
                if (report.RemediationSteps[i].Priority == "blocker") report.BlockerStepCount++;
                if (report.RemediationSteps[i].AutoFixable) report.AutoFixableStepCount++;
            }

            return report;
        }

        public static string ComposeVerificationMarkdown(StudioPrReleaseImpactReport impact)
        {
            if (impact == null || (impact.Domains.Count == 0 && impact.RecommendedCommands.Count == 0))
                return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("### Domain Impact & Verification Plan");
            sb.AppendLine();
            sb.AppendLine("| Domain | Files | New | High-Risk | Deltas (+/~/-) |");
            sb.AppendLine("| :--- | :---: | :---: | :---: | :---: |");
            for (int i = 0; i < impact.Domains.Count; i++)
            {
                var d = impact.Domains[i];
                sb.AppendLine($"| `{d.Domain}` | {d.FileCount} | {d.NewFileCount} | {d.HighRiskCount} | +{d.AddedCount} / ~{d.ChangedCount} / -{d.RemovedCount} |");
            }
            if (impact.CompanionWarnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("#### Cross-Pack Advisories");
                sb.AppendLine();
                for (int i = 0; i < impact.CompanionWarnings.Count; i++)
                {
                    var w = impact.CompanionWarnings[i];
                    sb.AppendLine($"- **{w.Code}**: {w.Message}");
                }
            }
            if (impact.RecommendedCommands.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("#### Recommended Verification Commands");
                sb.AppendLine();
                sb.AppendLine("```bash");
                for (int i = 0; i < impact.RecommendedCommands.Count; i++)
                    sb.AppendLine(impact.RecommendedCommands[i]);
                sb.AppendLine("```");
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

        // The pins that are out of date, to the packs that are staged or to those that are not. Null when
        // there are none.
        private static string DriftedPins(StudioPackDependencyDagReport dag, bool toStaged)
        {
            var staged = StagedPackIds(dag);
            var drifts = new List<string>();
            for (int i = 0; i < dag.Edges.Count; i++)
            {
                var e = dag.Edges[i];
                if (e.Status == DependencyEdgeStatus.VersionDrift && staged.Contains(e.ToPackId) == toStaged)
                    drifts.Add($"{e.FromPackId} pins {e.ToPackId}@{e.RequiredVersion}, {(toStaged ? "staged is" : "the repository has")} {e.ActualVersion}");
            }
            return drifts.Count > 0 ? string.Join("; ", drifts) : null;
        }

        // The pins on a version that this server was not built with. Null when there are none.
        private static string PinsNotInBuild(
            StudioPackDependencyDagReport dag, IReadOnlyList<StudioPackSummary> catalogPacks)
        {
            var staged = StagedPackIds(dag);
            var liveOnly = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; catalogPacks != null && i < catalogPacks.Count; i++)
                if (catalogPacks[i].LiveOnly) liveOnly.Add(catalogPacks[i].Id);
            var pins = new List<string>();
            for (int i = 0; i < dag.Edges.Count; i++)
            {
                var e = dag.Edges[i];
                if (e.Status == DependencyEdgeStatus.Ok && !staged.Contains(e.ToPackId)
                    && (e.RequiredVersion != e.ActualVersion || liveOnly.Contains(e.ToPackId)))
                    pins.Add($"{e.FromPackId} pins {e.ToPackId}@{e.RequiredVersion}");
            }
            return pins.Count > 0 ? string.Join("; ", pins) : null;
        }

        private static HashSet<string> StagedPackIds(StudioPackDependencyDagReport dag)
        {
            var staged = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dag.Nodes.Count; i++)
                if (dag.Nodes[i].Staged) staged.Add(dag.Nodes[i].Id);
            return staged;
        }

        // Each digest in a staged manifest that is not that of the text this pull request writes. A
        // manifest was checked against what the server held then, and its files may have changed since.
        private static List<string> StaleManifestPins(IReadOnlyList<StagedContentFile> files)
        {
            const string ext = ".manifest.json";
            var stale = new List<string>();
            var byPath = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            for (int i = 0; files != null && i < files.Count; i++)
                if (files[i] != null) byPath[TacSimContentPrCoordinator.FullRepoPath(files[i].RepoPath)] = files[i];
            foreach (var kv in byPath)
            {
                var doc = kv.Value.SignedDoc ?? kv.Value.CurrentDoc;
                if (!kv.Key.EndsWith(ext, StringComparison.Ordinal) || doc == null || !doc.IsObject) continue;
                string stem = kv.Key.Substring(0, kv.Key.Length - ext.Length);
                foreach (var (field, sibling) in new[] { ("source_sha256", ".rhai"), ("envelope_sha256", ".envelope.json") })
                {
                    if (!doc.ContainsKey(field) || !byPath.TryGetValue(stem + sibling, out StagedContentFile file)) continue;
                    string digest = TacSimMindEnvelopeModel.ComputeSha256HexUtf8(
                        TacSimContentPrCoordinator.FormatStagedFileContent(file.RepoPath, file.SignedDoc ?? file.CurrentDoc));
                    if (doc.Str(field, string.Empty) != digest)
                        stale.Add($"{kv.Value.RepoPath} needs {field} {digest} for {file.RepoPath}");
                }
            }
            return stale;
        }

        private static void AddGate(StudioPrReadinessReport rep, string id, string label, string status, string detail)
        {
            rep.Gates.Add(new StudioPrReadinessGate { Id = id, Label = label, Status = status, Detail = detail });
            if (status == "block") rep.BlockCount++;
            else if (status == "warn") rep.WarnCount++;
        }

        public sealed class StudioWorkspaceReleasePrepReport
        {
            public readonly List<string> LatchedNeedsBumpIds = new List<string>();
            public readonly List<string> LatchedNeedsSnapshotIds = new List<string>();
            public int ProjectedDriftedPinCount;
            public readonly List<string> ProjectedDriftedPackIds = new List<string>();
            public readonly List<string> UnchangedPrunableIds = new List<string>();
            public readonly List<string> BreakingRemovalFileIds = new List<string>();
            public int BreakingRemovedEntriesCount;
            public int PrepScore = 100;
            public string PrepGrade = "A";
            public bool NeedsAutoPrep;
        }

        public sealed class StudioWorkspaceVersionBumpEntry
        {
            public string Id = string.Empty;
            public int FromVersion;
            public int ToVersion;
        }

        public sealed class StudioWorkspaceDocUpdate
        {
            public string Id = string.Empty;
            public JsonNode NextDoc;
        }

        public sealed class StudioWorkspaceReleasePrepResult
        {
            public bool Prepared;
            public readonly List<StagedContentFile> Files = new List<StagedContentFile>();
            public readonly List<StudioWorkspaceDocUpdate> UpdatedDocs = new List<StudioWorkspaceDocUpdate>();
            public readonly List<string> PrunedIds = new List<string>();
            public readonly List<StudioWorkspaceVersionBumpEntry> BumpedVersions = new List<StudioWorkspaceVersionBumpEntry>();
            public readonly List<string> SnapshotsEnabledIds = new List<string>();
            public int PinsSyncedCount;
            public readonly List<string> PinsSyncedFileIds = new List<string>();
            public int TotalActions;
            public int ScoreBefore = 100;
            public int ScoreAfter = 100;
            public string Summary = string.Empty;
        }

        private static string GradeForPrepScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static int CountRemovedTopLevelEntries(JsonNode beforeDoc, JsonNode afterDoc)
        {
            if (beforeDoc == null || !beforeDoc.IsObject || afterDoc == null || !afterDoc.IsObject) return 0;
            var bEntries = beforeDoc["entries"].AsObject();
            var aEntries = afterDoc["entries"].AsObject();
            if (bEntries == null || aEntries == null) return 0;
            int removed = 0;
            foreach (var key in bEntries.Keys)
            {
                if (!aEntries.ContainsKey(key)) removed++;
            }
            return removed;
        }

        private static int? ReadDocManifestVersion(JsonNode doc)
        {
            if (doc == null || !doc.IsObject || !doc["manifest"].IsObject) return null;
            var vNode = doc["manifest"]["version"];
            if (vNode.Kind != JsonKind.Int) return null;
            int ver = doc["manifest"].Int("version", 0);
            return ver >= 1 ? (int?)ver : null;
        }

        private static List<KeyValuePair<string, int>> ReadDocManifestRequires(JsonNode doc)
        {
            var list = new List<KeyValuePair<string, int>>();
            if (doc == null || !doc.IsObject || !doc["manifest"].IsObject) return list;
            var arr = doc["manifest"]["requires"].AsArray();
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                var r = arr[i];
                if (!r.IsObject) continue;
                string id = r.Str("id", string.Empty).Trim();
                var vNode = r["version"];
                int ver = vNode.Kind == JsonKind.Int ? r.Int("version", 0) : 0;
                if (!string.IsNullOrEmpty(id) && ver >= 1)
                    list.Add(new KeyValuePair<string, int>(id, ver));
            }
            return list;
        }

        public static StudioWorkspaceReleasePrepReport AnalyzeReleasePrep(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioPackSummary> catalogPacks = null)
        {
            var rep = new StudioWorkspaceReleasePrepReport();
            var readiness = Evaluate(stagedFiles, catalogPacks);
            var unchangedSet = new HashSet<string>(readiness.UnchangedFileIds, StringComparer.Ordinal);
            rep.UnchangedPrunableIds.AddRange(readiness.UnchangedFileIds);
            rep.UnchangedPrunableIds.Sort(StringComparer.Ordinal);

            var sortedFiles = new List<StagedContentFile>();
            if (stagedFiles != null) sortedFiles.AddRange(stagedFiles);
            sortedFiles.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            var plannedVersions = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < sortedFiles.Count; i++)
            {
                var f = sortedFiles[i];
                if (unchangedSet.Contains(f.Id)) continue;
                var activeDoc = f.SignedDoc ?? f.CurrentDoc;
                int? curVer = ReadDocManifestVersion(activeDoc);
                bool willBump = false;

                if (f.LatchedVersion.HasValue && curVer.HasValue && curVer.Value <= f.LatchedVersion.Value)
                {
                    rep.LatchedNeedsBumpIds.Add(f.Id);
                    plannedVersions[f.Id] = f.LatchedVersion.Value + 1;
                    willBump = true;
                }
                else if (curVer.HasValue)
                {
                    plannedVersions[f.Id] = curVer.Value;
                }

                if (f.LatchedVersion.HasValue && !f.PreserveHistorical &&
                    (willBump || (curVer.HasValue && curVer.Value > f.LatchedVersion.Value)))
                {
                    rep.LatchedNeedsSnapshotIds.Add(f.Id);
                }

                if (!string.IsNullOrEmpty(f.BaselinePrettyJson))
                {
                    JsonNode baseNode = null;
                    try { baseNode = JsonNode.Parse(f.BaselinePrettyJson); } catch { baseNode = null; }
                    if (baseNode != null)
                    {
                        int removedEntries = CountRemovedTopLevelEntries(baseNode, activeDoc);
                        if (removedEntries > 0)
                        {
                            rep.BreakingRemovedEntriesCount += removedEntries;
                            rep.BreakingRemovalFileIds.Add(f.Id);
                        }
                    }
                }
            }

            var effectiveVersionByPack = new Dictionary<string, (int version, bool staged)>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                {
                    var p = catalogPacks[i];
                    if (p != null && !string.IsNullOrEmpty(p.Id) && p.Version >= 1)
                        effectiveVersionByPack[p.Id] = (p.Version, false);
                }
            }
            foreach (var kv in plannedVersions)
                effectiveVersionByPack[kv.Key] = (kv.Value, true);

            for (int i = 0; i < sortedFiles.Count; i++)
            {
                var f = sortedFiles[i];
                if (unchangedSet.Contains(f.Id)) continue;
                var reqs = ReadDocManifestRequires(f.SignedDoc ?? f.CurrentDoc);
                bool fileHasDrift = false;
                for (int r = 0; r < reqs.Count; r++)
                {
                    if (effectiveVersionByPack.TryGetValue(reqs[r].Key, out var held)
                        && TacSimPackDependencyDagModel.IsStalePin(reqs[r].Value, held))
                    {
                        rep.ProjectedDriftedPinCount++;
                        fileHasDrift = true;
                    }
                }
                if (fileHasDrift) rep.ProjectedDriftedPackIds.Add(f.Id);
            }

            int penalty = 0;
            penalty += Math.Min(36, rep.LatchedNeedsBumpIds.Count * 18);
            penalty += Math.Min(20, rep.LatchedNeedsSnapshotIds.Count * 10);
            penalty += Math.Min(20, rep.ProjectedDriftedPinCount * 10);
            penalty += Math.Min(12, rep.UnchangedPrunableIds.Count * 6);
            penalty += Math.Min(12, rep.BreakingRemovalFileIds.Count * 6);

            rep.PrepScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.PrepGrade = GradeForPrepScore(rep.PrepScore);
            rep.NeedsAutoPrep =
                rep.LatchedNeedsBumpIds.Count > 0 ||
                rep.LatchedNeedsSnapshotIds.Count > 0 ||
                rep.ProjectedDriftedPinCount > 0 ||
                rep.UnchangedPrunableIds.Count > 0;
            return rep;
        }

        private static StagedContentFile CloneStagedFile(StagedContentFile src)
        {
            var copy = new StagedContentFile
            {
                Id = src.Id,
                RepoPath = src.RepoPath,
                BaselinePrettyJson = src.BaselinePrettyJson,
                CurrentDoc = src.CurrentDoc != null ? src.CurrentDoc.Clone() : null,
                SignedDoc = src.SignedDoc != null ? src.SignedDoc.Clone() : null,
                Digest = src.Digest,
                IsChecked = src.IsChecked,
                IsPublished = src.IsPublished,
                IsCascade = src.IsCascade,
                LatchedVersion = src.LatchedVersion,
                PreserveHistorical = src.PreserveHistorical,
            };
            copy.Refusals.AddRange(src.Refusals);
            return copy;
        }

        public static StudioWorkspaceReleasePrepResult PrepareWorkspaceForPr(
            IReadOnlyList<StagedContentFile> stagedFiles,
            IReadOnlyList<StudioPackSummary> catalogPacks = null)
        {
            var before = AnalyzeReleasePrep(stagedFiles, catalogPacks);
            var res = new StudioWorkspaceReleasePrepResult
            {
                ScoreBefore = before.PrepScore,
                ScoreAfter = before.PrepScore,
                Summary = "Workspace versions, historical snapshots, and dependency pins are already PR-ready.",
            };
            if (!before.NeedsAutoPrep)
            {
                if (stagedFiles != null) res.Files.AddRange(stagedFiles);
                return res;
            }

            var pruneSet = new HashSet<string>(before.UnchangedPrunableIds, StringComparer.Ordinal);
            var bumpSet = new HashSet<string>(before.LatchedNeedsBumpIds, StringComparer.Ordinal);
            res.PrunedIds.AddRange(before.UnchangedPrunableIds);

            var nextById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            var mutatedDocIds = new HashSet<string>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (pruneSet.Contains(f.Id)) continue;
                    var copy = CloneStagedFile(f);
                    res.Files.Add(copy);
                    nextById[copy.Id] = copy;
                }
            }

            var remainingSortedIds = new List<string>(nextById.Keys);
            remainingSortedIds.Sort(StringComparer.Ordinal);

            // Step 2: auto-bump edited latched packs whose manifest.version <= latchedVersion.
            for (int i = 0; i < remainingSortedIds.Count; i++)
            {
                string id = remainingSortedIds[i];
                var f = nextById[id];
                if (!bumpSet.Contains(id) || !f.LatchedVersion.HasValue) continue;
                var activeDoc = f.SignedDoc ?? f.CurrentDoc;
                int? curVer = ReadDocManifestVersion(activeDoc);
                if (!curVer.HasValue || curVer.Value > f.LatchedVersion.Value) continue;
                int targetVer = f.LatchedVersion.Value + 1;
                var clonedDoc = activeDoc.Clone();
                var manifestObj = clonedDoc["manifest"].AsObject();
                manifestObj["version"] = JsonNode.FromLong(targetVer);
                manifestObj.Remove("digest");
                f.CurrentDoc = clonedDoc;
                f.SignedDoc = null;
                f.IsChecked = false;
                f.Digest = string.Empty;
                mutatedDocIds.Add(id);
                res.BumpedVersions.Add(new StudioWorkspaceVersionBumpEntry
                {
                    Id = id,
                    FromVersion = curVer.Value,
                    ToVersion = targetVer,
                });
            }

            // Step 3: enable Keep -vN historical snapshots on bumped latched packs.
            for (int i = 0; i < remainingSortedIds.Count; i++)
            {
                string id = remainingSortedIds[i];
                var f = nextById[id];
                if (!f.LatchedVersion.HasValue || f.PreserveHistorical) continue;
                int? curVer = ReadDocManifestVersion(f.SignedDoc ?? f.CurrentDoc);
                if (curVer.HasValue && curVer.Value > f.LatchedVersion.Value)
                {
                    f.PreserveHistorical = true;
                    res.SnapshotsEnabledIds.Add(id);
                }
            }

            // Step 4: cascade manifest.requires version pins against updated versions.
            var liveVersionByPack = new Dictionary<string, (int version, bool staged)>(StringComparer.Ordinal);
            if (catalogPacks != null)
            {
                for (int i = 0; i < catalogPacks.Count; i++)
                {
                    var p = catalogPacks[i];
                    if (p != null && !string.IsNullOrEmpty(p.Id) && p.Version >= 1)
                        liveVersionByPack[p.Id] = (p.Version, false);
                }
            }
            for (int i = 0; i < remainingSortedIds.Count; i++)
            {
                string id = remainingSortedIds[i];
                int? ver = ReadDocManifestVersion(nextById[id].SignedDoc ?? nextById[id].CurrentDoc);
                if (ver.HasValue) liveVersionByPack[id] = (ver.Value, true);
            }

            for (int i = 0; i < remainingSortedIds.Count; i++)
            {
                string id = remainingSortedIds[i];
                var f = nextById[id];
                var activeDoc = f.SignedDoc ?? f.CurrentDoc;
                var reqs = ReadDocManifestRequires(activeDoc);
                bool needsPinUpdate = false;
                for (int r = 0; r < reqs.Count; r++)
                {
                    if (liveVersionByPack.TryGetValue(reqs[r].Key, out var held)
                        && TacSimPackDependencyDagModel.IsStalePin(reqs[r].Value, held))
                    {
                        needsPinUpdate = true;
                        break;
                    }
                }
                if (!needsPinUpdate) continue;

                var clonedDoc = mutatedDocIds.Contains(id) ? f.CurrentDoc : activeDoc.Clone();
                var manifestObj = clonedDoc["manifest"].AsObject();
                var rawReqs = clonedDoc["manifest"]["requires"].AsArray();
                if (rawReqs != null)
                {
                    for (int r = 0; r < rawReqs.Count; r++)
                    {
                        var rec = rawReqs[r];
                        if (!rec.IsObject) continue;
                        string reqId = rec.Str("id", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(reqId) &&
                            liveVersionByPack.TryGetValue(reqId, out var held) &&
                            TacSimPackDependencyDagModel.IsStalePin(rec.Int("version", 0), held))
                        {
                            rec["version"] = JsonNode.FromLong(held.version);
                            res.PinsSyncedCount++;
                        }
                    }
                }
                manifestObj.Remove("digest");
                f.CurrentDoc = clonedDoc;
                f.SignedDoc = null;
                f.IsChecked = false;
                f.Digest = string.Empty;
                mutatedDocIds.Add(id);
                res.PinsSyncedFileIds.Add(id);
            }

            for (int i = 0; i < remainingSortedIds.Count; i++)
            {
                string id = remainingSortedIds[i];
                if (mutatedDocIds.Contains(id))
                    res.UpdatedDocs.Add(new StudioWorkspaceDocUpdate { Id = id, NextDoc = nextById[id].CurrentDoc });
            }

            res.TotalActions =
                res.PrunedIds.Count +
                res.BumpedVersions.Count +
                res.SnapshotsEnabledIds.Count +
                res.PinsSyncedCount;

            var after = AnalyzeReleasePrep(res.Files, catalogPacks);
            res.ScoreAfter = after.PrepScore;
            res.Prepared = res.TotalActions > 0;

            var summaryParts = new List<string>();
            if (res.PrunedIds.Count > 0) summaryParts.Add($"{res.PrunedIds.Count} unchanged file(s) pruned");
            if (res.BumpedVersions.Count > 0) summaryParts.Add($"{res.BumpedVersions.Count} latched pack(s) version-bumped");
            if (res.SnapshotsEnabledIds.Count > 0) summaryParts.Add($"{res.SnapshotsEnabledIds.Count} historical snapshot(s) enabled");
            if (res.PinsSyncedCount > 0) summaryParts.Add($"{res.PinsSyncedCount} requires pin(s) cascaded");

            res.Summary = res.Prepared
                ? $"Prepared PR workspace ({res.TotalActions} action(s): {string.Join(", ", summaryParts)}) — prep readiness {before.PrepScore}% -> {after.PrepScore}%."
                : "No automated PR workspace prep actions were applicable.";
            return res;
        }

        // =========================================================================
        // Dependency-Safe Multi-PR Workspace Wave Splitter & Stacked PR Batch Planner
        // (PR 266 / Engine #148)
        // =========================================================================

        public sealed class StudioPrWavePlanFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioPrWaveBundle
        {
            public int WaveIndex;
            public string WaveId = string.Empty;
            public int Tier;
            public string SuggestedBranch = string.Empty;
            public string BaseBranch = "main";
            public string SuggestedTitle = string.Empty;
            public readonly List<string> Domains = new List<string>();
            public readonly List<string> FileIds = new List<string>();
            public readonly List<string> RepoPaths = new List<string>();
            public int FileCount;
            public int TotalBytes;
            public readonly List<string> RequiresWaveIds = new List<string>();
            public bool HasMindTriad;
            public bool HasCycle;
            public bool Oversized;
            public readonly List<string> RefusedFileIds = new List<string>();
            public bool ReadyToOpen;
        }

        public sealed class StudioWorkspacePrWavePlanReport
        {
            public string BaseBranch = "main";
            public int MaxFilesPerWave = 6;
            public int MaxBytesPerWave = 512 * 1024;
            public bool SplitByDomain = true;
            public int TotalFiles;
            public int TotalBytes;
            public int TotalWaves;
            public int IndependentWaveCount;
            public int StackedWaveCount;
            public int ReadyWaveCount;
            public int BlockedWaveCount;
            public int MaxDependencyDepth;
            public int MindTriadGroupsKeptAtomic;
            public int CycleGroupCount;
            public int ErrorCount;
            public int WarningCount;
            public int PlanScore;
            public string Grade = "F";
            public readonly List<StudioPrWaveBundle> Waves = new List<StudioPrWaveBundle>();
            public readonly List<StudioPrWavePlanFinding> Findings = new List<StudioPrWavePlanFinding>();
            public string Summary = string.Empty;
            public string MarkdownPlan = string.Empty;
        }

        private static string ClassifyWaveDomain(string repoPath)
        {
            string norm = (repoPath ?? string.Empty).Replace('\\', '/');
            if (norm.IndexOf("arenas/", StringComparison.Ordinal) >= 0) return "arena";
            if (norm.IndexOf("atlas/region.", StringComparison.Ordinal) >= 0) return "region";
            if (norm.IndexOf("space/picket_cast", StringComparison.Ordinal) >= 0) return "encounter";
            return ClassifyRepoFamily(norm);
        }

        private static string MindTriadStem(string normPath)
        {
            string lower = normPath.ToLowerInvariant();
            if (lower.EndsWith(".manifest.json", StringComparison.Ordinal)) return normPath.Substring(0, normPath.Length - 14);
            if (lower.EndsWith(".envelope.json", StringComparison.Ordinal)) return normPath.Substring(0, normPath.Length - 14);
            if (lower.EndsWith(".rhai", StringComparison.Ordinal)) return normPath.Substring(0, normPath.Length - 5);
            return string.Empty;
        }

        private static string ComputePrWaveGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string FormatBytesCompact(int bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            double kbTenths = Math.Floor((bytes / 1024.0) * 10.0 + 0.5) / 10.0;
            return $"{kbTenths.ToString("0.#", CultureInfo.InvariantCulture)} KB";
        }

        private sealed class WaveFileMeta
        {
            public string Id = string.Empty;
            public string NormPath = string.Empty;
            public string Domain = "content";
            public int Bytes;
            public string TriadStem = string.Empty;
            public bool HasRefusals;
            public readonly List<string> RequiresIds = new List<string>();
        }

        private sealed class WaveAtomicGroup
        {
            public string GroupId = string.Empty;
            public readonly List<string> FileIds = new List<string>();
            public int FileCount;
            public int Bytes;
            public readonly List<string> Domains = new List<string>();
            public string PrimaryDomain = "content";
            public readonly List<string> UpstreamGroupIds = new List<string>();
            public bool IsMindTriad;
            public bool HasCycle;
            public int Tier = -1;
        }

        public static StudioWorkspacePrWavePlanReport PlanWorkspacePrWaves(
            IReadOnlyList<StagedContentFile> stagedFiles,
            int maxFilesPerWave = 6,
            int maxBytesPerWave = 512 * 1024,
            string baseBranch = "main",
            bool splitByDomain = true)
        {
            int capFiles = Math.Max(1, Math.Min(MaxPrFiles, maxFilesPerWave));
            int capBytes = Math.Max(4096, Math.Min(MaxPrTotalBytes, maxBytesPerWave));
            string normBase = string.IsNullOrWhiteSpace(baseBranch) ? "main" : baseBranch.Trim();

            var rep = new StudioWorkspacePrWavePlanReport
            {
                BaseBranch = normBase,
                MaxFilesPerWave = capFiles,
                MaxBytesPerWave = capBytes,
                SplitByDomain = splitByDomain,
            };

            var fileMap = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f == null) continue;
                    string id = (f.Id ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(id) || fileMap.ContainsKey(id)) continue;
                    fileMap[id] = f;
                }
            }

            var sortedIds = new List<string>(fileMap.Keys);
            sortedIds.Sort(StringComparer.Ordinal);

            if (sortedIds.Count == 0)
            {
                rep.ErrorCount = 1;
                rep.PlanScore = 0;
                rep.Grade = "F";
                rep.Findings.Add(new StudioPrWavePlanFinding
                {
                    Severity = "error",
                    Code = "EMPTY_WORKSPACE",
                    TargetId = "workspace",
                    Message = "No staged workspace files are available to split into PR waves.",
                });
                rep.Summary = "PR Wave Plan Grade F (0%) · 0 file(s) -> 0 wave(s) (0 parallel, 0 stacked) · 0/0 ready · 1e/0w";
                rep.MarkdownPlan =
                    "## Dependency-Safe Multi-PR Workspace Wave Plan\n\n" +
                    "- **Score:** Grade F (0%) — 1 error(s), 0 warning(s)\n" +
                    $"- **Budget:** max {capFiles} file(s)/wave · max {FormatBytesCompact(capBytes)}/wave · base `{normBase}`\n" +
                    "- **Summary:** 0 file(s) across 0 PR wave(s)\n\n" +
                    "### Findings\n\n" +
                    "- **[ERROR / EMPTY_WORKSPACE]** No staged workspace files are available to split into PR waves.";
                return rep;
            }

            var metaById = new Dictionary<string, WaveFileMeta>(StringComparer.Ordinal);
            var triadBuckets = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            for (int i = 0; i < sortedIds.Count; i++)
            {
                string id = sortedIds[i];
                var f = fileMap[id];
                string normPath = (f.RepoPath ?? string.Empty).Replace('\\', '/');
                var activeDoc = f.SignedDoc ?? f.CurrentDoc;
                int bytes = activeDoc != null
                    ? Encoding.UTF8.GetByteCount(TacSimContentPrCoordinator.FormatStagedFileContent(f.RepoPath, activeDoc))
                    : 0;
                string triadStem = MindTriadStem(normPath);
                var rawReqs = ReadDocManifestRequires(activeDoc);
                var reqSet = new HashSet<string>(StringComparer.Ordinal);
                for (int r = 0; r < rawReqs.Count; r++)
                {
                    string rid = rawReqs[r].Key;
                    if (!string.Equals(rid, id, StringComparison.Ordinal) && fileMap.ContainsKey(rid))
                        reqSet.Add(rid);
                }
                var meta = new WaveFileMeta
                {
                    Id = id,
                    NormPath = normPath,
                    Domain = ClassifyWaveDomain(normPath),
                    Bytes = bytes,
                    TriadStem = triadStem,
                    HasRefusals = f.Refusals != null && f.Refusals.Count > 0,
                };
                meta.RequiresIds.AddRange(reqSet);
                meta.RequiresIds.Sort(StringComparer.Ordinal);
                metaById[id] = meta;

                if (!string.IsNullOrEmpty(triadStem))
                {
                    if (!triadBuckets.TryGetValue(triadStem, out var tb))
                    {
                        tb = new List<string>();
                        triadBuckets[triadStem] = tb;
                    }
                    tb.Add(id);
                }
            }

            var sccAdj = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            for (int i = 0; i < sortedIds.Count; i++)
                sccAdj[sortedIds[i]] = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < sortedIds.Count; i++)
            {
                var m = metaById[sortedIds[i]];
                for (int r = 0; r < m.RequiresIds.Count; r++)
                    sccAdj[m.Id].Add(m.RequiresIds[r]);
            }
            foreach (var members in triadBuckets.Values)
            {
                if (members.Count < 2) continue;
                for (int k = 0; k + 1 < members.Count; k++)
                {
                    sccAdj[members[k]].Add(members[k + 1]);
                    sccAdj[members[k + 1]].Add(members[k]);
                }
            }

            // Tarjan SCC
            int nextIdx = 0;
            var indexMap = new Dictionary<string, int>(StringComparer.Ordinal);
            var lowLink = new Dictionary<string, int>(StringComparer.Ordinal);
            var onStack = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<string>();
            var rawSccs = new List<List<string>>();

            void StrongConnect(string v)
            {
                indexMap[v] = nextIdx;
                lowLink[v] = nextIdx;
                nextIdx++;
                stack.Push(v);
                onStack.Add(v);

                var neighbors = new List<string>(sccAdj[v]);
                neighbors.Sort(StringComparer.Ordinal);
                for (int ni = 0; ni < neighbors.Count; ni++)
                {
                    string w = neighbors[ni];
                    if (!indexMap.ContainsKey(w))
                    {
                        StrongConnect(w);
                        lowLink[v] = Math.Min(lowLink[v], lowLink[w]);
                    }
                    else if (onStack.Contains(w))
                    {
                        lowLink[v] = Math.Min(lowLink[v], indexMap[w]);
                    }
                }

                if (lowLink[v] == indexMap[v])
                {
                    var comp = new List<string>();
                    while (stack.Count > 0)
                    {
                        string w = stack.Pop();
                        onStack.Remove(w);
                        comp.Add(w);
                        if (string.Equals(w, v, StringComparison.Ordinal)) break;
                    }
                    comp.Sort(StringComparer.Ordinal);
                    rawSccs.Add(comp);
                }
            }

            for (int i = 0; i < sortedIds.Count; i++)
            {
                if (!indexMap.ContainsKey(sortedIds[i]))
                    StrongConnect(sortedIds[i]);
            }

            var groupIdOfFile = new Dictionary<string, string>(StringComparer.Ordinal);
            var groupMap = new Dictionary<string, WaveAtomicGroup>(StringComparer.Ordinal);
            for (int si = 0; si < rawSccs.Count; si++)
            {
                var comp = rawSccs[si];
                string gid = comp[0];
                for (int ci = 0; ci < comp.Count; ci++)
                    groupIdOfFile[comp[ci]] = gid;
            }

            for (int si = 0; si < rawSccs.Count; si++)
            {
                var comp = rawSccs[si];
                string gid = comp[0];
                var compSet = new HashSet<string>(comp, StringComparer.Ordinal);
                int bytes = 0;
                var domSet = new HashSet<string>(StringComparer.Ordinal);
                string firstStem = metaById[comp[0]].TriadStem;
                bool allSameTriadStem = comp.Count >= 2 && !string.IsNullOrEmpty(firstStem);
                bool hasInternalRequires = false;
                var upSet = new HashSet<string>(StringComparer.Ordinal);

                for (int ci = 0; ci < comp.Count; ci++)
                {
                    var m = metaById[comp[ci]];
                    bytes += m.Bytes;
                    domSet.Add(m.Domain);
                    if (!string.Equals(m.TriadStem, firstStem, StringComparison.Ordinal))
                        allSameTriadStem = false;
                    for (int r = 0; r < m.RequiresIds.Count; r++)
                    {
                        string reqId = m.RequiresIds[r];
                        if (compSet.Contains(reqId))
                            hasInternalRequires = true;
                        else if (groupIdOfFile.TryGetValue(reqId, out string upGroup) && !string.Equals(upGroup, gid, StringComparison.Ordinal))
                            upSet.Add(upGroup);
                    }
                }

                bool isMindTriad = allSameTriadStem && !hasInternalRequires;
                bool hasCycle = comp.Count >= 2 && !isMindTriad;
                var domains = new List<string>(domSet);
                domains.Sort(StringComparer.Ordinal);
                var upGroups = new List<string>(upSet);
                upGroups.Sort(StringComparer.Ordinal);

                var ag = new WaveAtomicGroup
                {
                    GroupId = gid,
                    FileCount = comp.Count,
                    Bytes = bytes,
                    PrimaryDomain = domains.Count > 0 ? domains[0] : "content",
                    IsMindTriad = isMindTriad,
                    HasCycle = hasCycle,
                };
                ag.FileIds.AddRange(comp);
                ag.Domains.AddRange(domains);
                ag.UpstreamGroupIds.AddRange(upGroups);
                groupMap[gid] = ag;
            }

            int ComputeTier(string gid)
            {
                var g = groupMap[gid];
                if (g.Tier >= 0) return g.Tier;
                if (g.UpstreamGroupIds.Count == 0)
                {
                    g.Tier = 0;
                    return 0;
                }
                int maxUp = 0;
                for (int ui = 0; ui < g.UpstreamGroupIds.Count; ui++)
                {
                    int ut = ComputeTier(g.UpstreamGroupIds[ui]);
                    if (ut > maxUp) maxUp = ut;
                }
                g.Tier = maxUp + 1;
                return g.Tier;
            }

            var allGroups = new List<WaveAtomicGroup>(groupMap.Values);
            for (int i = 0; i < allGroups.Count; i++)
            {
                var g = allGroups[i];
                int t = ComputeTier(g.GroupId);
                if (t > rep.MaxDependencyDepth) rep.MaxDependencyDepth = t;
                if (g.IsMindTriad) rep.MindTriadGroupsKeptAtomic++;
                if (g.HasCycle) rep.CycleGroupCount++;
            }

            var bucketMap = new Dictionary<string, (int tier, string bucketDomain, List<WaveAtomicGroup> groups)>(StringComparer.Ordinal);
            for (int i = 0; i < allGroups.Count; i++)
            {
                var g = allGroups[i];
                string bDom = splitByDomain ? g.PrimaryDomain : "all";
                string key = g.Tier + "::" + bDom;
                if (!bucketMap.TryGetValue(key, out var bucket))
                {
                    bucket = (g.Tier, bDom, new List<WaveAtomicGroup>());
                    bucketMap[key] = bucket;
                }
                bucket.groups.Add(g);
            }

            var orderedBuckets = new List<(int tier, string bucketDomain, List<WaveAtomicGroup> groups)>(bucketMap.Values);
            orderedBuckets.Sort((a, b) =>
            {
                int c = a.tier.CompareTo(b.tier);
                if (c != 0) return c;
                return string.CompareOrdinal(a.bucketDomain, b.bucketDomain);
            });

            var draftWaves = new List<(int tier, List<WaveAtomicGroup> groups)>();
            for (int bi = 0; bi < orderedBuckets.Count; bi++)
            {
                var bucket = orderedBuckets[bi];
                bucket.groups.Sort((a, b) => string.CompareOrdinal(a.GroupId, b.GroupId));
                var curGroups = new List<WaveAtomicGroup>();
                int curFiles = 0;
                int curBytes = 0;

                for (int gi = 0; gi < bucket.groups.Count; gi++)
                {
                    var g = bucket.groups[gi];
                    if (curGroups.Count > 0 && (curFiles + g.FileCount > capFiles || curBytes + g.Bytes > capBytes))
                    {
                        draftWaves.Add((bucket.tier, curGroups));
                        curGroups = new List<WaveAtomicGroup>();
                        curFiles = 0;
                        curBytes = 0;
                    }
                    curGroups.Add(g);
                    curFiles += g.FileCount;
                    curBytes += g.Bytes;
                }
                if (curGroups.Count > 0)
                    draftWaves.Add((bucket.tier, curGroups));
            }

            var waveIndexOfGroup = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int wi = 0; wi < draftWaves.Count; wi++)
            {
                var gs = draftWaves[wi].groups;
                for (int gi = 0; gi < gs.Count; gi++)
                    waveIndexOfGroup[gs[gi].GroupId] = wi + 1;
            }

            // The wave that each wave's branch grows from, by 1-based index; 0 is the base branch.
            var baseWaveOf = new int[draftWaves.Count + 1];
            for (int wi = 0; wi < draftWaves.Count; wi++)
            {
                var dw = draftWaves[wi];
                int waveIndex = wi + 1;
                string waveId = $"wave_{waveIndex}";

                var fileIds = new List<string>();
                var domSet = new HashSet<string>(StringComparer.Ordinal);
                var reqWaveIdxSet = new HashSet<int>();
                int waveBytes = 0;
                bool hasMindTriad = false;
                bool hasCycle = false;

                for (int gi = 0; gi < dw.groups.Count; gi++)
                {
                    var g = dw.groups[gi];
                    if (g.IsMindTriad) hasMindTriad = true;
                    if (g.HasCycle) hasCycle = true;
                    waveBytes += g.Bytes;
                    fileIds.AddRange(g.FileIds);
                    for (int di = 0; di < g.Domains.Count; di++) domSet.Add(g.Domains[di]);
                    for (int ui = 0; ui < g.UpstreamGroupIds.Count; ui++)
                    {
                        if (waveIndexOfGroup.TryGetValue(g.UpstreamGroupIds[ui], out int uwi) && uwi != waveIndex)
                            reqWaveIdxSet.Add(uwi);
                    }
                }

                fileIds.Sort(StringComparer.Ordinal);
                var domains = new List<string>(domSet);
                domains.Sort(StringComparer.Ordinal);
                string primaryDomain = domains.Count > 0 ? domains[0] : "content";
                var reqWaveIndices = new List<int>(reqWaveIdxSet);
                reqWaveIndices.Sort();

                string suggestedBranch = $"content/wave-{waveIndex}-{primaryDomain}";
                // A branch has one base, so the waves that this one needs, and theirs, form one line in order.
                var line = new SortedSet<int>();
                for (int ri = 0; ri < reqWaveIndices.Count; ri++)
                {
                    for (int idx = reqWaveIndices[ri]; idx > 0; idx = baseWaveOf[idx]) line.Add(idx);
                }
                int baseWave = 0;
                foreach (int idx in line)
                {
                    baseWaveOf[idx] = baseWave;
                    baseWave = idx;
                }
                baseWaveOf[waveIndex] = baseWave;
                string suggestedTitle = fileIds.Count == 1
                    ? $"feat(content): wave {waveIndex} — {primaryDomain} ({fileIds[0]})"
                    : $"feat(content): wave {waveIndex} — {string.Join(" + ", domains)} ({fileIds.Count} files)";

                var bundle = new StudioPrWaveBundle
                {
                    WaveIndex = waveIndex,
                    WaveId = waveId,
                    Tier = dw.tier,
                    SuggestedBranch = suggestedBranch,
                    BaseBranch = normBase,
                    SuggestedTitle = suggestedTitle,
                    FileCount = fileIds.Count,
                    TotalBytes = waveBytes,
                    HasMindTriad = hasMindTriad,
                    HasCycle = hasCycle,
                    Oversized = fileIds.Count > capFiles || waveBytes > capBytes,
                };
                bundle.Domains.AddRange(domains);
                bundle.FileIds.AddRange(fileIds);
                for (int fi = 0; fi < fileIds.Count; fi++)
                {
                    var m = metaById[fileIds[fi]];
                    bundle.RepoPaths.Add(m.NormPath);
                    if (m.HasRefusals) bundle.RefusedFileIds.Add(m.Id);
                }
                for (int ri = 0; ri < reqWaveIndices.Count; ri++)
                    bundle.RequiresWaveIds.Add($"wave_{reqWaveIndices[ri]}");
                bundle.ReadyToOpen = bundle.RefusedFileIds.Count == 0 && !bundle.HasCycle;

                rep.TotalBytes += waveBytes;
                rep.Waves.Add(bundle);
            }
            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                int baseWave = baseWaveOf[wi + 1];
                if (baseWave > 0) rep.Waves[wi].BaseBranch = rep.Waves[baseWave - 1].SuggestedBranch;
            }

            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                var w = rep.Waves[wi];
                if (w.RefusedFileIds.Count > 0)
                {
                    rep.Findings.Add(new StudioPrWavePlanFinding
                    {
                        Severity = "error",
                        Code = "REFUSED_FILES_BLOCKING_WAVE",
                        TargetId = w.WaveId,
                        Message = $"Wave {w.WaveIndex} ({w.SuggestedBranch}) contains {w.RefusedFileIds.Count} refused file(s): {string.Join(", ", w.RefusedFileIds)}.",
                    });
                }
            }
            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                var w = rep.Waves[wi];
                if (w.HasCycle)
                {
                    rep.Findings.Add(new StudioPrWavePlanFinding
                    {
                        Severity = "warning",
                        Code = "DEPENDENCY_CYCLE_GROUPED",
                        TargetId = w.WaveId,
                        Message = $"Wave {w.WaveIndex} ({w.SuggestedBranch}) keeps a circular requires cycle atomic in a single PR.",
                    });
                }
            }
            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                var w = rep.Waves[wi];
                if (w.Oversized)
                {
                    rep.Findings.Add(new StudioPrWavePlanFinding
                    {
                        Severity = "warning",
                        Code = "OVERSIZED_ATOMIC_GROUP",
                        TargetId = w.WaveId,
                        Message = $"Wave {w.WaveIndex} ({w.SuggestedBranch}) exceeds wave cap ({w.FileCount}/{capFiles} files, {FormatBytesCompact(w.TotalBytes)}/{FormatBytesCompact(capBytes)}) due to an atomic group.",
                    });
                }
            }

            rep.TotalFiles = sortedIds.Count;
            rep.TotalWaves = rep.Waves.Count;
            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                if (rep.Waves[wi].BaseBranch == normBase) rep.IndependentWaveCount++;
                if (rep.Waves[wi].ReadyToOpen) rep.ReadyWaveCount++;
            }
            rep.StackedWaveCount = rep.TotalWaves - rep.IndependentWaveCount;
            rep.BlockedWaveCount = rep.TotalWaves - rep.ReadyWaveCount;

            for (int fi = 0; fi < rep.Findings.Count; fi++)
            {
                if (rep.Findings[fi].Severity == "error") rep.ErrorCount++;
                else rep.WarningCount++;
            }

            rep.PlanScore = Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8));
            rep.Grade = ComputePrWaveGrade(rep.PlanScore);

            rep.Summary = $"PR Wave Plan Grade {rep.Grade} ({rep.PlanScore}%) · {rep.TotalFiles} file(s) -> {rep.TotalWaves} wave(s) ({rep.IndependentWaveCount} parallel, {rep.StackedWaveCount} stacked) · {rep.ReadyWaveCount}/{rep.TotalWaves} ready · {rep.ErrorCount}e/{rep.WarningCount}w";

            var sb = new StringBuilder();
            sb.Append("## Dependency-Safe Multi-PR Workspace Wave Plan\n\n");
            sb.Append($"- **Score:** Grade {rep.Grade} ({rep.PlanScore}%) — {rep.ErrorCount} error(s), {rep.WarningCount} warning(s)\n");
            sb.Append($"- **Budget:** max {capFiles} file(s)/wave · max {FormatBytesCompact(capBytes)}/wave · base `{normBase}` · splitByDomain={(splitByDomain ? "true" : "false")}\n");
            sb.Append($"- **Waves:** {rep.TotalFiles} file(s) ({FormatBytesCompact(rep.TotalBytes)}) -> {rep.TotalWaves} wave(s) ({rep.IndependentWaveCount} parallel, {rep.StackedWaveCount} stacked · max depth {rep.MaxDependencyDepth}) · {rep.ReadyWaveCount}/{rep.TotalWaves} ready\n");
            sb.Append($"- **Atomic Guards:** {rep.MindTriadGroupsKeptAtomic} mind triad(s) kept atomic · {rep.CycleGroupCount} dependency cycle group(s)\n\n");
            sb.Append("### PR Wave Schedule\n\n");
            sb.Append("| Wave | Branch | Base | Domains | Files | Size | Depends On | Status |\n");
            sb.Append("| :---: | :--- | :--- | :--- | :---: | :---: | :---: | :---: |");

            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                var w = rep.Waves[wi];
                string depCol = w.RequiresWaveIds.Count > 0 ? string.Join(", ", w.RequiresWaveIds) : "none";
                string statusCol = w.ReadyToOpen ? "Ready" : "Blocked";
                sb.Append($"\n| {w.WaveIndex} | `{w.SuggestedBranch}` | `{w.BaseBranch}` | {string.Join(", ", w.Domains)} | {w.FileCount} | {FormatBytesCompact(w.TotalBytes)} | {depCol} | {statusCol} |");
            }

            sb.Append("\n\n### Wave File Breakdown\n");
            for (int wi = 0; wi < rep.Waves.Count; wi++)
            {
                var w = rep.Waves[wi];
                sb.Append($"\n- **Wave {w.WaveIndex} (`{w.SuggestedBranch}` -> `{w.BaseBranch}`):** {w.SuggestedTitle}");
                for (int pi = 0; pi < w.RepoPaths.Count; pi++)
                {
                    sb.Append($"\n  - `{w.RepoPaths[pi]}`");
                }
            }

            if (rep.Findings.Count > 0)
            {
                sb.Append("\n\n### Findings\n");
                for (int fi = 0; fi < rep.Findings.Count; fi++)
                {
                    var f = rep.Findings[fi];
                    sb.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownPlan = sb.ToString();
            return rep;
        }

        // =========================================================================
        // Multi-PR Workspace Wave Stack Exporter & Stacked gh CLI Script Generator
        // (PR 272 / Engine #154)
        // =========================================================================

        private const string ContentPrefix = "crates/tacsim/content";

        public sealed class StudioWorkspacePrWaveStackFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioWorkspacePrWaveExportStep
        {
            public int WaveIndex;
            public string WaveId = string.Empty;
            public string SuggestedBranch = string.Empty;
            public string BaseBranch = "main";
            public string SuggestedTitle = string.Empty;
            public string CommitMessage = string.Empty;
            public readonly List<string> Domains = new List<string>();
            public readonly List<string> FileIds = new List<string>();
            public readonly List<string> RepoPaths = new List<string>();
            public readonly List<string> SourcePaths = new List<string>();
            public int FileCount;
            public int TotalBytes;
            public readonly List<string> RequiresWaveIds = new List<string>();
            public int UnsignedFileCount;
            public int RefusedFileCount;
            public bool ReadyToOpen;
            public bool Executable;
            public string StackChainLabel = string.Empty;
            public string PrBodyMarkdown = string.Empty;
        }

        public sealed class StudioWorkspacePrWaveStackExportReport
        {
            public string BaseBranch = "main";
            public string RemoteName = "origin";
            public string ContentPrefix = TacSimPrReadinessModel.ContentPrefix;
            public bool DraftPr;
            public int TotalFiles;
            public int TotalBytes;
            public int TotalWaves;
            public int IndependentWaveCount;
            public int StackedWaveCount;
            public int ExecutableWaveCount;
            public int BlockedWaveCount;
            public int UnsignedTotalCount;
            public int RefusedTotalCount;
            public bool ReadyToExecute;
            public int ErrorCount;
            public int WarningCount;
            public int ExportScore;
            public string Grade = "F";
            public readonly List<StudioWorkspacePrWaveExportStep> Steps = new List<StudioWorkspacePrWaveExportStep>();
            public readonly List<StudioWorkspacePrWaveStackFinding> Findings = new List<StudioWorkspacePrWaveStackFinding>();
            public string BashScript = string.Empty;
            public string PowershellScript = string.Empty;
            public string ManifestJson = string.Empty;
            public string Summary = string.Empty;
        }

        private static string EscapeShellSingleQuote(string val)
        {
            return (val ?? string.Empty).Replace("'", "'\"'\"'");
        }

        private static string EscapePowerShellSingleQuote(string val)
        {
            return (val ?? string.Empty).Replace("'", "''");
        }

        /// <summary>The same JSON in ASCII, since Windows PowerShell reads a script without a byte order mark as ANSI text.</summary>
        private static string AsciiJson(string json)
        {
            return Regex.Replace(json, "[\u0080-\uffff]", m => $"\\u{(int)m.Value[0]:x4}");
        }

        /// <summary>The second half of both scripts. A refusal stops the first half with nothing pushed, so the
        /// whole script can be run again.</summary>
        private const string PublishWavesNote = "# The waves are committed. Push them, and open the pull requests.";

        private static string BlockedWaveNote(StudioWorkspacePrWaveExportStep s)
        {
            return s.ReadyToOpen && s.UnsignedFileCount == 0
                ? $"# [blocked] This wave builds on {s.BaseBranch}, which is blocked."
                : $"# [blocked] Resolve {s.RefusedFileCount} refusal(s) and {s.UnsignedFileCount} unsigned file(s) before running this wave.";
        }

        private static string EscapeJsonStr(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        private static void AppendJsonStringArray(StringBuilder sb, List<string> items, string indent)
        {
            if (items == null || items.Count == 0)
            {
                sb.Append("[]");
                return;
            }
            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++)
            {
                sb.Append(indent).Append("  \"").Append(EscapeJsonStr(items[i])).Append("\"");
                if (i + 1 < items.Count) sb.Append(",");
                sb.Append("\n");
            }
            sb.Append(indent).Append("]");
        }

        public static StudioWorkspacePrWaveStackExportReport BuildWorkspacePrWaveStackExport(
            IReadOnlyList<StagedContentFile> files,
            int maxFilesPerWave = 6,
            int maxBytesPerWave = 512 * 1024,
            string baseBranch = "main",
            bool splitByDomain = true,
            string remoteName = "origin",
            bool draftPr = false)
        {
            string normBase = !string.IsNullOrWhiteSpace(baseBranch) ? baseBranch.Trim() : "main";
            string normRemote = !string.IsNullOrWhiteSpace(remoteName) ? remoteName.Trim() : "origin";

            var plan = PlanWorkspacePrWaves(files, maxFilesPerWave, maxBytesPerWave, normBase, splitByDomain);

            var fileById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            if (files != null)
            {
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    string id = f?.Id?.Trim();
                    if (!string.IsNullOrEmpty(id) && !fileById.ContainsKey(id))
                        fileById[id] = f;
                }
            }

            var rep = new StudioWorkspacePrWaveStackExportReport
            {
                BaseBranch = normBase,
                RemoteName = normRemote,
                DraftPr = draftPr,
                TotalFiles = plan.TotalFiles,
                TotalBytes = plan.TotalBytes,
                IndependentWaveCount = plan.IndependentWaveCount,
                StackedWaveCount = plan.StackedWaveCount,
            };

            var bundleOfStep = new List<string>();
            var executableBranches = new HashSet<string>(StringComparer.Ordinal) { normBase };
            int executableWaveCount = 0;
            int unsignedTotalCount = 0;
            int refusedTotalCount = 0;

            if (plan.Waves.Count == 0)
            {
                rep.Findings.Add(new StudioWorkspacePrWaveStackFinding
                {
                    Severity = "error",
                    Code = "EMPTY_WAVE_STACK",
                    TargetId = "stack",
                    Message = "No staged workspace files are available to export as stacked PR waves.",
                });
            }
            else
            {
                for (int wi = 0; wi < plan.Waves.Count; wi++)
                {
                    var w = plan.Waves[wi];
                    int unsignedInWave = 0;
                    for (int fi = 0; fi < w.FileIds.Count; fi++)
                    {
                        if (fileById.TryGetValue(w.FileIds[fi], out var sf) && !sf.IsChecked)
                            unsignedInWave++;
                    }
                    int refusedInWave = w.RefusedFileIds.Count;
                    unsignedTotalCount += unsignedInWave;
                    refusedTotalCount += refusedInWave;

                    bool executable = w.ReadyToOpen && unsignedInWave == 0 && executableBranches.Contains(w.BaseBranch);
                    if (executable)
                    {
                        executableWaveCount++;
                        executableBranches.Add(w.SuggestedBranch);
                    }

                    var waveFiles = new List<StagedContentFile>(w.FileIds.Count);
                    for (int fi = 0; fi < w.FileIds.Count; fi++) waveFiles.Add(fileById[w.FileIds[fi]]);
                    var prFiles = TacSimContentPrCoordinator.BuildPreflightFiles(waveFiles);
                    var bundle = JsonNode.NewObject();
                    bundle["schema"] = JsonNode.FromLong(1);
                    bundle["files"] = prFiles;
                    bundleOfStep.Add(bundle.ToJson());
                    var sourcePaths = new List<string>(prFiles.Count);
                    for (int pi = 0; pi < prFiles.Count; pi++) sourcePaths.Add(prFiles[pi].Str("path"));

                    string commitMessage = $"content(studio): {w.SuggestedTitle}";
                    string after = w.RequiresWaveIds.Count > 0 ? $" (after {string.Join(", ", w.RequiresWaveIds)})" : string.Empty;
                    string stackChainLabel = w.BaseBranch == normBase
                        ? $"independent -> {w.BaseBranch}"
                        : $"stacked on {w.BaseBranch}{after}";

                    var bodySb = new StringBuilder();
                    bodySb.Append($"## Content Studio Wave {w.WaveIndex}/{plan.TotalWaves}: {w.SuggestedTitle}\n\n");
                    bodySb.Append($"- **Branch:** `{w.SuggestedBranch}` -> `{w.BaseBranch}` ({stackChainLabel})\n");
                    bodySb.Append($"- **Domains:** {string.Join(", ", w.Domains)} · {w.FileCount} file(s) ({FormatBytesCompact(w.TotalBytes)})\n\n");
                    bodySb.Append("### Included Files\n");
                    for (int pi = 0; pi < sourcePaths.Count; pi++)
                        bodySb.Append($"\n- `{sourcePaths[pi]}`");

                    var step = new StudioWorkspacePrWaveExportStep
                    {
                        WaveIndex = w.WaveIndex,
                        WaveId = w.WaveId,
                        SuggestedBranch = w.SuggestedBranch,
                        BaseBranch = w.BaseBranch,
                        SuggestedTitle = w.SuggestedTitle,
                        CommitMessage = commitMessage,
                        FileCount = w.FileCount,
                        TotalBytes = w.TotalBytes,
                        UnsignedFileCount = unsignedInWave,
                        RefusedFileCount = refusedInWave,
                        ReadyToOpen = w.ReadyToOpen,
                        Executable = executable,
                        StackChainLabel = stackChainLabel,
                        PrBodyMarkdown = bodySb.ToString(),
                    };
                    step.Domains.AddRange(w.Domains);
                    step.FileIds.AddRange(w.FileIds);
                    step.RepoPaths.AddRange(w.RepoPaths);
                    step.SourcePaths.AddRange(sourcePaths);
                    step.RequiresWaveIds.AddRange(w.RequiresWaveIds);
                    rep.Steps.Add(step);

                    if (refusedInWave > 0)
                    {
                        rep.Findings.Add(new StudioWorkspacePrWaveStackFinding
                        {
                            Severity = "error",
                            Code = "BLOCKED_WAVE_REFUSALS",
                            TargetId = w.WaveId,
                            Message = $"Wave {w.WaveIndex} ({w.SuggestedBranch}) contains {refusedInWave} refused file(s): {string.Join(", ", w.RefusedFileIds)}.",
                        });
                    }
                    if (unsignedInWave > 0)
                    {
                        rep.Findings.Add(new StudioWorkspacePrWaveStackFinding
                        {
                            Severity = "warning",
                            Code = "UNSIGNED_WAVE_FILES",
                            TargetId = w.WaveId,
                            Message = $"Wave {w.WaveIndex} ({w.SuggestedBranch}) has {unsignedInWave} unchecked/unsigned file(s); run Check & Sign All before executing.",
                        });
                    }
                    if (w.HasCycle)
                    {
                        rep.Findings.Add(new StudioWorkspacePrWaveStackFinding
                        {
                            Severity = "warning",
                            Code = "CYCLIC_WAVE_GROUP",
                            TargetId = w.WaveId,
                            Message = $"Wave {w.WaveIndex} ({w.SuggestedBranch}) bundles a cyclic manifest dependency group atomically.",
                        });
                    }
                }
            }

            int totalWaves = rep.Steps.Count;
            int blockedWaveCount = totalWaves - executableWaveCount;
            int errorCount = 0;
            int warningCount = 0;
            for (int fi = 0; fi < rep.Findings.Count; fi++)
            {
                if (string.Equals(rep.Findings[fi].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            bool readyToExecute = totalWaves > 0 && errorCount == 0 && unsignedTotalCount == 0;
            int exportScore = totalWaves == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - errorCount * 20 - warningCount * 8));
            string grade = ComputePrWaveGrade(exportScore);

            // Bash script (LF)
            var bashSb = new StringBuilder();
            bashSb.Append("#!/usr/bin/env bash\n");
            bashSb.Append("set -euo pipefail\n");
            bashSb.Append($"# Content Studio Stacked PR Wave Export ({totalWaves} wave(s), {plan.TotalFiles} file(s), base '{normBase}')\n");
            bashSb.Append("bundle=\"$(mktemp)\"");
            var bashPublish = new StringBuilder();
            for (int i = 0; i < rep.Steps.Count; i++)
            {
                var s = rep.Steps[i];
                string draftFlag = draftPr ? " --draft" : string.Empty;
                var addParts = new List<string>(s.SourcePaths.Count);
                for (int pi = 0; pi < s.SourcePaths.Count; pi++)
                    addParts.Add($"'{EscapeShellSingleQuote(s.SourcePaths[pi])}'");
                string bodySummary = $"Content Studio Wave {s.WaveIndex}/{totalWaves} ({string.Join(", ", s.Domains)}, {s.FileCount} file(s), {s.StackChainLabel}).";
                bashSb.Append($"\n\n# Wave {s.WaveIndex}/{totalWaves}: {s.SuggestedBranch} ({s.StackChainLabel})");
                if (!s.Executable)
                {
                    bashSb.Append('\n').Append(BlockedWaveNote(s));
                    continue;
                }
                bashSb.Append($"\ngit checkout -B '{EscapeShellSingleQuote(s.SuggestedBranch)}' '{EscapeShellSingleQuote(s.BaseBranch)}'");
                bashSb.Append($"\nprintf '%s' '{EscapeShellSingleQuote(bundleOfStep[i])}' > \"$bundle\"");
                bashSb.Append($"\n{TacSimContentPrCoordinator.ApplyBundleProgram} \"$bundle\" .");
                bashSb.Append($"\ngit add -- {string.Join(" ", addParts)}");
                bashSb.Append($"\ngit commit -m '{EscapeShellSingleQuote(s.CommitMessage)}'");
                bashPublish.Append($"\ngit push -u '{EscapeShellSingleQuote(normRemote)}' '{EscapeShellSingleQuote(s.SuggestedBranch)}'");
                bashPublish.Append("\nsleep 3");
                bashPublish.Append($"\ngh pr create --base '{EscapeShellSingleQuote(s.BaseBranch)}' --head '{EscapeShellSingleQuote(s.SuggestedBranch)}' --title '{EscapeShellSingleQuote(s.SuggestedTitle)}' --body '{EscapeShellSingleQuote(bodySummary)}'{draftFlag}");
            }
            if (bashPublish.Length > 0) bashSb.Append("\n\n").Append(PublishWavesNote).Append(bashPublish);

            // Windows PowerShell 5.1 script (LF)
            var psSb = new StringBuilder();
            psSb.Append("$ErrorActionPreference = 'Stop'\n");
            psSb.Append($"# Content Studio Stacked PR Wave Export ({totalWaves} wave(s), {plan.TotalFiles} file(s), base '{normBase}')\n");
            psSb.Append("$bundle = [IO.Path]::GetTempFileName()");
            var psPublish = new StringBuilder();
            for (int i = 0; i < rep.Steps.Count; i++)
            {
                var s = rep.Steps[i];
                string draftFlag = draftPr ? " --draft" : string.Empty;
                var addParts = new List<string>(s.SourcePaths.Count);
                for (int pi = 0; pi < s.SourcePaths.Count; pi++)
                    addParts.Add($"'{EscapePowerShellSingleQuote(s.SourcePaths[pi])}'");
                string bodySummary = $"Content Studio Wave {s.WaveIndex}/{totalWaves} ({string.Join(", ", s.Domains)}, {s.FileCount} file(s), {s.StackChainLabel}).";
                psSb.Append($"\n\n# Wave {s.WaveIndex}/{totalWaves}: {s.SuggestedBranch} ({s.StackChainLabel})");
                if (!s.Executable)
                {
                    psSb.Append('\n').Append(BlockedWaveNote(s));
                    continue;
                }
                psSb.Append($"\ngit checkout -B '{EscapePowerShellSingleQuote(s.SuggestedBranch)}' '{EscapePowerShellSingleQuote(s.BaseBranch)}'; if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}");
                psSb.Append($"\n[IO.File]::WriteAllText($bundle, '{EscapePowerShellSingleQuote(AsciiJson(bundleOfStep[i]))}')");
                psSb.Append($"\n{TacSimContentPrCoordinator.ApplyBundleProgram} $bundle .; if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}");
                psSb.Append($"\ngit add -- {string.Join(", ", addParts)}; if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}");
                psSb.Append($"\ngit commit -m '{EscapePowerShellSingleQuote(s.CommitMessage)}'; if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}");
                psPublish.Append($"\ngit push -u '{EscapePowerShellSingleQuote(normRemote)}' '{EscapePowerShellSingleQuote(s.SuggestedBranch)}'; if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}");
                psPublish.Append("\nStart-Sleep -Seconds 3");
                psPublish.Append($"\ngh pr create --base '{EscapePowerShellSingleQuote(s.BaseBranch)}' --head '{EscapePowerShellSingleQuote(s.SuggestedBranch)}' --title '{EscapePowerShellSingleQuote(s.SuggestedTitle)}' --body '{EscapePowerShellSingleQuote(bodySummary)}'{draftFlag}; if ($LASTEXITCODE -ne 0) {{ exit $LASTEXITCODE }}");
            }
            if (psPublish.Length > 0) psSb.Append("\n\n").Append(PublishWavesNote).Append(psPublish);

            // Manifest JSON (matches JS JSON.stringify(obj, null, 2) byte-for-byte)
            var mj = new StringBuilder();
            mj.Append("{\n");
            mj.Append("  \"schema\": \"tacsim.studio.pr_wave_stack.v1\",\n");
            mj.Append($"  \"base_branch\": \"{EscapeJsonStr(normBase)}\",\n");
            mj.Append($"  \"remote_name\": \"{EscapeJsonStr(normRemote)}\",\n");
            mj.Append($"  \"content_prefix\": \"{EscapeJsonStr(ContentPrefix)}\",\n");
            mj.Append($"  \"draft_pr\": {(draftPr ? "true" : "false")},\n");
            mj.Append($"  \"ready_to_execute\": {(readyToExecute ? "true" : "false")},\n");
            mj.Append($"  \"total_waves\": {totalWaves},\n");
            mj.Append($"  \"executable_wave_count\": {executableWaveCount},\n");
            mj.Append($"  \"blocked_wave_count\": {blockedWaveCount},\n");
            mj.Append($"  \"total_files\": {plan.TotalFiles},\n");
            mj.Append($"  \"total_bytes\": {plan.TotalBytes},\n");
            if (rep.Steps.Count == 0)
            {
                mj.Append("  \"waves\": []\n");
            }
            else
            {
                mj.Append("  \"waves\": [\n");
                for (int i = 0; i < rep.Steps.Count; i++)
                {
                    var s = rep.Steps[i];
                    mj.Append("    {\n");
                    mj.Append($"      \"wave_index\": {s.WaveIndex},\n");
                    mj.Append($"      \"wave_id\": \"{EscapeJsonStr(s.WaveId)}\",\n");
                    mj.Append($"      \"branch\": \"{EscapeJsonStr(s.SuggestedBranch)}\",\n");
                    mj.Append($"      \"base_branch\": \"{EscapeJsonStr(s.BaseBranch)}\",\n");
                    mj.Append($"      \"title\": \"{EscapeJsonStr(s.SuggestedTitle)}\",\n");
                    mj.Append($"      \"commit_message\": \"{EscapeJsonStr(s.CommitMessage)}\",\n");
                    mj.Append("      \"domains\": ");
                    AppendJsonStringArray(mj, s.Domains, "      ");
                    mj.Append(",\n");
                    mj.Append("      \"source_paths\": ");
                    AppendJsonStringArray(mj, s.SourcePaths, "      ");
                    mj.Append(",\n");
                    mj.Append("      \"requires_wave_ids\": ");
                    AppendJsonStringArray(mj, s.RequiresWaveIds, "      ");
                    mj.Append(",\n");
                    mj.Append($"      \"executable\": {(s.Executable ? "true" : "false")}\n");
                    mj.Append(i + 1 < rep.Steps.Count ? "    },\n" : "    }\n");
                }
                mj.Append("  ]\n");
            }
            mj.Append("}");

            rep.TotalWaves = totalWaves;
            rep.ExecutableWaveCount = executableWaveCount;
            rep.BlockedWaveCount = blockedWaveCount;
            rep.UnsignedTotalCount = unsignedTotalCount;
            rep.RefusedTotalCount = refusedTotalCount;
            rep.ReadyToExecute = readyToExecute;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.ExportScore = exportScore;
            rep.Grade = grade;
            rep.BashScript = bashSb.ToString();
            rep.PowershellScript = psSb.ToString();
            rep.ManifestJson = mj.ToString();
            rep.Summary = $"PR Wave Stack Export Grade {grade} ({exportScore}%) · {executableWaveCount}/{totalWaves} executable ({plan.IndependentWaveCount} parallel, {plan.StackedWaveCount} stacked) · {plan.TotalFiles} file(s) · {unsignedTotalCount} unsigned · {errorCount}e/{warningCount}w";
            return rep;
        }
    }
}
