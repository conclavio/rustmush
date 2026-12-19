using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimPrReadinessTests
    {
        [Test]
        public void PrReadinessClassifiesRiskBlocksRefusalsAndComposesNotes()
        {
            var lowFile = new StagedContentFile
            {
                Id = "tacsim.pack.line_tank",
                RepoPath = "units/line_tank.json",
                BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""requires"": [] }, ""entries"": { ""tacsim.unit.line_tank"": { ""def"": { ""note"": ""Old"" } } } }",
                CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""requires"": [] }, ""entries"": { ""tacsim.unit.line_tank"": { ""def"": { ""note"": ""New prose"" } } } }"),
                IsChecked = true,
                Digest = "abcdef1234",
            };
            var lowRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { lowFile });
            Assert.AreEqual("ready", lowRep.Verdict);
            Assert.AreEqual("low", lowRep.HighestRisk);
            Assert.AreEqual(100, lowRep.Score);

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
            var okRep = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { okFile });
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
    }
}
