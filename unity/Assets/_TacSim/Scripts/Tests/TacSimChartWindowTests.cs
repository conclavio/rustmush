using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimChartDataTests;

namespace TacSim.Tests
{
    /// <summary>The window of the solar chart: its places at each size, when it asks and draws, what it says without a chart, and the ways out of it.</summary>
    [TestFixture]
    internal sealed class TacSimChartWindowTests
    {
        private GameObject _root;
        private readonly List<string> _sent = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ChartWindow");
            _sent.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        /// <summary>One part of the chart, which counts what is asked of it.</summary>
        private sealed class View : ITacSimChartView
        {
            internal int Drawn;
            internal bool IsShown, HasListOpen;
            internal TacSimChartState Last;
            internal Vector2 Size;
            public void Draw(TacSimChartState state, Vector2 size) => (Drawn, Last, Size) = (Drawn + 1, state, size);
            public void SetShown(bool on) => IsShown = on;
            public void Reset() => Last = null;
            public bool Leaves() => HasListOpen && !(HasListOpen = false);
            public string Words => $"drawn {Drawn}";
        }

        private TacSimHudController Hud(out TacSimTradeAndShipState trade)
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.ShowLoginOverlay(false);
            trade = new TacSimTradeAndShipState();
            hud.BindTradeState(trade);
            hud.SolarMap.OnCommandRequested += _sent.Add;
            return hud;
        }

        /// <summary>The chart with parts of the test in place of its own.</summary>
        private static (View Sky, View Places, View Belts) Put(TacSimSolarSystemMap map)
        {
            var views = (new View(), new View(), new View());
            foreach (var (name, view) in new[] { ("SkyView", views.Item1), ("PlacesView", views.Item2), ("BeltsView", views.Item3) }) typeof(TacSimSolarSystemMap).GetProperty(name, Hidden).SetValue(map, view);
            return views;
        }

        private const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

        // ---- Where its parts stand --------------------------------------------------------------------------

        [TestCase(1600f, 900f, 1116f, 802f, 560f, 482f, 657f)]
        [TestCase(2133f, 900f, 1649f, 802f, 560f, 1015f, 657f)]
        [TestCase(1920f, 1080f, 1436f, 982f, 740f, 622f, 837f)]
        [TestCase(1600f, 1400f, 1116f, 1302f, 560f, 482f, 1157f)]
        public void ThePictureIsASquare_AndTheRightSideHasTheRest(float x, float y, float width, float height, float sky, float right, float content)
        {
            var chart = new TacSimChart(_root.AddComponent<RectTransform>(), null, _ => { }, () => { });
            int sized = 0;
            chart.OnSized += () => sized++;
            chart.LayOut(new Vector2(x, y));
            Assert.AreEqual(x == 1600f && y == 900f ? 0 : 1, sized, "it begins with the smallest screen");
            Assert.AreEqual((width, height, sky, right, content), (chart.Width, chart.Height, chart.SkySize, chart.RightWidth, chart.RightHeight));
            Assert.AreEqual(new Vector2(sky, height - 99f), chart.Sky.sizeDelta);
            Assert.AreEqual((25f, -84f), (chart.Sky.offsetMin.x, chart.Sky.offsetMax.y));
            Assert.AreEqual(new Vector2(right, content), chart.Right.sizeDelta);
            Assert.AreEqual((width - 25f, -130f), (chart.Right.offsetMax.x, chart.Right.offsetMax.y));
            Assert.IsFalse(chart.LayOut(new Vector2(x, y)));
            Assert.IsFalse(chart.LayOut(Vector2.zero), "a canvas that nobody has laid out yet");
        }

