using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VC (PR 190 MILESTONE): 60 Hz 6-DOF Docking Gates + Unified Sky Seam.
    /// </summary>
    public sealed class TacSimWaveVCSixDofDockingGatesAndUnifiedSkySeamTests
    {
        private static TacSimTradeAndShipState BuildWaveVCTradeFixture(string venue = "ceres")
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
        public void SixDofDockingGatesAdvisor_ReportsSixtyHzTapeEntryEnvelopeFiveGatesAndBounceDamage()
        {
            var dck = TacSimEconomyParsers.BuildSixDofDockingGatesRulesAdvisor(BuildWaveVCTradeFixture());
            Assert.AreEqual("six_dof_docking_gates_rules_ready", dck.Status);
            Assert.AreEqual(60, dck.DockingFps);
            Assert.AreEqual(3600, dck.MaxDockingTapeFrames);
            Assert.AreEqual(500, dck.MaxInitRangeMeters);
            Assert.AreEqual(15000, dck.MaxInitRelSpeedMmps);
            Assert.AreEqual(5, dck.AlignmentGatesCount);
            Assert.AreEqual(15, dck.CollarScrapeFrontArmorDamage);
            Assert.AreEqual(12, dck.PulsesPerKgPropellantBatch);
            Assert.AreEqual(3, dck.Rules.Count);
            Assert.AreEqual("+ship", dck.CheckShipCommand);
            Assert.AreEqual("+salvage", dck.CheckSalvageCommand);
            Assert.AreEqual("+bay ship", dck.CheckBayCommand);
        }

        [Test]
        public void UnifiedSkySeamAdvisor_ReportsTwoModelsLightLagSpeedVelocityWindowAndThreeOuterKinds()
        {
            var sky = TacSimEconomyParsers.BuildUnifiedSkySeamRulesAdvisor(BuildWaveVCTradeFixture());
            Assert.AreEqual("unified_sky_seam_rules_ready", sky.Status);
            Assert.AreEqual(2, sky.SkyModelsCount);
            Assert.AreEqual(299792458, sky.LightSpeedMetersPerSec);
            Assert.AreEqual(60, sky.VelocityHalfWindowSeconds);
            Assert.AreEqual(3, sky.OuterBodyKindsCount);
            Assert.AreEqual(1000, sky.RealMotionRatePermille);
            Assert.AreEqual(3, sky.Rules.Count);
            Assert.AreEqual("+chart", sky.CheckChartCommand);
            Assert.AreEqual("+ship", sky.CheckShipCommand);
            Assert.AreEqual("+survey", sky.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVCButtonsAndResetsState()
        {
            var root = new GameObject("WaveVCRoot");
            try
            {
                var trade = BuildWaveVCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSixDofDockingGatesRules);
                Assert.AreEqual("six_dof_docking_gates_rules_ready", panels.LatestSixDofDockingGatesRules.Status);
                Assert.IsNotNull(panels.LatestUnifiedSkySeamRules);
                Assert.AreEqual("unified_sky_seam_rules_ready", panels.LatestUnifiedSkySeamRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dck_6df_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dck_6df_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dck_6df_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sky_sem_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sky_sem_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sky_sem_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+salvage",
                        "+bay ship",
                        "+chart",
                        "+ship",
                        "+survey",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSixDofDockingGatesRules);
                Assert.IsNull(panels.LatestUnifiedSkySeamRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
