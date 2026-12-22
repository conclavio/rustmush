using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioPreviewAndShortcutsTests
    {
        [Test]
        public void InWorldShortcutResolver_MatchesCurrentRoomNearbyNpcsAndUnits()
        {
            var cat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""stations"": [{
                    ""pack_id"": ""neighborhood.ceres_freeport"",
                    ""rooms"": [{ ""id"": ""room.c05_registry"", ""name"": ""Registry & Co-op Desk"" }]
                }],
                ""npcs"": [{
                    ""pack_id"": ""tacsim.cast.ceres_freeport"",
                    ""entry_id"": ""npc.oduya"",
                    ""name"": ""Oduya"",
                    ""room_pack"": ""neighborhood.ceres_freeport"",
                    ""room"": ""room.c05_registry"",
                    ""role"": ""station""
                }],
                ""units"": [{
                    ""pack_id"": ""tacsim.pack.dray"",
                    ""repo_path"": ""units/dray.json"",
                    ""unit_id"": ""tacsim.unit.dray"",
                    ""label"": ""Dray bulk hauler"",
                    ""class"": ""hauler""
                }]
            }"));

            var room = new MushRoomView
            {
                Id = "#42",
                Name = "Registry & Co-op Desk",
                Atlas = new AtlasRoomAmbient
                {
                    // B-147: real server ambient.atlas puts the room id in Pack/Entry and neighborhood id in NeighborhoodEntry.
                    Pack = "neighborhood.ceres_freeport",
                    Entry = "room.c05_registry",
                    NeighborhoodPack = "neighborhood.ceres_freeport",
                    NeighborhoodEntry = "neighborhood",
                },
            };
            room.Contents.Add(new MushObjRef { Id = "#99", Name = "Oduya" });

            var rm = TacSimInWorldShortcutResolver.ResolveRoomShortcut(room, cat);
            Assert.IsNotNull(rm);
            Assert.AreEqual(ContentStudioTab.Stations, rm.Tab);
            Assert.AreEqual("neighborhood.ceres_freeport", rm.PackId);
            Assert.AreEqual("room.c05_registry", rm.EntryId);

            // Even with a different display name and earlier rooms in the list, Atlas.Entry wins over NeighborhoodEntry
            cat.Stations[0].Rooms.Insert(0, new StudioRoomEntry { Id = "room.c01_airlock", Name = "Airlock" });
            room.Name = "Unrelated Display Title";
            var rmByEntry = TacSimInWorldShortcutResolver.ResolveRoomShortcut(room, cat);
            Assert.AreEqual("room.c05_registry", rmByEntry.EntryId);

            var npcs = TacSimInWorldShortcutResolver.ResolveNearbyNpcShortcuts(room, cat);
            Assert.AreEqual(1, npcs.Count);
            Assert.AreEqual("npc.oduya", npcs[0].EntryId);

            var unit = TacSimInWorldShortcutResolver.ResolveUnitShortcut("Dray", cat);
            Assert.IsNotNull(unit);
            Assert.AreEqual("tacsim.pack.dray", unit.PackId);
        }

        [Test]
        public void Studio3DPreviewBridge_BuildsStationBlockoutAndUnitTurntableAndCleansUp()
        {
            using (var bridge = new TacSimStudio3DPreviewBridge())
            {
                bridge.SetEnabled(true);
                Assert.IsTrue(bridge.IsEnabled);
                // B-120: dedicated preview camera is created and enabled with the preview rig
                Assert.IsNotNull(bridge.PreviewCamera);
                Assert.IsTrue(bridge.PreviewCamera.enabled);

                var bp = new StationBlueprint
                {
                    PackId = "neighborhood.ceres_freeport",
                    MinX = 0, MaxX = 100, MinY = 0, MaxY = 100,
                };
                bp.Decks.Add(new StationDeckInfo { Index = 0, Name = "Lower Deck", ZOffsetM = 0f, HeightM = 4.5f });
                bp.Rooms.Add(new StationRoomInfo { Id = "room.a", Name = "Concourse", FloorIndex = 0, HasRect = true, X0 = 0, Y0 = 0, X1 = 30, Y1 = 20 });
                bp.Rooms.Add(new StationRoomInfo { Id = "room.b", Name = "Registry", FloorIndex = 0, HasRect = true, X0 = 35, Y0 = 0, X1 = 60, Y1 = 20 });
                bp.Exits.Add(new StationExitInfo { Id = "ex.ab", From = "room.a", To = "room.b" });

                bridge.RebuildStationBlockout(bp, "room.b");
                Assert.AreEqual(StudioPreview3DMode.StationBlockout, bridge.ActiveMode);
                // 1 deck slab + 2 rooms + 1 exit connector = 4 meshes
                Assert.AreEqual(4, bridge.SpawnedMeshCount);
                Assert.AreEqual("room.b", bridge.SelectedFocusId);
                // B-120: primitives share cached URP materials (never Standard shader)
                var firstMr = bridge.RootObject.GetComponentsInChildren<MeshRenderer>(true)[0];
                Assert.IsNotNull(firstMr.sharedMaterial);
                Assert.AreNotEqual("Standard", firstMr.sharedMaterial.shader.name);
                var matBeforeRefresh = firstMr.sharedMaterial;
                bridge.RebuildStationBlockout(bp, "room.b");
                var firstMrAfter = bridge.RootObject.GetComponentsInChildren<MeshRenderer>(true)[0];
                Assert.AreSame(matBeforeRefresh, firstMrAfter.sharedMaterial, "B-120: refresh must reuse cached material without leaking.");

                // Switch to Unit 3D Turntable mode
                var unit = new UnitShipModel { UnitId = "tacsim.unit.corvette", IsShip = true };
                unit.Sections.Add(new UnitSectionInfo { Id = "bow", TotalArmor = 240, Internals = 400 });
                unit.Sections.Add(new UnitSectionInfo { Id = "midships", TotalArmor = 180, Internals = 500 });
                unit.Components.Add(new UnitComponentInfo { Id = "rail_1", Section = "bow", RoleKind = "weapon" });

                bridge.RebuildUnitTurntable(unit, "bow");
                Assert.AreEqual(StudioPreview3DMode.UnitTurntable, bridge.ActiveMode);
                // 2 sections + 1 hardpoint = 3 meshes
                Assert.AreEqual(3, bridge.SpawnedMeshCount);

                bridge.StepTurntable(1.0f, 30f);
                Assert.AreEqual(30f, bridge.YawDeg, 0.01f);

                bridge.SetEnabled(false);
                Assert.AreEqual(0, bridge.SpawnedMeshCount);
                Assert.AreEqual(StudioPreview3DMode.None, bridge.ActiveMode);
                Assert.IsFalse(bridge.PreviewCamera.enabled);
            }
        }

        [Test]
        public void ContentStudioModal_InWorldJumpAnd3DPreviewLiveLifecycle()
        {
            var go = new GameObject("TestShortcutModal");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();

            using (var ws = new MushWsClient())
            {
                modal.BindClient(ws);
                modal.SetStudioOpen(true);
                Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                ulong catId = JsonNode.Parse(catWire)["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 1,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {catId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""catalog"",
                                ""catalog"": {{
                                    ""stations"": [{{ ""pack_id"": ""neighborhood.ceres_freeport"", ""rooms"": [{{ ""id"": ""room.c05_registry"", ""name"": ""Registry"" }}] }}],
                                    ""npcs"": [{{ ""pack_id"": ""tacsim.cast.ceres_freeport"", ""entry_id"": ""npc.oduya"", ""name"": ""Oduya"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"", ""role"": ""station"" }}],
                                    ""packs"": [
                                        {{ ""id"": ""neighborhood.ceres_freeport"", ""repo_path"": ""atlas/neighborhood.ceres_freeport.json"", ""family"": ""corridor"", ""version"": 4 }},
                                        {{ ""id"": ""tacsim.cast.ceres_freeport"", ""repo_path"": ""cast/ceres_freeport.json"", ""family"": ""npc"", ""version"": 1 }}
                                    ]
                                }}
                            }}
                        }}
                    }}")
                });
                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 2,
                    EventType = "room",
                    Data = JsonNode.Parse(@"{
                        ""id"": ""#42"",
                        ""name"": ""Registry"",
                        ""contents"": [{ ""id"": ""#99"", ""name"": ""Oduya"" }],
                        ""exits"": [],
                        ""ambient"": { ""atlas"": { ""neighborhood_pack"": ""neighborhood.ceres_freeport"", ""neighborhood_entry"": ""room.c05_registry"" } }
                    }")
                });
                ws.PumpMainThread();

                Assert.IsNotNull(modal.LastLiveRoom);
                Assert.IsTrue(modal.OpenToCurrentRoom());
                Assert.AreEqual(ContentStudioTab.Stations, modal.ActiveTab);
                Assert.AreEqual("room.c05_registry", modal.SelectedEntryId);

                Assert.IsTrue(modal.OpenToNearbyNpc());
                Assert.AreEqual(ContentStudioTab.Npcs, modal.ActiveTab);
                Assert.AreEqual("npc.oduya", modal.SelectedEntryId);

                modal.Catalog.Ports.Add(new StudioPortEntry
                {
                    Id = "ceres_port",
                    Venue = "ceres_freeport",
                    Location = "ceres_freeport",
                    Area = "neighborhood.ceres_freeport",
                });
                modal.Catalog.Packs.Add(new StudioPackSummary
                {
                    Id = "tacsim.lane.ceres_phobos",
                    RepoPath = "lane/ceres_phobos.json",
                    Family = "corridor",
                });
                modal.Catalog.Units.Add(new StudioUnitCatalogEntry
                {
                    PackId = "tacsim.pack.dray",
                    RepoPath = "units/dray.json",
                    UnitId = "tacsim.unit.dray",
                    Label = "Dray bulk hauler",
                    UnitClass = "hauler",
                });
                var drayLook = new StudioLookCatalogEntry
                {
                    Id = "dray",
                    RepoPath = "crates/mush-pixel/looks/dray.json",
                    Label = "Dray Look",
                    Short = "DRY",
                    HasSprites = true,
                };
                drayLook.Units.Add("tacsim.unit.dray");
                modal.Catalog.Looks.Add(drayLook);

                var ctx = modal.InspectLiveWorldContext("Dray");
                Assert.IsNotNull(ctx.PortTarget);
                Assert.AreEqual("ceres_port", ctx.PortTarget.EntryId);
                // The server gives every atlas pack the family "corridor", the station of this room too (B-161).
                Assert.AreEqual("tacsim.lane.ceres_phobos", ctx.PortTarget.PackId);
                Assert.IsNotNull(ctx.LookTarget);
                Assert.AreEqual("dray", ctx.LookTarget.EntryId);

                Assert.IsTrue(modal.OpenToCurrentPort());
                Assert.AreEqual(ContentStudioTab.Corridor, modal.ActiveTab);
                Assert.AreEqual("ceres_port", modal.SelectedEntryId);

                Assert.IsTrue(modal.OpenToBoundUnitLook("Dray"));
                Assert.AreEqual(ContentStudioTab.Looks, modal.ActiveTab);
                Assert.AreEqual("dray", modal.SelectedEntryId);

                modal.SelectTab(ContentStudioTab.Stations);
                modal.Set3DPreviewEnabled(true);
                Assert.IsTrue(modal.Preview3D.IsEnabled);
                modal.Set3DPreviewEnabled(false);
                Assert.IsFalse(modal.Preview3D.IsEnabled);
            }

            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
