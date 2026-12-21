using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimQuestIntegrityTests
    {
        [Test]
        public void AuditPack_FlagsBrokenRoomUnknownCommodityAndSingleBranchChoiceGroup()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry Desk" });
            cat.Stations.Add(st);
            cat.Goods.Add(new StudioGoodEntry { Id = "metals", Label = "Metals", ReferenceMajor = 200 });
            var npc = new StudioNpcCatalogEntry { EntryId = "npc.oduya", Name = "Oduya" };
            npc.Interfaces.Add("quest");
            cat.Npcs.Add(npc);

            var q = new StudioQuestModel
            {
                EntryId = "quest.run_1",
                Npc = "npc.oduya",
                Title = "Run",
                ChoiceGroup = "grp_solo",
                ChoicePath = "a",
            };
            q.Checkpoints.Add(new StudioQuestCheckpoint
            {
                Id = "step_1",
                RoomPack = "neighborhood.ceres_freeport",
                RoomEntry = "room.deleted",
                Objective = new StudioQuestObjective { Kind = "trade", Commodity = "unobtanium", Quantity = 1 },
            });

            var rep = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { q }, cat);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "BROKEN_CHECKPOINT_ROOM"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "UNKNOWN_TRADE_COMMODITY"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "SINGLE_BRANCH_CHOICE_GROUP"));
            Assert.Less(rep.PackScore, 100);
        }

        [Test]
        public void QuestModel_RoundTripsGuidedMetadataAndShippedObjectives_AndHealsIntegrity()
        {
            const string GuidedJson = @"{
              ""manifest"": { ""id"": ""tacsim.quests.guided_onboarding"", ""version"": 3, ""kind"": ""campaign_seed"", ""requires"": [] },
              ""entries"": {
                ""quest.guide_full"": {
                  ""kind"": ""quest"",
                  ""def"": {
                    ""npc"": ""npc.oduya"",
                    ""npc_pack"": ""neighborhood.ceres_freeport"",
                    ""turn_in_npc"": ""npc.achterberg"",
                    ""turn_in_npc_pack"": ""neighborhood.stickney_yards"",
                    ""turn_in_destination"": ""stickney"",
                    ""prerequisite"": ""open"",
                    ""category"": ""guided"",
                    ""allow_restart"": true,
                    ""reward_summary"": ""Guided Step +10 trust"",
                    ""title"": ""Guided Full Loop"",
                    ""destination"": ""ceres"",
                    ""introduction"": ""Try market, refit, and mining."",
                    ""completion"": ""Done."",
                    ""checkpoints"": [
                      {
                        ""id"": ""buy_fuel"", ""title"": ""Buy fuel"",
                        ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c07_exchange"",
                        ""instructions"": ""Buy propellant."",
                        ""objective"": { ""kind"": ""market_purchase"", ""market"": ""ceres"", ""commodity"": ""propellant"", ""quantity"": 70 }
                      },
                      {
                        ""id"": ""refit_ship"", ""title"": ""Refit"",
                        ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c14_dockmaster"",
                        ""instructions"": ""Refit to Dray-P."",
                        ""objective"": { ""kind"": ""ship_refit"", ""unit"": ""tacsim.unit.dray_p"" }
                      },
                      {
                        ""id"": ""mine_ore"", ""title"": ""Mine"",
                        ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c01_berth_gallery"",
                        ""instructions"": ""Mine carbon ore."",
                        ""objective"": { ""kind"": ""surface_mine"", ""commodity"": ""carbon_ore"", ""quantity"": 10 }
                      }
                    ]
                  }
                }
              }
            }";

            var doc = JsonNode.Parse(GuidedJson);
            var extracted = TacSimContentStudioModel.ExtractQuestModels(doc);
            Assert.AreEqual(1, extracted.Count);
            var q = extracted[0];
            Assert.AreEqual("guided", q.Category);
            Assert.IsTrue(q.AllowRestart);
            Assert.AreEqual("npc.achterberg", q.TurnInNpc);
            Assert.AreEqual("market_purchase", q.Checkpoints[0].Objective.Kind);
            Assert.AreEqual("ship_refit", q.Checkpoints[1].Objective.Kind);
            Assert.AreEqual("tacsim.unit.dray_p", q.Checkpoints[1].Objective.Unit);
            Assert.AreEqual("surface_mine", q.Checkpoints[2].Objective.Kind);

            var saved = TacSimContentStudioModel.ApplyQuestModelToDoc(doc, q);
            var reloaded = TacSimContentStudioModel.ExtractQuestModels(saved)[0];
            Assert.AreEqual("guided", reloaded.Category);
            Assert.AreEqual("ceres", reloaded.Checkpoints[0].Objective.Market);
            Assert.AreEqual("tacsim.unit.dray_p", reloaded.Checkpoints[1].Objective.Unit);

            // Integrity audit & 1-click heal
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            var rm = new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry Desk" };
            rm.Details.Add("hull registry board");
            st.Rooms.Add(rm);
            cat.Stations.Add(st);

            var broken = new StudioQuestModel
            {
                EntryId = "quest.self_cycle",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.sample/quest.self_cycle",
                TurnInDestination = "stickney",
                Title = "Broken",
                Completion = new string('x', 520),
            };
            broken.Checkpoints.Add(new StudioQuestCheckpoint { Id = "dup", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.missing", Detail = "", Instructions = new string('a', 700), Objective = new StudioQuestObjective { Kind = "observation" } });
            broken.Checkpoints.Add(new StudioQuestCheckpoint { Id = "dup", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.c05_registry", Instructions = "Mine.", Objective = new StudioQuestObjective { Kind = "surface_mine", Commodity = "carbon_ore", Quantity = 0 } });

            var audit = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { broken }, cat);
            Assert.IsFalse(audit.Findings.Exists(f => f.Code == "INSTRUCTIONS_TOO_LONG"));
            Assert.IsTrue(audit.Findings.Exists(f => f.Code == "COMPLETION_TOO_LONG"));
            Assert.IsTrue(audit.Findings.Exists(f => f.Code == "SELF_PREREQUISITE_CYCLE"));
            Assert.IsTrue(audit.Findings.Exists(f => f.Code == "ORPHAN_TURN_IN_DEST"));
            Assert.IsTrue(audit.Findings.Exists(f => f.Code == "DUPLICATE_CHECKPOINT_ID"));
            Assert.IsTrue(audit.Findings.Exists(f => f.Code == "EMPTY_OBSERVATION_DETAIL"));

            int fixedCount = TacSimQuestIntegrityModel.RepairQuestIntegrity(broken, cat);
            Assert.GreaterOrEqual(fixedCount, 6);
            Assert.AreEqual("open", broken.PrerequisiteKind);
            Assert.AreEqual("room.c05_registry", broken.Checkpoints[0].RoomEntry);
            Assert.AreEqual("hull registry board", broken.Checkpoints[0].Detail);
            Assert.AreEqual("dup_2", broken.Checkpoints[1].Id);
            Assert.AreEqual(1, broken.Checkpoints[1].Objective.Quantity);
        }

        [Test]
        public void NpcDialogueSim_AttachesSharedLorePoolsAndHonorsExtraTierBudget()
        {
            var npc = new StudioNpcModel
            {
                EntryId = "npc.akintola",
                Name = "Dov Akintola",
                Tier = "extra",
                RoomPack = "neighborhood.ceres_freeport",
                Room = "room.c08_chandlery",
            };
            npc.Tags.Add("port_ceres");

            var pool = new StudioLorePoolModel { EntryId = "lore.port_ceres", Tag = "port_ceres" };
            pool.Entries.Add(new StudioLoreFact { Subject = "Occator water", Fact = "Extraction and electrolysis at Occator crater supplies Phobos." });

            var preview = TacSimNpcDialogueSimModel.AssemblePromptPreview(npc, new[] { pool });
            Assert.AreEqual(450, preview.TierTokenCap);
            Assert.AreEqual(1, preview.AttachedLoreCount);
            Assert.IsTrue(preview.AssembledPrompt.Contains("[#port_ceres]"));

            var probe = TacSimNpcDialogueSimModel.ProbeDialogue(npc, "Where does Occator electrolysis happen?", new[] { pool });
            Assert.AreEqual("lore_recall", probe.Verdict);
        }

        [Test]
        public void AuditPack_FlagsMultiHopCyclesMissingIntraPackPrereqsChoicePaidPassageAndInvalidSurveyMode_AndHeals()
        {
            var qA = new StudioQuestModel
            {
                EntryId = "quest.alpha",
                Title = "Alpha",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.chain/quest.beta",
            };
            qA.Checkpoints.Add(new StudioQuestCheckpoint
            {
                Id = "s1",
                RoomPack = "neighborhood.ceres_freeport",
                RoomEntry = "room.c05_registry",
                Instructions = "Survey.",
                Objective = new StudioQuestObjective { Kind = "survey", Mode = "bogus" },
            });

            var qB = new StudioQuestModel
            {
                EntryId = "quest.beta",
                Title = "Beta",
                Npc = "npc.oduya",
                ChoiceGroup = "grp_bad",
                ChoicePath = "a",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.chain/quest.alpha",
            };
            qB.Checkpoints.Add(new StudioQuestCheckpoint
            {
                Id = "s1",
                RoomPack = "neighborhood.ceres_freeport",
                RoomEntry = "room.c05_registry",
                Instructions = "Deliver.",
                Objective = new StudioQuestObjective { Kind = "trade", Origin = "ceres", Destination = "ceres", Commodity = "metals", Quantity = 2 },
            });

            var qC = new StudioQuestModel
            {
                EntryId = "quest.gamma",
                Title = "Gamma",
                Npc = "npc.oduya",
                ChoiceGroup = "grp_bad",
                ChoicePath = "b",
                PrerequisiteKind = "paid_passage",
            };
            qC.Checkpoints.Add(new StudioQuestCheckpoint { Id = "s1", Instructions = "Step.", Objective = new StudioQuestObjective { Kind = "contact" } });

            var qMissing = new StudioQuestModel
            {
                EntryId = "quest.orphan_pre",
                Title = "Orphan",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.chain/quest.nonexistent",
            };
            qMissing.Checkpoints.Add(new StudioQuestCheckpoint { Id = "s1", Instructions = "Step.", Objective = new StudioQuestObjective { Kind = "contact" } });

            var rep = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { qA, qB, qC, qMissing }, null, "tacsim.quests.chain");
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "PREREQUISITE_CYCLE" && f.QuestId == "quest.alpha"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "PREREQUISITE_CYCLE" && f.QuestId == "quest.beta"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "MISSING_PREREQUISITE_QUEST" && f.QuestId == "quest.orphan_pre"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "CHOICE_WITH_PAID_PASSAGE" && f.QuestId == "quest.gamma"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "INVALID_SURVEY_MODE" && f.QuestId == "quest.alpha"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "SAME_ORIGIN_DEST" && f.QuestId == "quest.beta"));

            Assert.GreaterOrEqual(TacSimQuestIntegrityModel.RepairQuestIntegrity(qA, null), 1);
            Assert.AreEqual("scan", qA.Checkpoints[0].Objective.Mode);
            Assert.GreaterOrEqual(TacSimQuestIntegrityModel.RepairQuestIntegrity(qB, null), 1);
            Assert.AreEqual("stickney", qB.Checkpoints[0].Objective.Destination);
            Assert.GreaterOrEqual(TacSimQuestIntegrityModel.RepairQuestIntegrity(qC, null), 1);
            Assert.AreEqual("open", qC.PrerequisiteKind);
        }

        [Test]
        public void AuditAndRepair_AvoidCrossPackFalseCyclesNormalizePrefixedRoomsAndPreserveTrimmedSoundMode()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry Desk" });
            cat.Stations.Add(st);

            var q1 = new StudioQuestModel
            {
                EntryId = "quest.intro",
                Title = "Intro",
                Npc = "npc.oduya",
                PrerequisiteKind = "completed",
                PrerequisiteQuest = "tacsim.quests.other_pack/quest.intro",
            };
            q1.Checkpoints.Add(new StudioQuestCheckpoint
            {
                Id = "s1",
                RoomPack = "neighborhood.ceres_freeport",
                RoomEntry = "neighborhood.ceres_freeport.room.c05_registry",
                Instructions = "Sound.",
                Objective = new StudioQuestObjective { Kind = "survey", Mode = " sound " },
            });

            var rep = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { q1 }, cat, "tacsim.quests.this_pack");
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "SELF_PREREQUISITE_CYCLE"));
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "PREREQUISITE_CYCLE"));
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "BROKEN_CHECKPOINT_ROOM"));

            int fixes = TacSimQuestIntegrityModel.RepairQuestIntegrity(q1, cat, "tacsim.quests.this_pack");
            Assert.AreEqual(1, fixes);
            Assert.AreEqual("completed", q1.PrerequisiteKind);
            Assert.AreEqual("neighborhood.ceres_freeport.room.c05_registry", q1.Checkpoints[0].RoomEntry);
            Assert.AreEqual("sound", q1.Checkpoints[0].Objective.Mode);

            // GIVER_OVER_CAP populates QuestId
            var many = new List<StudioQuestModel>();
            for (int i = 0; i < TacSimContentStudioModel.MaxQuestsPerNpc + 1; i++)
            {
                var mq = new StudioQuestModel { EntryId = $"quest.cap_{i}", Title = $"Cap {i}", Npc = "npc.busy" };
                mq.Checkpoints.Add(new StudioQuestCheckpoint { Id = "s1", Instructions = "Go.", Objective = new StudioQuestObjective { Kind = "contact" } });
                many.Add(mq);
            }
            var capRep = TacSimQuestIntegrityModel.AuditPack(many, null);
            var capFinding = capRep.Findings.Find(f => f.Code == "GIVER_OVER_CAP");
            Assert.IsNotNull(capFinding);
            Assert.AreEqual("quest.cap_0", capFinding.QuestId);
        }

        [Test]
        public void QuestNpcView_CampaignReadinessAndPackHealer_WorksEndToEnd()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            var rm = new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry Desk" };
            rm.Details.Add("registry board");
            st.Rooms.Add(rm);
            cat.Stations.Add(st);
            var npc = new StudioNpcCatalogEntry { EntryId = "npc.oduya", Name = "Oduya" };
            npc.Interfaces.Add("quest");
            cat.Npcs.Add(npc);

            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.quests.view_heal"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""quest.a"": {
                        ""kind"": ""quest"",
                        ""def"": {
                            ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                            ""prerequisite"": { ""completed"": { ""quest"": ""tacsim.quests.view_heal/quest.b"" } },
                            ""title"": ""A"", ""destination"": ""ceres"", ""introduction"": ""Go."", ""completion"": ""Done."",
                            ""checkpoints"": [{ ""id"": ""s1"", ""title"": ""Obs"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.missing"", ""detail"": """", ""instructions"": ""Look."", ""objective"": { ""kind"": ""observation"" } }]
                        }
                    },
                    ""quest.b"": {
                        ""kind"": ""quest"",
                        ""def"": {
                            ""npc"": ""npc.ghost"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                            ""prerequisite"": { ""completed"": { ""quest"": ""quest.a"" } },
                            ""title"": ""B"", ""destination"": ""ceres"", ""introduction"": ""Go."", ""completion"": ""Done."",
                            ""checkpoints"": [{ ""id"": ""s1"", ""title"": ""Meet"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"", ""instructions"": ""Talk."", ""objective"": { ""kind"": ""contact"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""npc"": ""npc.oduya"" } }]
                        }
                    }
                }
            }");

            var host = new GameObject("QuestPackHealHost");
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
                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.view_heal", doc, "quest.a", cat);

                Assert.IsNotNull(view.LastQuestCampaignReadiness);
                Assert.IsTrue(view.LastQuestCampaignReadiness.NeedsHealing);
                Assert.AreEqual(2, view.LastQuestCampaignReadiness.CycleQuestIds.Count);

                var res = view.TriggerHealQuestPackIntegrity();
                Assert.IsTrue(res.Healed);
                Assert.AreEqual(1, res.CyclesBroken);
                Assert.AreEqual(1, res.PrereqsRepaired);
                Assert.AreEqual(1, res.RefsRepaired);
                Assert.AreEqual(100, res.ScoreAfter);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Healed quest pack across", committedMsg);

                view.Refresh(ContentStudioTab.Quests, "tacsim.quests.view_heal", committedDoc, "quest.a", cat);
                Assert.IsFalse(view.LastQuestCampaignReadiness.NeedsHealing);
                Assert.AreEqual(100, view.LastQuestCampaignReadiness.CampaignReadinessScore);
                Assert.AreEqual("A", view.LastQuestCampaignReadiness.CampaignReadinessGrade);
                Assert.IsNotNull(view.LastCatalogQuestCoverage);
                Assert.AreEqual(2, view.LastCatalogQuestCoverage.TotalQuests);
                StringAssert.Contains("Quest Suite Grade", view.TelemetryText);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
