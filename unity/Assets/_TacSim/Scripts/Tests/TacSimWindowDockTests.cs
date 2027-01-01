using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A window stands in the right area, and the log beside it is read and written in while the window is open.</summary>
    [TestFixture]
    internal sealed class TacSimWindowDockTests
    {
        /// <summary>The smallest board, and one as high on a monitor of 21 to 9.</summary>
        private static readonly Vector2 Smallest = new Vector2(1600f, 900f), Wide = new Vector2(2133f, 900f);
        private static readonly Vector2[] Boards = { Smallest, Wide };

        private static void With(string id, Action<ScreenStage, TacSimWindowRoom> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage, stage.Hud.Room);
        }

        private static bool Seen(RectTransform part) =>
            part != null && part.gameObject.activeInHierarchy && (part.GetComponent<CanvasGroup>() == null || part.GetComponent<CanvasGroup>().alpha > 0f);

        private static RectTransform MindsOf(ScreenStage stage) => stage.Minds.IsTerminalOpen ? stage.Minds.Window : null;

        /// <summary>What the player sees of the one window that is open.</summary>
        private static Rect Standing(ScreenStage stage, Vector2 screen)
        {
            var room = stage.Hud.Room;
            var window = MindsOf(stage) ?? room.Windows.Single(one => one.gameObject.activeSelf);
            var card = TacSimWindowRoom.CardOf.TryGetValue(window.name, out string name) ? room.Named(name) : window;
            if (card.anchorMin != card.anchorMax) return room.Place(card, screen);
            var size = room.MadeSize(card) * card.localScale.x;
            return new Rect(screen * 0.5f + card.anchoredPosition - size * 0.5f, size);
        }

        [TestCase("trade-exchange")]
        [TestCase("cargo-hold")]
        [TestCase("simulator-lobby")]
        [TestCase("directory-decks")]
        [TestCase("mail-inbox")]
        [TestCase("world-scene")]
        [TestCase("main-key-help")]
        [TestCase("main-palette")]
        [TestCase("sheet-pilot")]
        [TestCase("chart-sky")]
        [TestCase("quarry-ground")]
        [TestCase("mind-market")]
        public void AWindowStandsInTheRightArea_BesideTheWholeLog(string id) => With(id, (stage, room) =>
        {
            foreach (var screen in Boards)
            {
                room.Arrange(screen, false, MindsOf(stage));
                var place = Standing(stage, screen);
                Assert.AreEqual(TacSimFrameLayout.RightAreaLeft, place.xMin, 0.01f, "every window begins in the same corner");
                Assert.AreEqual(screen.y - TacSimFrameLayout.RightAreaTop, place.yMax, 0.01f, "the panel bar stays free");
                Assert.LessOrEqual(place.xMax, screen.x - TacSimFrameLayout.SideMargin + 0.01f);
                Assert.GreaterOrEqual(place.yMin, TacSimFrameLayout.BottomMargin - 0.01f);
                foreach (string name in TacSimWindowRoom.PartNames.Where(name => Seen(room.Named(name))))
                    Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{id} covers a piece of {name} at {screen.x}");
                Assert.IsTrue(Seen(room.Named("CommsDrawer")), "the log");
                Assert.IsFalse(Seen(room.Named("InteractBanner")), "E does nothing now");
            }
            Assert.IsTrue(room.Windows.Where(one => one.anchorMin == one.anchorMax).All(one => one.localScale.x == 1f), "letters that are scaled by a little are blurred");
        });

        [Test]
        public void AWindowThatIsTooLargeIsMadeSmaller()
        {
            var place = TacSimWindowRoom.Docked(new Vector2(1000f, 1604f), Smallest, out float scale);
            Assert.AreEqual(0.5f, scale, 0.001f);
            Assert.AreEqual(new Rect(460f, 20f, 500f, 802f), place);
        }

        /// <summary>The bridge with the minimap in its corner, and a window over it.</summary>
        private static void AtTheHelm(Action<ScreenStage> opens, Action<ScreenStage, TacSimWindowRoom> check) => With("space-bridge", (stage, room) =>
        {
            stage.Hud.Minimap.SetDockMidLeft(false);
            opens(stage);
            check(stage, room);
        });

        private static void Exchange(ScreenStage stage) => stage.Hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);

        [Test]
        public void TheMinimapGoesToTheColumnWhenAWindowCoversItsCorner_AndComesBack() => AtTheHelm(Exchange, (stage, room) =>
        {
            // On foot the open log begins where this map would end. At the helm both have their place.
            stage.Hud.Stage = TacSimActiveStage.ShipHelmSeated;
            stage.Hud.LayOutChat();
            var map = room.Named("TacticalMinimap");
            room.Arrange(Smallest, false);
            Assert.IsTrue(stage.Hud.Minimap.IsBesideWindow);
            Assert.IsTrue(Seen(map));
            Assert.AreEqual(stage.Hud.Minimap.ColumnPlace(Smallest), room.Place(map, Smallest));
            foreach (string name in new[] { "CommsDrawer", "PlayerUnitFrame", "TopStrip" })
                Assert.IsFalse(room.Place(map, Smallest).Overlaps(room.Place(room.Named(name), Smallest)), name);
            stage.Hud.ToggleCommsExpanded();
            room.Arrange(Smallest, false);
            Assert.IsTrue(Seen(map));
            Assert.IsFalse(room.Place(map, Smallest).Overlaps(room.Place(room.Named("CommsDrawer"), Smallest)), "the high log");

            // The terminal fills a wide screen too. A window that keeps its size leaves the corner free there.
            room.Arrange(Wide, false);
            Assert.IsTrue(stage.Hud.Minimap.IsBesideWindow);
            stage.Hud.TryCloseTopmostModal();
            stage.Hud.InventoryModal.SetOpen(true);
            room.Arrange(Wide, false);
            Assert.IsFalse(stage.Hud.Minimap.IsBesideWindow, "there is room for both");
            Assert.AreEqual(stage.Hud.Minimap.CornerPlace(Wide), room.Place(map, Wide));
            Assert.IsTrue(Seen(map));

            room.Arrange(Smallest, false);
            stage.Hud.TryCloseTopmostModal();
            room.Arrange(Smallest, false);
            Assert.AreEqual(stage.Hud.Minimap.CornerPlace(Smallest), room.Place(map, Smallest));
            Assert.IsTrue(Seen(map));
        });

        [Test]
        public void TheMinimapStepsBackWhenTheColumnHasNoRoom() => AtTheHelm(Exchange, (stage, room) =>
        {
            room.Named("CommsDrawer").offsetMax = new Vector2(TacSimFrameLayout.ColumnRight, 700f);
            room.Arrange(Smallest, false);
            Assert.IsFalse(stage.Hud.Minimap.IsBesideWindow);
            Assert.IsFalse(Seen(room.Named("TacticalMinimap")));
        });

        [TestCase("trade-exchange")]
        [TestCase("quests-offer")]
        [TestCase("chart-sky")]
        [TestCase("cargo-hold")]
        public void TheMapOfTheDeckStandsStill_AndNoWindowCoversIt(string id) => With(id, (stage, room) =>
        {
            var map = room.Named("DeckMap");
            foreach (var screen in Boards)
            {
                room.Arrange(screen, false);
                Assert.IsTrue(Seen(map));
                Assert.AreEqual(new Rect(TacSimFrameLayout.SideMargin, screen.y - TacSimFrameLayout.MapTop - TacSimFrameLayout.MapHeight, TacSimFrameLayout.ColumnWidth, TacSimFrameLayout.MapHeight), room.Place(map, screen));
                Assert.IsFalse(room.Place(map, screen).Overlaps(Standing(stage, screen)));
                Assert.IsTrue(Seen(room.Named("PlaceHeader")));
            }
        });

        [Test]
        public void AtTheHelmNoStripIsCoveredInHalf() => With("space-bridge", (stage, room) =>
        {
            foreach (string name in new[] { "BridgeHoloControlsStrip", "OrbitalMiningAndTacBar" }) room.Named(name).gameObject.SetActive(true);
            foreach (var toggle in new Action[] { stage.Hud.InventoryModal.ToggleOpen, stage.Hud.SocialModal.ToggleOpen, stage.Hud.KeybindHelp.ToggleOpen })
            {
                toggle();
                room.Arrange(Smallest, false);
                var place = Standing(stage, Smallest);
                foreach (string name in TacSimWindowRoom.PartNames.Where(name => Seen(room.Named(name))))
                    Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), Smallest)), name);
                toggle();
            }
        });

        // ---- What stands behind a window ----------------------------------------------------------------------

        [Test]
        public void ThePartsBehindAWindowGetNoPress_AndTheLogDoes() => With("chart-sky", (stage, room) =>
        {
            var hud = room.Named("CommsDrawer").parent;
            var shield = hud.Find(TacSimWindowRoom.Shield).gameObject;
            room.Arrange(Smallest, false);
            Assert.IsTrue(shield.activeSelf, "a press beside the window goes to nothing in the world");
            Assert.IsTrue(shield.GetComponent<Image>().raycastTarget);
            Assert.AreEqual(0, shield.transform.GetSiblingIndex(), "each part of the HUD is above it");
            foreach (string layer in TacSimWindowRoom.CardOf.Keys)
            {
                var image = room.Named(layer).GetComponent<Image>();
                Assert.AreEqual(0f, image.color.a, "the layer of a chart dims no log");
                Assert.IsFalse(image.raycastTarget, "and takes no press from it");
            }
            stage.Hud.TryCloseTopmostModal();
            room.Arrange(Smallest, false);
            Assert.IsFalse(shield.activeSelf);
        });

        // ---- What the log says ----------------------------------------------------------------------------------

        [TestCase("sheet-ship", "SHIP STATUS (+ship)", "> +ship")]
        [TestCase("directory-operations", "JOBS (+jobs)", "> +jobs")]
        [TestCase("main-key-help", "RUN", "> +ship")]
        [TestCase("simulator-lobby", null, "The server's answer")]
        [TestCase("chart-sky", null, "The server's answer")]
        public void TheLogBesideAWindowHasTheAnswer(string id, string button, string says) => With(id, (stage, room) =>
        {
            if (button != null) stage.Press(button);
            else stage.Hud.AppendLogLine("The server's answer");
            stage.Hud.AppendModalResponseLine("The server's answer");
            room.Arrange(Smallest, false);
            Assert.IsTrue(Seen(room.Named("CommsDrawer")));
            StringAssert.Contains(says, stage.Hud.CommsLog.Shown);
            Assert.IsFalse(Seen(room.Named(TacSimWindowRoom.AnswerStrip)), "it is said once");
        });

        [Test]
        public void TheQuestionBeforeASecondPressIsSeenInTheLog_OnAnyTab() => With("sailing-route", (stage, room) =>
        {
            stage.Hud.PlanTripTo("isidis");
            stage.Hud.SelectChatLogTab(ChatLogTab.Combat);
            stage.Game.ExecutePlayerCommand("+ship/undock isidis");
            room.Arrange(Smallest, false);
            Assert.IsTrue(Seen(room.Named("CommsDrawer")));
            Assert.AreEqual(ChatLogTab.All, stage.Hud.ActiveChatTab);
            Assert.IsTrue(stage.Hud.CommsLog.AtEnd);
            StringAssert.Contains("Press again to send", stage.Hud.CommsLog.Shown);
            string Button()
            {
                typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
                return stage.Hud.SailingUndockLabelSnapshot;
            }
            Assert.AreEqual("Press Again to Leave", Button());
            TacSimSecondPress.DropWaiting();
            Assert.AreEqual("Clear & Undock", Button());
        });

        // ---- The keys ---------------------------------------------------------------------------------------------

        private static bool Enter(ScreenStage stage) =>
            stage.Hud.TryHandleChatActivationInput(string.Empty, plusKeyDown: false, slashKeyDown: false, atKeyDown: false, enterKeyDown: true);

        /// <summary>Unity's field gets Enter and Esc before the HUD does, and has let go of the keys when the HUD reads them.</summary>
        private static void TakesTheKeyFirst(ScreenStage stage, InputField field)
        {
            stage.Hud.NoteWhoHasTheKeys();
            field.DeactivateInputField();
        }

        [TestCase("trade-exchange")]
        [TestCase("chart-sky")]
        [TestCase("mind-market")]
        [TestCase("simulator-lobby")]
        public void EnterWritesInTheLogBesideAWindow_AndEscLeavesItBeforeTheWindow(string id) => With(id, (stage, _) =>
        {
            var hud = stage.Hud;
            var line = hud.ChatInputForTests;
            Assert.IsTrue(Enter(stage));
            Assert.IsTrue(line.isFocused);
            Assert.IsTrue(hud.IsTextInputFocused, "no key of the game works while the player writes");
            line.text = "say hi";

            TakesTheKeyFirst(stage, line);
            hud.HandleEscape();
            Assert.IsFalse(line.isFocused);
            Assert.IsTrue(hud.IsModalOpen, "the first Esc leaves the line");
            stage.Pass(50);
            Assert.IsTrue(stage.Game.Player.InputSuspended, "and the figure still stands");

            hud.NoteWhoHasTheKeys();
            hud.HandleEscape();
            Assert.IsFalse(hud.IsModalOpen, "the second one closes the window");
        });

        [Test]
        public void EscInTheLogDoesNotDropTheTarget() => With("main-log", (stage, _) =>
        {
            int world = 0;
            stage.Hud.OnEscapePressedWithNoModal += () => ++world > 0;
            Assert.IsTrue(Enter(stage));
            TakesTheKeyFirst(stage, stage.Hud.ChatInputForTests);
            stage.Hud.HandleEscape();
            Assert.AreEqual(0, world);
            stage.Hud.NoteWhoHasTheKeys();
            stage.Hud.HandleEscape();
            Assert.AreEqual(1, world);
        });

        [Test]
        public void TheEnterThatEndsALineInAWindowStaysThere() => With("trade-exchange", (stage, _) =>
        {
            var filter = stage.Hud.GetComponentsInChildren<InputField>().First(field => ((Text)field.placeholder).text == "good, seller or #id");
            filter.ActivateInputField();
            TakesTheKeyFirst(stage, filter);
            Assert.IsFalse(Enter(stage));
            Assert.IsFalse(stage.Hud.ChatInputForTests.isFocused);
            stage.Hud.NoteWhoHasTheKeys();
            Assert.IsTrue(Enter(stage), "the next one is for the log");
        });

        [TestCase("LogField")]
        [TestCase("LogSearchField")]
        public void TheEnterThatSendsALineOrEndsASearchDoesNotOpenTheFieldAgain(string name) => With("main-log", (stage, _) =>
        {
            stage.PressNamed("LogSearch");
            foreach (var one in stage.Hud.GetComponentsInChildren<InputField>()) one.DeactivateInputField();
            var field = stage.Hud.GetComponentsInChildren<InputField>().Single(one => one.name == name);
            field.ActivateInputField();
            TakesTheKeyFirst(stage, field);
            Assert.IsFalse(Enter(stage));
            Assert.IsFalse(stage.Hud.IsTextInputFocused, "the next keys are for the walk");
            stage.Hud.NoteWhoHasTheKeys();
            Assert.IsTrue(Enter(stage), "the next one opens it");
        });

        [Test]
        public void AfterTheEnterThatSendsALineTheFirstEscIsForTheGame() => With("main-log", (stage, _) =>
        {
            int world = 0;
            stage.Hud.OnEscapePressedWithNoModal += () => ++world > 0;
            var before = EventSystem.current;
            var events = new GameObject("Events").AddComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                var line = stage.Hud.ChatInputForTests;
                Assert.IsTrue(Enter(stage));
                events.SetSelectedGameObject(line.gameObject);
                TakesTheKeyFirst(stage, line);
                Assert.IsFalse(Enter(stage));
                stage.Hud.NoteWhoHasTheKeys();
                stage.Hud.HandleEscape();
                Assert.AreEqual(1, world, "the field was left with the Enter already");
            }
            finally
            {
                EventSystem.current = before;
                UnityEngine.Object.DestroyImmediate(events.gameObject);
            }
        });

        [TestCase("options-display")]
        [TestCase("bug-report")]
        [TestCase("main-palette")]
        [TestCase("studio-workspace")]
        public void EnterDoesNotWriteInALogThatIsCovered(string id) => With(id, (stage, _) =>
        {
            foreach (var field in stage.Hud.GetComponentsInChildren<InputField>()) field.DeactivateInputField();
            stage.Hud.NoteWhoHasTheKeys();
            // The stand-in for the engine does not wake the studio, which makes itself known then.
            var active = typeof(TacSimContentStudioModal).GetProperty(nameof(TacSimContentStudioModal.ActiveInstance));
            var before = active.GetValue(null);
            active.GetSetMethod(true).Invoke(null, new object[] { stage.Studio });
            try { Assert.IsFalse(Enter(stage)); }
            finally { active.GetSetMethod(true).Invoke(null, new[] { before }); }
        });
    }
}
