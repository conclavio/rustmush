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
    }
}