        [Test]
        public void TheHeadSaysThePortAndTheDay_AndTheLineOfTheTabTheLongestThatFits()
        {
            var map = Hud(out _).SolarMap;
            map.SetOpen(true);
            Assert.AreEqual("SOLAR CHART\nSolar chart\n", map.Chart.Shown);
            map.ApplyChartFrame(Recorded());
            Assert.AreEqual("SOLAR CHART · 0000-01-01\nFrom Ceres Freeport\nDRAY-CLASS BULK HAULER · FULL HOLD", map.Chart.Shown);
            var still = TacSimChartPickTests.From("ahuna", "ceres");
            still.RatePermille = 0;
            map.ApplyChartFrame(still);
            Assert.AreEqual("SOLAR CHART · 0000-01-01 · STANDING STILL\nFrom Ahuna Flank\nA PAD CLEARS FOR ITS HOME PORT ALONE", map.Chart.Shown);
            // The tabs take 205 of 482 in CI, and a letter 8.
            map.Chart.ShowTabLine("From Voltaire Anchorage · Dray-P · hold 100/100 t", "Dray-P · hold 100/100 t");
            StringAssert.EndsWith("\nDRAY-P · HOLD 100/100 T", map.Chart.Shown);
            map.Chart.ShowTabLine("Dray · hold empty", "Dray");
            StringAssert.EndsWith("\nDRAY · HOLD EMPTY", map.Chart.Shown);
            map.Show(TacSimChartTab.Belts);
            StringAssert.EndsWith("From Ahuna Flank\n", map.Chart.Shown);
        }

        [Test]
        public void TheWorldBehindItIsDark_AndAWindowOverItHidesItWhole()
        {
            using var stage = new ScreenStage(new ScreenPicture());
            stage.Pass(1000);
            var (hud, room, screen) = (stage.Hud, stage.Hud.Room, new Vector2(1600f, 900f));
            Color Behind()
            {
                room.Arrange(screen, false);
                return room.Named("CommsDrawer").parent.Find(TacSimWindowRoom.Shield).GetComponent<Image>().color;
            }
            Assert.AreEqual(0f, Behind().a);
            hud.SolarMap.SetOpen(true);
            hud.WindowStack.Follow();
            Assert.AreEqual(TacSimPalette.WorldDim, Behind());
            Assert.IsTrue(hud.SolarMap.Chart.IsSeen);
            hud.InventoryModal.SetOpen(true);
            hud.WindowStack.Follow();
            Assert.AreEqual(0f, Behind().a);
            Assert.IsTrue(hud.SolarMap.IsOpen && !hud.SolarMap.Chart.IsSeen);
            hud.InventoryModal.SetOpen(false);
            hud.WindowStack.Follow();
            Assert.AreEqual(TacSimPalette.WorldDim, Behind());
            Assert.IsTrue(hud.SolarMap.Chart.IsSeen);
        }

        // ---- Its sides, and Esc -----------------------------------------------------------------------------

        [Test]
        public void TheTabsAndThePickOpenTheirSide_AndThePickStays()
        {
            var map = Hud(out _).SolarMap;
            var (sky, places, belts) = Put(map);
            map.ApplyChartFrame(Recorded());
            map.SetOpen(true);
            Assert.AreEqual((true, true, false), (sky.IsShown, places.IsShown, belts.IsShown));
            Assert.AreEqual((new Vector2(560f, 703f), new Vector2(482f, 657f)), (sky.Size, places.Size));
            map.SelectBody("mars");
            var tab = map.Chart.Root.GetComponentsInChildren<Button>().First(one => one.name == "ChartTab_Belts");
            tab.onClick.Invoke();
            Assert.AreEqual((TacSimChartTab.Belts, false, true, "stickney"), (map.Tab, places.IsShown, belts.IsShown, map.SelectedPortId));
            Assert.AreEqual("stickney", belts.Last.Pick.Port);
            map.Pick(pick => pick.PickBelt("ceres_halo"));
            Assert.AreEqual(TacSimChartTab.Belts, map.Tab);
            int drawn = places.Drawn;
            map.Pick(pick => pick.PickPort("ceres"));
            Assert.AreEqual((TacSimChartTab.Places, true, false), (map.Tab, places.IsShown, belts.IsShown));
            Assert.AreEqual(drawn + 1, places.Drawn, "a pick draws once");
        }

