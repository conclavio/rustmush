using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimShipInteriorAuditTests
    {
        private const string CorvetteJson = @"{
          ""manifest"": { ""id"": ""tacsim.pack.corvette"", ""version"": 3 },
          ""entries"": {
            ""tacsim.unit.corvette"": {
              ""kind"": ""unit"",
              ""def"": {
                ""label"": ""Corvette"",
                ""class"": ""capital"",
                ""logistics"": {
                  ""dry_mass_t"": 240,
                  ""berths"": 4,
                  ""occupant_allowance_kg"": 100,
                  ""payload_ceiling_kg"": 181000,
                  ""stowage"": {
                    ""cargo"": { ""limits"": { ""si.mass_kg"": 100000 } },
                    ""propellant"": { ""limits"": { ""si.mass_kg"": 80000 } },
                    ""provisions"": { ""limits"": { ""si.mass_kg"": 480 } }
                  }
                },
                ""interior"": {
                  ""space"": ""airlock"",
                  ""store"": ""stowage"",
                  ""berths_slot"": { ""id"": ""berths"", ""maximum_items"": 2 },
                  ""rooms"": [
                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                    { ""id"": ""engineering"", ""name"": ""Engineering"", ""kind"": ""walkable"" },
                    { ""id"": ""stowage"", ""name"": ""Stowage"", ""kind"": ""store"" }
                  ],
                  ""exits"": [{ ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""bridge""] }]
                }
              }
            }
          }
        }";

        [Test]
        public void Analyze_FlagsUnreachableRoomOneWayHatchBerthMismatchAndRepairsThem()
        {
            var doc = JsonNode.Parse(CorvetteJson);
            var rep = TacSimShipInteriorAuditModel.Analyze(doc);

            Assert.IsTrue(rep.HasInterior);
            Assert.AreEqual(3, rep.WalkableRoomCount);
            Assert.AreEqual(2, rep.ReachableWalkableCount);
            CollectionAssert.AreEqual(new[] { "engineering" }, rep.UnreachableRoomIds);
            Assert.AreEqual(1, rep.AsymmetricHatches.Count);
            Assert.IsFalse(rep.BerthsInSync);
            Assert.AreEqual(60.0, rep.CrewEnduranceDays.Value, 0.1);
            Assert.AreEqual(120.0, rep.PayloadMarginKg, 0.1);

            var fixed1 = TacSimShipInteriorAuditModel.RepairReturnHatch(doc, "airlock", "bridge");
            var fixed2 = TacSimShipInteriorAuditModel.RepairReturnHatch(fixed1, "engineering", "bridge");
            var fixed3 = TacSimShipInteriorAuditModel.RepairReturnHatch(fixed2, "bridge", "engineering");
            var fixed4 = TacSimShipInteriorAuditModel.SyncBerthSlotCapacity(fixed3);
            var clean = TacSimShipInteriorAuditModel.Analyze(fixed4);
            Assert.AreEqual(0, clean.UnreachableRoomIds.Count);
            Assert.AreEqual(0, clean.AsymmetricHatches.Count);
            Assert.IsTrue(clean.BerthsInSync);
            Assert.AreEqual(100, clean.ReadinessScore);
        }
    }
}
