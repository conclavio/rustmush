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
    /// Wave PR: Orbital Asteroid Cluster Mining & Bloom-Heat Yield Planner + Refit Power-Plant & Mind Core Budget Matrix.
    /// </summary>
    public sealed class TacSimWavePROrbitalClusterMiningAndPlantCoreTests
    {
        private static TacSimTradeAndShipState BuildWavePRTradeFixture(string unit = "dray_p")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 800000,
                ""balance_text"": ""8,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true },
                    { ""id"": 3, ""side"": ""ask"", ""good"": ""carbon_ore"", ""available_qty"": 50, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""funded"": true },
                    { ""id"": 10, ""side"": ""bid"", ""good"": ""strategic_ore"", ""available_qty"": 12, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true },
                    { ""id"": 11, ""side"": ""bid"", ""good"": ""metal_ore"", ""available_qty"": 200, ""unit_price_minor"": 7000, ""price_text"": ""70.00cr"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Vanguard"",
                    ""unit"": ""tacsim.unit.UNIT"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 7000,
                        ""cargo_limit_kg"": 86000,
                        ""cargo_l"": 7900,
                        ""cargo_limit_l"": 120000,
                        ""items"": [
                            { ""good"": ""structural_alloys"", ""label"": ""Alloys"", ""qty"": 3, ""unit"": ""t"" },
                            { ""good"": ""industrial_parts"", ""label"": ""Fittings"", ""qty"": 2, ""unit"": ""t"" },
                            { ""good"": ""carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 2, ""unit"": ""t"" }
                        ]
                    }
                }
            }".Replace("UNIT", unit)));
            return trade;
        }

        [Test]
        public void BuildOrbitalClusterMiningPlanner_RanksOpenMTypeClusterBloomHeatAndRefitGate()
        {
            var trade = BuildWavePRTradeFixture();
            var orb = TacSimEconomyParsers.BuildOrbitalClusterMiningPlanner(trade);

            Assert.IsTrue(orb.IsProspectorHull);
            Assert.AreEqual("prospector_ready", orb.Status);
            Assert.AreEqual(4, orb.MaxCollectorDrones);
            Assert.AreEqual(4, orb.Rows.Count);
            Assert.IsNotNull(orb.BestStrategicCluster);
            Assert.AreEqual("kirkwood_gap_3_1", orb.BestStrategicCluster.ClusterId);
            Assert.IsTrue(orb.BestStrategicCluster.HasOpenStrategicRock);
            Assert.AreEqual(6, orb.BestStrategicCluster.HeatPerCycleClaimed);
            Assert.AreEqual(24, orb.BestStrategicCluster.HeatPerCycleUnclaimed);
            Assert.AreEqual(22, orb.BestStrategicCluster.LaserCyclesToFill);
            Assert.AreEqual(720000L, orb.BestStrategicCluster.FullHoldGrossMinor); // the bid wants 12 of the 86t
            Assert.AreEqual("+helm/autopilot kirkwood_gap_3_1", orb.TopAutopilotCommand);
            Assert.AreEqual("+mine", orb.MineStatusCommand);
            Assert.AreEqual("+mine/ping", orb.MinePingCommand);

            var stdDray = TacSimEconomyParsers.BuildOrbitalClusterMiningPlanner(BuildWavePRTradeFixture("dray"));
            Assert.IsFalse(stdDray.IsProspectorHull);
            Assert.AreEqual("need_dray_p_refit", stdDray.Status);
        }

        [Test]
        public void BuildRefitPlantAndCoreBudgetAdvisor_RanksPlantCraftSavingsPerWuAndListsCoreTiers()
        {
            var trade = BuildWavePRTradeFixture();
            var plan = TacSimEconomyParsers.BuildRefitPlantAndCoreBudgetAdvisor(trade);

            Assert.AreEqual(4, plan.PlantRows.Count);
            Assert.AreEqual(3, plan.CoreTiers.Count);
            Assert.AreEqual("craft_ready_now", plan.Status);
            Assert.AreEqual(3, plan.CraftableNowCount);
            Assert.IsNotNull(plan.TopPlantCraftRow);
            Assert.AreEqual("plant_light", plan.TopPlantCraftRow.RecipeId);
            Assert.AreEqual(45000L, plan.TopPlantCraftRow.BatchInputCostMinor);
            Assert.AreEqual(2455000L, plan.TopPlantCraftRow.BatchSavingsMinor);
            Assert.AreEqual(40916L, plan.TopPlantCraftRow.SavingsPerWuMinor);
            Assert.AreEqual("+core", plan.CoreShopCommand);
            Assert.AreEqual("+works/quote plant_light", plan.TopPlantQuoteCommand);
        }

        [Test]
        public void EconomyPanels_WavePROrbitalMiningAndPlantCoreButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePRRoot");
            try
            {
                var trade = BuildWavePRTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOrbitalClusterMining);
                Assert.AreEqual("prospector_ready", panels.LatestOrbitalClusterMining.Status);
                Assert.IsNotNull(panels.LatestRefitPlantAndCore);
                Assert.AreEqual("craft_ready_now", panels.LatestRefitPlantAndCore.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("orbital_mine_status", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("orbital_mine_ping", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("orbital_mine_autopilot", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("plant_core_shop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("plant_core_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("plant_core_quote", string.Empty));

                Assert.Contains("+mine", emitted);
                Assert.Contains("+mine/ping", emitted);
                Assert.Contains("+helm/autopilot kirkwood_gap_3_1", emitted);
                Assert.Contains("+core", emitted);
                Assert.Contains("+bay ship", emitted);
                Assert.Contains("+works/quote plant_light", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOrbitalClusterMining);
                Assert.IsNull(panels.LatestRefitPlantAndCore);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
