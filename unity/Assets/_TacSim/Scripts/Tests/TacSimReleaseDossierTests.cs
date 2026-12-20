using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimReleaseDossierTests
    {
        [Test]
        public void ReleaseDossier_EmitsManifestMarkdownAndOfflineScriptWithChecksums()
        {
            Assert.AreEqual("811c9dc5", TacSimReleaseDossierModel.ComputeFnv1a32Hex(""));
            Assert.AreEqual("135d3bcb", TacSimReleaseDossierModel.ComputeFnv1a32Hex("TacSim 2350 Content Studio — UTF-8 ok"));

            var baseDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.vesta_ridge"", ""kind"": ""atlas_region"", ""version"": 2, ""requires"": [] },
                ""entries"": {
                    ""region.vesta_ridge"": {
                        ""kind"": ""region"",
                        ""def"": {
                            ""name"": ""Vesta Ridge"",
                            ""kind"": ""surface"",
                            ""body"": ""vesta_ridge"",
                            ""extent"": [[0, 0], [400, 400]],
                            ""datum_m"": 0,
                            ""background"": { ""surface"": ""regolith"", ""mix"": [], ""relief_cm"": 0, ""relief_period_cm"": 1000, ""seed"": 2350 },
                            ""ground_resolution_cm"": 1000,
                            ""theme"": {
                                ""name"": ""TacSim 2350"",
                                ""banned"": [""warp"", ""hyperspace"", ""FTL"", ""teleport"", ""alien"", ""android"", ""gravity plating"", ""you see""],
                                ""desc_length"": ""medium"",
                                ""pov_rules"": ""Present tense, no second person.""
                            }
                        }
                    }
                }
            }");
            var nextDoc = baseDoc.Clone();
            nextDoc["manifest"]["version"] = JsonNode.FromLong(3);
            nextDoc["entries"]["region.vesta_ridge"]["def"]["name"] = JsonNode.FromString("Vesta High Ridge");

            var staged = new List<StagedContentFile>
            {
                new StagedContentFile
                {
                    Id = "region.vesta_ridge",
                    RepoPath = "atlas/region.vesta_ridge.json",
                    BaselinePrettyJson = baseDoc.ToPrettyJson(),
                    CurrentDoc = nextDoc,
                    IsChecked = true,
                    Digest = new string('a', 64),
                    LatchedVersion = 2,
                    PreserveHistorical = true,
                },
            };

            var dossier = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(
                staged, null, null, null, null, "feat(atlas): update Vesta High Ridge", "vesta-high-ridge");
            Assert.AreEqual(TacSimReleaseDossierModel.ReleaseDossierSchema, dossier.Schema);
            Assert.AreEqual("A", dossier.ReleaseGrade);
            Assert.AreEqual(2, dossier.PayloadFilesCount);
            Assert.AreEqual(1, dossier.HistoricalSnapshotsCount);
            Assert.AreEqual(0, dossier.BlockerReasons.Count);
            Assert.That(dossier.ReleaseNotesMarkdown, Does.Contain("Payload Checksums (FNV-1a 32-bit)"));
            Assert.That(dossier.OfflineApplyScript, Does.Contain("apply-content-dossier.mjs"));
        }

        [Test]
        public void ReleaseDossier_BlocksWhen31DomainErrorsOrEmptyWorkspaceExist()
        {
            var empty = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(new List<StagedContentFile>(), null);
            Assert.AreEqual("blocked", empty.OverallVerdict);
            Assert.GreaterOrEqual(empty.BlockerReasons.Count, 1);

            var broken = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(
                new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "region.broken",
                        RepoPath = "atlas/region.broken.json",
                        CurrentDoc = JsonNode.Parse(@"{""manifest"":{""id"":""region.broken"",""kind"":""atlas_region"",""version"":1,""requires"":[]},""entries"":{}}"),
                        IsChecked = true,
                        Digest = new string('b', 64),
                    },
                },
                null);
            Assert.AreEqual("blocked", broken.OverallVerdict);
            Assert.LessOrEqual(broken.ReleaseScore, 74);
            Assert.IsTrue(broken.BlockerReasons.Exists(r => r.Contains("31-Domain Quality Gate")));
        }
    }
}
