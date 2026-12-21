using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAC (PR 320 Milestone): Housing Coarse Pull-Tick &amp; Idle Short-Circuit + Campaign Operations 15-Second Four-Arm Pull-Tick.
    /// </summary>
    public sealed class TacSimWaveAACHousingAssessTickAndCampaignOperationsTickTests
    {
        private static TacSimTradeAndShipState BuildWaveAACTradeFixture(string venue = "ceres")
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
        public void BuildHousingAssessTickRulesAdvisor_ExposesBudgetsShortCircuitAndSinglePeriodGuard()
        {
            var plan = TacSimEconomyParsers.BuildHousingAssessTickRulesAdvisor(null);
            Assert.AreEqual("housing_assess_tick_rules_ready", plan.Status);
            Assert.AreEqual("housing.assess", plan.TickTag);
            Assert.AreEqual(30, plan.TickPeriodSecs);
            Assert.AreEqual(256, plan.MaxVisitedPerFire);
            Assert.AreEqual(128, plan.MaxWorkedPerFire);
            Assert.IsTrue(plan.OneAssessedPeriodMaxPerTenancyRegardlessOfDowntime);
            Assert.IsTrue(plan.IdleShortCircuitKeyedOnPopulationVersionAndCadences);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildCampaignOperationsTickRulesAdvisor_ExposesFourArmsAndZeroAuthSubmissions()
        {
            var plan = TacSimEconomyParsers.BuildCampaignOperationsTickRulesAdvisor(null);
            Assert.AreEqual("campaign_operations_tick_rules_ready", plan.Status);
            Assert.AreEqual("campaign.operations", plan.TickTag);
            Assert.AreEqual(15, plan.TickPeriodSecs);
            Assert.AreEqual(64, plan.MaxVisitedPerFire);
            Assert.AreEqual(16, plan.MaxWorkedPerFire);
            Assert.AreEqual(32, plan.MaxSeatsPerFire);
            Assert.AreEqual(4, plan.IndependentPullArmsCount);
            Assert.IsTrue(plan.MakesZeroAuthoritativeSubmissionsAvoidingCadenceCollisions);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveAACCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAACPanelsTest");
            try
            {
                var trade = BuildWaveAACTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHousingAssessTickRules);
                Assert.AreEqual("housing_assess_tick_rules_ready", panels.LatestHousingAssessTickRules.Status);
                Assert.IsNotNull(panels.LatestCampaignOperationsTickRules);
                Assert.AreEqual("campaign_operations_tick_rules_ready", panels.LatestCampaignOperationsTickRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_tik_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_tik_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_tik_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_tik_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_tik_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_tik_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+market",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHousingAssessTickRules);
                Assert.IsNull(panels.LatestCampaignOperationsTickRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_tik_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_tik_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
