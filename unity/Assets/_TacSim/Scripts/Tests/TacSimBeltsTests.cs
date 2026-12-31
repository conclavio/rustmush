using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.World;
using static TacSim.Tests.TacSimChartDataTests;

namespace TacSim.Tests
{
    /// <summary>The belts as facts, without a window: their order, what their rocks have, and what a hold full of it brings.</summary>
    [TestFixture]
    internal sealed class TacSimBeltsTests
    {
        internal const string DrayP = "tacsim.unit.dray_p", Dray = "tacsim.unit.dray";
        private const string Names = "Ceres Halo, Kirkwood 3:1 Gap, Pallas Inclined Belt, Saturn B-Ring Edge";

        /// <summary>The recorded trade feed with this ship in it. The recorded one is a Dray on a charter, with nothing in its tank.</summary>
        /// <param name="hold">What is in the hold, in tonnes and cubic meters, or null for a hold that nobody has told of.</param>
        /// <param name="ship">More of the ship, over what is there.</param>
        internal static JsonNode Feed(string unit = DrayP, (int Tonnes, int Volume)? hold = default, bool isChartered = false, string ship = "{}", bool isHoldTold = true)
        {
            var frame = RecordedPortServer.Sample("port_trade.json");
            var it = frame["ship"];
            it["unit"] = JsonNode.FromString(unit);
            it["class"] = JsonNode.FromString(unit == Dray ? "Dray" : unit == DrayP ? "Dray-P" : string.Empty);
            var stowage = it["stowage"];
            stowage.MergeObjectDelta(JsonNode.Parse($@"{{""cargo_kg"":{(hold?.Tonnes ?? 0) * 1000},""cargo_limit_kg"":86000,""cargo_l"":{(hold?.Volume ?? 0) * 1000},""cargo_limit_l"":103200,
                ""tank_kg"":60000,""stores_days"":60,""charter_locked"":{(isChartered ? "true" : "false")},""items"":[]}}"));
            if (!isHoldTold) stowage["cargo_kg"] = JsonNode.Null;
            it.MergeObjectDelta(JsonNode.Parse(ship));
            return frame;
        }

        internal static TacSimTradeAndShipState Trade(JsonNode frame)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(frame);
            return trade;
        }

        private static string Said(IEnumerable<TacSimBelt> belts) => string.Join(", ", belts.Select(belt => belt.Label));
        private static TacSimBelt One(TacSimTradeAndShipState trade, string id) => TacSimBelts.Of(trade, Recorded()).Find(belt => belt.Id == id);

        private static TacSimSolarChartFrame Seen(string here, params (string Body, double? Au)[] far)
        {
            var frame = Recorded();
            frame.Vantage.Body = here;
            foreach (var body in frame.Bodies)
            {
                body.Here = body.Id == here;
                body.FromHereAu = far.Where(one => one.Body == body.Id).Select(one => one.Au).FirstOrDefault();
            }
            return frame;
        }

        // ---- The order --------------------------------------------------------------------------------------

