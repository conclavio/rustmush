using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSpaceMountBallisticsTests
    {
        [Test]
        public void SpaceMountBallistics_FlagsLaserFloorAndRange()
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
        public void SpaceMountBallistics_DeduplicatesProbes()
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
        }

        [Test]
        public void SpaceMountPackReadinessShowsInComponentStudioView()
        {
            var emptyPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {}
            }");
            var emptyBefore = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(emptyPack);
            Assert.AreEqual(0, emptyBefore.MountCount);
            Assert.AreEqual(0, emptyBefore.ReadinessScore);
            Assert.AreEqual(4, emptyBefore.MissingFamilies.Count);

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
            var view = new TacSimComponentStudioView(parent.transform, null, (_, __) => { });
            view.Refresh(doc, "tacsim.space_mount.hot_laser", new ContentStudioCatalog());

            Assert.IsNotNull(view.LastSpaceMountPackReadiness);
            Assert.AreEqual(94, view.LastSpaceMountPackReadiness.ReadinessScore);
            StringAssert.Contains($"Ordnance advice score {view.LastSpaceMountPackReadiness.ReadinessScore}%", view.TelemetryText);
        }
    }
}
