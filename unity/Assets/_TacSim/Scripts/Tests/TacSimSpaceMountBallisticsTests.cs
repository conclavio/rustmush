using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSpaceMountBallisticsTests
    {
        [Test]
        public void SpaceMountBallistics_FlagsLaserFloorAndRangeAndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1 },
                ""entries"": {
                    ""turret_laser"": {
                        ""kind"": ""space_mount"",
                        ""def"": {
                            ""label"": ""Dual-mode turret laser"",
                            ""family"": {
                                ""laser"": {
                                    ""base_damage"": 30,
                                    ""falloff_half_m"": 25000,
                                    ""max_range_m"": 100000,
                                    ""defence_range_m"": 120000,
                                    ""heat_per_shot_permille"": 140,
                                    ""modes"": { ""offence"": { ""cycle_ms"": 2000 }, ""defence"": { ""cycle_ms"": 4000 } }
                                }
                            }
                        }
                    }
                }
            }");

            var rep = TacSimSpaceMountBallisticsModel.Analyze(doc["entries"]["turret_laser"]["def"]);
            Assert.That(rep.FamilyKind, Is.EqualTo("laser"));
            Assert.That(rep.Findings.Exists(f => f.Code == "DEFENSE_EXCEEDS_MAX_RANGE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "LASER_CYCLE_UNDER_FLOOR"), Is.True);

            var fixedDoc = TacSimSpaceMountBallisticsModel.NormalizeBounds(doc, "turret_laser", out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(2));
            var after = TacSimSpaceMountBallisticsModel.Analyze(fixedDoc["entries"]["turret_laser"]["def"]);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
            Assert.That(after.SustainedDpm, Is.EqualTo(360));
        }

        [Test]
        public void SpaceMountBallistics_ComputesPointDefenseInterceptWindow()
        {
            var pdDef = JsonNode.Parse(@"{
                ""label"": ""Point-defense rotary"",
                ""family"": { ""point_defence"": { ""envelope_m"": 4000, ""burst_rounds"": 50, ""cycle_ms"": 500, ""damage_per_burst"": 50 } }
            }");
            var rep = TacSimSpaceMountBallisticsModel.Analyze(pdDef);
            Assert.That(rep.BurstsToKillTorpedo, Is.EqualTo(2));
            Assert.That(rep.KillTimeS, Is.EqualTo(1.0));
            Assert.That(rep.MaxInterceptSpeedMps, Is.EqualTo(4000));
        }

        [Test]
        public void SpaceMountBallistics_RepairsTubesAndSpinalFloorsAndDeduplicatesProbes()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1 },
                ""entries"": {
                    ""fast_tubes"": { ""kind"": ""space_mount"", ""def"": { ""label"": ""Fast Tubes"", ""family"": { ""tubes"": { ""salvo"": 0, ""reload_ms"": 1500, ""accel_mps2"": 200, ""dv_mps"": 2000, ""warhead_damage"": 0 } } } },
                    ""slow_spinal"": { ""kind"": ""space_mount"", ""def"": { ""label"": ""Slow Spinal"", ""family"": { ""spinal"": { ""muzzle_mps"": 2500, ""max_range_m"": 100000, ""round_damage"": 0, ""heat_per_shot_permille"": 200, ""cycle_ms"": 2000 } } } }
                }
            }");
            var spinalRep = TacSimSpaceMountBallisticsModel.Analyze(doc["entries"]["slow_spinal"]["def"]);
            Assert.AreEqual(2, spinalRep.Envelope.Count);

            var fixedTubes = TacSimSpaceMountBallisticsModel.NormalizeBounds(doc, "fast_tubes", out int tFixes);
            Assert.AreEqual(4, tFixes);
            Assert.AreEqual(0, TacSimSpaceMountBallisticsModel.Analyze(fixedTubes["entries"]["fast_tubes"]["def"]).Findings.Count);

            var fixedSpinal = TacSimSpaceMountBallisticsModel.NormalizeBounds(fixedTubes, "slow_spinal", out int sFixes);
            Assert.AreEqual(3, sFixes);
            Assert.AreEqual(0, TacSimSpaceMountBallisticsModel.Analyze(fixedSpinal["entries"]["slow_spinal"]["def"]).Findings.Count);
        }

        [Test]
        public void SpaceMountBallistics_RepairsCorruptNonNumericFieldsAndPreservesHealthyDoc()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1 },
                ""entries"": {
                    ""bad_pd"": {
                        ""kind"": ""space_mount"",
                        ""def"": {
                            ""label"": ""Corrupt PD"",
                            ""family"": {
                                ""point_defence"": {
                                    ""envelope_m"": ""bad"",
                                    ""damage_per_burst"": ""bad"",
                                    ""cycle_ms"": ""bad""
                                }
                            }
                        }
                    }
                }
            }");

            var repaired = TacSimSpaceMountBallisticsModel.NormalizeBounds(doc, "bad_pd", out int fixes);
            Assert.AreEqual(3, fixes);
            var noop = TacSimSpaceMountBallisticsModel.NormalizeBounds(repaired, "bad_pd", out int noopFixes);
            Assert.AreEqual(0, noopFixes);
            Assert.AreSame(repaired, noop);
        }

        [Test]
        public void SpaceMountPackReadinessAndFourStageHealerWireThroughComponentStudioView()
        {
            var emptyPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {}
            }");
            var emptyBefore = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(emptyPack);
            Assert.AreEqual(0, emptyBefore.MountCount);
            Assert.AreEqual(0, emptyBefore.ReadinessScore);
            Assert.AreEqual("F", emptyBefore.Grade);
            Assert.AreEqual(4, emptyBefore.MissingFamilies.Count);

            var synthHeal = TacSimSpaceMountBallisticsModel.HealPack(emptyPack);
            Assert.IsTrue(synthHeal.Changed);
            Assert.AreEqual(4, synthHeal.SynthesizedFamilyMounts);
            Assert.AreEqual(100, synthHeal.ScoreAfter);
            Assert.AreEqual("A", synthHeal.GradeAfter);
            Assert.IsFalse(TacSimSpaceMountBallisticsModel.HealPack(synthHeal.Doc).Changed);

            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.space_mount.hot_laser"": {
                        ""kind"": ""space_mount"",
                        ""def"": {
                            ""label"": ""Hot Laser"",
                            ""family"": {
                                ""laser"": {
                                    ""base_damage"": 30,
                                    ""falloff_half_m"": 25000,
                                    ""max_range_m"": 100000,
                                    ""defence_range_m"": 45000,
                                    ""heat_per_shot_permille"": 300,
                                    ""modes"": { ""offence"": { ""cycle_ms"": 5000 }, ""defence"": { ""cycle_ms"": 4000 } }
                                }
                            }
                        }
                    }
                }
            }");

            var parent = new GameObject("SpaceMountViewTest");
            JsonNode committed = null;
            var view = new TacSimComponentStudioView(parent.transform, null, (next, _) => committed = next);
            view.Refresh(doc, "tacsim.space_mount.hot_laser", new ContentStudioCatalog());

            Assert.IsNotNull(view.LastSpaceMountPackReadiness);
            Assert.AreEqual(76, view.LastSpaceMountPackReadiness.ReadinessScore);
            Assert.AreEqual("C", view.LastSpaceMountPackReadiness.Grade);
            StringAssert.Contains("Ordnance Readiness: Grade C", view.TelemetryText);

            var heal = view.TriggerHealSpaceMountPack();
            Assert.IsNotNull(heal);
            Assert.IsTrue(heal.Changed);
            Assert.AreEqual(1, heal.ClampedThermalLasers);
            Assert.AreEqual(3, heal.SynthesizedFamilyMounts);
            Assert.IsNotNull(committed);

            view.Refresh(committed, "tacsim.space_mount.hot_laser", new ContentStudioCatalog());
            Assert.AreEqual(100, view.LastSpaceMountPackReadiness.ReadinessScore);
            Assert.IsTrue(view.LastSpaceMountPackReadiness.ReadyForRelease);
            Assert.AreEqual(100, view.LastSpaceMountPackReadiness.FamilyCoveragePct);
        }
    }
}
