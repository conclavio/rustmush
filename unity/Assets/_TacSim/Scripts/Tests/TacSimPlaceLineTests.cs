using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>Where the player is and what time it is, over the map of the deck, and which of the parts around it are on in each mode.</summary>
    [TestFixture]
    internal sealed class TacSimPlaceLineTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly DateTime Night = new DateTime(2026, 12, 30, 3, 29, 40);
        private const double Morning = 86_400 * 5 + 8 * 3600 + 13 * 60 + 1;

        private static MushRoomView Room(string name, string entry) => new MushRoomView { Name = name, Atlas = new AtlasRoomAmbient { Entry = entry } };
        private static MushRoomView Ship(string name, string kind, string mark) =>
            new MushRoomView { Name = $"{name} — Bridge", TacSim = new TacSimRoomAmbient { HullName = name, ClassWord = kind, Mark = mark } };

        // ---- The words -----------------------------------------------------------------------------------------

        [Test]
        public void AshoreItIsThePortAndTheDeck_ThenTheRoom()
        {
            var ceres = TacSimContentLoader.LoadNeighborhoodPackById("ceres_freeport");
            var hall = TacSimPlaceLine.Ashore(Room("Exchange Hall", "room.c07_exchange"), ceres, "room.c07_exchange");
            Assert.AreEqual(("Ceres Freeport · Public Deck", "Exchange Hall"), (hall.Kicker, hall.Title));
            Assert.AreEqual("03:29 your time · 08:13 station time · morning", hall.TimeLine(Night, Morning));
            Assert.AreEqual("03:29 your time", hall.TimeLine(Night, null), "nobody has said the time of the game");
            var ahead = TacSimPlaceLine.Ashore(Room("Exchange Hall", "room.c07_exchange"), ceres, "room.c14_dockmaster");
            Assert.AreEqual(("Ceres Freeport · Freight Deck", "Dockmaster's Office"), (ahead.Kicker, ahead.Title), "the body is one room further than the server has said");
            var pad = TacSimContentLoader.LoadNeighborhoodPackById("ahuna_flank");
            Assert.AreEqual("Ahuna Flank", TacSimPlaceLine.Ashore(Room("Ahuna Flank Pad", "x"), pad, pad.Rooms.Keys.Single()).Kicker, "no deck, and no \"Deck 0\"");
            var limbo = TacSimPlaceLine.Elsewhere(new MushRoomView { Name = "Limbo" });
            Assert.AreEqual((string.Empty, "Limbo"), (limbo.Kicker, limbo.Title));
        }

        [Test]
        public void AboardItIsTheShip_AndWhereSheIs()
        {
            var ship = TacSimPlaceLine.OnShip(Ship("Drift Barge 31", "Dray-P", "FPC-D-0401"), "Bridge");
            Assert.AreEqual("Drift Barge 31", ship.Title);
            Assert.AreEqual("Dray-P · FPC-D-0401 · Docked at Ceres Freeport", ship.KickerWith("Docked at Ceres Freeport"));
            Assert.AreEqual("Dray-P · FPC-D-0401", ship.KickerWith(string.Empty));
            Assert.AreEqual("03:29 your time · bridge · 08:13 ship time", ship.TimeLine(Night, Morning));
            Assert.AreEqual("03:29 your time · bridge · arrives in 01:22", ship.TimeLine(Night, Morning, "arrives in 01:22"));
            Assert.AreEqual("03:29 your time · arrives in 01:22", ship.TimeLine(Night, Morning, "arrives in 01:22", withCompartment: false));
            Assert.AreEqual("03:29 your time · bridge", ship.TimeLine(Night, null));
            Assert.AreEqual("Dray", TacSimPlaceLine.OnShip(Ship("Salt Moth", "Dray", null), "Bridge").KickerWith(null), "a guest hears no mark");
            foreach (string trouble in new[] { TacSimPlaceLine.Wrecked, TacSimPlaceLine.Docking })
                Assert.AreEqual($"03:29 your time · {trouble}", TacSimPlaceLine.OnShip(Ship("Salt Moth", "Dray", null), "Bridge", trouble).TimeLine(Night, Morning, "due now"));
            Assert.AreEqual("Salt Moth — Bridge", TacSimPlaceLine.OnShip(new MushRoomView { Name = "Salt Moth — Bridge" }, "Bridge").Title, "a server that says no more than the room");
        }

        [Test]
        public void ThePlaceThatNobodyHasToldIsEmpty()
        {
            TacSimPlaceLine nowhere = default;
            Assert.AreEqual((string.Empty, string.Empty, string.Empty), (nowhere.KickerWith("x"), nowhere.Title, nowhere.Trouble));
        }

        [Test]
        public void ThePartOfTheDayIsThatOfTheServer()
        {
            string clock = RecordedPortServer.TextInRepository("crates/mush-core/src/clock.rs");
            string rule = clock.Substring(clock.IndexOf("pub fn time_of_day", StringComparison.Ordinal));
            rule = rule.Substring(0, rule.IndexOf("\n    }", StringComparison.Ordinal));
            var ranges = Regex.Matches(rule, @"(\d+)\.\.=(\d+) => TimeOfDay::(\w+)").Cast<Match>().Select(one => (from: int.Parse(one.Groups[1].Value), to: int.Parse(one.Groups[2].Value), word: one.Groups[3].Value.ToLowerInvariant())).ToList();
            string rest = Regex.Match(rule, @"_ => TimeOfDay::(\w+)").Groups[1].Value.ToLowerInvariant();
            Assert.AreEqual(5, ranges.Count);
            for (int hour = 0; hour < 24; hour++)
                Assert.AreEqual(ranges.Where(one => hour >= one.from && hour <= one.to).Select(one => one.word).DefaultIfEmpty(rest).Single(), TacSimPlaceLine.PartOfDay(hour), $"hour {hour}");
        }

        [TestCase(0.0, "00:00", "night")]
        [TestCase(86_399.9, "23:59", "evening")]
        [TestCase(-60.0, "23:59", "evening")]
        [TestCase(43_200.0, "12:00", "afternoon")]
        public void TheHourOfTheGameIsThatOfItsDay(double ic, string hour, string part) =>
            Assert.AreEqual($"03:29 your time · {hour} station time · {part}", TacSimPlaceLine.Ashore(Room("Hall", "x"), null, "x").TimeLine(Night, ic));

        // ---- The parts on the screen ---------------------------------------------------------------------------

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        private static bool IsOn(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name).gameObject.activeInHierarchy;
        private static readonly string[] OnFoot = { "PlaceHeader", "DeckMap" }, Else = { "TopStrip", "PlayerUnitFrame", "TacticalMinimap" };

        [TestCase("main-log", true)]
        [TestCase("main-bridge", true)]
        [TestCase("main-simulator", true)]
        [TestCase("trade-exchange", true)]
        [TestCase("space-bridge", false)]
        [TestCase("space-docking", false)]
        [TestCase("replay-match", false)]
        public void TheHeaderAndTheDeckAreForTheWalk_AndTheStripTheFrameAndTheMinimapForTheRest(string id, bool walks) => With(id, stage =>
        {
            foreach (string part in OnFoot) Assert.AreEqual(walks, IsOn(stage, part), part);
            foreach (string part in Else) Assert.AreEqual(!walks, IsOn(stage, part), part);
            stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            stage.Pass(100);
            foreach (string part in OnFoot.Concat(Else)) Assert.IsFalse(IsOn(stage, part), $"{part} in the clean view");
            stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            foreach (string part in OnFoot) Assert.AreEqual(walks, IsOn(stage, part), $"{part} is back");
            foreach (string part in Else) Assert.AreEqual(!walks, IsOn(stage, part), $"{part} is back");
        });

        [Test]
        public void AFightHasTheHeaderAndNoneOfTheOthers() => With("cockpit-seat", stage =>
        {
            Assert.IsTrue(IsOn(stage, "PlaceHeader"));
            foreach (string part in Else.Append("DeckMap")) Assert.IsFalse(IsOn(stage, part), part);
        });

        [Test]
        public void WhatIsOffIsStillWritten() => With("main-bridge", stage =>
        {
            StringAssert.Contains("SALT MOTH", stage.Hud.UnitFrames.PlayerTitleText.ToUpperInvariant());
            StringAssert.Contains("HOLD", stage.Hud.UnitFrames.PlayerBar1Text);
            StringAssert.Contains("Docked at Ceres Freeport", stage.Hud.TopBarShipAndClockSnapshot);
        });

        [Test]
        public void NothingOfTheColumnLiesOverAnother([Values("main-log", "main-bridge", "main-deck-crowded")] string id, [Values(1600f, 2133f)] float width) => With(id, stage =>
        {
            var screen = new Vector2(width, 900f);
            stage.Hud.Room.Arrange(screen, false);
            Rect Of(string name) => stage.Hud.Room.Place(stage.Hud.Room.Named(name), screen);
            Assert.AreEqual(new Rect(24f, 571f, 420f, 230f), Of("DeckMap"));
            Assert.IsFalse(Of("PlaceHeader").Overlaps(Of("DeckMap")));
            Assert.LessOrEqual(Of("PlaceHeader").xMax, 444.01f);
            foreach (string other in new[] { "StatusStrip", "PinnedObjectiveTracker", "ActiveRpSceneBanner", "CommsDrawer" })
                foreach (string part in OnFoot)
                    Assert.IsFalse(Of(part).Overlaps(Of(other)), $"{part} and {other}");
            Assert.IsFalse(Of("StatusStrip").Overlaps(Of("PinnedObjectiveTracker")));
        });

        [Test]
        public void TheSmallLettersOfTheHeaderCanBeReadOverAWhiteLamp() => With("main-log", stage =>
        {
            var header = stage.Hud.Room.Named("PlaceHeader");
            var small = header.GetComponentsInChildren<UnityEngine.UI.Text>().Where(text => text.fontSize < 18).ToList();
            Assert.AreEqual(2, small.Count);
            float Light(Color color) => TacSimPalette.Contrast(color, Color.black) * 0.05f - 0.05f;
            foreach (var text in small)
            {
                float left = header.offsetMin.x, top = -header.offsetMax.y - text.rectTransform.offsetMax.y, foot = -header.offsetMax.y - text.rectTransform.offsetMin.y;
                foreach (float x in new[] { left, left + TacSimFrameLayout.ColumnWidth })
                    foreach (float y in new[] { top, foot })
                    {
                        float dark = TacSimPlaceHeader.ShadeAt(x, y);
                        float behind = dark * Light(TacSimPalette.WorldDim) + (1f - dark);
                        Assert.GreaterOrEqual((Light(text.color) + 0.05f) / (behind + 0.05f), 4.5f, $"{text.text} at {x}, {y}");
                    }
            }
            Assert.AreEqual(0f, TacSimPlaceHeader.ShadeAt(TacSimPlaceHeader.ShadeWidth, 0f), "it ends without an edge");
            Assert.AreEqual(0f, TacSimPlaceHeader.ShadeAt(0f, TacSimPlaceHeader.ShadeHeight));
            Assert.Greater(stage.Hud.Room.Named("DeckMap").GetSiblingIndex(), header.GetSiblingIndex(), "the map lies over its foot");
        });

        [TestCase("main-log", 124f)]
        [TestCase("main-bridge", 124f)]
        [TestCase("space-bridge", 354f)]
        public void TheTrackerStandsUnderTheMinimapOnlyWhereThatIs(string id, float top) => With(id, stage =>
        {
            var tracker = stage.Hud.Room.Named("PinnedObjectiveTracker");
            float High() => tracker.offsetMax.y - tracker.offsetMin.y;
            float whole = High();
            Assert.AreEqual((-top, -24f, 320f), (tracker.offsetMax.y, tracker.offsetMax.x, tracker.offsetMax.x - tracker.offsetMin.x));
            Assert.Greater(whole, 100f);
            stage.Hud.QuestJournal.ToggleTrackerCollapsed();
            Assert.AreEqual(-top, tracker.offsetMax.y);
            Assert.Less(High(), whole);
            stage.Hud.QuestJournal.ToggleTrackerCollapsed();
            Assert.AreEqual(whole, High());
        });

        [Test]
        public void TheHeaderSaysThePlace_AndItsClocksRunOn() => With("main-log", stage =>
        {
            string[] Lines() => stage.Hud.PlaceWords.Split('\n');
            Assert.AreEqual(("CERES FREEPORT · PUBLIC DECK", "Exchange Hall"), (Lines()[0], Lines()[1]));
            StringAssert.IsMatch(@"^\d\d:\d\d your time · \d\d:\d\d station time · \w+$", Lines()[2]);
            stage.Game.TradeState.Rigs.Clock.Clear();
            stage.Game.TradeState.Rigs.Clock.Read(Morning, 0);
            var header = typeof(TacSimHudController).GetField("_placeHeader", Hidden).GetValue(stage.Hud) as TacSimPlaceHeader;
            void Frame(double ic)
            {
                stage.Game.TradeState.Rigs.Clock.Read(ic, 5000);
                Time.frameCount += 60;
                header.Refresh(stage.Game.TradeState);
            }
            Frame(Morning);
            StringAssert.Contains("08:13 station time · morning", Lines()[2]);
            Frame(Morning + 86_400 + 4 * 3600);
            StringAssert.Contains("12:1", Lines()[2]);
            StringAssert.EndsWith("afternoon", Lines()[2], "and no room came");
        });

        [Test]
        public void ANameThatIsTooLongGetsSmallerLetters_AndIsCutOnlyThen()
        {
            var root = new GameObject("Header", typeof(RectTransform));
            try
            {
                var header = new TacSimPlaceHeader(root.transform, TacSimFonts.Base);
                var title = root.GetComponentsInChildren<Text>()[1];
                void Show(string name)
                {
                    header.Show(TacSimPlaceLine.OnShip(Ship(name, "Dray", null), "Crew Compartment"));
                    header.Refresh(null);
                }
                Show("Drift Barge 31");
                Assert.AreEqual((28, "Drift Barge 31"), (title.fontSize, title.text));
                Show(new string('W', 80));
                Assert.AreEqual(18, title.fontSize);
                StringAssert.EndsWith("…", title.text);
                Assert.LessOrEqual(title.preferredWidth, TacSimFrameLayout.ColumnWidth);
                Show("Drift Barge 31");
                Assert.AreEqual((28, "Drift Barge 31"), (title.fontSize, title.text), "the next ship has the large letters again");
                header.Forget();
                Assert.AreEqual("\n\n", header.Words, "nothing of the last character stays");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnotherCharacterFindsNothingOfTheLast() => With("main-deck-below", stage =>
        {
            Assert.AreEqual(("FREIGHT DECK", "Registry ↑"), (stage.Hud.DeckMap.Title, stage.Hud.DeckMap.Elsewhere));
            stage.Hud.ResetSessionState();
            stage.Game.ResetSessionState();
            stage.Pass(20);
            Assert.AreEqual((string.Empty, string.Empty, string.Empty, "\n\n"), (stage.Hud.DeckMap.Title, stage.Hud.DeckMap.Here, stage.Hud.DeckMap.Elsewhere, stage.Hud.PlaceWords));
            StringAssert.DoesNotContain("Salt Moth", stage.Hud.PanelBar.ShipLine);
            stage.StandIn("neighborhood.stickney_yards", "room.p04_concourse");
            stage.Pass(20);
            Assert.AreEqual(("PUBLIC DECK", "room.p04_concourse"), (stage.Hud.DeckMap.Title, stage.Hud.DeckMap.Here));
            StringAssert.StartsWith("STICKNEY YARDS · PUBLIC DECK\n", stage.Hud.PlaceWords);
        });

        [Test]
        public void ARoomThatIsOnNoMapEmptiesTheMap() => With("main-log", stage =>
        {
            stage.Tell("room", JsonNode.Parse(@"{""id"":""#1"",""name"":""Quiet Place"",""desc"":[],""contents"":[],""exits"":[],""ambient"":{}}"));
            stage.Pass(20);
            Assert.AreEqual((string.Empty, string.Empty), (stage.Hud.DeckMap.Title, stage.Hud.DeckMap.Here));
            Assert.IsTrue(IsOn(stage, "DeckMap"), "the column does not jump");
            Assert.AreEqual((string.Empty, "Quiet Place"), (stage.Hud.PlaceWords.Split('\n')[0], stage.Hud.PlaceWords.Split('\n')[1]));
        });

        [Test]
        public void APressOnTheMapPlotsTheWay_AndNotWithoutAConnection() => With("main-log", stage =>
        {
            stage.Hud.BindWsClient(stage.Server.Client);
            var room = stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "DeckRoom_room.c05_registry");
            Assert.IsTrue(room.interactable);
            stage.PressNamed("DeckRoom_room.c05_registry");
            Assert.AreEqual("room.c05_registry", stage.Game.Wayfinder.TargetId);
            void Connected(bool on)
            {
                typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(stage.Server.Client, on);
                typeof(MushWsClient).GetField("_hasAttemptedConnect", Hidden).SetValue(stage.Server.Client, true);
                typeof(MushWsClient).GetProperty("State").SetValue(stage.Server.Client, on ? MushWsConnectionState.Online : MushWsConnectionState.Reconnecting);
                typeof(TacSimGameCoordinator).GetMethod("Update", Hidden).Invoke(stage.Game, null);
            }
            Connected(false);
            Assert.IsFalse(room.interactable);
            Assert.IsTrue(IsOn(stage, "DeckMap"));
            Connected(true);
            Assert.IsTrue(room.interactable);
        });

        // ---- The figures of the ship ------------------------------------------------------------------------------

        private static string Figures(string trade)
        {
            var root = new GameObject("Figures");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var state = new TacSimTradeAndShipState();
                if (trade != null) state.ApplyPortTradeFeed(JsonNode.Parse(trade));
                hud.PanelBar.ShowShip(state);
                return hud.PanelBar.ShipLine;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private const string Stowage = @"""stowage"":{""cargo_kg"":62000,""cargo_limit_kg"":86000,""tank_kg"":78000,""tank_limit_kg"":80000,""stores_days"":117,""stores_limit_days"":120,""items"":[]}";

        [Test]
        public void TheFiguresAreWholeCredits_AndTheGaugesAlsoUnderWay()
        {
            string Ship(string more) => $@"{{""enabled"":true,""balance_text"":""11918.50cr"",""balance_minor"":1191850,""ship"":{{""hull_id"":""#9"",""hull_name"":""Drift Barge 31"",{more}}}}}";
            Assert.AreEqual("Drift Barge 31 Hold 62/86 t Tank 78/80 t Stores 117 d 11,918 cr", Figures(Ship($@"""docked"":true,""port"":""ceres_port"",""berth_state"":""docked"",{Stowage}")));
            Assert.AreEqual("Drift Barge 31 Hold 62/86 t Tank 78/80 t Stores 117 d 11,918 cr",
                Figures(Ship($@"""docked"":false,""port"":null,""berth_state"":""under_way"",""voyage"":{{""status"":""under_way"",""destination"":""Stickney Yards"",""leg"":1,""legs"":2,""progress_permille"":100}},{Stowage}")));
            Assert.AreEqual("Drift Barge 31 11,918 cr", Figures(Ship(@"""docked"":true,""port"":""ceres_port"",""berth_state"":""docked""")), "a gauge that nobody has said is left out, and is not 0");
        }

        [Test]
        public void WithoutAShipItSaysSo_ButNotBeforeAnybodyHasSaid()
        {
            Assert.AreEqual("No charter · no ship 0 cr", Figures(@"{""enabled"":true,""balance_text"":""0.00cr"",""balance_minor"":0,""ship"":null}"));
            Assert.AreEqual(string.Empty, Figures(null));
        }

        [Test]
        public void ALongNameOfAShipIsCut_AndItsFiguresAreNot()
        {
            string line = Figures($@"{{""enabled"":true,""balance_minor"":100,""ship"":{{""hull_id"":""#9"",""hull_name"":""{new string('W', 60)}"",""docked"":true,""port"":""ceres_port"",{Stowage}}}}}");
            StringAssert.IsMatch(@"^W+… Hold 62/86 t Tank 78/80 t Stores 117 d 1 cr$", line);
        }
    }
}
