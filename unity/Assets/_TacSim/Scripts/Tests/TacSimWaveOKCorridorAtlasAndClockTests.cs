using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OK: Corridor Hazard, Interdiction & Domain Promotion Atlas (@corridor/show|rules|domain),
    /// and World Time Rate & Public Rules Pack Inspector (@tacsim/time show, @tacsim/pack list|show).
    /// </summary>
    public sealed class TacSimWaveOKCorridorAtlasAndClockTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizeInputs()
        {
            Assert.AreEqual("@corridor/show ceres_stickney", TacSimEconomyParsers.FormatCorridorShowCommand("ceres_stickney"));
            Assert.AreEqual("@corridor/rules ceres_stickney", TacSimEconomyParsers.FormatCorridorRulesCommand("ceres_stickney"));
            Assert.AreEqual("@corridor/domain ceres_stickney", TacSimEconomyParsers.FormatCorridorDomainCommand("ceres_stickney"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatCorridorShowCommand("bad route"));

            Assert.AreEqual("@tacsim/time show", TacSimEconomyParsers.FormatWorldTimeShowCommand());
            Assert.AreEqual("@tacsim/pack list", TacSimEconomyParsers.FormatRulesPackListCommand());
            Assert.AreEqual("@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney",
                TacSimEconomyParsers.FormatRulesPackShowCommand("tacsim.lane.ceres_phobos@1", "ceres_stickney"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/show ceres_stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/rules ceres_stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@corridor/domain ceres_stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/time show"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack list"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@tacsim/pack show tacsim.lane.ceres_phobos@1"));
        }

        [Test]
        public void EconomyPanels_AsksForTheAtlasOnAPressAndShowsTheServersWords()
        {
            var root = new GameObject("WaveOKRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                hud.OpenTradeAndSailingModal("INDUSTRY", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                emitted.Clear();
                System.Array.Find(root.GetComponentsInChildren<UnityEngine.UI.Button>(true),
                    b => b.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text == "Atlas/Clock").onClick.Invoke();
                Assert.IsTrue(panels.IsCorridorAtlasOpen);
                CollectionAssert.IsEmpty(emitted, "the desk waits for a press");

                panels.SetCorridorAtlasInputsForTests(
                    routeId: "ceres_stickney",
                    packRef: "tacsim.lane.ceres_phobos@1 ceres_stickney_direct");

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("rules"));
                Assert.AreEqual("@corridor/rules ceres_stickney", emitted[emitted.Count - 1]);
                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("time"));
                Assert.AreEqual("@tacsim/time show", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCorridorAtlasActionForTests("pack_show"));
                Assert.AreEqual("@tacsim/pack show tacsim.lane.ceres_phobos@1 ceres_stickney_direct", emitted[emitted.Count - 1]);

                foreach (string line in new[]
                {
                    "Corridor ceres_stickney: interdicted.",
                    "  leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception"
                })
                    hud.AppendModalResponseLine(line);
                Assert.IsTrue(System.Array.Exists(root.GetComponentsInChildren<UnityEngine.UI.Text>(true),
                    x => x.text.Contains("Corridor ceres_stickney: interdicted.\n  leg 1: hazard 4")), "the reply shows as it came");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
