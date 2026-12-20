using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TD (PR 139): Unpromoted Surface Presence Bands &amp; Privacy + Pure Hopper-to-Hold Unload Split.
    /// </summary>
    public sealed class TacSimWaveTDSurfacePresenceBandsAndHopperUnloadSplitTests
    {
        private static TacSimTradeAndShipState BuildWaveTDTradeFixture(string venue = "ceres")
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
        public void SurfacePresenceBandsAdvisor_ReportsFourBandsClassSightAndNoIdentityLeak()
        {
            var pres = TacSimEconomyParsers.BuildSurfacePresenceBandsRulesAdvisor(BuildWaveTDTradeFixture());
            Assert.AreEqual("surface_presence_bands_rules_ready", pres.Status);
            Assert.AreEqual(20, pres.SightCells);
            Assert.AreEqual(50, pres.NearBandCells);
            Assert.AreEqual(100, pres.FarBandCells);
            Assert.AreEqual(4, pres.RangeBandsCount);
            Assert.IsTrue(pres.RevealsNoIdentityPartyOrDamage);
            Assert.IsTrue(pres.ViewerMeasuredFromNearestRigOrPad);
            Assert.AreEqual(3, pres.Rules.Count);
            Assert.AreEqual("+tv", pres.CheckTvCommand);
            Assert.AreEqual("+chart/ground", pres.CheckGroundChartCommand);
            Assert.AreEqual("+survey", pres.CheckSurveyCommand);
        }

        [Test]
        public void HopperUnloadSplitAdvisor_ReportsWholeOverflowNoPartClampAndReplayMarkers()
        {
            var unld = TacSimEconomyParsers.BuildHopperUnloadSplitRulesAdvisor(BuildWaveTDTradeFixture());
            Assert.AreEqual("hopper_unload_split_rules_ready", unld.Status);
            Assert.AreEqual(2, unld.UnloadModesCount);
            Assert.IsTrue(unld.WholeLeavesOverflowInHopper);
            Assert.IsTrue(unld.PartUnloadNeverClampsNamedCount);
            Assert.IsTrue(unld.PreviewOfferPrepareShareOneSplit);
            Assert.IsTrue(unld.PerCommodityTransferMarkerPreventsReplay);
            Assert.AreEqual(3, unld.Rules.Count);
            Assert.AreEqual("+tv", unld.CheckTvCommand);
            Assert.AreEqual("+ship", unld.CheckShipCommand);
            Assert.AreEqual("+market", unld.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTDButtonsAndResetsState()
        {
            var root = new GameObject("WaveTDRoot");
            try
            {
                var trade = BuildWaveTDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfacePresenceBandsRules);
                Assert.AreEqual("surface_presence_bands_rules_ready", panels.LatestSurfacePresenceBandsRules.Status);
                Assert.IsNotNull(panels.LatestHopperUnloadSplitRules);
                Assert.AreEqual("hopper_unload_split_rules_ready", panels.LatestHopperUnloadSplitRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_pres_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_pres_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_pres_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hop_unld_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hop_unld_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hop_unld_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+chart/ground",
                        "+survey",
                        "+tv",
                        "+ship",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfacePresenceBandsRules);
                Assert.IsNull(panels.LatestHopperUnloadSplitRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
