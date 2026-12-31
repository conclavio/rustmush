using System.Text;
using System.Text.Json;
using TacSimShot.App;
using TacSimShot.Audit;
using TacSimShot.Capture;
using TacSimShot.Catalog;
using TacSimShot.Compare;
using TacSimShot.Export;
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
        bool runCatalog = false;
        bool buildCatalogPlayer = false;
        bool importUnityAssets = false;
        bool buildAllTargets = false;
        bool debugServerBuild = false;
        bool captureW11Term = false;
        int? w11TermPaneId = null;
        string? waitTuiPointer = null;
        string? waitTuiEquals = null;
        string? waitTuiEqualsJson = null;
        int? waitTuiTimeoutSeconds = null;
        string? catalogOnly = null;
        string? catalogSizes = null;
        string? catalogRunnerMode = null;
        double? recordSeconds = null;
        string? regionSpec = null;
        string? inspectPath = null;
        string? inspectChunk = null;
        string? extractPath = null;
        string? extractOutDir = null;
        string? compareSessionA = null;
        string? compareSessionB = null;
        string? paritySessions = null;
        string? aspectMatrixSessions = null;
        string? triptychOutDir = null;
        string? reportOutPath = null;
        bool runAudit = false;
        bool runStyleDna = false;
        string? tokensOutDir = null;
        bool runIa = false;
        string? briefOutPath = null;
        string? briefScreensSpec = null;
        string? globalSearchQuery = null;
        string? ghostMockupPath = null;
        int ghostOpacityPct = 35;
        bool pinBaseline = false;
        bool checkBaseline = false;
        string? baselineSessionName = null;
        bool runShowcase = false;
        string? showcaseBefore = null;
        string? showcaseAfter = null;
        string? showcaseOut = null;
        bool runFlow = false;
        string? mermaidOutPath = null;
        string? flowHtmlOutPath = null;
        string? exportPackOut = null;
        string? exportGifSrc = null;
        string? exportGifOut = null;
        double gifStart = 0;
        double gifEnd = 0;
        int gifFps = 10;
        int gifWidth = 960;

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
                case "--catalog":
                    runCatalog = true;
                    break;
                case "--build-catalog-player":
                    buildCatalogPlayer = true;
                    break;
                case "--import-assets":
                    importUnityAssets = true;
                    break;
                case "--asset-vault":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.AssetVaultPath = value;
                    break;
                case "--build-all":
                    buildAllTargets = true;
                    break;
                case "--debug-server":
                    debugServerBuild = true;
                    break;
                case "--capture-w11term":
                    captureW11Term = true;
                    break;
                case "--pane":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out int paneNum) || paneNum <= 0)
                    {
                        Console.Error.WriteLine($"Invalid --pane '{value}': expected positive pane ID.");
                        return 2;
                    }
                    w11TermPaneId = paneNum;
                    break;
                case "--wait-tui-pointer":
                    if (!TryNextArg(args, ref i, a, out waitTuiPointer)) return 2;
                    break;
                case "--wait-tui-equals":
                    if (!TryNextArg(args, ref i, a, out waitTuiEquals)) return 2;
                    break;
                case "--wait-tui-equals-json":
                    if (!TryNextArg(args, ref i, a, out waitTuiEqualsJson)) return 2;
                    break;
                case "--wait-tui-timeout":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out int waitSec) ||
                        waitSec < W11TermTuiWaitSpec.MinTimeoutSeconds ||
                        waitSec > W11TermTuiWaitSpec.MaxTimeoutSeconds)
                    {
                        Console.Error.WriteLine($"Invalid --wait-tui-timeout '{value}': expected integer {W11TermTuiWaitSpec.MinTimeoutSeconds}..{W11TermTuiWaitSpec.MaxTimeoutSeconds}.");
                        return 2;
                    }
                    waitTuiTimeoutSeconds = waitSec;
                    break;
                case "--target":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.ManualCaptureSource = value;
                    break;
                case "--web-bridge-port":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out int portNum) || portNum < 1024 || portNum > 65535)
                    {
                        Console.Error.WriteLine($"Invalid --web-bridge-port '{value}': expected integer 1024..65535.");
                        return 2;
                    }
                    overrides.WebBridgePort = portNum;
                    break;
                case "--runner":
                    if (!TryNextArg(args, ref i, a, out catalogRunnerMode)) return 2;
                    break;
                case "--catalog-player":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.CatalogPlayerPath = value;
                    break;
                case "--only":
                    if (!TryNextArg(args, ref i, a, out catalogOnly)) return 2;
                    break;
                case "--sizes":
                    if (!TryNextArg(args, ref i, a, out catalogSizes)) return 2;
                    break;
                case "--repo":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.RepoRootPath = value;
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
                case "--auto-copy":
                    overrides.AutoCopyToClipboard = true;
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
                case "--record-hotkey":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    overrides.RecordHotkey = value;
                    break;
                case "--fps":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out int fpsVal) || fpsVal < 5 || fpsVal > 60)
                    {
                        Console.Error.WriteLine($"Invalid --fps '{value}': expected integer 5..60.");
                        return 2;
                    }
                    overrides.VideoFps = fpsVal;
                    break;
                case "--region":
                    if (!TryNextArg(args, ref i, a, out regionSpec)) return 2;
                    break;
                case "--record-seconds":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out double recSec) || recSec <= 0 || recSec > 3600)
                    {
                        Console.Error.WriteLine($"Invalid --record-seconds '{value}': expected positive number of seconds.");
                        return 2;
                    }
                    recordSeconds = recSec;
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
                case "--compare":
                    if (!TryNextArg(args, ref i, a, out compareSessionA)) return 2;
                    if (!TryNextArg(args, ref i, a, out compareSessionB)) return 2;
                    break;
                case "--parity":
                    if (!TryNextArg(args, ref i, a, out paritySessions)) return 2;
                    break;
                case "--aspect-matrix":
                    if (!TryNextArg(args, ref i, a, out aspectMatrixSessions)) return 2;
                    break;
                case "--triptych":
                    if (!TryNextArg(args, ref i, a, out triptychOutDir)) return 2;
                    break;
                case "--report":
                    if (!TryNextArg(args, ref i, a, out reportOutPath)) return 2;
                    break;
                case "--audit":
                    runAudit = true;
                    break;
                case "--style-dna":
                    runStyleDna = true;
                    break;
                case "--tokens":
                    if (!TryNextArg(args, ref i, a, out tokensOutDir)) return 2;
                    break;
                case "--ia":
                    runIa = true;
                    break;
                case "--brief":
                    if (!TryNextArg(args, ref i, a, out briefOutPath)) return 2;
                    break;
                case "--screens":
                    if (!TryNextArg(args, ref i, a, out briefScreensSpec)) return 2;
                    break;
                case "--search":
                    if (!TryNextArg(args, ref i, a, out globalSearchQuery, allowEmpty: true)) return 2;
                    break;
                case "--ghost":
                    if (!TryNextArg(args, ref i, a, out ghostMockupPath)) return 2;
                    break;
                case "--opacity":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out ghostOpacityPct) || ghostOpacityPct < 10 || ghostOpacityPct > 85)
                    {
                        Console.Error.WriteLine($"Invalid --opacity '{value}': expected integer 10..85.");
                        return 2;
                    }
                    break;
                case "--pin-baseline":
                    pinBaseline = true;
                    break;
                case "--check-baseline":
                    checkBaseline = true;
                    break;
                case "--baseline":
                    if (!TryNextArg(args, ref i, a, out baselineSessionName)) return 2;
                    break;
                case "--showcase":
                    runShowcase = true;
                    if (!TryNextArg(args, ref i, a, out showcaseBefore)) return 2;
                    if (!TryNextArg(args, ref i, a, out showcaseAfter)) return 2;
                    if (!TryNextArg(args, ref i, a, out showcaseOut)) return 2;
                    break;
                case "--flow":
                    runFlow = true;
                    break;
                case "--mermaid":
                    if (!TryNextArg(args, ref i, a, out mermaidOutPath)) return 2;
                    break;
                case "--html":
                    if (!TryNextArg(args, ref i, a, out flowHtmlOutPath)) return 2;
                    break;
                case "--export-pack":
                    if (!TryNextArg(args, ref i, a, out exportPackOut)) return 2;
                    break;
                case "--export-gif":
                    if (!TryNextArg(args, ref i, a, out exportGifSrc)) return 2;
                    if (!TryNextArg(args, ref i, a, out exportGifOut)) return 2;
                    break;
                case "--start":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out gifStart) ||
                        !double.IsFinite(gifStart) || gifStart < 0)
                    {
                        Console.Error.WriteLine($"Invalid --start '{value}': expected non-negative number of seconds.");
                        return 2;
                    }
                    break;
                case "--end":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out gifEnd) ||
                        !double.IsFinite(gifEnd) || gifEnd < 0)
                    {
                        Console.Error.WriteLine($"Invalid --end '{value}': expected non-negative number of seconds.");
                        return 2;
                    }
                    break;
                case "--gif-fps":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out gifFps) || gifFps < 2 || gifFps > 20)
                    {
                        Console.Error.WriteLine($"Invalid --gif-fps '{value}': expected integer 2..20.");
                        return 2;
                    }
                    break;
                case "--gif-width":
                    if (!TryNextArg(args, ref i, a, out value)) return 2;
                    if (!int.TryParse(value, out gifWidth) || (gifWidth != 0 && (gifWidth < 16 || gifWidth > 8192)))
                    {
                        Console.Error.WriteLine($"Invalid --gif-width '{value}': expected 0 (original width) or integer 16..8192.");
                        return 2;
                    }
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

        if (!string.IsNullOrWhiteSpace(exportGifSrc) && !string.IsNullOrWhiteSpace(exportGifOut) &&
            gifEnd > 0 && gifEnd <= gifStart)
        {
            Console.Error.WriteLine($"Invalid GIF range: --end ({gifEnd}) must be greater than --start ({gifStart}).");
            return 2;
        }

        W11TermTuiWaitSpec? w11TermWaitSpec = null;
        bool hasAnyWaitFlag = waitTuiPointer != null || waitTuiEquals != null || waitTuiEqualsJson != null || waitTuiTimeoutSeconds.HasValue;
        if (hasAnyWaitFlag)
        {
            if (!captureW11Term)
            {
                Console.Error.WriteLine("--wait-tui-* options require --capture-w11term.");
                return 2;
            }
            if (string.IsNullOrEmpty(waitTuiPointer))
            {
                Console.Error.WriteLine("--wait-tui-* requires --wait-tui-pointer </PATH>.");
                return 2;
            }
            if (waitTuiEquals != null && waitTuiEqualsJson != null)
            {
                Console.Error.WriteLine("Specify either --wait-tui-equals or --wait-tui-equals-json, not both.");
                return 2;
            }
            if (waitTuiEquals == null && waitTuiEqualsJson == null)
            {
                Console.Error.WriteLine("--wait-tui-pointer requires --wait-tui-equals <TEXT> or --wait-tui-equals-json <SCALAR>.");
                return 2;
            }
            try
            {
                int timeoutSec = waitTuiTimeoutSeconds ?? 30;
                w11TermWaitSpec = waitTuiEquals != null
                    ? W11TermTuiWaitSpec.FromString(waitTuiPointer, waitTuiEquals, timeoutSec)
                    : W11TermTuiWaitSpec.FromJsonScalar(waitTuiPointer, waitTuiEqualsJson!, timeoutSec);
            }
            catch (ArgumentException ex)
            {
                Console.Error.WriteLine($"Invalid --wait-tui-* option: {ex.Message}");
                return 2;
            }
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(exportGifSrc) && !string.IsNullOrWhiteSpace(exportGifOut))
            {
                int frames = VideoTrimService.ExportAnimatedGif(exportGifSrc, exportGifOut, gifStart, gifEnd, gifFps, gifWidth);
                Console.WriteLine($"Exported animated GIF ({frames} frames): {Path.GetFullPath(exportGifOut)}");
                return 0;
            }

            if (runShowcase)
            {
                if (string.IsNullOrWhiteSpace(showcaseBefore) || string.IsNullOrWhiteSpace(showcaseAfter) || string.IsNullOrWhiteSpace(showcaseOut))
                {
                    Console.Error.WriteLine("--showcase requires <before.png> <after.png> <out.png|out.gif>.");
                    return 2;
                }
                if (showcaseOut.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                {
                    int frames = ShowcaseGenerator.ExportBeforeAfterWipeGif(showcaseBefore, showcaseAfter, showcaseOut, title: sessionName);
                    Console.WriteLine($"Exported PR Wipe-Reveal GIF ({frames} frames): {Path.GetFullPath(showcaseOut)}");
                }
                else
                {
                    using var bmp = ShowcaseGenerator.RenderBeforeAfterCompositePng(showcaseBefore, showcaseAfter, sessionName ?? "Before vs After");
                    EnsureParentDir(showcaseOut);
                    bmp.Save(showcaseOut, System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine($"Exported PR Before/After PNG: {Path.GetFullPath(showcaseOut)}");
                }
                return 0;
            }

            return Run(outDir, sessionName, overrides, rebuildIndex, runOnce, runHeadless, runCatalog, buildCatalogPlayer, importUnityAssets, buildAllTargets, debugServerBuild, captureW11Term, w11TermPaneId, w11TermWaitSpec, catalogOnly, catalogSizes, catalogRunnerMode, recordSeconds, regionSpec, compareSessionA, compareSessionB, paritySessions, aspectMatrixSessions, triptychOutDir, reportOutPath, runAudit, runStyleDna, tokensOutDir, runIa, briefOutPath, briefScreensSpec, globalSearchQuery, ghostMockupPath, ghostOpacityPct, pinBaseline, checkBaseline, baselineSessionName, runFlow, mermaidOutPath, flowHtmlOutPath, exportPackOut);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int Run(string? outDir, string? sessionName, SettingsOverrides overrides, bool rebuildIndex, bool runOnce, bool runHeadless, bool runCatalog, bool buildCatalogPlayer, bool importUnityAssets, bool buildAllTargets, bool debugServerBuild, bool captureW11Term, int? w11TermPaneId, W11TermTuiWaitSpec? w11TermWaitSpec, string? catalogOnly, string? catalogSizes, string? catalogRunnerMode, double? recordSeconds, string? regionSpec, string? compareSessionA, string? compareSessionB, string? paritySessions, string? aspectMatrixSessions, string? triptychOutDir, string? reportOutPath, bool runAudit, bool runStyleDna, string? tokensOutDir, bool runIa, string? briefOutPath, string? briefScreensSpec, string? globalSearchQuery, string? ghostMockupPath, int ghostOpacityPct, bool pinBaseline, bool checkBaseline, string? baselineSessionName, bool runFlow, string? mermaidOutPath, string? flowHtmlOutPath, string? exportPackOut)
    {
        var places = RootPlaces.OfThisMachine(FindRepoRootOrCwd());
        var root = ShotsRoot.Resolve(outDir, places, Console.WriteLine);
        string rootDir = root.Directory;
        if (root.Notice != null) Console.WriteLine($"{(root.Failed ? "[warn] " : "")}{root.Notice}");

        if (!string.IsNullOrWhiteSpace(compareSessionA) && !string.IsNullOrWhiteSpace(compareSessionB))
            return RunCompareCli(rootDir, compareSessionA, compareSessionB, reportOutPath);

        if (!string.IsNullOrWhiteSpace(paritySessions))
            return RunParityCli(rootDir, paritySessions, reportOutPath);

        if (!string.IsNullOrWhiteSpace(aspectMatrixSessions))
            return RunAspectMatrixCli(rootDir, aspectMatrixSessions, reportOutPath, triptychOutDir);

        if (runAudit)
        {
            var auditSettings = overrides.ApplyTo(AppSettings.Load(rootDir));
            return RunAuditCli(rootDir, sessionName, auditSettings.RepoRootPath, reportOutPath);
        }

        if (runStyleDna || !string.IsNullOrWhiteSpace(tokensOutDir))
        {
            return RunStyleDnaCli(rootDir, sessionName, reportOutPath, tokensOutDir);
        }

        if (runIa || !string.IsNullOrWhiteSpace(briefOutPath))
        {
            return RunInfoArchCli(rootDir, sessionName, reportOutPath, briefOutPath, briefScreensSpec);
        }

        if (!string.IsNullOrWhiteSpace(ghostMockupPath))
        {
            if (!File.Exists(ghostMockupPath))
            {
                Console.Error.WriteLine($"Mockup image not found: {ghostMockupPath}");
                return 1;
            }
            var ghostSettings = overrides.ApplyTo(AppSettings.Load(rootDir));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using var ghost = new LiveGhostOverlayForm(
                Path.GetFullPath(ghostMockupPath),
                WindowCapture.ParseManualCaptureSource(ghostSettings.ManualCaptureSource),
                ghostSettings.ProcessName,
                ghostSettings.WindowTitleFilter,
                ghostOpacityPct / 100.0);
            using var ctx = new ApplicationContext();
            ghost.OverlayClosed += () => ctx.ExitThread();
            ghost.StartTracking();
            Application.Run(ctx);
            return 0;
        }

        if (pinBaseline)
            return RunPinBaselineCli(rootDir, sessionName);

        if (checkBaseline)
        {
            var baseSettings = overrides.ApplyTo(AppSettings.Load(rootDir));
            return RunCheckBaselineCli(rootDir, sessionName, baselineSessionName, baseSettings.RepoRootPath, reportOutPath);
        }

        if (runFlow || !string.IsNullOrWhiteSpace(mermaidOutPath) || !string.IsNullOrWhiteSpace(flowHtmlOutPath))
        {
            var flowSettings = overrides.ApplyTo(AppSettings.Load(rootDir));
            return RunFlowCli(rootDir, sessionName, flowSettings.RepoRootPath, reportOutPath, mermaidOutPath, flowHtmlOutPath);
        }

        if (globalSearchQuery != null)
        {
            var searchSettings = overrides.ApplyTo(AppSettings.Load(rootDir));
            return RunGlobalSearchCli(rootDir, globalSearchQuery, searchSettings.RepoRootPath, reportOutPath);
        }

        if (!string.IsNullOrWhiteSpace(exportPackOut))
        {
            var packSettings = overrides.ApplyTo(AppSettings.Load(rootDir));
            return RunExportPackCli(rootDir, sessionName, packSettings.RepoRootPath, exportPackOut);
        }

        if (rebuildIndex)
            return RebuildIndex(rootDir, sessionName);

        var saved = AppSettings.Load(rootDir);
        var settings = overrides.ApplyTo(saved);

        CaptureRegion? cliRegion = null;
        if (!string.IsNullOrWhiteSpace(regionSpec))
        {
            if (!TryParseCliRegion(regionSpec, settings.ProcessName, settings.WindowTitleFilter, out cliRegion, out string? regErr))
            {
                Console.Error.WriteLine($"Invalid --region: {regErr}");
                return 2;
            }
        }

        var captureOpts = new CaptureOptions(
            ProcessName: settings.ProcessName,
            WindowTitleFilter: settings.WindowTitleFilter,
            EnableMemory: settings.EnableMemory,
            EnableOcr: settings.EnableOcr,
            Region: cliRegion);

        if (importUnityAssets || buildAllTargets)
        {
            return RunWorkspaceBuildCli(settings, importUnityAssets, buildAllTargets, releaseServer: !debugServerBuild);
        }

        if (buildCatalogPlayer)
        {
            return RunBuildCatalogPlayerCli(settings);
        }

        if (captureW11Term)
        {
            var mgr = new SessionManager(rootDir);
            SessionStore store = !string.IsNullOrWhiteSpace(sessionName)
                ? mgr.OpenSession(sessionName)
                : new SessionStore(rootDir, Path.GetFileName(rootDir));
            return RunCaptureW11TermCli(store, settings, w11TermPaneId, w11TermWaitSpec, cliRegion);
        }

        if (runCatalog)
        {
            var mgr = new SessionManager(rootDir);
            string targetName = !string.IsNullOrWhiteSpace(sessionName)
                ? sessionName
                : $"catalog-{DateTime.Now:yyyyMMdd-HHmm}";
            SessionStore store = mgr.OpenSession(targetName);
            return RunCatalogCli(store, settings, catalogOnly, catalogSizes, catalogRunnerMode);
        }

        if (recordSeconds.HasValue)
        {
            var mgr = new SessionManager(rootDir);
            SessionStore store = !string.IsNullOrWhiteSpace(sessionName)
                ? mgr.OpenSession(sessionName)
                : new SessionStore(rootDir, Path.GetFileName(rootDir));
            var recOpts = new VideoRecordOptions(
                ProcessName: settings.ProcessName,
                WindowTitleFilter: settings.WindowTitleFilter,
                EnableMemory: settings.EnableMemory,
                EnableOcr: settings.EnableOcr,
                Region: cliRegion,
                TargetFps: settings.VideoFps);
            return RunRecordSeconds(store, recOpts, recordSeconds.Value);
        }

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

    private static bool TryParseCliRegion(string spec, string processName, string titleFilter, out CaptureRegion? region, out string? error)
    {
        region = null;
        error = null;
        string[] parts = spec.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4 ||
            !int.TryParse(parts[0], out int x) ||
            !int.TryParse(parts[1], out int y) ||
            !int.TryParse(parts[2], out int w) ||
            !int.TryParse(parts[3], out int h) ||
            w < 16 || h < 16)
        {
            error = "Expected 'x,y,width,height' with width,height >= 16.";
            return false;
        }
        var win = WindowCapture.FindTacSimWindow(processName, titleFilter);
        int cw = x + w, ch = y + h;
        if (win != null)
        {
            try
            {
                var geom = WindowCapture.GetClientGeometry(win);
                cw = geom.ClientWidth;
                ch = geom.ClientHeight;
            }
            catch { }
        }
        region = CaptureRegion.FromClientRect(x, y, w, h, cw, ch);
        return true;
    }

    private static int RunWorkspaceBuildCli(AppSettings settings, bool importAssets, bool buildAll, bool releaseServer)
    {
        string? repoRoot = ScreenCatalog.FindRepoRoot(settings.RepoRootPath);
        if (repoRoot == null)
        {
            Console.Error.WriteLine("Could not locate rustmush repository containing docs/interface/screens.json. Pass --repo <path>.");
            return 1;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        var log = new Progress<string>(msg => Console.WriteLine(msg));

        try
        {
            var plan = new WorkspaceBuildPlan(
                RepoRoot: repoRoot,
                ImportUnityAssets: importAssets,
                AssetVaultPath: settings.AssetVaultPath,
                BuildRustServer: buildAll,
                ReleaseServer: releaseServer,
                BuildUnityClient: buildAll,
                BuildCatalogPlayer: buildAll,
                CustomCatalogPlayerPath: settings.CatalogPlayerPath,
                AllowGraybox: !importAssets && !WorkspaceBuildTools.AreUnityAssetsImported(repoRoot, out _));

            WorkspaceBuildTools.RunBuildPlanAsync(plan, log, cts.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Workspace tool failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunBuildCatalogPlayerCli(AppSettings settings)
    {
        string? repoRoot = ScreenCatalog.FindRepoRoot(settings.RepoRootPath);
        if (repoRoot == null)
        {
            Console.Error.WriteLine("Could not locate rustmush repository containing docs/interface/screens.json. Pass --repo <path>.");
            return 1;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        var log = new Progress<string>(msg => Console.WriteLine(msg));

        try
        {
            string exePath = UnityStandaloneCatalogRunner
                .BuildPlayerAsync(repoRoot, settings.CatalogPlayerPath, log, cts.Token)
                .GetAwaiter().GetResult();
            Console.WriteLine($"Standalone catalog player ready: {exePath}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Build failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunCaptureW11TermCli(
        SessionStore store,
        AppSettings settings,
        int? paneId,
        W11TermTuiWaitSpec? waitSpec,
        CaptureRegion? region)
    {
        try
        {
            if (waitSpec != null)
            {
                string expected = waitSpec.EqualsValue == null ? "null" : waitSpec.EqualsValue.ToJsonString();
                Console.WriteLine($"Waiting for RustMUSH TUI {waitSpec.Pointer} == {expected} (timeout {waitSpec.TimeoutSeconds}s)...");
            }
            var shot = W11TermClient.CapturePaneAsync(
                store,
                preferredPaneId: paneId,
                region: region,
                enableOcr: settings.EnableOcr,
                waitForTui: waitSpec).GetAwaiter().GetResult();
            var m = shot.Meta;
            Console.WriteLine($"Saved w11term #{m.Sequence:D3}: {shot.FilePath}");
            Console.WriteLine($"  Title  : {m.InferredTitle}");
            Console.WriteLine($"  Window : {m.Window.Width}x{m.Window.Height} ({m.Window.CaptureMethod})");
            Console.WriteLine($"  Pipe   : {m.Diagnostics.MemoryStatus}");
            Console.WriteLine($"  OCR    : {m.Diagnostics.OcrLineCount} lines");
            Console.WriteLine($"  Chunks : {string.Join(", ", shot.Entry.ChunksPresent)}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"w11term capture failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunCatalogCli(SessionStore store, AppSettings settings, string? onlyGroupOrId, string? sizesSpec, string? runnerMode)
    {
        string? repoRoot = ScreenCatalog.FindRepoRoot(settings.RepoRootPath);
        if (repoRoot == null)
        {
            Console.Error.WriteLine("Could not locate rustmush repository containing docs/interface/screens.json. Pass --repo <path>.");
            return 1;
        }

        var catalog = ScreenCatalog.Load(repoRoot);
        var standalone = new UnityStandaloneCatalogRunner(settings.CatalogPlayerPath);
        var editor = new UnityEditorCatalogRunner();
        var web = new WebCatalogRunner();
        var terminal = new TerminalCatalogRunner();

        IScreenCatalogRunner runner = (runnerMode ?? "auto").ToLowerInvariant() switch
        {
            "standalone" => standalone,
            "editor" => editor,
            "web" => web,
            "terminal" or "tui" => terminal,
            "auto" => standalone.CheckAvailability(repoRoot).Available ? standalone : editor,
            _ => throw new ArgumentException($"Unknown --runner '{runnerMode}'. Expected auto, standalone, editor, web, or terminal.")
        };

        var avail = runner.CheckAvailability(repoRoot);
        if (!avail.Available)
        {
            Console.Error.WriteLine($"Catalog runner unavailable: {avail.Summary}");
            return 1;
        }

        var chosen = catalog.Filter(runner.ClientId, onlyGroupOrId);
        if (chosen.Count == 0)
        {
            Console.Error.WriteLine($"No {runner.ClientId} screens match --only '{onlyGroupOrId}'.");
            return 2;
        }

        bool isTerm = runner.ClientId.Equals("terminal", StringComparison.OrdinalIgnoreCase);
        CatalogResolution defaultSize = runner.ClientId switch
        {
            "terminal" => new CatalogResolution(160, 50),
            "web" => new CatalogResolution(1600, 1000),
            _ => CatalogResolution.Board1600x900
        };
        var sizes = CatalogResolution.ParseList(sizesSpec, allowTerminalGrid: isTerm, fallback: defaultSize);
        bool multiSize = sizes.Count > 1;
        string stagingDir = Path.Combine(Path.GetTempPath(), $"tacsim_catalog_cli_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);

        Console.WriteLine($"Catalog : {chosen.Count} {runner.ClientId} screen(s) × {string.Join(", ", sizes)}");
        Console.WriteLine($"Session : {store.Manifest.SessionName} ({store.OutputDirectory})");
        Console.WriteLine($"Runner  : {runner.DisplayName} ({avail.Summary})");

        var byId = chosen.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        int failed = 0;

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        var progress = new Progress<CatalogProgressUpdate>(u =>
        {
            if (u.Phase is "starting" or "running" or "done")
                Console.WriteLine($"[{u.Phase}] {u.Message}");
        });

        try
        {
            var req = new CatalogRunRequest(
                RepoRoot: repoRoot,
                Screens: chosen,
                Sizes: sizes,
                StagingDirectory: stagingDir,
                EnableOcr: settings.EnableOcr,
                PreferOpenEditor: true);

            var summary = runner.RunAsync(
                req,
                progress,
                async captured =>
                {
                    if (!captured.Ok)
                    {
                        failed++;
                        Console.WriteLine($"  FAIL {captured.ScreenId}@{captured.Width}x{captured.Height}: {captured.Error}");
                        return;
                    }
                    if (!byId.TryGetValue(captured.ScreenId, out var entry)) return;
                    var shot = await CatalogIngestor.IngestAsync(store, entry, captured, settings.EnableOcr, multiSize);
                    var m = shot.Meta;
                    Console.WriteLine($"  OK   #{m.Sequence:D3} {m.FileName} ({m.Window.Width}x{m.Window.Height}, {m.PanelFeedKeys.Count} panels, {m.Diagnostics.OcrLineCount} OCR lines)");
                },
                cts.Token).GetAwaiter().GetResult();

            if (failed == 0 && summary.Failed == 0)
            {
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
            }
            else if (summary.LogPath != null)
            {
                Console.WriteLine($"Runner log: {summary.LogPath}");
            }

            Console.WriteLine($"Gallery : {store.IndexHtmlPath}");
            return (failed + summary.Failed) > 0 ? 1 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Catalog capture failed: {ex.Message}");
            return 1;
        }
    }

    private static int RunRecordSeconds(SessionStore store, VideoRecordOptions opts, double seconds)
    {
        try
        {
            using var recorder = VideoRecorder.Start(store, opts);
            Console.WriteLine($"Recording {recorder.Width}x{recorder.Height} @ {opts.TargetFps} fps for {seconds:0.0}s...");
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            var completed = recorder.StopAndSaveAsync().GetAwaiter().GetResult();
            var m = completed.Meta;
            Console.WriteLine($"Saved video #{m.Sequence:D3}: {completed.FilePath}");
            Console.WriteLine($"  Title    : {m.InferredTitle}");
            Console.WriteLine($"  Video    : {m.Window.Width}x{m.Window.Height}, {m.Video?.DurationSeconds:0.00}s, {m.Video?.FrameCount} frames ({m.Video?.AverageFps:0.0} fps)");
            Console.WriteLine($"  Size     : {completed.Entry.FileSizeBytes / 1024} KB");
            Console.WriteLine($"  Sidecar  : {completed.Entry.MetadataSidecarFileName}");
            Console.WriteLine($"  Poster   : {completed.Entry.PosterFileName}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Video recording failed: {ex.Message}");
            return 1;
        }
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

    private static bool TryNextArg(string[] args, ref int index, string flag, out string? value, bool allowEmpty = false)
    {
        if (index + 1 >= args.Length)
        {
            Console.Error.WriteLine($"Missing value after {flag}.");
            value = null;
            return false;
        }
        value = args[++index];
        if (!allowEmpty && string.IsNullOrWhiteSpace(value))
        {
            Console.Error.WriteLine($"Empty value after {flag}.");
            value = null;
            return false;
        }
        return true;
    }

    private static void EnsureParentDir(string filePath)
    {
        string full = Path.GetFullPath(filePath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    private static void WriteTextFileEnsuringDir(string filePath, string content)
    {
        EnsureParentDir(filePath);
        File.WriteAllText(filePath, content, new UTF8Encoding(false));
    }

    private static int RunCompareCli(string rootDir, string sessionA, string sessionB, string? reportOutPath)
    {
        var mgr = new SessionManager(rootDir);
        string? dirA = mgr.FindSession(sessionA);
        string? dirB = mgr.FindSession(sessionB);
        if (dirA == null) { Console.Error.WriteLine($"Session A not found: '{sessionA}' under '{rootDir}'."); return 1; }
        if (dirB == null) { Console.Error.WriteLine($"Session B not found: '{sessionB}' under '{rootDir}'."); return 1; }

        var storeA = new SessionStore(dirA);
        var storeB = new SessionStore(dirB);
        var manA = storeA.Manifest;
        var manB = storeB.Manifest;

        var report = ShotComparisonEngine.RunSessionComparisonReport(
            manA.SessionName, dirA, manA.Shots,
            manB.SessionName, dirB, manB.Shots);

        Console.WriteLine($"Compare: {report.SessionA} vs {report.SessionB}");
        Console.WriteLine($"  Matched: {report.MatchedPairs}  |  Visually changed: {report.VisuallyChangedPairs}  |  State changed: {report.StateChangedPairs}  |  Only A: {report.OnlyInA}  |  Only B: {report.OnlyInB}");
        foreach (var item in report.Items)
        {
            string vis = item.ChangedPercent.HasValue ? $"Δ {item.ChangedPercent.Value:0.00}% (sim {item.SimilarityScore * 100:0.0}%)" : item.Kind;
            Console.WriteLine($"  - {item.DisplayLabel,-42} {vis,-26} stateDiffs={item.StateDiffCount}");
        }

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            File.WriteAllText(reportOutPath, JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote JSON report: {Path.GetFullPath(reportOutPath)}");
        }
        return 0;
    }

    private static int RunParityCli(string rootDir, string sessionsCsv, string? reportOutPath)
    {
        var mgr = new SessionManager(rootDir);
        var sources = new List<(string, string, IReadOnlyList<SessionShotEntry>)>();
        foreach (string raw in sessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string? dir = mgr.FindSession(raw);
            if (dir == null) { Console.Error.WriteLine($"Session not found: '{raw}' under '{rootDir}'."); return 1; }
            var store = new SessionStore(dir);
            var man = store.Manifest;
            sources.Add((man.SessionName, dir, man.Shots));
        }

        var rows = ShotComparisonEngine.BuildParityMatrix(sources);
        Console.WriteLine($"3-Client Parity Matrix ({rows.Count} screen(s)):");
        foreach (var row in rows)
        {
            string u = row.Unity != null ? "U" : "-";
            string w = row.Web != null ? "W" : "-";
            string t = row.Terminal != null ? "T" : "-";
            Console.WriteLine($"  [{u}{w}{t}] {row.ScreenId,-30} fields={row.Fields.Count,-4} gaps={row.GapCount}");
        }

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            File.WriteAllText(reportOutPath, JsonSerializer.Serialize(rows, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote parity report: {Path.GetFullPath(reportOutPath)}");
        }
        return 0;
    }

    private static int RunAspectMatrixCli(string rootDir, string sessionsCsv, string? reportOutPath, string? triptychOutDir)
    {
        var mgr = new SessionManager(rootDir);
        var sources = new List<(string, string, IReadOnlyList<SessionShotEntry>)>();
        foreach (string raw in sessionsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string? dir = mgr.FindSession(raw);
            if (dir == null) { Console.Error.WriteLine($"Session not found: '{raw}' under '{rootDir}'."); return 1; }
            var store = new SessionStore(dir);
            sources.Add((store.Manifest.SessionName, dir, store.Manifest.Shots));
        }
        if (sources.Count == 0)
        {
            Console.Error.WriteLine("--aspect-matrix requires at least one session name.");
            return 2;
        }

        var report = AspectRatioMatrixEngine.BuildMatrix(sources);
        Console.WriteLine($"Aspect-Ratio Matrix: {report.TotalScreens} screen(s) · {report.CompleteThreeTargetScreens} complete 3-target · {report.ResponsiveIssueCount} warning(s)");
        foreach (var row in report.Rows)
        {
            string bp = $"{(row.Slot1600x900 != null ? "1" : "-")}{(row.Slot2560x1080 != null ? "U" : "-")}{(row.Slot2560x1440 != null ? "Q" : "-")}";
            Console.WriteLine($"  [{bp}] {row.ScreenKey,-30} warnings={row.Findings.Count(f => f.Severity != AuditSeverity.Info)}");
        }

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote aspect-matrix report: {Path.GetFullPath(reportOutPath)}");
        }
        if (!string.IsNullOrWhiteSpace(triptychOutDir))
        {
            string fullOutRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(triptychOutDir));
            Directory.CreateDirectory(fullOutRoot);
            string outRootWithSep = fullOutRoot + Path.DirectorySeparatorChar;
            var usedStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in report.Rows)
            {
                string baseStem = AspectRatioMatrixEngine.SanitizeFileStem(row.ScreenKey);
                string stem = baseStem;
                int suffix = 2;
                while (!usedStems.Add(stem))
                    stem = $"{baseStem}_{suffix++}";

                string dest = Path.GetFullPath(Path.Combine(fullOutRoot, $"triptych_{stem}.png"));
                if (!dest.StartsWith(outRootWithSep, StringComparison.OrdinalIgnoreCase)) continue;
                using var bmp = AspectRatioMatrixEngine.RenderTriptychPng(row, drawUltrawideSafeZone: true);
                bmp.Save(dest, System.Drawing.Imaging.ImageFormat.Png);
            }
            Console.WriteLine($"Wrote {report.Rows.Count} Triptych PNG(s): {fullOutRoot}");
        }
        return report.ResponsiveIssueCount > 0 ? 1 : 0;
    }

    private static int RunAuditCli(string rootDir, string? sessionName, string? repoRootPath, string? reportOutPath)
    {
        var mgr = new SessionManager(rootDir);
        string? dir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions().FirstOrDefault()?.FullPath;
        if (dir == null) { Console.Error.WriteLine($"Session not found under '{rootDir}'."); return 1; }

        var store = new SessionStore(dir);
        var man = store.Manifest;
        var report = SessionAuditEngine.AuditSession(
            man.SessionName, dir, man.Shots,
            new AuditOptions(RepoRootPath: repoRootPath));

        Console.WriteLine($"QA Audit: {report.SessionName} — Health {report.HealthScore}/100");
        Console.WriteLine($"  Shots: {report.TotalShots}  |  Flagged: {report.ShotsWithIssues}  |  Errors: {report.ErrorCount}  |  Warnings: {report.WarningCount}  |  Info: {report.InfoCount}");
        foreach (var f in report.Findings)
        {
            string prefix = f.Sequence > 0 ? $"#{f.Sequence:D3}" : "SES";
            Console.WriteLine($"  [{f.Severity,-7}] {prefix} {f.RuleId,-26} {f.Title} — {f.Detail}");
        }

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote audit report: {Path.GetFullPath(reportOutPath)}");
        }
        return report.ErrorCount > 0 ? 1 : 0;
    }

    private static int RunStyleDnaCli(string rootDir, string? sessionName, string? reportOutPath, string? tokensOutDir)
    {
        var mgr = new SessionManager(rootDir);
        string? dir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions().FirstOrDefault()?.FullPath;
        if (dir == null) { Console.Error.WriteLine($"Session not found under '{rootDir}'."); return 1; }

        var store = new SessionStore(dir);
        var man = store.Manifest;
        var report = StyleDnaAnalyzer.AnalyzeSession(man.SessionName, dir, man.Shots);

        Console.WriteLine($"Style DNA: {report.SessionName} — Consistency {report.OverallScore}/100");
        Console.WriteLine($"  Palette    : {report.PaletteScore}/100 ({report.TotalDistinctSwatches} distinct swatches, {report.DriftingFamilyCount} drifting family/families)");
        Console.WriteLine($"  Typography : {report.TypographyScore}/100 ({report.Typography.ClusteredStepCount} clustered steps from {report.Typography.TotalOcrLines} OCR lines)");
        Console.WriteLine($"  Chrome     : {report.ChromeScore}/100 (median gameplay {report.Chrome.MedianGameplayCoverage:P1}, {report.Chrome.GameplayOverBudgetCount}/{report.Chrome.GameplayScreenCount} over 45% budget)");
        foreach (var f in report.Findings)
            Console.WriteLine($"  [{f.Severity,-7}] {f.Category,-22} {f.Title} — {f.Detail}");

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote Style DNA report: {Path.GetFullPath(reportOutPath)}");
        }
        if (!string.IsNullOrWhiteSpace(tokensOutDir))
        {
            StyleDnaAnalyzer.WriteTokenBundle(report, tokensOutDir);
            Console.WriteLine($"Wrote Style DNA tokens + swatch card: {Path.GetFullPath(tokensOutDir)}");
        }
        return 0;
    }

    private static int RunInfoArchCli(string rootDir, string? sessionName, string? reportOutPath, string? briefOutPath, string? screensSpec)
    {
        var mgr = new SessionManager(rootDir);
        string? dir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions().FirstOrDefault()?.FullPath;
        if (dir == null) { Console.Error.WriteLine($"Session not found under '{rootDir}'."); return 1; }

        var store = new SessionStore(dir);
        var man = store.Manifest;
        var report = InfoArchAnalyzer.AnalyzeSession(man.SessionName, dir, man.Shots);

        Console.WriteLine($"IA Efficiency: {report.SessionName} — Avg {report.AverageEfficiencyScore}/100");
        Console.WriteLine($"  Screens: {report.TotalShots}  |  Avg surfacing: {report.AverageSurfacingRatio:P1}  |  Overloaded: {report.OverloadedScreenCount}  |  With duplicates: {report.ScreensWithDuplicatesCount}  |  Unrendered instances: {report.TotalUnrenderedFieldInstances}");
        foreach (var scr in report.Screens.OrderBy(s => s.EfficiencyScore).Take(12))
            Console.WriteLine($"  #{scr.Sequence:D3}  IA={scr.EfficiencyScore,3}  surf={scr.DataSurfacingRatio,5:P0}  dups={scr.DuplicatedValues.Count,-2}  {(scr.IsOverloaded ? "OVERLOAD" : "ok      ")}  {scr.Title}");

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote IA report: {Path.GetFullPath(reportOutPath)}");
        }

        if (!string.IsNullOrWhiteSpace(briefOutPath))
        {
            var selected = FilterShotsForBrief(man.Shots, screensSpec);
            string md = InfoArchAnalyzer.BuildRedesignBrief(store, selected);
            WriteTextFileEnsuringDir(briefOutPath, md);
            Console.WriteLine($"Wrote Redesign Brief ({selected.Count} screen(s)): {Path.GetFullPath(briefOutPath)}");
        }
        return 0;
    }

    internal static List<SessionShotEntry> FilterShotsForBrief(IReadOnlyList<SessionShotEntry> shots, string? spec)
    {
        var images = shots.Where(s => !s.IsVideo).OrderBy(s => s.Sequence).ToList();
        if (string.IsNullOrWhiteSpace(spec)) return images;

        var tokens = spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return images.Where(s => tokens.Any(tok =>
            int.TryParse(tok, out int seq)
                ? s.Sequence == seq
                : ((!string.IsNullOrWhiteSpace(s.ActiveScreen) && s.ActiveScreen.Equals(tok, StringComparison.OrdinalIgnoreCase)) ||
                   s.FileName.Contains(tok, StringComparison.OrdinalIgnoreCase)))).ToList();
    }

    private static int RunFlowCli(string rootDir, string? sessionName, string? repoRootPath, string? reportOutPath, string? mermaidOutPath, string? flowHtmlOutPath)
    {
        var mgr = new SessionManager(rootDir);
        string? dir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions().FirstOrDefault()?.FullPath;
        if (dir == null) { Console.Error.WriteLine($"Session not found under '{rootDir}'."); return 1; }

        var store = new SessionStore(dir);
        var graph = NavigationFlowAnalyzer.Analyze(store.Manifest.SessionName, dir, store.Manifest.Shots, repoRootPath);
        Console.WriteLine($"Navigation Flow: {graph.SessionName} — {graph.NodeCount} node(s), {graph.EdgeCount} edge(s), max modal chain={graph.MaxModalChainDepth}, dead-ends={graph.DeadEndCount}");
        foreach (var d in graph.Diagnostics)
            Console.WriteLine($"  [{d.Severity,-7}] {d.RuleId,-24} {d.Title}");

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(graph, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote flow graph JSON: {Path.GetFullPath(reportOutPath)}");
        }
        if (!string.IsNullOrWhiteSpace(mermaidOutPath))
        {
            WriteTextFileEnsuringDir(mermaidOutPath, NavigationFlowAnalyzer.ToMermaidFlowchart(graph));
            Console.WriteLine($"Wrote Mermaid flowchart: {Path.GetFullPath(mermaidOutPath)}");
        }
        if (!string.IsNullOrWhiteSpace(flowHtmlOutPath))
        {
            string fullHtmlPath = Path.GetFullPath(flowHtmlOutPath);
            string htmlDir = Path.GetDirectoryName(fullHtmlPath) ?? Directory.GetCurrentDirectory();
            string relMediaBase = Path.GetRelativePath(htmlDir, dir);
            string html = OfflineReviewAppBuilder.BuildOfflineReviewHtml(
                store.Manifest, dir, repoRootPath, startOnFlowTab: true, mediaBasePath: relMediaBase);
            WriteTextFileEnsuringDir(fullHtmlPath, html);
            Console.WriteLine($"Wrote offline interactive review app: {fullHtmlPath}");
        }
        return 0;
    }

    private static int RunPinBaselineCli(string rootDir, string? sessionName)
    {
        var mgr = new SessionManager(rootDir);
        string? dir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions().FirstOrDefault()?.FullPath;
        if (dir == null) { Console.Error.WriteLine($"Session not found under '{rootDir}'."); return 1; }

        var store = new SessionStore(dir);
        var pin = RedesignBurndownEngine.PinBaseline(rootDir, store);
        Console.WriteLine($"Pinned baseline session: {pin.SessionName} ({pin.SessionFolder})");
        return 0;
    }

    private static int RunCheckBaselineCli(string rootDir, string? sessionName, string? baselineName, string? repoRootPath, string? reportOutPath)
    {
        var mgr = new SessionManager(rootDir);
        string? baseDir = !string.IsNullOrWhiteSpace(baselineName)
            ? mgr.FindSession(baselineName)
            : (RedesignBurndownEngine.LoadPinnedBaseline(rootDir) is { } pin ? mgr.FindSession(pin.SessionFolder) : null);
        if (baseDir == null)
        {
            Console.Error.WriteLine("No baseline session pinned or specified. Run --pin-baseline --session <name> or pass --baseline <name>.");
            return 1;
        }

        string normBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir));
        string? curDir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions()
                .FirstOrDefault(s => !string.Equals(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(s.FullPath)),
                    normBase, StringComparison.OrdinalIgnoreCase))
                ?.FullPath;
        if (curDir == null)
        {
            Console.Error.WriteLine($"No target session found (other than baseline '{Path.GetFileName(normBase)}') under '{rootDir}'. Pass --session <name>.");
            return 1;
        }

        string normCur = Path.TrimEndingDirectorySeparator(Path.GetFullPath(curDir));
        if (string.Equals(normBase, normCur, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine($"Refusing self-comparison: baseline and current both resolve to '{normCur}'. Pass a different --session or --baseline.");
            return 1;
        }

        var report = RedesignBurndownEngine.EvaluateAgainstBaseline(
            new SessionStore(baseDir),
            new SessionStore(curDir),
            new BurndownOptions(RepoRootPath: repoRootPath));
        Console.WriteLine(RedesignBurndownEngine.FormatMarkdownSummary(report));
        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(report, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote burndown report: {Path.GetFullPath(reportOutPath)}");
        }
        return report.GatePassed ? 0 : 1;
    }

    private static int RunGlobalSearchCli(string rootDir, string query, string? repoRootPath, string? reportOutPath)
    {
        var mgr = new SessionManager(rootDir);
        var res = GlobalSessionSearch.SearchAllSessions(mgr, query, repoRootPath);
        Console.WriteLine($"Global Search: \"{res.RawQuery}\" — {res.Hits.Count} match(es) across {res.SessionsScanned} session(s) ({res.ShotsScanned} shots in {res.ElapsedMs} ms)");
        foreach (var h in res.Hits.Take(50))
            Console.WriteLine($"  [{h.SessionName}] #{h.Shot.Sequence:D3} ({h.ClientKind}) {h.Shot.InferredTitle} — {h.Snippet}");

        if (!string.IsNullOrWhiteSpace(reportOutPath))
        {
            WriteTextFileEnsuringDir(reportOutPath, JsonSerializer.Serialize(res, TacSimJsonOptions.Pretty));
            Console.WriteLine($"Wrote search results: {Path.GetFullPath(reportOutPath)}");
        }
        return 0;
    }

    private static int RunExportPackCli(string rootDir, string? sessionName, string? repoRootPath, string exportPackOut)
    {
        var mgr = new SessionManager(rootDir);
        string? dir = !string.IsNullOrWhiteSpace(sessionName)
            ? mgr.FindSession(sessionName)
            : mgr.ListSessions().FirstOrDefault()?.FullPath;
        if (dir == null) { Console.Error.WriteLine($"Session not found under '{rootDir}'."); return 1; }

        var store = new SessionStore(dir);
        var res = DesignPackExporter.ExportDesignPack(store, exportPackOut, new DesignPackOptions(
            ExportAsZip: exportPackOut.EndsWith(".zip", StringComparison.OrdinalIgnoreCase),
            RepoRootPath: repoRootPath));
        Console.WriteLine($"Exported Design Critique Pack: {res.OutputPath}");
        Console.WriteLine($"  Shots: {res.ExportedShots}  |  Annotated PNGs: {res.AnnotatedCopiesWritten}  |  Unique panel schemas: {res.UniqueFeedSchemas}  |  QA findings: {res.AuditFindingCount}");
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
tacsim-shot — Windows Studio UI & client-panel collector for TacSim 3D design sessions

USAGE:
  tacsim-shot [options]                      Launch Studio UI (live filmstrip, inspector, sessions, hotkeys)
  tacsim-shot --headless [options]           Run tray-only global hotkey daemon without main window
  tacsim-shot --once [options]               Take one screenshot immediately and exit
  tacsim-shot --capture-w11term [--pane N]   Capture a live w11term terminal pane via Named Pipe v1 and exit
  tacsim-shot --catalog [options]            Capture fixture-backed Unity, Web, or Terminal screen catalog with PNG iTXt chunks
  tacsim-shot --build-catalog-player         Build dev-only standalone TacSimCatalogRunner.exe headlessly (~2s boot)
  tacsim-shot --import-assets                Import Unity 3D models, textures, and URP shaders into the worktree
  tacsim-shot --build-all [--debug-server]   Compile Rust mushd server + Unity Game Client + Standalone Catalog Player
  tacsim-shot --inspect <png> [--chunk <k>]  Print embedded PNG iTXt metadata chunks
  tacsim-shot --extract <png> [outDir]       Extract all embedded tacsim.* PNG chunks to .json files
  tacsim-shot --compare <sessA> <sessB>      Run visual & PNG iTXt state diff between two sessions [--report out.json]
  tacsim-shot --parity <s1,s2,...>           Build a 3-client (Unity/Web/Terminal) panel parity matrix [--report out.json]
  tacsim-shot --aspect-matrix <s1[,s2,...]>  Group screens across 1600x900 / 2560x1080 / 2560x1440 [--triptych outDir] [--report out.json]
  tacsim-shot --audit [--session <name>]     Run automated QA/UI regression lints on a session [--report out.json]
  tacsim-shot --style-dna [--session <name>] Run Style DNA visual consistency audit [--report out.json] [--tokens outDir]
  tacsim-shot --ia [--session <name>]        Run Information Architecture (Data vs. Screen) audit [--report out.json] [--brief out.md --screens 1,2]
  tacsim-shot --search "<query>"             Global search across all sessions (feed:, modal:, triage:, rule:, ocr:, client:) [--report out.json]
  tacsim-shot --ghost <mockup.png>           Pin a click-through transparent mockup overlay over TacSim / Edge [--opacity 35] [--target unity|edge]
  tacsim-shot --pin-baseline --session <n>   Pin a session as the "Before Redesign" baseline for burndown & regression checks
  tacsim-shot --check-baseline [--session n] Compare current session against pinned baseline (exits 1 on Approved regressions)
  tacsim-shot --showcase <a> <b> <out>       Generate a PR Before/After composite PNG or animated wipe-reveal GIF (.png / .gif)
  tacsim-shot --flow [--session <name>]      Infer screen navigation flow graph [--mermaid out.mmd] [--html flow.html] [--report out.json]
  tacsim-shot --export-pack <dir-or-zip>     Export a Design Critique Pack (brief, deduplicated schemas, PNGs)
  tacsim-shot --export-gif <mp4> <out.gif>   Export a looping animated GIF from an MP4 [--start S --end E --gif-fps 10 --gif-width 960]
  tacsim-shot --rebuild-index [options]      Regenerate index.html of --session, or of all sessions; PNG files
                                             that manifest.json does not list are added to it

OPTIONS:
  --hotkey <chord>       Global capture hotkey (default: F4; persisted in tacsim-shot.config.json)
                         Hotkeys work only while the game or the studio is in front
  --record-hotkey <ch>   Global start/stop MP4 video recording hotkey (default: Ctrl+Shift+F4, or 'none')
  --fps <5..60>          Target H.264 MP4 video frame rate (default: 24)
  --auto-copy            Automatically copy each captured screenshot image to the Windows clipboard
  --catalog              Capture the fixture-backed Unity screen catalog (docs/interface/screens.json)
  --build-catalog-player Headlessly build dev-only standalone TacSimCatalogRunner.exe via Unity -batchmode
  --import-assets        Import Unity 3D asset packs into the worktree via AssetPackImporter.ImportAllBatch
  --asset-vault <dir>    Local 3D asset vault root (auto-detects %APPDATA%\Unity\Asset Store-5.x if omitted)
  --build-all            Compile Rust server (mushd), Unity Game Client, and Standalone Catalog Player
  --debug-server         Use debug cargo profile for --build-all (default: --release)
  --runner <mode>        Catalog runner backend: auto (default: standalone if built, else editor), standalone, editor, web, terminal
  --catalog-player <exe> Explicit path to TacSimCatalogRunner.exe (overrides default unity/Builds/CatalogRunner path)
  --only <id-or-group>   Filter --catalog by screen id or group (comma-separated, e.g. Sign-in or login,trade-exchange)
  --sizes <WxH,...>      Target resolution(s) or terminal grid size(s) for --catalog (default: 1600x900 / 1600x1000 / 160x50)
  --repo <dir>           Repository / worktree root containing docs/interface/screens.json (auto-detected if omitted)
  --capture-w11term      Capture the active (or --pane <id>) w11term pane directly via Named Pipe v1
  --pane <id>            Specific w11term pane ID to capture with --capture-w11term
  --wait-tui-pointer <p> Wait for a RustMUSH TUI snapshot JSON Pointer (e.g. /hud/roomId) before capturing
  --wait-tui-equals <s>  Expected literal text value for --wait-tui-pointer
  --wait-tui-equals-json <v> Expected JSON scalar (number, bool, string, or null) for --wait-tui-pointer
  --wait-tui-timeout <s> Wait timeout in seconds for --wait-tui-pointer (1..3600, default: 30)
  --target <source>      Manual capture target for Studio: unity (default), w11term, edge, or auto
  --web-bridge-port <p>  Loopback HTTP port for Microsoft Edge bookmarklet bridge (default: 47832)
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
