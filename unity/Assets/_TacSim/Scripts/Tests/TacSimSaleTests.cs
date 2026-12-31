using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What the counter of a talk offers to sell: the units, the bid and the money of the server's own rule, and no sale that it refuses.</summary>
    [TestFixture]
    public sealed class TacSimSaleTests
    {
        private const string Ann = "Ann Reyes";

        private static string Bid(int id, int qty, long minor, long? net = null, string gate = @"""can_sell"":true") =>
            $@"{{""listing"":{id},""qty"":{qty},""unit_price_minor"":{minor},""net_unit_minor"":{net ?? minor},""price_text"":""x"",{gate}}}";

        private static string Lot(string good, int qty, int loose, string bidHere, int sold = 0) =>
            $@"{{""good"":""{good}"",""label"":""{good}"",""unit"":""t"",""qty"":{qty},""movable_qty"":{loose},""handing_over_qty"":{sold},""reference_minor"":20000{(bidHere == null ? string.Empty : $@",""bid_here"":{bidHere}")}}}";

        private static string Row(int id, string good, long minor, string person = null, long? net = null, string side = "bid", int qty = 60) =>
            $@"{{""id"":{id},""side"":""{side}"",""good"":""{good}"",""good_label"":""{good.Replace('_', ' ')}"",""shop"":""metals"",""vendor_name"":""{person ?? "Freeport Works"}"",
                ""is_personal"":{(person == null ? "false" : "true")},""funded"":true,""unit_price_minor"":{minor},""net_unit_minor"":{(side == "ask" ? "null" : (net ?? minor).ToString())},""price_text"":""x"",""available_qty"":{qty}}}";

        private static TacSimTradeAndShipState Port(string lots, string rows, bool charter = false, bool here = true, string more = "")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""balance_minor"":9000000,""next_after"":null{more},""listings"":[{rows}],
                ""shops"":[{{""id"":""metals"",""name"":""Metals and ore"",""keeper_id"":""#327"",""keeper_name"":""Margit"",""rooms"":[]}}],
                ""ship"":{{""hull_id"":""#412"",""hull_name"":""Salt Moth"",""docked"":true,""berth_state"":""docked"",""port"":""{(here ? "ceres_port" : "stickney_port")}"",""voyage"":null,
                ""stowage"":{{""vault_id"":167,""charter_locked"":{(charter ? "true" : "false")},""cargo_kg"":30000,""cargo_limit_kg"":100000,""cargo_l"":1,""cargo_limit_l"":120000,
                ""tank_kg"":0,""tank_limit_kg"":80000,""stores_days"":0,""stores_limit_days"":120,""items"":[{lots}],""supplies"":[]}}}}}}"));
            return trade;
        }

        private static List<TacSimAct> Counter(TacSimTradeAndShipState trade, string player = null, params string[] goods)
        {
            var groups = new TacSimTalkGroups();
            new TacSimCounter { Trade = trade, Rows = trade.Listings, Player = player, Goods = goods }.AddTo(groups);
            return groups.Counter;
        }

        private static string[] Said(IEnumerable<TacSimAct> acts) => acts.Select(act => $"{act.Label} {act.Price} {act.Command}").ToArray();

        [TestCase(10, 0, "Sell 10 t metals +2,800 cr +market/sell 5=10", Description = "the rest is sealed, or on a listing of the player")]
        [TestCase(30, 12, "Sell 18 t metals +5,040 cr +market/sell 5=18", Description = "a sale is still on its way")]
        [TestCase(0, 0, null)]
        [TestCase(12, 12, null)]
        [TestCase(5, 9, null)]
        public void OnlyWhatIsLooseIsOffered(int loose, int sold, string offered) => CollectionAssert.AreEqual(offered == null ? new string[0] : new[] { offered },
            Said(Counter(Port(Lot("metals", 30, loose, Bid(5, 60, 28_000), sold), Row(5, "metals", 28_000)))));

        [Test]
        public void APartIsNotOfferedAgain_WhileItIsHandedOver()
        {
            const string part = "tacsim.part.plant.light_mk1";
            string[] Of(int qty, int sold) => Said(Counter(Port(Lot(part, qty, 0, Bid(6, 1, 300_000), sold), Row(6, part, 300_000))));
            Assert.AreEqual(1, Of(2, 1).Length);
            StringAssert.EndsWith("+market/sell 6=1", Of(2, 1)[0]);
            CollectionAssert.IsEmpty(Of(1, 1));
        }

        [Test]
        public void TheBidIsTheOneThatTheServerNames_AndNeverThatOfThePlayer()
        {
            string rows = $"{Row(5, "metals", 28_000)},{Row(8, "metals", 31_000, Ann)}";
            CollectionAssert.AreEqual(new[] { "Sell 30 t metals +8,400 cr +market/sell 5=30" }, Said(Counter(Port(Lot("metals", 30, 30, Bid(5, 60, 28_000)), rows), Ann)));
            // With their own order alone there is nobody to sell to.
            CollectionAssert.IsEmpty(Counter(Port(Lot("metals", 30, 30, "null"), Row(8, "metals", 31_000, Ann)), Ann));
            // An older server names none, and any order of a person can be the player's.
            CollectionAssert.AreEqual(new[] { "Sell 30 t metals +8,400 cr +market/sell 5=30" }, Said(Counter(Port(Lot("metals", 30, 30, null), rows))));
            CollectionAssert.IsEmpty(Counter(Port(Lot("metals", 30, 30, null), Row(8, "metals", 31_000, Ann))));
        }

        [Test]
        public void AnotherPersonBuys_AndTheButtonHasWhatThePortLeaves()
        {
            // 3 % and 1 % go to the port.
            var act = Counter(Port(Lot("metals", 30, 30, Bid(8, 60, 28_100, 26_976)), Row(8, "metals", 28_100, Ann, 26_976))).Single();
            Assert.AreEqual(("+8,092 cr", "sells 30 t metals to Ann Reyes for 8,430 cr, of which you get about 8,092 cr after what the port takes"), (act.Price, act.Names));
        }

        [Test]
        public void TheCoopsShareOfACharteredHoldComesOffThePrice()
        {
            // A quarter of the 80 cr over the reference of 200 cr.
            var act = Counter(Port(Lot("metals", 30, 30, Bid(5, 60, 28_000)), Row(5, "metals", 28_000), charter: true)).Single();
            Assert.AreEqual(("+7,800 cr", "sells 30 t metals at Metals and ore for 8,400 cr, of which you get about 7,800 cr after the Co-op's share"), (act.Price, act.Names));
            // At the reference it takes nothing, and the sentence says nothing of it.
            act = Counter(Port(Lot("metals", 30, 30, Bid(5, 60, 20_000)), Row(5, "metals", 20_000), charter: true)).Single();
            Assert.AreEqual(("+6,000 cr", "sells 30 t metals at Metals and ore for 6,000 cr"), (act.Price, act.Names));
            // With a duty of 10 cr a tonne both take their part.
            act = Counter(Port(Lot("metals", 30, 30, Bid(5, 60, 28_000, 27_000)), Row(5, "metals", 28_000, net: 27_000), charter: true)).Single();
            StringAssert.EndsWith("for 8,400 cr, of which you get about 7,500 cr after what the port and the Co-op take", act.Names);
        }

        /// <summary>The Co-op measures its share by the price of the house that its program names, and the lot carries that of the catalog.</summary>
        [Test]
        public void TheShareIsMeasuredByThePriceOfTheProgram()
        {
            long named = TacSimReference.At("coop", "reference_minor")["industrial_parts"].AsLong(), catalog = TacSimReference.GoodPrice("industrial_parts");
            Assert.AreNotEqual(named, catalog, "the sample shows nothing else");
            var trade = Port(Lot("industrial_parts", 10, 10, Bid(5, 60, named + 8_000)), Row(5, "industrial_parts", named + 8_000), charter: true);
            Assert.AreEqual(20_000, TacSimSale.Of(trade, "industrial_parts", trade.Listings).CoopTakesMinor);
        }

        [Test]
        public void TheShareIsThatOfThePlayersPapers()
        {
            var trade = Port(Lot("metals", 30, 30, Bid(5, 60, 28_000)), Row(5, "metals", 28_000), charter: true);
            CharterFeed.Give(trade, charter: @"{""status"":""active"",""in_force"":true,""share_permille"":100}");
            Assert.AreEqual(24_000, TacSimSale.Of(trade, "metals", trade.Listings).CoopTakesMinor);
        }

        /// <summary>Twenty tonnes that paid 520 cr each go for 600. The program's house asks 520, and the catalog on the lot says 400.</summary>
        private static TacSimTradeAndShipState Fittings(bool here = true)
        {
            string lot = Lot("industrial_parts", 20, 20, here ? Bid(5, 60, 60_000) : null).Replace(@"""reference_minor"":20000",
                @"""reference_minor"":40000,""avg_cost_minor"":52000,""total_cost_minor"":1040000,""cost_source"":""purchased""");
            return Port(lot, Row(5, "industrial_parts", 60_000), charter: true, here: here, more: @",""market_bulletins"":{""by_good"":{""industrial_parts"":[
                {""venue"":""stickney"",""port_id"":""stickney"",""port_name"":""Stickney Yards"",""best_bid_minor"":60000,""best_bid_qty"":60,""is_current_port"":false}]}}");
        }

        [TestCase(0, 1_160_000, 120_000, Description = "the papers are not read, and a quarter is the usual share")]
        [TestCase(300, 1_152_000, 112_000, Description = "signed while the Republic held the approach")]
        public void EveryWindowSaysTheSameOfASaleFromACharteredHold(int share, long gets, long gains)
        {
            var trade = Fittings();
            if (share > 0) CharterFeed.Give(trade, charter: $@"{{""share_permille"":{share}}}");
            var bid = trade.Listings.Single();
            Assert.AreEqual((share > 0 ? share : 250, gets), (trade.CharterSharePermille, trade.NetOfSale(bid, 20)));
            Assert.AreEqual(gets, TacSimSale.Of(trade, "industrial_parts", trade.Listings).NetMinor, "the counter of a talk");
            var all = TacSimHoldSales.Of(trade, null).Single();
            Assert.AreEqual((gets, (long?)gains, true), (all.NetMinor, all.GainMinor, all.IsAbout), "the hold");
            // Stickney pays the same.
            Assert.IsTrue(trade.TryEstimateDestinationCargoNetPnl("stickney", out var there));
            Assert.AreEqual(gains, there.NetPnlMinor, "the flight to another port");
            // Posted at the same price it pays 1 % for the listing, and 4 % when it is sold.
            Assert.IsTrue(trade.TryEvaluatePersonalPostPricing("industrial_parts", 600m, out var post));
            Assert.AreEqual(gets - 60_000, post.EstHoldProceedsMinor, "an offer of the player's own");
            Assert.AreEqual(share > 0 ? share : 250, TacSimEconomyParsers.BuildBidVsAskNetProceedsAdvisor(trade, trade.Charter.Statement).CoopSharePermille);
        }

        /// <summary>The server goes by where the goods lie. With the ship elsewhere they come out of the locker, and no charter takes a share of that.</summary>
        [Test]
        public void OfASaleOutOfTheLockerTheCoopTakesNothing()
        {
            var trade = Fittings(here: false);
            Assert.IsTrue(trade.ShipHoldCharterLocked);
            var bid = trade.Listings.Single();
            Assert.AreEqual((250, 1_200_000), (trade.CharterSharePermille, trade.NetOfSale(bid, 20)));
            // What the port takes comes off here too.
            bid.NetUnitMinor = 57_600;
            Assert.AreEqual(1_152_000, trade.NetOfSale(bid, 20));
        }

        [Test]
        public void ForAPlanTheRoomAboardCountsInWhateverPortSheLies()
        {
            Assert.AreEqual((70, 70), (Fittings().RoomFor("metals"), Fittings().RoomAboard("metals")));
            // Goods that are bought here go to the locker, so her hold is no limit to a purchase.
            Assert.AreEqual(((int?)null, 70), (Fittings(here: false).RoomFor("metals"), Fittings(here: false).RoomAboard("metals")));
            Assert.IsNull(Fittings().RoomAboard("hull.dray"), "a hull takes no room");
            Assert.IsNull(new TacSimTradeAndShipState().RoomAboard("metals"), "no ship");
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""listings"":[],""ship"":{""hull_id"":""#412"",""docked"":true,""port"":""ceres_port"",""stowage"":null}}"));
            Assert.IsNull(trade.RoomAboard("metals"), "a hold that was not read");
        }

        [Test]
        public void ASaleThatTheServerDoesNotTakeNowIsOff_InItsWords()
        {
            const string why = "Too many of your sales are open, so nothing was sold.";
            var act = Counter(Port(Lot("metals", 30, 30, Bid(5, 60, 28_000, gate: $@"""can_sell"":false,""sell_blocked_text"":""{why}""")), Row(5, "metals", 28_000))).Single();
            Assert.AreEqual((false, why, "Sell 30 t metals"), (act.IsOn, act.Reason, act.Label));
        }

        [Test]
        public void AHoldThatLiesInAnotherPortSellsNothingHere() =>
            CollectionAssert.IsEmpty(Counter(Port(Lot("metals", 30, 30, Bid(5, 60, 28_000)), Row(5, "metals", 28_000), here: false)));

        [Test]
        public void NobodyIsOfferedTheirOwnGoods_AndTheSellerIsNamed()
        {
            string rows = $"{Row(9, "volatiles", 9_000, Ann, side: "ask")},{Row(10, "volatiles", 10_000, side: "ask")}";
            StringAssert.StartsWith("Buy 10 t volatiles 1,000 cr +market/buy #10=10", Said(Counter(Port(string.Empty, rows), Ann, "volatiles")).Single());
            Assert.AreEqual("buys 10 t volatiles from Ann Reyes for 900 cr", Counter(Port(string.Empty, rows), "Bob", "volatiles").Single().Names);
            CollectionAssert.IsEmpty(Counter(Port(string.Empty, Row(9, "volatiles", 9_000, Ann, side: "ask")), Ann, "volatiles"));
        }

        private static string OfPerson(string json) => json.Substring(0, json.Length - 1) + @",""party"":""person""}";
        private static string OfHouse(string json) => json.Substring(0, json.Length - 1) + @",""party"":""house""}";

        /// <summary>The server counts a trade with an organization alone. Without the quest the counter trades with whoever pays most and asks least.</summary>
        [Test]
        public void ForTheQuestTheCounterTradesWithNoPerson()
        {
            TacSimAct Of(TacSimTradeAndShipState trade, string quest, bool sells)
            {
                var groups = new TacSimTalkGroups();
                new TacSimCounter { Trade = trade, Rows = trade.Listings, Goods = new[] { "metals" }, QuestGood = quest, QuestSells = sells, QuestAmount = sells ? 0 : 20 }.AddTo(groups);
                return groups.Counter.SingleOrDefault();
            }
            var sale = Port(Lot("metals", 30, 30, OfPerson(Bid(8, 60, 31_000, gate: @"""can_sell"":false,""sell_blocked_text"":""Of that bid."""))), $"{OfHouse(Row(5, "metals", 28_000))},{OfPerson(Row(8, "metals", 31_000, Ann))}");
            Assert.AreEqual(("Sell 30 t metals", "+market/sell 5=30", (string)null, TacSimKitKind.Quest), (Of(sale, "metals", true).Label, Of(sale, "metals", true).Command, Of(sale, "metals", true).Reason, Of(sale, "metals", true).Kind));
            Assert.AreEqual((TacSimKitKind.Normal, "Of that bid."), (Of(sale, string.Empty, false).Kind, Of(sale, string.Empty, false).Reason));
            var offers = Port(string.Empty, $"{OfPerson(Row(9, "metals", 15_000, Ann, side: "ask"))},{OfHouse(Row(10, "metals", 20_000, side: "ask"))}");
            Assert.AreEqual(("Buy 20 t metals", "+market/buy #10=20 go max=400000"), (Of(offers, "metals", false).Label, Of(offers, "metals", false).Command));
            StringAssert.StartsWith("+market/buy #9=", Of(offers, string.Empty, false).Command);
            // A person alone is no way for the quest.
            Assert.IsNull(TacSimSale.Of(Port(Lot("metals", 30, 30, OfPerson(Bid(8, 60, 31_000))), OfPerson(Row(8, "metals", 31_000, Ann))), "metals", sale.Listings.FindAll(row => row.IsOfPerson), forQuest: true));
        }

        [Test]
        public void WithAShipThatIsClearedToLeaveTheCounterSaysWhyNothingGoes([Values] bool isBidTold)
        {
            string voyage = @"""voyage"":{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}";
            var trade = Port(string.Empty, string.Empty);
            // A server that names the bid names none then. An older one names none at any time.
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""balance_minor"":9000000,""next_after"":null,""listings"":[{Row(5, "metals", 28_000)},{Row(10, "volatiles", 10_000, side: "ask")}],
                ""locker"":{{""open"":true,""venue"":""ceres"",""vault_id"":77,""mass_kg"":0,""mass_limit_kg"":90000,""volume_l"":0,""volume_limit_l"":90000,""items"":[]}},
                ""ship"":{{""hull_id"":""#412"",""docked"":true,""berth_state"":""docked"",""port"":""ceres_port"",{voyage},""stowage"":{{""vault_id"":167,""cargo_kg"":30000,""cargo_limit_kg"":100000,""cargo_l"":1,""cargo_limit_l"":120000,
                ""tank_kg"":0,""tank_limit_kg"":80000,""stores_days"":0,""stores_limit_days"":120,""items"":[{Lot("metals", 30, 30, isBidTold ? "null" : null)}],""supplies"":[]}}}}}}"));
            var acts = Counter(trade, null, "volatiles");
            CollectionAssert.AreEqual(isBidTold ? new[] { "Buy 10 t volatiles" } : new[] { "Sell 30 t metals", "Buy 10 t volatiles" }, acts.Select(act => act.Label));
            foreach (var act in acts) Assert.AreEqual((false, (string)null, "Your ship is cleared to leave, so nothing goes into the hold or out of it now."), (act.IsOn, act.Command, act.Reason));
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        /// <summary>A chartered hold pays the share in the papers, so they are read where a sale from it is shown. The recorded ship is on the charter.</summary>
        [TestCase(TradeTerminalTab.Exchange, true, true)]
        [TestCase(TradeTerminalTab.Sailing, true, true)]
        [TestCase(TradeTerminalTab.Jobs, true, false)]
        [TestCase(TradeTerminalTab.Exchange, false, false)]
        public void ThePapersAreReadWhereASaleFromACharteredHoldIsShown(TradeTerminalTab tab, bool isChartered, bool isAsked)
        {
            TradeFrame["ship"]["stowage"]["charter_locked"] = JsonNode.FromBool(isChartered);
            _server.Frames["port.finance"]["coop"]["share_permille"] = JsonNode.FromLong(300);
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _coord.Hud.SwitchTradeTerminalTab(tab);
            Follow();
            Follow();
            Assert.AreEqual(!isChartered ? 0 : isAsked ? 300 : 250, Trade.CharterSharePermille);
        }

        /// <summary>40 t at 70 cr that paid 40, less the share of the 35 cr over the price of the program.</summary>
        [Test]
        public void TheRowsAreDrawnAgainWhenTheShareIsAnother()
        {
            OpenFullHold();
            var lot = FullHoldFeed.Lot("metal_ore", "metal ore, run-of-mine", 40, "purchased", FullHoldFeed.OreBid);
            (lot["avg_cost_minor"], lot["total_cost_minor"]) = (JsonNode.FromLong(4_000), JsonNode.FromLong(160_000));
            Loads(100, lot);
            Frames(3);
            StringAssert.Contains("+850 cr\nyou get about 2,450 cr", InHold("metal_ore"));
            _server.Frames["port.finance"]["coop"]["share_permille"] = JsonNode.FromLong(300);
            _server.Change("port.finance/coop");
            Frames(3);
            StringAssert.Contains("+780 cr\nyou get about 2,380 cr", InHold("metal_ore"));
        }
    }
}
