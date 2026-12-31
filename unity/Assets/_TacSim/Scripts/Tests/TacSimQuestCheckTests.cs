using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What becomes of a press on the page of a quest: an answer, a refusal, or silence.</summary>
    [TestFixture]
    internal sealed class TacSimQuestCheckTests
    {
        private const string Command = "+quest/check #326=fitout";
        private static readonly TacSimLogLine Refusal = TacSimLogLine.OfServer("error", "You are deployed. Record this step when you are back.", "You are <b>deployed</b>.");

        private static TacSimQuestCheck Pressed(float at = 100f, bool leaves = true)
        {
            var check = new TacSimQuestCheck();
            check.Begin(TacSimQuestCheck.What.Verify, "fitout", "quest:fitout:verify", Command, at);
            if (leaves) check.NoteSent(Command, at);
            return check;
        }

        [Test]
        public void ARefusalEndsIt_WithTheWordsOfTheServer()
        {
            var check = Pressed();
            Assert.IsTrue(check.RunsAs(TacSimQuestCheck.What.Verify, "fitout"));
            Assert.AreEqual(string.Empty, check.Says);
            Assert.IsTrue(check.NoteAnswer(Refusal));
            Assert.AreEqual((false, TacSimQuestCheck.End.Refused, Refusal.Plain), (check.Runs, check.Ended, check.Says));
            Assert.IsFalse(check.NoteAnswer(TacSimLogLine.OfServer("error", "Another one.", "Another one.")));
            Assert.IsFalse(check.Tick(200f), "it has ended");
            Assert.AreEqual(Refusal.Plain, check.Says);
            check.Stop();
            Assert.AreEqual((TacSimQuestCheck.What.None, string.Empty, string.Empty), (check.Is, check.Says, check.Id));
        }

        [Test]
        public void OnlyALineWithTheTagOfARefusalCounts()
        {
            var check = Pressed();
            Assert.IsFalse(check.NoteAnswer(TacSimLogLine.OfServer("system", "error: no", "error: no")));
            Assert.IsFalse(check.NoteAnswer(TacSimLogLine.OfServer(null, "You cannot do that.", "You cannot do that.")));
            Assert.IsFalse(check.NoteAnswer(TacSimLogLine.Notice("error", "urgent", "Dock 3 is closed.", "Dock 3 is closed.")));
            Assert.IsTrue(check.Runs);
        }

        [Test]
        public void WithoutAnAnswerItEndsAfterFiveSeconds()
        {
            var check = Pressed();
            Assert.IsFalse(check.Tick(104.9f));
            Assert.IsTrue(check.Tick(105f));
            Assert.AreEqual((TacSimQuestCheck.End.NoAnswer, "No answer from the game."), (check.Ended, check.Says));
        }

        [TestCase(100.2f)]
        [TestCase(99f)]
        public void WithAnotherCommandNobodyCanTellWhichOneWasRefused(float other)
        {
            var check = new TacSimQuestCheck();
            if (other < 100f) check.NoteSent("look", other);
            check.Begin(TacSimQuestCheck.What.Accept, "fitout", "id", Command, 100f);
            check.NoteSent(Command, 100f);
            if (other > 100f) check.NoteSent("look", other);
            Assert.IsFalse(check.NoteAnswer(Refusal));
            Assert.IsTrue(check.Runs, "the frame of the quests can still answer");
            Assert.IsTrue(check.Tick(105f));
            Assert.AreEqual((TacSimQuestCheck.End.Unclear, "The game refused something. Its answer is in the log."), (check.Ended, check.Says));
        }

        [Test]
        public void ACommandFromLongAgoIsOver()
        {
            var check = new TacSimQuestCheck();
            check.NoteSent("look", 90f);
            check.Begin(TacSimQuestCheck.What.Accept, "fitout", "id", Command, 100f);
            check.NoteSent(Command, 100f);
            Assert.IsTrue(check.NoteAnswer(Refusal));
        }

        [Test]
        public void ARefusalFromBeforeItLeftIsNotItsOwn()
        {
            var check = Pressed(leaves: false);
            Assert.IsFalse(check.NoteAnswer(Refusal));
            check.NoteSent(Command, 100f);
            Assert.IsTrue(check.NoteAnswer(Refusal));
        }

        [Test]
        public void ACommandThatIsOnItsWayAlreadyCounts()
        {
            var check = new TacSimQuestCheck();
            check.NoteSent(Command, 100f);
            check.Begin(TacSimQuestCheck.What.Verify, "fitout", "id", Command, 100.5f, hasLeft: true);
            Assert.IsTrue(check.NoteAnswer(Refusal));
        }
    }
}
