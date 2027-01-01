using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What shows a player the next step of their quest, from the playtest of 2026-12-25, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Stock = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";
        private const string Papers = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
        private const string NextTable = "tacsim.quests.first_steps/quest.ma_connections";
        private const string Orders = "port.finance/my_orders";
        private const string InviteNadia = "Invite Nadia Okafor-Sato aboard";

        private TacSimQuestJournal Journal => _coord.Hud.QuestJournal;

        private void HasQuests(params string[] active) => Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(
            JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{string.Join(",", active)}]}}")));

        private static string QuestOf(string key, string checkpoint, string more = "") =>
            $@"{{""key"":""{key}"",""title"":""A quest""{more},""checkpoints"":[{checkpoint}]}}";

        /// <summary>The number is not the one of the game's content, which may change.</summary>
        private static string Fuel(int tonnes, string more = "") => QuestOf(Stock,
            $@"{{""id"":""buy_propellant"",""title"":""Buy at least {tonnes} tonnes of propellant at Ceres Exchange Hall"",""instructions"":""Go to the Exchange Hall."",""checked"":false,""live_ready"":false}}",
            @",""introduction"":""A Dray needs fuel for the Ceres-to-Stickney crossing."",""next_step"":""Buy the propellant""" + more);

        private void HasFuel(int tonnes)
        {
            Section("port.trade", "ship")["stowage"]["tank_kg"] = JsonNode.FromLong(tonnes * 1000);
            _server.Change("port.trade/ship");
            Follow();
        }

        private TacSim.World.MarketListingRow FuelAsk => Trade.Listings.Single(row => !row.IsWantedBid && row.GoodCode == "propellant");

        private string FuelRow => SaleRig.Row(_coord.Hud, FuelAsk.ListingId);

        [Test]
        public void SignOnHasTheQuestColorWhileTheQuestAsksForIt()
        {
            Section(Finance, "coop_offer")["can_enroll"] = JsonNode.FromBool(true);
            _server.Frames[Finance]["coop"] = JsonNode.Null;
            OpenClient();
            (TacSimKitKind, TacSimPanelAccent, string) Look()
            {
                _coord.ExecutePlayerCommand("ui:open_coop_enrol");
                Follow();
                var head = _coord.Hud.CoopPanel.Page.Head;
                return (_coord.Hud.CoopDesk.Card.SignOn.Kind, head.Accent, head.Kicker);
            }
            Assert.AreEqual((TacSimKitKind.Normal, TacSimPanelAccent.Cyan, "Co-op desk"), Look());
            HasQuests(QuestOf(Papers, @"{""id"":""enroll_coop"",""title"":""Enroll"",""instructions"":""+coop/enroll <ship name>"",""checked"":false,""live_ready"":false}"));
            Assert.AreEqual((TacSimKitKind.Quest, TacSimPanelAccent.Amber, "A quest"), Look());
        }

        [Test]
        public void ARowOfTheQuestOffersWhatIsStillMissing_AndTheOthersDoNot()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            HasQuests(Fuel(66));
            HasFuel(0);
            _coord.Hud.SelectCustomTradeQuantity(30);
            ulong fuel = FuelAsk.ListingId, other = Trade.Listings.First(row => row.GoodCode == "carbon_ore").ListingId;
            StringAssert.StartsWith("reaction mass | 40 cr a tonne | 5,000 t | for the quest: 66 t to buy · Occator Water & Propellant · ", FuelRow);
            StringAssert.EndsWith(" | Buy 66 2,640 cr", FuelRow);
            Assert.AreEqual((66, 30), (_coord.Hud.GetListingEffectiveQuantityForTests(fuel), _coord.Hud.GetListingEffectiveQuantityForTests(other)));

            HasFuel(30);
            StringAssert.Contains("for the quest: 36 t to buy · Occator Water & Propellant · you hold 30 t · ", FuelRow);
            StringAssert.Contains("Buy 36 ", FuelRow);
            // A step goes from there, and the player's own number stays.
            _coord.Hud.StepListingQuantityForTests(fuel, -1);
            StringAssert.Contains("Buy 35 ", FuelRow);
            HasFuel(31);
            StringAssert.Contains("Buy 35 ", FuelRow);

            Assert.IsTrue(_coord.Hud.ApplyQuestTradeQuantity());
            Assert.AreEqual(35, Trade.SelectedTradeQuantity);
            HasFuel(40);
            StringAssert.Contains("Set the lot to 26", string.Join("\n", _coord.Hud.GetComponentsInChildren<Text>(true).Select(t => t.text)));

            // No more than there is room for.
            HasQuests(Fuel(95));
            StringAssert.Contains("for the quest: 55 t to buy · ", FuelRow);
            StringAssert.Contains("Buy 40 ", FuelRow);
            // All of it is aboard, so nothing in the row is about the quest any more.
            HasQuests(Fuel(40));
            StringAssert.DoesNotContain("for the quest", FuelRow);
            Assert.AreEqual(0, _coord.Hud.HighlightedQuestListingCount);
        }

        [Test]
        public void AQuantityThatThePlayerPressesWins_UntilTheNextNeedOrTheQuestsOwnButton()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            HasQuests(Fuel(66));
            StringAssert.Contains("Buy 66 ", FuelRow);
            PressQuantity("25");
            StringAssert.Contains("Buy 25 ", FuelRow);
            Assert.AreEqual(25, _coord.Hud.GetListingEffectiveQuantityForTests(FuelAsk.ListingId));
            HasFuel(10);
            StringAssert.Contains("Buy 25 ", FuelRow);
            Assert.IsTrue(_coord.Hud.ApplyQuestTradeQuantity());
            StringAssert.Contains("Buy 56 ", FuelRow);
            HasFuel(20);
            StringAssert.Contains("Buy 46 ", FuelRow);

            PressQuantity("5");
            StringAssert.Contains("Buy 5 ", FuelRow);
            HasQuests(Fuel(67));
            StringAssert.Contains("Buy 47 ", FuelRow);

            HasMetalsAndABid(40);
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            HasQuests(QuestOf(Stock, @"{""id"":""sell_metals"",""title"":""Sell at least 1 tonne of metals"",""checked"":false,""live_ready"":false}"));
            Assert.AreEqual("Sell 1 +500 cr", Reads(901).Says);
            PressQuantity("25");
            Assert.AreEqual("Sell 25 +12,500 cr", Reads(901).Says);
            Assert.AreEqual(25, _coord.Hud.GetListingEffectiveQuantityForTests(901));
        }

        [Test]
        public void ADeliveryThatIsPartlySoldOffersTheRestOfTheHold()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            HasMetalsAndABid(50);
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            HasQuests(QuestOf(Stock, @"{""id"":""deliver_metals"",""title"":""Buy 60 tonnes of metals and deliver them to Stickney Yards"",""checked"":false,""live_ready"":false}"));
            Assert.AreEqual("Sell 50 +25,000 cr", Reads(901).Says);
            Assert.AreEqual(50, _coord.Hud.GetListingEffectiveQuantityForTests(901));
            StringAssert.Contains("sell 60 t of metal concentrate here · 50 of 60 t aboard", _coord.Hud.ExchangeQuestBannerText);
            Assert.IsTrue(_coord.Hud.ApplyQuestTradeQuantity());
            Assert.AreEqual("Sell 50 +25,000 cr", Reads(901).Says);
        }

        private void PressQuantity(string label) => Card("ExchangeLot_" + label).GetComponent<Button>().onClick.Invoke();

        /// <summary>The board buys metals and sells none.</summary>
        private void HasMetalsAndABid(int aboard)
        {
            var rows = Section("port.trade", "listings").AsArray();
            var bid = rows.Find(row => row.Str("side") == "bid").Clone();
            bid["id"] = JsonNode.FromLong(901);
            bid["good"] = JsonNode.FromString("metals");
            bid["good_label"] = JsonNode.FromString("metal concentrate");
            bid["available_qty"] = JsonNode.FromLong(500);
            rows.RemoveAll(row => row.Str("good") == "metals");
            rows.Add(bid);
            var lot = Section("port.trade", "ship")["stowage"]["items"].AsArray()[0];
            lot["qty"] = lot["movable_qty"] = JsonNode.FromLong(aboard);
            _server.Change("port.trade/listings");
            _server.Change("port.trade/ship");
            Follow();
        }

        [TestCase("propellant", 53, "Buy 40 ")]
        [TestCase("propellant", 75, "Buy 45 ")]
        [TestCase("provisions", 53, "Buy 40 ")]
        [TestCase("provisions", 75, "Buy 45 ")]
        public void TheTalkWindowOffersAllThatTheQuestStillMisses(string good, int routeNeeds, string offer)
        {
            HasEmptyTanks();
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            passage[good == "propellant" ? "tank_needed_t" : "stores_needed_crew_days"] = JsonNode.FromLong(routeNeeds);
            OpenClient();
            Follow();
            Section("port.trade", "ship")["stowage"]["stores_days"] = JsonNode.FromLong(30);
            HasFuel(30);
            HasQuests(QuestOf(Stock, $@"{{""id"":""buy_{good}"",""title"":""Buy at least 70 {good}"",""checked"":false,""live_ready"":false}}"));
            Trade.PickTrip("isidis");
            Trade.Passages.Bound(null);
            Follow();
            Trade.Passages.To(Trade.Passages.Bound(null));
            Follow();
            var voyage = Trade.Passages.To(Trade.Passages.Bound(null));
            Assert.AreEqual(routeNeeds, good == "propellant" ? voyage.TankNeededT : voyage.StoresNeededDays);
            // Rosalind sells the reaction mass, and Dov the provisions.
            bool isFuel = good == "propellant";
            var keeper = new GameObject("Keeper").AddComponent<TacSim.World.WorldInteractable>();
            keeper.transform.SetParent(_root.transform, false);
            keeper.kind = TacSim.World.InteractableKind.NpcActor;
            keeper.actorId = isFuel ? "#326" : "#317";
            keeper.commandOrKey = isFuel ? "Rosalind Qureshi-Mbeki" : "Dov Akintola";
            typeof(TacSimGameCoordinator).GetMethod("OpenNpcConversationModal", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(_coord, new object[] { keeper });
            Assert.IsTrue(TalkButtons.Any(label => label.StartsWith(offer)), string.Join("\n", TalkButtons));
        }

        [Test]
        public void GoodsWhosePaymentIsOpenAreNotStowedYet()
        {
            OpenClient();
            HasQuests(Fuel(66));
            var order = BookFeed.Order(12, "paid", 66, "reaction mass", 264_000);
            order["good"] = JsonNode.FromString("propellant");
            Rows("my_orders", order);
            Follow();
            HasFuel(66);
            Journal.OpenQuestDialogByKey(Journal.LatestPanel.Active[0].Key);
            StringAssert.Contains("Paid, settling...", Journal.DialogBodySnapshot);

            order["state"] = JsonNode.FromString("settled");
            Rows("my_orders", order);
            _server.Change(Orders);
            Follow();
            StringAssert.Contains("aboard, not recorded yet", Journal.DialogBodySnapshot);
            StringAssert.Contains("aboard, the purchase is not recorded yet", Journal.TrackerDetailSnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheNextStepStandsAboveTheLinesOfTheShip()
        {
            OpenClient();
            Follow();
            HasQuests(QuestOf(Stock, @"{""id"":""deliver_metals"",""title"":""Buy 60 tonnes of metals and deliver them to Stickney Yards"",""instructions"":""+ship/plan stickney"",""checked"":false,""live_ready"":false}",
                @",""next_step"":""Buy the metals"""));
            string card = Journal.TrackerDetailSnapshot;
            int next = card.IndexOf("Next Buy the metals"), missing = card.IndexOf("Metals 3 of 60 t aboard");
            Assert.Greater(next, 0, card);
            Assert.Greater(missing, next, card);
            Assert.IsTrue(Journal.ShownCard.IsShipShort);
            Assert.AreEqual(1, card.Split('\n').Count(line => line.IndexOf("metals 3", System.StringComparison.OrdinalIgnoreCase) >= 0), "one line of the ship, and no second one that says the same");
        }

        [Test]
        public void AQuestThatNeedsNoFlightHasNoLineOfAVoyage()
        {
            OpenClient();
            Follow();
            foreach (string quest in new[] { Fuel(66), QuestOf(NextTable, @"{""id"":""meet_nadia"",""title"":""Meet Nadia"",""instructions"":""Find her in the Slack Line."",""checked"":false,""live_ready"":false}",
                @",""introduction"":""She is arranging a trip to Stickney.""") })
            {
                HasQuests(quest);
                Assert.IsFalse(Journal.TryGetActiveDestinationPort(out _));
                Assert.IsFalse(Journal.TryGetQuestPreflightReadinessSummary(Journal.GetTrackedActiveQuest(), out _, out _));
                StringAssert.DoesNotContain("Stickney Yards", Journal.TrackerDetailSnapshot);
            }

            // All is recorded, and the person who takes it in is in another room of this port or of another one.
            HasQuests(Done("room.c05_registry"));
            Assert.IsFalse(Journal.TryGetQuestPreflightReadinessSummary(Journal.GetTrackedActiveQuest(), out _, out _));
            HasQuests(Done("room.p07_receiving"));
            Assert.IsTrue(Journal.TryGetActiveDestinationPort(out var home));
            Assert.AreEqual("stickney", home.PortId);
        }

        private static string Done(string room) => QuestOf(Stock, @"{""id"":""buy_propellant"",""title"":""Buy 5 tonnes of propellant"",""checked"":true,""live_ready"":true}",
            $@",""ready_to_finish"":true,""turn_in_here"":false,""can_finish_now"":false,""next_room_entry"":""{room}""");

        [Test]
        public void AboardInThePortWhereAFinishedQuestIsTakenIn_TheClientSaysArrivedAndNothingOfAVoyage()
        {
            OpenTrade(TacSimSailingPage.Departure);
            var trade = _server.Frames["port.trade"];
            trade["venue"] = trade["port_name"] = JsonNode.Null;
            trade["aboard_docked_port"] = JsonNode.FromString("Ceres Freeport");
            _server.Change("port.trade/ship");
            Follow();
            // The other quest has a voyage still to make. The one that is followed comes first.
            HasQuests(Done("room.c10_slack_line"), QuestOf(NextTable,
                @"{""id"":""go"",""title"":""Go to Stickney"",""instructions"":""+ship/plan stickney"",""checked"":false,""live_ready"":false}"));
            var hud = _coord.Hud;
            StringAssert.Contains("[QUEST ARRIVED] At CERES FREEPORT", hud.Overlays.OrbitalQuestBannerSnapshot);
            Assert.AreEqual((true, "LEAVE SHIP"), (hud.Overlays.IsOrbitalQuestStripVisible, hud.Overlays.OrbitalQuestButtonLabel));
            StringAssert.Contains("[QUEST ARRIVED] DOCKED AT CERES FREEPORT", hud.SailingQuestBannerText);
            Assert.AreEqual((true, "STEP ASHORE"), (hud.IsSailingQuestBannerVisible, hud.SailingQuestActionLabelSnapshot));
            Assert.IsFalse(Journal.TryGetQuestPreflightReadinessSummary(Journal.GetTrackedActiveQuest(), out _, out _));
            StringAssert.DoesNotContain("Fuel", Journal.TrackerDetailSnapshot);
        }

        [Test]
        public void AStepThatIsMetBesideThePersonWhoTakesTheQuestIsRecorded_AndToTurnItInStaysAPress()
        {
            OpenClient();
            const string check = "+quest/check #325=" + NextTable, finish = "+quest/finish #325=" + NextTable;
            string Meets(bool recorded) => QuestOf(NextTable,
                $@"{{""id"":""meet_nadia"",""title"":""Meet Nadia"",""checked"":{(recorded ? "true" : "false")},""live_ready"":true}}",
                $@",""turn_in_id"":""#325"",""turn_in_here"":true,""check_cmd"":""{check}"",""finish_cmd"":""{finish}"",""can_check_now"":{(recorded ? "false" : "true")},""can_finish_now"":{(recorded ? "true" : "false")},""ready_to_finish"":{(recorded ? "true" : "false")}");
            HasQuests(Meets(false));
            HasQuests(Meets(false));
            CollectionAssert.AreEqual(new[] { check }, _sent);
            HasQuests(Meets(true));
            CollectionAssert.AreEqual(new[] { check }, _sent);
        }

        // ---- A booked passenger ----------------------------------------------------------------------------

        private void BooksNadia(string phase, bool reserved, string blocked)
        {
            var row = Sample("port_fleet.json")["passengers"]["rows"].AsArray()[0].Clone();
            row["npc_id"] = JsonNode.FromString("#805");
            row["npc_name"] = JsonNode.FromString("Nadia Okafor-Sato");
            row["phase"] = JsonNode.FromString(phase);
            row["fare_reserved"] = JsonNode.FromBool(reserved);
            row["can_board"] = JsonNode.FromBool(blocked == null);
            row["board_blocked_text"] = blocked == null ? JsonNode.Null : JsonNode.FromString(blocked);
            _server.Frames["port.fleet"]["passengers"] = BookFeed.List(row);
            _server.Change("port.fleet/passengers");
            Follow();
        }

        private void MarksNadia(bool wantsPassage) => Journal.ApplyMarks("#110", MushProtocol.ParseQuestMarkers(JsonNode.Parse(wantsPassage
            ? @"[{""npc_id"":""#805"",""npc_name"":""Nadia Okafor-Sato"",""marker"":""passenger"",""title"":""Seeking paid passage"",""command"":""+passage/offer #805""}]" : "[]")));

        /// <summary>The acts of the open talk without its topics.</summary>
        private string[] TalkButtons => _coord.Hud.Talks.Panel.ActsPane.Column.Labeled().Select(one => one.Label)
            .Concat(_coord.Hud.Talks.Panel.FootPane.Column.Labeled().Select(one => one.Label).Where(label => label == "Ask for a fare")).ToArray();

        [Test]
        public void AfterTheFare_TheTalkWindowInvitesThePassengerAboard()
        {
            OpenClient();
            _server.Frames["port.fleet"]["passengers"] = BookFeed.List();
            HasQuests();
            MarksNadia(true);
            var hud = _coord.Hud;
            int pressed = 0;
            hud.ShowDetailModal("NADIA OKAFOR-SATO", "Yes?", new List<(string, System.Action)> { ("Ask", () => pressed++) }, npcName: "Nadia Okafor-Sato");
            Follow();
            hud.HearSpeech("#805", "Nadia Okafor-Sato", "<b>Nadia Okafor-Sato</b> nods.");
            CollectionAssert.AreEqual(new[] { "Ask", "Ask for a fare" }, TalkButtons);

            _server.Client.SendLine(Fare);
            MarksNadia(false);
            BooksNadia("booked", false, "The passage must be booked and its fare reserved before boarding.");
            CollectionAssert.AreEqual(new[] { InviteNadia, "Ask" }, TalkButtons);
            Assert.IsFalse(hud.DetailModalButton(InviteNadia).interactable);
            StringAssert.Contains($"{InviteNadia}\nThe passage must be booked", hud.DetailModalBodySnapshot);
            StringAssert.Contains("Nadia Okafor-Sato nods.", hud.DetailModalBodySnapshot);
            Assert.AreEqual(0, Callouts("Fare agreed."));

            BooksNadia("booked", true, null);
            Assert.AreEqual(1, Callouts($"Fare agreed. {InviteNadia} before you leave."));
            StringAssert.DoesNotContain("The passage must be booked", hud.DetailModalBodySnapshot);
            _sent.Clear();
            var invite = hud.DetailModalButton(InviteNadia);
            Assert.IsTrue(invite.interactable);
            Assert.IsTrue(PressInPanel(InviteNadia));
            CollectionAssert.AreEqual(new[] { "+passage/board #805" }, _sent);
            Assert.IsFalse(hud.DetailModalButton(InviteNadia).interactable, "it waits for the feed");

            BooksNadia("aboard", true, "Aboard already.");
            CollectionAssert.AreEqual(new[] { "Ask" }, TalkButtons);
            Assert.IsTrue(hud.TriggerDetailModalButtonContaining("Ask"));
            Assert.AreEqual(1, pressed);
        }

        [Test]
        public void ABookingFromBeforeIsNoNewFare_AndNobodyElseIsInvited()
        {
            OpenClient();
            HasQuests();
            _coord.Hud.ShowDetailModal("TOMAS LINDHOLM", "Yes?", npcName: "Tomas Lindholm");
            BooksNadia("booked", true, null);
            CollectionAssert.IsEmpty(TalkButtons);
            Assert.AreEqual(0, Callouts("Fare agreed."));
        }

        private int Callouts(string words) => _coord.Hud.FloatingCallouts.GetComponentsInChildren<Text>(true).Count(t => t.text.Contains(words));
    }
}
