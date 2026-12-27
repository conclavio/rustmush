using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using NUnit.Framework;
using TacSimShot.App;
using TacSimShot.Memory;
using TacSimShot.Models;
using TacSimShot.Naming;
using TacSimShot.Png;
using TacSimShot.Session;
using TacSimShot.Vision;

namespace TacSimShot.Tests;

[TestFixture]
public sealed class TacSimShotTests
{
    private static byte[] MakeMinimalPng(int width = 16, int height = 12)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
            g.Clear(Color.FromArgb(14, 24, 42));
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    [Test]
    public void PngItxtRoundTrip_PreservesRawAndCompressedUtf8AndValidImage()
    {
        byte[] srcPng = MakeMinimalPng(32, 24);
        string metaJson = """{"title":"Port Watch Arrivals — Welcome Tour","credits":"0.00cr · ★"}""";
        string largePanelsJson = JsonSerializer.Serialize(new
        {
            feed = "tacsim.quests",
            note = "Unicode check: — · «» 日本語",
            items = Enumerable.Range(0, 80).Select(i => new { id = i, name = $"Quest Checkpoint #{i}" })
        }, TacSimJsonOptions.Compact);

        byte[] written = PngMetadataCodec.InjectItxtChunks(srcPng,
        [
            new PngTextChunk(PngChunkKeywords.Meta, metaJson, Compressed: false),
            new PngTextChunk(PngChunkKeywords.Panels, largePanelsJson, Compressed: true)
        ]);

        // Must still decode cleanly as a valid PNG image
        using (var ms = new MemoryStream(written))
        using (var img = Image.FromStream(ms))
        {
            Assert.That(img.Width, Is.EqualTo(32));
            Assert.That(img.Height, Is.EqualTo(24));
        }

        // Must read back exact chunks with CRC verification
        var chunks = PngMetadataCodec.ReadTextChunks(written);
        Assert.That(chunks.ContainsKey(PngChunkKeywords.Meta), Is.True);
        Assert.That(chunks.ContainsKey(PngChunkKeywords.Panels), Is.True);
        Assert.That(chunks[PngChunkKeywords.Meta].Compressed, Is.False);
        Assert.That(chunks[PngChunkKeywords.Meta].Text, Is.EqualTo(metaJson));
        Assert.That(chunks[PngChunkKeywords.Panels].Compressed, Is.True);
        Assert.That(chunks[PngChunkKeywords.Panels].Text, Is.EqualTo(largePanelsJson));

        // Replacing an existing chunk overwrites cleanly without duplicating
        byte[] updated = PngMetadataCodec.InjectItxtChunks(written,
        [
            new PngTextChunk(PngChunkKeywords.Meta, """{"title":"Updated"}""", Compressed: false)
        ]);
        var updatedChunks = PngMetadataCodec.ReadTextChunks(updated);
        Assert.That(updatedChunks[PngChunkKeywords.Meta].Text, Is.EqualTo("""{"title":"Updated"}"""));
        Assert.That(updatedChunks[PngChunkKeywords.Panels].Text, Is.EqualTo(largePanelsJson));
    }

