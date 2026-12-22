using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimGlobalSearchAndSnapshotTests
    {
        private static ContentStudioCatalog BuildSampleCatalog()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry
            {
                PackId = "neighborhood.ceres_freeport",
                RepoPath = "atlas/neighborhood.ceres_freeport.json",
                Version = 4,
            };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c01_berth_gallery", Name = "Berth Gallery", Zone = "docks", FloorIndex = 0 });
            st.Items.Add(new StudioStationItemEntry { Id = "item.kiosk", Name = "Exchange Kiosk", Room = "room.c01_berth_gallery" });
            cat.Stations.Add(st);

            var port = new StudioPortEntry { Id = "ceres_port", Venue = "Ceres Freeport", Area = "neighborhood.ceres_freeport" };
            port.Rooms["berth"] = "neighborhood.ceres_freeport.room.c01_berth_gallery";
            cat.Ports.Add(port);

            var npc = new StudioNpcCatalogEntry
            {
                PackId = "tacsim.cast.ceres_freeport",
                EntryId = "npc.oduya",
                Name = "Harbormaster Oduya",
                RoomPack = "neighborhood.ceres_freeport",
                Room = "room.c01_berth_gallery",
                CodeBound = true,
            };
            npc.CodeBindings.Add("port/relationships.rs");
            cat.Npcs.Add(npc);

            cat.Units.Add(new StudioUnitCatalogEntry
            {
                PackId = "tacsim.pack.line_tank",
                UnitId = "tacsim.unit.line_tank",
                Label = "Line Tank",
                TotalArmor = 2320,
            });
            var lk = new StudioLookCatalogEntry
            {
                Id = "crates/mush-pixel/looks/tracked_tank.json",
                RepoPath = "crates/mush-pixel/looks/tracked_tank.json",
                Label = "Tracked Tank",
                Short = "TK",
                Model = "mc.st.tank_lvl2",
            };
            lk.Units.Add("tacsim.unit.line_tank");
            cat.Looks.Add(lk);
            return cat;
        }

        [Test]
        public void GlobalSearch_RanksCrossPackMatchesAndTracesReverseReferences()
        {
            var cat = BuildSampleCatalog();
            var hits = TacSimGlobalSearchModel.SearchCatalog(cat, "berth");
            Assert.GreaterOrEqual(hits.Count, 1);
            Assert.AreEqual("room.c01_berth_gallery", hits[0].EntityId);

            var impact = TacSimGlobalSearchModel.FindEntityReferences("room.c01_berth_gallery", cat);
            Assert.IsFalse(impact.SafeToRename);
            Assert.GreaterOrEqual(impact.References.Count, 3);
            Assert.GreaterOrEqual(impact.CodeBoundWarnings.Count, 1);

            var unitImpact = TacSimGlobalSearchModel.FindEntityReferences("tacsim.unit.line_tank", cat);
            Assert.IsFalse(unitImpact.SafeToRename);
            Assert.AreEqual("Unit Look", unitImpact.References[0].SourceKind);

            var unusedImpact = TacSimGlobalSearchModel.FindEntityReferences("room.empty_bay", cat);
            Assert.IsTrue(unusedImpact.SafeToRename);

            // Pack search, region routing, relay category badges, multi-word match, and vendor/lore reverse refs
            cat.Stations.Add(new StudioStationEntry
            {
                PackId = "neighborhood.phobos_exchange",
                Name = "Phobos Exchange Compound",
                Category = "relay_compound",
                RepoPath = "atlas/neighborhood.phobos_exchange.json",
                Version = 1,
            });
            cat.Packs.Add(new StudioPackSummary
            {
                Id = "region.ceres_freeport",
                RepoPath = "atlas/region.ceres_freeport.json",
                Family = "corridor",
                Kind = "region",
                Version = 1,
            });
            cat.Ports[0].Vendors.Add("occator");
            cat.LorePools.Add(new StudioLorePoolEntry { PackId = "tacsim.cast.ceres_freeport", EntryId = "lore.ceres", Tag = "ceres", EntryCount = 4 });

            var relayHits = TacSimGlobalSearchModel.SearchCatalog(cat, "phobos compound", "station");
            Assert.AreEqual(1, relayHits.Count);
            Assert.AreEqual("Relay Compound", relayHits[0].Badge);

            var packHits = TacSimGlobalSearchModel.SearchCatalog(cat, "region.ceres_freeport", "pack");
            Assert.AreEqual(1, packHits.Count);
            Assert.AreEqual(ContentStudioTab.Corridor, packHits[0].Tab);

            var vendorImpact = TacSimGlobalSearchModel.FindEntityReferences("occator", cat);
            Assert.IsFalse(vendorImpact.SafeToRename);
            Assert.AreEqual("Port Vendor/Org", vendorImpact.References[0].SourceKind);

            var loreImpact = TacSimGlobalSearchModel.FindEntityReferences("lore.ceres", cat);
            Assert.IsFalse(loreImpact.SafeToRename);
            Assert.AreEqual("Lore Pool", loreImpact.References[0].SourceKind);

            // Unity search indexes room details, NPC interfaces, port vendors, and trade good families + full pack.room reverse refs
            cat.Stations[0].Rooms[0].Details.Add("cryo_gantry");
            cat.Npcs[0].Interfaces.Add("customs_clearance");
            cat.Goods.Add(new StudioGoodEntry { Id = "water", Label = "Potable Water", Family = "ice_ore", GoodClass = "consumable", Stowage = "stow.tank", ReferenceMajor = 40.0 });
            cat.Ports[0].Rooms["dock"] = "room.c02_dock";

            Assert.AreEqual("room.c01_berth_gallery", TacSimGlobalSearchModel.SearchCatalog(cat, "cryo_gantry", "room")[0].EntityId);
            Assert.AreEqual("npc.oduya", TacSimGlobalSearchModel.SearchCatalog(cat, "customs_clearance", "npc")[0].EntityId);
            Assert.AreEqual("ceres_port", TacSimGlobalSearchModel.SearchCatalog(cat, "occator", "port")[0].EntityId);
            Assert.AreEqual("water", TacSimGlobalSearchModel.SearchCatalog(cat, "ice_ore", "good")[0].EntityId);
            var fqImpact = TacSimGlobalSearchModel.FindEntityReferences("neighborhood.ceres_freeport.room.c02_dock", cat);
            Assert.IsFalse(fqImpact.SafeToRename);
            Assert.IsTrue(fqImpact.References.Exists(r => r.SourceKind == "Port Room Binding"));

            // Dynamic lane pack resolution for ports & clean "model none" fallback on unmodelled looks
            cat.Packs.Add(new StudioPackSummary { Id = "tacsim.lane.vesta_pallas", RepoPath = "lane/vesta_pallas.json", Family = "corridor", Version = 1 });
            Assert.AreEqual("tacsim.lane.vesta_pallas", TacSimGlobalSearchModel.SearchCatalog(cat, "ceres_port", "port")[0].PackId);
            Assert.AreEqual("tacsim.lane.vesta_pallas", TacSimGlobalSearchModel.FindEntityReferences("neighborhood.ceres_freeport", cat).References.Find(r => r.SourceKind == "Port").SourcePackId);
            cat.Looks.Add(new StudioLookCatalogEntry { Id = "crates/mush-pixel/looks/unmodelled.json", RepoPath = "crates/mush-pixel/looks/unmodelled.json", Label = "Unmodelled Drone", Short = "UD", Model = string.Empty });
            Assert.That(TacSimGlobalSearchModel.SearchCatalog(cat, "Unmodelled Drone", "look")[0].Subtitle, Does.Contain("model none"));

            // Indexes storefront items, lore pools, space clusters, dynamic pack IDs, kind counts, and JumpToSearchHit
            cat.SpaceClusters.Add(new StudioSpaceClusterEntry
            {
                Id = "cluster.trojan_l4",
                Title = "Trojan L4 Belt",
                Jurisdiction = "ceres_port",
                RockCount = 14,
            });
            cat.Packs.Add(new StudioPackSummary
            {
                Id = "tacsim.market.goods",
                RepoPath = "market/goods.json",
                Family = "components",
                Kind = "goods_table",
                Version = 1,
            });
            cat.Packs.Add(new StudioPackSummary
            {
                Id = "tacsim.space.clusters",
                RepoPath = "space/clusters.json",
                Family = "corridor",
                Kind = "space_clusters",
                Version = 1,
            });

            var itemHits = TacSimGlobalSearchModel.SearchCatalog(cat, "Exchange Kiosk", "item");
            Assert.AreEqual(1, itemHits.Count);
            Assert.AreEqual("item.kiosk", itemHits[0].EntityId);
            Assert.AreEqual("lore.ceres", TacSimGlobalSearchModel.SearchCatalog(cat, "ceres", "lore")[0].EntityId);
            var clHits = TacSimGlobalSearchModel.SearchCatalog(cat, "Trojan L4", "cluster");
            Assert.AreEqual(1, clHits.Count);
            Assert.AreEqual("tacsim.space.clusters", clHits[0].PackId);
            Assert.AreEqual("tacsim.market.goods", TacSimGlobalSearchModel.SearchCatalog(cat, "Potable Water", "good")[0].PackId);

            var counts = TacSimGlobalSearchModel.CountCatalogHitsByKind(cat, string.Empty);
            Assert.AreEqual(1, counts["item"]);
            Assert.AreEqual(1, counts["lore"]);
            Assert.AreEqual(1, counts["cluster"]);

            var itemImpact = TacSimGlobalSearchModel.FindEntityReferences("item.kiosk", cat);
            Assert.IsFalse(itemImpact.SafeToRename);
            Assert.IsTrue(itemImpact.References.Exists(r => r.SourceKind == "Station Room"));

            var clImpact = TacSimGlobalSearchModel.FindEntityReferences("ceres_port", cat);
            Assert.IsTrue(clImpact.References.Exists(r => r.SourceKind == "Mining Cluster"));

            var modalGo = new UnityEngine.GameObject("TestModalGlobalSearchJump");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                bool jumped = modal.JumpToSearchHit(itemHits[0]);
                Assert.IsTrue(jumped);
                Assert.AreEqual(ContentStudioTab.Stations, modal.ActiveTab);
                Assert.AreEqual("item.kiosk", modal.SelectedEntryId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(modalGo);
            }
        }

        [Test]
        public void WorkspaceSnapshot_ExportsAndRestoresMultiFileStage()
        {
            var ws1 = new ContentWorkspaceChangeSet();
            ws1.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", JsonNode.Parse(@"{""v"":1}"), JsonNode.Parse(@"{""v"":2}"));
            ws1.Get("tacsim.pack.line_tank").LatchedVersion = 3;
            ws1.Get("tacsim.pack.line_tank").PreserveHistorical = true;
            ws1.Get("tacsim.pack.line_tank").Refusals.Add("needs sign");
            ws1.StageEdit("crates/mush-pixel/looks/tracked_tank.json", "crates/mush-pixel/looks/tracked_tank.json", null, JsonNode.Parse(@"{""label"":""Tank""}"));

            string snap = ws1.ExportSnapshotJson();
            var ws2 = new ContentWorkspaceChangeSet();
            bool ok = ws2.ImportSnapshotJson(snap, out int count, out string err);
            Assert.IsTrue(ok, err);
            Assert.AreEqual(2, count);
            var restored = ws2.Get("tacsim.pack.line_tank");
            Assert.AreEqual(2, restored.CurrentDoc.Int("v", 0));
            Assert.AreEqual(3, restored.LatchedVersion);
            Assert.IsTrue(restored.PreserveHistorical);
            Assert.AreEqual(1, restored.Refusals.Count);

            // Cross-client compatibility: Web snapshot using baselineDoc imports cleanly into Unity
            string webSnap = @"{ ""schema"": 1, ""files"": [{ ""id"": ""  tacsim.pack.dray  "", ""repoPath"": ""  units/dray.json  "", ""baselineDoc"": { ""v"": 1 }, ""currentDoc"": { ""v"": 2 }, ""latchedVersion"": 1, ""preserveHistorical"": true }] }";
            Assert.IsTrue(ws2.ImportSnapshotJson(webSnap, out int webCount, out _));
            Assert.AreEqual(1, webCount);
            Assert.That(ws2.Get("tacsim.pack.dray").BaselinePrettyJson, Does.Contain("\"v\": 1"));
            Assert.IsTrue(ws2.Get("tacsim.pack.dray").PreserveHistorical);

            bool bad = ws2.ImportSnapshotJson("{not-json", out _, out string badErr);
            Assert.IsFalse(bad);
            Assert.IsFalse(string.IsNullOrEmpty(badErr));
        }

        [Test]
        public void CrossPackFindReplace_AtomicRenameIsSafeAndFilteredRenameBlocksCrossPackBreak()
        {
            var bundle = TacSimContentWizardModel.BuildNewStationDraft("vesta_port", "Vesta Port", "orbital_hub", 2, true, false);
            var staged = new System.Collections.Generic.List<StagedContentFile>
            {
                new StagedContentFile { Id = bundle.Primary.Id, RepoPath = bundle.Primary.RepoPath, CurrentDoc = bundle.Primary.Doc },
                new StagedContentFile { Id = bundle.Companions[0].Id, RepoPath = bundle.Companions[0].RepoPath, CurrentDoc = bundle.Companions[0].Doc },
            };

            var safe = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(
                staged,
                new StudioWorkspaceRefactorSpec
                {
                    FindText = "room.vesta_port_berth",
                    ReplaceText = "room.vesta_port_berth_hall",
                    IncludeKeys = true,
                },
                null);
            Assert.AreEqual("safe", safe.SafetyVerdict);
            Assert.AreEqual(2, safe.AffectedFilesCount);
            Assert.AreEqual(100, safe.CrossPackScoreAfter);

            var broken = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(
                staged,
                new StudioWorkspaceRefactorSpec
                {
                    FindText = "room.vesta_port_berth",
                    ReplaceText = "room.vesta_port_berth_hall",
                    IncludeKeys = true,
                    FileFilter = "neighborhood",
                },
                null);
            Assert.AreEqual("blocked", broken.SafetyVerdict);
            Assert.Greater(broken.CrossPackBrokenDelta, 0);
        }

        // ---- B-159 ----

        private static StudioWorkspaceRefactorSpec Replace(string find, string with) =>
            new StudioWorkspaceRefactorSpec { FindText = find, ReplaceText = with, IncludeKeys = true };

        [Test]
        public void FindReplace_LeavesPackIdsRequirementsAndEntryKindsAlone()
        {
            StagedContentFile File(string path)
            {
                var text = TacSimStationTestGround.Shipped(path);
                return new StagedContentFile { Id = text["manifest"].Str("id"), RepoPath = path, BaselinePrettyJson = text.ToJson(), CurrentDoc = text };
            }
            var station = File("atlas/neighborhood.occator_rim.json");
            var region = File("atlas/region.occator_rim.json");
            var lane = File("lane/ceres_phobos.json");
            StudioWorkspaceRefactorPreview Preview(string find, string with, params StagedContentFile[] files) =>
                TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(files, Replace(find, with), BuildSampleCatalog());
            var staged = new[] { station };
            var doc = station.CurrentDoc;

            // The region pack is not staged, so the new region name would be in no pack.
            var alone = Preview("occator_rim", "occator_edge", station);
            foreach (string key in new[] { "id", "kind", "requires" })
                Assert.AreEqual(doc["manifest"][key].ToJson(), alone.UpdatedDocs[0].NextDoc["manifest"][key].ToJson(), key);
            Assert.AreEqual("blocked", alone.SafetyVerdict);
            Assert.AreEqual(1, alone.CrossPackBrokenDelta);
            // With it, both ends get the new name.
            Assert.AreEqual(0, Preview("occator_rim", "occator_edge", station, region).CrossPackBrokenDelta);
            // A port names the pack itself, whose id stays.
            Assert.AreEqual("blocked", Preview("occator_rim", "occator_edge", station, region, lane).SafetyVerdict);
            Assert.AreEqual("blocked", Preview("ceres_freeport", "ceres_hub", lane).SafetyVerdict);
            // A text that names nothing stays possible.
            Assert.AreEqual("safe", Preview("Ceres Freeport", "Ceres Hub", lane).SafetyVerdict);

            // The catalog does not list localities: a new one is not checked, unless the old one is in a staged pack.
            var moved = Preview("locality.occator_rim", "locality.ahuna_flank", station);
            Assert.AreEqual("caution", moved.SafetyVerdict);
            Assert.AreEqual(0, moved.CrossPackBrokenDelta);
            StringAssert.Contains("Not checked, because no staged pack holds it: locality.ahuna_flank.", moved.Summary);
            var stationOnly = Replace("locality.occator_rim", "locality.gone");
            stationOnly.FileFilter = "neighborhood";
            var lost = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(new[] { station, region }, stationOnly, null);
            Assert.AreEqual("blocked", lost.SafetyVerdict);
            Assert.AreEqual(1, lost.CrossPackBrokenDelta);
            // A region is known from its pack, whatever that pack is called.
            var cat = BuildSampleCatalog();
            cat.Packs.Add(new StudioPackSummary { Id = "tacsim.winter_valley", Kind = "region" });
            var arena = new[] { File("arenas/mars_canyon.json") };
            Assert.AreEqual(0, TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(arena, Replace("region.mars_canyon", "region.winter_valley"), cat).CrossPackBrokenDelta);
            Assert.AreEqual(1, TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(arena, Replace("region.mars_canyon", "region.gone"), cat).CrossPackBrokenDelta);
            // A site kind and an NPC interface are words from a list, not references.
            Assert.AreEqual("safe", Preview("site.transit", "site.bar", File("atlas/neighborhood.stickney_yards.json")).SafetyVerdict);
            Assert.AreEqual(0, Preview("npc.lore", "npc.relationship", File("cast/ceres_freeport.json")).CrossPackBrokenDelta);

            int Rooms(JsonNode d)
            {
                int n = 0;
                foreach (var entry in d["entries"].AsObject().Values)
                    if (entry.Str("kind", "") == "room") n++;
                return n;
            }
            var chambers = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(staged, Replace("room", "chamber")).UpdatedDocs[0].NextDoc;
            Assert.Greater(Rooms(doc), 0);
            Assert.AreEqual(Rooms(doc), Rooms(chambers));
        }

        [Test]
        public void FindReplace_IsRefusedWhenBlockedAndOneUndoTakesItBackInEveryPack()
        {
            var go = new UnityEngine.GameObject("FindReplaceUndo");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                const string station = "neighborhood.vesta";
                const string cast = "tacsim.cast.vesta";
                modal.Workspace.StageEdit(station, "atlas/neighborhood.vesta.json", null, JsonNode.Parse(
                    @"{""manifest"":{""id"":""neighborhood.vesta"",""version"":1},""entries"":{""room.quay"":{""kind"":""room"",""def"":{""name"":""Quay""}}}}"));
                modal.Workspace.StageEdit(cast, "cast/vesta.json", null, JsonNode.Parse(
                    @"{""manifest"":{""id"":""tacsim.cast.vesta"",""version"":1},""entries"":{""npc.vale"":{""kind"":""npc"",""def"":{""name"":""Vale"",""tier"":""minor"",""room_pack"":""neighborhood.vesta"",""room"":""room.quay"",""profile"":{}}}}}"));
                modal.OpenPackInEditor(cast);
                string Room() => modal.Workspace.Get(cast).CurrentDoc["entries"]["npc.vale"]["def"].Str("room", "");
                bool HasRoom(string id) => modal.Workspace.Get(station).CurrentDoc["entries"].ContainsKey(id);

                // Half of the rename would break the reference: nothing is staged, and the reason is shown.
                var half = Replace("room.quay", "room.pier");
                half.FileFilter = "neighborhood";
                Assert.AreEqual("blocked", modal.ApplyWorkspaceFindReplace(half).SafetyVerdict);
                Assert.IsTrue(HasRoom("room.quay"));
                StringAssert.Contains("breaks 1 reference(s) between packs", modal.ErrorMessage);
                Assert.IsFalse(modal.CanUndoEdit);

                modal.ApplyWorkspaceFindReplace(Replace("room.quay", "room.pier"));
                Assert.IsTrue(HasRoom("room.pier"));
                Assert.AreEqual("room.pier", Room());
                Assert.AreEqual("", modal.ErrorMessage);

                // An edit after the batch goes back first, and then the batch in both packs at once.
                var edited = modal.ActiveDocument.Clone();
                edited["entries"]["npc.vale"]["def"]["name"] = JsonNode.FromString("Vale II");
                modal.ApplyDocumentEdit(edited);
                modal.UndoEdit();
                Assert.AreEqual("room.pier", Room());

                // The same holds for an edit of a pack that the batch did not touch.
                const string other = "tacsim.cast.pallas";
                modal.Workspace.StageEdit(other, "cast/pallas.json", null, JsonNode.Parse(
                    @"{""manifest"":{""id"":""tacsim.cast.pallas"",""version"":1},""entries"":{}}"));
                modal.OpenPackInEditor(other);
                edited = modal.ActiveDocument.Clone();
                edited["entries"]["lore.quay"] = JsonNode.Parse(@"{""kind"":""lore"",""def"":{""tag"":""quay""}}");
                modal.ApplyDocumentEdit(edited);
                modal.UndoEdit();
                Assert.AreEqual("room.pier", Room());
                Assert.IsFalse(modal.ActiveDocument["entries"].ContainsKey("lore.quay"));
                modal.OpenPackInEditor(cast);
                modal.UndoEdit();
                Assert.AreEqual("room.quay", Room());
                Assert.IsTrue(HasRoom("room.quay"));
                Assert.AreEqual("room.quay", modal.ActiveDocument["entries"]["npc.vale"]["def"].Str("room", ""));
                Assert.IsFalse(modal.CanUndoEdit);
                Assert.IsFalse(modal.History.CanRedo);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void FindReplace_UndoPassesAChangedBatchAndTakesTheOneBeforeItBackWhole()
        {
            foreach (bool editBetween in new[] { false, true })
            {
                var go = new UnityEngine.GameObject("FindReplaceTwoBatches");
                try
                {
                    var modal = go.AddComponent<TacSimContentStudioModal>();
                    modal.BuildStudioUi();
                    const string open = "tacsim.cast.vesta";
                    const string second = "tacsim.cast.pallas";
                    const string third = "tacsim.cast.juno";
                    JsonNode Lore(string id, string tag) => JsonNode.Parse(
                        @"{""manifest"":{""id"":""" + id + @""",""version"":1},""entries"":{""lore.quay"":{""kind"":""lore"",""def"":{""tag"":""" + tag + @"""}}}}");
                    void Stage(string id, string tag) =>
                        modal.Workspace.StageEdit(id, "cast/" + id.Substring(12) + ".json", null, Lore(id, tag));
                    StudioWorkspaceRefactorSpec Rename(string find, string with)
                    {
                        var spec = Replace(find, with);
                        spec.IncludeKeys = false;
                        return spec;
                    }
                    Stage(open, "quay");
                    Stage(second, "quay");
                    Stage(third, "mole");
                    modal.OpenPackInEditor(open);
                    string Tag(string id) => modal.Workspace.Get(id).CurrentDoc["entries"]["lore.quay"]["def"].Str("tag", "");
                    string Tags() => Tag(open) + " " + Tag(second) + " " + Tag(third);

                    modal.ApplyWorkspaceFindReplace(Rename("quay", "pier"));
                    if (editBetween) modal.ApplyDocumentEdit(Lore(open, "later"));
                    modal.ApplyWorkspaceFindReplace(Rename("mole", "jetty"));
                    Stage(third, "dock");

                    modal.UndoEdit();
                    if (editBetween)
                    {
                        Assert.AreEqual("pier pier dock", Tags());
                        modal.UndoEdit();
                    }
                    Assert.AreEqual("quay quay dock", Tags());
                    Assert.IsFalse(modal.CanUndoEdit);

                    // With nothing before it, the changed batch stays, and the message says so.
                    modal.ApplyWorkspaceFindReplace(Rename("dock", "jetty"));
                    Stage(third, "mole");
                    modal.UndoEdit();
                    Assert.AreEqual("quay quay mole", Tags());
                    StringAssert.Contains("Left the last batch edit in place: " + third + " changed", modal.StatusMessage);
                    Assert.IsFalse(modal.CanUndoEdit);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(go);
                }
            }
        }

        [Test]
        public void FindReplace_ACheckOrAnotherPackDoesNotSplitTheBatch()
        {
            var go = new UnityEngine.GameObject("FindReplaceCheckUndo");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                const string cast = "tacsim.cast.vesta";
                const string other = "tacsim.cast.pallas";
                foreach (string id in new[] { cast, other })
                    modal.Workspace.StageEdit(id, "cast/" + id.Substring(12) + ".json", null, JsonNode.Parse(
                        @"{""manifest"":{""id"":""" + id + @""",""version"":1},""entries"":{""lore.quay"":{""kind"":""lore"",""def"":{""tag"":""quay""}}}}"));
                modal.OpenPackInEditor(cast);
                string Tag(string id) => modal.Workspace.Get(id).CurrentDoc["entries"]["lore.quay"]["def"].Str("tag", "");
                void Check(string tag)
                {
                    var signed = modal.Workspace.Get(cast).CurrentDoc.Clone();
                    signed["manifest"]["version"] = JsonNode.FromLong(9);
                    signed["manifest"]["digest"] = JsonNode.FromString(new string('1', 64));
                    signed["entries"]["lore.quay"]["def"]["tag"] = JsonNode.FromString(tag);
                    Assert.IsTrue(modal.Workspace.MarkChecked(
                        cast, "cast/vesta.json", signed, new string('1', 64), System.Array.Empty<string>(),
                        System.Array.Empty<CascadePackEntry>(), modal.Workspace.RevisionOf(cast)));
                }
                var rename = Replace("quay", "pier");
                rename.IncludeKeys = false;

                // A signature alone leaves the batch as it was.
                modal.ApplyWorkspaceFindReplace(rename);
                Check("pier");
                modal.UndoEdit();
                Assert.AreEqual("quay quay", Tag(cast) + " " + Tag(other));

                // Another change of one pack: neither goes back, and the message names it.
                modal.ApplyWorkspaceFindReplace(rename);
                Check("dock");
                modal.UndoEdit();
                Assert.AreEqual("dock pier", Tag(cast) + " " + Tag(other));
                StringAssert.Contains("cannot take the batch edit back: " + cast + " changed", modal.ErrorMessage);
                Check("pier");

                // An edit of a third pack, and then a fourth opened, leave the batch open to Undo.
                foreach (string id in new[] { "tacsim.cast.hygiea", "tacsim.cast.juno" })
                {
                    modal.Workspace.StageEdit(id, "cast/" + id.Substring(12) + ".json", null, JsonNode.Parse(
                        @"{""manifest"":{""id"":""" + id + @""",""version"":1},""entries"":{}}"));
                    modal.OpenPackInEditor(id);
                    if (id.EndsWith("juno", System.StringComparison.Ordinal)) break;
                    var edited = modal.ActiveDocument.Clone();
                    edited["entries"]["lore.dock"] = JsonNode.Parse(@"{""kind"":""lore"",""def"":{""tag"":""dock""}}");
                    modal.ApplyDocumentEdit(edited);
                }
                Assert.IsTrue(modal.CanUndoEdit);
                modal.UndoEdit();
                Assert.AreEqual("quay quay", Tag(cast) + " " + Tag(other));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
