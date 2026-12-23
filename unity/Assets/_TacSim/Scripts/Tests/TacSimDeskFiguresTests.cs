using System.Collections.Generic;
using System.Linq;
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

        private static IEnumerable<JsonNode> Rows(JsonNode port, string side) =>
            (port["vendors"].AsArray() ?? new List<JsonNode>()).SelectMany(vendor => vendor[side].AsArray() ?? new List<JsonNode>());

        /// <summary>A port's frame: `hold` and `locker` are goods with their quantities, and `ship` is null for a player with none.</summary>
        private static TacSimTradeAndShipState Trade(
            string venue = "ceres",
            string hold = "",
            string locker = "",
            string listings = "",
            string bulletins = "",
            string balance = @"""balance_minor"": 2500000, ""balance_text"": ""25000.00cr"",",
            string stowage = "",
            bool ship = true)
        {
            var trade = new TacSimTradeAndShipState();
            string hull = ship
                ? $@"{{ ""hull_id"": ""#91"", ""docked"": true, ""port"": ""{venue}_port"", ""stowage"": {{
                    ""vault_id"": 41, ""charter_locked"": false, {stowage}
                    ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                    ""items"": [{hold}], ""supplies"": [] }} }}"
                : "null";
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""{venue}"", ""port_name"": ""{venue}"", {balance}
                ""listings"": [{listings}], ""ship"": {hull},
                ""locker"": {{ ""open"": true, ""venue"": ""{venue}"", ""vault_id"": 77, ""mass_kg"": 0, ""mass_limit_kg"": 20000,
                    ""volume_l"": 0, ""volume_limit_l"": 40000, ""arrears_minor"": 0, ""items"": [{locker}] }},
                ""market_bulletins"": {{ ""published_ic_day"": 0, ""by_good"": {{ {bulletins} }} }}
            }}"));
            return trade;
        }

        private static string Lot(string good, int qty) =>
            $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": {qty}, ""movable_qty"": {qty},
                ""unit_mass_kg"": 1000, ""unit_volume_l"": 400, ""total_mass_kg"": {qty * 1000}, ""total_volume_l"": {qty * 400} }}";

        private static string Listing(int id, string side, string good, int qty, long price) =>
            $@"{{ ""id"": {id}, ""side"": ""{side}"", ""good"": ""{good}"", ""good_label"": ""{good}"", ""available_qty"": {qty},
                ""unit_price_minor"": {price}, ""is_personal"": false, ""funded"": true }}";

        private static readonly string[] JammedBay =
        {
            "Line Tank (#44) stands in a workshop.",
            "  hull      intact     100/100",
            "      cannon    jammed"
        };

        /// <summary>One haul on the job board, in the server's own words, against a hold with this much free.</summary>
        private static JobCardEconomics Haul(string label, int qty, long kg, long liters) =>
            TacSimEconomyParsers.EvaluateAndRankJobCards(
                TacSimEconomyParsers.ParseJobBoardLines(new[]
                {
                    $"Haul: carry {qty} {label} to Stickney Yards. Pays 100.00cr, bond 10.00cr.",
                    "  due today; posted by Station. Take it: +haul/accept 7"
                }),
                string.Empty, string.Empty, 0, true, 100000L, out _, freeHoldKg: kg, freeHoldL: liters, freeTankKg: kg)[0].Economics;

        [Test]
        public void AGoodHasItsShippedSizeWhileTheGoodsFeedIsNotRead()
        {
            var goods = Content("market/goods.json")["goods"].AsArray();
            int sized = 0;
            foreach (var good in goods)
            {
                string id = good.Str("id");
                string label = good.Str("label");
                long kg = good["measures"].Long("si.mass_kg");
                long liters = good["measures"].Long("si.volume_l");
                if (kg == 0L || id == "provisions" || id.EndsWith("_ore")) continue;
                sized++;
                Assert.IsTrue(Haul(label, 1, kg, liters).FitsHold, $"B-230: {label}");
                Assert.IsFalse(Haul(label, 1, kg - 1L, liters).FitsHold, $"B-230: {label}, a kilogram short");
                if (id != "propellant") Assert.IsFalse(Haul(label, 1, kg, liters - 1L).FitsHold, $"B-230: {label}, a liter short");
            }
            Assert.Greater(sized, 25);
            foreach (var munition in TacSimEconomyParsers.ShippedMunitions)
            {
                var good = goods.Single(g => g.Str("id") == munition.GoodId);
                Assert.AreEqual(
                    (good["measures"].Long("si.mass_kg"), good["measures"].Long("si.volume_l"), good.Long("reference_major") * 100L),
                    ((long)munition.MassKg, (long)munition.VolumeL, munition.ReferenceMinor), $"B-230: {munition.GoodId}");
            }

            // A hull kit has no size in the catalog, and none is made up.
            var kit = Haul("Dray hull kit", 1, 5000L, 5000L);
            Assert.AreEqual((false, 0, "Fit not known"), (kit.HasHoldCheck, kit.HaulTonnes, kit.HoldFitText), "B-230");
        }

        [Test]
        public void AWorkshopRateStandsOnlyWhereThereIsAWorkshop()
        {
            foreach (var port in Ports)
            {
                int rate = port.Value["workshop"].Int("multiplier_permille");
                var tariff = TacSimEconomyParsers.BuildWorkshopLaborTariffSchedule(Trade(port.Key));
                var schedule = TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(Trade(port.Key));
                Assert.AreEqual((rate, rate), (tariff.LocalMultiplierPermille, schedule.LocalMultiplierPermille), $"B-232, B-239: {port.Key}");
                Assert.AreEqual((rate == 0, rate == 0), (tariff.Status == "no_workshop", schedule.Status == "no_workshop"), $"B-232, B-239: {port.Key}");
                if (rate == 0) Assert.AreEqual(("No Workshop Here", "No Workshop Here"), (tariff.StatusLabel, schedule.StatusLabel), port.Key);
            }
            var away = TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(Trade("isidis"), TacSimEconomyParsers.ParseBayLines(JammedBay));
            Assert.AreEqual(("no_workshop", 0L, 20000L), (away.Status, away.EstimatedLocalLaborMinor, away.EstimatedStickneyLaborMinor), "B-239");
            StringAssert.Contains("about 200cr at Stickney", away.AdvisoryNote);
        }

        [Test]
        public void AJammedPartIsBilledAsARepairOnBothCards()
        {
            var bay = TacSimEconomyParsers.ParseBayLines(JammedBay);
            var schedule = TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(Trade(), bay);
            Assert.AreEqual((1, 24000L), (schedule.DamagedComponentsCount, schedule.EstimatedLocalLaborMinor), "B-239");
            Assert.AreEqual(1, TacSimEconomyParsers.BuildWorkshopTariffAuditor(bay).DamagedComponentsCount, "B-239");
        }

        [Test]
        public void TheFixedTrunkIsLiveOnlyWhereARelayCoversThePort()
        {
            var covered = Content("relays/luna_ceres.json")["entries"]["network"]["def"]["nodes"].AsObject().Values
                .SelectMany(node => node["coverage"].AsArray()).Select(room => room.Str("pack")).ToList();
            int live = 0;
            foreach (var port in Ports)
            {
                bool shipped = covered.Contains("neighborhood." + port.Value.Str("location"));
                if (shipped) live++;
                Assert.AreEqual(shipped, TacSimEconomyParsers.BuildRelayTrunkCoverageAtlas(Trade(port.Key)).IsLocalPortCovered, $"B-233: {port.Key}");
            }
            Assert.Greater(live, 0);
        }

        [Test]
        public void EachWholeDayBegunOfTheLegIsADayOfStores()
        {
            long secs = Lane["ceres_stickney_direct"]["def"]["legs"].AsArray().Sum(leg => leg.Long("base_s"));
            int days = (int)((secs + 86399L) / 86400L);
            var card = TacSimEconomyParsers.BuildCorridorPassengerDirectoryAdvisor(Trade());
            Assert.AreEqual((days, days * 1000L), (card.DirectTransitDays, card.LocalTraveler.ProvisionsCostMinor), "B-234");
            StringAssert.Contains($"{days}d provisions", card.AdvisoryNote, "B-234");
        }

        [Test]
        public void AMillHasTheIntakeTheRefillAndTheSourcePriceOfContent()
        {
            foreach (var row in TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(Trade()).Rows)
            {
                var shipped = Rows(Ports[row.PortId], "bids").Where(bid => bid.Str("good") == row.FeedstockSlug)
                    .Select(bid => (bid.Long("price_major") * 100L, bid.Int("intake"), bid["refresh"].Int("per_ic_day"))).ToList();
                CollectionAssert.Contains(shipped, (row.EffectiveBidMinor, row.IntakeCap, row.RefreshPerIcDay), $"B-237: {row.Id}");
                var asks = Ports.Values.SelectMany(port => Rows(port, "asks")).Where(ask => ask.Str("good") == row.FeedstockSlug)
                    .Select(ask => ask.Long("price_major") * 100L).ToList();
                CollectionAssert.Contains(asks, row.SourceAskMinor, $"B-237: {row.Id}");
            }

            // The volatiles bid at Stickney is the best spread left once metals sell for less than they cost.
            var flat = TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(
                Trade(listings: Listing(1, "ask", "metals", 5, 90000L) + "," + Listing(2, "ask", "carbon_feedstock", 5, 90000L)));
            Assert.AreEqual(("stickney_volatiles", 0L), (flat.TopArbitrageRow.Id, flat.TopArbitrageRow.DailySpreadValueMinor), "B-237");
            StringAssert.Contains("takes 9,600 t, no refill", flat.AdvisoryNote, "B-237");
        }

        [Test]
        public void NoFeeIsQuotedForUngoverningACore()
        {
            var card = TacSimEconomyParsers.BuildGovernedCoreDieChainAdvisor(
                Trade(balance: @"""balance_minor"": 400000, ""balance_text"": ""4000.00cr"","));
            Assert.AreEqual("class_i_funded", card.Status);
            StringAssert.DoesNotContain("ngovern", card.AdvisoryNote, "B-306");
        }

        [Test]
        public void TheLicenseCountsUntilAValidOneIsRead()
        {
            SurfaceMiningSiteDirectoryPlan Card(long minor, string license = null) =>
                TacSimEconomyParsers.BuildSurfaceMiningSiteDirectoryAdvisor(
                    Trade(balance: $@"""balance_minor"": {minor}, ""balance_text"": ""1.00cr"","), license);
            var unread = Card(200000L);
            Assert.AreEqual(("commons_starter", 2), (unread.Status, unread.AffordableCount), "B-240, B-280");
            StringAssert.Contains("license is not read yet", unread.AdvisoryNote, "B-280");
            Assert.AreEqual("open_claim_ready", Card(200000L, "active").Status);
            Assert.AreEqual("open_claim_ready", Card(450000L).Status);
            Assert.AreEqual(("open_claim_ready", 6), (Card(700000L).Status, Card(700000L).AffordableCount), "B-280");
            Assert.AreEqual("bonded_tier_ready", Card(950000L).Status);

            var commons = unread.Rows.Single(row => row.PortWord == "commons");
            foreach (var block in Ports["commons"]["site"]["blocks"].AsObject().Values)
                Assert.AreEqual(block.Int("worked_permille"), commons.PreWorkedPct * 10, "B-240");
            StringAssert.StartsWith("Every block 40%", commons.Note, "B-240");
            StringAssert.Contains("every block 40% worked", unread.AdvisoryNote, "B-240");
        }

        [Test]
        public void TheWarningOnStrategicOreStaysWhateverClaimsThePlayerHolds()
        {
            var claims = new ParsedClaimsPortfolio();
            claims.Claims.Add(new ParsedMiningClaim { Site = "kerwan_floor", Block = "A" });
            var card = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(Trade(hold: Lot("strategic_ore", 2)), "active", claims);
            Assert.AreEqual(("restricted_risk", "verify_papers", "Claim Not Checked"), (card.Status, card.RestrictedStatus, card.StatusLabel), "B-241");
            Assert.AreEqual("Need Strategic Claim", TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(Trade(hold: Lot("strategic_ore", 2)), "active").StatusLabel);
        }

        [Test]
        public void TheImportDutyCountsCargoAndTheLockerAndNotTheTank()
        {
            const string aboard = @"""tank_kg"": 30000, ""tank_limit_kg"": 80000, ""stores_days"": 9, ""stores_limit_days"": 120,";
            var trade = Trade(hold: Lot("propellant", 4), locker: Lot("propellant", 3), stowage: aboard);
            Assert.AreEqual((30, 9), (trade.TankTonnes, trade.StoresCrewDays));
            var card = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(trade);
            Assert.AreEqual((7, 1400L, 1), (card.IsidisDutiableUnits, card.IsidisImportDutyMinor, card.Rows.Count), "B-279");
            Assert.AreEqual(0, TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(Trade(stowage: aboard)).IsidisDutiableUnits, "B-279");
        }

        [Test]
        public void AHullIsNotReadyToSellWhenThereIsNone()
        {
            var none = TacSimEconomyParsers.BuildHullResaleReadinessAdvisor(Trade(ship: false));
            Assert.AreEqual(("blocked", "1 Resale Blocker(s)"), (none.Status, none.StatusLabel), "B-281");
            Assert.AreEqual(("hull_known", false, "No ship of yours is here."), (none.Gates[0].GateId, none.Gates[0].Passed, none.Gates[0].Detail), "B-281");
            StringAssert.DoesNotContain("#<hull>", none.AdvisoryNote);
            Assert.AreEqual("Ready to List", TacSimEconomyParsers.BuildHullResaleReadinessAdvisor(Trade()).StatusLabel);
        }
    }
}
