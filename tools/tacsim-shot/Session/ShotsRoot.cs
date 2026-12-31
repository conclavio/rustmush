using System.Security.Cryptography;
using System.Text.Json;
using TacSimShot.Models;

namespace TacSimShot.Session;

/// <summary>Where the root folder of the sessions can be. The tests give their own places.</summary>
public sealed record RootPlaces(string CheckoutShots, string DefaultRoot, string SettingsPath)
{
    public static RootPlaces OfThisMachine(string checkoutDirectory) => new(
        CheckoutShots: Path.Combine(checkoutDirectory, "tacsim_shots"),
        DefaultRoot: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures", "tacsim_shots"),
        SettingsPath: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "tacsim-shot", "settings.json"));
}

/// <param name="Notice">What the owner must know about the choice, or null.</param>
/// <param name="Failed">The copy into the new root failed; <paramref name="Directory"/> is the old place.</param>
public sealed record RootChoice(string Directory, string? Notice = null, bool Failed = false);

/// <summary>
/// Finds the root folder of the sessions: --out, else the folder that settings.json remembers, else
/// the default outside of any git checkout. Sessions that an older version left in the checkout,
/// where a cleanup of the worktree would delete them, are copied to the default once.
/// </summary>
public static class ShotsRoot
{
    private const string StagingFolder = ".copying";
    private const string RootSessionFolder = "root-session";

    private sealed class RootSettings
    {
        public string? Root { get; set; }
        public string? CopiedFrom { get; set; }
    }

    /// <param name="copyFile">Copies one file; the tests give one that fails.</param>
    public static RootChoice Resolve(string? outDir, RootPlaces places, Action<string>? log = null, Action<string, string>? copyFile = null)
    {
        copyFile ??= (from, to) => File.Copy(from, to, overwrite: true);
        if (!string.IsNullOrWhiteSpace(outDir))
            return new RootChoice(Path.GetFullPath(outDir));

        // Of two first starts at the same time the second waits for the copy of the first
        using var pathLock = PathLock.Take(places.SettingsPath, TimeSpan.FromMinutes(5));

        var settings = ReadSettings(places.SettingsPath, log);
        bool checkoutHasSessions = HasSessions(places.CheckoutShots);

        if (!string.IsNullOrWhiteSpace(settings.Root))
        {
            string root = Path.GetFullPath(settings.Root);
            if (checkoutHasSessions && !SamePath(root, places.CheckoutShots) && !SamePath(settings.CopiedFrom, places.CheckoutShots))
                log?.Invoke($"Sessions in '{places.CheckoutShots}' are not in the root folder '{root}'. Copy their folders by hand, or use --out.");
            return new RootChoice(root);
        }

        string target = Path.GetFullPath(places.DefaultRoot);
        if (!checkoutHasSessions || SamePath(target, places.CheckoutShots))
            return new RootChoice(target);

        try
        {
            log?.Invoke($"Copying the sessions of '{places.CheckoutShots}' to '{target}' ...");
            string notice = CopySessions(places.CheckoutShots, target, copyFile);
            WriteSettings(places.SettingsPath, new RootSettings { Root = target, CopiedFrom = Path.GetFullPath(places.CheckoutShots) });
            return new RootChoice(target, notice);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RootChoice(
                Path.GetFullPath(places.CheckoutShots),
                $"The sessions could not be copied to '{target}': {ex.Message} This run goes on in the old folder; the next start tries again.",
                Failed: true);
        }
    }

    /// <summary>Keeps the root folder that the owner chose for the next start.</summary>
    public static void Remember(string settingsPath, string root)
    {
        using var pathLock = PathLock.Take(settingsPath, TimeSpan.FromSeconds(15));
        var settings = ReadSettings(settingsPath, null);
        settings.Root = Path.GetFullPath(root);
        WriteSettings(settingsPath, settings);
    }

    /// <summary>
    /// Copies everything to a staging folder in the target, compares each file with its original, and
    /// only then moves the folders to their places. Nothing in the target is overwritten.
    /// </summary>
    private static string CopySessions(string from, string to, Action<string, string> copyFile)
    {
        string staging = Path.Combine(to, StagingFolder);
        string stagedRoot = Path.Combine(staging, RootSessionFolder);
        string stagedFolders = Path.Combine(staging, "folders");
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); // Left by a copy that was cut off
            Directory.CreateDirectory(stagedFolders);

            int pictures = 0;
            foreach (string dir in Directory.EnumerateDirectories(from))
            {
                if (!Path.GetFileName(dir).StartsWith('.'))
                    pictures += CopyFolder(dir, Path.Combine(stagedFolders, Path.GetFileName(dir)), recursive: true, copyFile);
            }
            pictures += CopyFolder(from, stagedRoot, recursive: false, copyFile);