    [Test]
    public void ScreenshotNamer_InfersExpectedFilenamesAcrossModalsAndOcrFallback()
    {
        // 1. Arrivals + Welcome Card (Memory)
        var hudWelcome = new HudChunk
        {
            LocationText = "PORT WATCH ARRIVALS [FLOOR 1]",
            StageLabel = "Station Walk",
            RoomId = "room.c03_arrivals",
            IsArrivalWelcomeVisible = true,
            IsRoomQuestBannerVisible = true
        };
        var dec1 = ScreenshotNamer.Infer(1, hudWelcome, null);
        Assert.That(dec1.FileName, Is.EqualTo("001_port-watch-arrivals_welcome-tour.png"));
        Assert.That(dec1.HumanTitle, Is.EqualTo("Port Watch Arrivals — Welcome Tour"));
        Assert.That(dec1.Tags, Contains.Item("room.c03_arrivals"));

        // 2. Trade Terminal + Active Tab + Sub-panel
        var hudTrade = new HudChunk
        {
            LocationText = "COMMODITIES EXCHANGE [FLOOR 1]",
            StageLabel = "Station Walk",
            RoomId = "room.c07_exchange",
            Modals =
            [
                new ModalSnapshot
                {
                    Id = "trade_terminal",
                    DisplayName = "Trade & Port Terminal",
                    IsOpen = true,
                    ActiveTab = "Exchange",
                    Extra = new Dictionary<string, object?> { ["openSubPanels"] = new List<string> { "LotInspector" } }
                }
            ]
        };
        var dec2 = ScreenshotNamer.Infer(12, hudTrade, null);
        Assert.That(dec2.FileName, Is.EqualTo("012_commodities-exchange_trade-exchange-lot-inspector.png"));
        Assert.That(dec2.ActiveTabs["trade_terminal"], Is.EqualTo("Exchange"));

        // 3. Quest Dialog
        var hudQuest = new HudChunk
        {
            LocationText = "REGISTRY & CO-OP DESK [FLOOR 1]",
            Modals =
            [
                new ModalSnapshot
                {
                    Id = "quest_dialog",
                    DisplayName = "Quest Dialog",
                    IsOpen = true,
                    Title = "[!] First Papers at the Registry [Step 1/8]"
                }
            ]
        };
        var dec3 = ScreenshotNamer.Infer(3, hudQuest, null);
        Assert.That(dec3.FileName, Is.EqualTo("003_registry-and-co-op-desk_quest-dialog-first-papers-at-the-registry.png"));

        // 4. Login Character Select overrides location
        var hudLogin = new HudChunk
        {
            IsLoginOverlayVisible = true,
            LoginSubScreen = "CharacterSelect",
            Modals = [new ModalSnapshot { Id = "login", DisplayName = "Login", IsOpen = true, ActiveTab = "CharacterSelect" }]
        };
        var dec4 = ScreenshotNamer.Infer(4, hudLogin, null);
        Assert.That(dec4.FileName, Is.EqualTo("004_login_character-select.png"));

        // 5. Pure OCR fallback with pipe-as-I context strip & visual modal
        var visOnly = new VisionChunk
        {
            OcrAvailable = true,
            InferredLocationOcr = ScreenVisionAnalyzer.RepairCommonOcrGlitches("PORT WATCH ARRIVALS [FLOOR 11"),
            InferredContextStripOcr = "Station Walk I Room: room.c03_arrivaIs",
            HasVisualModalOverlay = true,
            InferredModalTitleOcr = "CARGO HOLD & INVENTORY"
        };
        var dec5 = ScreenshotNamer.Infer(5, null, visOnly);
        Assert.That(dec5.Location, Is.EqualTo("PORT WATCH ARRIVALS [FLOOR 1]"));
        Assert.That(dec5.Stage, Is.EqualTo("Station Walk"));
        Assert.That(dec5.RoomId, Is.EqualTo("room.c03_arrivals"));
        Assert.That(dec5.FileName, Is.EqualTo("005_port-watch-arrivals_modal-cargo-hold-and-inventory.png"));
        Assert.That(dec5.NamingSource, Is.EqualTo("vision-ocr"));
    }

    [Test]
    public void HotkeyParser_ParsesValidChordsAndRejectsAltF4()
    {
        Assert.That(HotkeyParser.TryParse("F4", out var f4, out _), Is.True);
        Assert.That(f4!.CanonicalName, Is.EqualTo("F4"));
        Assert.That(f4.VirtualKey, Is.EqualTo(0x73u));
        Assert.That(f4.Modifiers, Is.EqualTo(HotkeyParser.MOD_NOREPEAT));

        Assert.That(HotkeyParser.TryParse("ctrl+shift+f9", out var csf9, out _), Is.True);
        Assert.That(csf9!.CanonicalName, Is.EqualTo("Ctrl+Shift+F9"));
        Assert.That((csf9.Modifiers & HotkeyParser.MOD_CONTROL) != 0, Is.True);
        Assert.That((csf9.Modifiers & HotkeyParser.MOD_SHIFT) != 0, Is.True);

        Assert.That(HotkeyParser.TryParse("Alt+F4", out _, out string? altErr), Is.False);
        Assert.That(altErr, Does.Contain("Alt+F4"));

        Assert.That(HotkeyParser.TryParse("Ctrl+Shift", out _, out _), Is.False);
        Assert.That(HotkeyParser.TryParse("Ctrl+A+B", out _, out _), Is.False);
    }

