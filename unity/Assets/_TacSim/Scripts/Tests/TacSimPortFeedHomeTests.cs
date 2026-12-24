using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The homes on their feed (doc 53c unit CL.56), in a whole client that talks to the recorded server. The twins are
    /// `TacsimSquadDesks.test.ts` and the terminal's `squad_desk/unit_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private string Homes => Squad.HomeRowsForTests.Shown;
        private JsonNode Home(int index) => Row("home", "homes", index);

        [Test]
        public void TheHomesShowWhatHomePrints_AndAHintAsksAgain()
        {
            OpenClient();
            Open(SocialModalTab.QuartersRelay);
            StringAssert.Contains("<b>Loft (#0)</b> <color=#66EEAA>[ACTIVE]</color>\nTenants: Pat, Rex\nFunding: exact, contract #0, rent obligation #0\nGuests: 0 of 16", Homes);
            StringAssert.Contains("<b>The Flat (#1)</b> <color=#66EEAA>[EVICTION PENDING]</color>\nTenants: Pat, Quinn\nFunding: abstract, unknown\nInspection: Ironhold (while delinquent)\n<color=#FFCC66>Staff were asked to decide. Nothing else will happen on its own.</color>\nGuests: 1 of 16", Homes);
            StringAssert.Contains("Guest:</color> Gale", Homes);
            StringAssert.Contains("<b>Attic (#3)</b> <color=#FFBB55>[UNDER REVIEW]</color>\nStaff have to repair the records of this home.", Homes);
            StringAssert.Contains("<b>Garden</b>: you are a guest here.", Homes);
            // Nothing can be done in the home that is under review.
            Assert.AreEqual(2, Squad.HomeRowsForTests.Buttons("MOVE OUT").Count);
            Assert.AreEqual(2, Squad.HomeRowsForTests.Buttons("SELECT").Count);

            _server.Frames["home"]["guest_of"]["rows"] = JsonNode.NewArray();
            _server.Frames["home"]["homes"]["rows"] = JsonNode.NewArray();
            _server.Change("home/homes", "home/guest_of");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"home {""sections"":[""homes"",""guest_of""]}" }, _server.Asked);
            StringAssert.Contains("You have no home.\nYou have no standing invitation.", Homes);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void MovingOutTakesASecondPress_WhichSaysWhenItEndsTheHomeForEverybody()
        {
            OpenClient();
            Open(SocialModalTab.QuartersRelay);
            Squad.HomeRowsForTests.Buttons("MOVE OUT")[1].onClick.Invoke();
            StringAssert.Contains("Press again to send: moves you out of The Flat (#1) for good. +home/leave #1", Homes);
            Press("MOVE OUT");
            CollectionAssert.IsEmpty(_sent, "another home is another act");
            StringAssert.Contains("Press again to send: moves you out of Loft (#0) for good and ends the home for everybody. +home/leave #0", Homes);
            Press("CONFIRM MOVE OUT");
            foreach (string label in new[] { "SENT", "MOVE OUT" }) Squad.HomeRowsForTests.Buttons(label).Single().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+home/leave #0" }, _sent);
            Answered();
            Assert.IsTrue(Squad.HomeRowsForTests.Buttons("MOVE OUT").All(b => b.interactable));
        }

        [Test]
        public void AGuestGoesByNumber_AndSomebodyIsLetIntoTheChosenHome()
        {
            OpenClient();
            Set(Home(1)["guests"][0], "name", "null");
            Open(SocialModalTab.QuartersRelay);
            StringAssert.Contains("Guest:</color> somebody who has left the game", Homes);
            Press("SEND AWAY");
            CollectionAssert.AreEqual(new[] { "+guest remove #11 home=#1" }, _sent);
            Answered();

            // Nobody gets a key to a home that the player did not mean.
            StringAssert.Contains("ADMIT: Select one of your homes first.", Homes);
            Squad.HomeGuestInputForTests.text = "gil";
            var admit = Squad.HomeAdmitButtonForTests;
            Assert.IsFalse(admit.interactable);
            Press("SELECT");
            Assert.AreEqual(1, Squad.HomeRowsForTests.Buttons("TARGET").Count);
            admit.onClick.Invoke();
            admit.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+guest remove #11 home=#1", "+guest add gil home=#0" }, _sent);
            Say("No such player.");
            Answered();
            Assert.AreEqual("gil", Squad.HomeGuestInputForTests.text);
            Set(Home(0), "guests", @"[{""id"":""#9"",""name"":""Gil""}]");
            admit.onClick.Invoke();
            Answered();
            Assert.AreEqual(string.Empty, Squad.HomeGuestInputForTests.text);

            Set(Home(0), "can_admit_guest", "false");
            Set(Home(0), "admit_guest_blocked_text", @"""too many: guests per tenancy""");
            _server.Change("home/homes");
            Answered();
            Assert.IsFalse(admit.interactable);
            StringAssert.Contains("ADMIT: too many: guests per tenancy", Homes);
        }

        [Test]
        public void WhatTheServerDoesNotSayOfAHomeIsUnknown_AndNobodyMovesOutBlind()
        {
            OpenClient();
            _server.Frames["home"]["guest_of"] = JsonNode.NewObject();
            _server.Frames["home"]["homes"] = JsonNode.Parse(@"{""rows"":[{}]}");
            Open(SocialModalTab.QuartersRelay);
            StringAssert.Contains("<b>unknown (#unknown)</b> <color=#66EEAA>[UNKNOWN]</color>\nTenants: unknown\nFunding: unknown\nInspection: unknown\nWhether staff were asked to decide: unknown\nGuests: unknown", Homes);
            StringAssert.Contains("MOVE OUT: The server did not say whether it ends the home for everybody.", Homes);
            StringAssert.Contains("ADMIT: The server did not say whether you can.", Homes);
            StringAssert.Contains("What is in this list is unknown.", Homes);
            // An answer to the question does not make up for a home without its number.
            _server.Frames["home"]["homes"] = JsonNode.Parse(@"{""rows"":[{""leaving_ends_it_for_all"":true,""can_admit_guest"":true,""guests"":[{""id"":""#9""}]}]}");
            _server.Change("home/homes");
            Answered();
            StringAssert.Contains("MOVE OUT, ADMIT: The server did not say which one it is.", Homes);
            Assert.IsFalse(Squad.HomeAdmitButtonForTests.interactable);
            Assert.IsFalse(Squad.HomeRowsForTests.Buttons("SEND AWAY").Single().interactable);
        }
    }
}
