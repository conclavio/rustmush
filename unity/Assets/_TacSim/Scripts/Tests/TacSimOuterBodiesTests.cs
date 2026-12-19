using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimOuterBodiesTests
    {
        private const string OuterBodiesJson = @"{
          ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
          ""entries"": {
            ""ceres_halo"": {
              ""kind"": ""body"",
              ""def"": {
                ""outer_kind"": ""asteroid_cluster"",
                ""orbit_au"": 2.86563,
                ""period_days"": 1681.861,
                ""phase_deg_at_epoch"": 0,
                ""radius_km"": 500,
                ""surface_mg"": 1,
                ""zone"": ""core"",
                ""ore_families"": [""ice_ore"", ""metal_ore""],
                ""elements"": [[73794240000, 2.767, 0.077, 10.53, 75.5, 82.0, 308.5, 0.214]]
              }
            },
            ""europa"": {
              ""kind"": ""body"",
              ""def"": {
                ""outer_kind"": ""moon"",
                ""parent"": ""jupiter"",
                ""orbit_au"": 0.00449,
                ""period_days"": 3.554,
                ""phase_deg_at_epoch"": 104.244,
                ""radius_km"": 1561,
                ""surface_mg"": 131,
                ""elements"": [[73794240000, 0.00448, 0.0096, 2.05, 349.2, 205.3, 43.4, 101.3]]
              }
            },
            ""uranus"": {
              ""kind"": ""body"",
              ""def"": {
                ""outer_kind"": ""planet"",
                ""orbit_au"": 20.025,
                ""period_days"": 30705.9,
                ""phase_deg_at_epoch"": 180,
                ""radius_km"": 25362,
                ""surface_mg"": 887,
                ""elements"": [
                  [73794240000, 20.025, 0.047, 0.77, 74.0, 96.9, 142.2, 0.0117],
                  [73809878400, 20.025, 0.047, 0.77, 74.0, 96.9, 144.3, 0.0117]
                ]
              }
            }
          }
        }";

        [Test]
        public void Analyze_CategorizesBodiesAndComputesBrachistochroneTransit()
        {
            var doc = JsonNode.Parse(OuterBodiesJson);
            var report = TacSimOuterBodiesModel.Analyze(doc);

            Assert.AreEqual(3, report.Bodies.Count);
            Assert.AreEqual(1, report.PlanetCount);
            Assert.AreEqual(1, report.MoonCount);
            Assert.AreEqual(1, report.ClusterCount);
            Assert.AreEqual(0, report.Warnings.Count);

            var ceres = report.Bodies.Find(b => b.Id == "ceres_halo");
            var uranus = report.Bodies.Find(b => b.Id == "uranus");
            var europa = report.Bodies.Find(b => b.Id == "europa");

            Assert.AreEqual(5.2085, europa.HeliocentricAu, 0.001);
            var transit = TacSimOuterBodiesModel.ComputeFlipBurnTransit(ceres, uranus, 0.0, 500.0);
            Assert.AreEqual(22.891, transit.DistanceAu, 0.02);
            Assert.Greater(transit.DurationDays, 15.0);
            Assert.IsTrue(transit.SynodicPeriodDays.HasValue);
            Assert.Greater(transit.SynodicPeriodDays.Value, 1700.0);
        }
    }
}
