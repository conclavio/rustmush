using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStationPortBindingAuditTests
    {
        private static ContentStudioCatalog MakeCatalog()
        {
            var cat = new ContentStudioCatalog();
            var port = new StudioPortEntry
            {
                Id = "ceres_port",
                Venue = "Ceres Freeport",
                Location = "ceres_freeport",
                Area = "neighborhood.ceres_freeport",
                Gallery = "neighborhood.ceres_freeport.room.c01_berth_gallery",
            };
            port.Rooms["arrivals"] = "neighborhood.ceres_freeport.room.c03_arrivals";
            port.Rooms["exchange"] = "neighborhood.ceres_freeport.room.c07_exchange";
            port.Rooms["spine"] = "neighborhood.ceres_freeport.room.c15_maintenance";
            port.Vendors.Add("freeport_exchange");
            port.Vendors.Add("occator");
            cat.Ports.Add(port);
            return cat;
        }

        [Test]
        public void FlagsMissingDockMarkerAndMissingRoleRoomsAndRepairsTheMarkerOnly()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""structure.hub"": {
                        ""kind"": ""structure"",
                        ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public Deck"", ""z_offset_m"": 6, ""height_m"": 4 }] }
                    },
                    ""room.c01_berth_gallery"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Berth Gallery"",
                            ""short_desc"": ""Gallery."",
                            ""desc"": ""Berth gallery."",
                            ""surface"": { ""floor"": [""structure.hub"", 1] },
                            ""footprint"": { ""rect"": [[0, 0], [20, 20]] }
                        }
                    },
                    ""room.c03_arrivals"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Arrivals"",
                            ""short_desc"": ""Arrivals."",
                            ""desc"": ""Arrivals."",
                            ""surface"": { ""floor"": [""structure.hub"", 1] },
                            ""footprint"": { ""rect"": [[25, 0], [45, 20]] }
                        }
                    },
                    ""exit.a"": {
                        ""kind"": ""exit"",
                        ""def"": { ""from"": ""room.c01_berth_gallery"", ""to"": ""room.c03_arrivals"", ""names"": [""In;in"", ""Out;out""] }
                    }
                }
            }");

            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var cat = MakeCatalog();
            var before = TacSimStationPortBindingAuditModel.Audit(bp, cat);
            Assert.AreEqual("ceres_port", before.MatchedPortId);
            Assert.AreEqual(2, before.VendorCount);
            Assert.IsFalse(before.GalleryHasDockMarker);
            Assert.AreEqual(2, before.MissingRoles);
            Assert.AreEqual(3, before.ErrorCount);

            var fixedDoc = TacSimStationPortBindingAuditModel.Repair(doc, bp, cat, out int fixedCount);
            Assert.AreEqual(1, fixedCount);

            var afterBp = TacSimStationLayoutModel.ParseBlueprint(fixedDoc);
            var after = TacSimStationPortBindingAuditModel.Audit(afterBp, cat);
            Assert.IsTrue(after.GalleryHasDockMarker);
            // A port room that the station lacks is the author's to add (Q-53-21, B-055).
            Assert.AreEqual(2, after.Findings.Count);
            Assert.IsTrue(after.Findings.TrueForAll(f => f.Code == "MISSING_PORT_ROLE_ROOM"));
            Assert.AreEqual(bp.Rooms.Count, afterBp.Rooms.Count);

            TacSimStationPortBindingAuditModel.Repair(fixedDoc, afterBp, cat, out int noopCount);
            Assert.AreEqual(0, noopCount);

            // Qualified exit endpoints traverse cleanly + NO_DOCK_MARKER_IN_PORT repair parity
            var catNoGallery = new ContentStudioCatalog();
            var portNoGal = new StudioPortEntry
            {
                Id = "vesta_port",
                Venue = "Vesta Outpost",
                Location = "vesta_outpost",
                Area = "neighborhood.vesta_outpost",
                Gallery = string.Empty,
            };
            portNoGal.Rooms["arrivals"] = "neighborhood.vesta_outpost.room.a";
            portNoGal.Rooms["exchange"] = "neighborhood.vesta_outpost.room.b";
            catNoGallery.Ports.Add(portNoGal);

            var noDockDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.vesta_outpost"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Main"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.a"": { ""kind"": ""room"", ""def"": { ""name"": ""Arrivals"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0,0],[20,20]] } } },
                    ""room.b"": { ""kind"": ""room"", ""def"": { ""name"": ""Exchange"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[20,0],[40,20]] } } },
                    ""exit.ab"": { ""kind"": ""exit"", ""def"": { ""from"": ""neighborhood.vesta_outpost.room.a"", ""to"": ""neighborhood.vesta_outpost.room.b"", ""names"": [""East;e"", ""West;w""] } }
                }
            }");
            var ndBp = TacSimStationLayoutModel.ParseBlueprint(noDockDoc);
            var ndBefore = TacSimStationPortBindingAuditModel.Audit(ndBp, catNoGallery);
            Assert.AreEqual(0, ndBefore.UnreachableRoles);
            Assert.IsTrue(ndBefore.Findings.Exists(f => f.Code == "NO_DOCK_MARKER_IN_PORT"));

            var ndFixed = TacSimStationPortBindingAuditModel.Repair(noDockDoc, ndBp, catNoGallery, out int ndFixes);
            Assert.AreEqual(1, ndFixes);
            var ndAfter = TacSimStationPortBindingAuditModel.Audit(TacSimStationLayoutModel.ParseBlueprint(ndFixed), catNoGallery);
            Assert.AreEqual(100, ndAfter.BindingScore);

            // A station with no room gets none.
            var emptyStation = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": { ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public"", ""z_offset_m"": 6, ""height_m"": 4 }] } } }
            }");
            Assert.AreSame(emptyStation, TacSimStationPortBindingAuditModel.Repair(
                emptyStation, TacSimStationLayoutModel.ParseBlueprint(emptyStation), cat, out int emptyCount));
            Assert.AreEqual(0, emptyCount);

            // The port names a gallery that is not here. The dock marker that is here may be the only one, so it stays.
            var noGallery = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public"", ""z_offset_m"": 6, ""height_m"": 4 }] } },
                    ""room.c03_arrivals"": { ""kind"": ""room"", ""def"": { ""name"": ""Arrivals"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0,0],[20,20]] } } }
                }
            }");
            TacSimStationPortBindingAuditModel.OptimizePortAccess(
                noGallery, TacSimStationLayoutModel.ParseBlueprint(noGallery), cat, out var kept);
            Assert.AreEqual(0, kept.TotalFixes);
        }

        [Test]
        public void TheViewAddsAPortRoomUnderTheIdThatThePortNames()
        {
            // Add Room would call it room.room_1. This button gives it the id that the port names (B-055).
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": { ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public"", ""z_offset_m"": 6, ""height_m"": 4 }] } } }
            }");
            var cat = MakeCatalog();
            cat.Ports[0].Rooms["registry"] = "neighborhood.phobos.room.p05_registry";
            var host = new GameObject("PortRoomHost");
            try
            {
                var view = new TacSimStationLayoutView(host.transform, null, (next, _) => doc = next, null);
                var button = host.GetComponentsInChildren<Button>(true).Single(b => b.name == "Btn_Add port room");
                Assert.IsFalse(button.gameObject.activeSelf);
                var added = new List<string>();
                view.Refresh(doc, cat);
                while (button.gameObject.activeSelf && added.Count < 9)
                {
                    added.Add(button.GetComponentInChildren<Text>(true).text);
                    button.onClick.Invoke();
                    view.Refresh(doc, cat);
                }
                Assert.AreEqual("Add room.c01_berth_gallery, Add room.c03_arrivals, Add room.c07_exchange, Add room.c15_maintenance", string.Join(", ", added));
                Assert.AreEqual(
                    "room.c01_berth_gallery, room.c03_arrivals, room.c07_exchange, room.c15_maintenance",
                    string.Join(", ", TacSimStationLayoutModel.ParseBlueprint(doc).Rooms.Select(r => r.Id).OrderBy(id => id)));
                // The spine is the staff room of the stock clerk: the repair opens no unlocked way into it.
                Assert.AreEqual("room.c15_maintenance", TacSimStationLayoutModel.ParseBlueprint(doc).Rooms.Single(r => r.Access == "restricted").Id);
                view.TriggerOptimizePortAccess();
                Assert.IsFalse(TacSimStationLayoutModel.ParseBlueprint(doc).Exits.Exists(e => e.To == "room.c15_maintenance"));
                view.Refresh(doc, cat);
                Assert.IsFalse(view.LastPortBindingReport.Findings.Exists(f => f.Code == "UNREACHABLE_PORT_ROLE_ROOM"));
                // The room of another pack is that pack's to add.
                Assert.AreEqual("neighborhood.phobos.room.p05_registry",
                    view.LastPortBindingReport.Findings.Single(f => f.Code == "MISSING_PORT_ROLE_ROOM").RoomId);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void B379_TwoRolesInOneRoomGetOneWayFromTheGalleryAndASecondPressChangesNothing()
        {
            // The first room by id is joined to nothing.
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public"", ""z_offset_m"": 6, ""height_m"": 4 }] } },
                    ""room.a_store"": { ""kind"": ""room"", ""def"": { ""name"": ""Store"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] } } },
                    ""room.b_gallery"": { ""kind"": ""room"", ""def"": { ""name"": ""Gallery"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[20, 0], [40, 20]] } } },
                    ""room.c_office"": { ""kind"": ""room"", ""def"": { ""name"": ""Office"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[40, 0], [60, 20]] } } }
                }
            }");
            var cat = MakeCatalog();
            cat.Ports[0].Gallery = "neighborhood.ceres_freeport.room.b_gallery";
            cat.Ports[0].Rooms.Clear();
            cat.Ports[0].Rooms["registry"] = cat.Ports[0].Rooms["clearing"] = "neighborhood.ceres_freeport.room.c_office";

            var once = TacSimStationPortBindingAuditModel.Repair(doc, TacSimStationLayoutModel.ParseBlueprint(doc), cat, out int fixes);
            Assert.AreEqual(1, fixes);
            var bp = TacSimStationLayoutModel.ParseBlueprint(once);
            Assert.AreEqual(1, bp.Exits.Count);
            Assert.AreEqual("room.b_gallery", bp.Exits[0].From);
            Assert.AreEqual("room.c_office", bp.Exits[0].To);
            Assert.AreEqual(0, TacSimStationPortBindingAuditModel.Audit(bp, cat).Findings.Count);
            var twice = TacSimStationPortBindingAuditModel.Repair(once, bp, cat, out int again);
            Assert.AreEqual(0, again);
            Assert.AreEqual(once.ToJson(), twice.ToJson());
        }

        [Test]
        public void StationLayoutView_PortAccessReadinessAndOptimizer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": {
                        ""kind"": ""structure"",
                        ""def"": {
                            ""floors"": [
                                { ""index"": 0, ""name"": ""Freight Deck"", ""z_offset_m"": 0, ""height_m"": 4 },
                                { ""index"": 1, ""name"": ""Public Deck"", ""z_offset_m"": 4, ""height_m"": 4 }
                            ]
                        }
                    },
                    ""room.c01_berth_gallery"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Berth Gallery"", ""short_desc"": ""Gallery."", ""desc"": ""Berth gallery."",
                            ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] }
                        }
                    },
                    ""room.c03_arrivals"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Arrivals"", ""short_desc"": ""Arrivals."", ""desc"": ""Main arrivals hall."",
                            ""markers"": [""port.dock""],
                            ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[25, 0], [45, 20]] }
                        }
                    },
                    ""room.c07_exchange"": {
                        ""kind"": ""room"",
                        ""def"": { ""name"": ""Exchange"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[25, 0], [45, 20]] } }
                    },
                    ""room.c15_maintenance"": {
                        ""kind"": ""room"",
                        ""def"": { ""name"": ""Spine"", ""access"": ""restricted"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[60, 0], [80, 20]] } }
                    }
                }
            }");

            var cat = MakeCatalog();
            var host = new GameObject("PortAccessOptHost");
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
                view.Refresh(doc, cat);

                Assert.IsNotNull(view.LastPortAccessReadiness);
                Assert.IsTrue(view.LastPortAccessReadiness.NeedsOptimization);
                Assert.IsFalse(view.LastPortAccessReadiness.GalleryReachableFromArrivals);
                CollectionAssert.AreEqual(new[] { "room.c03_arrivals" }, view.LastPortAccessReadiness.ExtraDockMarkerRoomIds);

                var res = view.TriggerOptimizePortAccess();
                Assert.IsTrue(res.Optimized);
                Assert.AreEqual(1, res.ExtraDockMarkersStripped);
                Assert.AreEqual(1, res.GalleryLinksAdded);
                Assert.IsNotNull(committedDoc);
                // B-379: the ways that this makes are ones that the server can read. One climbs to the exchange
                // on the freight deck, at a marked place.
                Assert.AreEqual(0, res.CrossDeckPortalsFixed);
                var made = TacSimStationLayoutModel.ParseBlueprint(committedDoc);
                var climb = made.Exits.Find(e => e.To == "room.c07_exchange");
                Assert.IsTrue(climb.HasPortalAt);
                Assert.AreNotEqual("door", climb.PortalMode);
                Assert.IsFalse(TacSimStationLayoutModel.Validate(made).Exists(i => i.Code == "cross_deck_missing_portal_at" || i.Code == "non_touching_missing_portal_distance"));
                StringAssert.Contains("Optimized port access", committedMsg);

                view.Refresh(committedDoc, cat);
                Assert.IsFalse(view.LastPortAccessReadiness.NeedsOptimization);
                Assert.AreEqual(100, view.LastPortAccessReadiness.ReadinessScore);
                Assert.IsTrue(view.LastPortAccessReadiness.GalleryReachableFromArrivals);

                var second = view.TriggerOptimizePortAccess();
                Assert.IsFalse(second.Optimized);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
