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
    /// Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator.
    /// </summary>
    public sealed class TacSimWavePKWorkshopTariffAndDepthSlippageTests
    {
        private static TacSimTradeAndShipState BuildWavePKTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""listings"": [],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 60000, ""cargo_l"": 0, ""cargo_limit_l"": 80000, ""items"": [] }
                }
            }"));
            return trade.Charted();
        }


        private static JsonNode ThinWall => BookFeed.Depth("metals", new[] { (18000L, 10), (18300L, 15), (21500L, 40) });

        [Test]
        public void BuildMarketDepthSlippageAdvisor_ComputesVwapSlippageAndSafeLowSlipBuyQty()
        {
            var trade = BuildWavePKTradeFixture();
            var book = TacSimMarketBooks.DepthOf(ThinWall, "metals", "ceres");
            var slip = TacSimEconomyParsers.BuildMarketDepthSlippageAdvisor(book, trade);

            Assert.IsTrue(slip.HasDepth);
            Assert.AreEqual(60, slip.TargetHoldQty);
            Assert.AreEqual(60, slip.FilledQty);
            Assert.IsFalse(slip.BookExhausted);
            Assert.AreEqual(18000L, slip.TopPriceMinor);
            Assert.AreEqual(20117L, slip.VwapMinor);
            Assert.AreEqual(1176, slip.SlippageBps);
            Assert.AreEqual(25, slip.LowSlippageQty, "10t @ 180 + 15t @ 183 <= 183.60cr (+2%).");
            Assert.AreEqual("thin_slippage", slip.LiquidityGrade);
            Assert.AreEqual("+market/depth tacsim:metals", slip.RefreshDepthCommand);
            Assert.AreEqual("+market/buy metals 25", slip.SafeBuyQuoteCommand);
        }

        [Test]
        public void EconomyPanels_WavePKTariffAuditAndDepthSlippageButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePKRoot");
            try
            {
                var trade = BuildWavePKTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SelectHistoryGoodForTests("metals");
                BookFeed.Give(panels, TradeTerminalTab.History, ("order_depth", ThinWall));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketDepthSlippage);
                Assert.AreEqual("thin_slippage", panels.LatestMarketDepthSlippage.LiquidityGrade);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("depth_slip_refresh", string.Empty));
                BookFeed.AssertShows(hud, emitted, "metals");

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("depth_slip_buy", string.Empty));
                Assert.AreEqual("+market/buy metals 25", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
