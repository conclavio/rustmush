using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStationDetailAuditTests
    {
        [Test]
        public void StationDetailAuditFlagsEmptyRoomsAndSeedsStarterDetails()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.sample_port"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""structure.port"": { ""kind"": ""structure"", ""def"": { ""name"": ""Sample Port"", ""floors"": [{ ""index"": 1, ""name"": ""Deck 1"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Main Concourse"", ""short_desc"": ""Hub"", ""desc"": ""Wide station concourse corridor."", ""kind"": ""exchange"", ""access"": ""public"", ""structure"": ""structure.port"", ""floor"": 1, ""rect"": [0, 0, 20, 20], ""details"": {} } },
                    ""item.stall"": { ""kind"": ""item"", ""def"": { ""name"": ""Alloy Desk"", ""desc"": ""Desk"", ""room"": ""room.concourse"" } }
                }
            }");

            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var rep = TacSimStationDetailAuditModel.Audit(bp);
            Assert.AreEqual(1, rep.EmptyRoomCount);
            Assert.AreEqual(0, rep.CoveragePct);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "EMPTY_ROOM_DETAILS"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "STOREFRONT_MISSING_DETAIL"));

            var seeded = TacSimStationDetailAuditModel.SeedMissingDetails(doc, bp, out int seededRooms, out int addedDetails);
            Assert.AreEqual(1, seededRooms);
            Assert.AreEqual(2, addedDetails);

            var after = TacSimStationDetailAuditModel.Audit(TacSimStationLayoutModel.ParseBlueprint(seeded));
            Assert.AreEqual(0, after.EmptyRoomCount);
            Assert.AreEqual(100, after.CoveragePct);
            Assert.AreEqual(2, after.TotalDetails);
        }
    }
}
