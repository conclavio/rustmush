using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OO: Sensor Contacts &amp; Intel Propagation (+contacts, +contact, +order/report, @prop/envelopes).
    /// </summary>
    public sealed class TacSimWaveOOContactsTests
    {
        [Test]
        public void Formatters_EmitExactServerSyntaxAndSanitizerClassifiesQueries()
        {
            Assert.AreEqual("+contacts", TacSimEconomyParsers.FormatContactsListCommand());
            Assert.AreEqual("+contact a1b2c3d4", TacSimEconomyParsers.FormatContactInspectCommand("A1B2C3D4"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatContactInspectCommand("xyz"));
            Assert.AreEqual("+order/report #55=a1b2c3d4e5f6", TacSimEconomyParsers.FormatOrderReportCommand("#55", "a1b2c3d4e5f6"));
            Assert.AreEqual("@prop/envelopes me", TacSimEconomyParsers.FormatPropEnvelopesCommand("me"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+contacts"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+contact a1b2c3d4"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@prop/envelopes me"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@recovery/status"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+order/report #55=a1b2c3d4e5f6"));
        }

        [Test]
        public void Parser_ExtractsContactsAndEnvelopes()
        {
            var desk = TacSimEconomyParsers.ParseContactsAndTrafficLines(new[]
            {
                "2 contact(s):",
                "a1b2c3d4e5f6  gen 2 rev 7  held  12s  radar  local",
                "998877665544  gen 1 rev 3  lost  stale  -  reported, 45s old",
                "#14 rev 2 Delivered hops 1/6 age 30s from Fleet Command  \"Hold orbit at Ceres\"",
                "#15 rev 1 Transmitted age 10s from You  \"Contact sighted\"",
                "4 older record(s) not shown."
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(2, desk.Contacts.Count);
            Assert.AreEqual("held", desk.Contacts[0].State);
            Assert.AreEqual("lost", desk.Contacts[1].State);
            Assert.AreEqual(2, desk.Envelopes.Count);
            Assert.AreEqual("+orders/ack 14", desk.Envelopes[0].AckCommand);
            Assert.AreEqual(string.Empty, desk.Envelopes[1].AckCommand);
            Assert.AreEqual(4, desk.OlderEnvelopesHidden);

            Assert.IsFalse(TacSimEconomyParsers.ParseContactsAndTrafficLines(new[]
            {
                "Recovery: 3 waiting, 5 loaners out, tiers [skiff, freighter].",
                "You hold loaner #120 on tier `freighter`, leased under contract #45."
            }).HasData, "the loaners are switched off in the public game");
        }

        [Test]
        public void EconomyPanels_DispatchesContactsWithTwoClickConfirms()
        {
            var root = new GameObject("WaveOORoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetContactsTrafficOpen(true);
                Assert.IsTrue(panels.IsContactsTrafficOpen);

                panels.SetContactsTrafficInputsForTests(
                    contactId: "a1b2c3d4e5f6",
                    recipient: "#55",
                    envSubject: "me");

                int beforeReport = emitted.Count;
                Assert.IsTrue(panels.TriggerContactsTrafficActionForTests("contact_report"));
                Assert.AreEqual(beforeReport, emitted.Count);
                Assert.IsTrue(panels.TriggerContactsTrafficActionForTests("contact_report"));
                Assert.AreEqual("+order/report #55=a1b2c3d4e5f6", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerContactsTrafficActionForTests("prop_envelopes"));
                Assert.AreEqual("@prop/envelopes me", emitted[emitted.Count - 1]);

                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "1 contact(s):",
                    "a1b2c3d4e5f6  gen 2 rev 7  held  12s  radar  local",
                    "#14 rev 2 Delivered hops 1/6 age 30s from Fleet Command  \"Hold orbit at Ceres\""
                });

                Assert.AreEqual(1, panels.ParsedSensorContactCount);
                Assert.AreEqual(1, panels.ParsedPropEnvelopeCount);

                Assert.IsTrue(panels.TriggerContactsTrafficActionForTests("envelope_ack", "14"));
                Assert.AreEqual("+orders/ack 14", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
