using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The seats of an operation and its muster on their feed (doc 53c unit CL.58), in a whole client that talks to the
    /// recorded server. The twins are `TacsimSquadSeats.test.ts` and the terminal's `squad_desk/seats_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string AskMuster = @"campaign {""operation"":1,""sections"":[""muster""]}";
        private const string AskCampaign = @"campaign {""sections"":[""operations"",""seats""]}";

        private string Seats => Squad.SeatRowsForTests.Shown;
        private string Muster => Squad.MusterRowsForTests.Shown;
        private JsonNode Campaign => _server.Frames["campaign"];

        private void OpenSeats()
        {
            OpenClient();
            Open(SocialModalTab.SeatsOrders);
        }

        [Test]
        public void ASeatNamesTheUnitTheNpcAndTheTask_AndHasTheOneActOfItsState()
        {
            // Its offer has lapsed long ago, and whoever drives it can still leave it.
            Set(Campaign["seats"]["rows"][0], "expires_ic", "0");
            OpenSeats();
            StringAssert.Contains("<b>Tank · pilot</b> <color=#FFCC66>[you drive it]</color>\nWhoever has it directs Ace.\nThe task: hold the refinery\nSeat 1 of operation #1.\n<b>Jeep", Seats);
            StringAssert.Contains("<b>Jeep · pilot</b> <color=#66EEAA>[open]</color>\nWhoever has it directs Duce.\nThe task: hold the refinery\nSeat 4 of operation #1.\nThe offer runs out in 1d.", Seats);
            StringAssert.Contains("<b>Jeep · pilot</b> <color=#8EB0CA>[taken]</color>", Seats);
            foreach (string label in new[] { "ACCEPT", "ACTIVATE", "LEAVE SEAT" }) Assert.AreEqual(1, Squad.SeatRowsForTests.Buttons(label).Count, label);
            CollectionAssert.IsEmpty(Squad.SeatRowsForTests.Buttons("DECLINE"));

            Press("LEAVE SEAT");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: gives up your seat at Tank · pilot for good. +seat/leave", Seats);
            Press("CONFIRM LEAVE SEAT");
            CollectionAssert.AreEqual(new[] { "+seat/leave" }, _sent);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AskCampaign }, _server.Asked);
        }

        [Test]
        public void ToActivateASecondSeatAsksTwice_AndTheFirstOneDoesNot()
        {
            OpenSeats();
            Press("ACCEPT");
            CollectionAssert.AreEqual(new[] { "+seat/accept op1/seat4" }, _sent);
            Press("ACTIVATE");
            StringAssert.Contains("gives up your seat at Tank · pilot for good. +seat/activate op1/seat2", Seats);
            Press("CONFIRM ACTIVATE");
            Assert.AreEqual("+seat/activate op1/seat2", _sent.Last());

            Campaign["seats"]["rows"] = JsonNode.Parse($"[{Campaign["seats"]["rows"][1].ToJson()}]");
            _server.Change("campaign/seats");
            Answered();
            _sent.Clear();
            Press("ACTIVATE");
            CollectionAssert.AreEqual(new[] { "+seat/activate op1/seat2" }, _sent);
        }

        [Test]
        public void ASeatThatALockedRosterKeptSaysWhyItCanBeTakenUp()
        {
            foreach (int at in new[] { 1, 2 }) Set(Campaign["seats"]["rows"][at], "expires_ic", "0");
            OpenSeats();
            const string kept = "The offer has run out, but the locked roster keeps this seat open to you.";
            Assert.AreEqual(3, Seats.Split(kept).Length);
            foreach (string label in new[] { "ACCEPT", "ACTIVATE" }) Assert.IsTrue(Squad.SeatRowsForTests.Buttons(label).Single().interactable);
            Set(Campaign["seats"]["rows"][2], "can_accept", "false");
            Set(Campaign["seats"]["rows"][2], "accept_blocked_text", @"""No.""");
            _server.Change("campaign/seats");
            Answered();
            Assert.AreEqual(2, Seats.Split(kept).Length);
            StringAssert.Contains("The offer has run out.\n<color=#FFCC66>ACCEPT: No.</color>", Seats);
        }

        [Test]
        public void AnOfferThatHasRunOutIsAskedForOnce()
        {
            OpenSeats();
            // 28 IC days are 28 hours.
            Time.unscaledTime += 28 * 3600 - 60;
            Squad.Update();
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked);
            Time.unscaledTime += 70;
            Squad.Update();
            Squad.Update();
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"campaign {""sections"":[""seats""]}" }, _server.Asked);
        }

        [Test]
        public void TheMusterIsOfTheOperationThatIsChosenFromTheList_AndLocksOnTheSecondPress()
        {
            OpenSeats();
            StringAssert.Contains("<b>Operation #1: hold the refinery</b> <color=#8EB0CA>[declared]</color>\n2 units in it, 2 of them yours.", Muster);
            // Of the notices it lists none.
            Assert.AreEqual(4, Squad.MusterRowsForTests.Buttons("SHOW MUSTER").Count);
            StringAssert.DoesNotContain("roster open", Muster);
            Squad.MusterRowsForTests.Buttons("SHOW MUSTER")[2].onClick.Invoke();
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AskMuster }, _server.Asked);
            StringAssert.Contains("<color=#66EEAA>[roster open]</color> 1 vacancy\nTank · pilot: a human-directed NPC\nJeep · gunner: <color=#FF6E7A>vacant</color>\nJeep · pilot: a human-directed NPC", Muster);
            // It has no hint, so it is read again with the tab.
            _server.Asked.Clear();
            Squad.SelectTab(SocialModalTab.TravelWatch);
            Squad.SelectTab(SocialModalTab.SeatsOrders);
            _server.Pass(AnsweredMs);
            CollectionAssert.Contains(_server.Asked, AskMuster);
            Press("LOCK ROSTER");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: locks the roster of operation #1 for good. +muster/lock op1", Muster);
            Set(Campaign["muster"], "is_locked", "true");
            _server.Asked.Clear();
            Press("CONFIRM LOCK ROSTER");
            CollectionAssert.AreEqual(new[] { "+muster/lock op1" }, _sent);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEquivalent(new[] { AskCampaign, AskMuster }, _server.Asked);
            StringAssert.Contains("[roster locked]", Muster);
            CollectionAssert.IsEmpty(Squad.MusterRowsForTests.Buttons("LOCK ROSTER"));

            // It goes with its operation.
            Set(Campaign["operations"]["rows"][2], "state", @"""resolved""");
            _server.Change("campaign/operations");
            Answered();
            StringAssert.DoesNotContain("roster locked", Muster);
        }

        private string Commanded => _server.Frames["port.fleet"]["hulls"]["rows"][0].Str("hull_id");

        [Test]
        public void TheShipThatThePlayerCommandsIsCommittedToAnOperationOfTheirOwn()
        {
            OpenSeats();
            StringAssert.Contains("The Passenger Moth, which you command, is not in it.\n<color=#FFCC66>COMMIT SHIP: That operation is no longer taking units.</color>", Muster);
            // Nobody is offered it in the operation that somebody else declared.
            var commit = Squad.MusterRowsForTests.Buttons("COMMIT SHIP");
            CollectionAssert.AreEqual(new[] { false, true, true }, commit.Select(button => button.interactable));
            commit[2].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/join op1={Commanded}" }, _sent);
            Set(Campaign["operations"]["rows"][2], "units", $@"[{{""id"":""{Commanded}"",""name"":""Passenger Moth""}}]");
            Answered();
            Assert.AreEqual(2, Squad.MusterRowsForTests.Buttons("COMMIT SHIP").Count);
        }

        [Test]
        public void AShipWithoutACaptainHasNoButtonButForStaff_AndNothingSaysWhereSheIs()
        {
            Set(_server.Frames["port.fleet"]["hulls"]["rows"][0], "is_captain", "false");
            OpenSeats();
            CollectionAssert.IsEmpty(Squad.MusterRowsForTests.Buttons("COMMIT SHIP"));
            StringAssert.Contains("2 of them yours.\nThe Passenger Moth has no captain now. File a passage for her, and you can commit her until she docks.", Muster);
            StringAssert.DoesNotContain("is not in it", Muster);
            // Nobody reads it in the operation that somebody else declared.
            Assert.AreEqual(4, Muster.Split(new[] { "has no captain now" }, System.StringSplitOptions.None).Length);
            // `@op/join` takes any unit from staff.
            Set(Campaign, "max_live", "null");
            _server.Change("campaign/operations");
            Answered();
            StringAssert.DoesNotContain("has no captain now", Muster);
            Squad.MusterRowsForTests.Buttons("COMMIT SHIP")[2].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/join op1={Commanded}" }, _sent);
        }

        [Test]
        public void ARosterOfSomebodyElsesOperationHasNoLock()
        {
            Set(Campaign["muster"], "operation_id", "4");
            Set(Campaign["muster"], "can_lock", "false");
            Set(Campaign["muster"], "lock_blocked_text", @"""No such operation.""");
            OpenSeats();
            Squad.MusterRowsForTests.Buttons("SHOW MUSTER")[3].onClick.Invoke();
            Answered();
            StringAssert.Contains("[roster open]</color> 1 vacancy", Muster);
            CollectionAssert.IsEmpty(Squad.MusterRowsForTests.Buttons("LOCK ROSTER"));
            StringAssert.DoesNotContain("No such operation.", Muster);
        }

        [Test]
        public void WhatTheServerDoesNotSayOfASeatOrAMusterIsUnknown()
        {
            Campaign["seats"] = JsonNode.Parse(@"{""rows"":[{},{""state"":""open""}]}");
            Campaign["operations"] = JsonNode.Parse(@"{""rows"":[{""lens"":""plan"",""terms"":null},{""lens"":""plan"",""id"":1,""units"":[]}]}");
            Campaign["muster"] = JsonNode.Parse(@"{""slots"":{""rows"":[]}}");
            OpenSeats();
            StringAssert.Contains("<b>unknown · unknown</b> <color=#8EB0CA>[unknown]</color>\nWhoever has it directs unknown.\nThe task: unknown\nSeat unknown of operation #unknown.\n<b>", Seats);
            StringAssert.Contains("The offer runs out at an unknown time.\n<color=#FFCC66>ACCEPT: The server did not say whether you can.</color>", Seats);
            StringAssert.Contains("<b>Operation #unknown: unknown</b> <color=#8EB0CA>[unknown]</color>\nunknown units in it, unknown of them yours.\n<color=#FFCC66>SHOW MUSTER: The server did not say which one it is.</color>", Muster);
            Squad.MusterRowsForTests.Buttons("SHOW MUSTER")[1].onClick.Invoke();
            Answered();
            StringAssert.Contains("[roster: unknown]</color> unknown vacancies\nNone of your units is in it.", Muster);
            Assert.IsFalse(Squad.MusterRowsForTests.Buttons("LOCK ROSTER").Single().interactable);
        }
    }
}
