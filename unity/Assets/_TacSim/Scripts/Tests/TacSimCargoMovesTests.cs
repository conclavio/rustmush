using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What goes between the hold and the locker, how much of it fits, and in which order the goods stand. No window is open here.</summary>
    [TestFixture]
    public sealed class TacSimCargoMovesTests
    {
        private static JsonNode Lot(string good, int qty, int? movable = null, int going = 0, long? cost = 20_000, string source = null) => FullHoldFeed.Held(good, qty, cost, loose: movable, goingOut: going, source: source);

        /// <summary>At Ceres with the ship there: a hold of 100 t and 120 m³, a tank of 80 t and stores for 120 days, and a locker of 20 t and 40 m³.</summary>
        private static TacSimTradeAndShipState Port(JsonNode[] hold = null, JsonNode[] locker = null, int tank = 50, int stores = 90, bool charter = false, string ship = "", string more = "", long? liters = null, string accepts = "null")
        {
            hold ??= new JsonNode[0];
            locker ??= new JsonNode[0];
            string List(IEnumerable<JsonNode> lots) => string.Join(",", lots.Select(lot => lot.ToJson()));
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""port_name"":""Ceres Freeport"",""listings"":[],
                ""ship"":{{""hull_id"":""#412"",""hull_name"":""Salt Moth"",""docked"":true,""berth_state"":""docked"",""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""voyage"":null{ship},""stowage"":{{""vault_id"":41,""accepts"":{accepts},""charter_locked"":{(charter ? "true" : "false")},
                ""stays_aboard"":{(charter ? "\"It stays.\"" : "null")},""cargo_kg"":{hold.Sum(lot => lot.Long("total_mass_kg"))},""cargo_limit_kg"":100000,""cargo_l"":{liters ?? hold.Sum(lot => lot.Long("total_volume_l"))},""cargo_limit_l"":120000,
                ""tank_kg"":{tank * 1000},""tank_limit_kg"":80000,""stores_days"":{stores},""stores_limit_days"":120,""items"":[{List(hold)}],""supplies"":[]}}}},
                ""locker"":{{""open"":true,""venue"":""ceres"",""vault_id"":77,""mass_kg"":{locker.Sum(lot => lot.Long("total_mass_kg"))},""mass_limit_kg"":20000,""volume_l"":{locker.Sum(lot => lot.Long("total_volume_l"))},""volume_limit_l"":40000,""items"":[{List(locker)}]}}{more}}}"));
            return trade;
        }

        // ---- How much fits ------------------------------------------------------------------------------------

        /// <summary>A tonne of concentrate takes 0.4 m³, and one of ice 1.4: in the locker the one ends by the tonnes and the other by the cubic meters.</summary>
        [TestCase("metals", 50, null, 0, 20, Description = "by the tonnes")]
        [TestCase("volatiles", 50, null, 0, 20)]
        [TestCase("industrial_parts", 50, null, 0, 17, Description = "by the cubic meters")]
        [TestCase("metals", 50, 6, 0, 6, Description = "by what may move")]
        [TestCase("metals", 20, 17, 5, 12, Description = "5 t are sold, and can still be among the 17 that may move")]
        [TestCase("metals", 8, null, 8, 0, Description = "all of it is sold")]
        [TestCase("tacsim.part.plant.light_mk1", 2, null, 0, 0, Description = "a part does not move")]
        public void WhatFitsIsTheSmallestOfThreeThings(string good, int quantity, int? movable, int going, int fits)
        {
            var trade = Port(new[] { Lot(good, quantity, movable, going) });
            Assert.AreEqual(fits, TacSimCargoMoves.Fits(trade, trade.CargoLots[0], intoLocker: true));
        }

        [Test]
        public void FuelGoesByTheTank_AndProvisionsByTheStores_AndAllElseByTheHold()
        {
            var trade = Port(new[] { Lot("metal_ore", 96) }, new[] { Lot("propellant", 15), Lot("provisions", 200), Lot("metals", 4), Lot("metal_ore", 1) }, tank: 70, stores: 100);
            CollectionAssert.AreEqual(new[] { 10, 20, 4, 1 }, trade.PortLockerItems.Select(lot => TacSimCargoMoves.Fits(trade, lot, intoLocker: false)));
        }

        [TestCase("metals", 100, 0, 0, "The hold is full")]
        [TestCase("propellant", 0, 80, 0, "The tank is full")]
        [TestCase("provisions", 0, 0, 120, "The stores are full")]
        [TestCase("metals", 96, 0, 0, "Room for 4 t")]
        [TestCase("provisions", 0, 0, 119, "Room for 1 crew-day")]
        [TestCase("metals", 50, 0, 0, null)]
        public void WhySomethingHasNoRoomAboard(string good, int ore, int tank, int stores, string why)
        {
            var trade = Port(ore > 0 ? new[] { Lot("metal_ore", ore) } : null, new[] { Lot(good, 10) }, tank, stores);
            Assert.AreEqual(why, TacSimCargoMoves.WhyNot(trade, trade.PortLockerItems[0], 10, intoLocker: false));
        }

        [Test]
        public void WhyNothingGoesIntoTheLocker()
        {
            var full = Port(new[] { Lot("metals", 5) }, new[] { Lot("metal_ore", 20) });
            Assert.AreEqual("No room in the locker", TacSimCargoMoves.WhyNot(full, full.CargoLots[0], 1, intoLocker: true));
            var tight = Port(new[] { Lot("metals", 5) }, new[] { Lot("metal_ore", 16) });
            Assert.AreEqual(("Room for 4 t", (string)null), (TacSimCargoMoves.WhyNot(tight, tight.CargoLots[0], 5, intoLocker: true), TacSimCargoMoves.WhyNot(tight, tight.CargoLots[0], 4, intoLocker: true)));
        }

        // ---- All that fits ------------------------------------------------------------------------------------

        private static (string Lines, long Tonnes, bool IsCut) Run(TacSimTradeAndShipState trade, bool intoLocker, TacSimCargoSort sort = TacSimCargoSort.Name)
        {
            var run = TacSimCargoMoves.RunOf(trade, TacSimCargoRows.Sorted(trade, intoLocker ? trade.CargoLots : trade.PortLockerItems, sort), intoLocker);
            return (string.Join("\n", run.Lines), run.Kg / 1000L, run.IsCut);
        }

        [Test]
        public void AllThatFitsTakesOneGoodAfterAnother_AndTheOrderOfTheListDecidesWhatStaysBehind()
        {
            var trade = Port(new[] { Lot("metals", 12, cost: 5_000), Lot("carbon_ore", 15, cost: 9_000) });
            Assert.AreEqual(("@inv/move 41/carbon_ore:15=77\n@inv/move 41/metals:5=77", 20L, true), Run(trade, true), "by name");
            Assert.AreEqual(("@inv/move 41/carbon_ore:15=77\n@inv/move 41/metals:5=77", 20L, true), Run(trade, true, TacSimCargoSort.Paid));
            var light = Port(new[] { Lot("metals", 12), Lot("carbon_ore", 5) });
            Assert.AreEqual(("@inv/move 41/metals:12=77\n@inv/move 41/carbon_ore:5=77", 17L, false), Run(light, true, TacSimCargoSort.Mass), "all of it fits");
        }

        /// <summary>The older window counted the tonnes alone, and the server refused the rest.</summary>
        [Test]
        public void AllThatFitsIntoTheHoldStopsAtTheCubicMeters()
        {
            var trade = Port(null, new[] { Lot("volatiles", 10), Lot("metals", 5) }, liters: 111_600);
            Assert.AreEqual(("@inv/move 77/metals:5=41\n@inv/move 77/volatiles:4=41", 9L, true), Run(trade, false));
        }

        /// <summary>It has no place aboard, however much room there is, and what stands behind it in the list goes all the same.</summary>
        [Test]
        public void WhatTheShipHasNoPlaceForIsLeftOut_AndALockerTakesIt()
        {
            var feed = JsonNode.Parse(@"{""ship"":{""stowage"":{}}}");
            FullHoldFeed.Accepts(feed, "stow.bulk", "stow.propellant");
            var trade = Port(new[] { Lot("metal_ore", 2) }, new[] { Lot("carbon_ore", 4), Lot("metals", 5), Lot("propellant", 3) });
            Assert.IsFalse(TacSimCargoMoves.HasNoPlace(trade, trade.PortLockerItems[0], intoLocker: false), "nobody said");
            trade = Port(new[] { Lot("metal_ore", 2) }, new[] { Lot("carbon_ore", 4), Lot("metals", 5), Lot("propellant", 3) }, accepts: feed["ship"]["stowage"]["accepts"].ToJson());
            Assert.AreEqual((0, "This ship has no place for it"), (TacSimCargoMoves.Fits(trade, trade.PortLockerItems[0], false), TacSimCargoMoves.WhyNot(trade, trade.PortLockerItems[0], 1, false)));
            Assert.AreEqual(("@inv/move 77/metals:5=41\n@inv/move 77/propellant:3=41", 8L, false), Run(trade, false));
            Assert.AreEqual(("@inv/move 41/metal_ore:2=77", 2L, false), Run(trade, true));
            var run = TacSimCargoMoves.RunOf(trade, trade.PortLockerItems, intoLocker: false);
            Assert.AreEqual((5_000L, 1, 3), (run.GoodsKg, run.Supplies.Count, run.Supplies[0].Amount));
        }

        [Test]
        public void AllThatFitsTakesFuelByTheTank_AndNothingThatIsHeldOrSold()
        {
            var trade = Port(new[] { Lot("metal_ore", 99) }, new[] { Lot("carbon_ore", 4, going: 4), Lot("metals", 5), Lot("propellant", 8), Lot("structural_alloys", 6, movable: 0) }, tank: 77);
            Assert.AreEqual(("@inv/move 77/metals:1=41\n@inv/move 77/propellant:3=41", 4L, true), Run(trade, false));
        }

        [Test]
        public void WithoutTheGaugesOfTheHoldNobodyKnowsWhatFits()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""ship"":{""hull_id"":""#412"",""docked"":true,""port"":""ceres_port"",""stowage"":{""vault_id"":41,""items"":[],""supplies"":[]}}}"));
            Assert.IsNull(TacSimCargoMoves.RunOf(trade, new[] { new HoldCargoLot { GoodId = "metals", Quantity = 5, MovableQuantity = 5 } }, intoLocker: false));
        }

        // ---- Where things stand -------------------------------------------------------------------------------

        [Test]
        public void TheStandIsThatOfTheShip()
        {
            TacSimCargoStand Of(TacSimTradeAndShipState trade, bool sale = false, bool? may = null) => TacSimCargoMoves.StandOf(trade, sale, may);
            Assert.AreEqual(TacSimCargoStand.Open, Of(Port()));
            Assert.AreEqual(TacSimCargoStand.Open, Of(Port(), may: true));
            Assert.AreEqual(TacSimCargoStand.Charter, Of(Port(charter: true)));
            Assert.AreEqual(TacSimCargoStand.ForSale, Of(Port(), sale: true));
            Assert.AreEqual(TacSimCargoStand.NotTheirs, Of(Port(), may: false));
            Assert.AreEqual(TacSimCargoStand.Cleared, Of(Port(ship: @",""voyage"":{""status"":""departing""}".Substring(0)), sale: true), "the first reason of the server");
            Assert.AreEqual(TacSimCargoStand.NoShip, Of(new TacSimTradeAndShipState()));
        }

        [Test]
        public void OnACharterGoodsGoAboardAlone()
        {
            var trade = Port(charter: true);
            Assert.AreEqual((false, true), (TacSimCargoMoves.Goes(TacSimCargoStand.Charter, trade, intoLocker: true), TacSimCargoMoves.Goes(TacSimCargoStand.Charter, trade, intoLocker: false)));
            Assert.AreEqual((true, true), (TacSimCargoMoves.Goes(TacSimCargoStand.Open, trade, intoLocker: true), TacSimCargoMoves.Goes(TacSimCargoStand.Open, trade, intoLocker: false)));
            foreach (TacSimCargoStand stand in System.Enum.GetValues(typeof(TacSimCargoStand)))
                if (stand != TacSimCargoStand.Open && stand != TacSimCargoStand.Charter) Assert.IsFalse(TacSimCargoMoves.Goes(stand, trade, true) || TacSimCargoMoves.Goes(stand, trade, false), stand.ToString());
        }

        [Test]
        public void TheLockerOfAnotherPortTakesNothing()
        {
            var trade = Port(more: @",""x"":0");
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""locker"":{""open"":true,""venue"":""stickney"",""vault_id"":78,""items"":[]}}"));
            Assert.IsFalse(TacSimCargoMoves.Goes(TacSimCargoStand.Open, trade, intoLocker: true));
        }

        // ---- The order, and the words -------------------------------------------------------------------------

        [Test]
        public void TheThreeOrders_WithMinedGoodsAtNothing_AndAnUnknownCostAtTheEnd()
        {
            var trade = Port(new[] { Lot("volatiles", 9, cost: null), Lot("metal_ore", 30, cost: 0, source: "mined"), Lot("metals", 5, cost: 20_000), Lot("structural_alloys", 7, cost: 45_000), Lot("carbon_ore", 7, cost: 4_000, source: "mixed") });
            string Of(TacSimCargoSort sort) => string.Join(" ", TacSimCargoRows.Sorted(trade, trade.CargoLots, sort).Select(lot => lot.GoodId));
            Assert.AreEqual("carbon_ore metals metal_ore structural_alloys volatiles", Of(TacSimCargoSort.Name));
            Assert.AreEqual("metal_ore volatiles carbon_ore structural_alloys metals", Of(TacSimCargoSort.Mass), "two of one mass by their names");
            Assert.AreEqual("structural_alloys metals carbon_ore metal_ore volatiles", Of(TacSimCargoSort.Paid));
        }

        [TestCase(20_000L, null, "200 cr a tonne / bought")]
        [TestCase(4_000L, "mixed", "40 cr a tonne / partly mined")]
        [TestCase(0L, "mined", "mined / nothing paid")]
        [TestCase(null, null, "not known")]
        public void WhatWasPaidHasTheWordsOfTheExchange(long? cost, string source, string says)
        {
            var trade = Port(new[] { Lot("carbon_ore", 7, cost: cost, source: source) });
            var cell = TacSimCargoRows.PaidOf(trade, trade.CargoLots[0]);
            Assert.AreEqual(says, $"{cell.Words}{(cell.Unit == null ? "" : " " + cell.Unit)}{(cell.Second == null ? "" : " / " + cell.Second)}");
            var row = TacSimHoldSales.Of(trade, null).Single();
            Assert.AreEqual(TacSimHoldSales.CostOf(trade, trade.CargoLots[0]), (row.CostMinor, row.CostWords, row.IsPartlyMined));
        }

        [TestCase(0L, "0")]
        [TestCase(40L, "0.1")]
        [TestCase(468L, "0.5")]
        [TestCase(39_500L, "39.5")]
        [TestCase(86_000L, "86")]
        [TestCase(1_234_500L, "1,234.5")]
        public void AMeasureHasOneDecimalAtMost_AndWhatIsThereIsNever0(long thousandths, string says) => Assert.AreEqual(says, TacSimCargoMoves.Measure(thousandths));

        [Test]
        public void AGaugeSaysWhenItIsFull_AndNothingOfWhatNobodyTold()
        {
            Assert.AreEqual(("86 of 86 t", 1f, "· full"), TacSimCargoMoves.Gauge(86_000, 86_000, "t", true));
            Assert.AreEqual(("0 of 86 t", 0f, (string)null), TacSimCargoMoves.Gauge(0, 86_000, "t", true));
            Assert.AreEqual(((string)null, (float?)null, (string)null), TacSimCargoMoves.Gauge(0, 86_000, "t", false));
        }

        [Test]
        public void WhereTheShipIs()
        {
            Assert.AreEqual("docked at Ceres Freeport", TacSimCargoMoves.WhereIs(Port(), 0f));
            string Of(string berth, string voyage)
            {
                var trade = new TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":null,""ship"":{{""hull_id"":""#1"",""docked"":false,""berth_state"":""{berth}"",""voyage"":{voyage}}}}}"));
                return TacSimCargoMoves.WhereIs(trade, Time.unscaledTime);
            }
            Assert.AreEqual("under way for Ceres Freeport, 2:59 left", Of("under_way", @"{""status"":""under_way"",""destination"":""Ceres Freeport"",""eta_real_seconds"":179}"));
            Assert.AreEqual("under way for Ceres Freeport, due now", Of("under_way", @"{""status"":""under_way"",""destination"":""Ceres Freeport"",""eta_real_seconds"":0}"));
            Assert.AreEqual("in free flight", Of("free_flight", "null"));
            Assert.AreEqual("", Of("", "null"));
        }

        // ---- The bar ------------------------------------------------------------------------------------------

        [Test]
        public void TheBarOfTwelveGoodsEndsWhereItShould_AndTheSmallestCanBeSeen()
        {
            var goods = new long[] { 300, 20_000, 400, 9_000, 30_000, 100, 8_000, 12_000, 6_000, 200, 50, 13_950 };
            var parts = TacSimHoldBar.Cut(goods, 100_000, 1066f);
            Assert.AreEqual(12, parts.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                Assert.GreaterOrEqual(parts[i].Width, TacSimHoldBar.Least, $"good {i}");
                if (i > 0) Assert.AreEqual(parts[i - 1].X + parts[i - 1].Width + TacSimHoldBar.Between, parts[i].X, 0.01f);
            }
            Assert.AreEqual(1066f, parts.Last().X + parts.Last().Width, 3f, "the hold is full");
            Assert.LessOrEqual(parts.Last().X + parts.Last().Width, 1066f);
            Assert.AreEqual(0.3f, parts[4].Width / 1066f, 0.03f, "a large one has about its share");
        }

        [Test]
        public void AHalfFullHoldLeavesHalfOfTheBar()
        {
            var parts = TacSimHoldBar.Cut(new long[] { 50_000 }, 100_000, 1000f);
            Assert.AreEqual((0f, 500f), (parts[0].X, parts[0].Width));
            CollectionAssert.IsEmpty(TacSimHoldBar.Cut(new long[0], 100_000, 1000f));
        }
    }
}
