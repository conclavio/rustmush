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
        RootDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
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

    /// <summary>Folders of the root that are not capture sessions.</summary>
    internal static bool IsReservedName(string folder) =>
        folder.Equals("extracted", StringComparison.OrdinalIgnoreCase) ||
        folder.Equals(SessionStore.UndoneFolderName, StringComparison.OrdinalIgnoreCase) ||
        folder.Equals(MockupStore.MockupsFolderName, StringComparison.OrdinalIgnoreCase);

    private bool TryResolveContainedSessionDir(string name, out string resolvedDir)
    {
        resolvedDir = string.Empty;
        if (string.IsNullOrWhiteSpace(name)) return false;
        string trimmed = name.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed == ".")
        {
            resolvedDir = RootDirectory;
            return true;
        }

        if (!SessionStore.IsSafeBareFileName(trimmed) || IsReservedName(trimmed) || trimmed.StartsWith('.'))
            return false;

        string rootWithSep = RootDirectory + Path.DirectorySeparatorChar;
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(RootDirectory, trimmed)));
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            return false;

        resolvedDir = full;
        return true;
    }

    /// <summary>The folder of a session by folder name or display name, or null. Creates nothing.</summary>
    public string? FindSession(string folderOrName)
    {
        if (string.IsNullOrWhiteSpace(folderOrName)) return null;
        string trimmed = folderOrName.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        foreach (string name in new[] { trimmed, ScreenshotNamer.Slugify(trimmed, 48) })
        {
            if (TryResolveContainedSessionDir(name, out string dir) && Directory.Exists(dir))
                return dir;
        }
        return null;
    }

    public SessionStore OpenSession(string folderOrName, string? defaultDescription = null)
    {
        if (folderOrName == "." || string.IsNullOrWhiteSpace(folderOrName))
            return new SessionStore(RootDirectory, Path.GetFileName(RootDirectory), defaultDescription);

        string trimmed = folderOrName.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (TryResolveContainedSessionDir(trimmed, out string candidate) && Directory.Exists(candidate))
            return new SessionStore(candidate);

        string slug = ScreenshotNamer.Slugify(trimmed, 48);
        if (string.IsNullOrEmpty(slug) || IsReservedName(slug))
            slug = $"session-{DateTime.Now:yyyyMMdd-HHmmss}";
        if (!TryResolveContainedSessionDir(slug, out string slugPath))
            throw new ArgumentException($"Invalid session folder name '{folderOrName}'.", nameof(folderOrName));

        var store = new SessionStore(slugPath, trimmed, defaultDescription);
        if (!File.Exists(store.ManifestPath))
            store.RebuildIndex();
        return store;
    }

    public SessionStore OpenInitialSession(string? preferredSessionFolder)
    {
        if (!string.IsNullOrWhiteSpace(preferredSessionFolder))
        {
            string trimmed = preferredSessionFolder.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (trimmed == "." &&
                (File.Exists(Path.Combine(RootDirectory, "manifest.json")) ||
                 Directory.EnumerateFiles(RootDirectory, "*.png").Any()))
            {
                return new SessionStore(RootDirectory);
            }

            if (TryResolveContainedSessionDir(trimmed, out string prefPath) && Directory.Exists(prefPath))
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
