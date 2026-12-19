using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;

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
    }
}
