using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>What a card of the solar chart offers: the departure, the supplies, the ground and the rig, their second press, and the reasons of the server.</summary>
    [TestFixture]
    internal sealed class TacSimChartActsTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _sent = new List<string>(), _bought = new List<string>(), _asked = new List<string>();

        private TacSimSolarSystemMap Map => _hud.SolarMap;
        private string Card => Map.Places.Card.Shown;
        private string Says(string id) => Map.ButtonOf(id)?.Says;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ChartActs");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _hud.ShowLoginOverlay(false);
            _trade = ChartRig.AtCeres(_hud);
            foreach (var list in new[] { _sent, _bought, _asked }) list.Clear();
            Map.OnCommandRequested += _sent.Add;
            Map.OnTurnaroundCommandsRequested += lines => _bought.AddRange(lines);
            // Without a server the surveys are always out.
            Map.Surveys.Ask = _ => true;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            TacSimRecoverRig.Slot = null;
            UnityEngine.Object.DestroyImmediate(_root);
        }

        // ---- What the server says ---------------------------------------------------------------------------

        /// <summary>The ship at Ceres, with so much in its tank and its locker, and with fuel and provisions for sale unless told otherwise.</summary>
        private void Ship(int tank, int stores, bool aboard = false, string sold = "propellant,provisions", long credits = 2_500_000, string port = "ceres_port", string state = "docked")
        {
            var frame = Frame(TacSimSpreadsTests.Ship(port, EmptyHold.Replace(@"""tank_kg"":60000", $@"""tank_kg"":{tank * 1000}").Replace(@"""stores_days"":40", $@"""stores_days"":{stores}"), state), venue: aboard ? null : "ceres", credits: credits,
                aboardAt: aboard && state == "docked" ? "ceres" : null);
            foreach (string good in aboard ? Array.Empty<string>() : sold.Split(','))
                if (good.Length > 0)
                    frame["listings"].Add(JsonNode.Parse($@"{{""id"":{(good == "propellant" ? 65 : 66)},""side"":""ask"",""good"":""{good}"",""good_label"":""{good}"",""available_qty"":5000,""unit_price_minor"":{(good == "propellant" ? 4000 : 1000)}}}"));
            if (aboard) _trade.StandAboard("#99", state == "docked", state == "settled", port);
            _trade.ApplyPortTradeFeed(frame);
        }

        /// <summary>The recorded answer for a passage, changed here and there. Every question for one is written down.</summary>
        private void Answers(string file, string change = null, params string[] clears) => TacSimPassages.AnswersForTests = (_, query) =>
        {
            var frame = RecordedPortServer.Sample($"{file}.json");
            if (clears.Length > 0)
            {
                var ports = JsonNode.NewArray();
                foreach (string venue in clears) ports.Add(JsonNode.Parse($@"{{""venue"":""{venue}"",""port_name"":""{TacSimReference.PortName(venue)}"",""is_site"":false,""via_options"":[]}}"));
                frame["destinations"] = ports;
            }
            if (!query.ContainsKey("to")) frame["passage"] = JsonNode.Null;
            else
            {
                _asked.Add(query.ToJson());
                if (change != null) frame["passage"].MergeObjectDelta(JsonNode.Parse(change));
            }
            frame["params"] = query;
            return frame;
        };

        private void Show(string pick)
        {
            Map.SetOpen(true);
            Map.ApplyChartFrame(TacSimChartPlacesTests.Own());
            Map.Pick(one => one.PickPort(pick));
        }

        private static TacSimKitLine.Tone[] Tones(TacSimSolarSystemMap map) => map.Places.Acts.Why.Select(line => line.Tone).ToArray();
        private static string[] Reasons(TacSimSolarSystemMap map) => map.Places.Acts.Why.Select(line => line.Plain).ToArray();

        // ---- The reasons ------------------------------------------------------------------------------------

        [Test]
        public void AshoreTheServerSaysOneThing_AndItIsNoFault()
        {
            Answers("port_passage_site");
            Ship(0, 0);
            Show("ahuna");
            CollectionAssert.AreEqual(new[] { "You undock from aboard the Dry Heron." }, Reasons(Map));
            CollectionAssert.AreEqual(new[] { TacSimKitLine.Tone.Reason }, Tones(Map));
            StringAssert.Contains("\nFuel 0 of 3 t · 3 t short\nout 1 t | held back for home 1 t | also counted 1 t | in the tank 0 t\nProvisions 0 of 2 crew-days · 2 short Hold 0/100 t\n1 of them held back for the way home\n", Card);
            // The need has the 1 t for maneuvers in it, as in the terminal: 3 t at 40 cr, and 2 crew-days at 10 cr.
            Assert.AreEqual("Top up 140 cr", Says(TacSimChartActs.SuppliesId));
            Assert.IsTrue(Map.ButtonOf(TacSimChartActs.SuppliesId).Button.interactable);
        }

        [Test]
        public void AboardBothLinesOfTheServerStandWhole_AndTheWayToTheMarketLeadsAshore()
        {
            Answers("port_passage_coast");
            Ship(5, 60, aboard: true);
            Show("stickney");
            CollectionAssert.AreEqual(new[]
            {
                "To be at Stickney Yards by 08:06 UTC today takes 9 t and 1 t kept for maneuvers; the tank holds 5 t. Buy 5 t of reaction mass. Nothing was burned.",
                "Arrival: fuel=4 fits what is aboard: there in 16.0 IC days, about 16:12 UTC today, on 4 t and 17 crew-days.",
            }, Reasons(Map));
            CollectionAssert.AreEqual(new[] { TacSimKitLine.Tone.Refused, TacSimKitLine.Tone.Refused }, Tones(Map));
            foreach (string line in Reasons(Map)) StringAssert.Contains(line, Card);
            Assert.AreEqual("Step ashore to restock", Says(TacSimChartActs.AshoreId));
            Assert.IsNull(Map.ButtonOf(TacSimChartActs.SuppliesId));
            ChartRig.Press(Map, TacSimChartActs.AshoreId);
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, _sent);
            Assert.IsFalse(Map.IsOpen, "a character walks nowhere while a window is open");
        }

        [Test]
        public void AFullTankThatIsTooSmallHasNothingToBuy()
        {
            Answers("port_passage_site", @"{""tank_t"":80,""tank_needed_t"":108,""tank_short_t"":28,""stores_crew_days"":120,""stores_needed_crew_days"":14,""stores_short_crew_days"":0,""burn_t"":68,""home_leg"":{""burn_t"":40,""crew_days"":9}}");
            Ship(80, 120);
            Show("rheasilvia");
            StringAssert.Contains("\nFuel 80 of 108 t · 28 t short\nout 68 t | held back for home 40 t | in the tank 80 t\n", Card);
            Assert.IsNull(Map.Places.Acts.Supplies);
            CollectionAssert.AreEqual(new[] { "Open the departure", "Queue depart", "Ground chart" }, Map.Places.Acts.Left.Concat(Map.Places.Acts.Right).Select(act => act.Label));
            // With provisions short as well there is something to buy.
            Answers("port_passage_site", @"{""tank_t"":80,""tank_needed_t"":108,""tank_short_t"":28,""stores_crew_days"":10,""stores_needed_crew_days"":14,""stores_short_crew_days"":4}");
            Ship(80, 10);
            Map.AskToDraw();
            Assert.AreEqual("Top up 40 cr", Says(TacSimChartActs.SuppliesId));
        }

        [Test]
        public void ATankThatGetsFullSaysWhatIsStillMissing()
        {
            Answers("port_passage_site", @"{""tank_t"":50,""tank_needed_t"":108,""tank_short_t"":58,""stores_crew_days"":120,""stores_needed_crew_days"":14,""stores_short_crew_days"":0,""burn_t"":68,""home_leg"":{""burn_t"":40,""crew_days"":9}}");
            Ship(50, 120);
            Show("rheasilvia");
            Assert.AreEqual("Top up 1,200 cr", Says(TacSimChartActs.SuppliesId));
            ChartRig.Press(Map, TacSimChartActs.SuppliesId);
            StringAssert.Contains("Press again to send: buys 30 t of reaction mass for 1,200 cr. The tank is full then, and 28 t are still missing.", Card);
            CollectionAssert.IsEmpty(_bought);
            // Without the money for a full tank the sentence would not be true.
            TacSimSecondPress.DropWaiting();
            Ship(50, 120, credits: 10_000);
            Assert.AreEqual("Top up 80 cr", Says(TacSimChartActs.SuppliesId));
            Assert.AreEqual(string.Empty, Map.Places.Acts.Then(Map.Places.Acts.Supplies));
        }

        // ---- The supplies -----------------------------------------------------------------------------------

        [Test]
        public void TheTopUpHasTheSumOfTheTerminal_AndGoesOnce()
        {
            PassageFeed.Need("stickney", 50, 5);
            PassageFeed.NeedOnceFilled("stickney", 51);
            Ship(5, 2);
            Show("stickney");
            _trade.PickTrip("stickney");
            var trip = TacSimTradeTrip.Of(_hud);
            Assert.AreEqual((TacSimTradeTrip.ActId, trip.TopUp.Price, trip.TopUp.Command), (trip.TopUp.Id, Map.Places.Acts.Supplies.Price, Map.Places.Acts.Supplies.Command));
            ChartRig.Press(Map, TacSimChartActs.SuppliesId);
            StringAssert.Contains($"Press again to send: buys 46 t of reaction mass and 3 crew-days of provisions for {trip.TopUp.Price}", Card);
            ChartRig.Press(Map, TacSimChartActs.SuppliesId);
            CollectionAssert.AreEqual(new[] { "+market/buy #65=46 go max=184000", "+market/buy #66=3 go max=3000" }, _bought);
            Assert.AreEqual("Sent", Says(TacSimChartActs.SuppliesId));
            Assert.IsFalse(Map.TriggerInlineTurnaroundFix());
            Assert.AreEqual(2, _bought.Count);
        }

        [Test]
        public void WhatIsNotForSaleHereLeadsToTheExchange_AndWhatCannotBePaidSaysSo()
        {
            PassageFeed.Need("stickney", 50, 5);
            Ship(5, 60, sold: "");
            Show("stickney");
            Assert.AreEqual("Open the Exchange", Says(TacSimChartActs.ExchangeId));
            bool opened = false;
            Map.OnOpenExchangeRequested += () => opened = true;
            ChartRig.Press(Map, TacSimChartActs.ExchangeId);
            Assert.IsTrue(opened && !Map.IsOpen);

            Ship(5, 60, credits: 0);
            Map.SetOpen(true);
            StringAssert.StartsWith("Top up ", Says(TacSimChartActs.SuppliesId));
            Assert.IsFalse(Map.ButtonOf(TacSimChartActs.SuppliesId).Button.interactable);
            StringAssert.Contains("\nShort ", Card);
            // With the ship at another port the goods would go to a locker.
            Ship(5, 60, port: "stickney_port");
            Assert.IsNull(Map.Places.Acts.Supplies);
        }

        [Test]
        public void AfterThePurchaseNoOtherActComesInThePlaceOfTheTopUp()
        {
            PassageFeed.Need("stickney", 50, 5);
            Ship(5, 60);
            Show("stickney");
            StringAssert.StartsWith("Top up ", Says(TacSimChartActs.SuppliesId));
            // The hold is told first, and the passage is still the one from before it.
            Answers("port_passage_coast", @"{""tank_t"":5,""tank_needed_t"":50,""tank_short_t"":45,""stores_crew_days"":60,""stores_needed_crew_days"":5,""stores_short_crew_days"":0}");
            Ship(51, 60);
            Map.AskToDraw();
            Assert.IsTrue(Map.Places.Acts.Passage.IsShort);
            Assert.IsNull(Map.Places.Acts.Supplies);
            Assert.IsNull(Map.ButtonOf(TacSimChartActs.ExchangeId));
        }

        [TestCase(1, "1 t is")]
        [TestCase(28, "28 t are")]
        [TestCase(1200, "1,200 t are")]
        public void OneTonneIsOne(int tonnes, string says) => Assert.AreEqual(says, TacSimChartWords.TonnesAre(tonnes));

        /// <summary>At the smallest window, with two reasons of two lines each and an arrival that the player picked.</summary>
        [Test]
        public void TheWholeLaunchWindowIsInSight_AlsoForAPickedArrival()
        {
            // A letter is 8 wide here, so 50 of them go on a line. With a full tank and locker no third button needs a second row, as in the game with one.
            string reason = "A sample of a reason of the server that takes two lines of the card and no more.";
            Answers("port_passage_coast", $@"{{""can_depart"":false,""depart_blocked_text"":""{reason}\nArrival: {reason}""}}");
            Ship(80, 120, aboard: true);
            _trade.PickTrip("stickney");
            _trade.SelectedDestinationPort = "stickney";
            _trade.Passages.Arrive = "+8h";
            Show("stickney");
            Assert.AreEqual((482f, 657f), (Map.Chart.RightWidth, Map.Chart.RightHeight));
            Assert.AreEqual(2, Reasons(Map).Length);
            var card = Map.Places.Card.Frame;
            var slowest = card.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Single(text => text.text == "SLOWEST").rectTransform;
            Assert.LessOrEqual(-slowest.offsetMin.y, card.MiddleRoom);
            StringAssert.Contains("\nSlowest today\nFuel and provisions for the arrival picked under Departure: 8 h after leaving.\n", Card);
        }

        [Test]
        public void NothingShort_NoSupplyAct()
        {
            PassageFeed.Need("stickney", 50, 5);
            Ship(60, 40);
            Show("stickney");
            Assert.IsNull(Map.Places.Acts.Supplies);
            StringAssert.DoesNotContain(" 0 cr", Card);
        }

        // ---- The departure ----------------------------------------------------------------------------------

        [Test]
        public void TheSecondPressSendsTheLineThatIsPickedOnTheDesk_ByteForByte()
        {
            _trade.PickTrip("stickney");
            _trade.SelectedDestinationPort = "stickney";
            _trade.Passages.Arrive = "+8h";
            Show("stickney");
            StringAssert.Contains("\nFuel and provisions for the arrival picked under Departure: 8 h after leaving.\n", Card);
            Assert.AreEqual("Queue depart", Says(TacSimChartActs.DepartId));
            ChartRig.Press(Map, TacSimChartActs.DepartId);
            Assert.AreEqual("Confirm", Says(TacSimChartActs.DepartId));
            CollectionAssert.IsEmpty(_sent);
            ChartRig.Press(Map, TacSimChartActs.DepartId);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney arrive=+8h" }, _sent);
        }

        [TestCase("+776m", null, 1000, "Fuel and provisions for the arrival picked under Departure: 12 h 56 min after leaving.")]
        [TestCase("+45m", null, 1000, "Fuel and provisions for the arrival picked under Departure: 45 min after leaving.")]
        [TestCase("07:10", null, 1000, "Fuel and provisions for the arrival picked under Departure: 07:10 UTC.")]
        [TestCase(null, "kirkwood_depot", 1000, "Fuel and provisions as picked under Departure: by Kirkwood Depot.")]
        [TestCase("+8h", "kirkwood_depot", 500, "Fuel and provisions for the arrival picked under Departure: 8 h after leaving, by Kirkwood Depot, at throttle 500 of 1000.")]
        public void WhatIsPickedOnTheDeskIsSaid(string arrive, string via, int throttle, string says)
        {
            _trade.PickTrip("stickney");
            _trade.SelectedDestinationPort = "stickney";
            (_trade.Passages.Arrive, _trade.PreferredVia, _trade.Passages.Throttle) = (arrive, via, throttle);
            Assert.AreEqual(says, TacSimChartActs.PickedWords(_trade, "stickney"));
            Assert.AreEqual(string.Empty, TacSimChartActs.PickedWords(_trade, "luna"));
        }

        [Test]
        public void TheDeedSaysWhenItLeaves_AndTheFiguresThatMoveDropNoFirstPress()
        {
            PassageFeed.Need("stickney", 31, 6, 266_400);
            Ship(60, 60, aboard: true);
            Show("stickney");
            string Deed() => Map.Places.Acts.Depart.Names;
            void Plan(PortSectionView plan)
            {
                _hud.ReadHulls(plan);
                Map.Places.Follow();
            }
            const string files = "puts a departure for Stickney Yards on the sailing plan. ";
            Assert.AreEqual(files + "It leaves by itself when its turn comes.", Deed(), "nobody has said what is on the plan");
            Plan(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "buy", HullsFeed.Buy("metals", 5)))));
            Assert.AreEqual(files + "It leaves by itself when its turn comes.", Deed());
            Plan(HullsFeed.With(HullsFeed.Plan("paused", 0, HullsFeed.Step(1, "buy", HullsFeed.Buy("metals", 5)))));
            Assert.AreEqual(files + "The plan stands still, and it leaves only after Resume.", Deed());
            Plan(HullsFeed.With());
            Assert.AreEqual("leaves for Stickney Yards at once", Deed());
            Ship(5, 60, aboard: true);
            Assert.AreEqual(files + "It waits until the ship can leave.", Deed());

            Ship(60, 60, aboard: true);
            ChartRig.Press(Map, TacSimChartActs.DepartId);
            StringAssert.Contains("Press again to send: leaves for Stickney Yards at once. 3 h 05 min (3.1 game days), there about ", Card);
            StringAssert.Contains(" Takes 31 of 60 t of fuel and 6 of 60 crew-days.", Card);
            // The sky goes on: the flight takes longer and burns more.
            PassageFeed.Need("stickney", 32, 6, 270_000);
            Map.AskToDraw();
            StringAssert.Contains("at once. 3 h 08 min (3.1 game days), there about ", Card);
            StringAssert.Contains(" Takes 32 of 60 t of fuel ", Card);
            Assert.AreEqual("Confirm", Says(TacSimChartActs.DepartId), "the first press holds");
            ChartRig.Press(Map, TacSimChartActs.DepartId);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, _sent);
        }

        [TestCase(1, " Takes 31 of 60 t of fuel and 6 of 60 crew-days. 1 t of fuel stays aboard for maneuvers.")]
        [TestCase(0, " Takes 31 of 60 t of fuel and 6 of 60 crew-days.")]
        public void TheFlightSaysWhatStaysAboardForManeuvers_AndNothingOfItFromAPad(int kept, string says)
        {
            var passage = new TacSimPassage { IcSecs = 266_400, BurnT = 31, TankT = 60, CrewDays = 6, StoresDays = 60, ManeuverT = kept };
            StringAssert.EndsWith(says, TacSimChartActs.Flight(passage));
        }

        [Test]
        public void WhileNobodyHasSaidWhetherTheShipCanGo_TheDeedDoesNotSayThatItWaits()
        {
            const string files = "puts a departure for Stickney Yards on the sailing plan. ";
            _hud.ReadHulls(HullsFeed.With());
            Answers("port_passage_coast", @"{""can_depart"":null,""depart_blocked_text"":null}");
            Ship(60, 60, aboard: true);
            Show("stickney");
            Assert.AreEqual(files + "It leaves at once if the ship can.", Map.Places.Acts.Depart.Names);
            Assert.IsTrue(Map.IsDepartButtonInteractable);
            // An answer that never came is the same: a ready ship goes on the next tick.
            TacSimPassages.AnswersForTests = null;
            Show("luna");
            StringAssert.EndsWith("It leaves at once if the ship can.", Map.Places.Acts.Depart.Names);
            Answers("port_passage_coast", @"{""can_depart"":false}");
            Show("stickney");
            Assert.AreEqual(files + "It waits until the ship can leave.", Map.Places.Acts.Depart.Names);
        }

        [Test]
        public void AnOrderThatTheServerWouldRefuseIsOff_WithItsWholeLineOverTheButton()
        {
            const string aboard = "You file the Starling's sailing plan aboard her, or in the port where she is docked.";
            Show("stickney");
            Assert.IsTrue(Map.IsDepartButtonInteractable, "nobody has read the plan, and the server answers the order itself");
            void Plan(PortSectionView plan)
            {
                _hud.ReadHulls(plan);
                Map.Places.Follow();
            }
            var refused = HullsFeed.With();
            refused.Data["rows"].AsArray()[0].MergeObjectDelta(JsonNode.Parse($@"{{""can_order"":false,""order_blocked_text"":""{aboard}""}}"));
            Plan(refused);
            Assert.AreEqual(("Queue depart", false), (Says(TacSimChartActs.DepartId), Map.IsDepartButtonInteractable));
            StringAssert.Contains($"\n{aboard}\nOpen the departure\nQueue depart", Card);
            Map.DispatchQueueDepart();
            Map.DispatchQueueDepart();
            CollectionAssert.IsEmpty(_sent);
            // A plan with no room for one more.
            Plan(HullsFeed.With(HullsFeed.Plan("running", 0, Enumerable.Range(1, 16).Select(i => HullsFeed.Step(i, "buy", HullsFeed.Buy("metals", 5))).ToArray())));
            StringAssert.Contains("\nThe sailing plan has room for 0 more, and this needs 1.\n", Card);
            Assert.IsFalse(Map.IsDepartButtonInteractable);
            // What the server did not say is no refusal.
            var unsaid = HullsFeed.With();
            unsaid.Data["rows"].AsArray()[0].AsObject().Remove("can_order");
            Plan(unsaid);
            Assert.IsTrue(Map.IsDepartButtonInteractable);
            Plan(HullsFeed.With());
            Assert.AreEqual((true, "leaves for Stickney Yards at once"), (Map.IsDepartButtonInteractable, Map.Places.Acts.Depart.Names));
        }

        [Test]
        public void AShipThatStoppedAtNoPortHasNoPassageToAskFor()
        {
            Answers("port_passage_coast");
            Ship(60, 60, aboard: true, port: null, state: "elsewhere");
            Show("stickney");
            CollectionAssert.AreEqual(new[] { TacSimChartActs.StartsAtABerth }, Reasons(Map));
            Assert.AreEqual("Not at a berth", Map.DepartButtonLabelSnapshot);
            CollectionAssert.IsEmpty(_asked);
        }

        [Test]
        public void WhyNoDepartureCanBeFiledStandsOnItsButton()
        {
            Show("stickney");
            Assert.AreEqual("Queue depart", Map.DepartButtonLabelSnapshot);
            void Voyage(string status, string port, string state)
            {
                var frame = Frame(TacSimSpreadsTests.Ship(port, state: state), venue: null);
                if (port == null) frame["ship"]["berth_state"] = JsonNode.FromString(state);
                if (status != null) frame["ship"]["voyage"] = JsonNode.Parse($@"{{""status"":""{status}"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}}");
                _trade.ApplyPortTradeFeed(frame);
                Map.Pick(pick => pick.PickPort("stickney"));
            }
            Voyage("departing", "ceres_port", "docked");
            Assert.AreEqual("Cleared to leave", Map.DepartButtonLabelSnapshot);
            StringAssert.EndsWith("\nCleared to leave\nOpen the plan", Card);
            Voyage("under_way", null, "under_way");
            Assert.AreEqual("Under way", Map.DepartButtonLabelSnapshot);
            _asked.Clear();
            Voyage(null, null, "free_flight");
            Assert.AreEqual("Not at a berth", Map.DepartButtonLabelSnapshot);
            CollectionAssert.AreEqual(new[] { TacSimChartActs.StartsAtABerth }, Reasons(Map));
            Assert.IsNull(Map.ButtonOf(TacSimChartActs.DepartureId), "the tab would open on another port");
            string opened = null;
            Map.OnOpenSailingPlanRequested += venue => opened = venue;
            ChartRig.Wait();
            Map.Places.Card.Frame.LinkOf("Open the plan").onClick.Invoke();
            Assert.AreEqual(string.Empty, opened);
            // Without a ship there is nothing to do but look at the ground.
            var none = Frame("null");
            _trade.ApplyPortTradeFeed(none);
            Map.SetOpen(true);
            Assert.AreEqual("No ship", Map.DepartButtonLabelSnapshot);
            Assert.IsNull(Map.ButtonOf(TacSimChartActs.DepartId));
            Map.Pick(pick => pick.PickPort("ahuna"));
            StringAssert.EndsWith("\nGround chart", Card);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void OnlyThePassageOfThePickIsAskedFor_AndNeverOneThatTheShipCannotClearFor()
        {
            Answers("port_passage_site", null, "stickney");
            Show("stickney");
            CollectionAssert.AreEqual(new[] { @"{""to"":""stickney""}" }, _asked.Distinct());
            _asked.Clear();
            // To the server `titan` would be a belt.
            foreach (string port in new[] { "luna", "titan", "ahuna" }) Map.Pick(pick => pick.PickPort(port));
            Map.SelectBody("juno");
            CollectionAssert.IsEmpty(_asked);
            Map.Pick(pick => pick.PickPort("luna"));
            CollectionAssert.AreEqual(new[] { TacSimChartActs.NoPassage }, Reasons(Map));
            Assert.AreEqual("No route from here", Map.DepartButtonLabelSnapshot);
            Assert.IsNull(Map.ButtonOf(TacSimChartActs.DepartureId));
        }

        [Test]
        public void WhileNobodyHasSaidWhereTheShipCanGoTheChartSaysThatItAsked()
        {
            // A client without a server and without an answer.
            TacSimPassages.AnswersForTests = null;
            Show("stickney");
            CollectionAssert.AreEqual(new[] { TacSimChartActs.Asked }, Reasons(Map));
            Assert.IsNull(Map.Places.Acts.Passage, "a port that the ship cannot clear for could be a belt");
            Assert.AreEqual(TacSimKitState.Unknown, Map.ButtonOf(TacSimChartActs.DepartureId).State);
            // The order can be filed all the same: the server answers it.
            Assert.IsTrue(Map.IsDepartButtonInteractable);
            StringAssert.Contains("\nFuel 60 of 51 t\n", Card, "the chart has the flight at the load now");
        }

        [Test]
        public void OpenTheDepartureTakesThePlaceAlong()
        {
            Show("luna");
            string opened = null;
            Map.OnOpenSailingPlanRequested += venue => opened = venue;
            ChartRig.Press(Map, TacSimChartActs.DepartureId);
            Assert.AreEqual("luna", opened);
            Assert.IsFalse(Map.IsOpen);
        }

        // ---- On a pad ---------------------------------------------------------------------------------------

        [Test]
        public void OnAPadTheRigComesHomeFirst_AndTheButtonsStandAsOnTheBoard()
        {
            Answers("port_passage_site", @"{""can_depart"":false,""depart_blocked_text"":""Rig 1 is out."",""to"":{""venue"":""ceres"",""port_name"":""Ceres Freeport""}}", "ceres");
            Ship(22, 96, aboard: true, port: "ahuna_port", state: "settled");
            // The room of the ship says where it stands, and nobody steps ashore there to buy what is short.
            _trade.StandAboard("#99", false, true, "ahuna_port");
            Map.SetOpen(true);
            Map.ApplyChartFrame(TacSimChartPlacesTests.Own(TacSimChartPlacesTests.FromAhuna));
            var acts = Map.Places.Acts;
            Assert.AreEqual(("Open the departure", "Queue depart"), (acts.Left[0].Label, acts.Left[1].Label), "no rig is out");
            Assert.IsTrue(acts.Passage.IsShort);
            Assert.IsNull(acts.Supplies);
            _hud.ReadHulls(HullsFeed.With());
            // With a rig out nobody plans the flight, so the answer does not say whether the ship can go.
            Answers("port_passage_site", @"{""can_depart"":null,""plan_blocked_text"":""Rig 1 is out."",""to"":{""venue"":""ceres"",""port_name"":""Ceres Freeport""}}", "ceres");
            TacSimRecoverRig.Slot = 1;
            Map.Places.Follow();
            acts = Map.Places.Acts;
            CollectionAssert.AreEqual(new[] { "Recover rig 1" }, acts.Left.Select(act => act.Label));
            CollectionAssert.AreEqual(new[] { "Open the departure", "Queue depart" }, acts.Right.Select(act => act.Label));
            Assert.AreEqual("puts a departure for Ceres Freeport on the sailing plan. It waits until the ship can leave.", acts.Depart.Names, "the server takes the order while a rig is out, and lets it wait");
            CollectionAssert.AreEqual(new[] { "Rig 1 is out." }, Reasons(Map));
            Assert.IsNull(acts.Supplies);
            ChartRig.Press(Map, TacSimChartActs.RigId);
            CollectionAssert.AreEqual(new[] { "+tv/1 recover go" }, _sent);
            Assert.IsFalse(Map.IsOpen);
        }

        // ---- In the whole client ----------------------------------------------------------------------------

        [Test]
        public void TheClientAsksOnce_AndNotAgainBeforeTheLineGoesOut()
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "chart-port"));
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in ScreenPictures.All.First(one => one.Id == "chart-port").Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            stage.Server.Commands.Clear();
            ScreenStage.AMoment();
            stage.PressNamed(TacSimChartActs.DepartId);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            stage.PressNamed(TacSimChartActs.DepartId);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, stage.Server.Commands);
        }
    }
}
