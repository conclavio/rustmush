// Unified line diff generator, the set that goes to `content-pr`, which opens the pull
// request, and the reading of its answers (parity with web workspace-pr.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class UnifiedDiffResult
    {
        public string RepoPath = string.Empty;
        public int Added;
        public int Removed;
        public string UnifiedText = string.Empty;
    }

    public sealed class ContentPrResponse
    {
        public bool Ok;
        public bool DryRun;
        public string Branch = string.Empty;
        public string BaseBranch = "main";
        public string BaseSha = string.Empty;
        public string CommitSha = string.Empty;
        public string Diff = string.Empty;
        public bool DiffTruncated;
        public bool Pushed;
        public string PrUrl = string.Empty;
        /// <summary>Why the pushed branch has no pull request yet.</summary>
        public string PrError = string.Empty;
        /// <summary>What is left to do by hand; empty once the pull request is open.</summary>
        public string NextCommand = string.Empty;
        public string Error = string.Empty;
        public readonly List<string> FilesChanged = new List<string>();
        /// <summary>Where a file differs from what was sent, or is written whole, and why <see cref="BaseSha"/> may be old.</summary>
        public readonly List<string> Notes = new List<string>();
        /// <summary>With a refusal: the files whose base branch text is not the one the edit started from.</summary>
        public readonly List<ContentPrPreflightFileReport> DriftedFiles = new List<ContentPrPreflightFileReport>();

        public static ContentPrResponse Parse(JsonNode node)
        {
            var r = new ContentPrResponse();
            if (node == null || !node.IsObject)
            {
                r.Error = "Empty answer of content-pr.";
                return r;
            }
            if (node.ContainsKey("error") && !node["error"].IsNull)
            {
                r.Ok = false;
                r.Error = node.Str("error", "content-pr gave an error.");
                ContentPrPreflightFileReport.ReadList(node["files"], r.DriftedFiles);
                return r;
            }
            r.Ok = node.Bool("ok", false);
            r.DryRun = node.Bool("dry_run", false);
            r.Branch = node.Str("branch", string.Empty);
            r.BaseBranch = node.Str("base_branch", "main");
            r.BaseSha = node.Str("base_sha", string.Empty);
            r.CommitSha = node.Str("commit_sha", string.Empty);
            r.Diff = node.Str("diff", string.Empty);
            r.DiffTruncated = node.Bool("diff_truncated", false);
            r.Pushed = node.Bool("pushed", false);
            r.PrUrl = node.Str("pr_url", string.Empty);
            r.PrError = node.Str("pr_error", string.Empty);
            r.NextCommand = node.Str("next_command", string.Empty);
            ContentStudioCatalog.ReadStringList(node["files_changed"], r.FilesChanged);
            ContentStudioCatalog.ReadStringList(node["notes"], r.Notes);
            return r;
        }

        /// <summary>Say what a submission did, and what it did not get done.</summary>
        public string Describe()
        {
            string text;
            if (!string.IsNullOrEmpty(PrUrl))
                text = $"Opened PR on {Branch}: {PrUrl}";
            else if (Pushed)
                text = $"Pushed {FilesChanged.Count} file(s) to branch {Branch}, but no pull request was opened: " +
                    $"{(PrError.Length > 0 ? PrError : "the program gave no reason")}. Next: {NextCommand}";
            else
                text = $"Committed {FilesChanged.Count} file(s) to branch {Branch} ({CommitSha}).";
            return Notes.Count > 0 ? text + "\n" + string.Join("\n", Notes) : text;
        }
    }

    public sealed class ContentPrPreflightFileReport
    {
        public string Path = string.Empty;
        public string Status = "clean";
        public bool UpstreamExists;
        public string Detail = string.Empty;
        /// <summary>What the base branch holds of a drifted file, or null when it has no such file.</summary>
        public string BaseContent;

        internal static void ReadList(JsonNode node, List<ContentPrPreflightFileReport> target)
        {
            var files = node != null ? node.AsArray() : null;
            if (files == null) return;
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                if (!f.IsObject) continue;
                target.Add(new ContentPrPreflightFileReport
                {
                    Path = f.Str("path", string.Empty),
                    Status = f.Str("status", "clean"),
                    UpstreamExists = f.Bool("upstream_exists", false),
                    Detail = f.Str("detail", string.Empty),
                    BaseContent = f.ContainsKey("base_content") ? f["base_content"].AsString() : null,
                });
            }
        }
    }

    public sealed class StudioBranchSummary
    {
        public string Branch = string.Empty;
        public string ShortSha = string.Empty;
        public string Subject = string.Empty;
        public int AheadOfBase;
    }

    public sealed class ContentPrPreflightResponse
    {
        public bool Ok;
        public string BaseBranch = "main";
        public string BaseSha = string.Empty;
        /// <summary>Why <see cref="BaseSha"/> may be old: the base branch could not be fetched.</summary>
        public string BaseStale = string.Empty;
        public bool HasConflicts;
        public bool HasErrors;
        public string Error = string.Empty;
        public readonly List<ContentPrPreflightFileReport> Files = new List<ContentPrPreflightFileReport>();
        public readonly List<StudioBranchSummary> StudioBranches = new List<StudioBranchSummary>();

        public static ContentPrPreflightResponse Parse(JsonNode node)
        {
            var r = new ContentPrPreflightResponse();
            if (node == null || !node.IsObject)
            {
                r.Error = "Empty preflight response.";
                return r;
            }
            if (node.ContainsKey("error") && !node["error"].IsNull)
            {
                r.Ok = false;
                r.Error = node.Str("error", "Preflight check failed.");
                return r;
            }
            r.Ok = node.Bool("ok", false);
            r.BaseBranch = node.Str("base_branch", "main");
            r.BaseSha = node.Str("base_sha", string.Empty);
            r.BaseStale = node.Str("base_stale", string.Empty);
            r.HasConflicts = node.Bool("has_conflicts", false);
            r.HasErrors = node.Bool("has_errors", false);
            ContentPrPreflightFileReport.ReadList(node["files"], r.Files);
            var branches = node["studio_branches"].AsArray();
            if (branches != null)
            {
                for (int i = 0; i < branches.Count; i++)
                {
                    var b = branches[i];
                    if (!b.IsObject) continue;
                    r.StudioBranches.Add(new StudioBranchSummary
                    {
                        Branch = b.Str("branch", string.Empty),
                        ShortSha = b.Str("short_sha", string.Empty),
                        Subject = b.Str("subject", string.Empty),
                        AheadOfBase = b.Int("ahead_of_base", 0),
                    });
                }
            }
            return r;
        }
    }

    public sealed class PrPayloadFileEntry
    {
        public string Path = string.Empty;
        public string Content = string.Empty;
    }

    public sealed class PrPayloadFinding
    {
        public string Code = string.Empty;
        public string Severity = "error";
        public bool AutoFixable;
        public string Path = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class PrPayloadVerificationReport
    {
        public int FileCount;
        public int TotalBytes;
        public int DuplicatePathCount;
        public int ErrorCount;
        public int WarnCount;
        public int AutoFixableCount;
        public int Score = 100;
        public bool ReadyToSubmit;
        public string BundleFingerprintHex = "00000000";
        public readonly List<PrPayloadFinding> Findings = new List<PrPayloadFinding>();
        public string Summary = string.Empty;
    }

    public static class TacSimContentPrCoordinator
    {
        public static string FullRepoPath(string repoPath)
        {
            string trimmed = (repoPath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
            if (trimmed.StartsWith("crates/tacsim/content/", StringComparison.Ordinal) ||
                trimmed.StartsWith("crates/mush-pixel/looks/", StringComparison.Ordinal))
            {
                return trimmed;
            }
            return "crates/tacsim/content/" + trimmed;
        }

        /// <summary>
        /// The part of a staged document that holds the version which content-pr pins: the manifest of a pack,
        /// or the top of the goods table and of a mining tool. Null for a document that it does not pin.
        /// </summary>
        public static JsonNode VersionHolder(string repoPath, JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return null;
            string path = FullRepoPath(repoPath);
            if (path == "crates/tacsim/content/market/goods.json" ||
                (path.StartsWith("crates/tacsim/content/tools/", StringComparison.Ordinal) && path.EndsWith(".json", StringComparison.Ordinal)))
            {
                return doc;
            }
            return doc["manifest"].IsObject ? doc["manifest"] : null;
        }

        /// <summary>The version of a document that content-pr pins, or 0.</summary>
        public static int VersionIn(string repoPath, JsonNode doc)
        {
            var holder = VersionHolder(repoPath, doc);
            return holder != null && holder["version"].Kind == JsonKind.Int ? Math.Max(0, holder.Int("version", 0)) : 0;
        }

        /// <summary>
        /// Serialize a staged Content Studio document to its exact source-tree file content:
        /// extracts raw Rhai text (`doc.source`) for `.rhai` mind-script wrappers and canonical
        /// pretty JSON for all `.json` packs/looks.
        /// </summary>
        public static string FormatStagedFileContent(string repoPath, JsonNode doc)
        {
            if (doc == null) return string.Empty;
            string cleanPath = (repoPath ?? string.Empty).Trim();
            if (cleanPath.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
            {
                string src = string.Empty;
                if (doc.Kind == JsonKind.String)
                    src = doc.AsString(string.Empty);
                else if (doc.IsObject && doc["source"].Kind == JsonKind.String)
                    src = doc["source"].AsString(string.Empty);
                if (!string.IsNullOrEmpty(src))
                {
                    string norm = src.Replace("\r\n", "\n");
                    return norm.EndsWith("\n", StringComparison.Ordinal) ? norm : norm + "\n";
                }
            }
            return doc.ToPrettyJson() + "\n";
        }

        public static string ComputeSha256Hex(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        internal static JsonNode SortJsonKeysDeep(JsonNode node)
        {
            if (node == null || node.IsNull) return JsonNode.Null;
            if (node.IsArray)
            {
                var arr = JsonNode.NewArray();
                var src = node.AsArray();
                for (int i = 0; i < src.Count; i++)
                    arr.Add(SortJsonKeysDeep(src[i]));
                return arr;
            }
            if (node.IsObject)
            {
                var src = node.AsObject();
                var keys = new List<string>(src.Keys);
                keys.Sort(StringComparer.Ordinal);
                var obj = JsonNode.NewObject();
                for (int i = 0; i < keys.Count; i++)
                    obj[keys[i]] = SortJsonKeysDeep(src[keys[i]]);
                return obj;
            }
            return node.Clone();
        }

        /// <summary>The compact text that the web studio hashes, and that the server's
        /// `client_canonical_json` compares.</summary>
        public static string FormatBaselineForHash(string repoPath, string baselinePrettyJson)
        {
            if (string.IsNullOrEmpty(baselinePrettyJson)) return string.Empty;
            string cleanPath = (repoPath ?? string.Empty).Trim();
            if (cleanPath.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
                return FormatBaselineContent(repoPath, baselinePrettyJson);
            try
            {
                var baseNode = JsonNode.Parse(baselinePrettyJson);
                if (baseNode != null && !baseNode.IsNull)
                    return SortJsonKeysDeep(baseNode).ToJson();
            }
            catch
            {
                // Fall back to raw normalized baseline text.
            }
            return FormatBaselineContent(repoPath, baselinePrettyJson);
        }

        /// <summary>The diff of two texts, as a patch that git accepts once a line break ends it. The texts
        /// of a pack are in the studio's layout, so the patch fits a file of that layout. `content-pr` is
        /// what edits a file that has a layout of its own.</summary>
        public static UnifiedDiffResult ComputeUnifiedDiff(string beforeText, string afterText, string repoPath, int contextLines = 3)
        {
            string[] a = SplitLines(beforeText);
            string[] b = SplitLines(afterText);

            int prefix = 0;
            while (prefix < a.Length && prefix < b.Length && string.Equals(a[prefix], b[prefix], StringComparison.Ordinal))
                prefix++;

            int suffix = 0;
            while (suffix < a.Length - prefix &&
                   suffix < b.Length - prefix &&
                   string.Equals(a[a.Length - 1 - suffix], b[b.Length - 1 - suffix], StringComparison.Ordinal))
            {
                suffix++;
            }

            int midALen = a.Length - prefix - suffix;
            int midBLen = b.Length - prefix - suffix;
            if (midALen == 0 && midBLen == 0)
            {
                return new UnifiedDiffResult
                {
                    RepoPath = repoPath ?? string.Empty,
                    Added = 0,
                    Removed = 0,
                    UnifiedText = string.Empty,
                };
            }

            var sb = new StringBuilder();
            string full = FullRepoPath(repoPath);
            int ctxStart = Math.Max(0, prefix - contextLines);
            for (int i = ctxStart; i < prefix; i++)
                sb.Append(" " + a[i] + "\n");

            int added = 0;
            int removed = 0;

            if ((long)midALen * midBLen <= 160000L)
            {
                int[,] dp = new int[midALen + 1, midBLen + 1];
                for (int i = midALen - 1; i >= 0; i--)
                {
                    for (int j = midBLen - 1; j >= 0; j--)
                    {
                        if (string.Equals(a[prefix + i], b[prefix + j], StringComparison.Ordinal))
                            dp[i, j] = dp[i + 1, j + 1] + 1;
                        else
                            dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
                    }
                }
                int x = 0, y = 0;
                while (x < midALen && y < midBLen)
                {
                    if (string.Equals(a[prefix + x], b[prefix + y], StringComparison.Ordinal))
                    {
                        sb.Append(" " + a[prefix + x] + "\n");
                        x++;
                        y++;
                    }
                    else if (dp[x + 1, y] >= dp[x, y + 1])
                    {
                        sb.Append("-" + a[prefix + x] + "\n");
                        removed++;
                        x++;
                    }
                    else
                    {
                        sb.Append("+" + b[prefix + y] + "\n");
                        added++;
                        y++;
                    }
                }
                while (x < midALen) { sb.Append("-" + a[prefix + x] + "\n"); removed++; x++; }
                while (y < midBLen) { sb.Append("+" + b[prefix + y] + "\n"); added++; y++; }
            }
            else
            {
                for (int i = 0; i < midALen; i++) { sb.Append("-" + a[prefix + i] + "\n"); removed++; }
                for (int j = 0; j < midBLen; j++) { sb.Append("+" + b[prefix + j] + "\n"); added++; }
            }

            int tailCount = Math.Min(contextLines, suffix);
            for (int i = 0; i < tailCount; i++)
                sb.Append(" " + a[a.Length - suffix + i] + "\n");

            // A hunk starts at its first line of context and counts the context in both lengths. An empty
            // side starts at line 0 (B-396).
            int context = (prefix - ctxStart) + (midALen - removed) + tailCount;
            string Span(int length) => (length == 0 ? 0 : ctxStart + 1) + "," + length;
            string head = (a.Length == 0 ? "--- /dev/null" : "--- a/" + full) + "\n+++ b/" + full + "\n" +
                          "@@ -" + Span(context + removed) + " +" + Span(context + added) + " @@\n";

            return new UnifiedDiffResult
            {
                RepoPath = repoPath ?? string.Empty,
                Added = added,
                Removed = removed,
                UnifiedText = head + sb.ToString().TrimEnd('\n'),
            };
        }

        public static string HistoricalSnapshotPath(string repoPath, int version)
        {
            return TacSimContentStudioModel.HistoricalSnapshotPath(repoPath, version);
        }

        public static string FormatBaselineContent(string repoPath, string baselinePrettyJson)
        {
            if (string.IsNullOrEmpty(baselinePrettyJson)) return string.Empty;
            try
            {
                var baseNode = JsonNode.Parse(baselinePrettyJson);
                if (baseNode != null && !baseNode.IsNull)
                    return FormatStagedFileContent(repoPath, baseNode);
            }
            catch
            {
                // Raw non-JSON baseline (e.g., plain Rhai source) falls through to raw normalized text.
            }
            string norm = baselinePrettyJson.Replace("\r\n", "\n");
            return norm.EndsWith("\n", StringComparison.Ordinal) ? norm : norm + "\n";
        }

        public static List<(string path, string content)> BuildStagedPrFiles(IReadOnlyList<StagedContentFile> files)
        {
            var outList = new List<(string path, string content)>();
            if (files == null) return outList;
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                var effectiveDoc = f.SignedDoc ?? f.CurrentDoc;
                if (effectiveDoc == null) continue;
                outList.Add((FullRepoPath(f.RepoPath), FormatStagedFileContent(f.RepoPath, effectiveDoc)));
                string copyPath = KeptCopyPath(f);
                if (copyPath != null)
                    outList.Add((copyPath, FormatBaselineContent(f.RepoPath, f.BaselinePrettyJson)));
            }
            return outList;
        }

        /// <summary>The path of the kept `-vN` copy that goes out beside a file, or null when the author
        /// did not ask for one.</summary>
        public static string KeptCopyPath(StagedContentFile f)
        {
            return f.PreserveHistorical && f.LatchedVersion.HasValue && !string.IsNullOrEmpty(f.BaselinePrettyJson)
                ? FullRepoPath(HistoricalSnapshotPath(f.RepoPath, f.HistoricalVersion))
                : null;
        }

        /// <summary>The program that takes a set to the repository. A step, the set and a checkout come after
        /// it. The same text as web `CONTENT_PR_PROGRAM`.</summary>
        public const string ContentPrProgram = "cargo run -q -p mush-content-pr --";

        /// <summary>What opens the pull request of a copied set, at the root of a checkout.</summary>
        public const string PushCommand = ContentPrProgram + " push content-studio-pr-bundle.json . > content-studio-answer.json";

        /// <summary>The data file that pins the content. `content-pr` changes it with the files of a set.</summary>
        public const string ShippedPinsPath = "crates/tacsim/content/shipped.json";

        /// <summary>Who wrote a change, as a commit and a pull request say it.</summary>
        public static string WrittenBy(string author)
        {
            string name = Regex.Replace(author ?? string.Empty, @"\s+", " ").Trim();
            return "Written in the Content Studio by: " + (name.Length > 0 ? name : "nobody named");
        }

        /// <summary>The set that `content-pr` takes: the staged files, each with the hash of its baseline, and
        /// what the pull request says.</summary>
        public static string BuildOfflineBundleJson(
            ContentWorkspaceChangeSet workspace,
            string author,
            string branchSlug,
            string title,
            string body,
            string baseBranch)
        {
            var set = JsonNode.NewObject();
            set["schema"] = JsonNode.FromLong(1);
            set["author"] = JsonNode.FromString(author ?? string.Empty);
            string slug = Regex.Replace((branchSlug ?? string.Empty).ToLowerInvariant(), "[^a-z0-9_-]+", "-").Trim('-');
            set["branch"] = JsonNode.FromString("content-studio/" + (slug.Length > 0 ? slug : "content-studio-edit"));
            set["base_branch"] = JsonNode.FromString(string.IsNullOrWhiteSpace(baseBranch) ? "main" : baseBranch.Trim());
            set["title"] = JsonNode.FromString(string.IsNullOrWhiteSpace(title) ? "feat(content): Content Studio update" : title.Trim());
            set["body"] = JsonNode.FromString(string.IsNullOrWhiteSpace(body) ? "Authored in Unity Content Studio." : body.Trim());
            set["files"] = workspace != null ? BuildPreflightFiles(workspace.GetAllFiles()) : JsonNode.NewArray();
            return set.ToPrettyJson() + "\n";
        }

        /// <summary>What an answer says of the files that it is about. `files_sha256` of `mush-content-pr` is
        /// the same.</summary>
        public static string FilesSha256(JsonNode files)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
                sb.Append(files[i].Str("path")).Append('\n').Append(ComputeSha256Hex(files[i].Str("content"))).Append('\n');
            return ComputeSha256Hex(sb.ToString());
        }

        /// <summary>Read an answer of `content-pr`, or say why it is none about the files of the workspace. An
        /// answer about other files would call a later edit clean.</summary>
        public static bool TryReadAnswer(string text, ContentWorkspaceChangeSet workspace, out JsonNode answer, out string error)
        {
            answer = null;
            error = string.Empty;
            try
            {
                answer = JsonNode.Parse((text ?? string.Empty).Trim());
            }
            catch
            {
                // Said below.
            }
            if (answer == null || !answer.IsObject || !answer.ContainsKey("files_sha256"))
                error = "The clipboard holds no answer of content-pr. Copy the text of content-studio-answer.json.";
            else if (answer.Str("files_sha256") != FilesSha256(BuildPreflightFiles(workspace.GetAllFiles())))
                error = "This answer is about other files than the workspace has now. Copy the set again, and run the program again.";
            return error.Length == 0;
        }

        public static List<(string id, string repoPath, string snippet)> BuildNewPackRegistrationSummary(
            IReadOnlyList<StagedContentFile> files)
        {
            var outList = new List<(string id, string repoPath, string snippet)>();
            if (files == null) return outList;
            const string prefix = "crates/tacsim/content/";
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                if (f == null || !string.IsNullOrEmpty(f.BaselinePrettyJson)) continue;
                string norm = FullRepoPath(f.RepoPath);
                if (!norm.StartsWith(prefix, StringComparison.Ordinal) ||
                    !norm.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    continue;
                string rel = norm.Substring(prefix.Length);
                outList.Add((f.Id, rel, TacSimContentStudioModel.NewPackRegistrationSnippet(f.Id, rel)));
            }
            return outList;
        }

        public static string BuildCombinedUnifiedDiff(ContentWorkspaceChangeSet workspace)
        {
            if (workspace == null) return string.Empty;
            var files = workspace.GetAllFiles();
            var sections = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                var effectiveDoc = f.SignedDoc ?? f.CurrentDoc;
                if (effectiveDoc == null) continue;
                string before = !string.IsNullOrEmpty(f.BaselinePrettyJson)
                    ? FormatBaselineContent(f.RepoPath, f.BaselinePrettyJson)
                    : string.Empty;
                string after = FormatStagedFileContent(f.RepoPath, effectiveDoc);
                var diff = ComputeUnifiedDiff(before, after, f.RepoPath);
                if (!string.IsNullOrEmpty(diff.UnifiedText))
                    sections.Add(diff.UnifiedText.TrimEnd('\n'));
            }
            return sections.Count > 0 ? string.Join("\n\n", sections) + "\n" : string.Empty;
        }

        /// <summary>The files as `content-pr` takes them: each with the hash of the text
        /// that its edit started from.</summary>
        public static JsonNode BuildPreflightFiles(IReadOnlyList<StagedContentFile> staged)
        {
            var filesArr = JsonNode.NewArray();
            for (int i = 0; i < staged.Count; i++)
            {
                var f = staged[i];
                var effectiveDoc = f.SignedDoc ?? f.CurrentDoc;
                if (effectiveDoc == null) continue;
                var item = JsonNode.NewObject();
                item["path"] = JsonNode.FromString(FullRepoPath(f.RepoPath));
                if (!string.IsNullOrEmpty(f.BaselinePrettyJson))
                {
                    // B-113: send SHA-256 baseline hash instead of duplicating full baseline contents.
                    string hashInput = FormatBaselineForHash(f.RepoPath, f.BaselinePrettyJson);
                    item["baseline_sha256"] = JsonNode.FromString(ComputeSha256Hex(hashInput));
                }
                item["content"] = JsonNode.FromString(FormatStagedFileContent(f.RepoPath, effectiveDoc));
                filesArr.Add(item);
                string copyPath = KeptCopyPath(f);
                if (copyPath != null)
                {
                    var snap = JsonNode.NewObject();
                    snap["path"] = JsonNode.FromString(copyPath);
                    snap["content"] = JsonNode.FromString(FormatBaselineContent(f.RepoPath, f.BaselinePrettyJson));
                    filesArr.Add(snap);
                }
            }
            return filesArr;
        }

        public static List<StagedContentFile> FilterStagedFiles(
            IReadOnlyList<StagedContentFile> files,
            string query,
            string statusFilter)
        {
            var result = new List<StagedContentFile>();
            if (files == null) return result;
            string q = string.IsNullOrWhiteSpace(query) ? string.Empty : query.Trim().ToLowerInvariant();
            string status = string.IsNullOrWhiteSpace(statusFilter) ? "all" : statusFilter.Trim().ToLowerInvariant();
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                if (f == null) continue;
                if (status == "unsigned" && f.IsChecked && f.Refusals.Count == 0) continue;
                if (status == "refused" && f.Refusals.Count == 0) continue;
                if (status == "new" && !string.IsNullOrEmpty(f.BaselinePrettyJson)) continue;
                if (status == "cascade" && !f.IsCascade) continue;
                if (!string.IsNullOrEmpty(q))
                {
                    bool matchId = !string.IsNullOrEmpty(f.Id) && f.Id.ToLowerInvariant().Contains(q);
                    bool matchPath = FullRepoPath(f.RepoPath).ToLowerInvariant().Contains(q);
                    if (!matchId && !matchPath) continue;
                }
                result.Add(f);
            }
            return result;
        }

        public static string FilterUnifiedDiffText(string unifiedText, bool changesOnly, string searchQuery = "")
        {
            if (string.IsNullOrEmpty(unifiedText)) return string.Empty;
            string needle = string.IsNullOrWhiteSpace(searchQuery) ? string.Empty : searchQuery.Trim().ToLowerInvariant();
            if (!changesOnly && string.IsNullOrEmpty(needle)) return unifiedText;

            string[] lines = SplitLines(unifiedText);
            var fileHeaders = new List<string>();
            var output = new List<string>();
            string pendingHunkHeader = null;
            var hunkLines = new List<string>();

            Action flushHunk = () =>
            {
                if (hunkLines.Count > 0)
                {
                    if (output.Count == 0 && fileHeaders.Count > 0)
                        output.AddRange(fileHeaders);
                    if (pendingHunkHeader != null)
                        output.Add(pendingHunkHeader);
                    output.AddRange(hunkLines);
                }
                pendingHunkHeader = null;
                hunkLines.Clear();
            };

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("--- ", StringComparison.Ordinal) ||
                    line.StartsWith("+++ ", StringComparison.Ordinal) ||
                    line.StartsWith("diff ", StringComparison.Ordinal))
                {
                    if (output.Count == 0 && pendingHunkHeader == null && hunkLines.Count == 0)
                        fileHeaders.Add(line);
                    continue;
                }
                if (line.StartsWith("@@", StringComparison.Ordinal))
                {
                    flushHunk();
                    pendingHunkHeader = line;
                    continue;
                }
                bool isAdd = line.StartsWith("+", StringComparison.Ordinal);
                bool isDel = line.StartsWith("-", StringComparison.Ordinal);
                if (changesOnly && !isAdd && !isDel) continue;
                if (!string.IsNullOrEmpty(needle) && !line.ToLowerInvariant().Contains(needle)) continue;
                hunkLines.Add(line);
            }
            flushHunk();
            return output.Count > 0 ? string.Join("\n", output) : string.Empty;
        }

        private static string[] SplitLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            string norm = text.Replace("\r\n", "\n");
            if (norm.EndsWith("\n", StringComparison.Ordinal))
                norm = norm.Substring(0, norm.Length - 1);
            return norm.Length == 0 ? Array.Empty<string>() : norm.Split('\n');
        }

        private static readonly string[] DefaultPrAllowlist =
        {
            "crates/tacsim/content/",
            "crates/mush-pixel/looks/",
        };

        private static readonly string ZeroDigest64 = new string('0', 64);

        private static string Fnv1a32PrHex(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            uint hash = 0x811c9dc5u;
            for (int i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                unchecked { hash *= 0x01000193u; }
            }
            return hash.ToString("x8");
        }

        private static bool HasUnsafePathTraversal(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) return true;
            if (rawPath.IndexOf('\0') >= 0) return true;
            string[] parts = rawPath.Replace('\\', '/').Split('/');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == ".." || parts[i] == ".") return true;
            }
            return false;
        }

        private static string NormalizeCandidatePrPath(string rawPath)
        {
            return (rawPath ?? string.Empty).Trim().Replace('\\', '/').TrimStart('/');
        }

        private static PrPayloadVerificationReport BuildPrPayloadReportFromFindings(
            IReadOnlyList<PrPayloadFileEntry> files,
            int totalBytes,
            int duplicatePathCount,
            List<PrPayloadFinding> findings)
        {
            var fpRows = new List<(string path, string fp)>();
            if (files != null)
            {
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    fpRows.Add((NormalizeCandidatePrPath(f?.Path ?? string.Empty), Fnv1a32PrHex(f?.Content ?? string.Empty)));
                }
            }
            fpRows.Sort((a, b) =>
            {
                int cmp = string.CompareOrdinal(a.path, b.path);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.fp, b.fp);
            });
            string bundleFp;
            if (fpRows.Count == 0)
            {
                bundleFp = "00000000";
            }
            else
            {
                var sb = new StringBuilder();
                for (int i = 0; i < fpRows.Count; i++)
                {
                    if (i > 0) sb.Append('\n');
                    sb.Append(fpRows[i].path).Append('=').Append(fpRows[i].fp);
                }
                bundleFp = Fnv1a32PrHex(sb.ToString());
            }

            int errCount = 0;
            int warnCount = 0;
            int fixCount = 0;
            for (int i = 0; i < findings.Count; i++)
            {
                if (findings[i].Severity == "error") errCount++;
                else warnCount++;
                if (findings[i].AutoFixable) fixCount++;
            }

            int fileCount = files != null ? files.Count : 0;
            int score = Math.Max(0, Math.Min(100, 100 - errCount * 20 - warnCount * 6));
            bool ready = errCount == 0 && fileCount > 0;
            string summary = $"PR Payload: advice score {score}% \u00b7 {fileCount} {(fileCount == 1 ? "file" : "files")} \u00b7 {totalBytes} B \u00b7 {errCount}e/{warnCount}w \u00b7 fp {bundleFp}";

            var rep = new PrPayloadVerificationReport
            {
                FileCount = fileCount,
                TotalBytes = totalBytes,
                DuplicatePathCount = duplicatePathCount,
                ErrorCount = errCount,
                WarnCount = warnCount,
                AutoFixableCount = fixCount,
                Score = score,
                ReadyToSubmit = ready,
                BundleFingerprintHex = bundleFp,
                Summary = summary,
            };
            rep.Findings.AddRange(findings);
            return rep;
        }

        public static PrPayloadVerificationReport VerifyPrFilePayloads(
            IReadOnlyList<PrPayloadFileEntry> files,
            IReadOnlyList<string> allowlist = null,
            int maxFileBytes = 1048576,
            int maxPrFiles = 32,
            int maxTotalBytes = 4194304)
        {
            var effectiveAllow = new List<string>();
            if (allowlist != null)
            {
                for (int i = 0; i < allowlist.Count; i++)
                {
                    string a = (allowlist[i] ?? string.Empty).Trim().Replace('\\', '/');
                    if (!string.IsNullOrEmpty(a)) effectiveAllow.Add(a);
                }
            }
            if (effectiveAllow.Count == 0) effectiveAllow.AddRange(DefaultPrAllowlist);
            int fileCap = maxFileBytes > 0 ? maxFileBytes : 1048576;
            int countCap = maxPrFiles > 0 ? maxPrFiles : 32;
            int totalCap = maxTotalBytes > 0 ? maxTotalBytes : 4194304;

            var list = files ?? Array.Empty<PrPayloadFileEntry>();
            var findings = new List<PrPayloadFinding>();
            int totalBytes = 0;
            int dupCount = 0;
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);

            if (list.Count == 0)
            {
                findings.Add(new PrPayloadFinding
                {
                    Code = "EMPTY_PAYLOAD",
                    Severity = "error",
                    AutoFixable = false,
                    Path = string.Empty,
                    Message = "PR payload contains 0 files.",
                });
            }
            else if (list.Count > countCap)
            {
                findings.Add(new PrPayloadFinding
                {
                    Code = "FILE_COUNT_OVER_BUDGET",
                    Severity = "error",
                    AutoFixable = false,
                    Path = string.Empty,
                    Message = $"PR payload has {list.Count} files (limit {countCap}).",
                });
            }

            for (int i = 0; i < list.Count; i++)
            {
                string rawPath = list[i]?.Path ?? string.Empty;
                string content = list[i]?.Content ?? string.Empty;
                int byteLen = Encoding.UTF8.GetByteCount(content);
                totalBytes += byteLen;

                bool unsafePath = HasUnsafePathTraversal(rawPath);
                string normPath = NormalizeCandidatePrPath(rawPath);

                if (unsafePath)
                {
                    findings.Add(new PrPayloadFinding
                    {
                        Code = "PATH_TRAVERSAL_OR_UNSAFE",
                        Severity = "error",
                        AutoFixable = false,
                        Path = rawPath,
                        Message = $"Refused unsafe path '{rawPath}' (empty, NUL byte, or traversal segment).",
                    });
                }
                else
                {
                    if (!string.Equals(rawPath, normPath, StringComparison.Ordinal))
                    {
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "UNNORMALIZED_PATH",
                            Severity = "warn",
                            AutoFixable = true,
                            Path = rawPath,
                            Message = $"Path '{rawPath}' should use forward slashes without leading '/'.",
                        });
                    }
                    bool inAllow = false;
                    for (int a = 0; a < effectiveAllow.Count; a++)
                    {
                        if (normPath.StartsWith(effectiveAllow[a], StringComparison.Ordinal))
                        {
                            inAllow = true;
                            break;
                        }
                    }
                    if (!inAllow)
                    {
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "PATH_OUTSIDE_ALLOWLIST",
                            Severity = "error",
                            AutoFixable = false,
                            Path = normPath,
                            Message = $"Path '{normPath}' is outside allowed content roots.",
                        });
                    }
                    if (!normPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                        !normPath.EndsWith(".rhai", StringComparison.OrdinalIgnoreCase))
                    {
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "UNSUPPORTED_EXTENSION",
                            Severity = "error",
                            AutoFixable = false,
                            Path = normPath,
                            Message = $"Path '{normPath}' must end with .json or .rhai.",
                        });
                    }
                    if (!seenPaths.Add(normPath))
                    {
                        dupCount++;
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "DUPLICATE_FILE_PATH",
                            Severity = "error",
                            AutoFixable = true,
                            Path = normPath,
                            Message = $"Duplicate file entry for '{normPath}' in the same PR payload.",
                        });
                    }
                }

                string reportPath = !string.IsNullOrEmpty(normPath) ? normPath : rawPath;
                if (byteLen == 0 || string.IsNullOrWhiteSpace(content))
                {
                    findings.Add(new PrPayloadFinding
                    {
                        Code = "EMPTY_FILE_CONTENT",
                        Severity = "error",
                        AutoFixable = false,
                        Path = reportPath,
                        Message = $"File '{reportPath}' has empty content.",
                    });
                }
                else
                {
                    if (byteLen > fileCap)
                    {
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "FILE_SIZE_OVER_BUDGET",
                            Severity = "error",
                            AutoFixable = false,
                            Path = reportPath,
                            Message = $"File '{reportPath}' is {byteLen} bytes (limit {fileCap} bytes).",
                        });
                    }
                    if (content.IndexOf('\r') >= 0)
                    {
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "CRLF_LINE_ENDINGS",
                            Severity = "warn",
                            AutoFixable = true,
                            Path = reportPath,
                            Message = $"File '{reportPath}' contains CR/CRLF line endings (expected LF).",
                        });
                    }
                    if (!content.EndsWith("\n", StringComparison.Ordinal))
                    {
                        findings.Add(new PrPayloadFinding
                        {
                            Code = "MISSING_TRAILING_NEWLINE",
                            Severity = "warn",
                            AutoFixable = true,
                            Path = reportPath,
                            Message = $"File '{reportPath}' is missing a trailing LF newline.",
                        });
                    }
                    if (normPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        JsonNode parsed = null;
                        bool parseOk = false;
                        try
                        {
                            parsed = JsonNode.Parse(content);
                            parseOk = parsed != null;
                        }
                        catch
                        {
                            parseOk = false;
                        }
                        if (!parseOk)
                        {
                            findings.Add(new PrPayloadFinding
                            {
                                Code = "INVALID_JSON_SYNTAX",
                                Severity = "error",
                                AutoFixable = false,
                                Path = normPath,
                                Message = $"File '{normPath}' is not valid JSON.",
                            });
                        }
                        else if (parsed.IsObject && normPath.StartsWith("crates/tacsim/content/", StringComparison.Ordinal))
                        {
                            var man = parsed["manifest"];
                            if (man != null && man.IsObject)
                            {
                                string manId = man.Str("id", string.Empty).Trim();
                                if (string.IsNullOrEmpty(manId))
                                {
                                    findings.Add(new PrPayloadFinding
                                    {
                                        Code = "MISSING_MANIFEST_ID",
                                        Severity = "error",
                                        AutoFixable = false,
                                        Path = normPath,
                                        Message = $"Pack '{normPath}' has a manifest without a non-empty string id.",
                                    });
                                }
                                if (string.Equals(man.Str("digest", string.Empty), ZeroDigest64, StringComparison.Ordinal))
                                {
                                    findings.Add(new PrPayloadFinding
                                    {
                                        Code = "UNSIGNED_PLACEHOLDER_DIGEST",
                                        Severity = "warn",
                                        AutoFixable = false,
                                        Path = normPath,
                                        Message = $"Pack '{normPath}' still carries an unsigned 64-zero placeholder digest.",
                                    });
                                }
                            }
                        }
                    }
                }
            }

            if (totalBytes > totalCap)
            {
                findings.Add(new PrPayloadFinding
                {
                    Code = "TOTAL_BUNDLE_SIZE_OVER_BUDGET",
                    Severity = "error",
                    AutoFixable = false,
                    Path = string.Empty,
                    Message = $"Combined PR payload is {totalBytes} bytes (limit {totalCap} bytes).",
                });
            }

            return BuildPrPayloadReportFromFindings(list, totalBytes, dupCount, findings);
        }
    }
}
