using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PD: Personal Order Book Competitiveness Auditor & Field Repair Bale Logistics Planner.
    /// </summary>
    public sealed class TacSimWavePDPersonalBookAndBaleLogisticsTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 2000000,
                ""balance_text"": ""20,000.00cr"",
                ""listings"": [
                    { ""id"": 2001, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 20, ""unit_price_minor"": 18000, ""price_text"": ""180.00cr"", ""vendor_name"": ""Me"", ""funded"": true },
                    { ""id"": 2099, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 50, ""unit_price_minor"": 16000, ""price_text"": ""160.00cr"", ""vendor_name"": ""Rival"", ""funded"": true },
                    { ""id"": 2002, ""side"": ""bid"", ""good"": ""volatiles"", ""good_label"": ""Volatiles"", ""available_qty"": 10, ""unit_price_minor"": 9000, ""price_text"": ""90.00cr"", ""vendor_name"": ""Me"", ""funded"": true },
                    { ""id"": 2098, ""side"": ""bid"", ""good"": ""volatiles"", ""good_label"": ""Volatiles"", ""available_qty"": 30, ""unit_price_minor"": 11000, ""price_text"": ""110.00cr"", ""vendor_name"": ""Rival"", ""funded"": true },
                    { ""id"": 2101, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 20, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 2102, ""side"": ""ask"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 20, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        private static JsonNode PersonalBook => BookFeed.List(
            BookFeed.Listing(2001, "ask", "metals", "Metals", 20, 18000), BookFeed.Listing(2002, "bid", "volatiles", "Volatiles", 10, 9000));

        private static JsonNode BaleBay => TacSimBayRows.Row(@"""bale"":{""alloys_kg"":1500,""fittings_kg"":500},""bale_return"":{""can_return"":true,""credit_minor"":81000,""credit_text"":""810.00cr""}");

        [Test]
        public void BuildPersonalOrderBookAdvisor_DetectsUndercutAsksAndOutbidBids()
        {
            var trade = BuildTradeFixture();
            var desk = new ParsedPersonalMarketDesk { Listings = TacSimMarketBooks.ListingsOf(PersonalBook, JsonNode.Null) };
            var plan = TacSimEconomyParsers.BuildPersonalOrderBookAdvisor(desk, trade);

            Assert.AreEqual(2, plan.ListingCount);
            Assert.AreEqual(2, plan.UndercutCount);
            Assert.AreEqual(360000L, plan.TotalAskInventoryMinor);
            Assert.AreEqual(90000L, plan.TotalEscrowedBidMinor);

            var askRow = plan.Rows.Find(r => r.ListingId == "2001");
            Assert.IsNotNull(askRow);
            Assert.AreEqual("undercut", askRow.Status);
            Assert.AreEqual(2000L, askRow.GapMinor);
            Assert.AreEqual(15900L, askRow.SuggestedPriceMinor);
            Assert.AreEqual("+market/withdraw 2001", askRow.WithdrawCommand);

            var bidRow = plan.Rows.Find(r => r.ListingId == "2002");
            Assert.IsNotNull(bidRow);
            Assert.AreEqual("outbid", bidRow.Status);
            Assert.AreEqual(11100L, bidRow.SuggestedPriceMinor);
        }

        [Test]
        public void BuildFieldRepairBalePlanner_PlansSparesRestockAndUnusedBaleReturn()
        {
            var trade = BuildTradeFixture();
            var stockPlan = TacSimEconomyParsers.BuildFieldRepairBalePlanner(TacSimBayRows.Of(), trade);
            Assert.AreEqual("stock_bale", stockPlan.Status);
            Assert.AreEqual(2, stockPlan.MissingAlloysTonnes);
            Assert.AreEqual(1, stockPlan.MissingPartsTonnes);
            Assert.AreEqual("+market/quote 2101=2", stockPlan.QuoteAlloysCommand);
            Assert.AreEqual("+market/quote 2102=1", stockPlan.QuotePartsCommand);

            var returnPlan = TacSimEconomyParsers.BuildFieldRepairBalePlanner(TacSimBayDesk.FactsOf(BaleBay), trade);
            Assert.IsTrue(returnPlan.HasBale);
            Assert.AreEqual("return_bale", returnPlan.Status);
            Assert.AreEqual("1500 kg of alloys and 500 kg of fittings, for which the workshop pays 810.00cr", returnPlan.BaleText);
            // A bale that the bay does not tell of is no empty one: what is short is unknown, and nothing is asked for.
            foreach (var bay in new[] { null, TacSimBayDesk.FactsOf(JsonNode.NewObject()) })
            {
                var unread = TacSimEconomyParsers.BuildFieldRepairBalePlanner(bay, trade);
                Assert.AreEqual("unknown", unread.Status);
                Assert.AreEqual("Bale Unknown", unread.StatusLabel);
                Assert.AreEqual(string.Empty, unread.QuoteAlloysCommand + unread.QuotePartsCommand);
            }
        }

        [Test]
        public void EconomyPanels_WavePDAdvisorEmitsPersonalBookWithdrawGuardAndBaleActions()
        {
            var root = new GameObject("WavePDRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                BookFeed.Give(panels, TradeTerminalTab.History, ("my_listings", PersonalBook));
                panels.SetProfitAdvisorOpen(true);
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("my_listings", PersonalBook), ("bay", BookFeed.List(BaleBay)));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPersonalOrderBook);
                Assert.AreEqual(2, panels.LatestPersonalOrderBook.UndercutCount);
                Assert.IsNotNull(panels.LatestFieldRepairBale);
                Assert.AreEqual("return_bale", panels.LatestFieldRepairBale.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_mine", string.Empty));
                BookFeed.AssertShows(hud, emitted);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_depth", "2001"));
                BookFeed.AssertShows(hud, emitted, "metals");

                // 2-click confirmation guard on withdrawing undercut listing:
                int beforeWd = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_withdraw", "2001"));
                Assert.AreEqual(beforeWd, emitted.Count, "First click on WITHDRAW must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_withdraw", "2001"));
                Assert.AreEqual("+market/withdraw 2001", emitted[emitted.Count - 1]);

                int sent = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bale_inspect", string.Empty));
                Assert.AreEqual(sent, emitted.Count, "it shows the bay desk");

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bale_craft_alloys", string.Empty));
                Assert.AreEqual("+works/quote structural_alloys 1", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
