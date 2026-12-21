using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YM (PR 278): Tactics->Sim Movement Custody Preimage Read + 7 Structural Transitions &amp; 16 Domain Drivers.
    /// </summary>
    public sealed class TacSimWaveYMMovementCustodyPreimageAndStructuralTransitionsTests
    {
        private static TacSimTradeAndShipState BuildWaveYMTradeFixture(string venue = "ceres")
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
        public void SimMovementCustodyPreimageRulesAdvisor_Exposes512Objects128KiBAndSimOnlyGuard()
        {
            var plan = TacSimEconomyParsers.BuildSimMovementCustodyPreimageRulesAdvisor(BuildWaveYMTradeFixture());

            Assert.AreEqual("sim_movement_custody_preimage_rules_ready", plan.Status);
            Assert.AreEqual(512, plan.MaxMovementCustodyObjects);
            Assert.AreEqual(4096, plan.MaxMovementCustodyRecords);
            Assert.AreEqual(131072, plan.MaxMovementCustodyBytes);
            Assert.AreEqual(4, plan.FactBooleanFieldsCount);
            Assert.AreEqual(65536, plan.MaxTextBudgetBytes);
            Assert.AreEqual(1024, plan.MaxSingleStringBytes);
            Assert.IsTrue(plan.RestrictedStrictlyToSimRequesterWithGuardDigestCheck);
            Assert.IsTrue(plan.RefusesHeldOocDeployedOrIcCustodiedObjects);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void SimStructuralTransitionDriverRulesAdvisor_Exposes7TransitionsSealedCarriersAnd16Drivers()
        {
            var plan = TacSimEconomyParsers.BuildSimStructuralTransitionDriverRulesAdvisor(BuildWaveYMTradeFixture());

            Assert.AreEqual("sim_structural_transition_driver_rules_ready", plan.Status);
            Assert.AreEqual(7, plan.TransitionKindsCount);
            Assert.AreEqual(16, plan.MaxDomainDrivers);
            Assert.IsTrue(plan.PlanBeforeApplyGuaranteesZeroMutationOnRefusal);
            Assert.IsTrue(plan.MovingCarrierSubtreeSealedAgainstBoundaryCrossings);
            Assert.IsTrue(plan.PassiveDriverReservedAndDuplicateRegistrationRefused);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYMButtonsAndResetsState()
        {
            var root = new GameObject("WaveYMRoot");
            try
            {
                var trade = BuildWaveYMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimMovementCustodyPreimageRules);
                Assert.AreEqual("sim_movement_custody_preimage_rules_ready", panels.LatestSimMovementCustodyPreimageRules.Status);
                Assert.IsNotNull(panels.LatestSimStructuralTransitionDriverRules);
                Assert.AreEqual("sim_structural_transition_driver_rules_ready", panels.LatestSimStructuralTransitionDriverRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_mcv_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_mcv_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_mcv_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_trn_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_trn_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_trn_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+tv",
                        "+sortie/plans",
                        "+ship",
                        "+tv",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimMovementCustodyPreimageRules);
                Assert.IsNull(panels.LatestSimStructuralTransitionDriverRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_mcv_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_trn_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
