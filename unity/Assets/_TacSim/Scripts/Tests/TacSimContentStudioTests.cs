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
                MushProtocol.BuildUnitDesignPublishRequest("tacsim.unit.design.mk9", 2, rules, JsonNode.NewObject()));
            var unitNode = JsonNode.Parse(unitCmd);
            Assert.AreEqual("unit_design", unitNode["d"]["request"].Str("service"));
            Assert.AreEqual("publish", unitNode["d"]["request"]["request"].Str("op"));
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

                ulong id2 = ws.SendUnitDesignInvoke(MushProtocol.BuildUnitDesignPublishRequest("tacsim.unit.design.x", 1, JsonNode.NewObject(), JsonNode.NewObject()));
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
                }, ws.RevisionOf("tacsim.lane.ceres_phobos"));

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
            Assert.AreEqual("stickney", npcs[0].CrewTerms.Port);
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
            Assert.That(TacSimContentStudioModel.NewPackRegistrationSnippet("tacsim.crew.stickney", "crew/stickney.json"), Does.Contain("crew/stickney.json").And.Contain("content/shipped.json"));
            // The encounter wizard gives its table an id like a pack's, and the table is none.
            foreach (string path in new[] { "field/ambush.json", "minds/picket.manifest.json" })
                Assert.That(TacSimContentStudioModel.NewPackRegistrationSnippet("tacsim.field.ambush", path), Does.Contain(path).And.Contain("a developer names it in the code").And.Not.Contain("shipped.json"));
            // B-409: a look is one row of a list in the picture crate.
            const string look = "crates/mush-pixel/looks/abc.json";
            string lookRow = TacSimContentStudioModel.NewPackRegistrationSnippet(look, look);
            Assert.That(lookRow, Does.Contain("(\"abc.json\", include_str!(\"../looks/abc.json\")),").And.Contain("crates/mush-pixel/src/look.rs"));
            Assert.That(lookRow, Does.Not.Contain("tacsim/content"));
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

        [Test]
        public void NpcQuestCorridorAndStowage_PreserveCrewOfferPassengerRelocationSelfPackOmissionAndRegionEntries()
        {
            // 1. crew_offer preservation + stale companion cleanup on role switch to station
            var offerDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.crew.ceres"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""npc.vasquez"": { ""kind"": ""npc"", ""def"": { ""name"": ""Vasquez"", ""room"": ""room.c10"", ""room_pack"": ""neighborhood.ceres_freeport"", ""profile"": { ""cooldown_s"": ""bad"" } } },
                    ""crew_offer.vasquez"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.vasquez"", ""terms"": { ""port"": ""ceres_port"", ""duties"": [""mining""], ""mission_scope"": ""contract_rig"" } } }
                }
            }");
            var npcs = TacSimContentStudioModel.ExtractNpcModels(offerDoc);
            Assert.AreEqual(1, npcs.Count);
            Assert.IsNull(npcs[0].CooldownSeconds);
            Assert.AreEqual("crew_offer", npcs[0].CrewTerms.EntryKind);
            Assert.AreEqual("crew_offer.vasquez", npcs[0].CrewTerms.EntryKey);
            Assert.AreEqual("contract_rig", npcs[0].CrewTerms.MissionScope);

            var reappliedOffer = TacSimContentStudioModel.ApplyNpcModelToDoc(offerDoc, npcs[0]);
            Assert.IsTrue(reappliedOffer["entries"].ContainsKey("crew_offer.vasquez"));
            Assert.AreEqual("crew_offer", reappliedOffer["entries"]["crew_offer.vasquez"].Str("kind"));
            Assert.AreEqual("contract_rig", reappliedOffer["entries"]["crew_offer.vasquez"]["def"]["terms"].Str("mission_scope"));

            npcs[0].Role = "station";
            var switchedToStation = TacSimContentStudioModel.ApplyNpcModelToDoc(reappliedOffer, npcs[0]);
            Assert.IsFalse(switchedToStation["entries"].ContainsKey("crew_offer.vasquez"));

            // 2. Passenger relocation flips colliding destination so origin != destination
            var passDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.passengers.ceres"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""npc.pax"": { ""kind"": ""npc"", ""def"": { ""name"": ""Pax"", ""room"": ""room.c01"", ""room_pack"": ""neighborhood.ceres_freeport"", ""profile"": {} } },
                    ""passenger.pax"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.pax"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""opening_fare_minor"": 30000, ""max_fare_minor"": 50000, ""funding_minor"": 55000 } }
                }
            }");
            var paxList = TacSimContentStudioModel.ExtractNpcModels(passDoc);
            var cat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""ports"": [{ ""id"": ""stickney_port"", ""venue"": ""stickney"", ""area"": ""neighborhood.stickney_yards"" }],
                ""stations"": [{ ""pack_id"": ""neighborhood.stickney_yards"", ""rooms"": [{ ""id"": ""room.p01"", ""name"": ""Dock"" }] }]
            }"));
            TacSimContentStudioModel.RelocateNpcToPort(paxList[0], "stickney_port", cat);
            Assert.AreEqual("stickney", paxList[0].PassengerTerms.Origin);
            Assert.AreEqual("ceres", paxList[0].PassengerTerms.Destination);
            var savedPax = TacSimContentStudioModel.ApplyNpcModelToDoc(passDoc, paxList[0]);
            Assert.AreEqual(30000L, savedPax["entries"]["passenger.pax"]["def"].Long("opening_fare_minor", 0));

            // 3. ApplyQuestModelToDoc omits self npc_pack, and adds a pin for a cross-pack prereq & objective npc_pack at the
            // version the world has applied, or else the catalog's own. A pin that is there already stands (B-443).
            var qDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.quests.demo"", ""version"": 1, ""requires"": [{ ""id"": ""neighborhood.ceres_freeport"", ""version"": 9 }] },
                ""entries"": {}
            }");
            cat.Packs.Add(new StudioPackSummary { Id = "tacsim.passengers.stickney", Version = 2 });
            cat.Packs.Add(new StudioPackSummary { Id = "tacsim.cast.ceres_freeport", Version = 1, LatchedVersion = 3 });
            cat.Packs.Add(new StudioPackSummary { Id = "neighborhood.ceres_freeport", Version = 4 });
            var qm = new StudioQuestModel
            {
                EntryId = "quest.demo",
                Npc = "npc.local",
                NpcPack = "tacsim.quests.demo",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.passengers.stickney/quest.intro",
                Title = "Demo",
            };
            qm.Checkpoints.Add(new StudioQuestCheckpoint
            {
                Id = "step_1",
                RoomPack = "neighborhood.ceres_freeport",
                RoomEntry = "room.c01",
                Detail = "ignored_on_non_obs",
                Objective = new StudioQuestObjective { Kind = "contact", NpcPack = "tacsim.cast.ceres_freeport", Npc = "npc.oduya" },
            });
            var savedQ = TacSimContentStudioModel.ApplyQuestModelToDoc(qDoc, qm, cat);
            Assert.IsFalse(savedQ["entries"]["quest.demo"]["def"].ContainsKey("npc_pack"));
            Assert.IsFalse(savedQ["entries"]["quest.demo"]["def"]["checkpoints"][0].ContainsKey("detail"));
            var reqs = savedQ["manifest"]["requires"].AsArray();
            Assert.IsTrue(reqs.Exists(r => r.Str("id") == "tacsim.passengers.stickney" && r.Int("version") == 2));
            Assert.IsTrue(reqs.Exists(r => r.Str("id") == "tacsim.cast.ceres_freeport" && r.Int("version") == 1));
            Assert.IsTrue(reqs.Exists(r => r.Str("id") == "neighborhood.ceres_freeport" && r.Int("version") == 9));

            // 4. Corridor region entry extraction + NaN stowage guard + no-op RemoveRoomDetail
            var regDoc = JsonNode.Parse(@"{
                ""entries"": {
                    ""region.ceres_freeport"": { ""kind"": ""region"", ""def"": { ""name"": ""Ceres"", ""body"": ""ceres"", ""background"": { ""surface"": ""ice"" }, ""extent"": [[0,0],[400,250]] } }
                }
            }");
            var corr = TacSimContentStudioModel.ExtractCorridorEntries(regDoc);
            Assert.AreEqual(1, corr.Count);
            Assert.AreEqual("region", corr[0].Kind);
            Assert.That(corr[0].Subtitle, Does.Contain("400x250m"));

            var safeStow = TacSimContentStudioModel.ComputeHoldStowage(double.NaN, double.PositiveInfinity, "stow.bulk");
            Assert.Greater(safeStow.DrayMaxUnits, 0);

            var roomDef = JsonNode.Parse(@"{ ""name"": ""Dock"", ""details"": { ""hatch"": ""Steel."" } }");
            Assert.AreSame(roomDef, TacSimContentStudioModel.RemoveRoomDetail(roomDef, "missing"));
        }

        [Test]
        public void CatalogTabInferenceAndMergedPicker_RoutesAllFamiliesAndShowsStagedDrafts()
        {
            var cat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""packs"": [
                    { ""id"": ""neighborhood.ceres_freeport"", ""repo_path"": ""atlas/neighborhood.ceres_freeport.json"", ""family"": ""corridor"", ""kind"": ""neighborhood"", ""version"": 4 },
                    { ""id"": ""tacsim.crew.ceres"", ""repo_path"": ""crew/ceres.json"", ""family"": ""npc"", ""kind"": ""campaign_seed"", ""version"": 1 }
                ]
            }"));

            Assert.AreEqual(ContentStudioTab.Stations, cat.InferTabForPack("neighborhood.vesta_outpost", "atlas\\neighborhood.vesta_outpost.json"));
            Assert.AreEqual(ContentStudioTab.Units, cat.InferTabForPack("tacsim.unit.clipper_mk1", "units/clipper_mk1.json"));
            Assert.AreEqual(ContentStudioTab.Looks, cat.InferTabForPack("look.vanguard", "crates/mush-pixel/looks/vanguard.json"));
            Assert.AreEqual(ContentStudioTab.Quests, cat.InferTabForPack("tacsim.quests.arc", "quests/arc.json"));
            Assert.AreEqual(ContentStudioTab.Npcs, cat.InferTabForPack("tacsim.crew.ceres"));
            Assert.AreEqual(ContentStudioTab.Corridor, cat.InferTabForPack("tacsim.relay.luna", "relays/luna.json"));
            Assert.AreEqual(ContentStudioTab.Components, cat.InferTabForPack("tacsim.weapons.rail", "weapons/rail.json"));

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("neighborhood.vesta_outpost", "atlas/neighborhood.vesta_outpost.json", null, JsonNode.NewObject());
            var stationList = cat.BuildTabPackList(ContentStudioTab.Stations, ws);
            Assert.AreEqual(2, stationList.Count);
            Assert.AreEqual("neighborhood.vesta_outpost", stationList[0].Id);
            Assert.AreEqual(0, stationList[0].Version);
            Assert.AreEqual("neighborhood.ceres_freeport", stationList[1].Id);
        }

        [Test]
        public void ContentStudioModal_PreservesLatchedVersionHistoricalPreflightCheckAllAndTabOpenParity()
        {
            var go = new GameObject("TestContentStudioParity");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();

            using (var ws = new MushWsClient())
            {
                modal.BindClient(ws);
                modal.SetStudioOpen(true);

                Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                ulong catReqId = JsonNode.Parse(catWire)["d"].ULong("id");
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
                                        {{ ""id"": ""tacsim.crew.ceres"", ""repo_path"": ""crew/ceres.json"", ""family"": ""npc"", ""kind"": ""campaign_seed"", ""version"": 2, ""latched_version"": 2, ""entry_count"": 1 }}
                                    ]
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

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
                                ""latched_version"": 2,
                                ""retired"": false,
                                ""content"": {{
                                    ""manifest"": {{ ""id"": ""tacsim.crew.ceres"", ""version"": 2, ""kind"": ""campaign_seed"", ""requires"": [] }},
                                    ""entries"": {{
                                        ""npc.kessler"": {{ ""kind"": ""npc"", ""def"": {{ ""name"": ""Kessler"", ""room"": ""room.c10"", ""room_pack"": ""neighborhood.ceres_freeport"", ""profile"": {{ ""persona"": ""Steady."" }} }} }}
                                    }}
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                // Edit latched doc -> workspace retains LatchedVersion=2 & historical snapshot emits in preflight
                string edited = modal.ActiveDocument.ToPrettyJson().Replace("Kessler", "Kessler-III");
                Assert.IsTrue(modal.ApplyRawJsonText(edited));
                var stagedCrew = modal.Workspace.Get("tacsim.crew.ceres");
                Assert.IsNotNull(stagedCrew);
                Assert.AreEqual(2, stagedCrew.LatchedVersion);

                modal.SetPreserveHistorical("tacsim.crew.ceres", true);
                var pfFiles = TacSimContentPrCoordinator.BuildPreflightFiles(modal.Workspace.GetAllFiles());
                Assert.AreEqual(2, pfFiles.Count);
                Assert.AreEqual("crates/tacsim/content/crew/ceres.json", pfFiles[0].Str("path"));
                Assert.AreEqual("crates/tacsim/content/crew/ceres-v2.json", pfFiles[1].Str("path"));

                // Stage a second new unit draft directly, then switch back to crew and run RequestCheckAllStaged
                modal.Workspace.StageEdit(
                    "tacsim.unit.clipper_mk1",
                    "units/clipper_mk1.json",
                    null,
                    JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.unit.clipper_mk1"",""version"":1},""entries"":{}}"));
                Assert.AreEqual("tacsim.crew.ceres", modal.SelectedDocumentId);

                int sent = modal.RequestCheckAllStaged();
                Assert.AreEqual(2, sent);
                // Active document must NOT be clobbered by batch check loop
                Assert.AreEqual("tacsim.crew.ceres", modal.SelectedDocumentId);

                // Dequeue both check requests and answer the unit check -> must NOT overwrite active crew document
                Assert.IsTrue(ws.TryDequeueOutbound(out string chk1));
                Assert.IsTrue(ws.TryDequeueOutbound(out string chk2));
                var chkNode1 = JsonNode.Parse(chk1);
                var chkNode2 = JsonNode.Parse(chk2);
                ulong unitReqId = chkNode1["d"]["request"]["request"].Str("id") == "tacsim.unit.clipper_mk1"
                    ? chkNode1["d"].ULong("id")
                    : chkNode2["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 3,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {unitReqId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""checked"",
                                ""id"": ""tacsim.unit.clipper_mk1"",
                                ""repo_path"": ""units/clipper_mk1.json"",
                                ""refusals"": [],
                                ""digest"": ""aaaa1111bbbb2222"",
                                ""pack"": {{ ""manifest"": {{ ""id"": ""tacsim.unit.clipper_mk1"", ""version"": 1 }}, ""entries"": {{}} }},
                                ""cascade"": []
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.AreEqual("tacsim.crew.ceres", modal.SelectedDocumentId);
                Assert.AreEqual("Kessler-III", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.IsTrue(modal.Workspace.Get("tacsim.unit.clipper_mk1").IsChecked);

                // OpenPackInEditor switches tab from Workspace to Units and loads staged unit draft cleanly
                modal.OpenToWorkspace();
                Assert.AreEqual(ContentStudioTab.Workspace, modal.ActiveTab);
                modal.OpenPackInEditor("tacsim.unit.clipper_mk1");
                Assert.AreEqual(ContentStudioTab.Units, modal.ActiveTab);
                Assert.AreEqual("tacsim.unit.clipper_mk1", modal.SelectedDocumentId);
                Assert.IsNull(modal.BaselineDocument);

                // Switching back to staged crew draft restores BaselineDocument and LatchedVersion
                modal.OpenPackInEditor("tacsim.crew.ceres");
                Assert.AreEqual(ContentStudioTab.Npcs, modal.ActiveTab);
                Assert.AreEqual(2, modal.LatchedVersion);
                Assert.IsNotNull(modal.BaselineDocument);
                Assert.AreEqual("Kessler", modal.BaselineDocument["entries"]["npc.kessler"]["def"].Str("name"));
            }

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void ContentStudioModal_EnforcesCollisionUndoLatePublishPrGatesAndDisconnectPersistence()
        {
            var go = new GameObject("TestContentStudioHardening");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();

            try
            {
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    modal.SetStudioOpen(true);

                    // Feed catalog with an existing unit pack and live lane pack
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
                                        ""packs"": [
                                            {{ ""id"": ""tacsim.pack.corvette"", ""repo_path"": ""units/corvette.json"", ""family"": ""unit"", ""version"": 2 }},
                                            {{ ""id"": ""tacsim.lane.ceres_phobos"", ""repo_path"": ""lane/ceres_phobos.json"", ""family"": ""corridor"", ""version"": 55 }},
                                            {{ ""id"": ""tacsim.crew.ceres"", ""repo_path"": ""crew/ceres.json"", ""family"": ""npc"", ""version"": 1 }}
                                        ]
                                    }}
                                }}
                            }}
                        }}")
                    });
                    ws.PumpMainThread();

                    // B-68: Wizard refuses colliding unit slug "corvette"
                    var collidingUnit = TacSimContentWizardModel.BuildNewUnitDraft("corvette", "Overwrite Corvette", "corvette");
                    Assert.IsFalse(modal.ApplyWizardResult(collidingUnit));
                    Assert.That(modal.ErrorMessage, Does.Contain("already exists"));
                    Assert.AreEqual(0, modal.Workspace.Count);

                    // Load tacsim.crew.ceres, edit, then Undo -> B-70 removes zero-diff file from Workspace
                    Assert.IsTrue(ws.TryDequeueOutbound(out string readWire));
                    ulong readId = JsonNode.Parse(readWire)["d"].ULong("id");
                    ws.InjectSyntheticEnvelope(new MushEnvelope
                    {
                        Seq = 2,
                        EventType = "invoke_result",
                        Data = JsonNode.Parse($@"{{
                            ""id"": {readId},
                            ""result"": {{
                                ""service"": ""content_studio"",
                                ""result"": {{
                                    ""status"": ""document"",
                                    ""id"": ""tacsim.crew.ceres"",
                                    ""repo_path"": ""crew/ceres.json"",
                                    ""content"": {{ ""manifest"": {{ ""id"": ""tacsim.crew.ceres"", ""version"": 1 }}, ""entries"": {{ ""npc.kessler"": {{ ""kind"": ""npc"", ""def"": {{ ""name"": ""Kessler"" }} }} }} }}
                                }}
                            }}
                        }}")
                    });
                    ws.PumpMainThread();

                    Assert.IsTrue(modal.ApplyRawJsonText(modal.ActiveDocument.ToPrettyJson().Replace("Kessler", "Kessler-Edited")));
                    Assert.AreEqual(1, modal.Workspace.Count);
                    modal.UndoEdit();
                    Assert.AreEqual(0, modal.Workspace.Count, "B-70: Undoing back to baseline must unstage the zero-diff entry.");
                    modal.RedoEdit();
                    Assert.AreEqual(1, modal.Workspace.Count);

                    // B-72: Start publish on crew, switch to staged unit, deliver late publish reply for crew -> active unit stays intact
                    ulong pubReqId = modal.RequestPublish();
                    Assert.Greater(pubReqId, 0UL);
                    Assert.IsTrue(ws.TryDequeueOutbound(out _));

                    modal.Workspace.StageEdit(
                        "tacsim.pack.other",
                        "units/other.json",
                        null,
                        JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.other"",""version"":1},""entries"":{""tacsim.unit.other"":{""def"":{""label"":""Other""}}}}"));
                    modal.OpenPackInEditor("tacsim.pack.other");
                    Assert.AreEqual("tacsim.pack.other", modal.SelectedDocumentId);

                    ws.InjectSyntheticEnvelope(new MushEnvelope
                    {
                        Seq = 3,
                        EventType = "invoke_result",
                        Data = JsonNode.Parse($@"{{
                            ""id"": {pubReqId},
                            ""result"": {{
                                ""service"": ""content_studio"",
                                ""result"": {{
                                    ""status"": ""published"",
                                    ""id"": ""tacsim.crew.ceres"",
                                    ""summary"": ""Published crew"",
                                    ""refusals"": [],
                                    ""pack"": {{ ""manifest"": {{ ""id"": ""tacsim.crew.ceres"", ""version"": 2 }}, ""entries"": {{}} }}
                                }}
                            }}
                        }}")
                    });
                    ws.PumpMainThread();
                    Assert.AreEqual("tacsim.pack.other", modal.SelectedDocumentId);
                    Assert.AreEqual("tacsim.pack.other", modal.ActiveDocument["manifest"].Str("id"), "B-72: late publish reply must not overwrite active document.");

                    // B-115: PR validation rejects unsigned staged files
                    Assert.IsFalse(modal.TryValidateWorkspacePrSubmission(out string unsignedReason));
                    Assert.That(unsignedReason, Does.Contain("unsigned"));

                    // B-147: the Workspace tab hides the third field and preserves user edits across refresh
                    modal.SelectTab(ContentStudioTab.Workspace);
                    var fieldC = typeof(TacSimContentStudioModal).GetField("_fieldCInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(modal) as UnityEngine.UI.InputField;
                    var fieldA = typeof(TacSimContentStudioModal).GetField("_fieldAInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(modal) as UnityEngine.UI.InputField;
                    Assert.IsFalse(fieldC.gameObject.activeSelf);
                    fieldA.text = "my-custom-slug";
                    modal.SelectTab(ContentStudioTab.Workspace); // triggers RefreshInspector
                    Assert.AreEqual("my-custom-slug", fieldA.text);

                    // B-116: fatal session disconnect preserves staged workspace edits
                    Assert.AreEqual(2, modal.Workspace.Count);
                    var fatalHandler = typeof(TacSimContentStudioModal).GetMethod("HandleFatalSessionEnded", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    fatalHandler.Invoke(modal, new object[] { "socket dropped" });
                    Assert.AreEqual(2, modal.Workspace.Count, "B-116: disconnect must preserve staged workspace.");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // --- 53a, unit CS.7: a slow reply does not undo the author's work ---

        private const string CrewPack = "tacsim.crew.ceres";

        private static string CrewJson(string name) =>
            $@"{{""manifest"":{{""id"":""{CrewPack}"",""version"":1,""kind"":""campaign_seed"",""requires"":[]}},""entries"":{{""npc.kessler"":{{""kind"":""npc"",""def"":{{""name"":""{name}"",""room"":""room.c10"",""room_pack"":""neighborhood.ceres_freeport"",""profile"":{{""persona"":""Veteran.""}}}}}}}}}}";

        private static void Reply(MushWsClient ws, ulong id, string resultJson)
        {
            ws.InjectSyntheticEnvelope(new MushEnvelope
            {
                Seq = 1,
                EventType = "invoke_result",
                Data = JsonNode.Parse($@"{{""id"":{id},""result"":{{""service"":""content_studio"",""result"":{resultJson}}}}}"),
            });
            ws.PumpMainThread();
        }

        private static string CheckedReply(string id, string packJson, string cascadeJson = "[]") =>
            $@"{{""status"":""checked"",""id"":""{id}"",""repo_path"":""cast/{id}.json"",""refusals"":[],""digest"":""{new string('1', 64)}"",""pack"":{packJson},""cascade"":{cascadeJson}}}";

        private static UnityEngine.UI.InputField Field(TacSimContentStudioModal modal, string name) =>
            typeof(TacSimContentStudioModal)
                .GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(modal) as UnityEngine.UI.InputField;

        private static void WithOpenCrew(System.Action<TacSimContentStudioModal, MushWsClient> body)
        {
            var go = new GameObject("StudioSlowReplyHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    ulong read = modal.RequestRead(CrewPack);
                    Assert.Greater(read, 0UL);
                    Reply(ws, read, $@"{{""status"":""document"",""id"":""{CrewPack}"",""repo_path"":""crew/ceres.json"",""latched_version"":1,""retired"":false,""content"":{CrewJson("Kessler")}}}");
                    Assert.AreEqual(CrewPack, modal.SelectedDocumentId);
                    body(modal, ws);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void B048_EditMadeDuringACheckOrPublishSurvivesTheReply()
        {
            WithOpenCrew((modal, ws) =>
            {
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("First")));
                ulong check = modal.RequestCheck(true);
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Second")));
                Reply(ws, check, CheckedReply(CrewPack, CrewJson("First")));
                Assert.AreEqual("Second", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.IsFalse(modal.Workspace.Get(CrewPack).IsChecked);
                Assert.That(modal.StatusMessage, Does.Contain("changed while it was checked"));

                ulong publish = modal.RequestPublish();
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Third")));
                Reply(ws, publish, $@"{{""status"":""published"",""id"":""{CrewPack}"",""version"":2,""summary"":""Published."",""refusals"":[],""pack"":{CrewJson("Second")}}}");
                Assert.AreEqual("Third", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.AreEqual("Third", modal.Workspace.Get(CrewPack).CurrentDoc["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.That(modal.StatusMessage, Does.Contain("later edits are kept"));
            });
        }

        [Test]
        public void B048_ReplyThatComesAfterItsRequestWasPrunedChangesNothing()
        {
            WithOpenCrew((modal, ws) =>
            {
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("First")));
                ulong check = modal.RequestCheck(true);
                ulong publish = modal.RequestPublish();
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Second")));
                modal.PruneExpiredPending(Time.realtimeSinceStartup + 999f);
                Assert.AreEqual(0, modal.PendingRequestCount);
                Reply(ws, check, CheckedReply(CrewPack, CrewJson("First")));
                Reply(ws, publish, $@"{{""status"":""published"",""id"":""{CrewPack}"",""version"":2,""summary"":""Published."",""refusals"":[],""pack"":{CrewJson("First")}}}");
                Assert.AreEqual("Second", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.AreEqual("Second", modal.Workspace.Get(CrewPack).CurrentDoc["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.IsFalse(modal.Workspace.Get(CrewPack).IsChecked);
            });
        }

        [Test]
        public void B044_EditOfALivePublishIsComparedWithTheRepositoryText()
        {
            WithOpenCrew((modal, ws) =>
            {
                ReadsSent(ws);
                Reply(ws, modal.RequestRead(CrewPack), DocumentReply(CrewPack, CrewJson("Live")));
                Assert.AreEqual("Live", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Reply(ws, ReadsSent(ws)["repository/" + CrewPack], DocumentReply(CrewPack, CrewJson("Shipped")));
                Assert.That(modal.StatusMessage, Does.Contain("the repository's differs"));
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Edited")));
                Assert.That(modal.Workspace.Get(CrewPack).BaselinePrettyJson, Does.Contain("Shipped"));

                // The same when the edit is there before the repository's text.
                modal.ClearWorkspace();
                Reply(ws, modal.RequestRead(CrewPack), DocumentReply(CrewPack, CrewJson("Live")));
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Edited")));
                Reply(ws, ReadsSent(ws)["repository/" + CrewPack], DocumentReply(CrewPack, CrewJson("Shipped")));
                Assert.That(modal.Workspace.Get(CrewPack).BaselinePrettyJson, Does.Contain("Shipped"));
                Assert.AreEqual("Edited", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
            });
        }

        private static string DocumentReply(string id, string contentJson, string repoPath = "crew/ceres.json") =>
            $@"{{""status"":""document"",""id"":""{id}"",""repo_path"":""{repoPath}"",""latched_version"":2,""retired"":false,""content"":{contentJson}}}";

        private const string NotFoundReply = @"{""status"":""error"",""code"":""not_found"",""message"":""Unknown document.""}";

        /// <summary>The ids of the reads sent since the last call, by the document that each asks for.</summary>
        private static Dictionary<string, ulong> ReadsSent(MushWsClient ws)
        {
            var reads = new Dictionary<string, ulong>();
            while (ws.TryDequeueOutbound(out string wire))
            {
                var d = JsonNode.Parse(wire)["d"];
                var request = d["request"]["request"];
                if (request.Str("op") == "read") reads[request.Str("id")] = d.ULong("id");
            }
            return reads;
        }

        [Test]
        public void B048_ARefusedCheckOfAnUneditedPackLeavesItReadable()
        {
            WithOpenCrew((modal, ws) =>
            {
                Reply(ws, modal.RequestCheck(true), $@"{{""status"":""checked"",""id"":""{CrewPack}"",""repo_path"":""crew/ceres.json"",""refusals"":[""no such room""],""digest"":null,""pack"":null,""cascade"":[]}}");
                Assert.That(modal.ErrorMessage, Does.Contain("no such room"));
                Assert.AreEqual(0, modal.Workspace.Count);
                const string other = "tacsim.crew.other";
                Reply(ws, modal.RequestRead(other), DocumentReply(other, CrewJson("Other"), "crew/other.json"));
                ReadsSent(ws);
                Reply(ws, modal.RequestRead(CrewPack), DocumentReply(CrewPack, CrewJson("Kessler")));
                Assert.AreEqual(CrewPack, modal.SelectedDocumentId);
                Assert.IsFalse(ReadsSent(ws).ContainsKey(CrewPack) && modal.StatusMessage.StartsWith("Loading"), "It must not read again without end.");
            });
        }

        [Test]
        public void B044_ARefusedPullRequestOffersTheBaseBranchTextAsTheBaseline()
        {
            string refusal(string word) => $@"{{{word}""files"":[{{""path"":""crates/tacsim/content/crew/ceres.json"",""status"":""upstream_drift"",""base_content"":{JsonNode.FromString(CrewJson("Merged")).ToJson()}}}]}}";
            foreach (bool preflight in new[] { false, true })
            {
                WithOpenCrew((modal, ws) =>
                {
                    Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Third")));
                    if (preflight)
                        modal.TakePreflightResponse(ContentPrPreflightResponse.Parse(JsonNode.Parse(refusal(@"""ok"":false,""has_conflicts"":true,""base_branch"":""main"",""base_sha"":""abc"","))));
                    else
                        modal.TakePrResponse(ContentPrResponse.Parse(JsonNode.Parse(refusal(@"""error"":""The base branch has changed."","))));
                    Assert.That(modal.ErrorMessage, Does.Contain("compare your text"));
                    Assert.That(modal.Workspace.Get(CrewPack).BaselinePrettyJson, Does.Contain("Kessler"));

                    modal.SelectTab(ContentStudioTab.Workspace);
                    Field(modal, "_fieldCInput").text = "token-of-this-test";
                    var apply = typeof(TacSimContentStudioModal).GetMethod("ApplyActiveInspectorEdits", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    apply.Invoke(modal, null);
                    Assert.That(modal.StatusMessage, Does.Contain("Your text is unchanged"));
                    var staged = modal.Workspace.Get(CrewPack);
                    Assert.That(staged.BaselinePrettyJson, Does.Contain("Merged"));
                    // Undo unstages the pack when it is back at this text.
                    Assert.That(modal.BaselineDocument.ToJson(), Does.Contain("Merged"));
                    Assert.AreEqual("Third", staged.CurrentDoc["entries"]["npc.kessler"]["def"].Str("name"));

                    // Later edits start from it too, also once this one is cleared.
                    modal.ClearWorkspace();
                    Assert.AreEqual("Merged", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                });
            }
        }

        [Test]
        public void B044_TheBundleMessageSetsTheCommandOffFromTheSentence()
        {
            WithOpenCrew((modal, ws) =>
            {
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Third")));
                modal.SelectTab(ContentStudioTab.Workspace);
                typeof(MushWsClient).GetProperty(nameof(MushWsClient.ActiveCharacter)).SetValue(ws, new MushObjRef { Id = "#7", Name = "Mira Okonkwo-Vance" });
                var apply = typeof(TacSimContentStudioModal).GetMethod("ApplyActiveInspectorEdits", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                apply.Invoke(modal, null);
                Assert.That(modal.StatusMessage, Does.Contain($"`{TacSimContentPrCoordinator.PushCommand}` Then"));
                // The set names the character that is logged in (Q-53-23).
                Assert.AreEqual("Mira Okonkwo-Vance", JsonNode.Parse(GUIUtility.systemCopyBuffer).Str("author"));
                // The program refuses a set that is not signed, so the author hears it now.
                Assert.That(modal.ErrorMessage, Does.Contain("unsigned"));
            });
        }

        [Test]
        public void B050_TheStorefrontWizardReadsThePacksItChangesFirst()
        {
            const string station = "neighborhood.ceres_freeport";
            const string cast = "tacsim.cast.ceres_freeport";
            const string lane = "tacsim.lane.ceres_phobos";

            WithOpenCrew((modal, ws) =>
            {
                ReadsSent(ws);
                Assert.IsFalse(RunStorefrontWizard(modal));
                var reads = ReadsSent(ws);
                Assert.AreEqual(6, reads.Count);
                // The cast was published live and never merged, so the catalog does not list it.
                Reply(ws, reads[cast], DocumentReply(cast, CrewJson("Live"), "cast/ceres_freeport.json"));
                Reply(ws, reads["repository/" + cast], DocumentReply(cast, CrewJson("Shipped"), "cast/ceres_freeport.json"));
                foreach (string id in new[] { station, "repository/" + station, lane })
                {
                    Assert.AreEqual(0, modal.Workspace.Count);
                    Reply(ws, reads[id], NotFoundReply);
                }
                Reply(ws, reads["repository/" + lane], NotFoundReply);
                Assert.AreEqual(3, modal.Workspace.Count, modal.ErrorMessage);
                var staged = modal.Workspace.Get(cast);
                Assert.AreEqual("Live", staged.CurrentDoc["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.That(staged.BaselinePrettyJson, Does.Contain("Shipped"));
                Assert.AreEqual(2, staged.LatchedVersion);
            });
            WithOpenCrew((modal, ws) =>
            {
                ReadsSent(ws);
                Assert.IsFalse(RunStorefrontWizard(modal));
                var reads = ReadsSent(ws);
                Reply(ws, reads[cast], @"{""status"":""error"",""code"":""too_large"",""message"":""Too large.""}");
                Assert.That(modal.ErrorMessage, Does.Contain("could not be read (Too large.)"));
                foreach (var read in reads)
                    if (read.Key != cast) Reply(ws, read.Value, NotFoundReply);
                Assert.AreEqual(0, modal.Workspace.Count);

                Assert.IsFalse(RunStorefrontWizard(modal));
                modal.PruneExpiredPending(Time.realtimeSinceStartup + 999f);
                Assert.That(modal.ErrorMessage, Does.Contain("no answer from the server"));
            });
        }

        [Test]
        public void B050_TheStorefrontWizardReadsAPackThatIsNoLongerOpenOrStaged()
        {
            const string cast = "tacsim.cast.ceres_freeport";
            const string other = "tacsim.crew.other";
            foreach (bool wasStaged in new[] { false, true })
            {
                WithOpenCrew((modal, ws) =>
                {
                    Reply(ws, modal.RequestRead(cast), DocumentReply(cast, CrewJson("Live"), "cast/ceres_freeport.json"));
                    if (wasStaged) Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Edited")));
                    ulong opened = modal.RequestRead(other);
                    ReadsSent(ws);
                    Assert.IsFalse(RunStorefrontWizard(modal));
                    var reads = ReadsSent(ws);
                    Assert.AreEqual(4, reads.Count, "The cast is at hand, so it is not read.");
                    if (wasStaged) modal.ClearWorkspace();
                    Reply(ws, opened, DocumentReply(other, CrewJson("Other"), "crew/other.json"));
                    Assert.AreEqual(other, modal.SelectedDocumentId);
                    ReadsSent(ws);
                    foreach (var read in reads) Reply(ws, read.Value, NotFoundReply);

                    Assert.AreEqual(0, modal.Workspace.Count, "No new cast may be started over the real one.");
                    reads = ReadsSent(ws);
                    CollectionAssert.AreEquivalent(new[] { cast, "repository/" + cast }, reads.Keys);
                    Reply(ws, reads[cast], DocumentReply(cast, CrewJson("Live"), "cast/ceres_freeport.json"));
                    Reply(ws, reads["repository/" + cast], NotFoundReply);
                    Assert.AreEqual(3, modal.Workspace.Count, modal.ErrorMessage);
                    var staged = modal.Workspace.Get(cast);
                    Assert.AreEqual("Live", staged.CurrentDoc["entries"]["npc.kessler"]["def"].Str("name"));
                    Assert.That(staged.BaselinePrettyJson, Does.Contain("Live"));
                    Assert.AreEqual(2, staged.LatchedVersion);
                });
            }
        }

        [Test]
        public void B050_ASecondStorefrontWizardWaitsForTheReadsOfTheFirst()
        {
            WithOpenCrew((modal, ws) =>
            {
                ReadsSent(ws);
                Assert.IsFalse(RunStorefrontWizard(modal));
                var reads = ReadsSent(ws);
                Assert.IsFalse(RunStorefrontWizard(modal));
                Assert.That(modal.ErrorMessage, Does.Contain("still being read"));
                Assert.AreEqual(0, ReadsSent(ws).Count);
                foreach (var read in reads) Reply(ws, read.Value, NotFoundReply);
                var lane = modal.Workspace.Get("tacsim.lane.ceres_phobos").CurrentDoc;
                Assert.AreEqual(1, lane["entries"]["ceres_port"]["def"]["vendors"].AsArray().Count);
                Assert.AreEqual(string.Empty, modal.ErrorMessage);

                // A load that failed holds nothing up, also while its other answers are still to come.
                modal.ClearWorkspace();
                Reply(ws, modal.RequestRead(CrewPack), DocumentReply(CrewPack, CrewJson("Kessler")));
                ReadsSent(ws);
                Assert.IsFalse(RunStorefrontWizard(modal));
                Reply(ws, ReadsSent(ws)["tacsim.lane.ceres_phobos"], @"{""status"":""error"",""code"":""too_large"",""message"":""Too large.""}");
                Assert.IsFalse(RunStorefrontWizard(modal));
                Assert.Greater(ReadsSent(ws).Count, 0, modal.ErrorMessage);
            });
        }

        [Test]
        public void B212_TheStorefrontFormRefusesATakenSlugAlsoAfterTheReads()
        {
            WithOpenCrew((modal, ws) =>
            {
                GameObject form = null;
                foreach (var t in modal.GetComponentsInChildren<Transform>(true))
                    if (t.name == "WizardForm") form = t.gameObject;
                void Open()
                {
                    modal.SelectTab(ContentStudioTab.Corridor);
                    foreach (var button in modal.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                        if (button.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text == "New Wizard") button.onClick.Invoke();
                    ReadsSent(ws);
                }
                void AnswerWithTheShippedPacks(Dictionary<string, ulong> sent = null)
                {
                    var reads = sent ?? ReadsSent(ws);
                    Assert.AreEqual(6, reads.Count);
                    foreach (var read in reads)
                    {
                        string id = read.Key.Replace("repository/", string.Empty);
                        string path = id.StartsWith("neighborhood.") ? "atlas/neighborhood.ceres_freeport.json"
                            : id.StartsWith("tacsim.cast.") ? "cast/ceres_freeport.json" : "lane/ceres_phobos.json";
                        Reply(ws, read.Value, DocumentReply(id, TacSimContentWizardGoldenTests.Read(("content/" + path).Split('/')).ToJson(), path));
                    }
                }

                Open();
                TacSimStudioWindowTests.FillWizardForm(modal.gameObject, "Occator", "");
                Assert.IsTrue(form.activeSelf, "It stays open until the packs are read.");
                AnswerWithTheShippedPacks();
                Assert.That(modal.ErrorMessage, Does.Contain("item.occator_manifold").And.Contain("unique slug"));
                Assert.AreEqual(0, modal.Workspace.Count);
                Assert.IsTrue(form.activeSelf);

                // Closing the form calls the draft off.
                TacSimStudioWindowTests.FillWizardForm(modal.gameObject, "Belt Alloys", "");
                form.SetActive(false);
                AnswerWithTheShippedPacks();
                Assert.AreEqual(0, modal.Workspace.Count);
                Assert.That(modal.StatusMessage, Does.Contain("form was closed"));

                // So does opening another form before the packs are read.
                Open();
                TacSimStudioWindowTests.FillWizardForm(modal.gameObject, "Belt Alloys", "");
                var late = ReadsSent(ws);
                form.SetActive(false);
                Open();
                AnswerWithTheShippedPacks(late);
                Assert.AreEqual(0, modal.Workspace.Count);
                Assert.IsTrue(form.activeSelf, "The new form stays open.");

                Open();
                TacSimStudioWindowTests.FillWizardForm(modal.gameObject, "Belt Alloys", "");
                AnswerWithTheShippedPacks();
                Assert.AreEqual(3, modal.Workspace.Count, modal.ErrorMessage);
                Assert.IsFalse(form.activeSelf);

                // The author's own shop is not written over either.
                Open();
                TacSimStudioWindowTests.FillWizardForm(modal.gameObject, "Belt Alloys", "");
                Assert.That(modal.ErrorMessage, Does.Contain("unique slug"));
                Assert.IsTrue(form.activeSelf);

                // An organization without a counter has the id too, also at another port.
                foreach (string org in new[] { "tycho_mutual", "voltaire_bond" })
                {
                    TacSimStudioWindowTests.FillWizardForm(modal.gameObject, "Some Shop", org);
                    Assert.That(modal.ErrorMessage, Does.Contain(org).And.Contain("unique slug"));
                }
            });
        }

        private static bool RunStorefrontWizard(TacSimContentStudioModal modal) => modal.CreateStorefrontBundleFromWizard(
            "ceres_freeport", "ceres_port", "room.c10", "new_factor", "New Factor", "Clerk", 50000, "company",
            new[] { new StorefrontGoodSpec { Good = "water", AskPriceMajor = 100, StockQty = 20 } });

        [Test]
        public void ASlowContentAssistDraftIsStillApplied()
        {
            WithOpenCrew((modal, ws) =>
            {
                ReadsSent(ws);
                modal.PruneExpiredPending(Time.realtimeSinceStartup + 999f);
                modal.SelectEntry("npc.kessler");
                ulong assist = modal.RequestAssist("npc", "full", "b", JsonNode.NewObject());
                modal.RequestCheck(true);
                // One model call of 60 s and its repair. The check is given up long before.
                modal.PruneExpiredPending(Time.realtimeSinceStartup + 120f);
                Assert.AreEqual(1, modal.PendingRequestCount);
                Reply(ws, assist, @"{""status"":""assisted"",""model"":""m"",""prompt_hash"":""0011223344"",""patch"":{""name"":""Drafted""}}");
                Assert.AreEqual("Drafted", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"), modal.ErrorMessage);

                modal.RequestAssist("npc", "full", "b", JsonNode.NewObject());
                modal.PruneExpiredPending(Time.realtimeSinceStartup + 999f);
                Assert.That(modal.ErrorMessage, Does.Contain("No answer from the server: Assist"));
            });
        }

        [Test]
        public void B204_AnAssistDraftReportsSuccessOnlyWhenItChangedTheEntry()
        {
            WithOpenCrew((modal, ws) =>
            {
                string Ask(string patch)
                {
                    modal.SelectEntry("npc.kessler");
                    ulong assist = modal.RequestAssist("npc", "full", "b", JsonNode.NewObject());
                    Reply(ws, assist, $@"{{""status"":""assisted"",""model"":""m"",""prompt_hash"":""0011223344"",""patch"":{patch}}}");
                    return modal.ActiveDocument["entries"]["npc.kessler"]["def"]["profile"].Str("persona");
                }
                Assert.AreEqual("Counts bolts twice.", Ask(TacSimPeopleRoundTripTests.FullDraft));
                StringAssert.Contains("applied", modal.StatusMessage);

                Assert.AreEqual("Counts bolts twice.", Ask(@"{""note"":""sorry""}"));
                StringAssert.DoesNotContain("applied", modal.StatusMessage);
                StringAssert.Contains("Nothing was changed", modal.ErrorMessage);
            });
        }

        [Test]
        public void B048_ARequestWithoutAnAnswerIsReported()
        {
            string Pack(string id, int version, string requires) =>
                $@"{{""manifest"":{{""id"":""{id}"",""version"":{version},""digest"":"""",""requires"":[{requires}]}},""entries"":{{}}}}";
            WithOpenCrew((modal, ws) =>
            {
                while (ws.TryDequeueOutbound(out _)) { }
                string pinsMid = @"{""id"":""mid"",""version"":1}";
                modal.Workspace.StageEdit("z_root", "cast/z_root.json", JsonNode.Parse(Pack("z_root", 1, "")), JsonNode.Parse(Pack("z_root", 2, "")));
                modal.Workspace.StageEdit("a_top", "cast/a_top.json", JsonNode.Parse(Pack("a_top", 5, pinsMid)), JsonNode.Parse(Pack("a_top", 6, pinsMid)));
                modal.Workspace.StageEdit("lost", "cast/lost.json", null, JsonNode.Parse(Pack("lost", 1, "")));
                Assert.AreEqual(3, modal.RequestCheckAllStaged());
                var checks = new Dictionary<string, ulong>();
                while (ws.TryDequeueOutbound(out string wire))
                {
                    var d = JsonNode.Parse(wire)["d"];
                    checks[FindCheckRequest(d).Str("id")] = d.ULong("id");
                }
                // The answer for z_root raises a pin in a_top, which was signed before it.
                Reply(ws, checks["a_top"], CheckedReply("a_top", Pack("a_top", 6, pinsMid)));
                Reply(ws, checks["z_root"], CheckedReply("z_root", Pack("z_root", 2, ""), $@"[{{""id"":""mid"",""repo_path"":""cast/mid.json"",""version"":2,""digest"":""m"",""pack"":{Pack("mid", 2, @"{""id"":""z_root"",""version"":2}")},""baseline"":{Pack("mid", 1, @"{""id"":""z_root"",""version"":1}")}}}]"));
                Assert.IsFalse(ws.TryDequeueOutbound(out _));

                modal.PruneExpiredPending(Time.realtimeSinceStartup + 999f);
                Assert.That(modal.ErrorMessage, Does.Contain("No answer from the server: Check lost"));
                Assert.IsTrue(ws.TryDequeueOutbound(out string again), "Check All goes on without the lost answer.");
                Assert.AreEqual("a_top", FindCheckRequest(JsonNode.Parse(again)["d"]).Str("id"));
            });
        }

        [Test]
        public void B049_TheStationViewDoesNotStartOrMixUpCastPacks()
        {
            const string cast = "tacsim.cast.ceres_freeport";
            JsonNode station(string slug) => JsonNode.Parse($@"{{""manifest"":{{""id"":""neighborhood.{slug}"",""version"":1,""kind"":""neighborhood""}},""entries"":{{""structure.hub"":{{""kind"":""structure"",""def"":{{""floors"":[{{""index"":1,""name"":""Deck"",""height_m"":4,""z_offset_m"":0}}]}}}},""room.c01"":{{""kind"":""room"",""def"":{{""name"":""Berth"",""surface"":{{""floor"":[""structure.hub"",1]}},""footprint"":{{""rect"":[[0,0],[9,9]]}}}}}}}}}}");
            WithOpenCrew((modal, ws) =>
            {
                var view = modal.StationLayoutView;
                string add(string name) => view.TriggerUpsertStationNpc(null, name, "minor", "Clerk.", "room.c01");

                // Nobody has read the cast, so an edit must not start an empty one in its place.
                view.Refresh(station("ceres_freeport"), modal.Catalog);
                Assert.AreEqual(string.Empty, add("Mira"));
                Assert.AreEqual(0, modal.Workspace.Count);

                view.SetCompanionDocs(JsonNode.Parse(CrewJson("Live")), cast, "cast/ceres_freeport.json", null, "", "", "", castBaseline: JsonNode.Parse(CrewJson("Shipped")));
                Assert.AreEqual("npc.mira", add("Mira"));
                Assert.That(modal.Workspace.Get(cast).BaselinePrettyJson, Does.Contain("Shipped"));

                // An edit made elsewhere is what the next one starts from.
                var elsewhere = JsonNode.Parse(modal.Workspace.Get(cast).CurrentDoc.ToJson().Replace("Mira", "Mira Later"));
                modal.Workspace.StageEdit(cast, "cast/ceres_freeport.json", null, elsewhere);
                view.Refresh(station("ceres_freeport"), modal.Catalog);
                Assert.AreEqual("npc.okafor", add("Okafor"));
                Assert.That(modal.Workspace.Get(cast).CurrentDoc.ToJson(), Does.Contain("Mira Later"));

                // Another station does not take over this one's cast.
                view.Refresh(station("luna_yard"), modal.Catalog);
                Assert.IsNull(view.CompanionCastDoc);
                Assert.AreEqual(string.Empty, add("Late"));
                Assert.AreEqual(1, modal.Workspace.Count);
            });
        }

        [Test]
        public void SlowAssistReplyDoesNotChangeTheEntryOrPackOpenedMeanwhile()
        {
            WithOpenCrew((modal, ws) =>
            {
                string npc(string name) => $@"{{""kind"":""npc"",""def"":{{""name"":""{name}"",""room"":""room.c10"",""room_pack"":""neighborhood.ceres_freeport"",""profile"":{{}}}}}}";
                Assert.IsTrue(modal.ApplyRawJsonText($@"{{""manifest"":{{""id"":""{CrewPack}"",""version"":1}},""entries"":{{""npc.kessler"":{npc("Kessler")},""npc.okafor"":{npc("Okafor")}}}}}"));
                string nameOf(string id) => modal.Workspace.Get(CrewPack).CurrentDoc["entries"][id]["def"].Str("name");
                const string draft = @"{""status"":""assisted"",""model"":""m"",""prompt_hash"":""0011223344"",""patch"":{""name"":""Drafted""}}";

                // Another NPC of the same pack: the draft goes to the one it was asked for.
                ulong first = modal.RequestAssist("npc", "full", "b", JsonNode.NewObject());
                modal.SelectEntry("npc.okafor");
                Reply(ws, first, draft);
                Assert.AreEqual("Drafted", nameOf("npc.kessler"));
                Assert.AreEqual("Okafor", nameOf("npc.okafor"));

                // Another pack: the draft is dropped, and the author is told.
                ulong second = modal.RequestAssist("npc", "full", "b", JsonNode.NewObject());
                modal.Workspace.StageEdit("tacsim.crew.other", "crew/other.json", null, JsonNode.Parse(CrewJson("Other")));
                modal.RequestRead("tacsim.crew.other");
                Reply(ws, second, draft);
                Assert.AreEqual("Okafor", nameOf("npc.okafor"));
                Assert.AreEqual("Other", modal.ActiveDocument["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.That(modal.ErrorMessage, Does.Contain("it was dropped"));
            });
        }

        [Test]
        public void B434_APreflightSaysThatTheBaseMayBeOldWhenItCouldNotBeFetched()
        {
            WithOpenCrew((modal, ws) =>
            {
                const string stale = "`main` could not be fetched from origin, so its commit may be old: no route";
                StudioPrReadinessGate Take(string outcome, string baseStale)
                {
                    modal.TakePreflightResponse(ContentPrPreflightResponse.Parse(JsonNode.Parse(
                        $@"{{{outcome},""base_branch"":""main"",""base_sha"":""abc"",""base_stale"":{baseStale},""files"":[],""studio_branches"":[]}}")));
                    return modal.EvaluateWorkspacePrReadiness().Gates.Find(g => g.Id == "preflight");
                }
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("First")));
                Assert.AreEqual("pass", Take(@"""ok"":true", "null").Status);
                Assert.That(modal.StatusMessage, Does.Not.Contain("may be old"));

                var gate = Take(@"""ok"":true", $@"""{stale}""");
                Assert.AreEqual("warn", gate.Status);
                Assert.That(gate.Detail, Does.Contain(stale));
                Assert.That(modal.StatusMessage, Does.StartWith("Preflight clean against main @ abc.").And.EndWith(stale));

                Take(@"""ok"":false,""has_conflicts"":true", $@"""{stale}""");
                Assert.That(modal.ErrorMessage, Does.StartWith("Upstream drift detected").And.EndWith(stale));
            });
        }

        [Test]
        public void B410_ACheckAndAPublishDropThePreflightOfTheTextBefore()
        {
            WithOpenCrew((modal, ws) =>
            {
                string Gate() => modal.EvaluateWorkspacePrReadiness().Gates.Find(g => g.Id == "preflight").Status;
                void PreflightClean()
                {
                    modal.TakePreflightResponse(new ContentPrPreflightResponse { Ok = true, BaseSha = "abc" });
                    Assert.AreEqual("pass", Gate());
                }
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("First")));
                PreflightClean();
                string cascade = @"[{""id"":""mid"",""repo_path"":""cast/mid.json"",""version"":2,""digest"":""m"",""pack"":{""manifest"":{""id"":""mid"",""version"":2}},""baseline"":null}]";
                Reply(ws, modal.RequestCheck(true), CheckedReply(CrewPack, CrewJson("First"), cascade));
                Assert.AreEqual(2, modal.Workspace.Count);
                Assert.AreNotEqual("pass", Gate());

                PreflightClean();
                Reply(ws, modal.RequestPublish(), $@"{{""status"":""published"",""id"":""{CrewPack}"",""version"":2,""summary"":""Published."",""refusals"":[],""pack"":{CrewJson("First")}}}");
                Assert.AreNotEqual("pass", Gate());
            });
        }

        [Test]
        public void B048_TextTypedButNotAppliedSurvivesAReply()
        {
            WithOpenCrew((modal, ws) =>
            {
                modal.SelectTab(ContentStudioTab.Npcs);
                modal.SetRawJsonVisible(true);
                var raw = Field(modal, "_rawJsonInput");
                var name = Field(modal, "_fieldAInput");
                Assert.AreEqual("Kessler", name.text);
                ulong check = modal.RequestCheck(true);
                raw.text = "{ half typed";
                name.text = "Kessler the El";
                Reply(ws, check, CheckedReply(CrewPack, CrewJson("Kessler")));
                Assert.AreEqual("{ half typed", raw.text);
                Assert.AreEqual("Kessler the El", name.text);

                // The author's own next edit still refreshes both.
                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Second")));
                Assert.That(raw.text, Does.Contain("Second"));
                Assert.AreEqual("Second", name.text);
            });
        }

        [Test]
        public void B210_CheckingAnUneditedPackStagesNothingAndALaterEditGetsItsBaseline()
        {
            WithOpenCrew((modal, ws) =>
            {
                string cascade = @"[{""id"":""mid"",""repo_path"":""cast/mid.json"",""version"":2,""digest"":""m"",""pack"":{""manifest"":{""id"":""mid"",""version"":2}},""baseline"":null}]";
                Reply(ws, modal.RequestCheck(true), CheckedReply(CrewPack, CrewJson("Kessler"), cascade));
                Assert.AreEqual(0, modal.Workspace.Count);
                Assert.AreEqual(0, modal.CascadePackCount);
                Assert.AreEqual("checked", modal.ActiveCheckStatusKind);
                Assert.That(modal.StatusMessage, Does.Contain("nothing was staged"));

                Assert.IsTrue(modal.ApplyRawJsonText(CrewJson("Edited")));
                Assert.That(modal.Workspace.Get(CrewPack).BaselinePrettyJson, Does.Contain("Kessler"));
            });
        }

        [Test]
        public void B210_CheckingALivePublishThatWasNeverMergedStagesItAgainstTheRepositoryText()
        {
            WithOpenCrew((modal, ws) =>
            {
                ReadsSent(ws);
                Reply(ws, modal.RequestRead(CrewPack), DocumentReply(CrewPack, CrewJson("Live")));
                Reply(ws, ReadsSent(ws)["repository/" + CrewPack], DocumentReply(CrewPack, CrewJson("Shipped")));
                Reply(ws, modal.RequestCheck(true), CheckedReply(CrewPack, CrewJson("Live")));
                var staged = modal.Workspace.Get(CrewPack);
                Assert.IsNotNull(staged, modal.StatusMessage);
                Assert.IsTrue(staged.IsChecked);
                Assert.That(staged.BaselinePrettyJson, Does.Contain("Shipped"));
                Assert.AreEqual("Live", staged.CurrentDoc["entries"]["npc.kessler"]["def"].Str("name"));
                Assert.That(modal.StatusMessage, Does.StartWith("Signed"));
            });
        }

        [Test]
        public void B210_AnEditFillsInABaselineThatIsMissing()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit(CrewPack, "crew/ceres.json", null, JsonNode.Parse(CrewJson("First")));
            ws.StageEdit(CrewPack, "crew/ceres.json", JsonNode.Parse(CrewJson("Kessler")), JsonNode.Parse(CrewJson("Second")));
            Assert.That(ws.Get(CrewPack).BaselinePrettyJson, Does.Contain("Kessler"));
            ws.StageEdit(CrewPack, "crew/ceres.json", JsonNode.Parse(CrewJson("Other")), JsonNode.Parse(CrewJson("Third")));
            Assert.That(ws.Get(CrewPack).BaselinePrettyJson, Does.Contain("Kessler"));
        }

        [Test]
        public void B047_CheckAllGoesOnUntilAChainOfDependentsIsSigned()
        {
            string Pack(string id, int version, string requires) =>
                $@"{{""manifest"":{{""id"":""{id}"",""version"":{version},""digest"":"""",""requires"":[{requires}]}},""entries"":{{}}}}";
            WithOpenCrew((modal, ws) =>
            {
                while (ws.TryDequeueOutbound(out _)) { }
                modal.Workspace.StageEdit("z_root", "cast/z_root.json", JsonNode.Parse(Pack("z_root", 1, "")), JsonNode.Parse(Pack("z_root", 2, "")));
                string pinsMid = @"{""id"":""mid"",""version"":1}";
                modal.Workspace.StageEdit("a_top", "cast/a_top.json", JsonNode.Parse(Pack("a_top", 5, pinsMid)), JsonNode.Parse(Pack("a_top", 6, pinsMid)));
                Assert.AreEqual(2, modal.RequestCheckAllStaged());

                string cascade = $@"[{{""id"":""mid"",""repo_path"":""cast/mid.json"",""version"":2,""digest"":""m"",""pack"":{Pack("mid", 2, @"{""id"":""z_root"",""version"":2}")},""baseline"":{Pack("mid", 1, @"{""id"":""z_root"",""version"":1}")}}}]";
                int answered = 0;
                while (ws.TryDequeueOutbound(out string wire))
                {
                    var d = JsonNode.Parse(wire)["d"];
                    var request = FindCheckRequest(d);
                    string id = request.Str("id");
                    Reply(ws, d.ULong("id"), CheckedReply(id, request["content"].ToJson(), id == "z_root" ? cascade : "[]"));
                    Assert.Less(++answered, 20, "The passes must end.");
                }
                foreach (var file in modal.Workspace.GetAllFiles())
                    Assert.IsTrue(file.IsChecked, file.Id);
                Assert.AreEqual(2, modal.Workspace.Get("a_top").CurrentDoc["manifest"]["requires"][0].Int("version"));
                Assert.AreEqual(3, answered);
            });
        }

        // The invoke envelope nests the request; find it by its `content`.
        private static JsonNode FindCheckRequest(JsonNode node)
        {
            if (node == null || !node.IsObject) return null;
            if (node.ContainsKey("content")) return node;
            foreach (var child in node.AsObject().Values)
            {
                var found = FindCheckRequest(child);
                if (found != null) return found;
            }
            return null;
        }
    }
}
