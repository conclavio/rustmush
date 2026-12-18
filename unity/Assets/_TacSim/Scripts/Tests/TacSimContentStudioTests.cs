using System;
using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimContentStudioTests
    {
        [Test]
        public void JsonNodePrettyPrint_SortsKeysAndRoundTrips()
        {
            var obj = JsonNode.NewObject();
            obj["zeta"] = JsonNode.FromLong(2);
            obj["alpha"] = JsonNode.FromString("hello");
            var arr = JsonNode.NewArray();
            arr.Add(JsonNode.FromBool(true));
            arr.Add(JsonNode.FromLong(42));
            obj["mid"] = arr;

            string pretty = obj.ToPrettyJson();
            int idxAlpha = pretty.IndexOf("\"alpha\"", StringComparison.Ordinal);
            int idxMid = pretty.IndexOf("\"mid\"", StringComparison.Ordinal);
            int idxZeta = pretty.IndexOf("\"zeta\"", StringComparison.Ordinal);
            Assert.IsTrue(idxAlpha >= 0 && idxAlpha < idxMid && idxMid < idxZeta, pretty);

            var parsed = JsonNode.Parse(pretty);
            Assert.AreEqual("hello", parsed.Str("alpha"));
            Assert.AreEqual(2L, parsed.Long("zeta"));
            Assert.AreEqual(2, parsed["mid"].Count);

            Assert.IsTrue(parsed.RemoveKey("mid"));
            Assert.IsFalse(parsed.ContainsKey("mid"));
        }

        [Test]
        public void ProtocolBuilders_EmitClosedContentStudioAndUnitDesignWireShapes()
        {
            string catCmd = MushProtocol.BuildContentStudioInvokeCommand(7, MushProtocol.BuildContentStudioCatalogRequest());
            var catNode = JsonNode.Parse(catCmd);
            Assert.AreEqual("invoke", catNode.Str("t"));
            Assert.AreEqual(7UL, catNode["d"].ULong("id"));
            Assert.AreEqual("content_studio", catNode["d"]["request"].Str("service"));
            Assert.AreEqual("catalog", catNode["d"]["request"]["request"].Str("op"));

            var doc = JsonNode.NewObject();
            doc["manifest"] = JsonNode.NewObject();
            string pubCmd = MushProtocol.BuildContentStudioInvokeCommand(
                9,
                MushProtocol.BuildContentStudioPublishRequest("tacsim.crew.ceres", doc, new[] { "npc.kessler" }));
            var pubNode = JsonNode.Parse(pubCmd);
            var pubReq = pubNode["d"]["request"]["request"];
            Assert.AreEqual("publish", pubReq.Str("op"));
            Assert.AreEqual("tacsim.crew.ceres", pubReq.Str("id"));
            Assert.AreEqual(1, pubReq["relocate_npcs"].Count);
            Assert.AreEqual("npc.kessler", pubReq["relocate_npcs"][0].AsString());

            var rules = JsonNode.NewObject();
            rules["label"] = JsonNode.FromString("Custom Hull");
            string unitCmd = MushProtocol.BuildUnitDesignInvokeCommand(
                11,
                MushProtocol.BuildUnitDesignCheckRequest("tacsim.unit.design.mk9", 2, rules));
            var unitNode = JsonNode.Parse(unitCmd);
            Assert.AreEqual("unit_design", unitNode["d"]["request"].Str("service"));
            Assert.AreEqual("check", unitNode["d"]["request"]["request"].Str("op"));
            Assert.AreEqual("tacsim.unit.design.mk9", unitNode["d"]["request"]["request"].Str("id"));
            Assert.AreEqual(2L, unitNode["d"]["request"]["request"].Long("version"));
        }

        [Test]
        public void WsClient_SendContentStudioAndUnitDesignInvoke_EnqueuesAndGuardsOversize()
        {
            using (var ws = new MushWsClient())
            {
                ulong id1 = ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioCatalogRequest());
                Assert.Greater(id1, 0UL);
                Assert.IsTrue(ws.TryDequeueOutbound(out string raw1));
                Assert.That(raw1, Does.Contain("\"service\":\"content_studio\""));

                ulong id2 = ws.SendUnitDesignInvoke(MushProtocol.BuildUnitDesignCheckRequest("tacsim.unit.design.x", 1, JsonNode.NewObject()));
                Assert.Greater(id2, id1);
                Assert.IsTrue(ws.TryDequeueOutbound(out string raw2));
                Assert.That(raw2, Does.Contain("\"service\":\"unit_design\""));

                var huge = JsonNode.NewObject();
                huge["blob"] = JsonNode.FromString(new string('A', MushWsClient.MaxOutboundFrameBytes + 1024));
                ulong rejected = ws.SendContentStudioInvoke(MushProtocol.BuildContentStudioCheckRequest("tacsim.crew.ceres", huge));
                Assert.AreEqual(0UL, rejected);
            }
        }

        [Test]
        public void CatalogParser_HydratesPortsStationsNpcsGoodsPacksAndUnits()
        {
            var raw = JsonNode.Parse(@"{
                ""ports"": [
                    { ""id"": ""ceres_port"", ""venue"": ""ceres"", ""location"": ""ceres_freeport"", ""area"": ""neighborhood.ceres_freeport"", ""rooms"": { ""exchange"": ""room.c07_exchange"" }, ""orgs"": [""org.exchange""], ""vendors"": [""v.exchange""] }
                ],
                ""stations"": [
                    { ""pack_id"": ""neighborhood.ceres_freeport"", ""repo_path"": ""atlas/neighborhood.ceres_freeport.json"", ""version"": 4, ""latched_version"": 4, ""exit_count"": 13, ""feature_count"": 12,
                      ""floors"": [{ ""structure"": ""structure.freeport_hub"", ""index"": 1, ""name"": ""Public Deck"", ""z_offset_m"": 6, ""height_m"": 4.5 }],
                      ""items"": [{ ""id"": ""item.exchange_manifold"", ""name"": ""Exchange manifold"", ""room"": ""room.c15_maintenance"" }],
                      ""rooms"": [
                        { ""id"": ""room.c04_concourse"", ""name"": ""Freeport Concourse"", ""kind"": ""circulation"", ""floor"": 1, ""rect"": [140, 140, 175, 165], ""details"": [""map"", ""ticker""] }
                    ]}
                ],
                ""npcs"": [
                    { ""pack_id"": ""tacsim.cast.ceres_freeport"", ""entry_id"": ""npc.oduya"", ""name"": ""Oduya"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"", ""tier"": ""major"", ""role"": ""station"", ""quest_count"": 2, ""code_bound"": true, ""latched"": true }
                ],
                ""goods"": [
                    { ""id"": ""metals"", ""label"": ""Metal Concentrate"", ""stowage"": ""stow.bulk"", ""reference_major"": 120, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 } }
                ],
                ""packs"": [
                    { ""id"": ""tacsim.cast.ceres_freeport"", ""repo_path"": ""cast/ceres_freeport.json"", ""family"": ""npc"", ""kind"": ""campaign_seed"", ""version"": 1, ""entry_count"": 13 },
                    { ""id"": ""neighborhood.ceres_freeport"", ""repo_path"": ""atlas/neighborhood.ceres_freeport.json"", ""family"": ""corridor"", ""kind"": ""neighborhood"", ""version"": 4, ""entry_count"": 32 },
                    { ""id"": ""tacsim.pack.corvette"", ""repo_path"": ""units/corvette.json"", ""family"": ""unit"", ""kind"": ""rules_definition"", ""version"": 3, ""entry_count"": 1 }
                ],
                ""units"": [
                    { ""pack_id"": ""tacsim.pack.corvette"", ""repo_path"": ""units/corvette.json"", ""unit_id"": ""tacsim.unit.corvette"", ""label"": ""Corvette"", ""class"": ""capital"", ""is_ship"": true, ""total_armor"": 570, ""total_internals"": 1250, ""section_count"": 3, ""interior_room_count"": 7, ""dry_mass_t"": 240 }
                ]
            }");

            var cat = ContentStudioCatalog.Parse(raw);
            Assert.AreEqual(1, cat.Ports.Count);
            Assert.AreEqual("room.c07_exchange", cat.Ports[0].Rooms["exchange"]);
            Assert.AreEqual(1, cat.Stations.Count);
            Assert.AreEqual(1, cat.Stations[0].Floors.Count);
            Assert.AreEqual("Public Deck", cat.Stations[0].Floors[0].Name);
            Assert.AreEqual(1, cat.Stations[0].Items.Count);
            Assert.AreEqual("item.exchange_manifold", cat.Stations[0].Items[0].Id);
            Assert.AreEqual(13, cat.Stations[0].ExitCount);
            Assert.IsTrue(cat.Stations[0].Rooms[0].HasRect);
            Assert.AreEqual(140f, cat.Stations[0].Rooms[0].X0);
            Assert.AreEqual(1, cat.Npcs.Count);
            Assert.IsTrue(cat.Npcs[0].CodeBound);
            Assert.AreEqual(1, cat.Units.Count);
            Assert.AreEqual(3, cat.Units[0].SectionCount);
            Assert.IsTrue(cat.Units[0].IsShip);
            Assert.AreEqual(1, cat.FilterPacksForTab(ContentStudioTab.Stations).Count);
            Assert.AreEqual(1, cat.FilterPacksForTab(ContentStudioTab.Npcs).Count);
            Assert.AreEqual(1, cat.FilterPacksForTab(ContentStudioTab.Units).Count);
        }

        [Test]
        public void DocumentHistoryAndWorkspaceChangeSet_TrackEditsUndoRedoAndCascade()
        {
            var hist = new StudioDocumentHistory(limit: 2);
            var d1 = JsonNode.Parse(@"{""v"":1}");
            var d2 = JsonNode.Parse(@"{""v"":2}");
            var d3 = JsonNode.Parse(@"{""v"":3}");
            var d4 = JsonNode.Parse(@"{""v"":4}");

            hist.Record(d1);
            hist.Record(d2);
            hist.Record(d3); // evicts d1 due to limit=2
            Assert.AreEqual(2, hist.UndoCount);
            var u1 = hist.Undo(d4);
            Assert.AreEqual(3L, u1.Long("v"));
            var r1 = hist.Redo(u1);
            Assert.AreEqual(4L, r1.Long("v"));

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", d1, d2);
            Assert.AreEqual(1, ws.Count);
            Assert.IsTrue(ws.Get("tacsim.lane.ceres_phobos").HasChanges);

            ws.MarkChecked(
                "tacsim.lane.ceres_phobos",
                "lane/ceres_phobos.json",
                d2,
                "abcdef0123456789abcdef0123456789",
                Array.Empty<string>(),
                new[]
                {
                    new CascadePackEntry
                    {
                        Id = "tacsim.relay.luna_ceres",
                        RepoPath = "relays/luna_ceres.json",
                        Version = 2,
                        Digest = "11112222333344445555666677778888",
                        Pack = d3,
                    }
                });

            Assert.AreEqual(2, ws.Count);
            Assert.IsTrue(ws.Get("tacsim.lane.ceres_phobos").IsChecked);
            Assert.IsTrue(ws.Get("tacsim.relay.luna_ceres").IsCascade);
            string summary = ws.BuildDigestPinSummary();
            Assert.That(summary, Does.Contain("lane/ceres_phobos.json [SIGNED]"));
            Assert.That(summary, Does.Contain("relays/luna_ceres.json [SIGNED]"));
        }

        [Test]
        public void BallisticsStowageNpcQuestAndCorridorHelpers_MatchWebParity()
        {
            // Weapon ballistics
            var weapon = JsonNode.Parse(@"{
                ""cycle_ms"": 6000,
                ""burst_rounds"": 1,
                ""muzzle_speed_cms"": 100000,
                ""bands"": [
                    { ""max_range_cm"": 50000, ""dispersion_mrad"": 4 },
                    { ""max_range_cm"": 120000, ""dispersion_mrad"": 10 }
                ]
            }");
            var bal = TacSimContentStudioModel.ComputeWeaponBallistics(weapon);
            Assert.AreEqual(1200.0, bal.MaxRangeM, 0.01);
            Assert.AreEqual(10.0, bal.RoundsPerMinute, 0.01);
            Assert.AreEqual(2, bal.Bands.Count);
            Assert.AreEqual(2.0, bal.Bands[0].DispersionRadiusM, 0.01);
            Assert.AreEqual(0.5, bal.Bands[0].FlightTimeS, 0.01);

            // Dray / Dray-P stowage density
            var heavyBulk = TacSimContentStudioModel.ComputeHoldStowage(1000, 400, "stow.bulk");
            Assert.AreEqual(100, heavyBulk.DrayMaxUnits);
            Assert.AreEqual("mass (weighs out)", heavyBulk.DrayLimitingFactor);
            Assert.AreEqual(86, heavyBulk.DrayPMaxUnits);

            var puffyBulk = TacSimContentStudioModel.ComputeHoldStowage(500, 2000, "stow.bulk");
            Assert.AreEqual(60, puffyBulk.DrayMaxUnits);
            Assert.AreEqual("volume (cubes out)", puffyBulk.DrayLimitingFactor);

            var ore = TacSimContentStudioModel.ComputeHoldStowage(1000, 500, "stow.ore");
            Assert.AreEqual(0, ore.DrayMaxUnits);
            Assert.AreEqual("incompatible hold", ore.DrayLimitingFactor);
            Assert.AreEqual(86, ore.DrayPMaxUnits);

            // NPC relocation & pack patching
            var npcDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.crew.ceres"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""npc.sato"": { ""kind"": ""npc"", ""def"": { ""name"": ""Sato"", ""room"": ""room.c10_slack_line"", ""room_pack"": ""neighborhood.ceres_freeport"", ""tags"": [""port_ceres""], ""profile"": { ""persona"": ""Steady engineer."", ""goals"": [""Keep seals tight""] } } },
                    ""crew.sato"": { ""kind"": ""crew_for_hire"", ""def"": { ""npc"": ""npc.sato"", ""port"": ""ceres_port"", ""duties"": [""recovery""] } }
                }
            }");
            var npcs = TacSimContentStudioModel.ExtractNpcModels(npcDoc);
            Assert.AreEqual(1, npcs.Count);
            Assert.AreEqual("crew", npcs[0].Role);

            var cat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""ports"": [{ ""id"": ""stickney_port"", ""venue"": ""stickney"", ""area"": ""neighborhood.stickney_yards"" }],
                ""stations"": [{ ""pack_id"": ""neighborhood.stickney_yards"", ""rooms"": [{ ""id"": ""room.p10_shift_board"", ""name"": ""Shift Board"" }] }]
            }"));
            TacSimContentStudioModel.RelocateNpcToPort(npcs[0], "stickney_port", cat);
            Assert.AreEqual("neighborhood.stickney_yards", npcs[0].RoomPack);
            Assert.AreEqual("room.p10_shift_board", npcs[0].Room);
            Assert.AreEqual("stickney_port", npcs[0].CrewTerms.Port);
            Assert.Contains("port_stickney", npcs[0].Tags);

            var patchedNpcDoc = TacSimContentStudioModel.ApplyNpcModelToDoc(npcDoc, npcs[0]);
            Assert.AreEqual("neighborhood.stickney_yards", patchedNpcDoc["entries"]["npc.sato"]["def"].Str("room_pack"));

            // Quest DAG cross-pack detection
            var questDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.quests.survey_work"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""quest.first_core"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.oduya"", ""title"": ""First Core"", ""prerequisite"": { ""completed"": { ""quest"": ""tacsim.quests.first_steps/quest.harbour_walk"" } }, ""checkpoints"": [] } }
                }
            }");
            var quests = TacSimContentStudioModel.ExtractQuestModels(questDoc);
            var edges = TacSimContentStudioModel.BuildQuestDagEdges("tacsim.quests.survey_work", quests);
            Assert.AreEqual(1, edges.Count);
            Assert.IsTrue(edges[0].CrossPack);

            // Historical snapshot & registration snippet
            Assert.AreEqual("passengers/stickney_v1.json", TacSimContentStudioModel.HistoricalSnapshotPath("passengers/stickney.json", 1));
            Assert.AreEqual("relays/luna_ceres-v2.json", TacSimContentStudioModel.HistoricalSnapshotPath("relays/luna_ceres.json", 2));
            Assert.That(TacSimContentStudioModel.NewPackRegistrationSnippet("tacsim.crew.stickney", "crew/stickney.json"), Does.Contain("TACSIM_CREW_STICKNEY_JSON"));
        }

        [Test]
        public void ContentStudioModal_EndToEndRpcLifecycleAndHudEscapeClose()
        {
            var go = new GameObject("TestContentStudio");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();

            using (var ws = new MushWsClient())
            {
                modal.BindClient(ws);
                modal.SetStudioOpen(true);
                Assert.IsTrue(modal.IsStudioOpen);

                // Opening with empty catalog triggers catalog invoke
                Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                var catWireNode = JsonNode.Parse(catWire);
                ulong catReqId = catWireNode["d"].ULong("id");

                // Feed synthetic catalog response
                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 1,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {catReqId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""catalog"",
                                ""catalog"": {{
                                    ""ports"": [],
                                    ""stations"": [],
                                    ""npcs"": [],
                                    ""goods"": [],
                                    ""packs"": [
                                        {{ ""id"": ""tacsim.crew.ceres"", ""repo_path"": ""crew/ceres.json"", ""family"": ""npc"", ""kind"": ""campaign_seed"", ""version"": 1, ""entry_count"": 2 }}
                                    ]
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.AreEqual(1, modal.Catalog.Packs.Count);

                // Catalog auto-requested Read for first NPC pack
                Assert.IsTrue(ws.TryDequeueOutbound(out string readWire));
                ulong readReqId = JsonNode.Parse(readWire)["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 2,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {readReqId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""document"",
                                ""id"": ""tacsim.crew.ceres"",
                                ""repo_path"": ""crew/ceres.json"",
                                ""latched_version"": 1,
                                ""retired"": false,
                                ""content"": {{
                                    ""manifest"": {{ ""id"": ""tacsim.crew.ceres"", ""version"": 1, ""kind"": ""campaign_seed"", ""requires"": [] }},
                                    ""entries"": {{
                                        ""npc.kessler"": {{ ""kind"": ""npc"", ""def"": {{ ""name"": ""Kessler"", ""room"": ""room.c10_slack_line"", ""room_pack"": ""neighborhood.ceres_freeport"", ""profile"": {{ ""persona"": ""Veteran."" }} }} }}
                                    }}
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.AreEqual("tacsim.crew.ceres", modal.SelectedDocumentId);
                Assert.IsNotNull(modal.ActiveDocument);

                // Apply edit via raw JSON -> stages in workspace & enables Undo
                string modified = modal.ActiveDocument.ToPrettyJson().Replace("Kessler", "Kessler-II");
                Assert.IsTrue(modal.ApplyRawJsonText(modified));
                Assert.AreEqual("Kessler-II", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.IsTrue(modal.History.CanUndo);
                Assert.AreEqual(1, modal.Workspace.Count);

                modal.UndoEdit();
                Assert.AreEqual("Kessler", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                modal.RedoEdit();
                Assert.AreEqual("Kessler-II", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));

                // Check & Sign round-trip
                ulong checkId = modal.RequestCheck(true);
                Assert.Greater(checkId, 0UL);
                Assert.IsTrue(ws.TryDequeueOutbound(out _));
                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 3,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {checkId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""checked"",
                                ""id"": ""tacsim.crew.ceres"",
                                ""repo_path"": ""crew/ceres.json"",
                                ""refusals"": [],
                                ""digest"": ""0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"",
                                ""pack"": {modal.ActiveDocument.ToJson()},
                                ""cascade"": []
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.IsTrue(modal.Workspace.Get("tacsim.crew.ceres").IsChecked);
                Assert.That(modal.BannerText, Does.Contain("Signed crew/ceres.json"));

                // Reset cleans state cleanly
                modal.ResetSessionState();
                Assert.IsFalse(modal.IsStudioOpen);
                Assert.AreEqual(0, modal.Workspace.Count);
            }

            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
