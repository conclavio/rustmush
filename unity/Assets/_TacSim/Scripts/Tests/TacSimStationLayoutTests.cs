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
            return JsonNode.Parse(@"{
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
            }");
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
            Assert.IsTrue(TacSimStationLayoutModel.Validate(bp).Exists(i => i.Code == "dangling_item_room"));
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
    }
}
