using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The bench of the Industry tab: private proving and the doctrine library (@mind/*).
    /// </summary>
    public sealed class TacSimMindBenchTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("@mind/doctrine Hunter", TacSimEconomyParsers.FormatMindDoctrineCommand("hunter"));
            Assert.AreEqual("@mind/doctrine", TacSimEconomyParsers.FormatMindDoctrineCommand());
            Assert.AreEqual("@mind/prove \"my scout@2\" VS Standard/Hunter 32 HOLD 3v3 SEED 42",
                TacSimEconomyParsers.FormatMindProveCommand("my scout@2", "Standard/Hunter", 31, "HOLD", 3, "42"));
            Assert.AreEqual("@mind/cancel 9", TacSimEconomyParsers.FormatMindCancelCommand("9"));
            Assert.AreEqual("@mind/forget 9", TacSimEconomyParsers.FormatMindForgetCommand("9"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/doctrine Hunter"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@mind/file scout@4=Belt Scout"));
        }

        [Test]
        public void EconomyPanels_DispatchesProvingAndEnforcesTwoClickConfirms()
        {
            var root = new GameObject("WaveONRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                hud.ShowLoginOverlay(false);
                hud.BindTradeState(new TacSim.World.TacSimTradeAndShipState());
                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                var panels = hud.EconomyPanels;
                panels.SetBenchOpen(true);
                Assert.IsTrue(panels.IsBenchOpen);

                panels.SetBenchInputsForTests(
                    draftName: "scout",
                    opponent: "Standard/Hunter",
                    proveGames: 30,
                    proveScenarioIndex: 2, // HOLD
                    proveTeamSize: 2,
                    doctrineIndex: 4); // Hunter

                int beforeProve = emitted.Count;
                Assert.IsTrue(panels.TriggerBenchActionForTests("mind_prove"));
                Assert.AreEqual(beforeProve, emitted.Count);
                Assert.IsTrue(panels.TriggerBenchActionForTests("mind_prove"));
                Assert.AreEqual("@mind/prove scout VS Standard/Hunter 30 HOLD 2v2", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerBenchActionForTests("mind_doctrine"));
                Assert.AreEqual("@mind/doctrine Hunter", emitted[emitted.Count - 1]);

                BookFeed.Give(panels, TradeTerminalTab.Industry, ("runs", JsonNode.Parse(@"[
                    {""run"":10,""state"":""running"",""games"":20,""charged_unit_ms"":66000,""can_cancel"":true,""can_forget"":false},
                    {""run"":9,""state"":""complete"",""games"":30,""charged_unit_ms"":255000,""can_cancel"":false,""can_forget"":true}]")));
                Assert.AreEqual(2, panels.ParsedMindProvingRunCount);
                Assert.IsFalse(panels.TriggerBenchActionForTests("run_cancel", "9"), "a run that is over takes no cancel");
                Assert.IsFalse(panels.TriggerBenchActionForTests("run_forget", "10"), "and one that runs is not forgotten");

                int beforeCancel = emitted.Count;
                Assert.IsTrue(panels.TriggerBenchActionForTests("run_cancel", "10"));
                Assert.AreEqual(beforeCancel, emitted.Count);
                Assert.IsTrue(panels.TriggerBenchActionForTests("run_cancel", "10"));
                Assert.AreEqual("@mind/cancel 10", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
