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
    public string RecordHotkey { get; set; } = "Ctrl+Shift+F4";
    public string ReplayHotkey { get; set; } = "Ctrl+Alt+F4";
    public int ReplayBufferSeconds { get; set; } = 15;
    public int AutoSnapDebounceMs { get; set; } = 650;
    public int VideoFps { get; set; } = 24;
    public string ProcessName { get; set; } = "RustMUSH_TacSim";
    public string WindowTitleFilter { get; set; } = "TacSim 3D";
    public bool EnableMemory { get; set; } = true;
    public bool EnableOcr { get; set; } = true;
    public bool ShowToast { get; set; } = true;
    public bool PlaySound { get; set; } = true;
    public bool FollowLatestShot { get; set; } = true;
    public bool AutoCopyToClipboard { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = false;
    public string? LastSessionFolder { get; set; }
    public string? RepoRootPath { get; set; }
    public string? CatalogPlayerPath { get; set; }
    public string? AssetVaultPath { get; set; }
    public string ManualCaptureSource { get; set; } = "Unity";
    public int WebBridgePort { get; set; } = 47832;
    public string? WebBridgeToken { get; set; }

    public AppSettings Clone() => new()
    {
        CaptureHotkey = CaptureHotkey,
        UndoHotkey = UndoHotkey,
        RecordHotkey = RecordHotkey,
        ReplayHotkey = ReplayHotkey,
        ReplayBufferSeconds = ReplayBufferSeconds,
        AutoSnapDebounceMs = AutoSnapDebounceMs,
        VideoFps = VideoFps,
        ProcessName = ProcessName,
        WindowTitleFilter = WindowTitleFilter,
        EnableMemory = EnableMemory,
        EnableOcr = EnableOcr,
        ShowToast = ShowToast,
        PlaySound = PlaySound,
        FollowLatestShot = FollowLatestShot,
        AutoCopyToClipboard = AutoCopyToClipboard,
        MinimizeToTrayOnClose = MinimizeToTrayOnClose,
        LastSessionFolder = LastSessionFolder,
        RepoRootPath = RepoRootPath,
        CatalogPlayerPath = CatalogPlayerPath,
        AssetVaultPath = AssetVaultPath,
        ManualCaptureSource = ManualCaptureSource,
        WebBridgePort = WebBridgePort,
        WebBridgeToken = WebBridgeToken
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
            RecordHotkey = Pick(saved.RecordHotkey, shown.RecordHotkey, result.RecordHotkey),
            ReplayHotkey = Pick(saved.ReplayHotkey, shown.ReplayHotkey, result.ReplayHotkey),
            ReplayBufferSeconds = Pick(saved.ReplayBufferSeconds, shown.ReplayBufferSeconds, result.ReplayBufferSeconds),
            AutoSnapDebounceMs = Pick(saved.AutoSnapDebounceMs, shown.AutoSnapDebounceMs, result.AutoSnapDebounceMs),
            VideoFps = Pick(saved.VideoFps, shown.VideoFps, result.VideoFps),
            ProcessName = Pick(saved.ProcessName, shown.ProcessName, result.ProcessName),
            WindowTitleFilter = Pick(saved.WindowTitleFilter, shown.WindowTitleFilter, result.WindowTitleFilter),
            EnableMemory = Pick(saved.EnableMemory, shown.EnableMemory, result.EnableMemory),
            EnableOcr = Pick(saved.EnableOcr, shown.EnableOcr, result.EnableOcr),
            ShowToast = Pick(saved.ShowToast, shown.ShowToast, result.ShowToast),
            PlaySound = Pick(saved.PlaySound, shown.PlaySound, result.PlaySound),
            FollowLatestShot = Pick(saved.FollowLatestShot, shown.FollowLatestShot, result.FollowLatestShot),
            AutoCopyToClipboard = Pick(saved.AutoCopyToClipboard, shown.AutoCopyToClipboard, result.AutoCopyToClipboard),
            MinimizeToTrayOnClose = Pick(saved.MinimizeToTrayOnClose, shown.MinimizeToTrayOnClose, result.MinimizeToTrayOnClose),
            LastSessionFolder = Pick(saved.LastSessionFolder, shown.LastSessionFolder, result.LastSessionFolder),
            RepoRootPath = Pick(saved.RepoRootPath, shown.RepoRootPath, result.RepoRootPath),
            CatalogPlayerPath = Pick(saved.CatalogPlayerPath, shown.CatalogPlayerPath, result.CatalogPlayerPath),
            AssetVaultPath = Pick(saved.AssetVaultPath, shown.AssetVaultPath, result.AssetVaultPath),
            ManualCaptureSource = Pick(saved.ManualCaptureSource, shown.ManualCaptureSource, result.ManualCaptureSource),
            WebBridgePort = Pick(saved.WebBridgePort, shown.WebBridgePort, result.WebBridgePort),
            WebBridgeToken = Pick(saved.WebBridgeToken, shown.WebBridgeToken, result.WebBridgeToken)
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
    public string? RecordHotkey { get; set; }
    public int? VideoFps { get; set; }
    public string? ProcessName { get; set; }
    public string? WindowTitleFilter { get; set; }
    public bool? EnableMemory { get; set; }
    public bool? EnableOcr { get; set; }
    public bool? ShowToast { get; set; }
    public bool? PlaySound { get; set; }
    public bool? AutoCopyToClipboard { get; set; }
    public string? RepoRootPath { get; set; }
    public string? CatalogPlayerPath { get; set; }
    public string? AssetVaultPath { get; set; }
    public string? ManualCaptureSource { get; set; }
    public int? WebBridgePort { get; set; }

    /// <summary>The settings for this run; <paramref name="saved"/> stays as it is.</summary>
    public AppSettings ApplyTo(AppSettings saved)
    {
        var run = saved.Clone();
        if (!string.IsNullOrWhiteSpace(CaptureHotkey)) run.CaptureHotkey = CaptureHotkey;
        if (!string.IsNullOrWhiteSpace(UndoHotkey)) run.UndoHotkey = UndoHotkey;
        if (!string.IsNullOrWhiteSpace(RecordHotkey)) run.RecordHotkey = RecordHotkey;
        if (VideoFps.HasValue) run.VideoFps = Math.Clamp(VideoFps.Value, 5, 60);
        if (!string.IsNullOrWhiteSpace(ProcessName)) run.ProcessName = ProcessName;
        if (!string.IsNullOrWhiteSpace(WindowTitleFilter)) run.WindowTitleFilter = WindowTitleFilter;
        run.EnableMemory = EnableMemory ?? run.EnableMemory;
        run.EnableOcr = EnableOcr ?? run.EnableOcr;
        run.ShowToast = ShowToast ?? run.ShowToast;
        run.PlaySound = PlaySound ?? run.PlaySound;
        run.AutoCopyToClipboard = AutoCopyToClipboard ?? run.AutoCopyToClipboard;
        if (!string.IsNullOrWhiteSpace(RepoRootPath)) run.RepoRootPath = RepoRootPath;
        if (!string.IsNullOrWhiteSpace(CatalogPlayerPath)) run.CatalogPlayerPath = CatalogPlayerPath;
        if (!string.IsNullOrWhiteSpace(AssetVaultPath)) run.AssetVaultPath = AssetVaultPath;
        if (!string.IsNullOrWhiteSpace(ManualCaptureSource)) run.ManualCaptureSource = ManualCaptureSource;
        if (WebBridgePort.HasValue) run.WebBridgePort = Math.Clamp(WebBridgePort.Value, 1024, 65535);
        return run;
    }
}
