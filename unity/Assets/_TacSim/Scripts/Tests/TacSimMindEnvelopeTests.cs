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

        [Test]
        public void MindEnvelopeSchemaRepairOffStepAddPresetAndManifestNormalizerWork()
        {
            var brokenEnv = JsonNode.Parse(@"{
                ""schema"": {
                    ""sections"": [{
                        ""id"": ""march"",
                        ""label"": ""Movement"",
                        ""station"": ""helm"",
                        ""fields"": [
                            { ""id"": ""band_permille"", ""label"": ""Band"", ""widget"": { ""kind"": ""slider"", ""min"": 1000, ""max"": 500, ""step"": 0, ""default"": 1200, ""unit"": ""permille"" } },
                            { ""id"": ""role"", ""label"": ""Role"", ""widget"": { ""kind"": ""choice"", ""choices"": [""escort"", ""transit""], ""default"": ""bogus"" } }
                        ]
                    }]
                },
                ""presets"": { ""Drill"": { ""band_permille"": 625, ""role"": ""escort"" } },
                ""profiles"": { ""Drill"": { ""band_permille"": 625, ""role"": ""escort"", ""extra_only_in_profile"": 1 } },
                ""declared_class"": ""II""
            }");

            var before = TacSimMindEnvelopeModel.AnalyzeEnvelope(brokenEnv);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "SLIDER_BOUNDS_INVALID"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "SLIDER_STEP_INVALID"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "CHOICE_DEFAULT_INVALID"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "PRESET_PROFILE_DRIFT"));

            var repaired = TacSimMindEnvelopeModel.ClampAndSyncPresets(brokenEnv, out int envFixes);
            Assert.GreaterOrEqual(envFixes, 5);
            var after = TacSimMindEnvelopeModel.AnalyzeEnvelope(repaired);
            Assert.AreEqual(100, after.Score);
            Assert.AreEqual(500.0, after.Fields[0].Min, 0.001);
            Assert.AreEqual(1000.0, after.Fields[0].Max, 0.001);
            Assert.AreEqual(1.0, after.Fields[0].Step, 0.001);

            // Step alignment warning + widget update + add preset
            var stepped = TacSimMindEnvelopeModel.UpdateWidgetField(repaired, "march", "band_permille", step: 50.0);
            stepped = TacSimMindEnvelopeModel.UpdatePresetValue(stepped, "Drill", "band_permille", JsonNode.FromLong(625));
            var stepRep = TacSimMindEnvelopeModel.AnalyzeEnvelope(stepped);
            Assert.IsTrue(stepRep.Findings.Exists(f => f.Code == "PRESET_OFF_STEP"));

            var withNewPreset = TacSimMindEnvelopeModel.AddPreset(repaired, "Guard");
            var addedRep = TacSimMindEnvelopeModel.AnalyzeEnvelope(withNewPreset);
            Assert.Contains("Guard", addedRep.PresetNames);

            // Doctrine manifest checks & 1-click normalizer
            var brokenMan = JsonNode.Parse(@"{
                ""name"": ""Overbudget Drill"",
                ""content_id"": ""territorial_force.overbudget"",
                ""declared_class"": ""II"",
                ""ops_ceiling"": 9000,
                ""source_sha256"": ""AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"",
                ""envelope_sha256"": ""BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB"",
                ""functions"": [""march""]
            }");
            var mBefore = TacSimMindEnvelopeModel.AnalyzeDoctrineManifest(brokenMan);
            Assert.IsFalse(mBefore.SourceShaValid);
            Assert.IsFalse(mBefore.EnvelopeShaValid);
            Assert.GreaterOrEqual(mBefore.Warnings.Count, 4);

            var fixedMan = TacSimMindEnvelopeModel.RepairDoctrineManifest(brokenMan, out int manFixes);
            Assert.AreEqual(4, manFixes);
            var mAfter = TacSimMindEnvelopeModel.AnalyzeDoctrineManifest(fixedMan);
            Assert.AreEqual(3000L, mAfter.OpsCeiling);
            Assert.Contains("think", mAfter.Functions);
            Assert.IsTrue(mAfter.SourceShaValid);
            Assert.IsTrue(mAfter.EnvelopeShaValid);
            Assert.AreEqual(0, mAfter.Warnings.Count);
        }
    }
}
