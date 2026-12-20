using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VY (PR 212): body.ground Pulled Survey Grid + site.map Dual Views &amp; Observer Isolation.
    /// </summary>
    public sealed class TacSimWaveVYGroundChartAndSiteMapObserverTests
    {
        private static TacSimTradeAndShipState BuildWaveVYTradeFixture(string venue = "ceres")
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
        public void BodyGroundChartFeedAdvisor_ReportsProvinceGridWashGlyphsAndZeroWarmSite()
        {
            var gnd = TacSimEconomyParsers.BuildBodyGroundChartFeedRulesAdvisor(BuildWaveVYTradeFixture());
            Assert.AreEqual("body_ground_chart_feed_rules_ready", gnd.Status);
            Assert.AreEqual(1, gnd.SchemaVersion);
            Assert.AreEqual(56, gnd.ProvinceColumns);
            Assert.AreEqual(28, gnd.ProvinceRows);
            Assert.AreEqual(4, gnd.WashGlyphWordsCount);
            Assert.AreEqual(1, gnd.CellColumns);
            Assert.IsTrue(gnd.SharedHmacSurveyIdenticalForAllViewers);
            Assert.IsTrue(gnd.ZeroWarmSitePureKeyedBestReading);
            Assert.AreEqual(3, gnd.Rules.Count);
            Assert.AreEqual("+chart/ground", gnd.CheckGroundChartCommand);
            Assert.AreEqual("+survey", gnd.CheckSurveyCommand);
            Assert.AreEqual("+ship", gnd.CheckShipCommand);
        }

        [Test]
        public void SiteMapObserverFeedAdvisor_ReportsDualViewsPushTriggerAndPrivateChartIsolation()
        {
            var sit = TacSimEconomyParsers.BuildSiteMapObserverFeedRulesAdvisor(BuildWaveVYTradeFixture());
            Assert.AreEqual("site_map_observer_feed_rules_ready", sit.Status);
            Assert.AreEqual(1, sit.SchemaVersion);
            Assert.AreEqual(28, sit.DriveViewCells);
            Assert.AreEqual(32, sit.SiteViewCells);
            Assert.AreEqual(1000, sit.DriveCellEdgeCm);
            Assert.AreEqual(8000, sit.SiteViewCellCm256);
            Assert.AreEqual(12, sit.MaxReadingRows);
            Assert.AreEqual(118, sit.MaxLineColumns);
            Assert.AreEqual(6, sit.MaxLogLines);
            Assert.IsTrue(sit.PushedTvStatusTriggersPullRefresh);
            Assert.IsTrue(sit.StrictObserverChartIsolationAndAnonymousOtherRigs);
            Assert.AreEqual(3, sit.Rules.Count);
            Assert.AreEqual("+tv", sit.CheckTvCommand);
            Assert.AreEqual("+chart/ground", sit.CheckGroundChartCommand);
            Assert.AreEqual("+survey", sit.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVYButtonsAndResetsState()
        {
            var root = new GameObject("WaveVYRoot");
            try
            {
                var trade = BuildWaveVYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestBodyGroundChartFeedRules);
                Assert.AreEqual("body_ground_chart_feed_rules_ready", panels.LatestBodyGroundChartFeedRules.Status);
                Assert.IsNotNull(panels.LatestSiteMapObserverFeedRules);
                Assert.AreEqual("site_map_observer_feed_rules_ready", panels.LatestSiteMapObserverFeedRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gnd_cht_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gnd_cht_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gnd_cht_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sit_map_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sit_map_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sit_map_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+survey",
                        "+ship",
                        "+tv",
                        "+chart/ground",
                        "+survey",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestBodyGroundChartFeedRules);
                Assert.IsNull(panels.LatestSiteMapObserverFeedRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
