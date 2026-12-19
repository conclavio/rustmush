using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimCastPackAuditTests
    {
        [Test]
        public void CastPackAuditFlagsOrphanLoreBrokenRoomAndSyncsPackCommands()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""lore.port_ceres"": { ""kind"": ""lore"", ""def"": { ""tag"": ""port_ceres"", ""entries"": [{ ""tier"": ""public"", ""subject"": ""Port"", ""fact"": ""Busy hub."" }] } },
                    ""lore.orphan_pool"": { ""kind"": ""lore"", ""def"": { ""tag"": ""orphan_pool"", ""entries"": [{ ""tier"": ""secret"", ""subject"": ""Quiet"", ""fact"": ""Unused."" }] } },
                    ""npc.oduya"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Oduya"",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""room.missing"",
                            ""tier"": ""major"",
                            ""tags"": [""port_ceres"", ""ghost_tag""],
                            ""profile"": {
                                ""persona"": ""Registry clerk who signs every berth chit by hand."",
                                ""interfaces"": [""quest"", ""coop""],
                                ""command_refs"": [],
                                ""fallback"": []
                            }
                        }
                    }
                }
            }");

            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry" });
            cat.Stations.Add(st);

            var rep = TacSimCastPackAuditModel.Audit(doc, cat);
            Assert.AreEqual(1, rep.NpcCount);
            Assert.AreEqual(1, rep.DriftedCommandCount);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "BROKEN_CAST_ROOM"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "ORPHAN_LORE_POOL"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "DANGLING_LORE_TAG"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_COMMAND_REF"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_FALLBACK"));

            var synced = TacSimCastPackAuditModel.SyncAllPackCommands(doc, out int updatedNpcs, out int addedCmds);
            Assert.AreEqual(1, updatedNpcs);
            Assert.AreEqual(2, addedCmds);
            var after = TacSimCastPackAuditModel.Audit(synced, cat);
            Assert.AreEqual(0, after.DriftedCommandCount);
        }
    }
}
