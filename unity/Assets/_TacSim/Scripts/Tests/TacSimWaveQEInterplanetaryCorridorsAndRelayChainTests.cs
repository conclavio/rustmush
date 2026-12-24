using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QE: Interplanetary Corridor Matrix & Provisions Endurance Planner + Two-Stage Entanglement Relay Chain & Coverage Planner.
    /// </summary>
    public sealed class TacSimWaveQEInterplanetaryCorridorsAndRelayChainTests
    {
        private static TacSimTradeAndShipState BuildWaveQETradeFixture(string venue = "ceres", int storesDays = 30)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 100, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}"",
                    ""stowage"": {{
                        ""stores_days"": {storesDays},
                        ""stores_limit_days"": 120
                    }}
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void InterplanetaryCorridorMatrixPlanner_ComparesTheStoresWithTheChartsPassages()
        {
            var corridors = TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(BuildWaveQETradeFixture("ceres", 4));
            Assert.AreEqual(9, corridors.Rows.Count);
            Assert.AreEqual("stores_core_ready", corridors.Status);
            Assert.AreEqual(6, corridors.SoloClearedCount);
            var longest = corridors.Rows[0];
            Assert.AreEqual(("luna", 41, 5, false), (longest.ToPort, longest.TransitDaysTenths, longest.SoloProvisionsNeededDays, longest.TwoCrewExceedsDrayLocker));
            StringAssert.Contains("The longest now is Aitken Highport: 4.1d one way", corridors.AdvisoryNote);
            Assert.AreEqual("stores_deep_ready", TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(BuildWaveQETradeFixture("ceres", 5)).Status);
            Assert.AreEqual("stores_low", TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(BuildWaveQETradeFixture("luna", 4)).Status);
            Assert.AreEqual("passages_unknown", TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(null).Status);
            Assert.AreEqual("+ship/plan stickney", corridors.PlanCoreLegCommand);
        }

        [Test]
        public void TwoStageRelayChainPlanner_ComputesBlankPlusPairBomAndPayback()
        {
            var relay = TacSimEconomyParsers.BuildTwoStageRelayChainPlanner(BuildWaveQETradeFixture("luna", 30));
            Assert.IsTrue(relay.AtLunaFoundry);
            Assert.AreEqual("luna_foundry_ready", relay.Status);
            Assert.AreEqual(170000L, relay.Stage1BlankBomMinor);
            Assert.AreEqual(180000L, relay.Stage2AdditionalBomMinor);
            Assert.AreEqual(350000L, relay.TotalChainBomMinor);
            Assert.AreEqual(5, relay.Nodes.Count);
        }

        [Test]
        public void EconomyPanels_WiresWaveQEButtonsAndResetsState()
        {
            var root = new GameObject("WaveQERoot");
            try
            {
                var trade = BuildWaveQETradeFixture("luna", 30);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestInterplanetaryCorridors);
                Assert.AreEqual("stores_deep_ready", panels.LatestInterplanetaryCorridors.Status);
                Assert.IsNotNull(panels.LatestTwoStageRelayChain);
                Assert.AreEqual("luna_foundry_ready", panels.LatestTwoStageRelayChain.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("corridor_matrix_chart", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("corridor_matrix_plan", string.Empty), "Luna clears no ship for Stickney.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("corridor_matrix_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_chain_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_chain_stock", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_chain_fleet", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+relaypair",
                        "+relaypair",
                        "+relayfleet"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestInterplanetaryCorridors);
                Assert.IsNull(panels.LatestTwoStageRelayChain);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
