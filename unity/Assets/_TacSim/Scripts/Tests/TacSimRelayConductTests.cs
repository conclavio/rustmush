using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimRelayConductTests
    {
        [Test]
        public void AnalyzeRelayService_ComputesBillingAndCatchesInvertedLadder()
        {
            var doc = JsonNode.Parse(@"{
              ""policy"": { ""bytes_per_unit"": 128, ""burst_units"": 8, ""window_period_s"": 86400, ""window_duration_s"": 3600 },
              ""retail"": { ""standard_minor"": 100, ""priority_minor"": 500 },
              ""billing"": {
                ""tariff"": { ""standard_minor"": 2500, ""priority_minor"": 10000, ""sovereign_minor"": 50000 },
                ""governments"": [{ ""port"": ""ceres_port"", ""institution"": ""freeport_registry"", ""government"": ""Ceres Freeport"" }]
              }
            }");

            Assert.AreEqual(ComponentDocShape.RelayService, TacSimContentStudioModel.DetectComponentDocShape(doc));
            var rep = TacSimRelayConductModel.AnalyzeRelayService(doc, 1024);
            Assert.AreEqual(8, rep.SampleUnits);
            Assert.IsTrue(rep.SampleFitsBurst);
            Assert.AreEqual(1, rep.GovernmentCount);
            Assert.AreEqual(0, rep.Warnings.Count);

            doc["retail"]["priority_minor"] = JsonNode.FromLong(50);
            var bad = TacSimRelayConductModel.AnalyzeRelayService(doc, 2048);
            Assert.IsFalse(bad.SampleFitsBurst);
            Assert.Greater(bad.Warnings.Count, 0);
        }

        [Test]
        public void AnalyzeProvingConduct_ChecksRoleCoverageAndSeeds()
        {
            var doc = JsonNode.Parse(@"{
              ""format"": 1,
              ""name"": ""safe_conduct.ground.v1"",
              ""escort"": ""tacsim.unit.line_tank"",
              ""carrier"": ""tacsim.unit.conduct_carrier"",
              ""seeds"": [2350, 2351],
              ""maximum_ms"": 120000,
              ""cases"": [""convoy"", ""blocked_route""],
              ""escort_cases"": [""convoy""],
              ""transit_cases"": [""convoy"", ""blocked_route""]
            }");

            Assert.AreEqual(ComponentDocShape.ProvingConduct, TacSimContentStudioModel.DetectComponentDocShape(doc));
            var rep = TacSimRelayConductModel.AnalyzeProvingConduct(doc);
            Assert.AreEqual(2, rep.TotalCases);
            Assert.AreEqual(1, rep.EscortCount);
            Assert.AreEqual(2, rep.TransitCount);
            Assert.AreEqual(2, rep.SeedCount);
            Assert.AreEqual(0, rep.Warnings.Count);
        }
    }
}
