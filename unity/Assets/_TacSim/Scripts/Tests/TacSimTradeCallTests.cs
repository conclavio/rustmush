using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A client at a port with a ship and a quest, for what the quest says over the Exchange and for the supplies of a trip.</summary>
    internal sealed class TradeCallStage : IDisposable
    {
        internal const string Title = "A sample quest";

        private readonly GameObject _root = new GameObject("TradeCall");
        internal readonly TacSimHudController Hud;
        internal readonly TacSimTradeAndShipState Trade = new TacSimTradeAndShipState();
        internal readonly List<string> Sent = new List<string>();
        internal string WayTo;

        // What the next frame of the port says.
        internal string Venue = "ceres", ShipPort = "ceres_port", State = "docked", Aboard = string.Empty, Items = string.Empty, Listings = string.Empty, Shops = string.Empty, Voyage = "null", After = "null", Bulletin = string.Empty, Locker = string.Empty;
        internal int Cargo, Limit = 86, Tank = 40, Stores = 60;
        internal long Credits = 1_580_000;
        internal bool KnowsHold = true, HasShip = true;

        internal TradeCallStage()
        {
            Hud = _root.AddComponent<TacSimHudController>();
            Hud.BuildHud();
            Hud.ShowLoginOverlay(false);
            Hud.BindTradeState(Trade);
            Hud.OnCommandSubmitted += Sent.Add;
            Hud.QuestJournal.OnWayfinderRoomRequested += (room, _) => WayTo = room;
        }

        public void Dispose()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        /// <param name="party">Who posts it: `house`, `organization` or `person`. Null as from a server that does not say.</param>
        internal static string Ask(int id, string good, long price, int quantity = 5000, string shop = null, string party = null) => Row(id, "ask", good, price, quantity, shop, party);
        internal static string Bid(int id, string good, long price, int quantity = 5000, string shop = null, string party = null) => Row(id, "bid", good, price, quantity, shop, party);
        private static string Party(string party) => party == null ? string.Empty : $@",""is_personal"":{(party == "house" ? "false" : "true")},""party"":""{party}""";
        private static string Row(int id, string side, string good, long price, int quantity, string shop, string party) =>
            $@"{{""id"":{id},""side"":""{side}"",""good"":""{good}"",""good_label"":""{good}"",""available_qty"":{quantity},""funded"":true,""unit_price_minor"":{price * 100},""price_text"":""{price}.00cr""{(shop == null ? string.Empty : $@",""shop"":""{shop}""")}{Party(party)}}}";

        internal static string Lot(string good, string label, int tonnes, long bid = 0, int listing = 9, string party = null) => $@"{{""good"":""{good}"",""label"":""{label}"",""unit"":""t"",""qty"":{tonnes},""movable_qty"":{tonnes},""unit_mass_kg"":1000,""total_mass_kg"":{tonnes * 1000},
            ""bid_here"":{(bid == 0 ? "null" : $@"{{""listing"":{listing},""unit_price_minor"":{bid * 100},""price_text"":""{bid}.00cr"",""qty"":500,""net_unit_minor"":{bid * 100}{Party(party)}}}")}}}";

        internal const string Ice = @"{""id"":""ice"",""name"":""Ice and fuel"",""keeper_id"":""#5"",""keeper_name"":""Rosalind"",""rooms"":[{""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall""}]}";
        internal const string Ore = @"{""id"":""metals"",""name"":""Metals and ore"",""keeper_id"":""#6"",""keeper_name"":""Margit"",""rooms"":[{""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall""}]}";

        /// <summary>The port answers, and the window that is open is drawn.</summary>
        internal void Feed()
        {
            string stowage = !KnowsHold ? "null" : $@"{{""cargo_kg"":{Cargo * 1000},""cargo_limit_kg"":{Limit * 1000},""cargo_l"":{Cargo * 400},""cargo_limit_l"":120000,
                ""tank_kg"":{Tank * 1000},""tank_limit_kg"":80000,""stores_days"":{Stores},""stores_limit_days"":120,""items"":[{Items}],""supplies"":[]}}";
            string ship = !HasShip ? "null" : $@"{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""docked"":{(State == "docked" || State == "settled" ? "true" : "false")},""berth_state"":""{State}"",""port"":{(ShipPort == null ? "null" : $"\"{ShipPort}\"")},""voyage"":{Voyage},""stowage"":{stowage}}}";
            Trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":{(Venue == null ? "null" : $"\"{Venue}\"")},""aboard_docked_port"":""{Aboard}"",""balance_minor"":{Credits.ToString(CultureInfo.InvariantCulture)},""next_after"":{After},
                ""shops"":[{Shops}],""listings"":[{Listings}]{(Bulletin.Length > 0 ? $@",""market_bulletins"":{Bulletin}" : string.Empty)}{(Locker.Length > 0 ? $@",""locker"":{{""open"":true,""venue"":""{Venue}"",""vault_id"":77,""mass_kg"":0,""mass_limit_kg"":90000,""volume_l"":0,""volume_limit_l"":90000,""items"":[{Locker}]}}" : string.Empty)},""ship"":{ship}}}"));
        }

        internal static string Step(string kind, string good, int quantity, string ports, string progress = "null", string room = "room.c07_exchange", string roomName = "Exchange Hall") =>
            $@"{{""id"":""{kind}_{good}"",""title"":""Trade {good}"",""instructions"":"""",""room_entry"":""{room}"",""room_name"":""{roomName}"",""checked"":false,""live_ready"":false,""progress"":{progress},
                ""objective"":{{""kind"":""{kind}"",{ports},""commodity"":""{good}"",""quantity"":{quantity}}}}}";

        internal static string Quest(string steps, string more = "", string title = Title, string key = "a/quest.sample") => $@"{{""key"":""{key}"",""title"":""{title}"",""giver_id"":""#9"",""turn_in_id"":""#9""{more},""checkpoints"":[{steps}]}}";
        internal void Quests(params string[] active) => Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{string.Join(",", active)}]}}")));

        internal const string Refit = @"{""id"":""refit_dray_p"",""title"":""Refit the Dray"",""instructions"":""Empty the hold, then run +coop/refit prospector."",""checked"":false,""live_ready"":false}";
        internal const string Done = @"{""id"":""one"",""title"":""One"",""checked"":true,""live_ready"":true}";

        internal void Open(TacSimTradeView view = TacSimTradeView.ForSale, string shop = null)
        {
            Hud.OpenTerminal(TradeTerminalTab.Exchange, shop, view);
            Time.unscaledTime += 0.6f;
        }

        /// <summary>What stands over the view now. Whatever it says keeps the rules for the words of the client.</summary>
        internal TacSimTradeCall Now
        {
            get
            {
                Hud.DrawTerminal();
                var call = TacSimTradeCall.Of(Hud, Hud.Exchange.View);
                Assert.AreEqual(call != null, Hud.IsExchangeQuestBannerVisible);
                if (call == null) return null;
                string says = $"{call.Words}\n{call.Act?.Label}";
                Assert.IsFalse(Regex.IsMatch(says, @"\[|_|<|\b(he|she|her|his|best|weapon)\b", RegexOptions.IgnoreCase), says);
                Assert.IsTrue(call.Act == null || call.Act.Names == null, "nothing here needs a second press");
                return call;
            }
        }

        internal Button Button => Hud.GetComponentsInChildren<Button>(true).First(one => one.name == TacSimTradeCallView.ActName);
        internal void Press()
        {
            _ = Now;
            Time.unscaledTime += 0.6f;
            Assert.IsTrue(Button.interactable && Button.gameObject.activeInHierarchy, "the button is not there");
            Button.onClick.Invoke();
        }

        /// <summary>The words, what is in the way, and the label of the act.</summary>
        internal (string, string, string) Says
        {
            get
            {
                var call = Now;
                return call == null ? (null, null, null) : (call.Words, call.Trouble, call.Act?.Label);
            }
        }
    }

    /// <summary>What the quest says over the views of the Exchange: one thing at a time, from typed facts, and at most one act.</summary>
    [TestFixture]
    internal sealed class TacSimTradeCallTests
    {
        private const string AtCeres = @"""market"":""ceres""", AtStickney = @"""market"":""stickney""", Run = @"""origin"":""ceres"",""destination"":""stickney""";
        private static string Step(string kind, string good, int quantity, string ports, string progress = "null") => TradeCallStage.Step(kind, good, quantity, ports, progress);

        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            check(stage);
        }

        private static void HasQuest(TradeCallStage stage, params string[] steps) => stage.Quests(TradeCallStage.Quest(string.Join(",", steps)));

        [Test]
        public void WithoutAQuestThereIsNothing_AndTheViewHasTheWholeRoom() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Feed();
            stage.Open();
            Assert.IsNull(stage.Now);
            Assert.AreEqual((false, stage.Hud.Terminal.BodyHeight - 46f), (stage.Hud.Exchange.CallBox.gameObject.activeSelf, stage.Hud.Exchange.Into.sizeDelta.y));
            HasQuest(stage, Step("market_purchase", "propellant", 45, AtCeres));
            Assert.IsNotNull(stage.Now);
            Assert.AreEqual((true, stage.Hud.Terminal.BodyHeight - 46f - 54f), (stage.Hud.Exchange.CallBox.gameObject.activeSelf, stage.Hud.Exchange.Into.sizeDelta.y));
        });

        [Test]
        public void GoodsThatAreForSaleHere_SetTheLotToWhatIsStillMissing() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(65, "propellant", 40)},{TradeCallStage.Ask(66, "provisions", 10)}";
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "propellant", 5, AtCeres, @"{""have"":2,""need"":5}"), Step("market_purchase", "provisions", 10, AtCeres, @"{""have"":0,""need"":10}"));
            stage.Open(TacSimTradeView.InHold);
            stage.Hud.Exchange.SetLot(25);
            Assert.AreEqual(("buy 3 t of reaction mass · 2 of 5 t bought · also 10 crew-days of voyage provisions", "", "Set the lot to 3"), stage.Says);
            Assert.AreEqual((TradeCallStage.Title, TacSimKitKind.Way), (stage.Now.Title, stage.Now.Act.Kind));
            stage.Press();
            Assert.AreEqual((TacSimTradeView.ForSale, 3, false), (stage.Hud.Exchange.View, stage.Hud.Exchange.Lot, stage.Hud.Exchange.IsMax));
            Assert.IsNull(stage.Now.Act, "there is nothing more to set");
            stage.Hud.Exchange.SetMax();
            Assert.AreEqual("Set the lot to 3", stage.Now.Act.Label);
            CollectionAssert.IsEmpty(stage.Sent, "none of it spends anything");

            // The goods are there and the server has not counted them yet.
            HasQuest(stage, Step("market_purchase", "propellant", 5, AtCeres, @"{""have"":0,""need"":5,""pending"":5}"));
            Assert.AreEqual(("reaction mass · Bought, payment settling...", "", (string)null), stage.Says);
            // An older server does not count, and then the client says what it sees aboard.
            HasQuest(stage, Step("market_purchase", "propellant", 45, AtCeres));
            Assert.AreEqual("buy 5 t of reaction mass · 40 of 45 t aboard", stage.Now.Words);
            HasQuest(stage, Step("market_purchase", "propellant", 40, AtCeres));
            Assert.AreEqual("40 t of reaction mass aboard, the purchase is not recorded yet", stage.Now.Words);
        });

        [Test]
        public void WhatIsInTheWayStandsUnderIt_AndLeadsToTheHold() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            stage.Items = $"{TradeCallStage.Lot("metal_ore", "metal ore, run-of-mine", 51, bid: 70)},{TradeCallStage.Lot("metals", "metal concentrate", 35)}";
            stage.Cargo = 86;
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres));
            stage.Open();
            const string full = "No room: 25 t more to buy, 0 t free. Sell 51 t of metal ore here first (70.00cr/t).";
            Assert.AreEqual(("buy 25 t of metal concentrate · 35 of 60 t aboard", full, "Show what is aboard"), stage.Says);
            stage.Press();
            Assert.AreEqual(TacSimTradeView.InHold, stage.Hud.Exchange.View);
            Assert.AreEqual((full, (TacSimAct)null), (stage.Now.Trouble, stage.Now.Act), "the hold stands there");

            // A part of it fits, and then the rest is still in the way.
            stage.Limit = 96;
            stage.Feed();
            stage.Open();
            stage.Hud.Exchange.SetLot(25);
            Assert.AreEqual("Set the lot to 10", stage.Now.Act.Label);
            StringAssert.StartsWith("No room: 25 t more to buy, 10 t free.", stage.Now.Trouble);
            stage.Press();
            Assert.AreEqual("Show what is aboard", stage.Now.Act.Label);

            // The money does not reach, and nothing is aboard to sell.
            (stage.Items, stage.Cargo, stage.Credits) = (string.Empty, 0, 10_000);
            stage.Feed();
            Assert.AreEqual(("buy 60 t of metal concentrate · 0 of 60 t aboard", "Short 11,900 cr: 60 t more to buy.", (string)null), stage.Says);
        });

        [Test]
        public void WhatAQuestWantsElsewhereIsNeverTheLotToSellFirst() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(64, "volatiles", 100);
            stage.Items = $"{TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 200)},{TradeCallStage.Lot("carbon_ore", "carbon ore, run-of-mine", 26, bid: 50)}";
            stage.Cargo = 86;
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "volatiles", 5, AtCeres));
            Assert.IsTrue(stage.Hud.TryResolveShopNeed(out var need, out _));
            StringAssert.Contains("Sell 60 t of metal concentrate here first", need.InTheWay(stage.Trade));
            StringAssert.Contains("Sell 26 t of carbon ore here first", need.InTheWay(stage.Trade, new[] { "metals" }), "the heaviest of the others");
            Assert.AreEqual("No room: 5 t more to buy, 0 t free.", need.InTheWay(stage.Trade, new[] { "metals", "carbon_ore" }));
        });

        [Test]
        public void GoodsInAShopThatWasNotRead_LeadToThatShop() => With(stage =>
        {
            (stage.Shops, stage.After) = ($"{TradeCallStage.Ore},{TradeCallStage.Ice}", "60");
            stage.Listings = TradeCallStage.Ask(63, "metals", 200, shop: "metals");
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "propellant", 45, AtCeres));
            stage.Open();
            Assert.AreEqual(("Your quest's reaction mass is at Ice and fuel, Exchange Hall.", "", "Open shop"), stage.Says);
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.Press();
            Assert.AreEqual((TacSimTradeView.ForSale, "ice"), (stage.Hud.Exchange.View, stage.Trade.OpenShopId));
            // In another shop a line over its rows says it.
            stage.Hud.ShowShop("metals");
            Assert.AreEqual(("buy 5 t of reaction mass · 40 of 45 t aboard", "", (string)null), stage.Says);

            // The whole board was read, and nobody has it. Any room of the port has the same board.
            stage.After = "null";
            stage.Hud.ShowShop(null);
            stage.Feed();
            Assert.AreEqual(("buy 5 t of reaction mass · 40 of 45 t aboard · nobody sells it here now", "", (string)null), stage.Says);
        });

        [Test]
        public void OnAnOlderServerTheGoodsOfAnotherRoomLeadThere() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(66, "provisions", 10);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "propellant", 45, AtCeres));
            stage.Open();
            Assert.AreEqual(("buy 5 t of reaction mass at the Exchange Hall · 40 of 45 t aboard", "", "Show the way"), stage.Says);
            // In the room itself the way leads nowhere.
            stage.Hud.QuestJournal.WayTo = _ => TacSimWay.Here;
            Assert.IsNull(stage.Now.Act);
            stage.Hud.QuestJournal.WayTo = _ => TacSimWay.Away(2);
            stage.Press();
            Assert.AreEqual((false, "room.c07_exchange"), (stage.Hud.IsTradePanelOpen, stage.WayTo));
        });

        [Test]
        public void APurchaseThatCountsAtAnotherPort_LeadsThereWhereSheCanClear() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(18, "industrial_parts", 520);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "industrial_parts", 20, AtStickney, @"{""have"":0,""need"":20}"));
            stage.Open();
            Assert.AreEqual(("20 t of yard fittings, bought at Stickney Yards · 0 of 20 t bought", "", "Sail to Stickney Yards"), stage.Says);
            PassageFeed.ClearsOnlyFor("titan");
            Assert.IsNull(stage.Now.Act);
            PassageFeed.ClearsOnlyFor("titan", "stickney");
            stage.Press();
            Assert.AreEqual((TradeTerminalTab.Sailing, "stickney", "stickney"), (stage.Hud.ActiveTradeTab, stage.Trade.PickedTrip, stage.Trade.SelectedDestinationPort));
            CollectionAssert.IsEmpty(stage.Sent, "nothing departs");

            // A sale there needs something to sell.
            HasQuest(stage, Step("market_sale", "industrial_parts", 20, AtStickney, @"{""have"":0,""need"":20}"));
            stage.Open();
            Assert.AreEqual(("20 t of yard fittings, sold at Stickney Yards · 0 of 20 t aboard", "", (string)null), stage.Says);
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("industrial_parts", "yard fittings, crated", 12), 12);
            stage.Feed();
            Assert.AreEqual(("20 t of yard fittings, sold at Stickney Yards · 12 of 20 t aboard", "", "Sail to Stickney Yards"), stage.Says);
        });

        [Test]
        public void ALoadForAnotherPortIsNotSoldHere_AndTheFlightSaysWhatItLacks() => With(stage =>
        {
            PassageFeed.Need("stickney", 51, 10);
            stage.Listings = $"{TradeCallStage.Bid(12, "metals", 210)},{TradeCallStage.Ask(65, "propellant", 40)},{TradeCallStage.Ask(66, "provisions", 10)}";
            (stage.Items, stage.Cargo, stage.Tank, stage.Stores) = (TradeCallStage.Lot("metals", "metal concentrate", 76, bid: 210), 76, 5, 4);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run));
            stage.Open();
            var says = stage.Says;
            StringAssert.IsMatch(@"^60 t of metal concentrate aboard for Stickney Yards\. Do not sell it here\. The flight lacks \d+ t of reaction mass and 6 crew-days of provisions\.$", says.Item1);
            Assert.AreEqual("Sail to Stickney Yards", says.Item3);
            // It is as much as the supplies of the trip are.
            StringAssert.Contains(says.Item1.Substring(says.Item1.IndexOf("lacks ") + 6).TrimEnd('.'), TacSimTradeTrip.Of(stage.Hud).TopUp.Names);

            (stage.Tank, stage.Stores) = (80, 60);
            stage.Feed();
            Assert.AreEqual("60 t of metal concentrate aboard for Stickney Yards. Do not sell it here.", stage.Now.Words);
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres), Step("trade", "metals", 60, Run));
            Assert.AreEqual("60 t of metal concentrate aboard for Stickney Yards, the purchase is not recorded yet. Do not sell it here.", stage.Now.Words);

            // Aboard nobody buys it anyway, and on her way there is no plan to make.
            (stage.Venue, stage.Aboard) = (null, "Ceres Freeport");
            stage.Feed();
            Assert.AreEqual(("60 t of metal concentrate aboard for Stickney Yards, the purchase is not recorded yet.", "", "Sail to Stickney Yards"), stage.Says);

            // On her way there is no plan to make, and nothing is missing any more.
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""sell""}"));
            (stage.Aboard, stage.ShipPort, stage.State, stage.Tank) = (string.Empty, null, "under_way", 2);
            stage.Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":60}";
            stage.Feed();
            Assert.AreEqual(("60 t of metal concentrate aboard for Stickney Yards.", "", (string)null), stage.Says);
            stage.Quests(TradeCallStage.Quest(TradeCallStage.Done, @",""turn_in_name"":""Jonas"",""ready_to_finish"":true,""next_room_entry"":""room.p07_receiving"",""next_room_name"":""Receiving Counter"""));
            Assert.AreEqual(("ready to turn in to Jonas, Receiving Counter, Stickney Yards", "", (string)null), stage.Says);
        });

        [Test]
        public void WithTheShipElsewhereOrNoneTheQuestStillSaysWhatItNeeds() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.ShipPort = "stickney_port";
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "propellant", 5, AtCeres, @"{""have"":0,""need"":5}"));
            stage.Open(TacSimTradeView.Wanted);
            Assert.AreEqual(("buy 5 t of reaction mass · 0 of 5 t bought", "", "Set the lot to 5"), stage.Says);
            stage.HasShip = false;
            stage.Feed();
            Assert.AreEqual(("buy 5 t of reaction mass · 0 of 5 t bought", "", "Set the lot to 5"), stage.Says);
            HasQuest(stage, Step("market_purchase", "metals", 5, AtStickney, @"{""have"":0,""need"":5}"));
            Assert.IsNull(stage.Now.Act, "without a ship nobody sails");
        });

        [Test]
        public void WhileTheBoardIsNotReadItSaysTheNeedAlone() => With(stage =>
        {
            HasQuest(stage, Step("market_purchase", "propellant", 5, AtCeres, @"{""have"":0,""need"":5}"));
            stage.Open();
            Assert.AreEqual(("buy 5 t of reaction mass · 0 of 5 t bought", "", (string)null), stage.Says);
            stage.Listings = string.Empty;
            stage.Feed();
            Assert.AreEqual(("buy 5 t of reaction mass · 0 of 5 t bought", "", (string)null), stage.Says);
        });

        [Test]
        public void AtThePortOfSaleItLeadsToTheHold() => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Listings = TradeCallStage.Bid(12, "metals", 280);
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 280), 60);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""sell""}"));
            stage.Open();
            Assert.AreEqual(("sell 60 t of metal concentrate here · 60 t aboard", "", "Show what is aboard"), stage.Says);
            stage.Press();
            Assert.AreEqual((TacSimTradeView.InHold, (TacSimAct)null), (stage.Hud.Exchange.View, stage.Now.Act));

            // A part is sold.
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 20, bid: 280), 20);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":40,""need"":60,""stage"":""sell""}"));
            StringAssert.EndsWith("sell 20 t of metal concentrate here · 20 t aboard · 40 of 60 t sold", stage.Now.Words);
            (stage.Items, stage.Cargo) = (string.Empty, 0);
            stage.Feed();
            stage.Open();
            Assert.IsNull(stage.Now.Act, "nothing of it is aboard");
        });

        [Test]
        public void ForTheRefitTheHoldIsEmptied_AndTheBandNamesWhatSellAllLeaves() => With(stage =>
        {
            (stage.Items, stage.Cargo) = ($"{TradeCallStage.Lot("metal_ore", "metal ore, run-of-mine", 13, bid: 70)},{TradeCallStage.Lot("tacsim.part.weapon.autocannon_30", "30 mm autocannon mount", 1)}", 14);
            stage.Feed();
            HasQuest(stage, TradeCallStage.Refit);
            stage.Open();
            Assert.AreEqual(("empty the hold first · 14 t left · \"Sell all\" leaves 30 mm autocannon mount: sold one at a time", "", "Show what is aboard"), stage.Says);
            stage.Press();
            Assert.IsNull(stage.Now.Act);

            // What nobody has said is no empty hold.
            (stage.Items, stage.Cargo, stage.KnowsHold) = (string.Empty, 0, false);
            stage.Trade.ResetSessionState();
            stage.Feed();
            Assert.AreEqual(("empty the hold first", "", (string)null), stage.Says);

            stage.KnowsHold = true;
            stage.Feed();
            Assert.AreEqual(("the hold is empty. The Co-op's yard says whether it refits the ship now.", "", "Show the Co-op yard"), stage.Says);
            stage.Press();
            Assert.AreEqual(TradeTerminalTab.Industry, stage.Hud.ActiveTradeTab);
        });

        private static string Survey(bool mined, string more = "") => TradeCallStage.Quest(
            $@"{{""id"":""scan"",""title"":""Scan"",""checked"":true,""live_ready"":true,""objective"":{{""kind"":""survey"",""mode"":""scan""}}}},
               {{""id"":""mine"",""title"":""Mine"",""checked"":{(mined ? "true" : "false")},""live_ready"":{(mined ? "true" : "false")},""objective"":{{""kind"":""surface_mine"",""commodity"":""carbon_ore"",""quantity"":1}}}}",
            $@",""introduction"":""Fly to Ahuna Flank."",""next_step"":""Scan""{more}");

        [Test]
        public void BeforeAFlightToALandingSiteItAsksForTheSupplies() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(65, "propellant", 40)},{TradeCallStage.Ask(66, "provisions", 10)}";
            PassageFeed.Need("commons", 6, 10);
            stage.Stores = 0;
            stage.Feed();
            stage.Quests(Survey(mined: false));
            stage.Open();
            stage.Hud.Exchange.SetLot(25);
            Assert.AreEqual(("buy 10 crew-days of voyage provisions before the flight · 0 of 10 crew-days aboard", "", "Set the lot to 10"), stage.Says);
            stage.Press();
            Assert.AreEqual(10, stage.Hud.Exchange.Lot);
        });

        [Test]
        public void ARigThatIsOutIsCalledBackWithOnePress_AndWhileItWorksItSaysSo() => With(stage =>
        {
            stage.Feed();
            stage.Hud.QuestJournal.ObserveRigStatus(JsonNode.Parse(@"{""rig"":{""slot"":1,""state"":""out""}}"));
            stage.Quests(Survey(mined: true, @",""ready_to_finish"":true"));
            stage.Open(TacSimTradeView.Spreads);
            Assert.AreEqual(("the carbon ore is still with the rig", "", "Recover rig"), stage.Says);
            Assert.AreEqual(TacSimKitKind.Quest, stage.Now.Act.Kind);
            stage.Press();
            stage.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1 recover go" }, stage.Sent, "once");
            StringAssert.Contains("Sent", stage.Hud.Exchange.Words);
            Time.unscaledTime += TacSimKitDesk.SentSeconds + 1f;

            stage.Trade.Rigs.ReadStatus(TacSimRigProgressTests.Status(1, "out", @"{ ""kind"": ""mine"", ""started_ic"": 0, ""due_ic"": 1680, ""k"": 1, ""cycles"": 1, ""ore"": ""carbon ore"" }")["rig"]);
            string why = stage.Hud.RigProgress.WhyNot(TacSimRecoverRig.Command);
            Assert.IsNotNull(why);
            var act = stage.Now.Act;
            Assert.AreEqual((false, why), (act.IsOn, act.Reason));
            Assert.IsFalse(stage.Button.interactable);
            StringAssert.Contains(why, stage.Hud.Exchange.Words, "the reason stands under the words, whole");
        });

        [Test]
        public void AQuestThatIsReadyOpensItsPageHere_AndElsewhereShowsTheWay() => With(stage =>
        {
            stage.Feed();
            string Ready(bool here, string room, string name) => TradeCallStage.Quest(TradeCallStage.Done,
                $@",""turn_in_name"":""Ilse Oduya-Brandt"",""ready_to_finish"":true,""can_finish_now"":{(here ? "true" : "false")},""turn_in_here"":{(here ? "true" : "false")},""finish_cmd"":""+quest/finish #9=x"",""next_room_entry"":""{room}"",""next_room_name"":""{name}""");
            stage.Quests(Ready(true, "room.c05_registry", "Registry & Co-op Desk"));
            stage.Open(TacSimTradeView.Spreads);
            Assert.AreEqual(("ready to turn in to Ilse Oduya-Brandt, Registry & Co-op Desk", "", "Turn in"), stage.Says);
            stage.Press();
            Assert.AreEqual((true, "a/quest.sample"), (stage.Hud.QuestJournal.IsQuestDialogOpen, stage.Hud.QuestJournal.DialogQuestKey));
            CollectionAssert.IsEmpty(stage.Sent, "the page has the last press");
            Assert.IsTrue(stage.Hud.IsTradePanelOpen, "the window comes back behind it");

            stage.Quests(Ready(false, "room.c05_registry", "Registry & Co-op Desk"));
            stage.Open();
            Assert.AreEqual("Show the way", stage.Now.Act.Label);
            stage.Press();
            Assert.AreEqual((false, "room.c05_registry"), (stage.Hud.IsTradePanelOpen, stage.WayTo));

            stage.Quests(Ready(false, "room.p07_receiving", "Receiving Counter"));
            stage.Open();
            Assert.AreEqual(("ready to turn in to Ilse Oduya-Brandt, Receiving Counter, Stickney Yards", "", "Sail to Stickney Yards"), stage.Says);
        });

        [Test]
        public void TheTrackedQuestSpeaksFirst_AndTheMarksInTheBoardAreAboutTheSameOne() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            stage.Feed();
            string other = TradeCallStage.Quest(Step("market_purchase", "metals", 60, AtCeres), title: "Another quest", key: "b/quest.other");
            string ready = TradeCallStage.Quest(TradeCallStage.Done, @",""turn_in_name"":""Ilse"",""ready_to_finish"":true,""can_finish_now"":true,""turn_in_here"":true,""finish_cmd"":""+quest/finish #9=x""");
            stage.Quests(ready, other);
            stage.Hud.QuestJournal.TrackQuest("a/quest.sample");
            stage.Open();
            Assert.AreEqual((TradeCallStage.Title, "Turn in"), (stage.Now.Title, stage.Now.Act.Label));
            Assert.AreEqual(0, stage.Hud.HighlightedQuestListingCount, "no row is marked for a quest that the band does not name");

            // The other one is tracked: it buys, and the one that is ready waits in the quick bar and in the Journal.
            stage.Hud.QuestJournal.TrackQuest("b/quest.other");
            Assert.AreEqual(("Another quest", TacSimTradeCallCase.Buy), (stage.Now.Title, stage.Now.Case));
            Assert.AreEqual(1, stage.Hud.HighlightedQuestListingCount);
            // It has nothing to say, so the one that is ready does.
            stage.Quests(ready, TradeCallStage.Quest(@"{""id"":""talk"",""title"":""Talk"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""contact""}}", title: "Another quest", key: "b/quest.other"));
            Assert.AreEqual((TradeCallStage.Title, "Turn in"), (stage.Now.Title, stage.Now.Act.Label));
        });

        [Test]
        public void OnTheRunsItSaysOnlyWhatIsNotAboutTheBoard() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Feed();
            stage.Quests(TradeCallStage.Quest(Step("market_purchase", "propellant", 45, AtCeres)),
                TradeCallStage.Quest(TradeCallStage.Done, @",""ready_to_finish"":true,""can_finish_now"":true,""finish_cmd"":""+quest/finish #9=x""", title: "Another quest", key: "b/quest.other"));
            stage.Open(TacSimTradeView.Spreads);
            Assert.IsNull(stage.Now, "and no other quest takes its place");
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.IsNotNull(stage.Now);
        });

        // ---- One word for all of it ---------------------------------------------------------------------------

        private const string Buying = @"{""have"":40,""need"":60,""stage"":""buy""}";
        private static TacSimHoldRow InHold(TradeCallStage stage, string good)
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.InHold);
            stage.Hud.DrawTerminal();
            return stage.Hud.HoldView.Rows.Single(row => row.Good == good);
        }

        private static int MarkedBids(TradeCallStage stage)
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.Hud.DrawTerminal();
            return stage.Hud.HighlightedQuestListingCount;
        }

        [Test]
        public void APartOfALoadIsNeverMarkedForABuyerAtAThirdPort() => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("luna", "luna_port");
            stage.Listings = TradeCallStage.Bid(12, "metals", 200);
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 40, bid: 200), 40);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres, @"{""have"":40,""need"":60}"), Step("trade", "metals", 60, Run, Buying));
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.AreEqual(TacSimTradeView.ForSale, stage.Hud.Exchange.View, "the quest sells nothing here, so the window does not open on the hold");
            Assert.AreEqual(("20 t of metal concentrate, bought at Ceres Freeport · 40 of 60 t bought", "", "Sail to Ceres Freeport"), stage.Says);
            Assert.AreEqual("ceres", TacSimTradeTrip.Of(stage.Hud).Port, "the supplies are for the same flight");
            Assert.AreEqual(0, MarkedBids(stage));
            Assert.AreEqual((TacSimHoldNote.SellThere, "stickney"), (InHold(stage, "metals").Quest, InHold(stage, "metals").QuestPort));

            // All was bought, a part is sold where it counts, and a part of the rest is somewhere else.
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 20, bid: 200), 20);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":20,""need"":60,""stage"":""sell""}"));
            Assert.AreEqual(("40 t of metal concentrate, sold at Stickney Yards · 20 of 40 t aboard", "", "Sail to Stickney Yards"), stage.Says);
            Assert.AreEqual((0, false), (MarkedBids(stage), stage.Hud.QuestOnlySellsHere));

            // Where it is sold the same part is marked, ashore and aboard, although more is still to be bought.
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 40, bid: 200), 40);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres, @"{""have"":40,""need"":60}"), Step("trade", "metals", 60, Run, Buying));
            Assert.AreEqual("sell 60 t of metal concentrate here · 40 of 60 t aboard · 40 of 60 t bought", stage.Now.Words);
            Assert.AreEqual((1, true), (MarkedBids(stage), stage.Hud.QuestOnlySellsHere));
            (stage.Venue, stage.Aboard, stage.Listings) = (null, "Stickney Yards", string.Empty);
            stage.Feed();
            Assert.AreEqual(TacSimTradeCallCase.Sell, stage.Now.Case);
            // Back where the run begins the rest is bought, also while the player is aboard.
            (stage.ShipPort, stage.Aboard) = ("ceres_port", "Ceres Freeport");
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, Buying));
            Assert.AreEqual("buy 20 t of metal concentrate · 40 of 60 t bought", stage.Now.Words);
        });

        [Test]
        public void WhatWasAboardBeforeTheQuestIsNotKeptForIt() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200)},{TradeCallStage.Bid(9, "metals", 180)}";
            (stage.Items, stage.Cargo) = ($"{TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 180)},{TradeCallStage.Lot("carbon_ore", "carbon ore, run-of-mine", 2, bid: 50)}", 62);
            stage.Feed();
            string none = @"{""have"":0,""need"":60,""stage"":""buy""}";
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres, @"{""have"":0,""need"":60}"), Step("trade", "metals", 60, Run, none));
            stage.Open();
            Assert.AreEqual("buy 60 t of metal concentrate · 0 of 60 t bought", stage.Now.Words);
            StringAssert.StartsWith("No room: 60 t more to buy, 24 t free.", stage.Now.Trouble);
            Assert.AreEqual(((TacSimHoldNote?)null, true), (InHold(stage, "metals").Quest, InHold(stage, "metals").InSellAll));
            CollectionAssert.DoesNotContain(stage.Hud.QuestJournal.CargoToKeep(), "metals");
            // As soon as something of it was bought for the quest, it is kept.
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""pending"":5,""stage"":""buy""}"));
            Assert.AreEqual((TacSimHoldNote.SellThere, false), (InHold(stage, "metals").Quest, InHold(stage, "metals").InSellAll));
        });

        [Test]
        public void TheNoteInTheHoldIsThatOfTheBand_AndAnotherQuestStillKeepsTheLot() => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Listings = TradeCallStage.Bid(9, "metals", 280);
            (stage.Items, stage.Cargo) = ($"{TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 280)},{TradeCallStage.Lot("carbon_ore", "carbon ore, run-of-mine", 2, bid: 50)}", 62);
            stage.Feed();
            string works = @"{""id"":""works"",""title"":""Refine"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""works_order"",""market"":""ceres"",""recipe"":""structural_alloys"",""runs"":4}}";
            foreach (string tracked in new[] { "a/quest.sample", "b/quest.works" })
            {
                stage.Quests(TradeCallStage.Quest(Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""sell""}")), TradeCallStage.Quest(works, title: "The works", key: "b/quest.works"));
                stage.Hud.QuestJournal.TrackQuest(tracked);
                stage.Open();
                Assert.AreEqual((TradeCallStage.Title, "sell 60 t of metal concentrate here · 60 t aboard"), (stage.Now.Title, stage.Now.Words));
                var row = InHold(stage, "metals");
                Assert.AreEqual((TacSimHoldNote.SellsHere, false), (row.Quest, row.InSellAll), "one press for the whole hold does not take what the works needs");
            }
        });

        [Test]
        public void WhatIsDoneAndNotRecordedHasItsWay() => With(stage =>
        {
            stage.Feed();
            const string met = @"{""id"":""sell"",""title"":""Sell it"",""checked"":false,""live_ready"":true,""objective"":{""kind"":""market_sale"",""market"":""ceres"",""commodity"":""structural_alloys"",""quantity"":16}}";
            string Quest(string room, string name, bool isHere = false) => TradeCallStage.Quest(met, $@",""next_room_entry"":""{room}"",""next_room_name"":""{name}"",""can_check_now"":{(isHere ? "true" : "false")}");
            stage.Quests(Quest("room.c08_chandlery", "Co-op Chandlery"), TradeCallStage.Quest(TradeCallStage.Done, @",""ready_to_finish"":true,""can_finish_now"":true,""finish_cmd"":""+quest/finish #9=x""", title: "Another quest", key: "b/quest.other"),
                TradeCallStage.Quest(Step("market_purchase", "propellant", 45, AtCeres), title: "A third quest", key: "c/quest.third"));
            stage.Hud.QuestJournal.TrackQuest("a/quest.sample");
            stage.Open(TacSimTradeView.Spreads);
            Assert.AreEqual((TradeCallStage.Title, TacSimTradeCallCase.Record), (stage.Now.Title, stage.Now.Case), "no other quest takes its place");
            Assert.AreEqual(("done, and still to be recorded at the Co-op Chandlery", "", "Show the way"), stage.Says);
            stage.Press();
            Assert.AreEqual((false, "room.c08_chandlery"), (stage.Hud.IsTradePanelOpen, stage.WayTo));

            stage.Quests(Quest("room.p07_receiving", "Receiving Counter"));
            stage.Open();
            Assert.AreEqual(("done, and still to be recorded at the Receiving Counter, Stickney Yards", "", "Sail to Stickney Yards"), stage.Says);
            stage.Quests(Quest("room.c07_exchange", "Exchange Hall", isHere: true));
            Assert.AreEqual(("done, and still to be recorded here", "", "Verify"), stage.Says);
            stage.Press();
            Assert.AreEqual((true, "a/quest.sample"), (stage.Hud.QuestJournal.IsQuestDialogOpen, stage.Hud.QuestJournal.DialogQuestKey));
            CollectionAssert.IsEmpty(stage.Sent, "the page has the press");
        });

        [Test]
        public void AfterTheLastSaleTheBandWaitsForThePayment() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Feed();
            stage.Quests(TradeCallStage.Quest(Step("market_sale", "structural_alloys", 16, AtCeres, @"{""have"":4,""need"":16,""pending"":12}")), TradeCallStage.Quest(Step("market_purchase", "propellant", 45, AtCeres), title: "Another quest", key: "b/quest.other"));
            stage.Hud.QuestJournal.TrackQuest("a/quest.sample");
            stage.Open();
            Assert.AreEqual((TradeCallStage.Title, ("structural alloy stock · Sold, payment settling...", "", (string)null)), (stage.Now.Title, stage.Says));
            Assert.AreEqual(0, stage.Hud.HighlightedQuestListingCount, "no row is marked for a quest that the band does not name");
        });

        [Test]
        public void SuppliesAreMarkedByWhatTheFlightLacks_AlsoWithSomeAboard() => With(stage =>
        {
            PassageFeed.Need("commons", 6, 8);
            stage.Shops = $"{TradeCallStage.Ore},{TradeCallStage.Ice}";
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200, shop: "metals")},{TradeCallStage.Ask(65, "propellant", 40, shop: "ice")},{TradeCallStage.Ask(66, "provisions", 10, shop: "ice")}";
            (stage.Tank, stage.Stores) = (2, 60);
            stage.Feed();
            stage.Quests(Survey(mined: false));
            stage.Open(shop: "metals");
            Assert.AreEqual(("buy 4 t of reaction mass before the flight · 2 of 6 t aboard", "", (string)null), stage.Says);
            StringAssert.Contains("Your quest's reaction mass is at Ice and fuel, Exchange Hall. | Open shop", stage.Hud.Exchange.Words);
            Assert.AreEqual("tank 2/80 t", Amber(stage));
            stage.Hud.ShowShop(null);
            stage.Hud.Exchange.SetLot(25);
            Assert.AreEqual("Set the lot to 4", stage.Now.Act.Label);
            Assert.AreEqual((1, 65UL), (stage.Hud.HighlightedQuestListingCount, stage.Hud.FirstExchangeListingIdSnapshot), "the shop of it stands first");
            StringAssert.Contains("for the quest: 4 t to buy for the flight", stage.Hud.FirstExchangeListingTextSnapshot);
            stage.Press();
            Assert.AreEqual(4, stage.Hud.Exchange.Lot);

            // Both are short, and the band names both.
            stage.Stores = 3;
            stage.Feed();
            Assert.AreEqual(2, stage.Hud.HighlightedQuestListingCount);
            Assert.AreEqual("buy 5 crew-days of voyage provisions before the flight · 3 of 8 crew-days aboard · also 4 t of reaction mass", stage.Now.Words);
            Assert.AreEqual("stores 3 d", Amber(stage));
            // In a shop that has one of them the band is about that one.
            string both = stage.Listings;
            stage.Listings = $"{TradeCallStage.Ask(65, "propellant", 40, shop: "ice")},{TradeCallStage.Ask(66, "provisions", 10, shop: "metals")}";
            stage.Feed();
            stage.Hud.ShowShop("ice");
            StringAssert.StartsWith("buy 4 t of reaction mass before the flight", stage.Now.Words);
            Assert.AreEqual("tank 2/80 t", Amber(stage));
            stage.Hud.ShowShop("metals");
            StringAssert.StartsWith("buy 5 crew-days of voyage provisions before the flight", stage.Now.Words);
            stage.Hud.ShowShop(null);
            stage.Listings = both;
            // With the ship elsewhere nothing more comes aboard.
            stage.ShipPort = "stickney_port";
            stage.Feed();
            Assert.AreEqual((0, (string)null), (stage.Hud.HighlightedQuestListingCount, Amber(stage)));

            // Only one of the two is for sale here, in a shop that was not read. The band names that one with its own shop.
            (stage.ShipPort, stage.After, stage.Tank, stage.Stores) = ("ceres_port", "60", 2, 60);
            stage.Listings = TradeCallStage.Ask(63, "metals", 200, shop: "metals");
            stage.Feed();
            Assert.AreEqual(("Your quest's reaction mass is at Ice and fuel, Exchange Hall.", "Open shop"), (stage.Now.Words, stage.Now.Act.Label));
        });

        /// <summary>The part of the line of the ship that is marked, or null.</summary>
        private static string Amber(TradeCallStage stage) =>
            TacSimTerminalWords.Of(TradeTerminalTab.Exchange, TacSimTradeView.ForSale, default, stage.Trade, stage.Hud.NeedOfTheShip, 0f) is { QuestPart: { } part } head ? head.ShipLine.Substring(part.From, part.Length) : null;

        [Test]
        public void AnActOfTheBandLeavesNoSearchThatHidesItsGoods() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200)},{TradeCallStage.Ask(65, "propellant", 40)}";
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("carbon_ore", "carbon ore, run-of-mine", 86), 86);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "propellant", 45, AtCeres));
            stage.Open();
            stage.Hud.Exchange.SetLot(25);
            stage.Hud.Exchange.Find("metal");
            Assert.AreEqual(0, stage.Hud.HighlightedQuestListingCount);
            stage.Press();
            Assert.AreEqual((string.Empty, 5, 1), (stage.Hud.Exchange.Search, stage.Hud.Exchange.Lot, stage.Hud.HighlightedQuestListingCount));

            // The hold is full, and the lot that is in the way has another name.
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres));
            stage.Hud.Exchange.Find("metal");
            Assert.AreEqual("Show what is aboard", stage.Now.Act.Label);
            stage.Press();
            Assert.AreEqual((TacSimTradeView.InHold, string.Empty), (stage.Hud.Exchange.View, stage.Hud.Exchange.Search));
            // The player's own pick keeps it.
            stage.Hud.Exchange.Find("ore");
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.AreEqual("ore", stage.Hud.Exchange.Search);
        });

        [Test]
        public void WithoutTheShipARunIsNotBoughtHere_AndAtSeaItsPortIsNamed() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200)},{TradeCallStage.Ask(64, "industrial_parts", 520)}";
            stage.ShipPort = "stickney_port";
            stage.Feed();
            string none = @"{""have"":0,""need"":60,""stage"":""buy""}";
            HasQuest(stage, Step("trade", "metals", 60, Run, none));
            stage.Open();
            Assert.AreEqual(("60 t of metal concentrate, bought here once your ship is here · 0 of 60 t bought", "", (string)null), stage.Says);
            Assert.AreEqual(0, stage.Hud.HighlightedQuestListingCount);
            // The ship is where the goods are, and the player is not.
            HasQuest(stage, Step("trade", "industrial_parts", 20, @"""origin"":""stickney"",""destination"":""ceres""", @"{""have"":0,""need"":20,""stage"":""buy""}"));
            Assert.AreEqual("20 t of yard fittings, bought at Stickney Yards · 0 of 20 t bought", stage.Now.Words);
            Assert.AreEqual(0, stage.Hud.HighlightedQuestListingCount);

            (stage.Venue, stage.ShipPort, stage.State, stage.Listings) = (null, null, "under_way", string.Empty);
            stage.Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":60}";
            stage.Feed();
            Assert.AreEqual(("20 t of yard fittings, bought at Stickney Yards · 0 of 20 t bought", "", (string)null), stage.Says);
            Assert.IsNull(Amber(stage));
        });

        // ---- Without the ship ---------------------------------------------------------------------------------

        /// <summary>The houses of a port buy only out of a hold that lies there, so goods in the locker make no difference.</summary>
        [Test]
        public void WithTheShipElsewhereNothingIsSoldHereForTheQuest([Values("trade", "market_sale")] string kind, [Values(0, 60)] int inTheLocker, [Values("elsewhere", "under way")] string ship) => With(stage =>
        {
            bool isLying = ship == "elsewhere";
            (stage.Venue, stage.ShipPort, stage.State) = ("stickney", isLying ? "ceres_port" : null, isLying ? "docked" : "under_way");
            if (!isLying) stage.Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":60}";
            stage.Shops = TradeCallStage.Ore;
            stage.Listings = TradeCallStage.Bid(12, "metals", 280, shop: "metals");
            if (inTheLocker > 0) stage.Locker = TradeCallStage.Lot("metals", "metal concentrate", inTheLocker, bid: 280);
            string step = kind == "trade" ? Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""sell""}") : Step("market_sale", "metals", 60, AtStickney, @"{""have"":0,""need"":60}");
            foreach (var (aboard, says) in new[] { (60, "60 t aboard"), (35, "35 of 60 t aboard"), (0, "0 of 60 t aboard") })
            {
                (stage.Items, stage.Cargo) = (aboard == 0 ? string.Empty : TradeCallStage.Lot("metals", "metal concentrate", aboard), aboard);
                stage.Feed();
                HasQuest(stage, step);
                stage.Hud.OpenTerminal(TradeTerminalTab.Exchange);
                Assert.AreNotEqual(TacSimTradeView.InHold, stage.Hud.Exchange.View, "it sells nothing here");
                Assert.AreEqual(($"60 t of metal concentrate, sold here once your ship is here · {says}", "", (string)null), stage.Says);
                Assert.AreEqual((0, false, false, (string.Empty, false, 0)), (MarkedBids(stage), stage.Hud.QuestOnlySellsHere, stage.Hud.QuestSellsInOpenShop, stage.Hud.QuestOfTheCounter(stage.Trade.Listings, "metals")));
                Assert.IsNull(stage.Hud.QuestRow("metals"));
                if (aboard > 0) Assert.AreEqual((TacSimHoldNote.SellThere, "stickney"), (InHold(stage, "metals").Quest, InHold(stage, "metals").QuestPort));
            }
        });

        [Test]
        public void WhileNobodySaysWhereTheShipIs_TheSaleIsHere_AndWhenSheIsClearedToLeaveItIsNot() => With(stage =>
        {
            stage.Venue = "stickney";
            stage.HasShip = false;
            stage.Listings = TradeCallStage.Bid(12, "metals", 280);
            stage.Feed();
            HasQuest(stage, Step("market_sale", "metals", 60, AtStickney, @"{""have"":0,""need"":60}"));
            stage.Open();
            Assert.AreEqual(("sell 60 t of metal concentrate here · 0 of 60 t aboard", "", (string)null), stage.Says);
            Assert.AreEqual(1, MarkedBids(stage));

            (stage.HasShip, stage.ShipPort) = (true, "stickney_port");
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 280), 60);
            stage.Feed();
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.AreEqual(("sell 60 t of metal concentrate here · 60 t aboard", "", "Show what is aboard"), stage.Says);
            stage.Voyage = @"{""status"":""departing"",""origin"":""Stickney Yards"",""destination"":""Ceres Freeport""}";
            stage.Feed();
            Assert.AreEqual(("60 t of metal concentrate, sold here, but your ship is cleared to leave · 60 t aboard", "", (string)null), stage.Says);
            Assert.AreEqual((0, false, TacSimHoldNote.SellThere), (MarkedBids(stage), stage.Hud.QuestOnlySellsHere, InHold(stage, "metals").Quest));
        });

        [Test]
        public void AnOlderServerDoesNotNameThePort_AndWithoutTheShipItIsNotHere() => With(stage =>
        {
            stage.ShipPort = "stickney_port";
            stage.Listings = TradeCallStage.Bid(12, "metals", 280);
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60), 60);
            stage.Feed();
            HasQuest(stage, @"{""id"":""sell_metals"",""title"":""Sell 60 metals"",""instructions"":"""",""checked"":false,""live_ready"":false}");
            stage.Open();
            Assert.AreEqual(("sell 60 t of metal concentrate · 60 t aboard", "", (string)null), stage.Says);
            Assert.AreEqual(0, MarkedBids(stage));
        });

        /// <summary>What is bought for a run without the ship does not count, so the tracker and the page do not lead to a counter either.</summary>
        [Test]
        public void ARunIsNotBoughtWhereTheShipIsNot_AlsoByTheTracker() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            stage.Feed();
            stage.Hud.QuestJournal.ObserveRoom("#110", "room.c07_exchange");
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""buy""}"));
            var quest = stage.Hud.QuestJournal.GetTrackedActiveQuest();
            (string, bool, string) Leads() => (stage.Hud.QuestJournal.TrackerActionLabelSnapshot, stage.Hud.QuestJournal.TradesIn(stage.Trade, "room.c07_exchange"), stage.Hud.QuestJournal.RowsOf(quest)[0].Act?.Label);
            Assert.AreEqual(("Open shop", true, "Open shop"), Leads());
            stage.ShipPort = "stickney_port";
            stage.Feed();
            Assert.AreEqual(("Open quest", false, (string)null), Leads());
        });

        /// <summary>The purchase of that load can be a step of its own. A purchase that no run waits for counts out of the locker too.</summary>
        [Test]
        public void APurchaseForARunWaitsForTheShipToo([Values("elsewhere", "under way")] string ship) => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            (stage.Credits, stage.Limit) = (90_000_000L, 900);
            stage.Feed();
            var journal = stage.Hud.QuestJournal;
            journal.ObserveRoom("#110", "room.c07_exchange");
            string buys = Step("market_purchase", "metals", 60, AtCeres, @"{""have"":0,""need"":60}"), run = Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""buy""}");
            (string, string, string, bool, string) Says() => (stage.Now.Words, stage.Now.Act?.Label, journal.TrackerActionLabelSnapshot, journal.TradesIn(stage.Trade, "room.c07_exchange"), journal.RowsOf(journal.GetTrackedActiveQuest())[0].Act?.Label);
            var isBought = ("buy 60 t of metal concentrate · 0 of 60 t bought", "Set the lot to 60", "Open shop", true, "Open shop");
            HasQuest(stage, $"{buys},{run}");
            stage.Open(TacSimTradeView.InHold);
            Assert.AreEqual(isBought, Says());

            (stage.ShipPort, stage.State) = ship == "elsewhere" ? ("stickney_port", "docked") : (null, "under_way");
            if (ship != "elsewhere") stage.Voyage = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":60}";
            stage.Feed();
            Assert.AreEqual(("60 t of metal concentrate, bought here once your ship is here · 0 of 60 t bought", (string)null, "Open quest", false, (string)null), Says());
            HasQuest(stage, buys);
            Assert.AreEqual(isBought, Says());
        });

        /// <summary>What the works made goes only into the hold of a ship that lies there and is not cleared to leave. Goods for an order can come from elsewhere.</summary>
        [Test]
        public void WhatTheWorksMadeWaitsForTheShip([Values("elsewhere", "cleared")] string ship) => With(stage =>
        {
            if (ship == "elsewhere") stage.ShipPort = "stickney_port";
            else stage.Voyage = @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}";
            stage.Feed();
            var journal = stage.Hud.QuestJournal;
            journal.ObserveRoom("#1", "room.c08_chandlery");
            stage.Open();
            (string, string, string, bool, string) Says() => (stage.Now.Words, stage.Now.Act?.Label, journal.TrackerActionLabelSnapshot, journal.WantsWorksIn("room.c08_chandlery"), journal.RowsOf(journal.GetTrackedActiveQuest())[0].Act?.Label);
            stage.Quests(Order(Count(0, 5, "collect")));
            string later = ship == "elsewhere" ? " once your ship is here" : ", but your ship is cleared to leave";
            Assert.AreEqual(($"collect 20 t of metals{later} · 0 of 5 runs collected", (string)null, "Open quest", false, (string)null), Says());
            stage.Quests(Order(Count(0, 5, "supply")));
            Assert.AreEqual(("bring the rest of the metal ore to the works · 0 of 5 runs collected", "Open works", "Open works", true, "Open works"), Says());
        });

        // ---- With a ship that is cleared to leave -------------------------------------------------------------

        private const string Leaving = @"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}";

        /// <summary>
        /// The server refuses every purchase of goods then, also with an open locker, and also one that would count out of it (`HOLD_CLEARED`). The band,
        /// the rows, the counter, the desk, the page and the tracker say so, and none of them has an act for it.
        /// </summary>
        [Test]
        public void WhileSheIsClearedToLeaveNothingIsBoughtForTheQuest([Values("trade", "market_purchase", "both")] string kind, [Values] bool hasLocker, [Values("metals", "propellant")] string good) => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, good, 200);
            (stage.Credits, stage.Limit, stage.Tank) = (90_000_000L, 900, 0);
            if (hasLocker) stage.Locker = TradeCallStage.Lot("volatiles", "water ice", 1);
            stage.Feed();
            var journal = stage.Hud.QuestJournal;
            journal.ObserveRoom("#110", "room.c07_exchange");
            string purchase = Step("market_purchase", good, 60, AtCeres, @"{""have"":0,""need"":60}"), run = Step("trade", good, 60, Run, @"{""have"":0,""need"":60,""stage"":""buy""}");
            HasQuest(stage, kind == "both" ? $"{purchase},{run}" : kind == "trade" ? run : purchase);
            string name = good == "metals" ? "metal concentrate" : "reaction mass";
            (string, string, string, bool, string, int, (string, bool, int)) Says() => (stage.Now.Words, stage.Now.Act?.Label, journal.TrackerActionLabelSnapshot, journal.TradesIn(stage.Trade, "room.c07_exchange"),
                journal.RowsOf(journal.GetTrackedActiveQuest())[0].Act?.Label, stage.Hud.HighlightedQuestListingCount, stage.Hud.QuestOfTheCounter(stage.Trade.Listings, null));
            stage.Open();
            stage.Hud.Exchange.SetLot(1);
            Assert.AreEqual(($"buy 60 t of {name} · 0 of 60 t bought", "Set the lot to 60", "Open shop", true, "Open shop", 1, (good, false, 60)), Says());

            stage.Voyage = Leaving;
            stage.Feed();
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.AreEqual(($"60 t of {name}, bought here, but your ship is cleared to leave · 0 of 60 t bought", (string)null, "Open quest", false, (string)null, 0, (string.Empty, false, 0)), Says());
            Assert.AreEqual("Bought here, but your ship is cleared to leave: 60 t more to buy.", journal.ShownCard.Next);
            Assert.IsNull(Amber(stage));
            var act = TacSimTradeActs.Buy(stage.Trade, stage.Trade.Listings[0], 60);
            Assert.AreEqual((TacSimTradeActs.Cleared, false), (act.Label, act.IsOn), "as the button beside the row");

            // From aboard it is the same port and the same ship.
            (stage.Venue, stage.Aboard, stage.Listings, stage.Locker) = (null, "Ceres Freeport", string.Empty, string.Empty);
            stage.Feed();
            Assert.AreEqual($"60 t of {name}, bought here, but your ship is cleared to leave · 0 of 60 t bought", stage.Now.Words);
        });

        [Test]
        public void WhatIsAboardAlreadyIsNotHeldByTheClearance_NorIsWhatIsBoughtAtAnotherPort() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            stage.Voyage = Leaving;
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres, @"{""have"":0,""need"":60,""pending"":60}"));
            stage.Open();
            Assert.AreEqual("metal concentrate · Bought, payment settling...", stage.Now.Words);
            HasQuest(stage, Step("market_purchase", "metals", 60, AtStickney, @"{""have"":0,""need"":60}"));
            Assert.AreEqual("60 t of metal concentrate, bought at Stickney Yards · 0 of 60 t bought", stage.Now.Words);
            // Without a word where it is bought, it is here.
            HasQuest(stage, @"{""id"":""buy_metals"",""title"":""Buy 60 metals"",""instructions"":"""",""checked"":false,""live_ready"":false}");
            Assert.AreEqual(("60 t of metal concentrate, bought here, but your ship is cleared to leave · 0 of 60 t aboard", (string)null), (stage.Now.Words, stage.Now.Act?.Label));
        });

        /// <summary>The fuel is taken out of the tank when she is cleared, so an empty tank is no reason to buy some.</summary>
        [Test]
        public void SheTakesNoSuppliesEither() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(65, "propellant", 40)},{TradeCallStage.Ask(66, "provisions", 10)}";
            (stage.Tank, stage.Stores) = (0, 0);
            stage.Feed();
            stage.Quests(Survey(mined: false));
            stage.Open();
            Assert.AreEqual(TacSimTradeCallCase.Restock, stage.Now.Case);
            Assert.AreEqual(2, stage.Hud.HighlightedQuestListingCount);
            stage.Voyage = Leaving;
            stage.Feed();
            Assert.AreNotEqual(TacSimTradeCallCase.Restock, stage.Now?.Case);
            Assert.AreEqual((0, (string)null), (stage.Hud.HighlightedQuestListingCount, Amber(stage)));
            Assert.IsFalse(stage.Hud.QuestJournal.TryGetOriginPortRestockNeed(stage.Hud.QuestJournal.GetTrackedActiveQuest(), out _));
        });

        // ---- What a person trades -----------------------------------------------------------------------------

        private const string Selling = @"{""have"":0,""need"":60,""stage"":""sell""}";

        /// <summary>A sale to a person counts for no quest. The best bid is that of a person, and the quest goes by that of the house.</summary>
        [Test]
        public void TheQuestGoesByTheBestBidThatCounts_AndNotByThatOfAPerson() => With(stage =>
        {
            (stage.Venue, stage.ShipPort, stage.Shops) = ("stickney", "stickney_port", TradeCallStage.Ore);
            stage.Listings = $"{TradeCallStage.Bid(11, "metals", 270, shop: "metals", party: "organization")},{TradeCallStage.Bid(12, "metals", 280, shop: "metals", party: "house")},{TradeCallStage.Bid(13, "metals", 300, shop: "metals", party: "person")}";
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 300, listing: 13, party: "person"), 60);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, Selling));
            stage.Open(TacSimTradeView.Wanted);
            Assert.AreEqual("sell 60 t of metal concentrate here · 60 t aboard", stage.Now.Words);
            Assert.AreEqual(2, MarkedBids(stage), "each row that counts, and not that of the person");
            Assert.AreNotEqual(13UL, stage.Hud.QuestRow("metals").ListingId);
            Assert.AreEqual(("metals", true, 0), stage.Hud.QuestOfTheCounter(stage.Trade.Listings, "metals"));

            var row = InHold(stage, "metals");
            Assert.AreEqual((TacSimHoldNote.SellsHere, 12UL, 13UL, 1_680_000L), (row.Quest, row.Bid.ListingId, row.PaysMore.ListingId, row.NetMinor));
            Assert.IsFalse(row.InSellAll, "the run would go into the best bid, and that sale does not count");
            StringAssert.Contains("the quest sells it here · a person pays 300 cr, and that does not count", stage.Hud.HoldView.Words);
            Time.unscaledTime += 0.6f;
            stage.Hud.HoldView.ButtonOf("metals", all: true).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 12=all" }, stage.Sent, "the sale beside the mark counts");

            // Without a quest for them the goods bring what they bring.
            stage.Quests();
            Assert.AreEqual((13UL, (MarketListingRow)null), (InHold(stage, "metals").Bid.ListingId, InHold(stage, "metals").PaysMore));
        });

        /// <summary>The words before the sale of the whole hold are true after it: it sells all that it names, and leaves what the person bids for.</summary>
        [TestCase("person", 2)]
        [TestCase("house", 3)]
        public void TheSaleOfTheHoldLeavesTheGoodsOfTheQuestToTheirOwnButton_WhereAPersonBidsMost(string best, int lots) => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Listings = $"{TradeCallStage.Bid(12, "metals", 280, party: "house")},{TradeCallStage.Bid(13, "metals", 300, party: best)},{TradeCallStage.Bid(14, "carbon_ore", 50)},{TradeCallStage.Bid(15, "volatiles", 60)}";
            (stage.Items, stage.Cargo) = ($"{TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 300, listing: 13, party: best)},{TradeCallStage.Lot("carbon_ore", "carbon ore, run-of-mine", 2, bid: 50, listing: 14)},{TradeCallStage.Lot("volatiles", "water ice", 4, bid: 60, listing: 15)}", 66);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, Selling));
            stage.Open(TacSimTradeView.InHold);
            var all = stage.Hud.HoldView.SellAll;
            StringAssert.StartsWith($"Sell all {lots} lots", all.Label);
            for (int press = 0; press < 2; press++)
            {
                Time.unscaledTime += 1f;
                all.Button.onClick.Invoke();
                if (press == 0) Assert.AreEqual(best == "person", TacSimHoldSales.Deed(stage.Hud.HoldView.Rows).EndsWith("The metal concentrate stays aboard."));
            }
            string[] ofTheRun = { "+market/sell 13=all", "+market/sell 14=all", "+market/sell 15=all" };
            CollectionAssert.AreEqual(ofTheRun.Skip(3 - lots), stage.Hud.BatchQueue.CommandsForTests);
            Assert.AreEqual(best == "person", stage.Hud.QuestJournal.CargoToKeep().Contains("metals"));
        });

        /// <summary>The refit wants the hold empty, and another quest sells the metals here. The bid of the house brings both on.</summary>
        [Test]
        public void TheRefitMarksTheBidOfTheHouse_AlsoWhereAPersonPaysMore() => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Listings = $"{TradeCallStage.Bid(12, "metals", 280, party: "house")},{TradeCallStage.Bid(13, "metals", 300, party: "person")}";
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 300, listing: 13, party: "person"), 60);
            stage.Feed();
            stage.Quests(TradeCallStage.Quest(TradeCallStage.Refit), TradeCallStage.Quest(Step("trade", "metals", 60, Run, Selling), title: "The run", key: "b/quest.run"));
            stage.Open(TacSimTradeView.Wanted);
            Assert.AreEqual(1, MarkedBids(stage));
        });

        [Test]
        public void WhereOnlyAPersonBuysNothingIsSoldHereForTheQuest([Values("trade", "market_sale")] string kind, [Values(false, true)] bool isTheHouseFull) => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Listings = TradeCallStage.Bid(13, "metals", 300, party: "person") + (isTheHouseFull ? "," + TradeCallStage.Bid(12, "metals", 280, quantity: 0, party: "house") : string.Empty);
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 300, listing: 13, party: "person"), 60);
            stage.Feed();
            var journal = stage.Hud.QuestJournal;
            journal.ObserveRoom("#210", "room.p08_exchange");
            HasQuest(stage, kind == "trade" ? Step("trade", "metals", 60, Run, Selling) : Step("market_sale", "metals", 60, AtStickney, @"{""have"":0,""need"":60}"));
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.AreEqual(TacSimTradeView.ForSale, stage.Hud.Exchange.View);
            Assert.AreEqual(("60 t of metal concentrate, sold here, but only a person buys now, and that does not count · 60 t aboard", "", (string)null), stage.Says);
            Assert.AreEqual((0, false, false, (string.Empty, false, 0)), (MarkedBids(stage), stage.Hud.QuestOnlySellsHere, journal.TradesIn(stage.Trade, "room.p08_exchange"), stage.Hud.QuestOfTheCounter(stage.Trade.Listings, null)));
            Assert.AreEqual("Sold here, but only a person buys now, and that does not count.", journal.ShownCard.Next);
            Assert.AreNotEqual("Sell here", journal.TrackerActionLabelSnapshot);
            Assert.AreNotEqual("Sell here", journal.RowsOf(journal.GetTrackedActiveQuest())[0].Act?.Label);

            // By hand it can be sold all the same, and "Sell all" leaves it.
            var row = InHold(stage, "metals");
            Assert.AreEqual((TacSimHoldNote.SellThere, "stickney", 13UL, false, true), (row.Quest, row.QuestPort, row.Bid.ListingId, row.InSellAll, row.Sells));
            StringAssert.Contains("the buyer here is a person, and that does not count", stage.Hud.HoldView.Words);
            // While a page of the board was not read, a house can stand on it.
            stage.After = "60";
            stage.Feed();
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            StringAssert.StartsWith("sell 60 t of metal concentrate here", stage.Now.Words);
            row = InHold(stage, "metals");
            Assert.AreEqual((TacSimHoldNote.SellsHere, false), (row.Quest, row.InSellAll), "and the bid of the person is not the one that counts");
        });

        [TestCase("house", true)]
        [TestCase("organization", true)]
        [TestCase("person", false)]
        public void EveryActLeadsToTheExchangeOnlyForASaleThatCounts(string party, bool leads) => With(stage =>
        {
            (stage.Venue, stage.ShipPort, stage.Listings) = ("stickney", "stickney_port", TradeCallStage.Bid(13, "metals", 300, party: party));
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 300, listing: 13, party: party), 60);
            stage.Feed();
            var journal = stage.Hud.QuestJournal;
            journal.ObserveRoom("#210", "room.p08_exchange");
            HasQuest(stage, TradeCallStage.Step("market_sale", "metals", 60, AtStickney, @"{""have"":0,""need"":60}", "room.p08_exchange", "Materials Exchange"));
            Assert.AreEqual((leads, leads ? "Sell here" : null), (journal.TrackerActionLabelSnapshot == "Sell here", journal.RowsOf(journal.GetTrackedActiveQuest())[0].Act?.Label));
            Assert.AreEqual(leads, journal.TryGetNpcQuestQuickAction(journal.GetTrackedActiveQuest(), out var kind, out _, out _) && kind == TacSimQuestJournal.NpcQuestQuickActionKind.DestSell);
            stage.Hud.OpenSailing(TacSimSailingPage.Departure);
            Assert.AreEqual(leads, stage.Hud.SailingQuestBannerText.Contains("sell 60 t of metal concentrate here"), stage.Hud.SailingQuestBannerText);
            Assert.AreEqual(leads ? "Open the Exchange" : string.Empty, stage.Hud.SailingQuestActionLabelSnapshot);
        });

        /// <summary>A purchase from a person counts for no quest either, whatever it costs.</summary>
        [Test]
        public void WhatAPersonSellsIsNeverBoughtForTheQuest() => With(stage =>
        {
            stage.Shops = TradeCallStage.Ore;
            stage.Credits = 90_000_000L;
            string ofPerson = TradeCallStage.Ask(63, "metals", 150, shop: "metals", party: "person");
            stage.Listings = $"{ofPerson},{TradeCallStage.Ask(64, "metals", 200, shop: "metals", party: "house")}";
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres, @"{""have"":0,""need"":60}"));
            stage.Open();
            Assert.AreEqual((1, 64UL, 64UL), (stage.Hud.HighlightedQuestListingCount, stage.Hud.FirstExchangeListingIdSnapshot, stage.Hud.QuestRow("metals").ListingId));
            stage.Listings = ofPerson;
            stage.Feed();
            Assert.AreEqual(("buy 60 t of metal concentrate · 0 of 60 t bought · only a person sells it here now, and that does not count for the quest", "", (string)null), stage.Says);
            Assert.AreEqual((0, 1), (stage.Hud.HighlightedQuestListingCount, stage.Hud.VisibleExchangeListingCardCount), "the row stays, without a mark");
            Assert.IsTrue(TacSimTradeActs.Buy(stage.Trade, stage.Trade.Listings[0], 5).IsOn, "and can be bought by hand");
        });

        // ---- What goes into the locker ------------------------------------------------------------------------

        /// <summary>The deed says it before the second press, for the run alone: a purchase that no run waits for counts out of the locker too.</summary>
        [Test]
        public void APurchaseIntoTheLockerSaysThatItDoesNotCountForTheRun() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200)},{TradeCallStage.Ask(64, "volatiles", 100)}";
            (stage.Credits, stage.ShipPort, stage.Locker) = (90_000_000L, "stickney_port", TradeCallStage.Lot("metals", "metal concentrate", 1));
            stage.Feed();
            stage.Open();
            string Bought(int id)
            {
                stage.Hud.SelectCustomTradeQuantity(1);
                stage.Hud.Sale.Desk.Forget();
                stage.Hud.SetSaleAmount((ulong)id, 1);
                stage.Hud.DrawTerminal();
                Time.unscaledTime += 0.6f;
                var button = stage.Hud.Sale.List.Table.ButtonOf($"{TacSimSaleBoard.RowName}{id}");
                button.Button.onClick.Invoke();
                Assert.AreEqual((TacSimKitState.Armed, 0), (button.State, stage.Sent.Count), "it asks once more");
                string line = button.Line;
                stage.Hud.Sale.Desk.Forget();
                return line.Replace("Press again to send: ", string.Empty);
            }
            string purchase = Step("market_purchase", "metals", 60, AtCeres, @"{""have"":0,""need"":60}"), run = Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""buy""}");
            const string not = "buys 1 t of metal concentrate for 200 cr. The goods go into your locker here and do not count for \"A sample quest\", which wants them bought into the hold of your ship.";
            HasQuest(stage, purchase);
            Assert.AreEqual("buys 1 t of metal concentrate for 200 cr", Bought(63));
            foreach (string steps in new[] { run, $"{purchase},{run}" })
            {
                HasQuest(stage, steps);
                Assert.AreEqual((not, "buys 1 t of water ice for 100 cr"), (Bought(63), Bought(64)));
            }
            // All of it was bought, and with the ship here the goods go into her hold.
            HasQuest(stage, Step("trade", "metals", 60, Run, Selling));
            Assert.AreEqual("buys 1 t of metal concentrate for 200 cr", Bought(63));
            HasQuest(stage, run);
            stage.ShipPort = "ceres_port";
            stage.Feed();
            Assert.AreEqual("buys 1 t of metal concentrate for 200 cr", Bought(63));
        });

        // ---- An order at the works ----------------------------------------------------------------------------

        private const string Works = "The works";
        private static string Count(int have, int pending, string stage) => $@"{{""have"":{have},""need"":5,""pending"":{pending},""stage"":""{stage}""}}";
        private static string Order(string progress, string recipe = "metals", string more = "") => TradeCallStage.Quest(
            $@"{{""id"":""mill"",""title"":""Have it milled"",""room_entry"":""room.c08_chandlery"",""room_name"":""Co-op Chandlery"",""checked"":false,""live_ready"":false,""progress"":{progress},""objective"":{{""kind"":""works_order"",""market"":""ceres"",""recipe"":""{recipe}"",""runs"":5}}}}{more}",
            title: Works, key: "b/quest.works");

        /// <summary>One order at the works of Ceres, as the feed of the works has it.</summary>
        private static JsonNode OrderRow(string phase, int done) => JsonNode.Parse($@"{{""id"":171,""recipe"":""metals"",""quantity"":5,""phase"":""{phase}"",""closed"":null,""at_current_port"":true,""is_requester"":true,""beneficiary"":{{""kind"":""object""}},
            ""progress_units"":{done},""total_units"":10,""bill"":[{{""good"":""metal_ore"",""required"":50,""delivered"":38,""shortfall"":{(phase == "booked" ? 12 : 0)}}}]}}");

        private static void Reads(TradeCallStage stage, params JsonNode[] orders) => BookFeed.Give(stage.Hud.QuestJournal.FollowFeeds, stage.Hud.QuestJournal.ReadFeeds, ("orders", BookFeed.List(orders)));

        [TestCase("order", 0, 0, null, "order 5 runs of metal ore milling{0} · 0 of 5 runs collected")]
        [TestCase("order", 2, 2, null, "order 1 run of metal ore milling{0} · 2 of 5 runs collected")]
        [TestCase("supply", 0, 5, "booked", "bring 12 t of metal ore to the works{0} · 0 of 5 runs collected")]
        [TestCase("supply", 0, 5, null, "bring the rest of the metal ore to the works{0} · 0 of 5 runs collected")]
        [TestCase("working", 0, 5, "running", "the works{0} is busy: ready in 15:00 · 0 of 5 runs collected")]
        [TestCase("working", 0, 5, null, "the works{0} is busy · 0 of 5 runs collected")]
        [TestCase("collect", 0, 5, "delivered", "collect 20 t of metals{0} · 0 of 5 runs collected")]
        public void AnOrderAtTheWorksHasTheWordsOfTheTracker_AndItsWay(string stage, int have, int pending, string phase, string words) => With(call =>
        {
            call.Listings = TradeCallStage.Ask(63, "metals", 200);
            call.Feed();
            call.Hud.QuestJournal.ObserveRoom("#1", "room.c08_chandlery");
            call.Quests(Order(Count(have, pending, stage)));
            if (phase != null) Reads(call, OrderRow(phase, 4));
            bool isBusy = stage == "working";
            // A moment passes before each press.
            (string, string, string) Says() => call.Says is var says ? (Regex.Replace(says.Item1, @"14:5\d", "15:00"), says.Item2, says.Item3) : default;
            foreach (TacSimTradeView view in Enum.GetValues(typeof(TacSimTradeView)))
            {
                call.Open(view);
                Assert.AreEqual((Works, TacSimTradeCallCase.Works, isBusy), (call.Now.Title, call.Now.Case, call.Now.CountsDown), $"{view}");
                Assert.AreEqual((string.Format(words, string.Empty), "", isBusy ? null : "Open works"), Says(), $"{view}");
            }
            string tracker = call.Hud.QuestJournal.ShownCard.Next;
            StringAssert.StartsWith(char.ToLowerInvariant(tracker[0]) + tracker.Substring(1), Says().Item1);

            // In another room of the port the way leads there.
            call.Hud.QuestJournal.ObserveRoom("#1", "room.c07_exchange");
            Assert.AreEqual((string.Format(words, string.Empty), "", isBusy ? null : "Show the way"), Says());

            // At another port the port of the works stands in it once, and at sea too.
            (call.Venue, call.ShipPort) = ("stickney", "stickney_port");
            call.Feed();
            call.Hud.QuestJournal.ObserveRoom("#1", "room.p08_exchange");
            Assert.AreEqual((string.Format(words, " at Ceres Freeport"), "", isBusy ? null : "Sail to Ceres Freeport"), Says());
            PassageFeed.ClearsOnlyFor("titan");
            Assert.IsNull(call.Now.Act);
            (call.Venue, call.ShipPort, call.State, call.Listings) = (null, null, "under_way", string.Empty);
            call.Voyage = @"{""status"":""under_way"",""origin"":""Stickney Yards"",""destination"":""Ceres Freeport"",""leg"":1,""legs"":1,""eta_real_seconds"":60}";
            call.Feed();
            Assert.AreEqual((string.Format(words, " at Ceres Freeport"), "", (string)null), Says());
        });

        [Test]
        public void ItsActOpensTheDeskOfTheWorks_OrTheWay_OrThePlan() => With(stage =>
        {
            stage.Feed();
            stage.Quests(Order(Count(0, 0, "order")));
            stage.Hud.QuestJournal.ObserveRoom("#1", "room.c08_chandlery");
            stage.Open(TacSimTradeView.Spreads);
            // The works leads the list again, as when the tracker opens it.
            var list = stage.Hud.EconomyPanels.IndustryListForTests.List;
            list.anchoredPosition = new Vector2(0f, 300f);
            stage.Press();
            Assert.AreEqual((true, TradeTerminalTab.Industry, 0f), (stage.Hud.IsTradePanelOpen, stage.Hud.ActiveTradeTab, list.anchoredPosition.y));
            stage.Hud.QuestJournal.ObserveRoom("#1", "room.c07_exchange");
            stage.Open();
            stage.Press();
            Assert.AreEqual((false, "room.c08_chandlery"), (stage.Hud.IsTradePanelOpen, stage.WayTo));
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Feed();
            stage.Open();
            stage.Press();
            Assert.AreEqual((TradeTerminalTab.Sailing, "ceres"), (stage.Hud.ActiveTradeTab, stage.Trade.PickedTrip));
            CollectionAssert.IsEmpty(stage.Sent, "none of it spends anything");
        });

        [Test]
        public void ItSaysNothingThatNobodyHasTold() => With(stage =>
        {
            stage.Feed();
            stage.Open();
            stage.Quests(Order("null"));
            Assert.IsNull(stage.Now, "a server that does not count");
            stage.Quests(Order(@"{""have"":0,""need"":5,""pending"":5,""stage"":null}"));
            Assert.IsNull(stage.Now, "an order that does not read");
            // A recipe that this build does not know has no goods.
            stage.Quests(Order(Count(0, 0, "order"), "sun_sails"));
            StringAssert.StartsWith("order 5 runs of sun sails · ", stage.Now.Words);
            stage.Quests(Order(Count(0, 5, "supply"), "sun_sails"));
            StringAssert.StartsWith("bring what the order still needs to the works · ", stage.Now.Words);
            stage.Quests(Order(Count(0, 5, "collect"), "sun_sails"));
            StringAssert.StartsWith("collect what the works made · ", stage.Now.Words);
        });

        [Test]
        public void TheTimeOfTheWorksGoesOn_AndOnlyTheBandIsDrawnForIt() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200)},{TradeCallStage.Ask(65, "propellant", 40)}";
            stage.Feed();
            stage.Quests(Order(Count(0, 5, "working")));
            Reads(stage, OrderRow("running", 4));
            stage.Open();
            StringAssert.StartsWith("the works is busy: ready in 15:00", stage.Now.Words);
            var clock = stage.Hud.GetComponentsInChildren<TacSimTradeCallClock>(true).Single();
            string Drawn() => clock.GetComponentsInChildren<Text>().First(text => text.text.Contains("the works")).text;
            void Passes(float seconds)
            {
                Time.unscaledTime += seconds;
                clock.On.Tick();
            }
            string before = Drawn();
            int drawings = stage.Hud.Sale.List.Drawings;
            float height = stage.Hud.Exchange.CallBox.sizeDelta.y;
            Passes(60f);
            Assert.AreNotEqual(before, Drawn());
            StringAssert.Contains("the works is busy: ready in 14:00", Drawn());
            Assert.AreEqual((drawings, height), (stage.Hud.Sale.List.Drawings, stage.Hud.Exchange.CallBox.sizeDelta.y), "the table is not drawn");
            Passes(3600f);
            StringAssert.EndsWith("the works is busy · 0 of 5 runs collected", Drawn());

            // Behind another window nothing is drawn, and what does not count does not change by itself.
            Reads(stage, OrderRow("running", 4));
            stage.Hud.DrawTerminal();
            before = Drawn();
            stage.Hud.CloseTradeTerminal();
            Passes(60f);
            stage.Hud.Terminal.SetOpen(true);
            Assert.AreEqual(before, Drawn());
            stage.Quests(Order(Count(0, 0, "order")));
            Assert.IsFalse(stage.Now.CountsDown);
        });

        [Test]
        public void TheStepAtTheWorksComesBeforeAnotherQuest_ButNotWhileThereIsOnlyToWait() => With(stage =>
        {
            stage.Listings = $"{TradeCallStage.Ask(63, "metals", 200)},{TradeCallStage.Ask(65, "propellant", 40)}";
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metal_ore", "metal ore, run-of-mine", 38, bid: 70), 38);
            stage.Feed();
            string other = TradeCallStage.Quest(Step("market_purchase", "propellant", 45, AtCeres, @"{""have"":40,""need"":45}"));
            void Has(string works, string second)
            {
                stage.Quests(works, second);
                stage.Hud.QuestJournal.TrackQuest("b/quest.works");
                stage.Open();
            }
            Has(Order(Count(0, 5, "supply")), other);
            Assert.AreEqual((Works, 0, (QuestTradeNeed?)null), (stage.Now.Title, stage.Hud.HighlightedQuestListingCount, stage.Hud.NeedOfTheShip));
            Assert.AreEqual((TacSimHoldNote.TheWorksNeedsIt, "ceres"), (InHold(stage, "metal_ore").Quest, InHold(stage, "metal_ore").QuestPort));

            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Has(Order(Count(0, 5, "working")), other);
            Assert.AreEqual((TradeCallStage.Title, "buy 5 t of reaction mass · 40 of 45 t bought", 1), (stage.Now.Title, stage.Now.Words, stage.Hud.HighlightedQuestListingCount));
            // What it trades at another port is nothing to do here.
            Has(Order(Count(0, 5, "working")), TradeCallStage.Quest(Step("market_purchase", "propellant", 45, AtStickney, @"{""have"":0,""need"":45}")));
            Assert.AreEqual((Works, "the works is busy · 0 of 5 runs collected", 0), (stage.Now.Title, stage.Now.Words, stage.Hud.HighlightedQuestListingCount));
            // The player tracks the other one, and the works waits.
            Has(Order(Count(0, 0, "order")), other);
            stage.Hud.QuestJournal.TrackQuest("a/quest.sample");
            Assert.AreEqual(TradeCallStage.Title, stage.Now.Title);
        });

        /// <summary>Another quest wants the metals sold at Stickney. The note is that of the step in the band.</summary>
        [Test]
        public void TheNoteInTheHoldIsForTheWorks_WhileTheBandIsAboutIt() => With(stage =>
        {
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60), 60);
            stage.Feed();
            foreach (var (progress, note, port) in new[] { (Count(0, 0, "order"), TacSimHoldNote.TheWorksNeedsIt, "ceres"), (Count(0, 5, "working"), TacSimHoldNote.SellThere, "stickney") })
            {
                stage.Quests(Order(progress, "structural_alloys"), TradeCallStage.Quest(Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""sell""}")));
                stage.Hud.QuestJournal.TrackQuest("b/quest.works");
                stage.Open();
                Assert.AreEqual((note, port), (InHold(stage, "metals").Quest, InHold(stage, "metals").QuestPort), progress);
                CollectionAssert.Contains(stage.Hud.QuestJournal.CargoToKeep(), "metals");
            }
        });

        [Test]
        public void WhatIsNextAtTheWorksComesBeforeTheFlightToTheGround() => With(stage =>
        {
            PassageFeed.Need("commons", 6, 8);
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Tank = 2;
            stage.Feed();
            // Without a count nobody knows what is next at the works, and the flight is.
            foreach (var (progress, which, marked) in new[] { ("null", TacSimTradeCallCase.Restock, 1), (Count(0, 0, "order"), TacSimTradeCallCase.Works, 0) })
            {
                stage.Quests(Order(progress, more: @",{""id"":""mine"",""title"":""Mine"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""surface_mine"",""commodity"":""carbon_ore"",""quantity"":1}}"));
                stage.Open();
                Assert.AreEqual((which, marked), (stage.Now.Case, stage.Hud.HighlightedQuestListingCount));
            }
        });

        // ---- The band -----------------------------------------------------------------------------------------

        [Test]
        public void TheMarkOfTheQuestHasOneSize() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(65, "propellant", 40);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "propellant", 45, AtCeres));
            stage.Open();
            stage.Hud.DrawTerminal();
            var marks = stage.Hud.Terminal.Root.GetComponentsInChildren<Image>().Where(image => image.sprite != null && image.sprite == TacSimBarParts.Of(TacSimBarParts.Shape.Diamond)).ToList();
            Assert.AreEqual(3, marks.Count, "in the band, in its row and in the line of the ship");
            foreach (var mark in marks) Assert.AreEqual((new Vector2(10f, 10f), (Color)TacSimPalette.Amber), (mark.rectTransform.sizeDelta, mark.color), mark.transform.parent.name);
        });

        [Test]
        public void TheBandGrowsWithItsWords_AndItsButtonStaysWhereItIs() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            stage.Feed();
            HasQuest(stage, Step("market_purchase", "metals", 60, AtCeres));
            stage.Open();
            stage.Hud.Exchange.SetLot(5);
            RectTransform Named(string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).First(one => one.name == name);
            var band = Named(TacSimTradeCallView.Name);
            var button = Named(TacSimTradeCallView.ActName + "_Box");
            Assert.AreEqual((new Vector2(1066f, 44f), -7f, 1066f - 12f), (band.sizeDelta, button.anchoredPosition.y, button.anchoredPosition.x + button.sizeDelta.x));
            var stood = button.anchoredPosition;

            // The money goes, and a line comes under the words. It is red, and the button does not move.
            stage.Credits = 1_100_000;
            stage.Items = TradeCallStage.Lot("carbon_ore", "carbon ore, run-of-mine", 5, bid: 50);
            stage.Cargo = 5;
            stage.Feed();
            StringAssert.Contains("Short 1,000 cr", stage.Now.Trouble);
            Assert.Greater(band.sizeDelta.y, 44f);
            Assert.AreEqual(stood.y, button.anchoredPosition.y);
            Assert.AreEqual(1066f - 12f, button.anchoredPosition.x + button.sizeDelta.x);
            var under = Named(TacSimTradeCallView.Name).GetComponentsInChildren<Text>().First(text => text.text.StartsWith("Short "));
            Assert.LessOrEqual(under.rectTransform.sizeDelta.x, button.anchoredPosition.x, "the words end before the button");
            Assert.AreEqual(stage.Hud.Terminal.BodyHeight - 46f - 10f - band.sizeDelta.y, stage.Hud.Exchange.Into.sizeDelta.y, 0.01f);
        });

        [Test]
        public void ALongNameWrapsAndIsNeverCut_AndAMarkInItIsNoMarkup() => With(stage =>
        {
            stage.Listings = TradeCallStage.Ask(63, "metals", 200);
            stage.Feed();
            string name = string.Join(" ", Enumerable.Repeat("<b>A very long name of a quest", 6));
            stage.Quests(TradeCallStage.Quest(Step("market_purchase", "metals", 60, AtCeres), title: name));
            stage.Open(TacSimTradeView.InHold);
            _ = stage.Now;
            StringAssert.StartsWith($"{name} · buy 60 t", stage.Hud.ExchangeQuestBannerText);
            Assert.Greater(stage.Hud.Exchange.CallBox.sizeDelta.y, 44f);
            StringAssert.Contains(name, stage.Hud.Exchange.Words);
            string drawn = stage.Hud.Exchange.CallBox.GetComponentsInChildren<Text>(true).First(text => text.text.Contains("buy 60 t")).text;
            StringAssert.Contains(MushProtocol.EscapeUnityRichText(name), drawn);
            Assert.AreEqual(1, Regex.Matches(drawn, "<b>").Count, "the band has the only bold part");
        });

        [Test]
        public void TheSecondClickOfADoubleOneNeverFallsOnTheNextAct() => With(stage =>
        {
            (stage.Venue, stage.ShipPort) = ("stickney", "stickney_port");
            stage.Listings = TradeCallStage.Bid(12, "metals", 280);
            (stage.Items, stage.Cargo) = (TradeCallStage.Lot("metals", "metal concentrate", 60, bid: 280), 60);
            stage.Feed();
            HasQuest(stage, Step("trade", "metals", 60, Run, @"{""have"":0,""need"":60,""stage"":""sell""}"));
            stage.Open();
            _ = stage.Now;
            // The quest is recorded just as the player clicks.
            stage.Quests(TradeCallStage.Quest(TradeCallStage.Done, @",""ready_to_finish"":true,""can_finish_now"":true,""finish_cmd"":""+quest/finish #9=x"""));
            Assert.AreEqual("Turn in", stage.Now.Act.Label);
            stage.Button.onClick.Invoke();
            Assert.IsFalse(stage.Hud.QuestJournal.IsQuestDialogOpen);
            stage.Press();
            Assert.IsTrue(stage.Hud.QuestJournal.IsQuestDialogOpen);
        });
    }
}
