using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PY: Multi-Port Process Mill Feedstock Arbitrage + Sensor & EW Refit Pod Comparison Advisor.
    /// </summary>
    public sealed class TacSimWavePYProcessMillAndSensorEwTests
    {
        private static TacSimTradeAndShipState BuildWavePYTradeFixture(
            string venue = "ceres",
            string cargoGood = "",
            int cargoQty = 0)
        {
            string itemsJson = !string.IsNullOrEmpty(cargoGood) && cargoQty > 0
                ? $@"[ {{ ""good"": ""{cargoGood}"", ""label"": ""{cargoGood}"", ""qty"": {cargoQty}, ""unit"": ""t"" }} ]"
                : "[]";
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""strategic_ore"", ""available_qty"": 10, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 10, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true }},
                    {{ ""id"": 3, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 10, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}"",
                    ""stowage"": {{
                        ""cargo_kg"": {(cargoQty > 0 ? cargoQty * 1000 : 0)},
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": {(cargoQty > 0 ? cargoQty * 600 : 0)},
                        ""cargo_limit_l"": 120000,
                        ""tank_kg"": 40000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 30,
                        ""stores_limit_days"": 120,
                        ""items"": {itemsJson}
                    }}
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void ProcessMillFeedstockAdvisor_MatchesStowedStrategicOreAndRanksDailyMillSpreads()
        {
            var stowedOre = TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(
                BuildWavePYTradeFixture("ceres", "strategic_ore", 10));
            Assert.AreEqual(7, stowedOre.Rows.Count);
            Assert.AreEqual("stowed_mill_match", stowedOre.Status);
            Assert.IsNotNull(stowedOre.MatchedStowedRow);
            Assert.AreEqual("stickney", stowedOre.MatchedStowedRow.PortId);
            Assert.AreEqual(70000L, stowedOre.MatchedStowedRow.EffectiveBidMinor);
            Assert.AreEqual(700000L, stowedOre.MatchedStowedRow.StowedRevenueMinor);
            Assert.AreEqual("+ship/plan stickney", stowedOre.PlanBestMillCommand);
            Assert.AreEqual("+market/depth tacsim:strategic_ore", stowedOre.CheckDepthCommand);
            Assert.AreEqual("+market", stowedOre.CheckMarketCommand);

            var emptyHold = TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(BuildWavePYTradeFixture("ceres"));
            Assert.AreEqual("mill_arbitrage_open", emptyHold.Status);
            Assert.AreEqual("stickney_volatiles", emptyHold.TopArbitrageRow.Id);
            Assert.AreEqual(400000L, emptyHold.TopArbitrageRow.DailySpreadValueMinor);
        }

        [Test]
        public void SensorEwRefitAdvisor_ComputesWorksBatchBomVsVendorBuybackAndStowedLiquidation()
        {
            var ewPlan = TacSimEconomyParsers.BuildSensorEwRefitAdvisor(BuildWavePYTradeFixture("ceres"));
            Assert.AreEqual(4, ewPlan.Rows.Count);
            Assert.IsNotNull(ewPlan.TopCraftPod);
            Assert.AreEqual("pod_ecm", ewPlan.TopCraftPod.WorksRecipeId);
            Assert.AreEqual(440000L, ewPlan.TopCraftPod.BatchBomMinor);
            Assert.AreEqual(44000L, ewPlan.TopCraftPod.UnitCraftBomMinor);
            Assert.AreEqual(13960000L, ewPlan.TopCraftPod.BatchBuybackMarginMinor);
            Assert.AreEqual("works_pod_margin", ewPlan.Status);
            Assert.AreEqual("+works/quote pod_ecm", ewPlan.QuoteTopPodCommand);
            Assert.AreEqual("+bay ship", ewPlan.CheckBayCommand);
            Assert.AreEqual("+market/vendors", ewPlan.CheckVendorsCommand);

            var stowedPod = TacSimEconomyParsers.BuildSensorEwRefitAdvisor(
                BuildWavePYTradeFixture("ceres", "tacsim.part.sensor.ecm_mk1", 2));
            Assert.AreEqual("stowed_pods_liquidate", stowedPod.Status);
            Assert.AreEqual(2, stowedPod.TotalStowedPods);
            Assert.AreEqual(2880000L, stowedPod.StowedBuybackValueMinor);
        }

        [Test]
        public void EconomyPanels_WiresWavePYButtonsAndResetsState()
        {
            var root = new GameObject("WavePYRoot");
            try
            {
                var trade = BuildWavePYTradeFixture("ceres", "strategic_ore", 10);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestProcessMillFeedstock);
                Assert.AreEqual("stowed_mill_match", panels.LatestProcessMillFeedstock.Status);
                Assert.IsNotNull(panels.LatestSensorEwRefit);
                Assert.AreEqual("works_pod_margin", panels.LatestSensorEwRefit.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mill_feed_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mill_feed_depth", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mill_feed_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_ew_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_ew_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_ew_vendors", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship/plan stickney",
                        "+market/depth tacsim:strategic_ore",
                        "+market",
                        "+works/quote pod_ecm",
                        "+bay ship",
                        "+market/vendors"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestProcessMillFeedstock);
                Assert.IsNull(panels.LatestSensorEwRefit);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
