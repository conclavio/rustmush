using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimIndustryAuditTests
    {
        [Test]
        public void IndustryAuditFlagsUnderwaterAndOutlierAndRebalancesWorkUnits()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon Ore", ReferenceMajor = 50.0 },
                new StudioGoodEntry { Id = "industrial_parts", Label = "Industrial Parts", ReferenceMajor = 1000.0 },
            };

            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.recipes"", ""version"": 2, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""bad_scrap"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Bad Scrap"",
                            ""requires"": [""tacsim.works""],
                            ""work_units"": 2,
                            ""inputs"": [{ ""commodity"": ""industrial_parts"", ""units"": 2 }],
                            ""outputs"": [{ ""commodity"": ""carbon_ore"", ""units"": 1 }]
                        }
                    },
                    ""fast_parts"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Fast Parts"",
                            ""requires"": [""tacsim.yard""],
                            ""work_units"": 1,
                            ""inputs"": [{ ""commodity"": ""carbon_ore"", ""units"": 1 }],
                            ""outputs"": [{ ""commodity"": ""industrial_parts"", ""units"": 2 }]
                        }
                    }
                }
            }");

            var rep = TacSimIndustryAuditModel.Audit(doc, goods);
            Assert.AreEqual(2, rep.RecipeCount);
            Assert.AreEqual(1, rep.UnderwaterCount);
            Assert.AreEqual(1, rep.OutlierCount);
            Assert.AreEqual(2, rep.Facilities.Count);

            var fixedDoc = TacSimIndustryAuditModel.RebalanceWorkUnits(doc, "fast_parts", goods, out int nextWu, 120.0);
            Assert.Greater(nextWu, 10);
            var after = TacSimIndustryAuditModel.Audit(fixedDoc, goods);
            Assert.AreEqual(0, after.OutlierCount);
        }

        [Test]
        public void RepairIndustryPack_MergesDuplicateIoFixesWorkUnitsAndNormalizesOutputLots()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon Ore", ReferenceMajor = 50.0 },
                new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", ReferenceMajor = 300.0 },
            };
            var broken = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.recipes"", ""version"": 5, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""sloppy_smelt"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Sloppy Smelt"",
                            ""output_lots"": ""invalid_mode"",
                            ""requires"": [],
                            ""work_units"": 0,
                            ""inputs"": [
                                { ""commodity"": ""carbon_ore"", ""units"": 2 },
                                { ""commodity"": ""carbon_ore"", ""units"": 2 }
                            ],
                            ""outputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 2 }]
                        }
                    }
                }
            }");

            var before = TacSimIndustryAuditModel.Audit(broken, goods);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_WORK_UNITS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "DUPLICATE_RECIPE_IO"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "INVALID_OUTPUT_LOTS"));

            var healed = TacSimIndustryAuditModel.RepairIndustryPack(broken, goods, out int fixedCount, 120.0);
            Assert.GreaterOrEqual(fixedCount, 4);
            var after = TacSimIndustryAuditModel.Audit(healed, goods);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.WarningCount);
            Assert.AreEqual(100, after.BalanceScore);
        }

        [Test]
        public void IndustryAuditFlagsNonPositiveIoUnitsAndSelfCycle_AndRepairClampsUnits()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon Ore", ReferenceMajor = 50.0 },
                new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", ReferenceMajor = 300.0 },
            };
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.edge"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""bad_loop"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Bad Loop"",
                            ""requires"": [""tacsim.works""],
                            ""work_units"": 4,
                            ""inputs"": [{ ""commodity"": ""carbon_ore"", ""units"": 0 }],
                            ""outputs"": [{ ""commodity"": ""carbon_ore"", ""units"": 1 }, { ""commodity"": ""structural_alloys"", ""units"": 1 }]
                        }
                    }
                }
            }");

            var before = TacSimIndustryAuditModel.Audit(doc, goods);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "NON_POSITIVE_IO_UNITS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "SELF_CYCLE_RECIPE"));

            var healed = TacSimIndustryAuditModel.RepairIndustryPack(doc, goods, out int fixedCount, 120.0);
            Assert.GreaterOrEqual(fixedCount, 1);
            var after = TacSimIndustryAuditModel.Audit(healed, goods);
            Assert.IsFalse(after.Findings.Exists(f => f.Code == "NON_POSITIVE_IO_UNITS"));

            // Deduplicates repeated facility capabilities & respects positive fractional units without false error
            var dupFac = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.dup"", ""version"": 1 },
                ""entries"": {
                    ""r1"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": """",
                            ""requires"": [""tacsim.works"", ""tacsim.works""],
                            ""work_units"": 4,
                            ""inputs"": [{ ""commodity"": ""carbon_ore"", ""units"": 0.5 }],
                            ""outputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 2 }]
                        }
                    }
                }
            }");
            var dupRep = TacSimIndustryAuditModel.Audit(dupFac, goods);
            Assert.AreEqual(1, dupRep.Facilities[0].RecipeCount);
            Assert.IsFalse(dupRep.Findings.Exists(f => f.Code == "NON_POSITIVE_IO_UNITS"));
        }
    }
}
