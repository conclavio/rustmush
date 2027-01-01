using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// The figures on the trade desks' cards (review 53a, unit T-1). A rule of the game is read from the shipped
    /// content or from the server's source, so a figure that changes there fails here. The web's twin is
    /// `web/src/lib/tacsim/deskFigures.test.ts`.
    /// </summary>
    public sealed class TacSimDeskFiguresTests
    {
        private static JsonNode Content(string path) => JsonNode.Parse(ShippedLane.Rust("tacsim/content/" + path));

        private static readonly JsonNode Lane = Content("lane/ceres_phobos.json")["entries"];

        /// <summary>Each port of the shipped lane, by its venue word.</summary>
        private static readonly Dictionary<string, JsonNode> Ports = Lane.AsObject().Values
            .Where(entry => entry.Str("kind") == "port")
            .Select(entry => entry["def"])
            .ToDictionary(def => def.Str("venue"));

        /// <summary>A port's frame: `hold` and `locker` are goods with their quantities, and `ship` is null for a player with none.</summary>
        private static TacSimTradeAndShipState Trade(
            string venue = "ceres",
            string hold = "",
            string locker = "",
            string listings = "",
            string bulletins = "",
            string balance = @"""balance_minor"": 2500000, ""balance_text"": ""25000.00cr"",",
            string stowage = "",
            string more = "",
            bool charter = false,
            bool ship = true,
            bool aboard = false)
        {
            var trade = new TacSimTradeAndShipState();
            string hull = ship
                ? $@"{{ ""hull_id"": ""#91"", {more} ""docked"": true, ""port"": ""{venue}_port"", ""stowage"": {{
                    ""vault_id"": 41, ""charter_locked"": {(charter ? "true" : "false")}, {stowage}
                    ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                    ""items"": [{hold}], ""supplies"": [] }} }}"
                : "null";
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, {(aboard
                    ? $@"""venue"": null, ""port_name"": null, ""aboard_docked_port"": ""{venue}"","
                    : $@"""venue"": ""{venue}"", ""port_name"": ""{venue}"",")} {balance}
                ""listings"": [{listings}], ""ship"": {hull},
                ""locker"": {{ ""open"": true, ""venue"": ""{venue}"", ""vault_id"": 77, ""mass_kg"": 0, ""mass_limit_kg"": 20000,
                    ""volume_l"": 0, ""volume_limit_l"": 40000, ""arrears_minor"": 0, ""items"": [{locker}] }},
                ""market_bulletins"": {(bulletins.Length > 0 ? $@"{{ ""published_ic_day"": 0, ""by_good"": {{ {bulletins} }} }}" : "null")}
            }}"));
            return trade;
        }

        private static string Lot(string good, int qty) =>
            $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": {qty}, ""movable_qty"": {qty},
                ""unit_mass_kg"": 1000, ""unit_volume_l"": 400, ""total_mass_kg"": {qty * 1000}, ""total_volume_l"": {qty * 400} }}";

        [Test]
        public void AShipIsMissingOnlyOnceAFrameSaysSo()
        {
            Assert.IsTrue(Trade(ship: false).HasNoShip, "B-276");
            Assert.IsFalse(Trade().HasNoShip, "B-276");
            // Before the first frame the ship is not known to be missing.
            Assert.IsFalse(new TacSimTradeAndShipState().HasNoShip, "B-276");
        }

        private static string BidAt(string port, long price, int qty) =>
            $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{port}"", ""best_bid_minor"": {price}, ""best_bid_qty"": {qty}, ""is_current_port"": false }}";

        [Test]
        public void ASailingPlanSellsTheSameCargoOnce()
        {
            long Sales(int wanted, params string[] sold)
            {
                var trade = Trade(hold: Lot("metals", 20), bulletins: $@"""metals"": [{BidAt("stickney", 28000L, wanted)}]");
                var plan = HullsFeed.Read("running", sold.Select((qty, i) => HullsFeed.Step(i + 1, "", HullsFeed.Sell("metals", qty), "stickney")).ToArray());
                Assert.IsTrue(trade.TryPlanProfit(plan.Steps, out _, out long earned, out _));
                return earned;
            }
            const string All = @"""all""";
            Assert.AreEqual(560000L, Sales(4000, All), "B-333");
            Assert.AreEqual(560000L, Sales(4000, All, All), "B-333");
            Assert.AreEqual(560000L, Sales(4000, "15", "15"), "B-333");
            Assert.AreEqual(560000L, Sales(4000, "200"), "B-333: no more than is aboard");
            Assert.AreEqual(168000L, Sales(6, "200"), "B-333: no more than the bid takes");
        }

        [Test]
        public void TheMillsAdviceCountsWhatTheMillAdds()
        {
            TacSimTradeAndShipState.OrbitalOreHoldReturnSummary Advice(string hold, int metalsWanted)
            {
                var trade = Trade(hold: hold, bulletins: $@"""metal_ore"": [{BidAt("ceres", 7000L, 240)}],
                    ""strategic_ore"": [{BidAt("stickney", 70000L, 12)}], ""metals"": [{BidAt("stickney", 22000L, metalsWanted)}]");
                Assert.IsTrue(trade.TryEvaluateOrbitalOreHoldReturn(out var summary));
                return summary;
            }
            // 10 t of metal ore bring 700 cr raw, or 880 cr as 4 t of metals. The strategic ore sells elsewhere either way.
            var mixed = Advice(Lot("strategic_ore", 12) + "," + Lot("metal_ore", 10), 40);
            Assert.AreEqual((18000L, "Mill +180cr before works fee @ Works (1x metals)"), (mixed.RefinedUpliftMinor, mixed.RecommendedWorksSummary), "B-334");
            var small = Advice(Lot("metal_ore", 100), 1);
            Assert.AreEqual((0L, ""), (small.RefinedUpliftMinor, small.RecommendedWorksCommand), "B-334");
        }

        [Test]
        public void ARefiningGainNeedsABidForTheRefinedGoodAtThatPort()
        {
            string ore = $@"""metal_ore"": [{{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""ceres"", ""best_ask_minor"": 5000, ""best_ask_qty"": 90, ""is_current_port"": true }},
                {BidAt("titan", 7000L, 90)}]";
            long Extra(string metals) =>
                TacSimSpreads.Runs(Trade(bulletins: ore + $@", ""metals"": [{metals}]"), false, null, TacSimSpreadOrder.ByGood).Single(run => run.Good == "metal_ore").RefinedMoreMinor;
            Assert.AreEqual(0L, Extra(BidAt("stickney", 28000L, 90)), "B-347");
            Assert.AreEqual(4200L, Extra(BidAt("titan", 28000L, 90)), "B-347");
        }

        [Test]
        public void AGoodThatNoPortBidsForHasNoPriceOnceABulletinIsRead()
        {
            const string bulletins = @"""metal_ore"": [{0}], ""structural_alloys"": [{1}], ""metals"": [{2}]";
            string hold = string.Join(",", Lot("strategic_ore", 40), Lot("metals", 40), Lot("structural_alloys", 40));
            var trade = Trade(hold: hold, bulletins: bulletins
                .Replace("{0}", BidAt("ceres", 7000L, 240)).Replace("{1}", BidAt("deimos", 46000L, 9)).Replace("{2}", BidAt("stickney", 28000L, 0))).Charted();
            Assert.IsFalse(trade.TryResolveWashFamilyOreMarket("strategic", out _));
            // The player can still pick the ore of a rock: it has no price, and it is never the best.
            CollectionAssert.AreEqual(new[] { ("metal_ore", "70cr/t", true), ("strategic_ore", "no bid now", false) },
                trade.GetSpectralOreFamilyOptions("M-TYPE").Select(o => (o.OreSlug, o.BidLabel, o.IsTopValue)));
            CollectionAssert.AreEqual(new[] { ("ice_ore", "no bid now", false), ("carbon_ore", "no bid now", false) },
                trade.GetSpectralOreFamilyOptions("C-TYPE").Select(o => (o.OreSlug, o.BidLabel, o.IsTopValue)));
            Assert.IsTrue(trade.TryResolveWashFamilyOreMarket("metals", out _));

            // Before one is read, the posted bids stand in, each for no more than the house takes.
            var before = Trade(hold: hold);
            var bid = TacSimReference.PostedBid("stickney", "strategic_ore");
            Assert.Less(bid.Cap, 40);
            Assert.IsTrue(before.TryResolveWashFamilyOreMarket("strategic", out var ore));
            Assert.AreEqual((bid.PriceMinor, bid.Cap), (ore.BestBidMinor, ore.BestBidQty));

            // The posted bid is the one that pays the most for the load: Stickney's 60 cr is for 20 t, and Titan's 55 cr for 120 t.
            Assert.IsTrue(before.TryResolveWashFamilyOreMarket("carbon", out var load, loadTonnes: 100));
            Assert.AreEqual((TacSimReference.PortName("titan"), 5500L), (load.BestPortLabel, load.BestBidMinor));
            Assert.IsTrue(before.TryResolveWashFamilyOreMarket("carbon", out var few, loadTonnes: 20));
            Assert.AreEqual((TacSimReference.PortName("stickney"), 6000L), (few.BestPortLabel, few.BestBidMinor));
            // Milled, the 100 t are 80 t of feedstock at 380 cr, and not 5,500 cr of raw ore.
            Assert.IsTrue(Trade(hold: Lot("carbon_ore", 100)).TryEvaluateOrbitalOreHoldReturn(out var mill));
            Assert.AreEqual(80 * 38000L - 100 * 5500L, mill.RefinedUpliftMinor);
        }

        [Test]
        public void AFigureAtAnExactHalfRoundsAsItDoesOnTheWeb()
        {
            // JavaScript's Math.round takes a half up, below zero too.
            Assert.AreEqual((63, 3, -2, -3), (
                TacSimTradeAndShipState.RoundHalfUpInt(62.5), TacSimTradeAndShipState.RoundHalfUpInt(2.5),
                TacSimTradeAndShipState.RoundHalfUpInt(-2.5), TacSimTradeAndShipState.RoundHalfUpInt(-2.51)), "B-231");

            // A bare Math.Round takes a half to the even number, which is one less than the web shows for 62.5.
            foreach (string path in new[] { "UI/TacSimEconomyParsers.cs", "Net/MushProtocol.cs" })
            {
                string source = System.IO.File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/" + path));
                var bare = source.Split('\n').Where(line => Regex.IsMatch(line, @"\bMath\.Round\(") && !line.Contains("MidpointRounding.AwayFromZero"));
                Assert.IsEmpty(bare, $"B-231: {path} rounds with TacSimTradeAndShipState.RoundHalfUp");
            }
            // The combat desks round angles and ranges too, so there the rule is for a percentage alone.
            foreach (string path in new[] { "Arena/TacSimGroundCombatTactics.cs", "Space/TacSimSpaceCombatTactics.cs" })
            {
                string source = System.IO.File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/" + path));
                Assert.IsNotEmpty(Regex.Matches(source, @"RoundHalfUpInt\(.*(\* 100\.0\)? /|ermille.*/ 10\.0)"));
                Assert.IsEmpty(Regex.Matches(source, @"\bMath\.Round\(.*(\* 100\.0\)? /|ermille.*/ 10\.0)"), $"B-231: a percentage of {path}");
            }
        }

        [Test]
        public void TheCoopTakesItsShareBeforeItsStatementIsReadAndWhileABuyoutWaits()
        {
            // The server's flag is of every charter that takes a share, and the program's own share is 25%.
            StringAssert.IsMatch(@"let charter_locked =\s*vault\.is_some_and\(\|v\| crate::port::proceeds::is_chartered_hold", ShippedLane.Rust("tacsim/src/port/ship.rs"));
            Assert.AreEqual(250, Ports["ceres"]["programme"].Int("share_permille"));
            foreach (string changes in new[] { "{}", @"{""status"":""buyout_pending""}" })
                Assert.AreEqual(250, TacSimTradeAndShipState.SharePermilleOf(true, CharterFeed.Statement(changes)), "B-235");
            Assert.AreEqual(250, Trade(charter: true).CharterSharePermille, "B-235");
            Assert.AreEqual(0, Trade().CharterSharePermille, "B-235");
        }

        [Test]
        public void AListingCostsAtLeastTheFloor()
        {
            long floor = long.Parse(Regex.Match(ShippedLane.Rust("tacsim/src/port/berth.rs"), @"LISTING_FLOOR_CR: u64 = (\d+);").Groups[1].Value) * 100L;
            CollectionAssert.AreEqual(
                new[] { 0L, floor, floor, floor * 2L },
                new[] { 0L, 1L, floor * 100L, floor * 200L }.Select(TacSimTradeAndShipState.PersonalListingFeeMinor), "B-235");
        }

    }
}
