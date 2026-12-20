using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VQ (PR 204): Ground Weapon Cycle &amp; Ballistic Bounds + Sensor Sight, Thermal Signature &amp; EW Hook Bounds.
    /// </summary>
    public sealed class TacSimWaveVQGroundWeaponAndSensorEwBoundsTests
    {
        private static TacSimTradeAndShipState BuildWaveVQTradeFixture(string venue = "ceres")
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
        public void GroundWeaponCycleBoundsAdvisor_ReportsFiveSecondFloorHundredKmCapAndDeliveries()
        {
            var wpn = TacSimEconomyParsers.BuildGroundWeaponCycleBoundsRulesAdvisor(BuildWaveVQTradeFixture());
            Assert.AreEqual("ground_weapon_cycle_bounds_rules_ready", wpn.Status);
            Assert.AreEqual(5000, wpn.CycleFloorMs);
            Assert.AreEqual(1000, wpn.AutomaticDefenseFloorMs);
            Assert.AreEqual(3600000, wpn.MaxCycleMs);
            Assert.AreEqual(10000000, wpn.MaxRangeCm);
            Assert.AreEqual(8, wpn.MaxRangeBands);
            Assert.AreEqual(10000, wpn.MaxDispersionMrad);
            Assert.AreEqual(1000, wpn.MaxBurstRounds);
            Assert.AreEqual(3000000000L, wpn.MaxMuzzleSpeedCms);
            Assert.AreEqual(100000, wpn.MaxHeatPerShot);
            Assert.AreEqual(2, wpn.DeliveryModesCount);
            Assert.IsTrue(wpn.AutomaticDefenseGroundMountsRefusedAtLoad);
            Assert.AreEqual(3, wpn.Rules.Count);
            Assert.AreEqual("+works", wpn.CheckWorksCommand);
            Assert.AreEqual("+bay ship", wpn.CheckBayShipCommand);
            Assert.AreEqual("+sortie/plans", wpn.CheckSortiePlansCommand);
        }

        [Test]
        public void SensorEwSignatureBoundsAdvisor_ReportsCellsThermalStatesAttenuationAndHooks()
        {
            var sns = TacSimEconomyParsers.BuildSensorEwSignatureBoundsRulesAdvisor(BuildWaveVQTradeFixture());
            Assert.AreEqual("sensor_ew_signature_bounds_rules_ready", sns.Status);
            Assert.AreEqual(1024, sns.MaxRangeCells);
            Assert.AreEqual(600000, sns.MaxClassifyAfterMs);
            Assert.AreEqual(256, sns.MaxShareRangeCells);
            Assert.AreEqual(1000, sns.MaxSignaturePermille);
            Assert.AreEqual(256, sns.MaxJamRadiusCells);
            Assert.AreEqual(100, sns.MaxAttenuationCost);
            Assert.AreEqual(25, sns.ShippedJamPodAttenuationCost);
            Assert.AreEqual(3, sns.ThermalSignatureStatesCount);
            Assert.IsTrue(sns.JammingAndEmissionHooksRequiredPresentAtDecode);
            Assert.AreEqual(3, sns.Rules.Count);
            Assert.AreEqual("+sortie/plans", sns.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", sns.CheckMindsCommand);
            Assert.AreEqual("+works", sns.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVQButtonsAndResetsState()
        {
            var root = new GameObject("WaveVQRoot");
            try
            {
                var trade = BuildWaveVQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestGroundWeaponCycleBoundsRules);
                Assert.AreEqual("ground_weapon_cycle_bounds_rules_ready", panels.LatestGroundWeaponCycleBoundsRules.Status);
                Assert.IsNotNull(panels.LatestSensorEwSignatureBoundsRules);
                Assert.AreEqual("sensor_ew_signature_bounds_rules_ready", panels.LatestSensorEwSignatureBoundsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_wpn_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_wpn_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_wpn_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_sns_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_sns_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_sns_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works",
                        "+bay ship",
                        "+sortie/plans",
                        "+sortie/plans",
                        "+minds",
                        "+works",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestGroundWeaponCycleBoundsRules);
                Assert.IsNull(panels.LatestSensorEwSignatureBoundsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
