using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimComplianceAndTicketsTests
    {
        [Test]
        public void TheDeskOfRecords_WritesItsCommands_AndHidesNoAnswer()
        {
            Assert.AreEqual("+debts/pay #44", TacSimComplianceAndTicketsState.BuildPayFineCommand("44"));
            Assert.AreEqual("+request Berth=Clamps stuck", TacSimComplianceAndTicketsState.BuildNewRequestCommand("Berth", "Clamps stuck"));
            Assert.AreEqual("+job/comment #12=Still stuck", TacSimComplianceAndTicketsState.BuildTicketCommentCommand("12", "Still stuck"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+record"), "the player asks for it, so it shows");
            foreach (string typed in new[] { "+works", "+yard", "+core", "+enduser", "+minds", "+minds/holdings", "@mind/list" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), $"{typed}: no window asks for it, so only a player does");
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+jobs"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+job #12"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+enduser/apply go"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+request Bug=Help"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+job/comment #12=Hi"));
        }

    }
}