    [Test]
    public void SessionStore_PersistsOrderResumesAndSupportsUndo()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_shot_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SessionStore(tmpDir, "unit-test");
            int s1 = store.ReserveNextSequence();
            Assert.That(s1, Is.EqualTo(1));
            string f1 = "001_port-watch-arrivals_welcome-tour.png";
            File.WriteAllBytes(Path.Combine(tmpDir, f1), MakeMinimalPng());
            store.RecordShot(new SessionShotEntry { Sequence = s1, FileName = f1, InferredTitle = "First" });

            int s2 = store.ReserveNextSequence();
            Assert.That(s2, Is.EqualTo(2));
            string f2 = "002_registry_quest-dialog.png";
            File.WriteAllBytes(Path.Combine(tmpDir, f2), MakeMinimalPng());
            store.RecordShot(new SessionShotEntry { Sequence = s2, FileName = f2, InferredTitle = "Second" });

            Assert.That(File.Exists(store.ManifestPath), Is.True);
            Assert.That(File.Exists(store.IndexHtmlPath), Is.True);

            // Re-open in a fresh SessionStore instance to verify sequence persistence
            var reopened = new SessionStore(tmpDir);
            Assert.That(reopened.Manifest.Shots.Count, Is.EqualTo(2));
            Assert.That(reopened.Manifest.NextSequence, Is.EqualTo(3));

            // Undo removes #002 file and rewinds NextSequence back to 2
            var undone = reopened.UndoLastShot();
            Assert.That(undone, Is.Not.Null);
            Assert.That(undone!.Sequence, Is.EqualTo(2));
            Assert.That(File.Exists(Path.Combine(tmpDir, f2)), Is.False);
            Assert.That(reopened.Manifest.NextSequence, Is.EqualTo(2));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void ParseContextFocusStrip_RepairsOcrPipeAndRoomCase()
    {
        var (st1, rm1) = TacSimStateExtractor.ParseContextFocusStrip("Station Walk | Room: room.c03_arrivals");
        Assert.That(st1, Is.EqualTo("Station Walk"));
        Assert.That(rm1, Is.EqualTo("room.c03_arrivals"));

        var (st2, rm2) = TacSimStateExtractor.ParseContextFocusStrip("Station Walk I Room: room.c03_arrivaIs");
        Assert.That(st2, Is.EqualTo("Station Walk"));
        Assert.That(rm2, Is.EqualTo("room.c03_arrivals"));
    }

    [Test]
    public void SessionManager_CreatesListsAndDisambiguatesSessions()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "tacsim_mgr_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var mgr = new SessionManager(tmpRoot);
            var s1 = mgr.CreateSession("Onboarding Tour", "Audit arrival & steps 1-4");
            var s2 = mgr.CreateSession("Onboarding Tour", "Second pass");
            var s3 = mgr.CreateSession("Trade Terminal", "Market & cargo layout");

            Assert.That(Path.GetFileName(s1.OutputDirectory), Is.EqualTo("onboarding-tour"));
            Assert.That(Path.GetFileName(s2.OutputDirectory), Is.EqualTo("onboarding-tour-2"));
            Assert.That(Path.GetFileName(s3.OutputDirectory), Is.EqualTo("trade-terminal"));
            Assert.That(s1.Manifest.Description, Is.EqualTo("Audit arrival & steps 1-4"));

            var list = mgr.ListSessions();
            Assert.That(list.Count, Is.EqualTo(3));

