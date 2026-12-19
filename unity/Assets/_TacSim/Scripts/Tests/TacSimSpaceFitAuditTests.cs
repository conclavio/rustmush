using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimSpaceFitAuditTests
    {
        [Test]
        public void SpaceFitAuditEvaluatesScreenBalancesRcsAndFlipsLaserPosture()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.space_fit.dray"": {
                        ""kind"": ""space_fit"",
                        ""def"": {
                            ""label"": ""Dray"",
                            ""unit"": ""tacsim.unit.dray"",
                            ""decoys"": 4,
                            ""rcs"": {
                                ""trans_dv_mmps_per_frame"": 40,
                                ""attitude_rate_mdeg_s_per_frame"": 200,
                                ""roll_rate_mdeg_s_per_frame"": 240,
                                ""damp_trans_mmps_per_frame"": 4,
                                ""damp_attitude_mdeg_s_per_frame"": 20,
                                ""damp_roll_mdeg_s_per_frame"": 120
                            },
                            ""mounts"": [
                                { ""id"": ""laser_1"", ""mount"": ""tacsim.space_mount.turret_laser"", ""mode"": ""offence"" },
                                { ""id"": ""pdc_1"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 },
                                { ""id"": ""pdc_2"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 }
                            ]
                        }
                    }
                }
            }");

            var rep = TacSimSpaceFitAuditModel.Analyze(doc["entries"]["tacsim.space_fit.dray"]["def"]);
            Assert.AreEqual("hauler", rep.ScreenRating);
            Assert.AreEqual(1.0, rep.ScreenCapacity, 0.01);
            Assert.IsFalse(rep.RcsBalanced);

            var balanced = TacSimSpaceFitAuditModel.BalanceRcsDamping(doc, "tacsim.space_fit.dray");
            var flipped = TacSimSpaceFitAuditModel.FlipDualModeLaserPosture(balanced, "tacsim.space_fit.dray", "defence");
            var clean = TacSimSpaceFitAuditModel.Analyze(flipped["entries"]["tacsim.space_fit.dray"]["def"]);
            Assert.IsTrue(clean.RcsBalanced);
            Assert.AreEqual(50, clean.TransDampPct);
            Assert.AreEqual("warship", clean.ScreenRating);
            Assert.AreEqual(2.0, clean.ScreenCapacity, 0.01);
            Assert.AreEqual(100, clean.ReadinessScore);
        }
    }
}