            // All files are whole; now they get their places
            var places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in Directory.EnumerateDirectories(stagedFolders).ToList())
                places[Path.GetFileName(dir)] = PutInPlace(dir, to, Path.GetFileName(dir));
            if (Directory.EnumerateFiles(stagedRoot).Any())
                places["."] = PutRootFilesInPlace(stagedRoot, to);

            ContinueInSameSession(from, to, places);

            string renamed = string.Join(", ", places.Where(p => p.Value != p.Key).Select(p => $"'{p.Key}' is now '{p.Value}'"));
            return $"Copied {places.Count} session folder(s) with {pictures} picture(s) from '{from}' to '{to}'. The old folder is unchanged."
                   + (renamed.Length > 0 ? $" Because the name was taken, {renamed}." : string.Empty);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static int CopyFolder(string from, string to, bool recursive, Action<string, string> copyFile)
    {
        Directory.CreateDirectory(to);
        int pictures = 0;
        foreach (string file in Directory.EnumerateFiles(from))
        {
            string name = Path.GetFileName(file);
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            if (!recursive && name.Equals(Path.GetFileName(AppSettings.GetConfigPath(from)), StringComparison.OrdinalIgnoreCase)) continue;

            string copy = Path.Combine(to, name);
            AtomicFile.Retry(() => copyFile(file, copy));
            if (!SameContent(file, copy))
                throw new IOException($"The copy of '{file}' is not the same as the original.");
            if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) pictures++;
        }
        if (recursive)
        {
            foreach (string dir in Directory.EnumerateDirectories(from))
                pictures += CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)), recursive: true, copyFile);
        }
        return pictures;
    }

    /// <summary>Returns the name of the folder in the root.</summary>
    private static string PutInPlace(string staged, string to, string name)
    {
        string free = name;
        for (int i = 2; Directory.Exists(Path.Combine(to, free)) || File.Exists(Path.Combine(to, free)); i++)
        {
            if (HoldsAll(Path.Combine(to, free), staged)) return free; // From a copy that ended before it was remembered
            free = $"{name}-{i}";
        }
        AtomicFile.Retry(() => Directory.Move(staged, Path.Combine(to, free)));
        return free;
    }

    /// <summary>Files straight in the old root go straight in the new one, unless it has such files itself.</summary>
    private static string PutRootFilesInPlace(string staged, string to)
    {
        if (HoldsAll(to, staged)) return ".";
        if (Directory.EnumerateFiles(to, "*.png").Any() ||
            Directory.EnumerateFiles(staged).Any(f => File.Exists(Path.Combine(to, Path.GetFileName(f)))))
            return PutInPlace(staged, to, RootSessionFolder);

        foreach (string file in Directory.EnumerateFiles(staged).ToList())
            AtomicFile.Retry(() => File.Move(file, Path.Combine(to, Path.GetFileName(file))));
        return ".";
    }

    private static void ContinueInSameSession(string from, string to, Dictionary<string, string> places)
    {
        string? last = AppSettings.Load(from).LastSessionFolder;
        if (last == null || !places.ContainsKey(last))
            last = new SessionManager(from).ListSessions()[0].FolderName;

        var settings = AppSettings.Load(File.Exists(AppSettings.GetConfigPath(to)) ? to : from);
        settings.LastSessionFolder = places[last];
        settings.Save(to);
    }

    private static bool HasSessions(string directory) =>
        Directory.Exists(directory) && new SessionManager(directory).ListSessions().Count > 0;

    private static bool HoldsAll(string directory, string staged) =>
        Directory.EnumerateFiles(staged, "*", SearchOption.AllDirectories).All(file =>
        {
            string other = Path.Combine(directory, Path.GetRelativePath(staged, file));
            return File.Exists(other) && SameContent(file, other);
        });

    private static bool SameContent(string a, string b)
    {
        using var fa = OpenShared(a);
        using var fb = OpenShared(b);
        return fa.Length == fb.Length && SHA256.HashData(fa).AsSpan().SequenceEqual(SHA256.HashData(fb));
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static bool SamePath(string? a, string? b) =>
        a != null && b != null &&
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static RootSettings ReadSettings(string path, Action<string>? log)
    {
        if (!File.Exists(path)) return new RootSettings();
        string json = AtomicFile.Retry(() => File.ReadAllText(path));
        try
        {
            return JsonSerializer.Deserialize<RootSettings>(json, TacSimJsonOptions.Pretty) ?? new RootSettings();
        }
        catch (JsonException)
        {
            log?.Invoke($"'{path}' is damaged and is ignored.");
            return new RootSettings();
        }
    }

    private static void WriteSettings(string path, RootSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.Write(path, JsonSerializer.Serialize(settings, TacSimJsonOptions.Pretty));
    }
}
