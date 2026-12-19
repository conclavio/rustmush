using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimGroundWeaponAuditTests
    {
        [Test]
        public void ShippedCannonAndLaserPassWithExactCadenceAndThermalMetrics()
        {
            var cannon = JsonNode.Parse(@"{
                ""label"": ""105 mm cannon"",
                ""delivery"": ""direct"",
                ""bands"": [
                    { ""max_range_cm"": 150000, ""dispersion_mrad"": 3 },
                    { ""max_range_cm"": 300000, ""dispersion_mrad"": 6 }
                ],
                ""cycle_ms"": 15000,
                ""ammunition"": ""tacsim.ammunition.he_105"",
                ""burst_rounds"": 1,
                ""muzzle_speed_cms"": 100000,
                ""heat_per_shot"": 0
            }");

            var cRep = TacSimGroundWeaponAuditModel.Analyze(cannon);
            Assert.AreEqual(0, cRep.ErrorCount);
            Assert.AreEqual(0, cRep.WarningCount);
            Assert.AreEqual(30.0, cRep.EngagedPulsesPerCycle, 0.01);
            Assert.AreEqual(6.0, cRep.SustainedFireMin ?? 0.0, 0.01);

            var laser = JsonNode.Parse(@"{
                ""label"": ""Mk1 pulse laser"",
                ""delivery"": ""beam"",
                ""bands"": [
                    { ""max_range_cm"": 120000, ""dispersion_mrad"": 2 },
                    { ""max_range_cm"": 240000, ""dispersion_mrad"": 5 }
                ],
                ""cycle_ms"": 5000,
                ""ammunition"": ""tacsim.ammunition.laser_charge"",
                ""burst_rounds"": 1,
                ""muzzle_speed_cms"": 0,
                ""heat_per_shot"": 20
            }");

            var lRep = TacSimGroundWeaponAuditModel.Analyze(laser);
            Assert.AreEqual(0, lRep.ErrorCount);
            Assert.AreEqual(3, lRep.ShotsToLockout);
            Assert.AreEqual(0.0, lRep.FlightTimeMaxS ?? -1.0, 0.01);
        }

        [Test]
        public void BrokenWeaponIsFlaggedNormalizedAndCycleFloorEnforcedAt5000Ms()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.bad_gun"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.weapon.bad_gun"": {
                        ""kind"": ""weapon"",
                        ""def"": {
                            ""label"": ""Broken Beam"",
                            ""delivery"": ""beam"",
                            ""bands"": [
                                { ""max_range_cm"": 240000, ""dispersion_mrad"": 0 },
                                { ""max_range_cm"": 120000, ""dispersion_mrad"": 5 }
                            ],
                            ""cycle_ms"": 1500,
                            ""ammunition"": ""tacsim.ammunition.laser_charge"",
                            ""burst_rounds"": 0,
                            ""muzzle_speed_cms"": 80000,
                            ""heat_per_shot"": 20,
                            ""automatic_defence"": true
                        }
                    }
                }
            }");

            var before = TacSimGroundWeaponAuditModel.Analyze(doc["entries"]["tacsim.weapon.bad_gun"]["def"]);
            Assert.GreaterOrEqual(before.ErrorCount, 5);

            var repaired = TacSimGroundWeaponAuditModel.NormalizeBounds(doc, "tacsim.weapon.bad_gun", out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 5);
            var after = TacSimGroundWeaponAuditModel.Analyze(repaired["entries"]["tacsim.weapon.bad_gun"]["def"]);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(5000L, after.CycleMs);
            Assert.AreEqual(0.0, after.MuzzleSpeedMps, 0.01);

            // Verify AdjustWeaponCycleMs clamps at 5000 ms (Doc 49 CC.2 floor)
            var reduced = TacSimComponentStudioModel.AdjustWeaponCycleMs(repaired, "tacsim.weapon.bad_gun", -4000L);
            Assert.AreEqual(5000L, reduced["entries"]["tacsim.weapon.bad_gun"]["def"].Long("cycle_ms", 0L));
        }
    }
}
