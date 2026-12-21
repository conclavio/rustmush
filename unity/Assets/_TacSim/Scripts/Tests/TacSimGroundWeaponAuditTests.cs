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

        [Test]
        public void SaturatedMaxRangeBandsSeparateStrictlyInvalidDeliveryAndMissingAmmoRepairCleanly()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.sat_gun"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.weapon.sat_gun"": {
                        ""kind"": ""weapon"",
                        ""def"": {
                            ""label"": ""Saturated Plasma"",
                            ""delivery"": ""plasma"",
                            ""bands"": [
                                { ""max_range_cm"": 10000000, ""dispersion_mrad"": 4 },
                                { ""max_range_cm"": 10000000, ""dispersion_mrad"": 6 },
                                { ""max_range_cm"": 12000000, ""dispersion_mrad"": 8 }
                            ],
                            ""cycle_ms"": 10000,
                            ""ammunition"": """",
                            ""burst_rounds"": 1,
                            ""muzzle_speed_cms"": 100000,
                            ""heat_per_shot"": 0
                        }
                    }
                }
            }");

            var before = TacSimGroundWeaponAuditModel.Analyze(doc["entries"]["tacsim.weapon.sat_gun"]["def"]);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "INVALID_DELIVERY_KIND"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "MISSING_AMMUNITION_ID"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "BANDS_NOT_ASCENDING"));

            var repaired = TacSimGroundWeaponAuditModel.NormalizeBounds(doc, "tacsim.weapon.sat_gun", out int fixedCount);
            Assert.AreEqual(3, fixedCount);
            var def = repaired["entries"]["tacsim.weapon.sat_gun"]["def"];
            var after = TacSimGroundWeaponAuditModel.Analyze(def);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual("direct", def.Str("delivery", string.Empty));
            Assert.AreEqual("tacsim.ammunition.he_105", def.Str("ammunition", string.Empty));
            var bands = def["bands"].AsArray();
            long r0 = bands[0].Long("max_range_cm", 0L);
            long r1 = bands[1].Long("max_range_cm", 0L);
            long r2 = bands[2].Long("max_range_cm", 0L);
            Assert.IsTrue(r0 < r1 && r1 < r2 && r2 <= TacSimGroundWeaponAuditModel.MaxRangeCm);
        }

        [Test]
        public void CorruptNonNumericBeamMuzzleAndHeatAreFlaggedAndRepaired()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.corrupt_gun"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.weapon.corrupt_gun"": {
                        ""kind"": ""weapon"",
                        ""def"": {
                            ""label"": ""Corrupt Beam"",
                            ""delivery"": ""beam"",
                            ""bands"": [{ ""max_range_cm"": 120000, ""dispersion_mrad"": 3 }],
                            ""cycle_ms"": 5000,
                            ""ammunition"": ""tacsim.ammunition.laser_charge"",
                            ""burst_rounds"": 1,
                            ""muzzle_speed_cms"": ""bad"",
                            ""heat_per_shot"": ""bad""
                        }
                    }
                }
            }");
            var before = TacSimGroundWeaponAuditModel.Analyze(doc["entries"]["tacsim.weapon.corrupt_gun"]["def"]);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "BEAM_NONZERO_MUZZLE"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "EXCESSIVE_HEAT_PER_SHOT"));

            var repaired = TacSimGroundWeaponAuditModel.NormalizeBounds(doc, "tacsim.weapon.corrupt_gun", out int fixedCount);
            Assert.AreEqual(2, fixedCount);
            var after = TacSimGroundWeaponAuditModel.Analyze(repaired["entries"]["tacsim.weapon.corrupt_gun"]["def"]);
            Assert.AreEqual(0, after.ErrorCount);
        }

        [Test]
        public void ComponentStudioView_GroundWeaponArsenalReadinessAndHealer_WorksEndToEnd()
        {
            var rootGo = new UnityEngine.GameObject("GroundWeaponArsenalViewTestRoot");
            try
            {
                JsonNode committed = null;
                string statusMsg = null;
                var view = new TacSimComponentStudioView(rootGo.transform, null, (doc, msg) =>
                {
                    committed = doc;
                    statusMsg = msg;
                });

                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.arsenal_unity"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""tacsim.weapon.hot_laser"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""Overcharged Laser"", ""delivery"": ""beam"",
                                ""bands"": [{ ""max_range_cm"": 120000, ""dispersion_mrad"": 2 }],
                                ""cycle_ms"": 2500, ""ammunition"": ""tacsim.ammunition.ghost"",
                                ""burst_rounds"": 2, ""muzzle_speed_cms"": 50000, ""heat_per_shot"": 45
                            }
                        }
                    }
                }");

                view.Refresh(doc, "tacsim.weapon.hot_laser", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastGroundWeaponPackReadiness);
                Assert.IsTrue(view.LastGroundWeaponPackReadiness.IsWeaponPack);
                Assert.AreEqual(52, view.LastGroundWeaponPackReadiness.ReadinessScore);
                Assert.AreEqual("D", view.LastGroundWeaponPackReadiness.Grade);

                var res = view.TriggerHealGroundWeaponArsenal();
                Assert.IsNotNull(res);
                Assert.IsTrue(res.Changed);
                Assert.AreEqual(1, res.OverheatClamped);
                Assert.AreEqual(1, res.AmmoRefsRepaired);
                Assert.AreEqual(1, res.AmmoRequiresAdded.Count);
                Assert.IsNotNull(committed);
                StringAssert.Contains("Grade A", statusMsg);

                view.Refresh(committed, "tacsim.weapon.hot_laser", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastGroundWeaponPackReadiness.ReadinessScore);
                Assert.AreEqual("A", view.LastGroundWeaponPackReadiness.Grade);
                Assert.IsTrue(view.LastGroundWeaponPackReadiness.ReadyForRelease);
                Assert.IsNotNull(view.LastCatalogWeaponArsenal);
                Assert.AreEqual(1, view.LastCatalogWeaponArsenal.TotalWeapons);
                Assert.AreEqual(1, view.LastCatalogWeaponArsenal.BeamCount);
                Assert.IsFalse(view.TriggerHealGroundWeaponArsenal().Changed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void AuditCatalogWeaponArsenal_ReportsEmptyWhenNoWeaponPacks()
        {
            var empty = TacSimGroundWeaponAuditModel.AuditCatalogWeaponArsenal(new[]
            {
                new TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput
                {
                    PackId = "other.json",
                    Doc = JsonNode.Parse(@"{""manifest"":{""id"":""x""},""entries"":{}}"),
                },
            });
            Assert.AreEqual(0, empty.TotalWeapons);
            Assert.AreEqual(0, empty.ArsenalScore);
            Assert.AreEqual("F", empty.Grade);
            Assert.AreEqual(1, empty.ErrorCount);
            Assert.AreEqual("EMPTY_WEAPON_ARSENAL", empty.Findings[0].Code);
        }
    }
}
