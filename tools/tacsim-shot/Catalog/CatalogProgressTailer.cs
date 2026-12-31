using System.Text;
using System.Text.Json;

namespace TacSimShot.Catalog;

/// <summary>
/// Shared live <c>progress.jsonl</c> + <c>index.json</c> tailer used by all file-streaming
/// catalog runners (Unity Editor, Unity Standalone Dev Player, and future Web/terminal runners).
/// </summary>
internal sealed class CatalogProgressTailer
{
    private readonly string _stagingDir;
    private readonly string _progressPath;
    private readonly string _indexPath;
    private readonly string _clientId;
    private readonly string _runnerName;
    private readonly int _totalExpected;
    private readonly HashSet<string> _seenKeys = new(StringComparer.OrdinalIgnoreCase);

    private long _readOffset;

    public bool SawStarted { get; private set; }
    public bool SawDone { get; private set; }
    public bool ModelsImported { get; private set; }
    public bool CancelledByRunner { get; private set; }
    public string? UnityVersion { get; private set; }
    public int Captured { get; private set; }
    public int Failed { get; private set; }

    public CatalogProgressTailer(
        string stagingDir,
        string clientId,
        string runnerName,
        int totalExpected,
        string? initialUnityVersion = null)
    {
        _stagingDir = stagingDir;
        _progressPath = Path.Combine(stagingDir, "progress.jsonl");
        _indexPath = Path.Combine(stagingDir, "index.json");
        _clientId = clientId;
        _runnerName = runnerName;
        _totalExpected = totalExpected;
        UnityVersion = initialUnityVersion;
    }

    public async Task DrainProgressLinesAsync(
        IProgress<CatalogProgressUpdate>? progress,
        Func<CatalogScreenCapturedEvent, Task> onScreenCaptured)
    {
        if (!File.Exists(_progressPath)) return;

        var lines = new List<string>();
        try
        {
            using var fs = new FileStream(_progressPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (_readOffset >= fs.Length) return;
            fs.Seek(_readOffset, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            string rawRemainder = sr.ReadToEnd();
            int lastNl = rawRemainder.LastIndexOf('\n');
            if (lastNl < 0) return;

            string completeChunk = rawRemainder[..(lastNl + 1)];
            _readOffset += Encoding.UTF8.GetByteCount(completeChunk);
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
                    SawStarted = true;
                    ModelsImported = root.TryGetProperty("models", out var mEl) && mEl.ValueKind == JsonValueKind.True;
                    if (root.TryGetProperty("unityVersion", out var uvEl) && !string.IsNullOrWhiteSpace(uvEl.GetString()))
                        UnityVersion = uvEl.GetString();
                    string assetNote = ModelsImported ? "bought 3D models loaded" : "graybox models";
                    progress?.Report(new CatalogProgressUpdate(
                        "running", 0, _totalExpected, null,
                        $"{_runnerName} running ({assetNote})...", ModelsImported));
                }
                else if (ev == "screen")
                {
                    SawStarted = true;
                    string id = root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() ?? string.Empty : string.Empty;
                    int w = root.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out int wv) ? wv : 1600;
                    int h = root.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out int hv) ? hv : 900;
                    int idx = root.TryGetProperty("index", out var idxEl) && idxEl.TryGetInt32(out int iv) ? iv : Captured + Failed + 1;
                    bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                    string? file = root.TryGetProperty("file", out var fEl) ? fEl.GetString() : null;
                    string? stateFile = root.TryGetProperty("stateFile", out var sfEl) && sfEl.ValueKind == JsonValueKind.String ? sfEl.GetString() : null;
                    string? why = root.TryGetProperty("why", out var whyEl) ? whyEl.GetString() : null;

                    string dedupeKey = $"{id}@{w}x{h}";
                    if (!_seenKeys.Add(dedupeKey)) continue;

                    if (ok) Captured++; else Failed++;

                    var evt = new CatalogScreenCapturedEvent(
                        ScreenId: id,
                        Width: w,
                        Height: h,
                        Ok: ok,
                        PngPath: !string.IsNullOrEmpty(file) ? Path.Combine(_stagingDir, file) : null,
                        StateJsonPath: !string.IsNullOrEmpty(stateFile) ? Path.Combine(_stagingDir, stateFile) : null,
                        Error: why,
                        Index: idx,
                        Total: _totalExpected,
                        ClientId: _clientId,
                        RunnerName: _runnerName,
                        ModelsImported: ModelsImported,
                        UnityVersion: UnityVersion);

                    progress?.Report(new CatalogProgressUpdate(
                        "ingesting", Captured + Failed, _totalExpected, id,
                        ok ? $"Captured {id} ({w}×{h})" : $"Failed {id} ({w}×{h}): {why}",
                        ModelsImported));

                    await onScreenCaptured(evt).ConfigureAwait(false);
                }
                else if (ev == "done")
                {
                    SawDone = true;
                    if (root.TryGetProperty("cancelled", out var cEl) && cEl.ValueKind == JsonValueKind.True)
                        CancelledByRunner = true;
                }
            }
        }
    }

    public async Task DrainFallbackIndexAsync(Func<CatalogScreenCapturedEvent, Task> onScreenCaptured)
    {
        if (!File.Exists(_indexPath)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_indexPath));
            var root = doc.RootElement;
            if (root.TryGetProperty("models", out var mEl))
                ModelsImported = mEl.ValueKind == JsonValueKind.True;
            if (!root.TryGetProperty("pictures", out var pics) || pics.ValueKind != JsonValueKind.Array)
                return;

            foreach (var row in pics.EnumerateArray())
            {
                string id = row.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                string sizeStr = row.TryGetProperty("size", out var sEl) ? sEl.GetString() ?? "1600x900" : "1600x900";
                var parsed = CatalogResolution.ParseList(sizeStr)[0];
                string dedupeKey = $"{id}@{parsed.Width}x{parsed.Height}";
                if (!_seenKeys.Add(dedupeKey)) continue;

                bool ok = row.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                string? file = row.TryGetProperty("file", out var fEl) ? fEl.GetString() : null;
                string? stateFile = row.TryGetProperty("stateFile", out var sfEl) && sfEl.ValueKind == JsonValueKind.String ? sfEl.GetString() : null;
                string? why = row.TryGetProperty("why", out var whyEl) ? whyEl.GetString() : null;

                if (ok) Captured++; else Failed++;

                await onScreenCaptured(new CatalogScreenCapturedEvent(
                    ScreenId: id,
                    Width: parsed.Width,
                    Height: parsed.Height,
                    Ok: ok,
                    PngPath: !string.IsNullOrEmpty(file) ? Path.Combine(_stagingDir, file) : null,
                    StateJsonPath: !string.IsNullOrEmpty(stateFile) ? Path.Combine(_stagingDir, stateFile) : null,
                    Error: why,
                    Index: Captured + Failed,
                    Total: _totalExpected,
                    ClientId: _clientId,
                    RunnerName: _runnerName,
                    ModelsImported: ModelsImported,
                    UnityVersion: UnityVersion)).ConfigureAwait(false);
            }
        }
        catch { }
    }
}
