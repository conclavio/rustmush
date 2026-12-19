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

            var noop = TacSimCastPackAuditModel.SyncAllPackCommands(synced, out int noopNpcs, out int noopCmds);
            Assert.AreEqual(0, noopNpcs);
            Assert.AreEqual(0, noopCmds);
            Assert.AreSame(synced, noop);
        }

        [Test]
        public void CastPackAuditTracksRoleAndLoreTierCountsValidatesTermsAndNormalizesPrefixedRooms()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.terms"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""lore.port_ceres"": {
                        ""kind"": ""lore"",
                        ""def"": {
                            ""tag"": ""port_ceres"",
                            ""entries"": [
                                { ""tier"": ""public"", ""subject"": ""A"", ""fact"": ""Public."" },
                                { ""tier"": ""guarded"", ""subject"": ""B"", ""fact"": ""Guarded."" },
                                { ""tier"": ""secret"", ""subject"": ""C"", ""fact"": ""Secret."" }
                            ]
                        }
                    },
                    ""npc.bad_crew"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Bad Crew"",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""neighborhood.ceres_freeport.room.c05_registry"",
                            ""tier"": ""minor"",
                            ""tags"": [""port_ceres"", "" port_ceres ""],
                            ""profile"": { ""persona"": ""Crew hand."", ""interfaces"": [], ""command_refs"": [], ""fallback"": [""Hi.""] }
                        }
                    },
                    ""crew.bad_crew"": {
                        ""kind"": ""crew_for_hire"",
                        ""def"": { ""npc"": ""npc.bad_crew"", ""port"": ""ceres_port"", ""duties"": [""recovery""], ""fee_minor"": -100, ""daily_wage_minor"": 100 }
                    },
                    ""npc.bad_pax"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Bad Pax"",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""room.c05_registry"",
                            ""tier"": ""extra"",
                            ""tags"": [],
                            ""profile"": { ""persona"": ""Traveler."", ""interfaces"": [], ""command_refs"": [], ""fallback"": [""Hi.""] }
                        }
                    },
                    ""passenger.bad_pax"": {
                        ""kind"": ""passenger"",
                        ""def"": { ""npc"": ""npc.bad_pax"", ""origin"": ""ceres_port"", ""destination"": ""ceres_port"", ""fare_minor"": 1000, ""deadline_days"": 0 }
                    }
                }
            }");

            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry" });
            cat.Stations.Add(st);

            var rep = TacSimCastPackAuditModel.Audit(doc, cat);
            Assert.AreEqual(1, rep.CrewCount);
            Assert.AreEqual(1, rep.PassengerCount);
            Assert.AreEqual(0, rep.StationCount);
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "BROKEN_CAST_ROOM"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "INVALID_CREW_TERMS"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "INVALID_PASSENGER_TERMS"));
            Assert.AreEqual(1, rep.LoreCoverage[0].PublicCount);
            Assert.AreEqual(1, rep.LoreCoverage[0].GuardedCount);
            Assert.AreEqual(1, rep.LoreCoverage[0].SecretCount);
            Assert.AreEqual(1, rep.LoreCoverage[0].Subscribers.Count);
        }
    }
}
