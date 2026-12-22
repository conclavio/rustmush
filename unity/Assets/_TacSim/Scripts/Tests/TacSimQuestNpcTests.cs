using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimQuestNpcTests
    {
        [Test]
        public void QuestDagGraphModel_ComputesRanksCrossPackAnchorsCyclesAndValidation()
        {
            var catalog = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""npcs"": [
                    { ""entry_id"": ""npc.oduya"", ""name"": ""Oduya"", ""interfaces"": [""quest""], ""quest_count"": 2, ""code_bound"": true }
                ],
                ""stations"": [
                    { ""pack_id"": ""neighborhood.ceres_freeport"", ""rooms"": [{ ""id"": ""room.c05_registry"", ""name"": ""Registry"" }] }
                ]
            }"));

            var q1 = new StudioQuestModel
            {
                EntryId = "quest.first_core",
                Title = "First Core",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.first_steps/quest.harbour_walk",
            };
            q1.Checkpoints.Add(new StudioQuestCheckpoint { Id = "step_1", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry" });

            var q2 = new StudioQuestModel
            {
                EntryId = "quest.second_core",
                Title = "Second Core",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.survey_work/quest.first_core",
                ChoiceGroup = "path",
                ChoicePath = "a",
            };
            q2.Checkpoints.Add(new StudioQuestCheckpoint { Id = "step_1", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry" });

            var dag = TacSimQuestNpcGraphModel.BuildQuestDagLayout("tacsim.quests.survey_work", new[] { q1, q2 }, catalog);
            Assert.AreEqual(3, dag.Nodes.Count); // 1 external + 2 local
            Assert.AreEqual(2, dag.Edges.Count);
            Assert.AreEqual(2, dag.MaxRank);
            Assert.AreEqual(0, dag.Warnings.Count);

            // Bare unqualified prerequisite id triggers warning (B-126)
            var barePrereq = new StudioQuestModel
            {
                EntryId = "quest.bare",
                Title = "Bare",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "quest.first_core",
            };
            var bareDag = TacSimQuestNpcGraphModel.BuildQuestDagLayout("tacsim.quests.survey_work", new[] { q1, barePrereq }, catalog);
            Assert.IsTrue(bareDag.Warnings.Exists(w => w.Contains("pack_id/entry_id")));

            // Cycle detection marks all cycle members
            var qa = new StudioQuestModel { EntryId = "quest.a", PrerequisiteKind = "completed", PrerequisiteQuest = "quest.b" };
            var qb = new StudioQuestModel { EntryId = "quest.b", PrerequisiteKind = "completed", PrerequisiteQuest = "quest.a" };
            var loop = TacSimQuestNpcGraphModel.BuildQuestDagLayout("tacsim.quests.loop", new[] { qa, qb });
            CollectionAssert.AreEqual(new[] { "quest.a", "quest.b" }, loop.Cycles);
            Assert.IsTrue(loop.Nodes.Find(n => n.Id == "quest.a").Warnings.Contains("Cycle in prerequisite chain"));
            Assert.IsTrue(loop.Nodes.Find(n => n.Id == "quest.b").Warnings.Contains("Cycle in prerequisite chain"));
        }

        [Test]
        public void NpcNetworkModel_ClustersRoomsComputesByteBudgetsAndDetectsMissingRooms()
        {
            var catalog = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""npcs"": [
                    { ""entry_id"": ""npc.oduya"", ""name"": ""Oduya"", ""code_bound"": true }
                ],
                ""stations"": [
                    { ""pack_id"": ""neighborhood.ceres_freeport"", ""rooms"": [{ ""id"": ""room.c05_registry"", ""name"": ""Registry Desk"" }] }
                ]
            }"));

            var n1 = new StudioNpcModel
            {
                EntryId = "npc.oduya",
                Name = "Oduya",
                RoomPack = "neighborhood.ceres_freeport",
                Room = "room.c05_registry",
                Persona = "Steady registrar.",
                Background = "Long service on Ceres.",
                SpeechStyle = "Crisp.",
            };
            n1.Tags.Add("corridor_trade");

            var n2 = new StudioNpcModel
            {
                EntryId = "npc.ghost",
                Name = "Ghost",
                RoomPack = "neighborhood.ceres_freeport",
                Room = "room.missing_bay",
            };
            n2.Tags.Add("corridor_trade");

            var net = TacSimQuestNpcGraphModel.BuildNpcNetworkSummary(new[] { n1, n2 }, catalog);
            Assert.AreEqual(2, net.Clusters.Count);
            Assert.AreEqual(1, net.CodeBoundCount);
            Assert.AreEqual(2, net.TotalLoreLinks);
            Assert.AreEqual(1, net.Warnings.Count);

            var budgets = TacSimQuestNpcGraphModel.ComputeNpcByteBudgets(n1);
            Assert.AreEqual(3, budgets.Count);
            Assert.IsFalse(budgets[0].Over);
        }

        [Test]
        public void ContentStudioModal_MountsQuestDagViewAndChainsNewQuest()
        {
            var go = new GameObject("TestQuestNpcModal");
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
                                    ""packs"": [
                                        {{ ""id"": ""tacsim.quests.survey_work"", ""repo_path"": ""quests/survey_work.json"", ""family"": ""quest"", ""kind"": ""campaign_seed"", ""version"": 1, ""entry_count"": 1 }}
                                    ]
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                modal.SelectTab(ContentStudioTab.Quests);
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
                                ""id"": ""tacsim.quests.survey_work"",
                                ""repo_path"": ""quests/survey_work.json"",
                                ""latched_version"": 1,
                                ""retired"": false,
                                ""content"": {{
                                    ""manifest"": {{ ""id"": ""tacsim.quests.survey_work"", ""version"": 1, ""requires"": [] }},
                                    ""entries"": {{
                                        ""quest.first_core"": {{
                                            ""kind"": ""quest"",
                                            ""def"": {{
                                                ""npc"": ""npc.oduya"",
                                                ""npc_pack"": ""neighborhood.ceres_freeport"",
                                                ""title"": ""First Core"",
                                                ""prerequisite"": {{ ""open"": {{}} }},
                                                ""checkpoints"": [{{ ""id"": ""step_1"", ""title"": ""Scan"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"" }}]
                                            }}
                                        }}
                                    }}
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.IsNotNull(modal.QuestNpcView);
                Assert.IsTrue(modal.QuestNpcView.Root.activeSelf);
                Assert.AreEqual(1, modal.QuestNpcView.ActiveTileCount);

                // Chain a new quest directly from the DAG view (slot 1)
                modal.QuestNpcView.TriggerQuickAction(1);
                Assert.AreEqual(2, TacSimContentStudioModel.ExtractQuestModels(modal.ActiveDocument).Count);
                Assert.AreEqual(1, modal.Workspace.Count);

                // Switching to Form View reveals structured inspector
                modal.SetQuestNpcGraphVisible(false);
                Assert.IsFalse(modal.QuestNpcView.Root.activeSelf);
            }

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void QuestNpcLifecycle_CollisionFreeIdsDuplicateSafeRemoveAndCheckpointReorderMatchWebParity()
        {
            var go = new GameObject("TestQuestNpcLifecycle");
            try
            {
                JsonNode latest = null;
                var view = new TacSimQuestNpcView(go.transform, null, (d, _) => latest = d, _ => { }, () => { });

                var cat = ContentStudioCatalog.Empty();
                cat.Npcs.Add(new StudioNpcCatalogEntry { EntryId = "npc.oduya", Name = "Oduya", CodeBound = true });

                // 1. Quest checkpoint reorder, duplicate, and unlatched remove
                var qDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.quests.draft"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""quest.alpha"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.oduya"",
                                ""title"": ""Alpha"",
                                ""checkpoints"": [
                                    { ""id"": ""step_1"", ""title"": ""One"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05"" },
                                    { ""id"": ""step_2"", ""title"": ""Two"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05"" }
                                ]
                            }
                        }
                    }
                }");
                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.draft", qDoc, "quest.alpha", cat);
                Assert.IsTrue(view.TriggerMoveCheckpoint(1, -1));
                Assert.AreEqual("step_2", latest["entries"]["quest.alpha"]["def"]["checkpoints"][0].Str("id"));

                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.draft", latest, "quest.alpha", cat);
                Assert.IsTrue(view.TriggerDuplicateSelected());
                Assert.IsTrue(latest["entries"].ContainsKey("quest.alpha_copy"));

                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.draft", latest, "quest.alpha_copy", cat);
                Assert.IsTrue(view.TriggerRemoveSelected());
                Assert.IsFalse(latest["entries"].ContainsKey("quest.alpha_copy"));

                // Collision-free checkpoint ID after removing step_1 (only step_2 exists -> next must be step_3 or step_1 without colliding with step_2)
                var cps = new System.Collections.Generic.List<StudioQuestCheckpoint>
                {
                    new StudioQuestCheckpoint { Id = "step_2" },
                };
                Assert.AreNotEqual("step_2", TacSimContentStudioModel.NextUniqueCheckpointId(cps));

                // 2. NPC duplicate + companion cleanup + code-bound deletion refusal
                var npcDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.crew.draft"", ""version"": 1, ""requires"": [] },
                    ""entries"": {
                        ""npc.oduya"": { ""kind"": ""npc"", ""def"": { ""name"": ""Oduya"", ""room"": ""room.c05"", ""room_pack"": ""neighborhood.ceres_freeport"", ""profile"": {} } },
                        ""npc.kessler"": { ""kind"": ""npc"", ""def"": { ""name"": ""Kessler"", ""room"": ""room.c10"", ""room_pack"": ""neighborhood.ceres_freeport"", ""profile"": {} } },
                        ""crew_for_hire.kessler"": { ""kind"": ""crew_for_hire"", ""def"": { ""npc"": ""npc.kessler"", ""port"": ""ceres_port"", ""duties"": [""recovery""] } }
                    }
                }");
                view.Refresh(ContentStudioTab.Npcs, "tacsim.crew.draft", npcDoc, "npc.oduya", cat);
                Assert.IsFalse(view.TriggerRemoveSelected(), "Code-bound NPC must not be removable");

                view.Refresh(ContentStudioTab.Npcs, "tacsim.crew.draft", npcDoc, "npc.kessler", cat);
                Assert.IsTrue(view.TriggerDuplicateSelected());
                Assert.IsTrue(latest["entries"].ContainsKey("npc.kessler_copy"));
                Assert.IsTrue(latest["entries"].ContainsKey("crew_for_hire.kessler_copy"));

                view.Refresh(ContentStudioTab.Npcs, "tacsim.crew.draft", latest, "npc.kessler", cat);
                Assert.IsTrue(view.TriggerRemoveSelected());
                Assert.IsFalse(latest["entries"].ContainsKey("npc.kessler"));
                Assert.IsFalse(latest["entries"].ContainsKey("crew_for_hire.kessler"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void QuestNpcView_AuditsGiverWorkloadAndRebalancesExcessQuestsIdempotently()
        {
            var go = new GameObject("TestGiverWorkloadView");
            try
            {
                JsonNode committed = null;
                var view = new TacSimQuestNpcView(go.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var cat = ContentStudioCatalog.Empty();
                var n1 = new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres", EntryId = "npc.oduya", Name = "Oduya", RoomPack = "neighborhood.ceres_freeport" };
                n1.Interfaces.Add("quest");
                var n2 = new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres", EntryId = "npc.akintola", Name = "Akintola", RoomPack = "neighborhood.ceres_freeport" };
                n2.Interfaces.Add("quest");
                cat.Npcs.Add(n1);
                cat.Npcs.Add(n2);

                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.quests.heavy"", ""version"": 1 },
                    ""entries"": {
                        ""quest.a"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""title"": ""A"", ""checkpoints"": [] } },
                        ""quest.b"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""title"": ""B"", ""checkpoints"": [] } },
                        ""quest.c"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""title"": ""C"", ""checkpoints"": [] } },
                        ""quest.d"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""title"": ""D"", ""checkpoints"": [] } }
                    }
                }");

                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.heavy", doc, "quest.a", cat);
                Assert.IsNotNull(view.LastGiverWorkloadReport);
                Assert.IsFalse(view.LastGiverWorkloadReport.Balanced);
                Assert.AreEqual(1, view.LastGiverWorkloadReport.RebalanceableCount);

                var reb = view.TriggerRebalanceQuestGivers(3);
                Assert.IsNotNull(reb);
                Assert.IsTrue(reb.Changed);
                Assert.AreEqual(1, reb.ReassignedCount);
                Assert.AreEqual("npc.akintola", reb.Moves[0].ToNpcId);
                Assert.IsNotNull(committed);
                Assert.IsTrue(reb.AfterReport.Balanced);
                Assert.IsFalse(TacSimQuestNpcGraphModel.RebalanceGiverWorkload(committed, cat, 3).Changed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ChangeRole_NamesTheContractItRemovesAndAsksFirst()
        {
            var go = new GameObject("TestChangeRole");
            try
            {
                JsonNode doc = TacSimStationTestGround.Shipped("crew/ceres.json");
                string message = string.Empty;
                int commits = 0;
                const string ilya = "npc.ilya_mendes";
                TacSimQuestNpcView view = null;
                void Show() => view.Refresh(ContentStudioTab.Npcs, "tacsim.crew.ceres", doc, ilya, ContentStudioCatalog.Empty());
                view = new TacSimQuestNpcView(go.transform, null, (d, m) => { doc = d; message = m; commits++; Show(); }, _ => { }, () => { });
                string Role() => TacSimContentStudioModel.ExtractNpcModels(doc).Find(n => n.EntryId == ilya).Role;
                string offer = null;
                foreach (var kv in doc["entries"].AsObject())
                    if (kv.Value.Str("kind", "") == "crew_offer" && kv.Value["def"].Str("npc", "") == ilya) offer = kv.Key;
                Show();
                Assert.AreEqual("crew", Role());

                // The first press on the action only opens the picker, and the first press on a role only asks.
                view.TriggerQuickAction(2);
                view.TriggerQuickAction(3);
                Assert.AreEqual(0, commits);
                StringAssert.Contains(offer, view.DetailText);
                Show();
                StringAssert.Contains(offer, view.DetailText);

                // Keep crew closes the picker, and the question with it.
                view.TriggerQuickAction(2);
                view.TriggerQuickAction(2);
                view.TriggerQuickAction(3);
                Assert.AreEqual(0, commits);
                view.TriggerQuickAction(3);
                Assert.AreEqual(1, commits);
                Assert.AreEqual("passenger", Role());
                StringAssert.Contains($"Removed {offer}", message);

                // Back to crew: the passenger contract is named in its turn, and a crew offer is written.
                view.TriggerQuickAction(2);
                view.TriggerQuickAction(2);
                StringAssert.Contains("passenger.ilya_mendes", view.DetailText);
                view.TriggerQuickAction(2);
                Assert.AreEqual("crew", Role());

                view.TriggerQuickAction(2);
                view.TriggerQuickAction(1);
                view.TriggerQuickAction(1);
                Assert.AreEqual("station", Role());
                int before = commits;
                view.TriggerQuickAction(2);
                view.TriggerQuickAction(2);
                Assert.AreEqual(before + 1, commits, "Nothing is lost, so one press is enough.");
                Assert.AreEqual("crew", Role());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
