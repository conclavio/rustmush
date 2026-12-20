using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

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

        [Test]
        public void StationLayoutView_DetailReadinessAndPolishHealer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.view_detail"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""structure.port"": { ""kind"": ""structure"", ""def"": { ""name"": ""View Port"", ""floors"": [{ ""index"": 1, ""name"": ""Deck 1"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.concourse"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Main Concourse"", ""short_desc"": """", ""desc"": ""Wide station concourse corridor."",
                            ""kind"": ""exchange"", ""access"": ""public"", ""structure"": ""structure.port"", ""floor"": 1, ""rect"": [0, 0, 20, 20],
                            ""details"": { ""   "": ""Blank keyword prose exceeding twenty chars."", ""sign"": ""Too brief"" }
                        }
                    },
                    ""room.dock"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Berth 1"", ""short_desc"": ""Berth"", ""desc"": ""Pressurized docking bay."",
                            ""kind"": ""docking"", ""access"": ""public"", ""structure"": ""structure.port"", ""floor"": 1, ""rect"": [20, 0, 40, 20],
                            ""details"": {}
                        }
                    }
                }
            }");

            var host = new GameObject("StationDetailHealViewHost");
            JsonNode committedDoc = null;
            string committedMsg = null;
            try
            {
                var view = new TacSimStationLayoutView(
                    host.transform,
                    null,
                    (next, msg) =>
                    {
                        committedDoc = next;
                        committedMsg = msg;
                    },
                    null);
                view.Refresh(doc, ContentStudioCatalog.Empty());

                Assert.IsNotNull(view.LastDetailReadinessReport);
                Assert.IsTrue(view.LastDetailReadinessReport.NeedsHealing);
                Assert.AreEqual(1, view.LastDetailReadinessReport.MissingRoomProseCount);
                Assert.AreEqual(1, view.LastDetailReadinessReport.EmptyKeywordCount);
                Assert.AreEqual(1, view.LastDetailReadinessReport.ShortProseCount);
                Assert.AreEqual(1, view.LastDetailReadinessReport.EmptyRoomCount);

                var res = view.TriggerHealStationDetails();
                Assert.IsTrue(res.Healed);
                Assert.AreEqual(2, res.RoomsTouched);
                Assert.AreEqual(1, res.RoomProseFilled);
                Assert.AreEqual(1, res.BlankKeywordsDropped);
                Assert.AreEqual(1, res.ShortDetailsExpanded);
                Assert.AreEqual(1, res.EmptyRoomsSeeded);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Polished station details", committedMsg);

                view.Refresh(committedDoc, ContentStudioCatalog.Empty());
                Assert.IsFalse(view.LastDetailReadinessReport.NeedsHealing);
                Assert.AreEqual(100, view.LastDetailReadinessReport.ReadinessScore);
                Assert.AreEqual("A", view.LastDetailReadinessReport.ReadinessGrade);

                var second = view.TriggerHealStationDetails();
                Assert.IsFalse(second.Healed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void StationLayoutView_PopulatesCatalogAtmosphereBenchmark()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.port"": { ""kind"": ""structure"", ""def"": { ""name"": ""Ceres"", ""floors"": [{ ""index"": 1, ""name"": ""Deck 1"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.c01"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Berth 1"", ""short_desc"": ""Berth"", ""desc"": ""Docking berth."",
                            ""kind"": ""docking"", ""access"": ""public"", ""structure"": ""structure.port"", ""floor"": 1, ""rect"": [0, 0, 20, 20],
                            ""markers"": [""port.dock""],
                            ""details"": { ""d1"": ""First rich detail prose string."", ""d2"": ""Second rich detail prose string."", ""d3"": ""Third rich detail prose string."" }
                        }
                    }
                }
            }");

            var cat = ContentStudioCatalog.Empty();
            var s1 = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Name = "Ceres Freeport", Category = "station" };
            var r1 = new StudioRoomEntry { Id = "room.c01", Name = "Berth 1" };
            r1.Markers.Add("port.dock");
            r1.Details.AddRange(new[] { "d1", "d2", "d3" });
            s1.Rooms.Add(r1);
            cat.Stations.Add(s1);

            var s2 = new StudioStationEntry { PackId = "neighborhood.empty_depot", Name = "Empty Depot", Category = "surface_site" };
            s2.Rooms.Add(new StudioRoomEntry { Id = "room.r1", Name = "Pad" });
            cat.Stations.Add(s2);

            cat.Npcs.Add(new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres", EntryId = "npc.kessler", Name = "Kessler", RoomPack = "neighborhood.ceres_freeport", Room = "room.c01" });

            var host = new GameObject("CatalogAtmosBenchHost");
            try
            {
                var view = new TacSimStationLayoutView(host.transform, null, null, null);
                view.Refresh(doc, cat);
                Assert.IsNotNull(view.LastCatalogAtmosphereBenchmark);
                Assert.AreEqual(2, view.LastCatalogAtmosphereBenchmark.TotalStations);
                Assert.AreEqual(1, view.LastCatalogAtmosphereBenchmark.FlagshipCount);
                Assert.AreEqual(1, view.LastCatalogAtmosphereBenchmark.HollowCount);
                Assert.AreEqual(50, view.LastCatalogAtmosphereBenchmark.MeanAtmosphereScore);
                Assert.AreEqual("D", view.LastCatalogAtmosphereBenchmark.OverallGrade);
                Assert.AreEqual("neighborhood.ceres_freeport", view.LastCatalogAtmosphereBenchmark.TopStationPackId);
                Assert.AreEqual("neighborhood.empty_depot", view.LastCatalogAtmosphereBenchmark.WeakestStationPackId);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
