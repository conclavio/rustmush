using System.Collections.Generic;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimComplianceAndTicketsTests
    {
        [Test]
        public void TheDeskOfRecords_WritesItsCommands()
        {
            Assert.AreEqual("+debts/pay #44", TacSimComplianceAndTicketsState.BuildPayFineCommand("44"));
            Assert.AreEqual("+request Berth=Clamps stuck", TacSimComplianceAndTicketsState.BuildNewRequestCommand("Berth", "Clamps stuck"));
            Assert.AreEqual("+job/comment #12=Still stuck", TacSimComplianceAndTicketsState.BuildTicketCommentCommand("12", "Still stuck"));
        }

    }
}
