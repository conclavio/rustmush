using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QI: Sensor Concealment & ECM/ECCM Detection Range Calculator + Direct-Fire Ballistics Hit-Probability & Range-Band Calculator.
    /// </summary>
    public sealed class TacSimWaveQISensorEcmAndBallisticsTests
    {
        private static TacSimTradeAndShipState BuildWaveQITradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        [Test]
        public void SensorEcmConcealmentCalculator_ModelsVisualThermalAndEcmEccmBubbles()
        {
            var ew = TacSimEconomyParsers.BuildSensorEcmConcealmentCalculator(BuildWaveQITradeFixture());
            Assert.AreEqual(600, ew.VisualMaxRangeMeters);
            Assert.AreEqual(450, ew.ThermalMaxRangeMeters);
            Assert.AreEqual(60, ew.EcmRadiusMeters);
            Assert.AreEqual(25, ew.EcmAttenuationCost);
            Assert.AreEqual(150, ew.EcmSignaturePermille);
            Assert.AreEqual(75, ew.EccmSignatureRecoveryPermille);
            Assert.AreEqual(6, ew.TerrainRows.Count);

            var lightWoods = ew.TerrainRows.Find(r => r.TerrainClass == "woods_light");
            Assert.IsNotNull(lightWoods);
            Assert.AreEqual(390, lightWoods.VisualStoppedMeters);
            Assert.AreEqual(414, lightWoods.ThermalStoppedMeters);
            Assert.AreEqual(24, lightWoods.ThermalAdvantageMeters);

            var heavyWoods = ew.TerrainRows.Find(r => r.TerrainClass == "woods_heavy");
            Assert.IsNotNull(heavyWoods);
            Assert.AreEqual(300, heavyWoods.VisualStoppedMeters);
            Assert.AreEqual(396, heavyWoods.ThermalStoppedMeters);
            Assert.AreEqual(96, heavyWoods.ThermalAdvantageMeters);
            Assert.AreEqual(96, ew.HeavyWoodsThermalAdvantageMeters);

            var ecm1 = ew.EcmScenarios.Find(s => s.Id == "ecm_1");
            Assert.IsNotNull(ecm1);
            Assert.AreEqual(81, ecm1.VisualGroundStoppedMeters);
            Assert.AreEqual(15, ecm1.VisualAttenuationBudget);
            Assert.IsFalse(ecm1.SeesThroughLightWoods);

            var ecm1Eccm = ew.EcmScenarios.Find(s => s.Id == "ecm_1_eccm");
            Assert.IsNotNull(ecm1Eccm);
            Assert.AreEqual(225, ecm1Eccm.EffectiveSignaturePermille);
            Assert.AreEqual(121, ecm1Eccm.VisualGroundStoppedMeters);
            Assert.AreEqual(40, ecm1Eccm.VisualAttenuationBudget);
            Assert.IsTrue(ecm1Eccm.SeesThroughLightWoods);

            var ecm2 = ew.EcmScenarios.Find(s => s.Id == "ecm_2");
            Assert.IsNotNull(ecm2);
            Assert.AreEqual(22, ecm2.EffectiveSignaturePermille);
            Assert.AreEqual(11, ecm2.VisualGroundStoppedMeters);

            var ecm2Eccm = ew.EcmScenarios.Find(s => s.Id == "ecm_2_eccm");
            Assert.IsNotNull(ecm2Eccm);
            Assert.AreEqual(97, ecm2Eccm.EffectiveSignaturePermille);
            Assert.AreEqual(52, ecm2Eccm.VisualGroundStoppedMeters);

            Assert.AreEqual("+works/quote sight_thermal", ew.QuoteThermalSightCommand);
            Assert.AreEqual("+works/quote pod_eccm", ew.QuoteEccmPodCommand);
            Assert.AreEqual("+bay ship", ew.CheckBayCommand);
        }

        [Test]
        public void DirectFireBallisticsCalculator_InterpolatesStockHitCurveAndInvertedMissileBands()
        {
            Assert.AreEqual(391, TacSimEconomyParsers.EvaluateResolutionHitPermille(350, 1000, 3));
            Assert.AreEqual(66, TacSimEconomyParsers.EvaluateResolutionHitPermille(350, 2000, 6));

            var bal = TacSimEconomyParsers.BuildDirectFireBallisticsCalculator(BuildWaveQITradeFixture());
            Assert.AreEqual(5, bal.Rows.Count);
            Assert.AreEqual(10, bal.PMinPermille);
            Assert.AreEqual(950, bal.PMaxPermille);
            Assert.AreEqual(800, bal.TargetLateralWeight);

            var cannon = bal.Rows.Find(r => r.WeaponId == "cannon_105");
            Assert.IsNotNull(cannon);
            Assert.AreEqual(636, cannon.HitPermilleAt500m);
            Assert.AreEqual(391, cannon.HitPermilleAt1000m);
            Assert.AreEqual(66, cannon.HitPermilleAt2000m);

            var laser = bal.Rows.Find(r => r.WeaponId == "laser_mk1");
            Assert.IsNotNull(laser);
            Assert.AreEqual(537, laser.HitPermilleAt1000m);
            Assert.AreEqual(0, laser.FlightTimeSecAt1000mTenths);
            Assert.AreEqual(20, laser.HeatPerShot);

            var missile = bal.Rows.Find(r => r.WeaponId == "missile_lr");
            Assert.IsNotNull(missile);
            Assert.AreEqual(183, missile.HitPermilleAt500m);
            Assert.AreEqual(537, missile.HitPermilleAt1000m);
            Assert.AreEqual(300, missile.HitPermilleAt2000m);
            Assert.AreEqual(40, missile.FlightTimeSecAt1000mTenths);

            var mg = bal.Rows.Find(r => r.WeaponId == "mg_coax");
            Assert.IsNotNull(mg);
            Assert.AreEqual(300, mg.HitPermilleAt500m);
            Assert.AreEqual(0, mg.HitPermilleAt2000m);

            Assert.AreEqual("+bay ship", bal.CheckBayCommand);
            Assert.AreEqual("+works/quote mount_105", bal.QuoteCannonMountCommand);
            Assert.AreEqual("+works/quote rack_lr", bal.QuoteMissileRackCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQIButtonsAndResetsState()
        {
            var root = new GameObject("WaveQIRoot");
            try
            {
                var trade = BuildWaveQITradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSensorEcmConcealment);
                Assert.AreEqual("sensor_ew_matrix_ready", panels.LatestSensorEcmConcealment.Status);
                Assert.IsNotNull(panels.LatestDirectFireBallistics);
                Assert.AreEqual("ballistics_table_ready", panels.LatestDirectFireBallistics.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_ecm_thermal", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_ecm_filter", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_ecm_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ballistics_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ballistics_cannon", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ballistics_missile", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works/quote sight_thermal",
                        "+works/quote pod_eccm",
                        "+bay ship",
                        "+bay ship",
                        "+works/quote mount_105",
                        "+works/quote rack_lr"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSensorEcmConcealment);
                Assert.IsNull(panels.LatestDirectFireBallistics);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
