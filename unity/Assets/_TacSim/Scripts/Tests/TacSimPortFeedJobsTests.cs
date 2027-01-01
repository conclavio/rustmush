using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The Jobs tab against the recorded server (doc 53 unit CL.37). What its lines say is in <see cref="TacSimJobsDeskTests"/>.
    /// This holds what it asks for and what a press does. The twin of `TacsimJobsDesk.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string TakeHaul = "+haul/accept 19 go";
        private JsonNode Jobs => _server.Frames["port.jobs"];

        private void GiveCrew()
        {
            var sample = Sample("port_jobs_crew.json");
            Jobs["crew"] = sample["crew"];
            Jobs["crew_for_hire"] = sample["crew_for_hire"];
        }

        private void PressJob(string command)
        {
            var button = Desk.JobActForTests(command);
            Assert.IsNotNull(button, command);
            if (button.interactable) button.onClick.Invoke();
        }

        [Test]
        public void TheJobsTab_AsksForItsSections_AndSendsNoCommand()
        {
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _sent.Clear();
            _server.Asked.Clear();
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs);
            Follow();
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.Contains(_server.Asked, @"port.jobs {""sections"":[""board"",""work"",""crew_for_hire"",""crew""]}");
            CollectionAssert.Contains(_server.Asked, @"port.fleet {""sections"":[""passengers""]}");
            CollectionAssert.Contains(_server.Asked, @"port.operations {""sections"":[""salvage"",""used_hulls""]}");
            StringAssert.Contains("Haul 19: 3 of metal concentrate to Stickney Yards", Desk.JobsTextForTests);
        }

        [Test]
        public void AHaul_NamesItsPayAndItsBond_AndIsTakenOnce()
        {
            OpenTrade(TradeTerminalTab.Jobs);
            PressJob(TakeHaul);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Take haul 19 for 200.00cr, and leave a bond of 150.00cr", Desk.JobsTextForTests);
            _server.Asked.Clear();
            PressJob(TakeHaul);
            PressJob(TakeHaul);
            CollectionAssert.AreEqual(new[] { TakeHaul }, _sent);
            Follow();
            // The board has no hint, so it is asked for again.
            Assert.IsTrue(_server.Asked.Any(ask => ask.StartsWith("port.jobs") && ask.Contains("board")));
        }

        [TestCase("Post Haul", "CONFIRM POST", "+haul/post ")]
        [TestCase("Post Escort", "CONFIRM ESCRT", "+escort/post ")]
        [TestCase("RETRIEVE", "CONFIRM RET", "+salvage/retrieve ")]
        public void TheBoard_IsAskedForAgain_WhenThePlayerPostsAJob(string post, string confirm, string command)
        {
            OpenTrade(TradeTerminalTab.Jobs);
            Trade.PickTrip("isidis");
            _coord.Hud.SetActiveHullRef("#468");
            void Fill(string box, string text) => _coord.Hud.GetComponentsInChildren<InputField>(true).First(b => (b.placeholder as Text)?.text == box).text = text;
            Fill("#hull / site/blk", "#892");
            // An organization's haul does not wait for what is in the player's own locker.
            Fill("As org", "org:vcc");
            Press(post);
            Follow();
            _server.Asked.Clear();
            _sent.Clear();
            Press(confirm);
            Follow();
            Assert.AreEqual(1, _sent.Count);
            StringAssert.StartsWith(command, _sent[0]);
            StringAssert.EndsWith(" go", _sent[0]);
            Assert.IsTrue(_server.Asked.Any(ask => ask.StartsWith("port.jobs") && ask.Contains("board") && ask.Contains("work")));
        }

        [Test]
        public void ABoardOfOneKind_AndOfAnotherPort_IsAskedFor()
        {
            OpenTrade(TradeTerminalTab.Jobs);
            _server.Asked.Clear();
            Press("Escort");
            Follow();
            CollectionAssert.Contains(_server.Asked, @"port.jobs {""kind"":""escort"",""sections"":[""board""]}");
            Desk.SetJobsVenueForTests("stickney");
            Follow();
            CollectionAssert.Contains(_server.Asked, @"port.jobs {""venue"":""stickney"",""kind"":""escort"",""sections"":[""board""]}");
            CollectionAssert.IsEmpty(_sent);
        }

        // Done when: a player who offers to crew shows on the board.
        [Test]
        public void APlayerWhoOffersToWork_IsOnTheBoard_AndAPressWritesAPageToThem()
        {
            OpenTrade(TradeTerminalTab.Jobs);
            StringAssert.Contains("Crew #836: Hand, a rating for mining, technician", Desk.JobsTextForTests);
            PressJob("page Hand=");
            Assert.AreEqual("page Hand=", _coord.Hud.CurrentChatInputTextForTests);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsFalse(_coord.Hud.IsTradePanelOpen, "the terminal stands over the input line");
        }

        // Done when: a shipper sees no Deliver button (B-251).
        [Test]
        public void ThePilotDelivers_AndTheShipperHasNoSuchButton()
        {
            const string deliver = "+haul/deliver 18 go";
            var haul = Jobs["work"]["rows"][0];
            haul["can_deliver"] = JsonNode.FromBool(true);
            haul["deliver_blocked_text"] = JsonNode.Null;
            OpenTrade(TradeTerminalTab.Jobs);
            PressJob(deliver);
            CollectionAssert.AreEqual(new[] { deliver }, _sent);
            var poster = JsonNode.NewArray();
            poster.Add(JsonNode.FromString("poster"));
            haul["roles"] = poster;
            _server.Change("port.jobs/work");
            Follow();
            Assert.IsNull(Desk.JobActForTests(deliver));
        }

        // Done when: My Crew lists a hired person, for the first time.
        [Test]
        public void AHiredPerson_IsListed_BoardsOnOnePress_AndIsDischargedOnTwo()
        {
            GiveCrew();
            OpenTrade(TradeTerminalTab.Jobs);
            StringAssert.Contains("Ilya Mendes (#802)", Desk.JobsTextForTests);
            PressJob("+sortie/discharge #802");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: End the hire of Ilya Mendes and settle the last wage", Desk.JobsTextForTests);
            PressJob("+sortie/discharge #802");
            Follow();
            PressJob("+sortie/board #802");
            CollectionAssert.AreEqual(new[] { "+sortie/discharge #802", "+sortie/board #802" }, _sent);
        }

        [Test]
        public void AHire_IsOnTheTermsThatThePlayerRead()
        {
            GiveCrew();
            OpenTrade(TradeTerminalTab.Jobs);
            const string hire = "+sortie/hire #803=ca1d3a514ffcbf9b60b954405a84b87e504f20dda472d976a2689440acee7f23";
            PressJob(hire);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Hire Rook Adeyemi for 10.00cr an IC day", Desk.JobsTextForTests);
            PressJob(hire);
            CollectionAssert.AreEqual(new[] { hire }, _sent);
        }

        [Test]
        public void AClaim_SaysWhyItCannotBeFiled_AndAHullNamesItsPrice()
        {
            _server.Frames["port.operations"]["used_hulls"] = Sample("port_operations_used_hulls.json")["used_hulls"];
            OpenTrade(TradeTerminalTab.Jobs);
            Assert.IsFalse(Desk.JobActForTests("+salvage/claim #892 go").interactable);
            StringAssert.Contains("The registry's books for Occator Rim wait while a field is open there.", Desk.JobsTextForTests);
            PressJob("+salvage/buy #567 go");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Buy OWP-TV-02 (#567) from Tycho Mutual Assurance", Desk.JobsTextForTests);
            PressJob("+salvage/buy #567 go");
            CollectionAssert.AreEqual(new[] { "+salvage/buy #567 go" }, _sent);
        }

        [Test]
        public void TheJobsTab_SaysWhyAnAnswerFailed_AndNotThatTheBoardIsEmpty()
        {
            _server.Refusal = TooFast;
            OpenTrade(TradeTerminalTab.Jobs);
            StringAssert.Contains(TooFast, Desk.JobsTextForTests);
            StringAssert.DoesNotContain("No job", Desk.JobsTextForTests);
        }

        [Test]
        public void ACard_OpensTheTabInPlaceOfACommandThatPrintsTheSame()
        {
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetProfitAdvisorOpen(true);
            Assert.IsTrue(Desk.TriggerProfitAdvisorActionForTests("sortie_crew_terms", string.Empty));
            Follow();
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual(TradeTerminalTab.Jobs, _coord.Hud.ActiveTradeTab);
        }

        [Test]
        public void TheAdvisor_TakesAStackedEscort_InTheShipThatCanGuardHer()
        {
            var guard = Jobs["board"]["rows"][2];
            Jobs["board"] = BookFeed.List(guard);
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetProfitAdvisorOpen(true);
            Desk.SetPreflightTargetForTests("stickney");
            Follow();
            const string take = "+escort/accept 20 with=#468 go";
            PressBay(take);
            CollectionAssert.IsEmpty(_sent);
            PressBay(take);
            CollectionAssert.AreEqual(new[] { take }, _sent, "B-261");
        }
    }
}
