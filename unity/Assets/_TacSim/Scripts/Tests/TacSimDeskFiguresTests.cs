using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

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
        public void ThereIsNoTrunkAndNoRateWhereThereIsNoPort()
        {
            // In flight the server sends no venue and no docked port.
            var flight = new TacSimTradeAndShipState();
            flight.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": null, ""port_name"": null, ""aboard_docked_port"": null,
                ""listings"": [], ""ship"": { ""hull_id"": ""#91"", ""docked"": false, ""port"": null } }"));
            foreach (var trade in new[] { flight, null })
            {
                var relay = TacSimEconomyParsers.BuildRelayTrunkCoverageAtlas(trade);
                Assert.AreEqual(("", false, "no_port", "No Port Here"), (relay.LocalPortId, relay.IsLocalPortCovered, relay.Status, relay.StatusLabel), "B-233");
                var tariff = TacSimEconomyParsers.BuildWorkshopLaborTariffSchedule(trade);
                Assert.AreEqual(("", 0, "no_workshop", "No Port Here"), (tariff.LocalPortId, tariff.LocalMultiplierPermille, tariff.Status, tariff.StatusLabel), "B-232");
                var schedule = TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(trade);
                Assert.AreEqual(("", 0, "no_workshop", "No Port Here"), (schedule.LocalPortId, schedule.LocalMultiplierPermille, schedule.Status, schedule.StatusLabel), "B-239");
            }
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
            // The chart says 4.1 days, so 5 crew-days for each person aboard.
            var card = TacSimEconomyParsers.BuildCorridorPassengerDirectoryAdvisor(Trade().Charted());
            Assert.AreEqual((5, 5000L), (card.DirectTransitDays, card.LocalTraveler.ProvisionsCostMinor), "B-234");
            StringAssert.Contains("5d provisions", card.AdvisoryNote, "B-234");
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

        [Test]
        public void AQuoteIsNotCountedBesideTheOrderThatWaitsForItsGoods()
        {
            int Need(string order)
            {
                var plan = TacSimEconomyParsers.BuildSupplyChainBottleneckAdvisor(
                    Trade(),
                    TacSimEconomyParsers.ParseIndustryOrderLines(new[] { "The works here: 4 slots, 1 free.", order }, out _),
                    TacSimEconomyParsers.ParseIndustryQuoteLine(
                        "structural_alloys x4: bill 20 metals; 1.5 IC days (36 work units); fee 50.00cr; booking fee 5.00cr."));
                return plan.Materials.Single(row => row.GoodSlug == "metals").RequiredQty;
            }
            Assert.AreEqual(20, Need(""), "B-255");
            Assert.AreEqual(20, Need("  Order 21: structural_alloys x4, booked, short 20 metals."), "B-255");
            Assert.AreEqual(40, Need("  Order 21: fittings x1, booked, short 20 metals."), "B-255");
        }

        private static JobAndTradeStackPlan Stack(string goodId, int limitLiters, int qty = 20)
        {
            string label = Content("market/goods.json")["goods"].AsArray().Single(g => g.Str("id") == goodId).Str("label");
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""ceres"", ""balance_minor"": 10000000, ""balance_text"": ""1.00cr"", ""listings"": [],
                ""ship"": {{ ""hull_id"": ""#91"", ""docked"": true, ""port"": ""ceres_port"", ""stowage"": {{
                    ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": {limitLiters}, ""items"": [], ""supplies"": [] }} }}
            }}"));
            return TacSimEconomyParsers.BuildJobAndTradeStackPlan(
                TacSimEconomyParsers.ParseJobBoardLines(new[]
                {
                    $"Haul: carry {qty} {label} to Stickney Yards (duty 40.00cr at Kirkwood). Pays 900.00cr, bond 10.00cr.",
                    "  due today; posted by Station. Take it: +haul/accept 7"
                }), trade, "stickney");
        }

        [Test]
        public void AHaulKeepsItsOwnMassAndItsOwnVolumeOfTheHold()
        {
            foreach (string id in new[] { "metals", "volatiles" })
            {
                var measures = Content("market/goods.json")["goods"].AsArray().Single(g => g.Str("id") == id)["measures"];
                var plan = Stack(id, 120000);
                Assert.AreEqual(20L * measures.Long("si.mass_kg"), plan.ReservedJobMassKg, $"B-258: {id}");
                Assert.AreEqual(120000L - 20L * measures.Long("si.volume_l"), plan.RemainingCargoMix.FreeVolumeL, $"B-258: {id}");
                Assert.AreEqual(80000L, plan.RemainingCargoMix.FreeMassKg, $"B-258: {id}");
            }
            Assert.AreEqual((0, 1), (Stack("volatiles", 27999).MatchedJobCount, Stack("volatiles", 28000).MatchedJobCount), "B-258");
            Assert.AreEqual(0, Stack("tacsim.hull_kit.dray", 120000, 1).MatchedJobCount, "B-258: no size is made up");
            Assert.AreEqual(120000L, Stack("propellant", 120000).RemainingCargoMix.FreeVolumeL, "B-258: fuel goes to the tank");
        }

        [Test]
        public void NothingIsOfferedToAPlayerWithNoShip()
        {
            string listings = Listing(1, "ask", "propellant", 90, 4000L) + "," + Listing(2, "ask", "metals", 90, 20000L);
            const string bulletins = @"""metals"": [{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"",
                ""best_bid_minor"": 28000, ""best_bid_qty"": 500, ""is_current_port"": false }]";
            var none = Trade(listings: listings, bulletins: bulletins, ship: false);
            var fuel = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(none);
            Assert.AreEqual(("no_ship", "No Ship Here", 0, "", ""), (fuel.Verdict, fuel.VerdictLabel, fuel.FuelMissingT, fuel.BuyFuelCommand, fuel.BuyStoresCommand), "B-276");
            Assert.IsEmpty(TacSimEconomyParsers.BuildOptimalCargoMixPlan(none, "stickney").Allocations, "B-276");
            Assert.IsEmpty(TacSimEconomyParsers.BuildRoundTripCircuitPlan(none), "B-276");

            var aboard = Trade(listings: listings, bulletins: bulletins);
            Assert.AreNotEqual("no_ship", TacSimEconomyParsers.BuildFuelBunkeringAdvisor(aboard).Verdict);
            Assert.IsNotEmpty(TacSimEconomyParsers.BuildOptimalCargoMixPlan(aboard, "stickney").Allocations);
            // Before the first frame the ship is not known to be missing.
            Assert.IsFalse(new TacSimTradeAndShipState().HasNoShip, "B-276");
        }

        [Test]
        public void TheTriageSaysNothingOfThePlayersMoneyBeforeABalanceIsRead()
        {
            string Summary(string balance)
            {
                var root = new GameObject("DeskFiguresRoot");
                try
                {
                    var hud = root.AddComponent<TacSimHudController>();
                    hud.BuildHud();
                    hud.BindTradeState(Trade(balance: balance));
                    hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                    {
                        "Phoenix (#77) stands in a workshop.", "Condition: operational.", "armor hull  400.00cr  2h00", "all  400.00cr  2h00"
                    });
                    Assert.IsTrue(hud.EconomyPanels.TriggerBayTriageForTests("all"));
                    return hud.EconomyPanels.BayTriageBudgetSnapshot;
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
            string unread = Summary("");
            StringAssert.StartsWith("Selected: 1 job(s)", unread);
            StringAssert.DoesNotContain("Short", unread, "B-271");
            StringAssert.DoesNotContain("Fits credits", unread, "B-271");
            StringAssert.Contains("Short 390cr", Summary(@"""balance_minor"": 1000, ""balance_text"": ""10.00cr"","));
        }

        private static string BidAt(string port, long price, int qty) =>
            $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{port}"", ""best_bid_minor"": {price}, ""best_bid_qty"": {qty}, ""is_current_port"": false }}";

        [Test]
        public void ASailingPlanSellsTheSameCargoOnce()
        {
            long Sales(int wanted, params string[] summaries)
            {
                var trade = Trade(hold: Lot("metals", 20), bulletins: $@"""metals"": [{BidAt("stickney", 28000L, wanted)}]");
                var orders = summaries.Select(s => new TacSimTradeAndShipState.SailingOrderLegInput { Summary = s, PortLabel = "stickney" }).ToList();
                Assert.IsTrue(trade.TryEvaluateSailingPlanPnl(orders, out var plan));
                return plan.EstSellRevenueMinor;
            }
            Assert.AreEqual(560000L, Sales(4000, "sell metals, all"), "B-333");
            Assert.AreEqual(560000L, Sales(4000, "sell metals, all", "sell metals, all"), "B-333");
            Assert.AreEqual(560000L, Sales(4000, "sell metals, 15 t", "sell metals, 15 t"), "B-333");
            Assert.AreEqual(560000L, Sales(4000, "sell metals, 200 t"), "B-333: no more than is aboard");
            Assert.AreEqual(168000L, Sales(6, "sell metals, 200 t"), "B-333: no more than the bid takes");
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
                Trade(bulletins: ore + $@", ""metals"": [{metals}]").ComputeBulletinSpreadMatrix().Single(row => row.GoodSlug == "metal_ore").RefinedExtraPerInputMinor;
            Assert.AreEqual(0L, Extra(BidAt("stickney", 28000L, 90)), "B-347");
            Assert.AreEqual(4200L, Extra(BidAt("titan", 28000L, 90)), "B-347");
        }

        private static string AskAt(string port, long price, int qty) =>
            $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{port}"", ""best_ask_minor"": {price}, ""best_ask_qty"": {qty}, ""is_current_port"": false }}";

        [Test]
        public void OneCheapListingDoesNotPriceAWholeBillOfGoods()
        {
            // A tonne at 1 cr beside the house's stock at 450 cr.
            var trade = Trade(listings: Listing(1, "ask", "structural_alloys", 1, 100L) + ","
                + Listing(2, "ask", "structural_alloys", 7000, 45000L) + "," + Listing(3, "ask", "industrial_parts", 7000, 52000L));
            long Bill(int alloys, int parts) => 100L + (alloys - 1) * 45000L + parts * 52000L;
            Assert.AreEqual(Bill(5, 2), TacSimEconomyParsers.BuildRigLeaseVsBuildAdvisor(trade).ProspectorRow.BuildFinishedBomMinor, "B-041");
            Assert.AreEqual(Bill(5, 2), TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(trade).BestProspectorRow.BuyFinishedBomMinor, "B-041");
            var dray = TacSimEconomyParsers.BuildShipyardHullCommissionScheduler(trade).Rows.Single(row => row.HullId == "dray");
            Assert.AreEqual(Bill(dray.AlloysQty, dray.PartsQty), dray.BomCostMinor, "B-041");
            Assert.Greater(TacSimEconomyParsers.BuildHeavyRecoveryFleetAdvisor(trade).TychoCrawlerBomMinor, 5000000L, "B-041");

            // Past what is here come the other ports, and past them the reference price.
            var thin = Trade(
                listings: Listing(1, "ask", "structural_alloys", 1, 100L),
                bulletins: $@"""structural_alloys"": [{AskAt("stickney", 45000L, 2)}], ""industrial_parts"": [{AskAt("stickney", 52000L, 9)}]");
            long reference = Content("market/goods.json")["goods"].AsArray().Single(g => g.Str("id") == "structural_alloys").Long("reference_major") * 100L;
            Assert.AreEqual(100L + 2L * 45000L + 2L * reference + 2L * 52000L,
                TacSimEconomyParsers.BuildRigLeaseVsBuildAdvisor(thin).ProspectorRow.BuildFinishedBomMinor, "B-041");
        }

        private static long Reference(string good) =>
            Content("market/goods.json")["goods"].AsArray().Single(g => g.Str("id") == good).Long("reference_major") * 100L;

        [Test]
        public void OneCheapListingDoesNotPriceTheBillOfAnyWorksCard()
        {
            // The only alloys here are a tonne at 1 cr. The next port has 2 t at 450 cr, and the rest is at the reference price.
            var trade = Trade(
                listings: Listing(1, "ask", "structural_alloys", 1, 100L),
                bulletins: $@"""structural_alloys"": [{AskAt("stickney", 45000L, 2)}]",
                balance: @"""balance_minor"": 100000, ""balance_text"": ""1000.00cr"",");
            long Alloys(int qty) => 100L + System.Math.Min(2, qty - 1) * 45000L + System.Math.Max(0, qty - 3) * Reference("structural_alloys");
            long parts = Reference("industrial_parts");
            long boards = Reference("instrument_boards");

            var plan = TacSimEconomyParsers.BuildRecipeProcurementPlan(trade, "fittings");
            Assert.AreEqual(("structural_alloys", 5, (long?)Alloys(5)),
                (plan.Ingredients[0].GoodId, plan.Ingredients[0].ShortfallQty, plan.Ingredients[0].EstimatedBuyCostMinor), "B-041");
            Assert.AreEqual(((long?)(Alloys(5) + Reference("carbon_ore")), false, false),
                (plan.EstimatedShortfallCostMinor, plan.Affordable, plan.AllLocallyBuyable), "B-041");
            var orders = TacSimEconomyParsers.ParseIndustryOrderLines(
                new[] { "The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys." }, out _);
            Assert.AreEqual(Alloys(5), TacSimEconomyParsers.BuildIndustryQueueTracker(orders, trade).TotalEstimatedShortfallCostMinor, "B-041");

            Assert.AreEqual(Alloys(25) + 8L * parts + 2L * Reference("carbon_ore"),
                TacSimEconomyParsers.BuildPowerPlantWorksAdvisor(trade).Rows.Single(row => row.RecipeId == "plant_hauler").BomCostMinor, "B-041");
            Assert.AreEqual(Alloys(3) + parts,
                TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(trade).Rows.Single(row => row.RecipeId == "mount_105").BomCostMinor, "B-041");
            var relay = TacSimEconomyParsers.BuildTwoStageRelayChainPlanner(trade);
            Assert.AreEqual((Alloys(2) + boards, 2L * boards, Alloys(2) + 3L * boards),
                (relay.Stage1BlankBomMinor, relay.Stage2AdditionalBomMinor, relay.TotalChainBomMinor), "B-041");
            var sale = TacSimEconomyParsers.ParseSalvageDeskLines(new[]
            {
                "Hulls for sale by the recovery houses:", "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr."
            });
            Assert.AreEqual(Alloys(3) + parts, TacSimEconomyParsers.BuildSalvagePortfolioAdvisor(sale, trade).ForSaleDeals[0].EstNewBuildMaterialMinor, "B-041");
            var pods = TacSimEconomyParsers.BuildSensorEwRefitAdvisor(Trade(listings: Listing(1, "ask", "strategic_ore", 1, 100L)));
            Assert.AreEqual(100L + 2L * Reference("strategic_ore") + 2L * boards + 2L * parts, pods.Rows.Single(row => row.ShortId == "ecm_mk1").BatchBomMinor, "B-041");
        }

        [Test]
        public void OneCheapListingDoesNotPriceARecipeARefiningBatchOrALoadOfAmmunition()
        {
            string carbon = Listing(3, "ask", "carbon_ore", 90, 5000L);
            string tonne = Listing(1, "ask", "structural_alloys", 1, 100L);
            TacSimTradeAndShipState.WorksRecipeMarginSummary Fittings(string listings, string hold = "")
            {
                Assert.IsTrue(Trade(hold: hold, listings: listings).TryEvaluateWorksRecipeMargin("fittings", out var margin));
                return margin;
            }
            string beside = tonne + "," + Listing(2, "ask", "structural_alloys", 7000, 45000L) + "," + carbon;
            Assert.AreEqual(100L + 4L * 45000L + 5000L, Fittings(beside).InputValueMinor, "B-041");
            Assert.Greater(Fittings(tonne + "," + carbon).InputValueMinor, 100L + 4L * 30000L, "B-041");
            // Two batches in the hold take the cheap tonne once.
            var two = Fittings(beside, Lot("structural_alloys", 10) + "," + Lot("carbon_ore", 2));
            Assert.AreEqual(100L + 9L * 45000L + 2L * 5000L, two.MaxBatchOutputValueMinor - two.MaxBatchValueAddMinor, "B-041");

            long? Metals(string listings) =>
                TacSimEconomyParsers.AnalyzeRefiningMargins(Trade(listings: listings)).Single(row => row.RecipeId == "structural_alloys").BuyInputCostMinor;
            string metal = Listing(1, "ask", "metals", 1, 100L);
            Assert.AreEqual(100L + 4L * 20000L, Metals(metal + "," + Listing(2, "ask", "metals", 90, 20000L)), "B-041");
            Assert.IsNull(Metals(metal), "B-041");

            var ammo = Trade(listings: Listing(1, "ask", "pd_box", 1, 100L) + "," + Listing(2, "ask", "ammo_he_105", 1, 100L), more: @"""unit"": ""tacsim.unit.dray"",");
            var boxes = TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(ammo).Lines.Single(line => line.GoodSlug == "pd_box");
            Assert.Greater(boxes.MissingUnits, 1);
            Assert.AreEqual(100L + (boxes.MissingUnits - 1) * Reference("pd_box"), boxes.MissingBuyCostMinor, "B-041");
            Assert.AreEqual(
                TacSimEconomyParsers.BuildGroundMunitionsRefitAdvisor(Trade()).LineTankFullLoadMarketMinor - Reference("ammo_he_105") + 100L,
                TacSimEconomyParsers.BuildGroundMunitionsRefitAdvisor(ammo).LineTankFullLoadMarketMinor, "B-041");
        }

        [Test]
        public void OneCheapListingDoesNotPriceTheStoresOfAPassageOrTheCarbonOfAFittingsRun()
        {
            var stores = Trade(listings: Listing(1, "ask", "provisions", 1, 100L) + "," + Listing(2, "ask", "provisions", 90, 1000L)).Charted();
            Assert.AreEqual(100L + 4L * 1000L, TacSimEconomyParsers.BuildCorridorPassengerDirectoryAdvisor(stores).LocalTraveler.ProvisionsCostMinor, "B-041");
            var fare = TacSimEconomyParsers.BuildPassengerBerthEconomicsAdvisor(stores).LocalTraveler;
            Assert.AreEqual(100L + (fare.EstTripDays - 1) * 1000L, fare.ExtraProvisionsCostMinor, "B-041");
            var crew = new[] { new ParsedActiveCrewCard(), new ParsedActiveCrewCard() };
            Assert.AreEqual(100L + 2L * 1000L, TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(crew, null, stores).DailyProvisionsCostMinor, "B-041");

            // 25 t of metals make 20 t of alloys, and those take 4 t of carbon ore.
            var run = TacSimEconomyParsers.BuildOreHaulPipelinePlan(Trade(hold: Lot("metals", 25), listings: string.Join(",",
                Listing(1, "ask", "carbon_ore", 1, 100L), Listing(2, "ask", "carbon_ore", 90, 5000L), Listing(3, "bid", "industrial_parts", 100, 48000L))));
            Assert.AreEqual(20L * 48000L - 100L - 3L * 5000L, run.Single(row => row.Id == "metals_fittings_chain").Stage2ValueMinor, "B-041");
        }

        [Test]
        public void OneCheapListingDoesNotCoverTheShortfallOfAnOrder()
        {
            string here = AskAt("ceres", 100L, 1).Replace("false", "true");
            SupplyChainBottleneckPlan Card(string listings, string quotes)
            {
                var trade = Trade(listings: listings, bulletins: $@"""structural_alloys"": [{quotes}]").Charted();
                return TacSimEconomyParsers.BuildSupplyChainBottleneckAdvisor(trade, TacSimEconomyParsers.ParseIndustryOrderLines(
                    new[] { "The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys." }, out _));
            }
            string tonne = Listing(1, "ask", "structural_alloys", 1, 100L);
            string both = here + "," + AskAt("stickney", 45000L, 900);
            var beside = Card(tonne + "," + Listing(2, "ask", "structural_alloys", 7000, 45000L), both);
            Assert.AreEqual(100L + 4L * 45000L, beside.TotalLocalProcurementMinor, "B-041");
            // The first order is for the tonne at 1 cr, and the cost above counts it.
            Assert.AreEqual(("buy_local", "Buy 5t Local", "+market/buy structural_alloys 1"),
                (beside.Materials[0].CoverageStatus, beside.Materials[0].CoverageLabel, beside.Materials[0].ActionCommand), "B-041");
            var alone = Card(tonne, both);
            Assert.AreEqual((100L, "source_remote", "1t Local, Rest @ stickney", 1, "+ship/plan stickney"), (
                alone.TotalLocalProcurementMinor, alone.Materials[0].CoverageStatus, alone.Materials[0].CoverageLabel,
                alone.Materials[0].LocalFillQty, alone.Materials[0].ActionCommand), "B-041");
            // The port here is no place to sail to.
            Assert.AreEqual("1t Local, Check Depth", Card(tonne, here).Materials[0].CoverageLabel, "B-041");
        }

        [Test]
        public void AGoodThatNoPortBidsForHasNoPriceOnceABulletinIsRead()
        {
            const string bulletins = @"""metal_ore"": [{0}], ""structural_alloys"": [{1}], ""metals"": [{2}]";
            string hold = string.Join(",", Lot("strategic_ore", 40), Lot("metals", 40), Lot("structural_alloys", 40));
            var trade = Trade(hold: hold, bulletins: bulletins
                .Replace("{0}", BidAt("ceres", 7000L, 240)).Replace("{1}", BidAt("deimos", 46000L, 9)).Replace("{2}", BidAt("stickney", 28000L, 0))).Charted();
            var mills = TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(trade);
            Assert.AreEqual((0, string.Empty, "No Mill Bids Now"), (mills.Rows.Count, mills.PlanBestMillCommand, mills.StatusLabel));
            var sinks = TacSimEconomyParsers.BuildExportFaucetDemandSinkAdvisor(trade);
            CollectionAssert.AreEqual(new[] { "deimos structural_alloys" }, sinks.Rows.Select(row => $"{row.PortId} {row.GoodSlug}"));
            Assert.AreEqual(9L * 46000L, sinks.MatchedStowedSink.StowedSinkValueMinor);
            Assert.IsFalse(trade.TryResolveWashFamilyOreMarket("strategic", out _));
            // The player can still pick the ore of a rock: it has no price, and it is never the best.
            CollectionAssert.AreEqual(new[] { ("metal_ore", "70cr/t", true), ("strategic_ore", "no bid now", false) },
                trade.GetSpectralOreFamilyOptions("M-TYPE").Select(o => (o.OreSlug, o.BidLabel, o.IsTopValue)));
            CollectionAssert.AreEqual(new[] { ("ice_ore", "no bid now", false), ("carbon_ore", "no bid now", false) },
                trade.GetSpectralOreFamilyOptions("C-TYPE").Select(o => (o.OreSlug, o.BidLabel, o.IsTopValue)));
            Assert.IsTrue(trade.TryResolveWashFamilyOreMarket("metals", out _));
            var ice = TacSimEconomyParsers.EvaluateOreRefiningChains(trade).Single(chain => chain.OreSlug == "ice_ore");
            Assert.AreEqual(("Corridor Ref", false), (ice.Stages[0].BestPortName, ice.Stages[0].IsLiveBulletin));

            // Before one is read, the posted bids stand in, each for no more than the house takes.
            var before = Trade(hold: hold);
            var bid = TacSimReference.PostedBid("stickney", "strategic_ore");
            Assert.Less(bid.Cap, 40);
            Assert.AreEqual(bid.Cap * bid.PriceMinor,
                TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(before).Rows.Single(row => row.Id == "stickney_strategic").StowedRevenueMinor);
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
        public void OneCheapListingDoesNotPriceADaysTradeOrFillTheTank()
        {
            var quotes = Trade("stickney", bulletins: $@"""metals"": [{AskAt("ceres", 100L, 1)}, {AskAt("luna", 20000L, 4000)}, {BidAt("stickney", 28000L, 40)}]");
            var mill = TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(quotes).Rows.Single(row => row.Id == "stickney_metals");
            Assert.AreEqual(TacSimTradeAndShipState.RoundHalfUp((100L + 39L * 20000L) / 40.0), mill.SourceAskMinor, "B-041");
            var boards = Trade(bulletins: $@"""instrument_boards"": [{AskAt("stickney", 100L, 1)}, {AskAt("luna", 90000L, 4000)}, {BidAt("deimos", 110000L, 26)}]");
            var sink = TacSimEconomyParsers.BuildExportFaucetDemandSinkAdvisor(boards).Rows
                .Single(row => row.GoodSlug == "instrument_boards" && row.PortId == "deimos");
            Assert.AreEqual(TacSimTradeAndShipState.RoundHalfUp((100L + (sink.PerIcDay - 1) * 90000L) / (double)sink.PerIcDay), sink.CheapestAskMinor, "B-041");

            FuelBunkeringPlan Fuel(string listings, string elsewhere = "") => TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Trade(
                "stickney", listings: listings, bulletins: $@"""propellant"": [{elsewhere}]",
                stowage: @"""tank_kg"": 20000, ""tank_limit_kg"": 80000, ""stores_days"": 120, ""stores_limit_days"": 120,"));
            string plenty = Listing(1, "ask", "propellant", 500, 6000L);
            // The order takes the cheapest seller that has all of it, so the tonne at 1 cr is no part of the price.
            StringAssert.Contains("No one seller here has {amount} {name}", ShippedLane.Rust("mush-market/src/buy.rs"));
            var mixed = Fuel(Listing(2, "ask", "propellant", 1, 100L) + "," + plenty);
            Assert.AreEqual(("bunker_now", "+market/buy propellant 60"), (mixed.Verdict, mixed.BuyFuelCommand), "B-041");
            StringAssert.Contains("all 60t (3,600cr)", mixed.AdvisoryNote, "B-041");
            // It asks for no more than one seller has.
            var halves = Fuel(Listing(1, "ask", "propellant", 30, 6000L) + "," + Listing(2, "ask", "propellant", 31, 6100L));
            Assert.AreEqual(("bunker_now", "+market/buy propellant 31"), (halves.Verdict, halves.BuyFuelCommand), "B-041");
            StringAssert.Contains("top up 31t (1,891cr, the most that one seller here has)", halves.AdvisoryNote, "B-041");
            var part = Fuel(Listing(1, "ask", "propellant", 1, 100L) + "," + Listing(2, "ask", "propellant", 30, 5000L), AskAt("ceres", 4000L, 500));
            Assert.AreEqual(("part_here", "Only 31t Here", "+market/buy propellant 30"), (part.Verdict, part.VerdictLabel, part.BuyFuelCommand), "B-041");
            Assert.AreEqual(
                "Of the 60t missing, only 31t is sold here. One order takes 30t (1,500cr, the most that one seller here has). ceres asks 40cr/t.",
                part.AdvisoryNote, "B-041");
            // A dear price is named first, also where the port is a tonne short of the need.
            foreach (int onSale in new[] { 59, 60 })
            {
                var dear = Fuel(Listing(1, "ask", "propellant", onSale, 12000L), AskAt("ceres", 4000L, 500));
                Assert.AreEqual(("buy_minimum_only", "Markup +200% — Buy Min", "+market/buy propellant 20"), (dear.Verdict, dear.VerdictLabel, dear.BuyFuelCommand), $"B-041: {onSale}");
            }
            Assert.AreEqual("Only 19t Here", Fuel(Listing(1, "ask", "propellant", 19, 12000L), AskAt("ceres", 4000L, 500)).VerdictLabel, "B-041");
            // One tonne at 1 cr does not fill the tank.
            Assert.AreEqual("Only 1t Here", Fuel(Listing(1, "ask", "propellant", 1, 100L), AskAt("ceres", 4000L, 500)).VerdictLabel, "B-041");
            var stores = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Trade("stickney",
                listings: Listing(1, "ask", "provisions", 1, 100L) + "," + Listing(2, "ask", "provisions", 90, 1000L),
                stowage: @"""tank_kg"": 80000, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120,"));
            Assert.AreEqual("+market/buy provisions 90", stores.BuyStoresCommand, "B-041");
            StringAssert.Contains("Stores need 120 crew-days (900cr for 90, the most that one seller here has).", stores.AdvisoryNote, "B-041");
            // Another port's tonne at 1 cr is no cheaper place to fill 60 t.
            var tonne = Fuel(plenty, AskAt("ceres", 100L, 1));
            Assert.AreEqual(("bunker_now", 0L), (tonne.Verdict, tonne.FuelFillSavingsMinor), "B-041");
            var cheaper = Fuel(plenty, AskAt("ceres", 4000L, 500));
            Assert.AreEqual((50, 120000L), (cheaper.LocalFuelMarkupPct, cheaper.FuelFillSavingsMinor), "B-041");
        }

        [Test]
        public void OneCheapListingIsNotAllThatAPortHasToAPlayerAboard()
        {
            // Stickney has 1 t at 1 cr beside 500 t at 60 cr. The bulletin prices the tonne alone.
            StringAssert.Contains("How much is on offer at `best_ask_minor`", ShippedLane.Rust("tacsim/src/port/bulletin.rs"));
            TacSimTradeAndShipState Aboard(string good, long price = 100L) => Trade("stickney", aboard: true,
                bulletins: $@"""{good}"": [{AskAt("stickney", price, 1).Replace(@"""best_ask_qty"": 1", @"""best_ask_qty"": 1, ""ask_qty"": 501")}, {AskAt("ceres", 4000L, 500)}]",
                stowage: @"""tank_kg"": 20000, ""tank_limit_kg"": 80000, ""stores_days"": 60, ""stores_limit_days"": 120,").Charted();
            var fuel = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Aboard("propellant"));
            Assert.AreEqual(("not_read", "Bulletin: 1t at 1cr/t", "", ""),
                (fuel.Verdict, fuel.VerdictLabel, fuel.BuyFuelCommand, fuel.PlanCheapestFuelPortCommand), "B-041");
            StringAssert.Contains("The bulletin has 1t here at 1cr/t, its best price. What dearer sellers have is not read.", fuel.AdvisoryNote, "B-041");
            // Ceres is cheaper than the best price here, and so than every price here.
            var dear = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Aboard("propellant", 12000L));
            Assert.AreEqual(("not_read", "+ship/plan ceres"), (dear.Verdict, dear.PlanCheapestFuelPortCommand), "B-041");
            StringAssert.Contains("(1cr for 1, all that the bulletin prices here)", TacSimEconomyParsers.BuildFuelBunkeringAdvisor(Aboard("provisions")).AdvisoryNote, "B-041");

            var supply = TacSimEconomyParsers.BuildSupplyChainBottleneckAdvisor(Aboard("structural_alloys"), TacSimEconomyParsers.ParseIndustryOrderLines(
                new[] { "The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys." }, out _));
            Assert.AreEqual(("1t at Bulletin Price, Rest Not Read", 1, ""),
                (supply.Materials[0].CoverageLabel, supply.Materials[0].LocalFillQty, supply.Materials[0].ActionCommand), "B-041");
            StringAssert.Contains("(~1cr to buy what is priced here)", supply.AdvisoryNote, "B-041");
        }

        private static readonly string BatchInputs = string.Join(",", Listing(11, "ask", "structural_alloys", 9, 40000L),
            Listing(12, "ask", "carbon_ore", 9, 5000L), Listing(13, "ask", "volatiles", 9, 10000L));

        [Test]
        public void OneCheapListingDoesNotPriceARestockOfTheMagazinesOrAWorksBatchBesideIt()
        {
            // The rotary lacks 8 boxes. One is for sale at 1 cr.
            var bay = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Escort (#88) stands in a workshop.", "  hull      intact     400/400", "      pdc_rotary  intact  0/4000 rounds"
            });
            string box = Listing(1, "ask", "pd_box", 1, 100L);
            MunitionsRestockPlan Restock(string listings) => TacSimEconomyParsers.BuildMunitionsRestockPlan(Trade(listings: listings), bay);
            MunitionsRestockRow Row(string listings) => Restock(listings).Rows.Single(row => row.GoodId == "pd_box");
            long eight = 100L + 7L * Reference("pd_box");
            Assert.AreEqual((8, eight, (long?)55000L), (Row(box + "," + BatchInputs).ShortfallUnits, Row(box + "," + BatchInputs).BuyShortfallCostMinor,
                Row(box + "," + BatchInputs).WorksEstimatedCostMinor), "B-041");
            Assert.AreEqual(eight, Restock(box + "," + BatchInputs).TotalEstimatedBuyCostMinor, "B-041");
            // A batch is 24 boxes, and only one of them costs 1 cr.
            Assert.AreEqual("Quote Works Fee", Row(box + "," + BatchInputs).VerdictLabel, "B-041");
            // The works makes none from inputs that nobody here sells.
            Assert.AreEqual(("Buy Local", (long?)null), (Row(box).VerdictLabel, Row(box).WorksEstimatedCostMinor), "B-041");
            Assert.AreEqual("Check Works", Row("").VerdictLabel, "B-041");
        }

        [Test]
        public void OneCheapListingDoesNotPriceTheFuelAndTheStoresThatStayWithAHull()
        {
            var trade = Trade(listings: Listing(1, "ask", "propellant", 1, 100L),
                stowage: @"""tank_kg"": 50000, ""tank_limit_kg"": 80000, ""stores_days"": 30, ""stores_limit_days"": 120,");
            long value = 100L + 49L * 4000L + 30L * 1000L;
            var charter = TacSimEconomyParsers.ParseCoopStatementLines(new[] { "Statement: the Salt Moth (FPC-D-01-01), First Captain program.", "Charter: in force." });
            var release = TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(trade, charter);
            Assert.AreEqual((value, "high_forfeit_exposure", "Forfeit Risk 2,261cr"), (release.ForfeitValueMinor, release.Status, release.StatusLabel), "B-041");
            var resale = TacSimEconomyParsers.BuildHullResaleReadinessAdvisor(trade);
            Assert.AreEqual(value, resale.FuelAndStoresForfeitMinor, "B-041");
            StringAssert.Contains("Include 2,261cr of onboard fuel/stores", resale.AdvisoryNote, "B-041");
        }

        [Test]
        public void AGoodIsNotSaidToBeSoldHereWhenItsPriceIsFromElsewhere()
        {
            const string from = "priced from the bulletin and the catalog";
            string Here(TacSimTradeAndShipState trade) => TacSimEconomyParsers.BuildRecipeProcurementPlan(trade, "fittings").SoldHere;
            string carbon = Listing(1, "ask", "carbon_ore", 9, 5000L);
            Assert.AreEqual($"None sold here, {from}", Here(Trade()), "B-041");
            Assert.AreEqual($"Partial local stock, the rest {from}", Here(Trade(listings: carbon)), "B-041");
            Assert.AreEqual("", Here(Trade(listings: carbon + "," + Listing(2, "ask", "structural_alloys", 5, 45000L))), "B-041");
            // Aboard, the exchange is not read.
            Assert.AreEqual($"Exchange not read, {from}", Here(Trade(aboard: true)), "B-041");

            // The bay's parts: the works makes one only from inputs that can be had here.
            const string cannon = "tacsim.part.weapon.cannon_105";
            (string, long?) Part(string listings)
            {
                var row = TacSimEconomyParsers.BuildBayRefitPartsPlan(Trade(listings: listings), null).Single(part => part.PartId == cannon);
                return (row.VerdictLabel, row.WorksEstimatedCostMinor);
            }
            string mount = Listing(1, "ask", cannon, 2, 2800000L);
            Assert.AreEqual(("Buy Local", (long?)null), Part(mount), "B-041");
            Assert.AreEqual(("Check Works", (long?)null), Part(""), "B-041");
            Assert.AreEqual("Quote Works Fee", Part(mount + "," + Listing(2, "ask", "structural_alloys", 50, 40000L) + "," + Listing(3, "ask", "industrial_parts", 50, 45000L)).Item1, "B-041");

            // The desk prints both.
            var root = new GameObject("SoldHereRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.BindTradeState(Trade());
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The works here: 4 slots, 1 free.", "  Order 21: fittings x1, booked, short 5 structural_alloys."
                });
                hud.EconomyPanels.SetProfitAdvisorOpen(true);
                hud.EconomyPanels.SetBomProcurementSelectionForTests("fittings", 1);
                var texts = root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Select(text => text.text).ToList();
                Assert.IsTrue(texts.Any(text => text.Contains($"Shortfall buy 2,050cr · None sold here, {from}")), "B-041: the recipe");
                Assert.IsTrue(texts.Any(text => text.Contains("Buy 5 (2,000cr, 0 local)")), "B-041: the queue");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AFigureAtAnExactHalfRoundsAsItDoesOnTheWeb()
        {
            // JavaScript's Math.round takes a half up, below zero too.
            Assert.AreEqual((63, 3, -2, -3), (
                TacSimTradeAndShipState.RoundHalfUpInt(62.5), TacSimTradeAndShipState.RoundHalfUpInt(2.5),
                TacSimTradeAndShipState.RoundHalfUpInt(-2.5), TacSimTradeAndShipState.RoundHalfUpInt(-2.51)), "B-231");
            var bay = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Line Tank (#44) stands in a workshop.", "  hull      damaged    125/200", "      cannon    intact  125/200 rounds"
            });
            Assert.AreEqual((63, 63), (bay.Sections[0].Pct, bay.Components[0].AmmoPct), "B-231");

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

        private static BidVsAskNetProceedsRow BidVsAsk(bool charter, int hold, int locker, string charterLine = "Charter: in force.") =>
            TacSimEconomyParsers.BuildBidVsAskNetProceedsAdvisor(
                Trade(
                    hold: hold > 0 ? Lot("metal_ore", hold) : "",
                    locker: locker > 0 ? Lot("metal_ore", locker) : "",
                    listings: Listing(1, "bid", "metal_ore", 240, 7000L) + "," + Listing(2, "ask", "metal_ore", 5, 9100L),
                    charter: charter),
                charterLine == null ? null : TacSimEconomyParsers.ParseCoopStatementLines(new[]
                {
                    "The Slack Water (FPC-D-04-01).",
                    charterLine,
                    "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr."
                })).Rows[0];

        [Test]
        public void TheCoopTakesItsShareBeforeItsStatementIsReadAndWhileABuyoutWaits()
        {
            // The server's flag is of every charter that takes a share, and the program's own share is 25%.
            StringAssert.IsMatch(@"let charter_locked =\s*vault\.is_some_and\(\|v\| crate::port::proceeds::is_chartered_hold", ShippedLane.Rust("tacsim/src/port/ship.rs"));
            Assert.AreEqual(250, Ports["ceres"]["programme"].Int("share_permille"));
            var inForce = BidVsAsk(true, 20, 0);
            foreach (string line in new[] { null, "Charter: buyout being entered." })
            {
                var row = BidVsAsk(true, 20, 0, line);
                Assert.AreEqual((inForce.NetBidTotalMinor, inForce.NetSuggestedAskTotalMinor, inForce.BreakEvenAskUnitMinor),
                    (row.NetBidTotalMinor, row.NetSuggestedAskTotalMinor, row.BreakEvenAskUnitMinor), "B-235");
            }
        }

        [Test]
        public void TheBidAndTheAskAreComparedForNoMoreThanTheBidsTake()
        {
            BidVsAskNetProceedsPlan Plan(string good, int qty, long askMinor, params (long Price, int Qty)[] bids) =>
                TacSimEconomyParsers.BuildBidVsAskNetProceedsAdvisor(Trade("stickney", hold: Lot(good, qty), listings:
                    string.Join(",", bids.Select((bid, i) => Listing(i + 1, "bid", good, bid.Qty, bid.Price))) + "," + Listing(9, "ask", good, 50, askMinor)));
            // One tonne at 900 cr, and the rest at 200 cr.
            var metals = Plan("metals", 50, 30000L, (90000L, 1), (20000L, 4000));
            Assert.AreEqual((50, 90000L + 49L * 20000L, "post_ask_wins"), (metals.Rows[0].BidTakesQty, metals.Rows[0].NetBidTotalMinor, metals.Rows[0].Decision), "B-041");
            StringAssert.DoesNotContain("take only", metals.AdvisoryNote, "B-041");
            var ore = Plan("strategic_ore", 86, 84100L, (70000L, 12));
            Assert.AreEqual((86, 12, 840000L, 12L * 84000L - 10080L - 30240L - 10080L),
                (ore.Rows[0].Quantity, ore.Rows[0].BidTakesQty, ore.Rows[0].NetBidTotalMinor, ore.Rows[0].NetSuggestedAskTotalMinor), "B-041");
            StringAssert.Contains("The bids here take only 12 of 86 strategic_ore, and the figures are for those.", ore.AdvisoryNote, "B-041");
            Assert.AreEqual("no_bid_post_ask", Plan("metals", 5, 30000L, (90000L, 0)).Rows[0].Decision, "B-041");
        }

        [Test]
        public void TheCoopTakesItsShareFromItsOwnPriceAndItsOwnHold()
        {
            long reference = Ports["ceres"]["programme"]["reference_minor"].Long("metal_ore");
            long Share(long unit, int qty) => ((unit - reference) * qty * 250L) / 1000L;
            // 20 t at 70 cr, and the same at the 90 cr that undercuts the ask: 1% of that is above the least listing fee.
            Assert.AreEqual(140000L - Share(7000L, 20), BidVsAsk(true, 20, 0).NetBidTotalMinor, "B-235");
            Assert.AreEqual(180000L - 9000L - Share(9000L, 20), BidVsAsk(true, 20, 0).NetSuggestedAskTotalMinor, "B-235");
            Assert.AreEqual(140000L - Share(7000L, 5), BidVsAsk(true, 5, 15).NetBidTotalMinor, "B-235");
            Assert.AreEqual(140000L, BidVsAsk(false, 20, 0).NetBidTotalMinor, "B-235");
        }

        [Test]
        public void AListingCostsAtLeastTheFloor()
        {
            long floor = long.Parse(Regex.Match(ShippedLane.Rust("tacsim/src/port/berth.rs"), @"LISTING_FLOOR_CR: u64 = (\d+);").Groups[1].Value) * 100L;
            CollectionAssert.AreEqual(
                new[] { 0L, floor, floor, floor * 2L },
                new[] { 0L, 1L, floor * 100L, floor * 200L }.Select(TacSimTradeAndShipState.PersonalListingFeeMinor), "B-235");
            // 4 t at 90 cr: 10 cr to list, not 3.60 cr, and 4% at the sale.
            Assert.AreEqual(36000L - floor - 1440L, BidVsAsk(false, 4, 0).NetSuggestedAskTotalMinor, "B-235");
        }

        [Test]
        public void ABatchOfPartsSellsOnlyIntoWhatTheBidTakes()
        {
            const string ecm = "tacsim.part.sensor.ecm_mk1";
            var bid = Rows(Ports["ceres"], "bids").Single(row => row.Str("good") == ecm);
            var card = TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(Trade());
            var pods = card.Rows.Single(row => row.RecipeId == "pod_ecm");
            long price = bid.Long("price_major") * 100L;
            Assert.AreEqual((10, bid.Int("intake"), price), (pods.OutputQty, pods.SellableQty, pods.DockmasterBuybackUnitMinor), "B-236");
            Assert.AreEqual(bid.Int("intake") * price - pods.InputCostMinor, pods.BatchBuybackMarginMinor, "B-236");
            ModuleCraftVsBuyPlan Live(int qty) => TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(Trade(listings: Listing(1, "bid", ecm, qty, price)));
            Assert.AreEqual(2, Live(2).Rows.Single(row => row.RecipeId == "pod_ecm").SellableQty, "B-236");
            Assert.AreEqual(1, bid["refresh"].Int("per_ic_day"));
            StringAssert.Contains($"The Dockmaster buys {bid.Int("intake")} of 10 now, then 1 an IC day.", Live(bid.Int("intake")).AdvisoryNote, "B-236");

            // Luna has a Dockmaster and no bid for parts.
            CollectionAssert.AreEquivalent(new[] { "ceres", "stickney" }, Ports.Where(port => Rows(port.Value, "bids").Any(row => row.Str("good") == ecm)).Select(port => port.Key));
            string luna = TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(Trade("luna")).AdvisoryNote;
            StringAssert.Contains($"The Dockmasters at Ceres and Stickney each buy up to {bid.Int("intake")}, then 1 an IC day.", luna, "B-236");
            StringAssert.DoesNotContain(" now", luna, "B-236");

            // No port buys a core module.
            var cores = card.Rows.Where(row => row.Family == "core").ToList();
            Assert.AreEqual(3, cores.Count);
            foreach (var core in cores)
            {
                Assert.IsFalse(Ports.Values.SelectMany(port => Rows(port, "bids")).Any(row => row.Str("good") == core.OutputPartId));
                Assert.AreEqual((0L, 0, -core.InputCostMinor), (core.DockmasterBuybackUnitMinor, core.SellableQty, core.BatchBuybackMarginMinor), "B-236");
            }
        }

        [Test]
        public void TheOrbitalCardSaysHowMuchTheBestBidTakes()
        {
            OrbitalClusterMiningPlan Card(int qty, string unit = "tacsim.unit.dray_p") =>
                TacSimEconomyParsers.BuildOrbitalClusterMiningPlanner(Trade(
                    listings: qty > 0 ? Listing(1, "bid", "strategic_ore", qty, 60000L) : "", more: $@"""unit"": ""{unit}"","));
            int intake = Rows(Ports["ceres"], "bids").Single(row => row.Str("good") == "strategic_ore").Int("intake");
            string note = Card(intake).AdvisoryNote;
            StringAssert.Contains($"the best bid takes {intake} t for 7,200cr", note, "B-238");
            StringAssert.DoesNotContain("/ 86t hold", note, "B-238");
            StringAssert.Contains("+mine/laser B strategic: without a name the laser and the drones take metal ore", note, "B-238");
            // Both orders take the word, and without one they take the rock's first ore.
            StringAssert.Contains("\"strategic_elements\" | \"strategic\"", ShippedLane.Rust("tacsim/src/space/mining.rs"));
            Assert.AreEqual(2, Regex.Matches(ShippedLane.Rust("tacsim/src/space/commands.rs"), Regex.Escape("None => spec.spectral.primary_family()")).Count);

            // With no bid in view the price is the catalog's, and a hold is promised nothing.
            Assert.AreEqual(((int?)null, 0L), (Card(0).BestStrategicCluster.BidTakesTonnes, Card(0).BestStrategicCluster.FullHoldGrossMinor), "B-238");
            StringAssert.Contains("no bid in view, reference price 600cr/t", Card(0).AdvisoryNote, "B-238");
            StringAssert.Contains("(reference price 600cr/t)", Card(0, "tacsim.unit.dray").AdvisoryNote, "B-238");
        }
    }
}
