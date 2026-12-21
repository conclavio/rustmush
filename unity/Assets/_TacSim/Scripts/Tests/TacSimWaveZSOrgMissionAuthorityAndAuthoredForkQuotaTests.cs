using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZS (PR 310 Milestone): Org Mission Role-Grant Authority &amp; Roster Bounds + Authored Paid-Mind Fork Quota &amp; Personal Pin.
    /// </summary>
    public sealed class TacSimWaveZSOrgMissionAuthorityAndAuthoredForkQuotaTests
    {
        private static TacSimTradeAndShipState BuildWaveZSTradeFixture(string venue = "ceres")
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
        public void BuildOrgMissionAuthorityBoundsRulesAdvisor_ExposesRosterCapsAndRowOnlyRoleGrant()
        {
            var plan = TacSimEconomyParsers.BuildOrgMissionAuthorityBoundsRulesAdvisor(null);
            Assert.AreEqual("org_mission_authority_bounds_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.MaxMissionUnits);
            Assert.AreEqual(6, plan.MaxCrewChecks);
            Assert.AreEqual("CommandAssignedAi", plan.ExercisedCapability);
            Assert.IsTrue(plan.RoleGrantIsOrgRowNotAuthorityToken);
            Assert.IsTrue(plan.LeaderMustBeLiveMatchingPlayerOrNpcNonGoing);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void BuildRollAuthoredForkQuotaRulesAdvisor_ExposesLifetimeQuotaAndPersonalPin()
        {
            var plan = TacSimEconomyParsers.BuildRollAuthoredForkQuotaRulesAdvisor(null);
            Assert.AreEqual("roll_authored_fork_quota_rules_ready", plan.Status);
            Assert.AreEqual("fork_paid_mind", plan.ActionId);
            Assert.AreEqual("paid_mind_forked", plan.OutcomeId);
            Assert.AreEqual(64, plan.MaxDerivativeDraftsPerCharacter);
            Assert.IsTrue(plan.CountsBothActiveAndRetiredDrafts);
            Assert.IsTrue(plan.OriginalPaidOpenParentOnly);
            Assert.IsTrue(plan.PersonalPinEditingSeparate);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveZSCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZSPanelsTest");
            try
            {
                var trade = BuildWaveZSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOrgMissionAuthorityBoundsRules);
                Assert.AreEqual("org_mission_authority_bounds_rules_ready", panels.LatestOrgMissionAuthorityBoundsRules.Status);
                Assert.IsNotNull(panels.LatestRollAuthoredForkQuotaRules);
                Assert.AreEqual("roll_authored_fork_quota_rules_ready", panels.LatestRollAuthoredForkQuotaRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_mis_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_mis_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_mis_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_frk_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_frk_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_frk_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOrgMissionAuthorityBoundsRules);
                Assert.IsNull(panels.LatestRollAuthoredForkQuotaRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("org_mis_coop", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_frk_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
