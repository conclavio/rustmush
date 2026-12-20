using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OO: Loss Recovery Loaner Program (@recovery/status|apply|return) &
    /// Sensor Contacts / Intel Propagation (+contacts, +contact, +order/report, @prop/envelopes).
    /// </summary>
    public sealed class TacSimWaveOOLossRecoveryAndContactsTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("@recovery/status", TacSimEconomyParsers.FormatRecoveryStatusCommand());
            Assert.AreEqual("@recovery/apply", TacSimEconomyParsers.FormatRecoveryApplyCommand());
            Assert.AreEqual("@recovery/apply freighter", TacSimEconomyParsers.FormatRecoveryApplyCommand("freighter"));
            Assert.AreEqual("@recovery/return", TacSimEconomyParsers.FormatRecoveryReturnCommand());
            Assert.AreEqual("+contacts", TacSimEconomyParsers.FormatContactsListCommand());
            Assert.AreEqual("+contact a1b2c3d4", TacSimEconomyParsers.FormatContactInspectCommand("A1B2C3D4"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatContactInspectCommand("xyz"));
            Assert.AreEqual("+order/report #55=a1b2c3d4e5f6", TacSimEconomyParsers.FormatOrderReportCommand("#55", "a1b2c3d4e5f6"));
            Assert.AreEqual("@prop/envelopes me", TacSimEconomyParsers.FormatPropEnvelopesCommand("me"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@recovery/status"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+contacts"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+contact a1b2c3d4"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@prop/envelopes me"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@recovery/apply freighter"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+order/report #55=a1b2c3d4e5f6"));
        }

        [Test]
        public void Parser_ExtractsRecoveryStateActiveLoanerContactsAndEnvelopes()
        {
            var desk = TacSimEconomyParsers.ParseRecoveryAndContactsLines(new[]
            {
                "Recovery: 3 waiting, 5 loaners out, tiers [skiff, freighter].",
                "You applied for `freighter` and are #2 in the queue.",
                "You hold loaner #120 on tier `freighter`, leased under contract #45.",
                "That loss was recorded as an approved-operation loss, so no cooldown applies to it.",
                "You are eligible (0 accessible operational assets).",
                "Your cooldown runs to IC second 95000.",
                "2 contact(s):",
                "a1b2c3d4e5f6  gen 2 rev 7  held  12s  radar  local",
                "998877665544  gen 1 rev 3  lost  stale  -  reported, 45s old",
                "#14 rev 2 Delivered hops 1/6 age 30s from Fleet Command  \"Hold orbit at Ceres\"",
                "#15 rev 1 Transmitted age 10s from You  \"Contact sighted\"",
                "4 older record(s) not shown."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(3, desk.WaitingCount);
            Assert.AreEqual(5, desk.LoanersOut);
            Assert.AreEqual(2, desk.Tiers.Count);
            Assert.AreEqual(2, desk.QueuePosition);
            Assert.IsNotNull(desk.ActiveLoaner);
            Assert.AreEqual("120", desk.ActiveLoaner.LoanerId);
            Assert.AreEqual("@contract/show 45", desk.ActiveLoaner.ContractShowCommand);
            Assert.IsTrue(desk.LossCovered);
            Assert.IsTrue(desk.Eligible);
            Assert.AreEqual("95000", desk.CooldownUntilIc);
            Assert.AreEqual(2, desk.Contacts.Count);
            Assert.AreEqual("held", desk.Contacts[0].State);
            Assert.AreEqual("lost", desk.Contacts[1].State);
            Assert.AreEqual(2, desk.Envelopes.Count);
            Assert.AreEqual("+orders/ack 14", desk.Envelopes[0].AckCommand);
            Assert.AreEqual(string.Empty, desk.Envelopes[1].AckCommand);
            Assert.AreEqual(4, desk.OlderEnvelopesHidden);
        }

        [Test]
        public void EconomyPanels_DispatchesRecoveryLoanerAndContactsWithTwoClickConfirms()
        {
            var root = new GameObject("WaveOORoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetRecoveryContactsOpen(true);
                Assert.IsTrue(panels.IsRecoveryContactsOpen);

                panels.SetRecoveryContactsInputsForTests(
                    tier: "freighter",
                    contactId: "a1b2c3d4e5f6",
                    recipient: "#55",
                    envSubject: "me");

                int beforeApply = emitted.Count;
                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("recovery_apply"));
                Assert.AreEqual(beforeApply, emitted.Count);
                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("recovery_apply"));
                Assert.AreEqual("@recovery/apply freighter", emitted[emitted.Count - 1]);

                int beforeReport = emitted.Count;
                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("contact_report"));
                Assert.AreEqual(beforeReport, emitted.Count);
                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("contact_report"));
                Assert.AreEqual("+order/report #55=a1b2c3d4e5f6", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("prop_envelopes"));
                Assert.AreEqual("@prop/envelopes me", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Recovery: 3 waiting, 5 loaners out, tiers [skiff, freighter].",
                    "You hold loaner #120 on tier `freighter`, leased under contract #45.",
                    "1 contact(s):",
                    "a1b2c3d4e5f6  gen 2 rev 7  held  12s  radar  local",
                    "#14 rev 2 Delivered hops 1/6 age 30s from Fleet Command  \"Hold orbit at Ceres\""
                });

                Assert.IsTrue(panels.HasActiveRecoveryLoaner);
                Assert.AreEqual(1, panels.ParsedSensorContactCount);
                Assert.AreEqual(1, panels.ParsedPropEnvelopeCount);

                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("loaner_lease"));
                Assert.AreEqual("@contract/show 45", emitted[emitted.Count - 1]);

                int beforeRet = emitted.Count;
                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("loaner_return"));
                Assert.AreEqual(beforeRet, emitted.Count);
                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("loaner_return"));
                Assert.AreEqual("@recovery/return", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerRecoveryContactsActionForTests("envelope_ack", "14"));
                Assert.AreEqual("+orders/ack 14", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
