using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace TacSimShot.Catalog;

public sealed record WorkspaceBuildStatus(
    bool AssetsImported,
    string AssetsSummary,
    string? ServerExePath,
    DateTime? ServerBuiltUtc,
    string? UnityClientExePath,
    DateTime? UnityClientBuiltUtc,
    string? CatalogPlayerExePath,
    StandalonePlayerBuildInfo? CatalogPlayerInfo);

public sealed record WorkspaceBuildPlan(
    string RepoRoot,
    bool ImportUnityAssets = false,
    string? AssetVaultPath = null,
    bool BuildRustServer = true,
    bool ReleaseServer = true,
    bool BuildUnityClient = true,
    bool BuildCatalogPlayer = true,
    string? CustomCatalogPlayerPath = null,
    bool AllowGraybox = false);

/// <summary>
/// Worktree build &amp; asset-import utilities for TacSim Shot Studio:
/// 1. Imports commercial Unity 3D packs (models, textures, URP shaders) into the active worktree
///    via <c>TacSim.Editor.AssetPackImporter.ImportAllBatch</c>.
/// 2. Compiles the Rust game server (<c>cargo build -p mushd</c>), Unity standalone game client
///    (<c>RustMUSH_TacSim.exe</c>), and Option 2 standalone catalog player (<c>TacSimCatalogRunner.exe</c>).
/// </summary>
public static class WorkspaceBuildTools
{
    // Actual directory names extracted under unity/Assets/ by AssetPackImporter.cs
    private static readonly string[] ExpectedAssetPackMarkers =
    [
        "Ida Faber",
        "IdaFaber",
        "Heavy Station Kit",
        "VattalusAssets",
        "Freighters",
        "Shipyards",
        "MiningOperation",
        "SF_Icons"
    ];

    // Core packs required for non-graybox standalone builds (mirrors TacSimStandaloneBuilder.cs)
    private static readonly string[] RequiredAssetPackMarkers =
    [
        "Ida Faber",
        "Heavy Station Kit"
    ];

