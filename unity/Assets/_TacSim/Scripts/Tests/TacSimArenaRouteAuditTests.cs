using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimArenaRouteAuditTests
    {
        [Test]
        public void ComputesBalancedDijkstraRoadTimingsOnSymmetricalArena()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.test"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.arena.test"": {
                        ""kind"": ""arena"",
                        ""def"": {
                            ""label"": ""Test Arena"",
                            ""cols"": 256,
                            ""rows"": 256,
                            ""cell_cm"": 1000,
                            ""entry_zones"": [
                                { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                                { ""team"": ""blue"", ""x0"": 240, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                            ],
                            ""key_spots"": [{ ""name"": ""The Crossroads"", ""x"": 128, ""y"": 100 }],
                            ""waypoints"": {
                                ""nodes"": [
                                    { ""id"": ""muster_red"", ""x"": 8, ""y"": 100 },
                                    { ""id"": ""xroads"", ""x"": 128, ""y"": 100 },
                                    { ""id"": ""muster_blue"", ""x"": 248, ""y"": 100 }
                                ],
                                ""edges"": [
                                    [""muster_red"", ""xroads""],
                                    [""xroads"", ""muster_blue""]
                                ]
                            },
                            ""modes"": [{ ""mode"": ""hold"", ""spot"": ""The Crossroads"", ""radius_cells"": 6, ""hold_ms"": 120000 }],
                            ""tanks"": [
                                { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 8, ""y"": 100, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 248, ""y"": 100, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                            ]
                        }
                    }
                }
            }");

            var rep = TacSimArenaRouteAuditModel.Analyze(doc);
            Assert.IsNotNull(rep);
            Assert.AreEqual(1, rep.ComponentCount);
            Assert.AreEqual(0, rep.ErrorCount);
            Assert.AreEqual(0, rep.WarningCount);
            Assert.AreEqual(1200, rep.Objectives[0].RedRoadM);
            Assert.AreEqual(1200, rep.Objectives[0].BlueRoadM);
            Assert.AreEqual(80, rep.Objectives[0].RedTankS);
            Assert.IsTrue(rep.Objectives[0].Balanced);

            TacSimArenaRouteAuditModel.HealGraphAndSpawns(doc, out int noopCount);
            Assert.AreEqual(0, noopCount);
        }

        [Test]
        public void HealsDanglingEdgesSplitGraphAndOutOfZoneSpawns()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.broken"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.arena.broken"": {
                        ""kind"": ""arena"",
                        ""def"": {
                            ""label"": ""Broken Arena"",
                            ""cols"": 256,
                            ""rows"": 256,
                            ""cell_cm"": 1000,
                            ""entry_zones"": [
                                { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                                { ""team"": ""blue"", ""x0"": 240, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                            ],
                            ""key_spots"": [{ ""name"": ""The Crossroads"", ""x"": 128, ""y"": 100 }],
                            ""waypoints"": {
                                ""nodes"": [
                                    { ""id"": ""muster_red"", ""x"": 8, ""y"": 100 },
                                    { ""id"": ""xroads"", ""x"": 128, ""y"": 100 },
                                    { ""id"": ""muster_blue"", ""x"": 248, ""y"": 100 }
                                ],
                                ""edges"": [
                                    [""muster_red"", ""xroads""],
                                    [""xroads"", ""ghost""]
                                ]
                            },
                            ""modes"": [{ ""mode"": ""hold"", ""spot"": ""The Crossroads"", ""radius_cells"": 6, ""hold_ms"": 120000 }],
                            ""tanks"": [
                                { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 55, ""y"": 100, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 248, ""y"": 100, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                            ]
                        }
                    }
                }
            }");

            var before = TacSimArenaRouteAuditModel.Analyze(doc);
            Assert.AreEqual(1, before.DanglingEdgeCount);
            Assert.AreEqual(2, before.ComponentCount);
            Assert.AreEqual(1, before.OutOfZoneSpawnCount);

            var healed = TacSimArenaRouteAuditModel.HealGraphAndSpawns(doc, out int fixedCount);
            Assert.AreEqual(3, fixedCount);

            var after = TacSimArenaRouteAuditModel.Analyze(healed);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.OutOfZoneSpawnCount);
            Assert.AreEqual(1, after.ComponentCount);
            Assert.IsTrue(after.Objectives[0].RedReachable);
            Assert.IsTrue(after.Objectives[0].BlueReachable);
        }
    }
}
