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

        [Test]
        public void BuildPrPayloadAndParseResponses_RoundTripsCleanly()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit(
                "tacsim.pack.dray",
                "units/dray.json",
                JsonNode.Parse(@"{""label"":""Dray""}"),
                JsonNode.Parse(@"{""label"":""Dray Mk2""}"));

            var req = TacSimContentPrCoordinator.BuildPrRequestPayload(
                ws,
                "dray-mk2",
                "feat(content): upgrade Dray",
                "Edited in Unity Content Studio",
                "main",
                dryRun: true);

            Assert.AreEqual("dray-mk2", req.Str("branch_slug"));
            Assert.AreEqual(true, req.Bool("dry_run"));
            Assert.AreEqual(1, req["files"].Count);
            Assert.AreEqual("crates/tacsim/content/units/dray.json", req["files"][0].Str("path"));

            Assert.AreEqual("https://game.example.com", TacSimContentPrCoordinator.DeriveHttpBaseUrl("wss://game.example.com/ws"));
            Assert.AreEqual("http://127.0.0.1:8080", TacSimContentPrCoordinator.DeriveHttpBaseUrl("ws://127.0.0.1:8080/ws"));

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

            var status = ContentRepoStatus.Parse(JsonNode.Parse(@"{
                ""enabled"": true,
                ""base_branch"": ""main"",
                ""head_sha"": ""cf2939d"",
                ""push_enabled"": false,
                ""allowlist"": [""crates/tacsim/content/""],
                ""open_studio_branches"": [""content-studio/dray-mk2""]
            }"));
            Assert.IsTrue(status.Enabled);
            Assert.AreEqual(1, status.OpenStudioBranches.Count);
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

            var prPayload = TacSimContentPrCoordinator.BuildPrRequestPayload(ws, "rhai-and-signed", "Test", "Body", "main", dryRun: true);
            Assert.AreEqual(2, prPayload["files"].Count);

            string rhaiContent = string.Empty;
            string unitContent = string.Empty;
            for (int i = 0; i < prPayload["files"].Count; i++)
            {
                string p = prPayload["files"][i].Str("path", string.Empty);
                if (p.EndsWith(".rhai")) rhaiContent = prPayload["files"][i].Str("content", string.Empty);
                if (p.EndsWith("dray.json")) unitContent = prPayload["files"][i].Str("content", string.Empty);
            }
            Assert.AreEqual("fn think(s) { trace(\"v2\"); }\n", rhaiContent);
            Assert.IsFalse(rhaiContent.Contains("mind_script"));
            Assert.IsTrue(unitContent.Contains("signed_sha256"));

            var pfPayload = TacSimContentPrCoordinator.BuildPreflightRequestPayload(ws, "main");
            string rhaiBaseSha = string.Empty;
            bool hasLegacyBaseContent = false;
            for (int i = 0; i < pfPayload["files"].Count; i++)
            {
                if (pfPayload["files"][i].Str("path", string.Empty).EndsWith(".rhai"))
                {
                    rhaiBaseSha = pfPayload["files"][i].Str("baseline_sha256", string.Empty);
                    hasLegacyBaseContent = pfPayload["files"][i].ContainsKey("baseline_content");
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
            var preflight = TacSimContentPrCoordinator.BuildPreflightRequestPayload(ws, "main");
            Assert.AreEqual(
                TacSimContentPrCoordinator.ComputeSha256Hex("fn think(v) { hold(); }\n"),
                preflight["files"][0].Str("baseline_sha256", string.Empty));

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

            // Paired Unit Designer rules pack + look source-tree PR payload parity
            var unitPack = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.line_tank_mk2"",""version"":1},""entries"":{}}");
            var lookDoc = JsonNode.Parse(@"{""units"":[""tacsim.unit.design.line_tank_mk2""],""label"":""Line Tank Mk2""}");
            var pairedReq = TacSimContentPrCoordinator.BuildPairedUnitAndLookPrPayload(
                "tacsim.unit.design.line_tank_mk2",
                unitPack,
                lookDoc,
                branchSlug: null,
                title: null,
                body: null,
                baseBranch: "main",
                dryRun: true,
                unitPackBaseline: unitPack,
                lookBaseline: null,
                out string regSnippet);
            Assert.AreEqual("unit-design-line-tank-mk2", pairedReq.Str("branch_slug"));
            Assert.AreEqual(true, pairedReq.Bool("dry_run"));
            Assert.AreEqual(2, pairedReq["files"].Count);
            // 53a, B-163: the file name says "design", so it is never a shipped unit's or look's.
            Assert.AreEqual("crates/tacsim/content/units/design_line_tank_mk2.json", pairedReq["files"][0].Str("path"));
            Assert.AreEqual("crates/mush-pixel/looks/design_line_tank_mk2.json", pairedReq["files"][1].Str("path"));
            // The server refuses a file that is on the base branch and has no baseline.
            Assert.AreEqual(pairedReq["files"][0].Str("content"), pairedReq["files"][0].Str("baseline_content"));
            Assert.IsFalse(pairedReq["files"][1].ContainsKey("baseline_content"));
            Assert.That(regSnippet, Does.Contain("tacsim.pack.line_tank_mk2"));
            Assert.That(regSnippet, Does.Contain("units/design_line_tank_mk2.json"));
        }

        [Test]
        public void B71_EndpointSafetyAndWsDerivation_RefusesPlainHttpOnRemoteHosts()
        {
            Assert.IsTrue(TacSimContentPrCoordinator.IsSafePrEndpoint("https://game.example.com", out _));
            Assert.IsTrue(TacSimContentPrCoordinator.IsSafePrEndpoint("http://127.0.0.1:8080", out _));
            Assert.IsTrue(TacSimContentPrCoordinator.IsSafePrEndpoint("http://localhost:8080", out _));
            Assert.IsFalse(TacSimContentPrCoordinator.IsSafePrEndpoint("http://game.example.com", out string err));
            Assert.That(err, Does.Contain("Refused insecure http://"));

            var submitRes = TacSimContentPrCoordinator.SubmitPrAsync(
                "http://remote.example.com",
                "a-very-long-bearer-token-at-least-32-chars",
                JsonNode.NewObject()).GetAwaiter().GetResult();
            Assert.IsFalse(submitRes.Ok);
            Assert.That(submitRes.Error, Does.Contain("Refused insecure http://"));

            var ws = new TacSim.Net.MushWsClient();
            var authField = typeof(TacSim.Net.MushWsClient).GetField("_activeAuth", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            authField.SetValue(ws, new TacSim.Net.MushAuthSession { BaseHttpUrl = "wss://studio.example.com/ws", Token = "tok" });
            var modalGo = new UnityEngine.GameObject("TestModalRemoteUrl");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                modal.BindClient(ws);
                Assert.AreEqual("https://studio.example.com", modal.PrBaseUrl);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modalGo);
            }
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
        public void PrPayloadVerifier_DetectsUnsafePathsSanitizesIdempotentlyAndVerifiesOfflineBundles()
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

            var san1 = TacSimContentPrCoordinator.SanitizePrFilePayloads(new[]
            {
                new PrPayloadFileEntry { Path = "/crates\\tacsim\\content\\minds\\a.rhai", Content = "let x = 1;\r\n" },
                new PrPayloadFileEntry { Path = "crates/tacsim/content/minds/a.rhai", Content = "let x = 2;\r\nreturn x;" },
            });
            Assert.IsTrue(san1.Changed);
            Assert.AreEqual(1, san1.Files.Count);
            Assert.AreEqual("crates/tacsim/content/minds/a.rhai", san1.Files[0].Path);
            Assert.AreEqual("A", san1.AfterReport.Grade);
            Assert.AreEqual(100, san1.AfterReport.Score);
            Assert.IsFalse(TacSimContentPrCoordinator.SanitizePrFilePayloads(san1.Files).Changed);

            string signedJson = "{\n  \"manifest\": {\n    \"id\": \"tacsim.pack.test\",\n    \"version\": 1,\n    \"digest\": \"" + new string('a', 64) + "\"\n  },\n  \"entries\": {}\n}\n";
            var bundleJson = "{\"schema\":1,\"branch\":\"content-studio/test-edit\",\"base_branch\":\"main\",\"title\":\"Test\",\"files\":[{\"path\":\"crates/tacsim/content/units/test.json\",\"content\":" + JsonNode.FromString(signedJson).ToJson() + "}]}";
            var parsed = TacSimContentPrCoordinator.ParseAndVerifyOfflinePrBundle(bundleJson);
            Assert.IsTrue(parsed.Ok);
            Assert.AreEqual("A", parsed.Verification.Grade);
            Assert.AreEqual(100, parsed.Verification.Score);
            Assert.AreEqual(8, parsed.Verification.BundleFingerprintHex.Length);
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
        public void B044_PrSubmissionAndTheOfflineBundleSendTheBaseline()
        {
            var ws = new ContentWorkspaceChangeSet();
            // `content_pr_takes_a_client_hash_of_whole_number_floats` in crates/mush-net-web/tests holds
            // the server to this same document and hash.
            var doc = JsonNode.Parse(@"{ ""b"": [10.0, -0.5, 0.0, 12, 0.000063129, -1.5e-7, 2e22], ""a"": { ""9"": 1.25, ""10"": ""caf\u00e9"" } }");
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", doc, JsonNode.Parse(@"{""label"":""Dray Mk2""}"));
            var file = TacSimContentPrCoordinator.BuildPrRequestPayload(ws, "dray", "t", "b", "main", dryRun: false)["files"][0];
            Assert.AreEqual("crates/tacsim/content/units/dray.json", file.Str("path"));
            Assert.AreEqual("deb4a117b88c55182e3feea84bee06212918918f5b3355ce2b0a1c89a74490d2", file.Str("baseline_sha256"));
            Assert.That(file.Str("content"), Does.Contain("Dray Mk2"));

            // The program that applies a bundle holds it to the rules of the server.
            var bundled = JsonNode.Parse(TacSimContentPrCoordinator.BuildOfflineBundleJson(ws, "dray", "t", "b", "main"))["files"];
            Assert.AreEqual(1, bundled.AsArray().Count);
            Assert.AreEqual(file.ToPrettyJson(), bundled[0].ToPrettyJson());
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
            var files = TacSimContentPrCoordinator.BuildPreflightRequestPayload(ws, "main")["files"];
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
        public void B415_AnExportedBundlePassesItsOwnVerifier()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.pack.dray", "units/dray.json", PackDoc("tacsim.pack.dray", 1, ""), PackDoc("tacsim.pack.dray", 2, "", "new"));
            string bundle = TacSimContentPrCoordinator.BuildOfflineBundleJson(ws, " Dray: Mk 2 ", "t", "b", "main");
            var node = JsonNode.Parse(bundle);
            Assert.AreEqual("content-studio/dray-mk-2", node.Str("branch"));
            Assert.IsFalse(node.ContainsKey("branch_slug") || node.ContainsKey("dry_run"));
            var verified = TacSimContentPrCoordinator.ParseAndVerifyOfflinePrBundle(bundle);
            Assert.IsFalse(verified.Verification.Findings.Exists(f => f.Code == "NONSTANDARD_BRANCH_PREFIX"));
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
