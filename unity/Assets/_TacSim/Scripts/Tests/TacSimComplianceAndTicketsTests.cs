using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimComplianceAndTicketsTests
    {
        [Test]
        public void ComplianceAndTicketsParser_ParsesTheEndUserRegisterAndValidatesCommands()
        {
            var state = new TacSimComplianceAndTicketsState();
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

            Assert.AreEqual("+debts/pay #44", TacSimComplianceAndTicketsState.BuildPayFineCommand("44"));
            Assert.AreEqual("+request Berth=Clamps stuck", TacSimComplianceAndTicketsState.BuildNewRequestCommand("Berth", "Clamps stuck"));
            Assert.AreEqual("+job/comment #12=Still stuck", TacSimComplianceAndTicketsState.BuildTicketCommentCommand("12", "Still stuck"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+record"), "the player asks for it, so it shows");
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser"));
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser/show"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+jobs"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+job #12"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser/apply go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+request Bug=Help"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+job/comment #12=Hi"));
        }

        [Test]
        public void SceneIntelModal_RecordTicketsTab_HydratesTheEndUserRegister()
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
                CollectionAssert.AreEqual(new[] { "+enduser" }, sent);

                hud.SceneIntelModal.IngestServerOutput(
                    "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2500.00cr, once.");
                StringAssert.Contains("UNLISTED", hud.SceneIntelModal.EndUserSummarySnapshot);
                sent.Clear();
                hud.SceneIntelModal.ClickEndUserActionForTests();
                CollectionAssert.AreEqual(new[] { "+enduser/apply" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
