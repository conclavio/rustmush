using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TacSimShot.Compare;
using TacSimShot.Models;

namespace TacSimShot.Session;

public sealed class MockupAttachment
{
    public string ScreenKey { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string SourceLabel { get; set; } = string.Empty;
    public string AttachedAtUtc { get; set; } = string.Empty;
}

public sealed class MockupManifest
{
    public int SchemaVersion { get; set; } = 1;
    public List<MockupAttachment> Attachments { get; set; } = new();
}

public sealed record MockupDiffResult(
    Bitmap Heatmap,
    double ChangedPercent,
    double SimilarityScore,
    int DiffBoxCount) : IDisposable
{
    public void Dispose() => Heatmap.Dispose();
}

/// <summary>
/// Persists target redesign mockup PNGs alongside a Studio session (<c>mockups/</c> + <c>mockups.json</c>),
/// keyed by canonical screen ID (or shot filename stem) for in-Studio 3-way tracking, onion-skinning,
/// and live click-through ghost overlays.
/// </summary>
public static partial class MockupStore
{
    public const string MockupsFolderName = "mockups";
    public const string ManifestFileName = "mockups.json";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(15);

    public static string GetScreenKey(SessionShotEntry shot)
    {
        if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
            return shot.ActiveScreen.Trim();
        return Path.GetFileNameWithoutExtension(shot.FileName);
    }

    public static MockupManifest LoadManifest(string sessionDir)
    {
        string path = Path.Combine(sessionDir, ManifestFileName);
        if (!File.Exists(path)) return new MockupManifest();
        try
        {
            var manifest = JsonSerializer.Deserialize<MockupManifest>(File.ReadAllText(path, Encoding.UTF8), TacSimJsonOptions.Pretty)
                ?? new MockupManifest();
            manifest.Attachments ??= new List<MockupAttachment>();
            return manifest;
        }
        catch
        {
            return new MockupManifest();
        }
    }

    public static MockupAttachment AttachMockup(SessionStore store, SessionShotEntry shot, string sourcePngPath)
    {
        if (!File.Exists(sourcePngPath))
            throw new FileNotFoundException("Target mockup image not found.", sourcePngPath);

        string key = GetScreenKey(shot);
        string destFileName = BuildUniqueMockupFileName(key);

        // Normalize to PNG bytes in memory first so we write atomically without holding locks
        byte[] pngBytes;
        using (var src = ShotComparisonEngine.LoadBitmapUnlocked(sourcePngPath))
        using (var ms = new MemoryStream())
        {
            src.Save(ms, ImageFormat.Png);
            pngBytes = ms.ToArray();
        }

        using var pathLock = PathLock.Take(store.OutputDirectory, LockTimeout);
        string mockupsDir = EnsureSafeMockupsDir(store.OutputDirectory);
        if (!TryResolveSafeMockupPath(store.OutputDirectory, destFileName, allowMissing: true, out string destFull))
            throw new IOException($"Refused to write mockup outside '{mockupsDir}'.");

        AtomicFile.Write(destFull, pngBytes);

        var manifest = LoadManifest(store.OutputDirectory);
        var previous = manifest.Attachments
            .Where(a => string.Equals(a.ScreenKey, key, StringComparison.OrdinalIgnoreCase))
            .ToList();
        manifest.Attachments.RemoveAll(a => string.Equals(a.ScreenKey, key, StringComparison.OrdinalIgnoreCase));

        var entry = new MockupAttachment
        {
            ScreenKey = key,
            FileName = destFileName,
            SourceLabel = Path.GetFileName(sourcePngPath),
            AttachedAtUtc = DateTime.UtcNow.ToString("O")
        };
        manifest.Attachments.Add(entry);
        SaveManifest(store.OutputDirectory, manifest);

        // Clean up any legacy filename previously used for this key if no longer referenced
        foreach (var old in previous)
        {
            if (!string.Equals(old.FileName, destFileName, StringComparison.OrdinalIgnoreCase) &&
                !manifest.Attachments.Any(a => string.Equals(a.FileName, old.FileName, StringComparison.OrdinalIgnoreCase)) &&
                TryResolveSafeMockupPath(store.OutputDirectory, old.FileName, allowMissing: false, out string oldFull))
            {
                try { File.Delete(oldFull); } catch { }
            }
        }

        return entry;
    }

