using System.Text.Json;
using TacSimShot.Models;
using TacSimShot.Naming;

namespace TacSimShot.Session;

public sealed record SessionSummary(
    string FolderName,
    string DisplayName,
    string FullPath,
    string? Description,
    int ShotCount,
    string UpdatedAtUtc,
    bool IsRootLegacy);

/// <summary>
/// Manages named design sessions as organized subdirectories under a root shots directory,
/// while remaining compatible with any screenshots stored directly in the root directory.
/// </summary>
public sealed class SessionManager
{
    public string RootDirectory { get; }

    public SessionManager(string rootDirectory)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(RootDirectory);
    }

    public List<SessionSummary> ListSessions()
    {
        var sessions = new List<SessionSummary>();

        // Include root directory as a legacy/default session if it already has manifest.json or PNGs
        bool rootHasManifest = File.Exists(Path.Combine(RootDirectory, "manifest.json"));
        bool rootHasPngs = Directory.EnumerateFiles(RootDirectory, "*.png").Any();
        if (rootHasManifest || rootHasPngs)
        {
            sessions.Add(ReadSummary(RootDirectory, ".", isRootLegacy: true));
        }

        foreach (string subDir in Directory.EnumerateDirectories(RootDirectory))
        {
            string folder = Path.GetFileName(subDir);
            if (folder.StartsWith('.') || IsReservedName(folder))
                continue;
            sessions.Add(ReadSummary(subDir, folder, isRootLegacy: false));
        }

        return sessions
            .OrderByDescending(s => s.UpdatedAtUtc, StringComparer.Ordinal)
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public SessionStore CreateSession(string displayName, string? description = null)
    {
        string trimmed = string.IsNullOrWhiteSpace(displayName)
            ? $"Session {DateTime.Now:yyyy-MM-dd HHmm}"
            : displayName.Trim();

        string baseSlug = ScreenshotNamer.Slugify(trimmed, 48);
        if (string.IsNullOrEmpty(baseSlug))
            baseSlug = $"session-{DateTime.Now:yyyyMMdd-HHmmss}";

        string folderName = baseSlug;
        int suffix = 2;
        while (IsReservedName(folderName) || Directory.Exists(Path.Combine(RootDirectory, folderName)))
        {
            folderName = $"{baseSlug}-{suffix++}";
        }

        string dir = Path.Combine(RootDirectory, folderName);
        var store = new SessionStore(dir, trimmed, description);
        store.RebuildIndex();
        return store;
    }

    /// <summary>Folders of the root that are no sessions.</summary>
    private static bool IsReservedName(string folder) =>
        folder.Equals("extracted", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals(SessionStore.UndoneFolderName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder of a session by folder name or display name, or null. Creates nothing.</summary>
    public string? FindSession(string folderOrName)
    {
        foreach (string name in new[] { folderOrName, ScreenshotNamer.Slugify(folderOrName, 48) })
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            string dir = Path.GetFullPath(Path.Combine(RootDirectory, name));
            if (Directory.Exists(dir)) return dir;
        }
        return null;
    }

    public SessionStore OpenSession(string folderOrName, string? defaultDescription = null)
    {
        if (folderOrName == "." || string.IsNullOrWhiteSpace(folderOrName))
            return new SessionStore(RootDirectory, Path.GetFileName(RootDirectory), defaultDescription);

        string candidate = Path.Combine(RootDirectory, folderOrName);
        if (Directory.Exists(candidate))
            return new SessionStore(candidate);

        string slug = ScreenshotNamer.Slugify(folderOrName, 48);
        string slugPath = Path.Combine(RootDirectory, string.IsNullOrEmpty(slug) ? folderOrName : slug);
        var store = new SessionStore(slugPath, folderOrName.Trim(), defaultDescription);
        if (!File.Exists(store.ManifestPath))
            store.RebuildIndex();
        return store;
    }

    public SessionStore OpenInitialSession(string? preferredSessionFolder)
    {
        if (!string.IsNullOrWhiteSpace(preferredSessionFolder))
        {
            if (preferredSessionFolder == "." &&
                (File.Exists(Path.Combine(RootDirectory, "manifest.json")) ||
                 Directory.EnumerateFiles(RootDirectory, "*.png").Any()))
            {
                return new SessionStore(RootDirectory);
            }

            string prefPath = Path.Combine(RootDirectory, preferredSessionFolder);
            if (Directory.Exists(prefPath))
                return new SessionStore(prefPath);
        }

        var existing = ListSessions();
        if (existing.Count > 0)
            return new SessionStore(existing[0].FullPath);

        string defaultName = $"Design Session {DateTime.Now:yyyy-MM-dd}";
        return CreateSession(defaultName, "TacSim 3D UI redesign capture session");
    }

    private static SessionSummary ReadSummary(string dir, string folderName, bool isRootLegacy)
    {
        string manifestPath = Path.Combine(dir, "manifest.json");
        if (File.Exists(manifestPath))
        {
            try
            {
                var m = JsonSerializer.Deserialize<SessionManifest>(File.ReadAllText(manifestPath), TacSimJsonOptions.Pretty);
                if (m != null)
                {
                    string display = isRootLegacy
                        ? $"{(string.IsNullOrWhiteSpace(m.SessionName) ? "Default" : m.SessionName)} (root)"
                        : (string.IsNullOrWhiteSpace(m.SessionName) ? folderName : m.SessionName);
                    return new SessionSummary(
                        FolderName: folderName,
                        DisplayName: display,
                        FullPath: dir,
                        Description: m.Description,
                        ShotCount: m.Shots.Count,
                        UpdatedAtUtc: string.IsNullOrEmpty(m.UpdatedAtUtc) ? Directory.GetLastWriteTimeUtc(dir).ToString("O") : m.UpdatedAtUtc,
                        IsRootLegacy: isRootLegacy);
                }
            }
            catch
            {
                // Fall back to filesystem scan
            }
        }

        int pngCount = Directory.EnumerateFiles(dir, "*.png").Count();
        return new SessionSummary(
            FolderName: folderName,
            DisplayName: isRootLegacy ? "Default (root)" : folderName,
            FullPath: dir,
            Description: null,
            ShotCount: pngCount,
            UpdatedAtUtc: Directory.GetLastWriteTimeUtc(dir).ToString("O"),
            IsRootLegacy: isRootLegacy);
    }
}
