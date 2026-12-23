using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOETreasuryAndGovernanceTests
    {
        [Test]
        public void Parsers_FormatTreasuryCommands_InExactMinorUnits_AndParseServerLines()
        {
            Assert.AreEqual(0L, TacSimEconomyParsers.CreditsToMinorInt(0m));
            Assert.AreEqual(0L, TacSimEconomyParsers.CreditsToMinorInt(-5m));
            Assert.AreEqual(10000L, TacSimEconomyParsers.CreditsToMinorInt(100m));
            Assert.AreEqual(25050L, TacSimEconomyParsers.CreditsToMinorInt(250.5m));

            Assert.AreEqual("@account/list", TacSimEconomyParsers.FormatAccountListCommand());
            Assert.AreEqual("@account/show #42", TacSimEconomyParsers.FormatAccountShowCommand("42"));
            Assert.AreEqual("@econ/pay #10=#20 25050", TacSimEconomyParsers.FormatEconPayCommand("#10", "20", 250.5m));
            Assert.AreEqual("@econ/pay #10=#20 50000 asset=#701", TacSimEconomyParsers.FormatEconPayCommand("10", "20", 500m, "#701"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatEconPayCommand("10", "20", 0m));

            Assert.AreEqual("@econ/history #10", TacSimEconomyParsers.FormatEconHistoryCommand("10"));
            Assert.AreEqual("@econ/history #10 20", TacSimEconomyParsers.FormatEconHistoryCommand("#10", 99));
            Assert.AreEqual("@econ/approvals", TacSimEconomyParsers.FormatEconApprovalsCommand());
            Assert.AreEqual("@econ/approve #5", TacSimEconomyParsers.FormatEconApprovalDecisionCommand("#5", true));
            Assert.AreEqual("@econ/deny #5", TacSimEconomyParsers.FormatEconApprovalDecisionCommand("5", false));

            Assert.AreEqual("@hold/list", TacSimEconomyParsers.FormatHoldListCommand());
            Assert.AreEqual("@hold/list account=#10", TacSimEconomyParsers.FormatHoldListCommand("10"));
            Assert.AreEqual("@hold/show #88", TacSimEconomyParsers.FormatHoldShowCommand("#88"));
            Assert.AreEqual(
                "@hold/place #10=15025 for=org:house_kestrel expires=ic:48000 Fuel escrow",
                TacSimEconomyParsers.FormatHoldPlaceCommand("10", 150.25m, "org:house_kestrel", "ic:48000", "Fuel escrow"));
            Assert.AreEqual("@hold/release #88", TacSimEconomyParsers.FormatHoldReleaseCommand("88"));
            Assert.AreEqual("@hold/capture #88=#20 7500", TacSimEconomyParsers.FormatHoldCaptureCommand("#88", "#20", 75m));

            Assert.AreEqual("@obligation/list", TacSimEconomyParsers.FormatObligationListCommand());
            Assert.AreEqual("@obligation/reinstate #14", TacSimEconomyParsers.FormatObligationActionCommand("14", "reinstate"));
            Assert.AreEqual("@obligation/advance #14", TacSimEconomyParsers.FormatObligationActionCommand("#14", "advance"));
            Assert.AreEqual("@obligation/cancel #14", TacSimEconomyParsers.FormatObligationActionCommand("14", "cancel"));

            Assert.AreEqual("@contract/list", TacSimEconomyParsers.FormatContractListCommand());
            Assert.AreEqual("@contract/accept #31", TacSimEconomyParsers.FormatContractActionCommand("#31", "accept"));
            Assert.AreEqual("@contract/attest #31=2", TacSimEconomyParsers.FormatContractActionCommand("31", "attest", 2));
            // `@contract/show` numbers the conditions from 0 (53a B-270).
            Assert.AreEqual("@contract/attest #31=0", TacSimEconomyParsers.FormatContractActionCommand("31", "attest", 0));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatContractActionCommand("31", "attest"));
            Assert.AreEqual("@contract/agree #31=settle", TacSimEconomyParsers.FormatContractActionCommand("31", "agree_settle"));
            Assert.AreEqual("@contract/agree #31=refund", TacSimEconomyParsers.FormatContractActionCommand("31", "agree_refund"));
            Assert.AreEqual("@contract/dispute #31", TacSimEconomyParsers.FormatContractActionCommand("31", "dispute"));
            Assert.AreEqual("@contract/cancel #31", TacSimEconomyParsers.FormatContractActionCommand("31", "cancel"));

            // Server-exact output parsing across all 5 mush-economy tables
            var desk = TacSimEconomyParsers.ParseTreasuryGovernanceLines(new[]
            {
                "#10 Operating Credits tacsim:cr = 4,500.00cr [open] (approval rule)",
                "#20 Hull Reserve tacsim:cr = 12,000.00cr [open]",
                "#501 — requested by Alice, 1 approval(s) so far, account(s) #10, #20",
                "#502 — requested by SelfPilot, 0 approval(s) so far, account(s) #10 (yours)",
                "#503 — requested by Bob, 1 approval(s) so far, account(s) #10 [approved]",
                "#77 #10 500.00cr [held]",
                "#78 an account 120.00cr [released]",
                "#14 #10 → #20 200.00cr [delinquent]",
                "#15 #10 -> #20 50.00cr [active]",
                "#31 \"Ceres Ore Supply\" — active (2 parties)",
                "#32 \"Lease Notice\" — proposed"
            });

            Assert.IsTrue(desk.HasData);
            Assert.AreEqual(2, desk.Accounts.Count);
            Assert.AreEqual("10", desk.Accounts[0].Id);
            Assert.AreEqual("Operating Credits", desk.Accounts[0].Name);
            Assert.IsTrue(desk.Accounts[0].HasApprovalRule);
            Assert.IsFalse(desk.Accounts[1].HasApprovalRule);

            // Four-eyes enforcement on approvals
            Assert.AreEqual(3, desk.Approvals.Count);
            Assert.IsTrue(desk.Approvals[0].CanDecide);
            Assert.IsFalse(desk.Approvals[1].CanDecide);
            Assert.IsTrue(desk.Approvals[1].IsYours);
            Assert.IsFalse(desk.Approvals[2].CanDecide);
            Assert.IsTrue(desk.Approvals[2].AlreadyApproved);

            Assert.AreEqual(2, desk.Holds.Count);
            Assert.IsTrue(desk.Holds[0].IsActive);
            Assert.IsFalse(desk.Holds[1].IsActive);

            Assert.AreEqual(2, desk.Obligations.Count);
            Assert.IsTrue(desk.Obligations[0].IsDelinquent);
            Assert.IsFalse(desk.Obligations[1].IsDelinquent);

            Assert.AreEqual(2, desk.Contracts.Count);
            Assert.AreEqual(2, desk.Contracts[0].PartyCount);
            Assert.IsFalse(desk.Contracts[0].IsNotice);
            Assert.IsNull(desk.Contracts[1].PartyCount);
            Assert.IsTrue(desk.Contracts[1].IsNotice);

            // Empty replies clear prior rows cleanly
            var cleared = TacSimEconomyParsers.ParseTreasuryGovernanceLines(new[]
            {
                "#10 Operating Credits tacsim:cr = 4,500.00cr [open]",
                "No accounts.",
                "#501 — requested by Alice, 1 approval(s) so far, account(s) #10",
                "No approval requests await you."
            });
            Assert.AreEqual(0, cleared.Accounts.Count);
            Assert.AreEqual(0, cleared.Approvals.Count);
            Assert.AreEqual("No approval requests await you.", cleared.LatestNotice);
        }

        [Test]
        public void Sanitizer_ClassifiesTreasuryReadOnlyVsMutatingCommands()
        {
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@account/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@account/show #10"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@econ/approvals"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@econ/history #10 5"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@hold/list account=#10"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@hold/show #77"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@obligation/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@obligation/show #14"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@contract/list"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@contract/show #31"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@econ/pay #10=#20 10000"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@econ/approve #501"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@econ/deny #501"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@hold/place #10=10000"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@hold/release #77"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@hold/capture #77=#20 5000"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@obligation/cancel #14"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("@contract/accept #31"));
        }

        [Test]
        public void EconomyPanels_RendersTreasuryGovernanceCards_AndEnforcesFourEyesAndTwoClickConfirm()
        {
            var root = new GameObject("WaveOETreasuryHudTestRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);
                hud.BuildHud();

                var panels = hud.EconomyPanels;
                panels.SetTreasuryDeskOpen(true);
                Assert.IsTrue(panels.IsTreasuryDeskOpen);

                Assert.IsTrue(panels.TriggerTreasuryRefreshForTests("accounts"));
                Assert.AreEqual("@account/list", sent[sent.Count - 1]);
                Assert.IsTrue(panels.TriggerTreasuryRefreshForTests("approvals"));
                Assert.AreEqual("@econ/approvals", sent[sent.Count - 1]);

                // 2-click armed @econ/pay converts decimal credits to integer centicredits
                panels.SetTreasuryComposerInputsForTests("10", "20", "250.5", "701", "Dock bond");
                int beforePay = sent.Count;
                Assert.IsTrue(panels.TriggerTreasuryPayForTests());
                Assert.AreEqual(beforePay, sent.Count, "First click arms pay confirmation without emitting");
                Assert.IsTrue(panels.TriggerTreasuryPayForTests());
                Assert.AreEqual("@econ/pay #10=#20 25050 asset=#701", sent[sent.Count - 1]);

                // 2-click armed @hold/place converts decimal credits to integer centicredits
                panels.SetTreasuryComposerInputsForTests("10", "20", "125", "org:house_kestrel", "Escrow hold");
                int beforeHold = sent.Count;
                Assert.IsTrue(panels.TriggerTreasuryPlaceHoldForTests());
                Assert.AreEqual(beforeHold, sent.Count, "First click arms hold confirmation without emitting");
                Assert.IsTrue(panels.TriggerTreasuryPlaceHoldForTests());
                Assert.AreEqual("@hold/place #10=12500 for=org:house_kestrel Escrow hold", sent[sent.Count - 1]);

                // Feed authoritative server lines into History tab and verify interactive cards
                panels.IngestTabEchoLines(TradeTerminalTab.History, new[]
                {
                    "#10 Operating Credits tacsim:cr = 4,500.00cr [open] (approval rule)",
                    "#501 — requested by Alice, 0 approval(s) so far, account(s) #10",
                    "#502 — requested by SelfPilot, 0 approval(s) so far, account(s) #10 (yours)",
                    "#77 #10 500.00cr [held]",
                    "#14 #10 → #20 200.00cr [delinquent]",
                    "#31 \"Ceres Ore Supply\" — active (2 parties)"
                });

                Assert.AreEqual(1, panels.ParsedTreasuryAccountCount);
                Assert.AreEqual(2, panels.ParsedTreasuryApprovalCount);
                Assert.AreEqual(1, panels.ParsedTreasuryHoldCount);
                Assert.AreEqual(1, panels.ParsedTreasuryObligationCount);
                Assert.AreEqual(1, panels.ParsedTreasuryContractCount);
                Assert.IsTrue(panels.TreasuryDeskSummarySnapshot.Contains("Approvals: 2"), panels.TreasuryDeskSummarySnapshot);

                // Four-eyes rule: own approval request #502 is non-interactable
                Assert.IsFalse(panels.ClickTreasuryApprovalButtonForTests("502", approve: true));
                Assert.IsFalse(panels.ClickTreasuryApprovalButtonForTests("502", approve: false));

                // Actionable request #501 requires 2 clicks to approve
                int beforeApprove = sent.Count;
                Assert.IsTrue(panels.ClickTreasuryApprovalButtonForTests("501", approve: true));
                Assert.AreEqual(beforeApprove, sent.Count);
                Assert.IsTrue(panels.ClickTreasuryApprovalButtonForTests("501", approve: true));
                Assert.AreEqual("@econ/approve #501", sent[sent.Count - 1]);

                // Hold #77 capture uses composer To # + Credits -> minor units, 2-click armed
                panels.SetTreasuryComposerInputsForTests("10", "20", "75");
                int beforeCap = sent.Count;
                Assert.IsTrue(panels.ClickTreasuryHoldActionForTests("77", capture: true));
                Assert.AreEqual(beforeCap, sent.Count);
                Assert.IsTrue(panels.ClickTreasuryHoldActionForTests("77", capture: true));
                Assert.AreEqual("@hold/capture #77=#20 7500", sent[sent.Count - 1]);

                // Delinquent obligation reinstate and contract attest, each on the second press
                Assert.IsTrue(panels.ClickTreasuryObligationActionForTests("14", "reinstate"));
                Assert.IsTrue(panels.ClickTreasuryObligationActionForTests("14", "reinstate"));
                Assert.AreEqual("@obligation/reinstate #14", sent[sent.Count - 1]);

                int before = sent.Count;
                Assert.IsTrue(panels.ClickTreasuryContractActionForTests("31", "attest"));
                Assert.IsTrue(panels.ClickTreasuryContractActionForTests("31", "attest"));
                Assert.AreEqual(before, sent.Count, "no condition is named yet");
                foreach (var box in root.GetComponentsInChildren<UnityEngine.UI.InputField>(true))
                    if (box.gameObject.name == "Input_Cond #") box.text = "0";
                Assert.IsTrue(panels.ClickTreasuryContractActionForTests("31", "attest"));
                Assert.IsTrue(panels.ClickTreasuryContractActionForTests("31", "attest"));
                Assert.AreEqual("@contract/attest #31=0", sent[sent.Count - 1]);

                // Reset clears Wave OE state cleanly
                panels.ResetSessionState();
                Assert.IsFalse(panels.IsTreasuryDeskOpen);
                Assert.AreEqual(0, panels.ParsedTreasuryAccountCount);
                Assert.AreEqual(string.Empty, panels.TreasuryDeskSummarySnapshot);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
