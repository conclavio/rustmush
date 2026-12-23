using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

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
                                { ""id"": ""laser_1"", ""mount"": ""tacsim.space_mount.turret_laser"", ""modes"": [""offence"", ""defence""], ""mode"": ""offence"" },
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
            // B-390: two rotaries of 2,000 rounds, each a burst of 50 every 0.5 s from its own magazine.
            Assert.AreEqual(20, rep.PdcBurstEnduranceS);
            var corvette = TacSimSpaceFitAuditModel.Analyze(
                TacSimStationTestGround.Shipped("space/fits.json")["entries"]["tacsim.space_fit.corvette"]["def"]);
            Assert.AreEqual(30, corvette.PdcBurstEnduranceS);
            Assert.AreEqual(144, corvette.SpinalEnduranceS);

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
        public void SpaceFitAuditFlagsBrokenModesEmptyMagazinesNonPositiveRcsAndMendsOnlyWhatTheLoaderRefuses()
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
            Assert.AreEqual(5, fixedCount);
            var after = TacSimSpaceFitAuditModel.Analyze(healed["entries"]["tacsim.space_fit.corvette"]["def"]);
            Assert.IsFalse(after.Findings.Exists(f => f.Severity == "error"));
            // Empty magazines and no decoys are legal, so they stay as the author wrote them.
            var mended = healed["entries"]["tacsim.space_fit.corvette"]["def"];
            Assert.AreEqual(0, mended.Int("decoys", -1));
            for (int i = 1; i < 4; i++) Assert.AreEqual(0, mended["mounts"][i].Int("magazine", -1));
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

        [Test]
        public void SpaceFitPackReadinessAndHealerWireThroughComponentStudioView()
        {
            var emptyPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {}
            }");
            var catalog = new ContentStudioCatalog();
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", Label = "Dray", UnitClass = "hauler", IsShip = true });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.cruiser_mk2", Label = "Cruiser Mk2", UnitClass = "capital", IsShip = true });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.tycho_lifter", Label = "Tycho Lifter", UnitClass = "hauler", IsShip = true });

            var emptyRep = TacSimSpaceFitAuditModel.AnalyzePackReadiness(emptyPack, catalog.Units);
            Assert.AreEqual(0, emptyRep.FitCount);
            Assert.AreEqual(0, emptyRep.ReadinessScore);
            Assert.AreEqual("F", emptyRep.Grade);
            Assert.AreEqual(2, emptyRep.UncoveredShipUnitIds.Count);

            var emptyHeal = TacSimSpaceFitAuditModel.HealPack(emptyPack, catalog.Units);
            Assert.IsFalse(emptyHeal.Changed, "The healer adds no fit.");
            Assert.AreSame(emptyPack, emptyHeal.Doc);

            var brokenPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.space_fit.dray"": {
                        ""kind"": ""space_fit"",
                        ""def"": {
                            ""label"": ""Dray"",
                            ""unit"": ""tacsim.unit.dray"",
                            ""decoys"": 0,
                            ""mounts"": [
                                { ""id"": ""pdc_1"", ""mount"": ""tacsim.space_mount.legacy_pd"", ""magazine"": 0 }
                            ]
                        }
                    }
                }
            }");

            var parent = new GameObject("SpaceFitViewTest");
            JsonNode committed = null;
            var view = new TacSimComponentStudioView(parent.transform, null, (next, _) => committed = next);
            view.Refresh(brokenPack, "tacsim.space_fit.dray", catalog);

            Assert.IsNotNull(view.LastSpaceFitPackReadiness);
            Assert.AreEqual(67, view.LastSpaceFitPackReadiness.ReadinessScore);
            Assert.AreEqual("D", view.LastSpaceFitPackReadiness.Grade);
            Assert.Greater(view.LastSpaceFitPackReadiness.AutoFixableCount, 0);
            StringAssert.Contains("Fleet Readiness: Grade D", view.TelemetryText);

            var viewHeal = view.TriggerHealSpaceFitPack();
            Assert.IsNotNull(viewHeal);
            Assert.IsTrue(viewHeal.Changed);
            Assert.IsNotNull(committed);
            Assert.AreEqual(0, viewHeal.RepairedFitFields, "An empty magazine is legal.");

            view.Refresh(committed, "tacsim.space_fit.dray", catalog);
            Assert.AreEqual(0, view.LastSpaceFitPackReadiness.TotalErrors);
            Assert.AreEqual(0, view.LastSpaceFitPackReadiness.AutoFixableCount);
            Assert.IsNotNull(view.LastCatalogSpaceOrdnanceSuite);
            Assert.AreEqual(1, view.LastCatalogSpaceOrdnanceSuite.TotalFits);
            StringAssert.Contains("Space Ordnance Matrix Grade", view.TelemetryText);

            var mountDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.space_mount.rotary_pd"": {
                        ""kind"": ""space_mount"",
                        ""def"": {
                            ""label"": ""Point-defense rotary"",
                            ""family"": { ""point_defence"": { ""envelope_m"": 4000, ""burst_rounds"": 50, ""cycle_ms"": 500, ""damage_per_burst"": 50 } }
                        }
                    }
                }
            }");
            view.Refresh(mountDoc, "tacsim.space_mount.rotary_pd", catalog);
            Assert.IsNotNull(view.LastCatalogSpaceOrdnanceSuite);
            Assert.AreEqual(1, view.LastCatalogSpaceOrdnanceSuite.TotalMounts);
            StringAssert.Contains("Space Ordnance Matrix Grade", view.TelemetryText);

            var emptyOrd = TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(
                new System.Collections.Generic.List<TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput>());
            Assert.AreEqual(0, emptyOrd.SuiteScore);
            Assert.AreEqual("F", emptyOrd.Grade);
            Assert.AreEqual(1, emptyOrd.Findings.Count);
            Assert.AreEqual("EMPTY_SPACE_ORDNANCE_SUITE", emptyOrd.Findings[0].Code);
        }
    }
}
