using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimSemanticDiffClonerMindTests
    {
        [Test]
        public void SemanticDiff_ComputesNumericDeltasAndPrMarkdown()
        {
            var before = JsonNode.Parse(@"{""manifest"":{""digest"":""a""},""entries"":{""u"":{""def"":{""armor"":180,""label"":""Tank""}}}}");
            var after = JsonNode.Parse(@"{""manifest"":{""digest"":""b""},""entries"":{""u"":{""def"":{""armor"":220,""label"":""Tank Mk2"",""note"":""Up-armored""}}}}");

            var diff = TacSimSemanticDiffModel.Compute(before, after);
            Assert.AreEqual(1, diff.AddedCount);
            Assert.GreaterOrEqual(diff.ChangedCount, 2);

            bool foundDelta = false;
            for (int i = 0; i < diff.Changes.Count; i++)
            {
                if (diff.Changes[i].Path.EndsWith(".armor") && diff.Changes[i].NumericDelta == 40.0)
                    foundDelta = true;
            }
            Assert.IsTrue(foundDelta);

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", before, after);
            string md = TacSimSemanticDiffModel.BuildPrMarkdownSummary(ws.GetAllFiles());
            Assert.IsTrue(md.Contains("crates/tacsim/content/units/line_tank.json"));
            Assert.IsTrue(md.Contains("(+40)"));
            Assert.IsFalse(md.Contains("manifest.digest"));
        }

        [Test]
        public void PackCloner_ClonesUnitAndStationAndStagesIntoModalWorkspace()
        {
            var unitDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.corvette"", ""version"": 5, ""kind"": ""rules_definition"", ""digest"": ""deadbeef"" },
                ""entries"": { ""tacsim.unit.corvette"": { ""kind"": ""unit"", ""def"": { ""label"": ""Corvette"" } } }
            }");
            var cloned = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                unitDoc, "tacsim.pack.corvette", "units/corvette.json", "corvette_escort", "Escort Corvette");

            Assert.AreEqual("tacsim.pack.corvette_escort", cloned.Primary.Id);
            Assert.AreEqual("units/corvette_escort.json", cloned.Primary.RepoPath);
            Assert.AreEqual(ContentStudioTab.Units, cloned.Primary.Tab);
            Assert.AreEqual(1, cloned.Primary.Doc["manifest"].Int("version", 0));
            Assert.AreEqual("Escort Corvette", cloned.Primary.Doc["entries"]["tacsim.unit.corvette_escort"]["def"].Str("label", string.Empty));

            var stDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 9, ""kind"": ""campaign_seed"", ""digest"": ""abc"" },
                ""entries"": { ""room.c01"": { ""kind"": ""room"", ""def"": { ""link"": ""neighborhood.ceres_freeport.room.c02"" } } }
            }");
            var clonedSt = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                stDoc, "neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json", "pallas_hub");
            Assert.AreEqual("neighborhood.pallas_hub", clonedSt.Primary.Id);
            Assert.AreEqual("neighborhood.pallas_hub.room.c02", clonedSt.Primary.Doc["entries"]["room.c01"]["def"].Str("link", string.Empty));
        }

        [Test]
        public void MindScriptModelAndView_AnalyzesRhaiOpsAndFitsCoreClasses()
        {
            string src = TacSimMindScriptModel.BuildStarterTemplate("escort");
            var analysis = TacSimMindScriptModel.Analyze(src);
            Assert.IsTrue(analysis.HasThinkFn);
            Assert.Contains("lock", analysis.ApiCalls);
            Assert.Contains("fire", analysis.ApiCalls);
            Assert.Contains("escort_engage", analysis.TraceTags);
            Assert.AreEqual("I", analysis.RecommendedClass);
            Assert.AreEqual(0, analysis.Warnings.Count);

            var bad = TacSimMindScriptModel.Analyze("loop { let x = 1; }");
            Assert.IsFalse(bad.HasThinkFn);
            Assert.GreaterOrEqual(bad.Warnings.Count, 2);

            var rootGo = new GameObject("TestMindViewRoot");
            try
            {
                var view = new TacSimComponentStudioView(rootGo.transform, null, null);
                var mindDoc = JsonNode.NewObject();
                mindDoc["kind"] = JsonNode.FromString("mind_script");
                mindDoc["repo_path"] = JsonNode.FromString("minds/kirkwood_picket.rhai");
                mindDoc["source"] = JsonNode.FromString(src);
                view.Refresh(mindDoc, string.Empty, ContentStudioCatalog.Empty());
                Assert.AreEqual(ComponentDocShape.MindScript, view.CurrentShape);
                Assert.IsNotNull(view.LastMindAnalysis);
                Assert.AreEqual(3, view.ActiveBarCount);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
