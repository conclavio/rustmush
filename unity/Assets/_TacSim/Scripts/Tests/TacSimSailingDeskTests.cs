using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The tab Sailing plan: its pages, every way in, the one way by which an order comes under "To file", and what one opening draws.</summary>
    [TestFixture]
    internal sealed class TacSimSailingDeskTests
    {
        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            stage.Feed();
            stage.Hud.ReadHulls(HullsFeed.With());
            check(stage);
        }

        /// <summary>A page that only notes what the desk asks of it.</summary>
        private sealed class Page : ITacSimSailingView, ITacSimSailingPlaces, ITacSimSailingOrders
        {
            internal readonly List<Vector2> Drawn = new List<Vector2>();
            internal bool IsShown, HasList, OpenedPlaces;
            internal int? First;
            internal int Resets, Follows;
            public void Draw(Vector2 size) => Drawn.Add(size);
            public void SetShown(bool on) => IsShown = on;
            public void Reset() => Resets++;
            public bool Leaves()
            {
                bool had = HasList;
                HasList = false;
                return had;
            }
            public void Follow() => Follows++;
            public void OpenPlaces() => OpenedPlaces = true;
            public void ShowNew(int first) => First = first;
            public string Words => "a page";
        }

        private sealed class Band : ITacSimSailingBand
        {
            internal float High = 44f;
            public float Draw(TacSimSailingPage page, float width) => High;
            public string Words => "the quest";
        }

        private static Page Put(TradeCallStage stage, TacSimSailingPage page)
        {
            var view = new Page();
            stage.Hud.Sailing.Put(page, view);
            return view;
        }

        private static string[] Pills(TradeCallStage stage) => Enum.GetNames(typeof(TacSimSailingPage)).Where(name => name != nameof(TacSimSailingPage.Tonight)).Select(name => Named(stage, $"{TacSimSailingDesk.ViewsName}_{name}").GetComponentInChildren<Text>().text).ToArray();
        private static Transform Named(TradeCallStage stage, string name) => stage.Hud.GetComponentsInChildren<Transform>(true).First(one => one.name == name);
        private static Button Again(TradeCallStage stage) => Named(stage, TacSimSailingDesk.AgainName).GetComponent<Button>();
        private static (bool, TradeTerminalTab, TacSimSailingPage) At(TacSimHudController hud) => (hud.IsTradePanelOpen, hud.ActiveTradeTab, hud.Sailing.Page);

        // ---- The pages --------------------------------------------------------------------------------------------

        [Test]
        public void TheWindowBeginsWithTheRuns_AndKeepsItsPageWhileItIsOpen() => With(stage =>
        {
            var hud = stage.Hud;
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Assert.AreEqual((true, TradeTerminalTab.Sailing, TacSimSailingPage.Runs), At(hud));
            CollectionAssert.AreEqual(new[] { "Runs from here", "Departure", "Filed plan" }, Pills(stage));
            Named(stage, $"{TacSimSailingDesk.ViewsName}_{nameof(TacSimSailingPage.Plan)}").GetComponent<Button>().onClick.Invoke();
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
            Assert.AreEqual(TacSimSailingPage.Plan, hud.Sailing.Page, "a player looks up a price and comes back");
            hud.CloseTradeTerminal();
            hud.OpenTerminal(TradeTerminalTab.Exchange);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
            Assert.AreEqual(TacSimSailingPage.Runs, hud.Sailing.Page);
            hud.OpenSailing(TacSimSailingPage.Departure, "stickney");
            Assert.AreEqual((true, TradeTerminalTab.Sailing, TacSimSailingPage.Departure, "stickney"), (hud.IsTradePanelOpen, hud.ActiveTradeTab, hud.Sailing.Page, stage.Trade.PickedTrip));
            hud.ResetSessionState();
            Assert.AreEqual(TacSimSailingPage.Runs, hud.Sailing.Page);
        });

        [Test]
        public void OnlyTheOpenPageIsDrawn_Once_AndUnderTheBandOfTheQuest() => With(stage =>
        {
            var hud = stage.Hud;
            var views = Enum.GetValues(typeof(TacSimSailingPage)).Cast<TacSimSailingPage>().ToDictionary(page => page, page => Put(stage, page));
            hud.OpenSailing(TacSimSailingPage.Departure);
            CollectionAssert.AreEqual(new[] { new Vector2(1066f, 617f) }, views[TacSimSailingPage.Departure].Drawn, "one opening draws it once");
            CollectionAssert.AreEqual(new[] { false, true, false, false }, views.Values.Select(view => view.IsShown));
            hud.Sailing.Put(new Band());
            hud.Sailing.Draw();
            Assert.AreEqual(new Vector2(1066f, 563f), views[TacSimSailingPage.Departure].Drawn.Last());
            Assert.AreEqual((new Vector2(0f, -46f), new Vector2(0f, -100f)), (hud.Sailing.BandBox.anchoredPosition, hud.Sailing.Into.anchoredPosition));
            Assert.AreEqual("the quest\na page", hud.Sailing.Words);
            int drawn = views[TacSimSailingPage.Departure].Drawn.Count;
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs);
            hud.Sailing.Draw();
            hud.CloseTradeTerminal();
            hud.Sailing.Draw();
            Assert.AreEqual(drawn, views[TacSimSailingPage.Departure].Drawn.Count, "nobody sees it");
            Assert.AreEqual((0, 0), (views[TacSimSailingPage.Runs].Drawn.Count, views[TacSimSailingPage.Plan].Drawn.Count));
        });

        [Test]
        public void TonightHasNoPillOfItsOwn_AndThatOfTheRunsIsLitAndLeadsBack() => With(stage =>
        {
            var hud = stage.Hud;
            var view = Put(stage, TacSimSailingPage.Tonight);
            hud.OpenSailing(TacSimSailingPage.Tonight);
            Assert.AreEqual(1, view.Drawn.Count);
            Assert.IsFalse(hud.GetComponentsInChildren<Transform>(true).Any(one => one.name == $"{TacSimSailingDesk.ViewsName}_{nameof(TacSimSailingPage.Tonight)}"));
            Color InkOf(TacSimSailingPage page) => Named(stage, $"{TacSimSailingDesk.ViewsName}_{page}").GetComponentInChildren<Text>().color;
            Color lit = InkOf(TacSimSailingPage.Runs), rest = InkOf(TacSimSailingPage.Departure);
            Assert.AreNotEqual(lit, rest);
            Assert.AreEqual(rest, InkOf(TacSimSailingPage.Plan));
            // It asks for the bulletin and the chart, as the runs do.
            int charts = 0;
            hud.OnSkyChartWanted += () => charts++;
            Again(stage).onClick.Invoke();
            Assert.AreEqual(1, charts);
            Named(stage, $"{TacSimSailingDesk.ViewsName}_{nameof(TacSimSailingPage.Runs)}").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(TacSimSailingPage.Runs, hud.Sailing.Page);
            Assert.AreEqual(lit, InkOf(TacSimSailingPage.Runs));
        });

        [TestCase(null, 0, "Filed plan")]
        [TestCase("running", 0, "Filed plan")]
        [TestCase("held", 0, "Filed plan · held")]
        [TestCase("paused", 0, "Filed plan · paused")]
        [TestCase("running", 4, "Filed plan · 4 to file")]
        [TestCase("held", 4, "Filed plan · held · 4 to file")]
        public void ThePillOfThePlanSaysWhatWaitsThere(string state, int toFile, string says) => With(stage =>
        {
            if (state != null) stage.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan(state, 0, HullsFeed.Step(1, "stop", HullsFeed.Stop))));
            stage.Hud.OpenTerminal(TradeTerminalTab.Sailing);
            // The pill is right at once, also from another page.
            if (toFile > 0) stage.Hud.PlanDraft.Add("New", Enumerable.Repeat("+ship/order stop", toFile).ToList());
            Assert.AreEqual(says, Pills(stage)[2]);
        });

        [Test]
        public void EscClosesTheListOfThePage_ThenTheWindow() => With(stage =>
        {
            var hud = stage.Hud;
            var view = Put(stage, TacSimSailingPage.Departure);
            hud.OpenSailing(TacSimSailingPage.Departure, opensPlaces: true);
            Assert.IsTrue(view.OpenedPlaces);
            view.HasList = true;
            hud.LeaveTradeTerminal();
            Assert.AreEqual((false, true), (view.HasList, hud.IsTradePanelOpen));
            hud.LeaveTradeTerminal();
            Assert.IsFalse(hud.IsTradePanelOpen);
            foreach (Action leaves in new Action[] { () => hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs), () => hud.Sailing.Show(TacSimSailingPage.Plan), hud.CloseTradeTerminal })
            {
                hud.OpenSailing(TacSimSailingPage.Departure);
                view.HasList = true;
                leaves();
                Assert.IsFalse(view.HasList, "a list goes with its page");
            }
        });

        [Test]
        public void AFirstPressOfAPageDoesNotWaitBehindAnotherOne() => With(stage =>
        {
            var hud = stage.Hud;
            hud.OpenSailing(TacSimSailingPage.Plan);
            // A list that has just come holds the presses for a moment.
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
            var act = new TacSimAct { Id = "1:strike", Label = "Strike", Command = "+ship/order del 1", Names = "strikes it" };
            hud.PlanActs.Press(act);
            Assert.IsTrue(hud.PlanActs.IsArmed(act));
            hud.Sailing.Show(TacSimSailingPage.Runs);
            Assert.IsFalse(hud.PlanActs.IsArmed(act));
            // Also one of a desk that does not know its page.
            var other = new TacSimKitDesk(_ => { }, () => null);
            other.Press(act);
            Assert.IsTrue(other.IsArmed(act));
            hud.Sailing.Show(TacSimSailingPage.Departure);
            Assert.IsFalse(other.IsArmed(act));
        });

        [Test]
        public void TheButtonAtTheRightAsksAnewForWhatThePageShows() => With(stage =>
        {
            var hud = stage.Hud;
            int trades = 0, charts = 0;
            hud.OnRefreshTradeRequested += () => trades++;
            hud.OnSkyChartWanted += () => charts++;
            string Says() => Again(stage).GetComponentInChildren<Text>().text;
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Assert.AreEqual("Refresh", Says());
            (trades, charts) = (0, 0);
            Again(stage).onClick.Invoke();
            Assert.AreEqual((1, 1), (trades, charts));
            hud.Sailing.Show(TacSimSailingPage.Plan);
            Assert.AreEqual("Refresh", Says());
            hud.Sailing.Show(TacSimSailingPage.Departure);
            Assert.AreEqual("Check again", Says());
            Again(stage).onClick.Invoke();
            (stage.Venue, stage.ShipPort, stage.State) = (null, null, "under_way");
            stage.Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""eta_real_seconds"":7200}";
            stage.Feed();
            hud.RefreshTradeTerminal();
            Assert.AreEqual(stage.Trade.HasPassage, !Again(stage).gameObject.activeInHierarchy, "a passage is planned at a berth");
            Assert.IsTrue(stage.Trade.HasPassage);
        });

        // ---- To file ----------------------------------------------------------------------------------------------

        [TestCase(TacSimSailingPage.Runs)]
        [TestCase(TacSimSailingPage.Departure)]
        [TestCase(TacSimSailingPage.Plan)]
        [TestCase(null)]
        public void AnOrderGoesUnderToFile_AndNothingIsSent(TacSimSailingPage? from) => With(stage =>
        {
            var hud = stage.Hud;
            var plan = Put(stage, TacSimSailingPage.Plan);
            if (from is { } page) hud.OpenSailing(page);
            hud.PlanDraft.Add("New", new[] { "+ship/order stop" });
            stage.Sent.Clear();
            Assert.IsTrue(hud.AddToPlan("Depart", new[] { "+ship/order depart stickney" }, "stickney"));
            Assert.AreEqual((true, TradeTerminalTab.Sailing, TacSimSailingPage.Plan), At(hud));
            CollectionAssert.IsEmpty(stage.Sent);
            CollectionAssert.AreEqual(new[] { "stop", "depart stickney" }, hud.PlanDraft.Orders.Select(order => order.Typed));
            Assert.AreEqual((1, "stickney", TacSimPlanDraft.Stage.Draft), (plan.First, stage.Trade.PickedTrip, hud.PlanDraft.State));
            // The second press of a double click falls on the same button, or on what lies there now.
            Assert.IsTrue(hud.PlanActs.IsHeld);
        });

        [Test]
        public void ADepartureForADayAheadKeepsItsMoment() => With(stage =>
        {
            TacSimOwnTime.NowForTests = 1_000L;
            var order = TacSimDraftOrder.Of("+ship/order depart stickney");
            order.LeavesUtc = 1_000L + 3 * 86_400L;
            Assert.IsTrue(stage.Hud.AddToPlan("Depart", new[] { order }));
            Assert.AreEqual(1_000L + 3 * 86_400L, stage.Hud.PlanDraft.Orders.Single().LeavesUtc);
            StringAssert.Contains("at=+4320m", stage.Hud.PlanDraft.Orders.Single().Typed);
        });

        [Test]
        public void WhyNothingCanBeAdded_IsAWordForTheButton_AndANoteWhenItIsPressedAllTheSame() => With(stage =>
        {
            var hud = stage.Hud;
            hud.ReadHulls(new PortSectionView(PortSectionState.Loading));
            Assert.AreEqual(((string)null, TacSimSailingPlan.NotRead), (hud.WhyNotAdd(1), hud.WhyNotAdd(3)), "one order goes in from a chart, where the plan is not read yet");
            hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, 15).Select(i => HullsFeed.Step(i, "stop", HullsFeed.Stop)).ToArray())));
            Assert.IsNull(hud.WhyNotAdd(1));
            const string Full = "The sailing plan has room for 1 more, and this needs 3.";
            Assert.AreEqual(Full, hud.WhyNotAdd(3));
            Assert.IsFalse(hud.AddToPlan("A run", new[] { "+ship/order stop", "+ship/order stop", "+ship/order stop" }, "stickney"));
            Assert.AreEqual((0, (string)null, false), (hud.PlanDraft.Orders.Count, stage.Trade.PickedTrip, hud.IsTradePanelOpen));
            StringAssert.Contains($"Not added. {Full}", hud.CommsLog.Shown);
            hud.PlanDraft.Add("New", new[] { "+ship/order stop" });
            hud.PlanDraft.Check();
            hud.PlanDraft.Observe(TacSimPlanDraftTests.AnswerTo(stage.Sent.Last(), rev: 3, ship: "#99"));
            hud.PlanDraft.File();
            Assert.AreEqual(TacSimPlanAhead.StillOut, hud.WhyNotAdd(1));
            Assert.IsFalse(hud.AddToPlan("One more", new[] { "+ship/order stop" }));

            var space = new GameObject("Space").AddComponent<TacSim.Space.SpaceFlightController>();
            space.transform.SetParent(hud.transform, false);
            space.BuildSpaceStage(null);
            hud.BindSpaceStage(space);
            space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
            Assert.AreEqual("Hull wrecked", hud.WhyNotAdd(1));
        });

        // ---- The seams of the lists -------------------------------------------------------------------------------

        [Test]
        public void TheGoodsAndTheWayBackAreEmptyUntilTheirPageComes() => With(stage =>
        {
            Assert.IsNotNull(TacSimOrderGoods.Of(stage.Hud, true, "ceres"));
            Assert.IsNotNull(TacSimWayBack.Of(stage.Hud));
        });
    }

    public sealed partial class TacSimPortFeedTests
    {
        private static void Raise(object window, string name, params object[] with) =>
            ((Delegate)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window)).DynamicInvoke(with);

        private static readonly (string Way, Action<TacSimGameCoordinator> Press, TacSimSailingPage Page, string Port)[] WaysIn =
        {
            ("the helm, the quick bar and the tracker", game => game.ExecutePlayerCommand("ui:open_sailing"), TacSimSailingPage.Departure, null),
            ("the runs in the palette", game => game.ExecutePlayerCommand("ui:open_runs"), TacSimSailingPage.Runs, null),
            ("the plan in the journal", game => game.ExecutePlayerCommand("ui:open_plan"), TacSimSailingPage.Plan, null),
            ("the departure on the chart", game => Raise(game.Hud.SolarMap, "OnOpenSailingPlanRequested", "isidis"), TacSimSailingPage.Departure, "isidis"),
            ("the plan on the chart", game => Raise(game.Hud.SolarMap, "OnOpenSailingPlanRequested", string.Empty), TacSimSailingPage.Plan, null),
            ("the ground chart", game => Raise(game.Hud.GroundChart, "OnOpenSailingPlanRequested", "isidis"), TacSimSailingPage.Departure, "isidis"),
            ("the sheet", game => Raise(game.Hud.CharacterSheet, "OnOpenSailingPlanRequested"), TacSimSailingPage.Plan, null),
            ("the cargo window", game => Raise(game.Hud.InventoryModal, "OnPlotCourseRequested", "isidis"), TacSimSailingPage.Departure, "isidis"),
            ("the dockmaster", game => typeof(TacSimGameCoordinator).GetMethod("OpenServiceDeskModal", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(game, new object[] { "desk:dockmaster" }), TacSimSailingPage.Departure, null),
            ("a port in the trade views", game => game.Hud.PlanTripTo("isidis"), TacSimSailingPage.Departure, "isidis"),
        };
        private static IEnumerable<string> WayNames => WaysIn.Select(way => way.Way);

        [TestCaseSource(nameof(WayNames))]
        public void EachWayInHasItsPage(string name)
        {
            OpenClient();
            Follow();
            var (_, press, page, port) = WaysIn.First(way => way.Way == name);
            // From a closed window, and from one that is open on another page.
            foreach (var before in new TacSimSailingPage?[] { null, page == TacSimSailingPage.Runs ? TacSimSailingPage.Plan : TacSimSailingPage.Runs })
            {
                if (before is { } open) _coord.Hud.Sailing.Show(open);
                press(_coord);
                Assert.AreEqual((true, TradeTerminalTab.Sailing, page), (_coord.Hud.IsTradePanelOpen, _coord.Hud.ActiveTradeTab, _coord.Hud.Sailing.Page), $"{before}");
                if (port != null) Assert.AreEqual(port, Trade.PickedTrip);
            }
            CollectionAssert.IsEmpty(_sent);
        }

        /// <summary>Both charts add a departure with one press. Nothing is sent, the chart closes, and the plan is read for the ground chart too.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void AChartAddsItsDepartureUnderToFile(bool isSky)
        {
            _server.Frames["port.fleet"]["hulls"] = HullsFeed.With().Data;
            OpenClient();
            Follow();
            var hud = _coord.Hud;
            if (isSky) hud.SolarMap.SetOpen(true);
            else hud.GroundChart.SetOpen(true);
            Follow();
            CollectionAssert.Contains(_server.Asked, Hulls);
            _sent.Clear();
            if (isSky) hud.SolarMap.AddToPlan("+ship/order depart isidis arrive=+8h", "isidis");
            else hud.GroundChart.AddToPlan("+ship/order depart isidis arrive=+8h", "isidis");
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual((false, false, true, TacSimSailingPage.Plan, "isidis"), (hud.SolarMap.IsOpen, hud.GroundChart.IsOpen, hud.IsTradePanelOpen, hud.Sailing.Page, Trade.PickedTrip));
            CollectionAssert.AreEqual(new[] { "+ship/order depart isidis arrive=+8h" }, PassageFeed.Added(hud));
            Assert.AreEqual("Depart for Isidis Concession", hud.PlanDraft.Label);
        }
    }
}
