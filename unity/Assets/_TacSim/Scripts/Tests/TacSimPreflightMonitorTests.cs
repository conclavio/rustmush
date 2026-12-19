using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimPreflightMonitorTests
    {
        [Test]
        public void ContentPrCoordinator_BuildsPreflightRequestAndParsesDriftAndBranches()
        {
            var ws = new ContentWorkspaceChangeSet();
            var baseline = JsonNode.Parse("{\"label\":\"Old Dray\"}");
            var edited = JsonNode.Parse("{\"label\":\"New Dray\"}");
            ws.StageEdit("units.dray", "units/dray.json", baseline, edited);

            var payload = TacSimContentPrCoordinator.BuildPreflightRequestPayload(ws, "main");
            Assert.AreEqual("main", payload.Str("base_branch", string.Empty));
            var files = payload["files"].AsArray();
            Assert.IsNotNull(files);
            Assert.AreEqual(1, files.Count);
            Assert.AreEqual("crates/tacsim/content/units/dray.json", files[0].Str("path", string.Empty));
            Assert.IsFalse(files[0].ContainsKey("baseline_content"));
            Assert.AreEqual(
                TacSimContentPrCoordinator.ComputeSha256Hex("{\"label\":\"Old Dray\"}"),
                files[0].Str("baseline_sha256", string.Empty));
            StringAssert.Contains("New Dray", files[0].Str("content", string.Empty));

            var respNode = JsonNode.Parse(@"{
                ""ok"": false,
                ""base_branch"": ""main"",
                ""base_sha"": ""deadbeef1234"",
                ""has_conflicts"": true,
                ""has_errors"": false,
                ""files"": [
                    { ""path"": ""crates/tacsim/content/units/dray.json"", ""status"": ""upstream_drift"", ""upstream_exists"": true, ""detail"": ""Base changed"" }
                ],
                ""studio_branches"": [
                    { ""branch"": ""content-studio/station-pass"", ""short_sha"": ""cafe123"", ""subject"": ""Station pass"", ""ahead_of_base"": 2 }
                ]
            }");

            var parsed = ContentPrPreflightResponse.Parse(respNode);
            Assert.IsFalse(parsed.Ok);
            Assert.IsTrue(parsed.HasConflicts);
            Assert.AreEqual(1, parsed.Files.Count);
            Assert.AreEqual("upstream_drift", parsed.Files[0].Status);
            Assert.AreEqual(1, parsed.StudioBranches.Count);
            Assert.AreEqual("content-studio/station-pass", parsed.StudioBranches[0].Branch);
            Assert.AreEqual(2, parsed.StudioBranches[0].AheadOfBase);
        }
    }
}
