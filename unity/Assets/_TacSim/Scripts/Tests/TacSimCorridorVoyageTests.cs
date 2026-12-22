// The quick trade leg of the corridor studio (twin of web corridor-voyage-sim.test.ts).
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimCorridorVoyageTests
    {
        private static JsonNode Lane() => JsonNode.Parse(@"{ ""entries"": {
            ""ceres_port"": { ""kind"": ""port"", ""def"": { ""venue"": ""Ceres"", ""vendors"": [
                { ""org"": ""exchange"",
                  ""stock"": [{ ""good"": ""metals"", ""qty"": 40, ""grade"": 70, ""issue"": 3 }],
                  ""asks"": [{ ""good"": ""metals"", ""price_major"": 200, ""boards"": [""hall""] }],
                  ""bids"": [{ ""good"": ""structural_alloys"", ""price_major"": 520, ""intake"": 30 }] },
                { ""org"": ""coop"" }] } },
            ""stickney_port"": { ""kind"": ""port"", ""def"": { ""venue"": ""Stickney"", ""vendors"": [
                { ""org"": ""kasei"", ""asks"": [{ ""good"": ""structural_alloys"", ""price_major"": 450 }],
                  ""bids"": [{ ""good"": ""metals"", ""price_major"": 280, ""intake"": 12 }] },
                { ""org"": ""yards"" }] } },
            ""rock"": { ""kind"": ""port"", ""def"": { ""vendors"": [] } } } }");

        private static JsonNode Leg(string good, out string refusal, string seller = null, string buyer = null,
            double ask = 180.55, double bid = 243.4, string sellPort = "stickney_port") =>
            TacSimCorridorVoyageModel.UpsertCorridorTradeLeg(
                Lane(), "ceres_port", sellPort, good, ask, bid, out refusal, buyVendorOrg: seller, sellVendorOrg: buyer);

        private static JsonNode Vendor(JsonNode doc, string port, int i) => doc["entries"][port]["def"]["vendors"][i];

        [Test]
        public void ANewLegHasWholeCreditsAGradeAndAnIssue()
        {
            var doc = Leg("provisions", out string refusal);
            Assert.IsNull(refusal);
            var seller = Vendor(doc, "ceres_port", 0);
            Assert.AreEqual("{\"good\":\"provisions\",\"price_major\":181}", seller["asks"][1].ToJson());
            Assert.AreEqual("{\"good\":\"provisions\",\"qty\":100,\"grade\":50,\"issue\":1}", seller["stock"][1].ToJson());
            Assert.AreEqual("{\"good\":\"provisions\",\"price_major\":243,\"intake\":80}",
                Vendor(doc, "stickney_port", 0)["bids"][1].ToJson());
        }

        [Test]
        public void TheVendorThatMakesTheEmergencyBidsCannotSellTheGood()
        {
            var lane = Lane();
            lane["entries"]["ceres_port"]["def"]["emergency"] = JsonNode.Parse(@"{ ""org"": ""exchange"", ""goods"": [""provisions""] }");
            lane["entries"]["stickney_port"]["def"]["emergency"] = JsonNode.Parse(@"{ ""org"": ""yards"", ""goods"": [""provisions""] }");
            string Refusal(string good, string seller, string buyer = null)
            {
                TacSimCorridorVoyageModel.UpsertCorridorTradeLeg(
                    lane, "ceres_port", "stickney_port", good, 10, 12, out string refusal, buyVendorOrg: seller, sellVendorOrg: buyer);
                return refusal;
            }
            StringAssert.Contains("emergency bids for provisions", Refusal("provisions", "exchange"));
            StringAssert.Contains("yards makes the emergency bids", Refusal("provisions", "coop", "yards"));
            Assert.IsNull(Refusal("provisions", "coop"));
            Assert.IsNull(Refusal("metals", "exchange"));
        }

        [Test]
        public void LinesThatAreThereChangeOnlyTheirPrices()
        {
            var doc = Leg("metals", out _);
            var seller = Vendor(doc, "ceres_port", 0);
            Assert.AreEqual(181, seller["asks"][0].Int("price_major"));
            Assert.AreEqual("hall", seller["asks"][0]["boards"][0].AsString());
            Assert.AreEqual(Vendor(Lane(), "ceres_port", 0)["stock"].ToJson(), seller["stock"].ToJson());
            Assert.AreEqual(12, Vendor(doc, "stickney_port", 0)["bids"][0].Int("intake"));
        }

        [Test]
        public void AVendorThatTradesTheGoodTheOtherWayIsRefused()
        {
            Leg("structural_alloys", out string sells);
            StringAssert.Contains("exchange bids for structural_alloys already", sells);
            Leg("structural_alloys", out string buys, "coop");
            StringAssert.Contains("kasei sells structural_alloys already", buys);
            var doc = Leg("structural_alloys", out string none, "coop", "yards");
            Assert.IsNull(none);
            Assert.AreEqual(1, Vendor(doc, "ceres_port", 1)["asks"].Count);
            Assert.AreEqual(1, Vendor(doc, "stickney_port", 1)["bids"].Count);
        }

        [Test]
        public void ABadPriceOrPortOrVendorIsRefused()
        {
            Leg("provisions", out string price, ask: 0.4);
            Assert.IsNotNull(price);
            Leg("provisions", out string nan, bid: double.NaN);
            Assert.IsNotNull(nan);
            Leg("provisions", out string same, sellPort: "ceres_port");
            Assert.IsNotNull(same);
            Leg("provisions", out string empty, sellPort: "rock");
            Assert.IsNotNull(empty);
            Leg("provisions", out string nobody, "nobody");
            Assert.IsNotNull(nobody);
        }
    }
}
