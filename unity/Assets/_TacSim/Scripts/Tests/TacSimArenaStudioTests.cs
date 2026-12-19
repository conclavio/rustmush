using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimArenaStudioTests
    {
        private const string ProvingGroundJson = @"{
          ""manifest"": { ""id"": ""tacsim.pack.proving_ground"", ""version"": 5, ""kind"": ""campaign_seed"" },
          ""entries"": {
            ""tacsim.arena.proving_ground"": {
              ""kind"": ""arena"",
              ""def"": {
                ""label"": ""The Proving Ground"",
                ""region"": ""region.proving_ground"",
                ""cols"": 256,
                ""rows"": 256,
                ""cell_cm"": 1000,
                ""key_spots"": [
                  { ""name"": ""The Crossroads"", ""x"": 128, ""y"": 97 },
                  { ""name"": ""The Ford"", ""x"": 64, ""y"": 97 }
                ],
                ""waypoints"": {
                  ""nodes"": [
                    { ""id"": ""muster_red"", ""x"": 6, ""y"": 97 },
                    { ""id"": ""xroads"", ""x"": 128, ""y"": 97 },
                    { ""id"": ""muster_blue"", ""x"": 249, ""y"": 97 }
                  ],
                  ""edges"": [
                    [""muster_red"", ""xroads""],
                    [""xroads"", ""muster_blue""]
                  ]
                },
                ""modes"": [
                  { ""mode"": ""hold"", ""spot"": ""The Crossroads"", ""radius_cells"": 6, ""hold_ms"": 120000 }
                ],
                ""tanks"": [
                  { ""id"": ""red_1"", ""name"": ""Red Tank 1"", ""team"": ""red"", ""x"": 6, ""y"": 97, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                  { ""id"": ""red_2"", ""name"": ""Red Tank 2"", ""team"": ""red"", ""x"": 6, ""y"": 95, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                  { ""id"": ""blue_1"", ""name"": ""Blue Tank 1"", ""team"": ""blue"", ""x"": 249, ""y"": 97, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                ]
              }
            }
          }
        }";

        [Test]
        public void Analyze_ChecksWaypointConnectivityFairnessAndMirroring()
        {
            var doc = JsonNode.Parse(ProvingGroundJson);
            var report = TacSimArenaStudioModel.Analyze(doc);

            Assert.IsNotNull(report);
            Assert.AreEqual(2560, report.WidthM);
            Assert.AreEqual(1, report.ConnectedComponents);
            Assert.IsTrue(report.MustersConnected);
            Assert.AreEqual(2, report.RedCount);
            Assert.AreEqual(1, report.BlueCount);
            Assert.AreEqual(1, report.Objectives.Count);
            Assert.IsTrue(report.Objectives[0].Balanced);

            var mirrored = TacSimArenaStudioModel.MirrorRedToBlueSpawns(doc);
            var balanced = TacSimArenaStudioModel.Analyze(mirrored);
            Assert.AreEqual(2, balanced.RedCount);
            Assert.AreEqual(2, balanced.BlueCount);
            Assert.AreEqual(0, balanced.Diagnostics.Count);

            var moved = TacSimArenaStudioModel.MoveKeySpot(mirrored, "The Crossroads", 140, 100);
            var withWp = TacSimArenaStudioModel.AddWaypointNode(moved, "spur_north", 140, 150, "xroads");
            var tunedHold = TacSimArenaStudioModel.UpdateHoldMode(withWp, 0, "The Crossroads", 8, 90000);
            var tunedTank = TacSimArenaStudioModel.UpdateTankSpawn(tunedHold, "red_1", 8, null, 45000);
            var finalRep = TacSimArenaStudioModel.Analyze(tunedTank);

            Assert.AreEqual(4, finalRep.WaypointNodeCount);
            Assert.AreEqual(1, finalRep.ConnectedComponents);
            Assert.AreEqual(80, finalRep.Objectives[0].RadiusM);
            Assert.AreEqual(90, finalRep.Objectives[0].HoldSeconds);
        }

        [Test]
        public void Analyze_FlagsCanonicalHoldEntryOverlapAndDuplicateTankCell()
        {
            const string badArenaJson = @"{
              ""manifest"": { ""id"": ""tacsim.pack.bad"", ""version"": 1 },
              ""entries"": {
                ""tacsim.arena.bad"": {
                  ""kind"": ""arena"",
                  ""def"": {
                    ""label"": ""Bad Arena"",
                    ""cols"": 256,
                    ""rows"": 256,
                    ""cell_cm"": 1000,
                    ""entry_zones"": [
                      { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                      { ""team"": ""blue"", ""x0"": 240, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                    ],
                    ""key_spots"": [{ ""name"": ""Edge Spot"", ""x"": 18, ""y"": 100 }],
                    ""waypoints"": {
                      ""nodes"": [{ ""id"": ""muster_red"", ""x"": 6, ""y"": 100 }, { ""id"": ""muster_blue"", ""x"": 249, ""y"": 100 }],
                      ""edges"": [[""muster_red"", ""muster_blue""], [""muster_red"", ""muster_red""]]
                    },
                    ""modes"": [{ ""mode"": ""hold"", ""spot"": ""Edge Spot"", ""radius_cells"": 6, ""hold_ms"": 90500 }],
                    ""tanks"": [
                      { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 6, ""y"": 100, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                      { ""id"": ""red_2"", ""name"": ""Red 2"", ""team"": ""red"", ""x"": 6, ""y"": 100, ""heading_mdeg"": 400000, ""unit"": ""tacsim.unit.line_tank"" },
                      { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 249, ""y"": 100, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" },
                      { ""id"": ""blue_2"", ""name"": ""Blue 2"", ""team"": ""blue"", ""x"": 249, ""y"": 98, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                    ]
                  }
                }
              }
            }";

            var rep = TacSimArenaStudioModel.Analyze(JsonNode.Parse(badArenaJson));
            Assert.IsTrue(rep.Diagnostics.Exists(d => d.Contains("DUPLICATE_TANK_CELL")));
            Assert.IsTrue(rep.Diagnostics.Exists(d => d.Contains("INVALID_TANK_HEADING")));
            Assert.IsTrue(rep.Diagnostics.Exists(d => d.Contains("SELF_LOOP_WAYPOINT_EDGE")));
            Assert.IsTrue(rep.Diagnostics.Exists(d => d.Contains("HOLD_DURATION_INVALID")));
            Assert.IsTrue(rep.Diagnostics.Exists(d => d.Contains("HOLD_OVERLAPS_ENTRY_ZONE")));
            Assert.IsTrue(rep.Objectives[0].OverlapsEntryZone);
        }
    }
}
