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
    }
}
