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

        int captured = 0;
        int failed = 0;
        bool cancelled = false;
        bool modelsImported = false;
        string? unityVersion = ScreenCatalog.ReadUnityEditorVersion(request.RepoRoot);
        bool sawStarted = false;
        bool sawDone = false;
        long readOffset = 0;
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var cancelReg = ct.Register(() =>
        {
            try { File.WriteAllText(cancelPath, "cancel"); } catch { }
        });

        try
        {
            var openEditorStartWatch = Stopwatch.StartNew();

            while (!sawDone)
            {
                await DrainProgressLinesAsync();
                if (sawDone) break;

                if (ct.IsCancellationRequested && !cancelled)
                {
                    cancelled = true;
                    progress?.Report(new CatalogProgressUpdate(
                        "running", captured + failed, totalExpected, null,
                        "Cancellation requested — waiting for current screen to finish..."));
                }

                if (editorProc != null)
                {
                    if (editorProc.HasExited)
                    {
                        await Task.Delay(250, CancellationToken.None);
                        await DrainProgressLinesAsync();
                        break;
                    }
                    if (cancelled && openEditorStartWatch.Elapsed > TimeSpan.FromSeconds(45) && !editorProc.HasExited)
                    {
                        try { editorProc.Kill(entireProcessTree: true); } catch { }
                        break;
                    }
                }
                else
                {
                    // Open-Editor IPC mode: detect if Editor didn't pick up the trigger
                    if (!sawStarted && openEditorStartWatch.Elapsed > TimeSpan.FromSeconds(30))
                    {
                        string triggerPath = Path.Combine(unityProject, "Temp", "tacsim-studio-request.json");
                        bool stillPending = File.Exists(triggerPath);
                        TryDelete(triggerPath);
                        throw new TimeoutException(stillPending
                            ? "The open Unity Editor did not pick up the catalog request within 30s. Focus the Unity Editor window (or ensure it has compiled the latest scripts) and try again, or close Unity so Studio can launch it."
                            : "Unity Editor accepted the request but did not enter Play Mode within 30s. Check the Unity Console for compile errors.");
                    }
                }

                await Task.Delay(220, CancellationToken.None);
            }

            // Fallback: if runner produced index.json without emitting a screen line (e.g. older script),
            // ingest any rows not already processed via progress.jsonl.
            if (File.Exists(indexPath))
                await DrainFallbackIndexAsync();

            if (!sawDone && captured == 0 && failed == 0 && !cancelled)
            {
                string logHint = File.Exists(logPath) ? $" See log: {logPath}" : string.Empty;
                throw new InvalidOperationException($"Unity Editor exited before producing any screenshots.{logHint}");
            }
        }
        finally
        {
            editorProc?.Dispose();
            TryDelete(cancelPath);
        }

        sw.Stop();
        progress?.Report(new CatalogProgressUpdate(
            "done", captured + failed, totalExpected, null,
            cancelled
                ? $"Cancelled after {captured} captured ({failed} failed) in {sw.Elapsed.TotalSeconds:0.0}s."
                : $"Completed {captured} of {totalExpected} captures ({failed} failed) in {sw.Elapsed.TotalSeconds:0.0}s.",
            modelsImported));

        return new CatalogRunSummary(
            Requested: totalExpected,
            Captured: captured,
            Failed: failed,
            Cancelled: cancelled,
            ModelsImported: modelsImported,
            ElapsedMs: sw.ElapsedMilliseconds,
            LogPath: File.Exists(logPath) ? logPath : null);

        async Task DrainProgressLinesAsync()
        {
            if (!File.Exists(progressPath)) return;

            var lines = new List<string>();
            try
            {
                using var fs = new FileStream(progressPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (readOffset >= fs.Length) return;
                fs.Seek(readOffset, SeekOrigin.Begin);
                using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                string? rawRemainder = sr.ReadToEnd();
                int lastNl = rawRemainder.LastIndexOf('\n');
                if (lastNl < 0) return;

                string completeChunk = rawRemainder[..(lastNl + 1)];
                readOffset += Encoding.UTF8.GetByteCount(completeChunk);
                foreach (string line in completeChunk.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length > 0) lines.Add(trimmed);
                }
            }
            catch
            {
                return;
            }

            foreach (string line in lines)
            {
                JsonDocument? doc = null;
                try { doc = JsonDocument.Parse(line); }
                catch { continue; }

                using (doc)
                {
                    var root = doc.RootElement;
                    string ev = root.TryGetProperty("event", out var evEl) ? evEl.GetString() ?? string.Empty : string.Empty;
                    if (ev == "started")
                    {
                        sawStarted = true;
                        modelsImported = root.TryGetProperty("models", out var mEl) && mEl.ValueKind == JsonValueKind.True;
                        if (root.TryGetProperty("unityVersion", out var uvEl) && !string.IsNullOrWhiteSpace(uvEl.GetString()))
                            unityVersion = uvEl.GetString();
                        string assetNote = modelsImported ? "bought 3D models loaded" : "graybox models";
                        progress?.Report(new CatalogProgressUpdate(
                            "running", 0, totalExpected, null,
                            $"Unity Play Mode running ({assetNote})...", modelsImported));
                    }
                    else if (ev == "screen")
                    {
                        sawStarted = true;
                        string id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                        int w = root.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 1920;
                        int h = root.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 1080;
                        int idx = root.TryGetProperty("index", out var idxEl) ? idxEl.GetInt32() : captured + failed + 1;
                        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                        string? file = root.TryGetProperty("file", out var fEl) ? fEl.GetString() : null;
                        string? stateFile = root.TryGetProperty("stateFile", out var sfEl) && sfEl.ValueKind == JsonValueKind.String ? sfEl.GetString() : null;
                        string? why = root.TryGetProperty("why", out var whyEl) ? whyEl.GetString() : null;

                        string dedupeKey = $"{id}@{w}x{h}";
                        if (!seenKeys.Add(dedupeKey)) continue;

                        if (ok) captured++; else failed++;

                        var evt = new CatalogScreenCapturedEvent(
                            ScreenId: id,
                            Width: w,
                            Height: h,
                            Ok: ok,
                            PngPath: !string.IsNullOrEmpty(file) ? Path.Combine(request.StagingDirectory, file) : null,
                            StateJsonPath: !string.IsNullOrEmpty(stateFile) ? Path.Combine(request.StagingDirectory, stateFile) : null,
                            Error: why,
                            Index: idx,
                            Total: totalExpected,
                            ClientId: ClientId,
                            RunnerName: DisplayName,
                            ModelsImported: modelsImported,
                            UnityVersion: unityVersion);

                        progress?.Report(new CatalogProgressUpdate(
                            "ingesting", captured + failed, totalExpected, id,
                            ok ? $"Captured {id} ({w}×{h})" : $"Failed {id} ({w}×{h}): {why}",
                            modelsImported));

                        await onScreenCaptured(evt);
                    }
                    else if (ev == "done")
                    {
                        sawDone = true;
                        if (root.TryGetProperty("cancelled", out var cEl) && cEl.ValueKind == JsonValueKind.True)
                            cancelled = true;
                    }
                }
            }
        }

        async Task DrainFallbackIndexAsync()
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(indexPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("models", out var mEl))
                    modelsImported = mEl.ValueKind == JsonValueKind.True;
                if (!root.TryGetProperty("pictures", out var pics) || pics.ValueKind != JsonValueKind.Array)
                    return;

                foreach (var row in pics.EnumerateArray())
                {
                    string id = row.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                    string sizeStr = row.TryGetProperty("size", out var sEl) ? sEl.GetString() ?? "1920x1080" : "1920x1080";
                    var parsed = CatalogResolution.ParseList(sizeStr)[0];
                    string dedupeKey = $"{id}@{parsed.Width}x{parsed.Height}";
                    if (!seenKeys.Add(dedupeKey)) continue;

                    bool ok = row.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                    string? file = row.TryGetProperty("file", out var fEl) ? fEl.GetString() : null;
                    string? stateFile = row.TryGetProperty("stateFile", out var sfEl) && sfEl.ValueKind == JsonValueKind.String ? sfEl.GetString() : null;
                    string? why = row.TryGetProperty("why", out var whyEl) ? whyEl.GetString() : null;

                    if (ok) captured++; else failed++;

                    await onScreenCaptured(new CatalogScreenCapturedEvent(
                        ScreenId: id,
                        Width: parsed.Width,
                        Height: parsed.Height,
                        Ok: ok,
                        PngPath: !string.IsNullOrEmpty(file) ? Path.Combine(request.StagingDirectory, file) : null,
                        StateJsonPath: !string.IsNullOrEmpty(stateFile) ? Path.Combine(request.StagingDirectory, stateFile) : null,
                        Error: why,
                        Index: captured + failed,
                        Total: totalExpected,
                        ClientId: ClientId,
                        RunnerName: DisplayName,
                        ModelsImported: modelsImported,
                        UnityVersion: unityVersion));
                }
            }
            catch { }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
