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

            // Canonical mush-atlas markers, byte caps, self-loop/empty exit checks, blank detail key, and workshop detail parity
            var badAtlas = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.bad_atlas"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""D0"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.a"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Repair Workshop"",
                            ""short_desc"": """ + new string('x', 260) + @""",
                            ""desc"": ""Heavy hull workshop."",
                            ""markers"": [""port.dock"", ""port.dock"", ""bogus.marker""],
                            ""surface"": { ""floor"": [""structure.hub"", 0] },
                            ""footprint"": { ""rect"": [[0, 0], [20, 20]] },
                            ""details"": { ""  "": ""Blank key should be flagged."" }
                        }
                    },
                    ""room.shop"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Engineering Repair Bay"",
                            ""short_desc"": ""Bay"",
                            ""desc"": ""Repair gantry bay."",
                            ""surface"": { ""floor"": [""structure.hub"", 0] },
                            ""footprint"": { ""rect"": [[25, 0], [45, 20]] },
                            ""details"": {}
                        }
                    },
                    ""exit.loop"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.a"", ""to"": ""room.a"", ""names"": [] } }
                }
            }");
            var badBp = TacSimStationLayoutModel.ParseBlueprint(badAtlas);
            var layoutIssues = TacSimStationLayoutModel.Validate(badBp);
            Assert.IsTrue(layoutIssues.Exists(i => i.Code == "invalid_room_marker"));
            Assert.IsTrue(layoutIssues.Exists(i => i.Code == "duplicate_room_marker"));
            Assert.IsTrue(layoutIssues.Exists(i => i.Code == "short_desc_too_long"));
            Assert.IsTrue(layoutIssues.Exists(i => i.Code == "self_loop_exit"));
            Assert.IsTrue(layoutIssues.Exists(i => i.Code == "empty_exit_names"));
            Assert.IsTrue(TacSimStationDetailAuditModel.Audit(badBp).Findings.Exists(f => f.Code == "EMPTY_DETAIL_KEYWORD"));

            var seededShop = TacSimStationDetailAuditModel.SeedMissingDetails(badAtlas, badBp, out int sCount, out _);
            Assert.AreEqual(1, sCount);
            Assert.IsTrue(seededShop["entries"]["room.shop"]["def"]["details"].ContainsKey("work bench"));
            Assert.AreEqual(2, TacSimStationDetailAuditModel.Audit(TacSimStationLayoutModel.ParseBlueprint(seededShop)).Rooms.Count);
            Assert.AreEqual("standard", after.Rooms[0].Tier);
        }
    }
}