    public static string DefaultAssetVaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "3d_assets");

    public static string? ResolveAssetVaultPath(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && Directory.Exists(configuredPath))
            return Path.GetFullPath(configuredPath);

        string? envVault = Environment.GetEnvironmentVariable("TACSIM_3D_ASSETS");
        if (!string.IsNullOrWhiteSpace(envVault) && Directory.Exists(envVault))
            return Path.GetFullPath(envVault);

        // Prefer user's standard ~/3d_assets vault (e.g. C:\Users\<user>\3d_assets)
        try
        {
            string userDefault = DefaultAssetVaultPath;
            if (!string.IsNullOrWhiteSpace(userDefault) && Directory.Exists(userDefault))
                return Path.GetFullPath(userDefault);
        }
        catch { }

        // Check Unity EditorPrefs saved vault path in HKCU
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Unity Technologies\Unity Editor 5.x");
            if (key != null)
            {
                foreach (string name in key.GetValueNames())
                {
                    if (!name.StartsWith("TacSim.AssetVaultRoot", StringComparison.OrdinalIgnoreCase))
                        continue;
                    object? raw = key.GetValue(name);
                    string? path = raw switch
                    {
                        byte[] bytes => Encoding.UTF8.GetString(bytes).TrimEnd('\0'),
                        string s => s,
                        _ => null
                    };
                    if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                        return Path.GetFullPath(path);
                }
            }
        }
        catch { }

        // Check standard Unity Asset Store cache (%APPDATA%\Unity\Asset Store-5.x)
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string assetStore = Path.Combine(appData, "Unity", "Asset Store-5.x");
            if (Directory.Exists(assetStore) &&
                (Directory.Exists(Path.Combine(assetStore, "Ida Faber")) ||
                 Directory.Exists(Path.Combine(assetStore, "DOTTEAM"))))
            {
                return assetStore;
            }
        }
        catch { }

        return null;
    }

    public static bool AreUnityAssetsImported(string repoRoot, out List<string> detectedPacks)
    {
        detectedPacks = new List<string>();
        if (string.IsNullOrWhiteSpace(repoRoot)) return false;

        string assetsDir = Path.Combine(Path.GetFullPath(repoRoot), "unity", "Assets");
        if (!Directory.Exists(assetsDir)) return false;

        foreach (string marker in ExpectedAssetPackMarkers)
        {
            if (Directory.Exists(Path.Combine(assetsDir, marker)))
                detectedPacks.Add(marker);
        }

        return RequiredAssetPackMarkers.All(req => Directory.Exists(Path.Combine(assetsDir, req)));
    }

    public static string GetServerExePath(string repoRoot, bool release = true) =>
        Path.Combine(Path.GetFullPath(repoRoot), "target", release ? "release" : "debug", "mushd.exe");

    public static string GetUnityClientExePath(string repoRoot) =>
        Path.Combine(Path.GetFullPath(repoRoot), "unity", "Builds", "Windows64", "RustMUSH_TacSim.exe");

    /// <summary>
    /// Returns the actual build timestamp of a Unity Windows standalone player.
    /// Unity copies the prebuilt engine stub (<c>UnityPlayer.exe</c>) when writing the player
    /// <c>.exe</c> (preserving the Unity install date), whereas compiled game assemblies and data
    /// files under <c>&lt;Name&gt;_Data</c> carry the real build timestamp.
    /// </summary>
    public static DateTime GetUnityClientBuiltUtc(string exePath)
    {
        DateTime newest = File.GetLastWriteTimeUtc(exePath);
        string? dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(dir)) return newest;

        string dataDir = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(exePath)}_Data");
        if (!Directory.Exists(dataDir)) return newest;

        string[] buildArtifacts =
        [
            Path.Combine(dataDir, "Managed", "Assembly-CSharp.dll"),
            Path.Combine(dataDir, "globalgamemanagers"),
            Path.Combine(dataDir, "sharedassets0.assets"),
            Path.Combine(dataDir, "resources.assets"),
            Path.Combine(dataDir, "boot.config")
        ];
        foreach (string artifact in buildArtifacts)
        {
            if (File.Exists(artifact))
            {
                DateTime ts = File.GetLastWriteTimeUtc(artifact);
                if (ts > newest) newest = ts;
            }
        }
        return newest;
    }

    public static WorkspaceBuildStatus InspectStatus(string repoRoot, string? customCatalogPlayerPath = null)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
        {
            return new WorkspaceBuildStatus(
                AssetsImported: false,
                AssetsSummary: "Select a valid rustmush repository root",
                ServerExePath: null,
                ServerBuiltUtc: null,
                UnityClientExePath: null,
                UnityClientBuiltUtc: null,
                CatalogPlayerExePath: null,
                CatalogPlayerInfo: null);
        }

        bool assetsImported = AreUnityAssetsImported(repoRoot, out var packs);
        string assetsSummary = assetsImported
            ? $"Imported ({string.Join(", ", packs)})"
            : "Graybox only — click Import Unity Assets to unpack models, textures & URP shaders";

        string relServer = GetServerExePath(repoRoot, release: true);
        string dbgServer = GetServerExePath(repoRoot, release: false);
        string? serverPath = File.Exists(relServer) ? relServer : (File.Exists(dbgServer) ? dbgServer : null);
        DateTime? serverBuilt = serverPath != null ? File.GetLastWriteTimeUtc(serverPath) : null;

        string clientCandidate = GetUnityClientExePath(repoRoot);
        string? clientPath = File.Exists(clientCandidate) ? clientCandidate : null;
        DateTime? clientBuilt = clientPath != null ? GetUnityClientBuiltUtc(clientPath) : null;

        var standaloneRunner = new UnityStandaloneCatalogRunner(customCatalogPlayerPath);
        string? catPath = standaloneRunner.ResolvePlayerExePath(repoRoot);
        var catInfo = catPath != null ? UnityStandaloneCatalogRunner.ReadBuildInfo(catPath) : null;

        return new WorkspaceBuildStatus(
            AssetsImported: assetsImported,
            AssetsSummary: assetsSummary,
            ServerExePath: serverPath,
            ServerBuiltUtc: serverBuilt,
            UnityClientExePath: clientPath,
            UnityClientBuiltUtc: clientBuilt,
            CatalogPlayerExePath: catPath,
            CatalogPlayerInfo: catInfo);
    }

    public static async Task ImportUnityAssetsAsync(
        string repoRoot,
        string assetVaultPath,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            throw new InvalidOperationException($"Invalid rustmush repository root: '{repoRoot}'.");
        if (string.IsNullOrWhiteSpace(assetVaultPath) || !Directory.Exists(assetVaultPath))
            throw new DirectoryNotFoundException($"3D asset vault folder not found: '{assetVaultPath}'.");
        if (UnityEditorCatalogRunner.IsUnityProjectLocked(repoRoot))
            throw new InvalidOperationException(
                "Unity Editor currently has this project open (Temp/UnityLockfile). " +
                "Close Unity Editor or run 'TacSim -> 1. Import Vertical Slice Assets' inside Unity.");

        string? editorExe = UnityEditorCatalogRunner.ResolveUnityEditorPath(repoRoot, out string? version);
        if (string.IsNullOrEmpty(editorExe))
            throw new FileNotFoundException($"Unity Editor {version ?? string.Empty} not found. Set UNITY_EDITOR if installed elsewhere.");

        string unityProject = Path.Combine(Path.GetFullPath(repoRoot), "unity");
        string logsDir = Path.Combine(unityProject, "Logs");
        Directory.CreateDirectory(logsDir);
        string logPath = Path.Combine(logsDir, "studio-asset-import.log");

        var sw = Stopwatch.StartNew();
        log?.Report($"Importing Unity 3D packs from '{assetVaultPath}' via Unity {version} (AssetPackImporter.ImportAllBatch)...");
        log?.Report($"Log: {logPath}");

        int exit = await RunUnityHeadlessAsync(
            editorExe,
            unityProject,
            repoRoot,
            executeMethod: "TacSim.Editor.AssetPackImporter.ImportAllBatch",
            logPath: logPath,
            quitOnFinish: true,
            extraEnv: new Dictionary<string, string>
            {
                ["TACSIM_3D_ASSETS"] = Path.GetFullPath(assetVaultPath)
            },
            log: log,
            ct: ct);

        sw.Stop();
        if (exit != 0)
            throw new InvalidOperationException($"Unity asset import failed (exit {exit}) after {sw.Elapsed.TotalSeconds:0.0}s. See log: {logPath}");

        bool imported = AreUnityAssetsImported(repoRoot, out var packs);
        if (!imported)
            throw new InvalidOperationException(
                $"Unity exited 0, but required 3D asset packs ({string.Join(", ", RequiredAssetPackMarkers)}) were not found under unity/Assets/. Check vault path '{assetVaultPath}' and log: {logPath}");
        log?.Report($"Asset import complete in {sw.Elapsed.TotalSeconds:0.0}s ({string.Join(", ", packs)}).");
    }

    public static async Task<string> BuildServerAsync(
        string repoRoot,
        bool release = true,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            throw new InvalidOperationException($"Invalid rustmush repository root: '{repoRoot}'.");

        var sw = Stopwatch.StartNew();
        string profileArg = release ? "--release " : string.Empty;
        log?.Report($"Running: cargo build {profileArg}-p mushd (in {repoRoot})...");

        var psi = new ProcessStartInfo
        {
            FileName = "cargo",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetFullPath(repoRoot)
        };
        psi.ArgumentList.Add("build");
        if (release) psi.ArgumentList.Add("--release");
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add("mushd");

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start 'cargo'. Is Rust installed and on PATH?");

        Task outTask = PumpLinesAsync(proc.StandardOutput, line => log?.Report($"[cargo] {line}"), ct);
        Task errTask = PumpLinesAsync(proc.StandardError, line => log?.Report($"[cargo] {line}"), ct);
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(outTask, errTask).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            try { proc.WaitForExit(3000); } catch { }
            throw;
        }
        catch (TimeoutException)
        {
            // Ignore trailing pipe drain timeout after process already exited
        }

        sw.Stop();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"cargo build -p mushd failed (exit {proc.ExitCode}) after {sw.Elapsed.TotalSeconds:0.0}s.");

        string exePath = GetServerExePath(repoRoot, release);
        log?.Report($"Rust server built in {sw.Elapsed.TotalSeconds:0.0}s -> {exePath}");
        return exePath;
    }

    public static async Task<string> BuildUnityClientAsync(
        string repoRoot,
        bool allowGraybox = false,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            throw new InvalidOperationException($"Invalid rustmush repository root: '{repoRoot}'.");
        if (UnityEditorCatalogRunner.IsUnityProjectLocked(repoRoot))
            throw new InvalidOperationException(
                "Unity Editor currently has this project open (Temp/UnityLockfile). " +
                "Close Unity Editor or run 'TacSim -> 3. Build Standalone Player (Windows x64)' inside Unity.");

        string? editorExe = UnityEditorCatalogRunner.ResolveUnityEditorPath(repoRoot, out string? version);
        if (string.IsNullOrEmpty(editorExe))
            throw new FileNotFoundException($"Unity Editor {version ?? string.Empty} not found.");

        string unityProject = Path.Combine(Path.GetFullPath(repoRoot), "unity");
        string logsDir = Path.Combine(unityProject, "Logs");
        Directory.CreateDirectory(logsDir);

        // Ensure TextMeshPro resources are imported first
        string tmpSettings = Path.Combine(unityProject, "Assets", "TextMesh Pro", "Resources", "TMP Settings.asset");
        if (!File.Exists(tmpSettings))
        {
            string tmpLog = Path.Combine(logsDir, "studio-client-tmp-import.log");
            log?.Report("Importing TextMeshPro essential resources...");
            int tmpExit = await RunUnityHeadlessAsync(
                editorExe, unityProject, repoRoot,
                "TacSim.Editor.TacSimStandaloneBuilder.ImportTextMeshProBatch",
                tmpLog, quitOnFinish: false, extraEnv: null, log: log, ct: ct);
            if (tmpExit != 0 || !File.Exists(tmpSettings))
                throw new InvalidOperationException($"TextMeshPro import failed (exit {tmpExit}). See log: {tmpLog}");
        }

        string outExe = GetUnityClientExePath(repoRoot);
        string buildLog = Path.Combine(logsDir, "studio-client-build.log");
        var sw = Stopwatch.StartNew();
        log?.Report($"Building Unity standalone game client via Unity {version} -> {outExe}...");
        log?.Report($"Log: {buildLog}");

        var env = new Dictionary<string, string>
        {
            ["TACSIM_BUILD_OUTPUT"] = outExe
        };
        if (allowGraybox)
            env["TACSIM_ALLOW_GRAYBOX"] = "1";

        int exit = await RunUnityHeadlessAsync(
            editorExe, unityProject, repoRoot,
            "TacSim.Editor.TacSimStandaloneBuilder.BuildWindows64Batch",
            buildLog, quitOnFinish: true, extraEnv: env, log: log, ct: ct);

        sw.Stop();
        if (exit != 0 || !File.Exists(outExe))
            throw new InvalidOperationException($"Unity client build failed (exit {exit}) after {sw.Elapsed.TotalSeconds:0.0}s. See log: {buildLog}");

        log?.Report($"Unity standalone game client built in {sw.Elapsed.TotalSeconds:0.0}s -> {outExe}");
        return outExe;
    }

    public static async Task RunBuildPlanAsync(
        WorkspaceBuildPlan plan,
        IProgress<string>? log = null,
        CancellationToken ct = default)
    {
        var totalSw = Stopwatch.StartNew();

        if (plan.ImportUnityAssets)
        {
            string? vault = ResolveAssetVaultPath(plan.AssetVaultPath);
            if (string.IsNullOrEmpty(vault))
                throw new DirectoryNotFoundException("Select your local 3D asset vault folder (e.g. %APPDATA%\\Unity\\Asset Store-5.x) before importing assets.");
            await ImportUnityAssetsAsync(plan.RepoRoot, vault, log, ct);
        }

        if (plan.BuildRustServer)
            await BuildServerAsync(plan.RepoRoot, plan.ReleaseServer, log, ct);

        if (plan.BuildUnityClient)
            await BuildUnityClientAsync(plan.RepoRoot, plan.AllowGraybox, log, ct);

        if (plan.BuildCatalogPlayer)
            await UnityStandaloneCatalogRunner.BuildPlayerAsync(plan.RepoRoot, plan.CustomCatalogPlayerPath, log, ct);

        totalSw.Stop();
        log?.Report($"All selected build tasks finished in {totalSw.Elapsed.TotalSeconds:0.0}s.");
    }

    internal static async Task<int> RunUnityHeadlessAsync(
        string editorExe,
        string unityProject,
        string workingDir,
        string executeMethod,
        string logPath,
        bool quitOnFinish,
        Dictionary<string, string>? extraEnv,
        IProgress<string>? log,
        CancellationToken ct)
    {
        // Clear any stale log file so live tailing only streams lines from this invocation
        try { if (File.Exists(logPath)) File.Delete(logPath); } catch { }

        var psi = new ProcessStartInfo
        {
            FileName = editorExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetFullPath(workingDir)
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

        using var tailStop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task tailTask = log != null
            ? TailLogFileAsync(logPath, line => log.Report($"[unity] {line}"), tailStop.Token)
            : Task.CompletedTask;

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
        finally
        {
            try { tailStop.Cancel(); } catch { }
            try { await tailTask.WaitAsync(TimeSpan.FromSeconds(3), CancellationToken.None).ConfigureAwait(false); }
            catch { }
        }
        return proc.ExitCode;
    }

    /// <summary>
    /// Continuously tails a growing log file (such as Unity's <c>-logFile</c>) with shared read/write
    /// access until <paramref name="stopToken"/> is signaled, performing one final drain pass so
    /// trailing lines written right before process exit are never dropped.
    /// </summary>
    public static async Task TailLogFileAsync(
        string logPath,
        Action<string> onLine,
        CancellationToken stopToken,
        int pollIntervalMs = 200)
    {
        long offset = 0;
        var pending = new StringBuilder();

        void Drain(bool flushPartial)
        {
            if (!File.Exists(logPath)) return;
            try
            {
                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length < offset)
                {
                    offset = 0;
                    pending.Clear();
                }
                if (fs.Length == offset && !flushPartial)
                    return;

                fs.Seek(offset, SeekOrigin.Begin);
                using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: offset == 0, bufferSize: 8192, leaveOpen: true);
                string chunk = sr.ReadToEnd();
                offset = fs.Position;

                if (!string.IsNullOrEmpty(chunk))
                {
                    pending.Append(chunk);
                    int start = 0;
                    for (int i = 0; i < pending.Length; i++)
                    {
                        if (pending[i] == '\n')
                        {
                            int len = i - start;
                            if (len > 0 && pending[i - 1] == '\r') len--;
                            if (len > 0)
                            {
                                string line = pending.ToString(start, len);
                                if (!string.IsNullOrWhiteSpace(line))
                                    onLine(line);
                            }
                            start = i + 1;
                        }
                    }
                    if (start > 0)
                        pending.Remove(0, start);
                }

                if (flushPartial && pending.Length > 0)
                {
                    string tail = pending.ToString().TrimEnd('\r', '\n');
                    pending.Clear();
                    if (!string.IsNullOrWhiteSpace(tail))
                        onLine(tail);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Transient lock while Unity creates/rotates the log; retry on next poll
            }
        }

        while (!stopToken.IsCancellationRequested)
        {
            Drain(flushPartial: false);
            try { await Task.Delay(pollIntervalMs, stopToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }

        // Final drain after process exit so last lines are always visible
        Drain(flushPartial: true);
    }

    private static async Task PumpLinesAsync(StreamReader reader, Action<string> onLine, CancellationToken ct)
    {
        try
        {
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    onLine(line);
            }
        }
        catch (OperationCanceledException) { }
    }
}
