using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAB (PR 319): Org Atomic Mutation Plan &amp; Optimistic Revision Guard + Org Boot Effect-Based Polarity &amp; Dead-Object Scrub.
    /// </summary>
    public sealed class TacSimWaveAABOrgMutationPlanAndBootPolarityTests
    {
        private static TacSimTradeAndShipState BuildWaveAABTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildOrgMutationPlanRulesAdvisor_ExposesFourteenOpsAndAtomicCloneGuard()
        {
            var plan = TacSimEconomyParsers.BuildOrgMutationPlanRulesAdvisor(null);
            Assert.AreEqual("org_mutation_plan_rules_ready", plan.Status);
            Assert.AreEqual(14, plan.MutationOpsCount);
            Assert.AreEqual(6, plan.EntityKeyKindsCount);
            Assert.AreEqual(7, plan.OrgErrorKindsCount);
            Assert.AreEqual(4096, plan.MaxCharterBytes);
            Assert.IsTrue(plan.AtomicCloneValidateThenApplyRefuseNotClamp);
            Assert.IsTrue(plan.RootScopeCannotBeRetiredEver);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildOrgBootPolarityRulesAdvisor_ExposesContainerLeafPolarityAndDeadGrantorDrop()
        {
            var plan = TacSimEconomyParsers.BuildOrgBootPolarityRulesAdvisor(null);
            Assert.AreEqual("org_boot_polarity_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.ContainerPrefixesCount);
            Assert.AreEqual(5, plan.LeafPrefixesCount);
            Assert.IsTrue(plan.CorruptContainerFailsBootNeverOrphansLeaves);
            Assert.IsTrue(plan.DeadGrantorDropsDelegationOnBoot);
            Assert.IsTrue(plan.AllocatorFlooredPastMaxParsedIncludingOrphans);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WaveAABCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAABPanelsTest");
            try
            {
                var trade = BuildWaveAABTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOrgMutationPlanRules);
                Assert.AreEqual("org_mutation_plan_rules_ready", panels.LatestOrgMutationPlanRules.Status);
                Assert.IsNotNull(panels.LatestOrgBootPolarityRules);
                Assert.AreEqual("org_boot_polarity_rules_ready", panels.LatestOrgBootPolarityRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_pln_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_pln_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_pln_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_bot_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_bot_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_bot_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+credit",
                        "+market",
                        "+coop",
                        "+sortie/crew",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOrgMutationPlanRules);
                Assert.IsNull(panels.LatestOrgBootPolarityRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("org_pln_coop", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("org_bot_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
