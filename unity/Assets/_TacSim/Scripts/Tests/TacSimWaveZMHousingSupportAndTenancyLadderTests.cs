using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZM (PR 304): Best-Of Resident Housing Support Assessment + Housing Tenancy Ladder &amp; Anti-Auto-Eviction Rules.
    /// </summary>
    public sealed class TacSimWaveZMHousingSupportAndTenancyLadderTests
    {
        private static TacSimTradeAndShipState BuildWaveZMTradeFixture(string venue = "ceres")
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
        public void BuildHousingSupportAssessmentRulesAdvisor_ExposesBestOfScalarsGraceAndPlanMaxAge()
        {
            var plan = TacSimEconomyParsers.BuildHousingSupportAssessmentRulesAdvisor(null);
            Assert.AreEqual("housing_support_assessment_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.UnknownGracePeriods);
            Assert.AreEqual(2, plan.PlanMaxAgePeriods);
            Assert.AreEqual(4, plan.AssessmentStatesCount);
            Assert.AreEqual(5, plan.TierScalarMax);
            Assert.IsTrue(plan.BestOfResidentRulePreventsCoTenantDrag);
            Assert.IsTrue(plan.StrainedOneBandShortKeepsTenancyActive);
            Assert.IsTrue(plan.StaleOrFormerTenantPlanTreatedAsAbsentNeverFreePass);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
        }

        [Test]
        public void BuildHousingTenancyLadderRulesAdvisor_ExposesNoAutoEvictNoticeCapsAndRelapseGuard()
        {
            var plan = TacSimEconomyParsers.BuildHousingTenancyLadderRulesAdvisor(null);
            Assert.AreEqual("housing_tenancy_ladder_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.GracePeriods);
            Assert.AreEqual(2, plan.DelinquentPeriods);
            Assert.AreEqual(1, plan.WindowRenotifyPeriods);
            Assert.AreEqual(3, plan.MaxWindowNotices);
            Assert.AreEqual(2, plan.WindowEscalateQuietPeriods);
            Assert.AreEqual(7, plan.WindowEscalatedRenotifyPeriods);
            Assert.AreEqual(2, plan.RelapseWindowPeriods);
            Assert.IsTrue(plan.NoAutomaticPathToEndedWithoutExplicitResolution);
            Assert.IsTrue(plan.SharedLeaseRequiresLandlordAndEveryNamedTenantAccept);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
        }

        [Test]
        public void EconomyPanels_WaveZMCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZMPanelsTest");
            try
            {
                var trade = BuildWaveZMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHousingSupportAssessmentRules);
                Assert.AreEqual("housing_support_assessment_rules_ready", panels.LatestHousingSupportAssessmentRules.Status);
                Assert.IsNotNull(panels.LatestHousingTenancyLadderRules);
                Assert.AreEqual("housing_tenancy_ladder_rules_ready", panels.LatestHousingTenancyLadderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ass_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ass_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ass_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ten_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ten_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ten_passage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+passage",
                        "+credit",
                        "+coop",
                        "+passage"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHousingSupportAssessmentRules);
                Assert.IsNull(panels.LatestHousingTenancyLadderRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_ass_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_ten_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
