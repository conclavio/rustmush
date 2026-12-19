using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimCorridorVoyageTests
    {
        private const string CorridorJson = @"{
          ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 1 },
          ""entries"": {
            ""ceres_port"": {
              ""kind"": ""port"",
              ""def"": {
                ""venue"": ""Ceres Freeport"",
                ""location"": ""ceres"",
                ""vendors"": [{
                  ""asks"": [
                    { ""good"": ""metals"", ""price_major"": 200 },
                    { ""good"": ""ice_ore"", ""price_major"": 40 },
                    { ""good"": ""strategic_ore"", ""price_major"": 200 }
                  ]
                }]
              }
            },
            ""stickney_port"": {
              ""kind"": ""port"",
              ""def"": {
                ""venue"": ""Stickney Yards"",
                ""location"": ""stickney"",
                ""vendors"": [{
                  ""bids"": [
                    { ""good"": ""metals"", ""price_major"": 260 },
                    { ""good"": ""ice_ore"", ""price_major"": 95 },
                    { ""good"": ""strategic_ore"", ""price_major"": 1500 }
                  ]
                }]
              }
            },
            ""route.ceres_stickney"": {
              ""kind"": ""route"",
              ""def"": { ""from"": ""ceres"", ""to"": ""stickney"", ""duration_days"": 4, ""hazard"": 2 }
            }
          }
        }";

        [Test]
        public void Simulate_ComputesNetVoyageProfitAndFlagsDominantOutlier()
        {
            var doc = JsonNode.Parse(CorridorJson);
            var rep = TacSimCorridorVoyageModel.Simulate(doc, null, "dray");

            Assert.AreEqual(3, rep.Legs.Count);
            Assert.AreEqual("strategic_ore", rep.Legs[0].GoodId);
            Assert.AreEqual(126800, rep.Legs[0].NetProfitCr);
            Assert.AreEqual(1, rep.OutlierCount);

            var fast = TacSimCorridorVoyageModel.Simulate(doc, null, "dray_p");
            Assert.AreEqual(86, fast.Legs[0].UnitsLoaded);
            Assert.Less(fast.Legs[0].EffectiveDays, rep.Legs[0].EffectiveDays);
        }
    }
}
