using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TacSimShot.Catalog;

/// <summary>
/// Captures all Terminal TUI screens from <c>docs/interface/screens.json</c> by invoking
/// <c>cargo test -p mush-net-ssh --lib tui::screens::take_the_pictures -- --exact --ignored</c>
/// against the recorded server and rendering the cell buffers natively in C# via
/// <see cref="TerminalCellRenderer"/> (zero Playwright/Chromium dependency!), emitting rich
/// <c>.state.json</c> metadata for full 5-chunk PNG <c>iTXt</c> ingestion into Studio.
/// </summary>
public sealed class TerminalCatalogRunner : IScreenCatalogRunner
{
    public string Id => "terminal-tui";
    public string ClientId => "terminal";
    public string DisplayName => "Terminal Client (TUI Cells — Native Renderer)";

    public CatalogRunnerAvailability CheckAvailability(string repoRoot)
    {
        if (!ScreenCatalog.IsValidRepoRoot(repoRoot))
            return new CatalogRunnerAvailability(false, "Select a rustmush checkout containing docs/interface/screens.json.");

        string screensRs = Path.Combine(repoRoot, "crates", "mush-net-ssh", "src", "tui", "screens.rs");
        if (!File.Exists(screensRs))
            return new CatalogRunnerAvailability(false, "Terminal screen harness (crates/mush-net-ssh/src/tui/screens.rs) not found.");

        if (!IsCargoAvailable())
            return new CatalogRunnerAvailability(false, "'cargo' was not found on PATH.");

        return new CatalogRunnerAvailability(
            Available: true,
            Summary: "Ready (runs mush-net-ssh TUI fixtures & renders natively with zero browser required)");
    }

    public async Task<CatalogRunSummary> RunAsync(
        CatalogRunRequest request,
        IProgress<CatalogProgressUpdate>? progress,
        Func<CatalogScreenCapturedEvent, Task> onScreenCaptured,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        Directory.CreateDirectory(request.StagingDirectory);

        string cellsPath = Path.Combine(request.StagingDirectory, "cells.json");
        string logPath = Path.Combine(request.StagingDirectory, "cargo-terminal.log");
        TryDelete(cellsPath);

        // Map pixel presets onto terminal grid sizes when pixel resolutions (e.g. 1920x1080) were passed,
        // or keep explicit grid dimensions (e.g. 160x50, 120x36).
        var gridSizes = NormalizeTerminalGridSizes(request.Sizes);
        int totalExpected = request.Screens.Count * gridSizes.Count;

        progress?.Report(new CatalogProgressUpdate(
            "starting", 0, totalExpected, null,
            $"Building & running mush-net-ssh TUI screens ({request.Screens.Count} screen(s) × {string.Join(", ", gridSizes)})..."));

        var psi = new ProcessStartInfo
        {
            FileName = "cargo",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetFullPath(request.RepoRoot)
        };
        foreach (string arg in new[] { "test", "-p", "mush-net-ssh", "--lib", "tui::screens::take_the_pictures", "--", "--exact", "--ignored" })
            psi.ArgumentList.Add(arg);

        psi.Environment["SCREENS_OUT"] = cellsPath;
        psi.Environment["SCREENS_IDS"] = string.Join(",", request.Screens.Select(s => s.Id));
        psi.Environment["SCREENS_SIZES"] = string.Join(",", gridSizes.Select(g => g.ToString()));
        psi.Environment["SCREENS_STUDIO_STATE"] = "1";

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start 'cargo'.");

        using var cancelReg = ct.Register(() =>
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
        });

