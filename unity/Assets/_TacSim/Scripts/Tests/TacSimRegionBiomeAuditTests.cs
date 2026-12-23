using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimRegionBiomeAuditTests
    {
        [Test]
        public void BrokenRegionPack_IsAudited()
        {
            var broken = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.broken_test"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""region.broken_test"": {
                        ""kind"": ""region"",
                        ""def"": {
                            ""name"": """",
                            ""kind"": ""void"",
                            ""extent"": [[50, 50], [10, 10]],
                            ""ground_resolution_cm"": 10,
                            ""background"": { ""surface"": """", ""relief_period_cm"": 0, ""seed"": 0 },
                            ""theme"": { ""name"": """", ""banned"": [""warp"", ""  WARP  "", ""custom_term""], ""pov_rules"": """" }
                        }
                    },
                    ""locality.bad_site"": {
                        ""kind"": ""locality"",
                        ""def"": {
                            ""name"": ""  "",
                            ""kind"": ""unknown_kind"",
                            ""region"": ""region.missing"",
                            ""footprint"": [[0, 0], [900, 0], [900, 900]]
                        }
                    }
                }
            }");

            var before = TacSimRegionBiomeAuditModel.AnalyzeReadiness(broken);
            Assert.AreEqual("F", before.Grade);
            Assert.IsFalse(before.ReadyForRelease);
            Assert.AreEqual(6, before.ErrorCount);
            Assert.AreEqual(2, before.WarningCount);
        }

        // B-157: the server's region kinds, and any lowercase word for a locality.
        [Test]
        public void RegionKinds_AreTheOnesTheServerTakes()
        {
            List<string> Errors(string kind, string locality) => TacSimRegionBiomeAuditModel.AnalyzeReadiness(JsonNode.Parse(@"{ ""entries"": {
                ""region.deep"": { ""kind"": ""region"", ""def"": { ""name"": ""Deep"", ""kind"": ""KIND"", ""extent"": [[0, 0], [400, 400]], ""background"": { ""surface"": ""void"", ""relief_period_cm"": 800, ""seed"": 7 } } },
                ""locality.lot"": { ""kind"": ""locality"", ""def"": { ""name"": ""Lot"", ""kind"": ""LOCAL"", ""region"": ""region.deep"", ""footprint"": [[0, 0], [9, 0], [9, 9]] } }
            } }".Replace("KIND", kind).Replace("LOCAL", locality))).Findings.FindAll(f => f.Severity == "error").ConvertAll(f => f.Code);

            CollectionAssert.IsEmpty(Errors("interstellar", "lot"));
            CollectionAssert.AreEqual(new[] { "INVALID_REGION_KIND" }, Errors("station", "lot"));
            CollectionAssert.AreEqual(new[] { "LOCALITY_INVALID_KIND" }, Errors("surface", "A Lot"));
        }

        [Test]
        public void EmptyRegionPack_IsReportedAndCorridorPrecedenceHolds()
        {
            var empty = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.new_frontier"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                ""entries"": {}
            }");
            var before = TacSimRegionBiomeAuditModel.AnalyzeReadiness(empty);
            Assert.AreEqual(1, before.Findings.Count);
            Assert.AreEqual("MISSING_REGION_ENTRY", before.Findings[0].Code);

            var corridorWithRegion = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.test"", ""kind"": ""rules_definition"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""sol"": { ""kind"": ""region"", ""def"": { ""name"": ""Sol System"", ""kind"": ""system"" } },
                    ""port_a"": { ""kind"": ""port"", ""def"": { ""name"": ""Port A"", ""location"": ""a"", ""venue"": ""a"", ""area"": ""neighborhood.a"" } }
                }
            }");
            Assert.AreEqual("corridor", TacSimWorkspaceQualityRollupModel.DetectPackDomain(corridorWithRegion, "lane/test.json"));

            var wiz = TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true, true);
            var preview = TacSimContentWizardModel.PreviewDraftQuality(wiz, null);
            Assert.AreEqual(3, preview.FileCount);
            Assert.AreEqual(3, preview.AuditedCount);
            Assert.AreEqual("A", preview.Rollup.OverallGrade);
            Assert.AreEqual("A", preview.CrossPack.Grade);
            Assert.IsTrue(preview.ClientAuditsClean);
        }

        [Test]
        public void AuditCatalogRegionAtlas_ReportsEmptyAndFiltersOutCorridorLanePacks()
        {
            var corridorWithRegion = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.test"", ""kind"": ""rules_definition"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""sol"": { ""kind"": ""region"", ""def"": { ""name"": ""Sol System"", ""kind"": ""system"" } },
                    ""port_a"": { ""kind"": ""port"", ""def"": { ""name"": ""Port A"", ""location"": ""a"" } }
                }
            }");
            Assert.IsFalse(TacSimRegionBiomeAuditModel.IsRegionBiomePackDoc(corridorWithRegion));

            var empty = TacSimRegionBiomeAuditModel.AuditCatalogRegionAtlas(new[]
            {
                new TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput
                {
                    PackId = "corridor/test.json",
                    Doc = corridorWithRegion,
                },
            });
            Assert.AreEqual(0, empty.TotalPacks);
            Assert.AreEqual(0, empty.AtlasScore);
            Assert.AreEqual("F", empty.Grade);
            Assert.AreEqual(1, empty.ErrorCount);
            Assert.AreEqual("EMPTY_REGION_ATLAS", empty.Findings[0].Code);
        }
    }
}
