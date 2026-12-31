using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimReleaseDossierTests
    {
        [Test]
        public void ReleaseDossier_EmitsManifestAndMarkdownWithChecksums()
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
            Assert.GreaterOrEqual(dossier.ReleaseScore, 90);
            Assert.AreEqual(2, dossier.PayloadFilesCount);
            Assert.AreEqual(1, dossier.HistoricalSnapshotsCount);
            Assert.AreEqual(0, dossier.BlockerReasons.Count);
            Assert.That(dossier.ReleaseNotesMarkdown, Does.Contain("Payload Checksums (FNV-1a 32-bit)"));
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

        [Test]
        public void ReleaseDossier_ParsesManifestAndDiffsBaselineAgainstRevisedCandidate()
        {
            Assert.IsNull(TacSimReleaseDossierModel.ParseReleaseDossierManifest(""));
            Assert.IsNull(TacSimReleaseDossierModel.ParseReleaseDossierManifest("{bad"));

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

            var clean = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(
                new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "region.broken",
                        RepoPath = "atlas/region.broken.json",
                        CurrentDoc = JsonNode.Parse(@"{
                            ""manifest"": { ""id"": ""region.broken"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                            ""entries"": {
                                ""region.broken"": {
                                    ""kind"": ""region"",
                                    ""def"": {
                                        ""name"": ""Broken Basin"", ""kind"": ""surface"", ""body"": ""broken"",
                                        ""extent"": [[0, 0], [400, 400]], ""datum_m"": 0,
                                        ""background"": { ""surface"": ""regolith"", ""mix"": [], ""relief_cm"": 0, ""relief_period_cm"": 1000, ""seed"": 2350 },
                                        ""ground_resolution_cm"": 1000,
                                        ""theme"": {
                                            ""name"": ""TacSim 2350"",
                                            ""banned"": [""warp"", ""hyperspace"", ""FTL"", ""teleport"", ""alien"", ""android"", ""gravity plating"", ""you see""],
                                            ""desc_length"": ""medium"", ""pov_rules"": ""Present tense, no second person.""
                                        }
                                    }
                                }
                            }
                        }"),
                        IsChecked = true,
                        Digest = new string('c', 64),
                    },
                },
                null,
                preflight: new ContentPrPreflightResponse { Ok = true, BaseBranch = "main", BaseSha = "abc" });

            var parsed = TacSimReleaseDossierModel.ParseReleaseDossierManifest(broken.AuditManifestJson);
            Assert.IsNotNull(parsed);
            var diff = TacSimReleaseDossierModel.CompareReleaseDossiers(parsed, TacSimReleaseDossierModel.ToSnapshot(clean));
            Assert.AreEqual("promoted", diff.VerdictTransition);
            Assert.AreEqual("improved", diff.RevisionVerdict);
            Assert.Greater(diff.ScoreDelta, 0);
            Assert.Greater(diff.ResolvedBlockers.Count, 0);
            Assert.AreEqual(1, diff.ModifiedFilesCount);
            StringAssert.Contains("### Release Dossier Revision Diff (Improved)", diff.MarkdownChangelog);

            // The copied manifest does not call content ready (Q-53-20). A baseline saved before that is still read.
            Assert.AreEqual("ready", clean.OverallVerdict);
            Assert.AreEqual("clear", JsonNode.Parse(clean.AuditManifestJson).Str("verdict", string.Empty));
            StringAssert.DoesNotContain("\"ready\"", clean.AuditManifestJson);
            foreach (string text in new[] { clean.AuditManifestJson, clean.AuditManifestJson.Replace("\"clear\"", "\"ready\"") })
            {
                Assert.AreEqual("unchanged", TacSimReleaseDossierModel.CompareReleaseDossiers(
                    TacSimReleaseDossierModel.ParseReleaseDossierManifest(text), TacSimReleaseDossierModel.ToSnapshot(clean)).VerdictTransition);
            }

            var neutral = TacSimReleaseDossierModel.CompareReleaseDossiers(TacSimReleaseDossierModel.ToSnapshot(clean), TacSimReleaseDossierModel.ToSnapshot(clean));
            Assert.IsFalse(neutral.HasChanges);
            Assert.AreEqual("neutral", neutral.RevisionVerdict);
        }

        [TestCase("industry/recipes-v2.json", false, "")]
        [TestCase("passengers/stickney.json", true, "crates/tacsim/content/passengers/stickney_v1.json")]
        public void B397_TheKeptCopiesAreTheOldSnapshotsWhateverTheFilesAreCalled(string repoPath, bool keep, string expected)
        {
            JsonNode Doc(int version) => JsonNode.Parse($@"{{""manifest"":{{""id"":""p"",""version"":{version}}},""entries"":{{}}}}");
            var staged = new StagedContentFile
            {
                Id = "p",
                RepoPath = repoPath,
                BaselinePrettyJson = Doc(1).ToPrettyJson(),
                CurrentDoc = Doc(2),
                IsChecked = true,
                LatchedVersion = 1,
                PreserveHistorical = keep,
            };
            var dossier = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(new List<StagedContentFile> { staged }, null);
            Assert.AreEqual(expected, string.Join(",", dossier.Files.FindAll(f => f.IsHistoricalSnapshot).ConvertAll(f => f.Path)));
            Assert.AreEqual(keep ? 1 : 0, dossier.HistoricalSnapshotsCount);
        }

        [Test]
        public void B418_SmallDecimalsHaveTheChecksumThatTheWebGivesThem()
        {
            var doc = JsonNode.Parse(@"{""manifest"":{""id"":""p"",""version"":1},""entries"":{""n"":[0.000062695,10.0,-1.5e-7,2e22]}}");
            var staged = new StagedContentFile { Id = "p", RepoPath = "lane/p.json", CurrentDoc = doc };
            var dossier = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(new List<StagedContentFile> { staged }, null);
            Assert.AreEqual("d4148ca5", dossier.Files[0].Fnv1a32);
        }
    }
}
