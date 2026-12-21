using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XJ (PR 249): Integer Facility Cost Model &amp; Slot-Hour Fee Floor + Tactics Component Refit Participant.
    /// </summary>
    public sealed class TacSimWaveXJFacilityCostAndComponentRefitTests
    {
        private static TacSimTradeAndShipState BuildWaveXJTradeFixture(string venue = "ceres")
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
        public void IndustryFacilityCostRulesAdvisor_ExposesSlotHourBillingFloorAndBounds()
        {
            var plan = TacSimEconomyParsers.BuildIndustryFacilityCostRulesAdvisor(BuildWaveXJTradeFixture());

            Assert.AreEqual("industry_facility_cost_model_rules_ready", plan.Status);
            Assert.AreEqual(100, plan.MinorPerCredit);
            Assert.AreEqual(3600, plan.SecsPerWorkUnit);
            Assert.AreEqual(24, plan.WorkUnitsPerDay);
            Assert.AreEqual(365, plan.DaysPerYear);
            Assert.AreEqual(10000000000L, plan.MaxCapitalMajor);
            Assert.AreEqual(200, plan.MaxLifetimeYears);
            Assert.AreEqual(10000, plan.MaxStaff);
            Assert.AreEqual(100000, plan.MaxWageMajor);
            Assert.AreEqual(5000, plan.MaxMarginPermille);
            Assert.IsTrue(plan.BillsByWorkUnitNeverWholeSlotDay);
            Assert.IsTrue(plan.MillsExcludedFromCostModel);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void TacticsComponentRefitRulesAdvisor_Exposes64RootsSingleMountAndOpaquePatch()
        {
            var plan = TacSimEconomyParsers.BuildTacticsComponentRefitRulesAdvisor(BuildWaveXJTradeFixture());

            Assert.AreEqual("tactics_component_refit_participant_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxRefitRoots);
            Assert.AreEqual(1, plan.MaxComponentsOutPerRefit);
            Assert.AreEqual(1, plan.MaxComponentsInPerRefit);
            Assert.AreEqual(1, plan.MaxMountsPerRefit);
            Assert.IsTrue(plan.SeparateParticipantFromCoreReplacement);
            Assert.IsTrue(plan.PolicyCannotSupplyWritableUnitImage);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckQuoteCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXJButtonsAndResetsState()
        {
            var root = new GameObject("WaveXJRoot");
            try
            {
                var trade = BuildWaveXJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIndustryFacilityCostRules);
                Assert.AreEqual("industry_facility_cost_model_rules_ready", panels.LatestIndustryFacilityCostRules.Status);
                Assert.IsNotNull(panels.LatestTacticsComponentRefitRules);
                Assert.AreEqual("tactics_component_refit_participant_rules_ready", panels.LatestTacticsComponentRefitRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cst_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cst_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_cst_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rft_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rft_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rft_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works",
                        "+yard",
                        "+market",
                        "+bay ship",
                        "+bay/quote ship",
                        "+works"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIndustryFacilityCostRules);
                Assert.IsNull(panels.LatestTacticsComponentRefitRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_cst_works", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_rft_bay", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
