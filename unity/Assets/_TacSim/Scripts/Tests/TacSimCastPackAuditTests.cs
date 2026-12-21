using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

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

        [Test]
        public void QuestNpcView_CastHygieneAndTokenBudgetHealer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.view_heal"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""lore.ceres_docks"": { ""kind"": ""lore"", ""def"": { ""tag"": ""ceres_docks"", ""entries"": [{ ""tier"": ""public"", ""subject"": ""Quay"", ""fact"": ""Busy."" }] } },
                    ""lore.orphan_belt"": { ""kind"": ""lore"", ""def"": { ""tag"": ""orphan_belt"", ""entries"": [{ ""tier"": ""secret"", ""subject"": ""Belt"", ""fact"": ""Quiet."" }] } },
                    ""npc.captain"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Captain Vale"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"",
                            ""tier"": ""major"", ""tags"": [""ceres_docks"", ""ghost_tag""],
                            ""profile"": { ""enabled"": true, ""daily_tokens"": 5000, ""persona"": ""Dock captain."", ""interfaces"": [""quest""], ""command_refs"": [], ""fallback"": [] }
                        }
                    }
                }
            }");

            var host = new GameObject("CastHealTestHost");
            JsonNode committedDoc = null;
            string committedMsg = null;
            try
            {
                var view = new TacSimQuestNpcView(
                    host.transform,
                    null,
                    (next, msg) =>
                    {
                        committedDoc = next;
                        committedMsg = msg;
                    },
                    _ => { },
                    () => { });
                view.SetCastDailyTokenCap(3000L);
                view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.view_heal", doc, "npc.captain", ContentStudioCatalog.Empty());

                Assert.IsNotNull(view.LastCastBudgetReport);
                Assert.IsTrue(view.LastCastBudgetReport.IsOverBudget);
                Assert.IsTrue(view.LastCastBudgetReport.NeedsHealing);
                StringAssert.Contains("Token Budget: 5000/3000 tok/day", view.TelemetryText);

                var res = view.TriggerHealCastPackHygiene();
                Assert.IsTrue(res.Healed);
                Assert.AreEqual(1, res.CommandsFixed);
                Assert.AreEqual(1, res.FallbacksAdded);
                Assert.AreEqual(1, res.OrphanPoolsBound);
                Assert.AreEqual(1, res.DanglingTagsPruned);
                Assert.AreEqual(1, res.TokenBudgetsScaled);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Healed cast hygiene & budget", committedMsg);

                view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.view_heal", committedDoc, "npc.captain", ContentStudioCatalog.Empty());
                Assert.IsFalse(view.LastCastBudgetReport.IsOverBudget);
                Assert.IsFalse(view.LastCastBudgetReport.NeedsHealing);
                Assert.AreEqual(100, view.LastCastBudgetReport.OpsReadinessScore);
                Assert.AreEqual("A", view.LastCastBudgetReport.OpsReadinessGrade);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void AnalyzeReleaseGate_And_TriggerHealCastPackFull_RepairsAllFourPillarsIdempotently()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4, LatchedVersion = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c04_concourse", Name = "Concourse", Zone = "public" });
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry", Zone = "public" });
            cat.Stations.Add(st);

            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.gate_test"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""lore.empty"": { ""kind"": ""lore"", ""def"": { ""tag"": """", ""entries"": [] } },
                    ""npc.unnamed"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": """",
                            ""room_pack"": ""neighborhood.unknown"",
                            ""room"": ""room.bad"",
                            ""tier"": ""minor"",
                            ""tags"": [""dangling""],
                            ""profile"": { ""persona"": ""Hi"", ""speech_style"": """", ""interfaces"": [""quest""], ""command_refs"": [], ""fallback"": [] }
                        }
                    },
                    ""npc.clone_a"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Clone A"",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""room.c05_registry"",
                            ""tier"": ""minor"",
                            ""tags"": [],
                            ""profile"": { ""persona"": ""Same exact corridor dockside dispatcher prose across both records."", ""speech_style"": ""Crisp."", ""interfaces"": [], ""command_refs"": [], ""fallback"": [""Ready.""] }
                        }
                    },
                    ""npc.clone_b"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Clone B"",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""room.c05_registry"",
                            ""tier"": ""minor"",
                            ""tags"": [],
                            ""profile"": { ""persona"": ""Same exact corridor dockside dispatcher prose across both records."", ""speech_style"": ""Crisp."", ""interfaces"": [], ""command_refs"": [], ""fallback"": [""Ready.""] }
                        }
                    }
                }
            }");

            var host = new GameObject("CastReleaseGateViewHost");
            JsonNode committedDoc = null;
            string committedMsg = null;
            try
            {
                var view = new TacSimQuestNpcView(
                    host.transform,
                    null,
                    (next, msg) =>
                    {
                        committedDoc = next;
                        committedMsg = msg;
                    },
                    _ => { },
                    () => { });
                view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.gate_test", doc, "npc.unnamed", cat);

                Assert.IsNotNull(view.LastCastReleaseGate);
                Assert.IsFalse(view.LastCastReleaseGate.ReadyForRelease);
                Assert.AreEqual(4, view.LastCastReleaseGate.Pillars.Count);
                Assert.GreaterOrEqual(view.LastCastReleaseGate.ErrorCount, 3);

                var heal = view.TriggerHealCastPackFull();
                Assert.IsNotNull(heal);
                Assert.IsTrue(heal.Changed);
                Assert.AreEqual(3, heal.PlacementRepaired);
                Assert.AreEqual(3, heal.ProfilesEnriched);
                Assert.AreEqual(1, heal.LorePoolsSeeded);
                Assert.IsTrue(heal.AfterReadiness.ReadyForRelease);
                Assert.AreEqual("A", heal.AfterReadiness.Grade);
                Assert.AreEqual(0, heal.AfterReadiness.ErrorCount);
                Assert.AreEqual(0, heal.AfterReadiness.WarningCount);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Healed cast pack", committedMsg);

                var second = TacSimCastPackAuditModel.HealPackFull(committedDoc, cat);
                Assert.IsFalse(second.Changed);
                Assert.AreEqual(0, second.TotalActions);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void QuestNpcView_PopulatesCatalogCastCoverageMatrix()
        {
            var cat = ContentStudioCatalog.Empty();
            cat.Ports.Add(new StudioPortEntry { Id = "ceres", Area = "neighborhood.ceres_freeport", Venue = "neighborhood.ceres_freeport" });
            cat.Ports.Add(new StudioPortEntry { Id = "phobos", Area = "neighborhood.phobos_depot", Venue = "neighborhood.phobos_depot" });

            var s1 = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Name = "Ceres Freeport" };
            s1.Rooms.Add(new StudioRoomEntry { Id = "room.c01", Name = "Berth" });
            cat.Stations.Add(s1);

            var s2 = new StudioStationEntry { PackId = "neighborhood.phobos_depot", Name = "Phobos Depot" };
            s2.Rooms.Add(new StudioRoomEntry { Id = "room.p01", Name = "Dock" });
            cat.Stations.Add(s2);

            cat.Npcs.Add(new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres", EntryId = "npc.a", Name = "Kessler", RoomPack = "neighborhood.ceres_freeport", Room = "room.c01", Role = "station" });
            cat.Npcs.Add(new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres", EntryId = "npc.b", Name = "Sora", RoomPack = "neighborhood.ceres_freeport", Room = "room.c01", Role = "crew" });

            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.ceres"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""npc.a"": { ""kind"": ""npc"", ""def"": { ""name"": ""Kessler"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c01"", ""tier"": ""minor"", ""profile"": { ""persona"": ""Veteran dock clerk."", ""speech_style"": ""Dry."", ""fallback"": [""Ready.""] } } }
                }
            }");

            var host = new GameObject("CatalogCastCovHost");
            try
            {
                var view = new TacSimQuestNpcView(host.transform, null, null, _ => { }, () => { });
                view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.ceres", doc, "npc.a", cat);
                Assert.IsNotNull(view.LastCatalogCastCoverage);
                Assert.AreEqual(2, view.LastCatalogCastCoverage.TotalStations);
                Assert.AreEqual(1, view.LastCatalogCastCoverage.UnstaffedPortHubCount);
                Assert.AreEqual(1, view.LastCatalogCastCoverage.CrewNpcs);
                Assert.AreEqual(0, view.LastCatalogCastCoverage.PassengerNpcs);
                Assert.IsTrue(view.LastCatalogCastCoverage.Findings.Exists(f => f.Code == "UNSTAFFED_PORT_HUB"));
                Assert.IsTrue(view.LastCatalogCastCoverage.Findings.Exists(f => f.Code == "MISSING_PASSENGER_POOL"));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
