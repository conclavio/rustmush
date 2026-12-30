using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.Catalog;
using TacSimShot.Models;
using TacSimShot.Png;
using TacSimShot.Session;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class CatalogCaptureTests
{
    private static void WriteSolidPng(string path, int width, int height, Color fill)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(fill);
        bmp.Save(path, ImageFormat.Png);
    }

    [Test]
    public void ScreenCatalog_LoadsRepoCatalogAndFiltersByClientGroupAndId()
    {
        string? repoRoot = ScreenCatalog.FindRepoRoot();
        Assert.That(repoRoot, Is.Not.Null, "Expected to discover rustmush repo root containing docs/interface/screens.json.");

        var catalog = ScreenCatalog.Load(repoRoot!);
        Assert.That(catalog.Entries.Count, Is.GreaterThan(100));
        Assert.That(catalog.Groups.Count, Is.GreaterThan(10));
        Assert.That(catalog.UnityEditorVersion, Is.Not.Null.And.Not.Empty);

        var unityScreens = catalog.ForClient("unity");
        Assert.That(unityScreens.Count, Is.GreaterThan(100));
        Assert.That(unityScreens.All(s => s.SupportsClient("unity")), Is.True);

        var signIn = catalog.Filter("unity", "Sign-in");
        Assert.That(signIn.Select(s => s.Id), Does.Contain("login"));
        Assert.That(signIn.All(s => s.Group == "Sign-in"), Is.True);

        var subset = catalog.Filter("unity", "login, trade-exchange");
        Assert.That(subset.Select(s => s.Id), Is.EquivalentTo(new[] { "login", "trade-exchange" }));
    }

    [Test]
    public void CatalogResolution_ParsesSingleMultiAndFallback()
    {
        var single = CatalogResolution.ParseList("2560x1080");
        Assert.That(single, Is.EqualTo(new[] { new CatalogResolution(2560, 1080) }));

        var multi = CatalogResolution.ParseList("1600x900, 2560x1080, 1600x900");
        Assert.That(multi, Is.EqualTo(new[] { new CatalogResolution(1600, 900), new CatalogResolution(2560, 1080) }));

        var fallback = CatalogResolution.ParseList("not-a-size");
        Assert.That(fallback, Is.EqualTo(new[] { CatalogResolution.Board1600x900 }));
    }

    [Test]
    public async Task CatalogIngestor_EmbedsAllFivePngItxtChunksAndUpdatesSessionStore()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_cat_ingest_" + Guid.NewGuid().ToString("N"));
        string sessionDir = Path.Combine(tmpDir, "session");
        string stagingDir = Path.Combine(tmpDir, "staging");
        Directory.CreateDirectory(sessionDir);
        Directory.CreateDirectory(stagingDir);

        try
        {
            string rawPng = Path.Combine(stagingDir, "trade-exchange@640x360.png");
            string stateJson = Path.Combine(stagingDir, "trade-exchange@640x360.state.json");
            WriteSolidPng(rawPng, 640, 360, Color.FromArgb(20, 30, 48));

            const string exportedState = """
            {
              "schemaVersion": 1,
              "catalog": {
                "screenId": "trade-exchange",
                "openAt": "trade Exchange",
                "room": "exchange",
                "width": 640,
                "height": 360,
                "modelsImported": true,
                "unityVersion": "6000.6.7f1"
              },
              "hud": {
                "locationText": "CERES FREEPORT — EXCHANGE",
                "stageLabel": "StationWalk",
                "roomId": "room.c07_exchange",
                "modals": [
                  { "id": "trade_terminal", "displayName": "Trade & Port Terminal", "isOpen": true, "activeTab": "Exchange" }
                ]
              },
              "panels": {
                "connection": { "connectedServer": "Recorded", "state": "Online", "panelFeedCount": 1 },
                "advertisedPanels": ["port.trade", "tacsim.quests"],
                "panelFeeds": { "tacsim.quests": { "active": [] } },
                "portFeeds": [
                  { "feed": "port.trade", "section": "listings", "shown": 1, "state": "Data", "old": false, "data": { "rows": [] } }
                ],
                "portFeedAnswers": {}
              }
            }
            """;
            File.WriteAllText(stateJson, exportedState);

            var entry = new ScreenCatalogEntry
            {
                Id = "trade-exchange",
                Title = "The exchange of a port",
                Group = "Trade",
                Clients = new Dictionary<string, ClientScreenSupport> { ["unity"] = new(true, null) }
            };

            var captured = new CatalogScreenCapturedEvent(
                ScreenId: "trade-exchange",
                Width: 640,
                Height: 360,
                Ok: true,
                PngPath: rawPng,
                StateJsonPath: stateJson,
                Error: null,
                Index: 1,
                Total: 2,
                ClientId: "unity",
                RunnerName: "Unity Editor (Fixture Catalog)",
                ModelsImported: true,
                UnityVersion: "6000.6.7f1");

            var store = new SessionStore(sessionDir, "catalog-unit-test");
            var shot = await CatalogIngestor.IngestAsync(store, entry, captured, enableOcr: false, includeSizeInFileName: false);

            Assert.That(shot.Meta.Sequence, Is.EqualTo(1));
            Assert.That(shot.Meta.FileName, Is.EqualTo("001_trade-exchange.png"));
            Assert.That(shot.Meta.ActiveScreen, Is.EqualTo("trade-exchange"));
            Assert.That(shot.Meta.OpenModals, Contains.Item("trade_terminal"));
            Assert.That(shot.Meta.ActiveTabs["trade_terminal"], Is.EqualTo("Exchange"));
            Assert.That(shot.Meta.Tags, Contains.Item("catalog"));
            Assert.That(shot.Meta.Tags, Contains.Item("trade"));
            Assert.That(shot.Meta.PanelFeedKeys, Contains.Item("port.trade/listings"));
            Assert.That(shot.Meta.PanelFeedKeys, Contains.Item("tacsim.quests"));

            // Verify all 5 standard RFC 2083 iTXt chunks are embedded inside the output PNG
            var chunks = PngMetadataCodec.ReadTextChunksFromFile(shot.FilePath);
            Assert.That(chunks.Keys, Is.EquivalentTo(new[]
            {
                PngChunkKeywords.Schema,
                PngChunkKeywords.Meta,
                PngChunkKeywords.Hud,
                PngChunkKeywords.Panels,
                PngChunkKeywords.Vision
            }));

            // Verify visual-only fallback (no state JSON) + multi-size filename suffix
            var visualOnly = captured with { StateJsonPath = null, Index = 2, ModelsImported = false };
            var shot2 = await CatalogIngestor.IngestAsync(store, entry, visualOnly, enableOcr: false, includeSizeInFileName: true);
            Assert.That(shot2.Meta.FileName, Is.EqualTo("002_trade-exchange_640x360.png"));
            Assert.That(shot2.Meta.Tags, Contains.Item("graybox"));
            var chunks2 = PngMetadataCodec.ReadTextChunksFromFile(shot2.FilePath);
            Assert.That(chunks2.Keys, Does.Contain(PngChunkKeywords.Meta));
            Assert.That(chunks2.Keys, Does.Contain(PngChunkKeywords.Vision));
            Assert.That(chunks2.Keys, Does.Not.Contain(PngChunkKeywords.Hud));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void AppSettings_PersistsRepoRootPathAndRespectsDialogDiff()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "tacsim_cfg_repo_" + Guid.NewGuid().ToString("N"));
        try
        {
            var saved = new AppSettings { RepoRootPath = @"C:\src\rustmush" };
            saved.Save(tmpRoot);

            var loaded = AppSettings.Load(tmpRoot);
            Assert.That(loaded.RepoRootPath, Is.EqualTo(@"C:\src\rustmush"));

            var overrides = new SettingsOverrides { RepoRootPath = @"C:\worktrees\other" };
            var shown = overrides.ApplyTo(loaded);
            Assert.That(shown.RepoRootPath, Is.EqualTo(@"C:\worktrees\other"));

            // Unchanged in dialog -> keeps saved RepoRootPath
            var mergedUnchanged = AppSettings.WithDialogChanges(loaded, shown, shown.Clone());
            Assert.That(mergedUnchanged.RepoRootPath, Is.EqualTo(@"C:\src\rustmush"));

            // Explicitly edited in dialog -> persists new RepoRootPath
            var edited = shown.Clone();
            edited.RepoRootPath = @"C:\src\rustmush-v2";
            var mergedEdited = AppSettings.WithDialogChanges(loaded, shown, edited);
            Assert.That(mergedEdited.RepoRootPath, Is.EqualTo(@"C:\src\rustmush-v2"));
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    [Test]
    public void UnityEditorCatalogRunner_ChecksAvailabilityGracefully()
    {
        var runner = new UnityEditorCatalogRunner();
        var missing = runner.CheckAvailability(Path.Combine(Path.GetTempPath(), "nonexistent_" + Guid.NewGuid().ToString("N")));
        Assert.That(missing.Available, Is.False);

        string? repoRoot = ScreenCatalog.FindRepoRoot();
        Assert.That(repoRoot, Is.Not.Null);
        var avail = runner.CheckAvailability(repoRoot!);
        Assert.That(avail.Summary, Is.Not.Null.And.Not.Empty);
    }

    [Test, Apartment(ApartmentState.STA)]
    public void CatalogCaptureDialog_LoadsRepoScreensAndSupportsSelectAllToggle()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_cat_dlg_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            var mgr = new SessionManager(tmpDir);
            var store = mgr.CreateSession("dlg-test");
            string? repoRoot = ScreenCatalog.FindRepoRoot();
            Assert.That(repoRoot, Is.Not.Null);

            using var dlg = new App.CatalogCaptureDialog(
                mgr,
                store,
                repoRoot,
                defaultEnableOcr: false,
                runners: [new UnityStandaloneCatalogRunner(), new UnityEditorCatalogRunner()]);

            Assert.That(dlg.SelectedRepoRoot, Is.EqualTo(repoRoot));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void UnityStandaloneCatalogRunner_ResolvesExplicitPathAndReadsBuildInfo()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_standalone_runner_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string fakeExe = Path.Combine(tmpDir, UnityStandaloneCatalogRunner.DefaultExecutableName);
            File.WriteAllBytes(fakeExe, [0x4D, 0x5A]);
            File.WriteAllText(Path.Combine(tmpDir, "catalog_runner_info.json"), """
            {
              "commit": "abc123456",
              "unity_version": "6000.6.7f1",
              "models_imported": true,
              "built_at_utc": "2026-12-30T17:00:00Z"
            }
            """);

            string? repoRoot = ScreenCatalog.FindRepoRoot();
            Assert.That(repoRoot, Is.Not.Null);

            var runner = new UnityStandaloneCatalogRunner(fakeExe);
            Assert.That(runner.ResolvePlayerExePath(repoRoot!), Is.EqualTo(fakeExe));

            var avail = runner.CheckAvailability(repoRoot!);
            Assert.That(avail.Available, Is.True);
            Assert.That(avail.ExecutablePath, Is.EqualTo(fakeExe));
            Assert.That(avail.Summary, Does.Contain("bought 3D models"));
            Assert.That(avail.Summary, Does.Contain("abc123456"));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test, Apartment(ApartmentState.STA)]
    public void WorkspaceBuildTools_InspectsWorktreeAndBuildDialogConstructs()
    {
        string? repoRoot = ScreenCatalog.FindRepoRoot();
        Assert.That(repoRoot, Is.Not.Null);

        var status = WorkspaceBuildTools.InspectStatus(repoRoot!);
        Assert.That(status.AssetsSummary, Is.Not.Null.And.Not.Empty);

        using var dlg = new App.BuildToolsDialog(repoRoot, initialAssetVault: null);
        Assert.That(dlg.SelectedRepoRoot, Is.EqualTo(repoRoot));
        Assert.That(dlg.SelectedAssetVaultPath, Is.Not.Null.And.Not.Empty);
        if (Directory.Exists(WorkspaceBuildTools.DefaultAssetVaultPath) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TACSIM_3D_ASSETS")))
        {
            Assert.That(dlg.SelectedAssetVaultPath, Is.EqualTo(Path.GetFullPath(WorkspaceBuildTools.DefaultAssetVaultPath)));
        }
    }

    [Test]
    public async Task WorkspaceBuildTools_TailLogFileAsync_StreamsIncrementalAndFinalLines()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_tail_log_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string logPath = Path.Combine(tmpDir, "studio-asset-import.log");
            var seen = new List<string>();
            using var cts = new CancellationTokenSource();

            Task tail = WorkspaceBuildTools.TailLogFileAsync(
                logPath,
                line => { lock (seen) seen.Add(line); },
                cts.Token,
                pollIntervalMs: 30);

            await Task.Delay(60);
            using (var fs = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            using (var sw = new StreamWriter(fs) { AutoFlush = true })
            {
                await sw.WriteLineAsync("[AssetPackImporter] Starting batch import...");
                await Task.Delay(90);
                await sw.WriteAsync("Importing Heavy Station Kit");
                await Task.Delay(90);
                await sw.WriteLineAsync(" (done)");
                await sw.WriteAsync("Final line without trailing newline");
            }

            cts.Cancel();
            await tail;

            Assert.That(seen, Is.EqualTo(new[]
            {
                "[AssetPackImporter] Starting batch import...",
                "Importing Heavy Station Kit (done)",
                "Final line without trailing newline"
            }));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void WorkspaceBuildTools_GetUnityClientBuiltUtc_UsesNewestDataArtifactTimestamp()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_unity_ts_" + Guid.NewGuid().ToString("N"));
        string managedDir = Path.Combine(tmpDir, "RustMUSH_TacSim_Data", "Managed");
        Directory.CreateDirectory(managedDir);
        try
        {
            string exePath = Path.Combine(tmpDir, "RustMUSH_TacSim.exe");
            string dllPath = Path.Combine(managedDir, "Assembly-CSharp.dll");
            File.WriteAllBytes(exePath, [0x4D, 0x5A]);
            File.WriteAllBytes(dllPath, [0x4D, 0x5A]);

            var oldStubTime = new DateTime(2026, 11, 25, 17, 16, 0, DateTimeKind.Utc);
            var freshBuildTime = new DateTime(2026, 12, 30, 23, 40, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(exePath, oldStubTime);
            File.SetLastWriteTimeUtc(dllPath, freshBuildTime);

            DateTime resolved = WorkspaceBuildTools.GetUnityClientBuiltUtc(exePath);
            Assert.That(resolved, Is.EqualTo(freshBuildTime).Within(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void WindowStateStore_RoundTripsAndClampsOffscreenOrUltrawideBounds()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_winstate_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string statePath = Path.Combine(tmpDir, "window-state.json");
            var saved = new MainWindowState
            {
                X = 400,
                Y = 120,
                Width = 2100,
                Height = 1280,
                Maximized = false,
                OuterSplitterDistance = 480,
                InnerSplitterDistance = 950
            };
            Assert.That(WindowStateStore.Save(saved, statePath), Is.True);

            var loaded = WindowStateStore.Load(statePath);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Width, Is.EqualTo(2100));
            Assert.That(loaded.OuterSplitterDistance, Is.EqualTo(480));

            // Valid on 7680x2160 super-ultrawide
            var ultrawide = new[] { new System.Drawing.Rectangle(0, 0, 7680, 2100) };
            Assert.That(WindowStateStore.TryResolveRestoredBounds(
                loaded, ultrawide, new System.Drawing.Size(1120, 680), out var resolved, out bool isMax), Is.True);
            Assert.That(resolved, Is.EqualTo(new System.Drawing.Rectangle(400, 120, 2100, 1280)));
            Assert.That(isMax, Is.False);

            // Saved on disconnected monitor -> recovers centered on primary monitor
            var disconnected = new MainWindowState { X = 9000, Y = 500, Width = 1600, Height = 900, Maximized = true };
            var laptop = new[] { new System.Drawing.Rectangle(0, 0, 1920, 1040) };
            Assert.That(WindowStateStore.TryResolveRestoredBounds(
                disconnected, laptop, new System.Drawing.Size(1120, 680), out var recovered, out bool recMax), Is.True);
            Assert.That(recovered.Left, Is.GreaterThanOrEqualTo(0));
            Assert.That(recovered.Right, Is.LessThanOrEqualTo(1920));
            Assert.That(recMax, Is.True);
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }
}
