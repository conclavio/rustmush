using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WF (PR 219): Arena 5-Step Sensor Perception + Bounded Integer A* Pathfinding.
    /// </summary>
    public sealed class TacSimWaveWFArenaPerceptionAndPathfindingTests
    {
        private static TacSimTradeAndShipState BuildWaveWFTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void ArenaSensorPerceptionRulesAdvisor_ExposesStepsSignatureAttenuationAndEcmInverse()
        {
            var plan = TacSimEconomyParsers.BuildArenaSensorPerceptionRulesAdvisor(BuildWaveWFTradeFixture());

            Assert.AreEqual("arena_sensor_perception_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.PassStepsCount);
            Assert.AreEqual(1000, plan.FullSignaturePermille);
            Assert.AreEqual(25, plan.LightWoodsAttenuation);
            Assert.AreEqual(60, plan.HeavyWoodsAttenuation);
            Assert.IsTrue(plan.NoCrossObserverCache);
            Assert.IsTrue(plan.PassiveOpticsWorkWithoutPower);
            Assert.IsTrue(plan.ObserverCenteredEcmWithPassiveEccmInverse);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void ArenaBoundedAstarPathfindingRulesAdvisor_ExposesBudgetDiagonalsShoulderAndPocketProbe()
        {
            var plan = TacSimEconomyParsers.BuildArenaBoundedAstarPathfindingRulesAdvisor(BuildWaveWFTradeFixture());

            Assert.AreEqual("arena_bounded_astar_pathfinding_rules_ready", plan.Status);
            Assert.AreEqual(65536, plan.MaxBudgetCells);
            Assert.AreEqual(181, plan.DiagonalNum);
            Assert.AreEqual(128, plan.DiagonalDen);
            Assert.AreEqual(1024, plan.PocketProbeCells);
            Assert.AreEqual(8, plan.NeighborCount);
            Assert.AreEqual(3, plan.FailureKindsCount);
            Assert.IsTrue(plan.GenerationStampedReusableScratch);
            Assert.IsTrue(plan.SafeDiagonalShoulderMatchesMotion);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+chart/ground", plan.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWFButtonsAndResetsState()
        {
            var root = new GameObject("WaveWFRoot");
            try
            {
                var trade = BuildWaveWFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaSensorPerceptionRules);
                Assert.AreEqual("arena_sensor_perception_rules_ready", panels.LatestArenaSensorPerceptionRules.Status);
                Assert.IsNotNull(panels.LatestArenaBoundedAstarPathfindingRules);
                Assert.AreEqual("arena_bounded_astar_pathfinding_rules_ready", panels.LatestArenaBoundedAstarPathfindingRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_prc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_prc_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_prc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_pth_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_pth_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_pth_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+tv",
                        "+ship",
                        "+sortie/plans",
                        "+tv",
                        "+chart/ground",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaSensorPerceptionRules);
                Assert.IsNull(panels.LatestArenaBoundedAstarPathfindingRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
