using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TB (PR 137): Site Grid Address Scaling &amp; Instrument Reach + Two-Level Terrain Horizon Pyramid.
    /// </summary>
    public sealed class TacSimWaveTBSiteAddressGeometryAndHorizonPyramidTests
    {
        private static TacSimTradeAndShipState BuildWaveTBTradeFixture(string venue = "ceres")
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
        public void SiteAddressGeometryAdvisor_ReportsPocketsFieldsBlocksAndInstrumentReach()
        {
            var addr = TacSimEconomyParsers.BuildSiteAddressGeometryRulesAdvisor(BuildWaveTBTradeFixture());
            Assert.AreEqual("site_address_geometry_rules_ready", addr.Status);
            Assert.AreEqual(4, addr.CellsPerPocket);
            Assert.AreEqual(32, addr.CellsPerField);
            Assert.AreEqual(4, addr.BlocksPerSide);
            Assert.AreEqual(48, addr.ScanRadiusCells);
            Assert.AreEqual(16, addr.LoudSoundingRadiusCells);
            Assert.AreEqual(8, addr.QuietSoundingRadiusCells);
            Assert.IsTrue(addr.PerAxisSquareReachIntegerExact);
            Assert.AreEqual(3, addr.Rules.Count);
            Assert.AreEqual("+chart/ground", addr.CheckGroundChartCommand);
            Assert.AreEqual("+tv", addr.CheckTvCommand);
            Assert.AreEqual("+survey", addr.CheckSurveyCommand);
        }

        [Test]
        public void HorizonPyramidAdvisor_ReportsTwoLevelBlocksByteCostAndZeroObserverCache()
        {
            var hor = TacSimEconomyParsers.BuildHorizonPyramidRulesAdvisor(BuildWaveTBTradeFixture());
            Assert.AreEqual("horizon_pyramid_rules_ready", hor.Status);
            Assert.AreEqual(16, hor.CoarseBlockCells);
            Assert.AreEqual(4, hor.FineBlockCells);
            Assert.AreEqual(512, hor.MaxLineCells);
            Assert.AreEqual(26112, hor.ShippedWindowIndexBytes);
            Assert.IsTrue(hor.NoCrossObserverCacheTerrainOnly);
            Assert.IsTrue(hor.ExactMatchToCellByCellWalk);
            Assert.AreEqual(3, hor.Rules.Count);
            Assert.AreEqual("+chart/ground", hor.CheckGroundChartCommand);
            Assert.AreEqual("+sortie/plans", hor.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", hor.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTBButtonsAndResetsState()
        {
            var root = new GameObject("WaveTBRoot");
            try
            {
                var trade = BuildWaveTBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSiteAddressGeometryRules);
                Assert.AreEqual("site_address_geometry_rules_ready", panels.LatestSiteAddressGeometryRules.Status);
                Assert.IsNotNull(panels.LatestHorizonPyramidRules);
                Assert.AreEqual("horizon_pyramid_rules_ready", panels.LatestHorizonPyramidRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_addr_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_addr_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_addr_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hor_pyr_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hor_pyr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hor_pyr_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+survey",
                        "+chart/ground",
                        "+sortie/plans",
                        "+minds"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSiteAddressGeometryRules);
                Assert.IsNull(panels.LatestHorizonPyramidRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
