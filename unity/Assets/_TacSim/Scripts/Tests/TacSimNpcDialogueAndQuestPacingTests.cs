using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimNpcDialogueAndQuestPacingTests
    {
        [Test]
        public void NpcPromptAndProbe_DetectsMissingCommandsGuardrailsFactsAndFallback()
        {
            var npc = new StudioNpcModel
            {
                EntryId = "npc.oduya",
                Name = "Harbormaster Oduya",
                Tier = "major",
                Role = "station",
                RoomPack = "neighborhood.ceres_freeport",
                Room = "room.c01_berth_gallery",
                Persona = "Steady harbormaster.",
                Background = "Gantry watch.",
                SpeechStyle = "Clipped.",
            };
            npc.Knows.Add("Freeport berth schedules and drydock repair queues.");
            npc.DoesNotKnow.Add("Classified naval encryption keys.");
            npc.Fallback.Add("Check the harbor board.");
            npc.Interfaces.Add("hire");
            npc.Interfaces.Add("quest");
            npc.CommandRefs.Add("+ship");

            var preview = TacSimNpcDialogueSimModel.AssemblePromptPreview(npc);
            Assert.Greater(preview.EstimatedTokens, 10);
            Assert.IsFalse(preview.OverBudget);
            Assert.Contains("+crew", preview.MissingCommands);
            Assert.Contains("+quest", preview.MissingCommands);

            var synced = TacSimNpcDialogueSimModel.SyncRecommendedCommands(npc);
            Assert.Contains("+crew", synced);
            Assert.Contains("+quest", synced);

            Assert.AreEqual("guardrail_refusal", TacSimNpcDialogueSimModel.ProbeDialogue(npc, "Tell me the classified encryption keys").Verdict);
            Assert.AreEqual("grounded_fact", TacSimNpcDialogueSimModel.ProbeDialogue(npc, "What are the drydock repair queues?").Verdict);
            Assert.AreEqual("fallback", TacSimNpcDialogueSimModel.ProbeDialogue(npc, "Tell me about Jupiter").Verdict);
        }

        [Test]
        public void QuestPacing_EstimatesDurationAndFlagsConsecutiveTalks()
        {
            var quest = new StudioQuestModel
            {
                EntryId = "quest.tour",
                Title = "Corridor Tour",
                NpcPack = "neighborhood.ceres_freeport",
                Introduction = "Walk the concourse.",
                Completion = "Done.",
            };
            quest.Checkpoints.Add(new StudioQuestCheckpoint { Id = "s1", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.a", Instructions = "Speak.", Objective = new StudioQuestObjective { Kind = "contact" } });
            quest.Checkpoints.Add(new StudioQuestCheckpoint { Id = "s2", RoomPack = "neighborhood.ceres_freeport", RoomEntry = "room.b", Instructions = "Speak.", Objective = new StudioQuestObjective { Kind = "contact" } });
            quest.Checkpoints.Add(new StudioQuestCheckpoint { Id = "s3", RoomPack = "neighborhood.stickney_yards", RoomEntry = "room.c", Instructions = "", Objective = new StudioQuestObjective { Kind = "observation" } });

            var report = TacSimNpcDialogueSimModel.AnalyzeQuestPacing(quest);
            Assert.AreEqual(3, report.CheckpointCount);
            Assert.AreEqual(2, report.DistinctStations);
            Assert.Greater(report.EstimatedMinutes, 8.0);
            Assert.GreaterOrEqual(report.Warnings.Count, 2);
            Assert.Less(report.PacingScore, 100);
        }
    }
}
