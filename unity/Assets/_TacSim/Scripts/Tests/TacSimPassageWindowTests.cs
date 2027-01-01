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
            Trade.PickTrip("isidis");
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
            OpenTrade(TacSimSailingPage.Departure);
            Trade.PickTrip("isidis");
            Follow();
            Follow();
            _server.AskedForPassages.Clear();
            _coord.Hud.TriggerSailingArrivalForTests();
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.passage {""to"":""isidis"",""arrive"":""+4h""}" }, _server.AskedForPassages);

            _server.Frames["port.fleet"]["hulls"] = HullsFeed.With().Data;
            _server.Change("port.fleet/hulls");
            Follow();
            _coord.Hud.TriggerSailingQueueDepartForTests();
            CollectionAssert.IsEmpty(_sent, "it stands under To file, and nothing is asked");
            PressPlan(TacSimPlanFoot.CheckId);
            Assert.AreEqual("+ship/order check depart isidis arrive=+4h", _sent.Single());
            Follow();
            var answer = TacSimPlanDraftTests.AnswerTo(_sent[0], "ending");
            answer["orders"].AsArray()[0]["what"] = JsonNode.Parse(@"{ ""kind"": ""depart"", ""when"": ""now"", ""via"": null, ""throttle_permille"": null, ""arrive_after_utc_secs"": 14400, ""to"": { ""venue"": ""isidis"", ""port_name"": ""Isidis Concession"" } }");
            _server.Panel(TacSimPlanDraft.Feed, "keyframe", answer);
            Follow(0);
            Assert.AreEqual(1, _sent.Count, "nothing is filed by itself");
            StringAssert.Contains("The ship leaves for Isidis Concession by itself when it is due", PlanPageWords);
            StringAssert.Contains("At the load now: 4 h", PlanPageWords);
            PressPlan(TacSimPlanFoot.FileId);
            Assert.AreEqual("+ship/order file rev=4 from=stickney depart isidis arrive=+4h", _sent.Last());
            Assert.IsNull(Trade.Passages.Arrive, "the next voyage begins with the soonest arrival");
            _coord.Hud.Sailing.Show(TacSimSailingPage.Departure);
            _coord.Hud.TriggerSailingArrivalForTests();
            Follow();

            // The clearance from anywhere is for the voyage that the desk shows.
            int before = _sent.Count;
            _coord.ExecutePlayerCommand(Trade.Passages.Command("+ship/undock", "isidis"));
            Assert.AreEqual(before, _sent.Count);
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            string takes = $"Takes {passage.Int("burn_t")} of {passage.Int("tank_t")} t of fuel";
            StringAssert.Contains(takes, _coord.Hud.FloatingCallouts.LastShownText);
            string strip = _coord.Hud.GetComponentsInChildren<UnityEngine.RectTransform>(true).Single(rect => rect.name == TacSimWindowRoom.AnswerStrip)
                .GetComponentInChildren<UnityEngine.UI.Text>(true).text;
            StringAssert.Contains(takes, strip);
            StringAssert.Contains($"{passage.Int("maneuver_t")} t of fuel stays aboard for maneuvers.", strip);
            StringAssert.Contains("nobody can call her back", strip);
            _coord.ExecutePlayerCommand(Trade.Passages.Command("+ship/undock", "isidis"));
            Assert.AreEqual("+ship/undock isidis arrive=+4h", _sent.Last());

            string prefilled = null;
            var palette = _coord.Hud.CommandPalette;
            palette.OnPrefillCommandRequested += line => prefilled = line;
            palette.SetOpen(true);
            palette.SetQuery("sail isidis");
            StringAssert.Contains("Sail -> Isidis Concession", palette.SelectedEntryTitle);
            palette.ExecuteSelected();
            Assert.AreEqual("+ship/plan isidis arrive=+4h", prefilled);
        }

        /// <summary>The choices of the sample of a coast, in the answer that the recorded server gives for any voyage.</summary>
        private void HasArrivals() =>
            _server.Frames[PortFeedStore.PassageFeed]["passage"]["arrivals"] = RecordedPortServer.Sample("port_passage_coast.json")["passage"]["arrivals"].Clone();

        [Test]
        public void TheSailingDeskShowsWhatEachArrivalTakes_AndTakesAnHourInThePlayersOwnTime()
        {
            HasArrivals();
            OpenTrade(TacSimSailingPage.Departure);
            Trade.PickTrip("isidis");
            Follow();
            Follow();
            var hud = _coord.Hud;
            Assert.IsTrue(hud.IsSailingArrivalShown);
            var table = hud.Departure.Arrivals.Table;
            string Row(int at) => table.Shown[at];
            bool IsField() => table.PartOf(TacSimArrivalsTable.HourKey) is { } part && part.Root.gameObject.activeSelf;
            StringAssert.StartsWith("Soonest | ", Row(0));
            StringAssert.EndsWith(" | 36 t | 4 | 32 t | 13%", Row(0));
            StringAssert.EndsWith(" | 9 t | 8 | 5 t | 92%", Row(3));
            StringAssert.Contains(" more saves ", hud.SailingOutputSnapshot);
            foreach (string arrive in new[] { "+4h", "+6h", "+8h", "+10h", "+966m" })
            {
                hud.TriggerSailingArrivalForTests();
                Assert.AreEqual(arrive, Trade.Passages.Arrive);
                Assert.AreEqual(7, table.Shown.Count, "the choices stay while the figures are asked for");
                StringAssert.EndsWith(" | 36 t | 4 | 32 t | 13%", Row(0));
                Assert.IsFalse(IsField());
            }
            StringAssert.StartsWith("On the fuel aboard | ", Row(5));
            hud.TriggerSailingArrivalForTests();
            Assert.IsTrue(IsField());
            Assert.AreEqual("+ship/undock isidis", Trade.Passages.Command("+ship/undock", "isidis"), "no hour is typed yet");
            TacSim.World.TacSimOwnTime.ZoneMinutesForTests = 60;
            hud.TypeSailingHourForTests("08:15");
            Follow();
            Assert.AreEqual("+ship/undock isidis arrive=07:15 go", Trade.Passages.Command("+ship/undock", "isidis"));
            Assert.IsTrue(IsField());
            StringAssert.StartsWith("At an hour | (07:15 UTC)", Row(6));
            hud.TypeSailingHourForTests("08:");
            Assert.AreEqual("+ship/undock isidis", Trade.Passages.Command("+ship/undock", "isidis"));
            hud.TriggerSailingArrivalForTests();
            Assert.IsNull(Trade.Passages.Arrive);
            TacSim.World.TacSimOwnTime.ZoneMinutesForTests = 0;
        }

        /// <summary>The leg home from a mining site is held back, and only the server knows at which throttle both fit.</summary>
        [Test]
        public void AMiningSiteOffersTheThrottleThatFits_AndFullThrustAgain()
        {
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            _server.Frames[PortFeedStore.PassageFeed]["destinations"].AsArray().First(row => row.Str("venue") == "isidis")["is_site"] = JsonNode.FromBool(true);
            OpenTrade(TacSimSailingPage.Departure);
            Trade.PickTrip("isidis");
            Follow();
            Follow();
            var hud = _coord.Hud;
            Assert.IsFalse(hud.IsSailingThrottleShown);
            passage["throttle_that_fits"] = JsonNode.Parse(@"{ ""throttle_permille"": 520, ""burn_t"": 3, ""crew_days"": 1, ""total_ic_secs"": 5000 }");
            _server.Change("port.trade/ship");
            Follow();
            Follow();
            Assert.AreEqual("Use throttle 520", hud.SailingThrottleLabelSnapshot);
            Time.unscaledTime += 1f;
            Assert.IsTrue(hud.TriggerSailingThrottleForTests());
            Assert.AreEqual("+ship/undock isidis throttle=520", Trade.Passages.Command("+ship/undock", "isidis"));
            passage["throttle_that_fits"] = JsonNode.Parse("null");
            Follow();
            _server.Change("port.trade/ship");
            Follow();
            Follow();
            Assert.AreEqual("Full thrust again", hud.SailingThrottleLabelSnapshot);
            Time.unscaledTime += 1f;
            Assert.IsTrue(hud.TriggerSailingThrottleForTests());
            Assert.AreEqual("+ship/undock isidis", Trade.Passages.Command("+ship/undock", "isidis"));
        }

        [Test]
        public void APassageWithOneTimeHasNothingToChoose()
        {
            OpenTrade(TacSimSailingPage.Departure);
            Trade.PickTrip("isidis");
            Trade.Passages.Arrive = "+8h";
            Follow();
            Follow();
            _coord.Hud.Sailing.Follow();
            Assert.IsFalse(_coord.Hud.IsSailingArrivalShown);
            Assert.IsNull(Trade.Passages.Arrive);
            Assert.AreEqual("+ship/undock isidis", Trade.Passages.Command("+ship/undock", "isidis"));
        }

        /// <summary>The rig dialog has the button in two places: with the rig aboard, and with the rig still out.</summary>
        [TestCase("bay")]
        [TestCase("out")]
        public void TheRigDialogPlansTheReturnThatIsPickedOnTheSailingDesk(string rig)
        {
            OpenTrade(TacSimSailingPage.Departure);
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
                StringAssert.Contains(tag == "[FUEL SHORT]" ? "1 t short" : "Ready to leave", _coord.Hud.SailingOutputSnapshot);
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
    }
}
