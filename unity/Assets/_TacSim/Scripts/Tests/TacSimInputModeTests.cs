using System.Linq;
using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What goes to the server for the words in the field and the mode beside it, and which mode a line that is put there gets.</summary>
    [TestFixture]
    internal sealed class TacSimInputModeTests
    {
        private static readonly string[] Channels = { "pub" };

        [TestCase(LogInputMode.Command, null, " look ", "look")]
        [TestCase(LogInputMode.Command, null, "say hello", "say hello")]
        [TestCase(LogInputMode.Say, null, "hello", "say hello")]
        [TestCase(LogInputMode.Say, null, "look", "say look")]
        [TestCase(LogInputMode.Pose, null, "waves", "pose waves")]
        [TestCase(LogInputMode.Page, "Margit Søndergaard-Achebe", "are you there", "page Margit Søndergaard-Achebe=are you there")]
        [TestCase(LogInputMode.Page, "Bob", "1 + 1 = 2", "page Bob=1 + 1 = 2")]
        [TestCase(LogInputMode.Page, null, "Bob = 1 + 1 = 2", "page Bob=1 + 1 = 2")]
        [TestCase(LogInputMode.Page, "", "hello", "page hello")]
        [TestCase(LogInputMode.Say, null, "   ", "")]
        [TestCase(LogInputMode.Say, null, null, "")]
        public void TheModeGoesBeforeTheWords(LogInputMode mode, string to, string typed, string line) =>
            Assert.AreEqual(line, TacSimInputMode.LineOf(mode, to, typed, Channels));

        [TestCase("+ship")]
        [TestCase("@emit Rain falls.")]
        [TestCase("/who")]
        [TestCase("\"hello")]
        [TestCase(":waves")]
        [TestCase(";'s eyes narrow")]
        [TestCase("\\Rain falls.")]
        [TestCase("pub hello")]
        [TestCase("PUB :waves")]
        public void ALineThatSaysWhatItIsWinsOverEachMode_ButOnlyACommandWinsOverAPage(string typed)
        {
            foreach (var mode in new[] { LogInputMode.Command, LogInputMode.Say, LogInputMode.Pose })
                Assert.AreEqual(typed, TacSimInputMode.LineOf(mode, "Bob", typed, Channels), mode.ToString());
            bool wins = TacSimInputMode.IsCommand(typed);
            Assert.AreEqual(wins ? typed : $"page Bob={typed}", TacSimInputMode.LineOf(LogInputMode.Page, "Bob", typed, Channels));
            Assert.AreEqual(wins ? typed : $"page {typed}", TacSimInputMode.LineOf(LogInputMode.Page, null, typed, Channels), "and none goes out to all because nobody is named yet");
            Assert.AreEqual(wins ? LogInputMode.Command : LogInputMode.Page, TacSimInputMode.Lit(LogInputMode.Page, typed), "the field says where it goes");
        }

        [Test]
        public void CommandIsLitWhileTheLineIsOne()
        {
            Assert.AreEqual(LogInputMode.Command, TacSimInputMode.Lit(LogInputMode.Say, " +ship"));
            Assert.AreEqual(LogInputMode.Say, TacSimInputMode.Lit(LogInputMode.Say, "ship"));
            Assert.AreEqual(LogInputMode.Say, TacSimInputMode.Lit(LogInputMode.Say, ""));
            Assert.AreEqual(LogInputMode.Page, TacSimInputMode.Lit(LogInputMode.Page, null));
        }

        [TestCase("say Nadia Okafor-Sato, ", LogInputMode.Say, "Ann", "Nadia Okafor-Sato, ")]
        [TestCase("SAY hello", LogInputMode.Say, "Ann", "hello")]
        [TestCase("pose waves", LogInputMode.Pose, "Ann", "waves")]
        [TestCase("page Hand=", LogInputMode.Page, "Hand", "")]
        [TestCase("p Bob=a=b", LogInputMode.Page, "Bob", "a=b")]
        [TestCase("page ", LogInputMode.Page, null, "")]
        [TestCase("page Bob", LogInputMode.Page, null, "Bob")]
        [TestCase("ORDER DT:42:7:3 ALL ", LogInputMode.Command, "Ann", "ORDER DT:42:7:3 ALL ")]
        [TestCase("goto n", LogInputMode.Command, "Ann", "goto n")]
        [TestCase("whisper Bob=hi", LogInputMode.Command, "Ann", "whisper Bob=hi")]
        [TestCase("say", LogInputMode.Command, "Ann", "say")]
        public void ALineThatIsPutThereBringsItsMode_AndAnOrderIsNeverSpoken(string line, LogInputMode mode, string to, string words)
        {
            foreach (var now in new[] { LogInputMode.Command, LogInputMode.Say, LogInputMode.Pose, LogInputMode.Page })
                Assert.AreEqual((mode, to, words), TacSimInputMode.Of(line, now, "Ann", Channels), now.ToString());
        }

        [TestCase("+")]
        [TestCase("+market/buy #4=")]
        [TestCase("@")]
        [TestCase(":waves")]
        [TestCase("")]
        public void ACommandThatSaysSoLeavesTheMode(string line) =>
            Assert.AreEqual((LogInputMode.Say, "Bob", line), TacSimInputMode.Of(line, LogInputMode.Say, "Bob", Channels));

        [TestCase("p Bob=:waves", "Bob", ":waves")]
        [TestCase("page Bob=pub is closed", "Bob", "pub is closed")]
        public void APageMayBeginWithAMark(string line, string to, string words) =>
            Assert.AreEqual((LogInputMode.Page, to, words), TacSimInputMode.Of(line, LogInputMode.Command, null, Channels));

        /// <summary>What comes back from the history goes out as it did the first time, whatever it says.</summary>
        [Test]
        public void ALineGoesOutAsItWasPutThere()
        {
            foreach (string line in new[]
            {
                "say hello", "say +ship is a command", "say pub is closed", "say :waves", "say \"hello\" she said", "pose waves", "pose pub crawls", "page Bob=hi", "page Bob=+ship", "page Bob", "+ship", "look",
                ":waves", "\"hello", "pub hello", "whisper Bob=hi", "page Bob=:waves", "page Bob=pub is closed", "ORDER DT:42 HOLD",
            })
            foreach (var now in new[] { LogInputMode.Say, LogInputMode.Page })
            {
                var (mode, to, words) = TacSimInputMode.Of(line, now, "Carol", Channels);
                Assert.AreEqual(line, TacSimInputMode.LineOf(mode, to, words, Channels), now.ToString());
            }
        }

        /// <summary>The room sees "..." over the player. A command and a page are nothing for it.</summary>
        [Test]
        public void OnlyWhatTheRoomWillHearIsShownAsWriting()
        {
            bool Shows(LogInputMode mode, string typed) => TacSimInputMode.Composes(mode, typed, Channels);
            Assert.IsTrue(Shows(LogInputMode.Say, "hello"));
            Assert.IsTrue(Shows(LogInputMode.Pose, "waves"));
            Assert.IsTrue(Shows(LogInputMode.Say, ":waves"));
            Assert.IsFalse(Shows(LogInputMode.Command, "look"));
            Assert.IsFalse(Shows(LogInputMode.Page, "a secret"));
            foreach (string typed in new[] { "+ship", "@emit a", "/a", "pub hello", " ", "", null }) Assert.IsFalse(Shows(LogInputMode.Say, typed), typed);
        }

        [Test]
        public void TheOneWhoGotAPageIsKnown()
        {
            Assert.AreEqual("Margit Søndergaard-Achebe", TacSimInputMode.PagedIn("page Margit Søndergaard-Achebe=hello"));
            Assert.AreEqual("Bob", TacSimInputMode.PagedIn("p Bob = a=b"));
            foreach (string line in new[] { "page Bob", "page Bob=", "whisper Bob=hi", "say page Bob=hi", "", null }) Assert.IsNull(TacSimInputMode.PagedIn(line), line);
        }
    }
}
