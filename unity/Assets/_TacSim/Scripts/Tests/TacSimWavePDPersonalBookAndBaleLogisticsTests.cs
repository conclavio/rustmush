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

        private static readonly string[] PersonalBookLines =
        {
            "Your listings:",
            "#2001 Metals — 20 × 180.00cr [ceres]",
            "#2002 Volatiles — wanted 10 × 90.00cr [ceres]",
            "You hold 2 of the 6 listings a seller may."
        };

        private static readonly string[] CleanBayLines =
        {
            "Phoenix (#77) stands in a workshop.",
            "Condition: operational.",
            "Nothing needs doing."
        };

        private static readonly string[] BaleBayLines =
        {
            "Phoenix (#77) stands in a workshop.",
            "Condition: operational.",
            "Her bale after it: 1500 kg of alloys and 500 kg of fittings left."
        };

        [Test]
        public void BuildPersonalOrderBookAdvisor_DetectsUndercutAsksAndOutbidBids()
        {
            var trade = BuildTradeFixture();
            var desk = TacSimEconomyParsers.ParsePersonalMarketLines(PersonalBookLines);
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
            var cleanBay = TacSimEconomyParsers.ParseBayLines(CleanBayLines);
            var stockPlan = TacSimEconomyParsers.BuildFieldRepairBalePlanner(cleanBay, trade, "#77");
            Assert.AreEqual("stock_bale", stockPlan.Status);
            Assert.AreEqual(2, stockPlan.MissingAlloysTonnes);
            Assert.AreEqual(1, stockPlan.MissingPartsTonnes);
            Assert.AreEqual("+market/quote 2101=2", stockPlan.QuoteAlloysCommand);
            Assert.AreEqual("+market/quote 2102=1", stockPlan.QuotePartsCommand);

            var baleBay = TacSimEconomyParsers.ParseBayLines(BaleBayLines);
            var returnPlan = TacSimEconomyParsers.BuildFieldRepairBalePlanner(baleBay, trade, "#77");
            Assert.IsTrue(returnPlan.HasBale);
            Assert.AreEqual("return_bale", returnPlan.Status);
            Assert.AreEqual(1500, returnPlan.BaleAlloysKg);
            Assert.AreEqual(500, returnPlan.BaleFittingsKg);
            Assert.AreEqual("+bay/return #77", returnPlan.ReturnBaleCommand);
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
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, PersonalBookLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, BaleBayLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPersonalOrderBook);
                Assert.AreEqual(2, panels.LatestPersonalOrderBook.UndercutCount);
                Assert.IsNotNull(panels.LatestFieldRepairBale);
                Assert.AreEqual("return_bale", panels.LatestFieldRepairBale.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_mine", string.Empty));
                Assert.AreEqual("+market/mine", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_depth", "2001"));
                Assert.AreEqual("+market/depth tacsim:metals", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on withdrawing undercut listing:
                int beforeWd = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_withdraw", "2001"));
                Assert.AreEqual(beforeWd, emitted.Count, "First click on WITHDRAW must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pbook_withdraw", "2001"));
                Assert.AreEqual("+market/withdraw 2001", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bale_return", string.Empty));
                Assert.AreEqual("+bay/return #77", emitted[emitted.Count - 1]);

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
