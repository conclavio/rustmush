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

            // Integrity audit, and the mends with one right answer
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

            int fixedCount = TacSimQuestIntegrityModel.RepairQuestIntegrity(broken, "tacsim.quests.sample", new HashSet<string> { broken.EntryId });
            Assert.AreEqual(2, fixedCount);
            Assert.AreEqual(string.Empty, broken.TurnInDestination);
            Assert.AreEqual("dup_2", broken.Checkpoints[1].Id);
            Assert.AreEqual("completed", broken.PrerequisiteKind);
            Assert.AreEqual("room.missing", broken.Checkpoints[0].RoomEntry);
            Assert.AreEqual(520, broken.Completion.Length);
        }

        [Test]
        public void AnOrderAtTheWorks_IsWrittenBackAndChecked()
        {
            var doc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.quests.sample""},""entries"":{""quest.milling"":{""kind"":""quest"",""def"":{""npc"":""npc.akintola"",""title"":""Mill"",""prerequisite"":""open"",
                ""checkpoints"":[{""id"":""mill"",""title"":""Mill"",""room_pack"":""neighborhood.ceres_freeport"",""room_entry"":""room.c08_chandlery"",""instructions"":""Order."",
                    ""objective"":{""kind"":""works_order"",""market"":""ceres"",""recipe"":""metals"",""runs"":5}}]}}}}");
            var quest = TacSimContentStudioModel.ExtractQuestModels(doc)[0];
            CollectionAssert.Contains(TacSimContentStudioModel.ValidObjectiveKinds, quest.Checkpoints[0].Objective.Kind);
            bool Finds(string code) => TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { quest }, null, "tacsim.quests.sample").Findings.Exists(found => found.Code == code);
            Assert.IsFalse(Finds("UNKNOWN_WORKS_RECIPE") || Finds("INVALID_WORKS_RUNS"));
            quest.Checkpoints[0].Objective.Runs = 4;
            quest.Checkpoints[0].Objective.Recipe = "structural_alloys";
            var written = TacSimContentStudioModel.ApplyQuestModelToDoc(doc, quest)["entries"]["quest.milling"]["def"]["checkpoints"][0]["objective"];
            Assert.AreEqual(("works_order", "ceres", "structural_alloys", 4), (written.Str("kind"), written.Str("market"), written.Str("recipe"), written.Int("runs")));
            quest.Checkpoints[0].Objective.Recipe = "no_such_recipe";
            quest.Checkpoints[0].Objective.Runs = 0;
            Assert.IsTrue(Finds("UNKNOWN_WORKS_RECIPE") && Finds("INVALID_WORKS_RUNS"));
        }

        /// <summary>The editor has no form for these kinds. It shows them, checks the quests that they name, and never writes over them.</summary>
        [TestCase(@"{""any_of"":{""quests"":[""tacsim.quests.sample/quest.first"",""tacsim.quests.tour/quest.mining""]}}", "any_of")]
        [TestCase(@"{""not_completed"":{""quest"":""tacsim.quests.sample/quest.first""}}", "not_completed")]
        public void APrerequisiteOfAnotherKind_IsKeptAndChecked(string prerequisite, string kind)
        {
            var doc = JsonNode.Parse($@"{{""manifest"":{{""id"":""tacsim.quests.sample""}},""entries"":{{""quest.next"":{{""kind"":""quest"",""def"":{{""npc"":""npc.akintola"",""title"":""Next"",""prerequisite"":{prerequisite},""checkpoints"":[]}}}}}}}}");
            var quest = TacSimContentStudioModel.ExtractQuestModels(doc)[0];
            Assert.AreEqual(kind, quest.PrerequisiteKind);
            StringAssert.StartsWith("tacsim.quests.sample/quest.first", quest.PrerequisiteQuest);
            quest.Title = "Another title";
            JsonNode Written(StudioQuestModel model) => TacSimContentStudioModel.ApplyQuestModelToDoc(doc, model)["entries"]["quest.next"]["def"];
            Assert.AreEqual(("Another title", prerequisite), (Written(quest).Str("title"), Written(quest)["prerequisite"].ToJson()));

            var findings = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { quest }, null, "tacsim.quests.sample").Findings;
            Assert.AreEqual(1, findings.FindAll(found => found.Code == "MISSING_PREREQUISITE_QUEST").Count);
            // It opens after either of two quests, and after none of those that must not be done.
            int after = kind == "any_of" ? 2 : 0;
            var both = new List<StudioQuestModel> { quest, new StudioQuestModel { EntryId = "quest.first" } };
            Assert.AreEqual(after, TacSimContentStudioModel.BuildQuestDagEdges("tacsim.quests.sample", both).Count);
            Assert.AreEqual(after, TacSimQuestNpcGraphModel.BuildQuestDagLayout("tacsim.quests.sample", both, null).Edges.Count);
            var ready = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(both, null, "tacsim.quests.sample");
            Assert.AreEqual((1, after / 2), (ready.RootQuestCount, ready.ChainedQuestCount));

            quest.PrerequisiteKind = "open";
            Assert.AreEqual("open", Written(quest).Str("prerequisite"));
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
        public void AuditPack_FlagsMultiHopCyclesMissingIntraPackPrereqsChoicePaidPassageAndInvalidSurveyMode_AndGuessesAtNone()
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

            var ids = new HashSet<string> { qA.EntryId, qB.EntryId, qC.EntryId, qMissing.EntryId };
            foreach (var quest in new[] { qA, qB, qC, qMissing })
                Assert.AreEqual(0, TacSimQuestIntegrityModel.RepairQuestIntegrity(quest, "tacsim.quests.chain", ids));
        }

        [Test]
        public void AuditAndRepair_AvoidCrossPackFalseCyclesAndLeavePrefixedRoomsAlone()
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
                Objective = new StudioQuestObjective { Kind = "survey", Mode = "sound" },
            });

            var rep = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { q1 }, cat, "tacsim.quests.this_pack");
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "SELF_PREREQUISITE_CYCLE"));
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "PREREQUISITE_CYCLE"));
            Assert.IsFalse(rep.Findings.Exists(f => f.Code == "BROKEN_CHECKPOINT_ROOM"));

            int fixes = TacSimQuestIntegrityModel.RepairQuestIntegrity(q1, "tacsim.quests.this_pack", new HashSet<string> { "quest.intro" });
            Assert.AreEqual(0, fixes);
            Assert.AreEqual("completed", q1.PrerequisiteKind);
            Assert.AreEqual("neighborhood.ceres_freeport.room.c05_registry", q1.Checkpoints[0].RoomEntry);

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
        public void AGiverWithoutAPack_IsReadAsOneOfTheQuestsOwnPack()
        {
            var doc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.quests.own"" }, ""entries"": { ""quest.a"": { ""kind"": ""quest"", ""def"": { ""npc"": ""npc.x"", ""title"": ""A"", ""checkpoints"": [] } } } }");
            var quest = TacSimContentStudioModel.ExtractQuestModels(doc)[0];
            Assert.AreEqual("tacsim.quests.own", quest.NpcPack);
            Assert.IsFalse(TacSimContentStudioModel.ApplyQuestModelToDoc(doc, quest)["entries"]["quest.a"]["def"].ContainsKey("npc_pack"));
        }

        [Test]
        public void QuestPackHeal_AddsThePackIdToABarePrerequisiteAndGuessesAtNothing()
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

            const string packId = "tacsim.quests.view_heal";
            Assert.IsTrue(TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(TacSimContentStudioModel.ExtractQuestModels(doc), cat, packId).NeedsHealing);
            var next = TacSimQuestIntegrityModel.HealPackIntegrity(doc, cat, packId, out var res);
            Assert.IsTrue(res.Healed);
            Assert.AreEqual(1, res.QuestsTouched);
            Assert.AreEqual(1, res.TotalFixes);

            // Only the bare prerequisite changes. The loop, the lost giver and the lost room are the author's to mend.
            // The write puts the fields of an entry in its own order, so the two are compared through it.
            var expected = doc.Clone();
            expected["entries"]["quest.b"]["def"]["prerequisite"]["completed"]["quest"] = JsonNode.FromString("tacsim.quests.view_heal/quest.a");
            foreach (string questId in new[] { "quest.a", "quest.b" })
                foreach (var field in expected["entries"][questId]["def"].AsObject())
                    Assert.AreEqual(field.Value.ToJson(), next["entries"][questId]["def"][field.Key].ToJson(), questId + "." + field.Key);
            Assert.AreEqual(expected["manifest"].ToJson(), next["manifest"].ToJson());
            Assert.IsFalse(TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(TacSimContentStudioModel.ExtractQuestModels(next), cat, packId).NeedsHealing);
            TacSimQuestIntegrityModel.HealPackIntegrity(next, cat, packId, out var second);
            Assert.IsFalse(second.Healed);
        }

        // B-193: a room detail that is written with a space, as the game reads it.
        [Test]
        public void AuditQuest_FindsARoomDetailWrittenWithASpace()
        {
            Assert.AreEqual("hull_registry_board", TacSimQuestIntegrityModel.FoldDetailKeyword("  Hull   Registry Board "));
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            var rm = new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry" };
            rm.Details.Add("hull_registry_board");
            st.Rooms.Add(rm);
            cat.Stations.Add(st);
            bool Missing(string detail) => TacSimQuestIntegrityModel.AuditPack(TacSimContentStudioModel.ExtractQuestModels(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.quests.detail"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": { ""quest.a"": { ""kind"": ""quest"", ""def"": {
                    ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""prerequisite"": ""open"",
                    ""title"": ""A"", ""destination"": ""ceres"", ""introduction"": ""Go."", ""completion"": ""Done."",
                    ""checkpoints"": [{ ""id"": ""s1"", ""title"": ""Obs"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"", ""detail"": ""DETAIL"", ""instructions"": ""Look."", ""objective"": { ""kind"": ""observation"" } }]
                } } }
            }".Replace("DETAIL", detail))), cat).Findings.Exists(f => f.Code == "MISSING_OBSERVATION_DETAIL");
            Assert.IsFalse(Missing("Hull registry board"));
            Assert.IsTrue(Missing("cargo scale"));
        }
    }
}
