using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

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

        [Test]
        public void MindEnvelopeSchemaUniquenessMissingFieldsAndTriadAuditSyncWork()
        {
            var badSchema = JsonNode.Parse(@"{
                ""schema"": {
                    ""sections"": [
                        {
                            ""id"": ""dup_sec"", ""label"": ""S1"", ""station"": ""helm"",
                            ""fields"": [
                                { ""id"": ""band"", ""label"": ""Band"", ""widget"": { ""kind"": ""slider"", ""min"": 0, ""max"": 100, ""step"": 10, ""default"": 50, ""scale"": 7 } },
                                { ""id"": ""mode"", ""label"": ""Mode"", ""widget"": { ""kind"": ""choice"", ""choices"": [""hold"", ""hold"", ""orbit""], ""default"": ""hold"" } }
                            ]
                        },
                        {
                            ""id"": ""dup_sec"", ""label"": ""S2"", ""station"": ""fire"",
                            ""fields"": [
                                { ""id"": ""band"", ""label"": ""Dup"", ""widget"": { ""kind"": ""slider"", ""min"": 0, ""max"": 100, ""step"": 10, ""default"": 50, ""scale"": 1 } }
                            ]
                        }
                    ]
                },
                ""presets"": { ""Drill"": { ""band"": 50 }, ""drill"": { ""band"": 50, ""mode"": ""hold"" } },
                ""profiles"": { ""A"": { ""band"": 50, ""mode"": ""hold"" }, ""B"": { ""band"": 50, ""mode"": ""hold"" }, ""C"": { ""band"": 50, ""mode"": ""hold"" } },
                ""declared_class"": ""I""
            }");

            var rep = TacSimMindEnvelopeModel.AnalyzeEnvelope(badSchema);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "DUPLICATE_SECTION_ID"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "DUPLICATE_FIELD_ID"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "SLIDER_SCALE_INVALID"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "CHOICE_DUPLICATE_OPTION"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "PRESET_MISSING_FIELD"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "CASE_COLLISION_CARD_NAME"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "PROFILE_COUNT_EXCEEDS_CLASS"));

            var singleSec = JsonNode.Parse(@"{
                ""schema"": {
                    ""sections"": [{
                        ""id"": ""s1"", ""label"": ""S1"", ""station"": ""helm"",
                        ""fields"": [
                            { ""id"": ""band"", ""label"": ""Band"", ""widget"": { ""kind"": ""slider"", ""min"": 0, ""max"": 100, ""step"": 10, ""default"": 50, ""scale"": 3 } },
                            { ""id"": ""mode"", ""label"": ""Mode"", ""widget"": { ""kind"": ""choice"", ""choices"": [""hold"", ""hold"", ""orbit""], ""default"": ""hold"" } }
                        ]
                    }]
                },
                ""presets"": { ""Drill"": { ""band"": 50 } },
                ""declared_class"": ""II"",
                ""mind_abi"": ""rhai=1.26.0;api=10;stock=3""
            }");
            var fixedEnv = TacSimMindEnvelopeModel.ClampAndSyncPresets(singleSec, out int fixes);
            Assert.GreaterOrEqual(fixes, 3);
            var cleanEnv = TacSimMindEnvelopeModel.AnalyzeEnvelope(fixedEnv);
            Assert.AreEqual(100, cleanEnv.Score);
            Assert.AreEqual("hold", cleanEnv.Presets["Drill"]["mode"].AsString());

            // Triad audit + sync
            string script = "fn helper(v) { hold(); }\nfn think(v, c) {\n    this.goal = [1, 2];\n    let b = c.get(\"band\");\n    let m = c.get(\"mode\");\n    let ghost = c.get(\"undeclared_param\");\n    if b > 0 && m != \"\" && ghost > 0 { helper(v); }\n}";
            var driftedMan = JsonNode.Parse(@"{
                ""name"": ""Test"", ""content_id"": ""house.test"",
                ""declared_class"": ""I"", ""ops_ceiling"": 1500,
                ""mind_abi"": ""rhai=1.26.0;api=9;stock=3"", ""source_bytes"": 10,
                ""memory_keys"": [], ""functions"": [""think""]
            }");
            var triadBefore = TacSimMindEnvelopeModel.AuditDoctrineTriad(script, fixedEnv, driftedMan);
            Assert.IsTrue(triadBefore.Findings.Exists(f => f.Code == "UNDECLARED_CARD_PARAM" && f.Symbol == "undeclared_param"));
            Assert.IsTrue(triadBefore.Findings.Exists(f => f.Code == "UNDECLARED_MEMORY_KEY" && f.Symbol == "goal"));
            Assert.IsTrue(triadBefore.Findings.Exists(f => f.Code == "UNDECLARED_MANIFEST_FN" && f.Symbol == "helper"));
            Assert.IsTrue(triadBefore.Findings.Exists(f => f.Code == "TRIAD_CLASS_MISMATCH"));
            Assert.IsTrue(triadBefore.Findings.Exists(f => f.Code == "TRIAD_ABI_MISMATCH"));
            Assert.IsTrue(triadBefore.Findings.Exists(f => f.Code == "SOURCE_BYTES_DRIFT"));

            string cleanScript = script.Replace("c.get(\"undeclared_param\")", "1");
            var syncedMan = TacSimMindEnvelopeModel.SyncManifestToTriad(cleanScript, fixedEnv, driftedMan, out int syncFixes);
            Assert.AreEqual(5, syncFixes);
            var triadAfter = TacSimMindEnvelopeModel.AuditDoctrineTriad(cleanScript, fixedEnv, syncedMan);
            Assert.AreEqual(100, triadAfter.Score);
            Assert.AreEqual(0, triadAfter.Findings.Count);

            // Off-step slider max/default snap, omitted choice default fallback, ComparisonRows, and dup functions with missing think
            var offStepEnv = JsonNode.Parse(@"{
                ""schema"": {
                    ""sections"": [{
                        ""id"": ""s1"", ""label"": ""S1"", ""station"": ""helm"",
                        ""fields"": [
                            { ""id"": ""range_m"", ""label"": ""Range"", ""widget"": { ""kind"": ""slider"", ""min"": 0, ""max"": 105, ""step"": 10, ""default"": 25 } },
                            { ""id"": ""posture"", ""label"": ""Posture"", ""widget"": { ""kind"": ""choice"", ""choices"": [""hold"", ""orbit""] } }
                        ]
                    }]
                },
                ""presets"": { ""A"": { ""range_m"": 105, ""posture"": ""hold"" }, ""B"": { ""range_m"": 50, ""posture"": ""orbit"" } },
                ""declared_class"": ""I""
            }");
            var offRep = TacSimMindEnvelopeModel.AnalyzeEnvelope(offStepEnv);
            Assert.IsFalse(offRep.Findings.Exists(f => f.Code == "CHOICE_DEFAULT_INVALID"));
            Assert.AreEqual(2, offRep.ComparisonRows.Count);
            Assert.IsTrue(offRep.ComparisonRows[0].DiffersAcrossPresets);
            var snapped = TacSimMindEnvelopeModel.ClampAndSyncPresets(offStepEnv, out int snapFixes);
            Assert.GreaterOrEqual(snapFixes, 3);
            var snappedRep = TacSimMindEnvelopeModel.AnalyzeEnvelope(snapped);
            Assert.AreEqual(100, snappedRep.Score);
            Assert.AreEqual(100.0, snappedRep.Fields[0].Max, 0.001);

            var dupMan = JsonNode.Parse(@"{ ""name"": ""Dup"", ""content_id"": ""house.dup"", ""declared_class"": ""I"", ""ops_ceiling"": 1500, ""functions"": [""helper"", ""helper""], ""memory_keys"": [""goal"", """", ""goal""] }");
            var fixedDupMan = TacSimMindEnvelopeModel.RepairDoctrineManifest(dupMan, out int dupManFixes);
            Assert.GreaterOrEqual(dupManFixes, 3);
            var dupManRep = TacSimMindEnvelopeModel.AnalyzeDoctrineManifest(fixedDupMan);
            CollectionAssert.AreEqual(new[] { "helper", "think" }, dupManRep.Functions);
            CollectionAssert.AreEqual(new[] { "goal" }, dupManRep.MemoryKeys);
            Assert.AreEqual(0, dupManRep.Warnings.Count);

            // Envelope preset duplicate/remove lifecycle & case-insensitive collision guard
            var dupPresetDoc = TacSimMindEnvelopeModel.DuplicatePreset(snapped, "A", out string dupName);
            Assert.AreEqual("A_copy", dupName);
            Assert.AreEqual(3, TacSimMindEnvelopeModel.AnalyzeEnvelope(dupPresetDoc).PresetNames.Count);
            var afterRemPreset = TacSimMindEnvelopeModel.RemovePreset(dupPresetDoc, "A_copy", out bool remOk, out string nextPreset);
            Assert.IsTrue(remOk);
            Assert.IsFalse(string.IsNullOrEmpty(nextPreset));
            Assert.AreEqual(2, TacSimMindEnvelopeModel.AnalyzeEnvelope(afterRemPreset).PresetNames.Count);

            var singlePreset = TacSimMindEnvelopeModel.RemovePreset(afterRemPreset, "B", out bool remB, out _);
            Assert.IsTrue(remB);
            Assert.AreSame(singlePreset, TacSimMindEnvelopeModel.RemovePreset(singlePreset, "A", out bool remLast, out _));
            Assert.IsFalse(remLast);

            // B-127: detect and resync stale source_sha256 / envelope_sha256 digests
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", TacSimMindEnvelopeModel.ComputeSha256HexUtf8("abc"));
            string pinnedScript = "fn think(v, c) { let r = c.get(\"range_m\"); let p = c.get(\"posture\"); if r > 0 && p != \"\" { hold(); } }\n";
            var pinnedMan = JsonNode.Parse($@"{{
                ""name"": ""Pinned"", ""content_id"": ""house.pinned"", ""declared_class"": ""I"",
                ""ops_ceiling"": 1500, ""source_bytes"": {System.Text.Encoding.UTF8.GetByteCount(pinnedScript)},
                ""source_sha256"": ""0000000000000000000000000000000000000000000000000000000000000000"",
                ""envelope_sha256"": ""ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff"",
                ""functions"": [""think""], ""memory_keys"": []
            }}");
            var staleTriad = TacSimMindEnvelopeModel.AuditDoctrineTriad(pinnedScript, snapped, pinnedMan);
            Assert.IsTrue(staleTriad.Findings.Exists(f => f.Code == "SOURCE_SHA256_MISMATCH"));
            Assert.IsTrue(staleTriad.Findings.Exists(f => f.Code == "ENVELOPE_SHA256_MISMATCH"));
            var syncedPinned = TacSimMindEnvelopeModel.SyncManifestToTriad(pinnedScript, snapped, pinnedMan, out int hashFixes);
            Assert.AreEqual(2, hashFixes);
            var cleanPinned = TacSimMindEnvelopeModel.AuditDoctrineTriad(pinnedScript, snapped, syncedPinned);
            Assert.AreEqual(0, cleanPinned.Findings.Count);
        }

        [Test]
        public void MindSuiteReadinessAndOneClickHealer_HealsScriptEnvelopeAndManifestThroughView()
        {
            JsonNode committed = null;
            var host = new GameObject("HostMindSuite");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);

            // 1) Mind Script missing think + unclosed comment
            var brokenScript = JsonNode.NewObject();
            brokenScript["kind"] = JsonNode.FromString("mind_script");
            brokenScript["repo_path"] = JsonNode.FromString("minds/broken.rhai");
            brokenScript["source"] = JsonNode.FromString("fn dead_helper(v) { return 1; }\n/* unclosed");
            view.Refresh(brokenScript, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastMindSuiteReadiness);
            Assert.AreEqual("mind_script", view.LastMindSuiteReadiness.SuiteKind);
            Assert.IsFalse(view.LastMindSuiteReadiness.ReadyForRelease);

            var sHeal = view.TriggerHealMindSuite();
            Assert.IsTrue(sHeal.Changed);
            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual(100, view.LastMindSuiteReadiness.ReadinessScore);
            Assert.AreEqual("A", view.LastMindSuiteReadiness.Grade);
            Assert.IsTrue(view.LastMindSuiteReadiness.ReadyForRelease);
            Assert.IsFalse(view.TriggerHealMindSuite().Changed);

            // 2) Mind Envelope with invalid class and missing presets
            var brokenEnv = JsonNode.Parse(@"{
                ""declared_class"": ""IV"",
                ""schema"": { ""sections"": [{ ""id"": ""helm"", ""label"": ""Helm"", ""station"": ""helm"", ""fields"": [{ ""id"": ""band_m"", ""label"": ""Band"", ""widget"": { ""kind"": ""slider"", ""min"": 400, ""max"": 100, ""step"": 0, ""default"": 999 } }] }] },
                ""presets"": {}
            }");
            committed = null;
            view.Refresh(brokenEnv, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual("mind_envelope", view.LastMindSuiteReadiness.SuiteKind);
            Assert.IsTrue(view.TriggerHealMindSuite().Changed);
            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual(100, view.LastMindSuiteReadiness.ReadinessScore);
            Assert.IsTrue(view.LastMindSuiteReadiness.ReadyForRelease);

            // 3) Mind Manifest with class overflow and bad memory keys
            var brokenMan = JsonNode.Parse(@"{
                ""name"": ""Broken"",
                ""content_id"": ""house.broken"",
                ""declared_class"": ""IV"",
                ""ops_ceiling"": 9000,
                ""functions"": [""helper"", ""helper""],
                ""memory_keys"": [""this_key_is_way_longer_than_twenty_four_chars"", ""k1"", ""k1""]
            }");
            committed = null;
            view.Refresh(brokenMan, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual("mind_manifest", view.LastMindSuiteReadiness.SuiteKind);
            Assert.IsTrue(view.TriggerHealMindSuite().Changed);
            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual(100, view.LastMindSuiteReadiness.ReadinessScore);
            Assert.IsTrue(view.LastMindSuiteReadiness.ReadyForRelease);
            Assert.IsNotNull(view.LastMindFleetMatrix);
            Assert.AreEqual(1, view.LastMindFleetMatrix.TotalDoctrines);
            Assert.That(view.TelemetryText, Does.Contain("Mind Fleet Grade"));

            Object.DestroyImmediate(host);
        }
    }
}
