// Source-tree PR Coordinator, unified line diff generator, HTTP client for
// `/api/content-studio/repo-status` & `/api/content-studio/pr`, and offline PR
// patch-bundle builder for the Unity Content Studio (parity with web workspace-pr.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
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

    public sealed class ContentRepoStatus
    {
        public bool Enabled;
        public string BaseBranch = "main";
        public string HeadSha = string.Empty;
        public bool PushEnabled;
        public bool GhAvailable;
        public readonly List<string> Allowlist = new List<string>();
        public readonly List<string> OpenStudioBranches = new List<string>();

        public static ContentRepoStatus Parse(JsonNode node)
        {
            var st = new ContentRepoStatus();
            if (node == null || !node.IsObject) return st;
            st.Enabled = node.Bool("enabled", false);
            st.BaseBranch = node.Str("base_branch", "main");
            st.HeadSha = node.Str("head_sha", string.Empty);
            st.PushEnabled = node.Bool("push_enabled", false);
            st.GhAvailable = node.Bool("gh_available", false);
            ContentStudioCatalog.ReadStringList(node["allowlist"], st.Allowlist);
            ContentStudioCatalog.ReadStringList(node["open_studio_branches"], st.OpenStudioBranches);
            return st;
        }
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
        /// <summary>Where a file differs from what was sent, or is written whole.</summary>
        public readonly List<string> Notes = new List<string>();
        /// <summary>With a refusal: the files whose base branch text is not the one the edit started from.</summary>
        public readonly List<ContentPrPreflightFileReport> DriftedFiles = new List<ContentPrPreflightFileReport>();

        public static ContentPrResponse Parse(JsonNode node)
        {
            var r = new ContentPrResponse();
            if (node == null || !node.IsObject)
            {
                r.Error = "Empty response from PR coordinator.";
                return r;
            }
            if (node.ContainsKey("error") && !node["error"].IsNull)
            {
                r.Ok = false;
                r.Error = node.Str("error", "PR coordinator returned an error.");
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
                    $"{(PrError.Length > 0 ? PrError : "the server gave no reason")}. Next: {NextCommand}";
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
        public string Grade = "A";
        public bool ReadyToSubmit;
        public string BundleFingerprintHex = "00000000";
        public readonly List<PrPayloadFinding> Findings = new List<PrPayloadFinding>();
        public string Summary = string.Empty;
    }

    public sealed class OfflinePrBundleVerificationResult
    {
        public bool Ok;
        public int Schema;
        public string Branch = string.Empty;
        public string BaseBranch = string.Empty;
        public string Title = string.Empty;
        public PrPayloadVerificationReport Verification;
    }

    public sealed class PrPayloadSanitizeResult
    {
        public readonly List<PrPayloadFileEntry> Files = new List<PrPayloadFileEntry>();
        public bool Changed;
        public int FixesApplied;
        public int NormalizedPaths;
        public int DedupedFiles;
        public int NormalizedLineEndings;
        public int AddedTrailingNewlines;
        public PrPayloadVerificationReport BeforeReport;
        public PrPayloadVerificationReport AfterReport;
    }

    public static class TacSimContentPrCoordinator
    {
        private static readonly HttpClient SharedHttp = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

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

        public static string DeriveHttpBaseUrl(string wsOrHttpUrl)
        {
            if (string.IsNullOrWhiteSpace(wsOrHttpUrl))
                return "http://127.0.0.1:8080";
            string url = wsOrHttpUrl.Trim();
            if (url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url.Substring(6);
            else if (url.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                url = "http://" + url.Substring(5);
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri parsed))
                return "http://127.0.0.1:8080";
            string portPart = parsed.IsDefaultPort ? string.Empty : ":" + parsed.Port;
            return $"{parsed.Scheme}://{parsed.Host}{portPart}";
        }

        /// <summary>
        /// Validate that a Content Studio PR coordinator endpoint is safe to transmit
        /// bearer tokens to: allows `https://` for any host and `http://` strictly for
        /// loopback addresses (`localhost`, `127.0.0.1`, `::1`) (B-71).
        /// </summary>
        public static bool IsSafePrEndpoint(string httpBaseUrl, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(httpBaseUrl))
            {
                error = "PR coordinator base URL is empty.";
                return false;
            }
            string normalized = DeriveHttpBaseUrl(httpBaseUrl);
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri parsed))
            {
                error = $"Invalid PR coordinator base URL '{httpBaseUrl}'.";
                return false;
            }
            if (string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Unsupported PR coordinator scheme '{parsed.Scheme}'. Use https://.";
                return false;
            }
            string host = parsed.DnsSafeHost ?? string.Empty;
            bool isLoopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                || parsed.IsLoopback
                || (IPAddress.TryParse(host, out IPAddress ip) && IPAddress.IsLoopback(ip));
            if (!isLoopback)
            {
                error = $"Refused insecure http:// PR endpoint for remote host '{host}'. Use https://.";
                return false;
            }
            return true;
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

        /// <summary>
        /// Compact JSON with numbers as JavaScript prints them, which is the form that the web studio
        /// hashes and the server's `client_canonical_json` compares. .NET would write the lane pack's
        /// 0.000063129 as 6.3129E-05, and the server would call every such baseline changed.
        /// </summary>
        private static void WriteClientCanonicalJson(JsonNode node, StringBuilder sb)
        {
            if (node.IsArray)
            {
                sb.Append('[');
                for (int i = 0; i < node.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteClientCanonicalJson(node[i], sb);
                }
                sb.Append(']');
            }
            else if (node.IsObject)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in node.AsObject())
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append(JsonNode.FromString(kv.Key).ToJson()).Append(':');
                    WriteClientCanonicalJson(kv.Value, sb);
                }
                sb.Append('}');
            }
            else
            {
                sb.Append(node.Kind == JsonKind.Float ? ClientNumberText(node.AsDouble()) : node.ToJson());
            }
        }

        private static string ClientNumberText(double value)
        {
            if (value == 0.0) return "0";
            string text = value.ToString("R", CultureInfo.InvariantCulture);
            int e = text.IndexOf('E');
            if (e < 0) return text;
            string sign = value < 0 ? "-" : string.Empty;
            string mantissa = text.Substring(sign.Length, e - sign.Length);
            int exponent = int.Parse(text.Substring(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            double size = Math.Abs(value);
            if (size < 1e-6 || size >= 1e21)
                return $"{sign}{mantissa}e{(exponent < 0 ? "-" : "+")}{Math.Abs(exponent)}";
            string digits = mantissa.Replace(".", string.Empty);
            if (exponent < 0)
                return $"{sign}0.{new string('0', -exponent - 1)}{digits}";
            return sign + (digits.Length <= exponent + 1
                ? digits.PadRight(exponent + 1, '0')
                : digits.Substring(0, exponent + 1) + "." + digits.Substring(exponent + 1));
        }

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
                {
                    var sb = new StringBuilder();
                    WriteClientCanonicalJson(SortJsonKeysDeep(baseNode), sb);
                    return sb.ToString();
                }
            }
            catch
            {
                // Fall back to raw normalized baseline text.
            }
            return FormatBaselineContent(repoPath, baselinePrettyJson);
        }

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
            sb.AppendLine("--- a/" + full);
            sb.AppendLine("+++ b/" + full);
            sb.AppendLine($"@@ -{prefix + 1},{midALen} +{prefix + 1},{midBLen} @@");

            int ctxStart = Math.Max(0, prefix - contextLines);
            for (int i = ctxStart; i < prefix; i++)
                sb.AppendLine(" " + a[i]);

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
                        sb.AppendLine(" " + a[prefix + x]);
                        x++;
                        y++;
                    }
                    else if (dp[x + 1, y] >= dp[x, y + 1])
                    {
                        sb.AppendLine("-" + a[prefix + x]);
                        removed++;
                        x++;
                    }
                    else
                    {
                        sb.AppendLine("+" + b[prefix + y]);
                        added++;
                        y++;
                    }
                }
                while (x < midALen) { sb.AppendLine("-" + a[prefix + x]); removed++; x++; }
                while (y < midBLen) { sb.AppendLine("+" + b[prefix + y]); added++; y++; }
            }
            else
            {
                for (int i = 0; i < midALen; i++) { sb.AppendLine("-" + a[prefix + i]); removed++; }
                for (int j = 0; j < midBLen; j++) { sb.AppendLine("+" + b[prefix + j]); added++; }
            }

            int tailCount = Math.Min(contextLines, suffix);
            for (int i = 0; i < tailCount; i++)
                sb.AppendLine(" " + a[a.Length - suffix + i]);

            return new UnifiedDiffResult
            {
                RepoPath = repoPath ?? string.Empty,
                Added = added,
                Removed = removed,
                UnifiedText = sb.ToString().TrimEnd(),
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
                if (f.PreserveHistorical && f.LatchedVersion.HasValue && !string.IsNullOrEmpty(f.BaselinePrettyJson))
                {
                    string baseContent = FormatBaselineContent(f.RepoPath, f.BaselinePrettyJson);
                    outList.Add((FullRepoPath(HistoricalSnapshotPath(f.RepoPath, f.HistoricalVersion)), baseContent));
                }
            }
            return outList;
        }

        public static JsonNode BuildPrRequestPayload(
            ContentWorkspaceChangeSet workspace,
            string branchSlug,
            string title,
            string body,
            string baseBranch,
            bool dryRun)
        {
            var req = JsonNode.NewObject();
            req["branch_slug"] = JsonNode.FromString(string.IsNullOrWhiteSpace(branchSlug) ? "content-update" : branchSlug.Trim());
            req["title"] = JsonNode.FromString(string.IsNullOrWhiteSpace(title) ? "feat(content): Content Studio update" : title.Trim());
            req["body"] = JsonNode.FromString(string.IsNullOrWhiteSpace(body) ? "Authored in Unity Content Studio." : body.Trim());
            req["base_branch"] = JsonNode.FromString(string.IsNullOrWhiteSpace(baseBranch) ? "main" : baseBranch.Trim());
            req["dry_run"] = JsonNode.FromBool(dryRun);

            // The server refuses a stale base, so it gets the baselines that the preflight sends.
            req["files"] = BuildPreflightRequestPayload(workspace, baseBranch)["files"];
            return req;
        }

        public static string BuildOfflineBundleJson(
            ContentWorkspaceChangeSet workspace,
            string branchSlug,
            string title,
            string body,
            string baseBranch)
        {
            var payload = BuildPrRequestPayload(workspace, branchSlug, title, body, baseBranch, dryRun: false);
            payload["schema"] = JsonNode.FromLong(1);
            // The bundle is applied by hand, with no server to compare a base.
            var files = payload["files"].AsArray();
            for (int i = 0; i < files.Count; i++)
                files[i].RemoveKey("baseline_sha256");
            return payload.ToPrettyJson() + "\n";
        }

        /// <summary>
        /// Build a paired `/api/content-studio/pr` payload containing both the unit rules pack
        /// (`crates/tacsim/content/units/&lt;slug&gt;.json`) and unit look (`crates/mush-pixel/looks/&lt;slug&gt;.json`),
        /// plus the D-34-5 Rust pack registration snippet (parity with web `buildDesignPrRequest`).
        /// The baselines are the texts that the base branch holds now. The server refuses a file that
        /// is on the base branch and has none, so they are null only for a design that is not.
        /// </summary>
        public static JsonNode BuildPairedUnitAndLookPrPayload(
            string unitId,
            JsonNode unitPackDoc,
            JsonNode lookDoc,
            string branchSlug,
            string title,
            string body,
            string baseBranch,
            bool dryRun,
            JsonNode unitPackBaseline,
            JsonNode lookBaseline,
            out string registrationSnippet)
        {
            string raw = (unitId ?? string.Empty).Trim();
            if (raw.StartsWith("tacsim.unit.design.", StringComparison.Ordinal))
                raw = raw.Substring("tacsim.unit.design.".Length);
            else if (raw.StartsWith("tacsim.unit.", StringComparison.Ordinal))
                raw = raw.Substring("tacsim.unit.".Length);
            // As the id does, the file says that this is a design: one named "heavy" must not take the shipped look's file.
            string slug = "design_" + TacSimStationLayoutModel.SlugifyToken(raw, "unnamed");

            string packId = unitPackDoc != null && unitPackDoc.IsObject && unitPackDoc["manifest"].IsObject
                ? unitPackDoc["manifest"].Str("id", string.Empty)
                : string.Empty;
            if (string.IsNullOrWhiteSpace(packId))
                packId = "tacsim.pack." + slug;

            string relRulesPath = $"units/{slug}.json";
            string fullRulesPath = "crates/tacsim/content/" + relRulesPath;
            string fullLookPath = $"crates/mush-pixel/looks/{slug}.json";
            registrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, relRulesPath);

            string cleanSlug = string.IsNullOrWhiteSpace(branchSlug) ? "unit-" + slug.Replace('_', '-') : branchSlug.Trim();
            string cleanTitle = string.IsNullOrWhiteSpace(title) ? $"feat(content): add {slug} unit design" : title.Trim();
            string cleanBody = string.IsNullOrWhiteSpace(body)
                ? $"Authored unit design `{unitId}` (`{fullRulesPath}` + `{fullLookPath}`).\n\n```rust\n{registrationSnippet}\n```"
                : body.Trim();

            var req = JsonNode.NewObject();
            req["branch_slug"] = JsonNode.FromString(cleanSlug);
            req["title"] = JsonNode.FromString(cleanTitle);
            req["body"] = JsonNode.FromString(cleanBody);
            req["base_branch"] = JsonNode.FromString(string.IsNullOrWhiteSpace(baseBranch) ? "main" : baseBranch.Trim());
            req["dry_run"] = JsonNode.FromBool(dryRun);

            var filesArr = JsonNode.NewArray();
            if (unitPackDoc != null)
            {
                var rulesItem = JsonNode.NewObject();
                rulesItem["path"] = JsonNode.FromString(fullRulesPath);
                rulesItem["content"] = JsonNode.FromString(FormatStagedFileContent(fullRulesPath, unitPackDoc));
                if (unitPackBaseline != null)
                    rulesItem["baseline_content"] = JsonNode.FromString(FormatStagedFileContent(fullRulesPath, unitPackBaseline));
                filesArr.Add(rulesItem);
            }
            if (lookDoc != null)
            {
                var lookItem = JsonNode.NewObject();
                lookItem["path"] = JsonNode.FromString(fullLookPath);
                lookItem["content"] = JsonNode.FromString(FormatStagedFileContent(fullLookPath, lookDoc));
                if (lookBaseline != null)
                    lookItem["baseline_content"] = JsonNode.FromString(FormatStagedFileContent(fullLookPath, lookBaseline));
                filesArr.Add(lookItem);
            }
            req["files"] = filesArr;
            return req;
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

        public static async Task<ContentRepoStatus> FetchRepoStatusAsync(string httpBaseUrl, string bearerToken)
        {
            if (!IsSafePrEndpoint(httpBaseUrl, out string endpointErr))
                throw new InvalidOperationException(endpointErr);
            string url = DeriveHttpBaseUrl(httpBaseUrl).TrimEnd('/') + "/api/content-studio/repo-status";
            using (var msg = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (!string.IsNullOrWhiteSpace(bearerToken))
                    msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken.Trim());
                using (var resp = await SharedHttp.SendAsync(msg).ConfigureAwait(false))
                {
                    string raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var parsed = JsonNode.Parse(raw);
                    return ContentRepoStatus.Parse(parsed);
                }
            }
        }

        public static async Task<ContentPrResponse> SubmitPrAsync(string httpBaseUrl, string bearerToken, JsonNode requestPayload)
        {
            if (!IsSafePrEndpoint(httpBaseUrl, out string endpointErr))
                return new ContentPrResponse { Ok = false, Error = endpointErr };
            string url = DeriveHttpBaseUrl(httpBaseUrl).TrimEnd('/') + "/api/content-studio/pr";
            using (var msg = new HttpRequestMessage(HttpMethod.Post, url))
            {
                if (!string.IsNullOrWhiteSpace(bearerToken))
                    msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken.Trim());
                msg.Content = new StringContent(requestPayload.ToJson(), Encoding.UTF8, "application/json");
                using (var resp = await SharedHttp.SendAsync(msg).ConfigureAwait(false))
                {
                    string raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var parsed = JsonNode.Parse(raw);
                    return ContentPrResponse.Parse(parsed);
                }
            }
        }

        public static JsonNode BuildPreflightRequestPayload(
            ContentWorkspaceChangeSet workspace,
            string baseBranch = "main")
        {
            var req = JsonNode.NewObject();
            req["base_branch"] = JsonNode.FromString(string.IsNullOrWhiteSpace(baseBranch) ? "main" : baseBranch.Trim());
            var filesArr = JsonNode.NewArray();
            if (workspace != null)
            {
                var staged = workspace.GetAllFiles();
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
                    if (f.PreserveHistorical && f.LatchedVersion.HasValue && !string.IsNullOrEmpty(f.BaselinePrettyJson))
                    {
                        var snap = JsonNode.NewObject();
                        snap["path"] = JsonNode.FromString(FullRepoPath(HistoricalSnapshotPath(f.RepoPath, f.HistoricalVersion)));
                        snap["content"] = JsonNode.FromString(FormatBaselineContent(f.RepoPath, f.BaselinePrettyJson));
                        filesArr.Add(snap);
                    }
                }
            }
            req["files"] = filesArr;
            return req;
        }

        public static async Task<ContentPrPreflightResponse> RunPreflightAsync(
            string httpBaseUrl,
            string bearerToken,
            JsonNode requestPayload)
        {
            if (!IsSafePrEndpoint(httpBaseUrl, out string endpointErr))
                return new ContentPrPreflightResponse { Ok = false, Error = endpointErr };
            string url = DeriveHttpBaseUrl(httpBaseUrl).TrimEnd('/') + "/api/content-studio/preflight";
            using (var msg = new HttpRequestMessage(HttpMethod.Post, url))
            {
                if (!string.IsNullOrWhiteSpace(bearerToken))
                    msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken.Trim());
                msg.Content = new StringContent(requestPayload.ToJson(), Encoding.UTF8, "application/json");
                using (var resp = await SharedHttp.SendAsync(msg).ConfigureAwait(false))
                {
                    string raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var parsed = JsonNode.Parse(raw);
                    return ContentPrPreflightResponse.Parse(parsed);
                }
            }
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

        private static string GradeFromPrScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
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
            string grade = GradeFromPrScore(score);
            bool ready = errCount == 0 && fileCount > 0;
            string summary = $"PR Payload {grade} ({score}%) \u00b7 {fileCount} {(fileCount == 1 ? "file" : "files")} \u00b7 {totalBytes} B \u00b7 {errCount}e/{warnCount}w \u00b7 fp {bundleFp}";

            var rep = new PrPayloadVerificationReport
            {
                FileCount = fileCount,
                TotalBytes = totalBytes,
                DuplicatePathCount = duplicatePathCount,
                ErrorCount = errCount,
                WarnCount = warnCount,
                AutoFixableCount = fixCount,
                Score = score,
                Grade = grade,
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

        public static OfflinePrBundleVerificationResult ParseAndVerifyOfflinePrBundle(
            string rawBundleJson,
            IReadOnlyList<string> allowlist = null,
            int maxFileBytes = 1048576,
            int maxPrFiles = 32,
            int maxTotalBytes = 4194304)
        {
            OfflinePrBundleVerificationResult MakeInvalid(string msg)
            {
                var f = new List<PrPayloadFinding>
                {
                    new PrPayloadFinding
                    {
                        Code = "INVALID_BUNDLE_ENVELOPE",
                        Severity = "error",
                        AutoFixable = false,
                        Path = string.Empty,
                        Message = msg,
                    },
                };
                return new OfflinePrBundleVerificationResult
                {
                    Ok = false,
                    Schema = 0,
                    Verification = BuildPrPayloadReportFromFindings(Array.Empty<PrPayloadFileEntry>(), 0, 0, f),
                };
            }

            JsonNode parsed;
            try
            {
                parsed = JsonNode.Parse(rawBundleJson ?? string.Empty);
            }
            catch
            {
                return MakeInvalid("Offline PR bundle is not valid JSON.");
            }
            if (parsed == null || !parsed.IsObject)
                return MakeInvalid("Offline PR bundle root must be a JSON object.");

            int schema = parsed.Int("schema", 0);
            if (schema != 1)
                return MakeInvalid($"Unsupported offline PR bundle schema '{schema}' (expected 1).");

            var filesNode = parsed["files"];
            if (filesNode == null || !filesNode.IsArray)
                return MakeInvalid("Offline PR bundle is missing a 'files' array.");

            string branch = parsed.Str("branch", string.Empty).Trim();
            string baseBranch = parsed.Str("base_branch", string.Empty).Trim();
            string title = parsed.Str("title", string.Empty).Trim();

            var filesArr = filesNode.AsArray();
            var files = new List<PrPayloadFileEntry>(filesArr.Count);
            for (int i = 0; i < filesArr.Count; i++)
            {
                var item = filesArr[i];
                if (item == null || !item.IsObject)
                    return MakeInvalid("Offline PR bundle 'files' entries must be { path, content } objects.");
                files.Add(new PrPayloadFileEntry
                {
                    Path = item.Str("path", string.Empty),
                    Content = item.Str("content", string.Empty),
                });
            }

            var baseVer = VerifyPrFilePayloads(files, allowlist, maxFileBytes, maxPrFiles, maxTotalBytes);
            var findings = new List<PrPayloadFinding>(baseVer.Findings);
            if (!branch.StartsWith("content-studio/", StringComparison.Ordinal))
            {
                findings.Add(new PrPayloadFinding
                {
                    Code = "NONSTANDARD_BRANCH_PREFIX",
                    Severity = "warn",
                    AutoFixable = false,
                    Path = string.Empty,
                    Message = $"Bundle branch '{(string.IsNullOrEmpty(branch) ? "(empty)" : branch)}' should use the 'content-studio/' prefix.",
                });
            }

            var ver = BuildPrPayloadReportFromFindings(files, baseVer.TotalBytes, baseVer.DuplicatePathCount, findings);
            return new OfflinePrBundleVerificationResult
            {
                Ok = ver.ReadyToSubmit,
                Schema = schema,
                Branch = branch,
                BaseBranch = baseBranch,
                Title = title,
                Verification = ver,
            };
        }

        public static PrPayloadSanitizeResult SanitizePrFilePayloads(
            IReadOnlyList<PrPayloadFileEntry> files,
            IReadOnlyList<string> allowlist = null,
            int maxFileBytes = 1048576,
            int maxPrFiles = 32,
            int maxTotalBytes = 4194304)
        {
            var list = files ?? Array.Empty<PrPayloadFileEntry>();
            var beforeReport = VerifyPrFilePayloads(list, allowlist, maxFileBytes, maxPrFiles, maxTotalBytes);
            int normPaths = 0;
            int deduped = 0;
            int normEol = 0;
            int addedNl = 0;

            var staged = new List<PrPayloadFileEntry>();
            var indexByNorm = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < list.Count; i++)
            {
                string rawPath = list[i]?.Path ?? string.Empty;
                string nextPath = rawPath;
                bool unsafePath = HasUnsafePathTraversal(rawPath);
                if (!unsafePath)
                {
                    string norm = NormalizeCandidatePrPath(rawPath);
                    if (!string.Equals(norm, rawPath, StringComparison.Ordinal))
                    {
                        normPaths++;
                        nextPath = norm;
                    }
                }

                string nextContent = list[i]?.Content ?? string.Empty;
                if (nextContent.IndexOf('\r') >= 0)
                {
                    nextContent = nextContent.Replace("\r\n", "\n").Replace("\r", "\n");
                    normEol++;
                }
                if (nextContent.Length > 0 && !string.IsNullOrWhiteSpace(nextContent) && !nextContent.EndsWith("\n", StringComparison.Ordinal))
                {
                    nextContent += "\n";
                    addedNl++;
                }

                if (!unsafePath && indexByNorm.TryGetValue(nextPath, out int existingIdx))
                {
                    staged[existingIdx] = new PrPayloadFileEntry { Path = nextPath, Content = nextContent };
                    deduped++;
                    continue;
                }
                if (!unsafePath)
                    indexByNorm[nextPath] = staged.Count;
                staged.Add(new PrPayloadFileEntry { Path = nextPath, Content = nextContent });
            }

            int fixes = normPaths + deduped + normEol + addedNl;
            var afterReport = VerifyPrFilePayloads(staged, allowlist, maxFileBytes, maxPrFiles, maxTotalBytes);
            var res = new PrPayloadSanitizeResult
            {
                Changed = fixes > 0,
                FixesApplied = fixes,
                NormalizedPaths = normPaths,
                DedupedFiles = deduped,
                NormalizedLineEndings = normEol,
                AddedTrailingNewlines = addedNl,
                BeforeReport = beforeReport,
                AfterReport = afterReport,
            };
            res.Files.AddRange(staged);
            return res;
        }
    }
}
