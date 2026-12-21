using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VL (PR 199): Trial-Only Physical Meter + sky.chart Grid Panel.
    /// </summary>
    public sealed class TacSimWaveVLTrialPhysicalMeterAndSkyChartPanelTests
    {
        private static TacSimTradeAndShipState BuildWaveVLTradeFixture(string venue = "ceres")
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
        public void TrialPhysicalMeterAdvisor_ReportsUnitRangePendingCapRomCapThinkKindsAndWitness()
        {
            var phy = TacSimEconomyParsers.BuildTrialPhysicalMeterRulesAdvisor(BuildWaveVLTradeFixture());
            Assert.AreEqual("trial_physical_meter_rules_ready", phy.Status);
            Assert.AreEqual(1, phy.MinMeteredUnits);
            Assert.AreEqual(2, phy.MaxMeteredUnits);
            Assert.AreEqual(64, phy.MaxPendingPerUnit);
            Assert.AreEqual(131072, phy.RomBindingCapBytes);
            Assert.AreEqual(3, phy.TrackedThinkKindsCount);
            Assert.IsTrue(phy.RefusesCoreClassZeroAndDirtyInitialState);
            Assert.IsTrue(phy.WitnessNeverSubstitutesForTestedCoverage);
            Assert.AreEqual(3, phy.Rules.Count);
            Assert.AreEqual("+minds", phy.CheckMindsCommand);
            Assert.AreEqual("+core", phy.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", phy.CheckSortiePlansCommand);
        }

        [Test]
        public void SkyChartPanelAdvisor_ReportsGridDimensionsLogKneeBodyGlyphsAndPulledRateLimit()
        {
            var sky = TacSimEconomyParsers.BuildSkyChartPanelRulesAdvisor(BuildWaveVLTradeFixture());
            Assert.AreEqual("sky_chart_panel_rules_ready", sky.Status);
            Assert.AreEqual(1, sky.SchemaVersion);
            Assert.AreEqual(60, sky.GridWidth);
            Assert.AreEqual(28, sky.GridHeight);
            Assert.AreEqual(5, sky.OrbitDotStepDeg);
            Assert.AreEqual(16, sky.NamedBodyGlyphsCount);
            Assert.AreEqual(3, sky.RadialKneeTenthsAu);
            Assert.IsTrue(sky.PulledNeverPushedWithPerActorRateLimit);
            Assert.IsTrue(sky.ViewerVantageDrawnLastOverNeighbors);
            Assert.AreEqual(3, sky.Rules.Count);
            Assert.AreEqual("+chart", sky.CheckChartCommand);
            Assert.AreEqual("+ship", sky.CheckShipCommand);
            Assert.AreEqual("+market", sky.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVLButtonsAndResetsState()
        {
            var root = new GameObject("WaveVLRoot");
            try
            {
                var trade = BuildWaveVLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTrialPhysicalMeterRules);
                Assert.AreEqual("trial_physical_meter_rules_ready", panels.LatestTrialPhysicalMeterRules.Status);
                Assert.IsNotNull(panels.LatestSkyChartPanelRules);
                Assert.AreEqual("sky_chart_panel_rules_ready", panels.LatestSkyChartPanelRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("phy_mtr_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("phy_mtr_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("phy_mtr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sky_cht_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sky_cht_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sky_cht_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+chart",
                        "+ship",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTrialPhysicalMeterRules);
                Assert.IsNull(panels.LatestSkyChartPanelRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
