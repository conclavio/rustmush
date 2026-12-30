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
    /// <summary>The panel of the log in the running client: where it stands in each place, what it writes, and what a lost connection does to it.</summary>
    [TestFixture]
    internal sealed class TacSimLogPanelTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            // In the running client the HUD finds the connection by itself.
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        /// <summary>What the client does at the end of each frame.</summary>
        private static void Frame(ScreenStage stage) => typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);

        private static RectTransform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
        private static string Says(ScreenStage stage, string name) => Part(stage, name).gameObject.activeInHierarchy ? Part(stage, name).GetComponentInChildren<Text>().text : string.Empty;
        private static Vector2 High(ScreenStage stage) => new Vector2(Part(stage, "CommsDrawer").offsetMin.y, Part(stage, "CommsDrawer").offsetMax.y);
        private static float Lines(ScreenStage stage)
        {
            RectTransform log = Part(stage, "CommsDrawer"), pane = Part(stage, "CommsViewport");
            return log.offsetMax.y - log.offsetMin.y + pane.offsetMax.y - pane.offsetMin.y;
        }

        private static List<string> Sent(ScreenStage stage)
        {
            var sent = new List<string>();
            stage.Game.OnCommandDispatched += sent.Add;
            return sent;
        }

        private static void Enter(ScreenStage stage, string words)
        {
            stage.Hud.ChatInputForTests.text = words;
            stage.Hud.ChatInputForTests.onSubmit.Invoke(words);
        }

        private static void Connection(ScreenStage stage, MushWsConnectionState state, double nextTryIn = 0.0)
        {
            SetConnection(stage, state, nextTryIn);
            Frame(stage);
        }

        /// <summary>The recorded server never loses a client, so the client is told that it did.</summary>
        internal static void SetConnection(ScreenStage stage, MushWsConnectionState state, double nextTryIn)
        {
            var ws = stage.Server.Client;
            typeof(MushWsClient).GetProperty("State").SetValue(ws, state);
            typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(ws, state == MushWsConnectionState.Online);
            typeof(MushWsClient).GetField("_hasAttemptedConnect", Hidden).SetValue(ws, true);
            var clock = (double)typeof(MushWsClient).GetMethod("MonotonicSeconds", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            typeof(MushWsClient).GetField("_nextReconnectAtMonotonicSec", Hidden).SetValue(ws, nextTryIn > 0.0 ? clock + nextTryIn : 0.0);
        }

        // ---- Where it stands ----------------------------------------------------------------------------------

        [TestCase("main-log")]
        [TestCase("main-bridge")]
        public void OnFootItIsOpen_UnderTheMap(string id) => With(id, stage =>
        {
            Assert.IsTrue(stage.Hud.IsLogOpen);
            Assert.AreEqual(new Vector2(20f, 900f - TacSimFrameLayout.LogTop), High(stage));
            var log = Part(stage, "CommsDrawer");
            Assert.AreEqual((24f, 444f), (log.offsetMin.x, log.offsetMax.x));
            stage.PressNamed("LogSize");
            Assert.AreEqual(new Vector2(20f, 320f), High(stage));
            Frame(stage);
            Assert.AreEqual(new Vector2(20f, 320f), High(stage), "and it stays so");
        });

        [TestCase("space-bridge")]
        [TestCase("cockpit-seat")]
        [TestCase("quarry-site")]
        public void AtTheControlsItIsLow(string id) => With(id, stage =>
        {
            Assert.IsFalse(stage.Hud.IsLogOpen);
            Assert.LessOrEqual(High(stage).y, 320f);
            stage.Hud.ShowLog();
            Assert.AreEqual(new Vector2(20f, 450f), High(stage));
        });

        [Test]
        public void TheWalkAndTheControlsEachKeepTheirOwnChoice() => With("main-log", stage =>
        {
            void Go(TacSimActiveStage where)
            {
                stage.Hud.Stage = where;
                stage.Hud.LayOutChat();
            }
            stage.PressNamed("LogSize");
            Go(TacSimActiveStage.ShipHelmSeated);
            Assert.IsFalse(stage.Hud.IsLogOpen);
            stage.PressNamed("LogSize");
            Assert.IsTrue(stage.Hud.IsLogOpen);
            Go(TacSimActiveStage.ShipInteriorWalk);
            Assert.IsFalse(stage.Hud.IsLogOpen);
            Go(TacSimActiveStage.PlanetarySurface);
            Assert.IsTrue(stage.Hud.IsLogOpen);
        });

        /// <summary>The board has 180 for the lines of the low log. What asks for more gives way first.</summary>
        [Test]
        public void TheLinesKeepTheirRoomInTheLowLog() => With("main-log", stage =>
        {
            stage.Hud.SetOfferHeight(0f);
            stage.PressNamed("LogSize");
            Assert.AreEqual(182f, Lines(stage), 0.01f);
            stage.Hud.SetOfferHeight(43f);
            Assert.AreEqual(139f, Lines(stage), 0.01f);
            stage.Hud.CommsLog.Rows.ShowOlder(TacSimOlderLines.None);
            for (int i = 0; i < 60; i++) stage.Hud.AppendLogLine($"line {i}");
            Part(stage, "CommsViewport").sizeDelta = new Vector2(420f, 139f);
            stage.Hud.CommsLog.Page(-1);
            stage.Hud.AppendLogLine("one more");
            Assert.AreEqual("1 new line below ↓", Says(stage, "LogNewBelow"));
            Assert.AreEqual(99f, Lines(stage), 0.01f, "the bar has a place of its own");
            stage.PressNamed("LogSearch");
            Assert.AreEqual(92f, Lines(stage), 0.01f, "and lies over the lines when they are few");
            stage.PressNamed("LogNewBelow");
            Assert.AreEqual(string.Empty, Says(stage, "LogNewBelow"));
            Assert.IsTrue(stage.Hud.CommsLog.AtEnd);
        });

        [Test]
        public void ThePartsOfTheHeadStandBesideOneAnother_WithEachDot() => With("main-log", stage =>
        {
            stage.Hud.SelectChatLogTab(ChatLogTab.Local);
            float before = Part(stage, "LogTab_System").offsetMin.x;
            stage.Hud.AppendLogLine(TacSimLogLine.OnChannel("Public", "say", "Dee", "hi", "hi"));
            Assert.AreEqual(before + 10f, Part(stage, "LogTab_System").offsetMin.x, 0.01f, "the dot has its room");
            float end = 0f;
            foreach (string tab in TacSimLogPanel.TabNames)
            {
                var box = Part(stage, $"LogTab_{tab}");
                Assert.GreaterOrEqual(box.offsetMin.x, end + 12f - 0.01f, tab);
                end = box.offsetMax.x;
            }
            CollectionAssert.AreEqual(new[] { "ALL", "LOCAL", "COMMS", "COMBAT", "SYSTEM" }, TacSimLogPanel.TabNames.Select(tab => Says(stage, $"LogTab_{tab}")));
        });

        // ---- The search ---------------------------------------------------------------------------------------

        [Test]
        public void TheSearchSaysHowManyLinesItFound_AndTheCrossEndsIt() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            stage.PressNamed("LogSearch");
            string Count() => Part(stage, "LogSearchBox").GetComponentsInChildren<Text>().Select(text => text.text).FirstOrDefault(text => text.Contains(" of ")) ?? string.Empty;
            Assert.AreEqual(string.Empty, Count());
            stage.Type("Find in the log", "metals are up");
            int all = hud.CommsLog.Lines.Count;
            Assert.AreEqual($"1 of {all} lines", Count());
            hud.AppendLogLine("Metals are up again.");
            Assert.AreEqual($"2 of {all + 1} lines", Count());
            StringAssert.DoesNotContain("Forty tonnes", hud.CommsLog.Shown);
            stage.PressNamed("LogSearchClear");
            Assert.AreEqual(string.Empty, hud.CommsSearchQuery);
            Assert.IsTrue(hud.IsCommsSearchOpen);
            StringAssert.Contains("Forty tonnes", hud.CommsLog.Shown);
            stage.PressNamed("LogTimes");
            Assert.IsFalse(hud.ShowCommsTimestamps);
            Assert.AreEqual("Times: off", Says(stage, "LogTimes"));
        });

        /// <summary>Esc gives the keys back to the game. The engine puts the text from before the search back then, and tells of it.</summary>
        [Test]
        public void EscInTheSearchKeepsItsWords_AndThePlaceOfTheReader() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            for (int i = 0; i < 60; i++) hud.AppendLogLine($"metal {i}");
            stage.PressNamed("LogSearch");
            stage.Type("Find in the log", "metal");
            Part(stage, "CommsViewport").sizeDelta = new Vector2(420f, 139f);
            hud.CommsLog.Page(-1);
            Assert.IsFalse(hud.CommsLog.AtEnd);
            var field = Part(stage, "LogSearchField").GetComponent<InputField>();
            Escapes(field);
            Assert.AreEqual(("metal", "metal"), (field.text, hud.CommsSearchQuery));
            Assert.IsFalse(hud.CommsLog.AtEnd, "the hits did not move");
            stage.PressNamed("LogSearchClear");
            Assert.AreEqual((string.Empty, string.Empty), (field.text, hud.CommsSearchQuery));
        });

        // ---- Older lines --------------------------------------------------------------------------------------

        private static JsonNode Older(bool more, params int[] seqs) => JsonNode.Parse(
            $@"{{""backlog"":{{""more"":{(more ? "true" : "false")},""lines"":[{string.Join(",", seqs.Select(seq => $@"{{""seq"":{seq},""ts"":1700000050000,""kind"":""say"",""actor"":{{""id"":""#3"",""name"":""Bob""}},""text"":[{{""text"":""word {seq}""}}]}}"))}]}}}}");

        /// <summary>The first answer once brought the newest lines again, which stood there already.</summary>
        [Test]
        public void OlderLinesAreAskedForFromTheFirstSpeechInTheLog_AndNoneComesTwice() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var asked = new List<ulong?>();
            hud.OnNarrativeBacklogRequested += asked.Add;
            hud.CommsLog.Clear();
            foreach (ulong seq in new ulong[] { 40, 44 }) hud.AppendLogLine(TacSimLogLine.Narrative("say", "Bob", $"word {seq}", $"word {seq}", 5).Numbered(seq));
            stage.PressNamed("LogOlder");
            CollectionAssert.AreEqual(new ulong?[] { 40 }, asked);
            Assert.AreEqual("Loading...", Says(stage, "LogOlder"));
            hud.RequestEarlierNarrativeBacklog();
            Assert.AreEqual(1, asked.Count, "one request at a time");

            hud.ApplyNarrativeBacklog(Older(true, 44, 40, 38, 38, 31));
            CollectionAssert.AreEqual(new ulong[] { 31, 38, 40, 44 }, hud.CommsLog.Lines.Select(one => one.line.Seq));
            Assert.AreEqual(2, hud.NarrativeBacklogLoadedCount);
            Assert.AreEqual("Older lines", Says(stage, "LogOlder"));
            stage.PressNamed("LogOlder");
            CollectionAssert.AreEqual(new ulong?[] { 40, 31 }, asked);
            hud.ApplyNarrativeBacklog(Older(false));
            Assert.AreEqual(string.Empty, Says(stage, "LogOlder"));

            for (int i = 0; i < TacSimCommsLog.MaxLines + 1; i++) hud.AppendLogLine($"line {i}");
            Assert.IsTrue(hud.HasMoreNarrativeBacklog, "what the log dropped can be had again");
        });

        [Test]
        public void OlderLinesThatDoNotComeCanBeAskedForAgain() => With("main-log", stage =>
        {
            int asked = 0;
            stage.Hud.OnNarrativeBacklogRequested += _ => asked++;
            stage.PressNamed("LogOlder");
            Time.frameCount += 6 * 60;
            Frame(stage);
            Assert.AreEqual("No answer. Try again", Says(stage, "LogOlder"));
            stage.PressNamed("LogOlder");
            Assert.AreEqual(2, asked);
            stage.Hud.SelectChatLogTab(ChatLogTab.Combat);
            Assert.AreEqual(string.Empty, Says(stage, "LogOlder"), "only speech can be had again");
        });

        // ---- The modes ----------------------------------------------------------------------------------------

        [Test]
        public void TheModeStaysUntilItIsChanged() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var sent = Sent(stage);
            Enter(stage, "look");
            stage.PressNamed("LogMode_Say");
            Assert.IsTrue(hud.ChatInputForTests.isFocused, "the player can write at once");
            Assert.AreEqual("Say", Says(stage, "LogLead"));
            Enter(stage, "look at this");
            Enter(stage, "+ship");
            Enter(stage, "good");
            stage.PressNamed("LogMode_Pose");
            Enter(stage, "waves");
            CollectionAssert.AreEqual(new[] { "look", "say look at this", "+ship", "say good", "pose waves" }, sent);
            Assert.AreEqual(string.Empty, hud.ChatInputForTests.text);
        });

        [Test]
        public void APageGoesToTheOneOfTheLast_AndASecondPressAsksForAnother() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var sent = Sent(stage);
            Enter(stage, "page Dee=hi");
            Assert.AreEqual(LogInputMode.Command, hud.InputMode);
            stage.PressNamed("LogMode_Page");
            Assert.AreEqual("Page to Dee", Says(stage, "LogLead"));
            Enter(stage, "are you there");
            stage.PressNamed("LogMode_Page");
            Assert.AreEqual("Page", Says(stage, "LogLead"));
            Enter(stage, "Bob = hello");
            Assert.AreEqual("Page to Bob", Says(stage, "LogLead"));
            Enter(stage, "again");
            hud.PrefillChatInput("page Margit Søndergaard-Achebe=");
            StringAssert.StartsWith("Page to Margit", Says(stage, "LogLead"));
            Enter(stage, ":waves");
            CollectionAssert.AreEqual(new[] { "page Dee=hi", "page Dee=are you there", "page Bob=hello", "page Bob=again", "page Margit Søndergaard-Achebe=:waves" }, sent);
            stage.PressNamed("LogMode_Command");
            Enter(stage, "page Dee=and you");
            stage.PressNamed("LogMode_Page");
            Assert.AreEqual("Page to Dee", Says(stage, "LogLead"), "the last one, also after a page that was a command");
        });

        [Test]
        public void ALongNameLeavesRoomToWrite() => With("main-log", stage =>
        {
            stage.Hud.PrefillChatInput($"page {new string('W', 60)}=");
            StringAssert.EndsWith("…", Says(stage, "LogLead"));
            RectTransform field = Part(stage, "LogField");
            Assert.GreaterOrEqual(400f + field.offsetMax.x - field.offsetMin.x, 120f);
            Assert.AreEqual($"page {new string('W', 60)}=", stage.Hud.CurrentChatInputTextForTests);
        });

        [Test]
        public void AnOrderIsNeverSpoken_AndTheHistoryBringsItsMode() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var sent = Sent(stage);
            stage.PressNamed("LogMode_Say");
            Enter(stage, "hello");
            hud.PrefillChatInput("ORDER DT:42:7:3 ALL ");
            Enter(stage, "ORDER DT:42:7:3 ALL HOLD");
            CollectionAssert.AreEqual(new[] { "say hello", "ORDER DT:42:7:3 ALL HOLD" }, sent);

            hud.ChatInputForTests.text = "half a";
            Assert.AreEqual("ORDER DT:42:7:3 ALL HOLD", hud.RecallCommandHistory(-1));
            Assert.AreEqual("say hello", hud.RecallCommandHistory(-1));
            Assert.AreEqual((LogInputMode.Say, "hello"), (hud.InputMode, hud.ChatInputForTests.text), "not say say hello");
            Assert.AreEqual("say hello", hud.RecallCommandHistory(-1));
            hud.RecallCommandHistory(+1);
            hud.RecallCommandHistory(+1);
            Assert.AreEqual((LogInputMode.Command, "half a"), (hud.InputMode, hud.ChatInputForTests.text), "what was begun is there again");
        });

        /// <summary>Esc leaves half a sentence in the field, and a window or a key can want the field then.</summary>
        [Test]
        public void WordsThatHaveToGoForAnotherLineAreInTheHistory() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            stage.PressNamed("LogMode_Say");
            hud.ChatInputForTests.text = "half a sentence";
            hud.ChatInputForTests.DeactivateInputField();
            Assert.IsTrue(hud.TryHandleChatActivationInput("+", false, false, false, false));
            Assert.AreEqual("+", hud.ChatInputForTests.text);
            Assert.AreEqual("say half a sentence", hud.RecallCommandHistory(-1));
            hud.PrefillAddressToNpc("Rook Adeyemi");
            Assert.AreEqual("say Rook Adeyemi, half a sentence", hud.CurrentChatInputTextForTests);
            Assert.AreEqual("say half a sentence", hud.RecallCommandHistory(-1), "they went along, and are not there twice");
        });

        [Test]
        public void EnterThatOpensTheFieldChangesNothingInIt() => With("main-log", stage =>
        {
            stage.PressNamed("LogMode_Say");
            stage.Hud.ChatInputForTests.text = "hello";
            stage.Hud.ChatInputForTests.DeactivateInputField();
            Assert.IsTrue(stage.Hud.TryHandleChatActivationInput(string.Empty, false, false, false, enterKeyDown: true));
            Assert.AreEqual((LogInputMode.Say, "hello"), (stage.Hud.InputMode, stage.Hud.ChatInputForTests.text));
        });

        /// <summary>The engine selects all words of a field that gets the keys, and the next letter would wipe them.</summary>
        [Test]
        public void TheCursorStandsBehindTheWords_AndNoneIsSelected() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var field = hud.ChatInputForTests;
            void AtTheEnd(string how)
            {
                typeof(InputField).GetMethod("LateUpdate", Hidden).Invoke(field, null);
                int end = field.text.Length;
                Assert.Greater(end, 0);
                Assert.AreEqual((end, end), (field.selectionAnchorPosition, field.selectionFocusPosition), how);
            }
            hud.PrefillChatInput("page Bob=Is the lot still open?");
            AtTheEnd("a line that is put there");
            field.DeactivateInputField();
            stage.PressNamed("LogMode_Say");
            AtTheEnd("a mode");
            field.DeactivateInputField();
            Assert.IsTrue(hud.TryHandleChatActivationInput(string.Empty, false, false, false, enterKeyDown: true));
            AtTheEnd("Enter");
            field.DeactivateInputField();
            field.ActivateInputField();
            AtTheEnd("a click");
            // The player goes back in the line, or selects a word.
            field.selectionAnchorPosition = 2;
            field.selectionFocusPosition = 4;
            typeof(InputField).GetMethod("LateUpdate", Hidden).Invoke(field, null);
            Assert.AreEqual((2, 4), (field.selectionAnchorPosition, field.selectionFocusPosition), "the player moves it as they like");
            Enter(stage, "hello");
            hud.RecallCommandHistory(-1);
            Assert.AreEqual((5, 5), (field.selectionAnchorPosition, field.selectionFocusPosition), "the history");
        });

        [Test]
        public void TheRoomSeesOnlyWhatIsForIt() => With("main-log", stage =>
        {
            bool shows = false;
            stage.Hud.OnComposingChanged += on => shows = on;
            var field = stage.Hud.ChatInputForTests;
            field.text = "look";
            Assert.IsFalse(shows);
            stage.PressNamed("LogMode_Say");
            Assert.IsTrue(shows, "now these words are for the room");
            field.text = "+look";
            Assert.IsFalse(shows);
            stage.PressNamed("LogMode_Page");
            field.text = "a secret";
            Assert.IsFalse(shows);
        });

        /// <summary>What the engine does with Esc in a field that was empty when the player came.</summary>
        private static void Escapes(InputField field)
        {
            field.DeactivateInputField();
            typeof(InputField).GetProperty("wasCanceled").SetValue(field, true);
            field.text = string.Empty;
            field.onEndEdit.Invoke(string.Empty);
        }

        /// <summary>The engine puts the old text back on Esc, and tells of it as if it was typed.</summary>
        [Test]
        public void EscKeepsTheWords_AndTheMode() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            stage.PressNamed("LogMode_Say");
            var field = hud.ChatInputForTests;
            field.text = "half a sentence";
            Escapes(field);
            Assert.AreEqual((LogInputMode.Say, "half a sentence"), (hud.InputMode, field.text));
        });

        // ---- Without a connection -----------------------------------------------------------------------------

        [Test]
        public void ALostConnectionSaysSoOverTheField_AndTheWordsStay() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            var sent = Sent(stage);
            float lines = Lines(stage);
            Connection(stage, MushWsConnectionState.Reconnecting, 14.5);
            Assert.AreEqual("Reconnecting. Next try in 15 s. Nothing can be sent until then.", Says(stage, "LogTrouble"));
            Assert.Less(Lines(stage), lines);
            Enter(stage, "say wait for me");
            CollectionAssert.IsEmpty(sent);
            Assert.AreEqual("say wait for me", hud.ChatInputForTests.text);
            Assert.IsFalse(Part(stage, "LogEnter").GetComponent<Button>().interactable);
            Assert.IsFalse(Part(stage, "LogOlder").GetComponent<Button>().interactable);

            Connection(stage, MushWsConnectionState.Reconnecting);
            StringAssert.StartsWith("Reconnecting. Trying now.", Says(stage, "LogTrouble"));
            Connection(stage, MushWsConnectionState.Disconnected);
            Assert.AreEqual("Not connected. Nothing can be sent.", Says(stage, "LogTrouble"));
            Connection(stage, MushWsConnectionState.Online);
            Assert.AreEqual(string.Empty, Says(stage, "LogTrouble"));
            Assert.AreEqual(lines, Lines(stage), 0.01f);
            stage.PressNamed("LogEnter");
            CollectionAssert.AreEqual(new[] { "say wait for me" }, sent);
        });

        // ---- Another character --------------------------------------------------------------------------------

        [Test]
        public void NothingOfOneCharacterIsLeftForTheNext() => With("main-log", stage =>
        {
            var hud = stage.Hud;
            Enter(stage, "page Dee=a secret");
            stage.PressNamed("LogMode_Page");
            hud.ChatInputForTests.text = "and more";
            stage.PressNamed("LogSearch");
            stage.Type("Find in the log", "secret");
            hud.ResetSessionState();
            Assert.AreEqual((LogInputMode.Command, string.Empty, string.Empty), (hud.InputMode, hud.CurrentChatInputTextForTests, hud.RecallCommandHistory(-1)));
            Assert.IsFalse(hud.IsCommsSearchOpen);
            Assert.AreEqual(string.Empty, hud.CommsSearchQuery);
            Assert.AreEqual(string.Empty, hud.CommsLog.Shown);
            stage.PressNamed("LogMode_Page");
            Assert.AreEqual("Page", Says(stage, "LogLead"), "nobody is known yet");
        });

        [Test]
        public void TheCleanViewTakesNoKeyForTheLog_AndALineThatIsPutThereBringsItBack() => With("main-3d-station", stage =>
        {
            Assert.IsFalse(Part(stage, "CommsDrawer").gameObject.activeInHierarchy);
            Assert.IsFalse(stage.Hud.TryHandleChatActivationInput("+", false, false, false, false));
            stage.Hud.PrefillChatInput("page Bob=");
            Assert.IsTrue(Part(stage, "CommsDrawer").gameObject.activeInHierarchy);
            Assert.AreEqual("page Bob=", stage.Hud.CurrentChatInputTextForTests);
        });

        [Test]
        public void TheExitsOfTheRoomAreThere_AndNotAtTheHelm()
        {
            int Exits(ScreenStage stage) => stage.Hud.GetComponentsInChildren<Button>(true).Count(one => one.name == "LogExit" && one.gameObject.activeInHierarchy);
            With("main-log", stage => Assert.AreEqual(3, Exits(stage)));
            With("space-bridge", stage => Assert.AreEqual(0, Exits(stage)));
        }
    }
}
