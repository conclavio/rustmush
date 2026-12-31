using System.Text.Json;
using System.Text.RegularExpressions;

namespace TacSimShot.Catalog;

public sealed record ClientScreenSupport(bool Supported, string? Reason);

public sealed class ScreenCatalogEntry
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Group { get; init; }
    public required Dictionary<string, ClientScreenSupport> Clients { get; init; }

    public bool SupportsClient(string clientId) =>
        Clients.TryGetValue(clientId, out var support) && support.Supported;

    public string? UnsupportedReason(string clientId) =>
        Clients.TryGetValue(clientId, out var support) && !support.Supported ? support.Reason : null;
}

/// <summary>
/// Loads the canonical screen catalog from <c>docs/interface/screens.json</c> in a rustmush
/// repository or worktree. Zero hardcoded screen lists: any screen added to <c>screens.json</c>
/// automatically appears in Studio's Catalog Capture picker.
/// </summary>
public sealed partial class ScreenCatalog
{
    public const string RelativeCatalogPath = "docs/interface/screens.json";
    public const string RelativeUnityVersionPath = "unity/ProjectSettings/ProjectVersion.txt";

    public string RepoRoot { get; }
    public string CatalogJsonPath { get; }
    public string? UnityEditorVersion { get; }
    public IReadOnlyList<ScreenCatalogEntry> Entries { get; }
    public IReadOnlyList<string> Groups { get; }

    private ScreenCatalog(
        string repoRoot,
        string catalogJsonPath,
        string? unityEditorVersion,
        List<ScreenCatalogEntry> entries)
    {
        RepoRoot = repoRoot;
        CatalogJsonPath = catalogJsonPath;
        UnityEditorVersion = unityEditorVersion;
        Entries = entries;
        Groups = entries.Select(e => e.Group).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<ScreenCatalogEntry> ForClient(string clientId) =>
        Entries.Where(e => e.SupportsClient(clientId)).ToList();

    public IReadOnlyList<ScreenCatalogEntry> Filter(string clientId, string? onlyGroupOrId)
    {
        var list = ForClient(clientId);
        if (string.IsNullOrWhiteSpace(onlyGroupOrId))
            return list;

        var tokens = onlyGroupOrId
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            return list;

        return list.Where(e => tokens.Any(t =>
            e.Id.Equals(t, StringComparison.OrdinalIgnoreCase) ||
            e.Group.Equals(t, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public static bool IsValidRepoRoot(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        File.Exists(Path.Combine(path, "docs", "interface", "screens.json"));

    /// <summary>
    /// Auto-discovers a rustmush repository root containing <c>docs/interface/screens.json</c>.
    /// Checks <paramref name="configuredPath"/> first, then walks up from current working
    /// directory and application base directory.
    /// </summary>
    public static string? FindRepoRoot(string? configuredPath = null)
    {
        if (IsValidRepoRoot(configuredPath))
            return Path.GetFullPath(configuredPath!);

        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            try
            {
                var dir = new DirectoryInfo(Path.GetFullPath(start));
                while (dir != null)
                {
                    if (IsValidRepoRoot(dir.FullName))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            catch { }
        }

        return null;
    }

    public static ScreenCatalog Load(string repoRoot)
    {
        string fullRoot = Path.GetFullPath(repoRoot);
        string catalogPath = Path.Combine(fullRoot, "docs", "interface", "screens.json");
        if (!File.Exists(catalogPath))
            throw new FileNotFoundException($"Screen catalog not found at '{catalogPath}'.", catalogPath);

        using var doc = JsonDocument.Parse(File.ReadAllText(catalogPath));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Expected JSON array in '{catalogPath}'.");

        var entries = new List<ScreenCatalogEntry>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            string id = el.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
            string title = el.TryGetProperty("title", out var titleEl) ? titleEl.GetString() ?? id : id;
            string group = el.TryGetProperty("group", out var grpEl) ? grpEl.GetString() ?? "Other" : "Other";
            if (string.IsNullOrWhiteSpace(id)) continue;

            var clients = new Dictionary<string, ClientScreenSupport>(StringComparer.OrdinalIgnoreCase);
            if (el.TryGetProperty("clients", out var clientsEl) && clientsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in clientsEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.True)
                        clients[prop.Name] = new ClientScreenSupport(true, null);
                    else if (prop.Value.ValueKind == JsonValueKind.False)
                        clients[prop.Name] = new ClientScreenSupport(false, "unsupported");
                    else
                        clients[prop.Name] = new ClientScreenSupport(false, prop.Value.GetString());
                }
            }

            entries.Add(new ScreenCatalogEntry
            {
                Id = id,
                Title = title,
                Group = group,
                Clients = clients
            });
        }

        string? unityVersion = ReadUnityEditorVersion(fullRoot);
        return new ScreenCatalog(fullRoot, catalogPath, unityVersion, entries);
    }

    public static string? ReadUnityEditorVersion(string repoRoot)
    {
        string path = Path.Combine(repoRoot, "unity", "ProjectSettings", "ProjectVersion.txt");
        if (!File.Exists(path)) return null;
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                var m = UnityVersionRegex().Match(line);
                if (m.Success) return m.Groups[1].Value;
            }
        }
        catch { }
        return null;
    }

    [GeneratedRegex(@"^m_EditorVersion:\s*(\S+)")]
    private static partial Regex UnityVersionRegex();
}
