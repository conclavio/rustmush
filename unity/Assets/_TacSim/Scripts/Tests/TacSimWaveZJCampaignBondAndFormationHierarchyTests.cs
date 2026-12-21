using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZJ (PR 301): Funded Campaign Operation Bond &amp; Transient Retries + Persistent Formations &amp; Task-Force Overlay.
    /// </summary>
    public sealed class TacSimWaveZJCampaignBondAndFormationHierarchyTests
    {
        private static TacSimTradeAndShipState BuildWaveZJTradeFixture(string venue = "ceres")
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
        public void BuildCampaignOperationBondRulesAdvisor_ExposesZeroMintPurposeLookupAndTransientWaits()
        {
            var plan = TacSimEconomyParsers.BuildCampaignOperationBondRulesAdvisor(null);
            Assert.AreEqual("campaign_operation_bond_rules_ready", plan.Status);
            Assert.AreEqual("campaign.operation", plan.BondPurposeNamespace);
            Assert.AreEqual("campaign.op.bond", plan.PlacementKeyPrefix);
            Assert.AreEqual("campaign.resolve", plan.SettlementKeyPrefix);
            Assert.AreEqual(3, plan.TransientWaitErrorsCount);
            Assert.IsTrue(plan.ZeroMintPathUsesLiveHoldAmountOnly);
            Assert.IsTrue(plan.InsufficientAvailableLeavesOperationDeclared);
            Assert.IsTrue(plan.LiveHoldFoundByPurposeNotStoredId);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void BuildCampaignFormationHierarchyRulesAdvisor_ExposesDepthMemberRoleAndStrictnessRules()
        {
            var plan = TacSimEconomyParsers.BuildCampaignFormationHierarchyRulesAdvisor(null);
            Assert.AreEqual("campaign_formation_hierarchy_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.MaxFormationDepth);
            Assert.AreEqual(64, plan.MaxFormationMembers);
            Assert.AreEqual(16, plan.MaxCommandRoles);
            Assert.AreEqual(32, plan.MaxAllowedCategories);
            Assert.AreEqual(32, plan.MaxFormationsPerOperation);
            Assert.AreEqual(3, plan.StrictnessScopesCount);
            Assert.IsTrue(plan.UnderstrengthFormationMayAlwaysDeploy);
            Assert.IsTrue(plan.TaskForceAttachmentPreservesAdminParentage);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WaveZJCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZJPanelsTest");
            try
            {
                var trade = BuildWaveZJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCampaignOperationBondRules);
                Assert.AreEqual("campaign_operation_bond_rules_ready", panels.LatestCampaignOperationBondRules.Status);
                Assert.IsNotNull(panels.LatestCampaignFormationHierarchyRules);
                Assert.AreEqual("campaign_formation_hierarchy_rules_ready", panels.LatestCampaignFormationHierarchyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_bnd_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_bnd_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_bnd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_frm_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_frm_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_frm_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+sortie/plans",
                        "+coop",
                        "+sortie/crew",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCampaignOperationBondRules);
                Assert.IsNull(panels.LatestCampaignFormationHierarchyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_bnd_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_frm_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
