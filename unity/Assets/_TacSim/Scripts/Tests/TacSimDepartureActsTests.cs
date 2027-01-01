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
    /// <summary>The foot of the card on the page Departure, state by state (board B5), and the line that leaves the client.</summary>
    [TestFixture]
    internal sealed class TacSimDepartureActsTests
    {
        private static void With(Action<DepartureRig> check, bool isAboard = true)
        {
            using var rig = new DepartureRig(isAboard);
            check(rig);
        }

        [TearDown]
        public void TearDown() => TacSimRecoverRig.Slot = null;

        private static string Foot(DepartureRig rig) => string.Join("\n", rig.Page.Card.Shown.Split('\n').Skip(4));

        private static void Blocked(DepartureRig rig, string says) => (rig.Passage["can_depart"], rig.Passage["depart_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(says));

        [Test]
        public void Ready_LeavesOnTheSecondPress_WithTheLineByteForByte() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            Assert.AreEqual("Ready to leave\nClear and undock\nAdd to the plan", Foot(rig));
            rig.PickRow("+8h");
            rig.Press(TacSimDepartureActs.UndockId);
            CollectionAssert.IsEmpty(rig.Sent);
            StringAssert.Contains("Press again to send: takes her out now, and nobody can call her back. Stickney Yards: 8 h 00 min (8.0 game days), there about 11:29 (18:29 UTC) today. " +
                "Takes 9 of 80 t of fuel and 8 of 60 crew-days of provisions. 1 t of fuel stays aboard for maneuvers.\nConfirm\n", Foot(rig));
            rig.Act(TacSimDepartureActs.UndockId).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/undock stickney arrive=+8h" }, rig.Sent);
            Assert.IsTrue(TacSimSecondPress.MayGo(rig.Sent[0]), "the gate of the game does not ask once more");
            Assert.AreEqual("Sent", rig.Act(TacSimDepartureActs.UndockId).Says);
        });

        [Test]
        public void TheWaitHoldsWhileTheHourMoves_AndAnotherArrivalAsksAnew() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            rig.Press(TacSimDepartureActs.UndockId);
            TacSimOwnTime.NowForTests = DepartureRig.Now + 120L;
            rig.Draw();
            Assert.AreEqual(TacSimKitState.Armed, rig.Act(TacSimDepartureActs.UndockId).State);
            StringAssert.Contains("there about 06:47 (13:47 UTC) today", Foot(rig));
            rig.PickRow("+8h");
            Assert.AreEqual(TacSimKitState.Rest, rig.Act(TacSimDepartureActs.UndockId).State);
            CollectionAssert.IsEmpty(rig.Sent);
        });

        [TestCase(11L * 3_600L + 59L * 60L, "22:28", null)]
        [TestCase(12L * 3_600L + 60L, "22:30", "That is 12 h 01 min from now.")]
        [TestCase(14L * 3_600L + 31L * 60L, "01:00", "That is 14 h 31 min from now.")]
        public void ForAnHourOfTheClock_TheLineEndsWithGo_AndTheQuestionSaysHowFarItIs(long secs, string utc, string far) => With(rig =>
        {
            rig.Ready();
            var passage = rig.Passage.Clone();
            (passage["total_ic_secs"], passage["asked"], passage["duty_estimate_text"]) = (JsonNode.FromLong(24L * secs), JsonNode.Parse(@"{""arrive_ic"":1,""fuel_t"":null,""is_met"":true}"), JsonNode.FromString("120.00cr"));
            rig.Picked[utc] = passage;
            rig.Open();
            rig.PickRow(TacSimArrivalsTable.HourKey);
            rig.Page.Arrivals.Type(TacSimOwnTime.Clock(DepartureRig.Now + secs).Substring(0, 5));
            Assert.AreEqual(utc, rig.Trade.Passages.Arrive);
            rig.Press(TacSimDepartureActs.UndockId);
            StringAssert.Contains("Duty about 120.00cr.", Foot(rig));
            Assert.AreEqual(far != null, Foot(rig).Contains(" from now."));
            if (far != null) StringAssert.Contains(far, Foot(rig));
            rig.Act(TacSimDepartureActs.UndockId).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"+ship/undock stickney arrive={utc} go" }, rig.Sent);
        });

        /// <summary>The ruling of 2026-12-31: no button files an order.</summary>
        [Test]
        public void AddToThePlan_SendsNothingAndShowsThePlan() => With(rig =>
        {
            rig.Open();
            rig.PickRow("+8h");
            rig.Press(TacSimDepartureActs.AddId);
            CollectionAssert.IsEmpty(rig.Sent);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney arrive=+8h" }, PassageFeed.Added(rig.Hud));
            Assert.AreEqual((TacSimSailingPage.Plan, TacSimPlanDraft.Stage.Draft), (rig.Hud.Sailing.Page, rig.Hud.PlanDraft.State));
        });

        [Test]
        public void AddToThePlan_IsOffWithItsReason_WhereThereIsNoRoom() => With(rig =>
        {
            rig.Hud.PlanDraft.Add("Many", Enumerable.Repeat("+ship/order stop", 16).ToList());
            rig.Open();
            var add = rig.Act(TacSimDepartureActs.AddId);
            Assert.AreEqual((TacSimKitState.Off, rig.Hud.WhyNotAdd(1)), (add.State, add.Line));
            StringAssert.Contains(rig.Hud.WhyNotAdd(1), Foot(rig));
        });

        [Test]
        public void ShortAboard_EachLineOfTheServerIsWhole_AndTheWayLeadsAshore() => With(rig =>
        {
            Blocked(rig, "To be at Stickney Yards by 13:45 UTC today takes 36 t and 1 t kept for maneuvers; the tank holds 5 t. Buy 32 t of reaction mass. Nothing was burned.\nThe passage to Stickney Yards needs 8 crew-days of stores; the locker holds 4. Nothing was burned.");
            rig.Open();
            Assert.AreEqual("Clear and undock\nTo be at Stickney Yards by 06:45 (13:45 UTC) today takes 36 t and 1 t kept for maneuvers; the tank holds 5 t. Buy 32 t of reaction mass. Nothing was burned.\n" +
                "The passage to Stickney Yards needs 8 crew-days of stores; the locker holds 4. Nothing was burned.\nStep ashore to restock\nAdd to the plan", Foot(rig));
            Assert.AreEqual(TacSimKitState.Off, rig.Act(TacSimDepartureActs.UndockId).State);
            rig.Press(TacSimDepartureActs.AshoreId);
            Assert.AreEqual(("+ship/leave", false), (rig.Sent.Single(), rig.Hud.IsTradePanelOpen));
        });

        [Test]
        public void Ashore_TheShortageIsBoughtHere_AndTheWayToTheBerthIsALink() => With(rig =>
        {
            rig.Stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            rig.Stage.Feed();
            rig.Hud.CoopDesk.Place = () => new TacSimCoopPlace { HullHere = "#200", Walk = "ui:walk_to room.c09_berths", Rooms = 3 };
            Blocked(rig, "You undock from aboard the Salt Moth.");
            rig.Passage["arrivals"][0]["tank_short_t"] = JsonNode.FromLong(4);
            (rig.Passage["tank_needed_t"], rig.Passage["burn_t"], rig.Passage["tank_short_t"]) = (JsonNode.FromLong(9), JsonNode.FromLong(8), JsonNode.FromLong(4));
            rig.Open();
            Assert.AreEqual("Clear and undock\nYou undock from aboard the Salt Moth.\nTop up 160 cr\nAdd to the plan\nFigures as if aboard.\nWalk to the berth", Foot(rig));
            rig.Press(TacSimDepartureActs.SuppliesId);
            CollectionAssert.IsEmpty(rig.Sent);
            StringAssert.Contains("Press again to send: buys 4 t of reaction mass for 160 cr", Foot(rig));
            rig.Act(TacSimDepartureActs.SuppliesId).Button.onClick.Invoke();
            StringAssert.StartsWith("+market/buy #65=4 go", rig.Sent.Single());
            DepartureRig.Moment();
            rig.Page.Card.Card.LinkOf(TacSimDepartureActs.Walk).onClick.Invoke();
            Assert.AreEqual(("ui:walk_to room.c09_berths", false), (rig.Sent.Last(), rig.Hud.IsTradePanelOpen));
        }, isAboard: false);

        [Test]
        public void AFullTankThatIsStillShort_OffersNoSupplies() => With(rig =>
        {
            rig.Stage.Tank = 80;
            rig.Stage.Feed();
            (rig.Passage["tank_t"], rig.Passage["tank_needed_t"], rig.Passage["tank_short_t"]) = (JsonNode.FromLong(80), JsonNode.FromLong(108), JsonNode.FromLong(28));
            Blocked(rig, "The tank is short.");
            rig.Open();
            Assert.AreEqual("Clear and undock\nThe tank is short.\nAdd to the plan", Foot(rig));
        });

        [Test]
        public void TooHeavy_TheHoldIsTheWayOut() => With(rig =>
        {
            const string Heavy = "The Salt Moth carries 190 t against a rated 181 t; lighten the hold before you undock. Nothing was burned.";
            rig.Passage["payload_kg"] = JsonNode.FromLong(190_000);
            Blocked(rig, Heavy);
            rig.Open();
            Assert.AreEqual($"Clear and undock\n{Heavy}\nOpen the hold\nAdd to the plan", Foot(rig));
            rig.Press(TacSimDepartureActs.HoldId);
            Assert.AreEqual((TradeTerminalTab.Exchange, TacSimTradeView.InHold), (rig.Hud.ActiveTradeTab, rig.Hud.Exchange.View));
        });

        [Test]
        public void OnAPadWithARigOut_TheRigComesFirst() => With(rig =>
        {
            const string Out = "Rig 1 is out on Ahuna Flank; the Salt Moth lifts only with every rig in her bay: +tv/1 recover brings it in.";
            (rig.Stage.State, rig.Stage.ShipPort, rig.Stage.Aboard) = ("settled", "ahuna_port", string.Empty);
            rig.Stage.Feed();
            rig.Trade.StandAboard("#200", docked: true, settledPad: true, port: "ahuna");
            TacSimRecoverRig.Slot = 1;
            Blocked(rig, Out);
            rig.Open();
            Assert.AreEqual($"Clear and undock\n{Out}\nRecover rig 1\nAdd to the plan\nA pad has no market.", Foot(rig));
            rig.Press(TacSimDepartureActs.RigId);
            Assert.AreEqual(("+tv/1 recover go", false), (rig.Sent.Single(), rig.Hud.IsTradePanelOpen));
        });

        [Test]
        public void ALandingSite_HasItsGroundChart_AsAButtonOrAsALink() => With(rig =>
        {
            rig.Ready();
            rig.Open("ahuna");
            Assert.AreEqual("Ready to leave\nClear and undock\nAdd to the plan\nGround chart", Foot(rig));
            rig.Passage["tank_short_t"] = JsonNode.FromLong(4);
            Blocked(rig, "The tank is short.");
            rig.Draw();
            Assert.AreEqual("Clear and undock\nThe tank is short.\nStep ashore to restock\nAdd to the plan\nGround chart", Foot(rig));
            Assert.IsNull(rig.Act(TacSimDepartureActs.GroundId));
            (string Body, string Venue) opened = default;
            rig.Hud.SolarMap.OnOpenGroundChartRequested += (body, venue) => opened = (body, venue);
            DepartureRig.Moment();
            rig.Page.Card.Card.LinkOf(TacSimDepartureActs.GroundChart).onClick.Invoke();
            Assert.AreEqual((("ceres", "ahuna"), false), (opened, rig.Hud.IsTradePanelOpen));
        });

        [TestCase(PortSectionState.Loading, TacSimChartActs.Asked)]
        [TestCase(PortSectionState.NoAnswer, "The server did not answer.")]
        public void WithoutAnAnswer_ThePlaceStandsAndNoFigure(PortSectionState state, string says) => With(rig =>
        {
            rig.Open();
            var passage = TacSimPassage.Read(state == PortSectionState.Loading ? PortSectionView.Loading : new PortSectionView(state, null, null));
            var acts = TacSimDepartureActs.Of(rig.Hud, "stickney", "Stickney Yards", passage, isNextOfQuest: true);
            Assert.AreEqual(((string)null, false, TacSimKitKind.Normal), (acts.Verdict, acts.Main.IsOn, acts.Main.Kind));
            CollectionAssert.AreEqual(new[] { (says, TacSimKitLine.Tone.Reason) }, acts.Why);
            Assert.IsTrue(acts.Left.Id == TacSimDepartureActs.AddId && acts.Left.IsOn && acts.Right == null);
        });

        [Test]
        public void AskedTooOften_TheOldFiguresStand_AndItSaysSo() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            var passage = rig.Trade.Passages.To("stickney");
            passage.IsOld = true;
            var acts = TacSimDepartureActs.Of(rig.Hud, "stickney", "Stickney Yards", passage, isNextOfQuest: false);
            Assert.AreEqual((TacSimDepartureActs.Ready, true, (TacSimDepartureActs.InAMoment, TacSimKitLine.Tone.Reason)), (acts.Verdict, acts.Main.IsOn, acts.Why.Single()));
            rig.Page.Arrivals.Draw(passage, 0f, 642f);
            Assert.AreEqual(TacSimKitRows.OldAlpha, rig.Named("ArrivalsRows").GetComponent<CanvasGroup>().alpha);
        });

        // ---- The pick of the voyage -------------------------------------------------------------------------------------

        /// <summary>The line that the page would leave with. What is picked for it holds until another place is picked.</summary>
        private static string Leaves(DepartureRig rig) => rig.Trade.Passages.Command("+ship/undock", rig.Hud.SailTo);

        [Test]
        public void TheRouteStays_WhenItsOwnPlaceIsOpenedAgainOrAddedToThePlan() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            rig.Named($"{TacSimDepartureView.RouteName}_kirkwood_depot").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            rig.PickRow("+8h");
            const string Line = "+ship/undock stickney via=kirkwood_depot arrive=+8h";
            Assert.AreEqual(Line, Leaves(rig));
            // `Open the departure` of the solar chart comes this way.
            rig.Open();
            Assert.AreEqual(Line, Leaves(rig));
            rig.Press(TacSimDepartureActs.AddId);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney via=kirkwood_depot arrive=+8h" }, PassageFeed.Added(rig.Hud));
            rig.Hud.Sailing.Show(TacSimSailingPage.Departure);
            Assert.AreEqual(Line, Leaves(rig));
            rig.Open("ahuna");
            rig.Open();
            Assert.AreEqual("+ship/undock stickney", Leaves(rig), "it was for the other voyage");
        });

        [Test]
        public void TheOnlyPlaceKeepsItsPicks_ThoughNobodyPickedIt() => With(rig =>
        {
            var only = rig.Frame["destinations"].AsArray().Single(place => place.Str("venue") == "stickney").Clone();
            rig.Frame["destinations"] = JsonNode.NewArray();
            rig.Frame["destinations"].Add(only);
            rig.Ready();
            rig.Open(null);
            Assert.AreEqual(string.Empty, rig.Trade.SelectedDestinationPort);
            rig.PickRow("+8h");
            rig.Press(TacSimDepartureActs.AddId);
            Assert.AreEqual(("stickney", "+ship/undock stickney arrive=+8h"), (rig.Trade.SelectedDestinationPort, Leaves(rig)));
        });

        [Test]
        public void AnHourThatCannotBeRead_IsNotTheSoonestArrival() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            rig.PickRow(TacSimArrivalsTable.HourKey);
            Assert.AreEqual(TacSimKitState.Rest, rig.Act(TacSimDepartureActs.UndockId).State, "with an empty field the page says that it is the soonest");
            rig.Page.Arrivals.Type("7.30");
            DepartureRig.Moment();
            foreach (string id in new[] { TacSimDepartureActs.UndockId, TacSimDepartureActs.AddId })
            {
                Assert.AreEqual(TacSimKitState.Off, rig.Act(id).State, id);
                rig.Act(id).Button.onClick.Invoke();
            }
            Assert.AreEqual("Clear and undock\nType another hour.\nAdd to the plan", Foot(rig));
            Assert.AreEqual(TacSimHudController.NoHourTyped, rig.Hud.WhyNotAddDeparture("+ship/order depart stickney", "stickney"), "the charts say it too");
            Assert.IsNull(rig.Hud.WhyNotAddDeparture("+ship/order depart ahuna", "ahuna"));
            var fromGround = new List<string>();
            rig.Hud.GroundChart.OnCommandRequested += fromGround.Add;
            rig.Hud.GroundChart.SelectSite("stickney", string.Empty);
            rig.Hud.GroundChart.DispatchUndockToSite();
            Assert.AreEqual(((string)null, 0), (rig.Hud.UndockLine, fromGround.Count), "nor do the helm, the quick bar and the ground chart leave");
            Assert.AreEqual((0, 0), (rig.Sent.Count, rig.Hud.PlanDraft.Orders.Count));
            rig.Page.Arrivals.Type("07:30");
            rig.Hud.GroundChart.DispatchUndockToSite();
            Assert.AreEqual(Leaves(rig), rig.Hud.UndockLine);
            CollectionAssert.AreEqual(new[] { Leaves(rig) }, fromGround);
            Assert.AreNotEqual(TacSimKitState.Off, rig.Act(TacSimDepartureActs.AddId).State);
        });

        /// <summary>Behind another departure the server would take the next such hour after the filing, whenever the ship leaves.</summary>
        [Test]
        public void AnHourOfArrival_GoesOnlyWithTheNextDeparture() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            rig.PickRow(TacSimArrivalsTable.HourKey);
            rig.Page.Arrivals.Type("11:30");
            const string Order = "+ship/order depart stickney arrive=18:30";
            Assert.IsNull(rig.Hud.WhyNotAddDeparture(Order, "stickney"));
            rig.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "out", HullsFeed.Depart("stickney"), "ceres"), HullsFeed.Step(2, "back", HullsFeed.Depart("ceres"), "stickney"))));
            rig.Draw();
            var add = rig.Act(TacSimDepartureActs.AddId);
            Assert.AreEqual((TacSimKitState.Off, TacSimHudController.HourOfALaterOne), (add.State, add.Line));
            Assert.AreEqual((TacSimHudController.HourOfALaterOne, false), (rig.Hud.WhyNotAddDeparture(Order, "stickney"), rig.Hud.AddDeparture(Order, "stickney")), "from a chart");
            Assert.AreEqual(0, rig.Hud.PlanDraft.Orders.Count);
            Assert.IsNull(rig.Hud.WhyNotAddDeparture("+ship/order depart stickney arrive=+8h", "stickney"), "a span counts from when it leaves");
            rig.PickRow("+8h");
            Assert.AreEqual(TacSimKitState.Rest, rig.Act(TacSimDepartureActs.AddId).State);
        });

        /// <summary>The list of the places stays whole on the page when the window gets lower under it.</summary>
        [Test]
        public void TheOpenListOfPlacesFitsIntoALowerWindow() => With(rig =>
        {
            rig.Open();
            rig.Page.OpenPlaces();
            rig.Page.Draw(new Vector2(1066f, 150f));
            Assert.IsTrue(rig.Page.Places.IsOpen);
            Assert.LessOrEqual(-rig.Page.Places.Root.anchoredPosition.y + rig.Page.Places.Root.sizeDelta.y, 150f);
        });
    }
}
