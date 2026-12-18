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
        }
    }
}
