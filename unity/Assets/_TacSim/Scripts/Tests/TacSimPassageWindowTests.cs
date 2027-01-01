using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The windows that check a departure, against a recorded server (doc 53 unit CL.34).</summary>
    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void AWindowDrawsAgainWhenThePassageHasCome_AndWhenItHasChanged()
        {
            OpenClient();
            Follow();
            _coord.Hud.CharacterSheet.SetOpen(true);
            _coord.Hud.CharacterSheet.SelectTab(CharacterSheetTab.ShipCargo);
            Follow();
            Follow();
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            int needed = passage.Int("tank_needed_t");
            StringAssert.Contains($"[READY TO LEAVE] Fuel {passage.Int("tank_t")}/{needed} t", _coord.Hud.CharacterSheet.ShipOrdersSnapshot);

            HasEmptyTanks();
            _server.Frames[PortFeedStore.PassageFeed]["passage"]["can_depart"] = JsonNode.FromBool(false);
            _server.Change("port.trade/ship");
            Follow();
            StringAssert.Contains("[FUEL AND PROVISIONS SHORT] Fuel 0/50 t (50 t short)", _coord.Hud.CharacterSheet.ShipOrdersSnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheArrivalOfTheSailingDeskAsksForOnePassage_AndADepartureIsFiledWhole()
        {
            HasArrivals();
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            _server.AskedForPassages.Clear();
            _coord.Hud.TriggerSailingArrivalForTests();
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.passage {""to"":""ceres"",""arrive"":""+4h""}" }, _server.AskedForPassages);

            _coord.Hud.TriggerSailingQueueDepartForTests();
            Assert.AreEqual("+ship/order check depart ceres arrive=+4h", _sent.Single());
            _server.Frames["port.fleet"]["hulls"] = HullsFeed.With().Data;
            _server.Change("port.fleet/hulls");
            Follow();
            var answer = TacSimPlanDraftTests.AnswerTo(_sent[0], "ending");
            answer["orders"].AsArray()[0]["what"] = JsonNode.Parse(@"{ ""kind"": ""depart"", ""when"": ""now"", ""via"": null, ""throttle_permille"": null, ""arrive_after_utc_secs"": 14400, ""to"": { ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"" } }");
            _server.Panel(TacSimPlanDraft.Feed, "keyframe", answer);
            Follow(0);
            Assert.AreEqual(1, _sent.Count, "a departure waits for the second press");
            StringAssert.Contains("She leaves for Ceres Freeport by herself when it is due", PlanRows.Shown);
            StringAssert.Contains("\nCeres Freeport: 4.", PlanRows.Shown);
            PressPlan("Confirm Departure");
            Assert.AreEqual("+ship/order file rev=4 from=stickney depart ceres arrive=+4h", _sent.Last());
            Assert.IsNull(Trade.Passages.Arrive, "the next voyage begins with the soonest arrival");
            _coord.Hud.TriggerSailingArrivalForTests();
            Follow();

            // The bar at the helm and the hot bar send the voyage that the desk shows.
            int before = _sent.Count;
            _coord.ExecutePlayerCommand("action:undock_selected");
            Assert.AreEqual(before, _sent.Count);
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            string takes = $"Takes {passage.Int("burn_t")} of {passage.Int("tank_t")} t of fuel";
            StringAssert.Contains(takes, _coord.Hud.FloatingCallouts.LastShownText);
            string strip = _coord.Hud.GetComponentsInChildren<UnityEngine.RectTransform>(true).Single(rect => rect.name == TacSimWindowRoom.AnswerStrip)
                .GetComponentInChildren<UnityEngine.UI.Text>(true).text;
            StringAssert.Contains(takes, strip);
            StringAssert.Contains($"{passage.Int("maneuver_t")} t of fuel stays aboard for maneuvers.", strip);
            StringAssert.Contains("nobody can call her back", strip);
            _coord.ExecutePlayerCommand("action:undock_selected");
            Assert.AreEqual("+ship/undock ceres arrive=+4h", _sent.Last());

            string prefilled = null;
            var palette = _coord.Hud.CommandPalette;
            palette.OnPrefillCommandRequested += line => prefilled = line;
            palette.SetOpen(true);
            palette.SetQuery("sail ceres");
            StringAssert.Contains("Sail -> Ceres Freeport", palette.SelectedEntryTitle);
            palette.ExecuteSelected();
            Assert.AreEqual("+ship/plan ceres arrive=+4h", prefilled);
        }

        /// <summary>The choices of the sample of a coast, in the answer that the recorded server gives for any voyage.</summary>
        private void HasArrivals() =>
            _server.Frames[PortFeedStore.PassageFeed]["passage"]["arrivals"] = RecordedPortServer.Sample("port_passage_coast.json")["passage"]["arrivals"].Clone();

        [Test]
        public void TheSailingDeskShowsWhatEachArrivalTakes_AndTakesAnHourInThePlayersOwnTime()
        {
            HasArrivals();
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            var hud = _coord.Hud;
            Assert.IsTrue(hud.IsSailingArrivalShown);
            Assert.AreEqual("Arrive: Soonest", hud.SailingArrivalLabelSnapshot);
            StringAssert.Contains("* Soonest: 36 t, 4 d, there ", hud.SailingOutputSnapshot);
            StringAssert.Contains("8 h: 9 t, 8 d, there ", hud.SailingOutputSnapshot);
            StringAssert.Contains(" more saves ", hud.SailingOutputSnapshot);
            foreach (string label in new[] { "4 h", "6 h", "8 h", "10 h" })
            {
                hud.TriggerSailingArrivalForTests();
                Assert.AreEqual($"Arrive: {label}", hud.SailingArrivalLabelSnapshot, "the choices stay while the figures are asked for");
                StringAssert.Contains($"* {label}: ", hud.SailingOutputSnapshot);
                Assert.IsFalse(hud.IsSailingHourShown);
            }
            hud.TriggerSailingArrivalForTests();
            StringAssert.StartsWith("Arrive: 16 h", hud.SailingArrivalLabelSnapshot, "the one that fits what is aboard");
            hud.TriggerSailingArrivalForTests();
            Assert.AreEqual("Arrive: At an hour", hud.SailingArrivalLabelSnapshot);
            Assert.IsTrue(hud.IsSailingHourShown);
            Assert.AreEqual("+ship/undock ceres", Trade.Passages.Command("+ship/undock", "ceres"), "no hour is typed yet");
            TacSim.World.TacSimOwnTime.ZoneMinutesForTests = 60;
            hud.TypeSailingHourForTests("08:15");
            Follow();
            Assert.AreEqual("+ship/undock ceres arrive=07:15", Trade.Passages.Command("+ship/undock", "ceres"));
            Assert.IsTrue(hud.IsSailingHourShown);
            StringAssert.Contains("* At 08:15 (07:15 UTC)", hud.SailingOutputSnapshot);
            hud.TypeSailingHourForTests("08:");
            Assert.AreEqual("+ship/undock ceres", Trade.Passages.Command("+ship/undock", "ceres"));
            hud.TriggerSailingArrivalForTests();
            Assert.IsNull(Trade.Passages.Arrive);
            TacSim.World.TacSimOwnTime.ZoneMinutesForTests = 0;
        }

        /// <summary>The leg home from a mining site is held back, and only the server knows at which throttle both fit.</summary>
        [Test]
        public void AMiningSiteOffersTheThrottleThatFits_AndFullThrustAgain()
        {
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            var hud = _coord.Hud;
            Assert.IsFalse(hud.IsSailingThrottleShown);
            passage["throttle_that_fits"] = JsonNode.Parse(@"{ ""throttle_permille"": 520, ""burn_t"": 3, ""crew_days"": 1, ""total_ic_secs"": 5000 }");
            _server.Change("port.trade/ship");
            Follow();
            Follow();
            Assert.AreEqual("Throttle 520", hud.SailingThrottleLabelSnapshot);
            hud.TriggerSailingThrottleForTests();
            Assert.AreEqual("+ship/undock ceres throttle=520", Trade.Passages.Command("+ship/undock", "ceres"));
            passage["throttle_that_fits"] = JsonNode.Parse("null");
            Follow();
            _server.Change("port.trade/ship");
            Follow();
            Follow();
            Assert.AreEqual("Full Throttle (now 520)", hud.SailingThrottleLabelSnapshot);
            hud.TriggerSailingThrottleForTests();
            Assert.AreEqual("+ship/undock ceres", Trade.Passages.Command("+ship/undock", "ceres"));
        }

        [Test]
        public void APassageWithOneTimeHasNothingToChoose()
        {
            OpenTrade(TradeTerminalTab.Sailing);
            Trade.Passages.Arrive = "+8h";
            Follow();
            Follow();
            Assert.IsFalse(_coord.Hud.IsSailingArrivalShown);
            Assert.IsNull(Trade.Passages.Arrive);
            Assert.AreEqual("+ship/undock ceres", Trade.Passages.Command("+ship/undock", "ceres"));
        }

        /// <summary>The rig dialog has the button in two places: with the rig aboard, and with the rig still out.</summary>
        [TestCase("bay")]
        [TestCase("out")]
        public void TheRigDialogPlansTheReturnThatIsPickedOnTheSailingDesk(string rig)
        {
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            _coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""active"": [{
                ""key"": ""mine"", ""title"": ""Mine"",
                ""checkpoints"": [
                    { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true },
                    { ""id"": ""return_to_ceres"", ""title"": ""Return to Ceres Freeport (+ship/plan ceres)"", ""checked"": false }] }] }")));
            _coord.Hud.QuestJournal.ObserveRigStatus(JsonNode.Parse($@"{{""rig"":{{""slot"":1,""state"":""{rig}""}}}}"));
            OpenVehicleBay();
            Assert.AreEqual(rig == "out", _coord.Hud.DetailModalButton("Recover rig") != null);
            // The pick on the desk comes after the dialog opened.
            Trade.SelectedDestinationPort = "ceres";
            Trade.Passages.Arrive = "+8h";
            _sent.Clear();
            Assert.IsTrue(PressInPanel("Return to Ceres Freeport"));
            Assert.AreEqual("+ship/plan ceres arrive=+8h", _sent.Single());
        }

        /// <summary>The answer for an arrival that was looked at before is held, so none comes that would have the windows draw again.</summary>
        [Test]
        public void TheQuestSaysWhatTheDeskSays_WhenAnArrivalIsPickedWhoseAnswerIsHeld()
        {
            HasArrivals();
            OpenClient();
            Trade.SelectedDestinationPort = "isidis";
            _coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{ ""active"": [{
                ""key"": ""return_cargo"", ""title"": ""Return Cargo"",
                ""checkpoints"": [{ ""id"": ""return_to_isidis"", ""title"": ""Go to Isidis Concession (+ship/plan isidis)"", ""checked"": false }] }] }")));
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            void FuelShort(int tonnes)
            {
                passage["tank_short_t"] = JsonNode.FromLong(tonnes);
                passage["can_depart"] = JsonNode.FromBool(tonnes == 0);

            }
            void AllSay(string tag)
            {
                Follow();
                Follow();
                StringAssert.Contains(tag, _coord.Hud.SailingOutputSnapshot);
                StringAssert.Contains(tag, _coord.Hud.SailingQuestBannerText);
                Assert.AreEqual(tag == "[FUEL SHORT]", _coord.Hud.QuestJournal.ShownCard.IsShipShort, _coord.Hud.QuestJournal.TrackerDetailSnapshot);
                StringAssert.Contains("Isidis Concession", _coord.Hud.QuestJournal.ShownCard.Ship);
            }
            FuelShort(1);
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("STICKNEY", openSailingTab: true);
            Follow();
            AllSay("[FUEL SHORT]");
            FuelShort(0);
            _coord.Hud.TriggerSailingArrivalForTests();
            Assert.AreEqual("+4h", Trade.Passages.Arrive);
            AllSay("[READY TO LEAVE]");
            _server.AskedForPassages.Clear();
            Trade.Passages.Arrive = null;
            AllSay("[FUEL SHORT]");
            CollectionAssert.IsEmpty(_server.AskedForPassages);
        }

        [Test]
        public void ACaptainWhoWasRefusedAshore_ComesAboardAndCanLeave()
        {
            void Enter(string id)
            {
                _server.Deliver("room", $@"{{""id"":""{id}"",""name"":""Airlock"",""desc"":[],""exits"":[],""contents"":[],""ambient"":{{}}}}");
                _server.Pass(0);
            }
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            passage["can_depart"] = JsonNode.FromBool(false);
            passage["depart_blocked_text"] = JsonNode.FromString("You undock from aboard the Passenger Moth.");
            OpenClient();
            Enter("#40");
            Follow();
            Assert.IsNull(Trade.Passages.To("ceres").CanDepart);
            Follow();
            Assert.AreEqual(false, Trade.Passages.To("ceres").CanDepart);

            // Nothing in panel.changed tells that they came aboard.
            passage["can_depart"] = JsonNode.FromBool(true);
            Enter("#41");
            Follow();
            Assert.AreEqual(true, Trade.Passages.To("ceres").CanDepart);
        }

        [Test]
        public void ADepartureOfTheLegBuilderKeepsItsArrivalUntilTheSecondPress()
        {
            _server.Frames["port.fleet"]["hulls"] = HullsFeed.With().Data;
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            var hud = _coord.Hud;
            foreach (var (arrive, sends) in new[] { ("+8h", "+ship/order depart ceres arrive=+8h"), ("07:10", "+ship/order depart ceres arrive=07:10") })
            {
                hud.SetSailingDepartLegForTests("ceres", arrive: arrive);
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                CollectionAssert.IsEmpty(_sent, "a departure waits for the second press");
                Follow();
                Assert.AreEqual(sends, hud.SailingLegPreviewCommandSnapshot);
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                Assert.AreEqual(sends, _sent.Single());
                Assert.AreEqual("+ship/order depart ceres", hud.SailingLegPreviewCommandSnapshot, "the next departure begins with the soonest arrival");
                _sent.Clear();
            }
        }

        [Test]
        public void ALaterLegCanBeFiledBackToThePortWhereSheLies()
        {
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            var hud = _coord.Hud;
            // Without a departure on the plan the builder has only the ports that she can clear for.
            hud.ReadHulls(HullsFeed.With());
            hud.SetSailingDepartLegForTests("stickney");
            Assert.AreEqual("+ship/order depart ceres", hud.SailingLegPreviewCommandSnapshot);
            hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "", HullsFeed.Depart("ceres"), "stickney"))));
            hud.SetSailingDepartLegForTests("");
            for (int i = 0; i < 20 && !hud.SailingLegPreviewCommandSnapshot.EndsWith("depart stickney"); i++)
                hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => Label(button)?.StartsWith("To: ") == true).onClick.Invoke();
            Assert.AreEqual("+ship/order depart stickney", hud.SailingLegPreviewCommandSnapshot);
        }
    }
}
