using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VA (PR 188): Finite I/II/III Core Fitting Families + Scalable Site Address Grid.
    /// </summary>
    public sealed class TacSimWaveVACoreFittingFamiliesAndSiteAddressGridTests
    {
        private static TacSimTradeAndShipState BuildWaveVATradeFixture(string venue = "ceres")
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
        public void FiniteCoreFittingFamiliesAdvisor_ReportsThreeFamiliesEighteenRootsTwoRecipesAndNoClassZeroDemotion()
        {
            var cor = TacSimEconomyParsers.BuildFiniteCoreFittingFamiliesRulesAdvisor(BuildWaveVATradeFixture());
            Assert.AreEqual("finite_core_fitting_families_rules_ready", cor.Status);
            Assert.AreEqual(3, cor.ChassisFamiliesCount);
            Assert.AreEqual(6, cor.RootsPerFamily);
            Assert.AreEqual(18, cor.TotalCoredRoots);
            Assert.AreEqual(2, cor.FittingRecipesCount);
            Assert.IsTrue(cor.RecipesNeverDemoteToClassZero);
            Assert.IsTrue(cor.SurfaceChassisPreservesBaseLogistics);
            Assert.AreEqual(3, cor.Rules.Count);
            Assert.AreEqual("+core", cor.CheckCoreCommand);
            Assert.AreEqual("+bay ship", cor.CheckBayCommand);
            Assert.AreEqual("+tv", cor.CheckTvCommand);
        }

        [Test]
        public void ScalableSiteAddressGridAdvisor_ReportsBlocksPocketsFields256To512AndInstrumentReach()
        {
            var adr = TacSimEconomyParsers.BuildScalableSiteAddressGridRulesAdvisor(BuildWaveVATradeFixture());
            Assert.AreEqual("scalable_site_address_grid_rules_ready", adr.Status);
            Assert.AreEqual(4, adr.BlocksPerSide);
            Assert.AreEqual(4, adr.CellsPerPocket);
            Assert.AreEqual(32, adr.CellsPerField);
            Assert.AreEqual(256, adr.ShippedSiteSideCells);
            Assert.AreEqual(512, adr.WidestSiteSideCells);
            Assert.AreEqual(48, adr.ScanReachCells);
            Assert.AreEqual(16, adr.SoundingReachCells);
            Assert.AreEqual(8, adr.QuietSoundingReachCells);
            Assert.AreEqual(3, adr.Rules.Count);
            Assert.AreEqual("+chart/ground", adr.CheckGroundChartCommand);
            Assert.AreEqual("+survey", adr.CheckSurveyCommand);
            Assert.AreEqual("+tv", adr.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVAButtonsAndResetsState()
        {
            var root = new GameObject("WaveVARoot");
            try
            {
                var trade = BuildWaveVATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFiniteCoreFittingFamiliesRules);
                Assert.AreEqual("finite_core_fitting_families_rules_ready", panels.LatestFiniteCoreFittingFamiliesRules.Status);
                Assert.IsNotNull(panels.LatestScalableSiteAddressGridRules);
                Assert.AreEqual("scalable_site_address_grid_rules_ready", panels.LatestScalableSiteAddressGridRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_rep_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_rep_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_rep_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sit_adr_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sit_adr_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sit_adr_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+bay ship",
                        "+tv",
                        "+chart/ground",
                        "+survey",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFiniteCoreFittingFamiliesRules);
                Assert.IsNull(panels.LatestScalableSiteAddressGridRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
