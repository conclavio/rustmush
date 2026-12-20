using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QM: Spacecraft Hull & Landing-Gravity Capability Matrix + Ground Ammunition Damage & Shots-to-Kill Matrix.
    /// </summary>
    public sealed class TacSimWaveQMSpacecraftGravityAndAmmoKillTests
    {
        private static TacSimTradeAndShipState BuildWaveQMTradeFixture(string hullClass = "dray_p")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""{hullClass}"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SpacecraftHullComparisonMatrix_ModelsLandingGravityCeilingsAcrossAllEightBodies()
        {
            var ships = TacSimEconomyParsers.BuildSpacecraftHullComparisonMatrix(BuildWaveQMTradeFixture("dray_p"));
            Assert.AreEqual("dray_p", ships.ActiveHullClass);
            Assert.AreEqual(4, ships.Hulls.Count);
            Assert.AreEqual(8, ships.Bodies.Count);
            Assert.AreEqual(121, ships.CorvetteMarsHeadroomMg);
            Assert.AreEqual(300000, ships.HalcyonRelayRangeKm);

            var drayP = ships.Hulls.Find(h => h.HullId == "dray_p");
            Assert.IsNotNull(drayP);
            Assert.IsTrue(drayP.AcceptsOreHold);
            Assert.AreEqual(50, drayP.LandingAccelMg);
            Assert.AreEqual(5, drayP.LandableBodyCount);
            Assert.IsFalse(drayP.CanLandMarsIsidis);

            var corvette = ships.Hulls.Find(h => h.HullId == "corvette");
            Assert.IsNotNull(corvette);
            Assert.AreEqual(3000, corvette.FlipAccelMg);
            Assert.AreEqual(500, corvette.LandingAccelMg);
            Assert.AreEqual(8, corvette.LandableBodyCount);
            Assert.IsTrue(corvette.CanLandMarsIsidis);

            var halcyon = ships.Hulls.Find(h => h.HullId == "halcyon");
            Assert.IsNotNull(halcyon);
            Assert.AreEqual(1800, halcyon.TankMassTonnes);
            Assert.AreEqual(1200, halcyon.ProvisionsDays);
            Assert.AreEqual(40, halcyon.BayMassTonnes);
            Assert.IsTrue(halcyon.HasMobileRelaySocket);

            Assert.AreEqual("+ship", ships.CheckShipCommand);
            Assert.AreEqual("+yard/quote corvette", ships.QuoteCorvetteCommand);
            Assert.AreEqual("+chart", ships.CheckChartCommand);
        }

        [Test]
        public void GroundAmmoKillMatrix_ComputesExactShotsToKillAndBeamArmorRule()
        {
            var ammo = TacSimEconomyParsers.BuildGroundAmmoKillMatrix(BuildWaveQMTradeFixture("dray_p"));
            Assert.AreEqual(5, ammo.Rows.Count);
            Assert.AreEqual(20, ammo.LaserArmorEfficiencyPct);

            var he105 = ammo.Rows.Find(r => r.AmmoId == "he_105");
            Assert.IsNotNull(he105);
            Assert.AreEqual(120, he105.RawDamage);
            Assert.AreEqual(4, he105.HitsToBreachLineTankFront400);
            Assert.AreEqual(5, he105.HitsToKillLineTankFront600);
            Assert.AreEqual(1, he105.HitsToKillDrone60_60);

            var missile = ammo.Rows.Find(r => r.AmmoId == "missile_round");
            Assert.IsNotNull(missile);
            Assert.AreEqual(350, missile.RawDamage);
            Assert.AreEqual(2, missile.HitsToKillLineTankFront600);
            Assert.AreEqual(2, missile.HitsToBreachHeavyFront700);

            var laser = ammo.Rows.Find(r => r.AmmoId == "laser_charge");
            Assert.IsNotNull(laser);
            Assert.AreEqual(24, laser.ArmorDamagePerHit);
            Assert.AreEqual(120, laser.InternalDamagePerHit);
            Assert.AreEqual(17, laser.HitsToBreachLineTankFront400);
            Assert.AreEqual(3, laser.HitsToKillDrone60_60);

            Assert.AreEqual("+bay ship", ammo.CheckBayCommand);
            Assert.AreEqual("+works/quote he_105", ammo.QuoteHe105Command);
            Assert.AreEqual("+works/quote missile", ammo.QuoteMissileCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQMButtonsAndResetsState()
        {
            var root = new GameObject("WaveQMRoot");
            try
            {
                var trade = BuildWaveQMTradeFixture("dray_p");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpacecraftHullComparison);
                Assert.AreEqual("hull_comparison_ready", panels.LatestSpacecraftHullComparison.Status);
                Assert.IsNotNull(panels.LatestGroundAmmoKill);
                Assert.AreEqual("ammo_kill_matrix_ready", panels.LatestGroundAmmoKill.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_hull_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_hull_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_hull_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ammo_kill_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ammo_kill_105", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ammo_kill_missile", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+yard/quote corvette",
                        "+chart",
                        "+bay ship",
                        "+works/quote he_105",
                        "+works/quote missile"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpacecraftHullComparison);
                Assert.IsNull(panels.LatestGroundAmmoKill);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
