using System.Text;
using System.Text.Json;
using TacSimShot.App;
using TacSimShot.Capture;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        WindowCapture.EnsurePerMonitorDpiAwareness();

        string? outDir = null;
        string? sessionName = null;
        string? value;
        var overrides = new SettingsOverrides();
        bool runOnce = false;
        bool runHeadless = false;
        bool rebuildIndex = false;
        string? inspectPath = null;
        string? inspectChunk = null;
        string? extractPath = null;
        string? extractOutDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            switch (a)
            {
                case "-h":
                case "--help":
                    PrintHelp();
                    return 0;
                case "--once":
                    runOnce = true;
                    break;
                case "--headless":
                case "--tray":
                    runHeadless = true;
                    break;
                case "--rebuild-index":
                    rebuildIndex = true;
                    break;
                case "--no-memory":
                    overrides.EnableMemory = false;
                    break;
                case "--no-ocr":
                    overrides.EnableOcr = false;
                    break;
                case "--no-toast":
                    overrides.ShowToast = false;
                    break;
                case "--silent":
                    overrides.PlaySound = false;
                    break;
                case "--out":
                    if (!TryNextArg(args, ref i, a, out outDir)) return 2;
                    break;
                case "--session":
                    if (!TryNextArg(args, ref i, a, out sessionName)) return 2;
                    break;
                case "--hotkey":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.CaptureHotkey = value;
                    break;
                case "--undo-hotkey":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.UndoHotkey = value;
                    break;
                case "--process":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.ProcessName = value;
                    break;
                case "--title":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.WindowTitleFilter = value;
                    break;
                case "--inspect":
                    if (!TryNextArg(args, ref i, a, out inspectPath)) return 2;
                    break;
                case "--chunk":
                    if (!TryNextArg(args, ref i, a, out inspectChunk)) return 2;
                    break;
                case "--extract":
                    if (!TryNextArg(args, ref i, a, out extractPath)) return 2;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
                        extractOutDir = args[++i];
                    break;
                default:
                    Console.Error.WriteLine($"Unknown argument: {a}. Use --help for usage.");
                    return 2;
            }
        }

        if (!string.IsNullOrEmpty(inspectPath))
            return RunInspect(inspectPath, inspectChunk);

        if (!string.IsNullOrEmpty(extractPath))
            return RunExtract(extractPath, extractOutDir);

        try
        {
            return Run(outDir, sessionName, overrides, rebuildIndex, runOnce, runHeadless);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int Run(string? outDir, string? sessionName, SettingsOverrides overrides, bool rebuildIndex, bool runOnce, bool runHeadless)
    {
        var places = RootPlaces.OfThisMachine(FindRepoRootOrCwd());
        var root = ShotsRoot.Resolve(outDir, places, Console.WriteLine);
        string rootDir = root.Directory;
        if (root.Notice != null) Console.WriteLine($"{(root.Failed ? "[warn] " : "")}{root.Notice}");

        if (rebuildIndex)
            return RebuildIndex(rootDir, sessionName);

        var saved = AppSettings.Load(rootDir);
        var settings = overrides.ApplyTo(saved);

        var captureOpts = new CaptureOptions(
            ProcessName: settings.ProcessName,
            WindowTitleFilter: settings.WindowTitleFilter,
            EnableMemory: settings.EnableMemory,
            EnableOcr: settings.EnableOcr);

        if (runOnce)
        {
            var mgr = new SessionManager(rootDir);
            SessionStore store = !string.IsNullOrWhiteSpace(sessionName)
                ? mgr.OpenSession(sessionName)
                : new SessionStore(rootDir, Path.GetFileName(rootDir));
            return RunOnce(store, captureOpts);
        }

        using var instance = RootInstance.TryTake(rootDir);
        if (instance == null)
        {
            Console.WriteLine($"tacsim-shot is already open on '{rootDir}'. Its window comes to the front, or look for its icon in the tray.");
            return runHeadless ? 1 : 0;
        }
        if (!string.IsNullOrWhiteSpace(overrides.CaptureHotkey) && HotkeyParser.TryParse(overrides.CaptureHotkey, out _, out _))
        {
            saved.CaptureHotkey = overrides.CaptureHotkey;
            saved.Save(rootDir);
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (runHeadless)
        {
            if (!HotkeyParser.TryParse(settings.CaptureHotkey, out var capHotkey, out string? capErr) || capHotkey == null)
            {
                Console.Error.WriteLine($"Invalid --hotkey: {capErr}");
                return 2;
            }

            HotkeyBinding? undoHotkey = null;
            if (!string.Equals(settings.UndoHotkey, "none", StringComparison.OrdinalIgnoreCase))
            {
                if (!HotkeyParser.TryParse(settings.UndoHotkey, out undoHotkey, out string? undoErr))
                {
                    Console.Error.WriteLine($"Invalid --undo-hotkey: {undoErr}");
                    return 2;
                }
            }

            var mgr = new SessionManager(rootDir);
            SessionStore store = !string.IsNullOrWhiteSpace(sessionName)
                ? mgr.OpenSession(sessionName)
                : new SessionStore(rootDir, Path.GetFileName(rootDir));

            try
            {
                using var daemon = new TrayDaemonApp(new DaemonConfig
                {
                    Store = store,
                    CaptureOptions = captureOpts,
                    CaptureHotkey = capHotkey,
                    UndoHotkey = undoHotkey,
                    ShowToast = settings.ShowToast,
                    PlaySound = settings.PlaySound
                });
                Application.Run(daemon);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
                return 1;
            }
        }

        // Default: Launch full Studio UI window (with active global hotkeys, tray icon, live filmstrip & panel inspector)
        try
        {
            using var studio = new MainStudioForm(new StudioStart(
                rootDir, saved, overrides, sessionName, instance, places.SettingsPath, root.Notice, root.Failed));
            Application.Run(studio);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Studio UI error: {ex.Message}");
            return 1;
        }
    }

    /// <summary>Rebuilds one session, or all of the root when none is named.</summary>
    private static int RebuildIndex(string rootDir, string? sessionName)
    {
        var mgr = new SessionManager(rootDir);
        var folders = mgr.ListSessions().Select(s => s.FullPath).ToList();
        if (!string.IsNullOrWhiteSpace(sessionName))
        {
            string? folder = mgr.FindSession(sessionName);
            if (folder == null)
            {
                Console.Error.WriteLine($"Session '{sessionName}' not found in '{rootDir}'.");
                return 1;
            }
            folders = [folder];
        }

        int exitCode = 0;
        foreach (string folder in folders)
        {
            var store = new SessionStore(folder);
            if (store.Notice != null) Console.WriteLine(store.Notice);
            store.RebuildIndex();
            if (store.LastWarning != null)
            {
                Console.Error.WriteLine(store.LastWarning);
                exitCode = 1;
                continue;
            }
            Console.WriteLine($"Rebuilt {store.IndexHtmlPath} ({store.Manifest.Shots.Count} shots).");
        }
        return exitCode;
    }

    private static int RunOnce(SessionStore store, CaptureOptions opts)
    {
        try
        {
            var shot = CaptureOrchestrator.CaptureOnceAsync(store, opts).GetAwaiter().GetResult();
            var m = shot.Meta;
            Console.WriteLine($"Saved #{m.Sequence:D3}: {shot.FilePath}");
            foreach (string? warning in new[] { shot.PictureWarning, store.LastWarning })
                if (warning != null) Console.WriteLine($"  [warn] {warning}");
            Console.WriteLine($"  Title      : {m.InferredTitle}");
            Console.WriteLine($"  Location   : {m.Location}{(m.RoomId != null ? $" ({m.RoomId})" : "")}");
            Console.WriteLine($"  Stage      : {m.Stage ?? "(unknown)"} | Naming: {m.NamingSource}");
            Console.WriteLine($"  OpenModals : {(m.OpenModals.Count > 0 ? string.Join(", ", m.OpenModals) : "(none)")}");
            Console.WriteLine($"  Window     : {m.Window.Width}x{m.Window.Height} @ {m.Window.Dpi} DPI ({m.Window.CaptureMethod})");
            Console.WriteLine($"  Memory     : {(m.Diagnostics.MemoryAttached ? $"OK ({m.PanelFeedKeys.Count} panel feeds, {m.AdvertisedPanelCount} advertised)" : m.Diagnostics.MemoryStatus)}");
            Console.WriteLine($"  Vision/OCR : {m.Diagnostics.OcrLineCount} lines, UI coverage {m.Diagnostics.UiCoverageRatio:P1}");
            Console.WriteLine($"  Chunks     : {string.Join(", ", shot.Entry.ChunksPresent)}");
            Console.WriteLine($"  Timing     : total {shot.TotalMs} ms (capture {m.Diagnostics.CaptureMs} ms, mem {m.Diagnostics.MemoryReadMs} ms, vision {m.Diagnostics.VisionMs} ms)");
            Console.WriteLine($"  Gallery    : {store.IndexHtmlPath}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Capture failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunInspect(string pngPath, string? chunkName)
    {
        if (!File.Exists(pngPath))
        {
            Console.Error.WriteLine($"File not found: {pngPath}");
            return 1;
        }

        var chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
        if (!string.IsNullOrEmpty(chunkName))
        {
            if (!chunks.TryGetValue(chunkName, out var c))
            {
                Console.Error.WriteLine($"Chunk '{chunkName}' not found. Available chunks: {string.Join(", ", chunks.Keys)}");
                return 1;
            }
            try
            {
                using var doc = JsonDocument.Parse(c.Text);
                Console.WriteLine(JsonSerializer.Serialize(doc.RootElement, TacSimJsonOptions.Pretty));
            }
            catch
            {
                Console.WriteLine(c.Text);
            }
            return 0;
        }

        Console.WriteLine($"PNG: {Path.GetFullPath(pngPath)} ({new FileInfo(pngPath).Length:N0} bytes)");
        Console.WriteLine($"Embedded text chunks ({chunks.Count}):");
        foreach (var kv in chunks)
        {
            Console.WriteLine($"  - {kv.Key,-16} {(kv.Value.Compressed ? "iTXt(zlib)" : "iTXt(raw) "),-10} {kv.Value.Text.Length,9:N0} UTF-8 chars");
        }

        if (chunks.TryGetValue(PngChunkKeywords.Meta, out var metaChunk))
        {
            Console.WriteLine();
            Console.WriteLine("--- tacsim.meta ---");
            Console.WriteLine(metaChunk.Text);
        }
        return 0;
    }

    private static int RunExtract(string pngPath, string? outDir)
    {
        if (!File.Exists(pngPath))
        {
            Console.Error.WriteLine($"File not found: {pngPath}");
            return 1;
        }

        string fullPng = Path.GetFullPath(pngPath);
        string destDir = string.IsNullOrEmpty(outDir) ? Path.GetDirectoryName(fullPng)! : Path.GetFullPath(outDir);
        Directory.CreateDirectory(destDir);
        string stem = Path.GetFileNameWithoutExtension(fullPng);

        var chunks = PngMetadataCodec.ReadTextChunksFromFile(fullPng);
        foreach (var kv in chunks)
        {
            string outFile = Path.Combine(destDir, $"{stem}.{kv.Key}.json");
            string content = kv.Value.Text;
            try
            {
                using var doc = JsonDocument.Parse(content);
                content = JsonSerializer.Serialize(doc.RootElement, TacSimJsonOptions.Pretty);
            }
            catch { }
            File.WriteAllText(outFile, content, new UTF8Encoding(false));
            Console.WriteLine($"Wrote {outFile}");
        }
        return 0;
    }

    private static string FindRepoRootOrCwd()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) ||
                File.Exists(Path.Combine(dir.FullName, ".git")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    private static bool TryNextArg(string[] args, ref int index, string flag, out string? value)
    {
        if (index + 1 >= args.Length)
        {
            Console.Error.WriteLine($"Missing value after {flag}.");
            value = null;
            return false;
        }
        value = args[++index];
        return true;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
tacsim-shot — Windows Studio UI & client-panel collector for TacSim 3D design sessions

USAGE:
  tacsim-shot [options]                      Launch Studio UI (live filmstrip, inspector, sessions, hotkeys)
  tacsim-shot --headless [options]           Run tray-only global hotkey daemon without main window
  tacsim-shot --once [options]               Take one screenshot immediately and exit
  tacsim-shot --inspect <png> [--chunk <k>]  Print embedded PNG iTXt metadata chunks
  tacsim-shot --extract <png> [outDir]       Extract all embedded tacsim.* PNG chunks to .json files
  tacsim-shot --rebuild-index [options]      Regenerate index.html of --session, or of all sessions; PNG files
                                             that manifest.json does not list are added to it

OPTIONS:
  --hotkey <chord>       Global capture hotkey (default: F4; persisted in tacsim-shot.config.json)
                         Hotkeys work only while the game or the studio is in front
  --undo-hotkey <chord>  Global undo-last-shot hotkey (default: Ctrl+Shift+Back, or 'none')
  --out <dir>            Root sessions directory for this run (default: the folder chosen in the options,
                         else %USERPROFILE%\Pictures\tacsim_shots)
  --session <name>       Open or create a named session subfolder under --out
  --process <name>       Target process name (default: RustMUSH_TacSim)
  --title <substring>    Fallback title match, for Unity windows only (default: TacSim 3D)
  --no-memory            Disable read-only Mono memory interrogation (OCR + CV only)
  --no-ocr               Disable Windows WinRT OCR (pixel CV + memory only)
  --no-toast             Disable floating confirmation toast overlay
  --silent               Disable audio capture cue

EMBEDDED PNG iTXt CHUNKS:
  tacsim.schema   Chunk index & schema version (uncompressed UTF-8 JSON)
  tacsim.meta     Sequence, inferred title/slug, designNote, location, room, modals, diagnostics (raw)
  tacsim.hud      Full HUD chrome, open modals, active tabs, banners, quick slots, chat log (zlib)
  tacsim.panels   All live MushWsClient._panelFeeds, roomView, questsPanel, tradeAndShipState (zlib)
  tacsim.vision   WinRT OCR bounding boxes, HUD zones, CV panel boxes, UI coverage ratio (zlib)
""");
    }
}
