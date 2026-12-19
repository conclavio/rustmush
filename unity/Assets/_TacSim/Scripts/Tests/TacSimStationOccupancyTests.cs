using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStationOccupancyTests
    {
        [Test]
        public void Analyze_FlagsUnstaffedStorefrontCrowdedRoomAndOrphanNpc()
        {
            var doc = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4 },
              ""entries"": {
                ""struct.main"": { ""kind"": ""structure"", ""def"": { ""name"": ""Ring"", ""floors"": [{ ""index"": 1, ""name"": ""Concourse"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                ""room.market"": { ""kind"": ""room"", ""def"": { ""name"": ""Exchange"", ""surface"": { ""floor"": [""struct.main"", 1] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                ""room.bar"": { ""kind"": ""room"", ""def"": { ""name"": ""Slack Line"", ""surface"": { ""floor"": [""struct.main"", 1] }, ""footprint"": { ""rect"": [[20, 0], [26, 5]] } } },
                ""item.desk"": { ""kind"": ""item"", ""def"": { ""name"": ""Manifold"", ""room"": ""room.market"" } }
              }
            }");
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var cat = ContentStudioCatalog.Empty();
            cat.Npcs.Add(new StudioNpcCatalogEntry { EntryId = "n1", Name = "A", RoomPack = "neighborhood.ceres_freeport", Room = "room.bar" });
            cat.Npcs.Add(new StudioNpcCatalogEntry { EntryId = "n2", Name = "B", RoomPack = "neighborhood.ceres_freeport", Room = "room.bar" });
            cat.Npcs.Add(new StudioNpcCatalogEntry { EntryId = "n3", Name = "C", RoomPack = "neighborhood.ceres_freeport", Room = "room.bar" });
            cat.Npcs.Add(new StudioNpcCatalogEntry { EntryId = "n4", Name = "D", RoomPack = "neighborhood.ceres_freeport", Room = "room.bar" });
            cat.Npcs.Add(new StudioNpcCatalogEntry { EntryId = "n5", Name = "Ghost", RoomPack = "neighborhood.ceres_freeport", Room = "room.missing" });

            var rep = TacSimStationOccupancyModel.Analyze(bp, cat);
            Assert.AreEqual(2, rep.TotalRooms);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "UNSTAFFED_STOREFRONT" && f.RoomId == "room.market"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "OVERCROWDED_ROOM" && f.RoomId == "room.bar"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "ORPHAN_NPC_ROOM" && f.RoomId == "room.missing"));
            Assert.AreEqual(OccupancyHeatTier.Crowded, rep.Rooms.Find(r => r.RoomId == "room.bar").HeatTier);
        }
    }
}
