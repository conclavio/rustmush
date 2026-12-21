using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAG (PR 324): Campaign Boundary Fact Provider (campaign.*) + Housing Move, Carry &amp; Destroy Enforcement Hooks.
    /// </summary>
    public sealed class TacSimWaveAAGCampaignFactsAndHousingAccessHooksTests
    {
        private static TacSimTradeAndShipState BuildWaveAAGTradeFixture(string venue = "ceres")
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
        public void BuildCampaignBoundaryFactRulesAdvisor_ExposesAppliedCanonRootAndRefusals()
        {
            var plan = TacSimEconomyParsers.BuildCampaignBoundaryFactRulesAdvisor(null);
            Assert.AreEqual("campaign_boundary_fact_rules_ready", plan.Status);
            Assert.AreEqual("campaign", plan.NamespaceName);
            Assert.AreEqual(1, plan.AcceptedRevision);
            Assert.IsTrue(plan.RequiresAppliedRootWithCanon);
            Assert.IsTrue(plan.CovertStaffVisibilityReturnsNone);
            Assert.IsTrue(plan.AbandonedOrForfeitedReturnsNone);
            Assert.IsTrue(plan.AttributionActorIsNone);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckSortiePlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildHousingAccessHooksRulesAdvisor_ExposesNeutralRefusalsAndFailClosedRules()
        {
            var plan = TacSimEconomyParsers.BuildHousingAccessHooksRulesAdvisor(null);
            Assert.AreEqual("housing_access_hooks_rules_ready", plan.Status);
            Assert.IsTrue(plan.SingleHookCoversMoveAndCarry);
            Assert.AreEqual(3, plan.NeutralRefusalVariantCount);
            Assert.IsTrue(plan.LiveTenancyGovernsOverLetLatch);
            Assert.IsTrue(plan.ChecksSourceForThingsNotCharacters);
            Assert.IsTrue(plan.ConflictsQuarantineAndUnreadableClockFailClosed);
            Assert.IsTrue(plan.DestroyedRoomWithdrawsAndPagesKeepingTenancy);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WaveAAGCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAAGPanelsTest");
            try
            {
                var trade = BuildWaveAAGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCampaignBoundaryFactRules);
                Assert.AreEqual("campaign_boundary_fact_rules_ready", panels.LatestCampaignBoundaryFactRules.Status);
                Assert.IsNotNull(panels.LatestHousingAccessHooksRules);
                Assert.AreEqual("housing_access_hooks_rules_ready", panels.LatestHousingAccessHooksRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_fct_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_fct_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_fct_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_hok_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_hok_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_hok_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+coop",
                        "+credit",
                        "+coop",
                        "+credit",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCampaignBoundaryFactRules);
                Assert.IsNull(panels.LatestHousingAccessHooksRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_fct_plans", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_hok_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
