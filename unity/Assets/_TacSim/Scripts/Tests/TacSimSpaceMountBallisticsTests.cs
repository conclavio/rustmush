using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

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
    }
}
