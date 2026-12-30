using System.Diagnostics;

namespace TacSimShot.Catalog;

/// <summary>
/// Captures Web Client catalog screens (<c>docs/interface/screens.json</c>) via
/// <c>scripts/screens/web-studio.mjs</c> + <c>web/screens/take.mjs</c> in studio-streaming
/// mode (emitting <c>progress.jsonl</c> + per-screen Svelte <c>GameApp</c> <c>.state.json</c>).
/// Automatically falls back to the machine's installed Microsoft Edge (<c>msedge.exe</c>) when
/// Playwright's bundled Chromium is not installed.
/// </summary>
public sealed class WebCatalogRunner : IScreenCatalogRunner
{
    public string Id => "web-playwright";
    public string ClientId => "web";
    public string DisplayName => "Web Client (Playwright / Edge Headless)";

    public static string? FindEdgeExecutable()
    {
        foreach (string candidate in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe")
        })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public CatalogRunnerAvailability CheckAvailability(string repoRoot)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            return new CatalogRunnerAvailability(false, "Select a rustmush checkout containing docs/interface/screens.json.");

        string entryScript = Path.Combine(repoRoot, "scripts", "screens", "web-studio.mjs");
        if (!File.Exists(entryScript))
            return new CatalogRunnerAvailability(false, "Web catalog runner script (scripts/screens/web-studio.mjs) not found.");

        if (!IsNodeAvailable())
            return new CatalogRunnerAvailability(false, "'node' was not found on PATH.");

        string pwDir = Path.Combine(repoRoot, "web", "node_modules", "@playwright", "test");
        if (!Directory.Exists(pwDir))
            return new CatalogRunnerAvailability(false, "web/ packages not installed yet (run 'npm ci' inside web/).");

        string wasmFile = Path.Combine(repoRoot, "web", "src", "lib", "pixel", "mush_pixel.wasm");
        if (!File.Exists(wasmFile))
            return new CatalogRunnerAvailability(false, "web/ lacks mush_pixel.wasm (run 'npm run wasm' inside web/).");

        string? edge = FindEdgeExecutable();
        return new CatalogRunnerAvailability(
            Available: true,
            Summary: edge != null
                ? "Ready (Playwright + Edge headless fallback + Svelte state export)"
                : "Ready (Playwright Chromium + Svelte state export)",
            ExecutablePath: edge);
    }

    public async Task<CatalogRunSummary> RunAsync(
        CatalogRunRequest request,
        IProgress<CatalogProgressUpdate>? progress,
        Func<CatalogScreenCapturedEvent, Task> onScreenCaptured,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        Directory.CreateDirectory(request.StagingDirectory);

        string entryScript = Path.Combine(request.RepoRoot, "scripts", "screens", "web-studio.mjs");
        string progressPath = Path.Combine(request.StagingDirectory, "progress.jsonl");
        string cancelPath = Path.Combine(request.StagingDirectory, ".cancel");
        string logPath = Path.Combine(request.StagingDirectory, "web-catalog.log");

        TryDelete(progressPath);
        TryDelete(cancelPath);

        int totalExpected = request.Screens.Count * request.Sizes.Count;

        var psi = new ProcessStartInfo
        {
            FileName = "node",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetFullPath(request.RepoRoot)
        };
        psi.ArgumentList.Add(entryScript);
        psi.Environment["SCREENS_OUT"] = request.StagingDirectory;
        psi.Environment["SCREENS_IDS"] = string.Join(",", request.Screens.Select(s => s.Id));
        psi.Environment["SCREENS_SIZES"] = string.Join(",", request.Sizes.Select(s => s.ToString()));
        psi.Environment["SCREENS_STUDIO_STATE"] = "1";
        psi.Environment["SCREENS_CANCEL_FILE"] = cancelPath;

        // If Playwright's bundled Chromium isn't installed, automatically use local Microsoft Edge
        string? edgeExe = FindEdgeExecutable();
        if (!string.IsNullOrEmpty(edgeExe) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SCREENS_BROWSER_EXE")))
            psi.Environment["SCREENS_BROWSER_EXE"] = edgeExe;

        progress?.Report(new CatalogProgressUpdate(
            "starting", 0, totalExpected, null,
            $"Building Vite screens bundle & launching headless browser ({request.Screens.Count} screens × {request.Sizes.Count} size(s))..."));

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to launch 'node' for Web catalog capture.");

        var logLines = new List<string>();
        Task outTask = Task.Run(async () =>
        {
            while (await proc.StandardOutput.ReadLineAsync() is { } line)
                lock (logLines) logLines.Add(line);
        });
        Task errTask = Task.Run(async () =>
        {
            while (await proc.StandardError.ReadLineAsync() is { } line)
                lock (logLines) logLines.Add("[stderr] " + line);
        });

        var tailer = new CatalogProgressTailer(
            request.StagingDirectory,
            ClientId,
            DisplayName,
            totalExpected);

        bool cancelled = false;
        Stopwatch? cancelWatch = null;

        using var cancelReg = ct.Register(() =>
        {
            try { File.WriteAllText(cancelPath, "cancel"); } catch { }
        });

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
                        "Cancellation requested — finishing active browser tab..."));
                }

                if (proc.HasExited)
                {
                    await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
                    await tailer.DrainProgressLinesAsync(progress, onScreenCaptured).ConfigureAwait(false);
                    break;
                }

                if (cancelWatch != null && cancelWatch.Elapsed > TimeSpan.FromSeconds(20) && !proc.HasExited)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    break;
                }

                await Task.Delay(180, CancellationToken.None).ConfigureAwait(false);
            }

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
            try { await Task.WhenAll(outTask, errTask).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false); }
            catch (TimeoutException) { }
            lock (logLines) File.WriteAllLines(logPath, logLines);

            if (!tailer.SawDone && tailer.Captured == 0 && tailer.Failed == 0 && !cancelled)
            {
                int code = proc.HasExited ? proc.ExitCode : -1;
                throw new InvalidOperationException($"Web catalog runner exited (code {code}) before producing screenshots. See log: {logPath}");
            }
        }
        finally
        {
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); proc.WaitForExit(3000); } catch { }
            }
            TryDelete(cancelPath);
        }

        sw.Stop();
        bool wasCancelled = cancelled || tailer.CancelledByRunner;
        progress?.Report(new CatalogProgressUpdate(
            "done", tailer.Captured + tailer.Failed, totalExpected, null,
            $"Completed {tailer.Captured} of {totalExpected} web captures ({tailer.Failed} failed) in {sw.Elapsed.TotalSeconds:0.0}s.",
            true));

        return new CatalogRunSummary(totalExpected, tailer.Captured, tailer.Failed, wasCancelled, ModelsImported: true, sw.ElapsedMilliseconds, logPath);
    }

    private static bool IsNodeAvailable()
    {
        try
        {
            var psi = new ProcessStartInfo("node", "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            p.WaitForExit(3000);
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
