using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UW (PR 184): Six Polities Region Control &amp; Terms + Mount-Stable Refit Families.
    /// </summary>
    public sealed class TacSimWaveUWPolityRegionsTermsAndMountStableRefitTests
    {
        private static TacSimTradeAndShipState BuildWaveUWTradeFixture(string venue = "ceres")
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
        public void PolityRegionsTermsAdvisor_ReportsSixPolitiesSixtyFourRegionsFourHoldsAndTermsBounds()
        {
            var pol = TacSimEconomyParsers.BuildPolityRegionsTermsRulesAdvisor(BuildWaveUWTradeFixture());
            Assert.AreEqual("polity_regions_terms_rules_ready", pol.Status);
            Assert.AreEqual(6, pol.PolitiesCount);
            Assert.AreEqual(64, pol.MaxRegionRows);
            Assert.AreEqual(32, pol.MaxPlacesPerRegion);
            Assert.AreEqual(16, pol.MaxHoldsPerRegion);
            Assert.AreEqual(4, pol.HoldKindsCount);
            Assert.AreEqual(1000, pol.MaxTermsPermille);
            Assert.AreEqual(1000000, pol.MaxTermsMajorCredits);
            Assert.AreEqual(3, pol.Rules.Count);
            Assert.AreEqual("+chart", pol.CheckChartCommand);
            Assert.AreEqual("+market", pol.CheckMarketCommand);
            Assert.AreEqual("+coop", pol.CheckCoopCommand);
        }

        [Test]
        public void MountStableRefitFamilyAdvisor_ReportsSingleSwapDynamicCopyAndTwoHeatDerivedCells()
        {
            var rft = TacSimEconomyParsers.BuildMountStableRefitFamilyRulesAdvisor(BuildWaveUWTradeFixture());
            Assert.AreEqual("mount_stable_refit_family_rules_ready", rft.Status);
            Assert.AreEqual(1, rft.MaxRemovedComponentsPerRefit);
            Assert.AreEqual(1, rft.MaxInstalledComponentsPerRefit);
            Assert.AreEqual(2, rft.DerivedSectionCellsCount);
            Assert.IsTrue(rft.DiscoversFamilyDynamicallyOnCopy);
            Assert.IsTrue(rft.MountStableNotIdStable);
            Assert.AreEqual(3, rft.Rules.Count);
            Assert.AreEqual("+bay ship", rft.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", rft.CheckBayQuoteCommand);
            Assert.AreEqual("+yard", rft.CheckYardCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUWButtonsAndResetsState()
        {
            var root = new GameObject("WaveUWRoot");
            try
            {
                var trade = BuildWaveUWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPolityRegionsTermsRules);
                Assert.AreEqual("polity_regions_terms_rules_ready", panels.LatestPolityRegionsTermsRules.Status);
                Assert.IsNotNull(panels.LatestMountStableRefitFamilyRules);
                Assert.AreEqual("mount_stable_refit_family_rules_ready", panels.LatestMountStableRefitFamilyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pol_reg_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pol_reg_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pol_reg_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rft_fam_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rft_fam_bay_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rft_fam_yard", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+market",
                        "+coop",
                        "+bay ship",
                        "+bay/quote ship",
                        "+yard",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPolityRegionsTermsRules);
                Assert.IsNull(panels.LatestMountStableRefitFamilyRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
