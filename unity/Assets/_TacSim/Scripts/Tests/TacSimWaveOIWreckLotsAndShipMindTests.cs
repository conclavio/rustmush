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
            Assert.AreEqual("@salvage/status", TacSimEconomyParsers.FormatInvSalvageStatusCommand());
            Assert.AreEqual("@salvage/status #412", TacSimEconomyParsers.FormatInvSalvageStatusCommand("412"));
            Assert.AreEqual("@salvage/recover 412/7/lot#00000000000000a9=9", TacSimEconomyParsers.FormatInvSalvageRecoverCommand("#412", "#7", "00000000000000a9", "#9"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatInvSalvageRecoverCommand("412", "7", "00000000000000a9", "7"));

            Assert.AreEqual("@inv/show 9", TacSimEconomyParsers.FormatInvShowCommand("#9"));
            Assert.AreEqual("@inv/show 9 after=cur_abc", TacSimEconomyParsers.FormatInvShowCommand("9", "cur_abc"));
            Assert.AreEqual("@inv/reservations 9", TacSimEconomyParsers.FormatInvReservationsCommand("#9"));
            Assert.AreEqual("@inv/reservations 9 after=cur_xyz", TacSimEconomyParsers.FormatInvReservationsCommand("9", "cur_xyz"));

            var desk = TacSimEconomyParsers.ParseWreckAndLedgerLines(new[]
            {
                "Wreck #412 (in #305): endpoint 7 — @salvage/recover 412/7/<lot>=<endpoint>",
                "vault#9 — Active",
                "  tacsim:metals — 2 held reservation(s)",
                "  … 64 records visited and more remain; continue with @inv/show 9 after=cur_abc",
                "Reservations at vault#9:",
                "  tacsim:metals 12 × 0123abcd — Held",
                "  … 64 records visited and more remain; continue with @inv/reservations 9 after=cur_xyz"
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(1, desk.WreckSites.Count);
            Assert.AreEqual("@inv/lots 7", desk.WreckSites[0].ListLotsCommand);
            Assert.AreEqual("Vault #9 — Active", desk.EndpointHeader);
            Assert.AreEqual(1, desk.PoolRows.Count);
            Assert.AreEqual(2, desk.PoolRows[0].HeldReservations);
            Assert.AreEqual("cur_abc", desk.PoolNextAfter);
            Assert.AreEqual(1, desk.Reservations.Count);
            Assert.AreEqual("0123abcd", desk.Reservations[0].ReservationHex);
            Assert.AreEqual("cur_xyz", desk.ReservationsNextAfter);
        }

        [Test]
        public void Sanitizer_ClassifiesWaveOIReadOnlyVsMutatingCommands()
        {
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@salvage/status"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@salvage/status #412"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@inv/show 9"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@inv/reservations 9"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/mind"), "its desk reads a feed");

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/mind filed:21 go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/mind off go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@salvage/recover 412/7/lot#00000000000000a9=9"));
        }

        [Test]
        public void EconomyPanels_DispatchesWaveOIShipMindWreckRecoveryAndLedgerWorkflows()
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

                panels.SetWreckInputsForTests(
                    wreckId: "412",
                    wreckFromEp: "7",
                    wreckLotId: "00000000000000a9",
                    wreckToEp: "9",
                    ledgerEp: "9");

                // 2-click armed @salvage/recover
                int beforeRec = sent.Count;
                Assert.IsTrue(panels.TriggerWreckActionForTests("recover_lot"));
                Assert.AreEqual(beforeRec, sent.Count);
                Assert.IsTrue(panels.TriggerWreckActionForTests("recover_lot"));
                Assert.AreEqual("@salvage/recover 412/7/lot#00000000000000a9=9", sent[sent.Count - 1]);

                // 1-click ledger queries
                Assert.IsTrue(panels.TriggerWreckActionForTests("inv_show"));
                Assert.AreEqual("@inv/show 9", sent[sent.Count - 1]);
                Assert.IsTrue(panels.TriggerWreckActionForTests("inv_res"));
                Assert.AreEqual("@inv/reservations 9", sent[sent.Count - 1]);

                // Feed authoritative replies and verify wreck sites + reservations
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Wreck #412 (in #305): endpoint 7 — @salvage/recover 412/7/<lot>=<endpoint>",
                    "Reservations at vault#9:",
                    "  tacsim:metals 12 × 0123abcd — Held"
                });

                Assert.AreEqual(1, panels.ParsedWreckSiteCount);
                Assert.AreEqual(1, panels.ParsedInvReservationCount);

                panels.ResetSessionState();
                Assert.IsFalse(panels.IsWreckAndLedgerOpen);
                Assert.AreEqual(0, panels.ParsedWreckSiteCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