            var reopened = mgr.OpenInitialSession("trade-terminal");
            Assert.That(reopened.OutputDirectory, Is.EqualTo(s3.OutputDirectory));
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    [Test]
    public void AppSettings_RoundTripsThroughJsonConfig()
    {
        string tmpRoot = Path.Combine(Path.GetTempPath(), "tacsim_cfg_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var original = new AppSettings
            {
                CaptureHotkey = "Ctrl+Shift+F9",
                UndoHotkey = "none",
                EnableMemory = true,
                EnableOcr = false,
                ShowToast = false,
                PlaySound = false,
                FollowLatestShot = false,
                MinimizeToTrayOnClose = true,
                LastSessionFolder = "onboarding-tour"
            };
            original.Save(tmpRoot);

            var loaded = AppSettings.Load(tmpRoot);
            Assert.That(loaded.CaptureHotkey, Is.EqualTo("Ctrl+Shift+F9"));
            Assert.That(loaded.UndoHotkey, Is.EqualTo("none"));
            Assert.That(loaded.EnableOcr, Is.False);
            Assert.That(loaded.MinimizeToTrayOnClose, Is.True);
            Assert.That(loaded.LastSessionFolder, Is.EqualTo("onboarding-tour"));
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    [Test]
    public void SessionStore_UpdateShotAnnotation_RewritesPngMetaChunkAndPreservesPanels()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "tacsim_note_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SessionStore(tmpDir, "notes-test");
            string fileName = "001_port-watch-arrivals_welcome-tour.png";
            string filePath = Path.Combine(tmpDir, fileName);

            var initialMeta = new MetaChunk { Sequence = 1, FileName = fileName, InferredTitle = "Old Title", Location = "PORT WATCH ARRIVALS" };
            byte[] png = PngMetadataCodec.InjectItxtChunks(MakeMinimalPng(),
            [
                new PngTextChunk(PngChunkKeywords.Meta, JsonSerializer.Serialize(initialMeta, TacSimJsonOptions.Pretty), Compressed: false),
                new PngTextChunk(PngChunkKeywords.Panels, """{"panelFeeds":{"tacsim.quests":{"active":[]}}}""", Compressed: true)
            ]);
            File.WriteAllBytes(filePath, png);

            store.RecordShot(new SessionShotEntry { Sequence = 1, FileName = fileName, InferredTitle = "Old Title" });

            bool updated = store.UpdateShotAnnotation(1, "Arrival Hall — Clutter Audit", "Move quest tracker out of right rail");
            Assert.That(updated, Is.True);
            Assert.That(store.Manifest.Shots[0].InferredTitle, Is.EqualTo("Arrival Hall — Clutter Audit"));
            Assert.That(store.Manifest.Shots[0].DesignNote, Is.EqualTo("Move quest tracker out of right rail"));

            var chunks = PngMetadataCodec.ReadTextChunksFromFile(filePath);
            var persistedMeta = JsonSerializer.Deserialize<MetaChunk>(chunks[PngChunkKeywords.Meta].Text, TacSimJsonOptions.Pretty)!;
            Assert.That(persistedMeta.InferredTitle, Is.EqualTo("Arrival Hall — Clutter Audit"));
            Assert.That(persistedMeta.DesignNote, Is.EqualTo("Move quest tracker out of right rail"));
            Assert.That(chunks[PngChunkKeywords.Panels].Text, Does.Contain("tacsim.quests"));

            // DeleteShot removes entry and file cleanly
            var deleted = store.DeleteShot(1);
            Assert.That(deleted, Is.Not.Null);
            Assert.That(File.Exists(filePath), Is.False);
            Assert.That(store.Manifest.Shots.Count, Is.EqualTo(0));
        }
        finally
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Test]
    public void HotkeyRecorderBox_MapsCommonKeysToParserTokens()
    {
        Assert.That(HotkeyRecorderBox.MapKeysToToken(Keys.F4), Is.EqualTo("F4"));
        Assert.That(HotkeyRecorderBox.MapKeysToToken(Keys.Back), Is.EqualTo("Back"));
        Assert.That(HotkeyRecorderBox.MapKeysToToken(Keys.S), Is.EqualTo("S"));
        Assert.That(HotkeyRecorderBox.MapKeysToToken(Keys.D9), Is.EqualTo("9"));
        Assert.That(HotkeyRecorderBox.MapKeysToToken(Keys.Scroll), Is.EqualTo("ScrollLock"));
    }
}
