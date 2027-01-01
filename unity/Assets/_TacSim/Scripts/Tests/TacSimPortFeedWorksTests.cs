using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The works, the yard, the fitting shop and the register against the recorded server (doc 53 unit CL.36). What their lines
    /// say is in <see cref="TacSimWorksDeskTests"/>. This holds what they ask for and what a press does. The twin of
    /// `TacsimWorksDesk.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private void OfferShop()
        {
            _server.Frames["port.industry"]["core_shop"] = Sample("port_industry_core_shop.json")["core_shop"];
            _server.Frames["port.operations"]["end_user"] = Sample("port_operations_end_user.json")["end_user"];
        }

        [Test]
        public void TheWorldWindow_HasTheSameRegister_AndRegistersOnTheSecondPress()
        {
            OfferShop();
            OpenClient();
            Open(SceneIntelTab.RecordTickets);
            StringAssert.StartsWith("You are not registered as a Class III end user", World.EndUserSummarySnapshot);
            Press("REGISTER");
            CollectionAssert.IsEmpty(_sent);
            Press("CONFIRM: Register as a Class III end user for 2500.00cr, once");
            CollectionAssert.AreEqual(new[] { "+enduser/apply go" }, _sent);
            // It went out once, and the register is read again.
            World.ClickEndUserActionForTests();
            World.ClickEndUserActionForTests();
            Assert.AreEqual(1, _sent.Count);
            _server.Asked.Clear();
            _server.Pass(AnsweredMs);
            CollectionAssert.Contains(_server.Asked, @"port.operations {""sections"":[""end_user""]}");
        }
    }
}
