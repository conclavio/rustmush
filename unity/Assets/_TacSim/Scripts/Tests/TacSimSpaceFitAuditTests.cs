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

        [Test]
        public void SpaceFitAuditFlagsBrokenModesEmptyMagazinesNonPositiveRcsAndHealsInOneClick()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.space_fit.corvette"": {
                        ""kind"": ""space_fit"",
                        ""def"": {
                            ""label"": ""Broken Corvette"",
                            ""unit"": ""tacsim.unit.corvette"",
                            ""decoys"": 0,
                            ""rcs"": {
                                ""trans_dv_mmps_per_frame"": 0,
                                ""attitude_rate_mdeg_s_per_frame"": 200,
                                ""roll_rate_mdeg_s_per_frame"": 240,
                                ""damp_trans_mmps_per_frame"": 0,
                                ""damp_attitude_mdeg_s_per_frame"": 10,
                                ""damp_roll_mdeg_s_per_frame"": 120,
                                ""kg_per_pulse_batch"": 0
                            },
                            ""mounts"": [
                                { ""id"": ""laser_1"", ""mount"": ""tacsim.space_mount.turret_laser"", ""modes"": [""defence""], ""mode"": ""offence"" },
                                { ""id"": ""laser_1"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 0 },
                                { ""id"": ""tubes_1"", ""mount"": ""tacsim.space_mount.twin_tubes"", ""magazine"": 0 },
                                { ""id"": ""spinal_1"", ""mount"": ""tacsim.space_mount.spinal_gun"", ""magazine"": 0 }
                            ]
                        }
                    }
                }
            }");

            var before = TacSimSpaceFitAuditModel.Analyze(doc["entries"]["tacsim.space_fit.corvette"]["def"]);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "DUPLICATE_MOUNT_ID"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "INVALID_LASER_MODE"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "EMPTY_WEAPON_MAGAZINE"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_RCS_RATE"));
            Assert.AreEqual(1, before.TorpedoTubes);
            Assert.AreEqual(1, before.SpinalGuns);

            var healed = TacSimSpaceFitAuditModel.RepairSpaceFit(doc, "tacsim.space_fit.corvette", out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 7);
            var after = TacSimSpaceFitAuditModel.Analyze(healed["entries"]["tacsim.space_fit.corvette"]["def"]);
            Assert.AreEqual(0, after.Findings.Count);
            Assert.AreEqual(100, after.ReadinessScore);
        }

        [Test]
        public void SpaceFitAuditSkipsSingleModeLasersOnPostureFlipAndFixesZeroRcsInBalance()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.space_fit.mixed"": {
                        ""kind"": ""space_fit"",
                        ""def"": {
                            ""label"": ""Mixed"",
                            ""decoys"": 4,
                            ""rcs"": { ""trans_dv_mmps_per_frame"": 0, ""attitude_rate_mdeg_s_per_frame"": 200, ""roll_rate_mdeg_s_per_frame"": 240, ""damp_trans_mmps_per_frame"": 0, ""damp_attitude_mdeg_s_per_frame"": 100, ""damp_roll_mdeg_s_per_frame"": 120 },
                            ""mounts"": [
                                { ""id"": ""off_only"", ""mount"": ""tacsim.space_mount.turret_laser"", ""modes"": [""offence""], ""mode"": ""offence"" },
                                { ""id"": ""dual_laser"", ""mount"": ""tacsim.space_mount.turret_laser"", ""modes"": [""offence"", ""defence""], ""mode"": ""offence"" },
                                { ""id"": ""pdc_1"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 },
                                { ""id"": ""pdc_2"", ""mount"": ""tacsim.space_mount.rotary_pd"", ""magazine"": 2000 }
                            ]
                        }
                    }
                }
            }");

            var balanced = TacSimSpaceFitAuditModel.BalanceRcsDamping(doc, "tacsim.space_fit.mixed");
            var flipped = TacSimSpaceFitAuditModel.FlipDualModeLaserPosture(balanced, "tacsim.space_fit.mixed", "defence");
            var def = flipped["entries"]["tacsim.space_fit.mixed"]["def"];
            Assert.AreEqual("offence", def["mounts"][0].Str("mode", string.Empty));
            Assert.AreEqual("defence", def["mounts"][1].Str("mode", string.Empty));
            var rep = TacSimSpaceFitAuditModel.Analyze(def);
            Assert.IsTrue(rep.RcsBalanced);
            Assert.AreEqual(0, rep.Findings.Count);
            Assert.AreEqual(100, rep.ReadinessScore);
        }
    }
}
