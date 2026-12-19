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

            TacSimHullLayupAuditModel.Repair(doc, SampleUnits(), out int fixedCount);
            Assert.AreEqual(0, fixedCount);
        }

        [Test]
        public void BrokenHullPackIsFlaggedAndRepairedTo100Health()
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

            var repaired = TacSimHullLayupAuditModel.Repair(doc, SampleUnits(), out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 7);

            var after = TacSimHullLayupAuditModel.Audit(repaired, SampleUnits(), SampleGoods());
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.WarningCount);
            Assert.AreEqual(100, after.HealthScore);
        }
    }
}