        var logSb = new StringBuilder();
        Task outPump = PumpStreamAsync(proc.StandardOutput, logSb, progress, totalExpected, ct);
        Task errPump = PumpStreamAsync(proc.StandardError, logSb, progress, totalExpected, ct);
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(outPump, errPump).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            try { proc.WaitForExit(3000); } catch { }
            try { await Task.WhenAll(outPump, errPump).WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None).ConfigureAwait(false); } catch { }
        }
        catch (TimeoutException)
        {
            // Process already exited; ignore lingering pipe drain
        }

        lock (logSb)
            File.WriteAllText(logPath, logSb.ToString(), new UTF8Encoding(false));

        if (ct.IsCancellationRequested)
        {
            sw.Stop();
            return new CatalogRunSummary(totalExpected, 0, 0, Cancelled: true, ModelsImported: true, sw.ElapsedMilliseconds, logPath);
        }

        if (proc.ExitCode != 0 || !File.Exists(cellsPath))
            throw new InvalidOperationException($"cargo mush-net-ssh TUI screen capture failed (exit {proc.ExitCode}). See log: {logPath}");

        progress?.Report(new CatalogProgressUpdate(
            "running", 0, totalExpected, null,
            "Rendering TUI cell buffers to PNG & embedding PNG iTXt metadata..."));

        int captured = 0;
        int failed = 0;
        int idx = 0;

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(cellsPath, ct).ConfigureAwait(false));
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (ct.IsCancellationRequested) break;
                idx++;

                string id = row.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                string sizeStr = row.TryGetProperty("size", out var sEl) ? sEl.GetString() ?? "160x50" : "160x50";
                string? why = row.TryGetProperty("why", out var wEl) && wEl.ValueKind == JsonValueKind.String ? wEl.GetString() : null;

                if (!string.IsNullOrEmpty(why))
                {
                    failed++;
                    await onScreenCaptured(new CatalogScreenCapturedEvent(
                        ScreenId: id, Width: 0, Height: 0, Ok: false, PngPath: null, StateJsonPath: null,
                        Error: why, Index: idx, Total: totalExpected, ClientId: ClientId,
                        RunnerName: DisplayName, ModelsImported: true, UnityVersion: null)).ConfigureAwait(false);
                    continue;
                }

                string pngPath = Path.Combine(request.StagingDirectory, $"{id}@{sizeStr}.png");
                string statePath = Path.Combine(request.StagingDirectory, $"{id}@{sizeStr}.state.json");

                var (pxW, pxH) = TerminalCellRenderer.RenderScreenToPng(row, pngPath);
                WriteTerminalStateJson(row, id, sizeStr, pxW, pxH, statePath);

                captured++;
                progress?.Report(new CatalogProgressUpdate(
                    "ingesting", captured + failed, totalExpected, id,
                    $"Rendered {id} ({sizeStr} → {pxW}×{pxH})", true));

                await onScreenCaptured(new CatalogScreenCapturedEvent(
                    ScreenId: id,
                    Width: pxW,
                    Height: pxH,
                    Ok: true,
                    PngPath: pngPath,
                    StateJsonPath: statePath,
                    Error: null,
                    Index: idx,
                    Total: totalExpected,
                    ClientId: ClientId,
                    RunnerName: DisplayName,
                    ModelsImported: true,
                    UnityVersion: null)).ConfigureAwait(false);
            }
        }

        sw.Stop();
        bool cancelled = ct.IsCancellationRequested;
        progress?.Report(new CatalogProgressUpdate(
            "done", captured + failed, totalExpected, null,
            $"Completed {captured} of {totalExpected} terminal captures ({failed} failed) in {sw.Elapsed.TotalSeconds:0.0}s.",
            true));

        return new CatalogRunSummary(totalExpected, captured, failed, cancelled, ModelsImported: true, sw.ElapsedMilliseconds, logPath);
    }

    public static List<CatalogResolution> NormalizeTerminalGridSizes(IReadOnlyList<CatalogResolution> requested)
    {
        var grids = new List<CatalogResolution>();
        foreach (var r in requested)
        {
            CatalogResolution grid = r.Width <= 400 && r.Height <= 200
                ? r
                : (r.Width <= 1280 ? new CatalogResolution(120, 36) : new CatalogResolution(160, 50));
            if (!grids.Contains(grid))
                grids.Add(grid);
        }
        if (grids.Count == 0)
            grids.Add(new CatalogResolution(160, 50));
        return grids;
    }

    private static void WriteTerminalStateJson(JsonElement row, string id, string sizeStr, int pxW, int pxH, string statePath)
    {
        int cols = row.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 160;
        int rows = row.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 50;
        string? room = row.TryGetProperty("room", out var rEl) && rEl.ValueKind == JsonValueKind.String ? rEl.GetString() : null;
        string? says = row.TryGetProperty("says", out var sEl) && sEl.ValueKind == JsonValueKind.String ? sEl.GetString() : null;

        var lines = new List<string>();
        if (row.TryGetProperty("lines", out var linesEl) && linesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in linesEl.EnumerateArray())
                lines.Add(l.GetString() ?? string.Empty);
        }

        // Prefer the rich TuiApp::export_studio_snapshot() object when emitted by screens.rs
        if (row.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.Object)
        {
            var richObj = JsonNode.Parse(stateEl.GetRawText())?.AsObject() ?? new JsonObject();
            richObj["catalog"] = new JsonObject
            {
                ["screenId"] = id,
                ["openAt"] = $"terminal:{sizeStr}",
                ["room"] = room,
                ["words"] = says,
                ["width"] = pxW,
                ["height"] = pxH,
                ["modelsImported"] = true
            };
            if (richObj["panels"] is JsonObject panelsObj)
            {
                var feedsObj = panelsObj["panelFeeds"] as JsonObject ?? new JsonObject();
                feedsObj["terminal.buffer"] = new JsonObject
                {
                    ["cols"] = cols,
                    ["rows"] = rows,
                    ["hasPixelRegion"] = row.TryGetProperty("picture", out var picEl) && picEl.ValueKind == JsonValueKind.Array,
                    ["lines"] = new JsonArray(lines.Select(l => JsonValue.Create(l)).ToArray())
                };
                panelsObj["panelFeeds"] = feedsObj;
            }
            File.WriteAllText(statePath, richObj.ToJsonString(), new UTF8Encoding(false));
            return;
        }

        var chatArr = new JsonArray();
        foreach (string line in lines.Where(l => !string.IsNullOrWhiteSpace(l)).Take(30))
        {
            chatArr.Add(new JsonObject { ["tab"] = "TUI", ["line"] = line });
        }

        var state = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["catalog"] = new JsonObject
            {
                ["screenId"] = id,
                ["openAt"] = $"terminal:{sizeStr}",
                ["room"] = room,
                ["words"] = says,
                ["width"] = pxW,
                ["height"] = pxH,
                ["modelsImported"] = true
            },
            ["hud"] = new JsonObject
            {
                ["locationText"] = room ?? "Terminal TUI",
                ["stageLabel"] = $"Terminal TUI ({cols}×{rows})",
                ["roomId"] = room,
                ["netBadgeText"] = $"{cols}×{rows}",
                ["recentChatLog"] = chatArr
            },
            ["panels"] = new JsonObject
            {
                ["connection"] = new JsonObject
                {
                    ["connectedServer"] = "Recorded",
                    ["state"] = "Online",
                    ["panelFeedCount"] = 1
                },
                ["panelFeeds"] = new JsonObject
                {
                    ["terminal.buffer"] = new JsonObject
                    {
                        ["cols"] = cols,
                        ["rows"] = rows,
                        ["hasPixelRegion"] = row.TryGetProperty("picture", out var pEl) && pEl.ValueKind == JsonValueKind.Array,
                        ["lines"] = new JsonArray(lines.Select(l => JsonValue.Create(l)).ToArray())
                    }
                }
            }
        };

        File.WriteAllText(statePath, state.ToJsonString(), new UTF8Encoding(false));
    }

    private static bool IsCargoAvailable()
    {
        try
        {
            var psi = new ProcessStartInfo("cargo", "--version")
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

    private static async Task PumpStreamAsync(StreamReader sr, StringBuilder log, IProgress<CatalogProgressUpdate>? progress, int total, CancellationToken ct)
    {
        try
        {
            while (await sr.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                lock (log) log.AppendLine(line);
                string trimmed = line.Trim();
                if (trimmed.StartsWith("Compiling ", StringComparison.Ordinal) ||
                    trimmed.StartsWith("Finished ", StringComparison.Ordinal) ||
                    trimmed.StartsWith("Running ", StringComparison.Ordinal))
                {
                    progress?.Report(new CatalogProgressUpdate("starting", 0, total, null, $"[cargo] {trimmed}"));
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
