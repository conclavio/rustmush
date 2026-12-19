using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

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

            var fixedDoc = TacSimSensorEwMatrixModel.NormalizeBounds(doc, "tacsim.sensor.visual_mk1", out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(2));
            var after = TacSimSensorEwMatrixModel.Analyze(fixedDoc["entries"]["tacsim.sensor.visual_mk1"]["def"]);
            Assert.That(after.Findings.Count, Is.EqualTo(0));
        }

        [Test]
        public void SensorEwMatrix_FlagsOverRecoveryFilterAndClamps()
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

            var fixedDoc = TacSimSensorEwMatrixModel.NormalizeBounds(doc, "tacsim.sensor.eccm_mk1", out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(1));
            var after = TacSimSensorEwMatrixModel.Analyze(fixedDoc["entries"]["tacsim.sensor.eccm_mk1"]["def"]);
            Assert.That(after.Findings.Count, Is.EqualTo(0));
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
            Assert.GreaterOrEqual(fixedCount, 6);
            var after = TacSimSensorEwMatrixModel.Analyze(fixedDoc["entries"]["tacsim.sensor.broken_sight"]["def"]);
            Assert.AreEqual(0, after.Findings.Count);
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
    }
}
