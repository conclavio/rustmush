using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SL (PR 121): Kirkwood Transit Duty Valuation & Grace + Surface Site Opening Plan & Spoil Heaps.
    /// </summary>
    public sealed class TacSimWaveSLTransitDutyAndSiteOpeningTests
    {
        private static TacSimTradeAndShipState BuildWaveSLTradeFixture(string venue = "ceres")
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
        public void KirkwoodTransitDutyAdvisor_ReportsCatalogValueGraceAndNoSeizure()
        {
            var duty = TacSimEconomyParsers.BuildKirkwoodTransitDutyRulesAdvisor(BuildWaveSLTradeFixture());
            Assert.AreEqual("transit_duty_rules_ready", duty.Status);
            Assert.AreEqual(28, duty.DutyGraceIcDays);
            Assert.AreEqual(600, duty.StrategicOreCatalogMajor);
            Assert.AreEqual(3, duty.DebitPriorityTiersCount);
            Assert.IsTrue(duty.TermsPinnedAtPassageFiling);
            Assert.IsTrue(duty.LawfulCargoNeverSeizedForDuty);
            Assert.AreEqual(3, duty.Rules.Count);
            Assert.AreEqual("+ship/plan ceres", duty.CheckShipPlanCommand);
            Assert.AreEqual("+chart", duty.CheckChartCommand);
            Assert.AreEqual("+market", duty.CheckMarketCommand);
        }

        [Test]
        public void SiteOpeningSpoilAdvisor_ReportsDepositCapsPocketsAndUninformativeBand()
        {
            var site = TacSimEconomyParsers.BuildSiteOpeningSpoilRulesAdvisor(BuildWaveSLTradeFixture());
            Assert.AreEqual("site_opening_rules_ready", site.Status);
            Assert.AreEqual(4, site.MaxDepositsPerBlock);
            Assert.AreEqual(64, site.MaxDepositsPerSite);
            Assert.AreEqual(256, site.PocketsPerBlockStandard);
            Assert.AreEqual(1024, site.PocketsPerBlockWide);
            Assert.AreEqual(100, site.OreDepositAccessibility);
            Assert.IsTrue(site.WorkedSharePerPocketToSpoil);
            Assert.IsTrue(site.UninformativeSurfaceSurveyBand);
            Assert.AreEqual(3, site.Rules.Count);
            Assert.AreEqual("+chart/ground", site.CheckGroundChartCommand);
            Assert.AreEqual("+tv", site.CheckTvCommand);
            Assert.AreEqual("+survey", site.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSLButtonsAndResetsState()
        {
            var root = new GameObject("WaveSLRoot");
            try
            {
                var trade = BuildWaveSLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestKirkwoodTransitDutyRules);
                Assert.AreEqual("transit_duty_rules_ready", panels.LatestKirkwoodTransitDutyRules.Status);
                Assert.IsNotNull(panels.LatestSiteOpeningSpoilRules);
                Assert.AreEqual("site_opening_rules_ready", panels.LatestSiteOpeningSpoilRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("transit_duty_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("transit_duty_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("transit_duty_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_open_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_open_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_open_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship/plan ceres",
                        "+chart",
                        "+market",
                        "+chart/ground",
                        "+tv",
                        "+survey"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestKirkwoodTransitDutyRules);
                Assert.IsNull(panels.LatestSiteOpeningSpoilRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
