using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZP (PR 307): Org Scope Tree, Membership Visibility &amp; Lifecycle + Live Unit-Use &amp; Mission Grant Revision Validator.
    /// </summary>
    public sealed class TacSimWaveZPOrgScopeTreeAndUnitAuthorityValidatorTests
    {
        private static TacSimTradeAndShipState BuildWaveZPTradeFixture(string venue = "ceres")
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
        public void BuildOrgScopeTreeRecordRulesAdvisor_ExposesDepthScopesLifecycleAndVisibilityTiers()
        {
            var plan = TacSimEconomyParsers.BuildOrgScopeTreeRecordRulesAdvisor(null);
            Assert.AreEqual("org_scope_tree_record_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxScopeDepth);
            Assert.AreEqual(64, plan.MaxScopesPerOrg);
            Assert.AreEqual(4, plan.OrgStatusStatesCount);
            Assert.AreEqual(3, plan.MembershipVisibilityLevelsCount);
            Assert.IsTrue(plan.CosmeticTitlesNeverConferAuthority);
            Assert.IsTrue(plan.SubtreeFrozenComparesScopeCreatedRev);
            Assert.IsTrue(plan.SuspendedMembershipBlocksRoleGrantResolution);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
        }

        [Test]
        public void BuildOrgUnitAuthorityValidatorRulesAdvisor_ExposesSixCapabilitiesLiveValidationAndMissionLineage()
        {
            var plan = TacSimEconomyParsers.BuildOrgUnitAuthorityValidatorRulesAdvisor(null);
            Assert.AreEqual("org_unit_authority_validator_rules_ready", plan.Status);
            Assert.AreEqual("unit_use_authority_v1", plan.UnitUseRevisionKind);
            Assert.AreEqual("mission_grant_lineage_v1", plan.MissionLineageRevisionKind);
            Assert.AreEqual(6, plan.UnitCapabilitiesCount);
            Assert.IsTrue(plan.NoStoredPermitsEvaluatedLivePerAction);
            Assert.IsTrue(plan.ChecksExerciseNeverDelegationRights);
            Assert.IsTrue(plan.MissionLineageVerifiesTitleLoanDelegationAndPolicyBacking);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WaveZPCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZPPanelsTest");
            try
            {
                var trade = BuildWaveZPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOrgScopeTreeRecordRules);
                Assert.AreEqual("org_scope_tree_record_rules_ready", panels.LatestOrgScopeTreeRecordRules.Status);
                Assert.IsNotNull(panels.LatestOrgUnitAuthorityValidatorRules);
                Assert.AreEqual("org_unit_authority_validator_rules_ready", panels.LatestOrgUnitAuthorityValidatorRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_rec_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_rec_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_rec_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_opr_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_opr_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_opr_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+credit",
                        "+sortie/crew",
                        "+coop",
                        "+sortie/crew",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOrgScopeTreeRecordRules);
                Assert.IsNull(panels.LatestOrgUnitAuthorityValidatorRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("org_rec_coop", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("org_opr_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
