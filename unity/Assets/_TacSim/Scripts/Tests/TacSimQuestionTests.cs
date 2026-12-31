using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The questions of the game: they wait as cards in the log, open in the side panel, and nobody answers one but the player.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimQuestionTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Ended = "Ann ended scene #12. Do you agree with ending it here?";

        // ---- The list -----------------------------------------------------------------------------------------

        private double? _now = 1000.0;
        private readonly List<string> _answers = new List<string>();
        private bool _goesOut = true;

        [SetUp]
        public void SetUp()
        {
            (_now, _goesOut) = (1000.0, true);
            _answers.Clear();
        }

        private TacSimQuestions List() => new TacSimQuestions((asked, answer) =>
        {
            if (_goesOut) _answers.Add($"{asked.Id} {answer}");
            return _goesOut;
        }, () => _now);

        /// <param name="until">In seconds since 1970, or 0 for one without an end.</param>
        private static MushServerRequest Asked(ulong id, double until, string kind = "confirm", string epoch = "ep-1", string prompt = Ended, string options = null) =>
            MushProtocol.ParseRequest(JsonNode.Parse($@"{{""epoch"":""{epoch}"",""id"":{id},""kind"":""{kind}"",""prompt"":[{{""text"":{JsonNode.FromString(prompt).ToJson()}}}]
                {(options == null ? string.Empty : $@",""options"":{options}")}{(until > 0 ? $@",""deadline_ms"":{(long)(until * 1000)}" : string.Empty)}}}"));

        private static ulong[] Ids(TacSimQuestions list) => list.Waiting.Select(one => one.Asked.Id).ToArray();

        [Test]
        public void TheOneWhoseTimeEndsFirstIsInFront_AndOneWithoutAnEndIsLast()
        {
            var list = List();
            foreach (var (id, until) in new[] { (4UL, 0.0), (3UL, 1900.0), (2UL, 1500.0), (5UL, 1900.0) }) list.Hear(Asked(id, until), 1);
            CollectionAssert.AreEqual(new[] { 2UL, 3UL, 5UL, 4UL }, Ids(list));
            Assert.IsNull(list.Waiting[3].SecondsLeft(_now));
            Assert.AreEqual(string.Empty, list.Waiting[3].TimeLeft(_now));
        }

        [Test]
        public void TheSameQuestionAgainKeepsWhatThePlayerWrote()
        {
            var list = List();
            list.Hear(Asked(1, 1500, "text"), 1);
            var one = list.Waiting[0];
            one.Draft = "half an answer";
            list.Hear(Asked(1, 1600, "text"), 1);
            Assert.AreSame(one, list.Waiting.Single());
            Assert.AreEqual(("half an answer", 1_600_000L), (one.Draft, one.Asked.DeadlineMs));
        }

        [Test]
        public void AGameThatWasStartedAnewKnowsNoneOfTheOlderOnes()
        {
            var list = List();
            list.Hear(Asked(1, 1500), 1);
            list.Hear(Asked(2, 1500), 1);
            var old = list.Waiting[0];
            list.Hear(Asked(1, 1900, epoch: "ep-2"), 1);
            Assert.AreEqual(1_900_000L, list.Waiting.Single().Asked.DeadlineMs);
            Assert.AreEqual(TacSimQuestion.End.IsForgotten, old.Ended);
            Assert.IsFalse(list.Answer(old, MushAnswer.Yes));
            CollectionAssert.IsEmpty(_answers);
        }

        [Test]
        public void ItKeepsNoMoreThanTheServerDoes()
        {
            var list = List();
            for (ulong id = 1; id <= 33; id++) list.Hear(Asked(id, 1500 + id), 1);
            Assert.AreEqual(32, list.Waiting.Count);
            Assert.IsFalse(Ids(list).Contains(33UL));
        }

        [Test]
        public void AnAnswerThatDidNotGoOutLeavesTheQuestion()
        {
            var list = List();
            list.Hear(Asked(1, 1500), 1);
            _goesOut = false;
            Assert.IsFalse(list.Answer(list.Waiting[0], MushAnswer.No));
            Assert.AreEqual(1, list.Waiting.Count);
            _goesOut = true;
            var one = list.Waiting[0];
            Assert.IsTrue(list.Answer(one, MushAnswer.No));
            Assert.IsFalse(list.Answer(one, MushAnswer.No), "it is answered");
            CollectionAssert.AreEqual(new[] { @"1 {""t"":""confirm"",""d"":false}" }, _answers);
        }

        [Test]
        public void WhenItsTimeIsUpNoAnswerGoesOut()
        {
            var list = List();
            list.Hear(Asked(1, 1500), 1);
            list.Hear(Asked(2, 1600), 1);
            var one = list.Waiting[0];
            _now = 1499.9;
            CollectionAssert.IsEmpty(list.TakeOver());
            _now = null;
            CollectionAssert.IsEmpty(list.TakeOver(), "nobody knows the time");
            _now = 1500.0;
            CollectionAssert.AreEqual(new[] { one }, list.TakeOver());
            Assert.IsFalse(list.Answer(one, MushAnswer.Yes));
            CollectionAssert.AreEqual(new[] { 2UL }, Ids(list));
        }

        [Test]
        public void TheBarGoesByTheTimeAtWhichTheServerSentIt()
        {
            var list = List();
            list.Hear(Asked(1, 1450), 550_000);
            Assert.AreEqual(0.5f, list.Waiting[0].PartLeft(_now), 0.001f);
            Assert.AreEqual("7 min left", list.Waiting[0].TimeLeft(_now));
            list.Hear(Asked(2, 1900), 0);
            Assert.AreEqual(1f, list.Waiting[1].PartLeft(_now), 0.001f, "a server that does not say it");
        }

        // ---- The frame ----------------------------------------------------------------------------------------

        [Test]
        public void AnAnswerIsAValue_SoNoWordOfThePlayerIsAnotherAnswer()
        {
            Assert.AreEqual(@"{""t"":""respond"",""d"":{""epoch"":""e"",""id"":7,""choice"":{""t"":""text"",""d"":""__cancel__""}}}",
                MushProtocol.BuildAnswer(7, "e", MushAnswer.Words("__cancel__")));
            Assert.AreEqual(@"{""t"":""respond"",""d"":{""epoch"":""e"",""id"":7,""choice"":{""t"":""choose"",""d"":""pass""}}}", MushProtocol.BuildAnswer(7, "e", MushAnswer.Choose("pass")));
            Assert.AreEqual(@"{""t"":""respond"",""d"":{""epoch"":""e"",""id"":7,""choice"":{""t"":""cancel""}}}", MushProtocol.BuildAnswer(7, "e", MushAnswer.None));
            Assert.IsTrue(new[] { "confirm", "choice", "text", "target" }.All(MushAnswer.None.Fits));
            Assert.IsTrue(MushAnswer.Yes.Fits("confirm") && MushAnswer.Choose("a").Fits("choice") && MushAnswer.Words("a").Fits("target") && MushAnswer.Words("a").Fits("text"));
            Assert.IsFalse(MushAnswer.Yes.Fits("choice") || MushAnswer.Choose("a").Fits("confirm") || MushAnswer.Words("a").Fits("choice"));
        }

        [Test]
        public void TheWordsOfTheServerStayAsTheyAre()
        {
            const string words = "Ann sealed the outcome of scene #12 as \"<3 & <b>bold</b>\". Do you agree?";
            Assert.AreEqual(words, Asked(1, 0, prompt: words).PlainPrompt);
            StringAssert.DoesNotContain("<b>", Asked(1, 0, prompt: words).Prompt, "the marked up words are safe in a rich text");
        }

        // ---- In the client ------------------------------------------------------------------------------------

        private readonly List<string> _responds = new List<string>();

        private void With(string id, Action<ScreenStage> check)
        {
            _responds.Clear();
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            var other = stage.Server.Other;
            stage.Server.Other = sent =>
            {
                if (sent.Str("t") == "respond") _responds.Add($"{sent["d"].Long("id")} {sent["d"]["choice"].ToJson()}");
                return other(sent);
            };
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Room.Named("TradeAndSailingTerminal").parent).sizeDelta = new Vector2(1600f, 900f);
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static void Ask(ScreenStage stage, string kind = "confirm", string words = Ended, ulong id = 1, double minutesLeft = 12.6, params (string, string)[] options)
        {
            stage.Ask(kind, words, id, minutesLeft, options);
            stage.Pass(50);
            Frame(stage);
        }

        private static void Answer(ScreenStage stage)
        {
            ScreenStage.AMoment();
            stage.PressNamed("QuestionAnswer");
            ScreenStage.AMoment();
            Frame(stage);
        }

        private static string Card(ScreenStage stage) => stage.Hud.QuestionCard.Shown;
        private static TacSimSidePanel Panel(ScreenStage stage) => stage.Hud.QuestionPanel;
        private static RectTransform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).First(one => one.name == name);

        [TestCase("main-log")]
        [TestCase("main-bridge")]
        [TestCase("space-bridge")]
        [TestCase("space-docking")]
        [TestCase("quarry-site")]
        [TestCase("cockpit-seat")]
        [TestCase("replay-match")]
        [TestCase("trade-exchange")]
        public void ItComesAsACard_AndOpensNothingByItself(string id) => With(id, stage =>
        {
            string before = stage.Open;
            Ask(stage);
            Assert.AreEqual((before, false), (stage.Open, Panel(stage).IsOpen));
            StringAssert.StartsWith("A QUESTION FOR YOU", Card(stage));
            Assert.AreEqual(!stage.Hud.IsLogOpen, stage.Hud.QuestionCard.IsLow);
            StringAssert.Contains(stage.Hud.IsLogOpen ? "12 min left" : "12 MIN LEFT", Card(stage));
            Assert.IsFalse(stage.Hud.QuestionPanel.IsOpen);
            Answer(stage);
            Assert.IsTrue(Panel(stage).IsOpen);
            Assert.AreEqual(string.Empty, Card(stage), "the page has it now");
            StringAssert.Contains(Ended, Panel(stage).Words);
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Frame(stage);
            StringAssert.StartsWith("A QUESTION FOR YOU", Card(stage));
            stage.Pass(300);
            CollectionAssert.IsEmpty(_responds);
        });

        /// <summary>Each window of the client, a second question and Esc: before, each of them answered "cancel".</summary>
        [Test]
        public void NoWindowAnswersOne() => With("main-log", stage =>
        {
            Ask(stage);
            foreach (var (name, open) in TacSimWindowStackTests.Ways.Where(way => way.name != TacSimHudController.QuestionPanelName))
            {
                Answer(stage);
                Assert.IsTrue(Panel(stage).IsOpen, name);
                open(stage);
                Frame(stage);
                Frame(stage);
                for (int i = 0; i < 4 && stage.Hud.IsModalOpen; i++) stage.Hud.TryCloseTopmostModal();
                Frame(stage);
                Assert.IsFalse(Panel(stage).IsOpen, name);
                StringAssert.StartsWith("A QUESTION FOR YOU", Card(stage), name);
            }
            Answer(stage);
            stage.Hud.OpenVendorShopModal("A SHOP", TacSimHudController.ExchangeListingFilter.All);
            Frame(stage);
            StringAssert.StartsWith("A QUESTION FOR YOU", Card(stage), "it lies under the terminal, so its card stands there");
            stage.Hud.CloseDetailModal();
            stage.Pass(300);
            CollectionAssert.IsEmpty(_responds);
            Assert.AreEqual(1, stage.Hud.Questions.Waiting.Count);
        });

        [Test]
        public void ASecondQuestionTakesNothingAway() => With("main-log", stage =>
        {
            Ask(stage, minutesLeft: 12.6);
            Answer(stage);
            Ask(stage, words: "Another one?", id: 2, minutesLeft: 3.6);
            StringAssert.Contains(Ended, Panel(stage).Words);
            Assert.AreEqual("2 of 2", Panel(stage).LineText.text);
            StringAssert.Contains("Another one?", Card(stage));
            stage.Pass(300);
            CollectionAssert.IsEmpty(_responds);

            // The answer brings the other one, and a double click does not answer that too.
            var yes = Panel(stage).ButtonOf("Yes");
            yes.onClick.Invoke();
            Panel(stage).ButtonOf("Yes").onClick.Invoke();
            Frame(stage);
            Assert.AreEqual(string.Empty, Panel(stage).LineText.text);
            StringAssert.Contains("Another one?", Panel(stage).Words);
            stage.Pass(300);
            CollectionAssert.AreEqual(new[] { @"1 {""t"":""confirm"",""d"":true}" }, _responds);
            ScreenStage.AMoment();
            Assert.IsTrue(Panel(stage).Press("Do not answer"));
            Assert.IsFalse(Panel(stage).IsOpen, "none waits any more");
            Frame(stage);
            Assert.AreEqual(string.Empty, Card(stage));
            stage.Pass(300);
            CollectionAssert.AreEqual(new[] { @"1 {""t"":""confirm"",""d"":true}", @"2 {""t"":""cancel""}" }, _responds);
        });

        [Test]
        public void EachKindHasItsAnswers_OnePressEach() => With("main-log", stage =>
        {
            Ask(stage, id: 1);
            Answer(stage);
            Assert.IsTrue(Panel(stage).Press("No"));
            Ask(stage, "choice", "Pass, or hold it?", 2, 12.6, ("pass", "Pass"), ("hold", "Hold"));
            Answer(stage);
            Assert.AreEqual(((RectTransform)Panel(stage).ButtonOf("Pass").transform).rect.width, ((RectTransform)Panel(stage).ButtonOf("Hold").transform).rect.width);
            Assert.IsTrue(Panel(stage).Press("Hold"));
            stage.Pass(300);
            CollectionAssert.AreEqual(new[] { @"1 {""t"":""confirm"",""d"":false}", @"2 {""t"":""choose"",""d"":""hold""}" }, _responds);

            // The server takes no text for this one, so none is asked for.
            Ask(stage, "choice", "Which one?", 3);
            Answer(stage);
            CollectionAssert.AreEqual(new[] { "Do not answer" }, Panel(stage).FootPane.Column.Labeled().Select(act => act.Label));
            Assert.IsNull(Panel(stage).Page.Field);
        });

        [Test]
        public void ManyOrLongAnswersStandUnderEachOther_AndEachIsWholeSomewhere() => With("main-log", stage =>
        {
            var many = Enumerable.Range(1, 32).Select(i => ($"o{i}", $"Option number {i}")).ToArray();
            Ask(stage, "choice", "Which one?", 1, 12.6, many);
            Answer(stage);
            Assert.AreEqual(32, Panel(stage).Body.Column.Labeled().Count());
            CollectionAssert.AreEqual(new[] { "Do not answer" }, Panel(stage).FootPane.Column.Labeled().Select(act => act.Label));
            Assert.Greater(Panel(stage).Body.Height, Panel(stage).Body.Room, "the body scrolls");
            Assert.IsTrue(Panel(stage).Press("Option number 32"));

            string words = string.Join(" ", Enumerable.Repeat("a very long answer", 6));
            Ask(stage, "choice", "And now?", 2, 12.6, ("a", "Short"), ("b", words));
            Answer(stage);
            CollectionAssert.Contains(Panel(stage).Words.Split('\n'), words);
            Assert.IsTrue(Panel(stage).Press(words));
            stage.Pass(300);
            CollectionAssert.AreEqual(new[] { @"1 {""t"":""choose"",""d"":""o32""}", @"2 {""t"":""choose"",""d"":""b""}" }, _responds);
        });

        [Test]
        public void ALineThatThePlayerWrites_StaysOnTheCard_AndGoesOutOnce() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            bool composes = false;
            hud.OnComposingChanged += on => composes |= on;
            Ask(stage, "text", "Name this scene.");
            Answer(stage);
            var panel = Panel(stage);
            Assert.IsFalse(panel.ButtonOf("Send").interactable);
            StringAssert.Contains(TacSimQuestionPage.EmptyLine, panel.Words);
            Assert.IsFalse(panel.Field.Input.isFocused, "it takes no keys by itself");
            panel.Field.Focus();
            panel.Field.Input.text = "The quiet hour";
            Assert.IsTrue(panel.ButtonOf("Send").interactable);
            Frame(stage);

            // The engine puts the old words back on Esc, and tells it before the client hears the key.
            TacSimSidePanelTests.Escapes(panel.Field.Input);
            hud.HandleEscape();
            Assert.AreEqual((true, "The quiet hour"), (panel.IsOpen, panel.Field.Input.text));
            Frame(stage);
            hud.HandleEscape();
            Assert.IsFalse(panel.IsOpen);
            Frame(stage);
            Answer(stage);
            Assert.AreEqual("The quiet hour", panel.Field.Input.text);
            typeof(InputField).GetProperty("wasCanceled").SetValue(panel.Field.Input, false);
            panel.Field.Input.text = new string('é', 1025);
            StringAssert.Contains(TacSimQuestionPage.TooLong, panel.Words);
            panel.Field.Input.onSubmit.Invoke(panel.Field.Input.text);
            stage.Pass(300);
            CollectionAssert.IsEmpty(_responds);

            Time.unscaledTime += 2f;
            ScreenStage.AMoment();
            panel.Field.Input.text = "__cancel__";
            panel.Field.Input.onSubmit.Invoke("__cancel__");
            panel.Field.Input.onSubmit.Invoke("__cancel__");
            stage.Pass(300);
            CollectionAssert.AreEqual(new[] { @"1 {""t"":""text"",""d"":""__cancel__""}" }, _responds);
            Assert.IsFalse(composes, "nobody in the room hears of it");
        });

        [Test]
        public void WithoutAConnectionItWaits_AndSaysWhy() => With("main-log", stage =>
        {
            Ask(stage);
            stage.SetConnection(MushWsConnectionState.Reconnecting, 20.0);
            Frame(stage);
            Answer(stage);
            Assert.IsFalse(Panel(stage).ButtonOf("Yes").interactable || Panel(stage).ButtonOf("Do not answer").interactable);
            StringAssert.Contains("Reconnecting. Nothing can be sent now.", Panel(stage).Words);
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            Frame(stage);
            ScreenStage.AMoment();
            stage.Hud.SendsAnswer = (_, _) => false;
            Assert.IsTrue(Panel(stage).Press("Yes"));
            StringAssert.Contains(TacSimQuestionPage.NotSent, Panel(stage).Words);
            Assert.AreEqual(1, stage.Hud.Questions.Waiting.Count);
        });

        [Test]
        public void AfterAnAnswerTheCardShowsTheOneBehindTheNewPage() => With("main-log", stage =>
        {
            Ask(stage, words: "Number one?", minutesLeft: 5);
            Ask(stage, words: "Number two?", id: 2, minutesLeft: 8);
            Ask(stage, words: "Number three?", id: 3, minutesLeft: 11);
            Answer(stage);
            Assert.IsTrue(Panel(stage).Press("Yes"));
            StringAssert.Contains("Number two?", Panel(stage).Words);
            StringAssert.Contains("Number three?", Card(stage));
            StringAssert.DoesNotContain("Number two?", Card(stage));
            Assert.AreEqual("Number two?", stage.Hud.AskedNow.PlainPrompt);
            ScreenStage.AMoment();
            Assert.IsTrue(Panel(stage).Press("Do not answer"));
            Assert.AreEqual(("Number three?", string.Empty), (stage.Hud.AskedNow.PlainPrompt, Card(stage)), "no other one waits");
        });

        [Test]
        public void AnEnterThatSendsNothingLeavesTheKeysInTheField() => With("main-log", stage =>
        {
            Ask(stage, "text", "Name this scene.");
            Ask(stage, "text", "And its place?", 2);
            Answer(stage);
            var field = Panel(stage).Field;
            // The engine takes the keys away with Enter, before the field hears of it.
            void Enter()
            {
                field.Input.DeactivateInputField();
                ScreenStage.AMoment();
                field.Input.onSubmit.Invoke(field.Input.text);
            }
            field.Focus();
            field.Input.text = new string('a', MushAnswer.MostTextBytes + 1);
            Enter();
            Assert.AreEqual((true, true), (field.Input.isFocused, Panel(stage).IsOpen), "too long: the player goes on and cuts it");
            field.Input.text = "Timestop";
            stage.SetConnection(MushWsConnectionState.Reconnecting, 20.0);
            Frame(stage);
            Enter();
            Assert.AreEqual((true, "Timestop"), (field.Input.isFocused, field.Input.text), "without a connection the words wait, and the keys do not steer the game");
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            Frame(stage);
            Enter();
            StringAssert.Contains("And its place?", Panel(stage).Words);
            Assert.IsFalse(field.Input.isFocused, "the player has not read the next question yet");
        });

        [Test]
        public void AnAnswerThatADeadSocketTookGoesOutAgainOnTheNextOne() => With("main-log", stage =>
        {
            Ask(stage);
            Answer(stage);
            Assert.IsTrue(Panel(stage).Press("Yes"));
            stage.Pass(300);
            Assert.AreEqual(1, _responds.Count);
            stage.Tell("resumed", JsonNode.Parse(@"{""replayed"":true}"));
            stage.Pass(300);
            Assert.AreEqual((2, 1), (_responds.Count, _responds.Distinct().Count()), "the same answer: nobody knows whether the first one came");
            stage.Tell("hello", JsonNode.Parse(@"{""proto"":1,""server"":""Recorded"",""features"":[],""panels"":[]}"));
            stage.Pass(300);
            Assert.AreEqual(2, _responds.Count, "a session that begins anew knows none of the old questions");
        });

        [Test]
        public void ANewConnectionKeepsThem_AndAnotherCharacterDoesNot() => With("main-log", stage =>
        {
            Ask(stage, "text", "Name this scene.");
            Answer(stage);
            Panel(stage).Field.Input.text = "words";
            Panel(stage).Close();
            // It comes on each connection, and the server sends no question again that this client has had.
            stage.Tell("hello", JsonNode.Parse(@"{""proto"":1,""server"":""Recorded"",""features"":[],""panels"":[]}"));
            stage.Tell("resumed", JsonNode.Parse(@"{""replayed"":true}"));
            stage.Pass(300);
            Frame(stage);
            Assert.AreEqual("words", stage.Hud.Questions.Waiting.Single().Draft);
            Answer(stage);
            Assert.AreEqual("Name this scene.", stage.Hud.AskedNow.PlainPrompt);

            stage.Hud.ResetSessionState();
            Frame(stage);
            Assert.AreEqual((false, 0, string.Empty), (Panel(stage).IsOpen, stage.Hud.Questions.Waiting.Count, Card(stage)));
            Assert.IsNull(stage.Hud.AskedNow);
            Assert.AreEqual(string.Empty, Panel(stage).Field.Input.text);
            stage.Pass(300);
            CollectionAssert.IsEmpty(_responds);
        });

        [Test]
        public void WhenItsTimeIsUp_ThePageSaysSo_AndTheLogSaysItOfOneThatWaited() => With("main-log", stage =>
        {
            Ask(stage, minutesLeft: 2.6);
            Ask(stage, words: "Another <one>?", id: 2, minutesLeft: 2.8);
            Answer(stage);
            void Pass(double seconds)
            {
                stage.At(stage.Server.Client.ServerNow.Value + seconds);
                stage.Pass(50);
                ScreenStage.AMoment();
                ScreenStage.AMoment();
                Frame(stage);
            }
            Pass(60);
            StringAssert.Contains("1 min left · Without an answer the game decides.", Panel(stage).Words);
            StringAssert.Contains("1 min left", Card(stage));
            Pass(200);
            Assert.IsTrue(Panel(stage).IsOpen, "it does not go away under the eyes of the player");
            StringAssert.Contains(TacSimQuestionPage.TimeIsUp, Panel(stage).Words);
            StringAssert.Contains(Ended, Panel(stage).Words);
            Assert.IsFalse(Panel(stage).ButtonOf("Yes").interactable || Panel(stage).ButtonOf("Do not answer").interactable);
            Assert.AreEqual(string.Empty, Card(stage));
            var lines = stage.Hud.CommsLog.Shown.Split('\n').Where(line => line.Contains(TacSimQuestionPage.TimeIsUp)).ToList();
            Assert.AreEqual(1, lines.Count, "the page has said it of the other");
            StringAssert.Contains("Another ‹one›?", lines[0]);
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Frame(stage);
            Assert.AreEqual(string.Empty, Card(stage));
            stage.Pass(300);
            CollectionAssert.IsEmpty(_responds);
        });

        // ---- Its place in the log -----------------------------------------------------------------------------

        [Test]
        public void ItStandsOverTheOffers_AndAPressMeantForOneOfThemTakesNone() => With("main-offers", stage =>
        {
            RectTransform slot = Part(stage, "QuestionSlot"), offers = Part(stage, "OfferSlot"), lines = Part(stage, "CommsViewport");
            float room = stage.Hud.OfferRoom;
            stage.Hud.ClickChatOfferForTests(0);
            TacSimSecondPress.DropWaiting();
            ScreenStage.AMoment();
            Assert.AreEqual(slot.offsetMin.y, slot.offsetMax.y);
            Ask(stage);
            Assert.AreEqual(offers.offsetMax.y, slot.offsetMin.y);
            Assert.AreEqual(slot.offsetMax.y, lines.offsetMin.y);
            Assert.AreEqual(room - (slot.offsetMax.y - slot.offsetMin.y), stage.Hud.OfferRoom, 0.01f);
            Assert.AreEqual(2, stage.Hud.ChatOfferTextsForTests.Count, "both offers still have room");
            string before = string.Join("\n", stage.Hud.ChatOfferTextsForTests);
            stage.Hud.ClickChatOfferForTests(1);
            Assert.AreEqual(before, string.Join("\n", stage.Hud.ChatOfferTextsForTests), "the rows can have moved under the mouse");
            ScreenStage.AMoment();
            stage.Hud.ClickChatOfferForTests(1);
            Assert.AreNotEqual(before, string.Join("\n", stage.Hud.ChatOfferTextsForTests));
        });

        [Test]
        public void InTheLowLogBothHaveTheirLine() => With("main-offers-line", stage =>
        {
            Ask(stage);
            Ask(stage, words: "Another one?", id: 2, minutesLeft: 14.6);
            Assert.IsFalse(stage.Hud.IsLogOpen);
            RectTransform slot = Part(stage, "QuestionSlot"), offers = Part(stage, "OfferSlot"), lines = Part(stage, "CommsViewport"), log = Part(stage, "CommsDrawer");
            Assert.AreEqual((54f, 43f), (slot.offsetMax.y - slot.offsetMin.y, offers.offsetMax.y - offers.offsetMin.y));
            Assert.AreEqual(slot.offsetMax.y, lines.offsetMin.y);
            Assert.GreaterOrEqual(log.offsetMax.y - log.offsetMin.y + lines.offsetMax.y - lines.offsetMin.y, 84f, "four lines of the log stay");
            StringAssert.StartsWith("A QUESTION FOR YOU · 12 MIN LEFT", Card(stage));
            stage.Hud.ShowLog();
            Frame(stage);
            Assert.IsFalse(stage.Hud.QuestionCard.IsLow);
        });

        [Test]
        public void ALongQuestionIsCutOnTheCard_AndWholeOnThePage() => With("main-log", stage =>
        {
            string words = string.Join(" ", Enumerable.Range(1, 90).Select(i => $"word{i}"));
            Ask(stage, words: words);
            StringAssert.EndsWith("…", Card(stage));
            Assert.LessOrEqual(Part(stage, "QuestionSlot").offsetMax.y - Part(stage, "QuestionSlot").offsetMin.y, 142f);
            Answer(stage);
            StringAssert.Contains(words, Panel(stage).Words);
        });

        [Test]
        public void TheCleanViewSaysThatOneWaits() => With("main-3d-station", stage =>
        {
            string Chip() => string.Join("|", Part(stage, "CinematicRestoreChip").GetComponentsInChildren<Text>().Select(text => text.text));
            StringAssert.DoesNotContain(TacSimHudController.QuestionWaits, Chip());
            Ask(stage);
            StringAssert.Contains($"|{TacSimHudController.QuestionWaits}|", Chip());
            stage.SetConnection(MushWsConnectionState.Reconnecting, 20.0);
            Frame(stage);
            StringAssert.Contains($"|{stage.Hud.PanelBar.ConnectionWord} · {TacSimHudController.QuestionWaits}|", Chip());
        });
    }
}
