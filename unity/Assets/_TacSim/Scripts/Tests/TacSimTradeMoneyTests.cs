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
            return trade;
        }

        private static TacSimTradeAndShipState Trade(
            string hold = "",
            string locker = "",
            string listings = "",
            string bulletins = "",
            string balance = @"""balance_minor"": 2500000, ""balance_text"": ""25000.00cr"",",
            bool lockerOpen = true,
            long arrears = 0L) => Apply($@"{{
                ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"", {balance}
                ""listings"": [{listings}],
                ""ship"": {{ ""hull_id"": ""#91"", ""docked"": true, ""port"": ""ceres"", ""stowage"": {{
                    ""vault_id"": 41, ""charter_locked"": false,
                    ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                    ""items"": [{hold}], ""supplies"": [] }} }},
                ""locker"": {{ ""open"": {(lockerOpen ? "true" : "false")}, ""venue"": ""ceres"", ""vault_id"": {(lockerOpen ? "77" : "null")},
                    ""mass_kg"": 0, ""mass_limit_kg"": 20000, ""volume_l"": 0, ""volume_limit_l"": 40000,
                    ""arrears_minor"": {arrears}, ""items"": [{locker}] }},
                ""market_bulletins"": {{ ""published_ic_day"": 0, ""by_good"": {{ {bulletins} }} }}
            }}");

        private static string Lot(string good, int qty, int movable, string cost = Unknown) =>
            $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""unit"": ""t"", ""stowage"": ""stow.ore"", ""qty"": {qty}, ""movable_qty"": {movable},
                ""unit_mass_kg"": 1000, ""unit_volume_l"": 400, ""total_mass_kg"": {qty * 1000}, ""total_volume_l"": {qty * 400}, {cost} }}";

        private static string Listing(int id, string side, string good, int qty, long price) =>
            $@"{{ ""id"": {id}, ""side"": ""{side}"", ""good"": ""{good}"", ""good_label"": ""{good}"", ""available_qty"": {qty}, ""unit_price_minor"": {price}, ""funded"": true }}";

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
        public void SalesAndDeliveriesTakeFromTheHold()
        {
            string bid = Listing(134, "bid", "metals", 9, 20000);
            var onlyLocker = TacSimEconomyParsers.BuildCargoLiquidationPlan(Trade(locker: Lot("metals", 5, 5), listings: bid)).Rows[0];
            Assert.AreEqual(string.Empty, onlyLocker.SellLocalCommand);
            Assert.AreEqual("+market/sell 134=5 from=77", onlyLocker.SellLockerCommand);

            var both = Trade(hold: Lot("metals", 2, 2), locker: Lot("metals", 5, 5), listings: bid);
            var row = TacSimEconomyParsers.BuildCargoLiquidationPlan(both).Rows[0];
            Assert.AreEqual("+market/sell 134=2", row.SellLocalCommand);
            Assert.AreEqual("+market/sell 134=5 from=77", row.SellLockerCommand);

            var order = new ParsedIndustryOrderCard
            {
                OrderId = "12",
                Phase = IndustryOrderPhase.NeedsBill,
                Shortfalls = new List<IndustryOrderShortfall>
                {
                    new IndustryOrderShortfall { GoodSlug = "metals", RequiredQty = 5 }
                }
            };
            var tracked = TacSimEconomyParsers.BuildIndustryQueueTracker(new[] { order }, both).Orders[0];
            Assert.AreEqual("+works/deliver 12=metals 2", tracked.DeliverCommand);
            Assert.AreEqual("@inv/move 77/metals:3=41", tracked.LoadFromLockerCommand);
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
            var one = Plan(1).Rows.Single(r => r.RecipeId == "mount_mg");
            Assert.AreEqual((1, 150000L), (one.SellableQty, one.BatchBuybackMinor));
            Assert.AreNotEqual("mount_mg", Plan(1).BestProfitPerWuRecipeId);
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
        public void ABuyBidReceivesIntoTheLockerAlone()
        {
            var sent = new List<string>();
            var panels = Hud(Trade(lockerOpen: false), sent).EconomyPanels;
            panels.SetPersonalBidDraftForTests("metals", 1, 5m);
            StringAssert.Contains("Open a Port Locker here first", panels.BidEscrowHintSnapshot);
            Assert.IsFalse(panels.TriggerPersonalBidSubmitForTests());
            Object.DestroyImmediate(_root);

            panels = Hud(Trade(), sent).EconomyPanels;
            panels.SetPersonalBidDraftForTests("metals", 1, 5m);
            StringAssert.Contains("into vault#77", panels.BidEscrowHintSnapshot);
            Assert.IsFalse(_root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Any(t => t.text.Contains("Into: Hold")));
        }
    }
}
