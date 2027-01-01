using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The filed plan and the new orders behind it, and the windows that ask for both.</summary>
    internal sealed class TacSimPlanAheadTests
    {
        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            Time.unscaledTime = 100f;
            try
            {
                stage.Feed();
                Plan(stage);
                check(stage);
            }
            finally { Time.unscaledTime = 0f; }
        }

        private static JsonNode Steps(string state, long rev, params JsonNode[] steps)
        {
            var plan = HullsFeed.Plan(state, 0, steps);
            plan["rev"] = JsonNode.FromLong(rev);
            plan["next_step_id"] = JsonNode.FromLong(steps.Length == 0 ? 9 : steps.Max(step => step.Long("id")) + 1);
            return plan;
        }

        private static void Plan(TradeCallStage stage, JsonNode plan = null) => stage.Hud.ReadHulls(HullsFeed.With(plan));
        private static void Add(TradeCallStage stage, params string[] orders) => stage.Hud.PlanDraft.Add("New", orders.Select(order => "+ship/order " + order).ToList());
        private static JsonNode[] Filed(int count) => Enumerable.Range(1, count).Select(id => HullsFeed.Step(id, "", HullsFeed.Buy("metals", 1), "ceres")).ToArray();

        [Test]
        public void SixteenPlacesCountBoth() => With(stage =>
        {
            var hud = stage.Hud;
            Plan(stage, Steps("running", 3, Filed(10)));
            Add(stage, "buy metals 1", "buy metals 2", "buy metals 3", "buy metals 4");
            Assert.AreEqual((2, (string)null, "The sailing plan has room for 2 more, and this needs 3."), (hud.PlanAhead.Free, hud.PlanAhead.WhyNot(2), hud.PlanAhead.WhyNot(3)));
            // The plan grew from another client.
            Plan(stage, Steps("running", 4, Filed(13)));
            Assert.AreEqual((0, "The sailing plan has room for 0 more, and this needs 1."), (hud.PlanAhead.Free, hud.PlanAhead.WhyNot(1)));
            Assert.AreEqual((4, "The sailing plan has room for 3 more, and this needs 4.", false), (hud.PlanDraft.Orders.Count, hud.PlanDraft.Stops, hud.PlanDraft.CanCheck));
            hud.PlanDraft.Check();
            CollectionAssert.IsEmpty(stage.Sent);
            hud.PlanDraft.Remove(0);
            Assert.IsTrue(hud.PlanDraft.CanCheck);
        });

        [Test]
        public void TheOrdersRunWhereThoseBeforeThemEnd() => With(stage =>
        {
            var hud = stage.Hud;
            Assert.AreEqual(("ceres", "Ceres Freeport"), (hud.PlanAhead.EndsAt, hud.PlanAhead.PortNameAt(0)));
            Plan(stage, Steps("running", 3, HullsFeed.Step(5, "", HullsFeed.Depart("stickney"), "ceres")));
            Assert.AreEqual("stickney", hud.PlanAhead.EndsAt);
            Add(stage, "buy metals 2", "depart luna", "sell metals all");
            CollectionAssert.AreEqual(new[] { "stickney", "stickney", "luna", "luna" }, Enumerable.Range(0, 4).Select(hud.PlanAhead.PortAt));
            Assert.AreEqual(("luna", "luna"), (hud.PlanAhead.EndsAt, hud.PlanAhead.EndsAfter("ceres")));
            Assert.AreEqual(("ceres", (string)null), (TacSimEconomyParsers.DepartureToBuyPort(hud.PlanAhead, "ceres", "ceres"), TacSimEconomyParsers.DepartureToBuyPort(hud.PlanAhead, "ceres", "luna")));
            hud.PlanDraft.Close();
            Assert.AreEqual("stickney", hud.PlanAhead.EndsAfter("ceres"));
        });

        [Test]
        public void UnderWayTheyRunAtThePortAhead_AndInFreeFlightNobodyKnows() => With(stage =>
        {
            (stage.Venue, stage.ShipPort, stage.State) = (null, null, "under_way");
            stage.Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""eta_real_seconds"":7200}";
            stage.Feed();
            Add(stage, "sell metals all", "depart ceres");
            var ahead = stage.Hud.PlanAhead;
            Assert.AreEqual(("stickney", "waits for the docking", false), (ahead.PortAt(0), ahead.WaitsWords(0), ahead.IsNextDeparture(1)));
            Assert.AreEqual((TacSimOwnTime.Now + 7_200L, (int?)null), (ahead.NotBefore(0).Value.Utc, ahead.NotBefore(0).Value.Order));
            Assert.AreEqual(13, ahead.PlacesFor(1).Count);
            (stage.State, stage.Voyage) = ("free_flight", "null");
            stage.Feed();
            Assert.IsNull(stage.Hud.PlanAhead.PortAt(0));
            // It stopped on the way, and the player stands ashore at a port: the ship is not there.
            (stage.Venue, stage.State) = ("ceres", "elsewhere");
            stage.Feed();
            Assert.AreEqual(((string)null, false), (stage.Hud.PlanAhead.PortAt(0), stage.Hud.PlanAhead.IsNext(0)));
        });

        [Test]
        public void OnlyTheNextDepartureFromThisBerthHasFigures() => With(stage =>
        {
            Add(stage, "buy metals 2", "depart stickney", "depart luna", "stop");
            CollectionAssert.AreEqual(new[] { false, true, false, false }, Enumerable.Range(0, 4).Select(stage.Hud.PlanAhead.IsNextDeparture));
            Assert.AreEqual((true, false), (stage.Hud.PlanAhead.IsNext(1), stage.Hud.PlanAhead.IsNext(4)));
            Plan(stage, Steps("running", 3, HullsFeed.Step(1, "", HullsFeed.Stop, "ceres")));
            Assert.IsFalse(stage.Hud.PlanAhead.IsNextDeparture(1), "behind a stop");
            Plan(stage, Steps("running", 4, HullsFeed.Step(1, "", HullsFeed.Depart("luna"), "ceres")));
            Assert.IsFalse(stage.Hud.PlanAhead.IsNextDeparture(1), "behind another departure");
        });

        [Test]
        public void EachOrderSaysWhatItWaitsFor() => With(stage =>
        {
            Add(stage, "buy metals 2", "stop", "depart ceres", "sell metals all");
            string[] Waits() => Enumerable.Range(0, 4).Select(stage.Hud.PlanAhead.WaitsWords).ToArray();
            const string Before = "waits for the order before", Resume = "waits for Resume after the stop";
            CollectionAssert.AreEqual(new[] { "runs as soon as it is filed", Before, Resume, Before }, Waits());
            Plan(stage, Steps("running", 3, HullsFeed.Step(7, "", HullsFeed.Buy("metals", 1), "ceres")));
            Assert.AreEqual("waits for order 7", Waits()[0]);
            Plan(stage, Steps("running", 4, HullsFeed.Step(7, "", HullsFeed.Stop, "ceres")));
            Assert.AreEqual(Resume, Waits()[0]);
            Plan(stage, Steps("paused", 5));
            Assert.AreEqual("waits for Resume", Waits()[0]);
            stage.Hud.PlanDraft.Close();
            Plan(stage);
            Add(stage, "depart stickney at=+4h");
            Assert.AreEqual("waits for its hour of departure", stage.Hud.PlanAhead.WaitsWords(0));
        });

        [Test]
        public void TheLatestHourBeforeAnOrderCounts() => With(stage =>
        {
            TacSimOwnTime.NowForTests = 1_000_000L;
            string Fixed(string port, long utc) => $@"{HullsFeed.Depart(port)}, ""when"": ""at"", ""not_before_utc"": {utc}";
            Plan(stage, Steps("running", 3, HullsFeed.Step(4, "", Fixed("stickney", 1_009_000L), "ceres"), HullsFeed.Step(5, "", Fixed("ceres", 1_005_000L), "stickney")));
            Assert.AreEqual((1_009_000L, (int?)4), (stage.Hud.PlanAhead.NotBefore(0).Value.Utc, stage.Hud.PlanAhead.NotBefore(0).Value.Order));
            stage.Hud.PlanDraft.Add("New", new[] { new TacSimDraftOrder { Text = "depart luna", LeavesUtc = 1_200_000L }, TacSimDraftOrder.Of("+ship/order stop") });
            Assert.AreEqual(1_009_000L, stage.Hud.PlanAhead.NotBefore(0).Value.Utc);
            Assert.AreEqual((1_200_000L, (int?)null), (stage.Hud.PlanAhead.NotBefore(2).Value.Utc, stage.Hud.PlanAhead.NotBefore(2).Value.Order));
            Plan(stage);
            stage.Hud.PlanDraft.Close();
            Assert.IsNull(stage.Hud.PlanAhead.NotBefore(0));
        });

        [Test]
        public void ANumberIsSaidOnlyWhereItIsSure() => With(stage =>
        {
            Assert.IsNull(stage.Hud.PlanAhead.NumberOf(0), "without a plan the server does not begin at 1 always");
            var plan = Steps("running", 3, Filed(2));
            Plan(stage, plan);
            Assert.AreEqual((3, 5), (stage.Hud.PlanAhead.NumberOf(0), stage.Hud.PlanAhead.NumberOf(2)));
            plan["next_step_id"] = JsonNode.FromLong(1);
            Plan(stage, plan.Clone());
            Assert.IsNull(stage.Hud.PlanAhead.NumberOf(0));
        });

        [Test]
        public void WhatTheFiledPlanFillsAtItsEnd_IsForTheFirstNewDeparture() => With(stage =>
        {
            Assert.IsNull(stage.Hud.PlanAhead.Fills);
            Add(stage, "depart stickney");
            Assert.AreEqual((0, 2), (stage.Hud.PlanAhead.Fills.Value.At, stage.Hud.PlanAhead.Fills.Value.Lacks.Count));
            string Fill(string good) => $@"""kind"": ""buy"", ""good"": ""{good}"", ""qty"": ""fill"", ""max_unit_price_minor"": null";
            Plan(stage, Steps("running", 3, HullsFeed.Step(1, "", Fill("propellant"), "ceres"), HullsFeed.Step(2, "", Fill("provisions"), "ceres")));
            Assert.IsNull(stage.Hud.PlanAhead.Fills);
            Plan(stage, Steps("running", 4, HullsFeed.Step(1, "", Fill("propellant"), "ceres"), HullsFeed.Step(2, "", HullsFeed.Depart("luna"), "ceres"), HullsFeed.Step(3, "", Fill("provisions"), "luna")));
            CollectionAssert.AreEqual(new[] { "propellant" }, stage.Hud.PlanAhead.Fills.Value.Lacks);
        });

        // ---- The client around it -----------------------------------------------------------------------------------

        private static void Press(TradeCallStage stage, string label) => stage.Hud.SailingPlanRowsForTests.Buttons(label).Single().onClick.Invoke();

        [Test]
        public void TheOrdersStayThroughWindowsAndTabs_AndOnlyTheWordThatTheyAreFiledGoes() => With(stage =>
        {
            var hud = stage.Hud;
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Add(stage, "depart stickney");
            Press(stage, "Check");
            hud.PlanDraft.Observe(TacSimPlanDraftTests.AnswerTo(stage.Sent.Last(), ship: "#99"));
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs);
            hud.CloseTradeTerminal();
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Assert.IsTrue(hud.PlanDraft.CanFile);
            (stage.Trade.Passages.Arrive, stage.Trade.Passages.Throttle) = ("+8h", 700);
            hud.PlanDraft.File();
            Assert.AreEqual(((string)null, 1000), (stage.Trade.Passages.Arrive, stage.Trade.Passages.Throttle), "the next voyage begins with the soonest arrival");
            hud.PlanDraft.Observe(TacSimPlanDraftTests.AnswerTo(stage.Sent.Last(), rev: 5, ship: "#99"));
            StringAssert.Contains("Filed on the sailing plan.", hud.SailingPlanRowsForTests.Shown);
            Assert.AreEqual(TacSimPlanAhead.StillOut, hud.PlanAhead.WhyNot(1), "the plan was not read with them yet");
            Plan(stage, Steps("running", 5, HullsFeed.Step(1, "", HullsFeed.Depart("stickney"), "ceres")));
            Assert.AreEqual(((string)null, "stickney"), (hud.PlanAhead.WhyNot(1), hud.PlanAhead.EndsAt));
            hud.CloseTradeTerminal();
            Assert.AreEqual((TacSimPlanDraft.Stage.Draft, 0), (hud.PlanDraft.State, hud.PlanDraft.Orders.Count));
        });

        [Test]
        public void AnotherCommandedShipHasItsOwnOrders_AndARevisionOfThePlanVoidsTheCheck() => With(stage =>
        {
            var hud = stage.Hud;
            Add(stage, "stop");
            hud.PlanDraft.Check();
            hud.PlanDraft.Observe(TacSimPlanDraftTests.AnswerTo(stage.Sent.Last(), rev: 3, ship: "#99"));
            Plan(stage, Steps("running", 3, Filed(1)));
            Assert.IsTrue(hud.PlanDraft.CanFile);
            Plan(stage, Steps("running", 4, Filed(2)));
            Assert.AreEqual((false, TacSimPlanDraft.HasChanged), (hud.PlanDraft.CanFile, hud.PlanDraft.Words));
            var other = HullsFeed.With();
            other.Data["rows"].AsArray()[0]["hull_id"] = JsonNode.FromString("#100");
            hud.ReadHulls(other);
            Assert.IsFalse(hud.PlanDraft.IsOpen);
            Plan(stage);
            Assert.AreEqual(1, hud.PlanDraft.Orders.Count);
            hud.ReadHulls(new PortSectionView(PortSectionState.Loading));
            Assert.AreEqual((1, TacSimSailingPlan.NotRead, false), (hud.PlanDraft.Orders.Count, hud.PlanDraft.Stops, hud.PlanDraft.CanCheck));
        });

        [Test]
        public void APlanOfAnotherPort_IsSaidInTheJournalWithThePlayersOwnHour()
        {
            TacSimOwnTime.ZoneMinutesForTests = -420;
            var plan = HullsFeed.Plan("held", 0, HullsFeed.Step(1, "", HullsFeed.Depart("ceres"), "stickney", "held"));
            plan["hold"]["reason"] = JsonNode.FromString("the hour for Ceres Freeport passed at 14:10 UTC; +ship/order resume sails now.");
            var read = TacSimSailingPlan.Read(HullsFeed.With(plan));
            Assert.AreEqual("the hour for Ceres Freeport passed at 07:10 (14:10 UTC); +ship/order resume sails now.", read.HeldBecause);
            Assert.AreEqual((read.HeldBecause, (int?)1, false), (read.Hold.Reason, read.Hold.StepId, read.Hold.Retries));
            Assert.AreEqual(("#99", (long?)3, (int?)null, (bool?)null), (read.HullId, read.Rev, read.NextStepId, read.MayTradeHold));
            Assert.AreEqual(((int?)1, true, false), (read.Steps[0].Id, read.Steps[0].IsHeld, read.Steps[0].IsAtCounter));
            Assert.IsNull(read.StopStep);
        }

        [Test]
        public void TheRecordedPlans_HaveTheirNumbersAndTheirStop()
        {
            var held = TacSimSailingPlan.Read(HullsFeed.Sampled("port_fleet_held"));
            Assert.AreEqual(("#3", (long?)0, (int?)1, (bool?)true, (int?)7), (held.HullId, held.Rev, held.NextStepId, held.MayTradeHold, held.StopStep.Id));
            var counter = TacSimSailingPlan.Read(HullsFeed.Sampled("port_fleet"));
            Assert.AreEqual(((int?)5, (int?)4, true), (counter.NextStepId, counter.Steps[0].Id, counter.Steps[0].IsAtCounter));
        }

        // ---- No port that nobody picked -----------------------------------------------------------------------------

        private static string Helm(TradeCallStage stage)
        {
            stage.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            stage.Hud.UpdateVoyageTransitBar(stage.Trade, isOrbitalCamera: false, unscaledTimeS: 5f, space: null);
            return stage.Hud.HelmDepartPrimaryLabelSnapshot;
        }

        [Test]
        public void WithoutAPick_NothingNamesAPort() => With(stage =>
        {
            var (hud, trade) = (stage.Hud, stage.Trade);
            Assert.AreEqual((string.Empty, (string)null, (string)null), (trade.SelectedDestinationPort, hud.BoundPort, hud.DepartsFor));
            Assert.AreEqual("Depart", Helm(stage));
            CollectionAssert.Contains(hud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Select(text => text.text), "Plan");
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            StringAssert.Contains("Pick a place to see its flights.", hud.SailingOutputSnapshot);
            Assert.IsFalse(hud.IsSailingUndockInteractable);
            hud.TriggerSailingUndockForTests();
            hud.TriggerSailingQueueDepartForTests();
            CollectionAssert.IsEmpty(stage.Sent);
            Assert.IsFalse(hud.PlanDraft.IsOpen);

            trade.PickTrip("luna");
            hud.RefreshTradeTerminal();
            Assert.AreEqual(("luna", "DEPART -> LUNA"), (hud.DepartsFor, Helm(stage)));
            hud.TriggerSailingQueueDepartForTests();
            CollectionAssert.AreEqual(new[] { "depart luna" }, hud.PlanDraft.Orders.Select(order => order.Typed));
        });

        [Test]
        public void ThePortThatIsTheOnlyOne_NeedsNoPick() => With(stage =>
        {
            PassageFeed.ClearsOnlyFor("stickney");
            Assert.AreEqual(("stickney", "stickney", "DEPART -> STICKNEY"), (stage.Trade.Passages.Next(stage.Trade.SelectedDestinationPort), stage.Hud.DepartsFor, Helm(stage)));
            PassageFeed.ClearsOnlyFor("stickney", "luna");
            stage.Trade.SelectedDestinationPort = "titan";
            Assert.IsNull(stage.Hud.DepartsFor, "the picked port cannot be reached, and nobody picked another one");
        });

        private static string QuestTo(string port, string title = "A run") => TradeCallStage.Quest(TradeCallStage.Step("trade", "metals", 60, $@"""origin"":""ceres"",""destination"":""{port}""", @"{""have"":0,""need"":60,""stage"":""sell""}").Replace(@"""instructions"":""""", $@"""instructions"":""+ship/plan {port}"""), title: title);

        [Test]
        public void ThePortOfAQuest_IsOnTheDeskAsLongAsTheQuestNamesIt() => With(stage =>
        {
            var (hud, trade) = (stage.Hud, stage.Trade);
            stage.Quests(QuestTo("stickney"));
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Assert.AreEqual(("stickney", (string)null, "stickney"), (trade.SelectedDestinationPort, trade.PickedTrip, hud.DepartsFor));
            hud.CloseTradeTerminal();
            Assert.AreEqual("stickney", trade.SelectedDestinationPort);
            // The quest is over: a button that departs must not go on for it.
            stage.Quests();
            Assert.AreEqual((string.Empty, (string)null), (trade.SelectedDestinationPort, hud.DepartsFor));

            stage.Quests(QuestTo("stickney"));
            trade.PreferredVia = "kirkwood_depot";
            hud.OpenTerminal(TradeTerminalTab.Sailing);
            Assert.AreEqual("+ship/undock stickney", trade.Passages.Command("+ship/undock", "stickney"), "nobody picked a way for this trip");
            stage.Quests(QuestTo("luna"));
            Assert.AreEqual("luna", trade.SelectedDestinationPort, "the desk is open, and shows the port of the next quest");
            hud.PlanTripTo("stickney");
            stage.Quests();
            Assert.AreEqual(("stickney", "stickney"), (trade.SelectedDestinationPort, trade.PickedTrip), "this one the player picked");
        });

        [Test]
        public void APortIsOverWhenTheShipLiesThere() => With(stage =>
        {
            stage.Trade.PickTrip("stickney");
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Feed();
            stage.Hud.RefreshTradeTerminal();
            Assert.AreEqual((string.Empty, (string)null), (stage.Trade.SelectedDestinationPort, stage.Trade.PickedTrip));
        });

        [TestCase("+8h", "+ship/undock luna arrive=+8h")]
        [TestCase("07:10", "+ship/undock luna arrive=07:10 go")]
        [TestCase(null, "+ship/undock luna")]
        public void OnlyAnHourOfTheClock_SaysGo(string arrive, string line) => With(stage =>
        {
            stage.Trade.PickTrip("luna");
            stage.Trade.Passages.Arrive = arrive;
            Assert.AreEqual(line, stage.Trade.Passages.Command("+ship/undock", "luna"));
            string order = stage.Trade.Passages.Command("+ship/order depart", "luna"), plan = stage.Trade.Passages.Command("+ship/plan", "luna");
            Assert.IsFalse(order.EndsWith(" go") || plan.EndsWith(" go"));
            Assert.IsNotNull(TacSimServerAct.Of(line), "it asks for its second press all the same");
        });
    }

    public sealed partial class TacSimPortFeedTests
    {
        /// <summary>With several ports to choose from the quick bar does not choose, and a lost connection takes no order away.</summary>
        [Test]
        public void TheQuickBarOpensTheDesk_AndALostConnectionKeepsTheOrders()
        {
            OpenClient();
            Follow();
            var frame = _server.Frames[PortFeedStore.PassageFeed];
            var other = frame["destinations"].AsArray()[0].Clone();
            other["venue"] = JsonNode.FromString("luna");
            frame["destinations"].Add(other);
            Trade.Passages.Refresh();
            Follow();
            _sent.Clear();
            _coord.ExecutePlayerCommand("action:undock_selected");
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual((true, TradeTerminalTab.Sailing), (_coord.Hud.IsTradePanelOpen, _coord.Hud.ActiveTradeTab));

            _coord.Hud.PlanDraft.Add("New", new[] { "+ship/order stop" });
            _server.Client.SendLine("say \u0001");
            Assert.AreEqual(1, _coord.Hud.PlanDraft.Orders.Count, "a line was refused");
            _coord.ResetSessionState();
            Assert.AreEqual(0, _coord.Hud.PlanDraft.Orders.Count);
        }
    }
}
