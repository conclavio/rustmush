using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimMindEnvelopeTests
    {
        [Test]
        public void MindEnvelopeDetectsOutOfRangePresetsClampsAndAnalyzesManifest()
        {
            var envDoc = JsonNode.Parse(@"{
                ""schema"": {
                    ""sections"": [{
                        ""id"": ""march"",
                        ""label"": ""Movement"",
                        ""station"": ""helm"",
                        ""fields"": [
                            { ""id"": ""band_permille"", ""label"": ""Band"", ""widget"": { ""kind"": ""slider"", ""min"": 500, ""max"": 1000, ""step"": 50, ""default"": 600, ""scale"": 1, ""unit"": ""permille"" } },
                            { ""id"": ""role"", ""label"": ""Role"", ""widget"": { ""kind"": ""choice"", ""choices"": [""escort"", ""transit""], ""default"": ""escort"" } }
                        ]
                    }]
                },
                ""presets"": { ""Drill"": { ""band_permille"": 1500, ""role"": ""invalid"" } },
                ""profiles"": { ""Drill"": { ""band_permille"": 600, ""role"": ""escort"" } },
                ""declared_class"": ""II"",
                ""mind_abi"": ""rhai=1.26.0;api=10;stock=3""
            }");

            Assert.AreEqual(ComponentDocShape.MindEnvelope, TacSimContentStudioModel.DetectComponentDocShape(envDoc));
            var rep = TacSimMindEnvelopeModel.AnalyzeEnvelope(envDoc);
            Assert.GreaterOrEqual(rep.ErrorCount, 2);
            Assert.GreaterOrEqual(rep.WarningCount, 1);

            var fixedDoc = TacSimMindEnvelopeModel.ClampAndSyncPresets(envDoc, out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 3);
            var clean = TacSimMindEnvelopeModel.AnalyzeEnvelope(fixedDoc);
            Assert.AreEqual(100, clean.Score);
            Assert.AreEqual(1000.0, clean.Presets["Drill"]["band_permille"].AsDouble(), 0.01);
            Assert.AreEqual("escort", clean.Presets["Drill"]["role"].AsString());

            var updated = TacSimMindEnvelopeModel.UpdatePresetValue(fixedDoc, "Drill", "band_permille", JsonNode.FromLong(750));
            var afterUpdate = TacSimMindEnvelopeModel.AnalyzeEnvelope(updated);
            Assert.AreEqual(750.0, afterUpdate.Presets["Drill"]["band_permille"].AsDouble(), 0.01);

            var manDoc = JsonNode.Parse(@"{
                ""name"": ""Coprates Drill"",
                ""content_id"": ""territorial_force.coprates_drill"",
                ""declared_class"": ""II"",
                ""ops_ceiling"": 3000,
                ""source_sha256"": ""0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"",
                ""source_bytes"": 4986,
                ""profiles"": [{ ""name"": ""Drill"", ""behavior"": ""Drill"" }],
                ""memory_keys"": [""goal""],
                ""functions"": [""think""]
            }");
            Assert.AreEqual(ComponentDocShape.MindManifest, TacSimContentStudioModel.DetectComponentDocShape(manDoc));
            var manRep = TacSimMindEnvelopeModel.AnalyzeDoctrineManifest(manDoc);
            Assert.IsTrue(manRep.IsHouseOrAcceptance);
            Assert.AreEqual(0, manRep.Warnings.Count);
        }
    }
}
