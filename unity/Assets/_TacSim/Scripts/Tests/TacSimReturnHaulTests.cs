using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>Steps 7 and 8 of the guided tour: out to Stickney with metals, and home with a load (playtest of 2026-12-27).</summary>
    public sealed class TacSimReturnHaulTests
    {
        private const string Metals = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";
        private const string Return = "tacsim.quests.guided_onboarding/quest.guide_04_return_haul";
        private const string FirstReadings = "tacsim.quests.first_steps/quest.qureshi_first_readings";
        private const string Finish = "+quest/finish #331=metals";

        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private readonly List<string> _sent = new List<string>();

        private TacSimHudController Hud => _coord.Hud;
        private TacSimQuestJournal Journal => _coord.Hud.QuestJournal;
        private TacSimTradeAndShipState Trade => _coord.TradeState;

        [SetUp]
        public void Open()
        {
            TacSimSecondPress.DropWaiting();
            _sent.Clear();
            _root = new GameObject("ReturnHaul");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            _coord.OnCommandDispatched += _sent.Add;
        }

        [TearDown]
        public void Close()
        {
            TacSimSecondPress.DropWaiting();
            PlayerPrefs.InMemory = null;
            Object.DestroyImmediate(_root);
        }

        private static string Quest(string key, string category, string steps, string more = "") =>
            $@"{{""key"":""{key}"",""title"":""{key.Substring(key.LastIndexOf('.') + 1)}"",""category"":""{category}"",""giver_id"":""#331"",""turn_in_id"":""#331""{more},""checkpoints"":[{steps}]}}";

        private void HasQuests(string active = "", string available = "", string completed = "") => Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(
            JsonNode.Parse($@"{{""schema"":1,""active"":[{active}],""available"":[{available}],""completed"":[{completed}]}}")));

        /// <summary>The purchase is not recorded, which is so when the server did not add two of them up.</summary>
        private static string MetalsStep(string more = @",""next_room_entry"":""room.c07_exchange""") => Quest(Metals, "guided",
            @"{""id"":""buy_metals"",""title"":""Buy 60 tonnes of metals"",""room_entry"":""room.c07_exchange"",""checked"":false,""live_ready"":false,
               ""objective"":{""kind"":""market_purchase"",""market"":""ceres"",""commodity"":""metals"",""quantity"":60}},
              {""id"":""deliver_metals"",""title"":""Deliver 60 tonnes of metals"",""instructions"":""+ship/plan stickney"",""room_entry"":""room.p07_receiving"",""checked"":false,""live_ready"":false,
               ""objective"":{""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""metals"",""quantity"":60}}", more);

        /// <summary>The optional quest that the pilot had open: a survey, with its first room on the ship.</summary>
        private static string Survey => Quest(FirstReadings, "optional",
            @"{""id"":""scan"",""title"":""Complete an ordinary surface scan"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""survey"",""mode"":""scan""}}",
            @",""introduction"":""Fly to Ahuna Flank."",""next_step"":""Scan""");

        private static string Offer(string key, string category, string giver = "#331") =>
            $@"{{""key"":""{key}"",""title"":""A Return Load"",""category"":""{category}"",""giver_id"":""{giver}"",""giver_name"":""Jonas"",""accept_cmd"":""+quest/accept {giver}={key}"",""checkpoints"":[]}}";

        private static string Done(string key) => $@"{{""key"":""{key}"",""title"":""Done""}}";

        /// <param name="venue">Where the player stands ashore, or null aboard.</param>
        private void ShipAt(string port, int metals = 0, string voyage = "null", string berth = "docked", int tank = 20, string venue = null)
        {
            bool docked = berth is "docked" or "settled";
            Trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": {(venue == null ? "null" : $"\"{venue}\"")}, ""aboard_docked_port"": {(docked ? $"\"{port}\"" : "null")}, ""credits_minor"": 1000000,
                ""listings"": [{{ ""id"": 74, ""side"": ""ask"", ""good"": ""propellant"", ""available_qty"": 5000, ""unit_price_minor"": 6000, ""price_text"": ""60.00cr"", ""funded"": true }}],
                ""ship"": {{ ""hull_id"": ""#77"", ""unit"": ""tacsim.unit.dray_p"", ""docked"": {(docked ? "true" : "false")}, ""berth_state"": ""{berth}"", ""port"": {(docked ? $"\"{port}\"" : "null")}, ""voyage"": {voyage},
                    ""stowage"": {{ ""cargo_kg"": {metals * 1000}, ""cargo_limit_kg"": 86000, ""tank_kg"": {tank * 1000}, ""tank_limit_kg"": 80000, ""stores_days"": 100, ""stores_limit_days"": 120,
                        ""items"": [{(metals > 0 ? $@"{{ ""good"": ""metals"", ""label"": ""metal concentrate"", ""qty"": {metals}, ""movable_qty"": {metals}, ""unit"": ""t"", ""unit_mass_kg"": 1000 }}" : string.Empty)}] }} }} }}"));
        }

        private const string ToStickney = @"{ ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 1, ""eta_real_seconds"": 60 }";

        private List<string> Bar => Enumerable.Range(0, 9).Select(slot => Hud.GetQuickActionLabelForTests(slot)).Where(label => label.Length > 0).ToList();

        private Button Named(string label) => Hud.GetComponentsInChildren<Button>(true).First(button => button.GetComponentInChildren<Text>(true)?.text == label);

        // ---- The passage ----

        [TestCase("Stickney Yards", "stickney")]
        [TestCase("Isidis Concession", "isidis")]
        public void AfterADecouple_AutopilotAimsAtThePortThatSheWasBoundFor(string bound, string port)
        {
            Hud.SetActivePortHint("ceres");
            Trade.StandAboard("#77", docked: false, settledPad: false, port: string.Empty);
            ShipAt("", voyage: ToStickney.Replace("Stickney Yards", bound), berth: "free_flight");
            Hud.SetActivePortHint("ceres");
            _coord.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""mode"": ""free_flight"", ""hull_pct"": 100, ""delta_v_mps"": 500 }"));
            var asked = new List<string>();
            Hud.OnCommandSubmitted += asked.Add;
            Hud.UpdateHelmStatus(0f, "standard", _coord.SpaceStage);
            Hud.ClickHelmOpsButtonForTests("autopilot");
            CollectionAssert.AreEqual(new[] { $"+helm/autopilot {port}" }, asked);
        }

        /// <summary>The server's list says which acts ask again. The key and the button both go by it, as a departure does.</summary>
        [Test]
        public void TheKeyAndTheButtonOfADecouple_AskAsTheServersListSays()
        {
            _coord.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""mode"": ""passage"", ""hull_pct"": 100, ""delta_v_mps"": 500 }"));
            Hud.UpdateHelmStatus(0f, "standard", _coord.SpaceStage);
            foreach (var press in new System.Action[] { () => Hud.TryDispatchSpaceManeuverHotkey(KeyCode.U), () => Named("DECOUPLE").onClick.Invoke() })
            {
                TacSimSecondPress.DropWaiting();
                _sent.Clear();
                press();
                bool asks = TacSimServerAct.Of("+helm/decouple") != null;
                Assert.AreEqual(asks, TacSimSecondPress.Asks("+helm/decouple"));
                if (asks)
                {
                    CollectionAssert.IsEmpty(_sent);
                    press();
                }
                CollectionAssert.AreEqual(new[] { "+helm/decouple" }, _sent);
            }
        }

        // ---- At the port of sale ----

        [Test]
        public void DockedInTheHelmsSeat_TheWayOutIsOnTheBar()
        {
            Trade.StandAboard("#77", docked: false, settledPad: false, port: string.Empty);
            ShipAt("", 0, ToStickney, "under_way");
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            Assert.IsFalse(Bar.Exists(label => label.IndexOf("ashore", System.StringComparison.OrdinalIgnoreCase) >= 0), string.Join("|", Bar));
            // No quest asks for it.
            ShipAt("stickney", 0);
            Assert.IsTrue(Bar.Contains("Step ashore"), string.Join("|", Bar));
        }

        [TestCase(76)]
        [TestCase(20)]
        public void WhereTheGoodsAreSold_TheQuestLeadsOutOfTheShipToTheStepsOwnRoom(int aboard)
        {
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "stickney");
            ShipAt("stickney", aboard);
            HasQuests(MetalsStep());
            StringAssert.DoesNotContain("another port", Journal.TrackerDetailSnapshot);
            Assert.IsTrue(Journal.TryGetActiveShipTargetCompartment("stickney", out string deck));
            Assert.AreEqual("airlock", deck);
            Assert.IsTrue(Journal.TryGetMinimapObjective(out string room, out _, out _));
            Assert.AreEqual("room.p07_receiving", room);
            Assert.AreEqual("room.p07_receiving", Journal.ResolveObjectiveRoomEntry(Journal.GetTrackedActiveQuest()));
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            Assert.IsTrue(Bar.Contains("[Q] Step ashore"), string.Join("|", Bar));
        }

        [Test]
        public void WhereTheGoodsAreBought_TheyAreStillLoadedToSail()
        {
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "ceres");
            ShipAt("ceres", 76);
            HasQuests(MetalsStep());
            StringAssert.Contains("Metals 76 t aboard, the purchase is not recorded yet", Journal.TrackerDetailSnapshot);
            Assert.IsFalse(Journal.ShownCard.IsShipShort);
        }

        // ---- The next step of the tour ----

        [Test]
        public void AfterATurnIn_TheOfferOfTheNextStepComesBeforeAnOptionalQuest()
        {
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "stickney");
            ShipAt("stickney");
            Trade.StandAshore();
            HasQuests($"{MetalsStep()},{Survey}");
            Assert.AreEqual(Metals, Journal.TrackedQuestKey);
            HasQuests(Survey, Offer(Return, "guided"), Done(Metals));
            Assert.IsNull(Journal.GetTrackedActiveQuest());
            StringAssert.Contains("A Return Load", Journal.TrackerDetailSnapshot);
            Assert.AreEqual("Read the offer", Journal.TrackerActionLabelSnapshot);
            Assert.IsFalse(Journal.TryGetActiveDestinationPort(out _));
            Assert.IsFalse(Journal.NeedsSurfaceExpeditionBoarding());
            Hud.RefreshContextualQuickActions("room.p01_berth_gallery", isSeatedAtHelm: false);
            Assert.IsFalse(Bar.Exists(label => label.StartsWith("[Q]")), string.Join("|", Bar));
            Journal.TriggerTrackerQuickAction();
            Assert.AreEqual((true, Return), (Journal.IsQuestDialogOpen, Journal.DialogQuestKey), "it opens the terms, and accepts nothing");
            CollectionAssert.DoesNotContain(_sent, $"+quest/accept #331={Return}");
        }

        [Test]
        public void TheNextStepElsewhere_ComesBeforeAnOptionalQuestAndAnOptionalOffer()
        {
            Trade.StandAshore();
            HasQuests(Survey, Offer("a.pack/quest.other", "optional", "#9"), Done(Metals));
            Assert.IsTrue(Journal.TryGetNextGuidedOffer(out var next));
            StringAssert.StartsWith("Next step · ", Journal.PinnedCategory);
            string card = Journal.TrackerDetailSnapshot;
            StringAssert.Contains("1 offer here", card);
            Assert.Less(card.IndexOf("Speak to "), card.IndexOf("1 offer here"), card);
            Assert.IsTrue(Journal.TryGetMinimapObjective(out string room, out _, out _));
            Assert.AreEqual(next.GiverRoomEntry, room);
        }

        [Test]
        public void AQuestThatThePlayerPicks_StaysInTheTracker()
        {
            HasQuests(Survey, Offer(Return, "guided"), Done(Metals));
            Assert.AreEqual(FirstReadings, Journal.CycleTrackedQuest());
            HasQuests(Survey, Offer(Return, "guided"), Done(Metals));
            Assert.AreEqual(FirstReadings, Journal.GetTrackedActiveQuest().Key);
            StringAssert.Contains("1 offer here", Journal.TrackerDetailSnapshot);
            // And back to the tour.
            Assert.AreEqual(string.Empty, Journal.CycleTrackedQuest());
            Assert.IsNull(Journal.GetTrackedActiveQuest());
        }

        /// <summary>An optional quest that is done, beside the person who takes it.</summary>
        private static string Ready => Quest(FirstReadings, "optional", string.Empty,
            @",""turn_in_here"":true,""ready_to_finish"":true,""can_finish_now"":true,""finish_cmd"":""+quest/finish #331=readings""");

        [TestCase(true)]
        [TestCase(false)]
        public void AnOptionalQuestThatIsDone_CanBeTurnedInHereWhileTheTourWaits(bool offeredHere)
        {
            Trade.StandAshore();
            ShipAt("stickney", venue: "stickney");
            HasQuests(Ready, offeredHere ? Offer(Return, "guided") : string.Empty, Done(Metals));
            Assert.IsNull(Journal.GetTrackedActiveQuest());
            StringAssert.Contains("Ready to hand in\nqureshi_first_readings", Journal.TrackerDetailSnapshot);
            Hud.RefreshContextualQuickActions("room.p07_receiving", isSeatedAtHelm: false);
            Assert.IsTrue(Bar.Contains("[Q] Turn in: qureshi_first_readings"), string.Join("|", Bar));
            Hud.OpenTradeAndSailingModal("STICKNEY", openSailingTab: false);
            Assert.AreEqual("Turn in", Hud.ExchangeSailJumpLabelSnapshot);
        }

        [Test]
        public void WhileTheTourWaits_TheBoardAsksForNothingThatAnOptionalQuestBuys()
        {
            string fittings = Quest("tacsim.quests.first_steps/quest.dov_fittings", "optional",
                @"{""id"":""haul"",""title"":""Carry industrial parts"",""checked"":false,""live_ready"":false,
                   ""objective"":{""kind"":""trade"",""origin"":""stickney"",""destination"":""ceres"",""commodity"":""industrial_parts"",""quantity"":1}}");
            Trade.StandAshore();
            ShipAt("stickney");
            HasQuests(fittings, Offer(Return, "guided"), Done(Metals));
            Assert.IsFalse(Journal.TryGetActiveTradeNeed(out _));
            Hud.RefreshContextualQuickActions("room.p07_receiving", isSeatedAtHelm: false);
            Assert.IsTrue(Bar.Contains("Trade board"), string.Join("|", Bar));

            // The way to the tour's next person asks for no cargo.
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "ceres");
            ShipAt("ceres");
            HasQuests(fittings, completed: string.Join(",", new[] { "01_coop_enroll", "05_refit_prospector", "08_preflight", "06_surface_mining", "07_sell_mined_ore", "02_provisions_fuel", "03_metals_delivery" }
                .Select(step => Done($"tacsim.quests.guided_onboarding/quest.guide_{step}"))));
            Assert.IsTrue(Journal.TryGetSailingPreflightReadiness(Trade, out var readiness));
            Assert.IsFalse(readiness.CargoRequired);

            // Until the player picks that quest.
            Journal.CycleTrackedQuest();
            Assert.IsTrue(Journal.TryGetActiveTradeNeed(out _));
        }

        [Test]
        public void AQuestThatIsAcceptedFromAnyWindow_IsTheOneThatThePlayerPicked()
        {
            string offer = Offer(FirstReadings, "optional");
            HasQuests(available: offer, completed: Done(Metals));
            // As ACCEPT NOW of a person's window and of the palette send it.
            _coord.ExecutePlayerCommand($"+quest/accept #331={FirstReadings}");
            HasQuests(Survey, completed: Done(Metals));
            Assert.AreEqual(FirstReadings, Journal.GetTrackedActiveQuest()?.Key);
        }

        [Test]
        public void OnALandingPad_TheQuestThatBroughtHerThereIsTracked()
        {
            Trade.StandAboard("#77", docked: false, settledPad: true, port: "ahuna");
            HasQuests(Survey, completed: Done(Metals));
            Assert.AreEqual(FirstReadings, Journal.GetTrackedActiveQuest()?.Key);
        }

        [Test]
        public void TurnInOnTheTradeBoard_OpensTheNextOfferByItself()
        {
            Trade.StandAshore();
            ShipAt("stickney", venue: "stickney");
            HasQuests(MetalsStep($@",""turn_in_here"":true,""ready_to_finish"":true,""can_finish_now"":true,""finish_cmd"":""{Finish}""")
                .Replace(@"""checked"":false", @"""checked"":true"));
            Hud.OpenTradeAndSailingModal("STICKNEY", openSailingTab: false);
            Assert.AreEqual("Turn in", Hud.ExchangeSailJumpLabelSnapshot);
            Assert.IsTrue(Hud.TriggerExchangeQuestTurnIn());
            // The page of the quest has the closing words and hands it in.
            Assert.AreEqual((true, Metals), (Journal.IsQuestDialogOpen, Journal.DialogQuestKey));
            CollectionAssert.DoesNotContain(_sent, Finish);
            Time.unscaledTime += 0.6f;
            Assert.IsTrue(Journal.QuestPanel.Press("Complete quest"), Journal.QuestPanel.Words);
            CollectionAssert.Contains(_sent, Finish);
            HasQuests(available: Offer(Return, "guided"), completed: Done(Metals));
            Assert.IsTrue(Journal.IsQuestDialogOpen);
            Assert.AreEqual(Return, Journal.DialogQuestKey);
        }

        // ---- The fuel home ----

        [Test]
        public void TheTopUpBuysWhatTheBoughtFuelWeighsToo()
        {
            // She has 6 t. At her load now the voyage takes 58, and the 52 t weigh as well.
            PassageFeed.Need("ceres", 58, 10);
            ShipAt("stickney", 20, tank: 6);
            int old = Trade.FuelForVoyage(Trade.Passages.To("ceres")).Value;
            Assert.That(old, Is.InRange(64, 80));

            // A server that counts them says 64, and that is all.
            PassageFeed.NeedOnceFilled("ceres", 64);
            ShipAt("stickney", 20, tank: 6);
            var passage = Trade.Passages.To("ceres");
            Assert.AreEqual((64, false), (Trade.FuelForVoyage(passage).Value, passage.LeavesOutFuelToBuy));

            // With enough aboard nothing is added.
            ShipAt("stickney", 20, tank: 60);
            Assert.AreEqual(58, Trade.FuelForVoyage(Trade.Passages.To("ceres")));
        }

        /// <summary>Where no fuel is sold nothing is kept for maneuvers, so the need can be the burn of a server that counts the weight.</summary>
        [TestCase("0", 58, false)]
        [TestCase("null", 64, true)]
        public void AServerThatSaysWhatIsKept_CountsTheWeightItself(string kept, int atLeast, bool isOld)
        {
            var row = JsonNode.Parse($@"{{""passage"":{{""to"":{{""port_name"":""Ceres Freeport""}},""burn_t"":58,""tank_t"":6,""tank_needed_t"":58,""tank_short_t"":52,""maneuver_t"":{kept},""payload_kg"":26000,""home_leg"":null}}}}");
            var passage = TacSimPassage.Read(new PortSectionView(PortSectionState.Data, row, row, false, null, 0));
            ShipAt("stickney", 20, tank: 6);
            Assert.AreEqual(isOld, passage.LeavesOutFuelToBuy);
            Assert.That(Trade.FuelForVoyage(passage), isOld ? Is.GreaterThanOrEqualTo(atLeast) : Is.EqualTo(atLeast));
        }

        [Test]
        public void TheRouteBannerSellsEnoughInOneGo()
        {
            PassageFeed.ClearsOnlyFor("ceres");
            PassageFeed.Need("ceres", 58, 10);
            Trade.StandAshore();
            ShipAt("stickney", 20, tank: 6, venue: "stickney");
            int buys = Trade.FuelForVoyage(Trade.Passages.To("ceres")).Value - 6;
            Assert.Greater(buys, 57);
            Hud.OpenTradeAndSailingModal("STICKNEY", openSailingTab: false);
            Assert.IsFalse(Hud.IsExchangeRouteTopUpVisible, "nobody has picked a trip");
            Trade.PickTrip("ceres");
            StringAssert.StartsWith($"buys {buys} t of reaction mass for ", TacSimTradeTrip.Of(Hud).TopUp.Names);
        }

        // ---- The arrival ----

        [Test]
        public void AClientThatStartsAfterSheCameIn_HasTheArrivalCard_Once()
        {
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            // The player lay at the berth all along: nothing has arrived.
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "ceres");
            ShipAt("ceres");
            Assert.AreEqual(string.Empty, Trade.RecentArrivalPort);

            ShipAt("", 60, ToStickney, "under_way");
            Trade.ResetSessionState();
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "stickney");
            ShipAt("stickney", 60);
            Assert.AreEqual("Stickney Yards", Trade.RecentArrivalPort);

            Trade.ResetSessionState();
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "stickney");
            ShipAt("stickney", 60);
            Assert.AreEqual(string.Empty, Trade.RecentArrivalPort);
        }

        /// <summary>A filed order leaves some seconds later, and from a pad too. The client that closed at once has not seen it.</summary>
        [TestCase("ceres", "docked", "Stickney Yards")]
        [TestCase("ahuna", "settled", "Stickney Yards")]
        [TestCase("stickney", "docked", "")]
        public void AClientThatClosedBeforeAFiledOrderLeft_HasTheArrivalCard(string port, string berth, string card)
        {
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            Trade.StandAboard("#77", docked: berth == "docked", settledPad: berth == "settled", port: port);
            ShipAt(port, 60, berth: berth);
            Trade.ResetSessionState();
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "stickney");
            ShipAt("stickney", 60);
            Assert.AreEqual(card, Trade.RecentArrivalPort);
        }

        /// <summary>The first view of a login stands the player up, on whichever deck they were.</summary>
        [TestCase("bridge")]
        [TestCase("crew")]
        [TestCase("engineering")]
        public void AfterALogin_TheArrivalIsToldToAPilotOnFoot(string deck)
        {
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "ceres");
            ShipAt("ceres");
            _coord.ResetSessionState();
            _coord.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse($@"{{ ""id"": ""#201"", ""name"": ""{deck}"", ""ambient"": {{ ""tacsim"": {{ ""mode"": ""interior"",
                ""hull_id"": ""#77"", ""hull_name"": ""Phoenix"", ""unit"": ""tacsim.unit.dray_p"", ""class"": ""Dray"", ""room"": ""{deck}"", ""docked"": true, ""port"": ""stickney"" }} }} }}")));
            ShipAt("stickney");
            Assert.IsFalse(_coord.Player.IsSeatedAtHelm);
            var line = Hud.GetComponentsInChildren<Text>(true).Single(text => text.text == Hud.ActiveFocusSummarySnapshot);
            StringAssert.Contains("ARRIVED", line.text);
            Assert.IsTrue(line.supportRichText);
            StringAssert.Contains("Stickney Yards", Hud.ActiveFocusSummarySnapshot);
            int slot = Bar.IndexOf("Step ashore");
            Assert.GreaterOrEqual(slot, 0, string.Join("|", Bar));
            Assert.IsTrue(Hud.TriggerContextActionSlot(slot));
            Assert.AreEqual("+ship/leave", _sent.Last());
            StringAssert.DoesNotContain("ARRIVED", line.text);
            Assert.IsFalse(line.supportRichText);
        }

        [Test]
        public void WhoSteppedAshoreInAnotherClient_HasNoArrivalCardWhenTheyBoardAgain()
        {
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            Trade.StandAboard("#77", docked: false, settledPad: false, port: string.Empty);
            ShipAt("", 60, ToStickney, "under_way");
            Trade.ResetSessionState();
            Trade.StandAshore();
            Trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""stickney"", ""ship"": { ""hull_id"": ""#77"", ""docked"": true, ""berth_state"": ""docked"", ""port"": ""stickney"", ""voyage"": null } }"));
            Trade.StandAboard("#77", docked: true, settledPad: false, port: "stickney");
            ShipAt("stickney", 60);
            Assert.AreEqual(string.Empty, Trade.RecentArrivalPort);
        }
    }
}
