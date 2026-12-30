using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>A line of the log has a type from its frame, and the type alone chooses its tab and its look.</summary>
    [TestFixture]
    internal sealed class TacSimLogLineTests
    {
        private const string Cyan = "<color=" + TacSimLogLine.CyanHex + ">";
        private const string Red = "<color=" + TacSimLogLine.RedHex + ">";

        /// <summary>Words that chose the tab before the lines had a type.</summary>
        private const string Misleading = "[COMBAT] [TAC] [ARENA] [HELM] [SYS] [NET] [OOC] [PUBLIC]";

        [TestCase("say", ChatLogTab.Local)]
        [TestCase("pose", ChatLogTab.Local)]
        [TestCase("semi_pose", ChatLogTab.Local)]
        [TestCase("emit", ChatLogTab.Local)]
        [TestCase("spoof", ChatLogTab.Local)]
        [TestCase("whisper", ChatLogTab.Local)]
        [TestCase("page", ChatLogTab.Comms)]
        [TestCase("ooc", ChatLogTab.Comms)]
        public void TheKindOfASpeechChoosesTheTab_AndNotItsWords(string kind, ChatLogTab tab) =>
            Assert.AreEqual(tab, TacSimLogLine.Narrative(kind, "Kira", Misleading, Misleading).Tab);

        [TestCase("tacsim", ChatLogTab.System)]
        [TestCase("system", ChatLogTab.System)]
        [TestCase("error", ChatLogTab.System)]
        [TestCase("", ChatLogTab.System)]
        [TestCase(null, ChatLogTab.System)]
        [TestCase("channel", ChatLogTab.Comms)]
        [TestCase("arena", ChatLogTab.Combat)]
        [TestCase("arena-notice", ChatLogTab.Combat)]
        [TestCase("tactics", ChatLogTab.Combat)]
        public void TheTagOfASystemLineChoosesTheTab_AndNotItsWords(string tag, ChatLogTab tab) =>
            Assert.AreEqual(tab, TacSimLogLine.OfServer(tag, Misleading, Misleading).Tab);

        [Test]
        public void TheMarkupHasTheColorsOfThePalette()
        {
            foreach (var (hex, role) in new[]
            {
                (TacSimLogLine.TextHex, TacSimPalette.Text), (TacSimLogLine.SecondaryHex, TacSimPalette.TextSecondary),
                (TacSimLogLine.MutedHex, TacSimPalette.TextMuted), (TacSimLogLine.BodyHex, TacSimPalette.LogBody),
                (TacSimLogLine.CyanHex, TacSimPalette.Cyan), (TacSimLogLine.RedHex, TacSimPalette.Red), (TacSimLogLine.AmberHex, TacSimPalette.Amber),
            })
                Assert.AreEqual(hex, "#" + string.Concat(new[] { role.r, role.g, role.b }.Select(part => Mathf.RoundToInt(part * 255f).ToString("X2"))));
        }

        [Test]
        public void TheClientsOwnLinesGoByTheirEvent()
        {
            Assert.AreEqual(ChatLogTab.System, TacSimLogLine.Note("Connection", Misleading).Tab);
            Assert.AreEqual(ChatLogTab.System, TacSimLogLine.Sent("look").Tab);
            Assert.AreEqual(ChatLogTab.Local, TacSimLogLine.OnTheWay(Misleading).Tab);
            Assert.AreEqual(ChatLogTab.Local, TacSimLogLine.OnTheWay(Misleading, forQuest: true).Tab);
            Assert.AreEqual(ChatLogTab.Combat, TacSimLogLine.AtTheControls("Helm", Misleading).Tab);
            Assert.AreEqual(ChatLogTab.Local, TacSimLogLine.OfRoom("Bridge", Misleading, Misleading).Tab);
        }

        [Test]
        public void NamesAreBold_ChannelsAndPagesAreCyan_AndASystemLineIsPlain()
        {
            Assert.AreEqual("<b>Kira</b> says, \"hello\"", TacSimLogLine.Narrative("say", "Kira", "hello", "hello").Markup);
            Assert.AreEqual($"<b>{Cyan}Kira</color></b> pages: hello", TacSimLogLine.Narrative("page", "Kira", "hello", "hello").Markup);
            Assert.AreEqual($"{Cyan}OOC</color> <b>Kira</b> says, \"hello\"", TacSimLogLine.Narrative("ooc", "Kira", "hello", "hello").Markup);
            Assert.AreEqual($"{Cyan}<b>Public</b></color> <b>Kira</b>: hello", TacSimLogLine.OnChannel("Public", "say", "Kira", "hello", "hello").Markup);
            Assert.AreEqual($"{Cyan}<b>Public</b></color> <b>Kira</b> waves", TacSimLogLine.OnChannel("Public", "pose", "Kira", "waves", "waves").Markup);
            Assert.AreEqual($"{Cyan}<b>Public</b></color> Rain falls.", TacSimLogLine.OnChannel("Public", "emit", "Kira", "Rain falls.", "Rain falls.").Markup);
            Assert.AreEqual(Misleading, TacSimLogLine.OfServer("tacsim", Misleading, Misleading).Markup);
            Assert.AreEqual($"{Cyan}<b>Bridge</b></color> <color={TacSimLogLine.BodyHex}>Two couches.</color>", TacSimLogLine.OfRoom("Bridge", "Two couches.", "Two couches.").Markup);
        }

        /// <summary>What another person chose as a name or as a subject is shown, and is no markup.</summary>
        [Test]
        public void ANameIsNoMarkup()
        {
            foreach (var line in new[]
            {
                TacSimLogLine.Narrative("say", "<b>Eve", "hi", "hi"), TacSimLogLine.Narrative("page", "<b>Eve", "hi", "hi"),
                TacSimLogLine.OnChannel("<b>Eve", "say", "<b>Eve", "hi", "hi"), TacSimLogLine.Mail("<b>Eve", "<b>Eve", 1), TacSimLogLine.OfRoom("<b>Eve", "hi", "hi"),
            })
            {
                StringAssert.DoesNotContain("<b>Eve", line.Markup);
                StringAssert.Contains("‹b›Eve", line.Markup);
            }
        }

        [Test]
        public void AmberIsOnlyForTheQuest()
        {
            StringAssert.Contains($"<color={TacSimLogLine.AmberHex}><b>Quest</b></color>", TacSimLogLine.OnTheWay("The trail leads on.", forQuest: true).Markup);
            foreach (var line in new[]
            {
                TacSimLogLine.OnTheWay("a"), TacSimLogLine.AtTheControls("Helm", "a"), TacSimLogLine.Note("Update", "a"), TacSimLogLine.Notice("alert", "urgent", "a", "a"),
                TacSimLogLine.OfServer("arena-notice", "a", "a").On(LogSide.Incoming), TacSimLogLine.Mail("Kira", "a", 1),
            }) StringAssert.DoesNotContain(TacSimLogLine.AmberHex, line.Markup);
        }

        [Test]
        public void ALetterNamesItsSender_WhenTheServerDoes()
        {
            Assert.AreEqual("Mail from Kira: Berth fee (3 unread letters)", TacSimLogLine.Mail("Kira", "Berth fee", 3).Plain);
            Assert.AreEqual("Mail: 1 unread letter.", TacSimLogLine.Mail(null, null, 1).Plain);
            Assert.AreEqual("Mail: a new letter.", TacSimLogLine.Mail(string.Empty, string.Empty, 0).Plain);
            foreach (var mail in new[] { TacSimLogLine.Mail("Kira", "Berth fee", 3), TacSimLogLine.Mail(null, null, 1) })
            {
                Assert.AreEqual(ChatLogTab.Comms, mail.Tab);
                Assert.AreEqual(mail.Plain, TacSimHudController.StripUnityRichTextTags(mail.Markup));
            }
        }

        [Test]
        public void TheTimeIsMuted_AndIsTheServersWhenItSaysOne()
        {
            var at = new System.DateTimeOffset(2026, 12, 29, 8, 44, 0, System.TimeSpan.Zero);
            string mark = TacSimLogLine.OfServer("tacsim", "a", "a", at.ToUnixTimeMilliseconds()).TimeMark;
            Assert.AreEqual($"<color={TacSimLogLine.MutedHex}>{at.ToLocalTime():HH:mm}</color>  ", mark);
            StringAssert.IsMatch("^<color=[^>]+>\\d\\d:\\d\\d</color>  $", TacSimLogLine.Sent("look").TimeMark);
            Assert.AreEqual(string.Empty, TacSimLogLine.Narrative("say", "Kira", "a", "a", -1).TimeMark, "an old line without a time gets no wrong one");
        }

        /// <summary>Another person's words and an offered command have tags of their own, and are not what the line is.</summary>
        [Test]
        public void TheTagOfALineIsThatOfTheGamesOwnWords()
        {
            string Tag(string json) => MushProtocol.SystemTag(JsonNode.Parse(json));
            Assert.AreEqual("arena", Tag(@"[{""text"":""a"",""tag"":""arena""}]"));
            Assert.AreEqual("system", Tag(@"[{""text"":""a"",""tag"":""player_text""},{""text"":""b"",""tag"":""offer""},{""text"":""c"",""tag"":""system""}]"));
            Assert.AreEqual(string.Empty, Tag(@"[{""text"":""a"",""tag"":""player_text""}]"));
            Assert.AreEqual(string.Empty, Tag(@"[{""text"":""a""}]"));
            Assert.AreEqual(string.Empty, Tag(@"""a"""));
        }

        [Test]
        public void ALineIsAValue_SoThatTheLogMakesNoObjectForIt() => Assert.IsTrue(typeof(TacSimLogLine).IsValueType);

        // ---- Who was hit ------------------------------------------------------------------------------------

        private GameObject _root;
        private TacSimCommsLog _log;
        private RectTransform _column;

        private void OpenLog()
        {
            typeof(LayoutRebuilder).GetField("Measures")?.SetValue(null, true);
            _root = new GameObject("Chat", typeof(RectTransform), typeof(Image));
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, 170f);
            _column = TacSimReadingPane.AddColumn(_root, 0f, rowsHaveOwnHeight: false);
            var below = new GameObject("Below", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            below.transform.SetParent(_root.transform, false);
            _log = new TacSimCommsLog(_root.GetComponent<ScrollRect>(), _column, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), below);
        }

        [TearDown]
        public void TearDown()
        {
            typeof(LayoutRebuilder).GetField("Measures")?.SetValue(null, false);
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private void Fight(string words) => _log.Append(TacSimLogLine.OfServer("arena-notice", words, words));

        private string[] Rows => _log.Shown.Split('\n');

        private static readonly string Incoming = $"{Red}<b>Incoming</b></color> ";
        private static readonly string Outgoing = $"{Cyan}<b>Outgoing</b></color> ";

        [Test]
        public void TheFrameOfAFightSaysWhoWasHit()
        {
            OpenLog();
            Fight("Hit on BA.");
            Fight("Hit on the torso.");
            Fight("Contact X2 identified: BA, blue.");
            _log.Append(TacSimLogLine.Narrative("say", "Kira", "Hit on BA.", "Hit on BA."));
            _log.TakeSides(new[] { ("Hit on BA.", TacSimLogLine.SideOf("hit")), ("Hit on the torso.", TacSimLogLine.SideOf("struck")), ("Contact X2 identified: BA, blue.", TacSimLogLine.SideOf("classified")) });
            CollectionAssert.AreEqual(new[] { $"{Outgoing}Hit on BA.", $"{Incoming}Hit on the torso.", "Contact X2 identified: BA, blue.", "<b>Kira</b> says, \"Hit on BA.\"" }, Rows);
            CollectionAssert.AreEqual(new[] { LogSide.Outgoing, LogSide.Incoming, LogSide.None, LogSide.None }, _log.Lines.Select(one => one.line.Side));
        }

        [Test]
        public void TwoHitsWithTheSameWordsBothGetTheirSide_AndALineThatOnlyEndsLikeThemDoesNot()
        {
            OpenLog();
            Fight("Miss.");
            Fight("Cannon fires at BA. Miss.");
            Fight("Miss.");
            _log.TakeSides(new[] { ("Miss.", LogSide.Outgoing), ("Miss.", LogSide.Outgoing), ("Miss.", LogSide.Outgoing), ("Gone.", LogSide.Incoming), (null, LogSide.Incoming) });
            CollectionAssert.AreEqual(new[] { $"{Outgoing}Miss.", "Cannon fires at BA. Miss.", $"{Outgoing}Miss." }, Rows);
        }

        [Test]
        public void TheSideComesInTheOtherTabsToo_AndASearchFindsIt()
        {
            OpenLog();
            Fight("Hit on BA.");
            _log.Show(ChatLogTab.Local, string.Empty);
            _log.TakeSides(new[] { ("Hit on BA.", LogSide.Outgoing) });
            StringAssert.Contains("No local entries yet.", _log.Shown);
            _log.Show(ChatLogTab.Combat, "outgoing");
            Assert.AreEqual($"{Outgoing}Hit on BA.", _log.Shown);
            Fight("Hit on the torso.");
            _log.Show(ChatLogTab.All, "incoming");
            Assert.AreEqual(0, _log.Matches);
            _log.TakeSides(new[] { ("Hit on the torso.", LogSide.Incoming) });
            Assert.AreEqual(1, _log.Matches);
        }

        [Test]
        public void ASideMovesNoTextThatIsRead_AndDrawsOnlyItsOwnBlock()
        {
            OpenLog();
            for (int i = 0; i < 200; i++) _log.Append(TacSimLogLine.OnTheWay($"line {i} {new string('a', 60)}"));
            Fight("Hit on the torso.");
            var texts = _log.Blocks.Select(block => block.text).ToList();
            Assert.Greater(texts.Count, 2);
            _log.TakeSides(new[] { ("Hit on the torso.", LogSide.Incoming) });
            Assert.AreEqual(0f, _log.Place, "who is at the end stays there");
            var now = _log.Blocks.Select(block => block.text).ToList();
            for (int i = 0; i < texts.Count - 1; i++) Assert.AreSame(texts[i], now[i]);

            Fight("Hit on the leg.");
            _log.Page(-1);
            float above = _column.rect.height + _log.Place;
            _log.TakeSides(new[] { ("Hit on the leg.", LogSide.Incoming) });
            Assert.AreEqual(above, _column.rect.height + _log.Place, 0.5f);
        }

        [Test]
        public void TheLogStillDropsItsOldestLines_WhenTheyGotASide()
        {
            OpenLog();
            for (int i = 0; i < 1000; i++)
            {
                Fight($"Hit {i}.");
                _log.TakeSides(new[] { ($"Hit {i}.", LogSide.Outgoing) });
            }
            Assert.AreEqual(TacSimCommsLog.MaxLines, _log.Lines.Count);
            Assert.AreEqual(TacSimCommsLog.MaxLines, _log.Matches);
            Assert.AreEqual($"{Outgoing}Hit 999.", Rows.Last());
            Assert.Less(Rows.Length, TacSimCommsLog.MaxLines * 2);
        }

        /// <summary>Every kind that the server has (`NoticeKind::as_str`) is told apart on purpose.</summary>
        [Test]
        public void TheKindsOfAFight()
        {
            LogSide[] Sides(string kinds) => kinds.Split(' ').Select(TacSimLogLine.SideOf).Distinct().ToArray();
            CollectionAssert.AreEqual(new[] { LogSide.Outgoing }, Sides("hit miss kill target_section_lost slot_fired"));
            CollectionAssert.AreEqual(new[] { LogSide.Incoming }, Sides("struck struck_spent section_lost destroyed disabled"));
            CollectionAssert.AreEqual(new[] { LogSide.None }, Sides("acquired classified lost unidentified lock_lost locked refused blocked power_online " +
                "receiver_degraded receiver_clear emcon_on emcon_off drive_arrived drive_no_route slot_held"));
        }
    }

    /// <summary>The same from the frames of the recorded server to the tabs of the client.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimLogLine Logged(string words) => _coord.Hud.CommsLog.Lines.Select(one => one.line).Single(one => one.Plain.Contains(words));

        [Test]
        public void EachFrameHasItsTab()
        {
            OpenClient();
            const string kira = @"""actor"":{""id"":""#7"",""name"":""Kira""}";
            _server.Deliver("narrative", $@"{{""kind"":""say"",{kira},""text"":[{{""text"":""the first""}}]}}");
            _server.Deliver("narrative", $@"{{""kind"":""page"",{kira},""text"":[{{""text"":""the second""}}]}}");
            _server.Deliver("narrative", $@"{{""kind"":""ooc"",{kira},""text"":[{{""text"":""the third""}}]}}");
            _server.Deliver("channel", $@"{{""channel"":""Public"",""seq"":1,{kira},""kind"":""say"",""text"":[{{""text"":""the fourth""}}],""ts"":5}}");
            _server.Deliver("sys", @"[{""text"":""the fifth [ARENA]"",""tag"":""tacsim""}]");
            _server.Deliver("sys", @"[{""text"":""the sixth"",""tag"":""arena""}]");
            _server.Deliver("notice", @"{""id"":1,""severity"":""warn"",""category"":""economy"",""text"":[{""text"":""the seventh""}],""ts"":5}");
            _server.Deliver("mail_notice", @"{""from"":{""id"":""#7"",""name"":""Kira""},""subject"":""the eighth"",""id"":4,""unread"":2}");
            _server.Deliver("weather", @"{""zone"":""port"",""text"":[{""text"":""the ninth""}],""icon"":""rain""}");
            _server.Client.PumpMainThread();

            var expected = new Dictionary<string, (LogSource, string, string, ChatLogTab)>
            {
                ["the first"] = (LogSource.Speech, "say", "Kira", ChatLogTab.Local),
                ["the second"] = (LogSource.Page, "page", "Kira", ChatLogTab.Comms),
                ["the third"] = (LogSource.Ooc, "ooc", "Kira", ChatLogTab.Comms),
                ["the fourth"] = (LogSource.Channel, "Public", "Kira", ChatLogTab.Comms),
                ["the fifth"] = (LogSource.System, "tacsim", string.Empty, ChatLogTab.System),
                ["the sixth"] = (LogSource.Fight, "arena", string.Empty, ChatLogTab.Combat),
                ["the seventh"] = (LogSource.Notice, "economy", string.Empty, ChatLogTab.System),
                ["the eighth"] = (LogSource.Mail, string.Empty, "Kira", ChatLogTab.Comms),
                ["the ninth"] = (LogSource.Weather, "port", string.Empty, ChatLogTab.Local),
            };
            foreach (var one in expected)
            {
                var line = Logged(one.Key);
                Assert.AreEqual(one.Value, (line.Source, line.Topic, line.Speaker, line.Tab), one.Key);
                Assert.AreEqual(1, line.AtMs, "the time of the frame");
            }
            StringAssert.DoesNotContain("[NOTICE]", _coord.Hud.ChatLogSnapshot);
            StringAssert.DoesNotContain("[MAIL]", _coord.Hud.ChatLogSnapshot);
        }

        /// <summary>The server sends a page as a line and as a notice. The log would show it twice, now in the same tab.</summary>
        [Test]
        public void APageIsInTheLogOnce()
        {
            OpenClient();
            _server.Deliver("narrative", @"{""kind"":""page"",""actor"":{""id"":""#7"",""name"":""Kira""},""text"":[{""text"":""Are you there?""}]}");
            _server.Deliver("notice", @"{""id"":2,""severity"":""info"",""category"":""page"",""text"":[{""text"":""Kira pages: ""},{""text"":""Are you there?"",""tag"":""player_text""}],""ts"":5}");
            _server.Client.PumpMainThread();
            Assert.AreEqual(LogSource.Page, Logged("Are you there?").Source);
        }

        [Test]
        public void ATabIsMarkedByTheTypeOfWhatCame()
        {
            OpenClient();
            var hud = _coord.Hud;
            string Marked() => string.Join(" ", new[] { ChatLogTab.Local, ChatLogTab.Comms, ChatLogTab.Combat, ChatLogTab.System }.Where(hud.HasUnread));
            hud.SelectChatLogTab(ChatLogTab.Local);
            hud.AppendLogLine(TacSimLogLine.Sent("look"));
            Assert.AreEqual(string.Empty, Marked(), "what the player sent is no news");
            _server.Deliver("narrative", @"{""kind"":""say"",""actor"":{""id"":""#7"",""name"":""Kira""},""text"":[{""text"":""[COMBAT] [NET] [OOC]""}]}");
            _server.Client.PumpMainThread();
            Assert.AreEqual(string.Empty, Marked(), "it is in the open tab, whatever its words are");
            _server.Deliver("narrative", @"{""kind"":""page"",""actor"":{""id"":""#7"",""name"":""Kira""},""text"":[{""text"":""hello""}]}");
            _server.Client.PumpMainThread();
            Assert.AreEqual("Comms", Marked());
            _server.Deliver("sys", @"[{""text"":""Locking BA."",""tag"":""arena""}]");
            _server.Deliver("sys", @"[{""text"":""You have a berth."",""tag"":""tacsim""}]");
            _server.Client.PumpMainThread();
            Assert.AreEqual("Comms Combat System", Marked());
            hud.SelectChatLogTab(ChatLogTab.Comms);
            Assert.AreEqual("Combat System", Marked());
            StringAssert.Contains("pages: hello", hud.CommsLog.Shown);
            StringAssert.DoesNotContain("Locking BA.", hud.CommsLog.Shown);
            hud.SelectChatLogTab(ChatLogTab.All);
            Assert.AreEqual(string.Empty, Marked(), "all of it is in sight");
        }

        [Test]
        public void OlderPagesAndSpeechComeBackWithTheirType()
        {
            OpenClient();
            _coord.Hud.ApplyNarrativeBacklog(JsonNode.Parse(@"{""backlog"":{""more"":false,""lines"":[
                {""seq"":2,""ts"":1700000050000,""kind"":""page"",""actor"":{""id"":""#7"",""name"":""Kira""},""text"":[{""text"":""an old page""}]},
                {""seq"":1,""ts"":1700000010000,""kind"":""say"",""actor"":{""id"":""#7"",""name"":""Kira""},""text"":[{""text"":""an old word""}]}]}}"));
            Assert.AreEqual((ChatLogTab.Comms, 1700000050000L), (Logged("an old page").Tab, Logged("an old page").AtMs));
            Assert.AreEqual(ChatLogTab.Local, Logged("an old word").Tab);
            StringAssert.StartsWith($"<color={TacSimLogLine.SecondaryHex}>", Logged("an old word").Markup);
        }

        /// <summary>The row of names and the WHO button left the log. The list of who is here and the palette do what they did.</summary>
        [Test]
        public void TheLogHasNoRowOfNames_AndWhatItDidHasItsPlace()
        {
            OpenClient();
            var chat = _coord.Hud.Room.Named("CommsDrawer");
            var words = chat.GetComponentsInChildren<Text>(true).Select(text => text.text).ToList();
            CollectionAssert.DoesNotContain(words, "WHO");
            CollectionAssert.DoesNotContain(words, "TALK:");
            foreach (string word in new[] { "SAY", "POSE", "PAGE", "CTRL+K" }) CollectionAssert.Contains(words, word);
            _coord.Hud.CommandPalette.SetOpen(true);
            Assert.IsTrue(_coord.Hud.CommandPalette.HasEntryWithTitleForTests("Online Pilots"));
            _coord.Hud.PrefillAddressToNpc("Nadia Okafor-Sato");
            Assert.AreEqual("say Nadia Okafor-Sato, ", _coord.Hud.CurrentChatInputTextForTests);
        }
    }
}
