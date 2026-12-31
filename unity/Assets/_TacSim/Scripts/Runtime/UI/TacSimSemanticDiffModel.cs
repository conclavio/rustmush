using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public enum SemanticChangeKind
    {
        Added = 0,
        Removed = 1,
        Changed = 2
    }

    public sealed class StudioSemanticChange
    {
        public string Path = string.Empty;
        public SemanticChangeKind Kind;
        public string Before = string.Empty;
        public string After = string.Empty;
        public double? NumericDelta;
        public string Summary = string.Empty;
    }

    public sealed class StudioSemanticDiffReport
    {
        public readonly List<StudioSemanticChange> Changes = new List<StudioSemanticChange>();
        public bool Truncated;
        public int AddedCount;
        public int RemovedCount;
        public int ChangedCount;
    }

    /// <summary>
    /// Pure C# parity recursive Semantic JSON Diff engine and Markdown PR summary generator
    /// (mirrors `web/src/lib/content/semantic-diff.ts`).
    /// </summary>
    public static class TacSimSemanticDiffModel
    {
        /// <summary>Every change that a repair would make, for its button to show first. Empty when it makes none.</summary>
        internal static string ListChanges(JsonNode beforeDoc, JsonNode afterDoc)
        {
            var changes = new List<string>();
            foreach (var change in Compute(beforeDoc, afterDoc, int.MaxValue).Changes) changes.Add(change.Summary);
            return string.Join("; ", changes);
        }

        public static StudioSemanticDiffReport Compute(JsonNode beforeDoc, JsonNode afterDoc, int maxChanges = 80)
        {
            var report = new StudioSemanticDiffReport();
            Walk(beforeDoc, afterDoc, string.Empty, report, maxChanges);
            for (int i = 0; i < report.Changes.Count; i++)
            {
                switch (report.Changes[i].Kind)
                {
                    case SemanticChangeKind.Added: report.AddedCount++; break;
                    case SemanticChangeKind.Removed: report.RemovedCount++; break;
                    case SemanticChangeKind.Changed: report.ChangedCount++; break;
                }
            }
            return report;
        }

        public static string BuildPrMarkdownSummary(IReadOnlyList<StagedContentFile> files)
        {
            if (files == null || files.Count == 0)
                return "Authored and digest-signed via RustMUSH Content Studio.";

            var sb = new StringBuilder();
            sb.AppendLine("## Content Studio Change Summary");
            sb.AppendLine();
            sb.AppendLine($"Staged {files.Count} content file(s):");
            sb.AppendLine();

            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                string repo = TacSimContentPrCoordinator.FullRepoPath(f.RepoPath);
                string status = f.IsChecked && f.Refusals.Count == 0 ? "signed" : "draft";
                if (string.IsNullOrEmpty(f.BaselinePrettyJson))
                {
                    sb.AppendLine($"- **New file** `{repo}` ({status})");
                    continue;
                }
                JsonNode baselineNode;
                try
                {
                    baselineNode = JsonNode.Parse(f.BaselinePrettyJson);
                }
                catch
                {
                    baselineNode = JsonNode.FromString(f.BaselinePrettyJson);
                }
                var diff = Compute(baselineNode, f.SignedDoc ?? f.CurrentDoc, 12);
                int shown = 0;
                int meaningfulCount = 0;
                for (int c = 0; c < diff.Changes.Count; c++)
                {
                    if (!string.Equals(diff.Changes[c].Path, "manifest.digest", StringComparison.Ordinal))
                        meaningfulCount++;
                }
                sb.AppendLine($"- **Updated** `{repo}` ({status}, {meaningfulCount} semantic change(s)):");
                for (int c = 0; c < diff.Changes.Count && shown < 6; c++)
                {
                    var ch = diff.Changes[c];
                    if (string.Equals(ch.Path, "manifest.digest", StringComparison.Ordinal)) continue;
                    sb.AppendLine($"  - {ch.Summary}");
                    shown++;
                }
                if (meaningfulCount > 6 || diff.Truncated)
                    sb.AppendLine("  - ...(additional changes in diff)");
            }
            return sb.ToString().Replace("\r\n", "\n").TrimEnd();
        }

        private static void Push(StudioSemanticDiffReport report, int maxChanges, StudioSemanticChange change)
        {
            if (report.Changes.Count >= maxChanges)
            {
                report.Truncated = true;
                return;
            }
            report.Changes.Add(change);
        }

        private static void Walk(JsonNode before, JsonNode after, string path, StudioSemanticDiffReport report, int maxChanges)
        {
            if (report.Truncated) return;
            bool bNull = before == null || before.IsNull;
            bool aNull = after == null || after.IsNull;
            if (bNull && aNull) return;
            if (bNull)
            {
                string aStr = FormatCompact(after);
                Push(report, maxChanges, new StudioSemanticChange
                {
                    Path = string.IsNullOrEmpty(path) ? "$" : path,
                    Kind = SemanticChangeKind.Added,
                    After = aStr,
                    Summary = $"Added {(string.IsNullOrEmpty(path) ? "document" : path)}: {aStr}",
                });
                return;
            }
            if (aNull)
            {
                string bStr = FormatCompact(before);
                Push(report, maxChanges, new StudioSemanticChange
                {
                    Path = string.IsNullOrEmpty(path) ? "$" : path,
                    Kind = SemanticChangeKind.Removed,
                    Before = bStr,
                    Summary = $"Removed {(string.IsNullOrEmpty(path) ? "document" : path)} (was {bStr})",
                });
                return;
            }

            if (before.IsObject && after.IsObject)
            {
                var bo = before.AsObject();
                var ao = after.AsObject();
                var keys = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var k in bo.Keys) keys.Add(k);
                foreach (var k in ao.Keys) keys.Add(k);
                foreach (var k in keys)
                {
                    if (report.Truncated) return;
                    string nextPath = string.IsNullOrEmpty(path) ? k : path + "." + k;
                    bool inB = bo.TryGetValue(k, out var bv);
                    bool inA = ao.TryGetValue(k, out var av);
                    if (!inB)
                    {
                        string aStr = FormatCompact(av);
                        Push(report, maxChanges, new StudioSemanticChange
                        {
                            Path = nextPath,
                            Kind = SemanticChangeKind.Added,
                            After = aStr,
                            Summary = $"Added {nextPath}: {aStr}",
                        });
                    }
                    else if (!inA)
                    {
                        string bStr = FormatCompact(bv);
                        Push(report, maxChanges, new StudioSemanticChange
                        {
                            Path = nextPath,
                            Kind = SemanticChangeKind.Removed,
                            Before = bStr,
                            Summary = $"Removed {nextPath} (was {bStr})",
                        });
                    }
                    else
                    {
                        Walk(bv, av, nextPath, report, maxChanges);
                    }
                }
                return;
            }

            if (before.IsArray && after.IsArray)
            {
                var ba = before.AsArray();
                var aa = after.AsArray();
                int maxLen = Math.Max(ba.Count, aa.Count);
                for (int i = 0; i < maxLen; i++)
                {
                    if (report.Truncated) return;
                    string itemPath = $"{path}[{i}]";
                    if (i >= ba.Count)
                    {
                        string aStr = FormatCompact(aa[i]);
                        Push(report, maxChanges, new StudioSemanticChange
                        {
                            Path = itemPath,
                            Kind = SemanticChangeKind.Added,
                            After = aStr,
                            Summary = $"Added {itemPath}: {aStr}",
                        });
                    }
                    else if (i >= aa.Count)
                    {
                        string bStr = FormatCompact(ba[i]);
                        Push(report, maxChanges, new StudioSemanticChange
                        {
                            Path = itemPath,
                            Kind = SemanticChangeKind.Removed,
                            Before = bStr,
                            Summary = $"Removed {itemPath} (was {bStr})",
                        });
                    }
                    else
                    {
                        Walk(ba[i], aa[i], itemPath, report, maxChanges);
                    }
                }
                return;
            }

            string bCanon = before.ToJson();
            string aCanon = after.ToJson();
            if (string.Equals(bCanon, aCanon, StringComparison.Ordinal)) return;

            bool bothNumeric = (before.Kind == JsonKind.Int || before.Kind == JsonKind.Float) &&
                               (after.Kind == JsonKind.Int || after.Kind == JsonKind.Float);
            double? delta = null;
            if (bothNumeric)
            {
                double bNum = before.AsDouble(0.0);
                double aNum = after.AsDouble(0.0);
                if (Math.Abs(aNum - bNum) < 1e-12) return;
                delta = Math.Round(aNum - bNum, 3, MidpointRounding.AwayFromZero);
            }
            string bFmt = FormatCompact(before);
            string aFmt = FormatCompact(after);
            string deltaTag = delta.HasValue
                ? $" ({(delta.Value >= 0.0 ? "+" : string.Empty)}{delta.Value.ToString("0.###", CultureInfo.InvariantCulture)})"
                : string.Empty;
            Push(report, maxChanges, new StudioSemanticChange
            {
                Path = string.IsNullOrEmpty(path) ? "$" : path,
                Kind = SemanticChangeKind.Changed,
                Before = bFmt,
                After = aFmt,
                NumericDelta = delta,
                Summary = $"Changed {path}: {bFmt} -> {aFmt}{deltaTag}",
            });
        }

        private static string FormatCompact(JsonNode node)
        {
            if (node == null || node.IsNull) return "null";
            if (node.Kind == JsonKind.String)
            {
                string s = node.AsString(string.Empty);
                return s.Length > 42 ? $"\"{s.Substring(0, 39)}...\"" : $"\"{s}\"";
            }
            if (node.IsArray) return $"[{node.Count} items]";
            if (node.IsObject)
            {
                string kind = node.Str("kind", string.Empty);
                if (!string.IsNullOrEmpty(kind)) return "{" + kind + "}";
                return $"{{{node.AsObject().Count} keys}}";
            }
            return node.ToJson();
        }

        public sealed class StudioSemanticMigrationHazard
        {
            public string Code = string.Empty;
            public string Severity = "caution";
            public string FileId = string.Empty;
            public string RepoPath = string.Empty;
            public string Path = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioWorkspaceFileChangeClassification
        {
            public string FileId = string.Empty;
            public string RepoPath = string.Empty;
            public bool IsNewFile;
            public string SemverBump = "none";
            public readonly List<string> AddedEntries = new List<string>();
            public readonly List<string> RemovedEntries = new List<string>();
            public readonly List<string> ModifiedEntries = new List<string>();
            public int BreakingCount;
            public int CautionCount;
            public int SemanticChangeCount;
        }

        public sealed class StudioWorkspaceBreakingChangeReport
        {
            public int FileCount;
            public int NewFileCount;
            public string SemverBump = "none";
            public string RiskTier = "low";
            public int BreakingCount;
            public int CautionCount;
            public int TotalAddedEntries;
            public int TotalRemovedEntries;
            public int TotalModifiedEntries;
            public int SafetyScore = 100;
            public bool SafeForFastMerge = true;
            public readonly List<StudioWorkspaceFileChangeClassification> Files = new List<StudioWorkspaceFileChangeClassification>();
            public readonly List<StudioSemanticMigrationHazard> Hazards = new List<StudioSemanticMigrationHazard>();
            public readonly List<string> ReviewerChecklist = new List<string>();
            public string Summary = string.Empty;
        }

        private static int SemverRank(string bump)
        {
            if (bump == "major") return 3;
            if (bump == "minor") return 2;
            if (bump == "patch") return 1;
            return 0;
        }

        private static List<string> ExtractRequireIds(JsonNode manifest)
        {
            var ids = new List<string>();
            if (manifest == null || !manifest.IsObject) return ids;
            var arr = manifest["requires"].AsArray();
            if (arr == null) return ids;
            for (int i = 0; i < arr.Count; i++)
            {
                if (!arr[i].IsObject) continue;
                string id = arr[i].Str("id", string.Empty).Trim();
                if (!string.IsNullOrEmpty(id) && !ids.Contains(id)) ids.Add(id);
            }
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        public static StudioWorkspaceBreakingChangeReport ClassifyWorkspaceBreakingChanges(
            IReadOnlyList<StagedContentFile> files)
        {
            var report = new StudioWorkspaceBreakingChangeReport();
            var sorted = new List<StagedContentFile>();
            if (files != null) sorted.AddRange(files);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            report.FileCount = sorted.Count;

            string topSemver = "none";

            for (int fi = 0; fi < sorted.Count; fi++)
            {
                var f = sorted[fi];
                string repo = TacSimContentPrCoordinator.FullRepoPath(f.RepoPath);
                var effectiveDoc = f.SignedDoc ?? f.CurrentDoc;
                JsonNode baseDoc = null;
                if (!string.IsNullOrEmpty(f.BaselinePrettyJson))
                {
                    try { baseDoc = JsonNode.Parse(f.BaselinePrettyJson); }
                    catch { baseDoc = null; }
                }

                var fc = new StudioWorkspaceFileChangeClassification
                {
                    FileId = f.Id ?? string.Empty,
                    RepoPath = repo,
                };

                void PushHazard(string code, string severity, string path, string message)
                {
                    if (severity == "breaking") fc.BreakingCount++;
                    else fc.CautionCount++;
                    report.Hazards.Add(new StudioSemanticMigrationHazard
                    {
                        Code = code,
                        Severity = severity,
                        FileId = fc.FileId,
                        RepoPath = repo,
                        Path = path,
                        Message = message,
                    });
                }

                if (baseDoc == null)
                {
                    fc.IsNewFile = true;
                    report.NewFileCount++;
                    if (effectiveDoc != null && effectiveDoc.IsObject && effectiveDoc["entries"].IsObject)
                    {
                        var keys = new List<string>(effectiveDoc["entries"].AsObject().Keys);
                        keys.Sort(StringComparer.Ordinal);
                        fc.AddedEntries.AddRange(keys);
                    }
                    report.TotalAddedEntries += fc.AddedEntries.Count;
                    fc.SemverBump = "minor";
                    fc.SemanticChangeCount = fc.AddedEntries.Count;
                    if (SemverRank(fc.SemverBump) > SemverRank(topSemver)) topSemver = fc.SemverBump;
                    report.Files.Add(fc);
                    continue;
                }

                var diff = Compute(baseDoc, effectiveDoc, 200);
                var meaningful = new List<StudioSemanticChange>();
                for (int ci = 0; ci < diff.Changes.Count; ci++)
                {
                    if (!string.Equals(diff.Changes[ci].Path, "manifest.digest", StringComparison.Ordinal))
                        meaningful.Add(diff.Changes[ci]);
                }
                fc.SemanticChangeCount = meaningful.Count;

                var bMan = baseDoc.IsObject && baseDoc["manifest"].IsObject ? baseDoc["manifest"] : null;
                var aMan = effectiveDoc != null && effectiveDoc.IsObject && effectiveDoc["manifest"].IsObject ? effectiveDoc["manifest"] : null;

                string bId = bMan != null ? bMan.Str("id", string.Empty).Trim() : string.Empty;
                string aId = aMan != null ? aMan.Str("id", string.Empty).Trim() : string.Empty;
                if (!string.IsNullOrEmpty(bId) && !string.IsNullOrEmpty(aId) && !string.Equals(bId, aId, StringComparison.Ordinal))
                    PushHazard("MANIFEST_ID_CHANGED", "breaking", "manifest.id", $"Manifest ID changed from '{bId}' to '{aId}' in '{repo}'.");

                int bVer = bMan != null ? (int)Math.Round(bMan.Double("version", 0.0), MidpointRounding.AwayFromZero) : 0;
                int aVer = aMan != null ? (int)Math.Round(aMan.Double("version", 0.0), MidpointRounding.AwayFromZero) : 0;
                if (bVer > 0 && aVer > 0 && aVer < bVer)
                    PushHazard("VERSION_REGRESSION", "breaking", "manifest.version", $"Manifest version regressed from v{bVer} to v{aVer} in '{repo}'.");

                if (f.LatchedVersion.HasValue && f.LatchedVersion.Value > 0 && meaningful.Count > 0)
                {
                    if (aVer <= f.LatchedVersion.Value)
                        PushHazard("LATCHED_INPLACE_EDIT", "breaking", "manifest.version", $"Latched pack '{fc.FileId}' (v{f.LatchedVersion.Value}) edited without bumping manifest.version above v{f.LatchedVersion.Value}.");
                    else if (!f.PreserveHistorical)
                        PushHazard("HISTORICAL_SNAPSHOT_UNPRESERVED", "caution", "manifest.version", $"Latched pack '{fc.FileId}' bumped to v{aVer} without preserving the historical v{f.LatchedVersion.Value} snapshot.");
                }

                var bReqs = ExtractRequireIds(bMan);
                var aReqSet = new HashSet<string>(ExtractRequireIds(aMan), StringComparer.Ordinal);
                for (int ri = 0; ri < bReqs.Count; ri++)
                {
                    if (!aReqSet.Contains(bReqs[ri]))
                        PushHazard("REQUIREMENT_REMOVED", "caution", "manifest.requires." + bReqs[ri], $"Dropped manifest requirement '{bReqs[ri]}' from '{repo}'.");
                }

                var bEntries = baseDoc.IsObject && baseDoc["entries"].IsObject ? baseDoc["entries"].AsObject() : null;
                var aEntries = effectiveDoc != null && effectiveDoc.IsObject && effectiveDoc["entries"].IsObject ? effectiveDoc["entries"].AsObject() : null;
                if (bEntries != null && aEntries != null)
                {
                    var keySet = new SortedSet<string>(StringComparer.Ordinal);
                    foreach (var k in bEntries.Keys) keySet.Add(k);
                    foreach (var k in aEntries.Keys) keySet.Add(k);
                    foreach (var ek in keySet)
                    {
                        bool inB = bEntries.TryGetValue(ek, out var bEnt);
                        bool inA = aEntries.TryGetValue(ek, out var aEnt);
                        if (!inB && inA)
                        {
                            fc.AddedEntries.Add(ek);
                        }
                        else if (inB && !inA)
                        {
                            fc.RemovedEntries.Add(ek);
                            PushHazard("ENTRY_DELETED", "breaking", "entries." + ek, $"Deleted entry '{ek}' from '{repo}'.");
                        }
                        else if (inB && inA)
                        {
                            string bKind = bEnt != null && bEnt.IsObject ? bEnt.Str("kind", string.Empty).Trim() : string.Empty;
                            string aKind = aEnt != null && aEnt.IsObject ? aEnt.Str("kind", string.Empty).Trim() : string.Empty;
                            if (!string.IsNullOrEmpty(bKind) && !string.IsNullOrEmpty(aKind) && !string.Equals(bKind, aKind, StringComparison.Ordinal))
                                PushHazard("ENTRY_KIND_CHANGED", "breaking", "entries." + ek + ".kind", $"Changed entry '{ek}' kind from '{bKind}' to '{aKind}' in '{repo}'.");

                            string prefix = "entries." + ek + ".";
                            string exact = "entries." + ek;
                            bool mod = false;
                            for (int ci = 0; ci < meaningful.Count; ci++)
                            {
                                string cp = meaningful[ci].Path;
                                if (string.Equals(cp, exact, StringComparison.Ordinal) || cp.StartsWith(prefix, StringComparison.Ordinal))
                                {
                                    mod = true;
                                    break;
                                }
                            }
                            if (mod) fc.ModifiedEntries.Add(ek);
                        }
                    }
                }

                for (int ci = 0; ci < meaningful.Count; ci++)
                {
                    var ch = meaningful[ci];
                    if (ch.Kind != SemanticChangeKind.Changed || !ch.NumericDelta.HasValue || ch.Path.StartsWith("manifest.", StringComparison.Ordinal))
                        continue;
                    if (double.TryParse(ch.Before, NumberStyles.Float, CultureInfo.InvariantCulture, out double bNum) &&
                        double.TryParse(ch.After, NumberStyles.Float, CultureInfo.InvariantCulture, out double aNum) &&
                        Math.Abs(bNum) >= 1.0)
                    {
                        double rel = Math.Abs(aNum - bNum) / Math.Abs(bNum);
                        if (rel >= 0.5)
                        {
                            int pct = (int)Math.Round(((aNum - bNum) / Math.Abs(bNum)) * 100.0, MidpointRounding.AwayFromZero);
                            PushHazard("LARGE_NUMERIC_SWING", "caution", ch.Path, $"Large numeric swing at '{ch.Path}' ({ch.Before} -> {ch.After}, {(pct >= 0 ? "+" : string.Empty)}{pct}%).");
                        }
                    }
                }

                report.TotalAddedEntries += fc.AddedEntries.Count;
                report.TotalRemovedEntries += fc.RemovedEntries.Count;
                report.TotalModifiedEntries += fc.ModifiedEntries.Count;

                fc.SemverBump = fc.BreakingCount > 0
                    ? "major"
                    : fc.AddedEntries.Count > 0
                        ? "minor"
                        : meaningful.Count > 0
                            ? "patch"
                            : "none";
                if (SemverRank(fc.SemverBump) > SemverRank(topSemver)) topSemver = fc.SemverBump;
                report.Files.Add(fc);
            }

            report.Hazards.Sort((a, b) =>
            {
                int sa = a.Severity == "breaking" ? 0 : 1;
                int sb = b.Severity == "breaking" ? 0 : 1;
                if (sa != sb) return sa.CompareTo(sb);
                int cc = string.CompareOrdinal(a.Code, b.Code);
                if (cc != 0) return cc;
                int fc = string.CompareOrdinal(a.FileId, b.FileId);
                if (fc != 0) return fc;
                return string.CompareOrdinal(a.Path, b.Path);
            });

            var seenCodes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < report.Hazards.Count; i++)
            {
                var h = report.Hazards[i];
                if (h.Severity == "breaking") report.BreakingCount++;
                else report.CautionCount++;
                seenCodes.Add(h.Code);
            }

            report.SemverBump = topSemver;
            int penalty = Math.Min(100, report.BreakingCount * 24 + report.CautionCount * 8);
            report.SafetyScore = Math.Max(0, 100 - penalty);
            report.SafeForFastMerge = report.BreakingCount == 0 && report.CautionCount == 0;
            report.RiskTier = (report.BreakingCount >= 2 || report.SafetyScore < 50)
                ? "critical"
                : report.BreakingCount >= 1
                    ? "high"
                    : (report.CautionCount >= 2 || report.SafetyScore < 85)
                        ? "moderate"
                        : "low";

            if (sorted.Count > 0)
                report.ReviewerChecklist.Add("Verify digest-signing and schema checks passed for all staged files.");
            if (seenCodes.Contains("ENTRY_DELETED"))
                report.ReviewerChecklist.Add("Confirm no quests, ports, stations, or Rust bindings reference deleted entries.");
            if (seenCodes.Contains("ENTRY_KIND_CHANGED"))
                report.ReviewerChecklist.Add("Audit runtime loaders for changed entry kinds.");
            if (seenCodes.Contains("MANIFEST_ID_CHANGED"))
                report.ReviewerChecklist.Add("Update every downstream manifest.requires referencing the renamed pack id.");
            if (seenCodes.Contains("VERSION_REGRESSION") || seenCodes.Contains("LATCHED_INPLACE_EDIT"))
                report.ReviewerChecklist.Add("Bump manifest.version above latched version and preserve historical snapshot.");
            if (seenCodes.Contains("HISTORICAL_SNAPSHOT_UNPRESERVED"))
                report.ReviewerChecklist.Add("Enable historical snapshot preservation before shipping bumped latched packs.");
            if (seenCodes.Contains("REQUIREMENT_REMOVED"))
                report.ReviewerChecklist.Add("Confirm removed manifest.requires entries are no longer referenced in pack defs.");
            if (seenCodes.Contains("LARGE_NUMERIC_SWING"))
                report.ReviewerChecklist.Add("Sanity-check >=50% numeric balance swings for accidental typos.");

            report.Summary = $"Advice score {report.SafetyScore}%: SemVer {report.SemverBump} | Risk {report.RiskTier} | {report.BreakingCount} breaking, {report.CautionCount} caution across {sorted.Count} file(s)";
            return report;
        }

        public static string FormatWorkspaceMigrationMarkdown(StudioWorkspaceBreakingChangeReport report)
        {
            if (report == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("### Migration Risk & SemVer Assessment");
            sb.AppendLine();
            sb.AppendLine($"**Summary:** {report.Summary}");
            sb.AppendLine();
            sb.AppendLine("| File | SemVer | Entries (+/~/-) | Breaking | Caution |");
            sb.AppendLine("| --- | --- | --- | ---: | ---: |");
            for (int i = 0; i < report.Files.Count; i++)
            {
                var f = report.Files[i];
                sb.AppendLine($"| `{f.RepoPath}` | {f.SemverBump} | +{f.AddedEntries.Count}/~{f.ModifiedEntries.Count}/-{f.RemovedEntries.Count} | {f.BreakingCount} | {f.CautionCount} |");
            }
            if (report.Hazards.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("#### Migration Hazards");
                for (int i = 0; i < report.Hazards.Count; i++)
                {
                    var h = report.Hazards[i];
                    sb.AppendLine($"- **[{h.Severity}] {h.Code}** (`{h.RepoPath}` :: `{h.Path}`): {h.Message}");
                }
            }
            if (report.ReviewerChecklist.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("#### Reviewer Checklist");
                for (int i = 0; i < report.ReviewerChecklist.Count; i++)
                    sb.AppendLine($"- [ ] {report.ReviewerChecklist[i]}");
            }
            return sb.ToString().Replace("\r\n", "\n").TrimEnd();
        }
    }
}
