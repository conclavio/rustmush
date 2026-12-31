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

        private static TacSimTradeAndShipState Port(string lots, string rows, bool charter = false, bool here = true)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""balance_minor"":9000000,""next_after"":null,""listings"":[{rows}],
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
    }
}