    public static string? TryGetMockupPath(string sessionDir, SessionShotEntry shot)
    {
        var manifest = LoadManifest(sessionDir);
        string key = GetScreenKey(shot);
        string fileStem = Path.GetFileNameWithoutExtension(shot.FileName);

        var match = manifest.Attachments.FirstOrDefault(a =>
            string.Equals(a.ScreenKey, key, StringComparison.OrdinalIgnoreCase))
            ?? manifest.Attachments.FirstOrDefault(a =>
                string.Equals(a.ScreenKey, fileStem, StringComparison.OrdinalIgnoreCase));

        if (match == null)
            return null;

        return TryResolveSafeMockupPath(sessionDir, match.FileName, allowMissing: false, out string full)
            ? full
            : null;
    }

    public static bool RemoveMockup(SessionStore store, SessionShotEntry shot)
    {
        using var pathLock = PathLock.Take(store.OutputDirectory, LockTimeout);
        var manifest = LoadManifest(store.OutputDirectory);
        string key = GetScreenKey(shot);
        string fileStem = Path.GetFileNameWithoutExtension(shot.FileName);

        var toRemove = manifest.Attachments.Where(a =>
            string.Equals(a.ScreenKey, key, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.ScreenKey, fileStem, StringComparison.OrdinalIgnoreCase)).ToList();

        if (toRemove.Count == 0) return false;

        foreach (var item in toRemove)
            manifest.Attachments.Remove(item);

        // Delete backing PNGs only when no remaining attachment still references the filename
        foreach (var item in toRemove)
        {
            if (manifest.Attachments.Any(a => string.Equals(a.FileName, item.FileName, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (TryResolveSafeMockupPath(store.OutputDirectory, item.FileName, allowMissing: false, out string full))
            {
                try { File.Delete(full); } catch { }
            }
        }

        SaveManifest(store.OutputDirectory, manifest);
        return true;
    }

    /// <summary>
    /// Updates filename-stem mockup keys when shots without an explicit <c>ActiveScreen</c> are renumbered.
    /// </summary>
    internal static void RenameScreenKeys(string sessionDir, IReadOnlyList<(string OldKey, string NewKey)> renames)
    {
        if (renames.Count == 0) return;
        string manifestPath = Path.Combine(sessionDir, ManifestFileName);
        if (!File.Exists(manifestPath)) return;

        var manifest = LoadManifest(sessionDir);
        if (manifest.Attachments.Count == 0) return;

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (oldKey, newKey) in renames)
        {
            if (!string.IsNullOrWhiteSpace(oldKey) && !string.IsNullOrWhiteSpace(newKey) &&
                !string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase))
                map[oldKey] = newKey;
        }
        if (map.Count == 0) return;

        bool changed = false;
        foreach (var att in manifest.Attachments)
        {
            if (map.TryGetValue(att.ScreenKey, out string? nextKey))
            {
                att.ScreenKey = nextKey;
                changed = true;
            }
        }

        if (changed)
            SaveManifest(sessionDir, manifest);
    }

    /// <summary>
    /// Best-effort transfer of an attached target mockup when copying/moving a shot into another session.
    /// </summary>
    internal static void CopyMockupToSession(
        string sourceSessionDir,
        SessionShotEntry sourceShot,
        SessionStore targetStore,
        SessionShotEntry targetShot)
    {
        string? srcPath = TryGetMockupPath(sourceSessionDir, sourceShot);
        if (srcPath == null || !File.Exists(srcPath)) return;
        try
        {
            AttachMockup(targetStore, targetShot, srcPath);
        }
        catch { }
    }

    public static MockupDiffResult ComputeTargetDiff(Bitmap currentBuild, Bitmap targetMockup)
    {
        // Resize target mockup to match current build if resolutions differ so diff is clean
        Bitmap? resized = null;
        try
        {
            Bitmap cmpTarget = targetMockup;
            if (targetMockup.Width != currentBuild.Width || targetMockup.Height != currentBuild.Height)
            {
                resized = new Bitmap(currentBuild.Width, currentBuild.Height, PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(resized);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(targetMockup, 0, 0, currentBuild.Width, currentBuild.Height);
                cmpTarget = resized;
            }

            using var visual = ShotComparisonEngine.ComputeVisualDiff(cmpTarget, currentBuild);
            Bitmap heatmap = visual.HeatmapBitmap != null
                ? (Bitmap)visual.HeatmapBitmap.Clone()
                : new Bitmap(currentBuild.Width, currentBuild.Height, PixelFormat.Format32bppArgb);
            return new MockupDiffResult(
                Heatmap: heatmap,
                ChangedPercent: visual.ChangedPercent,
                SimilarityScore: visual.SimilarityScore,
                DiffBoxCount: visual.ChangedRegions.Count);
        }
        finally
        {
            resized?.Dispose();
        }
    }

    private static string EnsureSafeMockupsDir(string sessionDir)
    {
        string mockupsDir = Path.GetFullPath(Path.Combine(sessionDir, MockupsFolderName));
        if (Directory.Exists(mockupsDir))
        {
            var attrs = File.GetAttributes(mockupsDir);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"Refused to access symlink/junction mockups folder: '{mockupsDir}'.");
        }
        else
        {
            Directory.CreateDirectory(mockupsDir);
        }
        return mockupsDir;
    }

    private static bool TryResolveSafeMockupPath(string sessionDir, string? fileName, bool allowMissing, out string fullPath)
    {
        fullPath = string.Empty;
        if (!SessionStore.IsSafeBareFileName(fileName))
            return false;

        string mockupsDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(sessionDir, MockupsFolderName)));
        if (Directory.Exists(mockupsDir))
        {
            try
            {
                if ((File.GetAttributes(mockupsDir) & FileAttributes.ReparsePoint) != 0)
                    return false;
            }
            catch { return false; }
        }
        else if (!allowMissing)
        {
            return false;
        }

