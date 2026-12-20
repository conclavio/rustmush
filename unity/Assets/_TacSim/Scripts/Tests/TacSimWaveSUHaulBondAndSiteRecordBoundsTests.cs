using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SU (PR 130): Haul Contract 25% Bond &amp; 28d Windows + Site Record 100-Unit Field Cap &amp; Privacy.
    /// </summary>
    public sealed class TacSimWaveSUHaulBondAndSiteRecordBoundsTests
    {
        private static TacSimTradeAndShipState BuildWaveSUTradeFixture(string venue = "ceres")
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
        public void HaulBondAdvisor_ReportsTwentyFivePercentBondAndTwentyEightDayWindows()
        {
            var haul = TacSimEconomyParsers.BuildHaulBondRulesAdvisor(BuildWaveSUTradeFixture());
            Assert.AreEqual("haul_bond_rules_ready", haul.Status);
            Assert.AreEqual(28, haul.AcceptWindowIcDays);
            Assert.AreEqual(28, haul.HaulTermIcDays);
            Assert.AreEqual(28, haul.ReturnGraceIcDays);
            Assert.AreEqual(250, haul.HaulBondPermille);
            Assert.AreEqual(8, haul.MaxLegTries);
            Assert.AreEqual(16, haul.MaxOpenHaulsPerActor);
            Assert.IsTrue(haul.HeldGoodsCannotBeSoldOrBurned);
            Assert.IsTrue(haul.LossOrSeizureForfeitsBondAndReturnsFee);
            Assert.AreEqual(3, haul.Rules.Count);
            Assert.AreEqual("+market", haul.CheckMarketCommand);
            Assert.AreEqual("+ship", haul.CheckShipCommand);
            Assert.AreEqual("+chart", haul.CheckChartCommand);
        }

        [Test]
        public void SiteRecordBoundsAdvisor_ReportsHundredUnitFieldAndSightOnlyPrivacy()
        {
            var site = TacSimEconomyParsers.BuildSiteRecordBoundsRulesAdvisor(BuildWaveSUTradeFixture());
            Assert.AreEqual("site_record_rules_ready", site.Status);
            Assert.AreEqual(100, site.FieldMaxUnits);
            Assert.AreEqual(64, site.MaxGroundObjects);
            Assert.AreEqual(128, site.MaxLeftUnits);
            Assert.AreEqual(8, site.MaxManifestGoods);
            Assert.AreEqual(24, site.MaxKnownPrincipals);
            Assert.AreEqual(32, site.MaxKnownItemsPerPrincipal);
            Assert.AreEqual(65536, site.MaxSiteRecordBytes);
            Assert.IsTrue(site.PromotedSiteRefusesSurfaceActs);
            Assert.AreEqual(3, site.Rules.Count);
            Assert.AreEqual("+chart/ground", site.CheckGroundChartCommand);
            Assert.AreEqual("+tv", site.CheckTvCommand);
            Assert.AreEqual("+salvage", site.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSUButtonsAndResetsState()
        {
            var root = new GameObject("WaveSURoot");
            try
            {
                var trade = BuildWaveSUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHaulBondRules);
                Assert.AreEqual("haul_bond_rules_ready", panels.LatestHaulBondRules.Status);
                Assert.IsNotNull(panels.LatestSiteRecordBoundsRules);
                Assert.AreEqual("site_record_rules_ready", panels.LatestSiteRecordBoundsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_bond_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_bond_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_bond_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_rec_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_rec_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_rec_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+ship",
                        "+chart",
                        "+chart/ground",
                        "+tv",
                        "+salvage"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHaulBondRules);
                Assert.IsNull(panels.LatestSiteRecordBoundsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
