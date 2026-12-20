using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimCastDialogueQaTests
    {
        [Test]
        public void CastPackDialogueQa_ScrubsBanned2350TermsResolvesSelfConflictsAndIsIdempotent()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.qa_unit"", ""version"": 1, ""kind"": ""campaign_seed"", ""requires"": [] },
                ""entries"": {
                    ""npc.trope_broker"": {
                        ""kind"": ""npc"",
                        ""def"": {
                            ""name"": ""Broker Soren"",
                            ""tier"": ""minor"",
                            ""room_pack"": ""neighborhood.ceres_freeport"",
                            ""room"": ""room.c04_concourse"",
                            ""tags"": [""corridor_trade""],
                            ""profile"": {
                                ""persona"": ""Sells FTL warp coils and alien android parts off the gravity plating."",
                                ""background"": ""Brags about hyperspace shortcuts and teleport pods."",
                                ""speech_style"": ""Fast-talking."",
                                ""goals"": [""Move stock.""],
                                ""knows"": [""Docking bay schedules and fleet patrol rotations.""],
                                ""does_not_know"": [""Fleet patrol rotations and secret cipher keys.""],
                                ""fallback"": [],
                                ""interfaces"": [""coop""],
                                ""command_refs"": []
                            }
                        }
                    }
                }
            }");

            var before = TacSimNpcDialogueSimModel.RunCastPackDialogueQa(doc);
            Assert.AreEqual("D", before.Grade);
            Assert.IsFalse(before.ReadyForRelease);
            Assert.AreEqual(0, before.CleanNpcCount);
            Assert.AreEqual(7, before.BannedTermHitCount);
            Assert.AreEqual(1, before.SelfConflictCount);

            var heal1 = TacSimNpcDialogueSimModel.AutoGroundCastPackDialogue(doc);
            Assert.IsTrue(heal1.Changed);
            Assert.AreEqual("A", heal1.AfterReport.Grade);
            Assert.AreEqual(100, heal1.AfterReport.QaScore);
            Assert.AreEqual(1, heal1.AfterReport.CleanNpcCount);
            Assert.AreEqual(0, heal1.AfterReport.BannedTermHitCount);
            Assert.AreEqual(0, heal1.AfterReport.SelfConflictCount);

            var heal2 = TacSimNpcDialogueSimModel.AutoGroundCastPackDialogue(heal1.Doc);
            Assert.IsFalse(heal2.Changed);
            Assert.AreEqual(0, heal2.TotalActions);
        }
    }
}
