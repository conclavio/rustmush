using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimUnitHardpointAuditTests
    {
        [Test]
        public void HardpointAuditFlagsMissingThermalSinkAndRequiresAndRepairsBoth()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.custom_laser"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.custom_laser"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Laser Rig"",
                            ""class"": ""armour"",
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 200, ""facets"": [] }, { ""id"": ""turret"", ""internals"": 150, ""facets"": [] }],
                            ""components"": [
                                { ""id"": ""beam"", ""section"": ""turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                { ""id"": ""sight"", ""section"": ""turret"", ""role"": { ""kind"": ""sensor"", ""sensor"": ""tacsim.sensor.visual_mk1"" } },
                                { ""id"": ""power"", ""section"": ""hull"", ""role"": { ""kind"": ""power"", ""plant"": ""tacsim.plant.vehicle_mk1"" } }
                            ]
                        }
                    }
                }
            }");

            var rep = TacSimUnitHardpointAuditModel.Analyze(doc);
            Assert.AreEqual(4.0, rep.TotalHeatPerS, 0.01);
            Assert.AreEqual(2400, rep.MaxWeaponRangeM);
            Assert.AreEqual(600, rep.MaxSightRangeM);
            Assert.AreEqual(3, rep.MissingRequires.Count);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_THERMAL_SINK"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_MANIFEST_REQUIRES"));

            var synced = TacSimUnitHardpointAuditModel.SyncManifestRequires(doc, out int added);
            Assert.AreEqual(3, added);
            var tuned = TacSimUnitHardpointAuditModel.AutoTuneThermalSink(synced, out long hMax, out long diss);
            Assert.AreEqual(60L, hMax);
            Assert.AreEqual(3L, diss);

            var clean = TacSimUnitHardpointAuditModel.Analyze(tuned);
            Assert.AreEqual(0, clean.ErrorCount);
            Assert.AreEqual(75, clean.SustainableDutyPct);
            Assert.AreEqual(100, clean.ReadinessScore);
        }
    }
}
