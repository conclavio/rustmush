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
    /// Wave OP: the commands of the declared operations. The desk is in `TacSimPortFeedOperationsTests`.
    /// </summary>
    public sealed class TacSimWaveOPOperationsTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntax_AndNoAnswerIsHidden()
        {
            Assert.AreEqual("@op/declare Secure Kirkwood Relay", TacSimEconomyParsers.FormatOpDeclareCommand("Secure Kirkwood Relay"));
            Assert.AreEqual("@op/terms op4/bond=12:50000", TacSimEconomyParsers.FormatOpTermsCommand("op4", "bond", "12:50000"));
            Assert.AreEqual("@op/activate op4", TacSimEconomyParsers.FormatOpActivateCommand("4"));
            Assert.AreEqual("@op/join op4=#88", TacSimEconomyParsers.FormatOpJoinCommand("op4", "88"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatOpJoinCommand("op4", "fm7"));
            Assert.AreEqual("@op/withdraw op4=#88", TacSimEconomyParsers.FormatOpWithdrawCommand("op4", "88"));
            Assert.AreEqual("@op/resolve op4=failure", TacSimEconomyParsers.FormatOpConcedeFailureCommand("op4"));
            Assert.AreEqual("@op/resolve op4=abort", TacSimEconomyParsers.FormatOpDropCommand("op4"));
            // The server takes an objective of 240 bytes.
            Assert.AreEqual("@op/declare " + new string('x', 240), TacSimEconomyParsers.FormatOpDeclareCommand(new string('x', 240)));

            foreach (string command in new[] { "@op/list", "@op/show op4", "@op/brief op4", "@op/full op4" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(command), command);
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
                CollectionAssert.IsEmpty(sent);

                foreach (var (command, answer) in new[]
                {
                    ("@formation/list", "No formations exist."),
                    ("@formation/show fm7", "Formation fm7: lance in scope 3, 2 member(s), parent fm2."),
                    ("+market/sell #412=#88", "Offered. Contract #551 already holds the vendor's payment. Accept it (@contract/accept #551), then hand the goods over with @vault/deposit."),
                    ("@op/list", "No operations are declared."),
                    ("@op/full op4", "Operation op4 declared by #42: window 1000-2000, notice 500."),
                    ("@force/create lance=1", "Permission denied.")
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
