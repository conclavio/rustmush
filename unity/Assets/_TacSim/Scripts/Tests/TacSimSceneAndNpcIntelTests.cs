using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSceneAndNpcIntelTests
    {
        [Test]
        public void ParsesSceneRecapIntelRelationshipAndLore()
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
                "Recap of Docking Bay Confrontation (scene #42) — as you witnessed it:\n" +
                "  (… 4 earlier event(s) are in the archive: +recap/archive …)\n" +
                "  Elena Vance said, \"Hold the clamps.\""));
            Assert.IsTrue(state.Snapshot.RecapHasOlderArchive);
            Assert.AreEqual(1, state.Snapshot.RecapLines.Count);

            Assert.IsTrue(state.IngestOutput(
                "Your intel log — 2 records, newest first:\n" +
                "    3m ago  Dante [arrival] in Exchange Hall: arrived from West Airlock  (Maren)  [to Free Traders]\n" +
                "   12m ago  Rook [speech]: mentioned Stickney ore  (Dockhand)"));
            Assert.AreEqual(2, state.Snapshot.IntelRecords.Count);
            Assert.AreEqual("Dante", state.Snapshot.IntelRecords[0].Subject);
            Assert.AreEqual("Exchange Hall", state.Snapshot.IntelRecords[0].Room);
            Assert.AreEqual("Free Traders", state.Snapshot.IntelRecords[0].FactionPool);

            state.PrepareRelationshipQuery("Ilse Oduya-Brandt");
            Assert.IsTrue(state.IngestOutput(
                "Your relationship with this NPC:\n" +
                "Familiarity: known.\n" +
                "Trust: guarded.\n" +
                "Disposition: warm.\n" +
                "Public standing with Ceres Registry: respected. Use +standing for details.\n" +
                "Personal feelings and public reputation are separate; neither grants permissions."));
            Assert.IsTrue(state.Snapshot.Relationship.HasData);
            Assert.AreEqual("known", state.Snapshot.Relationship.Familiarity);
            Assert.AreEqual("guarded", state.Snapshot.Relationship.Trust);
            Assert.AreEqual("warm", state.Snapshot.Relationship.Disposition);
            Assert.AreEqual("Ceres Registry", state.Snapshot.Relationship.FactionName);
            Assert.AreEqual("respected", state.Snapshot.Relationship.FactionStandingBand);

            state.PrepareLoreQuery("Ilse Oduya-Brandt", "ceres charter");
            Assert.IsTrue(state.IngestOutput("ceres charter: Founded after the third belt compact."));
            Assert.AreEqual(1, state.Snapshot.LoreLines.Count);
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
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+recap"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+recap/archive 0"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+intel"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+intel Dante"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+intel/clear"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+npc/relationship Ilse"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+npc/lore Ilse=charter"));
        }

        [Test]
        public void SceneIntelModalTab5RendersIntelRelationshipAndLore()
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

                Assert.IsTrue(modal.QueryNpcRelationshipForTests("Ilse"));
                modal.IngestServerOutput(
                    "Your intel log — 1 record, newest first:\n" +
                    "    2m ago  Dante [arrival] in Exchange Hall: arrived  (Maren)\n" +
                    "Your relationship with this NPC:\n" +
                    "Familiarity: known.\n" +
                    "Trust: high.\n" +
                    "Disposition: warm.",
                    null);

                Assert.IsTrue(modal.IntelLogSnapshot.Contains("Dante"));
                Assert.IsTrue(modal.NpcRelationshipSnapshot.Contains("high"));

                sent.Clear();
                Assert.IsTrue(modal.QueryNpcLoreForTests("Ilse", "ceres charter"));
                Assert.AreEqual("+npc/lore Ilse=ceres charter", sent[0]);
                modal.IngestServerOutput("ceres charter: Freeport treaty rules.", null);
                Assert.IsTrue(modal.NpcLoreSnapshot.Contains("Freeport treaty rules."));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
