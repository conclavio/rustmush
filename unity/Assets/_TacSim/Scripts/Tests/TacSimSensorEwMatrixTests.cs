using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSensorEwMatrixTests
    {
        [Test]
        public void SensorEwMatrix_ComputesDoc16VisualCounterDetectionAndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.visual_mk1"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.visual_mk1"": {
                        ""kind"": ""sensor"",
                        ""def"": {
                            ""label"": ""Mk1 visual sight"",
                            ""max_range_cells"": 60,
                            ""max_attenuation"": 40,
                            ""share_range_cells"": 90,
                            ""signature"": [
                                { ""class"": ""ground"", ""moving_permille"": 1000, ""stopped_permille"": 900 },
                                { ""class"": ""woods_heavy"", ""moving_permille"": 500, ""stopped_permille"": 800 }
                            ],
                            ""emission"": null,
                            ""jamming"": null
                        }
                    }
                }
            }");

            var rep = TacSimSensorEwMatrixModel.Analyze(doc["entries"]["tacsim.sensor.visual_mk1"]["def"]);
            Assert.That(rep.Role, Is.EqualTo("sight"));
            Assert.That(rep.ClearRangeM, Is.EqualTo(540));
            Assert.That(rep.JammedOnePodRangeM, Is.EqualTo(81));
            Assert.That(rep.BurnThroughOnePodRangeM, Is.EqualTo(121));
            Assert.That(rep.PiercesLightWoodsClear, Is.True);
            Assert.That(rep.PiercesHeavyWoodsClear, Is.False);
            Assert.That(rep.Findings.Exists(f => f.Code == "STOPPED_EXCEEDS_MOVING"), Is.True);

            // The server takes the row and the share radius, so they are the author's to change.
            Assert.AreSame(doc, TacSimSensorEwMatrixModel.NormalizeBounds(doc, "tacsim.sensor.visual_mk1", out int fixedCount));
            Assert.AreEqual(0, fixedCount);
        }

        [Test]
        public void SensorEwMatrix_FlagsOverRecoveryFilterAndMendsOnlyARecoveryPast1000()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.eccm_mk1"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.eccm_mk1"": {
                        ""kind"": ""sensor"",
                        ""def"": {
                            ""label"": ""Mk1 filter"",
                            ""emission"": { ""attenuation_recovery"": 25, ""signature_recovery_permille"": 900 },
                            ""jamming"": null
                        }
                    }
                }
            }");

            var rep = TacSimSensorEwMatrixModel.Analyze(doc["entries"]["tacsim.sensor.eccm_mk1"]["def"]);
            Assert.That(rep.Role, Is.EqualTo("filter"));
            Assert.That(rep.Findings.Exists(f => f.Code == "OVER_RECOVERY_FILTER"), Is.True);

            Assert.AreSame(doc, TacSimSensorEwMatrixModel.NormalizeBounds(doc, "tacsim.sensor.eccm_mk1", out int fixedCount));
            Assert.AreEqual(0, fixedCount);
            doc["entries"]["tacsim.sensor.eccm_mk1"]["def"]["emission"]["signature_recovery_permille"] = JsonNode.FromLong(1200);
            var mended = TacSimSensorEwMatrixModel.NormalizeBounds(doc, "tacsim.sensor.eccm_mk1", out fixedCount);
            Assert.AreEqual(1, fixedCount);
            Assert.AreEqual(1000, mended["entries"]["tacsim.sensor.eccm_mk1"]["def"]["emission"].Int("signature_recovery_permille", -1));
        }

        [Test]
        public void SensorEwMatrix_EnforcesCanonicalRustSensorDefBoundsAndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.broken_sight"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.broken_sight"": {
                        ""kind"": ""sensor"",
                        ""def"": {
                            ""label"": ""Broken Sight"",
                            ""max_range_cells"": 2048,
                            ""max_attenuation"": 150,
                            ""classify_after_ms"": 900000,
                            ""share_range_cells"": 300,
                            ""signature"": [
                                { ""class"": ""ground"", ""moving_permille"": 1200, ""stopped_permille"": 900 },
                                { ""class"": ""ground"", ""moving_permille"": 900, ""stopped_permille"": 800 }
                            ],
                            ""emission"": null,
                            ""jamming"": null
                        }
                    }
                }
            }");

            var before = TacSimSensorEwMatrixModel.Analyze(doc["entries"]["tacsim.sensor.broken_sight"]["def"]);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "RANGE_OUT_OF_BOUNDS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "ATTENUATION_OUT_OF_BOUNDS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "CLASSIFY_OUT_OF_BOUNDS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "SHARE_OUT_OF_BOUNDS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "DUPLICATE_SIGNATURE_CLASS"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "SIGNATURE_OVER_1000"));

            var fixedDoc = TacSimSensorEwMatrixModel.NormalizeBounds(doc, "tacsim.sensor.broken_sight", out int fixedCount);
            Assert.AreEqual(6, fixedCount);
            var after = TacSimSensorEwMatrixModel.Analyze(fixedDoc["entries"]["tacsim.sensor.broken_sight"]["def"]);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(4, after.Scenarios.Count);
        }

        [Test]
        public void SensorEwMatrix_ClampsNegativeShareToZeroAndPreservesSingleAxisFilter()
        {
            var negDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.neg"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.neg"": {
                        ""kind"": ""sensor"",
                        ""def"": { ""label"": ""Neg Sight"", ""max_range_cells"": 60, ""max_attenuation"": 40, ""share_range_cells"": -10 }
                    }
                }
            }");
            var fixedNeg = TacSimSensorEwMatrixModel.NormalizeBounds(negDoc, "tacsim.sensor.neg", out int negFixes);
            Assert.AreEqual(1, negFixes);
            Assert.AreEqual(0, fixedNeg["entries"]["tacsim.sensor.neg"]["def"].Int("share_range_cells", -1));

            var filterDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.sig"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.sig"": {
                        ""kind"": ""sensor"",
                        ""def"": { ""label"": ""Sig Filter"", ""emission"": { ""attenuation_recovery"": 0, ""signature_recovery_permille"": 150 } }
                    }
                }
            }");
            TacSimSensorEwMatrixModel.NormalizeBounds(filterDoc, "tacsim.sensor.sig", out int filterFixes);
            Assert.AreEqual(0, filterFixes);
            Assert.AreEqual(3, TacSimSensorEwMatrixModel.Analyze(filterDoc["entries"]["tacsim.sensor.sig"]["def"]).Scenarios.Count);
        }

        [Test]
        public void SensorEwPackReadinessAndHealerWireThroughComponentStudioView()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.ew_suite"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.eccm_dual"": {
                        ""kind"": ""sensor"",
                        ""def"": {
                            ""label"": ""ECCM Filter Hybrid"",
                            ""max_range_cells"": 0,
                            ""jamming"": { ""radius_cells"": 6, ""attenuation_cost"": 25, ""signature_permille"": 150 },
                            ""emission"": { ""attenuation_recovery"": 25, ""signature_recovery_permille"": 75 }
                        }
                    }
                }
            }");

            var parent = new GameObject("SensorEwViewTest");
            JsonNode committed = null;
            var view = new TacSimComponentStudioView(parent.transform, null, (next, _) => committed = next);
            view.Refresh(doc, "tacsim.sensor.eccm_dual", new ContentStudioCatalog());

            Assert.IsNotNull(view.LastSensorEwPackReadiness);
            Assert.AreEqual(70, view.LastSensorEwPackReadiness.ReadinessScore);
            Assert.AreEqual("C", view.LastSensorEwPackReadiness.Grade);
            StringAssert.Contains("EW Readiness: Grade C", view.TelemetryText);

            var heal = view.TriggerHealSensorEwPack();
            Assert.IsNotNull(heal);
            Assert.IsTrue(heal.Changed);
            Assert.AreEqual(1, heal.TotalActions);
            Assert.IsNotNull(committed);
            Assert.AreEqual(1, committed["entries"]["tacsim.sensor.eccm_dual"]["def"].Int("max_range_cells", -1));
            // The server takes a sensor with both blocks.
            Assert.IsTrue(committed["entries"]["tacsim.sensor.eccm_dual"]["def"]["jamming"].IsObject);
            Assert.IsTrue(committed["entries"]["tacsim.sensor.eccm_dual"]["def"]["emission"].IsObject);

            view.Refresh(committed, "tacsim.sensor.eccm_dual", new ContentStudioCatalog());
            Assert.AreEqual(85, view.LastSensorEwPackReadiness.ReadinessScore);
            Assert.AreEqual(0, view.LastSensorEwPackReadiness.AutoFixableCount);
            Assert.IsFalse(TacSimSensorEwMatrixModel.HealPack(committed).Changed);

            Assert.IsNotNull(view.LastCatalogSensorEwSuite);
            Assert.AreEqual(1, view.LastCatalogSensorEwSuite.TotalPacks);
            Assert.AreEqual(1, view.LastCatalogSensorEwSuite.JammerCount);
            StringAssert.Contains("Sensor EW Suite Grade", view.TelemetryText);

            var jamDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.ecm_mk1"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.sensor.ecm_mk1"": {
                        ""kind"": ""sensor"",
                        ""def"": {
                            ""label"": ""Mk1 Jammer"",
                            ""max_range_cells"": 1,
                            ""jamming"": { ""radius_cells"": 6, ""attenuation_cost"": 25, ""signature_permille"": 150 }
                        }
                    }
                }
            }");
            view.Refresh(jamDoc, "tacsim.sensor.ecm_mk1", new ContentStudioCatalog());
            Assert.IsNotNull(view.LastCatalogSensorEwSuite);
            Assert.AreEqual(1, view.LastCatalogSensorEwSuite.JammerCount);
            StringAssert.Contains("Sensor EW Suite Grade", view.TelemetryText);

            var emptySuite = TacSimSensorEwMatrixModel.AuditCatalogSensorEwSuite(
                new System.Collections.Generic.List<TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput>());
            Assert.AreEqual(0, emptySuite.SuiteScore);
            Assert.AreEqual("F", emptySuite.Grade);
            Assert.AreEqual(1, emptySuite.Findings.Count);
            Assert.AreEqual("EMPTY_SENSOR_EW_SUITE", emptySuite.Findings[0].Code);
        }
    }
}
