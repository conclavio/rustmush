using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimComplianceAndTicketsTests
    {
        [Test]
        public void ComplianceAndTicketsParser_ParsesRecordEndUserTicketsAndValidatesCommands()
        {
            var state = new TacSimComplianceAndTicketsState();
            state.PrepareFreshRecordQuery();
            Assert.IsTrue(state.IngestOutput(
                "Proven offenses:\n" +
                "  Martian Republic: restricted sale, proven by witness, 2142-06-01 IC; fine #44 unpaid.\n" +
                "Restrictions in force:\n" +
                "  Martian Republic: its boards refuse your trade in restricted goods. It lifts on paying fine #44, #45.\n" +
                "Your standing where an offense is proven (paying a fine restores none of it):\n" +
                "  Martian Republic: -15.\n" +
                "The Registry holds the core fitted on the Phoenix impounded."));

            Assert.IsTrue(state.Snapshot.HasRecordData);
            Assert.AreEqual(1, state.Snapshot.Offenses.Count);
            Assert.AreEqual(1, state.Snapshot.Restrictions.Count);
            Assert.AreEqual(2, state.Snapshot.Restrictions[0].UnpaidFineIds.Count);
            Assert.AreEqual("44", state.Snapshot.Restrictions[0].UnpaidFineIds[0]);
            Assert.AreEqual(1, state.Snapshot.ImpoundedHulls.Count);
            Assert.AreEqual("Phoenix", state.Snapshot.ImpoundedHulls[0]);

            Assert.IsTrue(state.IngestOutput(
                "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2500.00cr, once."));
            Assert.AreEqual(EndUserRegistryStatus.Unlisted, state.Snapshot.EndUserStatus);
            Assert.IsFalse(state.Snapshot.EndUserPreviewArmed);

            Assert.IsTrue(state.IngestOutput(
                "The Registry registers you as a Class III end user for 2500.00cr, once. To register, type: +enduser/apply go"));
            Assert.IsTrue(state.Snapshot.EndUserPreviewArmed);

            Assert.IsTrue(state.IngestOutput(
                "The Registry lists you as a Class III end user: 2500.00cr paid, account #309."));
            Assert.AreEqual(EndUserRegistryStatus.Registered, state.Snapshot.EndUserStatus);
            Assert.AreEqual("309", state.Snapshot.EndUserAccountId);

            Assert.IsTrue(state.IngestOutput(
                " Job  Queue    Status       Title                          Opener / Assignee\n" +
                "  12  REQ      Open         Stuck at Stickney dock         Nadia / -"));
            Assert.AreEqual(1, state.Snapshot.Tickets.Count);
            Assert.AreEqual("12", state.Snapshot.Tickets[0].Id);
            Assert.AreEqual("Stuck at Stickney dock", state.Snapshot.Tickets[0].Title);

            Assert.IsTrue(state.IngestOutput(
                "Job 12 [REQ] -- Stuck at Stickney dock\n" +
                "Status: Open   Opener: Nadia   Assignee: (none)\n" +
                "Opened: 10m ago   Updated: 5m ago\n" +
                "Comments:\n" +
                "  1. Nadia (10m ago): Airlock clamps stuck."));
            Assert.IsNotNull(state.Snapshot.SelectedTicket);
            Assert.AreEqual(1, state.Snapshot.SelectedTicket.Comments.Count);

            Assert.AreEqual("+debts/pay #44", TacSimComplianceAndTicketsState.BuildPayFineCommand("44"));
            Assert.AreEqual("+request Berth=Clamps stuck", TacSimComplianceAndTicketsState.BuildNewRequestCommand("Berth", "Clamps stuck"));
            Assert.AreEqual("+job/comment #12=Still stuck", TacSimComplianceAndTicketsState.BuildTicketCommentCommand("12", "Still stuck"));

            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+record"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser/show"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+jobs"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+job #12"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser/apply go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+request Bug=Help"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+job/comment #12=Hi"));
        }

        [Test]
        public void SceneIntelModal_RecordTicketsTab_HydratesRecordEndUserAndTickets()
        {
            var rootGo = new GameObject("WaveRComplianceModalRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var sent = new List<string>();
                hud.SceneIntelModal.OnCommandRequested += c => sent.Add(c);

                hud.SceneIntelModal.SetOpen(true);
                hud.SceneIntelModal.SelectTab(SceneIntelTab.RecordTickets);
                CollectionAssert.Contains(sent, "+record");
                CollectionAssert.Contains(sent, "+enduser");
                CollectionAssert.Contains(sent, "+jobs");

                hud.SceneIntelModal.IngestServerOutput(
                    "Your record:\nProven offenses:\n" +
                    "  Martian Republic: a sale of restricted goods, proven by a port audit, Day 12 08:30 IC; fine #44 of 500.00cr, past its grace: it holds your hull at its ports until paid (+debts/pay 44).\n" +
                    "Restrictions in force:\n  Martian Republic: trade refused. It lifts on paying fine #44.\n" +
                    "The Registry holds the core fitted on the Phoenix impounded.\n" +
                    "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2500.00cr, once.\n" +
                    " Job  Queue    Status       Title                          Opener / Assignee\n" +
                    "  12  REQ      Open         Stuck at Stickney dock         Nadia / -",
                    string.Empty);

                StringAssert.Contains("IMPOUNDED CORE", hud.SceneIntelModal.RecordSummarySnapshot);
                StringAssert.Contains("UNLISTED", hud.SceneIntelModal.EndUserSummarySnapshot);
                Assert.AreEqual(1, hud.SceneIntelModal.VisibleTicketRowCount);

                sent.Clear();
                // Review T-15 / B-28: First click arms confirmation; second click executes `+debts/pay #44`.
                Assert.IsTrue(hud.SceneIntelModal.ClickPayFirstFineForTests());
                CollectionAssert.DoesNotContain(sent, "+debts/pay #44");
                Assert.IsTrue(hud.SceneIntelModal.ClickPayFirstFineForTests());
                hud.SceneIntelModal.ClickEndUserActionForTests();
                Assert.IsTrue(hud.SceneIntelModal.ClickTicketRowForTests(0));
                CollectionAssert.Contains(sent, "+debts/pay #44");
                CollectionAssert.Contains(sent, "+enduser/apply");
                CollectionAssert.Contains(sent, "+job #12");
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
