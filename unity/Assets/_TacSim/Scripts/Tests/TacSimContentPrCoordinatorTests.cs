using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimContentPrCoordinatorTests
    {
        [Test]
        public void ComputeUnifiedDiff_ProducesAccurateLineDiffAndStats()
        {
            string before = "{\n  \"label\": \"Dray\",\n  \"dry_mass_t\": 240\n}\n";
            string after = "{\n  \"label\": \"Dray Mk2\",\n  \"dry_mass_t\": 240,\n  \"berths\": 3\n}\n";

            var diff = TacSimContentPrCoordinator.ComputeUnifiedDiff(before, after, "units/dray.json");
            Assert.AreEqual(3, diff.Added);
            Assert.AreEqual(2, diff.Removed);
            Assert.That(diff.UnifiedText, Does.Contain("--- a/crates/tacsim/content/units/dray.json"));
            Assert.That(diff.UnifiedText, Does.Contain("-\"label\": \"Dray\"").Or.Contain("-  \"label\": \"Dray\""));
            Assert.That(diff.UnifiedText, Does.Contain("+  \"label\": \"Dray Mk2\""));
            Assert.That(diff.UnifiedText, Does.Contain("+  \"berths\": 3"));
        }

        /// <summary>The web test feeds such patches to git (B-396).</summary>
        [Test]
        public void ComputeUnifiedDiff_CountsTheContextInTheHunk()
        {
            string path = "crates/tacsim/content/minds/m.rhai";
            var middle = TacSimContentPrCoordinator.ComputeUnifiedDiff("a\nb\nc\nd\ne\nf\n\nh\n", "a\nb\nc\nd\nE\nE2\nf\n\nh\n", "minds/m.rhai");
            Assert.AreEqual(
                "--- a/" + path + "\n+++ b/" + path + "\n@@ -2,7 +2,8 @@\n b\n c\n d\n-e\n+E\n+E2\n f\n \n h\n",
                middle.UnifiedText);
            var added = TacSimContentPrCoordinator.ComputeUnifiedDiff("", "a\nb\n", "minds/m.rhai");
            Assert.AreEqual("--- /dev/null\n+++ b/" + path + "\n@@ -0,0 +1,2 @@\n+a\n+b\n", added.UnifiedText);
            // R1-09-08: a file of one blank line is there, and has that line.
            var blank = TacSimContentPrCoordinator.ComputeUnifiedDiff("\n", "a\n", "minds/m.rhai");
            Assert.AreEqual("--- a/" + path + "\n+++ b/" + path + "\n@@ -1,1 +1,1 @@\n-\n+a\n", blank.UnifiedText);
        }

        [Test]
        public void BuildSetAndParseAnswers_RoundTripsCleanly()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit(
                "tacsim.pack.dray",
                "units/dray.json",
                JsonNode.Parse(@"{""label"":""Dray""}"),
                JsonNode.Parse(@"{""label"":""Dray Mk2""}"));

            var set = JsonNode.Parse(TacSimContentPrCoordinator.BuildOfflineBundleJson(
                ws,
                "Mira Okonkwo-Vance",
                "dray-mk2",
                "feat(content): upgrade Dray",
                "Edited in Unity Content Studio",
                "main"));

            Assert.AreEqual(1, set.Int("schema"));
            Assert.AreEqual("Mira Okonkwo-Vance", set.Str("author"));
            Assert.AreEqual("content-studio/dray-mk2", set.Str("branch"));
            Assert.AreEqual(1, set["files"].Count);
            Assert.AreEqual("crates/tacsim/content/units/dray.json", set["files"][0].Str("path"));

            var prResp = ContentPrResponse.Parse(JsonNode.Parse(@"{
                ""ok"": true,
                ""dry_run"": false,
                ""branch"": ""content-studio/dray-mk2"",
                ""base_branch"": ""main"",
                ""commit_sha"": ""deadbeef1234"",
                ""files_changed"": [""crates/tacsim/content/units/dray.json""],
                ""pushed"": true,
                ""pr_url"": ""https://github.com/conclavio/rustmush/pull/9999""
            }"));
            Assert.IsTrue(prResp.Ok);
            Assert.IsTrue(prResp.Pushed);
            Assert.AreEqual("https://github.com/conclavio/rustmush/pull/9999", prResp.PrUrl);
            Assert.AreEqual(1, prResp.FilesChanged.Count);
            Assert.That(prResp.Describe(), Does.StartWith("Opened PR on content-studio/dray-mk2"));

            // 53a, B-225: a push whose pull request could not be opened is neither a success nor a failure.
            var pushedOnly = ContentPrResponse.Parse(JsonNode.Parse(@"{
                ""ok"": true,
                ""branch"": ""content-studio/dray-mk2-1a2b3c4d"",
                ""files_changed"": [""crates/tacsim/content/units/dray.json""],
                ""pushed"": true,
                ""pr_url"": null,
                ""pr_error"": ""gh pr create timed out after 60s"",
                ""next_command"": ""gh pr create --base 'main'"",
                ""notes"": [""`crates/tacsim/content/units/dray.json` is written whole""]
            }"));
            foreach (string part in new[] { "Pushed 1 file(s)", "timed out after 60s", "Next: gh pr create", "is written whole" })
                Assert.That(pushedOnly.Describe(), Does.Contain(part));
        }

        [Test]
        public void BuildPrAndPreflightPayloads_ExtractRawRhaiSourceAndPreferSignedDoc()
        {
            var ws = new ContentWorkspaceChangeSet();
            var rhaiBefore = JsonNode.Parse(@"{""kind"":""mind_script"",""repo_path"":""minds/kirkwood_picket.rhai"",""source"":""fn think(s) { trace(\""v1\""); }""}");
            var rhaiAfter = JsonNode.Parse(@"{""kind"":""mind_script"",""repo_path"":""minds/kirkwood_picket.rhai"",""source"":""fn think(s) { trace(\""v2\""); }""}");
            ws.StageEdit("minds/kirkwood_picket.rhai", "minds/kirkwood_picket.rhai", rhaiBefore, rhaiAfter);

            var unitBefore = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.dray"",""digest"":""0000""},""entries"":{}}");
            var unitDraft = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.dray"",""digest"":""unsigned""},""entries"":{}}");
            var unitSigned = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.dray"",""digest"":""signed_sha256""},""entries"":{}}");
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", unitBefore, unitDraft);
            ws.Get("tacsim.pack.dray").SignedDoc = unitSigned;

            var files = TacSimContentPrCoordinator.BuildPreflightFiles(ws.GetAllFiles());
            Assert.AreEqual(2, files.Count);

            string rhaiContent = string.Empty;
            string unitContent = string.Empty;
            for (int i = 0; i < files.Count; i++)
            {
                string p = files[i].Str("path", string.Empty);
                if (p.EndsWith(".rhai")) rhaiContent = files[i].Str("content", string.Empty);
                if (p.EndsWith("dray.json")) unitContent = files[i].Str("content", string.Empty);
            }
            Assert.AreEqual("fn think(s) { trace(\"v2\"); }\n", rhaiContent);
            Assert.IsFalse(rhaiContent.Contains("mind_script"));
            Assert.IsTrue(unitContent.Contains("signed_sha256"));

            string rhaiBaseSha = string.Empty;
            bool hasLegacyBaseContent = false;
            for (int i = 0; i < files.Count; i++)
            {
                if (files[i].Str("path", string.Empty).EndsWith(".rhai"))
                {
                    rhaiBaseSha = files[i].Str("baseline_sha256", string.Empty);
                    hasLegacyBaseContent = files[i].ContainsKey("baseline_content");
                }
            }
            Assert.IsFalse(hasLegacyBaseContent, "B-113: preflight should send baseline_sha256 instead of duplicating baseline_content.");
            Assert.AreEqual(
                TacSimContentPrCoordinator.ComputeSha256Hex("fn think(s) { trace(\"v1\"); }\n"),
                rhaiBaseSha);
        }

        [Test]
        public void HistoricalSnapshotsAndRawBaselines_UseCanonicalD34PathsAndNeverCrash()
        {
            Assert.AreEqual("crates/tacsim/content/units/dray.json", TacSimContentPrCoordinator.FullRepoPath("\\units\\dray.json"));
            Assert.AreEqual("relays/luna_ceres-v3.json", TacSimContentPrCoordinator.HistoricalSnapshotPath("relays/luna_ceres.json", 3));
            Assert.AreEqual("passengers/stickney_v2.json", TacSimContentPrCoordinator.HistoricalSnapshotPath("passengers/stickney.json", 2));
            Assert.AreEqual(
                "crates/tacsim/content/passengers/stickney_v4.json",
                TacSimContentPrCoordinator.HistoricalSnapshotPath("crates\\tacsim\\content\\passengers\\stickney.json", 4));

            var rawBaselineStage = new StagedContentFile
            {
                Id = "minds/picket.rhai",
                RepoPath = "minds/picket.rhai",
                BaselinePrettyJson = "fn think(v) { hold(); }",
                CurrentDoc = JsonNode.Parse(@"{""kind"":""mind_script"",""source"":""fn think(v) { fire(); }""}"),
                LatchedVersion = 1,
                PreserveHistorical = true,
            };

            var staged = TacSimContentPrCoordinator.BuildStagedPrFiles(new[] { rawBaselineStage });
            Assert.AreEqual(2, staged.Count);
            Assert.AreEqual("crates/tacsim/content/minds/picket.rhai-v1.json", staged[1].path);
            Assert.AreEqual("fn think(v) { hold(); }\n", staged[1].content);

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("minds/picket.rhai", "minds/picket.rhai", null, rawBaselineStage.CurrentDoc);
            ws.Get("minds/picket.rhai").BaselinePrettyJson = "fn think(v) { hold(); }";
            var files = TacSimContentPrCoordinator.BuildPreflightFiles(ws.GetAllFiles());
            Assert.AreEqual(
                TacSimContentPrCoordinator.ComputeSha256Hex("fn think(v) { hold(); }\n"),
                files[0].Str("baseline_sha256", string.Empty));

            // New pack registration snippets, combined diff, and ClearWorkspace modal parity
            var ws2 = new ContentWorkspaceChangeSet();
            ws2.StageEdit("neighborhood.vesta", "atlas/neighborhood.vesta.json", null, JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.vesta""}}"));
            ws2.StageEdit("crates/mush-pixel/looks/vanguard.json", "crates/mush-pixel/looks/vanguard.json", null, JsonNode.Parse(@"{""label"":""Vanguard""}"));
            ws2.StageEdit("tacsim.pack.dray", "units/dray.json", JsonNode.Parse(@"{""label"":""Dray""}"), JsonNode.Parse(@"{""label"":""Dray Mk2""}"));

            var regSnippets = TacSimContentPrCoordinator.BuildNewPackRegistrationSummary(ws2.GetAllFiles());
            Assert.AreEqual(1, regSnippets.Count);
            Assert.AreEqual("neighborhood.vesta", regSnippets[0].id);
            Assert.That(regSnippets[0].snippet, Does.Contain("atlas/neighborhood.vesta.json"));

            string combined = TacSimContentPrCoordinator.BuildCombinedUnifiedDiff(ws2);
            Assert.That(combined, Does.Contain("atlas/neighborhood.vesta.json"));
            Assert.That(combined, Does.Contain("units/dray.json"));

            var modalGo = new UnityEngine.GameObject("TestModalClearWorkspace");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                modal.Workspace.StageEdit("neighborhood.vesta", "atlas/neighborhood.vesta.json", null, JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.vesta""}}"));
                Assert.AreEqual(1, modal.GetNewPackRegistrationSnippets().Count);
                Assert.IsFalse(string.IsNullOrEmpty(modal.BuildCombinedWorkspaceDiff()));
                modal.ClearWorkspace();
                Assert.AreEqual(0, modal.Workspace.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modalGo);
            }
        }

        [Test]
        public void AnAnswerIsReadOnlyWhenItIsAboutTheFilesOfTheWorkspace()
        {
            // `an_answer_says_which_files_it_is_about` in crates/mush-content-pr holds the program to this hash.
            var files = JsonNode.Parse(@"[{""path"":""crates/tacsim/content/units/dray.json"",""content"":""{}\n""}]");
            Assert.AreEqual("65d084186999d3a2e2f50a1fca0bcbe536434063ce0d935b56077178977ff01c", TacSimContentPrCoordinator.FilesSha256(files));

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", JsonNode.Parse(@"{""label"":""Dray""}"), JsonNode.Parse(@"{""label"":""Dray Mk2""}"));
            string about = TacSimContentPrCoordinator.FilesSha256(TacSimContentPrCoordinator.BuildPreflightFiles(ws.GetAllFiles()));
            string text = $"{{\"ok\":true,\"files_sha256\":\"{about}\"}}\n";
            Assert.IsTrue(TacSimContentPrCoordinator.TryReadAnswer(text, ws, out var answer, out _));
            Assert.IsTrue(answer.Bool("ok"));

            foreach (string other in new[] { null, "", "no JSON", "[]", "{}" })
            {
                Assert.IsFalse(TacSimContentPrCoordinator.TryReadAnswer(other, ws, out _, out string none));
                Assert.That(none, Does.Contain("no answer of content-pr"));
            }
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", JsonNode.Parse(@"{""label"":""Dray""}"), JsonNode.Parse(@"{""label"":""Dray Mk3""}"));
            Assert.IsFalse(TacSimContentPrCoordinator.TryReadAnswer(text, ws, out _, out string error));
            Assert.That(error, Does.Contain("other files"));
        }

        [Test]
        public void B69_And_B147_CascadePreservesAuthorEditsAndSnapshotRoundTripsBaselineDoc()
        {
            var ws = new ContentWorkspaceChangeSet();
            var laneBase = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.ceres_phobos"",""version"":55,""requires"":[]},""entries"":{}}");
            var laneEdit = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.ceres_phobos"",""version"":56,""requires"":[]},""entries"":{}}");
            var relayBase = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.relay.luna_ceres"",""version"":46,""requires"":[{""id"":""tacsim.lane.ceres_phobos"",""version"":55}]},""entries"":{""note"":""shipped""}}");
            var relayEdit = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.relay.luna_ceres"",""version"":46,""requires"":[{""id"":""tacsim.lane.ceres_phobos"",""version"":55}]},""entries"":{""note"":""author edit""}}");
            ws.StageEdit("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", laneBase, laneEdit, 55);
            ws.StageEdit("tacsim.relay.luna_ceres", "relays/luna_ceres.json", relayBase, relayEdit, 46);

            ws.MarkChecked("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", laneEdit, "aaaa", System.Array.Empty<string>(), new[]
            {
                new CascadePackEntry
                {
                    Id = "tacsim.relay.luna_ceres",
                    RepoPath = "relays/luna_ceres.json",
                    Version = 47,
                    Digest = "bbbb",
                    Pack = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.relay.luna_ceres"",""version"":47,""requires"":[{""id"":""tacsim.lane.ceres_phobos"",""version"":56}]},""entries"":{""note"":""shipped""}}"),
                    Baseline = relayBase,
                }
            }, ws.RevisionOf("tacsim.lane.ceres_phobos"));

            var relay = ws.Get("tacsim.relay.luna_ceres");
            Assert.IsNotNull(relay);
            Assert.AreEqual("author edit", relay.CurrentDoc["entries"].Str("note"));
            Assert.AreEqual(47, relay.CurrentDoc["manifest"].Int("version"));
            Assert.AreEqual(56, relay.CurrentDoc["manifest"]["requires"][0].Int("version"));
            Assert.IsFalse(relay.IsChecked, "Merged dependent pack must require re-signing with author edits.");
            Assert.IsFalse(relay.IsCascade);
            Assert.That(relay.BaselinePrettyJson, Does.Contain("shipped"));

            // Snapshot export emits baselineDoc object alongside baselinePrettyJson for Web/Unity parity
            string snap = ws.ExportSnapshotJson();
            var parsedSnap = JsonNode.Parse(snap);
            Assert.IsTrue(parsedSnap["files"][0]["baselineDoc"].IsObject);
            var ws2 = new ContentWorkspaceChangeSet();
            Assert.IsTrue(ws2.ImportSnapshotJson(snap, out int restoredCount, out _));
            Assert.AreEqual(2, restoredCount);
        }

        [Test]
        public void PrPayloadVerifier_DetectsUnsafePaths()
        {
            var unsafeRep = TacSimContentPrCoordinator.VerifyPrFilePayloads(new[]
            {
                new PrPayloadFileEntry { Path = "crates/tacsim/content/../evil.json", Content = "{}\n" },
                new PrPayloadFileEntry { Path = "outside/hack.json", Content = "{}\n" },
                new PrPayloadFileEntry { Path = "crates/tacsim/content/units/bad.json", Content = "{ bad\n" },
            });
            Assert.IsFalse(unsafeRep.ReadyToSubmit);
            Assert.AreEqual(3, unsafeRep.ErrorCount);
            Assert.AreEqual("PATH_TRAVERSAL_OR_UNSAFE", unsafeRep.Findings[0].Code);
            Assert.AreEqual("PATH_OUTSIDE_ALLOWLIST", unsafeRep.Findings[1].Code);
            Assert.AreEqual("INVALID_JSON_SYNTAX", unsafeRep.Findings[2].Code);
        }

        // --- 53a, unit CS.7: the workspace keeps the author's work ---

        private static JsonNode PackDoc(string id, int version, string requires, string note = "")
        {
            return JsonNode.Parse($@"{{""manifest"":{{""id"":""{id}"",""version"":{version},""requires"":[{requires}],""digest"":""{new string('0', 64)}""}},""entries"":{{""note"":""{note}""}}}}");
        }

        private static string Pin(string id, int version) => $@"{{""id"":""{id}"",""version"":{version}}}";

        private static CascadePackEntry Cascade(JsonNode pack, JsonNode baseline, string digest)
        {
            string id = pack["manifest"].Str("id");
            return new CascadePackEntry { Id = id, RepoPath = $"cast/{id}.json", Digest = digest, Pack = pack, Baseline = baseline };
        }

        [Test]
        public void B044_TheSetSendsTheBaseline()
        {
            var ws = new ContentWorkspaceChangeSet();
            // `content_pr_takes_a_client_hash_of_whole_number_floats` in crates/mush-content-pr/tests holds
            // the program to this same document and hash.
            var doc = JsonNode.Parse(@"{ ""b"": [10.0, -0.5, 0.0, 12, 0.000063129, -1.5e-7, 2e22], ""a"": { ""9"": 1.25, ""10"": ""caf\u00e9"" } }");
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", doc, JsonNode.Parse(@"{""label"":""Dray Mk2""}"));
            var files = JsonNode.Parse(TacSimContentPrCoordinator.BuildOfflineBundleJson(ws, "Mira", "dray", "t", "b", "main"))["files"];
            Assert.AreEqual(1, files.Count);
            var file = files[0];
            Assert.AreEqual("crates/tacsim/content/units/dray.json", file.Str("path"));
            Assert.AreEqual("deb4a117b88c55182e3feea84bee06212918918f5b3355ce2b0a1c89a74490d2", file.Str("baseline_sha256"));
            Assert.That(file.Str("content"), Does.Contain("Dray Mk2"));
        }

        [Test]
        public void B046_SnapshotOfMoreThan32FilesIsRestored()
        {
            var ws = new ContentWorkspaceChangeSet();
            for (int i = 0; i < 40; i++)
                ws.StageEdit($"tacsim.pack.p{i}", $"units/p{i}.json", JsonNode.Parse(@"{""n"":0}"), JsonNode.Parse(@"{""n"":1}"));
            var restored = new ContentWorkspaceChangeSet();
            Assert.IsTrue(restored.ImportSnapshotJson(ws.ExportSnapshotJson(), out int count, out string error), error);
            Assert.AreEqual(40, count);
            Assert.AreEqual(ws.ExportSnapshotJson(), restored.ExportSnapshotJson());
        }

        [Test]
        public void B047_SecondCascadeKeepsThePinsOfTheFirst()
        {
            var ws = new ContentWorkspaceChangeSet();
            var dep = PackDoc("dep", 1, Pin("left", 1) + "," + Pin("right", 1));
            ws.StageEdit("left", "atlas/left.json", PackDoc("left", 1, ""), PackDoc("left", 2, ""));
            ws.StageEdit("right", "atlas/right.json", PackDoc("right", 1, ""), PackDoc("right", 2, ""));
            ws.MarkChecked("left", "atlas/left.json", PackDoc("left", 2, ""), "l", null,
                new[] { Cascade(PackDoc("dep", 2, Pin("left", 2) + "," + Pin("right", 1)), dep, "d1") }, ws.RevisionOf("left"));
            // The server knows only the shipped text, so its second answer still has the old `left` pin.
            ws.MarkChecked("right", "atlas/right.json", PackDoc("right", 2, ""), "r", null,
                new[] { Cascade(PackDoc("dep", 2, Pin("left", 1) + "," + Pin("right", 2)), dep, "d2") }, ws.RevisionOf("right"));

            var manifest = ws.Get("dep").CurrentDoc["manifest"];
            Assert.AreEqual(2, manifest["requires"][0].Int("version"));
            Assert.AreEqual(2, manifest["requires"][1].Int("version"));
            Assert.AreEqual(2, manifest.Int("version"));
            Assert.IsFalse(ws.Get("dep").IsChecked, "No server has signed this text yet.");
        }

        [Test]
        public void B047_RaisedVersionIsCarriedToTheStagedPacksThatPinIt()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("root", "atlas/root.json", PackDoc("root", 1, ""), PackDoc("root", 2, ""));
            ws.StageEdit("top", "cast/top.json", PackDoc("top", 5, Pin("mid", 1)), PackDoc("top", 5, Pin("mid", 1), "author's text"));
            ws.MarkChecked("root", "atlas/root.json", PackDoc("root", 2, ""), "r", null,
                new[] { Cascade(PackDoc("mid", 2, Pin("root", 2)), PackDoc("mid", 1, Pin("root", 1)), "m") }, ws.RevisionOf("root"));

            Assert.IsTrue(ws.Get("mid").IsChecked);
            var top = ws.Get("top");
            Assert.AreEqual(6, top.CurrentDoc["manifest"].Int("version"));
            Assert.AreEqual(2, top.CurrentDoc["manifest"]["requires"][0].Int("version"));
            Assert.AreEqual("author's text", top.CurrentDoc["entries"].Str("note"));
            Assert.IsFalse(top.IsChecked);
        }

        [Test]
        public void R10907_APinWhoseVersionIsWrittenLosesItsDigest()
        {
            string old = new string('a', 64);
            string Signed(string id, int version) => Pin(id, version).Replace("}", $@",""digest"":""{old}""}}");
            string Requires(ContentWorkspaceChangeSet set, string id) => set.Get(id).CurrentDoc["manifest"]["requires"].ToJson();
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("root", "atlas/root.json", PackDoc("root", 1, ""), PackDoc("root", 2, ""));
            ws.StageEdit("mid", "cast/mid.json", PackDoc("mid", 1, Signed("root", 1)), PackDoc("mid", 2, Signed("root", 1) + "," + Signed("other", 1)));
            ws.StageEdit("top", "cast/top.json", PackDoc("top", 1, Signed("mid", 1)), PackDoc("top", 2, Signed("mid", 1)));
            // The answer raises `mid`, and `top` must follow it.
            ws.MarkChecked("root", "atlas/root.json", PackDoc("root", 2, ""), "r", null,
                new[] { Cascade(PackDoc("mid", 2, Pin("root", 2)), PackDoc("mid", 1, Signed("root", 1)), "m") }, ws.RevisionOf("root"));
            // A pin that stays keeps its digest.
            Assert.AreEqual(JsonNode.Parse("[" + Pin("root", 2) + "," + Signed("other", 1) + "]").ToJson(), Requires(ws, "mid"));
            Assert.AreEqual(JsonNode.Parse("[" + Pin("mid", 2) + "]").ToJson(), Requires(ws, "top"));

            ws.StageEdit("mid", "cast/mid.json", PackDoc("mid", 1, ""), PackDoc("mid", 2, Signed("root", 2)));
            ws.Remove("root");
            Assert.AreEqual(JsonNode.Parse("[" + Pin("root", 1) + "]").ToJson(), Requires(ws, "mid"));

            ws.Remove("top");
            ws.StageEdit("mid", "cast/mid.json", PackDoc("mid", 1, ""), PackDoc("mid", 2, Signed("root", 1)));
            var held = new[] { new StudioPackSummary { Id = "root", RepoPath = "atlas/root.json", Version = 3 } };
            string raised = JsonNode.Parse("[" + Pin("root", 3) + "]").ToJson();
            var prepared = TacSimPrReadinessModel.PrepareWorkspaceForPr(ws.GetAllFiles(), held);
            Assert.AreEqual(raised, prepared.UpdatedDocs[0].NextDoc["manifest"]["requires"].ToJson());
            TacSimPackDependencyDagModel.SyncStagedRequiresVersions(ws, held, out int synced);
            Assert.AreEqual(1, synced);
            Assert.AreEqual(raised, Requires(ws, "mid"));
        }

        [Test]
        public void B047_ARequirementTheAuthorTookOutIsNotBroughtBack()
        {
            var ws = new ContentWorkspaceChangeSet();
            var dep = PackDoc("dep", 1, Pin("left", 1) + "," + Pin("right", 1));
            ws.StageEdit("dep", "cast/dep.json", dep, PackDoc("dep", 2, Pin("right", 1), "left is gone"));
            ws.StageEdit("left", "atlas/left.json", PackDoc("left", 1, ""), PackDoc("left", 2, ""));
            string before = ws.Get("dep").CurrentDoc.ToJson();
            ws.MarkChecked("left", "atlas/left.json", PackDoc("left", 2, ""), "l", null,
                new[] { Cascade(PackDoc("dep", 2, Pin("left", 2) + "," + Pin("right", 1)), dep, "d1") }, ws.RevisionOf("left"));
            Assert.AreEqual(before, ws.Get("dep").CurrentDoc.ToJson());
        }

        [Test]
        public void B044_KeptCopyIsNamedAfterItsTextAndAPinRaisesAboveTheLiveVersion()
        {
            // Version 5 is in the repository, and version 6 was published live and never merged.
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("dep", "cast/dep.json", PackDoc("dep", 5, Pin("left", 1)), PackDoc("dep", 6, Pin("left", 1)), 6);
            ws.SetPreserveHistorical("dep", true);
            var files = TacSimContentPrCoordinator.BuildPreflightFiles(ws.GetAllFiles());
            Assert.AreEqual("crates/tacsim/content/cast/dep-v5.json", files[1].Str("path"));
            Assert.AreEqual("crates/tacsim/content/cast/dep-v5.json", TacSimContentPrCoordinator.BuildStagedPrFiles(ws.GetAllFiles())[1].path);

            ws.StageEdit("left", "atlas/left.json", PackDoc("left", 1, ""), PackDoc("left", 2, ""));
            ws.MarkChecked("left", "atlas/left.json", PackDoc("left", 2, ""), "l", null, null, ws.RevisionOf("left"));
            Assert.AreEqual(7, ws.Get("dep").CurrentDoc["manifest"].Int("version"));
        }

        [Test]
        public void B048_AnswerToAnOlderTextIsDropped()
        {
            var ws = new ContentWorkspaceChangeSet();
            var baseline = PackDoc("a", 1, "", "loaded");
            ws.StageEdit("a", "units/a.json", baseline, PackDoc("a", 2, "", "first"));
            long sent = ws.RevisionOf("a");
            ws.StageEdit("a", "units/a.json", baseline, PackDoc("a", 2, "", "second"));

            Assert.IsFalse(ws.MarkChecked("a", "units/a.json", PackDoc("a", 2, "", "first"), "old", null, null, sent));
            Assert.IsFalse(ws.MarkPublished("a", PackDoc("a", 2, "", "first"), sent));
            Assert.AreEqual("second", ws.Get("a").CurrentDoc["entries"].Str("note"));
            Assert.IsFalse(ws.Get("a").IsChecked);
            Assert.IsFalse(ws.Get("a").IsPublished);

            Assert.IsTrue(ws.MarkChecked("a", "units/a.json", PackDoc("a", 2, "", "second"), "new", null, null, ws.RevisionOf("a")));
            Assert.IsTrue(ws.Get("a").IsChecked);
        }

        [Test]
        public void APublishThatRaisesTheVersionTakesTheSignatureAway()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("a", "atlas/a.json", PackDoc("a", 4, ""), PackDoc("a", 4, "", "edited"));
            ws.MarkChecked("a", "atlas/a.json", PackDoc("a", 4, "", "edited"), "four", null, null, ws.RevisionOf("a"));
            Assert.IsTrue(ws.MarkPublished("a", PackDoc("a", 4, "", "edited"), ws.RevisionOf("a")));
            Assert.IsTrue(ws.Get("a").IsChecked, "the text that was checked is the text that is live");

            Assert.IsTrue(ws.MarkPublished("a", PackDoc("a", 5, "", "edited"), ws.RevisionOf("a")));
            var staged = ws.Get("a");
            Assert.AreEqual(5, staged.CurrentDoc["manifest"].Int("version"));
            Assert.IsFalse(staged.IsChecked);
            Assert.AreEqual(string.Empty, staged.Digest);
            Assert.IsTrue(staged.IsPublished);
        }

        [Test]
        public void B415_AnExportedBundleNamesItsBranch()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", PackDoc("tacsim.pack.dray", 1, ""), PackDoc("tacsim.pack.dray", 2, "", "new"));
            string bundle = TacSimContentPrCoordinator.BuildOfflineBundleJson(ws, "Mira", " Dray: Mk 2 ", "t", "b", "main");
            var node = JsonNode.Parse(bundle);
            Assert.AreEqual("content-studio/dray-mk-2", node.Str("branch"));
        }

        [TestCase("0.000063129", "0.000063129")]
        [TestCase("-0.0000062695", "-0.0000062695")]
        [TestCase("1.5e-7", "1.5e-7")]
        [TestCase("2e22", "2e+22")]
        [TestCase("123456789012345680000.0", "123456789012345680000")]
        [TestCase("-0.0", "0")]
        [TestCase("10.5", "10.5")]
        public void B418_ANumberIsWrittenAsJavaScriptWritesIt(string json, string expected)
        {
            Assert.AreEqual(expected, JsonNode.Parse(json).ToJson());
            Assert.AreEqual(expected, JsonNode.Parse(json).ToPrettyJson());
        }
    }
}
