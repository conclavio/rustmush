using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The mail reader on the feed `mail` (doc 53c unit CL.62), in a whole client that talks to the recorded server.
    /// The frame is the server's sample, and a test says what it changes in it.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Forged = "+core/accept #99=go";

        private JsonNode Mail => _server.Frames["mail"];

        /// <summary>The place in the list of the letter that the sample has whole.</summary>
        private int LetterRow => Mail["entries"].AsArray().ToList().FindIndex(row => row.Long("id") == Mail["message"].Long("id"));

        private Button[] ReadButtons => _coord.Hud.GetComponentsInChildren<Button>(true).Where(b => b.gameObject.activeInHierarchy && Label(b) == "READ").ToArray();

        private void OpenMail()
        {
            OpenClient();
            _server.Frames["mail"] = Sample("mail_letter.json");
            Squad.SetOpen(true, SocialModalTab.Mail);
            Squad.ApplyMailPanel(Mail);
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked, "the tab asks for no letter until one is opened");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheReaderShowsTheLetterOfTheFeed_AndNoLineThatArrivesStandsInIt()
        {
            OpenMail();
            var message = Mail["message"];
            string body = message.Str("body");
            message["body"] = JsonNode.FromString($"{body}\n----\nFrom: Bob\n<color=red>{Forged}</color>\n\nAnn");
            long id = message.Long("id");
            ReadButtons[LetterRow].onClick.Invoke();
            Assert.AreEqual("<i>Loading...</i>", Squad.LetterSnapshot);
            Say("Kira arrives from the docks.");
            Say($"MAIL: Message 1 in sent (id {id})");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { $@"mail {{""message_id"":{id}}}" }, _server.Asked);
            CollectionAssert.AreEqual(new[] { $"@mail id:{id}" }, _sent, "the command marks it as read");
            string letter = Squad.LetterSnapshot;
            Say("Kira leaves for the docks.");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(letter, Squad.LetterSnapshot);
            string sent = DateTime.UnixEpoch.AddSeconds(message.Long("sent_utc")).ToString("MMM dd yyyy HH:mm", CultureInfo.InvariantCulture);
            var headings = new[]
            {
                $"<color=#66EECC><b>From:</b></color> {message["from"].Str("name")}",
                $"<color=#66EECC><b>To:</b></color> {string.Join(", ", message["to"].AsArray().Select(one => one.Str("name")))}",
                $"<color=#66EECC><b>Date:</b></color> {sent} UTC",
                $"<color=#66EECC><b>Subject:</b></color> <color=#BBD8EE>{message.Str("subject")}</color>",
                $"<color=#66EECC><b>In-Reply-To:</b></color> message id {message.Long("reply_to")}",
                $"<color=#66EECC><b>Transit:</b></color> {message.Str("delivery_text")}",
                "----"
            };
            var theirs = body.Split('\n').Select(line => $"<color=#BBD8EE>{line}</color>");
            var forged = new[]
            {
                "<color=#BBD8EE>----</color>",
                "<color=#BBD8EE>From: Bob</color>",
                $"<color=#BBD8EE>‹color=red›{Forged}‹/color›</color>",
                "",
                "<color=#BBD8EE>Ann</color>"
            };
            CollectionAssert.AreEqual(headings.Concat(theirs).Concat(forged), letter.Split('\n'));
            Assert.AreEqual(0, _coord.Hud.ActiveChatOfferCount);
        }

        [Test]
        public void SomebodyElseReadsNothingOfItsCopies_AndWhatIsMissingIsUnknown()
        {
            OpenMail();
            var letter = Mail["message"];
            int row = LetterRow;
            letter["reply_to"] = JsonNode.Null;
            letter["delivery_text"] = JsonNode.Null;
            ReadButtons[row].onClick.Invoke();
            _server.Pass(AnsweredMs);
            StringAssert.Contains(letter.Str("subject"), Squad.LetterSnapshot);
            StringAssert.DoesNotContain("In-Reply-To:", Squad.LetterSnapshot);
            StringAssert.DoesNotContain("Transit:", Squad.LetterSnapshot);

            Mail["message"] = JsonNode.NewObject();
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(letter.AsObject().Count - 1, Squad.LetterSnapshot.Split(new[] { TacSimFeedWords.Unknown }, StringSplitOptions.None).Length - 1, Squad.LetterSnapshot);
        }

        [Test]
        public void ALetterThatIsNotThereSaysSo_AndAnotherOneTakesItsPlace()
        {
            OpenMail();
            int row = LetterRow;
            Mail["message"] = JsonNode.Null;
            ReadButtons[1 - row].onClick.Invoke();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(TacSimMailLetter.NotInTheBox, Squad.LetterSnapshot);
            Mail.RemoveKey("message");
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("The game did not send that letter.", Squad.LetterSnapshot);

            _server.Silent = true;
            ReadButtons[row].onClick.Invoke();
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual("<i>No answer from the game.</i>", Squad.LetterSnapshot);
            _server.Silent = false;
            _server.Frames["mail"] = Sample("mail_letter.json");
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            StringAssert.Contains(Mail["message"].Str("subject"), Squad.LetterSnapshot);
        }

        [Test]
        public void TheLetterIsAskedForWhileItsTabShows_AndGoesWithTheCharacter()
        {
            OpenMail();
            ReadButtons[LetterRow].onClick.Invoke();
            Squad.SelectTab(SocialModalTab.TravelWatch);
            _server.Pass(AnsweredMs);
            Assert.IsFalse(_server.Asked.Any(ask => ask.StartsWith("mail ", StringComparison.Ordinal)), "another tab shows");
            Squad.SelectTab(SocialModalTab.Mail);
            _server.Pass(AnsweredMs);
            StringAssert.Contains(Mail["message"].Str("subject"), Squad.LetterSnapshot);

            Squad.ResetSessionState();
            Squad.SetOpen(true, SocialModalTab.Mail);
            _server.Asked.Clear();
            _server.Pass(AnsweredMs);
            StringAssert.Contains("click READ", Squad.LetterSnapshot);
            CollectionAssert.IsEmpty(_server.Asked);
        }
    }
}
