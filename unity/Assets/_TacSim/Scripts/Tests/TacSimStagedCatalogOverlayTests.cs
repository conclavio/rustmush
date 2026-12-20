using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStagedCatalogOverlayTests
    {
        [Test]
        public void BuildEffectiveCatalog_NewStagedStationAndCast_ZeroFalsePositives()
        {
            var files = new List<StagedContentFile>
            {
                new StagedContentFile
                {
                    Id = "neighborhood.new_outpost",
                    RepoPath = "atlas/neighborhood.new_outpost.json",
                    CurrentDoc = JsonNode.Parse(@"{
                        ""manifest"": { ""id"": ""neighborhood.new_outpost"", ""version"": 1, ""kind"": ""neighborhood"" },
                        ""entries"": {
                            ""room.o01_dock"": { ""kind"": ""room"", ""def"": { ""name"": ""Dock"", ""zone"": ""public"" } },
                            ""room.o02_concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Concourse"", ""zone"": ""public"" } }
                        }
                    }"),
                },
                new StagedContentFile
                {
                    Id = "tacsim.cast.new_outpost",
                    RepoPath = "cast/new_outpost.json",
                    CurrentDoc = JsonNode.Parse(@"{
                        ""manifest"": { ""id"": ""tacsim.cast.new_outpost"", ""version"": 1, ""kind"": ""campaign_seed"" },
                        ""entries"": {
                            ""npc.warden"": { ""kind"": ""npc"", ""def"": { ""name"": ""Warden"", ""room_pack"": ""neighborhood.new_outpost"", ""room"": ""room.o02_concourse"", ""tier"": ""minor"", ""profile"": {} } }
                        }
                    }"),
                },
            };

            var eff = TacSimStagedCatalogOverlayModel.BuildEffectiveCatalog(files, null);
            Assert.AreEqual(1, eff.Summary.OverlaidStationCount);
            Assert.AreEqual(2, eff.Summary.OverlaidRoomCount);
            Assert.AreEqual(1, eff.Summary.OverlaidNpcCount);

            var audit = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(files, null);
            Assert.IsTrue(audit.Clean);
            Assert.AreEqual(0, audit.BrokenLinksCount);
            Assert.AreEqual(1, audit.TotalLinksChecked);
            Assert.AreEqual(100, audit.ConsistencyScore);
        }

        [Test]
        public void SyncCrossPackRefs_RewiresRenamedStationRoomAndCommodityIdempotently()
        {
            string stationBase = @"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""room.c10_slack_line"": { ""kind"": ""room"", ""def"": { ""name"": ""The Slack Line"", ""zone"": ""public"" } }
                }
            }";
            var stationCurrent = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 5, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""room.c10_crew_lounge"": { ""kind"": ""room"", ""def"": { ""name"": ""The Slack Line"", ""zone"": ""public"" } }
                }
            }");
            var castDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""npc.nadia"": { ""kind"": ""npc"", ""def"": { ""name"": ""Nadia"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": {} } }
                }
            }");

            var files = new List<StagedContentFile>
            {
                new StagedContentFile { Id = "neighborhood.ceres_freeport", RepoPath = "atlas/neighborhood.ceres_freeport.json", BaselinePrettyJson = stationBase, CurrentDoc = stationCurrent },
                new StagedContentFile { Id = "tacsim.cast.ceres_freeport", RepoPath = "cast/ceres_freeport.json", CurrentDoc = castDoc },
            };

            var before = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(files, null);
            Assert.IsFalse(before.Clean);
            Assert.AreEqual(1, before.BrokenLinksCount);
            Assert.AreEqual(1, before.CausedByStagedEditCount);

            var sync = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files, null);
            Assert.IsTrue(sync.Synced);
            Assert.AreEqual(1, sync.LinksRepaired);
            Assert.AreEqual(1, sync.NpcRoomsSynced);
            Assert.IsTrue(sync.ReportAfter.Clean);
            Assert.AreEqual("room.c10_crew_lounge", sync.UpdatedDocs[0].NextDoc["entries"]["npc.nadia"]["def"].Str("room", ""));

            files[1].CurrentDoc = sync.UpdatedDocs[0].NextDoc;
            var second = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files, null);
            Assert.IsFalse(second.Synced);
            Assert.AreEqual(0, second.LinksRepaired);
        }
    }
}
