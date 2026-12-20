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
    /// Wave PL: Shipyard Hull Self-Smelt BOM Advisor & Workshop Recipe Throughput (cr/WU) Optimizer.
    /// </summary>
    public sealed class TacSimWavePLHullSelfSmeltAndWorkshopThroughputTests
    {
        private static TacSimTradeAndShipState BuildWavePLTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 20, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 20, ""unit_price_minor"": 52000, ""price_text"": ""520.00cr"", ""funded"": true },
                    { ""id"": 3, ""side"": ""ask"", ""good"": ""metal_ore"", ""available_qty"": 100, ""unit_price_minor"": 3500, ""price_text"": ""35.00cr"", ""funded"": true },
                    { ""id"": 4, ""side"": ""ask"", ""good"": ""carbon_ore"", ""available_qty"": 50, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"", ""funded"": true },
                    { ""id"": 5, ""side"": ""bid"", ""good"": ""metals"", ""available_qty"": 100, ""unit_price_minor"": 21000, ""price_text"": ""210.00cr"", ""funded"": true },
                    { ""id"": 6, ""side"": ""bid"", ""good"": ""structural_alloys"", ""available_qty"": 50, ""unit_price_minor"": 44000, ""price_text"": ""440.00cr"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 30000,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 15000,
                        ""cargo_limit_l"": 80000,
                        ""items"": [
                            { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 30, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 500 }
                        ]
                    }
                }
            }"));
            return trade;
        }

        [Test]
        public void BuildHullSelfSmeltAdvisor_ComputesRawOreSavingsAndProspectorTripsFromServerChain()
        {
            var trade = BuildWavePLTradeFixture();
            var smelt = TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(trade);

            Assert.AreEqual("smelt_saves", smelt.Status);
            Assert.AreEqual(8, smelt.Rows.Count);
            Assert.IsNotNull(smelt.BestProspectorRow);
            var prosp = smelt.BestProspectorRow;
            Assert.AreEqual(1, prosp.FittingsBatches);
            Assert.AreEqual(3, prosp.AlloyBatches);
            Assert.AreEqual(4, prosp.MetalsBatches);
            Assert.AreEqual(40, prosp.MetalOreTonnes);
            Assert.AreEqual(1, prosp.CarbonOreTonnes);
            Assert.AreEqual(5, prosp.ProspectorTripsToMine);
            Assert.AreEqual(329000L, prosp.BuyFinishedBomMinor);
            Assert.AreEqual(144000L, prosp.BuyRawOreSmeltMinor);
            Assert.AreEqual(185000L, prosp.SelfSmeltSavingsMinor);
            Assert.AreEqual(56, prosp.SavingsPct);
            Assert.AreEqual("+yard/quote tv_prospector", prosp.YardQuoteCommand);
            Assert.AreEqual("+works/quote metals 4", prosp.SmeltMetalsCommand);
            Assert.AreEqual("dray", smelt.BestSavingsHull.HullId);
        }

        [Test]
        public void BuildWorkshopThroughputOptimizer_RanksAllTwelveWorksRecipesByCreditsPerWorkUnit()
        {
            var trade = BuildWavePLTradeFixture();
            var wt = TacSimEconomyParsers.BuildWorkshopThroughputOptimizer(trade);

            Assert.AreEqual("profitable_ready", wt.Status);
            Assert.AreEqual(12, wt.Rows.Count);
            Assert.IsNotNull(wt.TopCraftableNow);
            Assert.AreEqual("metals", wt.TopCraftableNow.RecipeId);
            Assert.AreEqual(3, wt.TopCraftableNow.StowedCraftableBatches);
            Assert.AreEqual(49000L, wt.TopCraftableNow.NetMarginMinor);
            Assert.AreEqual(24500L, wt.TopCraftableNow.NetMinorPerWorkUnit);
            Assert.AreEqual("+works/quote metals 3", wt.TopCraftableNow.QuoteCommand);
        }

        [Test]
        public void EconomyPanels_WavePLSelfSmeltAndThroughputButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePLRoot");
            try
            {
                var trade = BuildWavePLTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHullSelfSmelt);
                Assert.AreEqual("smelt_saves", panels.LatestHullSelfSmelt.Status);
                Assert.IsNotNull(panels.LatestWorkshopThroughput);
                Assert.AreEqual("profitable_ready", panels.LatestWorkshopThroughput.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hull_smelt_yard", string.Empty));
                Assert.AreEqual("+yard/quote tv_prospector", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hull_smelt_metals", string.Empty));
                Assert.AreEqual("+works/quote metals 4", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_throughput_quote", string.Empty));
                Assert.AreEqual("+works/quote metals 3", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
