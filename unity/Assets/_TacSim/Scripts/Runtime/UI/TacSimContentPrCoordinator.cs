// Source-tree PR Coordinator, unified line diff generator, HTTP client for
// `/api/content-studio/repo-status` & `/api/content-studio/pr`, and offline PR
// patch-bundle builder for the Unity Content Studio (parity with web workspace-pr.ts).
using System;
using System.Collections.Generic;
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
        public string NextCommand = string.Empty;
        public string Error = string.Empty;
        public readonly List<string> FilesChanged = new List<string>();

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
            r.NextCommand = node.Str("next_command", string.Empty);
            ContentStudioCatalog.ReadStringList(node["files_changed"], r.FilesChanged);
            return r;
        }
    }

    public sealed class ContentPrPreflightFileReport
    {
        public string Path = string.Empty;
        public string Status = "clean";
        public bool UpstreamExists;
        public string Detail = string.Empty;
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
            var files = node["files"].AsArray();
            if (files != null)
            {
                for (int i = 0; i < files.Count; i++)
                {
                    var f = files[i];
                    if (!f.IsObject) continue;
                    r.Files.Add(new ContentPrPreflightFileReport
                    {
                        Path = f.Str("path", string.Empty),
                        Status = f.Str("status", "clean"),
                        UpstreamExists = f.Bool("upstream_exists", false),
                        Detail = f.Str("detail", string.Empty),
                    });
                }
            }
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

        private static JsonNode SortJsonKeysDeep(JsonNode node)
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
                    outList.Add((FullRepoPath(HistoricalSnapshotPath(f.RepoPath, f.LatchedVersion.Value)), baseContent));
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

            var filesArr = JsonNode.NewArray();
            if (workspace != null)
            {
                var built = BuildStagedPrFiles(workspace.GetAllFiles());
                for (int i = 0; i < built.Count; i++)
                {
                    var item = JsonNode.NewObject();
                    item["path"] = JsonNode.FromString(built[i].path);
                    item["content"] = JsonNode.FromString(built[i].content);
                    filesArr.Add(item);
                }
            }
            req["files"] = filesArr;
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
            return payload.ToPrettyJson() + "\n";
        }

        /// <summary>
        /// Build a paired `/api/content-studio/pr` payload containing both the unit rules pack
        /// (`crates/tacsim/content/units/&lt;slug&gt;.json`) and unit look (`crates/mush-pixel/looks/&lt;slug&gt;.json`),
        /// plus the D-34-5 Rust pack registration snippet (parity with web `buildDesignPrRequest`).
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
            out string registrationSnippet)
        {
            string raw = (unitId ?? string.Empty).Trim();
            if (raw.StartsWith("tacsim.unit.design.", StringComparison.Ordinal))
                raw = raw.Substring("tacsim.unit.design.".Length);
            else if (raw.StartsWith("tacsim.unit.", StringComparison.Ordinal))
                raw = raw.Substring("tacsim.unit.".Length);
            string slug = TacSimStationLayoutModel.SlugifyToken(raw, "unnamed");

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
                filesArr.Add(rulesItem);
            }
            if (lookDoc != null)
            {
                var lookItem = JsonNode.NewObject();
                lookItem["path"] = JsonNode.FromString(fullLookPath);
                lookItem["content"] = JsonNode.FromString(FormatStagedFileContent(fullLookPath, lookDoc));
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
                        snap["path"] = JsonNode.FromString(FullRepoPath(HistoricalSnapshotPath(f.RepoPath, f.LatchedVersion.Value)));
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
    }
}
