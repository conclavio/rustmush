using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>What the player types into the log: the keys that begin a line, the tab that then shows the answer, and both halves of a page.</summary>
    [TestFixture]
    internal sealed class TacSimTypedLineTests
    {
        private static ScreenStage Stage()
        {
            var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "main-log"));
            stage.Pass(ScreenStage.SettleMs);
            return stage;
        }

        private static void Type(ScreenStage stage, string line)
        {
            stage.Hud.ChatInputForTests.text = line;
            stage.Hud.ChatInputForTests.onSubmit.Invoke(line);
        }

        // ---- What kind of line it is --------------------------------------------------------------------------

        [TestCase("say hello", true)]
        [TestCase("\"hello", true)]
        [TestCase(":waves", true)]
        [TestCase(";'s eyes narrow", true)]
        [TestCase("\\Rain falls.", true)]
        [TestCase("Pose waves", true)]
        [TestCase("page Bob=hi", true)]
        [TestCase("p Bob=hi", true)]
        [TestCase("whisper Bob=hi", true)]
        [TestCase("pub hello", true)]
        [TestCase("PUB :waves", true)]
        [TestCase("pub", false)]
        [TestCase("say", false)]
        [TestCase("page Bob", false)]
        [TestCase("page Bob=", false)]
        [TestCase("help", false)]
        [TestCase("+ship", false)]
        [TestCase("look me", false)]
        [TestCase("sayonara now", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void ALineIsSpeechByItsFirstWord(string line, bool speech) =>
            Assert.AreEqual(speech, TacSimTypedLine.IsSpeech(line, new[] { "pub" }));

        // ---- The tab that shows the answer --------------------------------------------------------------------

        [TestCase(ChatLogTab.Local)]
        [TestCase(ChatLogTab.Comms)]
        [TestCase(ChatLogTab.Combat)]
        public void ACommandAndItsAnswerAreSeen_FromATabWithoutThem(ChatLogTab tab)
        {
            using var stage = Stage();
            var hud = stage.Hud;
            hud.SelectChatLogTab(tab);
            hud.ToggleCommsSearch();
            hud.SetCommsSearchQuery("berth");
            Type(stage, "+ship");
            stage.Game.SimulateServerSystemLineForTests("You have no ship here.");
            Assert.AreEqual(ChatLogTab.All, hud.ActiveChatTab);
            Assert.IsFalse(hud.IsCommsSearchOpen, "a search would hide the answer too");
            StringAssert.Contains("> +ship", hud.CommsLog.Shown);
            StringAssert.Contains("You have no ship here.", hud.CommsLog.Shown);
            Assert.IsTrue(hud.CommsLog.AtEnd);
        }

        [Test]
        public void SpeechLeavesTheTabAlone_AndSoDoesACommandWhereItsAnswerIsSeen_AndAButton()
        {
            using var stage = Stage();
            var hud = stage.Hud;
            hud.SelectChatLogTab(ChatLogTab.Local);
            Type(stage, "say hello");
            Type(stage, ":waves");
            Type(stage, "page Bob=hello");
            Assert.AreEqual(ChatLogTab.Local, hud.ActiveChatTab);
            stage.Game.ExecutePlayerCommand("look");
            Assert.AreEqual(ChatLogTab.Local, hud.ActiveChatTab, "only what the player types moves the log");
            hud.SelectChatLogTab(ChatLogTab.System);
            Type(stage, "look");
            Assert.AreEqual(ChatLogTab.System, hud.ActiveChatTab);
        }

        /// <summary>The detail window can lie over the end of the log, and the question waits for seconds only.</summary>
        [Test]
        public void TheQuestionOfTheDetailWindowIsSeenFromAnyTab()
        {
            using var stage = Stage();
            var hud = stage.Hud;
            hud.SelectChatLogTab(ChatLogTab.Combat);
            hud.QuoteThenGo("+law/report 2");
            StringAssert.Contains("Press again to send: +law/report 2 go", hud.CommsLog.Shown);
            hud.SelectChatLogTab(ChatLogTab.Local);
            hud.SetCommsSearchQuery("berth");
            hud.TradeOnSecondPress("buy", "Press again to send: buys 4 t for 40.00cr", () => Assert.Fail("one press buys nothing"));
            StringAssert.Contains("buys 4 t for 40.00cr", hud.CommsLog.Shown);
        }

        // ---- Both halves of a private talk --------------------------------------------------------------------

        /// <summary>What `mush-core::commands::speech::echo` sends.</summary>
        private static void Repeat(ScreenStage stage, string before, string words, string after, string author = "#7") =>
            stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{before}"",""tag"":""system""}},{{""text"":""{words}"",""tag"":""player_text"",""author"":{{""id"":""{author}"",""name"":""Ann""}}}},{{""text"":""{after}"",""tag"":""system""}}]"));

        private static ChatLogTab TabOf(ScreenStage stage, string plain) =>
            stage.Hud.CommsLog.Lines.Last(one => one.line.Plain == plain).line.Tab;

        [Test]
        public void BothHalvesOfAPageAreInComms_AndBothOfAWhisperInLocal()
        {
            using var stage = Stage();
            Type(stage, "page Bob=are you there");
            Type(stage, "whisper Carol=come here");
            Type(stage, "p Bob=hello");
            Repeat(stage, "You paged Bob with '", "are you there", "'.");
            Repeat(stage, "You whisper \\\"", "come here", "\\\" to Carol.");
            Repeat(stage, "You paged Bob with '", "hello", "'.");
            stage.Tell("narrative", JsonNode.Parse(@"{""kind"":""page"",""actor"":{""id"":""#3"",""name"":""Bob""},""text"":[{""text"":""yes""}]}"));
            stage.Tell("narrative", JsonNode.Parse(@"{""kind"":""whisper"",""actor"":{""id"":""#4"",""name"":""Carol""},""text"":[{""text"":""what""}]}"));
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(ChatLogTab.Comms, TabOf(stage, "You paged Bob with 'are you there'."));
            Assert.AreEqual(ChatLogTab.Comms, TabOf(stage, "You paged Bob with 'hello'."));
            Assert.AreEqual(ChatLogTab.Comms, TabOf(stage, "yes"));
            Assert.AreEqual(ChatLogTab.Local, TabOf(stage, "You whisper \"come here\" to Carol."));
            Assert.AreEqual(ChatLogTab.Local, TabOf(stage, "what"));
        }

        /// <summary>The list of tickets has the same form: the title of a ticket of the player between two parts of the game.</summary>
        [Test]
        public void ALineWithThePlayersWordsIsNoPage_WhenNoneWasSent_OrWhenItWasRefused()
        {
            using var stage = Stage();
            Repeat(stage, "#12  help  open  ", "The berth is shut", "  Ann / -");
            Type(stage, "page Bob=hello");
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""That player does not wish to be disturbed."",""tag"":""error""}]"));
            Repeat(stage, "#13  help  open  ", "The lift is stuck", "  Ann / -");
            Type(stage, "page Bob=hello again");
            Repeat(stage, "#16  help  open  ", "The pump is loud", "  Ann / -");
            Repeat(stage, "#14  help  open  ", "By another", "  Bob / -", author: "#3");
            Repeat(stage, "You paged Bob with '", "hello again", "'.");
            Repeat(stage, "#15  help  open  ", "The light is out", "  Ann / -");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(ChatLogTab.System, TabOf(stage, "#12  help  open  The berth is shut  Ann / -"));
            Assert.AreEqual(ChatLogTab.System, TabOf(stage, "That player does not wish to be disturbed."));
            Assert.AreEqual(ChatLogTab.System, TabOf(stage, "#13  help  open  The lift is stuck  Ann / -"));
            Assert.AreEqual(ChatLogTab.System, TabOf(stage, "#14  help  open  By another  Bob / -"));
            Assert.AreEqual(ChatLogTab.Comms, TabOf(stage, "You paged Bob with 'hello again'."));
            Assert.AreEqual(ChatLogTab.System, TabOf(stage, "#15  help  open  The light is out  Ann / -"));
            Assert.AreEqual(ChatLogTab.System, TabOf(stage, "#16  help  open  The pump is loud  Ann / -"));
        }

        // ---- The keys that begin a line -----------------------------------------------------------------------

        [TestCase("+", false, "", KeyCode.KeypadPlus)]
        [TestCase("+", true, "", KeyCode.Equals)]
        [TestCase("", false, "=", KeyCode.Equals)]
        [TestCase("@", true, "", KeyCode.Alpha2)]
        [TestCase("", false, "2", KeyCode.Alpha2)]
        [TestCase("", true, "#", KeyCode.Alpha3)]
        [TestCase("/", false, "/", KeyCode.Slash)]
        [TestCase("", true, "?", KeyCode.Slash)]
        [TestCase("/", true, "/", KeyCode.Alpha7)]
        [TestCase("", false, null, KeyCode.W)]
        public void PlusSlashAndAtBeginALine(string begins, bool shift, string typed, KeyCode key) =>
            Assert.AreEqual(begins, TacSimTypedLine.BeginsWith(typed, one => one == key, shift));

        /// <summary>The three keys open the log, and not one that lies covered.</summary>
        [Test]
        public void NoKeyWritesInALogThatIsCovered()
        {
            using var stage = Stage();
            var hud = stage.Hud;
            bool Opens(string typed, bool enter = false) => hud.TryHandleChatActivationInput(typed, false, false, false, enter);
            hud.DisplayOptions.SetOpen(true);
            foreach (string typed in new[] { "+", "/", "@" }) Assert.IsFalse(Opens(typed), typed);
            Assert.IsFalse(Opens(string.Empty, enter: true));
            Assert.IsFalse(hud.TryHandleChatActivationInput(string.Empty, true, true, true, true));
            Assert.IsFalse(hud.ChatInputForTests.isFocused);
            Assert.AreEqual(string.Empty, hud.ChatInputForTests.text);
            hud.DisplayOptions.SetOpen(false);
            Assert.IsTrue(Opens("/"));
            Assert.AreEqual("/", hud.ChatInputForTests.text);
        }

        /// <summary>The keys of CI's stand-in for the engine. The editor has none that a test can press.</summary>
        private static HashSet<KeyCode> Keys(string field)
        {
            var keys = (HashSet<KeyCode>)typeof(Input).GetField(field)?.GetValue(null);
            if (keys == null) Assert.Ignore("Unity lets no test press a key.");
            return keys;
        }

        private static void Press(Action frame, KeyCode key, params KeyCode[] held)
        {
            Keys("Pressed").Add(key);
            Keys("Held").UnionWith(held);
            try { frame(); }
            finally
            {
                Keys("Pressed").Clear();
                Keys("Held").Clear();
            }
        }

        private static OocArenaController Arena(out GameObject root, out Action frame)
        {
            root = new GameObject("ArenaKeys");
            var arena = root.AddComponent<OocArenaController>();
            frame = () => typeof(OocArenaController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(arena, null);
            return arena;
        }

        [Test]
        public void TypingAtInAFightGivesNoOrder()
        {
            var arena = Arena(out var root, out var frame);
            try
            {
                arena.ApplyLiveCockpitFrame(JsonNode.Parse(
                    @"{""seated"":true,""match"":7,""unit"":42,""callsign"":""RA"",""party"":""R"",""unit_type"":""tacsim.unit.line_tank"",""power"":""online"",
                    ""max_speed_kph"":54,""reverse_kph"":20,""heading_mdeg"":0,""speed_kph"":0,""x_cm"":60000,""y_cm"":30000,""t_ms"":0,""contacts"":[],""weapons"":[],""sections"":[]}"));
                var orders = new List<string>();
                arena.OnLiveCockpitVerbRequested += orders.Add;
                Press(frame, KeyCode.Alpha2, KeyCode.LeftShift);
                CollectionAssert.IsEmpty(orders);
                Press(frame, KeyCode.Alpha2);
                CollectionAssert.AreEqual(new[] { "speed 27" }, orders);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void TypingAtOrPlusInAReplayMovesNeitherTheCameraNorTheSpeed()
        {
            var arena = Arena(out var root, out var frame);
            try
            {
                arena.HandleReplayPanelFrame(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""arena.replay"", ""shape"": ""replay"", ""version"": 1 },
                    ""match"": 178, ""arena"": ""proving_ground"", ""cell_cm"": 1000, ""width"": 64, ""height"": 64,
                    ""end_ms"": 30000, ""outcome"": ""red"", ""reason"": ""elimination"", ""mode"": ""skirmish"",
                    ""roster"": [ { ""callsign"": ""R1"", ""team"": ""red"" }, { ""callsign"": ""B1"", ""team"": ""blue"" } ],
                    ""keyframes"": [ [0, [[10, 10, 90], [42, 10, 270]]], [30000, [[20, 10, 90], [32, 10, 270]]] ],
                    ""shots"": [], ""best_unit"": 0, ""destroyed"": [],
                    ""score_text"": { ""units"": [], ""red"": ""r"", ""blue"": ""b"", ""best"": ""x"", ""report"": ""The report."" }
                }"));
                arena.SelectReplayFocusUnit(0);
                float speed = arena.ReplayPlaybackSpeed;
                Press(frame, KeyCode.Alpha2, KeyCode.RightShift);
                Press(frame, KeyCode.Equals, KeyCode.LeftShift);
                Press(frame, KeyCode.KeypadPlus);
                Assert.AreEqual(0, arena.ReplayFocusUnitIndex);
                Assert.AreEqual(speed, arena.ReplayPlaybackSpeed);
                Press(frame, KeyCode.Alpha2);
                Press(frame, KeyCode.Equals);
                Assert.AreEqual(1, arena.ReplayFocusUnitIndex);
                Assert.Greater(arena.ReplayPlaybackSpeed, speed);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
