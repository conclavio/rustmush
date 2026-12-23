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

        // B-385: the relay foundry's own product is no market good.
        [Test]
        public void AuditCrossPackRefs_TakesTheRelayPairForTheFoundrysOwnProduct()
        {
            List<string> Findings(string id, string input)
            {
                var goods = TacSimStationTestGround.Shipped("market/goods.json");
                var doc = TacSimStationTestGround.Shipped("relays/manufacture-v1.json");
                doc["manifest"]["id"] = JsonNode.FromString(id);
                doc["entries"]["private_pair"]["def"]["inputs"][0]["commodity"] = JsonNode.FromString(input);
                return TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(new List<StagedContentFile>
                {
                    new StagedContentFile { Id = "tacsim.market.goods", RepoPath = "market/goods.json", BaselinePrettyJson = goods.ToJson(), CurrentDoc = goods },
                    new StagedContentFile { Id = id, RepoPath = "relays/manufacture-v1.json", CurrentDoc = doc },
                }, null).Findings.ConvertAll(f => $"{f.Code} {f.TargetRef}");
            }

            CollectionAssert.IsEmpty(Findings("tacsim.relay.manufacture", "relay_blank"));
            CollectionAssert.AreEqual(new[] { "INDUSTRY_UNKNOWN_GOOD relay_blanc" }, Findings("tacsim.relay.manufacture", "relay_blanc"));
            CollectionAssert.AreEqual(new[] { "INDUSTRY_UNKNOWN_GOOD relay_pair" }, Findings("tacsim.industry.other", "relay_blank"));
        }

        // ---- B-160: the sync follows a known rename and never guesses ----

        private const string Quests = "tacsim.quests.first_steps";

        private static List<StagedContentFile> ShippedCeres(System.Action<JsonNode, JsonNode> change)
        {
            StagedContentFile Load(string id, string path)
            {
                var doc = TacSimStationTestGround.Shipped(path);
                return new StagedContentFile { Id = id, RepoPath = path, BaselinePrettyJson = doc.ToJson(), CurrentDoc = doc };
            }
            var files = new List<StagedContentFile>
            {
                Load("neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json"),
                Load("tacsim.cast.ceres_freeport", "cast/ceres_freeport.json"),
                Load(Quests, "quests/first_steps.json"),
            };
            change(files[1].CurrentDoc["entries"], files[0].CurrentDoc["entries"]);
            return files;
        }

        private static List<string> Givers(TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackSyncResult res)
        {
            var givers = new List<string>();
            foreach (var entry in res.UpdatedDocs.Find(d => d.Id == Quests).NextDoc["entries"].AsObject().Values)
                givers.Add(entry["def"].Str("npc", ""));
            return givers;
        }

        [Test]
        public void SyncCrossPackRefs_FollowsAGiverWhoseNameStayed()
        {
            var files = ShippedCeres((cast, _) =>
            {
                cast["npc.harbormaster"] = cast["npc.oduya"];
                cast.RemoveKey("npc.oduya");
            });
            var res = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files);
            Assert.IsTrue(res.Synced);
            CollectionAssert.Contains(Givers(res), "npc.harbormaster");
            Assert.IsNull(res.ReportAfter.Findings.Find(x => x.TargetRef == "npc.oduya"));
        }

        [Test]
        public void SyncCrossPackRefs_KeepsARemovedGiverOpenAndTakesTheAuthorsChoice()
        {
            var files = ShippedCeres((cast, _) => cast.RemoveKey("npc.oduya"));
            var open = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(files).Findings.FindAll(x => x.TargetRef == "npc.oduya");
            Assert.AreEqual(1, open.Count);
            Assert.IsFalse(open[0].AutoSyncable);
            Assert.AreEqual("", open[0].SuggestedTarget);
            Assert.IsTrue(open[0].CausedByStagedEdit);
            CollectionAssert.Contains(open[0].Candidates, "npc.akintola");

            var guess = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files);
            Assert.IsNull(guess.UpdatedDocs.Find(d => d.Id == Quests));
            Assert.Greater(guess.ReportAfter.BrokenLinksCount, 0);

            var choices = new Dictionary<string, string> { [open[0].Key] = "npc.nobody" };
            Assert.AreEqual(0, TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files, null, choices).QuestRefsSynced);
            choices[open[0].Key] = "npc.akintola";
            var res = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files, null, choices);
            Assert.AreEqual(1, res.QuestRefsSynced);
            CollectionAssert.DoesNotContain(Givers(res), "npc.oduya");
        }

        [Test]
        public void SyncCrossPackRefs_LeavesAnNpcOfARemovedRoomForTheAuthor()
        {
            var files = ShippedCeres((cast, station) => station.RemoveKey(cast["npc.oduya"]["def"].Str("room", "")));
            var res = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(files);
            Assert.AreEqual(0, res.NpcRoomsSynced);
            var open = res.ReportAfter.Findings.Find(x => x.SourceEntryId == "npc.oduya");
            Assert.IsFalse(open.AutoSyncable);
            var chosen = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(
                files, null, new Dictionary<string, string> { [open.Key] = open.Candidates[0] });
            Assert.AreEqual(1, chosen.NpcRoomsSynced);
            Assert.IsNull(chosen.ReportAfter.Findings.Find(x => x.SourceEntryId == "npc.oduya"));
        }
    }
}
