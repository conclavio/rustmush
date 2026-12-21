using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VD (PR 191): Atomic Departure Burn + Crew Daily Wages &amp; Board.
    /// </summary>
    public sealed class TacSimWaveVDAtomicDepartureBurnAndCrewWagesTests
    {
        private static TacSimTradeAndShipState BuildWaveVDTradeFixture(string venue = "ceres")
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
        public void AtomicDepartureBurnAdvisor_ReportsBurnActionWholeTonnePropellantAndServerFixedPlan()
        {
            var brn = TacSimEconomyParsers.BuildAtomicDepartureBurnRulesAdvisor(BuildWaveVDTradeFixture());
            Assert.AreEqual("atomic_departure_burn_rules_ready", brn.Status);
            Assert.AreEqual("tacsim_port_burn", brn.BurnActionId);
            Assert.AreEqual(1000, brn.PropellantKgPerUnit);
            Assert.IsTrue(brn.MatterFirstSingleBundle);
            Assert.IsTrue(brn.PlanServerAuthenticatedNeverClientInjected);
            Assert.IsTrue(brn.DrivelessUnitsExcludedFromPassagePlanning);
            Assert.AreEqual(3, brn.Rules.Count);
            Assert.AreEqual("+ship", brn.CheckShipCommand);
            Assert.AreEqual("+chart", brn.CheckChartCommand);
            Assert.AreEqual("+market", brn.CheckMarketCommand);
        }

        [Test]
        public void CrewDailyWagesAdvisor_ReportsTenTwentyCreditRatesGraceStandingGateAndFourDuties()
        {
            var wge = TacSimEconomyParsers.BuildCrewDailyWagesRulesAdvisor(BuildWaveVDTradeFixture());
            Assert.AreEqual("crew_daily_wages_rules_ready", wge.Status);
            Assert.AreEqual(10, wge.RatingCreditsPerIcDay);
            Assert.AreEqual(20, wge.OfficerCreditsPerIcDay);
            Assert.AreEqual(28, wge.WageGraceIcDays);
            Assert.AreEqual(4, wge.CrewDutiesCount);
            Assert.IsTrue(wge.RequiresGoodStandingNoDelinquencyOrUnpaidWages);
            Assert.AreEqual(3, wge.Rules.Count);
            Assert.AreEqual("+sortie/crew", wge.CheckSortieCrewCommand);
            Assert.AreEqual("+credit", wge.CheckCreditCommand);
            Assert.AreEqual("+sortie/plans", wge.CheckSortiePlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVDButtonsAndResetsState()
        {
            var root = new GameObject("WaveVDRoot");
            try
            {
                var trade = BuildWaveVDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAtomicDepartureBurnRules);
                Assert.AreEqual("atomic_departure_burn_rules_ready", panels.LatestAtomicDepartureBurnRules.Status);
                Assert.IsNotNull(panels.LatestCrewDailyWagesRules);
                Assert.AreEqual("crew_daily_wages_rules_ready", panels.LatestCrewDailyWagesRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_brn_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_brn_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_brn_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_wge_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_wge_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_wge_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+chart",
                        "+market",
                        "+sortie/crew",
                        "+credit",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAtomicDepartureBurnRules);
                Assert.IsNull(panels.LatestCrewDailyWagesRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
