using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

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

        [Test]
        public void IndustryReadinessAndFullHealer_RepairsEmptyBrokenAndComponentStudioViewIdempotently()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "metal_ore", Label = "Metal Ore", ReferenceMajor = 70.0 },
                new StudioGoodEntry { Id = "metals", Label = "Metals", ReferenceMajor = 200.0 },
                new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon Ore", ReferenceMajor = 50.0 },
                new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", ReferenceMajor = 400.0 },
                new StudioGoodEntry { Id = "industrial_parts", Label = "Industrial Parts", ReferenceMajor = 400.0 },
            };

            // 1) Empty pack bootstrap
            var emptyDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.empty"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {}
            }");
            var emptyBefore = TacSimIndustryAuditModel.AnalyzePackReadiness(emptyDoc, goods);
            Assert.AreEqual(0, emptyBefore.RecipeCount);
            Assert.IsFalse(emptyBefore.ReadyForRelease);
            Assert.IsTrue(emptyBefore.Findings.Exists(f => f.Code == "EMPTY_INDUSTRY_PACK" && f.AutoFixable));

            var emptyHeal = TacSimIndustryAuditModel.HealPackFull(emptyDoc, goods, 120.0, 25.0);
            Assert.IsTrue(emptyHeal.Changed);
            Assert.IsTrue(emptyHeal.StampedStarterChain);
            Assert.AreEqual(2, emptyHeal.SeededRecipesCount);
            Assert.AreEqual(100, emptyHeal.AfterScore);
            Assert.AreEqual("A", emptyHeal.AfterGrade);
            Assert.IsFalse(TacSimIndustryAuditModel.HealPackFull(emptyHeal.Doc, goods, 120.0, 25.0).Changed);

            // 2) Component Studio View wiring & 1-click full heal
            var cat = ContentStudioCatalog.Empty();
            cat.Goods.AddRange(goods);
            var brokenDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.view_test"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""broken_fittings"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Broken Fittings"",
                            ""output_lots"": ""invalid"",
                            ""requires"": [],
                            ""work_units"": 1,
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 5 },
                                { ""commodity"": ""carbon_ore"", ""units"": 1 }
                            ],
                            ""outputs"": [{ ""commodity"": ""industrial_parts"", ""units"": 5 }]
                        }
                    }
                }
            }");

            var host = new GameObject("IndViewTest");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (nextDoc, _) => committed = nextDoc);
                view.Refresh(brokenDoc, "broken_fittings", cat);
                Assert.IsNotNull(view.LastIndustryPackReadiness);
                Assert.AreEqual(1, view.LastIndustryPackReadiness.RecipeCount);
                Assert.Greater(view.LastIndustryPackReadiness.AutoFixableCount, 0);

                var res = view.TriggerHealIndustryPackFull(120.0, 25.0);
                Assert.IsNotNull(res);
                Assert.IsTrue(res.Changed);
                Assert.IsNotNull(committed);
                Assert.AreEqual(100, res.AfterScore);
                Assert.AreEqual("A", res.AfterGrade);

                view.Refresh(committed, "broken_fittings", cat);
                Assert.AreEqual(0, view.LastIndustryPackReadiness.AutoFixableCount);
                Assert.IsTrue(view.LastIndustryPackReadiness.ReadyForRelease);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
