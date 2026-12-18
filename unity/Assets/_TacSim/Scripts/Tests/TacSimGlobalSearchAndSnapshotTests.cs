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
        }

        [Test]
        public void WorkspaceSnapshot_ExportsAndRestoresMultiFileStage()
        {
            var ws1 = new ContentWorkspaceChangeSet();
            ws1.StageEdit("tacsim.pack.line_tank", "units/line_tank.json", JsonNode.Parse(@"{""v"":1}"), JsonNode.Parse(@"{""v"":2}"));
            ws1.StageEdit("crates/mush-pixel/looks/tracked_tank.json", "crates/mush-pixel/looks/tracked_tank.json", null, JsonNode.Parse(@"{""label"":""Tank""}"));

            string snap = ws1.ExportSnapshotJson();
            var ws2 = new ContentWorkspaceChangeSet();
            bool ok = ws2.ImportSnapshotJson(snap, out int count, out string err);
            Assert.IsTrue(ok, err);
            Assert.AreEqual(2, count);
            Assert.AreEqual(2, ws2.Get("tacsim.pack.line_tank").CurrentDoc.Int("v", 0));

            bool bad = ws2.ImportSnapshotJson("{not-json", out _, out string badErr);
            Assert.IsFalse(bad);
            Assert.IsFalse(string.IsNullOrEmpty(badErr));
        }
    }
}
