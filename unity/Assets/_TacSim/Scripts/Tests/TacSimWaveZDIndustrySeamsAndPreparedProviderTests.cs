using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZD (PR 295 Milestone): Industry Composition Seams &amp; Block Tenure Acts + Prepared Industry Provider &amp; Fog-of-War Choice Bounds.
    /// </summary>
    public sealed class TacSimWaveZDIndustrySeamsAndPreparedProviderTests
    {
        private static TacSimTradeAndShipState BuildWaveZDTradeFixture(string venue = "ceres")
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
        public void BuildIndustryCompositionSeamsRulesAdvisor_ExposesFailClosedSeamsAndBlockTenureCaps()
        {
            var plan = TacSimEconomyParsers.BuildIndustryCompositionSeamsRulesAdvisor(null);
            Assert.AreEqual("industry_composition_seams_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.CompositionSeamsCount);
            Assert.AreEqual(4, plan.MaxTenureClaimsPerBlock);
            Assert.AreEqual(200, plan.MaxTenureSummaryBytes);
            Assert.AreEqual(1024, plan.MaxTenureGameBytes);
            Assert.AreEqual(96, plan.ReceiptMaxBytes);
            Assert.IsTrue(plan.UnwiredSeamsFailClosedOrNoOp);
            Assert.IsTrue(plan.HandleCellCarriesCapabilityNeverAuthority);
            Assert.IsTrue(plan.SystemOpeningReserveStaysStaffOnly);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void BuildIndustryPreparedProviderRulesAdvisor_ExposesSixteenVerbsFogAndOfferBookBounds()
        {
            var plan = TacSimEconomyParsers.BuildIndustryPreparedProviderRulesAdvisor(null);
            Assert.AreEqual("industry_prepared_provider_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.ActionVerbsCount);
            Assert.AreEqual("industry_result", plan.OutcomeSchemaId);
            Assert.AreEqual(64, plan.MaxDepositChoices);
            Assert.AreEqual(256, plan.MaxContestEncumbrances);
            Assert.AreEqual(64, plan.MaxCommodityBytes);
            Assert.AreEqual(16, plan.MaxWoOfferFacilities);
            Assert.AreEqual(16, plan.MaxWoOfferEndpoints);
            Assert.AreEqual(16, plan.MaxWoOfferAccounts);
            Assert.AreEqual(96, plan.MaxOfferedRecipes);
            Assert.AreEqual(16384, plan.MaxWoOfferBookBytes);
            Assert.AreEqual(256, plan.MaxCurveBytes);
            Assert.IsTrue(plan.LiveOfferRegenerationEnforcesFogAndLegality);
            Assert.IsTrue(plan.DeterministicYieldCurveZeroAmbientRng);
            Assert.IsTrue(plan.CheckedRevisionsReverifiedBeforeWrite);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
        }

        [Test]
        public void EconomyPanels_WaveZDCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZDPanelsTest");
            try
            {
                var trade = BuildWaveZDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIndustryCompositionSeamsRules);
                Assert.AreEqual("industry_composition_seams_rules_ready", panels.LatestIndustryCompositionSeamsRules.Status);
                Assert.IsNotNull(panels.LatestIndustryPreparedProviderRules);
                Assert.AreEqual("industry_prepared_provider_rules_ready", panels.LatestIndustryPreparedProviderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_sea_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_sea_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_sea_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_prv_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_prv_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_prv_yard", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+survey",
                        "+works",
                        "+chart",
                        "+works",
                        "+survey",
                        "+yard"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIndustryCompositionSeamsRules);
                Assert.IsNull(panels.LatestIndustryPreparedProviderRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_sea_survey", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_prv_works", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
