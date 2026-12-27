using System.Text;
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
        string path = GetConfigPath(rootDirectory);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, TacSimJsonOptions.Pretty), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
