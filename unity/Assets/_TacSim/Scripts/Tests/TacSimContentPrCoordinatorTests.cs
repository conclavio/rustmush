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
    }
}
