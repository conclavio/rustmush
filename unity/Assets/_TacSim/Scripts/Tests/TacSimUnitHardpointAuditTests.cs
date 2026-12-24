using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimUnitHardpointAuditTests
    {
        [Test]
        public void HardpointAuditFlagsMissingThermalSinkAndRequiresAndRepairsBoth()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.custom_laser"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.custom_laser"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Laser Rig"",
                            ""class"": ""armour"",
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 200, ""facets"": [] }, { ""id"": ""turret"", ""internals"": 150, ""facets"": [] }],
                            ""components"": [
                                { ""id"": ""beam"", ""section"": ""turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                { ""id"": ""sight"", ""section"": ""turret"", ""role"": { ""kind"": ""sensor"", ""sensor"": ""tacsim.sensor.visual_mk1"" } },
                                { ""id"": ""power"", ""section"": ""hull"", ""role"": { ""kind"": ""power"", ""capability"": ""tacsim.power"", ""states"": [""off"", ""starting"", ""online""], ""initial"": ""off"", ""plant"": ""tacsim.plant.vehicle_mk1"" } }
                            ]
                        }
                    }
                }
            }");

            var rep = TacSimUnitHardpointAuditModel.Analyze(doc);
            Assert.AreEqual(4.0, rep.TotalHeatPerS, 0.01);
            Assert.AreEqual(2400, rep.MaxWeaponRangeM);
            Assert.AreEqual(600, rep.MaxSightRangeM);
            Assert.AreEqual(3, rep.MissingRequires.Count);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_THERMAL_SINK"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_MANIFEST_REQUIRES"));

            var synced = TacSimUnitHardpointAuditModel.SyncManifestRequires(doc, out int added);
            Assert.AreEqual(3, added);
            var tuned = TacSimUnitHardpointAuditModel.AutoTuneThermalSink(synced, out long hMax, out long diss);
            Assert.AreEqual(60L, hMax);
            Assert.AreEqual(3L, diss);

            var clean = TacSimUnitHardpointAuditModel.Analyze(tuned);
            Assert.AreEqual(0, clean.ErrorCount);
            Assert.AreEqual(75, clean.SustainableDutyPct);
            Assert.AreEqual(100, clean.ReadinessScore);
        }

        [Test]
        public void HardpointAuditPopulatesUnusedRequiresDuplicateIdsEmptyRefsAndPrunesInSync()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": {
                    ""id"": ""tacsim.pack.dup_rig"",
                    ""version"": 1,
                    ""kind"": ""rules_definition"",
                    ""requires"": [
                        { ""id"": ""tacsim.pack.cannon_105"", ""version"": 1 },
                        { ""id"": ""tacsim.pack.missile_lr"", ""version"": 1 },
                        { ""id"": ""tacsim.pack.custom_unmanaged"", ""version"": 1 }
                    ]
                },
                ""entries"": {
                    ""tacsim.unit.dup_rig"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Dup Rig"",
                            ""class"": ""armour"",
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 200, ""facets"": [] }],
                            ""components"": [
                                { ""id"": ""slot_a"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } },
                                { ""id"": ""slot_a"", ""section"": ""hull"", ""role"": { ""kind"": ""sensor"", ""sensor"": """" } },
                                { ""id"": ""ecm"", ""section"": ""hull"", ""role"": { ""kind"": ""sensor"", ""sensor"": ""tacsim.sensor.ecm_mk1"" } },
                                { ""id"": ""core"", ""section"": ""hull"", ""role"": { ""kind"": ""core"", ""core"": ""tacsim.core.line"" } }
                            ]
                        }
                    }
                }
            }");

            var rep = TacSimUnitHardpointAuditModel.Analyze(doc);
            Assert.IsTrue(rep.HasEcm);
            Assert.IsTrue(rep.HasCore);
            Assert.AreEqual(3000, rep.BlindFireMarginM);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "DUPLICATE_COMPONENT_ID"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "EMPTY_COMPONENT_REF"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "UNUSED_MANIFEST_REQUIRES"));
            CollectionAssert.AreEqual(new[] { "tacsim.pack.missile_lr" }, rep.UnusedRequires);

            var synced = TacSimUnitHardpointAuditModel.SyncManifestRequires(doc, out int added, out int removed);
            Assert.AreEqual(2, added);
            Assert.AreEqual(1, removed);
            var post = TacSimUnitHardpointAuditModel.Analyze(synced);
            Assert.AreEqual(0, post.MissingRequires.Count);
            Assert.AreEqual(0, post.UnusedRequires.Count);
            var reqArr = synced["manifest"]["requires"].AsArray();
            bool hasUnmanaged = false;
            bool hasMissile = false;
            for (int i = 0; i < reqArr.Count; i++)
            {
                string id = reqArr[i].Str("id", string.Empty);
                if (id == "tacsim.pack.custom_unmanaged") hasUnmanaged = true;
                if (id == "tacsim.pack.missile_lr") hasMissile = true;
            }
            Assert.IsTrue(hasUnmanaged);
            Assert.IsFalse(hasMissile);
        }

        [Test]
        public void AutoTuneThermalSinkPreservesReferenceWhenAlreadyTunedOrNonUnit()
        {
            var nonUnit = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.empty"", ""version"": 1 }, ""entries"": {} }");
            var nonUnitOut = TacSimUnitHardpointAuditModel.AutoTuneThermalSink(nonUnit, out _, out _);
            Assert.AreSame(nonUnit, nonUnitOut);

            var unit = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.tuned"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.tuned"": {
                        ""kind"": ""unit"",
                        ""def"": { ""label"": ""Tuned"", ""class"": ""armour"", ""heat_max"": 60, ""heat_dissipation_per_s"": 3, ""sections"": [], ""components"": [] }
                    }
                }
            }");
            var tunedOut = TacSimUnitHardpointAuditModel.AutoTuneThermalSink(unit, out long hMax, out long diss);
            Assert.AreEqual(60L, hMax);
            Assert.AreEqual(3L, diss);
            Assert.AreSame(unit, tunedOut);
        }

        [Test]
        public void UnitDesignerView_LoadoutReadinessAndHealer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": {
                    ""id"": ""tacsim.pack.view_laser"",
                    ""version"": 1,
                    ""kind"": ""rules_definition"",
                    ""requires"": [{ ""id"": ""tacsim.pack.missile_lr"", ""version"": 1 }]
                },
                ""entries"": {
                    ""tacsim.unit.view_laser"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""View Laser Tank"",
                            ""class"": ""armour"",
                            ""sections"": [
                                { ""id"": ""hull"", ""internals"": 200, ""facets"": [{ ""id"": ""front"", ""armor"": 300 }] },
                                { ""id"": ""turret"", ""internals"": 150, ""facets"": [{ ""id"": ""front"", ""armor"": 250 }] }
                            ],
                            ""components"": [
                                { ""id"": ""beam"", ""section"": ""turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                { ""id"": ""beam"", ""section"": ""ghost_bay"", ""role"": { ""kind"": ""core"", ""core"": """" } }
                            ]
                        }
                    }
                }
            }");

            var host = new GameObject("LoadoutHealViewHost");
            JsonNode committedDoc = null;
            string committedMsg = null;
            try
            {
                var view = new TacSimUnitDesignerView(
                    host.transform,
                    null,
                    (next, msg) =>
                    {
                        committedDoc = next;
                        committedMsg = msg;
                    });
                view.Refresh(doc, null);

                Assert.IsNotNull(view.LastLoadoutReadiness);
                Assert.IsTrue(view.LastLoadoutReadiness.NeedsHealing);
                Assert.AreEqual(1, view.LastLoadoutReadiness.DuplicateIdCount);
                Assert.AreEqual(1, view.LastLoadoutReadiness.OrphanSectionCount);
                Assert.AreEqual(1, view.LastLoadoutReadiness.EmptyRefCount);
                StringAssert.Contains("Hardpoints (9%", view.TelemetryText);
                StringAssert.Contains("EW unprotected", view.TelemetryText);

                var res = view.TriggerHealHardpointLoadout();
                Assert.IsTrue(res.Healed);
                Assert.AreEqual(1, res.IdsFixed);
                Assert.AreEqual(1, res.SectionsRebound);
                Assert.AreEqual(1, res.EmptyRefsFixed);
                Assert.IsTrue(res.ThermalSinkTuned);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Healed unit hardpoint loadout", committedMsg);

                view.Refresh(committedDoc, null);
                Assert.IsFalse(view.LastLoadoutReadiness.NeedsHealing);
                Assert.AreEqual(2, view.LastLoadoutReadiness.ComponentCount);
                Assert.AreEqual(100, view.LastLoadoutReadiness.Audit.SustainableDutyPct);

                var second = view.TriggerHealHardpointLoadout();
                Assert.IsFalse(second.Healed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        private static JsonNode Rig(string unitClass, string component, string heat = "")
        {
            return JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.rig"", ""version"": 1, ""requires"": [{ ""id"": ""tacsim.pack.plants"", ""version"": 1 }] },
                ""entries"": { ""tacsim.unit.rig"": { ""kind"": ""unit"", ""def"": {
                    ""label"": ""Rig"", ""class"": """ + unitClass + @""", " + heat + @"
                    ""sections"": [{ ""id"": ""hull"", ""internals"": 9, ""facets"": [] }],
                    ""components"": [" + component + @"]
                } } }
            }");
        }

        [Test]
        public void ThermalTune_NeverLowersAnAuthoredSink_AndAddsNoneWhereNothingMakesHeat()
        {
            var big = Rig("hauler",
                @"{ ""id"": ""gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } }",
                @"""heat_max"": 1000, ""heat_dissipation_per_s"": 30,");
            Assert.AreSame(big, TacSimUnitHardpointAuditModel.AutoTuneThermalSink(big, out _, out _));
            var cold = Rig("armour", string.Empty);
            Assert.AreSame(cold, TacSimUnitHardpointAuditModel.AutoTuneThermalSink(cold, out _, out _));
        }

        [TestCase("hauler", "", "tacsim.plant.hauler_mk1")]
        [TestCase("walker", "", "tacsim.plant.walker_mk1")]
        [TestCase("drone", "", "tacsim.plant.light_mk1")]
        [TestCase("armour", "", "tacsim.plant.vehicle_mk1")]
        [TestCase("hauler", "tacsim.plant.capital_mk1", "tacsim.plant.capital_mk1")]
        public void PowerRole_GetsItsWholeSetOfFields_WithThePlantOfTheUnitsClass(string unitClass, string plant, string want)
        {
            var doc = Rig(unitClass, @"{ ""id"": ""power"", ""section"": ""hull"", ""role"": { ""kind"": ""power"", ""plant"": """ + plant + @""" } }");
            Assert.IsTrue(TacSimUnitHardpointAuditModel.Analyze(doc).Findings.Exists(f => f.Code == "INCOMPLETE_POWER_ROLE"));
            var healed = TacSimUnitHardpointAuditModel.HealLoadout(doc, out _);
            var role = healed["entries"]["tacsim.unit.rig"]["def"]["components"][0]["role"];
            Assert.AreEqual(want, role.Str("plant", string.Empty));
            Assert.AreEqual("tacsim.power", role.Str("capability", string.Empty));
            Assert.AreEqual("off", role.Str("initial", string.Empty));
            Assert.AreEqual(3, role["states"].Count);
            Assert.AreEqual(0, TacSimUnitHardpointAuditModel.Analyze(healed).ErrorCount);
        }
    }
}
