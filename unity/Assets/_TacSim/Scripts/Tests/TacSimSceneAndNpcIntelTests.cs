using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimSceneAndNpcIntelTests
    {
        [Test]
        public void CommandBuildersAndSilentQueryRulesAreSafe()
        {
            Assert.AreEqual("+recap", TacSimSceneCommands.BuildRecapCommand(null));
            Assert.AreEqual("+recap/archive 2", TacSimSceneCommands.BuildRecapCommand(2));
            Assert.AreEqual("+npc/relationship Ilse", TacSimSceneCommands.BuildNpcRelationshipCommand("Ilse="));
            Assert.AreEqual("+npc/lore Ilse=ceres charter", TacSimSceneCommands.BuildNpcLoreCommand("Ilse", "ceres\ncharter"));
            Assert.IsNull(TacSimSceneCommands.BuildNpcLoreCommand("Ilse", " "));

            // The window asks a feed for the scene and the intel, so a player who types one gets the whole answer in the log.
            foreach (string typed in new[] { "+scene", "+timestop/who", "+timestop", "+timestop/next", "+intel", "+intel Dante", "+intel/clear" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), typed);
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+recap"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+recap/archive 0"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+npc/relationship Ilse"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+npc/lore Ilse=charter"));
        }

        [Test]
        public void SceneIntelModalTab5AsksForRelationshipAndLore()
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
