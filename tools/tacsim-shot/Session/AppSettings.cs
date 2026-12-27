using System.Text.Json;
using TacSimShot.Models;

namespace TacSimShot.Session;

/// <summary>
/// Persisted user preferences for the TacSim Shot Studio UI and CLI daemon.
/// Stored as tacsim-shot.config.json in the root output directory.
/// </summary>
public sealed class AppSettings
{
    public string CaptureHotkey { get; set; } = "F4";
    public string UndoHotkey { get; set; } = "Ctrl+Shift+Back";
    public string ProcessName { get; set; } = "RustMUSH_TacSim";
    public string WindowTitleFilter { get; set; } = "TacSim 3D";
    public bool EnableMemory { get; set; } = true;
    public bool EnableOcr { get; set; } = true;
    public bool ShowToast { get; set; } = true;
    public bool PlaySound { get; set; } = true;
    public bool FollowLatestShot { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = false;
    public string? LastSessionFolder { get; set; }

    public AppSettings Clone() => new()
    {
        CaptureHotkey = CaptureHotkey,
        UndoHotkey = UndoHotkey,
        ProcessName = ProcessName,
        WindowTitleFilter = WindowTitleFilter,
        EnableMemory = EnableMemory,
        EnableOcr = EnableOcr,
        ShowToast = ShowToast,
        PlaySound = PlaySound,
        FollowLatestShot = FollowLatestShot,
        MinimizeToTrayOnClose = MinimizeToTrayOnClose,
        LastSessionFolder = LastSessionFolder
    };

    /// <summary>
    /// The settings to save after the options dialog: only what was changed there. A switch of the
    /// command line that the dialog showed stays out of the file.
    /// </summary>
    public static AppSettings WithDialogChanges(AppSettings saved, AppSettings shown, AppSettings result)
    {
        static T Pick<T>(T saved, T shown, T result) =>
            EqualityComparer<T>.Default.Equals(shown, result) ? saved : result;

        return new()
        {
            CaptureHotkey = Pick(saved.CaptureHotkey, shown.CaptureHotkey, result.CaptureHotkey),
            UndoHotkey = Pick(saved.UndoHotkey, shown.UndoHotkey, result.UndoHotkey),
            ProcessName = Pick(saved.ProcessName, shown.ProcessName, result.ProcessName),
            WindowTitleFilter = Pick(saved.WindowTitleFilter, shown.WindowTitleFilter, result.WindowTitleFilter),
            EnableMemory = Pick(saved.EnableMemory, shown.EnableMemory, result.EnableMemory),
            EnableOcr = Pick(saved.EnableOcr, shown.EnableOcr, result.EnableOcr),
            ShowToast = Pick(saved.ShowToast, shown.ShowToast, result.ShowToast),
            PlaySound = Pick(saved.PlaySound, shown.PlaySound, result.PlaySound),
            FollowLatestShot = Pick(saved.FollowLatestShot, shown.FollowLatestShot, result.FollowLatestShot),
            MinimizeToTrayOnClose = Pick(saved.MinimizeToTrayOnClose, shown.MinimizeToTrayOnClose, result.MinimizeToTrayOnClose),
            LastSessionFolder = Pick(saved.LastSessionFolder, shown.LastSessionFolder, result.LastSessionFolder)
        };
    }

    public static string GetConfigPath(string rootDirectory) =>
        Path.Combine(Path.GetFullPath(rootDirectory), "tacsim-shot.config.json");

    public static AppSettings Load(string rootDirectory)
    {
        string path = GetConfigPath(rootDirectory);
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), TacSimJsonOptions.Pretty)
                   ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(string rootDirectory)
    {
        Directory.CreateDirectory(rootDirectory);
        AtomicFile.Write(GetConfigPath(rootDirectory), JsonSerializer.Serialize(this, TacSimJsonOptions.Pretty));
    }
}

/// <summary>
/// Switches of the command line. They hold for one run and are never saved, except the capture
/// hotkey, which the help text promises to keep.
/// </summary>
public sealed class SettingsOverrides
{
    public string? CaptureHotkey { get; set; }
    public string? UndoHotkey { get; set; }
    public string? ProcessName { get; set; }
    public string? WindowTitleFilter { get; set; }
    public bool? EnableMemory { get; set; }
    public bool? EnableOcr { get; set; }
    public bool? ShowToast { get; set; }
    public bool? PlaySound { get; set; }

    /// <summary>The settings for this run; <paramref name="saved"/> stays as it is.</summary>
    public AppSettings ApplyTo(AppSettings saved)
    {
        var run = saved.Clone();
        if (!string.IsNullOrWhiteSpace(CaptureHotkey)) run.CaptureHotkey = CaptureHotkey;
        if (!string.IsNullOrWhiteSpace(UndoHotkey)) run.UndoHotkey = UndoHotkey;
        if (!string.IsNullOrWhiteSpace(ProcessName)) run.ProcessName = ProcessName;
        if (!string.IsNullOrWhiteSpace(WindowTitleFilter)) run.WindowTitleFilter = WindowTitleFilter;
        run.EnableMemory = EnableMemory ?? run.EnableMemory;
        run.EnableOcr = EnableOcr ?? run.EnableOcr;
        run.ShowToast = ShowToast ?? run.ShowToast;
        run.PlaySound = PlaySound ?? run.PlaySound;
        return run;
    }
}
