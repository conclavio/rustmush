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

        [Test]
        public void HealsCollidingOutOfZoneSpawnsWithoutCellStackingAndNormalizesModes()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.collide"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.arena.collide"": {
                        ""kind"": ""arena"",
                        ""def"": {
                            ""label"": ""Collision Arena"",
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
                                    [""xroads"", ""muster_blue""],
                                    [""xroads"", ""xroads""]
                                ]
                            },
                            ""modes"": [{ ""mode"": ""hold"", ""spot"": ""The Crossroads"", ""radius_cells"": 40, ""hold_ms"": 12500 }],
                            ""tanks"": [
                                { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 50, ""y"": 100, ""heading_mdeg"": 450000, ""unit"": ""tacsim.unit.line_tank"" },
                                { ""id"": ""red_2"", ""name"": ""Red 2"", ""team"": ""red"", ""x"": 60, ""y"": 100, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 248, ""y"": 100, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                            ]
                        }
                    }
                }
            }");

            var before = TacSimArenaRouteAuditModel.Analyze(doc);
            Assert.Greater(before.ErrorCount, 0);
            Assert.AreEqual(1, before.InvalidModeCount);

            var healed = TacSimArenaRouteAuditModel.HealGraphAndSpawns(doc, out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 6);

            var after = TacSimArenaRouteAuditModel.Analyze(healed);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.DuplicateSpawnCellCount);
            Assert.AreEqual(0, after.OutOfZoneSpawnCount);
            Assert.AreEqual(0, after.InvalidModeCount);
        }

        [Test]
        public void FlagsDuplicateWaypointEdgeAndShrinksHoldRadiusToClearEntryZoneOverlap()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.overlap"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.arena.overlap"": {
                        ""kind"": ""arena"",
                        ""def"": {
                            ""label"": ""Overlap Arena"",
                            ""cols"": 256,
                            ""rows"": 256,
                            ""cell_cm"": 1000,
                            ""entry_zones"": [
                                { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                                { ""team"": ""blue"", ""x0"": 240, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                            ],
                            ""key_spots"": [{ ""name"": ""West Ridge"", ""x"": 18, ""y"": 100 }],
                            ""waypoints"": {
                                ""nodes"": [
                                    { ""id"": ""muster_red"", ""x"": 8, ""y"": 100 },
                                    { ""id"": ""ridge"", ""x"": 18, ""y"": 100 },
                                    { ""id"": ""muster_blue"", ""x"": 248, ""y"": 100 }
                                ],
                                ""edges"": [
                                    [""muster_red"", ""ridge""],
                                    [""ridge"", ""muster_red""],
                                    [""ridge"", ""muster_blue""]
                                ]
                            },
                            ""modes"": [{ ""mode"": ""hold"", ""spot"": ""West Ridge"", ""radius_cells"": 6, ""hold_ms"": 120000 }],
                            ""tanks"": [
                                { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 8, ""y"": 100, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 248, ""y"": 100, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                            ]
                        }
                    }
                }
            }");

            var before = TacSimArenaRouteAuditModel.Analyze(doc);
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "DUPLICATE_WAYPOINT_EDGE"));
            Assert.IsTrue(before.Findings.Exists(f => f.Code == "HOLD_OVERLAPS_ENTRY_ZONE"));

            var healed = TacSimArenaRouteAuditModel.HealGraphAndSpawns(doc, out int fixedCount);
            Assert.AreEqual(2, fixedCount);
            Assert.AreEqual(2, healed["entries"]["tacsim.arena.overlap"]["def"]["modes"][0].Int("radius_cells", 0));

            var after = TacSimArenaRouteAuditModel.Analyze(healed);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.IsFalse(after.Findings.Exists(f => f.Code == "DUPLICATE_WAYPOINT_EDGE"));
            Assert.IsFalse(after.Findings.Exists(f => f.Code == "HOLD_OVERLAPS_ENTRY_ZONE"));

            TacSimArenaRouteAuditModel.HealGraphAndSpawns(healed, out int secondPass);
            Assert.AreEqual(0, secondPass);
        }

        [Test]
        public void DoesNotSynthesizeUnrelatedObjectiveWhenModesReferenceUnknownSpots()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.unk_mode"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.arena.unk_mode"": {
                        ""kind"": ""arena"",
                        ""def"": {
                            ""label"": ""Unknown Mode Spot"",
                            ""cols"": 256,
                            ""rows"": 256,
                            ""cell_cm"": 1000,
                            ""key_spots"": [{ ""name"": ""Fallback Spot"", ""x"": 128, ""y"": 100 }],
                            ""waypoints"": { ""nodes"": [{ ""id"": ""muster_red"", ""x"": 8, ""y"": 100 }], ""edges"": [] },
                            ""modes"": [{ ""mode"": ""hold"", ""spot"": ""Nonexistent Spot"", ""radius_cells"": 6, ""hold_ms"": 120000 }],
                            ""tanks"": []
                        }
                    }
                }
            }");
            var rep = TacSimArenaRouteAuditModel.Analyze(doc);
            Assert.AreEqual(0, rep.Objectives.Count);
        }
    }
}
