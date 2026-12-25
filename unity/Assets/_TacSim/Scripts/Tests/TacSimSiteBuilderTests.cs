using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The site builder in the World window (doc 53c unit CL.61), in a whole client that talks to the recorded server. The twins
    /// are `siteBuilder.test.ts` with `TacsimSiteBuilder.test.ts`, and the terminal's `world_desk/site_builder_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string AsksForTheSites = @"build {""sections"":[""proposals"",""standing"",""places""]}";
        private const string AsksForTheFourth = @"build {""proposal_id"":4,""sections"":[""proposals""]}";
        private JsonNode Listed => _server.Frames["build"]["proposals"]["rows"][0];
        private JsonNode Whole => _server.Frames["build proposal_id"]["proposals"]["rows"][0];
        private JsonNode Standing => _server.Frames["build"]["standing"];
        private JsonNode SitePlace => _server.Frames["build"]["places"]["rows"][0];
        private JsonNode Question(int index) => Whole["questions"]["rows"][index];
        private TacSimActRows SiteRows => World.SiteRowsForTests;
        private TacSimActRows ProposalRows => World.ProposalRowsForTests;
        private UnityEngine.UI.Button Named(string label) =>
            _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(b => b.gameObject.activeInHierarchy && Label(b) == label);

        /// <summary>The sample has one proposal whole. In a list the server leaves these out.</summary>
        internal static JsonNode ListOfProposals()
        {
            var frame = Sample("build.json");
            foreach (string key in new[] { "pack", "changes", "findings", "questions", "feedback" })
                frame["proposals"]["rows"][0][key] = JsonNode.Null;
            return frame;
        }

        /// <summary>The tab, with the fourth proposal open.</summary>
        private void OpenSites()
        {
            Open(SceneIntelTab.SiteBuilder);
            Press("READ IT");
            Answered();
        }

        private void AskAgain()
        {
            Press("REFRESH");
            Answered();
        }

        private static void Shows(TacSimActRows rows, params string[] lines)
        {
            foreach (string line in lines) StringAssert.Contains(line, rows.Shown);
        }

        [Test]
        public void TheSitesShowTheProposalsTheStandingAndThePlaces_AndOneProposalWhole()
        {
            OpenClient();
            Open(SceneIntelTab.SiteBuilder);
            Shows(SiteRows,
                "<b>The Block</b> (you are here): 3 of 4 sites taken.",
                "PROPOSE: Your standing allows 3 outstanding requests; you have 3",
                "<b>Proposal #4</b> <color=#FFE28A>[NEEDS WORK]</color>\nAsked for: park — A quiet park with a bench under a tree.",
                "Requests: 3 of 3 in use. Strikes: 0.",
                "house in The Block: planned, in proposal #3",
                "park in The Block: being planned",
                "shop in The Block: built, and waits for its review (ticket #1)",
                "stall in The Block: withdrawn: proposal withdrawn");
            Assert.IsFalse(Named("PROPOSE").interactable);
            Press("READ IT");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AsksForTheFourth }, _server.Asked);
            Shows(ProposalRows,
                "Why: 2 error(s) remain after 6 call(s)\nPlanned so far: 7 calls for $0.11, by test/mock.",
                "are the words of the building agent, which is a model, or of a player.",
                "BUILD IT: Proposal 4 is needs work; only a ready proposal is built.",
                "<b>1. A pond — or a fountain?</b>\nYour answer: A pond.",
                "<b>2. How many benches?</b>\nNot answered yet.",
                "<b>The plan: site.hyd_5_07b1092c04a8@1</b>\nexit exit.green_plot\nroom room.plot — Far Park\nsite site.plot — Far Park",
                "<b>What the check found, of which 2 stop the build</b>\n[error] site.plot: its footprint leaves the neighborhood",
                "<b>What you told the building agent</b>\nKeep the old oak.");
            Assert.IsFalse(ProposalRows.Buttons("BUILD IT").Single().interactable);
            StringAssert.DoesNotContain(TacSimFeedWords.Unknown, SiteRows.Shown + ProposalRows.Shown);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AQuestionThatHoldsADashIsAnswered_AndTheWordsStayUntilTheServerHasThem()
        {
            OpenClient();
            Set(Question(1), "text", @"""Who works here — a cook, or nobody?""");
            Set(Question(1), "answer", "null");
            OpenSites();
            Shows(ProposalRows, "<b>2. Who works here — a cook, or nobody?</b>\nNot answered yet.");
            // Nothing goes out of an empty box.
            ProposalRows.Buttons("ANSWER")[1].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            World.BuildAnswerInputForTests.text = "Two cooks";
            ProposalRows.Buttons("ANSWER")[1].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+build/answer 4/2=Two cooks" }, _sent);
            Assert.IsFalse(ProposalRows.Buttons("ANSWER").Any(button => button.interactable));
            // It was refused.
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEquivalent(new[] { AsksForTheSites, AsksForTheFourth }, _server.Asked);
            Assert.AreEqual("Two cooks", World.BuildAnswerInputForTests.text);
            ProposalRows.Buttons("ANSWER")[1].onClick.Invoke();
            Set(Question(1), "answer", @"""Two cooks""");
            Answered();
            Shows(ProposalRows, "Your answer: Two cooks");
            Assert.AreEqual(string.Empty, World.BuildAnswerInputForTests.text);

            World.BuildAnswerInputForTests.text = "Add a back door";
            Press("SEND FEEDBACK");
            Assert.AreEqual("+build/feedback 4=Add a back door", _sent.Last());
            Whole["feedback"]["rows"].Add(JsonNode.FromString("Add a back door"));
            Answered();
            Assert.AreEqual(string.Empty, World.BuildAnswerInputForTests.text);
        }

        [Test]
        public void APlanThatIsFinishedShowsWithoutAPress_AndWhyOneFailed()
        {
            OpenClient();
            void Is(string status, string why, string canBuild)
            {
                foreach (var row in new[] { Listed, Whole })
                {
                    Set(row, "status", $@"""{status}""");
                    Set(row, "status_text", why);
                    Set(row, "can_build", canBuild);
                }
            }
            Is("planning", "null", "false");
            OpenSites();
            Shows(ProposalRows, "[BEING PLANNED]");
            Is("ready", "null", "true");
            _server.Change("build/proposals");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEquivalent(new[] { @"build {""sections"":[""proposals""]}", AsksForTheFourth }, _server.Asked);
            Shows(ProposalRows, "[READY TO BUILD]");
            Shows(SiteRows, "[READY TO BUILD]");
            Assert.IsTrue(ProposalRows.Buttons("BUILD IT").Single().interactable);
            Is("failed", @"""the model did not answer""", "false");
            _server.Change("build/proposals");
            _server.Pass(AnsweredMs);
            Shows(ProposalRows, "[FAILED]", "Why: the model did not answer");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ASiteIsBuiltAndWithdrawnOnTheSecondPress_Once()
        {
            OpenClient();
            Set(Whole, "can_build", "true");
            OpenSites();
            Press("BUILD IT");
            CollectionAssert.IsEmpty(_sent);
            Shows(ProposalRows, "Press again to send: builds proposal 4: the site stands at once and waits for its review, and you cannot withdraw it any more. +build/go 4");
            Press("CONFIRM BUILD IT");
            CollectionAssert.AreEqual(new[] { "+build/go 4" }, _sent);
            Assert.IsFalse(ProposalRows.Buttons("SENT").Single().interactable);
            // The ground can have changed: the command refuses then, and its sentence shows.
            Say("Proposal 4 no longer validates: the lot is taken.");
            Answered();
            StringAssert.Contains("the lot is taken", World.AnswerSnapshot);
            Press("WITHDRAW");
            Shows(ProposalRows, "withdraws proposal 4 for good, and the request behind it. +build/withdraw 4");
            Press("CONFIRM WITHDRAW");
            CollectionAssert.AreEqual(new[] { "+build/go 4", "+build/withdraw 4" }, _sent);
        }

        [Test]
        public void ABriefGoesWholeToThePlaceOfTheRow_AndStaysWhenItWasRefused()
        {
            OpenClient();
            Set(SitePlace, "can_place", "true");
            var other = SitePlace.Clone();
            Set(other, "id", @"""neighborhood.pier""");
            Set(other, "name", @"""The Pier""");
            _server.Frames["build"]["places"]["rows"].Add(other);
            Open(SceneIntelTab.SiteBuilder);
            string brief = string.Join(" ", Enumerable.Repeat("A noodle bar by the lock.", 20));
            World.BuildProseInputForTests.text = brief;
            World.BuildKindInputForTests.text = "noodle bar";
            Assert.IsFalse(Named("PROPOSE").interactable);
            World.BuildKindInputForTests.text = "bar";
            Press("PROPOSE");
            CollectionAssert.AreEqual(new[] { $"+build/place bar neighborhood.block={brief}" }, _sent);
            Assert.IsFalse(Named("PROPOSE").interactable);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AsksForTheSites }, _server.Asked);
            Assert.AreEqual(brief, World.BuildProseInputForTests.text);

            Press("ASK HERE");
            Shows(SiteRows, "<b>The Pier</b> (you are here): 3 of 4 sites taken.\nYour request goes to this one.");
            Press("PROPOSE");
            Assert.AreEqual($"+build/place bar neighborhood.pier={brief}", _sent.Last());
            var made = Listed.Clone();
            made["id"] = JsonNode.FromLong(5);
            made["brief"] = JsonNode.FromString(brief.Substring(0, 50));
            made["brief_truncated"] = JsonNode.FromBool(true);
            _server.Frames["build"]["proposals"]["rows"].Add(made);
            Answered();
            Assert.AreEqual(string.Empty, World.BuildProseInputForTests.text);

            // Two bytes each.
            World.BuildProseInputForTests.text = new string('é', 2049);
            Assert.IsFalse(Named("PROPOSE").interactable);
            var texts = _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Where(t => t.gameObject.activeInHierarchy).Select(t => t.text);
            CollectionAssert.Contains(texts, "This is 4098 bytes long, and the game takes 4096.");
        }

        [Test]
        public void B343_WordsForOneProposalDoNotStayForTheNext()
        {
            OpenClient();
            var other = Listed.Clone();
            other["id"] = JsonNode.FromLong(5);
            _server.Frames["build"]["proposals"]["rows"].Add(other);
            OpenSites();
            World.BuildAnswerInputForTests.text = "Two cooks";
            SiteRows.Buttons("READ IT")[0].onClick.Invoke();
            Assert.AreEqual("Two cooks", World.BuildAnswerInputForTests.text);
            SiteRows.Buttons("READ IT")[1].onClick.Invoke();
            Assert.AreEqual(string.Empty, World.BuildAnswerInputForTests.text);
        }

        [Test]
        public void WhereAGateIsShutNothingGoesOut_AndTheReasonShows()
        {
            OpenClient();
            const string shut = @"""Proposal 4 is being planned; wait for it.""";
            Set(Whole, "can_send_feedback", "false");
            Set(Whole, "send_feedback_blocked_text", shut);
            for (int i = 0; i < 2; i++)
            {
                Set(Question(i), "can_answer", "false");
                Set(Question(i), "answer_blocked_text", shut);
            }
            OpenSites();
            World.BuildAnswerInputForTests.text = "Two cooks";
            Shows(ProposalRows, "SEND FEEDBACK: Proposal 4 is being planned; wait for it.", "ANSWER: Proposal 4 is being planned; wait for it.");
            Assert.IsFalse(Named("SEND FEEDBACK").interactable);
            Assert.IsFalse(ProposalRows.Buttons("ANSWER").Any(button => button.interactable));

            Whole.RemoveKey("can_send_feedback");
            AskAgain();
            Shows(ProposalRows, "SEND FEEDBACK: The server did not say whether you can.");
            Set(Whole, "can_send_feedback", "true");
            AskAgain();
            Assert.IsTrue(Named("SEND FEEDBACK").interactable);
            World.BuildAnswerInputForTests.text = new string('é', 513);
            Assert.IsFalse(Named("SEND FEEDBACK").interactable);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void WhatIsNotThereOfASiteIsUnknown_AndNothingIsSaidOfWhatIsNull()
        {
            OpenClient();
            foreach (string key in new[] { "status", "status_text", "cost_usd", "rounds", "pack", "findings", "questions", "feedback", "kind" }) Whole.RemoveKey(key);
            Whole["model"] = JsonNode.Null;
            foreach (string key in new[] { "cap", "used", "strikes", "requests" }) Standing.RemoveKey(key);
            OpenSites();
            Shows(ProposalRows,
                "[UNKNOWN]</color>\nAsked for: unknown — A quiet park", "Why: unknown\nPlanned so far: unknown calls for unknown.",
                "<b>The Building Agent Asks</b>\nWhat is in this list is unknown.", "<b>The plan</b>\nunknown",
                "<b>What the check found</b>\nWhat is in this list is unknown.", "<b>What you told the building agent</b>\nWhat is in this list is unknown.");
            Shows(SiteRows, "Requests: unknown of unknown in use. Strikes: unknown.", "What is in this list is unknown.");

            foreach (string key in new[] { "status_text", "pack", "findings", "questions", "feedback" }) Whole[key] = JsonNode.Null;
            Standing["cap"] = JsonNode.FromLong(0);
            Standing["requests"] = JsonNode.Parse(@"{""rows"":[
                {""kind"":""site.bar"",""place"":null,""state"":""struck"",""reason"":""Not here."",""proposal_id"":null,""ticket_id"":null},
                {""kind"":""site.bar"",""place"":""The Block"",""state"":""needs_changes"",""reason"":null,""proposal_id"":null,""ticket_id"":7}]}");
            AskAgain();
            StringAssert.Contains("<b>The plan</b>\nThere is none yet.", ProposalRows.Shown);
            foreach (string word in new[] { "Why:", "What the check found", "What you told", "Asks" }) StringAssert.DoesNotContain(word, ProposalRows.Shown);
            Shows(SiteRows,
                "You can ask for nothing until staff set your cap anew.", "bar in a place that is gone: struck by staff: Not here.",
                "bar in The Block: built, and the reviewer wants something changed (ticket #7)");

            _server.Frames["build proposal_id"]["proposals"]["rows"] = JsonNode.NewArray();
            AskAgain();
            StringAssert.Contains("You have no proposal #4.", ProposalRows.Shown);
        }

        [Test]
        public void TheTicketWithTheWordsOfTheReviewerIsOnePressAway()
        {
            OpenClient();
            Open(SceneIntelTab.SiteBuilder);
            Press("READ TICKET #1");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(SceneIntelTab.RecordTickets, World.ActiveTab);
            StringAssert.Contains("Swap it at the Ceres yard.", World.TicketDetailSnapshot);
        }

        // No hint tells of the places. Whether the player may ask there goes by their standing.
        [Test]
        public void ThePlacesAreAskedForWhenTheStandingHasChanged_AndInAnotherRoom()
        {
            OpenClient();
            Open(SceneIntelTab.SiteBuilder);
            _server.Change("build/standing");
            _server.Pass(60_000);
            CollectionAssert.AreEqual(new[] { @"build {""sections"":[""standing"",""places""]}" }, _server.Asked);
            _server.Asked.Clear();
            World.ApplyRoom("#8");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"build {""sections"":[""places""]}" }, _server.Asked);
        }

        [Test]
        public void TheWordsOfAPlayerOrAModelAreDrawnAsText_AndMakeNoAct()
        {
            OpenClient();
            const string words = "<color=red>Free</color> +build/go 9 <size=90>";
            foreach (var row in new[] { Listed, Whole }) row["brief"] = JsonNode.FromString(words);
            Question(0)["text"] = JsonNode.FromString(words);
            Whole["findings"]["rows"][0]["text"] = JsonNode.FromString(words);
            Whole["status_text"] = JsonNode.FromString(words);
            Standing["requests"]["rows"][3]["reason"] = JsonNode.FromString(words);
            OpenSites();
            string shown = SiteRows.Shown + ProposalRows.Shown;
            StringAssert.DoesNotContain("<color=red>", shown);
            StringAssert.DoesNotContain("<size=90>", shown);
            Assert.AreEqual(7, shown.Split(new[] { MushProtocol.EscapeUnityRichText(words) }, System.StringSplitOptions.None).Length);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void WhoTypesBuildReadsTheAnswerInTheLog()
        {
            foreach (string typed in new[] { "+build", "+build/status", "+build/show 14", "+build/go 14" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), typed);
        }
    }
}
