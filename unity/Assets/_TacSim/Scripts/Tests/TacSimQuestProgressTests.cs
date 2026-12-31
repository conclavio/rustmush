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
    /// <summary>What the server counts of a step, the works, and a quest that waits to be handed in (playtest of 2026-12-28).</summary>
    public sealed class TacSimQuestProgressTests
    {
        private const string Return = "tacsim.quests.guided_onboarding/quest.guide_04_return_haul";
        private const string Milling = "tacsim.quests.guided_onboarding/quest.dov_milling";
        private const string Reading = "tacsim.passengers.stickney/quest.leila_second_reading";
        private const string Ceres = "neighborhood.ceres_freeport";
        private const string Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Registry = "room.c05_registry", Arrivals = "room.c03_arrivals";

        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private readonly List<string> _sent = new List<string>();

        private TacSimHudController Hud => _coord.Hud;
        private TacSimQuestJournal Journal => _coord.Hud.QuestJournal;
        private TacSimTradeAndShipState Trade => _coord.TradeState;
        private string Card => Journal.TrackerDetailSnapshot;
        private bool HasMark => _coord.StationWorld.transform.Find("QuestDeskMark") != null;
        private List<string> Bar => Enumerable.Range(0, 9).Select(slot => Hud.GetQuickActionLabelForTests(slot)).Where(label => label.Length > 0).ToList();
        private Button Note => Hud.GetComponentsInChildren<Button>(true).Single(button => button.name == TacSimTrackerPanel.NoteButton);
        /// <summary>The card names a room that a press walks to.</summary>
        private bool LeadsOn => Journal.ShownCard.Walk.Length > 0;

        [SetUp]
        public void Open()
        {
            TacSimSecondPress.DropWaiting();
            _sent.Clear();
            _root = new GameObject("QuestProgress");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            _coord.StationWorld.BuildStation(null, Ceres);
            _coord.OnCommandDispatched += _sent.Add;
            Trade.StandAshore();
        }

        [TearDown]
        public void Close()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private static string Quest(string key, string category, string more, params string[] steps) =>
            $@"{{""key"":""{key}"",""title"":""{key.Substring(key.LastIndexOf('.') + 1)}"",""category"":""{category}"",""giver_id"":""#331"",""turn_in_id"":""#331"",""turn_in_name"":""Ilse Oduya-Brandt""{more},""checkpoints"":[{string.Join(",", steps)}]}}";

        private static string Step(string title, string room, string objective, string progress = "null", string also = "", string instructions = "") =>
            $@"{{""id"":""{title}"",""title"":""{title}"",""instructions"":""{instructions}"",""room_entry"":""{room}"",""room_name"":""A room"",""checked"":false,""live_ready"":false,
               ""also_rooms"":[{also}],""progress"":{progress},""objective"":{objective}}}";

        private static string Count(int have, int need, int pending, string stage) =>
            $@"{{""have"":{have},""need"":{need},""pending"":{pending},""stage"":{(stage == null ? "null" : $"\"{stage}\"")}}}";

        /// <summary>Step 8 of the tour: 20 t of fittings from Stickney, sold at Ceres. The server leads to the chandlery.</summary>
        private static string Haul(string progress, string also = null) => Quest(Return, "guided", $@",""next_step"":""Haul 20 tonnes"",""next_room_entry"":""{Chandlery}"",""next_room_name"":""Co-op Chandlery""",
            Step("Haul 20 tonnes", Chandlery, @"{""kind"":""trade"",""origin"":""stickney"",""destination"":""ceres"",""commodity"":""industrial_parts"",""quantity"":20}", progress, also ?? IdOf(Exchange), "Come home with +ship/plan ceres."));

        private static string Works(string progress, string also = "") => Quest(Milling, "optional", $@",""next_step"":""Have it milled"",""next_room_entry"":""{Registry}""",
            Step("Have it milled", Registry, $@"{{""kind"":""works_order"",""market"":""ceres"",""recipe"":""metals"",""runs"":5}}", progress, also, instructions: "Fly to Ahuna Flank (+ship/plan ahuna) for more ore."),
            Step("Sell the alloy", Exchange, @"{""kind"":""market_sale"",""market"":""ceres"",""commodity"":""structural_alloys"",""quantity"":16}", Count(0, 16, 0, null)));

        private const string Ready = @",""ready_to_finish"":true,""next_room_entry"":""" + Registry + @"""";

        private static string Observe => Quest(Reading, "optional", $@",""next_step"":""Read it"",""next_room_entry"":""{Exchange}""", Step("Read the tap", Exchange, @"{""kind"":""observation""}"));

        private void HasQuests(string active, string available = "") => Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(
            JsonNode.Parse($@"{{""schema"":1,""active"":[{active}],""available"":[{available}],""completed"":[]}}")));

        /// <summary>The server names the other rooms by their id.</summary>
        private static string IdOf(string room) => $"\"{Id(room)}\"";
        private static string Id(string room) => "#" + room.Substring(6, 2);

        private void StandsIn(string room) => _coord.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse(
            $@"{{""id"":""{Id(room)}"",""name"":""{room}"",""ambient"":{{""atlas"":{{""entry"":""{room}"",""neighborhood_pack"":""{Ceres}""}}}}}}")));

        private void HasAboard(string good, int tonnes, string port = "ceres", string listings = "", int tank = 20) => Trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": ""{port}"", ""credits_minor"": 1000000, ""listings"": [{listings}],
            ""ship"": {{ ""hull_id"": ""#77"", ""unit"": ""tacsim.unit.dray_p"", ""docked"": true, ""berth_state"": ""docked"", ""port"": ""{port}"", ""voyage"": null,
                ""stowage"": {{ ""cargo_kg"": {tonnes * 1000}, ""cargo_limit_kg"": 86000, ""tank_kg"": {tank * 1000}, ""tank_limit_kg"": 80000, ""stores_days"": 100, ""stores_limit_days"": 120,
                    ""items"": [{(tonnes == 0 ? string.Empty : $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""qty"": {tonnes}, ""movable_qty"": {tonnes}, ""unit"": ""t"", ""unit_mass_kg"": 1000 }}")}] }} }} }}"));

        // ---- What the server counts ----

        [TestCase("market_sale", null, 12, 0, "12/20 sold")]
        [TestCase("market_sale", null, 0, 20, "Sold, payment settling...")]
        [TestCase("market_sale", null, 5, 7, "12/20 sold, payment settling...")]
        [TestCase("market_purchase", null, 12, 0, "12/20 bought")]
        [TestCase("market_purchase", null, 0, 20, "Bought, payment settling...")]
        [TestCase("trade", "buy", 12, 0, "12/20 bought")]
        [TestCase("trade", "sell", 12, 0, "12/20 sold")]
        [TestCase("trade", "sell", 12, 8, "Sold, payment settling...")]
        [TestCase("surface_mine", null, 3, 0, "3/20 mined")]
        [TestCase("works_order", "order", 3, 0, "3/20 collected")]
        public void AStepSaysWhatTheServerCounts(string kind, string stage, int have, int pending, string words)
        {
            HasQuests(Quest(Reading, "optional", string.Empty, Step("A step", Exchange,
                $@"{{""kind"":""{kind}"",""market"":""ceres"",""origin"":""stickney"",""destination"":""ceres"",""commodity"":""metals"",""recipe"":""metals"",""quantity"":20,""runs"":20}}", Count(have, 20, pending, stage))));
            var step = Journal.LatestPanel.Active[0].Checkpoints[0];
            Assert.IsTrue(Journal.TryGetCheckpointLiveBadge(step, out string badge, out _));
            Assert.AreEqual(words, badge);
            StringAssert.Contains(words, Card);
        }

        [Test]
        public void RightAfterTheSale_NothingAsksForTheGoods_AndNoWayLeadsElsewhere()
        {
            HasAboard("industrial_parts", 0);
            HasQuests(Haul(Count(0, 20, 20, "sell"), also: string.Empty));
            StandsIn(Exchange);
            StringAssert.Contains("Sold, payment settling...", Card);
            StringAssert.DoesNotContain("0/20", Card);
            Assert.IsFalse(LeadsOn, Card);
            Assert.AreEqual(string.Empty, Journal.ResolveObjectiveRoomEntry(Journal.GetTrackedActiveQuest()));
            Assert.IsFalse(Journal.IsTrackerWayfinderVisible);
            Assert.IsFalse(Bar.Exists(label => label.StartsWith("[Q]")), string.Join("|", Bar));
            Assert.IsFalse(HasMark);
            Assert.IsFalse(Journal.TryGetActiveTradeNeed(out _));
            string way = null;
            Journal.OnWayfinderRoomRequested += room => way = room;
            Journal.TriggerTrackerQuickAction();
            Assert.IsNull(way);

            // Aboard nothing leads to the bridge either.
            Assert.IsFalse(Journal.TryGetActiveShipTargetCompartment("ceres", out _));
        }

        [Test]
        public void AServerThatDoesNotCount_IsReadAsBefore()
        {
            HasAboard("industrial_parts", 0);
            HasQuests(Haul("null", also: string.Empty));
            StandsIn(Exchange);
            StringAssert.Contains("Industrial parts 0 of 20 t", Card);
            Assert.IsTrue(LeadsOn, Card);
        }

        [Test]
        public void OfASaleInParts_OnlyTheRestIsAskedFor()
        {
            HasAboard("industrial_parts", 8);
            HasQuests(Haul(Count(12, 20, 0, "sell")));
            StandsIn(Chandlery);
            Assert.IsTrue(Journal.TryGetActiveTradeNeed(out var need));
            Assert.AreEqual((8, false, true), (need.TargetQuantity, need.WantsBuy, need.WantsSell));
            StringAssert.Contains("12/20 sold", Card);
            StringAssert.Contains("Industrial parts 8 of 8 t aboard", Card);
        }

        [Test]
        public void OfAPurchase_WhatIsAgreedIsNotAskedForAgain()
        {
            HasAboard("metals", 0);
            HasQuests(Quest(Reading, "optional", string.Empty, Step("Buy", Exchange, @"{""kind"":""market_purchase"",""market"":""ceres"",""commodity"":""metals"",""quantity"":60}", Count(10, 60, 20, null))));
            Assert.IsTrue(Journal.TryGetActiveTradeNeed(out var need));
            Assert.AreEqual(30, need.StillNeeded(Trade));
        }

        [TestCase(20, "0/20 sold [LOADED -> SAIL]")]
        [TestCase(19, "0/20 sold")]
        public void ALoadForAnotherPort_IsReadyToSailWhenItIsWhole(int aboard, string words)
        {
            HasAboard("metals", aboard);
            HasQuests(Quest(Reading, "optional", string.Empty, Step("Haul", "room.p07_receiving",
                @"{""kind"":""trade"",""origin"":""ceres"",""destination"":""stickney"",""commodity"":""metals"",""quantity"":20}", Count(0, 20, 0, "sell"))));
            Assert.IsTrue(Journal.TryGetCheckpointLiveBadge(Journal.LatestPanel.Active[0].Checkpoints[0], out string badge, out _));
            Assert.AreEqual(words, badge);
        }

        // ---- Every counter where the goods can be sold ----

        [TestCase(Exchange, true)]
        [TestCase(Chandlery, true)]
        [TestCase(Registry, false)]
        public void WhereTheGoodsCanBeSoldToo_NoWayLeadsToAnotherRoom(string room, bool sellsHere)
        {
            HasAboard("industrial_parts", 31);
            StandsIn(room);
            HasQuests(Haul(Count(0, 20, 0, "sell")));
            ItIsSoldIn(room, sellsHere);
            // And for who has the quest and walks in.
            StandsIn(Arrivals);
            Assert.IsFalse(HasMark);
            // On a walk the client is ahead of the server.
            Hud.RefreshContextualQuickActions(room, isSeatedAtHelm: false);
            StandsIn(room);
            ItIsSoldIn(room, sellsHere);
        }

        private void ItIsSoldIn(string room, bool sellsHere)
        {
            Assert.AreEqual(!sellsHere, LeadsOn, Card);
            Assert.AreEqual(!sellsHere, Bar.Exists(label => label.StartsWith("[Q] Walk to ")), string.Join("|", Bar));
            Assert.AreEqual(sellsHere ? room : Chandlery, Journal.ResolveObjectiveRoomEntry(Journal.GetTrackedActiveQuest()));
            Assert.AreEqual(sellsHere, HasMark);
            Assert.AreEqual(sellsHere, Journal.TrackerActionLabelSnapshot == "Sell here", Journal.TrackerActionLabelSnapshot);
        }

        /// <summary>Goods that were bought before the quest do not count, and neither does their sale (review of 2026-12-28).</summary>
        [TestCase(Exchange, 20)]
        [TestCase(Chandlery, 20)]
        [TestCase(Exchange, 0)]
        [TestCase(Chandlery, 0)]
        public void ARunWhoseGoodsAreYetToBeBought_IsSoldNowhere(string room, int aboard)
        {
            HasAboard("industrial_parts", aboard, listings: Bid);
            StandsIn(room);
            HasQuests(Haul(Count(0, 20, 0, "buy"), also: $"{IdOf(Exchange)},{IdOf(Chandlery)}"));
            StringAssert.Contains("0/20 bought", Card);
            StringAssert.Contains("Industrial parts 0 of 20 t bought for this quest", Card);
            Assert.IsTrue(Journal.ShownCard.IsShipShort);
            Assert.AreNotEqual("Sell here", Journal.TrackerActionLabelSnapshot);
            Assert.IsFalse(HasMark);
            Assert.IsFalse(Bar.Contains("[Q] Trade board"), string.Join("|", Bar));
            Assert.AreEqual(Chandlery, Journal.ResolveObjectiveRoomEntry(Journal.GetTrackedActiveQuest()), "the server's room, as before");

            // The board does not ask for the sale either.
            Hud.OpenTradeAndSailingModal(string.Empty, openSailingTab: false);
            Hud.RefreshTradeTerminal();
            StringAssert.StartsWith("[QUEST] INDUSTRIAL PARTS: 0/20", Hud.TradeStowageQuestSummarySnapshot);
            Assert.AreEqual(Trade.SelectedTradeQuantity, Hud.GetListingEffectiveQuantityForTests(91));
            string board = string.Join("\n", Hud.GetComponentsInChildren<Text>(true).Select(text => text.text));
            StringAssert.Contains("[QUEST]</color> BUY <b>20</b>", board);
            StringAssert.DoesNotContain("Not listed here", board);
            StringAssert.Contains("Bought at Stickney", board);
            Assert.IsFalse(Hud.GetComponentsInChildren<Text>().Any(text => text.text.StartsWith("SET QUEST QTY") || text.text == "NO ROOM"));
            Hud.OpenTradeAndSailingModal(string.Empty, openSailingTab: true);
            StringAssert.StartsWith("[QUEST] Dest: STICKNEY", Hud.SailingQuestBannerText);
        }

        /// <summary>The goods are bought where the run begins, so aboard at any other port the way there comes next (review of 2026-12-28).</summary>
        [TestCase("ceres", 20)]
        [TestCase("ceres", 0)]
        [TestCase("luna", 0)]
        public void AboardAtAnotherPort_ARunWhoseGoodsAreYetToBeBought_LeadsToWhereItBegins(string port, int aboard)
        {
            HasAboard("industrial_parts", aboard, port);
            Trade.StandAboard("#77", docked: true, settledPad: false, port: port);
            HasQuests(Haul(Count(0, 20, 0, "buy")));
            var quest = Journal.GetTrackedActiveQuest();
            Assert.IsFalse(Journal.NeedsOriginPortProcurement(Trade));
            Assert.IsTrue(Journal.TryGetActiveShipTargetCompartment(port, out string deck));
            Assert.AreEqual("bridge", deck);
            // The card of a quest giver offers a voyage only at Ceres and Stickney, for any quest.
            Journal.TryGetNpcQuestQuickAction(quest, out var act, out string bound, out _);
            Assert.AreEqual(port == "ceres" ? (TacSimQuestJournal.NpcQuestQuickActionKind.SailPlan, "stickney") : (TacSimQuestJournal.NpcQuestQuickActionKind.None, string.Empty), (act, bound));
            Assert.IsTrue(Journal.TryGetStowageAwareSuggestedCommand(quest, out string label, out string command));
            Assert.AreEqual("Plan Stickney Yards", label);
            StringAssert.StartsWith("+ship/plan stickney", command);
            Assert.IsTrue(Journal.TryGetSailingPreflightReadiness(Trade, out var departure));
            Assert.IsTrue(departure.Stocked, "nothing is to be loaded for the way there");

            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            Assert.IsTrue(Bar.Contains("[Q] Sailing plan"), string.Join("|", Bar));
            Assert.IsFalse(Bar.Exists(button => button.StartsWith("[") && button.IndexOf("ashore", System.StringComparison.OrdinalIgnoreCase) >= 0), string.Join("|", Bar));
        }

        [Test]
        public void WithAnEmptyTank_FuelComesBeforeTheWayToWhereTheRunBegins()
        {
            HasAboard("industrial_parts", 0, tank: 0);
            HasQuests(Haul(Count(0, 20, 0, "buy")));
            Assert.IsTrue(Journal.TryGetOriginPortRestockNeed(Journal.GetTrackedActiveQuest(), out var need));
            Assert.AreEqual("propellant", need.CommoditySlug);
        }

        /// <summary>At a third port the rest is not bought either, whatever that port has for sale.</summary>
        [Test]
        public void AThirdPortThatHasTheGoodsForSale_IsNoPlaceToBuyThem()
        {
            HasAboard("industrial_parts", 12, "luna", Bid.Replace("bid", "ask"));
            HasQuests(Haul(Count(12, 20, 0, "buy")));
            Assert.IsTrue(Journal.TryResolveContextualTradeNeed(Trade, out var need, out _));
            Assert.IsFalse(need.MatchesListing(Trade.Listings[0], Trade));
            Assert.IsFalse(Journal.NeedsOriginPortProcurement(Trade));
            Assert.IsTrue(Journal.TryGetActiveDestinationPort(out var bound));
            Assert.AreEqual("stickney", bound.PortId);

            HasAboard("industrial_parts", 12, "luna", Bid.Replace("industrial_parts", "metals"));
            Hud.OpenTradeAndSailingModal(string.Empty, openSailingTab: false);
            Hud.RefreshTradeTerminal();
            string board = string.Join("\n", Hud.GetComponentsInChildren<Text>(true).Select(text => text.text));
            StringAssert.Contains("Bought at Stickney", board);
            StringAssert.DoesNotContain("Not listed here", board);
        }

        [TestCase(12, 0, "ceres")]
        [TestCase(0, 20, "luna")]
        public void ALoadThatCanBeSold_IsNotSentBackToWhereItWasBought(int have, int pending, string port)
        {
            HasAboard("industrial_parts", 20, port);
            HasQuests(Haul(Count(have, 20, pending, "buy")));
            Assert.IsTrue(Journal.TryGetActiveDestinationPort(out var bound));
            Assert.AreEqual("ceres", bound.PortId);
        }

        private const string Bid = @"{ ""id"": 91, ""side"": ""bid"", ""good"": ""industrial_parts"", ""available_qty"": 500, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true }";

        [Test]
        public void ARunIsBoughtWhereItBegins_WhateverElseIsAboard()
        {
            HasAboard("industrial_parts", 20, "stickney");
            HasQuests(Haul(Count(0, 20, 0, "buy")));
            Assert.IsTrue(Journal.TryResolveContextualTradeNeed(Trade, out var need, out _));
            Assert.AreEqual((true, 20), (need.WantsBuy, need.StillNeeded(Trade)));
            Assert.IsTrue(Journal.NeedsOriginPortProcurement(Trade));
            Assert.IsTrue(Journal.ShownCard.IsShipShort, Card);
            Assert.IsTrue(Journal.TradesIn(Trade, "room.p08_exchange"));
            Assert.IsFalse(Journal.TradesIn(Trade, "room.l02_exchange"), "a third port");

            // They are bought, and the payment is on its way.
            HasQuests(Haul(Count(0, 20, 20, "buy")));
            StringAssert.Contains("Industrial parts 20 of 20 t", Card);
            Assert.IsFalse(Journal.ShownCard.IsShipShort);
            Assert.IsFalse(Journal.NeedsOriginPortProcurement(Trade));
        }

        /// <summary>Of 32 t aboard the server counts 12.</summary>
        [Test]
        public void APartOfTheLoadThatCounts_IsSoldWhereItCanBe()
        {
            HasAboard("industrial_parts", 32);
            StandsIn(Exchange);
            HasQuests(Haul(Count(12, 20, 0, "buy")));
            StringAssert.Contains("12/20 bought", Card);
            StringAssert.Contains("Industrial parts 12 of 20 t bought for this quest", Card);
            Assert.AreEqual("Sell here", Journal.TrackerActionLabelSnapshot);
            Assert.IsTrue(HasMark);
        }

        // ---- The mark over a desk ----

        [Test]
        public void TheMarkHangsOnlyWhereTheTrackedQuestIsDone()
        {
            HasAboard("industrial_parts", 31);
            StandsIn(Exchange);
            // The server names one room, and says that there is no other.
            HasQuests(Haul(Count(0, 20, 0, "sell"), also: string.Empty));
            Assert.IsFalse(HasMark);
            Assert.IsTrue(Bar.Contains("Trade board"), string.Join("|", Bar));
            HasQuests(Haul(Count(0, 20, 0, "sell")));
            Assert.IsTrue(HasMark);
            Assert.IsTrue(Bar.Contains("[Q] Trade board"), string.Join("|", Bar));

            // The player goes for another quest, which has nothing to trade.
            HasQuests($"{Haul(Count(0, 20, 0, "sell"))},{Observe}");
            Journal.TrackQuest(Reading);
            Assert.IsFalse(HasMark);
            Assert.IsTrue(Bar.Contains("Trade board"), string.Join("|", Bar));
        }

        [TestCase(Exchange, "Buy license", @"{""kind"":""prospecting_license""}")]
        [TestCase("room.c14_dockmaster", "Sailing plan", @"{""kind"":""market_sale"",""market"":""stickney"",""commodity"":""metals"",""quantity"":5}")]
        public void AnotherQuestOfThePlayer_MarksNoDesk(string room, string label, string objective)
        {
            HasAboard("metals", 5);
            StandsIn(room);
            HasQuests($"{Observe},{Quest(Milling, "optional", string.Empty, Step("A step", "room.p08_exchange", objective))}");
            Journal.TrackQuest(Reading);
            Assert.IsTrue(Bar.Contains(label), string.Join("|", Bar));
            Assert.IsFalse(HasMark);
            Journal.TrackQuest(Milling);
            Assert.IsTrue(Bar.Contains($"[Q] {label}"), string.Join("|", Bar));
            Assert.IsTrue(HasMark);
        }

        // ---- The works ----

        [TestCase("order", 0, 0, "Order 5 runs of metal ore milling")]
        [TestCase("order", 4, 0, "Order 1 run of metal ore milling")]
        [TestCase("supply", 0, 5, "Bring the rest of the metal ore to the works")]
        [TestCase("working", 0, 5, "The works is busy")]
        [TestCase("collect", 0, 5, "Collect 20 t of metals")]
        public void TheTrackerSaysWhatToDoAtTheWorks(string stage, int have, int pending, string words)
        {
            HasAboard("metal_ore", 50);
            HasQuests(Works(Count(have, 5, pending, stage)));
            Journal.TrackQuest(Milling);
            StringAssert.Contains($"Next {words}\n", Card + "\n");
            // The alloy is sold after it is made, and the way to more ore is no order to fly.
            StringAssert.DoesNotContain("STRUCTURAL ALLOYS", Card);
            StringAssert.DoesNotContain("Ahuna", Card);
            Assert.IsFalse(Journal.TryGetActiveTradeNeed(out _));
            Journal.OpenQuestDialogByKey(Milling);
            StringAssert.Contains(words, Journal.DialogBodySnapshot);
            // The Journal names the step, and leads to the page that says this.
            Journal.SetOpen(true);
            StringAssert.Contains("Next: ", Journal.JournalBodySnapshot);
        }

        [Test]
        public void AtItsCounterTheGoldButtonOpensTheWorksDesk()
        {
            HasAboard("metal_ore", 50);
            StandsIn(Arrivals);
            HasQuests(Works(Count(0, 5, 0, "order")));
            Assert.AreEqual("Show route", Journal.TrackerActionLabelSnapshot);
            Assert.IsFalse(Bar.Contains("[Q] Works desk"));

            StandsIn(Registry);
            Assert.AreEqual("Open works", Journal.TrackerActionLabelSnapshot);
            int slot = Bar.IndexOf("[Q] Works desk");
            Assert.GreaterOrEqual(slot, 0, string.Join("|", Bar));
            Assert.IsTrue(Hud.TriggerContextActionSlot(slot));
            Assert.AreEqual((true, TradeTerminalTab.Industry), (Hud.IsTradePanelOpen, Hud.ActiveTradeTab));
            Hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            Journal.TriggerTrackerQuickAction();
            Assert.AreEqual(TradeTerminalTab.Industry, Hud.ActiveTradeTab);

            // While it works there is nothing to do there.
            HasQuests(Works(Count(0, 5, 5, "working")));
            Assert.IsFalse(Bar.Contains("[Q] Works desk"));

            // The works takes orders from the other rooms of its port too, and there no way leads to another one.
            StandsIn(Arrivals);
            HasQuests(Works(Count(0, 5, 0, "order"), also: IdOf(Arrivals)));
            Assert.AreEqual("Open works", Journal.TrackerActionLabelSnapshot);
            Assert.IsFalse(LeadsOn, Card);
            Assert.IsTrue(Bar.Contains("[Q] Works desk"));
            Assert.IsFalse(HasMark);
        }

        [Test]
        public void TheCommandForTheWorks_IsForWhatIsLeft()
        {
            HasAboard("metal_ore", 50);
            HasQuests(Works(Count(2, 5, 1, "order")));
            Assert.IsTrue(Journal.TryGetSuggestedCommand(Journal.LatestPanel.Active[0], out _, out string command));
            Assert.AreEqual("+works/order metals 2", command);
            HasQuests(Works(Count(0, 5, 5, "collect")));
            Assert.IsTrue(Journal.TryGetSuggestedCommand(Journal.LatestPanel.Active[0], out _, out command));
            Assert.AreEqual("+works", command);
            Assert.IsTrue(Journal.TryGetActiveDestinationPort(out var port));
            Assert.AreEqual("ceres", port.PortId);
        }

        // ---- A quest that waits to be handed in ----

        [Test]
        public void AQuestThatIsAccepted_DoesNotTakeTheTrackerFromAStepOfTheTour()
        {
            string offer = $@"{{""key"":""{Reading}"",""title"":""A second reading"",""category"":""optional"",""giver_id"":""#801"",""accept_cmd"":""+quest/accept #801={Reading}"",""checkpoints"":[]}}";
            HasQuests(Haul(Count(0, 20, 0, "sell")), offer);
            _coord.ExecutePlayerCommand($"+quest/accept #801={Reading}");
            HasQuests($"{Observe},{Haul(Count(0, 20, 0, "sell"))}");
            Assert.AreEqual(Return, Journal.GetTrackedActiveQuest().Key);
        }

        [Test]
        public void AQuestThatIsDone_IsNamedInAnyRoom_AndAClickLeadsToWhoTakesIt()
        {
            StandsIn(Exchange);
            string done = Quest(Return, "guided", Ready);
            HasQuests(done);
            Assert.IsNull(Journal.ShownCard.Note, "the card itself is about it");
            HasQuests($"{Observe},{done}");
            Journal.TrackQuest(Reading);
            Journal.SyncTrackerVisibility(TacSimActiveStage.StationWalk, rightCornerBusy: false);
            Assert.IsTrue(Note.gameObject.activeInHierarchy);
            StringAssert.EndsWith("Ready to hand in\nguide_04_return_haul · Ilse Oduya-Brandt", Card);

            string way = null;
            Journal.OnWayfinderRoomRequested += room => way = room;
            Time.unscaledTime += 0.6f;
            Note.onClick.Invoke();
            Assert.AreEqual((Return, Registry), (Journal.GetTrackedActiveQuest().Key, way));
            Assert.IsNull(Journal.ShownCard.Note);
            Assert.IsTrue(LeadsOn, Card);

            // Beside that person a press opens its page.
            HasQuests($"{Observe},{Quest(Return, "guided", Ready + @",""can_finish_now"":true,""finish_cmd"":""+quest/finish #331=x""")}");
            Journal.TrackQuest(Reading);
            Assert.IsTrue(Journal.ShownCard.Note.IsReady);
            way = null;
            Time.unscaledTime += 0.6f;
            Note.onClick.Invoke();
            Assert.IsNull(way);
            Assert.AreEqual((true, Return, Reading), (Journal.IsQuestDialogOpen, Journal.DialogQuestKey, Journal.TrackedQuestKey), "it opens the page, and the card stays with its quest");
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        private static JsonNode WorksOrder(string phase, int quantity, int done, string recipe = "metals", bool here = true) => JsonNode.Parse($@"{{""id"":171,""recipe"":""{recipe}"",""quantity"":{quantity},""phase"":""{phase}"",""closed"":null,
            ""front"":""works"",""at_current_port"":{(here ? "true" : "false")},""is_requester"":true,""beneficiary"":{{""kind"":""object"",""id"":""#895"",""name"":""Captain""}},""progress_units"":{done},""total_units"":{quantity * 2},
            ""bill"":[{{""good"":""metal_ore"",""good_label"":""metal ore, run-of-mine"",""required"":{quantity * 10},""delivered"":{quantity * 10 - 30},""shortfall"":{(phase == "booked" ? 30 : 0)}}}]}}");

        private void HasWorks(string stage, params JsonNode[] orders)
        {
            Section("port.industry", "orders")["rows"] = JsonNode.NewArray();
            foreach (var order in orders) Section("port.industry", "orders")["rows"].Add(order);
            _server.Change("port.industry/orders");
            HasQuests(QuestOf(NextTable, $@"{{""id"":""mill"",""title"":""Have it milled"",""checked"":false,""live_ready"":false,""progress"":{{""have"":0,""need"":5,""pending"":5,""stage"":""{stage}""}},
                ""objective"":{{""kind"":""works_order"",""market"":""stickney"",""recipe"":""metals"",""runs"":5}}}}"));
            Journal.TrackQuest(NextTable);
            Follow();
            Follow();
        }

        [Test]
        public void TheWorksOrdersSayWhatIsMissing_AndWhenTheWorkIsDone()
        {
            OpenClient();
            // A part of the bill is there, and an order of another recipe does not count.
            HasWorks("supply", WorksOrder("booked", 5, 0), WorksOrder("booked", 5, 0, "fittings"));
            StringAssert.Contains("Bring 30 t of metal ore to the works", Journal.TrackerDetailSnapshot);

            // Ten units of work, one in each IC hour: six are left, and an IC hour is two and a half minutes.
            HasWorks("working", WorksOrder("running", 5, 4));
            StringAssert.Contains("The works is busy: ready in 15:00", Journal.TrackerDetailSnapshot);
            Time.unscaledTime += 125f;
            Follow();
            StringAssert.Contains("The works is busy: ready in 12:55", Journal.TrackerDetailSnapshot);
            Time.unscaledTime += 3600f;
            Follow();
            StringAssert.Contains("The works is busy\n", Journal.TrackerDetailSnapshot + "\n");

            // It waits for a slot: nobody knows when it is ready.
            HasWorks("working", WorksOrder("supplied", 5, 0));
            StringAssert.Contains("The works is busy\n", Journal.TrackerDetailSnapshot + "\n");

            // Of two orders one is done.
            HasWorks("collect", WorksOrder("delivered", 2, 4), WorksOrder("running", 3, 1));
            StringAssert.Contains("Collect 8 t of metals", Journal.TrackerDetailSnapshot);
        }

        /// <summary>The player decides aboard how much ore to fetch.</summary>
        [Test]
        public void AwayFromTheWorks_WhatIsMissingIsStillKnown()
        {
            OpenClient();
            _server.Frames["port.industry"]["venue"] = JsonNode.Null;
            HasWorks("supply", WorksOrder("booked", 5, 0, here: false));
            StringAssert.Contains("Bring 30 t of metal ore to the works", Journal.TrackerDetailSnapshot);

            // Another order for the same goods: nobody says which of them is at the works of the quest.
            HasWorks("supply", WorksOrder("booked", 5, 0, here: false), WorksOrder("booked", 2, 0, here: false));
            StringAssert.Contains("Bring the rest of the metal ore to the works", Journal.TrackerDetailSnapshot);
        }

        [Test]
        public void TheOrdersAreAskedFor_OnlyForAQuestThatWaitsForTheWorks()
        {
            OpenClient();
            _server.Asked.Clear();
            HasQuests(Fuel(66));
            Follow();
            Assert.IsFalse(_server.Asked.Any(ask => ask.StartsWith("port.industry")), string.Join("\n", _server.Asked));
            HasWorks("order");
            Assert.IsTrue(_server.Asked.Any(ask => ask.StartsWith("port.industry")), string.Join("\n", _server.Asked));
        }
    }
}
