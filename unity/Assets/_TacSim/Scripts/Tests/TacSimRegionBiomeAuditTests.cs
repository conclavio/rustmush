using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimRegionBiomeAuditTests
    {
        [Test]
        public void BrokenRegionPack_AuditsAndHealsIdempotentlyToGradeA()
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
            Assert.AreEqual(3, before.WarningCount);

            var heal1 = TacSimRegionBiomeAuditModel.HealPack(broken);
            Assert.IsTrue(heal1.Changed);
            Assert.AreEqual("A", heal1.AfterReadiness.Grade);
            Assert.AreEqual(100, heal1.AfterReadiness.ReadinessScore);
            Assert.AreEqual(0, heal1.AfterReadiness.ErrorCount);
            Assert.AreEqual(0, heal1.AfterReadiness.WarningCount);
            Assert.AreEqual(TacSimRegionBiomeAuditModel.Canonical2350BannedTerms.Length + 1, heal1.AfterReadiness.BannedTermCount);

            var heal2 = TacSimRegionBiomeAuditModel.HealPack(heal1.Doc);
            Assert.IsFalse(heal2.Changed);
            Assert.AreEqual(0, heal2.TotalActions);
        }

        [Test]
        public void EmptyRegionPack_SynthesizesValidRegionAndCorridorPrecedenceHolds()
        {
            var empty = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.new_frontier"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                ""entries"": {}
            }");
            var before = TacSimRegionBiomeAuditModel.AnalyzeReadiness(empty);
            Assert.AreEqual(1, before.Findings.Count);
            Assert.AreEqual("MISSING_REGION_ENTRY", before.Findings[0].Code);

            var heal = TacSimRegionBiomeAuditModel.HealPack(empty);
            Assert.AreEqual(1, heal.SynthesizedRegions);
            Assert.AreEqual("A", heal.AfterReadiness.Grade);
            Assert.AreEqual(100, heal.AfterReadiness.ReadinessScore);
            Assert.IsFalse(TacSimRegionBiomeAuditModel.HealPack(heal.Doc).Changed);

            var corridorWithRegion = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.test"", ""kind"": ""rules_definition"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""sol"": { ""kind"": ""region"", ""def"": { ""name"": ""Sol System"", ""kind"": ""system"" } },
                    ""port_a"": { ""kind"": ""port"", ""def"": { ""name"": ""Port A"", ""location"": ""a"", ""venue"": ""a"", ""area"": ""neighborhood.a"" } }
                }
            }");
            Assert.AreEqual("corridor", TacSimWorkspaceQualityRollupModel.DetectPackDomain(corridorWithRegion, "lane/test.json"));

            var wiz = TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true, true);
            wiz.Primary.Doc = TacSimStationTestGround.MendLift(wiz.Primary.Doc);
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
