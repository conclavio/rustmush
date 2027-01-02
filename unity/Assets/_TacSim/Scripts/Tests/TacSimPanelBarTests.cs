using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The panel bar at the top right, the menu under it, and the clean way out of the game.</summary>
    [TestFixture]
    internal sealed class TacSimPanelBarTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Vector2 Board = new Vector2(1600f, 900f);
        private static readonly string[] Windows = { "Nav_Cargo", "Nav_Journal", "Nav_Social", "Nav_Nav", "Nav_Sheet", "Nav_Map" };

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

        /// <summary>What the client does at the end of each frame.</summary>
        private static void Frame(ScreenStage stage) => typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);

        private static RectTransform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
        private static bool OnScreen(ScreenStage stage, string name) => Part(stage, name).gameObject.activeInHierarchy;
        private static string[] Capped(ScreenStage stage) => Windows.Concat(new[] { "Nav_Help", "Nav_Bug", "Nav_Menu" }).Where(stage.Hud.PanelBar.HasCap).ToArray();

        // ---- The bar ----------------------------------------------------------------------------------------

        [Test]
        public void EachWordOpensItsWindow_AndTheBarStaysAboveIt() => With("main-log", stage =>
        {
            Assert.IsTrue(OnScreen(stage, TacSimPanelBar.BarName));
            foreach (var (name, at) in new[]
            {
                ("Nav_Cargo", "hold"), ("Nav_Journal", "quests"), ("Nav_Social", "squad"), ("Nav_Nav", "directory"), ("Nav_Sheet", "sheet"),
                ("Nav_Map", "chart"), ("Nav_Help", "keys"),
            })
            {
                stage.PressNamed(name);
                Frame(stage);
                StringAssert.StartsWith(at, stage.Open, name);
                Assert.IsTrue(OnScreen(stage, name), $"{name} can close its window again");
                stage.PressNamed(name);
                Assert.AreEqual("StationWalk", stage.Open, name);
            }
            stage.PressNamed("Nav_Bug");
            Assert.AreEqual("report", stage.Open);
        });

        [Test]
        public void TheBarLiesOverTheDimmedScreen_AndAWordTakesThePlaceOfTheOptions() => With("options-display", stage =>
        {
            var layer = Part(stage, "PanelBarLayer").GetComponent<Canvas>();
            Assert.IsTrue(layer.overrideSorting);
            Assert.Greater(layer.sortingOrder, 20);
            stage.PressNamed("Nav_Cargo");
            Assert.AreEqual("hold", stage.Open, "it would open behind the options");
        });

        [TestCase("main-log", "Nav_Cargo Nav_Journal Nav_Social Nav_Nav Nav_Sheet Nav_Map Nav_Help Nav_Bug Nav_Menu")]
        [TestCase("space-bridge", "Nav_Cargo Nav_Nav Nav_Sheet Nav_Map Nav_Help Nav_Bug Nav_Menu")]
        [TestCase("cockpit-seat", "Nav_Cargo Nav_Journal Nav_Social Nav_Sheet Nav_Help Nav_Bug Nav_Menu")]
        [TestCase("space-docking", "Nav_Help Nav_Bug Nav_Menu")]
        [TestCase("cargo-hold", "Nav_Cargo Nav_Journal Nav_Social Nav_Nav Nav_Sheet Nav_Map Nav_Help Nav_Bug")]
        [TestCase("replay-match", "Nav_Cargo Nav_Journal Nav_Social Nav_Nav Nav_Sheet Nav_Map Nav_Help Nav_Bug")]
        public void AKeyHasItsCapOnlyWhereItDoesThat(string id, string capped) => With(id, stage =>
        {
            CollectionAssert.AreEqual(capped.Split(' '), Capped(stage));
            foreach (string name in Windows) Assert.IsTrue(OnScreen(stage, name), "the word can be pressed there all the same");
        });

        [Test]
        public void EachStateOfTheConnectionHasItsWordAndItsShape_AndNoneIsAmber() => With("main-log", stage =>
        {
            var bar = stage.Hud.PanelBar;
            var seen = new List<(string word, Sprite shape)>();
            foreach (MushWsConnectionState state in Enum.GetValues(typeof(MushWsConnectionState)))
            {
                stage.Hud.SetConnectionBadge(state);
                seen.Add((bar.ConnectionWord, bar.ConnectionMark));
                Assert.AreNotEqual(TacSimBarParts.Amber, Part(stage, "ConnectionMark").GetComponent<Image>().color, bar.ConnectionWord);
            }
            CollectionAssert.AreEquivalent(new[] { "Disconnected", "Connecting", "Online", "Reconnecting", "Session ended" }, seen.Select(one => one.word));
            Assert.AreEqual(5, seen.Select(one => one.shape).Distinct().Count());
        });

        [Test]
        public void TheNineShapesAreNineShapes()
        {
            string Drawn(TacSimBarParts.Shape shape) => string.Concat(Enumerable.Range(0, 24 * 24).Select(at => TacSimBarParts.Covered(shape, at % 24, at / 24) > 0.5f ? '#' : '.'));
            var shapes = Enum.GetValues(typeof(TacSimBarParts.Shape)).Cast<TacSimBarParts.Shape>().ToDictionary(shape => shape, Drawn);
            Assert.AreEqual(9, shapes.Values.Distinct().Count());
            char Middle(TacSimBarParts.Shape shape) => shapes[shape][12 * 24 + 12];
            Assert.AreEqual('#', Middle(TacSimBarParts.Shape.Dot));
            Assert.AreEqual('.', Middle(TacSimBarParts.Shape.Ring));
            int Points(TacSimBarParts.Shape shape) => shapes[shape].Count(point => point == '#');
            Assert.Less(Points(TacSimBarParts.Shape.DashedRing), Points(TacSimBarParts.Shape.Ring), "it has gaps");
        }

        [Test]
        public void ALostConnectionHasItsWordInTheBar_AndTheLogSaysWhenItIsTriedAgain() => With("main-log", stage =>
        {
            var ws = stage.Server.Client;
            typeof(MushWsClient).GetProperty("State").SetValue(ws, MushWsConnectionState.Reconnecting);
            var clock = (double)typeof(MushWsClient).GetMethod("MonotonicSeconds", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            typeof(MushWsClient).GetField("_nextReconnectAtMonotonicSec", Hidden).SetValue(ws, clock + 14.5);
            float left = Part(stage, TacSimPanelBar.BarName).offsetMin.x;
            stage.Hud.SetConnectionBadge(ws.State);
            Assert.AreEqual("Reconnecting", stage.Hud.PanelBar.ConnectionWord);
            StringAssert.DoesNotContain("ext try", string.Join(" ", Part(stage, TacSimPanelBar.BarName).GetComponentsInChildren<Text>().Select(text => text.text)));
            Assert.Less(Part(stage, TacSimPanelBar.BarName).offsetMin.x, left, "the bar grows to the left");
            Assert.AreEqual(Part(stage, TacSimPanelBar.BarName).offsetMin.x - TacSimFrameLayout.Gap, Part(stage, "TopStrip").offsetMax.x, 0.01f, "and the place gives way");
        });

        [Test]
        public void TheMailCountStandsAtSocial_InCyan() => With("main-log", stage =>
        {
            var bar = stage.Hud.PanelBar;
            bar.ShowUnread(3);
            Assert.AreEqual("3", bar.BadgeOf("Nav_Social"));
            Assert.AreEqual(TacSimBarParts.Cyan, stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "Nav_Social").GetComponentsInChildren<Image>(true).Single(one => one.name == "Badge").color);
            bar.ShowUnread(250);
            Assert.AreEqual("99+", bar.BadgeOf("Nav_Social"));
            bar.ShowUnread(0);
            Assert.AreEqual(string.Empty, bar.BadgeOf("Nav_Social"));
        });

        [Test]
        public void TheJournalIsAmberOnlyWhileAQuestAsksForSomething() => With("main-log", stage =>
        {
            var bar = stage.Hud.PanelBar;
            Assert.IsTrue(bar.JournalAsks, "Yusra has an offer here");
            Assert.AreEqual(TacSimBarParts.Amber, bar.JournalColor);
            Assert.AreEqual("!", bar.BadgeOf("Nav_Journal"), "not by the color alone");
            stage.Push("tacsim.marks", JsonNode.Parse(@"{""marks"":[]}"));
            stage.Push("tacsim.quests", JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[]}"));
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(bar.JournalAsks);
            Assert.AreNotEqual(TacSimBarParts.Amber, bar.JournalColor);
            Assert.AreEqual(string.Empty, bar.BadgeOf("Nav_Journal"));
        });

        [Test]
        public void TheFiguresOfTheShipStandUnderTheBar_WhileNoWindowIsOpen() => With("main-log", stage =>
        {
            Assert.IsTrue(OnScreen(stage, TacSimPanelBar.StatusStrip));
            StringAssert.IsMatch(@"^Salt Moth Hold \d+/\d+ t Tank \d+/\d+ t Stores \d+ d .*\d.* ?cr$", stage.Hud.PanelBar.ShipLine);
            StringAssert.DoesNotContain("Hold ", stage.Hud.TopBarShipAndClockSnapshot, "not twice");
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.IsFalse(OnScreen(stage, TacSimPanelBar.StatusStrip));
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.IsTrue(OnScreen(stage, TacSimPanelBar.StatusStrip));
        });

        [TestCase("main-log")]
        [TestCase("main-bridge")]
        [TestCase("cargo-hold")]
        [TestCase("chart-sky")]
        [TestCase("trade-exchange")]
        [TestCase("space-bridge")]
        [TestCase("space-docking")]
        [TestCase("cockpit-seat")]
        [TestCase("quarry-site")]
        [TestCase("replay-match")]
        public void NothingStandsBehindTheBar(string id) => With(id, stage =>
        {
            var room = stage.Hud.Room;
            room.Arrange(Board, false);
            var bar = room.Place(Part(stage, TacSimPanelBar.BarName), Board);
            var strip = Part(stage, TacSimPanelBar.StatusStrip);
            var figures = room.Place(strip, Board);
            Assert.GreaterOrEqual(bar.xMin, TacSimFrameLayout.RightAreaLeft - 0.01f, "the bar fits over the right area");
            Assert.AreEqual(Board.x - TacSimFrameLayout.SideMargin, bar.xMax, 0.01f);
            Assert.AreEqual(Board.y - TacSimFrameLayout.TopMargin, bar.yMax, 0.01f);
            bool Shown(RectTransform one) => one.gameObject.activeInHierarchy && (one.GetComponent<CanvasGroup>()?.alpha ?? 1f) > 0f;
            foreach (string name in TacSimWindowRoom.PartNames.Concat(TacSimWindowRoom.MiddleNames).Concat(TacSimWindowRoom.RightCards).Distinct())
            {
                if (room.Named(name) is not { } part || !Shown(part)) continue;
                Assert.IsFalse(room.Place(part, Board).Overlaps(bar), $"{name} lies behind the bar");
                if (Shown(strip) && part != strip) Assert.IsFalse(room.Place(part, Board).Overlaps(figures), $"{name} lies behind the figures of the ship");
            }
            foreach (var window in room.Windows.Append(Part(stage, "SolarSystemMapCard")).Where(one => one.gameObject.activeInHierarchy && one.anchorMin == one.anchorMax))
            {
                float height = room.MadeSize(window).y * window.localScale.x;
                Assert.LessOrEqual(Board.y * 0.5f + window.anchoredPosition.y + height * 0.5f, bar.yMin + 0.01f, $"{window.name} begins below the bar");
            }
        });

        [Test]
        public void TheCleanViewHasNoBar_ButTheMenuStillDrops() => With("main-3d-station", stage =>
        {
            Assert.IsFalse(OnScreen(stage, TacSimPanelBar.BarName));
            Assert.IsFalse(OnScreen(stage, TacSimPanelBar.StatusStrip));
            StringAssert.DoesNotContain("MINDS", stage.Words.ToUpperInvariant(), "no button floats there");
            stage.Hud.PanelBar.Menu.SetOpen(true);
            stage.Press("Show HUD");
            Assert.IsTrue(OnScreen(stage, TacSimPanelBar.BarName));
        });

        // ---- The menu ---------------------------------------------------------------------------------------

        private static bool Esc(ScreenStage stage)
        {
            // The same order as in the frame that reads the key.
            if (stage.Hud.TryCloseTopmostModal() || TacSimEscMenu.LeavesField()) return false;
            var ends = (Func<bool>)typeof(TacSimHudController).GetField("OnEscapePressedWithNoModal", Hidden).GetValue(stage.Hud);
            if (ends()) return false;
            stage.Hud.PanelBar.Menu.SetOpen(true);
            return true;
        }

        [Test]
        public void EscClosesTheWindow_ThenLeavesTheTarget_AndOnlyThenOpensTheMenu() => With("cargo-hold", stage =>
        {
            var room = stage.Game.StationWorld.GetActiveRoomTargetables();
            stage.Game.Player.SelectTarget(room[0]);
            Assert.IsNotNull(stage.Game.Player.SelectedTarget);
            Assert.IsFalse(Esc(stage));
            Assert.AreEqual("StationWalk", stage.Open);
            Assert.IsNotNull(stage.Game.Player.SelectedTarget);
            Assert.IsFalse(Esc(stage));
            Assert.IsNull(stage.Game.Player.SelectedTarget);
            Assert.IsTrue(Esc(stage));
            Assert.AreEqual("menu", stage.Open);
            Assert.IsFalse(stage.Hud.IsModalOpen, "it pauses nothing, so no key waits for it");
            Assert.IsFalse(Esc(stage));
            Assert.AreEqual("StationWalk", stage.Open);
        });

        [Test]
        public void EscInTheSearchOfTheLogOnlyLeavesIt() => With("main-log", stage =>
        {
            var before = EventSystem.current;
            var events = new GameObject("Events").AddComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                events.SetSelectedGameObject(stage.Hud.ChatInputForTests.gameObject);
                Assert.IsFalse(Esc(stage));
                Assert.IsNull(events.currentSelectedGameObject);
                Assert.IsTrue(Esc(stage));
            }
            finally
            {
                EventSystem.current = before;
                UnityEngine.Object.DestroyImmediate(events.gameObject);
            }
        });

        [TestCase("Menu_Options", "options")]
        [TestCase("Menu_Minds", "minds")]
        [TestCase("Menu_Bug", "report")]
        [TestCase("Menu_World", "world")]
        [TestCase("Menu_GroundChart", "ground")]
        public void ARowOfTheMenuOpensItsWindow_AndTheMenuCloses(string row, string at) => With("esc-menu", stage =>
        {
            stage.PressNamed(row);
            StringAssert.StartsWith(at, stage.Open);
            StringAssert.DoesNotContain("menu", stage.Open);
        });

        [Test]
        public void TheMenuStandsUnderTheBar_AndShowsNoKeyThatAFightHasTaken()
        {
            bool Cap(ScreenStage stage, string row) => stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == row)
                .GetComponentsInChildren<RectTransform>(true).Single(one => one.name == "Cap").gameObject.activeSelf;
            With("esc-menu", stage =>
            {
                var menu = Part(stage, TacSimEscMenu.MenuName);
                Assert.AreEqual(300f, menu.offsetMax.x - menu.offsetMin.x, 0.01f);
                Assert.Less(menu.offsetMax.y, Part(stage, TacSimPanelBar.BarName).offsetMin.y);
                foreach (string row in new[] { "Menu_Minds", "Menu_Bug", "Menu_World", "Menu_GroundChart", "Menu_HideHud" }) Assert.IsTrue(Cap(stage, row), row);
            });
            With("esc-menu-fight", stage =>
            {
                Assert.IsFalse(Cap(stage, "Menu_World"));
                Assert.IsFalse(Cap(stage, "Menu_GroundChart"));
                Assert.IsTrue(Cap(stage, "Menu_Bug"));
            });
        }

        [Test]
        public void AWindowThatOpensTakesThePlaceOfTheMenu() => With("esc-menu", stage =>
        {
            stage.Hud.CharacterSheet.ToggleOpen();
            Frame(stage);
            StringAssert.StartsWith("sheet", stage.Open);
        });

        [Test]
        public void TheSecondPressSaysWhatBecomesOfTheShipOrTheUnit()
        {
            string Deed(ScreenStage stage, string row)
            {
                if (!stage.Hud.PanelBar.Menu.IsOpen) stage.PressNamed("Nav_Menu");
                stage.PressNamed(row);
                return stage.Hud.PanelBar.Menu.Deed;
            }
            With("main-log", stage =>
            {
                Assert.AreEqual("Press again: closes the game.", Deed(stage, "Menu_Quit"));
                Assert.AreEqual("Press again: shows the list of characters.", Deed(stage, "Menu_ChangeCharacter"));
                StringAssert.DoesNotContain("Confirm quit", stage.Words, "only one press waits at a time");
            });
            With("main-under-way", stage => Assert.AreEqual("Press again: closes the game. A ship under way flies on by itself.", Deed(stage, "Menu_Quit")));
            With("cockpit-seat", stage => Assert.AreEqual("Press again: closes the game. Your unit goes to its mind; BOARD takes it back.", Deed(stage, "Menu_Quit")));
            // Aboard a ship nobody flies on: who goes is out of the pod.
            foreach (var (others, fate) in new[] { ("false", "The match ends."), ("true", "The match goes on without you."), ("null", "You cannot come back into this match.") })
                With("cockpit-seat", stage =>
                {
                    stage.Push("arena.cockpit", FightFrames.Tank.With($@"{{ ""ship_sim"": {{ ""hull_name"": ""Salt Moth"", ""others"": {others} }} }}"));
                    stage.Pass(50);
                    Assert.AreEqual($"Press again: closes the game. {fate}", Deed(stage, "Menu_Quit"));
                });
        }

        [Test]
        public void ThePressFallsBack_AfterItsTime_AndWhenTheMenuCloses() => With("esc-menu-fight", stage =>
        {
            int left = 0;
            stage.Hud.OnLeaveRequested += _ => left++;
            StringAssert.Contains("Confirm quit", stage.Words);
            float Bar() => stage.Hud.PanelBar.Menu.TimeLeft;
            float whole = Bar();
            Time.frameCount += (int)(TacSimSecondPress.WindowSeconds * 0.5f / TacSim.Time.PictureFrame);
            Frame(stage);
            Assert.Less(Bar(), whole * 0.6f, "the time runs out in sight");
            Time.frameCount += (int)(TacSimSecondPress.WindowSeconds / TacSim.Time.PictureFrame) + 2;
            stage.Pass(10);
            StringAssert.DoesNotContain("Confirm quit", stage.Words);
            Assert.AreEqual(string.Empty, stage.Hud.PanelBar.Menu.Deed);
            stage.PressNamed("Menu_Quit");
            stage.PressNamed("Nav_Menu");
            stage.PressNamed("Nav_Menu");
            stage.PressNamed("Menu_Quit");
            Assert.AreEqual(0, left, "each was a first press");
        });

        [Test]
        public void OnlyTheRowThatClosesTheGameIsRedWhileItWaits() => With("main-log", stage =>
        {
            stage.PressNamed("Nav_Menu");
            TacSimSkin Skin(string row)
            {
                stage.PressNamed(row);
                var box = Part(stage, row).GetComponentsInChildren<TacSimChrome>().Single(one => one.name == "Armed");
                return box.SkinFor(box.GetComponent<Image>().color, 276f, 40f);
            }
            Assert.AreEqual(TacSimPalette.Text, Skin("Menu_ChangeCharacter").Fill);
            Assert.AreEqual(TacSimPalette.Red, Skin("Menu_Quit").Fill);
            Assert.AreEqual(1, stage.Hud.GetComponentsInChildren<TacSimChrome>().Count(one => one.name == "Armed"), "only one waits");
        });

        // ---- The way out ------------------------------------------------------------------------------------

        private static int _closed;

        /// <summary>The player presses the row twice.</summary>
        private static void Leave(ScreenStage stage, string row)
        {
            _closed = 0;
            stage.Game.CloseGame = () => _closed++;
            if (!stage.Hud.PanelBar.Menu.IsOpen) stage.PressNamed("Nav_Menu");
            stage.PressNamed(row);
            CollectionAssert.DoesNotContain(stage.Server.Commands, "QUIT", "the first press only asks");
            stage.PressNamed(row);
            stage.Server.Pass(1);
        }

        private static void Goodbye(ScreenStage stage) => stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Goodbye.""}]}"));

        private static MushAuthSession Login() => new MushAuthSession
        {
            BaseHttpUrl = "https://example.test", Token = "example", Account = "ann",
            Characters = { new MushCharacterSlot { Key = "7", Name = "Ann" }, new MushCharacterSlot { Key = "8", Name = "Bix" } },
        };

        [Test]
        public void QuitWaitsForTheGoodbye_AndThenClosesTheGame() => With("main-log", stage =>
        {
            Leave(stage, "Menu_Quit");
            Assert.AreEqual(1, stage.Server.Commands.Count(line => line == "QUIT"));
            Assert.AreEqual(0, _closed, "the server has not answered");
            StringAssert.Contains("Leaving.", stage.Words);
            Assert.Throws<InvalidOperationException>(() => stage.PressNamed("Menu_Quit"), "once is enough");
            Goodbye(stage);
            stage.Pass(10);
            Assert.AreEqual(1, _closed);
            Assert.AreEqual(MushWsConnectionState.Disconnected, stage.Server.Client.State, "not `Session ended`");
            StringAssert.DoesNotContain("Goodbye", stage.Words, "that is no error for the sign-in");
        });

        [Test]
        public void WithoutAGoodbyeTheGameClosesAfterTwoSeconds() => With("main-log", stage =>
        {
            Leave(stage, "Menu_Quit");
            stage.Server.Pass(MushWsClient.LeaveWaitMs - 100);
            Assert.AreEqual(0, _closed);
            stage.Server.Pass(200);
            Assert.AreEqual(1, _closed);
            stage.Server.Pass(5000);
            Assert.AreEqual(1, _closed);
        });

        [Test]
        public void ASocketThatClosesWhileThePlayerLeavesIsNotTriedAgain() => With("main-log", stage =>
        {
            var ws = stage.Server.Client;
            typeof(MushWsClient).GetField("_activeAuth", Hidden).SetValue(ws, Login());
            Leave(stage, "Menu_Quit");
            typeof(MushWsClient).GetMethod("HandleSocketDroppedOnMainThread", Hidden).Invoke(ws, new object[] { 1000, "closed" });
            Assert.AreEqual(1, _closed);
            Assert.AreEqual(MushWsConnectionState.Disconnected, ws.State);
            Assert.Less(ws.SecondsToNextTry, 0.0);
        });

        [Test]
        public void WhileTheConnectionIsLostTheGameClosesAtOnce() => With("main-log", stage =>
        {
            typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(stage.Server.Client, false);
            Leave(stage, "Menu_Quit");
            Assert.AreEqual(1, _closed);
        });

        [Test]
        public void ChangeCharacterShowsTheListOfTheSameLogin() => With("main-log", stage =>
        {
            typeof(TacSimGameCoordinator).GetField("_lastAuthSession", Hidden).SetValue(stage.Game, Login());
            Leave(stage, "Menu_ChangeCharacter");
            Goodbye(stage);
            stage.Pass(10);
            Assert.AreEqual("login", stage.Open);
            Assert.AreEqual(0, _closed);
            StringAssert.Contains("ENTER WORLD AS  BIX", stage.Words);
            MushCharacterSlot chosen = null;
            stage.Hud.OnCharacterSelected += (_, slot, __) => chosen = slot;
            stage.Press("ENTER WORLD AS  BIX");
            Assert.AreEqual("8", chosen?.Key);
        });

        [Test]
        public void WithoutALoginThatHoldsItIsTheSignIn() => With("main-log", stage =>
        {
            typeof(TacSimGameCoordinator).GetField("_lastAuthSession", Hidden).SetValue(stage.Game, null);
            Leave(stage, "Menu_ChangeCharacter");
            Goodbye(stage);
            stage.Pass(10);
            StringAssert.Contains("You have left the game.", stage.Words);
            StringAssert.DoesNotContain("ENTER WORLD AS", stage.Words);
        });

        [Test]
        public void AnEndThatTheServerWantsStillSaysItsReason() => With("main-log", stage =>
        {
            stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Somebody signed in with this character elsewhere.""}]}"));
            stage.Pass(10);
            Assert.AreEqual(MushWsConnectionState.SessionEnded, stage.Server.Client.State);
            StringAssert.Contains("Somebody signed in", stage.Words);
        });

        [Test]
        public void ThePaletteFindsTheWayOut()
        {
            var hud = new GameObject("PaletteWayOut").AddComponent<TacSimHudController>();
            try
            {
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                hud.CommandPalette.SetOpen(true);
                hud.CommandPalette.GetComponentsInChildren<InputField>(true).First(one => one.placeholder is Text says && says.text.StartsWith("Type room, port", StringComparison.Ordinal)).text = "quit";
                StringAssert.Contains("Open Menu [Esc]", string.Join("\n", hud.GetComponentsInChildren<Text>(true).Where(one => one.gameObject.activeInHierarchy).Select(one => one.text)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hud.gameObject);
            }
        }
    }
}
