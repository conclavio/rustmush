using System.Diagnostics;
using System.Text.Json;

namespace TacSimShot.Catalog;

public sealed record StandalonePlayerBuildInfo(
    string? Commit,
    string? UnityVersion,
    bool ModelsImported,
    string? BuiltAtUtc);

/// <summary>
/// Fast (~2s startup, zero Unity Editor lock) catalog runner backed by the dev-only standalone
/// Unity player (<c>TacSimCatalogRunner.exe</c>). Launches with <c>-popupwindow</c> for exact
/// borderless client resolution and streams PNG + <c>.state.json</c> via <c>progress.jsonl</c>.
/// Also provides headless one-click building via Unity <c>-batchmode -nographics</c>.
/// </summary>
public sealed class UnityStandaloneCatalogRunner : IScreenCatalogRunner
{
    public const string DefaultExecutableName = "TacSimCatalogRunner.exe";

    private string? _customPlayerPath;

    public UnityStandaloneCatalogRunner(string? customPlayerPath = null)
    {
        _customPlayerPath = string.IsNullOrWhiteSpace(customPlayerPath) ? null : customPlayerPath.Trim();
    }

    public string Id => "unity-standalone";
    public string ClientId => "unity";
    public string DisplayName => "Unity Standalone Catalog Player (Fast)";

