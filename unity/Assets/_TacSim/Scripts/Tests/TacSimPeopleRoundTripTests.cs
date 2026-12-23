using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The people and quest editors change the edited field and nothing else.</summary>
    [TestFixture]
    public sealed class TacSimPeopleRoundTripTests
    {
        private const string Freeport = "neighborhood.ceres_freeport";

        private static Dictionary<string, JsonNode> ShippedPacks()
        {
            var packs = new Dictionary<string, JsonNode>();
            foreach (string dir in new[] { "cast", "crew", "passengers", "quests" })
            {
                foreach (string file in Directory.GetFiles(Path.Combine(TacSimStationTestGround.ContentDir(), dir), "*.json"))
                {
                    string name = dir + "/" + Path.GetFileName(file);
                    packs.Add(name, TacSimStationTestGround.Shipped(name));
                }
            }
            Assert.Greater(packs.Count, 14);
            return packs;
        }

        /// <summary>Each entry of `doc` written back as the editor reads it, after the edits.</summary>
        private static JsonNode WriteBack(JsonNode doc, Action<StudioNpcModel> editNpc = null, Action<StudioQuestModel> editQuest = null)
        {
            foreach (var npc in TacSimContentStudioModel.ExtractNpcModels(doc))
            {
                editNpc?.Invoke(npc);
                doc = TacSimContentStudioModel.ApplyNpcModelToDoc(doc, npc);
            }
            foreach (var quest in TacSimContentStudioModel.ExtractQuestModels(doc))
            {
                editQuest?.Invoke(quest);
                doc = TacSimContentStudioModel.ApplyQuestModelToDoc(doc, quest);
            }
            return doc;
        }

        private static JsonNode PersonDoc(string slug, string termsKind, string terms) => JsonNode.Parse($@"{{
            ""manifest"":{{""id"":""tacsim.people.test"",""version"":1,""requires"":[]}},
            ""entries"":{{
                ""npc.{slug}"":{{""kind"":""npc"",""def"":{{""name"":""One"",""room"":""room.c10_slack_line"",""room_pack"":""{Freeport}"",""tier"":""minor"",""profile"":{{}}}}}},
                ""{termsKind}.{slug}"":{{""kind"":""{(termsKind == "crew" ? "crew_offer" : termsKind)}"",""def"":{{""npc"":""npc.{slug}"",{terms}}}}}
            }}}}");

        private static StudioNpcModel Person(JsonNode doc) => TacSimContentStudioModel.ExtractNpcModels(doc)[0];

        [Test]
        public void ShippedPacks_ComeBackUnchangedWhenNothingWasEdited()
        {
            foreach (var pack in ShippedPacks())
                Assert.AreEqual(pack.Value.ToPrettyJson(), WriteBack(pack.Value).ToPrettyJson(), pack.Key);
        }

        [Test]
        public void ShippedPacks_KeepEveryFieldThatTheEditorDoesNotKnow()
        {
            foreach (var pack in ShippedPacks())
            {
                foreach (var kv in pack.Value["entries"].AsObject())
                {
                    var def = kv.Value["def"];
                    def["later_field"] = JsonNode.Parse(@"{""kept"":[1,2]}");
                    if (def["profile"].IsObject) def["profile"]["later_field"] = JsonNode.FromString("kept");
                    foreach (string list in new[] { "checkpoints", "lore" })
                        for (int i = 0; i < def[list].Count; i++) def[list][i]["later_field"] = JsonNode.FromString("kept");
                }
                var expected = pack.Value.Clone();
                foreach (var kv in expected["entries"].AsObject())
                {
                    var def = kv.Value["def"];
                    if (kv.Value.Str("kind") == "npc") def["name"] = JsonNode.FromString("Edited");
                    if (kv.Value.Str("kind") != "quest") continue;
                    def["title"] = JsonNode.FromString("Edited");
                    def["checkpoints"][0]["title"] = JsonNode.FromString("Edited step");
                }
                var edited = WriteBack(pack.Value, npc => npc.Name = "Edited", quest =>
                {
                    quest.Title = "Edited";
                    quest.Checkpoints[0].Title = "Edited step";
                });
                Assert.AreEqual(expected.ToPrettyJson(), edited.ToPrettyJson(), pack.Key);
            }
        }

        [Test]
        public void ACopyKeepsTheFieldsThatTheEditorDoesNotKnow()
        {
            var cast = TacSimStationTestGround.Shipped("cast/ceres_freeport.json");
            var npc = Person(cast);
            cast["entries"][npc.EntryId]["def"]["later_field"] = JsonNode.FromString("kept");
            var copied = TacSimContentStudioModel.DuplicateNpcInDoc(cast, npc, out string npcCopy);
            Assert.AreNotEqual(npc.EntryId, npcCopy);
            Assert.AreEqual("kept", copied["entries"][npcCopy]["def"].Str("later_field"));

            var quests = TacSimStationTestGround.Shipped("quests/guided_onboarding.json");
            foreach (var quest in TacSimContentStudioModel.ExtractQuestModels(quests))
            {
                var doc = TacSimContentStudioModel.DuplicateQuestInDoc(quests, quest, out string questCopy);
                Assert.AreEqual(
                    quests["entries"][quest.EntryId]["def"]["checkpoints"].ToPrettyJson(),
                    doc["entries"][questCopy]["def"]["checkpoints"].ToPrettyJson());
            }
        }

        [Test]
        public void EditedFare_ReachesTheThreeFieldsThatTheServerReads()
        {
            var doc = PersonDoc("rider", "passenger", @"""origin"":""ceres"",""destination"":""stickney"",""opening_fare_minor"":30000,""max_fare_minor"":50000,""funding_minor"":50000");
            string Save(JsonNode from, Action<StudioPassengerTerms> edit)
            {
                var npc = Person(from);
                edit(npc.PassengerTerms);
                var def = TacSimContentStudioModel.ApplyNpcModelToDoc(from, npc)["entries"]["passenger.rider"]["def"];
                Assert.AreEqual(6, def.AsObject().Count, def.ToJson());
                return $"{def.Long("opening_fare_minor", 0)} {def.Long("max_fare_minor", 0)} {def.Long("funding_minor", 0)}";
            }
            Assert.AreEqual("40000 50000 50000", Save(doc, t => t.OpeningFareMinor = 40000));
            Assert.AreEqual("30000 60000 60000", Save(doc, t => t.MaxFareMinor = 60000));
            Assert.AreEqual("70000 70000 70000", Save(doc, t => t.OpeningFareMinor = 70000));

            // One fare and a deadline is the old format of the studio, which the server refuses.
            var old = PersonDoc("rider", "passenger", @"""origin"":""ceres"",""destination"":""stickney"",""fare_minor"":35000,""deadline_days"":14");
            Assert.AreEqual("35000 35000 35000", Save(old, _ => { }));
        }

        [Test]
        public void CrewDuties_StayWhenAnotherFieldIsEdited()
        {
            const string terms = @"""terms"":{""schema"":1,""port"":""ceres"",""mission_scope"":""subordinate_operator"",""duties"":[""technician"",""later_duty""]}";
            var doc = PersonDoc("tech", "crew", terms);
            var npc = Person(doc);
            CollectionAssert.AreEqual(new[] { "technician", "later_duty" }, npc.CrewTerms.Duties);
            CollectionAssert.Contains(TacSimContentStudioModel.ValidCrewDuties, "technician");
            npc.Name = "Edited";
            var saved = TacSimContentStudioModel.ApplyNpcModelToDoc(doc, npc);
            Assert.AreEqual(doc["entries"]["crew.tech"].ToPrettyJson(), saved["entries"]["crew.tech"].ToPrettyJson());

            // An offer without a duty is the author's to mend: no duty is made up for it.
            var none = PersonDoc("tech", "crew", @"""terms"":{""schema"":1,""port"":""ceres"",""mission_scope"":""subordinate_operator"",""duties"":[]}");
            Assert.AreEqual(none["entries"].ToPrettyJson(), WriteBack(none)["entries"].ToPrettyJson());
        }

        [Test]
        public void QuestWithoutGiverPackOrPrerequisite_IsReadAsTheServerReadsIt()
        {
            var doc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.quests.own"",""version"":2,""requires"":[]},""entries"":{""quest.own"":{""kind"":""quest"",""def"":{
                ""npc"":""npc.own"",""title"":""Own"",""destination"":""stickney"",""introduction"":""a"",""completion"":""b"",""checkpoints"":[]}}}}");
            StudioQuestModel Quest() => TacSimContentStudioModel.ExtractQuestModels(doc)[0];
            Assert.AreEqual("tacsim.quests.own", Quest().NpcPack);
            Assert.AreEqual("paid_passage", Quest().PrerequisiteKind);

            var edited = Quest();
            edited.Title = "Edited";
            var expected = doc.Clone();
            expected["entries"]["quest.own"]["def"]["title"] = JsonNode.FromString("Edited");
            Assert.AreEqual(expected.ToPrettyJson(), TacSimContentStudioModel.ApplyQuestModelToDoc(doc, edited).ToPrettyJson());

            var opened = Quest();
            opened.PrerequisiteKind = "open";
            Assert.AreEqual("open", TacSimContentStudioModel.ApplyQuestModelToDoc(doc, opened)["entries"]["quest.own"]["def"].Str("prerequisite"));
        }

        [Test]
        public void QuestGiver_FromTheCatalogBringsTheirPack()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Npcs.Add(new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres_freeport", EntryId = "npc.oduya", RoomPack = Freeport });
            catalog.Npcs.Add(new StudioNpcCatalogEntry { PackId = "tacsim.quests.own", EntryId = "npc.own", RoomPack = Freeport });
            Assert.AreEqual(Freeport, TacSimContentStudioModel.QuestPackOfNpc(catalog, "npc.oduya", "old"));
            Assert.AreEqual("tacsim.quests.own", TacSimContentStudioModel.QuestPackOfNpc(catalog, "npc.own", "old"));
            Assert.AreEqual("old", TacSimContentStudioModel.QuestPackOfNpc(catalog, "npc.unlisted", "old"));
        }

        private static StudioNpcCatalogEntry Traveler(string packId, string entryId, string origin, string destination) => new StudioNpcCatalogEntry
        {
            PackId = packId, EntryId = entryId, Name = entryId, RoomPack = "neighborhood.stickney_yards", Room = "room.p06_canteen",
            Role = "passenger", Origin = origin, Destination = destination,
        };

        [Test]
        public void PassengerCharter_NeedsATravelerWhoseRouteTheCatalogGives()
        {
            const string pack = "tacsim.quests.test";
            var doc = JsonNode.Parse($@"{{""manifest"":{{""id"":""{pack}"",""version"":1,""requires"":[]}},""entries"":{{}}}}");
            var catalog = ContentStudioCatalog.Empty();
            // One without a route, and one of the quest's own pack: the server takes a traveler only from a dependency.
            catalog.Npcs.Add(Traveler("tacsim.passengers.ceres", "npc.nadia", "", ""));
            catalog.Npcs.Add(Traveler(pack, "npc.own", "ceres", "stickney"));
            StringAssert.Contains("no traveler", TacSimContentStudioModel.QuestTemplateProblem("passenger_charter", pack, catalog));
            Assert.IsNull(TacSimContentStudioModel.QuestTemplateProblem("station_inspection", pack, catalog));
            var same = TacSimContentStudioModel.CreateQuestFromTemplate(doc, "passenger_charter", pack, catalog, out var none, null);
            Assert.IsNull(none);
            Assert.AreEqual(doc.ToJson(), same.ToJson());

            catalog.Npcs.Add(Traveler("tacsim.passengers.stickney", "npc.leila", "stickney", "ceres"));
            var made = TacSimContentStudioModel.CreateQuestFromTemplate(doc, "passenger_charter", pack, catalog, out var quest, null);
            Assert.AreEqual("room.p06_canteen", quest.Checkpoints[0].RoomEntry);
            Assert.AreEqual("npc.leila", quest.Checkpoints[0].Objective.Npc);
            var passage = quest.Checkpoints[1].Objective;
            Assert.AreEqual("paid_passage npc.leila tacsim.passengers.stickney stickney ceres",
                $"{passage.Kind} {passage.Npc} {passage.NpcPack} {passage.Origin} {passage.Destination}");
            StringAssert.Contains("tacsim.passengers.stickney", made["manifest"]["requires"].ToJson());
        }

        [Test]
        public void AutoWire_GivesAPaidPassageATravelerAndTheirRoute()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Npcs.Add(new StudioNpcCatalogEntry { PackId = "tacsim.cast.ceres_freeport", EntryId = "npc.akintola", RoomPack = Freeport, Room = "room.c05_registry", Role = "station" });
            catalog.Npcs.Add(Traveler("tacsim.passengers.stickney", "npc.leila", "stickney", "ceres"));
            catalog.Npcs.Add(Traveler("tacsim.passengers.ceres", "npc.nadia", "", ""));
            string Wire(string npc)
            {
                var quest = new StudioQuestModel { EntryId = "quest.a", Npc = "npc.akintola", NpcPack = Freeport };
                var goal = new StudioQuestObjective { Kind = "paid_passage", Npc = npc, NpcPack = "old", Origin = "ceres", Destination = "stickney" };
                quest.Checkpoints.Add(new StudioQuestCheckpoint { Id = "step_1", RoomPack = Freeport, RoomEntry = "room.c05_registry", Objective = goal });
                TacSimContentStudioModel.AutoWireQuestCheckpoints(quest, catalog);
                return $"{goal.Npc} {goal.NpcPack} {goal.Origin} {goal.Destination}";
            }
            Assert.AreEqual("npc.leila tacsim.passengers.stickney stickney ceres", Wire("npc.akintola"));
            Assert.AreEqual("npc.leila tacsim.passengers.stickney stickney ceres", Wire("npc.leila"));
            // The catalog does not give this route, so the author's own text stays.
            Assert.AreEqual("npc.nadia old ceres stickney", Wire("npc.nadia"));
        }

        /// <summary>B-193: the catalog lists the names of a running station as the game folds them.</summary>
        [Test]
        public void AutoWire_LeavesAFilledInDetailAsTheAuthorWroteIt()
        {
            var catalog = ContentStudioCatalog.Empty();
            var hall = new StudioRoomEntry { Id = "room.c07_exchange", Name = "Exchange Hall" };
            hall.Details.AddRange(new[] { "price_board", "sample_tap" });
            var station = new StudioStationEntry { PackId = Freeport };
            station.Rooms.Add(hall);
            catalog.Stations.Add(station);
            string Wire(string detail, string room = "room.c07_exchange")
            {
                var quest = new StudioQuestModel { EntryId = "quest.a", Npc = "npc.akintola", NpcPack = Freeport };
                quest.Checkpoints.Add(new StudioQuestCheckpoint
                {
                    Id = "step_1", RoomPack = Freeport, RoomEntry = room, Detail = detail,
                    Objective = new StudioQuestObjective { Kind = "observation" },
                });
                int changed = TacSimContentStudioModel.AutoWireQuestCheckpoints(quest, catalog);
                return $"{changed} {quest.Checkpoints[0].Detail}";
            }
            Assert.AreEqual("0 sample tap", Wire("sample tap"));
            // The audit reports an unknown one, and the author mends it.
            Assert.AreEqual("0 sample tab", Wire("sample tab"));
            Assert.AreEqual("1 price_board", Wire(" "));
            Assert.AreEqual("1 Sample Tap", Wire("Sample Tap", "room.gone"));
            Assert.AreEqual("1 price_board", Wire("sample tab", "room.gone"));
        }

        [Test]
        public void Catalog_ReadsTheRouteOfATraveler()
        {
            var catalog = ContentStudioCatalog.Parse(JsonNode.Parse(@"{""npcs"":[{""pack_id"":""p"",""entry_id"":""npc.a"",""role"":""passenger"",""origin"":""stickney"",""destination"":""ceres""}]}"));
            Assert.AreEqual("stickney ceres", $"{catalog.Npcs[0].Origin} {catalog.Npcs[0].Destination}");
        }

        /// <summary>What the server's assist sends for a whole NPC (`content_studio.rs`).</summary>
        internal const string FullDraft = @"{""slug"":""ito"",""name"":""Ito"",""room_pack"":""neighborhood.stickney_yards"",""room"":""room.p10_shift_board"",""tier"":""supporting"",
            ""profile"":{""persona"":""Counts bolts twice."",""background"":""Yard hand."",""speech_style"":""Short."",""goals"":[""Keep the rig running""],""knows"":[""Cradle 4""],
            ""does_not_know"":[""The ledger""],""fallback"":[""Later.""],""watch"":[""hull""],""interfaces"":[""hire""],""command_refs"":[""+sortie""]},
            ""terms"":{""schema"":1,""port"":""stickney_port"",""mission_scope"":""subordinate_operator"",""duties"":[""recovery""]}}";

        [Test]
        public void Assist_ReadsAWholeDraftFromWhereTheServerPutsIt()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Ports.Add(new StudioPortEntry { Id = "stickney_port", Venue = "stickney" });
            var crew = new StudioNpcModel { Name = "One", Role = "crew", CrewTerms = new StudioCrewTerms() };
            crew.CrewTerms.Duties.Clear();
            crew.CrewTerms.Duties.AddRange(new[] { "technician", "later_duty" });
            // A port that the catalog does not list changes nothing.
            Assert.IsTrue(TacSimContentStudioModel.ApplyAssistPatchToNpc(crew, JsonNode.Parse(FullDraft), ContentStudioCatalog.Empty()));
            Assert.AreEqual("ceres", crew.CrewTerms.Port);
            Assert.IsTrue(TacSimContentStudioModel.ApplyAssistPatchToNpc(crew, JsonNode.Parse(FullDraft), catalog));
            Assert.AreEqual("Ito|neighborhood.stickney_yards|room.p10_shift_board|minor|Counts bolts twice.|Yard hand.|Short.",
                string.Join("|", crew.Name, crew.RoomPack, crew.Room, crew.Tier, crew.Persona, crew.Background, crew.SpeechStyle));
            Assert.AreEqual("Keep the rig running|Cradle 4|The ledger|Later.|hull|hire|+sortie|technician|stickney",
                string.Join("|", crew.Goals[0], crew.Knows[0], crew.DoesNotKnow[0], crew.Fallback[0], crew.Watch[0],
                    crew.Interfaces[0], crew.CommandRefs[0], crew.CrewTerms.Duties[0], crew.CrewTerms.Port));
            Assert.AreEqual(2, crew.CrewTerms.Duties.Count);

            // A person who is not for hire takes the texts, and no command or contract of a crew hand.
            var station = new StudioNpcModel { Name = "Two" };
            station.CommandRefs.Add("+quest");
            Assert.IsTrue(TacSimContentStudioModel.ApplyAssistPatchToNpc(station, JsonNode.Parse(FullDraft), catalog));
            Assert.AreEqual("Counts bolts twice.", station.Persona);
            CollectionAssert.AreEqual(new[] { "+quest" }, station.CommandRefs);
            Assert.IsNull(station.CrewTerms);

            Assert.IsTrue(TacSimContentStudioModel.ApplyAssistPatchToNpc(station, JsonNode.Parse(@"{""goals"":[""Next""]}"), catalog));
            CollectionAssert.AreEqual(new[] { "Next" }, station.Goals);
            Assert.IsFalse(TacSimContentStudioModel.ApplyAssistPatchToNpc(station, JsonNode.Parse(@"{""note"":""sorry""}"), catalog));
        }

        [Test]
        public void B417_ANewPersonIsWrittenWithoutTheFieldsThatAreEmpty()
        {
            var doc = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.people.test"",""version"":1,""requires"":[]},""entries"":{}}");
            var npc = new StudioNpcModel { Slug = "new", EntryId = "npc.new", Name = "New" };
            string Written() => TacSimContentStudioModel.ApplyNpcModelToDoc(doc, npc)["entries"]["npc.new"]["def"].ToJson();
            string Same(string json) => JsonNode.Parse(json).ToJson();
            Assert.AreEqual(
                Same($@"{{""name"":""New"",""room"":""room.c04_concourse"",""room_pack"":""{Freeport}"",""tier"":""minor"",""profile"":{{}}}}"),
                Written());

            npc.Enabled = false;
            npc.Watch.Add("arrivals");
            npc.Tags.Add("dock");
            Assert.AreEqual(
                Same($@"{{""name"":""New"",""room"":""room.c04_concourse"",""room_pack"":""{Freeport}"",""tier"":""minor"",""tags"":[""dock""],""profile"":{{""watch"":[""arrivals""],""enabled"":false}}}}"),
                Written());
        }

        [Test]
        public void B414_ANewEntryStartsInARoomOfTheOpenPack()
        {
            const string stickney = "neighborhood.stickney_yards";
            var catalog = ContentStudioCatalog.Empty();
            foreach (string id in new[] { Freeport, stickney })
            {
                var station = new StudioStationEntry { PackId = id };
                station.Rooms.Add(new StudioRoomEntry { Id = id == Freeport ? "room.c05_registry" : "room.p01_dock" });
                catalog.Stations.Add(station);
            }
            var go = new UnityEngine.GameObject("B414");
            try
            {
                JsonNode latest = null;
                var view = new TacSimQuestNpcView(go.transform, null, (d, _) => latest = d, _ => { }, () => { });
                JsonNode Press(ContentStudioTab tab, JsonNode doc, int slot, string selected = "")
                {
                    view.Refresh(tab, doc["manifest"].Str("id"), doc, selected, catalog);
                    view.TriggerQuickAction(slot);
                    return latest;
                }
                var cast = TacSimStationTestGround.Shipped("cast/stickney_yards.json");
                var people = TacSimContentStudioModel.ExtractNpcModels(cast);
                var added = TacSimContentStudioModel.ExtractNpcModels(Press(ContentStudioTab.Npcs, cast, 1)).Find(n => !people.Exists(p => p.EntryId == n.EntryId));
                Assert.AreEqual(stickney, added.RoomPack);
                Assert.IsTrue(people.Exists(p => p.Room == added.Room));

                // A quest pack that has nothing yet starts in the station that it requires, and with no giver.
                var empty = JsonNode.Parse($@"{{""manifest"":{{""id"":""tacsim.quests.yard"",""version"":1,""requires"":[{{""id"":""{stickney}"",""version"":4}}]}},""entries"":{{}}}}");
                var first = TacSimContentStudioModel.ExtractQuestModels(Press(ContentStudioTab.Quests, empty, 1))[0];
                Assert.AreEqual(string.Empty, first.Npc);
                Assert.AreEqual((stickney, "room.p01_dock"), (first.Checkpoints[0].RoomPack, first.Checkpoints[0].RoomEntry));

                // A further step and a further quest follow the quest that is there.
                var one = JsonNode.Parse(empty.ToJson());
                first.Npc = "npc.yard_boss";
                first.NpcPack = stickney;
                first.Checkpoints[0].RoomEntry = "room.p07_slip";
                one = TacSimContentStudioModel.ApplyQuestModelToDoc(one, first);
                var step = TacSimContentStudioModel.ExtractQuestModels(Press(ContentStudioTab.Quests, one, 2, first.EntryId))[0].Checkpoints[1];
                Assert.AreEqual((stickney, "room.p07_slip"), (step.RoomPack, step.RoomEntry));
                var next = TacSimContentStudioModel.ExtractQuestModels(Press(ContentStudioTab.Quests, one, 1, first.EntryId)).Find(q => q.EntryId != first.EntryId);
                Assert.AreEqual(("npc.yard_boss", stickney), (next.Npc, next.NpcPack));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void B414_ANewContractStartsAtThePortOfTheStationThatThePersonStandsIn()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Ports.Add(new StudioPortEntry { Id = "ceres_port", Venue = "ceres", Area = Freeport });
            catalog.Ports.Add(new StudioPortEntry { Id = "stickney_port", Venue = "stickney", Area = "neighborhood.stickney_yards" });
            var go = new UnityEngine.GameObject("B414Port");
            try
            {
                JsonNode latest = null;
                var view = new TacSimQuestNpcView(go.transform, null, (d, _) => latest = d, _ => { }, () => { });
                var cast = TacSimStationTestGround.Shipped("cast/stickney_yards.json");
                string Contract(Action act)
                {
                    view.Refresh(ContentStudioTab.Npcs, "tacsim.cast.stickney_yards", cast, Person(cast).EntryId, catalog);
                    act();
                    var npc = TacSimContentStudioModel.ExtractNpcModels(latest).Find(n => n.Role != "station");
                    return npc.Role == "crew" ? npc.CrewTerms.Port : npc.PassengerTerms.Origin + " " + npc.PassengerTerms.Destination;
                }
                Action Preset(string id) => () => view.TriggerAddNpcFromPreset(id);
                Action Role(int slot) => () =>
                {
                    view.TriggerQuickAction(2);
                    view.TriggerQuickAction(slot);
                };
                Assert.AreEqual("stickney", Contract(Preset("dockyard_mechanic")));
                Assert.AreEqual("stickney ceres", Contract(Preset("corridor_courier")));
                Assert.AreEqual("stickney", Contract(Role(2)));
                Assert.AreEqual("stickney ceres", Contract(Role(3)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
