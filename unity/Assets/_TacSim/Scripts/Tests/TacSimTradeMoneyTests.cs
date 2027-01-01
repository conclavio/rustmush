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
            Assert.IsNull(TacSimHoldSales.Of(unknown, null)[0].GainMinor);
            Assert.AreEqual(1, unknown.ComputeCargoPortfolioSummary().UnknownCostLotCount);
            Assert.IsFalse(unknown.ComputeCargoPortfolioSummary().HasNetPnl);

            var mined = Trade(hold: Lot("metal_ore", 3, 3, @"""avg_cost_minor"": 0, ""total_cost_minor"": 0, ""cost_source"": ""mined"""), listings: bid);
            Assert.AreEqual(3 * 7000L, TacSimHoldSales.Of(mined, null)[0].GainMinor);
        }

        [Test]
        public void TheProfitOfAMixedHoldLeavesTheUnknownPartOut()
        {
            var trade = Trade(
                hold: Lot("metals", 3, 3, @"""avg_cost_minor"": 20000, ""total_cost_minor"": 60000, ""cost_source"": ""purchased""") + "," + Lot("volatiles", 5, 5),
                bulletins: $@"""metals"": [{BidAt("stickney", 28000, 40)}], ""volatiles"": [{BidAt("stickney", 20000, 40)}]");
            Assert.IsTrue(trade.TryEstimateDestinationCargoNetPnl("stickney", out var net));
            Assert.AreEqual(3 * 8000L, net.NetPnlMinor);
            Assert.AreEqual("+240cr over cost, some cost unknown, before fuel", net.Label);
            net.HasCostBasis = false;
            Assert.AreEqual("cost unknown, before fuel", net.Label);
        }

        [Test]
        public void ABulletinThatNamesNoGoodLeavesNoPostedPrice()
        {
            var hold = Lot("volatiles", 10, 10);
            var trade = Apply($@"{{""enabled"":true,""venue"":""ceres"",""ship"":{{""hull_id"":""#91"",""docked"":true,""stowage"":{{""items"":[{hold}]}}}}}}");
            Assert.IsTrue(trade.TryEstimateDestinationCargoPayout("stickney", out _), "the posted bid stands in until one is read");
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""market_bulletins"":{""by_good"":{}}}"));
            Assert.IsFalse(trade.TryEstimateDestinationCargoPayout("stickney", out _));
            trade.ResetSessionState();
            Assert.IsFalse(trade.HasMarketBulletin);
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
            var plan = HullsFeed.Read("running",
                HullsFeed.Step(1, "", HullsFeed.Buy("structural_alloys", 50), "ceres"),
                HullsFeed.Step(2, "", HullsFeed.Depart("stickney"), "ceres"),
                HullsFeed.Step(3, "", HullsFeed.Sell("structural_alloys", "50"), "stickney"));
            Assert.IsTrue(trade.TryPlanProfit(plan.Steps, out long spent, out long earned, out _));
            Assert.AreEqual((100L, 52000L), (spent, earned));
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

            // The same for a spread.
            string bids = $"{BidAt("titan", 77000, 1)}, {BidAt("stickney", 51000, 400)}";
            const string ask = @"{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""ceres"", ""best_ask_minor"": 20000, ""best_ask_qty"": 90, ""is_current_port"": true }";
            var lanes = Trade(bulletins: $@"""structural_alloys"": [{ask}, {bids}], ""metal_ore"": [{bids}]");
            var spread = TacSimTradeAndShipState.BestRun(lanes.ComputeBulletinSpreadMatrix()).Value;
            Assert.AreEqual(("stickney", 90 * 31000L), (spread.SellPortId, spread.EstLoadProfitMinor));

            // Stickney pays 60 cr for 20 t of carbon ore, and Ligeia Terminal 55 cr for 120 t.
            var real = Apply(ServerFrame());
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

        [Test]
        public void ASaleTakesLooseGoodsAndOnePart()
        {
            var sealedLot = Trade(hold: Lot("metals", 7, 5), listings: Listing(134, "bid", "metals", 9, 20000));
            var row = TacSimHoldSales.Of(sealedLot, null)[0];
            Assert.AreEqual((5, 7, 5), (row.Takes, row.Aboard, row.Free));
            var hud = Hud(sealedLot, new List<string>());
            hud.SetListingMaxQuantityForTests(134);
            Assert.AreEqual(5, hud.GetListingEffectiveQuantityForTests(134));

            var parts = Trade(hold: Lot(Plant, 4, 0), listings: Listing(14, "bid", Plant, 4, 300000));
            row = TacSimHoldSales.Of(parts, null)[0];
            Assert.AreEqual((1, false), (row.Takes, row.InSellAll));
        }

        /// <summary>The main button of a bid's card, or null when it can not be pressed, and how many sell buttons metals has in the hold.</summary>
        private (string Sell, string Off, int InHold) Desk(TacSimTradeAndShipState trade, out TacSimHudController hud)
        {
            if (_root != null) Object.DestroyImmediate(_root);
            hud = Hud(trade, new List<string>());
            hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Wanted);
            hud.SetListingMaxQuantityForTests(134);
            var (label, isOn) = SaleRig.Reads(hud, 134);
            hud.Exchange.Pick(TacSimTradeView.InHold);
            int inHold = _root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "HoldRow_metals").GetComponentsInChildren<UnityEngine.UI.Button>().Length;
            return isOn ? (label, null, inHold) : (null, label, inHold);
        }

        [Test]
        public void TheExchangeDeskSellsFromAHoldThatIsHereElseFromTheLockerToAPlayer()
        {
            string hold = Lot("metals", 40, 40);
            string locker = Lot("metals", 5, 5);
            string house = Listing(134, "bid", "metals", 90, 20000);
            string player = Listing(134, "bid", "metals", 90, 20000, personal: true);

            Assert.AreEqual(("Sell 40 +8,000 cr", (string)null, 2), Desk(Trade(hold: hold, locker: locker, listings: house), out var hud));
            StringAssert.Contains("you get 8,000 cr", hud.HoldView.Words);

            foreach (string away in new[] { UnderWay, AtStickney })
            {
                // A port house takes goods from no locker, so nothing is for sale.
                Assert.AreEqual(((string)null, "No ship here", 0), Desk(Trade(hold: hold, locker: locker, listings: house, docked: away), out hud));
                StringAssert.DoesNotContain("you get", hud.HoldView.Words);

                // A player's own bid takes what the open locker holds, and nothing from a closed one.
                Assert.AreEqual(("Sell 5 +1,000 cr", (string)null, 0), Desk(Trade(hold: hold, locker: locker, listings: player, docked: away), out hud));
                StringAssert.DoesNotContain("you get", hud.HoldView.Words);
                Assert.AreEqual(((string)null, "No ship here", 0), Desk(Trade(hold: hold, lockerOpen: false, listings: player, docked: away), out hud));
            }
        }

        [Test]
        public void TheExchangeDeskIsDrawnAgainWhenTheShipDocksElsewhere()
        {
            // The board buys what is aboard.
            string frame = ServerFrame().Replace("industrial_parts", "metals");
            var trade = Apply(frame);
            var hud = Hud(trade, new List<string>());
            hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Wanted);
            Assert.IsTrue(SaleRig.Reads(hud, 18).IsOn);
            trade.ApplyPortTradeFeed(JsonNode.Parse(frame.Replace(@"""port"": ""ceres_port""", @"""port"": ""stickney_port""")));
            Assert.IsFalse(trade.IsShipDockedHere);
            Assert.AreEqual(("No ship here", false), SaleRig.Reads(hud, 18));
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

        [Test]
        public void AHaulShipsTheLockersLooseGoods()
        {
            var trade = Trade(hold: Lot("metals", 9, 9), locker: Lot("metals", 10, 5));
            Assert.IsTrue(trade.TryEvaluateHaulPostReadiness(10, "metals", "luna", 100, out var haul));
            Assert.AreEqual((5, false, "@inv/move 41/metals:5=77"), (haul.LockerQty, haul.IsReady, haul.QuickFixCommand));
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
            var trade = Trade(balance: @"""balance_minor"": 0, ""balance_text"": ""0.00cr"",");
            var panels = Hud(trade, sent).EconomyPanels;
            trade.PickTrip("luna");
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
            var trade = Trade(lockerOpen: false);
            var hud = Hud(trade, sent);
            var panels = hud.EconomyPanels;
            panels.SetPersonalBidDraftForTests("metals", 1, 5m);
            StringAssert.Contains("Open a Port Locker here first", panels.BidEscrowHintSnapshot);
            Assert.IsFalse(panels.TriggerPersonalBidSubmitForTests());

            // The locker opens while the bid is on the screen. A hint brings its frame.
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