        [Test]
        public void EscClosesWhatLiesOpenInItFirst_AndThenTheWindow()
        {
            var hud = Hud(out _);
            var (sky, _, _) = Put(hud.SolarMap);
            hud.SolarMap.SetOpen(true);
            sky.HasListOpen = true;
            Assert.IsTrue(hud.TryCloseTopmostModal());
            Assert.IsTrue(hud.SolarMap.IsOpen);
            Assert.IsTrue(hud.TryCloseTopmostModal());
            Assert.IsFalse(hud.SolarMap.IsOpen);
            Assert.IsFalse(sky.IsShown);
        }

        // ---- The states -------------------------------------------------------------------------------------

        [Test]
        public void EachStateHasItsWords_AndAnOldChartStaysInView()
        {
            var map = Hud(out _).SolarMap;
            var (_, places, _) = Put(map);
            map.OnRefreshChartRequested += () => map.Tell(PortSectionState.Loading, null);
            map.SetOpen(true);
            Assert.AreEqual(PortSectionState.Loading, places.Last.View.State);
            Time.unscaledTime += TacSimSolarSystemMap.NoAnswerAfter;
            map.Follow();
            Assert.AreEqual((PortSectionState.NoAnswer, TacSimSolarSystemMap.NoAnswer), (places.Last.View.State, places.Last.View.Notice));
            map.Tell(PortSectionState.Refused, "No lane is loaded on this server, so there is no sky to chart.");
            Assert.AreEqual((PortSectionState.Refused, "No lane is loaded on this server, so there is no sky to chart."), (places.Last.View.State, places.Last.View.Notice));
            map.ApplyChartFrame(Recorded());
            Assert.AreEqual((PortSectionState.Data, (string)null, false), (places.Last.View.State, places.Last.View.Notice, places.Last.View.Old));
            // Asked again, the chart stays as it is. A refusal is said over it.
            int drawn = places.Drawn;
            map.Tell(PortSectionState.Loading, null);
            Assert.AreEqual(drawn, places.Drawn);
            map.Tell(PortSectionState.Refused, "You are charting passages too quickly; try again in a moment.");
            Assert.AreEqual((PortSectionState.Data, "This may be out of date. You are charting passages too quickly; try again in a moment.", true), (places.Last.View.State, places.Last.View.Notice, places.Last.View.Old));
            Assert.IsNotNull(places.Last.Frame);
            map.ApplyChartFrame(Recorded());
            Assert.IsNull(places.Last.View.Trouble);
        }

        [Test]
        public void TheGameTellsWhyThereIsNoChart()
        {
            using var stage = new ScreenStage(new ScreenPicture { Before = one => one.Server.Frames["sky.chart"] = JsonNode.Parse(@"{""title"":""No lane <b>loaded</b>.""}") });
            stage.Pass(1000);
            stage.Hud.SolarMap.SetOpen(true);
            stage.Pass(1000);
            StringAssert.Contains("No lane", stage.Words);
            stage.SetConnection(MushWsConnectionState.Disconnected, 0);
            stage.Hud.SolarMap.AskForChart();
            StringAssert.Contains("Not connected", stage.Words);
        }

        // ---- When it asks -----------------------------------------------------------------------------------

