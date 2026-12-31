using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The window that was opened last lies on top, and Esc closes that one.</summary>
    [TestFixture]
    internal sealed class TacSimWindowStackTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>Each window by its name in the stack, and one way to open it. None of them goes over the stack.</summary>
        internal static readonly (string name, Action<ScreenStage> open)[] Ways =
        {
            ("SolarSystemMapOverlay", stage => stage.Hud.SolarMap.SetOpen(true)),
            ("PlanetaryGroundChartModal", stage => stage.Hud.GroundChart.SetOpen(true)),
            ("OocArenaLobbyModal", stage => stage.Hud.Overlays.ShowArenaLobbyModal(true)),
            ("CharacterShipSheetModal", stage => stage.Hud.CharacterSheet.SetOpen(true)),
            ("InventoryManifestModal", stage => stage.Hud.InventoryModal.SetOpen(true)),
            ("OpsDirectoryModal", stage => stage.Hud.OpsDirectory.SetOpen(true)),
            ("QuestAndOpsJournalModal", stage => stage.Hud.QuestJournal.SetOpen(true)),
            ("NpcQuestDialogModal", stage => Assert.IsTrue(stage.Hud.QuestJournal.OpenQuestDialogByKey("any"))),
            ("SceneAndSignalIntelModal", stage => stage.Hud.SceneIntelModal.SetOpen(true)),
            ("SocialMailCommsModal", stage => stage.Hud.SocialModal.SetOpen(true)),
            ("KeybindsAndMacrosModal", stage => stage.Hud.KeybindHelp.SetOpen(true)),
            ("CommandPaletteModal", stage => stage.Hud.CommandPalette.SetOpen(true)),
            ("ModalInspector", stage => stage.Hud.ShowDetailModal("A note", "Some words.")),
            ("TradeAndSailingTerminal", stage => stage.Hud.OpenTradeAndSailingModal("TRADE", openSailingTab: false)),
            (TacSimHudController.QuestionPanelName, stage => stage.Hud.QuestionPanel.Show(() => KitPanelBoard.Talk(isShort: true))),
            (TacSimHudController.CoopPanelName, stage => stage.Hud.CoopPanel.Show(() => KitPanelBoard.Talk(isShort: true))),
            (TacSimWindowStack.Options, stage => stage.Hud.DisplayOptions.SetOpen(true)),
            (TacSimWindowStack.BugReport, stage => stage.Hud.BugReportModal.SetOpen(true)),
            (TacSimWindowStack.Minds, stage => stage.Hud.OpenMinds()),
        };

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            // In the running client the HUD finds the connection by itself.
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        /// <summary>What the client does in each frame.</summary>
        private static void Frame(ScreenStage stage)
        {
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static void Open(ScreenStage stage, string name)
        {
            Ways.Single(one => one.name == name).open(stage);
            Frame(stage);
        }

        private static RectTransform WindowOf(ScreenStage stage, string name) =>
            name == TacSimWindowStack.Options ? stage.Hud.DisplayOptions.Overlay :
            name == TacSimWindowStack.BugReport ? stage.Hud.BugReportModal.Window :
            name == TacSimWindowStack.Minds ? stage.Minds.Window : stage.Hud.Room.Named(name);

        private static bool IsOpen(ScreenStage stage, string name) => WindowOf(stage, name).gameObject.activeInHierarchy;

        /// <summary>
        /// The open window that is drawn last, by the order of its canvas and then by the order of the parts. The menu and the bar
        /// are no windows.
        /// </summary>
        private static string DrawnLast(ScreenStage stage)
        {
            string Order(string name)
            {
                var path = new List<string>();
                for (var at = (Transform)WindowOf(stage, name); at != null; at = at.parent)
                {
                    if (at.GetComponent<Canvas>() is { } canvas)
                    {
                        path.Insert(0, canvas.sortingOrder.ToString("D4"));
                        break;
                    }
                    path.Insert(0, at.GetSiblingIndex().ToString("D4"));
                }
                return string.Join("/", path);
            }
            return Ways.Select(one => one.name).Where(name => IsOpen(stage, name)).OrderBy(Order, StringComparer.Ordinal).LastOrDefault() ?? string.Empty;
        }

        // ---- The one that opened last -------------------------------------------------------------------------

        [Test]
        public void TheStackKnowsEveryWindow() => With("main-log", stage =>
        {
            CollectionAssert.IsSubsetOf(stage.Hud.Room.Windows.Select(one => one.name), stage.Hud.WindowStack.Names);
            CollectionAssert.AreEquivalent(Ways.Select(one => one.name), stage.Hud.WindowStack.Names);
        });

        private static IEnumerable<string> First => Ways.Select(one => one.name);

        [TestCaseSource(nameof(First))]
        public void EachWindowOpensOverThisOne_AndEscClosesThemInTurn(string first) => With("main-log", stage =>
        {
            foreach (var (second, _) in Ways.Where(one => one.name != first))
            {
                Open(stage, first);
                Assert.AreEqual(first, DrawnLast(stage), "alone");
                Open(stage, second);
                Assert.AreEqual(second, DrawnLast(stage), $"{second} over {first}");
                bool stays = IsOpen(stage, first);
                Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
                Frame(stage);
                Assert.IsFalse(IsOpen(stage, second), $"Esc closes {second}");
                Assert.AreEqual(stays, IsOpen(stage, first), $"and not {first}");
                if (!stays) continue;
                Assert.AreEqual(first, DrawnLast(stage));
                Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
                Frame(stage);
                Assert.IsFalse(IsOpen(stage, first));
            }
            Assert.IsFalse(stage.Hud.TryCloseTopmostModal());
        });

        [Test]
        public void OnlyTheOptionsCloseWhenAnotherWindowTakesTheirPlace() => With("main-log", stage =>
        {
            foreach (var (first, _) in Ways.Where(one => one.name != "SocialMailCommsModal"))
            {
                Open(stage, first);
                Open(stage, "SocialMailCommsModal");
                Assert.AreEqual(first != TacSimWindowStack.Options, IsOpen(stage, first), first);
                while (stage.Hud.TryCloseTopmostModal()) Frame(stage);
            }
        });

        [Test]
        public void TheMindsCanLieBetweenTwoWindows() => With("main-log", stage =>
        {
            Open(stage, "InventoryManifestModal");
            Open(stage, TacSimWindowStack.Minds);
            Open(stage, "QuestAndOpsJournalModal");
            Assert.AreEqual("QuestAndOpsJournalModal", DrawnLast(stage));
            stage.Hud.TryCloseTopmostModal();
            Frame(stage);
            Assert.AreEqual(TacSimWindowStack.Minds, DrawnLast(stage));
            stage.Hud.TryCloseTopmostModal();
            Frame(stage);
            Assert.AreEqual("hold", stage.Open);
        });

        [TestCase(TacSimWindowStack.Minds)]
        [TestCase("ModalInspector")]
        [TestCase("InventoryManifestModal")]
        public void AWindowThatIsOpenedAgainComesToTheFront(string name) => With("main-log", stage =>
        {
            Open(stage, name);
            Open(stage, "SocialMailCommsModal");
            Open(stage, name);
            Assert.AreEqual(name, DrawnLast(stage));
            Open(stage, name == TacSimWindowStack.Minds ? "SocialMailCommsModal" : TacSimWindowStack.Minds);
            Open(stage, name);
            Assert.AreEqual(name, DrawnLast(stage), "also between the two canvases");
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Assert.IsFalse(IsOpen(stage, name));
        });

        [Test]
        public void AReportThatIsCoveredKeepsItsWords() => With("main-log", stage =>
        {
            stage.PressNamed("Nav_Bug");
            Frame(stage);
            var words = stage.Hud.BugReportModal.Window.GetComponentsInChildren<InputField>(true).First();
            words.text = "The door is stuck";
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.AreEqual("InventoryManifestModal", DrawnLast(stage));
            int asked = 0;
            stage.Hud.OnBugReportRequested += () => asked++;
            stage.PressNamed("Nav_Bug");
            Frame(stage);
            Assert.AreEqual(TacSimWindowStack.BugReport, DrawnLast(stage));
            Assert.AreEqual(0, asked, "it is the same report, with the same picture");
            Assert.AreEqual("The door is stuck", words.text);
        });

        // ---- The bar and the keys -----------------------------------------------------------------------------

        [TestCase("Nav_Cargo", "InventoryManifestModal")]
        [TestCase("Nav_Journal", "QuestAndOpsJournalModal")]
        [TestCase("Nav_Social", "SocialMailCommsModal")]
        [TestCase("Nav_Nav", "OpsDirectoryModal")]
        [TestCase("Nav_Sheet", "CharacterShipSheetModal")]
        [TestCase("Nav_Map", "SolarSystemMapOverlay")]
        [TestCase("Nav_Help", "KeybindsAndMacrosModal")]
        public void AWordBringsACoveredWindowToTheFront_AndClosesItOnTop(string word, string window) => With("main-log", stage =>
        {
            foreach (string other in new[] { "TradeAndSailingTerminal", TacSimWindowStack.Minds, TacSimWindowStack.Options })
            {
                stage.PressNamed(word);
                Open(stage, other);
                stage.PressNamed(word);
                Frame(stage);
                Assert.AreEqual(window, DrawnLast(stage), $"from under {other}");
                stage.PressNamed(word);
                Frame(stage);
                Assert.IsFalse(IsOpen(stage, window), "it was on top");
                while (stage.Hud.TryCloseTopmostModal()) Frame(stage);
            }
        });

        [Test]
        public void TheKeyOfTheMindsDoesTheSame() => With("main-log", stage =>
        {
            Assert.IsTrue(stage.Minds.TryHandleHotkeyToggle());
            Open(stage, "InventoryManifestModal");
            stage.Minds.TryHandleHotkeyToggle();
            Frame(stage);
            Assert.AreEqual(TacSimWindowStack.Minds, DrawnLast(stage));
            stage.Minds.TryHandleHotkeyToggle();
            Assert.AreEqual("hold", stage.Open);
        });

        [Test]
        public void TheBugWordLeavesTheOptionsOpen_SoThatTheyAreInThePicture() => With("options-display", stage =>
        {
            string during = null;
            stage.Hud.OnBugReportRequested += () => during = stage.Hud.DisplayOptions.IsOpen ? "options" : "none";
            stage.PressNamed("Nav_Bug");
            Assert.AreEqual("options", during);
            Frame(stage);
            Assert.AreEqual(TacSimWindowStack.BugReport, DrawnLast(stage));
            stage.Hud.TryCloseTopmostModal();
            Frame(stage);
            Assert.AreEqual("options Display", stage.Open);
        });

        // ---- The menu and the studio --------------------------------------------------------------------------

        [Test]
        public void TheMenuLiesAboveAll_AndTheStudioAboveAllButTheMenu() => With("main-log", stage =>
        {
            Open(stage, TacSimWindowStack.Minds);
            stage.Studio.SetStudioOpen(true);
            stage.Hud.PanelBar.Menu.SetOpen(true);
            Frame(stage);
            var menu = stage.Hud.GetComponentsInChildren<Canvas>(true).Single(one => one.name == TacSimEscMenu.MenuName);
            Assert.IsTrue(menu.overrideSorting);
            Assert.IsNotNull(menu.GetComponent<GraphicRaycaster>(), "or its rows get no press");
            // One inside another that does not sort for itself is drawn with it, and has no order of its own.
            bool IsInAnother(Canvas one)
            {
                for (var above = one.transform.parent; above != null; above = above.parent)
                    if (above.GetComponent<Canvas>() != null) return true;
                return false;
            }
            var orders = new Component[] { stage.Hud, stage.Minds, stage.Studio }.SelectMany(root => root.GetComponentsInChildren<Canvas>(true))
                .Where(one => one.overrideSorting || !IsInAnother(one)).ToDictionary(one => one.name, one => one.sortingOrder);
            CollectionAssert.AreEqual(
                new[] { "TacSimCanvas", "PanelBarLayer", "MindTerminalCanvas", stage.Studio.GetComponentInChildren<Canvas>(true).name, TacSimEscMenu.MenuName },
                orders.OrderBy(one => one.Value).Select(one => one.Key));
            Assert.AreEqual(orders.Count, orders.Values.Distinct().Count(), "no two on one order");
        });

        [TestCase("Menu_Options", TacSimWindowStack.Options)]
        [TestCase("Menu_Bug", TacSimWindowStack.BugReport)]
        [TestCase("Menu_World", "SceneAndSignalIntelModal")]
        [TestCase("Menu_GroundChart", "PlanetaryGroundChartModal")]
        public void ARowOfTheMenuOpensItsWindowOverTheMinds(string row, string window) => With("main-log", stage =>
        {
            Open(stage, TacSimWindowStack.Minds);
            stage.PressNamed("Nav_Menu");
            Frame(stage);
            Assert.IsTrue(stage.Hud.PanelBar.Menu.IsOpen, "the window under it was there before");
            stage.PressNamed(row);
            Frame(stage);
            Assert.AreEqual(window, DrawnLast(stage));
        });

        [Test]
        public void AWindowThatOpensClosesTheMenu_AlsoOverAnotherWindow() => With("cargo-hold", stage =>
        {
            stage.PressNamed("Nav_Menu");
            Frame(stage);
            Open(stage, "OpsDirectoryModal");
            Assert.IsFalse(stage.Hud.PanelBar.Menu.IsOpen);
        });

        // ---- The sign-in --------------------------------------------------------------------------------------

        [Test]
        public void TheCleanViewLeavesNoButtonOnTheSignIn_AndHasItAgainAfterwards() => With("main-3d-station", stage =>
        {
            StringAssert.Contains("Restore HUD", stage.Words);
            stage.Hud.ShowLoginOverlay(true);
            StringAssert.DoesNotContain("Restore HUD", stage.Words);
            stage.Hud.ShowLoginOverlay(false);
            StringAssert.Contains("Restore HUD", stage.Words);
        });

        [TestCase("login")]
        [TestCase("characters")]
        public void TheSignInAndTheListOfCharactersHaveAQuit_WithOnePress(string id)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            foreach (var way in picture.Go) way(stage);
            int closed = 0;
            stage.Game.CloseGame = () => closed++;
            typeof(Net.MushWsClient).GetField("_isConnected", Hidden).SetValue(stage.Server.Client, false);
            var quit = stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "LoginQuitButton");
            var options = stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "Btn_DISPLAY / OPTIONS");
            Assert.LessOrEqual(((RectTransform)quit.transform).offsetMax.x, ((RectTransform)options.transform).offsetMin.x, "beside it");
            stage.PressNamed("LoginQuitButton");
            Assert.AreEqual(1, closed);
        }
    }
}
