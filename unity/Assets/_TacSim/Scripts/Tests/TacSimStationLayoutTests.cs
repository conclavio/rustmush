using System;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimStationLayoutTests
    {
        private static JsonNode SampleStationDoc()
        {
            return TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""kind"": ""neighborhood"", ""version"": 4, ""requires"": [], ""digest"": ""0000"" },
                ""entries"": {
                    ""site.freeport_hub"": { ""kind"": ""site"", ""def"": { ""name"": ""Freeport Hub"" } },
                    ""structure.freeport_hub"": {
                        ""kind"": ""structure"",
                        ""def"": {
                            ""floors"": [
                                { ""index"": 0, ""name"": ""Freight Deck"", ""height_m"": 6, ""z_offset_m"": 0 },
                                { ""index"": 1, ""name"": ""Public Deck"", ""height_m"": 4.5, ""z_offset_m"": 6 }
                            ]
                        }
                    },
                    ""room.c01_berth"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Visiting Berth Gallery"",
                            ""short_desc"": ""Gallery over berths."",
                            ""desc"": ""Long gallery."",
                            ""kind"": ""indoor"",
                            ""markers"": [""port.dock""],
                            ""site"": ""site.freeport_hub"",
                            ""surface"": { ""floor"": [""structure.freeport_hub"", 1] },
                            ""footprint"": { ""rect"": [[110, 110], [210, 125]] },
                            ""details"": { ""cradles"": ""Hoses and clamps."" }
                        }
                    },
                    ""room.c03_arrivals"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Port Watch Arrivals"",
                            ""short_desc"": ""Arrivals hall."",
                            ""desc"": ""Customs desk."",
                            ""kind"": ""indoor"",
                            ""site"": ""site.freeport_hub"",
                            ""surface"": { ""floor"": [""structure.freeport_hub"", 1] },
                            ""footprint"": { ""rect"": [[110, 125], [140, 150]] },
                            ""details"": {}
                        }
                    },
                    ""exit.c01_c03"": {
                        ""kind"": ""exit"",
                        ""def"": {
                            ""from"": ""room.c01_berth"",
                            ""to"": ""room.c03_arrivals"",
                            ""names"": [""Arrivals <N>;n"", ""Berth <S>;s""],
                            ""portal"": { ""mode"": ""door"" }
                        }
                    },
                    ""item.occator_manifold"": {
                        ""kind"": ""item"",
                        ""def"": { ""name"": ""Occator manifold"", ""desc"": ""Volatiles stock."", ""room"": ""room.c03_arrivals"" }
                    }
                }
            }"));
        }

        [Test]
        public void BlueprintModel_ParsesMutatesValidatesOverlapsAndBfsReachability()
        {
            var doc = SampleStationDoc();
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.IsNotNull(bp);
            Assert.AreEqual(2, bp.Decks.Count);
            Assert.AreEqual(2, bp.Rooms.Count);
            Assert.AreEqual(1, bp.Exits.Count);
            Assert.AreEqual(1, bp.Items.Count);
            Assert.AreEqual(0, TacSimStationLayoutModel.Validate(bp).Count);

            // Add Deck 2 + Room on Deck 2 -> triggers unreachable_room until connected
            doc = TacSimStationLayoutModel.AddDeck(doc, "Office Deck", 3.5f);
            doc = TacSimStationLayoutModel.AddRoom(doc, "Council Office", 2, 110f, 125f, 150f, 150f, out string officeId, "indoor", "staff");
            Assert.AreEqual("room.council_office", officeId);

            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.AreEqual(3, bp.Decks.Count);
            var issues = TacSimStationLayoutModel.Validate(bp);
            Assert.IsTrue(issues.Exists(i => i.Code == "unreachable_room"));

            // Connect Deck 1 -> Deck 2 auto-computes dz_m = +4.5m and selects stair mode
            doc = TacSimStationLayoutModel.AddExit(doc, "room.c03_arrivals", officeId, out string exitId);
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var stair = bp.Exits.Find(e => e.Id == exitId);
            Assert.IsNotNull(stair);
            Assert.AreEqual("stair", stair.PortalMode);
            Assert.AreEqual(4.5f, stair.DzM.Value, 0.01f);
            Assert.AreEqual(0, TacSimStationLayoutModel.Validate(bp).Count);

            // Overlapping room.c03_arrivals onto room.c01_berth triggers room_overlap
            doc = TacSimStationLayoutModel.UpdateRoomRect(doc, "room.c03_arrivals", 110f, 115f, 145f, 145f);
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.IsTrue(TacSimStationLayoutModel.Validate(bp).Exists(i => i.Code == "room_overlap"));

            // Add feature + storefront item + toggle dock + remove room cascades exit removal
            doc = TacSimStationLayoutModel.AddFeature(doc, "counter", "room.c03_arrivals", 1, 112f, 130f, 136f, 130f, out string featId);
            Assert.That(featId, Does.StartWith("feature.counter_"));
            doc = TacSimStationLayoutModel.AddStorefrontItem(doc, "Parts Cage", "Alloy spares.", officeId, out string itemId);
            Assert.AreEqual("item.parts_cage", itemId);
            doc = TacSimStationLayoutModel.ToggleRoomMarker(doc, officeId, "port.dock");
            doc = TacSimStationLayoutModel.RemoveRoom(doc, officeId);
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.IsNull(bp.Rooms.Find(r => r.Id == officeId));
            Assert.IsNull(bp.Exits.Find(e => e.Id == exitId));
            // The room's own item goes with it, so nothing is left pointing at it.
            Assert.IsNull(bp.Items.Find(i => i.Id == itemId));
            Assert.IsFalse(TacSimStationLayoutModel.Validate(bp).Exists(i => i.Code == "dangling_item_room"));
            doc = TacSimStationLayoutModel.AddStorefrontItem(doc, "Parts Cage", "Alloy spares.", "room.c03_arrivals", out itemId);

            // Duplicate room strips port.dock, offsets non-overlapping footprint; rename/remove deck guards non-empty decks
            doc = TacSimStationLayoutModel.DuplicateRoom(doc, "room.c01_berth", out string copyRoomId, out _);
            Assert.AreEqual("room.c01_berth_copy", copyRoomId);
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var copyRoom = bp.Rooms.Find(r => r.Id == copyRoomId);
            Assert.IsNotNull(copyRoom);
            Assert.AreEqual("Visiting Berth Gallery (Copy)", copyRoom.Name);
            Assert.IsFalse(copyRoom.Markers.Contains("port.dock"));

            doc = TacSimStationLayoutModel.RenameDeck(doc, 0, "Lower Freight Deck");
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.AreEqual("Lower Freight Deck", bp.Decks.Find(d => d.Index == 0).Name);

            // Cannot remove non-empty Deck 1; CAN remove empty Deck 0
            doc = TacSimStationLayoutModel.RemoveDeck(doc, 1, out string nonEmptyErr);
            Assert.IsFalse(string.IsNullOrEmpty(nonEmptyErr));
            doc = TacSimStationLayoutModel.RemoveDeck(doc, 0, out string emptyErr);
            Assert.IsTrue(string.IsNullOrEmpty(emptyErr));
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.IsNull(bp.Decks.Find(d => d.Index == 0));

            // Update/remove exit, feature, and storefront manifold parity
            doc = TacSimStationLayoutModel.UpdateExit(doc, "exit.c01_c03", "hatch", "crew_key", "hidden");
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var updEx = bp.Exits.Find(e => e.Id == "exit.c01_c03");
            Assert.AreEqual("hatch", updEx.PortalMode);
            Assert.AreEqual("crew_key", updEx.Lock);
            doc = TacSimStationLayoutModel.RemoveExit(doc, "exit.c01_c03");
            doc = TacSimStationLayoutModel.RemoveFeature(doc, featId);
            doc = TacSimStationLayoutModel.UpdateStorefrontItem(doc, itemId, "Spares Cage Mk2", "Updated alloy spares.", "room.c01_berth");
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var updItem = bp.Items.Find(i => i.Id == itemId);
            Assert.AreEqual("Spares Cage Mk2", updItem.Name);
            Assert.AreEqual("room.c01_berth", updItem.Room);
            doc = TacSimStationLayoutModel.RemoveStorefrontItem(doc, itemId);
            bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.IsNull(bp.Exits.Find(e => e.Id == "exit.c01_c03"));
            Assert.IsNull(bp.Features.Find(f => f.Id == featId));
            Assert.IsNull(bp.Items.Find(i => i.Id == itemId));
        }

        [Test]
        public void ContentStudioModal_MountsStationBlueprintViewAndMutatesDocument()
        {
            var go = new GameObject("StudioStationModalTest");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SelectTab(ContentStudioTab.Stations);
                    modal.SetStudioOpen(true);
                    ws.TryDequeueOutbound(out _); // catalog request

                    ulong readId = modal.RequestRead("neighborhood.ceres_freeport");
                    ws.TryDequeueOutbound(out _);
                    var docPayload = JsonNode.NewObject();
                    docPayload["status"] = JsonNode.FromString("document");
                    docPayload["id"] = JsonNode.FromString("neighborhood.ceres_freeport");
                    docPayload["repo_path"] = JsonNode.FromString("atlas/neighborhood.ceres_freeport.json");
                    docPayload["content"] = SampleStationDoc();

                    var resultOuter = JsonNode.NewObject();
                    resultOuter["service"] = JsonNode.FromString("content_studio");
                    resultOuter["result"] = docPayload;
                    var envData = JsonNode.NewObject();
                    envData["id"] = JsonNode.FromLong((long)readId);
                    envData["result"] = resultOuter;

                    ws.InjectSyntheticEnvelope(new MushEnvelope
                    {
                        Seq = 1,
                        EventType = "invoke_result",
                        Data = envData,
                    });
                    ws.PumpMainThread();

                    Assert.IsNotNull(modal.StationLayoutView);
                    Assert.IsTrue(modal.StationLayoutView.Root.activeSelf);
                    Assert.AreEqual(2, modal.StationLayoutView.CurrentBlueprint.Rooms.Count);

                    modal.StationLayoutView.TriggerAddRoom();
                    Assert.AreEqual(3, modal.StationLayoutView.CurrentBlueprint.Rooms.Count);
                    Assert.AreEqual(1, modal.Workspace.Count);

                    modal.StationLayoutView.NudgeSelectedRoom(5f, 0f);
                    Assert.IsTrue(modal.History.CanUndo);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RelayCompound_CrossPackExitValidatesWithoutFalseDanglingError()
        {
            var doc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.phobos_exchange"", ""kind"": ""neighborhood"", ""version"": 1, ""requires"": [{ ""id"": ""neighborhood.stickney_yards"", ""version"": 1 }] },
                ""entries"": {
                    ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Phobos Exchange Compound"", ""region"": ""region.stickney_yards"", ""setting"": ""station"" } },
                    ""site.compound"": { ""kind"": ""site"", ""def"": { ""name"": ""Phobos Exchange Compound"", ""site_kind"": ""relay_compound"" } },
                    ""structure.compound"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""Exchange Deck"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.counter"": { ""kind"": ""room"", ""def"": { ""name"": ""Extraterritorial Exchange Counter"", ""access"": ""public"", ""surface"": { ""floor"": [""structure.compound"", 0] }, ""footprint"": { ""rect"": [[200, 155], [220, 180]] } } },
                    ""room.relay"": { ""kind"": ""room"", ""def"": { ""name"": ""Phobos Relay Hall"", ""access"": ""restricted"", ""surface"": { ""floor"": [""structure.compound"", 0] }, ""footprint"": { ""rect"": [[220, 155], [240, 180]] } } },
                    ""exit.yard"": { ""kind"": ""exit"", ""def"": { ""from"": ""neighborhood.stickney_yards.room.p12_observation"", ""to"": ""room.counter"", ""names"": [""Exchange Compound"", ""Yard Observation""] } },
                    ""exit.relay"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.counter"", ""to"": ""room.relay"", ""lock"": ""staff"", ""names"": [""Relay Hall"", ""Counter""] } }
                }
            }"));

            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            Assert.IsNotNull(bp);
            Assert.AreEqual("relay_compound", bp.Category);
            Assert.AreEqual("relay_compound", bp.SiteKind);
            Assert.AreEqual(1, bp.CrossPackExitCount);
            Assert.IsTrue(TacSimStationLayoutModel.IsCrossPackRoomRef("neighborhood.stickney_yards.room.p12_observation", bp.PackId));
            Assert.IsFalse(TacSimStationLayoutModel.IsCrossPackRoomRef("room.counter", bp.PackId));

            var issues = TacSimStationLayoutModel.Validate(bp);
            Assert.AreEqual(0, issues.Count, "Valid cross-pack exit must not produce dangling_exit or unreachable errors");
        }

        [Test]
        public void StationLayout_NormalizesRoomsGuardsDzMIncludesFeatureBoundsAndStripsOnlyLeadingRoomPrefix()
        {
            Assert.AreEqual(0f, TacSimStationLayoutModel.SnapToGrid(float.NaN, 5f));
            Assert.AreEqual(15f, TacSimStationLayoutModel.SnapToGrid(12.5f, 5f), 0.001f);

            var doc = SampleStationDoc();
            // Non-numeric dz_m parses as null rather than 0f
            doc["entries"]["exit.c01_c03"]["def"]["portal"]["dz_m"] = JsonNode.FromString("bad");
            // Duplicate markers are fully removed on toggle
            var dupMarkers = JsonNode.NewArray();
            dupMarkers.Add(JsonNode.FromString("port.dock"));
            dupMarkers.Add(JsonNode.FromString("port.dock"));
            doc["entries"]["room.c01_berth"]["def"]["markers"] = dupMarkers;

            doc = TacSimStationLayoutModel.ToggleRoomMarker(doc, "room.c01_berth", "port.dock");
            Assert.IsFalse(doc["entries"]["room.c01_berth"]["def"].ContainsKey("markers"));

            // Reversed / degenerate rect in AddRoom normalizes min/max and enforces >= 2m size
            doc = TacSimStationLayoutModel.AddRoom(doc, "Tiny Vault", 1, 160f, 160f, 160f, 160f, out string vaultId);
            // Feature far outside room bounds expands blueprint bounds
            doc = TacSimStationLayoutModel.AddFeature(doc, "wall", vaultId, 1, 300f, 310f, 340f, 320f, out _);
            // Cross-pack exit slug keeps inner .room. token intact
            doc = TacSimStationLayoutModel.AddExit(doc, "neighborhood.stickney.room.dock", vaultId, out string crossExitId);
            Assert.That(crossExitId, Does.StartWith("exit.neighborhood_stickney_room_dock_"));

            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var exit = bp.Exits.Find(e => e.Id == "exit.c01_c03");
            Assert.IsNull(exit.DzM);
            var vault = bp.Rooms.Find(r => r.Id == vaultId);
            Assert.GreaterOrEqual(vault.X1 - vault.X0, 2f);
            Assert.GreaterOrEqual(vault.Y1 - vault.Y0, 2f);
            Assert.GreaterOrEqual(bp.MaxX, 340f);
        }

        [Test]
        public void StationLayoutView_AutoSwitchesDeckAppliesHeatmapWalkabilityOverlaysAndSeedsDetails()
        {
            var doc = SampleStationDoc();
            // Add a Deck 0 room with no details and no exits (unreachable!) so both deck jump & overlays exercise
            doc = TacSimStationLayoutModel.AddRoom(doc, "Lower Vault", 0, 110f, 110f, 145f, 130f, out string lowerId);

            var go = new GameObject("TestStationViewRoot");
            JsonNode committed = null;
            var view = new TacSimStationLayoutView(
                go.transform,
                null,
                (nextDoc, _) => committed = nextDoc,
                _ => { });
            view.SetVisible(true);

            // Initially active on Deck 1; passing preferredRoomId on Deck 0 must auto-switch ActiveDeckIndex to 0
            view.Refresh(doc, ContentStudioCatalog.Empty(), lowerId);
            Assert.AreEqual(0, view.ActiveDeckIndex);
            Assert.AreEqual(lowerId, view.SelectedRoomId);

            Color normalColor = view.GetTileColorForRoom(lowerId);
            view.ToggleOccupancyHeatmap();
            Assert.IsTrue(view.OccupancyHeatmapMode);
            Assert.IsFalse(view.WalkabilityOverlayMode);
            Color heatmapColor = view.GetTileColorForRoom(lowerId);

            view.ToggleWalkabilityOverlay();
            Assert.IsFalse(view.OccupancyHeatmapMode);
            Assert.IsTrue(view.WalkabilityOverlayMode);
            Color walkColor = view.GetTileColorForRoom(lowerId);
            Assert.AreNotEqual(normalColor, walkColor, "Walkability overlay must recolor unreachable room tile");
            Assert.AreNotEqual(heatmapColor, walkColor, "Walkability and occupancy overlays should use distinct palettes");

            int seeded = view.TriggerSeedMissingDetails();
            Assert.Greater(seeded, 0);
            Assert.IsNotNull(committed);
            Assert.Greater(committed["entries"][lowerId]["def"]["details"].Count, 0);

            // Exercise room duplicate, deck rename/remove, exit update/remove, feature remove, and manifold update/remove on view
            view.Refresh(committed, ContentStudioCatalog.Empty(), lowerId);
            string dupId = view.TriggerDuplicateSelectedRoom();
            Assert.AreEqual(lowerId + "_copy", dupId);
            Assert.IsTrue(committed["entries"].ContainsKey(dupId));

            view.Refresh(committed, ContentStudioCatalog.Empty(), "room.c01_berth");
            Assert.IsTrue(view.TriggerRenameActiveDeck("Concourse Deck"));
            Assert.AreEqual("Concourse Deck", TacSimStationLayoutModel.ParseBlueprint(committed).Decks.Find(d => d.Index == 1).Name);

            view.Refresh(committed, ContentStudioCatalog.Empty(), "room.c01_berth");
            Assert.IsFalse(view.TriggerRemoveActiveDeck(out string busyDeckErr));
            Assert.IsFalse(string.IsNullOrEmpty(busyDeckErr));

            Assert.IsTrue(view.TriggerUpdateStorefrontItem("item.occator_manifold", "Occator Exchange", "Updated board.", "room.c01_berth"));
            Assert.AreEqual("Occator Exchange", committed["entries"]["item.occator_manifold"]["def"].Str("name", string.Empty));
            view.Refresh(committed, ContentStudioCatalog.Empty(), "room.c01_berth");
            Assert.IsTrue(view.TriggerRemoveStorefrontItem("item.occator_manifold"));
            Assert.IsFalse(committed["entries"].ContainsKey("item.occator_manifold"));

            view.Refresh(committed, ContentStudioCatalog.Empty(), "room.c01_berth");
            Assert.IsTrue(view.TriggerUpdateExit("exit.c01_c03", "open"));
            Assert.AreEqual("open", committed["entries"]["exit.c01_c03"]["def"]["portal"].Str("mode", string.Empty));
            view.Refresh(committed, ContentStudioCatalog.Empty(), "room.c01_berth");
            Assert.IsTrue(view.TriggerRemoveExit("exit.c01_c03"));
            Assert.IsFalse(committed["entries"].ContainsKey("exit.c01_c03"));

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void StationLayoutModel_WritesGroundSurfaceSiteOnAddDeckPortalDataAndFlagsInvalidSchema()
        {
            // B-75: Structure-less surface pack -> AddRoom & AddFeature must write "ground", AddDeck must link site + footprint
            var surfaceDoc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.surface_pad"", ""kind"": ""neighborhood"", ""version"": 1 },
                ""entries"": {
                    ""neighborhood"": {
                        ""kind"": ""neighborhood"",
                        ""def"": {
                            ""name"": ""Surface Pad"",
                            ""setting"": ""surface"",
                            ""footprint"": [[0, 0], [500, 0], [500, 500], [0, 500]]
                        }
                    },
                    ""room.pad"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Landing Pad"",
                            ""kind"": ""outdoor"",
                            ""surface"": ""ground"",
                            ""markers"": [""port.dock""],
                            ""footprint"": { ""rect"": [[100, 100], [140, 140]] }
                        }
                    }
                }
            }"));

            var withRoom = TacSimStationLayoutModel.AddRoom(surfaceDoc, "Survey Camp", 0, 160f, 100f, 200f, 140f, out string campId, "outdoor", "staff");
            Assert.AreEqual("ground", withRoom["entries"][campId]["def"].Str("surface", string.Empty));
            Assert.AreEqual("restricted", withRoom["entries"][campId]["def"].Str("access", string.Empty));

            var withFeat = TacSimStationLayoutModel.AddFeature(withRoom, "wall", campId, 0, 160f, 100f, 200f, 100f, out string featId);
            Assert.AreEqual("ground", withFeat["entries"][featId]["def"].Str("surface", string.Empty));

            var withExit = TacSimStationLayoutModel.AddExit(withFeat, "room.pad", campId, out string exitId);
            Assert.AreEqual(20, withExit["entries"][exitId]["def"]["portal"].Int("distance_m", 0));
            Assert.AreEqual(0, TacSimStationLayoutModel.Validate(TacSimStationLayoutModel.ParseBlueprint(withExit)).Count);

            var withDeck = TacSimStationLayoutModel.AddDeck(surfaceDoc, "Operations Loft", 4f);
            JsonNode structDef = null;
            foreach (var kv in withDeck["entries"].AsObject())
            {
                if (kv.Value.Str("kind", string.Empty) == "structure") structDef = kv.Value["def"];
            }
            Assert.IsNotNull(structDef);
            string siteId = structDef.Str("site", string.Empty);
            Assert.IsFalse(string.IsNullOrEmpty(siteId));
            Assert.AreEqual("site", withDeck["entries"][siteId].Str("kind", string.Empty));
            Assert.IsTrue(structDef["footprint"].IsArray);

            // Validator catches invalid kind, invalid access, missing surface, and portal gaps
            var badDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.bad"", ""kind"": ""neighborhood"", ""version"": 1 },
                ""entries"": {
                    ""room.a"": { ""kind"": ""room"", ""def"": { ""name"": ""Pad"", ""kind"": ""pad"", ""access"": ""staff"", ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                    ""room.b"": { ""kind"": ""room"", ""def"": { ""name"": ""Far"", ""kind"": ""indoor"", ""surface"": ""ground"", ""footprint"": { ""rect"": [[40, 0], [50, 10]] } } },
                    ""exit.ab"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.a"", ""to"": ""room.b"", ""names"": [""E"", ""W""], ""portal"": { ""mode"": ""door"" } } }
                }
            }");
            var issues = TacSimStationLayoutModel.Validate(TacSimStationLayoutModel.ParseBlueprint(badDoc));
            Assert.IsTrue(issues.Exists(i => i.Code == "invalid_room_kind"));
            Assert.IsTrue(issues.Exists(i => i.Code == "invalid_room_access"));
            Assert.IsTrue(issues.Exists(i => i.Code == "missing_room_surface"));
            Assert.IsTrue(issues.Exists(i => i.Code == "non_touching_missing_portal_distance"));
        }
    }
}
