using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOIWreckLotsAndShipMindTests
    {
        [Test]
        public void Parsers_FormatWreckSalvageInvLedgerAndShipMindCommands_AndParseServerReplies()
        {
            Assert.AreEqual("lot#00000000000000a9", TacSimEconomyParsers.NormalizeInventoryLotId("00000000000000a9"));
            Assert.AreEqual("@salvage/recover 412/7/lot#00000000000000a9=9", TacSimEconomyParsers.FormatInvSalvageRecoverCommand("#412", "#7", "00000000000000a9", "#9"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatInvSalvageRecoverCommand("412", "7", "00000000000000a9", "7"));

            Assert.AreEqual("@inv/show 9", TacSimEconomyParsers.FormatInvShowCommand("#9"));
            Assert.AreEqual("@inv/reservations 9", TacSimEconomyParsers.FormatInvReservationsCommand("#9"));

            Assert.AreEqual("+ship/mind", TacSimEconomyParsers.FormatShipMindStatusCommand());
            Assert.AreEqual("+ship/mind filed:21 org=house_kestrel", TacSimEconomyParsers.FormatShipMindSealCommand("21", "house_kestrel", false));
            Assert.AreEqual("+ship/mind filed:21 org=house_kestrel go", TacSimEconomyParsers.FormatShipMindSealCommand("21", "house_kestrel", true));
            Assert.AreEqual("+ship/mind off", TacSimEconomyParsers.FormatShipMindUnsealCommand(false));
            Assert.AreEqual("+ship/mind off go", TacSimEconomyParsers.FormatShipMindUnsealCommand(true));

            var desk = TacSimEconomyParsers.ParseWreckAndLedgerLines(new[]
            {
                "Vanguard-IV is sealed aboard the M/V Kestrel under license 21, at Class II."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual("sealed", desk.ShipMind.State);
            Assert.IsTrue(desk.ShipMind.RefitBlocked);
            Assert.AreEqual("21", desk.ShipMind.LicenseId);
            Assert.AreEqual("II", desk.ShipMind.CoreClass);
        }

        [Test]
        public void Sanitizer_ClassifiesWaveOIReadOnlyVsMutatingCommands()
        {
            // What a player presses to read shows in the log.
            foreach (string cmd in new[] { "@salvage/status", "@inv/show 9", "@inv/reservations 9", "@vault/list", "@vault/show #7" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(cmd), cmd);
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/mind"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/mind filed:21 go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/mind off go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@salvage/recover 412/7/lot#00000000000000a9=9"));
        }

        [Test]
        public void EconomyPanels_DispatchesWaveOIShipMindWorkflows()
        {
            var root = new GameObject("WaveOIWreckMindHudTestRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetWreckAndLedgerOpen(true);
                Assert.IsTrue(panels.IsWreckAndLedgerOpen);

                panels.SetShipMindInputsForTests("21", "house_kestrel");

                // 2-click armed +ship/mind seal (with org=) and unseal
                int beforeSeal = sent.Count;
                Assert.IsTrue(panels.TriggerShipMindActionForTests("seal_mind"));
                Assert.AreEqual(beforeSeal, sent.Count);
                Assert.IsTrue(panels.TriggerShipMindActionForTests("seal_mind"));
                Assert.AreEqual("+ship/mind filed:21 org=house_kestrel go", sent[sent.Count - 1]);

                int beforeUnseal = sent.Count;
                Assert.IsTrue(panels.TriggerShipMindActionForTests("unseal_mind"));
                Assert.AreEqual(beforeUnseal, sent.Count);
                Assert.IsTrue(panels.TriggerShipMindActionForTests("unseal_mind"));
                Assert.AreEqual("+ship/mind off go", sent[sent.Count - 1]);

                // Feed authoritative replies and verify refit-blocked status
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Vanguard-IV is sealed aboard the M/V Kestrel under license 21, at Class II."
                });

                Assert.IsTrue(panels.IsShipMindRefitBlocked);

                panels.ResetSessionState();
                Assert.IsFalse(panels.IsWreckAndLedgerOpen);
                Assert.IsFalse(panels.IsShipMindRefitBlocked);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
