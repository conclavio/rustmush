using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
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
            return JsonSerializer.Deserialize<MockupManifest>(File.ReadAllText(path, Encoding.UTF8), TacSimJsonOptions.Pretty)
                ?? new MockupManifest();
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
        string safeSlug = SanitizeSlug(key);
        string destFileName = $"{safeSlug}.png";
        string mockupsDir = Path.Combine(store.OutputDirectory, MockupsFolderName);
        Directory.CreateDirectory(mockupsDir);
        string destFull = Path.Combine(mockupsDir, destFileName);

        // Normalize to PNG so JPEG/WebP/BMP concept mockups work seamlessly everywhere
        using (var src = ShotComparisonEngine.LoadBitmapUnlocked(sourcePngPath))
            src.Save(destFull, ImageFormat.Png);

        var manifest = LoadManifest(store.OutputDirectory);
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

        if (match == null || !SessionStore.IsSafeBareFileName(match.FileName))
            return null;

        string mockupsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(sessionDir, MockupsFolderName)))
            + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(sessionDir, MockupsFolderName, match.FileName));
        if (!full.StartsWith(mockupsRoot, StringComparison.OrdinalIgnoreCase))
            return null;
        return File.Exists(full) ? full : null;
    }

    public static bool RemoveMockup(SessionStore store, SessionShotEntry shot)
    {
        var manifest = LoadManifest(store.OutputDirectory);
        string key = GetScreenKey(shot);
        string fileStem = Path.GetFileNameWithoutExtension(shot.FileName);

        var toRemove = manifest.Attachments.Where(a =>
            string.Equals(a.ScreenKey, key, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.ScreenKey, fileStem, StringComparison.OrdinalIgnoreCase)).ToList();

        if (toRemove.Count == 0) return false;

        foreach (var item in toRemove)
        {
            manifest.Attachments.Remove(item);
            if (SessionStore.IsSafeBareFileName(item.FileName))
            {
                string full = Path.Combine(store.OutputDirectory, MockupsFolderName, item.FileName);
                try { if (File.Exists(full)) File.Delete(full); } catch { }
            }
        }
        SaveManifest(store.OutputDirectory, manifest);
        return true;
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

    private static void SaveManifest(string sessionDir, MockupManifest manifest)
    {
        string path = Path.Combine(sessionDir, ManifestFileName);
        string json = JsonSerializer.Serialize(manifest, TacSimJsonOptions.Pretty);
        AtomicFile.Write(path, json);
    }

    private static string SanitizeSlug(string raw)
    {
        string s = NonSlugRegex().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');
        if (s.Length > 64) s = s[..64].TrimEnd('-');
        return s.Length > 0 ? s : "screen-mockup";
    }

    [GeneratedRegex(@"[^a-z0-9_-]+")]
    private static partial Regex NonSlugRegex();
}
