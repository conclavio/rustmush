using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimPrReadinessTests
    {
        private static ContentPrPreflightResponse CleanPreflight() => new ContentPrPreflightResponse
        {
            Ok = true,
            BaseBranch = "main",
            BaseSha = "abc1234",
            HasConflicts = false,
            HasErrors = false,
        };

        [Test]
        public void PrReadinessClassifiesRiskBlocksRefusalsAndComposesNotes()
        {
            var lowFile = new StagedContentFile
            {
                Id = "tacsim.pack.line_tank",
                RepoPath = "units/line_tank.json",
                BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""requires"": [] }, ""entries"": { ""tacsim.unit.line_tank"": { ""def"": { ""note"": ""Old"" } } } }",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 5, ""requires"": [] }, ""entries"": { ""tacsim.unit.line_tank"": { ""def"": { ""note"": ""New prose"" } } } }"),
                IsChecked = true,
                Digest = "abcdef1234",
            };
            var noPfRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { lowFile });
            Assert.AreEqual("needs_review", noPfRep.Verdict);
            Assert.AreEqual(90, noPfRep.Score);
            Assert.IsTrue(noPfRep.Gates.Exists(g => g.Id == "preflight" && g.Status == "warn"));

            var lowRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { lowFile }, null, null, CleanPreflight());
            Assert.AreEqual("ready", lowRep.Verdict);
            Assert.AreEqual("low", lowRep.HighestRisk);
            Assert.AreEqual(100, lowRep.Score);
            Assert.AreEqual(0, lowRep.UnchangedFileIds.Count);

            var riskyFile = new StagedContentFile
            {
                Id = "tacsim.cast.ceres_freeport",
                RepoPath = "cast/ceres_freeport.json",
                BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 1, ""requires"": [] }, ""entries"": { ""npc.qureshi"": { ""def"": { ""room"": ""room.c05"" } } } }",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 2, ""requires"": [] }, ""entries"": { ""npc.qureshi"": { ""def"": { ""room"": ""room.c09"" } } } }"),
                IsChecked = false,
            };
            riskyFile.Refusals.Add("Invalid room");

            var highRep = TacSimPrReadinessModel.Evaluate(
                new List<StagedContentFile> { riskyFile },
                null,
                new List<string> { "npc.qureshi" });
            Assert.AreEqual("blocked", highRep.Verdict);
            Assert.AreEqual("high", highRep.HighestRisk);
            Assert.AreEqual(1, highRep.FileRisks[0].CodeBoundTouched.Count);

            string body = TacSimPrReadinessModel.ComposeStructuredPrBody(new List<StagedContentFile> { riskyFile }, highRep);
            Assert.IsTrue(body.Contains("## Content Studio Change Summary"));
            Assert.IsTrue(body.Contains("Automated Readiness Checklist"));
        }

        [Test]
        public void PrReadinessAccepts300KibCorridorPackAndBlocksOver1Mib()
        {
            var largeDoc = JsonNode.NewObject();
            largeDoc["note"] = JsonNode.FromString(new string('x', 300 * 1024));
            var okFile = new StagedContentFile
            {
                Id = "tacsim.lane.ceres_phobos",
                RepoPath = "lane/ceres_phobos.json",
                BaselinePrettyJson = @"{ ""note"": ""old"" }",
                CurrentDoc = largeDoc,
                IsChecked = true,
                Digest = "1234",
            };
            var okRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { okFile }, null, null, CleanPreflight());
            Assert.AreEqual("ready", okRep.Verdict);
            Assert.IsTrue(okRep.Gates.Exists(g => g.Id == "payload" && g.Status == "pass"));

            var hugeDoc = JsonNode.NewObject();
            hugeDoc["note"] = JsonNode.FromString(new string('y', 1024 * 1024 + 128));
            var badFile = new StagedContentFile
            {
                Id = "tacsim.lane.huge",
                RepoPath = "lane/ceres_phobos.json",
                BaselinePrettyJson = @"{ ""note"": ""old"" }",
                CurrentDoc = hugeDoc,
                IsChecked = true,
                Digest = "5678",
            };
            var badRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { badFile });
            Assert.AreEqual("blocked", badRep.Verdict);
            Assert.IsTrue(badRep.Gates.Exists(g => g.Id == "payload" && g.Status == "block"));

            var driftedPreflight = new ContentPrPreflightResponse
            {
                Ok = false,
                BaseBranch = "main",
                BaseSha = "abc1234",
                HasConflicts = true,
            };
            driftedPreflight.Files.Add(new ContentPrPreflightFileReport
            {
                Path = "crates/tacsim/content/lane/ceres_phobos.json",
                Status = "upstream_drift",
                UpstreamExists = true,
                Detail = "Changed on main",
            });
            var driftRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { okFile }, null, null, driftedPreflight);
            Assert.AreEqual("blocked", driftRep.Verdict);
            Assert.AreEqual("high", driftRep.HighestRisk);
            Assert.IsTrue(driftRep.Gates.Exists(g => g.Id == "preflight" && g.Status == "block"));
        }

        [Test]
        public void PrReadinessAccountsForHistoricalSnapshotsDuplicatePathsInvalidRhaiMarkdownTableAndMetadata()
        {
            var withHist = new StagedContentFile
            {
                Id = "tacsim.world.ceres_freeport",
                RepoPath = "world/ceres_freeport.json",
                BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.world.ceres_freeport"", ""version"": 2 }, ""entries"": {} }",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.world.ceres_freeport"", ""version"": 3 }, ""entries"": {} }"),
                IsChecked = true,
                Digest = "abc",
                LatchedVersion = 2,
                PreserveHistorical = true,
            };
            var wire = TacSimContentPrCoordinator.BuildStagedPrFiles(new List<StagedContentFile> { withHist });
            Assert.AreEqual(2, wire.Count);
            Assert.AreEqual("crates/tacsim/content/world/ceres_freeport-v2.json", wire[1].path);

            var rep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { withHist }, null, null, CleanPreflight());
            Assert.AreEqual(2, rep.PayloadFileCount);
            Assert.AreEqual(1, rep.HistoricalSnapshotCount);
            Assert.AreEqual("ready", rep.Verdict);

            string body = TacSimPrReadinessModel.ComposeStructuredPrBody(new List<StagedContentFile> { withHist }, rep);
            Assert.IsTrue(body.Contains("### File Risk & Semantic Changes"));
            Assert.IsTrue(body.Contains("`crates/tacsim/content/world/ceres_freeport.json`"));

            // Duplicate repo path blocked
            var dupA = new StagedContentFile
            {
                Id = "pack.a",
                RepoPath = "units/dup.json",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""pack.a"", ""version"": 1 }, ""entries"": {} }"),
                IsChecked = true,
            };
            var dupB = new StagedContentFile
            {
                Id = "pack.b",
                RepoPath = "units/dup.json",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""pack.b"", ""version"": 1 }, ""entries"": {} }"),
                IsChecked = true,
            };
            var dupRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { dupA, dupB });
            Assert.AreEqual("blocked", dupRep.Verdict);
            Assert.Contains("crates/tacsim/content/units/dup.json", dupRep.DuplicatePaths);

            // Empty Rhai blocked
            var emptyRhai = new StagedContentFile
            {
                Id = "minds/empty.rhai",
                RepoPath = "minds/empty.rhai",
                CurrentDoc = JsonNode.Parse(@"{ ""kind"": ""mind_script"", ""source"": ""   "" }"),
                IsChecked = true,
            };
            var rhaiRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { emptyRhai });
            Assert.AreEqual("blocked", rhaiRep.Verdict);
            Assert.AreEqual(1, rhaiRep.InvalidContentPaths.Count);

            // Smart PR metadata suggestion parity
            var metaSingle = TacSimPrReadinessModel.SuggestPrMetadata(new List<StagedContentFile> { dupA });
            Assert.AreEqual("feat(unit): add dup", metaSingle.Title);
            Assert.AreEqual("unit-dup-add", metaSingle.BranchSlug);

            var metaBatch = TacSimPrReadinessModel.SuggestPrMetadata(new List<StagedContentFile> { withHist, dupA });
            Assert.AreEqual("feat(content): update ceres_freeport and 1 other file", metaBatch.Title);
            Assert.AreEqual("ceres-freeport-station-unit", metaBatch.BranchSlug);

            // Non-object manifest, zero manifest version, and atlas/neighborhood station family parity
            var badManifest = new StagedContentFile
            {
                Id = "broken.manifest",
                RepoPath = "units/broken.json",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": ""bad"", ""entries"": {} }"),
                IsChecked = true,
            };
            Assert.AreEqual("blocked", TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { badManifest }).Verdict);

            var zeroVer = new StagedContentFile
            {
                Id = "zero.ver",
                RepoPath = "units/zero.json",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.zero"", ""version"": 0 }, ""entries"": {} }"),
                IsChecked = true,
            };
            Assert.AreEqual("blocked", TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { zeroVer }).Verdict);

            var stationEdit = new StagedContentFile
            {
                Id = "neighborhood.ceres_freeport",
                RepoPath = "atlas/neighborhood.ceres_freeport.json",
                BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4 }, ""entries"": {} }",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 5 }, ""entries"": {} }"),
                IsChecked = true,
            };
            var stMeta = TacSimPrReadinessModel.SuggestPrMetadata(new List<StagedContentFile> { stationEdit });
            Assert.AreEqual("feat(station): update ceres_freeport", stMeta.Title);
            Assert.AreEqual("station-ceres-freeport-update", stMeta.BranchSlug);

            // Regular Rhai script starting with `{` block does not throw or trigger JSON wrapper block
            var blockRhai = new StagedContentFile
            {
                Id = "minds/block.rhai",
                RepoPath = "minds/block.rhai",
                CurrentDoc = JsonNode.Parse(@"{ ""kind"": ""mind_script"", ""source"": ""{ let x = 1; }\nfn think() {}"" }"),
                IsChecked = true,
            };
            var blockRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { blockRhai }, null, null, CleanPreflight());
            Assert.AreEqual(0, blockRep.InvalidContentPaths.Count);
            Assert.AreEqual("ready", blockRep.Verdict);

            // B-67: any arbitrary JSON object on a .rhai path is blocked
            var objRhai = new StagedContentFile
            {
                Id = "minds/obj.rhai",
                RepoPath = "minds/obj.rhai",
                CurrentDoc = JsonNode.Parse(@"{ ""arbitrary"": 42 }"),
                IsChecked = true,
            };
            Assert.AreEqual("blocked", TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { objRhai }).Verdict);

            // B-113: TotalBytes measures serialized JSON request body (including escaping overhead)
            var quotesDoc = JsonNode.NewObject();
            quotesDoc["note"] = JsonNode.FromString(new string('"', 4000));
            var quotesFile = new StagedContentFile
            {
                Id = "tacsim.pack.quotes",
                RepoPath = "units/quotes.json",
                BaselinePrettyJson = @"{ ""note"": ""old"" }",
                CurrentDoc = quotesDoc,
                IsChecked = true,
            };
            var quotesRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { quotesFile });
            Assert.Greater(quotesRep.TotalBytes, 8000);

            // B-118: truncated semantic diff (> 60 changes) elevates file risk to high even for prose-only keys
            var baseBig = JsonNode.NewObject();
            var nextBig = JsonNode.NewObject();
            var bEnt = JsonNode.NewObject();
            var nEnt = JsonNode.NewObject();
            for (int k = 0; k < 75; k++)
            {
                var bo = JsonNode.NewObject(); bo["note"] = JsonNode.FromString("old " + k); bEnt["k" + k] = bo;
                var no = JsonNode.NewObject(); no["note"] = JsonNode.FromString("new " + k); nEnt["k" + k] = no;
            }
            baseBig["entries"] = bEnt;
            nextBig["entries"] = nEnt;
            var truncFile = new StagedContentFile
            {
                Id = "tacsim.pack.trunc",
                RepoPath = "units/trunc.json",
                BaselinePrettyJson = baseBig.ToPrettyJson(),
                CurrentDoc = nextBig,
                IsChecked = true,
            };
            var truncRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { truncFile }, null, null, CleanPreflight());
            Assert.AreEqual("high", truncRep.HighestRisk);

            // Unchanged file tracking for one-click pruning
            var noopFile = new StagedContentFile
            {
                Id = "tacsim.pack.noop",
                RepoPath = "units/noop.json",
                BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.pack.noop"", ""version"": 1 }, ""entries"": {} }",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.noop"", ""version"": 1 }, ""entries"": {} }"),
                IsChecked = true,
            };
            var noopRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { noopFile }, null, null, CleanPreflight());
            Assert.AreEqual(1, noopRep.UnchangedFileIds.Count);
            Assert.AreEqual("tacsim.pack.noop", noopRep.UnchangedFileIds[0]);
            Assert.IsTrue(noopRep.Gates.Exists(g => g.Id == "diffs" && g.Status == "warn"));
        }

        [Test]
        public void Modal_WorkspaceReleasePrepAndVersionCascade_WorksEndToEnd()
        {
            var modalGo = new UnityEngine.GameObject("PrReleasePrepModalTest");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                var stBase = JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.ceres_freeport"",""version"":4,""requires"":[]},""entries"":{""room.c01"":{""def"":{""name"":""Old""}}}}");
                var stEdit = JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.ceres_freeport"",""version"":4,""requires"":[]},""entries"":{""room.c01"":{""def"":{""name"":""Dock 5’s 'Rim'""}}}}");
                var castBase = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.ceres_freeport"",""version"":1,""requires"":[{""id"":""neighborhood.ceres_freeport"",""version"":4}]},""entries"":{""npc.a"":{""def"":{""name"":""A""}}}}");
                var castEdit = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.ceres_freeport"",""version"":1,""requires"":[{""id"":""neighborhood.ceres_freeport"",""version"":4}]},""entries"":{""npc.a"":{""def"":{""name"":""A2""}}}}");
                var noopDoc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.noop"",""version"":1,""requires"":[]},""entries"":{}}");

                modal.Workspace.StageEdit("neighborhood.ceres_freeport", "world/neighborhood.ceres_freeport.json", stBase, stEdit, latchedVersion: 4);
                modal.Workspace.StageEdit("tacsim.cast.ceres_freeport", "cast/ceres_freeport.json", castBase, castEdit);
                modal.Workspace.StageEdit("tacsim.pack.noop", "units/noop.json", noopDoc, noopDoc);

                var before = modal.AnalyzeWorkspaceReleasePrep();
                Assert.IsTrue(before.NeedsAutoPrep);
                CollectionAssert.AreEqual(new[] { "neighborhood.ceres_freeport", "tacsim.cast.ceres_freeport" }, before.LatchedNeedsBumpIds);
                CollectionAssert.AreEqual(new[] { "neighborhood.ceres_freeport" }, before.LatchedNeedsSnapshotIds);
                Assert.AreEqual(1, before.ProjectedDriftedPinCount);
                CollectionAssert.AreEqual(new[] { "tacsim.pack.noop" }, before.UnchangedPrunableIds);

                var res = modal.TriggerPrepareWorkspaceForPr();
                Assert.IsTrue(res.Prepared);
                Assert.AreEqual(1, res.PrunedIds.Count);
                Assert.AreEqual(2, res.BumpedVersions.Count);
                Assert.AreEqual(5, res.BumpedVersions[0].ToVersion);
                Assert.AreEqual(2, res.BumpedVersions[1].ToVersion);
                Assert.AreEqual(1, res.SnapshotsEnabledIds.Count);
                Assert.AreEqual(1, res.PinsSyncedCount);
                Assert.AreEqual(2, modal.Workspace.Count);
                Assert.AreEqual(5, modal.Workspace.Get("neighborhood.ceres_freeport").CurrentDoc["manifest"].Int("version", 0));
                Assert.IsTrue(modal.Workspace.Get("neighborhood.ceres_freeport").PreserveHistorical);
                Assert.AreEqual(5, modal.Workspace.Get("tacsim.cast.ceres_freeport").CurrentDoc["manifest"]["requires"][0].Int("version", 0));
                Assert.IsNotNull(modal.LastWorkspaceReleasePrep);
                Assert.IsFalse(modal.LastWorkspaceReleasePrep.NeedsAutoPrep);
                Assert.AreEqual(100, modal.LastWorkspaceReleasePrep.PrepScore);
                StringAssert.Contains("Prepared PR workspace", modal.StatusMessage);

                var second = modal.TriggerPrepareWorkspaceForPr();
                Assert.IsFalse(second.Prepared);

                // PR Wave Planner via modal produces stacked station -> cast waves
                var wavePlan = modal.PlanWorkspacePrWaves(maxFilesPerWave: 4);
                Assert.IsNotNull(modal.LastPrWavePlan);
                Assert.AreEqual(2, wavePlan.TotalFiles);
                Assert.AreEqual(2, wavePlan.TotalWaves);
                Assert.AreEqual(1, wavePlan.IndependentWaveCount);
                Assert.AreEqual(1, wavePlan.StackedWaveCount);
                Assert.AreEqual(100, wavePlan.PlanScore);
                Assert.AreEqual("content/wave-1-station", wavePlan.Waves[1].BaseBranch);
                StringAssert.Contains("PR Wave Plan: advice score 100%", modal.StatusMessage);

                // Stacked PR Wave Script & Manifest Exporter via modal (PR 272)
                var stackExp = modal.BuildWorkspacePrWaveStackExport(maxFilesPerWave: 4);
                Assert.IsNotNull(modal.LastPrWaveStackExport);
                Assert.AreEqual(2, stackExp.TotalWaves);
                Assert.AreEqual(2, stackExp.UnsignedTotalCount);
                Assert.IsFalse(stackExp.ReadyToExecute);
                StringAssert.Contains("# [blocked]", stackExp.BashScript);
                StringAssert.Contains("PR Wave Stack Export: advice score", modal.StatusMessage);

                modal.Workspace.Get("neighborhood.ceres_freeport").IsChecked = true;
                modal.Workspace.Get("tacsim.cast.ceres_freeport").IsChecked = true;
                var signedExp = modal.BuildWorkspacePrWaveStackExport(maxFilesPerWave: 4);
                Assert.IsTrue(signedExp.ReadyToExecute);
                Assert.AreEqual(2, signedExp.ExecutableWaveCount);
                Assert.AreEqual(100, signedExp.ExportScore);
                StringAssert.Contains("git checkout -B 'content/wave-2-cast' 'content/wave-1-station'", signedExp.BashScript);
                StringAssert.Contains("Start-Sleep -Seconds 3", signedExp.PowershellScript);
                // B-183: a clean checkout has none of the edits, so the scripts bring them, snapshots included.
                const string snapshot = "crates/tacsim/content/world/neighborhood.ceres_freeport-v4.json";
                CollectionAssert.Contains(signedExp.Steps[0].SourcePaths, snapshot);
                // 53a, B-044 and B-045: they come as a bundle with the baselines, and the program puts it into the checkout.
                // Windows PowerShell reads such a script as ANSI text, and the author may have to edit the bundle in it.
                var bundle = Regex.Match(signedExp.PowershellScript, @"\[IO\.File\]::WriteAllText\(\$bundle, '(\{[\x20-\x7e]+\})'\)\n(.*)\ngit add -- ");
                Assert.AreEqual(TacSimContentPrCoordinator.ContentPrProgram + " apply $bundle .; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }", bundle.Groups[2].Value);
                var files = JsonNode.Parse(bundle.Groups[1].Value.Replace("''", "'"))["files"];
                Assert.AreEqual(64, files[0].Str("baseline_sha256").Length);
                StringAssert.Contains("Dock 5\\u2019s ''Rim''", bundle.Groups[1].Value);
                StringAssert.Contains("Dock 5’s 'Rim'", files[0].Str("content"));
                Assert.AreEqual(snapshot, files[1].Str("path"));
                StringAssert.Contains($"> \"$bundle\"\n{TacSimContentPrCoordinator.ContentPrProgram} apply \"$bundle\" .\ngit add -- ", signedExp.BashScript);
                // The program moves the pins too, and each commit says who wrote it (Q-53-23).
                foreach (string script in new[] { signedExp.BashScript, signedExp.PowershellScript })
                {
                    Assert.AreEqual(2, Regex.Matches(script, "^git add -- .*'crates/tacsim/content/shipped.json'", RegexOptions.Multiline).Count);
                    Assert.AreEqual(2, Regex.Matches(script, "^git commit -m '[^\n]*' -m 'Written in the Content Studio by: nobody named'", RegexOptions.Multiline).Count);
                }
                Assert.AreEqual("Written in the Content Studio by: Mira O'Dell", TacSimContentPrCoordinator.WrittenBy(" Mira \n O'Dell "));
                // A wave that is refused stops the script with nothing pushed, so the script can be run again.
                foreach (string script in new[] { signedExp.BashScript, signedExp.PowershellScript })
                {
                    var order = new List<string>();
                    foreach (Match m in Regex.Matches(script, "^(git commit|git push|gh pr create) ", RegexOptions.Multiline)) order.Add(m.Groups[1].Value);
                    CollectionAssert.AreEqual(new[] { "git commit", "git commit", "git push", "gh pr create", "git push", "gh pr create" }, order);
                }
                StringAssert.Contains("\"schema\": \"tacsim.studio.pr_wave_stack.v1\"", signedExp.ManifestJson);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modalGo);
            }
        }

        // The web test of the same name holds the same rows (`pr-readiness.test.ts`).
        [Test]
        public void AChangedTextUnderTheVersionThatShipsBlocks_AndPrepareRaisesIt()
        {
            StagedContentFile Staged(string id, string path, string before, string after) =>
                new StagedContentFile { Id = id, RepoPath = path, BaselinePrettyJson = before, CurrentDoc = JsonNode.Parse(after), IsChecked = true };
            const string pack = @"{ ""manifest"": { ""id"": ""tacsim.pack.unlatched"", ""version"": 3, ""requires"": [] }, ""entries"": { ""a"": { ""note"": ""old"" } } }";
            var files = new List<StagedContentFile>
            {
                Staged("tacsim.pack.unlatched", "units/unlatched.json", pack, pack.Replace("old", "new")),
                Staged("market/goods.json", "market/goods.json", @"{ ""version"": 10, ""price"": 4 }", @"{ ""version"": 10, ""price"": 5 }"),
                // No pin holds this one, so its version may stay.
                Staged("market/workshop_tariff.json", "market/workshop_tariff.json", @"{ ""version"": 1, ""rate"": 4 }", @"{ ""version"": 1, ""rate"": 5 }"),
            };
            StudioPrReadinessGate GateOf(List<StagedContentFile> staged) =>
                TacSimPrReadinessModel.Evaluate(staged).Gates.Find(g => g.Id == "version");
            Assert.AreEqual("block", GateOf(files).Status);
            StringAssert.Contains("tacsim.pack.unlatched ships at version 3; market/goods.json ships at version 10.", GateOf(files).Detail);
            // A new text keeps its version.
            Assert.AreEqual("pass", GateOf(new List<StagedContentFile> { files[2], Staged("tacsim.pack.unlatched", "units/unlatched.json", string.Empty, pack) }).Status);

            var res = TacSimPrReadinessModel.PrepareWorkspaceForPr(files);
            Assert.AreEqual(2, res.BumpedVersions.Count);
            Assert.AreEqual(11, res.Files.Find(f => f.Id == "market/goods.json").CurrentDoc.Int("version", 0));
            Assert.AreEqual(4, res.Files.Find(f => f.Id == "tacsim.pack.unlatched").CurrentVersion);
            Assert.AreEqual("pass", GateOf(res.Files).Status);
            Assert.IsFalse(TacSimPrReadinessModel.PrepareWorkspaceForPr(res.Files).Prepared);
        }

        [Test]
        public void B183_EveryRequiredWaveIsUnderTheOneThatNeedsThem()
        {
            StagedContentFile Pack(string id, string repoPath, string requires = "") => new StagedContentFile
            {
                Id = id,
                RepoPath = repoPath,
                CurrentDoc = JsonNode.Parse($@"{{""manifest"":{{""id"":""{id}"",""version"":1,""requires"":[{requires}]}},""entries"":{{}}}}"),
                IsChecked = true,
            };
            var files = new List<StagedContentFile>
            {
                Pack("tacsim.arena.solo", "arenas/solo.json"),
                Pack("tacsim.cast.a", "cast/a.json"),
                Pack("region.b", "atlas/region.b.json"),
                Pack("tacsim.quests.c", "quests/c.json", @"{""id"":""tacsim.cast.a"",""version"":1},{""id"":""region.b"",""version"":1}"),
            };
            var plan = TacSimPrReadinessModel.PlanWorkspacePrWaves(files);
            var under = new List<string>();
            for (var w = plan.Waves.Find(x => x.FileIds.Contains("tacsim.quests.c")); w != null; w = plan.Waves.Find(x => x.SuggestedBranch == w.BaseBranch))
                under.AddRange(w.FileIds);
            CollectionAssert.AreEquivalent(new[] { "tacsim.quests.c", "region.b", "tacsim.cast.a" }, under);
            Assert.AreEqual("main", plan.Waves.Find(w => w.FileIds.Contains("tacsim.arena.solo")).BaseBranch);
            Assert.AreEqual(2, plan.IndependentWaveCount);
            Assert.AreEqual(2, plan.StackedWaveCount);

            // A wave on a blocked one cannot run either.
            files[2].IsChecked = false;
            var exp = TacSimPrReadinessModel.BuildWorkspacePrWaveStackExport(files);
            Assert.IsFalse(exp.Steps.Find(s => s.FileIds.Contains("tacsim.quests.c")).Executable);
            Assert.IsTrue(exp.Steps.Find(s => s.FileIds.Contains("tacsim.arena.solo")).Executable);
            StringAssert.Contains("which is blocked.", exp.BashScript);
        }

        [Test]
        public void B047_PinThatMissesAStagedVersionBlocks()
        {
            StudioPrReadinessGate Gate(int pin)
            {
                var ws = new ContentWorkspaceChangeSet();
                ws.StageEdit("tacsim.lane.up", "lane/up.json",
                    JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.up"",""version"":1,""requires"":[]}}"),
                    JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.up"",""version"":2,""requires"":[]}}"));
                ws.StageEdit("tacsim.cast.dep", "cast/dep.json",
                    JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.dep"",""version"":1,""requires"":[{""id"":""tacsim.lane.up"",""version"":1}]}}"),
                    JsonNode.Parse($@"{{""manifest"":{{""id"":""tacsim.cast.dep"",""version"":2,""requires"":[{{""id"":""tacsim.lane.up"",""version"":{pin}}}]}}}}"));
                return TacSimPrReadinessModel.Evaluate(ws.GetAllFiles()).Gates.Find(g => g.Id == "dag");
            }
            Assert.AreEqual("block", Gate(1).Status);
            Assert.That(Gate(1).Detail, Does.Contain("tacsim.cast.dep pins tacsim.lane.up@1, staged is 2"));
            Assert.AreEqual("pass", Gate(2).Status);

            // The pinned pack is not staged, so the pin must not be older than the repository's version of it.
            StudioPrReadinessGate Alone(int pin)
            {
                var ws = new ContentWorkspaceChangeSet();
                ws.StageEdit("tacsim.cast.dep", "cast/dep.json", null,
                    JsonNode.Parse($@"{{""manifest"":{{""id"":""tacsim.cast.dep"",""version"":2,""requires"":[{{""id"":""tacsim.lane.up"",""version"":{pin}}}]}}}}"));
                var packs = new[] { new StudioPackSummary { Id = "tacsim.lane.up", RepoPath = "lane/up.json", Version = 2 } };
                return TacSimPrReadinessModel.Evaluate(ws.GetAllFiles(), packs).Gates.Find(g => g.Id == "dag");
            }
            Assert.AreEqual("block", Alone(1).Status);
            Assert.That(Alone(1).Detail, Does.Contain("tacsim.cast.dep pins tacsim.lane.up@1, the repository has 2"));
            Assert.AreEqual("pass", Alone(2).Status);
        }

        [Test]
        public void APinThatTheBuildDoesNotKnowIsLeftToThePreflightAndNeverLowered()
        {
            // A pull request with up@3 is merged, and the server is still the build with up@2. The author
            // then edits the pack that pins it, from the base branch's text.
            string Pack(int version, string note) =>
                $@"{{""manifest"":{{""id"":""tacsim.cast.dep"",""version"":{version},""requires"":[{{""id"":""tacsim.lane.up"",""version"":3}}]}},""entries"":{{""note"":""{note}""}}}}";
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.cast.dep", "cast/dep.json", null, JsonNode.Parse(Pack(3, "edited")));
            ws.Rebase("cast/dep.json", Pack(2, "merged"));
            var upText = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.up"",""version"":3,""requires"":[]}}");
            var other = new ContentWorkspaceChangeSet();
            other.StageEdit("tacsim.lane.up", "lane/up.json", upText, upText);
            var merged = other.Get("tacsim.lane.up");
            // A pack that only the running world has is listed at the world's version.
            var trial = ContentStudioCatalog.Parse(JsonNode.Parse(
                @"{""packs"":[{""id"":""tacsim.lane.up"",""repo_path"":""lane/up.json"",""version"":3,""live_only"":true}]}")).Packs;
            var built = new List<StudioPackSummary>
            {
                new StudioPackSummary { Id = "tacsim.lane.up", RepoPath = "lane/up.json", Version = 2 },
            };
            foreach (var packs in new[] { built, trial })
            {
                StudioPrReadinessGate Gate(ContentPrPreflightResponse preflight) =>
                    TacSimPrReadinessModel.Evaluate(ws.GetAllFiles(), packs, null, preflight).Gates.Find(g => g.Id == "dag");
                Assert.AreEqual("warn", Gate(null).Status);
                Assert.That(Gate(null).Detail, Does.Contain("tacsim.cast.dep pins tacsim.lane.up@3"));
                Assert.AreEqual("warn", Gate(new ContentPrPreflightResponse { Ok = false, HasErrors = true }).Status);
                Assert.AreEqual("pass", Gate(new ContentPrPreflightResponse { Ok = true }).Status);
                Assert.AreEqual(0, TacSimPackDependencyDagModel.SyncStagedRequiresVersions(ws, packs, out _));
                Assert.AreEqual(0, TacSimPrReadinessModel.AnalyzeReleasePrep(ws.GetAllFiles(), packs).ProjectedDriftedPinCount);
                // The merged pack is still staged, and leaves because the base branch has the same text.
                var withMerged = new List<StagedContentFile>(ws.GetAllFiles()) { merged };
                var prep = TacSimPrReadinessModel.PrepareWorkspaceForPr(withMerged, packs);
                CollectionAssert.AreEqual(new[] { merged.Id }, prep.PrunedIds);
                Assert.AreEqual(0, prep.UpdatedDocs.Count);
            }
        }

        [Test]
        public void AManifestWithTheDigestsOfOtherFilesBlocks()
        {
            const string stem = "minds/house/new";
            const string script = "fn think(v, c) {}";
            var envelope = JsonNode.Parse(@"{""schema"":{""sections"":[]}}");
            StudioPrReadinessGate Gate(string source, string env, bool alone = false)
            {
                var ws = new ContentWorkspaceChangeSet();
                if (!alone)
                {
                    var doc = JsonNode.Parse(@"{""kind"":""mind_script"",""repo_path"":""minds/house/new.rhai""}");
                    doc["source"] = JsonNode.FromString(script);
                    ws.StageEdit(stem + ".rhai", stem + ".rhai", null, doc);
                    ws.StageEdit(stem + ".envelope.json", stem + ".envelope.json", null, envelope);
                }
                ws.StageEdit(stem + ".manifest.json", stem + ".manifest.json", null,
                    JsonNode.Parse($@"{{""source_sha256"":""{source}"",""envelope_sha256"":""{env}""}}"));
                return TacSimPrReadinessModel.Evaluate(ws.GetAllFiles()).Gates.Find(g => g.Id == "doctrine");
            }
            // The pins are over the files that the pull request writes.
            string right = TacSimMindEnvelopeModel.ComputeSha256HexUtf8(script + "\n");
            string rightEnvelope = TacSimMindEnvelopeModel.ComputeSha256HexUtf8(envelope.ToPrettyJson() + "\n");
            string wrong = new string('0', 64);
            Assert.AreEqual("pass", Gate(right, rightEnvelope).Status);
            Assert.AreEqual("block", Gate(wrong, rightEnvelope).Status);
            Assert.That(Gate(wrong, rightEnvelope).Detail, Does.Contain($"needs source_sha256 {right} for minds/house/new.rhai"));
            Assert.That(Gate(right, wrong).Detail, Does.Contain("needs envelope_sha256"));
            Assert.AreEqual("pass", Gate(wrong, wrong, true).Status);
        }
    }
}
