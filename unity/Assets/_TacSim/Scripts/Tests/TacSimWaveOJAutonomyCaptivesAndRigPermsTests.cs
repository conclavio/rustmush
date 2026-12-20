using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OJ: Ship & Rig Autonomy Posture (+ship/posture, +tv/<n> posture),
    /// Mind-Guided Rig Launch (+tv/<n>/launch mind=... [org=...] [go]),
    /// Internal Bay Hatch & Rig Cab Boarding (+tv/bay, +tv/<n> board|leave, +focus, @station/handoff),
    /// Occator Operational Loan Permissions (+tv/<n>/permissions [go]),
    /// and Ship Captives Desk (+ship/captives, +ship/release <who>).
    /// </summary>
    public sealed class TacSimWaveOJAutonomyCaptivesAndRigPermsTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndRejectInvalidInputs()
        {
            Assert.AreEqual("+ship/posture", TacSimEconomyParsers.FormatShipPostureCommand());
            Assert.AreEqual("+ship/posture guard", TacSimEconomyParsers.FormatShipPostureCommand("GUARD"));
            Assert.AreEqual("+ship/posture", TacSimEconomyParsers.FormatShipPostureCommand("invalid"));

            Assert.AreEqual("+tv/2 posture", TacSimEconomyParsers.FormatTvPostureCommand(2));
            Assert.AreEqual("+tv/2 posture hold", TacSimEconomyParsers.FormatTvPostureCommand(2, "hold"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatTvPostureCommand(0, "hold"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatTvPostureCommand(5, "hold"));

            Assert.AreEqual("+tv/1/launch mind=filed:42 org=house_kestrel", TacSimEconomyParsers.FormatTvLaunchMindCommand(1, "42", "house_kestrel", false));
            Assert.AreEqual("+tv/1/launch mind=draft:Escort_v2 go", TacSimEconomyParsers.FormatTvLaunchMindCommand(1, "draft:Escort_v2", null, true));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatTvLaunchMindCommand(1, "bad mind", null, true));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatTvLaunchMindCommand(1, "filed:42", "bad org", true));

            Assert.AreEqual("+tv/3/permissions", TacSimEconomyParsers.FormatTvPermissionsCommand(3, false));
            Assert.AreEqual("+tv/3/permissions go", TacSimEconomyParsers.FormatTvPermissionsCommand(3, true));
            Assert.AreEqual("+tv/bay in", TacSimEconomyParsers.FormatTvBayAccessCommand(true));
            Assert.AreEqual("+tv/bay out", TacSimEconomyParsers.FormatTvBayAccessCommand(false));
            Assert.AreEqual("+tv/2 board", TacSimEconomyParsers.FormatTvBoardCommand(2));
            Assert.AreEqual("+tv/2 leave", TacSimEconomyParsers.FormatTvLeaveCommand(2));
            Assert.AreEqual("+ship/captives", TacSimEconomyParsers.FormatShipCaptivesCommand());
            Assert.AreEqual("+ship/release #905", TacSimEconomyParsers.FormatShipReleaseCaptiveCommand("905"));
            Assert.AreEqual("+focus #88/helm", TacSimEconomyParsers.FormatStationFocusCommand("88", "helm"));
            Assert.AreEqual("@station/handoff #88/helm", TacSimEconomyParsers.FormatStationHandoffCommand("88", "helm"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/captives"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/posture"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+ship/posture guard"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/1/permissions"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/1/permissions go"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/2 posture"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/2 posture hold"));
        }

        [Test]
        public void Parser_ExtractsPosturesRelayStatusLoansCabConsoleAndCaptives()
        {
            var desk = TacSimEconomyParsers.ParseAutonomyAndCaptivesLines(new[]
            {
                "M/V Kestrel now holds GUARD.",
                "Your order reaches Rig 1 over the relay: it now holds HOLD.",
                "Your order does not reach Rig 2: the relay to it is jammed. It still holds RETURN.",
                "Occator offers rig 2 operational loans while this exact lease is active: operate/crew and command with onward delegation; deploy and recover/load without it. No title or refit right and no additional charge. To request the agreement, type: +tv/2/permissions go",
                "Rig 1 loan 701: unit.operate_crew allowed now; delegable within this lease.",
                "Rig 1 loan 702: unit.deploy inactive; no onward delegation.",
                "You are at rig 1's helm console. Choose +focus #88/helm then @station/handoff #88/helm to request control.",
                "Vex Orlov (#905): held aboard the M/V Kestrel, injured, for 14 IC h."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual("M/V Kestrel", desk.ShipUnitName);
            Assert.AreEqual("GUARD", desk.ShipPosture);
            Assert.AreEqual(2, desk.RigPostures.Count);
            Assert.AreEqual("relayed", desk.RigPostures[0].Delivery);
            Assert.AreEqual("HOLD", desk.RigPostures[0].Posture);
            Assert.AreEqual("jammed", desk.RigPostures[1].Delivery);
            Assert.AreEqual("RETURN", desk.RigPostures[1].Posture);
            Assert.IsNotNull(desk.PendingLoanOffer);
            Assert.AreEqual("+tv/2/permissions go", desk.PendingLoanOffer.AcceptCommand);
            Assert.AreEqual(2, desk.RigLoans.Count);
            Assert.IsTrue(desk.RigLoans[0].Allowed);
            Assert.IsTrue(desk.RigLoans[0].Delegable);
            Assert.IsFalse(desk.RigLoans[1].Allowed);
            Assert.IsNotNull(desk.ActiveCabConsole);
            Assert.AreEqual("+focus #88/helm", desk.ActiveCabConsole.FocusCommand);
            Assert.AreEqual("@station/handoff #88/helm", desk.ActiveCabConsole.HandoffCommand);
            Assert.AreEqual(1, desk.Captives.Count);
            Assert.AreEqual("injured", desk.Captives[0].Condition);
            Assert.AreEqual("+ship/release #905", desk.Captives[0].ReleaseCommand);
        }

        [Test]
        public void EconomyPanels_RendersAutonomyDeskAndEnforcesTwoClickConfirms()
        {
            var root = new GameObject("WaveOJRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetAutonomyAndCaptivesOpen(true);
                Assert.IsTrue(panels.IsAutonomyAndCaptivesOpen);

                panels.SetAutonomyInputsForTests(rigSlot: 2, launchMind: "42", launchOrg: "house_kestrel");
                // 2-click armed Mind-Guided Launch
                int beforeLaunch = emitted.Count;
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("launch_mind"));
                Assert.AreEqual(beforeLaunch, emitted.Count, "First click must arm preview only");
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("launch_mind"));
                Assert.AreEqual(beforeLaunch + 1, emitted.Count);
                Assert.AreEqual("+tv/2/launch mind=filed:42 org=house_kestrel go", emitted[emitted.Count - 1]);

                // Ingest server lines with active cab console, pending loan offer, and captive
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "M/V Kestrel holds RETURN.",
                    "You are at rig 2's helm console. Choose +focus #91/helm then @station/handoff #91/helm to request control.",
                    "Occator offers rig 2 operational loans while this exact lease is active: operate/crew and command with onward delegation; deploy and recover/load without it. No title or refit right and no additional charge. To request the agreement, type: +tv/2/permissions go",
                    "Vex Orlov (#905): held aboard the M/V Kestrel, injured, for 14 IC h."
                });

                Assert.IsTrue(panels.HasActiveCabConsole);
                Assert.AreEqual(1, panels.ParsedCaptiveCount);

                // 1-click cab focus and handoff
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("cab_focus"));
                Assert.AreEqual("+focus #91/helm", emitted[emitted.Count - 1]);
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("cab_handoff"));
                Assert.AreEqual("@station/handoff #91/helm", emitted[emitted.Count - 1]);

                // 2-click confirm on Occator loans & captive release
                int beforeLoans = emitted.Count;
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("accept_loans"));
                Assert.AreEqual(beforeLoans, emitted.Count);
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("accept_loans"));
                Assert.AreEqual("+tv/2/permissions go", emitted[emitted.Count - 1]);

                int beforeRelease = emitted.Count;
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("release_captive", "905"));
                Assert.AreEqual(beforeRelease, emitted.Count);
                Assert.IsTrue(panels.TriggerAutonomyActionForTests("release_captive", "905"));
                Assert.AreEqual("+ship/release #905", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
