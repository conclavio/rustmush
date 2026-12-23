using System.Collections.Generic;
using System.IO;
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
    /// The trade desks price what a buyer wants, spend what the player has, and take goods from where the
    /// server takes them (review 53a). The rows start from the frame that the server writes. The web's twin
    /// is `web/src/lib/tacsim/tradeMoneyAndGoods.test.ts`.
    /// </summary>
    public sealed class TacSimTradeMoneyTests
    {
        private const string Unknown = @"""avg_cost_minor"": null, ""total_cost_minor"": null, ""cost_source"": ""unknown""";
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static string ServerFrame()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                string path = Path.Combine(dir.FullName, "web", "src", "lib", "fixtures", "port", "port_trade.json");
                if (File.Exists(path)) return File.ReadAllText(path);
                dir = dir.Parent;
            }
            Assert.Fail("the shared port.trade fixture was not found");
            return string.Empty;
        }

        private static TacSimTradeAndShipState Apply(string json)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(json));
            return trade.Charted();
        }

        private static TacSimTradeAndShipState Trade(
            string hold = "",
            string locker = "",
            string listings = "",
            string bulletins = "",
            string balance = @"""balance_minor"": 2500000, ""balance_text"": ""25000.00cr"",",
            bool lockerOpen = true,
            long arrears = 0L,
            string docked = @"""docked"": true, ""port"": ""ceres_port""",
            int cargoKg = 0) => Apply($@"{{
                ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"", {balance}
                ""listings"": [{listings}],
                ""ship"": {{ ""hull_id"": ""#91"", {docked}, ""stowage"": {{
                    ""vault_id"": 41, ""charter_locked"": false,
                    ""cargo_kg"": {cargoKg}, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                    ""items"": [{hold}], ""supplies"": [] }} }},
                ""locker"": {{ ""open"": {(lockerOpen ? "true" : "false")}, ""venue"": ""ceres"", ""vault_id"": {(lockerOpen ? "77" : "null")},
                    ""mass_kg"": 0, ""mass_limit_kg"": 20000, ""volume_l"": 0, ""volume_limit_l"": 40000,
                    ""arrears_minor"": {arrears}, ""items"": [{locker}] }},
                ""market_bulletins"": {{ ""published_ic_day"": 0, ""by_good"": {{ {bulletins} }} }}
            }}");

        private static string Lot(string good, int qty, int movable, string cost = Unknown) =>
            $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""unit"": ""t"", ""stowage"": ""stow.ore"", ""qty"": {qty}, ""movable_qty"": {movable},
                ""unit_mass_kg"": 1000, ""unit_volume_l"": 400, ""total_mass_kg"": {qty * 1000}, ""total_volume_l"": {qty * 400}, {cost} }}";

        /// <summary>A row as the server writes it: a filled bid stays on the board, unfunded.</summary>
        private static string Listing(int id, string side, string good, int qty, long price, bool personal = false) =>
            $@"{{ ""id"": {id}, ""side"": ""{side}"", ""good"": ""{good}"", ""good_label"": ""{good}"", ""available_qty"": {qty}, ""unit_price_minor"": {price},
                ""is_personal"": {(personal ? "true" : "false")}, ""funded"": {(qty > 0 ? "true" : "false")} }}";

        private static string BidAt(string port, long price, int qty) =>
            $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{port}"", ""best_bid_minor"": {price}, ""best_bid_qty"": {qty}, ""bid_qty"": 900, ""is_current_port"": false }}";

        private TacSimHudController Hud(TacSimTradeAndShipState trade, List<string> sent)
        {
            _root = new GameObject("TradeMoneyRoot");
            var hud = _root.AddComponent<TacSimHudController>();
            hud.OnCommandSubmitted += sent.Add;
            hud.BuildHud();
            hud.BindTradeState(trade);
            return hud;
        }

        [Test]
        public void AnUnknownCostGivesNoProfitWhateverTheStowageIs()
        {
            string bid = Listing(1, "bid", "metal_ore", 9, 7000);
            var unknown = Trade(hold: Lot("metal_ore", 3, 3), listings: bid);
            Assert.AreEqual("unknown", unknown.CargoLots[0].CostSource, "ore in an ore hold is not known to be mined");
            Assert.IsTrue(unknown.TryComputeBidProfitPreview(unknown.Listings[0], 3, out _, out _, out _, out bool hasBasis));
            Assert.IsFalse(hasBasis);
            Assert.AreEqual(1, unknown.ComputeCargoPortfolioSummary().UnknownCostLotCount);
            Assert.IsFalse(unknown.ComputeCargoPortfolioSummary().HasNetPnl);

            var mined = Trade(hold: Lot("metal_ore", 3, 3, @"""avg_cost_minor"": 0, ""total_cost_minor"": 0, ""cost_source"": ""mined"""), listings: bid);
            Assert.IsTrue(mined.TryComputeBidProfitPreview(mined.Listings[0], 3, out _, out long net, out _, out hasBasis));
            Assert.IsTrue(hasBasis);
            Assert.Greater(net, 0L);
        }

        [Test]
        public void TheProfitOfAMixedHoldLeavesTheUnknownPartOut()
        {
            var trade = Trade(
                hold: Lot("metals", 3, 3, @"""avg_cost_minor"": 20000, ""total_cost_minor"": 60000, ""cost_source"": ""purchased""") + "," + Lot("volatiles", 5, 5),
                bulletins: $@"""metals"": [{BidAt("stickney", 28000, 40)}], ""volatiles"": [{BidAt("stickney", 20000, 40)}]");
            Assert.IsTrue(trade.TryEstimateDestinationCargoNetPnl("stickney", out var net));
            Assert.AreEqual(3 * 8000L, net.NetPnlMinor);
            Assert.AreEqual("+240cr net, some cost unknown", net.Label);
            net.HasCostBasis = false;
            Assert.AreEqual("cost unknown", net.Label);
        }

        [Test]
        public void ABestPriceCoversOnlyTheUnitsAtIt()
        {
            var real = Apply(ServerFrame());
            var rows = JsonNode.Parse(ServerFrame())["market_bulletins"]["by_good"]["metals"].AsArray();
            var quotes = real.BulletinByGood["metals"];
            Assert.IsTrue(rows.Any(r => r.Int("best_ask_qty", 0) > 0));
            foreach (var row in rows)
            {
                var quote = quotes.Single(q => q.PortId == row.Str("port_id", string.Empty));
                Assert.AreEqual(row.Int("best_ask_qty", -1), quote.AskQuantity);
                Assert.AreEqual(row.Int("best_bid_qty", -1), quote.BidQuantity);
            }

            var trade = Trade(bulletins: $@"""structural_alloys"": [
                {{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""ceres"", ""best_ask_minor"": 100, ""best_ask_qty"": 1, ""ask_qty"": 7001, ""is_current_port"": true }},
                {BidAt("stickney", 52000, 60)}]");
            var orders = new List<TacSimTradeAndShipState.SailingOrderLegInput>
            {
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "buy structural_alloys, 50 t", PortLabel = "ceres" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "depart for stickney now" },
                new TacSimTradeAndShipState.SailingOrderLegInput { Summary = "sell structural_alloys, 50 t" },
            };
            Assert.IsTrue(trade.TryEvaluateSailingPlanPnl(orders, out var plan));
            Assert.AreEqual(100L, plan.EstBuyOutlayMinor);
            Assert.AreEqual(52000L, plan.EstSellRevenueMinor);
        }

        [Test]
        public void TheCreditsBuyDownTheAsksNotAtTheCheapestPrice()
        {
            var trade = Trade(
                listings: Listing(1, "ask", "structural_alloys", 7000, 45000) + "," + Listing(2, "ask", "structural_alloys", 1, 100),
                balance: @"""balance_minor"": 1000000, ""balance_text"": ""10000.00cr"",");
            Assert.IsTrue(trade.TryEvaluateSailingOrderLegPreview(true, "structural_alloys", "count", 50, 0, "stickney", out var leg));
            Assert.AreEqual((23, 23, true), (leg.AffordableQty, leg.RecommendedClampQty, leg.ShortCredits));
            Assert.IsTrue(trade.TryEvaluateHistoryLiveBookContext("structural_alloys", null, null, out var book));
            Assert.AreEqual((7001, 23), (book.LiveAskQty, book.AffordableBuyUnits));
        }

        [Test]
        public void OneHighBidForAUnitNeverHidesThePortThatTakesTheRest()
        {
            string alloys = $@"""structural_alloys"": [{BidAt("titan", 77000, 1)}, {BidAt("ceres", 52000, 400)}, {BidAt("stickney", 51000, 400)}]";
            var trade = Trade(hold: Lot("structural_alloys", 50, 50), bulletins: alloys);
            Assert.AreEqual(50 * 52000L, trade.ComputeCargoPortfolioSummary().EstimatedBestMarketValueMinor);
            Assert.IsTrue(trade.TryEvaluateWorksRecipeMargin("structural_alloys", out var works));
            Assert.AreEqual((works.OutputQty * 52000L, "ceres"), (works.OutputValueMinor, works.BestSellPortName));

            // The same for a spread, a hauler's lane and the ore of a cluster.
            string bids = $"{BidAt("titan", 77000, 1)}, {BidAt("stickney", 51000, 400)}";
            const string ask = @"{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""ceres"", ""best_ask_minor"": 20000, ""best_ask_qty"": 90, ""is_current_port"": true }";
            var lanes = Trade(bulletins: $@"""structural_alloys"": [{ask}, {bids}], ""metal_ore"": [{bids}]");
            var spread = lanes.ComputeBulletinSpreadMatrix().Single();
            Assert.AreEqual(("stickney", 90 * 31000L), (spread.SellPortId, spread.EstLoadProfitMinor));
            var lane = TacSimEconomyParsers.BuildNpcHaulerCompetitionAdvisor(lanes).Rows.Single();
            Assert.AreEqual(("stickney", lane.LotTonnes * 31000L), (lane.DestPortId, lane.LotProfitMinor));
            Assert.IsTrue(TacSimEconomyParsers.BuildOrbitalClusterMiningPlanner(lanes).Rows.Where(r => r.BestOreSlug == "metal_ore").All(r => r.FullHoldGrossMinor > 77000L));

            // The same for the spread matrix, and one cheap unit on offer hides no port either.
            const string cheap = @"{ ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""luna"", ""best_ask_minor"": 100, ""best_ask_qty"": 1 }";
            var matrix = TacSimEconomyParsers.BuildCommoditySpreadMatrixAdvisor(Trade(bulletins: $@"""structural_alloys"": [{cheap}, {ask}, {bids}]")).Rows.Single();
            Assert.AreEqual(("ceres", "stickney", 90), (matrix.CheapestAskPortId, matrix.BestBidPortId, matrix.ExecutableUnits));
            Assert.AreEqual((90 * 31000L, "+ship/plan stickney"), (matrix.EstExecutableProfitMinor, matrix.PlotSellCommand));

            // Stickney pays 60 cr for 20 t of carbon ore, and Ligeia Terminal 55 cr for 120 t.
            var real = Apply(ServerFrame());
            CommoditySpreadMatrixRow Alloys() =>
                TacSimEconomyParsers.BuildCommoditySpreadMatrixAdvisor(real).Rows.Single(r => r.GoodSlug == "structural_alloys");
            Assert.AreEqual(("luna", "titan", 100), (Alloys().CheapestAskPortId, Alloys().BestBidPortId, Alloys().ExecutableUnits));
            real.BulletinByGood["structural_alloys"].Single(q => q.PortId == "titan").BidQuantity = 2;
            Assert.AreEqual(("luna", "ceres", 100), (Alloys().CheapestAskPortId, Alloys().BestBidPortId, Alloys().ExecutableUnits));
            Assert.IsTrue(real.TryResolveWashFamilyOreMarket("carbon", out var carbon));
            Assert.AreEqual(("Ligeia Terminal", 100 * 5500L), (carbon.BestPortLabel, carbon.EstFullHoldMinor));
        }

        [Test]
        public void AnOrbitalRockIsWorthNoMoreOreThanAPortWants()
        {
            var real = Apply(ServerFrame());
            var rock = new TacSimTradeAndShipState.OrbitalRockAssayRecord();
            foreach (var (good, tonnes) in new[] { ("strategic_ore", 40), ("carbon_ore", 100), ("gravel", 9) })
                rock.Reserves.Add(new TacSimTradeAndShipState.OrbitalRockReserveEntry { GoodId = good, Tonnes = tonnes });
            // Stickney wants 12 t of strategic ore at 700 cr, and Ligeia Terminal pays 55 cr for 120 t of carbon ore.
            Assert.AreEqual(12 * 70000L + 100 * 5500L, real.EvaluateOrbitalRockReserveValueMinor(rock));
            real.BulletinByGood["strategic_ore"].Add(new PortBulletinQuote { PortId = "luna", BestBidMinor = 500000L, BidQuantity = 1 });
            Assert.AreEqual(12 * 70000L + 100 * 5500L, real.EvaluateOrbitalRockReserveValueMinor(rock));
        }

        [Test]
        public void ARefinedBatchIsWorthWhatItsBuyerTakes()
        {
            var trade = Trade(bulletins: $@"""metals"": [{BidAt("stickney", 90000, 1)}], ""metal_ore"": [{BidAt("ceres", 7000, 60)}]");
            Assert.IsTrue(trade.TryEvaluateCargoRefiningOpportunity("metal_ore", 100, out var opp));
            Assert.AreEqual((60 * 7000L, 90000L), (opp.RawSaleMinor, opp.RefinedSaleMinor));
            Assert.Less(opp.ValueAddMinor, 0L);
        }

        private const string Plant = "tacsim.part.plant.light_mk1";
        private const string UnderWay = @"""docked"": false, ""port"": null";
        private const string AtStickney = @"""docked"": true, ""port"": ""stickney_port""";

        private static CargoLiquidationRow Liquidation(TacSimTradeAndShipState trade) =>
            TacSimEconomyParsers.BuildCargoLiquidationPlan(trade).Rows[0];

        private static HistoryPriceSignalPlan Signal(TacSimTradeAndShipState trade)
        {
            var history = new ParsedPriceHistorySummary { GoodLabel = "metals", BidAverageMajor = 100.0 };
            for (int i = 0; i < 2; i++) history.RowsNewestFirst.Add(new ParsedPriceHistoryRow { BidMajor = 1.0 });
            return TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(history, trade);
        }

        [Test]
        public void APortHouseBuysFromTheDockedHoldAndAPlayerFromTheLockerToo()
        {
            string house = Listing(134, "bid", "metals", 9, 20000);
            var stored = Trade(locker: Lot("metals", 5, 5), listings: house);
            var row = Liquidation(stored);
            Assert.AreEqual((string.Empty, string.Empty), (row.SellLocalCommand, row.SellLockerCommand));
            Assert.AreEqual((5, "@inv/move 77/metals:5=41"), (row.LoadLockerQty, row.LoadLockerCommand));
            Assert.AreEqual((string.Empty, "@inv/move 77/metals:5=41"), (Signal(stored).SellLockerCommand, Signal(stored).LoadLockerCommand));
            StringAssert.Contains("load 5 unit(s) from the locker into the hold, then sell them", Signal(stored).AdvisoryNote);

            var player = Trade(hold: Lot("metals", 2, 2), locker: Lot("metals", 5, 5), listings: Listing(134, "bid", "metals", 9, 20000, personal: true));
            row = Liquidation(player);
            Assert.AreEqual("+market/sell 134=2", row.SellLocalCommand);
            Assert.AreEqual(("+market/sell 134=5 from=77", string.Empty), (row.SellLockerCommand, row.LoadLockerCommand));
            Assert.AreEqual("+market/sell 134=5 from=77", Signal(player).SellLockerCommand);

            foreach (string away in new[] { UnderWay, AtStickney })
            {
                row = Liquidation(Trade(hold: Lot("metals", 5, 5), locker: Lot("metals", 5, 5), listings: house, docked: away));
                Assert.AreEqual((string.Empty, string.Empty), (row.SellLocalCommand, row.LoadLockerCommand));
            }
        }

        [Test]
        public void ASaleTakesLooseGoodsAndOnePart()
        {
            var sealedLot = Trade(hold: Lot("metals", 7, 5), listings: Listing(134, "bid", "metals", 9, 20000));
            Assert.AreEqual("+market/sell 134=5", Liquidation(sealedLot).SellLocalCommand);
            Assert.AreEqual("+market/sell 134=5", Signal(sealedLot).SellPeakCommand);
            var offer = sealedLot.ComputeSellableCargoOffers()[0];
            Assert.AreEqual((5, 7, false), (offer.SellQuantity, offer.HeldQuantity, offer.SellAll));
            var hud = Hud(sealedLot, new List<string>());
            hud.SetListingMaxQuantityForTests(134);
            Assert.AreEqual(5, hud.GetListingEffectiveQuantityForTests(134));

            var parts = Trade(hold: Lot(Plant, 4, 0), listings: Listing(14, "bid", Plant, 4, 300000));
            Assert.AreEqual("+market/sell 14=1", Liquidation(parts).SellLocalCommand);
            offer = parts.ComputeSellableCargoOffers()[0];
            Assert.AreEqual((1, false), (offer.SellQuantity, offer.SellAll));
        }

        /// <summary>The main button of a bid's card, or null when it can not be pressed, and how many sell buttons metals has in the hold.</summary>
        private (string Sell, string Off, int InHold) Desk(TacSimTradeAndShipState trade, out TacSimHudController hud)
        {
            if (_root != null) Object.DestroyImmediate(_root);
            hud = Hud(trade, new List<string>());
            hud.OpenTradeAndSailingModal(string.Empty, openSailingTab: false);
            hud.SetListingMaxQuantityForTests(134);
            var button = hud.ListingsScrollRectForTests.content.Find("Listing_134").GetComponentInChildren<UnityEngine.UI.Button>(true);
            string label = button.GetComponentInChildren<UnityEngine.UI.Text>(true).text.Replace("\n", " ");
            int inHold = _root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "VendorHold_metals")
                .GetComponentsInChildren<UnityEngine.UI.Button>(true).Count(b => b.gameObject.activeSelf);
            return button.interactable ? (label, null, inHold) : (null, label, inHold);
        }

        [Test]
        public void TheExchangeDeskSellsFromAHoldThatIsHereElseFromTheLockerToAPlayer()
        {
            string hold = Lot("metals", 40, 40);
            string locker = Lot("metals", 5, 5);
            string house = Listing(134, "bid", "metals", 90, 20000);
            string player = Listing(134, "bid", "metals", 90, 20000, personal: true);

            Assert.AreEqual(("SELL 40 (+8000cr)", (string)null, 2), Desk(Trade(hold: hold, locker: locker, listings: house), out var hud));
            Assert.IsTrue(hud.IsExchangeSellCargoVisible);

            foreach (string away in new[] { UnderWay, AtStickney })
            {
                // A port house takes goods from no locker, so nothing is for sale.
                Assert.AreEqual(((string)null, "NO SHIP HERE", 0), Desk(Trade(hold: hold, locker: locker, listings: house, docked: away), out hud));
                Assert.IsFalse(hud.IsExchangeSellCargoVisible);

                // A player's own bid takes what the open locker holds, and nothing from a closed one.
                Assert.AreEqual(("SELL 5 (+1000cr)", (string)null, 0), Desk(Trade(hold: hold, locker: locker, listings: player, docked: away), out hud));
                Assert.IsFalse(hud.IsExchangeSellCargoVisible);
                Assert.AreEqual(((string)null, "NO SHIP HERE", 0), Desk(Trade(hold: hold, lockerOpen: false, listings: player, docked: away), out hud));
            }
        }

        [Test]
        public void TheExchangeDeskIsDrawnAgainWhenTheShipDocksElsewhere()
        {
            var trade = Apply(ServerFrame());
            var hud = Hud(trade, new List<string>());
            hud.OpenTradeAndSailingModal(string.Empty, openSailingTab: false);
            UnityEngine.UI.Button Bid() =>
                hud.ListingsScrollRectForTests.content.Find("Listing_18").GetComponentInChildren<UnityEngine.UI.Button>(true);
            Assert.IsTrue(Bid().interactable);
            trade.ApplyPortTradeFeed(JsonNode.Parse(ServerFrame().Replace(@"""port"": ""ceres_port""", @"""port"": ""stickney_port""")));
            Assert.IsFalse(trade.IsShipDockedHere);
            Assert.IsFalse(Bid().interactable);
        }

        [Test]
        public void TheLockerCardLoadsForAPortHouseAndSellsToAPlayer()
        {
            foreach (bool personal in new[] { false, true })
            {
                var sent = new List<string>();
                var panels = Hud(Trade(locker: Lot("metals", 5, 5), listings: Listing(134, "bid", "metals", 9, 20000, personal)), sent).EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                sent.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_sell_locker", "metals"));
                CollectionAssert.AreEqual(personal ? new string[0] : new[] { "@inv/move 77/metals:5=41" }, sent, "only a sale asks again");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_sell_locker", "metals"));
                Assert.AreEqual(personal ? "+market/sell 134=5 from=77" : "@inv/move 77/metals:5=41", sent[sent.Count - 1]);
                Object.DestroyImmediate(_root);
            }
        }

        [Test]
        public void APartSellsOneAtATimeWhateverButtonIsPressed()
        {
            _root = new GameObject("PartSaleRoot");
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var sent = new List<string>();
            coord.OnCommandDispatched += sent.Add;
            var sell = typeof(TacSimGameCoordinator).GetMethod(
                "HandleMarketSellRequested",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var bid = new MarketListingRow { ListingId = 14UL, GoodCode = Plant, IsWantedBid = true };
            sell.Invoke(coord, new object[] { bid, 3, true });
            sell.Invoke(coord, new object[] { bid, 3, false });
            CollectionAssert.AreEqual(new[] { "+market/sell 14=1", "+market/sell 14=1" }, sent.Where(c => c.StartsWith("+market/sell")));
        }

        private static IndustryQueueTrackerPlan Track(TacSimTradeAndShipState trade, string good = "metals", int qty = 5) =>
            TacSimEconomyParsers.BuildIndustryQueueTracker(new[]
            {
                new ParsedIndustryOrderCard
                {
                    OrderId = "12",
                    Phase = IndustryOrderPhase.NeedsBill,
                    BuyCommand = "+works/buy 12",
                    Shortfalls = new List<IndustryOrderShortfall> { new IndustryOrderShortfall { GoodSlug = good, RequiredQty = qty } }
                }
            }, trade);

        [Test]
        public void ADeliveryTakesFromTheDockedHoldElseFromTheLocker()
        {
            Assert.AreEqual("@inv/move 77/metals:5=41", Track(Trade(locker: Lot("metals", 5, 5))).PriorityActionCommand);
            var both = Track(Trade(hold: Lot("metals", 2, 2), locker: Lot("metals", 5, 5))).Orders[0];
            Assert.AreEqual(("+works/deliver 12=metals 2", "@inv/move 77/metals:3=41"), (both.DeliverCommand, both.LoadFromLockerCommand));

            foreach (string away in new[] { UnderWay, AtStickney })
            {
                var plan = Track(Trade(hold: Lot("metals", 3, 3), locker: Lot("metals", 5, 5), docked: away));
                Assert.AreEqual("+works/deliver 12=metals 5", plan.PriorityActionCommand);
                Assert.AreEqual(string.Empty, plan.Orders[0].LoadFromLockerCommand);
            }

            var some = Trade(hold: Lot("metals", 7, 3) + "," + Lot(Plant, 2, 0));
            Assert.AreEqual("+works/deliver 12=metals 3", Track(some).Orders[0].DeliverCommand);
            Assert.AreEqual($"+works/deliver 12={Plant} 2", Track(some, Plant, 2).Orders[0].DeliverCommand);

            var full = Trade(locker: Lot("metals", 5, 5), cargoKg: 100000);
            Assert.IsTrue(string.IsNullOrEmpty(Track(full).PriorityActionCommand), "the goods are in the locker, so buying is no advice");
            Assert.AreEqual("+works/buy 12", Track(full, "volatiles").PriorityActionCommand);
        }

        [Test]
        public void AHaulShipsTheLockersLooseGoods()
        {
            var trade = Trade(hold: Lot("metals", 9, 9), locker: Lot("metals", 10, 5));
            Assert.IsTrue(trade.TryEvaluateHaulPostReadiness(10, "metals", "luna", 100, out var haul));
            Assert.AreEqual((5, false, "@inv/move 41/metals:5=77"), (haul.LockerQty, haul.IsReady, haul.QuickFixCommand));
        }

        [Test]
        public void AZeroBalanceIsABalance()
        {
            TacSimTradeAndShipState WithBalance(string balance) => Trade(
                listings: Listing(9, "ask", "metals", 40, 20000),
                bulletins: $@"""metals"": [{BidAt("stickney", 28000, 40)}]",
                balance: balance);
            int[] Loads(TacSimTradeAndShipState t) => new[]
            {
                TacSimEconomyParsers.BuildOptimalCargoMixPlan(t, "stickney").Allocations.Sum(a => a.AllocatedQty),
                TacSimEconomyParsers.RankCorridorTradeOpportunities(t).Sum(o => o.RecommendedQty),
                TacSimEconomyParsers.BuildRoundTripCircuitPlan(t).Sum(c => c.Outbound.RecommendedQty),
            };
            string Balance(long minor) => $@"""balance_minor"": {minor}, ""balance_text"": ""{minor / 100}.00cr"",";
            CollectionAssert.AreEqual(new[] { 0, 0, 0 }, Loads(WithBalance(Balance(0))));
            CollectionAssert.AreEqual(new[] { 0, 0, 0 }, Loads(WithBalance(Balance(1000))));
            CollectionAssert.AreEqual(new[] { 3, 3, 3 }, Loads(WithBalance(Balance(60000))));
            CollectionAssert.AreEqual(new[] { 40, 40, 40 }, Loads(WithBalance(string.Empty)), "no balance has been sent");
        }

        [Test]
        public void AnOptionThatIsNotOneWordBuildsNoCommand()
        {
            const string two = "Vesta Carrying";
            const string lot = "lot#0123456789abcdef";
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatHaulPostCommand(5, "metals", "luna", 100, asOrg: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatHaulPostCommand(5, "metals", "luna", 100, asOrg: "vcc", intoOrg: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatHaulAcceptCommand("7", asOrg: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatEscortPostByModeCommand("haul", null, null, null, "42", 100, asOrg: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatEscortAcceptCommand("7", "#12", asOrg: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalPostCommand(lot, 5m, asOrg: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalPostCommand(lot, 5m, privateTo: two));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 1, 5m, 77UL, privateTo: two));
            foreach (string org in new[] { "vcc", "org:vcc", "#12" })
            {
                StringAssert.EndsWith($" as={org} go", TacSimEconomyParsers.FormatHaulPostCommand(5, "metals", "luna", 100, asOrg: org));
                StringAssert.EndsWith($" as={org} go", TacSimEconomyParsers.FormatEscortPostByModeCommand("haul", null, null, null, "42", 100, asOrg: org));
            }
        }

        [Test]
        public void AWorksBatchIsWorthWhatThePortBuysOfIt()
        {
            GroundWeaponMountCraftPlan Plan(int wanted) => TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(
                Trade(listings: Listing(1, "bid", "tacsim.part.weapon.mg_coax", wanted, 150000)));
            var four = Plan(4).Rows.Single(r => r.RecipeId == "mount_mg");
            Assert.AreEqual((10, 4, 600000L), (four.OutputQty, four.SellableQty, four.BatchBuybackMinor));
            var none = Plan(0).Rows.Single(r => r.RecipeId == "mount_mg");
            Assert.AreEqual((150000L, 0, 0L), (none.BuybackUnitMinor, none.SellableQty, none.BatchBuybackMinor), "a filled bid buys nothing");
            Assert.AreNotEqual("mount_mg", Plan(0).TopPerWuRecipeId);
            var unread = TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(Trade()).Rows.Single(r => r.RecipeId == "mount_mg");
            Assert.AreEqual((4, 600000L), (unread.SellableQty, unread.BatchBuybackMinor));
            var one = Plan(1).Rows.Single(r => r.RecipeId == "mount_mg");
            Assert.AreEqual((1, 150000L), (one.SellableQty, one.BatchBuybackMinor));
            Assert.AreNotEqual("mount_mg", Plan(1).TopPerWuRecipeId);
            StringAssert.Contains("a port buys up to 4, refills 1 per IC day", Plan(4).AdvisoryNote);
        }

        [Test]
        public void TheNetWorthAddsTheHoldAndTheLocker()
        {
            var trade = Trade(
                hold: Lot("metals", 100, 100),
                locker: Lot("volatiles", 20, 20),
                listings: Listing(1, "bid", "volatiles", 90, 10000),
                bulletins: $@"""metals"": [{BidAt("stickney", 28000, 100)}]");
            var plan = TacSimEconomyParsers.BuildCargoLiquidationPlan(trade);
            var worth = TacSimEconomyParsers.BuildNetWorthAllocationAdvisor(trade, plan, TacSimEconomyParsers.BuildLockerEconomicsAdvisor(trade, plan));
            Assert.AreEqual(2800000L, worth.HoldCargoMinor);
            Assert.AreEqual(200000L, worth.LockerCargoMinor);
        }

        [Test]
        public void CargoIsWorthWhatTheBidsTakeOfIt()
        {
            var row = TacSimEconomyParsers.BuildCargoLiquidationPlan(Trade(
                hold: Lot("strategic_ore", 100, 100),
                listings: Listing(2, "bid", "strategic_ore", 8, 50000) + "," + Listing(1, "bid", "strategic_ore", 12, 60000),
                bulletins: $@"""strategic_ore"": [{BidAt("stickney", 70000, 12)}]")).Rows[0];
            Assert.AreEqual(12 * 60000L + 8 * 50000L, row.LocalValueMinor);
            Assert.AreEqual((80, 12), (row.LocalUnsoldQty, row.LocalSellQty));
            Assert.AreEqual(12 * 70000L, row.RemoteValueMinor);
            Assert.AreEqual(88, row.RemoteUnsoldQty);
            Assert.AreEqual("sell_local", row.BestAction);
        }

        [Test]
        public void TheDebtListAlreadyHoldsTheLockersRent()
        {
            var trade = Trade(balance: @"""balance_minor"": 30000, ""balance_text"": ""300.00cr"",", arrears: 20000L);
            var debts = new[] { new ParsedDebtCard { Id = "L", AmountText = "200.00cr", Creditor = "Ceres port locker" } };
            Assert.AreEqual(20000L, TacSimEconomyParsers.BuildDebtSolvencyPlan(debts, trade).TotalObligationsMinor);
            Assert.AreEqual(20000L, TacSimEconomyParsers.BuildDebtSolvencyPlan(null, trade).TotalObligationsMinor);
        }

        [Test]
        public void TheLockerDeskMovesLooseGoodsOnly()
        {
            var trade = Trade(
                hold: Lot("tacsim.part.plant.light_mk1", 1, 0) + "," + Lot("metals", 5, 2),
                locker: Lot("volatiles", 4, 3));
            _root = new GameObject("LockerRoot");
            var modal = _root.AddComponent<TacSimInventoryModal>();
            var sent = new List<string>();
            modal.BuildModal(_root.transform, null);
            modal.BindTradeState(trade);
            modal.OnTransferCommandRequested += sent.Add;
            modal.SetLockerViewOpen(true);
            foreach (var button in _root.GetComponentsInChildren<UnityEngine.UI.Button>(true).Where(b =>
                         Regex.IsMatch(b.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text ?? string.Empty, @"^(STASH|<- LOAD|SEALED)( \d+)?( ->)?$")).ToList())
                if (button.interactable) button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "@inv/move 41/metals:2=77", "@inv/move 77/volatiles:3=41" }, sent);
        }

        [Test]
        public void ALockerThatTheServerCannotReadIsNotShownAsNone()
        {
            Assert.IsFalse(new TacSimTradeAndShipState().PortLockerUnread, "no frame yet");
            var trade = Apply(@"{ ""enabled"": true, ""venue"": ""ceres"", ""locker"": null }");
            _root = new GameObject("UnreadLockerRoot");
            var modal = _root.AddComponent<TacSimInventoryModal>();
            modal.BuildModal(_root.transform, null);
            modal.BindTradeState(trade);
            modal.SetLockerViewOpen(true);
            StringAssert.Contains(TacSimTradeAndShipState.LockerUnreadText, modal.LockerSummarySnapshot);
            var title = _root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Single(t => t.text.StartsWith("PORT LOCKER ("));
            Assert.AreEqual("PORT LOCKER (not known)", title.text);
            var open = _root.GetComponentsInChildren<UnityEngine.UI.Button>(true)
                .Single(b => b.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text == "OPEN LOCKER");
            Assert.IsFalse(open.gameObject.activeSelf);
            var advice = TacSimEconomyParsers.BuildLockerEconomicsAdvisor(trade);
            Assert.AreEqual("Not Known", advice.StatusLabel);
            Assert.AreEqual(TacSimTradeAndShipState.LockerUnreadText, advice.AdvisoryNote);
            Assert.IsEmpty(advice.OpenLockerCommand);
        }

        [Test]
        public void TheLockerSellsDirectlyIntoAPlayersBidAlone()
        {
            foreach (bool personal in new[] { false, true })
            {
                _root = new GameObject("LockerSaleRoot");
                var modal = _root.AddComponent<TacSimInventoryModal>();
                var sent = new List<string>();
                modal.BuildModal(_root.transform, null);
                modal.BindTradeState(Trade(locker: Lot("metals", 5, 4), listings: Listing(134, "bid", "metals", 9, 20000, personal)));
                modal.OnTransferCommandRequested += sent.Add;
                modal.SetLockerViewOpen(true);
                Assert.AreEqual(personal, modal.TriggerLockerDirectSellForTests("metals"));
                CollectionAssert.AreEqual(personal ? new[] { "+market/sell 134=all from=77" } : new string[0], sent);
                Object.DestroyImmediate(_root);
            }
        }

        [Test]
        public void AHaulForAnOrganizationIsNotHeldBackByThePlayersOwnLocker()
        {
            var sent = new List<string>();
            var panels = Hud(Trade(balance: @"""balance_minor"": 0, ""balance_text"": ""0.00cr"","), sent).EconomyPanels;
            panels.RefreshJobsHaulReadiness();
            Assert.IsFalse(panels.IsPostHaulButtonInteractable, "the player's own locker is empty");

            panels.SetHaulOptionsForTests(0, "vcc");
            Assert.IsTrue(panels.IsPostHaulButtonInteractable);
            StringAssert.Contains("HAUL FOR vcc", panels.HaulReadinessSummarySnapshot);
            Assert.IsTrue(panels.TriggerPostHaulWaveODForTests(commit: true));
            StringAssert.EndsWith(" as=vcc go", sent[sent.Count - 1]);

            panels.SetHaulOptionsForTests(0, "Vesta Carrying");
            Assert.IsFalse(panels.IsPostHaulButtonInteractable);
            StringAssert.Contains("As org takes one word", panels.HaulReadinessSummarySnapshot);
            Assert.IsFalse(panels.TriggerPostHaulWaveODForTests(commit: true));

            panels.SetHaulOptionsForTests(0, "", "vcc");
            Assert.IsFalse(panels.TriggerPostHaulWaveODForTests(commit: true));
        }

        [Test]
        public void APurchaseAsksForThePortsFrame()
        {
            // The coordinator runs the follow-up only for a line that changed something.
            Assert.IsTrue(Trade().IngestServerLine("Agreed. Contract #12 carries it; your payment is escrowed and the goods arrive in a moment.", 1f, out var next));
            CollectionAssert.AreEqual(new[] { "ui:refresh_trade" }, next);
        }

        [Test]
        public void ABuyBidReceivesIntoTheLockerAlone()
        {
            var sent = new List<string>();
            var trade = Trade(lockerOpen: false);
            var hud = Hud(trade, sent);
            var panels = hud.EconomyPanels;
            panels.SetPersonalBidDraftForTests("metals", 1, 5m);
            StringAssert.Contains("Open a Port Locker here first", panels.BidEscrowHintSnapshot);
            Assert.IsFalse(panels.TriggerPersonalBidSubmitForTests());

            // The locker opens while the bid is on the screen. The server says so and pushes no frame, so
            // the client asks for one.
            Assert.IsTrue(trade.IngestServerLine("Your locker at ceres is open. Goods you buy here with no hold docked go into it.", 1f, out var next));
            CollectionAssert.AreEqual(new[] { "ui:refresh_trade" }, next);
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"",
                ""balance_minor"": 2500000, ""balance_text"": ""25000.00cr"", ""listings"": [],
                ""locker"": { ""open"": true, ""venue"": ""ceres"", ""vault_id"": 77, ""items"": [] } }"));
            hud.RefreshTradeTerminal();
            StringAssert.Contains("into vault#77", panels.BidEscrowHintSnapshot);
            Assert.IsTrue(panels.TriggerPersonalBidSubmitForTests());
            Assert.IsFalse(_root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Any(t => t.text.Contains("Into: Hold")));
        }
    }
}
