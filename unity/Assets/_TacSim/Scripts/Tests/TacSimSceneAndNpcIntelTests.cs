using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSceneAndNpcIntelTests
    {
        [Test]
        public void ParsesSceneAndIntel()
        {
            var state = new TacSimSceneAndNpcIntelState();
            Assert.IsTrue(state.IngestOutput(
                "Docking Bay Confrontation (scene #42) — active\n" +
                "Round 2 — it is Elena Vance's turn.\n" +
                "Participants (turn order):\n" +
                "  Elena Vance <=\n" +
                "  Captain Rook\n" +
                "Consent:\n" +
                "  rewind: 1 agree"));

            Assert.IsTrue(state.Snapshot.InScene);
            Assert.AreEqual("42", state.Snapshot.SceneId);
            Assert.AreEqual(2, state.Snapshot.SceneRound);
            Assert.AreEqual(2, state.Snapshot.Participants.Count);
            Assert.IsTrue(state.Snapshot.Participants[0].IsCurrentTurn);
            Assert.AreEqual(1, state.Snapshot.ConsentLines.Count);

            Assert.IsTrue(state.IngestOutput(
                "Your intel log — 2 records, newest first:\n" +
                "    3m ago  Dante [arrival] in Exchange Hall: arrived from West Airlock  (Maren)  [to Free Traders]\n" +
                "   12m ago  Rook [speech]: mentioned Stickney ore  (Dockhand)"));
            Assert.AreEqual(2, state.Snapshot.IntelRecords.Count);
            Assert.AreEqual("Dante", state.Snapshot.IntelRecords[0].Subject);
            Assert.AreEqual("Exchange Hall", state.Snapshot.IntelRecords[0].Room);
            Assert.AreEqual("Free Traders", state.Snapshot.IntelRecords[0].FactionPool);
        }

        [Test]
        public void CommandBuildersAndSilentQueryRulesAreSafe()
        {
            Assert.AreEqual("+timestop", TacSimSceneAndNpcIntelState.BuildTimestopCommand(null));
            Assert.AreEqual("+timestop/next", TacSimSceneAndNpcIntelState.BuildTimestopCommand("next"));
            Assert.AreEqual("+recap", TacSimSceneAndNpcIntelState.BuildRecapCommand(null));
            Assert.AreEqual("+recap/archive 2", TacSimSceneAndNpcIntelState.BuildRecapCommand(2));
            Assert.AreEqual("+intel", TacSimSceneAndNpcIntelState.BuildIntelQueryCommand(null));
            Assert.AreEqual("+intel Dante", TacSimSceneAndNpcIntelState.BuildIntelQueryCommand("Dante"));
            Assert.AreEqual("+intel/clear", TacSimSceneAndNpcIntelState.BuildIntelClearCommand());
            Assert.AreEqual("+npc/relationship Ilse", TacSimSceneAndNpcIntelState.BuildNpcRelationshipCommand("Ilse="));
            Assert.AreEqual("+npc/lore Ilse=ceres charter", TacSimSceneAndNpcIntelState.BuildNpcLoreCommand("Ilse", "ceres\ncharter"));
            Assert.IsNull(TacSimSceneAndNpcIntelState.BuildNpcLoreCommand("Ilse", " "));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+scene"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+scene/outcome row=sub"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+timestop/who"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+timestop"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+timestop/next"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+recap"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+recap/archive 0"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+intel"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+intel Dante"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+intel/clear"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+npc/relationship Ilse"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+npc/lore Ilse=charter"));
        }

        [Test]
        public void SceneIntelModalTab5RendersIntelAndAsksForRelationshipAndLore()
        {
            var host = new GameObject("WaveTModalHost");
            try
            {
                var modal = host.AddComponent<TacSimSceneAndIntelModal>();
                var sent = new List<string>();
                modal.OnCommandRequested += cmd => sent.Add(cmd);
                modal.BuildUi(host.transform, null);
                modal.SetOpen(true);
                modal.SelectTab(SceneIntelTab.NpcIntel);

                modal.IngestServerOutput(
                    "Your intel log — 1 record, newest first:\n" +
                    "    2m ago  Dante [arrival] in Exchange Hall: arrived  (Maren)",
                    null);
                Assert.IsTrue(modal.IntelLogSnapshot.Contains("Dante"));

                sent.Clear();
                Assert.IsTrue(modal.QueryNpcRelationshipForTests("Ilse"));
                Assert.AreEqual("+npc/relationship Ilse", sent[0]);

                sent.Clear();
                Assert.IsTrue(modal.QueryNpcLoreForTests("Ilse", "ceres charter"));
                Assert.AreEqual("+npc/lore Ilse=ceres charter", sent[0]);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
