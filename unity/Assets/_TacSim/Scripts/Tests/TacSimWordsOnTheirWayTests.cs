using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The letter, a line on a channel, a new channel and a note in the window of the mail: the words stay in their boxes until the game has
    /// them, and go out once.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string LetterLine = "@mail/quick Kira=Ore/Meet me at the dock.";
        private const int LetterWentMs = 2 * AnsweredMs;

        /// <summary>The folder SENT with letters of these numbers, all with one subject, and the first part of a long one with `more`.</summary>
        private void SentFolderHas(long[] ids, int more = 0)
        {
            var entries = JsonNode.NewArray();
            foreach (long id in ids) entries.Add(JsonNode.Parse($@"{{""index"":1,""id"":{id},""from"":{{""id"":""#7"",""name"":""Ann""}},""subject"":""Ore"",""status"":""read""}}"));
            _server.Frames["mail"] = Sample("mail_letter.json");
            _server.Frames["mail folder"] = RecordedPortServer.Object(("folder", JsonNode.FromString("sent")), ("entries", entries), ("total", JsonNode.FromLong(ids.Length + more)));
        }

        private void WriteLetter()
        {
            OpenClient();
            SentFolderHas(new long[] { 3, 5 });
            Open(SocialModalTab.Mail);
            var boxes = Squad.LetterBoxesForTests;
            (boxes.To.text, boxes.Subject.text, boxes.Body.text) = ("Kira", "Ore", "Meet me at the dock.");
        }

        private string Letter
        {
            get
            {
                var boxes = Squad.LetterBoxesForTests;
                return $"{boxes.To.text}|{boxes.Subject.text}|{boxes.Body.text}";
            }
        }

        private const string WholeLetter = "Kira|Ore|Meet me at the dock.";

        private void SendLetter() => Squad.LetterButtonForTests.onClick.Invoke();
        private (string Says, bool CanPress, string Label) Form =>
            (Squad.LetterStatusForTests, Squad.LetterButtonForTests.interactable, Label(Squad.LetterButtonForTests));

        private void Refuse(string line) =>
            _server.Deliver("sys", $@"[{{""text"":""{line}"",""tag"":""error""}}]");

        [Test]
        public void ALetterLeavesTheFormWhenItIsInTheFolderSent()
        {
            WriteLetter();
            SendLetter();
            Assert.AreEqual((TacSimSocialAndMailModal.LetterOnItsWay, false, "SEND IC MAIL"), Form);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { LetterLine }, _sent, "the folder is read before");
            Assert.AreEqual((WholeLetter, TacSimSocialAndMailModal.LetterOnItsWay), (Letter, Form.Says));
            SentFolderHas(new long[] { 3, 5, 9 });
            Say("MAIL: Message 9 queued for IC transit. Delivery is not yet confirmed.");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(("Kira||", "The letter to Kira is in your folder SENT."), (Letter, Form.Says));
            StringAssert.Contains("Message 9 queued", Squad.AnswerSnapshot, "the server's own answer stands there");
            Assert.IsTrue(Form.CanPress);
            CollectionAssert.AreEqual(new[] { LetterLine }, _sent);
        }

        [Test]
        public void ALetterThatIsRefusedStays_WithTheReason_AndCanGoOutAgain()
        {
            WriteLetter();
            SendLetter();
            _server.Pass(AnsweredMs);
            Refuse("I don't recognize <Kira>.");
            _server.Pass(AnsweredMs);
            Assert.AreEqual((TacSimSocialAndMailModal.LetterRefused, true, "SEND IC MAIL"), Form);
            Assert.AreEqual(WholeLetter, Letter);
            StringAssert.Contains("I don't recognize ‹Kira›.", Squad.AnswerSnapshot);

            SendLetter();
            _server.Pass(AnsweredMs);
            SentFolderHas(new long[] { 3, 5, 6 });
            _server.Pass(AnsweredMs);
            Assert.AreEqual("Kira||", Letter);
            CollectionAssert.AreEqual(new[] { LetterLine, LetterLine }, _sent);
        }

        [Test]
        public void ASecondPressSendsNoSecondLetter()
        {
            WriteLetter();
            SendLetter();
            SendLetter();
            Squad.SubmitQuickMail();
            _server.Pass(AnsweredMs);
            Squad.SubmitQuickMail();
            Squad.SubmitQuickMail();
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { LetterLine }, _sent);
        }

        /// <summary>The frame has the 50 oldest letters of the folder, so only their number tells of a new one.</summary>
        [Test]
        public void InALongFolderTheNumberOfTheLettersTells()
        {
            WriteLetter();
            SentFolderHas(new long[] { 3, 5 }, more: 60);
            SendLetter();
            _server.Pass(AnsweredMs);
            SentFolderHas(new long[] { 3, 5 }, more: 61);
            _server.Pass(AnsweredMs);
            Assert.AreEqual("Kira||", Letter);
        }

        [Test]
        public void WithoutAnAnswerBefore_NothingGoesOut()
        {
            WriteLetter();
            _server.Silent = true;
            SendLetter();
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual(($"No answer from the game. {TacSimSocialAndMailModal.LetterNotSent}", true, "SEND IC MAIL"), Form);
            Assert.AreEqual(WholeLetter, Letter);
            CollectionAssert.IsEmpty(_sent);
        }

        /// <summary>Nobody knows whether the letter went out. The button then only looks for it.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void WithoutAnAnswerAfter_ThePressLooksForTheLetter(bool wasTaken)
        {
            WriteLetter();
            SendLetter();
            _server.Pass(AnsweredMs);
            _server.Silent = true;
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual(($"No answer from the game. {TacSimSocialAndMailModal.LetterUnsure}", true, "CHECK SENT"), Form);
            Assert.AreEqual(WholeLetter, Letter);

            _server.Silent = false;
            if (wasTaken) SentFolderHas(new long[] { 3, 5, 9 });
            SendLetter();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(wasTaken ? "Kira||" : WholeLetter, Letter);
            Assert.AreEqual((wasTaken ? "The letter to Kira is in your folder SENT." : TacSimSocialAndMailModal.LetterRefused, true, "SEND IC MAIL"), Form);
            CollectionAssert.AreEqual(new[] { LetterLine }, _sent);
        }

        [Test]
        public void ALetterGoesOnWhileTheWindowIsClosed()
        {
            WriteLetter();
            SendLetter();
            Squad.SetOpen(false);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { LetterLine }, _sent);
            SentFolderHas(new long[] { 3, 5, 9 });
            _server.Pass(AnsweredMs);
            Assert.AreEqual("Kira||", Letter);
        }

        [Test]
        public void WhatWasWrittenAnewWhileALetterWasOnItsWayStays()
        {
            WriteLetter();
            SendLetter();
            _server.Pass(AnsweredMs);
            Squad.LetterBoxesForTests.Body.text = "Another thought.";
            SentFolderHas(new long[] { 3, 5, 9 });
            _server.Pass(AnsweredMs);
            Assert.AreEqual("Kira|Ore|Another thought.", Letter);
        }

        [Test]
        public void WhyALetterCannotGoStandsOverTheForm_AndTheLetterThatIsReadStays()
        {
            OpenMail();
            ReadButtons[LetterRow].onClick.Invoke();
            _server.Pass(AnsweredMs);
            string read = Squad.LetterSnapshot;
            SendLetter();
            Assert.AreEqual(("Enter a valid recipient name without '='.", read), (Form.Says, Squad.LetterSnapshot));
        }

        [Test]
        public void WithoutAConnectionNothingOfTheWindowGoesOut_AndTheWordsStay()
        {
            WriteLetter();
            const string why = "Not connected. Nothing can be sent now.";
            Squad.WhyNothingGoes = () => why;
            SendLetter();
            _server.Pass(LetterWentMs);
            Assert.AreEqual((why, true, WholeLetter), (Form.Says, Form.CanPress, Letter));

            Squad.ApplyComsysPanel(ChannelsOf("Trade"));
            Squad.SelectTab(SocialModalTab.Channels);
            Squad.ChannelBoxForTests.text = "ore for sale";
            Press("SEND");
            Assert.AreEqual((why, "ore for sale"), (Squad.AnswerSnapshot, Squad.ChannelBoxForTests.text));
            var join = Squad.JoinBoxesForTests;
            (join.Alias.text, join.Name.text) = ("pub", "Public");
            Press("JOIN CHANNEL (addcom)");
            Assert.AreEqual("pubPublic", join.Alias.text + join.Name.text);

            Squad.SelectTab(SocialModalTab.LogAndLaw);
            var note = _coord.Hud.GetComponentsInChildren<InputField>().Where(box => box.gameObject.activeInHierarchy && box.transform.IsChildOf(_coord.Hud.Room.Named("SocialMailCommsModal"))).ToArray();
            foreach (var box in note) box.text = "mine";
            Press("SAVE NOTE");
            _server.Pass(AnsweredMs);
            Assert.IsTrue(note.Length == 2 && note.All(box => box.text == "mine"));
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ALetterDoesNotGoOutByItselfAfterTheNextLogin_AndAnotherCharacterDoesNotFindIt()
        {
            WriteLetter();
            SendLetter();
            Squad.ResetSessionState();
            _server.Pass(LetterWentMs);
            CollectionAssert.IsEmpty(_sent);
            Squad.SetOpen(true, SocialModalTab.Mail);
            Assert.AreEqual((WholeLetter, TacSimSocialAndMailModal.LetterNotSent), (Letter, Form.Says), "the same character is back");

            Squad.SetOpen(false);
            _server.Take("#8");
            _server.Pass(AnsweredMs);
            Squad.SetOpen(true, SocialModalTab.Mail);
            Assert.AreEqual("||", Letter);
        }

        /// <summary>Another character plays for a while and never opens the mail, or nobody does. In neither case does the same letter stand there as one that was never sent.</summary>
        [TestCase("#8")]
        [TestCase(null)]
        public void ALetterThatMayHaveGoneOutIsNeverANewOneAfterAVisitToAnotherCharacter(string visit)
        {
            WriteLetter();
            SendLetter();
            _server.Pass(AnsweredMs);
            _server.Silent = true;
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual("CHECK SENT", Form.Label);
            Squad.SetOpen(false);
            _server.Silent = false;
            // The letter did go out.
            SentFolderHas(new long[] { 3, 5, 9 });
            if (visit != null)
            {
                _server.Take(visit);
                _server.Pass(AnsweredMs);
            }
            else
            {
                Squad.ResetSessionState();
                _server.Deliver("session_info", @"{""character"":null,""account"":""ann"",""connections"":1}");
                _server.Change("mail");
                _server.Pass(AnsweredMs);
                Assert.IsNull(_server.Client.ActiveCharacter);
            }
            _server.Take("#7");
            _server.Pass(AnsweredMs);
            Squad.SetOpen(true, SocialModalTab.Mail);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(visit != null ? "||" : "Kira||", Letter);
            SendLetter();
            _server.Pass(LetterWentMs);
            CollectionAssert.AreEqual(new[] { LetterLine }, _sent);
        }

        /// <summary>A request, a reply and a proposal of one character are not those of the next one.</summary>
        [Test]
        public void TheWorldWindowKeepsTheWordsOfOneCharacterFromTheNext()
        {
            OpenClient();
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            _server.Pass(AnsweredMs);
            var boxes = _coord.Hud.Room.Named("SceneAndSignalIntelModal").GetComponentsInChildren<InputField>(true);
            Assert.Greater(boxes.Length, 6);
            void Write()
            {
                foreach (var box in boxes) box.text = "mine";
            }
            Write();
            _coord.Hud.ResetSessionState();
            _server.Take("#7");
            _server.Pass(AnsweredMs);
            world.SetOpen(true);
            Assert.AreEqual("mine", world.BuildProseInputForTests.text, "the same character is back");
            // Another one plays, and the first one is back before anybody opens the window.
            foreach (string next in new[] { "#8", "#7" })
            {
                Write();
                _coord.Hud.ResetSessionState();
                _server.Take(next);
                _server.Pass(AnsweredMs);
                CollectionAssert.IsEmpty(boxes.Where(box => box.text.Length > 0).Select(box => box.name), next);
            }
        }

        // ---- The channels -------------------------------------------------------------------------------------

        private static JsonNode ChannelsOf(string name, string alias = "tr", bool ic = false) =>
            JsonNode.Parse($@"{{""channels"":[{{""name"":""{name}"",""alias"":""{alias}"",""ic"":{(ic ? "true" : "false")}}}]}}");

        private void OnChannel(string by, string channel = "Trade") => _server.Deliver("channel",
            $@"{{""channel"":""{channel}"",""seq"":1,""actor"":{{""id"":""{by}"",""name"":""Ann""}},""kind"":""say"",""text"":[{{""text"":""ore for sale""}}]}}");

        private InputField WriteOnChannel(bool ic = false)
        {
            OpenClient();
            Squad.ApplyComsysPanel(ChannelsOf("Trade", ic: ic));
            Open(SocialModalTab.Channels);
            var box = Squad.ChannelBoxForTests;
            box.text = "ore for sale";
            box.onSubmit.Invoke(box.text);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "tr ore for sale" }, _sent);
            Assert.AreEqual("ore for sale", box.text);
            box.onSubmit.Invoke(box.text);
            CollectionAssert.AreEqual(new[] { "tr ore for sale" }, _sent, "it goes out once");
            return box;
        }

        [Test]
        public void ALineOnAChannelLeavesTheBoxWhenItIsThere()
        {
            var box = WriteOnChannel();
            Say("Kira arrives from the docks.");
            OnChannel("#9");
            OnChannel("#7", "Public");
            _server.Pass(1);
            Assert.AreEqual("ore for sale", box.text, "that is another's line, and one on another channel");
            box.text = "ore for sale, cheap";
            OnChannel("#7");
            _server.Pass(1);
            Assert.AreEqual(", cheap", box.text, "what was written behind it is the next line");
        }

        [Test]
        public void ALineThatIsRefusedStaysInTheBox()
        {
            var box = WriteOnChannel();
            Refuse("You cannot speak on Trade.");
            _server.Pass(1);
            Assert.AreEqual("ore for sale", box.text);
            StringAssert.Contains("You cannot speak on Trade.", Squad.AnswerSnapshot);
            Press("SEND");
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ALineWithoutAnAnswerStays_AndTakesASecondPressToGoOutAgain()
        {
            var box = WriteOnChannel();
            Time.unscaledTime += TacSimSentLine.AnswerSeconds + 0.1f;
            Squad.Update();
            Assert.AreEqual((TacSimSocialAndMailModal.LineUnsure, "ore for sale"), (Squad.AnswerSnapshot, box.text));
            Press("SEND");
            StringAssert.EndsWith("Press again to send them once more.", Squad.AnswerSnapshot);
            Assert.AreEqual(1, _sent.Count);
            Press("SEND");
            Assert.AreEqual(2, _sent.Count);
            Time.unscaledTime += TacSimSentLine.AnswerSeconds + 0.1f;
            OnChannel("#7");
            _server.Pass(1);
            Assert.AreEqual(string.Empty, box.text, "the answer can come late");
        }

        /// <summary>The server sends the words of an IC channel over the relays, and says that they are on their way.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void OnAnIcChannelTheWordOfTheGameIsEnough(bool ic)
        {
            var box = WriteOnChannel(ic);
            _server.Deliver("sys", @"[{""text"":""Channel message queued for IC transit."",""tag"":""system""}]");
            _server.Pass(1);
            Assert.AreEqual(ic ? string.Empty : "ore for sale", box.text);
        }

        [Test]
        public void ANewChannelLeavesItsBoxesWhenItIsInTheList()
        {
            OpenClient();
            Squad.ApplyComsysPanel(ChannelsOf("Trade"));
            Open(SocialModalTab.Channels);
            var (alias, name) = Squad.JoinBoxesForTests;
            (alias.text, name.text) = ("pub", "Public");
            Press("JOIN CHANNEL (addcom)");
            Squad.ApplyComsysPanel(ChannelsOf("Trade"));
            Assert.AreEqual("pub Public", $"{alias.text} {name.text}");
            Refuse("No such channel.");
            _server.Pass(1);
            Press("JOIN CHANNEL (addcom)");
            CollectionAssert.AreEqual(new[] { "addcom pub=Public", "addcom pub=Public" }, _sent);
            Squad.ApplyComsysPanel(ChannelsOf("Public", "pub"));
            Assert.AreEqual(" ", $"{alias.text} {name.text}");
        }
    }
}
