using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WK (PR 224): Simulator Center Identity Ladders + Atomic Mid-Field Unit Join.
    /// </summary>
    public sealed class TacSimWaveWKSimulatorCenterAndAtomicJoinTests
    {
        private static TacSimTradeAndShipState BuildWaveWKTradeFixture(string venue = "ceres")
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
        public void SimulatorCenterIdentityLaddersRulesAdvisor_ExposesRoomsPodsLaddersAndPodMapping()
        {
            var plan = TacSimEconomyParsers.BuildSimulatorCenterIdentityLaddersRulesAdvisor(BuildWaveWKTradeFixture());

            Assert.AreEqual("simulator_center_identity_ladders_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.CenterRoomsCount);
            Assert.AreEqual(6, plan.PodsPerSide);
            Assert.AreEqual(12, plan.TotalPodEntries);
            Assert.AreEqual(2, plan.IdentityLaddersCount);
            Assert.IsTrue(plan.PackEntryIdsReplaceNameMatching);
            Assert.IsTrue(plan.SeatedPodPilotCountsInTeamRoom);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+quest", plan.CheckQuestCommand);
        }

        [Test]
        public void ArenaAtomicMidFieldJoinRulesAdvisor_ExposesHostFieldRingPlacementAndCloneSwap()
        {
            var plan = TacSimEconomyParsers.BuildArenaAtomicMidFieldJoinRulesAdvisor(BuildWaveWKTradeFixture());

            Assert.AreEqual("arena_atomic_mid_field_join_rules_ready", plan.Status);
            Assert.IsTrue(plan.IcHostEndedFieldOnly);
            Assert.IsTrue(plan.ChebyshevRowMajorRingPlacement);
            Assert.IsTrue(plan.AtomicCloneAndSwapLeavesArenaUntouchedOnError);
            Assert.IsTrue(plan.ScriptedSealRequiresRetainedSourceAndNeverVoidsField);
            Assert.IsTrue(plan.ReclaimsUnusedCardsAndClearsWithdrawnTombstone);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWKButtonsAndResetsState()
        {
            var root = new GameObject("WaveWKRoot");
            try
            {
                var trade = BuildWaveWKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimulatorCenterIdentityLaddersRules);
                Assert.AreEqual("simulator_center_identity_ladders_rules_ready", panels.LatestSimulatorCenterIdentityLaddersRules.Status);
                Assert.IsNotNull(panels.LatestArenaAtomicMidFieldJoinRules);
                Assert.AreEqual("arena_atomic_mid_field_join_rules_ready", panels.LatestArenaAtomicMidFieldJoinRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_ctr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_ctr_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_ctr_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_jon_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_jon_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_jon_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+ship",
                        "+quest",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimulatorCenterIdentityLaddersRules);
                Assert.IsNull(panels.LatestArenaAtomicMidFieldJoinRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
