namespace TacSimShot.Catalog;

public readonly record struct CatalogResolution(int Width, int Height)
{
    public override string ToString() => $"{Width}x{Height}";

    public static readonly CatalogResolution Board1600x900 = new(1600, 900);
    public static readonly CatalogResolution Wide2560x1080 = new(2560, 1080);
    public static readonly CatalogResolution Qhd2560x1440 = new(2560, 1440);

    public static List<CatalogResolution> ParseList(string? raw, bool allowTerminalGrid = false, CatalogResolution? fallback = null)
    {
        int minW = allowTerminalGrid ? 40 : 320;
        int minH = allowTerminalGrid ? 12 : 240;
        var list = new List<CatalogResolution>();
        if (!string.IsNullOrWhiteSpace(raw))
        {
            foreach (string token in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] parts = token.Split(['x', 'X'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length == 2
                    && int.TryParse(parts[0], out int w)
                    && int.TryParse(parts[1], out int h)
                    && w >= minW && h >= minH && w <= 7680 && h <= 4320)
                {
                    var res = new CatalogResolution(w, h);
                    if (!list.Contains(res)) list.Add(res);
                }
            }
        }
        if (list.Count == 0)
            list.Add(fallback ?? Board1600x900);
        return list;
    }
}

public sealed record CatalogRunRequest(
    string RepoRoot,
    IReadOnlyList<ScreenCatalogEntry> Screens,
    IReadOnlyList<CatalogResolution> Sizes,
    string StagingDirectory,
    bool EnableOcr = true,
    bool PreferOpenEditor = true);

public sealed record CatalogScreenCapturedEvent(
    string ScreenId,
    int Width,
    int Height,
    bool Ok,
    string? PngPath,
    string? StateJsonPath,
    string? Error,
    int Index,
    int Total,
    string ClientId,
    string RunnerName,
    bool ModelsImported,
    string? UnityVersion);

public sealed record CatalogProgressUpdate(
    string Phase,
    int Completed,
    int Total,
    string? CurrentScreenId,
    string Message,
    bool? ModelsImported = null);

public sealed record CatalogRunnerAvailability(
    bool Available,
    string Summary,
    bool UsesOpenEditor = false,
    string? ExecutablePath = null);

public sealed record CatalogRunSummary(
    int Requested,
    int Captured,
    int Failed,
    bool Cancelled,
    bool ModelsImported,
    long ElapsedMs,
    string? LogPath);

/// <summary>
/// Abstraction for automated screen-catalog runners. Step 1 implements Unity Editor via
/// <see cref="UnityEditorCatalogRunner"/>; Step 2 plugs in a standalone dev catalog player;
/// Step 3 plugs in Web and <c>w11term</c> terminal catalog runners using the exact same
/// streaming PNG + state-JSON ingestion contract.
/// </summary>
public interface IScreenCatalogRunner
{
    string Id { get; }
    string ClientId { get; }
    string DisplayName { get; }

    CatalogRunnerAvailability CheckAvailability(string repoRoot);

    Task<CatalogRunSummary> RunAsync(
        CatalogRunRequest request,
        IProgress<CatalogProgressUpdate>? progress,
        Func<CatalogScreenCapturedEvent, Task> onScreenCaptured,
        CancellationToken ct);
}
