using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XL (PR 251): Pure Extraction-Rights Predicate + 6-Operation Private-Contact Lifecycle.
    /// </summary>
    public sealed class TacSimWaveXLExtractionRightsAndContactLifecycleTests
    {
        private static TacSimTradeAndShipState BuildWaveXLTradeFixture(string venue = "ceres")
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
        public void IndustryExtractionRightsRulesAdvisor_ExposesPurePredicateLicenseSeparationAndRefusalCollapse()
        {
            var plan = TacSimEconomyParsers.BuildIndustryExtractionRightsRulesAdvisor(BuildWaveXLTradeFixture());

            Assert.AreEqual("industry_extraction_rights_predicate_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.ConjoinedRequirementsCount);
            Assert.AreEqual(10, plan.TypedRefusalVariantsCount);
            Assert.AreEqual(1, plan.PublicRefusalMessagesCount);
            Assert.IsTrue(plan.NoStoredExtractionRightRecord);
            Assert.IsTrue(plan.LicenseCheckedAgainstActingPrincipalAtTxnTime);
            Assert.IsTrue(plan.CrossGenerationClockTermsFailClosed);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void TacticsContactLifecycleRulesAdvisor_Exposes6Ops8KiBBoundAndTruthSubjectIsolation()
        {
            var plan = TacSimEconomyParsers.BuildTacticsContactLifecycleRulesAdvisor(BuildWaveXLTradeFixture());

            Assert.AreEqual("tactics_contact_lifecycle_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.ContactOperationsCount);
            Assert.AreEqual(8192, plan.MaxContactIdInputBytes);
            Assert.IsTrue(plan.OneToOneObservationKindCursorMapping);
            Assert.IsTrue(plan.OutcomeContainsTruthSubjectFalse);
            Assert.IsTrue(plan.ZeroPublicLegalActionsUntilTrustedSensorIngress);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXLButtonsAndResetsState()
        {
            var root = new GameObject("WaveXLRoot");
            try
            {
                var trade = BuildWaveXLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIndustryExtractionRightsRules);
                Assert.AreEqual("industry_extraction_rights_predicate_rules_ready", panels.LatestIndustryExtractionRightsRules.Status);
                Assert.IsNotNull(panels.LatestTacticsContactLifecycleRules);
                Assert.AreEqual("tactics_contact_lifecycle_rules_ready", panels.LatestTacticsContactLifecycleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_lic_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_lic_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_lic_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cnt_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cnt_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cnt_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+survey",
                        "+chart/ground",
                        "+tv",
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIndustryExtractionRightsRules);
                Assert.IsNull(panels.LatestTacticsContactLifecycleRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_lic_survey", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_cnt_chart", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
