using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimHullLayupAuditTests
    {
        private static List<StudioUnitCatalogEntry> SampleUnits()
        {
            return new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", UnitClass = "hauler", DryMassT = 240.0, IsShip = true },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", UnitClass = "walker", DryMassT = 54.0, IsShip = false },
            };
        }

        private static List<StudioGoodEntry> SampleGoods()
        {
            return new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "structural_alloys", ReferenceMajor = 450.0 },
                new StudioGoodEntry { Id = "industrial_parts", ReferenceMajor = 520.0 },
            };
        }

        [Test]
        public void HealthyHullPackPassesWithZeroFindingsAndExactDoc39Bill()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""dray"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Dray hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 163 },
                                { ""commodity"": ""industrial_parts"", ""units"": 55 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard""],
                            ""work_units"": 288
                        }
                    },
                    ""biped_mk1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Mk1 biped hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 34 },
                                { ""commodity"": ""industrial_parts"", ""units"": 15 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": 72
                        }
                    }
                }
            }");

            var report = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.IsTrue(report.IsHullPack);
            Assert.AreEqual(2, report.HullCount);
            Assert.AreEqual(1, report.LightHullCount);
            Assert.AreEqual(1, report.HeavyHullCount);
            Assert.AreEqual(0, report.ErrorCount);
            Assert.AreEqual(0, report.WarningCount);
            Assert.AreEqual(100, report.HealthScore);

            Assert.IsFalse(TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods()).Changed);
        }

        [Test]
        public void BrokenHullPackIsFlagged_AndItsLegalFiguresStayAsAuthored()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""dray"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Dray hull"",
                            ""output_lots"": ""pooled"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 300 },
                                { ""commodity"": ""industrial_parts"", ""units"": 10 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.wrong"", ""units"": 2 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": 48
                        }
                    },
                    ""biped_mk1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Mk1 biped hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 40 }],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                            ""requires"": [],
                            ""work_units"": 48
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.GreaterOrEqual(before.ErrorCount, 5);

            // Every one of these figures loads, so the heal leaves them to the author.
            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods());
            Assert.IsFalse(healed.Changed);
            Assert.AreSame(doc, healed.Doc);
        }

        [Test]
        public void DuplicateInputIsReported_AndARecipeOfNoWorkIsMended()
        {
            var units = new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", UnitClass = "walker", DryMassT = 0.0 },
            };
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""biped_mk1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Mk1 biped hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 20 },
                                { ""commodity"": ""structural_alloys"", ""units"": 14 },
                                { ""commodity"": ""industrial_parts"", ""units"": 15 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": 0
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, units, SampleGoods());
            Assert.AreEqual("walker", before.Rows[0].UnitClass);
            Assert.AreEqual(70, before.Rows[0].ExpectedSharePct);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "DUPLICATE_INPUT_COMMODITY"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_WORK_UNITS"));

            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, units, SampleGoods());
            Assert.AreEqual(1, healed.TotalFixes);
            var after = TacSimHullLayupAuditModel.Audit(healed.Doc, units, SampleGoods());
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual("DUPLICATE_INPUT_COMMODITY", string.Join(",", after.Findings.ConvertAll(f => f.Code)));
            Assert.AreEqual(48, after.Rows[0].WorkUnits);
        }

        [Test]
        public void RefusedInputLinesAreMended_AndAnExtraOutputIsLeft()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""dray"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Dray hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 163 },
                                { ""commodity"": ""industrial_parts"", ""units"": 55 },
                                { ""commodity"": ""wiring_harness"", ""units"": 0 },
                                { ""commodity"": """", ""units"": 5 }
                            ],
                            ""outputs"": [
                                { ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 },
                                { ""commodity"": ""scrap_metal"", ""units"": 2 }
                            ],
                            ""requires"": [""tacsim.yard""],
                            ""work_units"": 288
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "KIT_OUTPUT_ID_MISMATCH"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_INPUT_UNITS"));

            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods());
            Assert.AreEqual(2, healed.TotalFixes);
            var after = TacSimHullLayupAuditModel.Audit(healed.Doc, SampleUnits(), SampleGoods());
            Assert.AreEqual("KIT_OUTPUT_ID_MISMATCH", string.Join(",", after.Findings.ConvertAll(f => f.Code)));
        }

        [Test]
        public void NonNumericWorkUnitsAreFlaggedAndRepairedCleanly()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                ""entries"": {
                    ""custom_rig"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Custom rig hull"",
                            ""output_lots"": ""each"",
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 30 },
                                { ""commodity"": ""industrial_parts"", ""units"": 10 }
                            ],
                            ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.custom_rig"", ""units"": 1 }],
                            ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                            ""work_units"": ""corrupt""
                        }
                    }
                }
            }");

            var before = TacSimHullLayupAuditModel.Audit(doc, null, SampleGoods());
            Assert.AreEqual(0, before.Rows[0].WorkUnits);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_WORK_UNITS"));

            var healed = TacSimHullLayupAuditModel.HealFleetPack(doc, null, SampleGoods());
            Assert.AreEqual(1, healed.TotalFixes);
            var after = TacSimHullLayupAuditModel.Audit(healed.Doc, null, SampleGoods());
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(48, after.Rows[0].WorkUnits);
        }

        [Test]
        public void ComponentStudioView_HullHeal_NeitherDeletesAnOrphanNorWritesARecipe()
        {
            var rootGo = new UnityEngine.GameObject("HullFleetViewTestRoot");
            try
            {
                JsonNode committed = null;
                string statusMsg = null;
                var view = new TacSimComponentStudioView(rootGo.transform, null, (doc, msg) =>
                {
                    committed = doc;
                    statusMsg = msg;
                });

                var catalog = new ContentStudioCatalog();
                catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", Label = "Dray", UnitClass = "hauler", IsShip = true, DryMassT = 240.0 });
                catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk2", Label = "Heavy Mk2", UnitClass = "vehicle", IsShip = false, DryMassT = 65.0 });
                catalog.Goods.Add(new StudioGoodEntry { Id = "structural_alloys", ReferenceMajor = 450.0 });
                catalog.Goods.Add(new StudioGoodEntry { Id = "industrial_parts", ReferenceMajor = 520.0 });

                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                    ""entries"": {
                        ""dray"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Dray hull"", ""output_lots"": ""each"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 163 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 55 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.dray"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard""],
                                ""work_units"": 288
                            }
                        },
                        ""ghost_hull"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Ghost hull"", ""output_lots"": ""each"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 20 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 7 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.ghost_hull"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                                ""work_units"": 48
                            }
                        }
                    }
                }");

                view.Refresh(doc, "dray", catalog);
                Assert.IsNotNull(view.LastHullLayupReadiness);
                Assert.AreEqual(50, view.LastHullLayupReadiness.FleetCoveragePct);
                Assert.AreEqual(1, view.LastHullLayupReadiness.UncoveredUnitIds.Count);
                Assert.AreEqual(1, view.LastHullLayupReadiness.OrphanHullEntryIds.Count);

                var res = view.TriggerHealHullLayupFleetPack();
                Assert.IsNotNull(res);
                Assert.IsFalse(res.Changed);
                Assert.IsNull(committed);
                Assert.IsNull(statusMsg);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void YardRecipeThatMakesNoHullKit_IsNotAHull()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.yard_parts"", ""version"": 1 },
                ""entries"": { ""deck_plate"": { ""kind"": ""recipe"", ""def"": {
                    ""label"": ""Deck plate"", ""output_lots"": ""pooled"",
                    ""inputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 2 }],
                    ""outputs"": [{ ""commodity"": ""deck_plate"", ""units"": 4 }],
                    ""requires"": [""tacsim.yard""], ""work_units"": 12
                } } }
            }");
            var report = TacSimHullLayupAuditModel.Audit(doc, SampleUnits(), SampleGoods());
            Assert.IsFalse(report.IsHullPack);
            Assert.AreEqual(0, report.HullCount);
            Assert.AreEqual(0, report.Findings.Count);
            Assert.IsFalse(TacSimHullLayupAuditModel.HealFleetPack(doc, SampleUnits(), SampleGoods()).Changed);
        }
    }
}