    public string? CustomPlayerPath
    {
        get => _customPlayerPath;
        set => _customPlayerPath = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public static string GetDefaultPlayerPath(string repoRoot) =>
        Path.Combine(Path.GetFullPath(repoRoot), "unity", "Builds", "CatalogRunner", "Windows64", DefaultExecutableName);

    public string? ResolvePlayerExePath(string repoRoot)
    {
        if (!string.IsNullOrWhiteSpace(_customPlayerPath) && File.Exists(_customPlayerPath))
            return Path.GetFullPath(_customPlayerPath);

        string? envExe = Environment.GetEnvironmentVariable("TACSIM_CATALOG_PLAYER_EXE");
        if (!string.IsNullOrWhiteSpace(envExe) && File.Exists(envExe))
            return Path.GetFullPath(envExe);

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            string candidate = GetDefaultPlayerPath(repoRoot);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public static StandalonePlayerBuildInfo? ReadBuildInfo(string exePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(dir)) return null;
            string infoPath = Path.Combine(dir, "catalog_runner_info.json");
            if (!File.Exists(infoPath)) return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(infoPath));
            var r = doc.RootElement;
            return new StandalonePlayerBuildInfo(
                Commit: r.TryGetProperty("commit", out var c) ? c.GetString() : null,
                UnityVersion: r.TryGetProperty("unity_version", out var u) ? u.GetString() : null,
                ModelsImported: r.TryGetProperty("models_imported", out var m) && m.ValueKind == JsonValueKind.True,
                BuiltAtUtc: r.TryGetProperty("built_at_utc", out var b) ? b.GetString() : null);
        }
        catch
        {
            return null;
        }
    }

    public CatalogRunnerAvailability CheckAvailability(string repoRoot)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            return new CatalogRunnerAvailability(false, "Select a rustmush checkout containing docs/interface/screens.json.");

        string? exe = ResolvePlayerExePath(repoRoot);
        if (string.IsNullOrEmpty(exe))
        {
            return new CatalogRunnerAvailability(
                Available: false,
                Summary: "Not built yet — click 'Build Player' (or run --build-catalog-player) to build TacSimCatalogRunner.exe.");
        }

        var info = ReadBuildInfo(exe);
        string details = info != null
            ? $" ({(info.ModelsImported ? "bought 3D models" : "graybox")}, commit {info.Commit ?? "?"})"
            : string.Empty;

        return new CatalogRunnerAvailability(
            Available: true,
            Summary: $"Standalone player ready (~2s boot, no Editor lock){details}",
            UsesOpenEditor: false,
            ExecutablePath: exe);
    }

    public async Task<CatalogRunSummary> RunAsync(
        CatalogRunRequest request,
        IProgress<CatalogProgressUpdate>? progress,
        Func<CatalogScreenCapturedEvent, Task> onScreenCaptured,
        CancellationToken ct)
    {
        string? exePath = ResolvePlayerExePath(request.RepoRoot);
        if (string.IsNullOrEmpty(exePath))
            throw new FileNotFoundException(
                $"Standalone catalog player not found. Build it via 'Build Player' or --build-catalog-player (expected at '{GetDefaultPlayerPath(request.RepoRoot)}').");

        var sw = Stopwatch.StartNew();
        Directory.CreateDirectory(request.StagingDirectory);

        string progressPath = Path.Combine(request.StagingDirectory, "progress.jsonl");
        string indexPath = Path.Combine(request.StagingDirectory, "index.json");
        string cancelPath = Path.Combine(request.StagingDirectory, ".cancel");
        string logPath = Path.Combine(request.StagingDirectory, "player.log");

        TryDelete(progressPath);
        TryDelete(indexPath);
        TryDelete(cancelPath);

        int totalExpected = request.Screens.Count * request.Sizes.Count;
        var firstSize = request.Sizes.Count > 0 ? request.Sizes[0] : CatalogResolution.Board1600x900;

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = request.RepoRoot
        };
        // -popupwindow gives exact borderless pixel client dimensions without Win32 titlebar height clamping
        psi.ArgumentList.Add("-popupwindow");
        psi.ArgumentList.Add("-screen-width");
        psi.ArgumentList.Add(firstSize.Width.ToString());
        psi.ArgumentList.Add("-screen-height");
        psi.ArgumentList.Add(firstSize.Height.ToString());
        psi.ArgumentList.Add("-screen-fullscreen");
        psi.ArgumentList.Add("0");
        psi.ArgumentList.Add("-logFile");
        psi.ArgumentList.Add(logPath);

        psi.Environment["SCREENS_REPO_ROOT"] = Path.GetFullPath(request.RepoRoot);
        psi.Environment["SCREENS_OUT"] = request.StagingDirectory;
        psi.Environment["SCREENS_IDS"] = string.Join(",", request.Screens.Select(s => s.Id));
        psi.Environment["SCREENS_SIZES"] = string.Join(",", request.Sizes.Select(s => s.ToString()));
        psi.Environment["SCREENS_STUDIO_STATE"] = "1";
        psi.Environment["SCREENS_CANCEL_FILE"] = cancelPath;

        progress?.Report(new CatalogProgressUpdate(
            "starting", 0, totalExpected, null,
            $"Launching {Path.GetFileName(exePath)} ({request.Screens.Count} screens × {request.Sizes.Count} size(s))..."));

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch '{exePath}'.");

        var buildInfo = ReadBuildInfo(exePath);
        var tailer = new CatalogProgressTailer(
            request.StagingDirectory,
            ClientId,
            DisplayName,
            totalExpected,
            buildInfo?.UnityVersion ?? ScreenCatalog.ReadUnityEditorVersion(request.RepoRoot));

        bool cancelled = false;
        Stopwatch? cancelWatch = null;

        using var cancelReg = ct.Register(() =>
        {
            try { File.WriteAllText(cancelPath, "cancel"); } catch { }
        });

        bool normalExit = false;
        try
        {
            while (!tailer.SawDone)
            {
                await tailer.DrainProgressLinesAsync(progress, onScreenCaptured).ConfigureAwait(false);
                if (tailer.SawDone) break;

                if (ct.IsCancellationRequested && !cancelled)
                {
                    cancelled = true;
                    cancelWatch = Stopwatch.StartNew();
                    progress?.Report(new CatalogProgressUpdate(
                        "running", tailer.Captured + tailer.Failed, totalExpected, null,
                        "Cancellation requested — waiting for current screen to finish..."));
                }

                if (proc.HasExited)
                {
                    await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
                    await tailer.DrainProgressLinesAsync(progress, onScreenCaptured).ConfigureAwait(false);
                    break;
                }

                if (cancelWatch != null && cancelWatch.Elapsed > TimeSpan.FromSeconds(25) && !proc.HasExited)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    break;
                }

                await Task.Delay(150, CancellationToken.None).ConfigureAwait(false);
            }

            // Wait boundedly for standalone player to close player.log before returning
            if (!proc.HasExited)
            {
                using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await proc.WaitForExitAsync(exitCts.Token).ConfigureAwait(false); }
                catch { }
                if (!proc.HasExited)
                {
                    try { proc.Kill(entireProcessTree: true); proc.WaitForExit(3000); } catch { }
                }
            }

            await tailer.DrainFallbackIndexAsync(onScreenCaptured).ConfigureAwait(false);

            if (!tailer.SawDone && tailer.Captured == 0 && tailer.Failed == 0 && !cancelled)
            {
                string logHint = File.Exists(logPath) ? $" See log: {logPath}" : string.Empty;
                int code = proc.HasExited ? proc.ExitCode : -1;
                throw new InvalidOperationException($"Standalone catalog player exited (code {code}) before producing screenshots.{logHint}");
            }
            normalExit = true;
        }
        finally
        {
            if (!normalExit && !proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); proc.WaitForExit(3000); } catch { }
            }
            TryDelete(cancelPath);
        }

        sw.Stop();
        bool wasCancelled = cancelled || tailer.CancelledByRunner;
        progress?.Report(new CatalogProgressUpdate(
            "done", tailer.Captured + tailer.Failed, totalExpected, null,
            wasCancelled
                ? $"Cancelled after {tailer.Captured} captured ({tailer.Failed} failed) in {sw.Elapsed.TotalSeconds:0.0}s."
                : $"Completed {tailer.Captured} of {totalExpected} captures ({tailer.Failed} failed) in {sw.Elapsed.TotalSeconds:0.0}s.",
            tailer.ModelsImported));

        return new CatalogRunSummary(
            Requested: totalExpected,
            Captured: tailer.Captured,
            Failed: tailer.Failed,
            Cancelled: wasCancelled,
            ModelsImported: tailer.ModelsImported,
            ElapsedMs: sw.ElapsedMilliseconds,
            LogPath: File.Exists(logPath) ? logPath : null);
    }

    /// <summary>
    /// Headlessly builds <c>TacSimCatalogRunner.exe</c> using Unity Editor <c>-batchmode -nographics</c>.
    /// Automatically imports TextMeshPro essential resources first when building in a fresh worktree.
    /// </summary>
    public static async Task<string> BuildPlayerAsync(
        string repoRoot,
        string? outputExePath = null,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            throw new InvalidOperationException($"Not a valid rustmush repository root: '{repoRoot}'.");

        if (UnityEditorCatalogRunner.IsUnityProjectLocked(repoRoot))
            throw new InvalidOperationException(
                "Unity Editor currently has this project open (Temp/UnityLockfile). " +
                "Close Unity Editor or run 'TacSim -> Utilities -> Build Standalone Catalog Player (Windows x64)' inside Unity.");

        string? editorExe = UnityEditorCatalogRunner.ResolveUnityEditorPath(repoRoot, out string? expectedVer);
        if (string.IsNullOrEmpty(editorExe))
            throw new FileNotFoundException(
                $"Unity Editor {expectedVer ?? string.Empty} not found. Install it in Unity Hub or set UNITY_EDITOR.");

        string unityProject = Path.Combine(Path.GetFullPath(repoRoot), "unity");
        string logsDir = Path.Combine(unityProject, "Logs");
        Directory.CreateDirectory(logsDir);

        string targetExe = string.IsNullOrWhiteSpace(outputExePath)
            ? GetDefaultPlayerPath(repoRoot)
            : Path.GetFullPath(outputExePath);

        // Step 1: Import TMP essential resources if missing in this checkout (mirrors release-unity-client.ps1)
        string tmpSettings = Path.Combine(unityProject, "Assets", "TextMesh Pro", "Resources", "TMP Settings.asset");
        if (!File.Exists(tmpSettings))
        {
            string tmpLog = Path.Combine(logsDir, "catalog-player-tmp-import.log");
            log?.Report("Importing Unity TextMeshPro essential resources (first-time worktree setup)...");
            int tmpExit = await RunUnityBatchAsync(
                editorExe,
                unityProject,
                repoRoot,
                executeMethod: "TacSim.Editor.TacSimStandaloneBuilder.ImportTextMeshProBatch",
                logPath: tmpLog,
                quitOnFinish: false,
                extraEnv: null,
                ct);
            if (tmpExit != 0 || !File.Exists(tmpSettings))
                throw new InvalidOperationException($"TextMeshPro import failed (exit {tmpExit}). See log: {tmpLog}");
        }

        // Step 2: Build dev Standalone Catalog Player headlessly
        string buildLog = Path.Combine(logsDir, "catalog-player-build.log");
        log?.Report($"Building standalone catalog player via Unity {expectedVer} (-batchmode -nographics) -> {targetExe}...");

        int buildExit = await RunUnityBatchAsync(
            editorExe,
            unityProject,
            repoRoot,
            executeMethod: "TacSim.Editor.TacSimStandaloneBuilder.BuildCatalogRunnerWindows64Batch",
            logPath: buildLog,
            quitOnFinish: true,
            extraEnv: new Dictionary<string, string>
            {
                ["TACSIM_CATALOG_PLAYER_OUT"] = targetExe
            },
            ct);

        if (buildExit != 0 || !File.Exists(targetExe))
            throw new InvalidOperationException($"Standalone catalog player build failed (exit {buildExit}). See log: {buildLog}");

        var info = ReadBuildInfo(targetExe);
        log?.Report($"Built {targetExe} ({(info?.ModelsImported == true ? "bought 3D models" : "graybox models")}, commit {info?.Commit ?? "?"}).");
        return targetExe;
    }

    private static async Task<int> RunUnityBatchAsync(
        string editorExe,
        string unityProject,
        string workingDir,
        string executeMethod,
        string logPath,
        bool quitOnFinish,
        Dictionary<string, string>? extraEnv,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = editorExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workingDir
        };
        psi.ArgumentList.Add("-batchmode");
        psi.ArgumentList.Add("-nographics");
        if (quitOnFinish) psi.ArgumentList.Add("-quit");
        psi.ArgumentList.Add("-projectPath");
        psi.ArgumentList.Add(unityProject);
        psi.ArgumentList.Add("-executeMethod");
        psi.ArgumentList.Add(executeMethod);
        psi.ArgumentList.Add("-logFile");
        psi.ArgumentList.Add(logPath);

        if (extraEnv != null)
        {
            foreach (var kv in extraEnv)
                psi.Environment[kv.Key] = kv.Value;
        }

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch Unity Editor at '{editorExe}'.");

        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            try { proc.WaitForExit(3000); } catch { }
            throw;
        }
        return proc.ExitCode;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
