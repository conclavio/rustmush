using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace TacSimShot.Catalog;

/// <summary>
/// Runs Unity's fixture-backed <c>TacSim.Tests.ScreenRun</c> against <c>RecordedPortServer</c>
/// with <c>SCREENS_STUDIO_STATE=1</c>, streaming each captured PNG + rich <c>.state.json</c>
/// back to Studio in real time. Automatically uses live IPC if Unity Editor already holds
/// <c>Temp/UnityLockfile</c>, or launches <c>Unity.exe</c> directly when closed.
/// </summary>
public sealed class UnityEditorCatalogRunner : IScreenCatalogRunner
{
    public string Id => "unity-editor";
    public string ClientId => "unity";
    public string DisplayName => "Unity Editor (Fixture Catalog)";

    public static string? ResolveUnityEditorPath(string repoRoot, out string? expectedVersion)
    {
        expectedVersion = ScreenCatalog.ReadUnityEditorVersion(repoRoot);
        string? envPath = Environment.GetEnvironmentVariable("UNITY_EDITOR");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        if (!string.IsNullOrWhiteSpace(expectedVersion))
        {
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string candidate = Path.Combine(progFiles, "Unity", "Hub", "Editor", expectedVersion, "Editor", "Unity.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public static bool IsUnityProjectLocked(string repoRoot)
    {
        string lockPath = Path.Combine(repoRoot, "unity", "Temp", "UnityLockfile");
        if (!File.Exists(lockPath)) return false;
        try
        {
            using var fs = File.Open(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch
        {
            return true;
        }
    }

    public CatalogRunnerAvailability CheckAvailability(string repoRoot)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            return new CatalogRunnerAvailability(false, "Select a rustmush checkout containing docs/interface/screens.json.");

        string unityProject = Path.Combine(repoRoot, "unity");
        if (!Directory.Exists(unityProject))
            return new CatalogRunnerAvailability(false, $"Unity project folder not found at '{unityProject}'.");

        bool locked = IsUnityProjectLocked(repoRoot);
        string? editorExe = ResolveUnityEditorPath(repoRoot, out string? version);

        if (locked)
        {
            return new CatalogRunnerAvailability(
                Available: true,
                Summary: $"Unity {version ?? "Editor"} is open — will trigger live via IPC",
                UsesOpenEditor: true,
                ExecutablePath: editorExe);
        }

        if (string.IsNullOrEmpty(editorExe))
        {
            string v = version ?? "(unknown)";
            return new CatalogRunnerAvailability(
                Available: false,
                Summary: $"Unity {v} not found in Unity Hub (set UNITY_EDITOR env var if installed elsewhere).");
        }

        return new CatalogRunnerAvailability(
            Available: true,
            Summary: $"Unity {version ?? "Editor"} ready (launches Editor window while capturing)",
            UsesOpenEditor: false,
            ExecutablePath: editorExe);
    }

    public async Task<CatalogRunSummary> RunAsync(
        CatalogRunRequest request,
        IProgress<CatalogProgressUpdate>? progress,
        Func<CatalogScreenCapturedEvent, Task> onScreenCaptured,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        Directory.CreateDirectory(request.StagingDirectory);

        string unityProject = Path.Combine(request.RepoRoot, "unity");
        string progressPath = Path.Combine(request.StagingDirectory, "progress.jsonl");
        string indexPath = Path.Combine(request.StagingDirectory, "index.json");
        string cancelPath = Path.Combine(request.StagingDirectory, ".cancel");
        string logPath = Path.Combine(request.StagingDirectory, "editor.log");

        TryDelete(progressPath);
        TryDelete(indexPath);
        TryDelete(cancelPath);

        int totalExpected = request.Screens.Count * request.Sizes.Count;
        string idsCsv = string.Join(",", request.Screens.Select(s => s.Id));
        string sizesCsv = string.Join(",", request.Sizes.Select(s => s.ToString()));

        bool openEditorMode = request.PreferOpenEditor && IsUnityProjectLocked(request.RepoRoot);
        Process? editorProc = null;

        if (openEditorMode)
        {
            string triggerPath = Path.Combine(unityProject, "Temp", "tacsim-studio-request.json");
            var payload = new
            {
                outDir = request.StagingDirectory,
                ids = request.Screens.Select(s => s.Id).ToArray(),
                sizes = request.Sizes.Select(s => s.ToString()).ToArray(),
                studioState = true,
                cancelFile = cancelPath
            };
            File.WriteAllText(triggerPath, JsonSerializer.Serialize(payload), new UTF8Encoding(false));
            progress?.Report(new CatalogProgressUpdate(
                "starting", 0, totalExpected, null,
                "Sent capture job to open Unity Editor (waiting for Play Mode to start)..."));
        }
        else
        {
            string? editorExe = ResolveUnityEditorPath(request.RepoRoot, out string? version);
            if (string.IsNullOrEmpty(editorExe))
                throw new InvalidOperationException(
                    $"Unity Editor {version ?? string.Empty} not found. Install it in Unity Hub or set UNITY_EDITOR.");

            var psi = new ProcessStartInfo
            {
                FileName = editorExe,
                UseShellExecute = false,
                CreateNoWindow = false,
                WorkingDirectory = request.RepoRoot
            };
            psi.ArgumentList.Add("-projectPath");
            psi.ArgumentList.Add(unityProject);
            psi.ArgumentList.Add("-executeMethod");
            psi.ArgumentList.Add("TacSim.Tests.ScreenRun.TakeFromCli");
            psi.ArgumentList.Add("-logFile");
            psi.ArgumentList.Add(logPath);

            psi.Environment["SCREENS_OUT"] = request.StagingDirectory;
            psi.Environment["SCREENS_IDS"] = idsCsv;
            psi.Environment["SCREENS_SIZES"] = sizesCsv;
            psi.Environment["SCREENS_STUDIO_STATE"] = "1";
            psi.Environment["SCREENS_CANCEL_FILE"] = cancelPath;

            progress?.Report(new CatalogProgressUpdate(
                "starting", 0, totalExpected, null,
                $"Launching Unity {version} ({request.Screens.Count} screens × {request.Sizes.Count} size(s))..."));

            editorProc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to launch Unity Editor at '{editorExe}'.");
        }

        bool cancelled = false;
        var tailer = new CatalogProgressTailer(
            request.StagingDirectory,
            ClientId,
            DisplayName,
            totalExpected,
            ScreenCatalog.ReadUnityEditorVersion(request.RepoRoot));

        using var cancelReg = ct.Register(() =>
        {
            try { File.WriteAllText(cancelPath, "cancel"); } catch { }
        });

        bool normalExit = false;
        try
        {
            var openEditorStartWatch = Stopwatch.StartNew();
            Stopwatch? cancelWatch = null;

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

                if (editorProc != null)
                {
                    if (editorProc.HasExited)
                    {
                        await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
                        await tailer.DrainProgressLinesAsync(progress, onScreenCaptured).ConfigureAwait(false);
                        break;
                    }
                    if (cancelWatch != null && cancelWatch.Elapsed > TimeSpan.FromSeconds(45) && !editorProc.HasExited)
                    {
                        try { editorProc.Kill(entireProcessTree: true); } catch { }
                        break;
                    }
                }
                else
                {
                    // Open-Editor IPC mode: allow cancellation, detect closed Editor, or timeout before start
                    string triggerPath = Path.Combine(unityProject, "Temp", "tacsim-studio-request.json");
                    if (cancelled && (!tailer.SawStarted || (cancelWatch != null && cancelWatch.Elapsed > TimeSpan.FromSeconds(15))))
                    {
                        TryDelete(triggerPath);
                        break;
                    }
                    if (tailer.SawStarted && !IsUnityProjectLocked(request.RepoRoot))
                    {
                        await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
                        await tailer.DrainProgressLinesAsync(progress, onScreenCaptured).ConfigureAwait(false);
                        break;
                    }
                    if (!tailer.SawStarted && openEditorStartWatch.Elapsed > TimeSpan.FromSeconds(30))
                    {
                        bool stillPending = File.Exists(triggerPath);
                        TryDelete(triggerPath);
                        throw new TimeoutException(stillPending
                            ? "The open Unity Editor did not pick up the catalog request within 30s. Focus the Unity Editor window (or ensure it has compiled the latest scripts) and try again, or close Unity so Studio can launch it."
                            : "Unity Editor accepted the request but did not enter Play Mode within 30s. Check the Unity Console for compile errors.");
                    }
                }

                await Task.Delay(220, CancellationToken.None).ConfigureAwait(false);
            }

            // Wait boundedly for spawned Unity Editor to exit cleanly so editor.log & UnityLockfile are released
            if (editorProc != null && !editorProc.HasExited)
            {
                using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try { await editorProc.WaitForExitAsync(exitCts.Token).ConfigureAwait(false); }
                catch { }
                if (!editorProc.HasExited)
                {
                    try { editorProc.Kill(entireProcessTree: true); editorProc.WaitForExit(3000); } catch { }
                }
            }

            await tailer.DrainFallbackIndexAsync(onScreenCaptured).ConfigureAwait(false);

            if (!tailer.SawDone && tailer.Captured == 0 && tailer.Failed == 0 && !cancelled)
            {
                string logHint = File.Exists(logPath) ? $" See log: {logPath}" : string.Empty;
                throw new InvalidOperationException($"Unity Editor exited before producing any screenshots.{logHint}");
            }
            normalExit = true;
        }
        finally
        {
            if (editorProc != null)
            {
                if (!normalExit && !editorProc.HasExited)
                {
                    try { editorProc.Kill(entireProcessTree: true); editorProc.WaitForExit(3000); } catch { }
                }
                editorProc.Dispose();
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

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
