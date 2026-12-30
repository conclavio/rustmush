using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using TacSim.Core;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace TacSim.Net
{
    /// <summary>What an update of the client does now.</summary>
    public enum ClientUpdateStep { Downloading, Verifying, Unpacking, Restarting }

    /// <summary>How it ended. Only <see cref="Failed"/> is a failure: a browser has the download then, where the client cannot take its own place.</summary>
    public enum ClientUpdateEnd { Restarts, OpenedInBrowser, Failed }

    public sealed class ClientReleaseEntry
    {
        public string Target = string.Empty;
        public string Label = string.Empty;
        public string Filename = string.Empty;
        public string DownloadUrl = string.Empty;
        public string Commit = string.Empty;
        public bool ExactMatch;
        public long SizeBytes;
        public string Sha256 = string.Empty;
        public string UnityVersion = string.Empty;
        public string BuiltAtUtc = string.Empty;

        /// <summary>`84 MB`, or nothing when the server did not say.</summary>
        public string SizeWords => SizeBytes <= 0 ? string.Empty
            : $"{Math.Max(1.0, Math.Round(SizeBytes / (1024.0 * 1024.0))).ToString("0", CultureInfo.InvariantCulture)} MB";

        /// <summary>`Dec 29`, the day of the build in UTC, or nothing when the server did not say.</summary>
        public string BuiltOn => DateTimeOffset.TryParse(BuiltAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? at.UtcDateTime.ToString("MMM d", CultureInfo.InvariantCulture) : string.Empty;

        /// <summary>`84 MB · built Dec 29`. There are no versions, and nobody knows a commit.</summary>
        public string About => string.Join(" · ", new[] { SizeWords, BuiltOn.Length > 0 ? $"built {BuiltOn}" : string.Empty }.Where(one => one.Length > 0));
    }

    public sealed class ClientUpdateCheckResult
    {
        public bool CheckedOk;
        public bool HasUpdateAvailable;
        public bool IsDevBuild;
        public string LocalCommit = string.Empty;
        public string RemoteCommit = string.Empty;
        public string ServerCommit = string.Empty;
        public string ErrorMessage = string.Empty;
        public ClientReleaseEntry LatestEntry;

        public string FormatSummary()
        {
            if (!CheckedOk)
                return string.IsNullOrEmpty(ErrorMessage) ? "Could not check for client updates." : ErrorMessage;
            if (LatestEntry == null)
                return "No standalone client archives are published on this server.";
            if (HasUpdateAvailable)
                return LatestEntry.About.Length > 0 ? $"Update available: {LatestEntry.About}" : "Update available";
            if (IsDevBuild)
                return $"Dev build — latest published release is {RemoteCommit}.";
            return $"Up to date ({LocalCommit}).";
        }
    }

    /// <summary>
    /// Checks `/api/client-downloads` on the configured RustMUSH server against the local
    /// stamped `StreamingAssets/build_info.json` commit, downloads updates with live progress,
    /// verifies SHA-256 integrity, extracts with Zip-Slip protection, and performs a safe
    /// Windows self-swap + relaunch (falling back to opening the download URL in Editor or
    /// read-only install directories).
    /// </summary>
    public static class TacSimClientUpdater
    {
        public static string NormalizeHexCommit(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();
            if (s.Length < 7 || s.Length > 40) return string.Empty;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!isHex) return string.Empty;
            }
            return s;
        }

        public static bool CommitsMatch(string a, string b)
        {
            string na = NormalizeHexCommit(a);
            string nb = NormalizeHexCommit(b);
            if (string.IsNullOrEmpty(na) || string.IsNullOrEmpty(nb))
                return false;
            int minLen = Math.Min(na.Length, nb.Length);
            if (minLen < 7) return false;
            return na.StartsWith(nb.Substring(0, minLen), StringComparison.Ordinal) ||
                   nb.StartsWith(na.Substring(0, minLen), StringComparison.Ordinal);
        }

        public static string ResolveSameOriginDownloadUrl(string serverBaseUrl, string rawRelativeOrAbsUrl)
        {
            if (string.IsNullOrWhiteSpace(rawRelativeOrAbsUrl))
                return string.Empty;
            string normalizedBase = MushAuthClient.NormalizeBaseUrl(serverBaseUrl);
            if (!Uri.TryCreate(normalizedBase + "/", UriKind.Absolute, out Uri baseUri))
                return string.Empty;
            if (!Uri.TryCreate(baseUri, rawRelativeOrAbsUrl.Trim(), out Uri resolved))
                return string.Empty;

            bool isHttp = string.Equals(resolved.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
                          (string.Equals(resolved.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                           MushAuthClient.IsLoopbackUrl(resolved.ToString()));
            if (!isHttp)
                return string.Empty;
            if (!string.Equals(resolved.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(resolved.Authority, baseUri.Authority, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            return resolved.ToString();
        }

        public static ClientUpdateCheckResult EvaluateDownloadsJson(
            string serverBaseUrl,
            string rawJson,
            TacSimBuildInfo currentBuild)
        {
            var build = currentBuild ?? TacSimBuildInfo.LoadCurrent();
            var res = new ClientUpdateCheckResult
            {
                LocalCommit = NormalizeHexCommit(build.Commit),
                IsDevBuild = !build.HasStampedBuildInfo
            };

            JsonNode root;
            try
            {
                root = JsonNode.Parse(rawJson);
            }
            catch (Exception)
            {
                res.ErrorMessage = "Update manifest JSON was invalid.";
                return res;
            }

            if (root == null || !root.IsObject)
            {
                res.ErrorMessage = "Update manifest payload was empty.";
                return res;
            }

            res.CheckedOk = true;
            res.ServerCommit = NormalizeHexCommit(root.Str("server_commit", string.Empty));

            var clientsArr = root["clients"].AsArray();
            if (clientsArr == null || clientsArr.Count == 0)
                return res;

            string wantTarget = string.IsNullOrEmpty(build.Target) ? TacSimBuildInfo.DefaultTarget : build.Target;
            ClientReleaseEntry matched = null;
            for (int i = 0; i < clientsArr.Count; i++)
            {
                var item = clientsArr[i];
                if (!item.IsObject) continue;
                string target = item.Str("target", string.Empty);
                if (!string.Equals(target, wantTarget, StringComparison.OrdinalIgnoreCase))
                    continue;
                string resolvedUrl = ResolveSameOriginDownloadUrl(serverBaseUrl, item.Str("url", string.Empty));
                if (string.IsNullOrEmpty(resolvedUrl))
                    continue;
                matched = new ClientReleaseEntry
                {
                    Target = target,
                    Label = item.Str("label", target),
                    Filename = item.Str("filename", string.Empty),
                    DownloadUrl = resolvedUrl,
                    Commit = NormalizeHexCommit(item.Str("commit", string.Empty)),
                    ExactMatch = item.Bool("exact_match", false),
                    SizeBytes = item.Long("size_bytes", 0L),
                    Sha256 = item.Str("sha256", string.Empty).Trim().ToLowerInvariant(),
                    UnityVersion = item.Str("unity_version", string.Empty),
                    BuiltAtUtc = item.Str("built_at_utc", string.Empty)
                };
                break;
            }

            if (matched == null)
                return res;

            res.LatestEntry = matched;
            res.RemoteCommit = matched.Commit;

            // Offer update when we have a stamped build commit that differs from the server's latest archive commit.
            if (build.HasStampedBuildInfo &&
                !string.IsNullOrEmpty(res.RemoteCommit) &&
                !CommitsMatch(res.LocalCommit, res.RemoteCommit))
            {
                res.HasUpdateAvailable = true;
            }
            return res;
        }

        public static async Task<ClientUpdateCheckResult> CheckForUpdateAsync(
            string serverBaseUrl,
            TacSimBuildInfo currentBuild = null)
        {
            var build = currentBuild ?? TacSimBuildInfo.LoadCurrent();
            string normalized = MushAuthClient.NormalizeBaseUrl(serverBaseUrl);
            try
            {
                Uri endpoint = BuildDownloadsEndpointUri(normalized);
                using (var req = new UnityWebRequest(endpoint.ToString(), UnityWebRequest.kHttpVerbGET))
                {
                    var dl = new BoundedDownloadHandler(MushAuthClient.MaxAuthResponseBytes);
                    req.downloadHandler = dl;
                    req.timeout = 12;
                    req.redirectLimit = 0;
                    var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var op = req.SendWebRequest();
                    if (op.isDone) tcs.TrySetResult(true);
                    else op.completed += _ => tcs.TrySetResult(true);
                    await tcs.Task;

                    if (dl.Overflowed || req.result != UnityWebRequest.Result.Success)
                    {
                        return new ClientUpdateCheckResult
                        {
                            CheckedOk = false,
                            LocalCommit = NormalizeHexCommit(build.Commit),
                            IsDevBuild = !build.HasStampedBuildInfo,
                            ErrorMessage = $"Update check failed ({req.responseCode})."
                        };
                    }

                    return EvaluateDownloadsJson(normalized, dl.text, build);
                }
            }
            catch (Exception ex)
            {
                return new ClientUpdateCheckResult
                {
                    CheckedOk = false,
                    LocalCommit = NormalizeHexCommit(build.Commit),
                    IsDevBuild = !build.HasStampedBuildInfo,
                    ErrorMessage = MushAuthClient.RedactSensitiveTokens(ex.Message)
                };
            }
        }

        public static string ComputeFileSha256Hex(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool VerifySha256Matches(string filePath, string expectedSha256Hex)
        {
            if (string.IsNullOrWhiteSpace(expectedSha256Hex))
                return true;
            string expected = expectedSha256Hex.Trim().ToLowerInvariant();
            if (expected.Length != 64)
                return false;
            string actual = ComputeFileSha256Hex(filePath);
            return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Safely extracts a zip archive into <paramref name="destinationDir"/>, rejecting any
        /// entry that attempts Zip-Slip directory traversal outside <paramref name="destinationDir"/>.
        /// </summary>
        public static void ExtractZipSafely(string zipPath, string destinationDir)
        {
            string fullDest = Path.GetFullPath(destinationDir);
            if (!fullDest.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                fullDest += Path.DirectorySeparatorChar;
            Directory.CreateDirectory(fullDest);

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    string targetPath = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
                    if (!targetPath.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Unsafe archive entry path rejected: {entry.FullName}");

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(targetPath);
                        continue;
                    }

                    string dir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    entry.ExtractToFile(targetPath, overwrite: true);
                }
            }
        }

        private static bool? _canSwapItself;

        /// <summary>
        /// Whether this client can put the new one in its own place: the one for Windows, in a folder that it may write to. Elsewhere
        /// the download opens in the browser. It is asked in each frame, so the answer is kept.
        /// </summary>
        public static bool CanSwapItself => _canSwapItself ??= RunsOnItsOwn && ResolveStandaloneInstallDirectory() is { Length: > 0 } folder && CanWriteToDirectory(folder);

        /// <summary>A built client for Windows, and not the editor.</summary>
        private static bool RunsOnItsOwn => !Application.isEditor && RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        /// <summary>
        /// Loads the update down, checks it and unpacks it beside the client. With <see cref="ClientUpdateEnd.Restarts"/> all of it is
        /// ready, and <c>restart</c> starts what takes the files over: the caller leaves the game first and closes the client after it.
        /// </summary>
        public static async Task<(ClientUpdateEnd end, string words, Action restart)> DownloadAndApplyUpdateAsync(
            ClientReleaseEntry entry,
            string serverBaseUrl,
            Action<ClientUpdateStep, float, string> onProgress)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.DownloadUrl))
                return (ClientUpdateEnd.Failed, "No valid update archive URL available.", null);

            // In Unity Editor or non-Windows platforms, open the validated download link cleanly in the browser.
            if (!RunsOnItsOwn)
            {
                Application.OpenURL(entry.DownloadUrl);
                return (ClientUpdateEnd.OpenedInBrowser, "The download is open in your browser.", null);
            }

            string installDir = ResolveStandaloneInstallDirectory();
            if (string.IsNullOrEmpty(installDir) || !CanWriteToDirectory(installDir))
            {
                Application.OpenURL(entry.DownloadUrl);
                return (ClientUpdateEnd.OpenedInBrowser, "The client may not write to its own folder, so the download is open in your browser.", null);
            }

            string stagingDir = Path.Combine(installDir, "_update_staging_" + (string.IsNullOrEmpty(entry.Commit) ? "latest" : entry.Commit));
            string zipPath = Path.Combine(stagingDir, "update.zip");
            string extractDir = Path.Combine(stagingDir, "extracted");

            try
            {
                if (Directory.Exists(stagingDir))
                    Directory.Delete(stagingDir, recursive: true);
                Directory.CreateDirectory(stagingDir);

                onProgress?.Invoke(ClientUpdateStep.Downloading, 0f, "Downloading update...");

                using (var req = new UnityWebRequest(entry.DownloadUrl, UnityWebRequest.kHttpVerbGET))
                {
                    var fileHandler = new DownloadHandlerFile(zipPath) { removeFileOnAbort = true };
                    req.downloadHandler = fileHandler;
                    req.timeout = 600;
                    req.redirectLimit = 2;

                    var op = req.SendWebRequest();
                    while (!op.isDone)
                    {
                        float p = Mathf.Clamp01(req.downloadProgress);
                        double dlMb = req.downloadedBytes / (1024.0 * 1024.0);
                        double totMb = entry.SizeBytes > 0 ? entry.SizeBytes / (1024.0 * 1024.0) : 0.0;
                        string status = totMb > 0.1
                            ? $"Downloading update... {Mathf.RoundToInt(p * 100f)}% ({dlMb:0.0} / {totMb:0.0} MB)"
                            : $"Downloading update... {dlMb:0.0} MB";
                        onProgress?.Invoke(ClientUpdateStep.Downloading, p, status);
                        await Task.Delay(120);
                    }

                    if (req.result != UnityWebRequest.Result.Success)
                        return (ClientUpdateEnd.Failed, $"Download failed ({req.responseCode}): {MushAuthClient.RedactSensitiveTokens(req.error)}", null);
                }

                if (!string.IsNullOrWhiteSpace(entry.Sha256))
                {
                    onProgress?.Invoke(ClientUpdateStep.Verifying, 1f, "Verifying SHA-256 checksum...");
                    bool validHash = await Task.Run(() => VerifySha256Matches(zipPath, entry.Sha256));
                    if (!validHash)
                    {
                        TryDeleteDirectoryQuiet(stagingDir);
                        return (ClientUpdateEnd.Failed, "SHA-256 checksum mismatch — aborted update for safety.", null);
                    }
                }

                onProgress?.Invoke(ClientUpdateStep.Unpacking, 1f, "Unpacking the update...");
                await Task.Run(() => ExtractZipSafely(zipPath, extractDir));

                string exePath = ResolveCurrentWindowsExecutablePath(installDir);
                if (string.IsNullOrEmpty(exePath))
                {
                    TryDeleteDirectoryQuiet(stagingDir);
                    Application.OpenURL(entry.DownloadUrl);
                    return (ClientUpdateEnd.OpenedInBrowser, "The client did not find its own program, so the download is open in your browser.", null);
                }

                return (ClientUpdateEnd.Restarts, "Restarting the game...", () => SpawnWindowsSwapScript(
                    Process.GetCurrentProcess().Id,
                    extractDir,
                    installDir,
                    stagingDir,
                    exePath,
                    MushAuthClient.SanitizeUrlForDisplayOrStorage(serverBaseUrl)));
            }
            catch (Exception ex)
            {
                TryDeleteDirectoryQuiet(stagingDir);
                Debug.LogWarning($"[TacSimClientUpdater] Update failed: {ex.Message}");
                return (ClientUpdateEnd.Failed, MushAuthClient.RedactSensitiveTokens(ex.Message), null);
            }
        }

        private static Uri BuildDownloadsEndpointUri(string normalizedBaseUrl)
        {
            if (!Uri.TryCreate(normalizedBaseUrl + "/api/client-downloads", UriKind.Absolute, out Uri uri))
                throw new InvalidOperationException("Invalid server URL for update check.");
            bool isHttps = string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase);
            if (!isHttps && !MushAuthClient.IsLoopbackUrl(normalizedBaseUrl))
                throw new InvalidOperationException("Refusing cleartext HTTP update check against remote server.");
            return uri;
        }

        private static string ResolveStandaloneInstallDirectory()
        {
            if (string.IsNullOrEmpty(Application.dataPath))
                return string.Empty;
            try
            {
                // Standalone Windows `Application.dataPath` is `<installDir>/RustMUSH_TacSim_Data`
                return Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string ResolveCurrentWindowsExecutablePath(string installDir)
        {
            string preferred = Path.Combine(installDir, "RustMUSH_TacSim.exe");
            if (File.Exists(preferred))
                return preferred;
            try
            {
                string procPath = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(procPath) && File.Exists(procPath))
                    return procPath;
            }
            catch { }
            return string.Empty;
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".update_write_probe_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void TryDeleteDirectoryQuiet(string dir)
        {
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch { }
        }

        /// <summary>Starts what waits for this client to close, copies the new files over it and starts it again. It waits for 30 seconds.</summary>
        private static void SpawnWindowsSwapScript(
            int currentPid,
            string extractedDir,
            string installDir,
            string stagingDir,
            string exePath,
            string serverUrl)
        {
            string scriptPath = Path.Combine(Path.GetTempPath(), $"rustmush_tacsim_update_{currentPid}.ps1");
            string safeExtracted = EscapePsSingleQuote(extractedDir);
            string safeInstall = EscapePsSingleQuote(installDir);
            string safeStaging = EscapePsSingleQuote(stagingDir);
            string safeExe = EscapePsSingleQuote(exePath);
            string safeServer = EscapePsSingleQuote(serverUrl ?? string.Empty);

            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
            sb.AppendLine($"$targetPid = {currentPid}");
            sb.AppendLine("for ($i = 0; $i -lt 120; $i++) {");
            sb.AppendLine("    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }");
            sb.AppendLine("    Start-Sleep -Milliseconds 250");
            sb.AppendLine("}");
            sb.AppendLine("Start-Sleep -Milliseconds 400");
            sb.AppendLine($"$src = '{safeExtracted}'");
            sb.AppendLine($"$dst = '{safeInstall}'");
            sb.AppendLine("Get-ChildItem -LiteralPath $src -Force | ForEach-Object {");
            sb.AppendLine("    Copy-Item -LiteralPath $_.FullName -Destination $dst -Recurse -Force");
            sb.AppendLine("}");
            sb.AppendLine($"Remove-Item -LiteralPath '{safeStaging}' -Recurse -Force");
            sb.AppendLine($"$exe = '{safeExe}'");
            sb.AppendLine($"$srv = '{safeServer}'");
            sb.AppendLine("if (Test-Path -LiteralPath $exe) {");
            sb.AppendLine("    if (-not [string]::IsNullOrWhiteSpace($srv)) { Start-Process -FilePath $exe -ArgumentList @('--server', $srv) }");
            sb.AppendLine("    else { Start-Process -FilePath $exe }");
            sb.AppendLine("}");
            sb.AppendLine("Remove-Item -LiteralPath $MyInvocation.MyCommand.Path -Force");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(false));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath()
            };
            Process.Start(psi);
        }

        private static string EscapePsSingleQuote(string s) => (s ?? string.Empty).Replace("'", "''");
    }
}
