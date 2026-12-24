using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OP: Declared Operations (@op/*).
    /// </summary>
    public sealed class TacSimWaveOPOperationsTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("@op/list", TacSimEconomyParsers.FormatOpListCommand());
            Assert.AreEqual("@op/full op4", TacSimEconomyParsers.FormatOpShowCommand("4", "full"));
            Assert.AreEqual("@op/declare Secure Kirkwood Relay", TacSimEconomyParsers.FormatOpDeclareCommand("Secure Kirkwood Relay"));
            Assert.AreEqual("@op/terms op4/bond=12:50000", TacSimEconomyParsers.FormatOpTermsCommand("op4", "bond", "12:50000"));
            Assert.AreEqual("@op/activate op4", TacSimEconomyParsers.FormatOpActivateCommand("4"));
            Assert.AreEqual("@op/join op4=#88", TacSimEconomyParsers.FormatOpJoinCommand("op4", "88"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatOpJoinCommand("op4", "fm7"));
            Assert.AreEqual("@op/withdraw op4=#88", TacSimEconomyParsers.FormatOpWithdrawCommand("op4", "88"));
            Assert.AreEqual("@op/resolve op4=failure", TacSimEconomyParsers.FormatOpConcedeFailureCommand("op4"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@op/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@op/full op4"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@op/activate op4"));
        }

        [Test]
        public void Parser_ExtractsDeclaredOpsAndDefenderNotice()
        {
            var desk = TacSimEconomyParsers.ParseCampaignForcesAndOpsLines(new[]
            {
                "Operation op4 declared by #42: window 1000-2000, notice 500.",
                "State: Declared.",
                "Objective: Secure Kirkwood Relay.",
                "Participants: 2 of 32.",
                "Legal targets: relay, escort.",
                "Stakes: 1.",
                "Bond: reserved on account #12 (not yet placed).",
                "Operation op5: window 3000-4000, notice 2500.",
                "You are entitled to defend within that window. No further detail is disclosed."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(2, desk.Operations.Count);
            Assert.AreEqual("@op/activate op4", desk.Operations[0].ActivateCommand);
            Assert.AreEqual(string.Empty, desk.Operations[0].ConcedeCommand);
            Assert.IsTrue(desk.Operations[0].BondText.Contains("account #12"));
            Assert.IsTrue(desk.Operations[1].NoticeOnly);
        }

        [Test]
        public void EconomyPanels_DispatchesOpsWithTwoClickConfirms()
        {
            var root = new GameObject("WaveOPRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetCampaignForcesOpsOpen(true);
                Assert.IsTrue(panels.IsCampaignForcesOpsOpen);

                panels.SetCampaignForcesOpsInputsForTests(
                    opObjective: "Secure Kirkwood Relay",
                    opId: "op4",
                    opTermFieldIndex: 7, // bond
                    opTermValue: "12:50000",
                    opJoinTarget: "87",
                    opWithdrawUnit: "88");

                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_set_term"));
                Assert.AreEqual("@op/terms op4/bond=12:50000", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_join"));
                Assert.AreEqual("@op/join op4=#87", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Operation op4 declared by #42: window 1000-2000, notice 500.",
                    "State: Declared.",
                    "Objective: Secure Kirkwood Relay.",
                    "Operation op6 declared by #42: window 5000-6000, notice 4000.",
                    "State: Running."
                });

                Assert.AreEqual(2, panels.ParsedCampaignOperationCount);

                int beforeAct = emitted.Count;
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_activate", "op4"));
                Assert.AreEqual(beforeAct, emitted.Count);
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_activate", "op4"));
                Assert.AreEqual("@op/activate op4", emitted[emitted.Count - 1]);

                int beforeCon = emitted.Count;
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_concede", "op6"));
                Assert.AreEqual(beforeCon, emitted.Count);
                Assert.IsTrue(panels.TriggerCampaignForcesOpsActionForTests("op_card_concede", "op6"));
                Assert.AreEqual("@op/resolve op6=failure", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>No vendor buys one object, and nobody can make a formation (Q-53-35). Their commands still answer.</summary>
        [Test]
        public void TheTradeWindow_HasNoFormationsAndSellsNoObjectToAVendor_AndTheirCommandsStillAnswer()
        {
            Time.unscaledTime += 60f;
            var root = new GameObject("NoFormationsRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                coord.Hud.OpenTradeAndSailingModal("INDUSTRY", openSailingTab: false);
                coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                var window = coord.Hud.EconomyPanels.IndustryTabBody;
                string Label(Button b) => b.GetComponentInChildren<Text>(true)?.text ?? string.Empty;

                Time.unscaledTime += 60f;
                window.GetComponentsInChildren<Button>(true).First(b => Label(b) == "Operations").onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "@op/list" }, sent);

                // The window's own query still waits.
                foreach (var (command, answer) in new[]
                {
                    ("@formation/list", "No formations exist."),
                    ("@formation/show fm7", "Formation fm7: lance in scope 3, 2 member(s), parent fm2."),
                    ("+market/sell #412=#88", "Offered. Contract #551 already holds the vendor's payment. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit.")
                })
                {
                    coord.ExecutePlayerCommand(command);
                    coord.SimulateServerSystemLineForTests(answer);
                    StringAssert.Contains(answer, coord.Hud.ChatLogSnapshot);
                }

                CollectionAssert.IsEmpty(window.GetComponentsInChildren<Button>(true).Select(Label).Intersect(new[] { "Forces/Ops", "Formations", "DETACH", "Sell Custody" }));
                CollectionAssert.IsEmpty(window.GetComponentsInChildren<Transform>(true).Select(t => t.name).Where(n => n.StartsWith("FormationCard_") || n.StartsWith("VendorCustodyOfferCard_")));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
