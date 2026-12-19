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
            return sb.ToString().TrimEnd();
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
    }
}
