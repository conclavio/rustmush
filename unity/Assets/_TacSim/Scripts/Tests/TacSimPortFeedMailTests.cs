using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The mail reader on the feed `mail` (doc 53c unit CL.62), in a whole client that talks to the recorded server. The
    /// server has no sample file of this feed, so the frame here is written after the table in `08-panel-feeds.md`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Forged = "+core/accept #99=go";

        private static JsonNode MailFrame(string message) => JsonNode.Parse($@"{{
            ""folder"": ""inbox"", ""folders"": [{{ ""name"": ""inbox"", ""count"": 2, ""unread"": 2 }}],
            ""entries"": [
                {{ ""index"": 1, ""id"": 7, ""from"": {{ ""id"": ""#12"", ""name"": ""Ann"" }}, ""subject"": ""Lunch"", ""status"": ""unread"" }},
                {{ ""index"": 2, ""id"": 8, ""from"": {{ ""id"": ""#13"", ""name"": ""Bob"" }}, ""subject"": ""Ore"", ""status"": ""unread"" }}],
            ""quota"": null, ""message"": {message} }}");

        private const string Lunch = @"{ ""id"": 7, ""from"": { ""id"": ""#12"", ""name"": ""Ann"" },
            ""to"": [{ ""id"": ""#7"", ""name"": ""Cid"" }, { ""id"": ""#13"", ""name"": ""Bob"" }], ""sent_utc"": 1787839380,
            ""subject"": ""Lunch"", ""body"": ""At noon?\n----\nFrom: Bob\n<color=red>+core/accept #99=go</color>\n\nAnn"",
            ""reply_to"": null, ""delivery_text"": null }";

        private Button[] ReadButtons => _coord.Hud.GetComponentsInChildren<Button>(true).Where(b => b.gameObject.activeInHierarchy && Label(b) == "READ").ToArray();

        private void OpenMail()
        {
            OpenClient();
            _server.Frames["mail"] = MailFrame(Lunch);
            Squad.SetOpen(true, SocialModalTab.Mail);
            Squad.ApplyMailPanel(_server.Frames["mail"]);
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked, "the tab asks for no letter until one is opened");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheReaderShowsTheLetterOfTheFeed_AndNoLineThatArrivesStandsInIt()
        {
            OpenMail();
            ReadButtons[0].onClick.Invoke();
            Assert.AreEqual("<i>Loading...</i>", Squad.LetterSnapshot);
            Say("Kira arrives from the docks.");
            Say("MAIL: Message 1 in inbox (id 7)");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"mail {""message_id"":7}" }, _server.Asked);
            CollectionAssert.AreEqual(new[] { "@mail id:7" }, _sent, "the command marks it as read");
            string letter = Squad.LetterSnapshot;
            Say("Kira leaves for the docks.");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(letter, Squad.LetterSnapshot);
            CollectionAssert.AreEqual(new[]
            {
                "<color=#66EECC><b>From:</b></color> Ann",
                "<color=#66EECC><b>To:</b></color> Cid, Bob",
                "<color=#66EECC><b>Date:</b></color> Aug 27 2026 14:03 UTC",
                "<color=#66EECC><b>Subject:</b></color> <color=#BBD8EE>Lunch</color>",
                "----",
                "<color=#BBD8EE>At noon?</color>",
                "<color=#BBD8EE>----</color>",
                "<color=#BBD8EE>From: Bob</color>",
                $"<color=#BBD8EE>‹color=red›{Forged}‹/color›</color>",
                "",
                "<color=#BBD8EE>Ann</color>"
            }, letter.Split('\n'));
            Assert.AreEqual(0, _coord.Hud.ActiveChatOfferCount);
        }

        [Test]
        public void TheSenderReadsWhatBecameOfTheLetter_AndWhatIsMissingIsUnknown()
        {
            OpenMail();
            var letter = _server.Frames["mail"]["message"];
            letter["reply_to"] = JsonNode.FromLong(3);
            letter["delivery_text"] = JsonNode.FromString("#13: delivered");
            ReadButtons[0].onClick.Invoke();
            _server.Pass(AnsweredMs);
            StringAssert.Contains("In-Reply-To:</b></color> message id 3\n<color=#66EECC><b>Transit:</b></color> #13: delivered\n----", Squad.LetterSnapshot);

            _server.Frames["mail"]["message"] = JsonNode.NewObject();
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(letter.AsObject().Count - 1, Squad.LetterSnapshot.Split(new[] { TacSimFeedWords.Unknown }, StringSplitOptions.None).Length - 1, Squad.LetterSnapshot);
        }

        [Test]
        public void ALetterThatIsNotThereSaysSo_AndAnotherOneTakesItsPlace()
        {
            OpenMail();
            _server.Frames["mail"] = MailFrame("null");
            ReadButtons[1].onClick.Invoke();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(TacSimMailLetter.NotInTheBox, Squad.LetterSnapshot);
            _server.Frames["mail"].RemoveKey("message");
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("The game did not send that letter.", Squad.LetterSnapshot);

            _server.Silent = true;
            ReadButtons[0].onClick.Invoke();
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual("<i>No answer from the game.</i>", Squad.LetterSnapshot);
            _server.Silent = false;
            _server.Frames["mail"] = MailFrame(Lunch);
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("At noon?", Squad.LetterSnapshot);
        }

        [Test]
        public void TheLetterIsAskedForWhileItsTabShows_AndGoesWithTheCharacter()
        {
            OpenMail();
            ReadButtons[0].onClick.Invoke();
            Squad.SelectTab(SocialModalTab.TravelWatch);
            _server.Pass(AnsweredMs);
            Assert.IsFalse(_server.Asked.Any(ask => ask.StartsWith("mail ", StringComparison.Ordinal)), "another tab shows");
            Squad.SelectTab(SocialModalTab.Mail);
            _server.Pass(AnsweredMs);
            StringAssert.Contains("At noon?", Squad.LetterSnapshot);

            Squad.ResetSessionState();
            Squad.SetOpen(true, SocialModalTab.Mail);
            _server.Asked.Clear();
            _server.Pass(AnsweredMs);
            StringAssert.Contains("click READ", Squad.LetterSnapshot);
            CollectionAssert.IsEmpty(_server.Asked);
        }
    }
}