        string mockupsRoot = mockupsDir + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(mockupsDir, fileName!));
        if (!candidate.StartsWith(mockupsRoot, StringComparison.OrdinalIgnoreCase))
            return false;

        if (File.Exists(candidate))
        {
            try
            {
                if ((File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
                    return false;
            }
            catch { return false; }
            fullPath = candidate;
            return true;
        }

        if (!allowMissing)
            return false;

        fullPath = candidate;
        return true;
    }

    private static void SaveManifest(string sessionDir, MockupManifest manifest)
    {
        string path = Path.Combine(sessionDir, ManifestFileName);
        string json = JsonSerializer.Serialize(manifest, TacSimJsonOptions.Pretty);
        AtomicFile.Write(path, json);
    }

    private static string BuildUniqueMockupFileName(string rawKey)
    {
        string slug = SanitizeSlug(rawKey);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawKey.Trim().ToLowerInvariant()));
        string suffix = Convert.ToHexString(hash.AsSpan(0, 4)).ToLowerInvariant();
        return $"{slug}-{suffix}.png";
    }

    private static string SanitizeSlug(string raw)
    {
        string s = NonSlugRegex().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');
        if (s.Length > 52) s = s[..52].TrimEnd('-');
        return s.Length > 0 ? s : "screen-mockup";
    }

    [GeneratedRegex(@"[^a-z0-9_-]+")]
    private static partial Regex NonSlugRegex();
}