        [Test]
        public void ItAsksWhenItOpens_WhenItIsAnHourOld_AndWhenTheShipWeighsOther()
        {
            var map = Hud(out var trade).SolarMap;
            Put(map);
            int asked = 0;
            map.OnRefreshChartRequested += () => asked++;
            JsonNode Ship(int cargo) => TacSimSpreadsTests.Frame(TacSimSpreadsTests.Ship(hold: TacSimSpreadsTests.EmptyHold.Replace(@"""cargo_kg"":0", $@"""cargo_kg"":{cargo}")));
            trade.ApplyPortTradeFeed(Ship(0));
            map.ApplyChartFrame(Recorded());
            map.SetOpen(true);
            Assert.AreEqual(1, asked);
            Time.unscaledTime += 6f;
            map.Follow();
            Assert.AreEqual(1, asked);
            trade.ApplyPortTradeFeed(Ship(20_000));
            map.Follow();
            map.Follow();
            Assert.AreEqual(2, asked);
            trade.ApplyPortTradeFeed(Ship(30_000));
            map.Follow();
            Assert.AreEqual(2, asked, "at most once in 5 seconds");
            Time.unscaledTime += 6f;
            map.Follow();
            Assert.AreEqual(3, asked);
            Time.unscaledTime += TacSimSolarSystemMap.OldAfter;
            map.Follow();
            Assert.AreEqual(4, asked);
            map.SetOpen(false);
            Time.unscaledTime += 2f * TacSimSolarSystemMap.OldAfter;
            map.Follow();
            Assert.AreEqual(4, asked, "a closed chart asks for nothing");
        }

        // ---- When it draws ----------------------------------------------------------------------------------

        [Test]
        public void NewsOfOneFrameIsOneDraw_AndEachMinuteIsOne()
        {
            var map = Hud(out var trade).SolarMap;
            var (_, places, _) = Put(map);
            map.ApplyChartFrame(Recorded());
            map.SetOpen(true);
            map.DrawsLater = true;
            int drawn = places.Drawn;
            trade.ApplyPortTradeFeed(TacSimSpreadsTests.Frame(TacSimSpreadsTests.Ship()));
            map.RefreshQuestGuidance();
            map.ApplyChartFrame(Recorded());
            Assert.AreEqual(drawn, places.Drawn);
            map.Follow();
            map.Follow();
            Assert.AreEqual(drawn + 1, places.Drawn);
            Time.unscaledTime += TacSimSolarSystemMap.DrawsEach;
            map.Follow();
            Assert.AreEqual(drawn + 2, places.Drawn, "a card reads its passage again before that is dropped");
            map.SetOpen(false);
            for (int i = 0; i < 3; i++) map.RefreshQuestGuidance();
            map.Follow();
            Assert.AreEqual(drawn + 2, places.Drawn);
            map.SetOpen(true);
            Assert.AreEqual(drawn + 3, places.Drawn);
        }

        [Test]
        public void AVoyageEndsThePickOfTheChart()
        {
            var map = Hud(out var trade).SolarMap;
            Put(map);
            trade.ApplyPortTradeFeed(TacSimSpreadsTests.Frame(TacSimSpreadsTests.Ship()));
            map.ApplyChartFrame(Recorded());
            map.SelectBody("mars");
            var ship = TacSimSpreadsTests.Ship(null);
            trade.ApplyPortTradeFeed(TacSimSpreadsTests.Frame(ship.Replace(@"""voyage"":null", @"""voyage"":{""status"":""under_way"",""destination"":""Stickney Yards""}")));
            Assert.IsNull(map.SelectedPortId);
        }

        [Test]
        public void TheQuestHasItsPlaceAndItsBody()
        {
            using var stage = new ScreenStage(new ScreenPicture());
            stage.Pass(1000);
            string port = stage.Hud.PortOfTheQuest;
            var goal = TacSimChartGoal.Of(stage.Hud, stage.Hud.QuestJournal, stage.Hud.SolarMap.CurrentFrame);
            Assert.AreEqual(port, goal.Port);
            Assert.AreEqual(port == null ? null : stage.Hud.SolarMap.CurrentFrame.PrimaryBodyId(TacSimReference.BodyOfPort(port)), goal.Body);
            Assert.AreEqual(((string)null, (string)null), (TacSimChartGoal.Of(null, null, null).Port, TacSimChartGoal.Of(null, null, null).Body));
        }

        // ---- The ways out -----------------------------------------------------------------------------------

        [Test]
        public void SuppliesGoOutTogether_AndWhatWalksOrOpensAWindowClosesTheChartFirst()
        {
            var map = Hud(out var trade).SolarMap;
            Put(map);
            trade.ApplyPortTradeFeed(TacSimSpreadsTests.Frame(TacSimSpreadsTests.Ship()));
            var bought = new List<string>();
            map.OnTurnaroundCommandsRequested += lines => bought.Add(string.Join("|", lines));
            var ways = new List<string>();
            map.OnOpenSailingPlanRequested += port => ways.Add($"plan {port} {map.IsOpen}");
            map.OnOpenExchangeRequested += () => ways.Add($"exchange {map.IsOpen}");
            map.OnOpenGroundChartRequested += (body, venue) => ways.Add($"ground {body} {venue} {map.IsOpen}");
            const string supplies = "+market/buy #65=45 go max=180000\n+market/buy #66=5 go max=9000";
            map.SetOpen(true);
            map.Send(supplies);
            CollectionAssert.AreEqual(new[] { "+market/buy #65=45 go max=180000|+market/buy #66=5 go max=9000" }, bought);
            CollectionAssert.IsEmpty(_sent);
            map.Send("+ship/order depart stickney arrive=+8h");
            Assert.IsTrue(map.IsOpen);
            foreach (string line in new[] { "+ship/leave", TacSimRecoverRig.Command })
            {
                map.SetOpen(true);
                map.Send(line);
                Assert.IsFalse(map.IsOpen, line);
            }
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney arrive=+8h", "+ship/leave", TacSimRecoverRig.Command }, _sent);
            foreach (var way in new Action[] { () => map.OpenSailingPlan("stickney"), map.OpenExchange, () => map.OpenGroundChart("vesta", "rheasilvia") })
            {
                map.SetOpen(true);
                way();
            }
            CollectionAssert.AreEqual(new[] { "plan stickney False", "exchange False", "ground vesta rheasilvia False" }, ways);
        }

        [Test]
        public void OneSecondPress_AndNoneUnderAnotherWindow()
        {
            using var stage = new ScreenStage(new ScreenPicture());
            stage.Pass(1000);
            var map = stage.Hud.SolarMap;
            map.SetOpen(true);
            stage.Server.Commands.Clear();
            var act = new TacSimAct { Id = "chart:depart", Label = "Queue depart", Command = "+ship/order depart stickney", Names = "leaves for Stickney Yards at once" };
            map.Desk.Press(act);
            Assert.IsTrue(map.Desk.IsArmed(act));
            stage.Hud.InventoryModal.SetOpen(true);
            stage.Hud.WindowStack.Follow();
            stage.Hud.Room.Arrange(new Vector2(1600f, 900f), false);
            Assert.IsFalse(map.Desk.IsArmed(act), "a first press does not live on under another window");
            stage.Hud.InventoryModal.SetOpen(false);
            stage.Hud.Room.Arrange(new Vector2(1600f, 900f), false);
            TacSimSecondPress.DropWaiting();
            map.Desk.Press(act);
            map.SetOpen(false);
            map.SetOpen(true);
            Assert.IsFalse(map.Desk.IsArmed(act), "nor through closing the chart");
            map.Desk.Press(act);
            stage.Pass(10);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            map.Desk.Press(act);
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, stage.Server.Commands);
        }

        [Test]
        public void SuppliesThatWereBoughtHereAreOnTheirWayInEveryWindow()
        {
            using var stage = new ScreenStage(new ScreenPicture());
            stage.Pass(1000);
            const string line = "+market/buy #65=1 go max=4000";
            stage.Hud.SolarMap.SetOpen(true);
            stage.Hud.SolarMap.Desk.Press(new TacSimAct { Id = "chart:supplies", Label = "Top up", Command = line });
            Assert.IsTrue(stage.Hud.Trade.AreSuppliesOut(line));
        }
    }
}
