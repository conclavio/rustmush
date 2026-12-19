using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStorefrontEconomicsTests
    {
        private const string PortPackJson = @"{
          ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 1 },
          ""entries"": {
            ""ceres_port"": {
              ""kind"": ""port"",
              ""def"": {
                ""venue"": ""Ceres Freeport"",
                ""orgs"": [{ ""id"": ""freeport_exchange"", ""capital_major"": 250000 }],
                ""vendors"": [{
                  ""org"": ""freeport_exchange"",
                  ""stock"": [{ ""good"": ""metals"", ""qty"": 4000 }],
                  ""asks"": [{ ""good"": ""metals"", ""price_major"": 200 }],
                  ""bids"": [
                    { ""good"": ""metal_ore"", ""price_major"": 70, ""intake"": 240 },
                    { ""good"": ""metals"", ""price_major"": 220, ""intake"": 50 }
                  ],
                  ""mill"": [{
                    ""ore"": ""metal_ore"", ""into"": ""metals"",
                    ""ratio"": { ""ore"": 5, ""product"": 2 },
                    ""batch_t"": 20, ""per_ic_day_t"": 40
                  }]
                }]
              }
            }
          }
        }";

        [Test]
        public void AnalyzePort_ComputesMillDailyProfitAndRepairsInvertedSpreads()
        {
            var doc = JsonNode.Parse(PortPackJson);
            var rep = TacSimStorefrontEconomicsModel.AnalyzePort(doc["entries"]["ceres_port"]["def"]);

            Assert.AreEqual(1, rep.Vendors.Count);
            Assert.AreEqual(800000.0, rep.TotalStockValuationCr, 0.5);
            Assert.AreEqual(400, rep.TotalDailyMillProfitCr);
            CollectionAssert.AreEqual(new[] { "metals" }, rep.SamePortArbitrageGoods);

            var fixedDoc = TacSimStorefrontEconomicsModel.RepairPortInvertedSpreads(doc, "ceres_port", 10.0, out int fixedCount);
            Assert.AreEqual(1, fixedCount);

            var clean = TacSimStorefrontEconomicsModel.AnalyzePort(fixedDoc["entries"]["ceres_port"]["def"]);
            Assert.AreEqual(0, clean.SamePortArbitrageGoods.Count);
            Assert.AreEqual(0, clean.Vendors[0].InvertedSpreadCount);
        }
    }
}