        [Test]
        public void TheyStandByTheDistanceOfTheBodyNearThem_AndThenByName()
        {
            var trade = Trade(Feed());
            var fromCeres = TacSimBelts.Of(trade, Recorded());
            Assert.AreEqual(Names, Said(fromCeres));
            Assert.AreEqual("0.00 0.00 0.83 9.90", string.Join(" ", fromCeres.Select(belt => belt.FarAu.Value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))));
            // From Mars all are far off, and the two at Ceres are as far as each other.
            Assert.AreEqual("Pallas Inclined Belt, Ceres Halo, Kirkwood 3:1 Gap, Saturn B-Ring Edge", Said(TacSimBelts.Of(trade, Seen("phobos", ("ceres", 3.7), ("pallas", 3.1), ("titan", 11.0)))));
            Assert.AreEqual("Saturn B-Ring Edge, Ceres Halo, Kirkwood 3:1 Gap, Pallas Inclined Belt", Said(TacSimBelts.Of(trade, Seen("titan", ("ceres", 9.9), ("pallas", 10.2)))));
            // What nobody knows stands last.
            Assert.AreEqual("Pallas Inclined Belt, Ceres Halo, Kirkwood 3:1 Gap, Saturn B-Ring Edge", Said(TacSimBelts.Of(trade, Seen("phobos", ("pallas", 3.1)))));
        }

        [Test]
        public void WithoutAChartTheyStandByName_WithoutADistance()
        {
            var belts = TacSimBelts.Of(Trade(Feed()), null);
            Assert.AreEqual(Names, Said(belts));
            Assert.IsTrue(belts.TrueForAll(belt => belt.FarAu == null && !belt.IsHere));
            Assert.AreEqual("Ceres, Ceres, Pallas, Titan", string.Join(", ", belts.Select(belt => belt.AnchorName)));
        }

        [Test]
        public void NoPriceAndNoHoldChangesTheOrder()
        {
            var dear = Feed(hold: (80, 90));
            dear["market_bulletins"]["by_good"]["ice_ore"][0]["best_bid_minor"] = JsonNode.FromLong(9_000_000);
            foreach (var frame in new[] { dear, Feed(Dray), Feed(isHoldTold: false) }) Assert.AreEqual(Names, Said(TacSimBelts.Of(Trade(frame), Recorded())));
        }

        // ---- The rocks --------------------------------------------------------------------------------------

        [TestCase("ceres_halo", "Core", "Patrolled Commons", "C, S, C", "ice ore, carbon ore, metal ore", "metal ore 70 cr Ceres Freeport 240")]
        [TestCase("kirkwood_gap_3_1", "Frontier", "Open Claims", "S, M, C", "metal ore, strategic ore, ice ore, carbon ore", "strategic ore 700 cr Stickney Yards 12")]
        [TestCase("pallas_inclined_belt", "Frontier", "Syndicate + Open", "S, M, S", "metal ore, strategic ore", "strategic ore 700 cr Stickney Yards 12")]
        // Its rock C is of class S: the reference says of the body near it that it has ice and carbon alone.
        [TestCase("saturn_b_ring_edge", "Frontier", "Open Claims", "C, C, S", "ice ore, carbon ore, metal ore", "metal ore 70 cr Ceres Freeport 240")]
        public void TheOreGoesByTheClassOfTheRocks(string id, string zone, string ground, string rocks, string ores, string highest)
        {
            var belt = One(Trade(Feed()), id);
            Assert.AreEqual((zone, ground, rocks, ores), (belt.Zone, belt.Ground, belt.RockWords, string.Join(", ", belt.Ores.Select(ore => ore.Name))));
            Assert.AreEqual(highest, $"{belt.Highest.Name} {belt.Highest.BidMinor / 100} cr {belt.Highest.PortName} {belt.Highest.Takes}");
        }

        [Test]
        public void ThePriceIsTheHighestForOneTonne_AndNotTheOneThatPaysMostForTheHold()
        {
            // Ceres takes 120 t of carbon ore at 50, and Stickney 20 t at 60.
            foreach (var hold in new[] { (0, 0), (80, 0) })
            {
                var carbon = One(Trade(Feed(hold: hold)), "ceres_halo").Ores.Find(ore => ore.Slug == "carbon_ore");
                Assert.AreEqual((6_000L, "Stickney Yards", 20), (carbon.BidMinor, carbon.PortName, carbon.Takes));
            }
        }

        [Test]
        public void WhatTheClientSaysOfTheRocks()
        {
            var trade = Trade(Feed());
            Assert.AreEqual("The Syndicate holds rocks A and B of this belt.", TacSimBelts.HeldWords(One(trade, "pallas_inclined_belt")));
            Assert.IsNull(TacSimBelts.HeldWords(One(trade, "kirkwood_gap_3_1")));
            var held = One(trade, "ceres_halo");
            held.Rocks[2] = new TacSimBeltRock("C", "C", true);
            Assert.AreEqual("The Syndicate holds rock C of this belt.", TacSimBelts.HeldWords(held));
            Assert.AreEqual("C: ice and carbon. S: metal.", TacSimBelts.ClassWords(trade, One(trade, "ceres_halo")));
            Assert.AreEqual("S: metal. M: metal and strategic. C: ice and carbon.", TacSimBelts.ClassWords(trade, One(trade, "kirkwood_gap_3_1")));
        }

        // ---- The hold ---------------------------------------------------------------------------------------

        private static string LoadSaid(JsonNode frame, string id = "ceres_halo")
        {
            var trade = Trade(frame);
            var load = TacSimBelts.LoadOf(trade, One(trade, id));
            return load.State != TacSimBeltLoads.Known ? load.State.ToString() : $"{load.Tonnes} t {load.Ore.Name}{(load.IsCut ? " cut" : string.Empty)} {load.NetMinor / 100}";
        }

        [Test]
        public void TheFreeHoldBringsWhatThePlayerGets()
        {
            Assert.AreEqual("86 t metal ore 6020", LoadSaid(Feed()));
            Assert.AreEqual("26 t metal ore 1820", LoadSaid(Feed(hold: (60, 20))));
            // A tonne of metal ore packs to half a cubic meter, and 3.2 of them are left.
            Assert.AreEqual("6 t metal ore 420", LoadSaid(Feed(hold: (10, 100))));
            Assert.AreEqual("12 t strategic ore cut 8400", LoadSaid(Feed(), "kirkwood_gap_3_1"));
            // The Co-op takes a part of what a tonne brings over its reference of 35 cr.
            Assert.AreEqual("86 t metal ore 5267", LoadSaid(Feed(isChartered: true)));
        }

        [Test]
        public void WhatNobodyCanSayIsNoFigure()
        {
            Assert.AreEqual("NoOre", LoadSaid(Feed(Dray)));
            Assert.AreEqual("Unknown", LoadSaid(Feed(string.Empty)));
            Assert.AreEqual("Unknown", LoadSaid(Feed(isHoldTold: false)), "a hold that nobody has told of is not an empty one");
            Assert.AreEqual("NoRoom", LoadSaid(Feed(hold: (86, 40))));
            var noShip = Feed();
            noShip["ship"] = JsonNode.Null;
            Assert.AreEqual("NoShip", LoadSaid(noShip));
            var noBids = Feed();
            noBids["market_bulletins"]["by_good"] = JsonNode.NewObject();
            Assert.AreEqual("NoBid", LoadSaid(noBids));
            var none = Feed();
            none["market_bulletins"] = JsonNode.Null;
            Assert.AreEqual("NoPrices", LoadSaid(none));
            Assert.IsNull(One(Trade(none), "ceres_halo").Highest, "no price of the reference stands in for one of the bulletin");
        }
    }
}
