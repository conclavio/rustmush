using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UC (PR 164): OOC Practice Detachment Host + Site Ground LRU Cache & Peek.
    /// </summary>
    public sealed class TacSimWaveUCPracticeDetachmentHostAndSiteGroundCacheTests
    {
        private static TacSimTradeAndShipState BuildWaveUCTradeFixture(string venue = "ceres")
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
        public void PracticeDetachmentHostAdvisor_ReportsSixUnitGroupRamNonceOptInAndFailClosedRefresh()
        {
            var prc = TacSimEconomyParsers.BuildPracticeDetachmentHostRulesAdvisor(BuildWaveUCTradeFixture());
            Assert.AreEqual("practice_detachment_host_rules_ready", prc.Status);
            Assert.AreEqual(6, prc.PracticeGroupSizeUnits);
            Assert.IsTrue(prc.RamOnlyFreshAdmissionNoncePerRestart);
            Assert.IsTrue(prc.RequiresLiveSeatedStationAndOptIn);
            Assert.IsTrue(prc.FailedRefreshClosesOldAuthorityAdmission);
            Assert.IsTrue(prc.BlueSideOffsetSeparatesDetachmentIds);
            Assert.AreEqual(3, prc.Rules.Count);
            Assert.AreEqual("+sortie/plans", prc.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", prc.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", prc.CheckMindsCommand);
        }

        [Test]
        public void SiteGroundCacheAdvisor_ReportsSixteenSlotLruTenMeterCellsStructuralPeekOneWarmAndZeroSerialize()
        {
            var gnd = TacSimEconomyParsers.BuildSiteGroundCacheRulesAdvisor(BuildWaveUCTradeFixture());
            Assert.AreEqual("site_ground_cache_rules_ready", gnd.Status);
            Assert.AreEqual(16, gnd.SiteCacheCapacity);
            Assert.AreEqual(1000, gnd.SiteCellCm);
            Assert.IsTrue(gnd.StructuralCaptureEqualityAvoidsRehashing);
            Assert.IsTrue(gnd.NonBuildingPeekWarmsOneSitePerSurfaceTick);
            Assert.IsTrue(gnd.SiteTruthNeverSerializes);
            Assert.AreEqual(3, gnd.Rules.Count);
            Assert.AreEqual("+chart/ground", gnd.CheckGroundChartCommand);
            Assert.AreEqual("+tv", gnd.CheckTvCommand);
            Assert.AreEqual("+survey", gnd.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUCButtonsAndResetsState()
        {
            var root = new GameObject("WaveUCRoot");
            try
            {
                var trade = BuildWaveUCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPracticeDetachmentHostRules);
                Assert.AreEqual("practice_detachment_host_rules_ready", panels.LatestPracticeDetachmentHostRules.Status);
                Assert.IsNotNull(panels.LatestSiteGroundCacheRules);
                Assert.AreEqual("site_ground_cache_rules_ready", panels.LatestSiteGroundCacheRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_hst_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_hst_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_hst_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gnd_cch_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gnd_cch_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gnd_cch_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                        "+chart/ground",
                        "+tv",
                        "+survey",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPracticeDetachmentHostRules);
                Assert.IsNull(panels.LatestSiteGroundCacheRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
