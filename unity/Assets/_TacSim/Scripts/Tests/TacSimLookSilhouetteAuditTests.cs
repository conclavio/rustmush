using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimLookSilhouetteAuditTests
    {
        [Test]
        public void LookSilhouetteAudit_DetectsOffCenterAndEmptyFrame_AndAutoCenters()
        {
            var doc = JsonNode.Parse(@"{
                ""id"": ""test_tank"",
                ""label"": ""Test Tank"",
                ""short"": ""TNK"",
                ""size_cm"": [500, 300],
                ""doll"": {
                    ""view"": ""top"",
                    ""legend"": { ""F"": [""hull"", ""front""] },
                    ""rows"": [
                        ""FF........"",
                        ""FF........"",
                        "".........."",
                        "".........."",
                        "".........."",
                        ""..........""
                    ]
                },
                ""sprites"": {
                    ""size"": [8, 8],
                    ""anchor"": [4, 7],
                    ""palette"": { ""s"": ""steel"", ""d"": ""steel-dark"" },
                    ""facings"": {
                        ""front"": { ""still"": [""ss......"",""sd......"",""........"",""........"",""........"",""........"",""........"",""........""], ""moving"": [] },
                        ""rear"":  { ""still"": [""........"",""........"",""........"",""........"",""........"",""........"",""........"",""........""], ""moving"": [] },
                        ""right"": { ""still"": [""..ss...."",""..sd...."",""........"",""........"",""........"",""........"",""........"",""........""], ""moving"": [] }
                    }
                }
            }");

            var rep = TacSimLookSilhouetteAuditModel.Audit(doc);
            Assert.That(rep.HasDoll, Is.True);
            Assert.That(rep.HasSprites, Is.True);
            Assert.That(rep.TeamPixelSharePct, Is.EqualTo(0));
            Assert.That(rep.Findings.Exists(f => f.Code == "OFF_CENTER_DOLL"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "OFF_CENTER_SPRITE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "EMPTY_SPRITE_FRAME"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "LOW_TEAM_LIVERY_SHARE"), Is.True);

            var centered = TacSimLookSilhouetteAuditModel.AutoCenterLookFrames(doc, out int fixedCount);
            Assert.That(fixedCount, Is.GreaterThanOrEqualTo(2));
            var after = TacSimLookSilhouetteAuditModel.Audit(centered);
            Assert.That(after.DollOffsetX, Is.EqualTo(0));
            Assert.That(after.DollOffsetY, Is.EqualTo(0));
            Assert.That(after.Findings.Exists(f => f.Code == "OFF_CENTER_DOLL"), Is.False);
            Assert.That(after.Findings.Exists(f => f.Code == "OFF_CENTER_SPRITE"), Is.False);
        }

        [Test]
        public void LookSilhouetteAudit_EnforcesCanonical2PctHeightAndHalfToDoubleWidth_AndShiftsMuzzles()
        {
            var models = new[]
            {
                new StudioModelCatalogEntry { Id = "mc.lt.fox_biped", SizeWidthCm = 963, SizeHeightCm = 1100, AssetPack = "Mechs" }
            };
            var shippedBiped = JsonNode.Parse(@"{
                ""id"": ""biped"", ""label"": ""Biped"", ""short"": ""BP"",
                ""model"": ""mc.lt.fox_biped"", ""size_cm"": [520, 1100],
                ""units"": [""tacsim.unit.biped_mk1""]
            }");
            Assert.AreEqual(0, TacSimLookSilhouetteAuditModel.Audit(shippedBiped, models).Findings.Count);

            var tallMismatch = JsonNode.Parse(@"{
                ""id"": ""biped"", ""label"": ""Biped"", ""short"": ""BP"",
                ""model"": ""mc.lt.fox_biped"", ""size_cm"": [520, 1160],
                ""units"": [""tacsim.unit.biped_mk1""]
            }");
            var bad = TacSimLookSilhouetteAuditModel.Audit(tallMismatch, models);
            Assert.IsTrue(bad.Findings.Exists(f => f.Code == "MODEL_SIZE_MISMATCH" && f.Severity == "error"));

            var snapped = TacSimLookSilhouetteAuditModel.SyncLookSizeToModel(tallMismatch, models, out bool changed);
            Assert.IsTrue(changed);
            Assert.AreEqual(0, TacSimLookSilhouetteAuditModel.Audit(snapped, models).Findings.Count);

            var spriteDoc = JsonNode.Parse(@"{
                ""id"": ""muzzle_test"", ""label"": ""Muzzle Test"", ""short"": ""MT"",
                ""size_cm"": [400, 200], ""units"": [""tacsim.unit.line_tank""],
                ""sprites"": {
                    ""size"": [8, 8], ""anchor"": [1, 7],
                    ""palette"": { ""t"": ""team"", ""k"": ""black"" },
                    ""facings"": {
                        ""front"": {
                            ""still"": [""tk......"",""kt......"",""........"",""........"",""........"",""........"",""........"",""........""],
                            ""moving"": [],
                            ""muzzles"": { ""cannon"": [1, 0] }
                        }
                    }
                }
            }");
            var centered = TacSimLookSilhouetteAuditModel.AutoCenterLookFrames(spriteDoc, out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 1);
            var muzzle = centered["sprites"]["facings"]["front"]["muzzles"]["cannon"];
            Assert.AreEqual(4, muzzle[0].AsInt());
            Assert.AreEqual(0, muzzle[1].AsInt());
            Assert.AreEqual(4, centered["sprites"]["anchor"][0].AsInt());
            Assert.AreEqual(7, centered["sprites"]["anchor"][1].AsInt());
        }

        [Test]
        public void LookSilhouetteAudit_PopulatesFacingMetricsAndFlagsUnknownPaletteGlyphs()
        {
            var badGlyphDoc = JsonNode.Parse(@"{
                ""id"": ""glyph_test"", ""label"": ""Glyph Test"", ""short"": ""GT"",
                ""size_cm"": [400, 200],
                ""sprites"": {
                    ""size"": [4, 4], ""anchor"": [2, 3],
                    ""palette"": { ""t"": ""team"" },
                    ""facings"": {
                        ""front"": {
                            ""still"": ["".tZ."", "".tt."", "".tQ."", ""....""],
                            ""moving"": []
                        }
                    }
                }
            }");

            var rep = TacSimLookSilhouetteAuditModel.Audit(badGlyphDoc);
            Assert.AreEqual(1, rep.FacingMetrics.Count);
            Assert.AreEqual("front", rep.FacingMetrics[0].Facing);
            Assert.AreEqual(2, rep.FacingMetrics[0].BboxWidth);
            Assert.AreEqual(3, rep.FacingMetrics[0].BboxHeight);
            var finding = rep.Findings.Find(f => f.Code == "UNKNOWN_PALETTE_GLYPH");
            Assert.IsNotNull(finding);
            Assert.AreEqual("error", finding.Severity);
            StringAssert.Contains("Q, Z", finding.Message);
        }

        [Test]
        public void LookSilhouetteAudit_PreservesDocReferenceOnNoOpAutoCenter()
        {
            var centered = JsonNode.Parse(@"{
                ""id"": ""centered_biped"",
                ""label"": ""Centered Biped"",
                ""short"": ""CB"",
                ""size_cm"": [520, 1100],
                ""doll"": {
                    ""view"": ""top"",
                    ""legend"": { ""H"": { ""section"": ""hull"" } },
                    ""rows"": [""...."", "".HH."", "".HH."", ""....""]
                }
            }");
            var result = TacSimLookSilhouetteAuditModel.AutoCenterLookFrames(centered, out int fixedCount);
            Assert.AreEqual(0, fixedCount);
            Assert.AreSame(centered, result);
        }

        [Test]
        public void LookStudioView_VisualReadinessAndFullHealer_WorksEndToEnd()
        {
            var rootGo = new UnityEngine.GameObject("LookViewTestRoot");
            try
            {
                JsonNode mutated = null;
                string statusMsg = null;
                var view = new TacSimLookStudioView(rootGo.transform, null, (doc, msg) =>
                {
                    mutated = doc;
                    statusMsg = msg;
                });

                var catalog = new ContentStudioCatalog();
                catalog.Models.Add(new StudioModelCatalogEntry
                {
                    Id = "mc.lt.fox_biped",
                    SizeWidthCm = 963,
                    SizeHeightCm = 1100,
                    AssetPack = "Mechs"
                });

                var broken = JsonNode.Parse(@"{
                    ""id"": ""skiff_v197"", ""label"": ""Skiff"", ""short"": ""SKF"",
                    ""model"": ""mc.missing.ghost"", ""size_cm"": [500, 300],
                    ""units"": [""tacsim.unit.line_tank""],
                    ""doll"": {
                        ""view"": ""top"",
                        ""legend"": { ""L"": { ""section"": ""hull"", ""facet"": ""left"" }, ""R"": { ""section"": ""hull"", ""facet"": ""right"" } },
                        ""rows"": [""LLL......."", ""LLLLLL...."", ""LLLLLL...."", ""LLL.......""]
                    },
                    ""sprites"": {
                        ""size"": [8, 6], ""anchor"": [1, 5],
                        ""palette"": { ""s"": ""steel-dark"", ""u"": ""rubber-light"" },
                        ""facings"": {
                            ""front"": { ""still"": [""........"", ""suQ....."", ""ssu....."", ""suu....."", ""........"", ""........""], ""moving"": [], ""muzzles"": { ""cannon"": [2, 1] } },
                            ""rear"":  { ""still"": [""........"", ""........"", ""........"", ""........"", ""........"", ""........""], ""moving"": [] }
                        }
                    }
                }");

                view.Refresh(broken, catalog);
                Assert.IsNotNull(view.LastVisualReadiness);
                Assert.AreEqual("F", view.LastVisualReadiness.Grade);
                Assert.AreEqual(9, view.LastVisualReadiness.AutoFixableCount);
                StringAssert.Contains("Visual Readiness: Grade F", view.SummaryText);

                var res = view.TriggerHealLookVisuals();
                Assert.IsNotNull(res);
                Assert.IsTrue(res.Changed);
                Assert.IsNotNull(mutated);
                StringAssert.Contains("Grade A", statusMsg);
                Assert.AreEqual(100, view.LastVisualReadiness.ReadinessScore);
                Assert.AreEqual("A", view.LastVisualReadiness.Grade);
                Assert.AreEqual(0, view.LastVisualReadiness.AutoFixableCount);

                var res2 = view.TriggerHealLookVisuals();
                Assert.IsFalse(res2.Changed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
