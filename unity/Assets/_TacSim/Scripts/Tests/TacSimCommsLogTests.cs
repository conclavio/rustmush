using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The chat scrolls, stays where the player reads, and shows a page of the help from its first line to its last.</summary>
    [TestFixture]
    internal sealed class TacSimCommsLogTests
    {
        private const float ViewHeight = 170f;
        private GameObject _root;
        private TacSimCommsLog _log;
        private RectTransform _column;
        private Button _below;

        /// <summary>CI's stand-in for the engine then gives a column the height of its texts, as the engine does.</summary>
        private static void Measures(bool on) => typeof(LayoutRebuilder).GetField("Measures")?.SetValue(null, on);

        [SetUp]
        public void SetUp()
        {
            Measures(true);
            Time.unscaledTime += 60f;
            _root = new GameObject("Chat", typeof(RectTransform), typeof(Image));
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, ViewHeight);
            _column = TacSimReadingPane.AddColumn(_root, 0f, rowsHaveOwnHeight: false);
            _below = new GameObject("Below", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            _below.transform.SetParent(_root.transform, false);
            _log = new TacSimCommsLog(_root.GetComponent<ScrollRect>(), _column, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), _below);
        }

        [TearDown]
        public void TearDown()
        {
            Measures(false);
            Object.DestroyImmediate(_root);
        }

        /// <summary>A line of the tab Local that is drawn as it is.</summary>
        private static TacSimLogLine Local(string words) => TacSimLogLine.OnTheWay(words);

        private void Say(int from, int count)
        {
            for (int i = from; i < from + count; i++) _log.Append(Local($"line {i}"));
        }

        /// <summary>How far the upper edge of the pane is below the top of the text.</summary>
        private float AboveTheView => _column.rect.height - ViewHeight + _log.Place;

        [Test]
        public void TheLinesAreNoHigherInPlexThanTheyWere([Values(true, false)] bool plex)
        {
            try
            {
                TacSimFonts.LoadFrom(file => plex ? new Font { name = file } : null);
                _log = new TacSimCommsLog(_root.GetComponent<ScrollRect>(), _column, TacSimFonts.Base, _below);
                Say(0, 1);
                float line = plex ? TacSimFonts.PlexLine : TacSimFonts.BuiltInLine;
                Assert.AreEqual(TacSimFonts.BuiltInLine, _log.Blocks.Last().lineSpacing * line, 0.001f);
            }
            finally
            {
                TacSimFonts.LoadFrom(null);
            }
        }

        [Test]
        public void ANewLineIsSeen_WhileThePlayerIsAtTheEnd()
        {
            Say(0, 50);
            Assert.AreEqual(0f, _log.Place);
            Assert.IsFalse(_log.SaysNewBelow);
        }

        [Test]
        public void OneWhoReadsFurtherUpStaysThere_AndIsToldOfNewLines()
        {
            Say(0, 50);
            _log.Page(-1);
            _log.Page(-1);
            float above = AboveTheView;
            Assert.IsFalse(_log.AtEnd);
            Assert.IsFalse(_log.SaysNewBelow, "nothing is new yet");

            Say(50, 7);
            Assert.AreEqual(above, AboveTheView, 0.5f, "the same text is in sight");
            Assert.IsTrue(_log.SaysNewBelow);

            _below.onClick.Invoke();
            Assert.IsTrue(_log.AtEnd);
            Assert.IsFalse(_log.SaysNewBelow);
        }

        [Test]
        public void ThePlaceHoldsWhenTheLogDropsItsOldestLines()
        {
            Say(0, 1);
            float line = _column.rect.height;
            Say(1, 1);
            line = _column.rect.height - line;
            Say(2, 1000);
            _log.Page(-1);
            float place = _log.Place;
            for (int i = 0; i < 101; i++) _log.Append(Local("one more"));
            Assert.AreEqual(place - 101f * line, _log.Place, 1f);
            Assert.AreEqual(TacSimCommsLog.MaxLines, _log.Lines.Count);
            Assert.Less(_log.Shown.Split('\n').Length, TacSimCommsLog.MaxLines * 3, "the pane drops them too");
            StringAssert.DoesNotContain("line 1\n", _log.Shown);
        }

        [Test]
        public void ARowOfButtonsBelowMovesNoTextThatIsRead()
        {
            Say(0, 50);
            _log.BottomRose(26f);
            Assert.IsTrue(_log.AtEnd);
            _log.Page(-1);
            float place = _log.Place;
            _log.BottomRose(26f);
            Assert.AreEqual(place - 26f, _log.Place, 0.01f);
        }

        [Test]
        public void ACommandGoesToTheEnd()
        {
            Say(0, 50);
            _log.Page(-1);
            Say(50, 1);
            _log.Sent("look");
            Assert.IsTrue(_log.AtEnd);
            Assert.IsFalse(_log.SaysNewBelow);
            Say(51, 40);
            Assert.IsTrue(_log.AtEnd, "only an answer to help stops at its beginning");
        }

        private static string Page(string name) =>
            RecordedPortServer.TextInRepository($"docs/help/{name}.md").Replace("\r", string.Empty);

        [TestCase("ships")]
        [TestCase("cockpit")]
        public void APageOfTheHelpOpensAtItsBeginning_AndIsReadToItsLastLine(string name)
        {
            Say(0, 50);
            float before = _column.rect.height;
            string page = Page(name);
            _log.Sent($"help {name}");
            _log.Append(TacSimLogLine.Sent($"help {name}"));
            _log.Append(TacSimLogLine.OfServer("system", "The title", "The title"));
            _log.Append(TacSimLogLine.OfServer("system", page, $"<color=#BBD8EE>{page}</color>"));
            Assert.AreEqual(before, AboveTheView, 1f, "the command is the first line in sight");

            Say(50, 20);
            Assert.AreEqual(before, AboveTheView, 1f, "what others say does not move it");
            string all = Regex.Replace(_log.Shown, "<[^<>]*>", string.Empty);
            foreach (string row in Regex.Replace(page, "<[^<>]*>", string.Empty).Split('\n'))
                StringAssert.Contains(row, all);
            foreach (var block in _log.Blocks)
                Assert.Less(block.text.Length, 16000, "one Text draws some 16,000 characters");

            int pages = 0;
            while (!_log.AtEnd && pages++ < 1000) _log.Page(1);
            Assert.IsTrue(_log.AtEnd);
        }

        [Test]
        public void AShortAnswerToHelp_AndALaterLine_AreAtTheEnd()
        {
            Say(0, 50);
            _log.Sent("help nothing");
            Say(50, 2);
            Assert.AreEqual(0f, _log.Place);
            Time.unscaledTime += 10f;
            Say(52, 50);
            Assert.AreEqual(0f, _log.Place);
        }

        [Test]
        public void ANewLineDrawsOnlyTheLastBlockAgain()
        {
            _log.Append(Local(Page("cockpit")));
            var blocks = _log.Blocks.ToList();
            var texts = blocks.Select(block => block.text).ToList();
            Assert.Greater(blocks.Count, 10);
            Say(0, 1);
            for (int i = 0; i < blocks.Count - 1; i++) Assert.AreSame(texts[i], blocks[i].text);
            CollectionAssert.AreEqual(blocks, _log.Blocks.Take(blocks.Count));
        }

        /// <summary>A Text keeps one measure in memory. To ask for its width drops that of its height, so each new line would measure the whole log.</summary>
        [Test]
        public void NoBlockLaysOutItsWordsForAWidth()
        {
            Say(0, 1);
            _log.Append(Local(Page("ships")));
            foreach (var block in _log.Blocks) Assert.AreEqual(0f, block.preferredWidth);
            Assert.IsTrue(_column.GetComponent<VerticalLayoutGroup>().childForceExpandWidth, "each still gets the width of the column");
        }

        [Test]
        public void AColorGoesOnAcrossACut_AndNoTagIsCut()
        {
            string words = string.Concat(Enumerable.Repeat("<b>word</b>", 400));
            foreach (string line in new[] { $"<color=#BBD8EE>{words}</color>", $"<color=#BBD8EE>{string.Join("\n", Enumerable.Repeat("a row", 600))}</color>" })
            {
                var pieces = TacSimCommsLog.Pieces(line, 1000).ToList();
                Assert.Greater(pieces.Count, 3);
                foreach (string piece in pieces)
                {
                    StringAssert.StartsWith("<color=#BBD8EE>", piece);
                    StringAssert.EndsWith("</color>", piece);
                    Assert.LessOrEqual(piece.Length, 1000);
                    Assert.AreEqual(Regex.Matches(piece, "<b>").Count, Regex.Matches(piece, "</b>").Count);
                    StringAssert.DoesNotMatch("<[^>]*$|^[^<]*>", piece);
                }
                Assert.AreEqual(Regex.Replace(line, "<[^<>]*>|\n", string.Empty), Regex.Replace(string.Concat(pieces), "<[^<>]*>|\n", string.Empty));
            }
        }

        [Test]
        public void OlderLinesComeInAboveTheTextThatIsRead()
        {
            Say(100, 50);
            _log.Page(-1);
            float place = _log.Place;
            _log.Prepend(new[] { Local("older 1"), TacSimLogLine.OfServer("channel", "older 2", "older 2") });
            Assert.AreEqual(place, _log.Place, 0.01f);
            StringAssert.StartsWith("older 1\nolder 2\nline 100\n", _log.Shown);
            _log.Show(ChatLogTab.Comms, string.Empty);
            Assert.AreEqual("older 2", _log.Shown);
        }

        [Test]
        public void AFullLogKeepsTheOlderLinesThatThePlayerFetches()
        {
            Say(0, TacSimCommsLog.MaxLines);
            string Older(int batch) => string.Join("\n", Enumerable.Range(0, 30).Select(i => $"older {batch}, {i}"));
            void Fetch(int batch) => _log.Prepend(Older(batch).Split('\n').Select(Local).ToList());

            Fetch(1);
            Assert.AreEqual(TacSimCommsLog.MaxLines + 30, _log.Lines.Count);
            _log.Show(ChatLogTab.Local, string.Empty);
            StringAssert.StartsWith(Older(1) + "\nline 0\n", _log.Shown);
            Fetch(2);
            StringAssert.StartsWith(Older(2) + "\n" + Older(1) + "\nline 0\n", _log.Shown);

            Say(1000, 40);
            Assert.AreEqual(TacSimCommsLog.MaxLines + 60, _log.Lines.Count, "new lines still push the oldest out");
            _log.Clear();
            Say(0, 1000);
            Assert.AreEqual(TacSimCommsLog.MaxLines, _log.Lines.Count);

            _log.Clear();
            _log.Append(Local(new string('a', TacSimCommsLog.MaxChars)));
            Fetch(3);
            Say(0, 1);
            StringAssert.Contains("older 3, 29\n", _log.Shown);
        }

        // ---- In the client ----------------------------------------------------------------------------------

        private static ScreenStage Stage()
        {
            var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "main-log"));
            stage.Pass(ScreenStage.SettleMs);
            return stage;
        }

        /// <summary>The wheel goes to the topmost graphic under the mouse that takes it, and up from there. A pane's own is under all it shows.</summary>
        [Test]
        public void TheWheelReachesEveryPaneThatScrolls()
        {
            using var stage = Stage();
            var panes = new Component[] { stage.Hud, stage.Minds, stage.Studio }.SelectMany(root => root.GetComponentsInChildren<ScrollRect>(true)).ToList();
            Assert.Greater(panes.Count, 30);
            CollectionAssert.IsSubsetOf(new[] { "CommsViewport", "LawList", "NotesList", "SimHistoryList", "ReplayRosterViewport", "SailingTextScrollViewport" }, panes.Select(pane => pane.name).ToList());
            CollectionAssert.IsEmpty(panes.Where(pane => pane.GetComponent<Graphic>() is not { raycastTarget: true }).Select(pane => pane.name));
        }

        /// <summary>A pane takes the mouse from what is drawn before it. Next to it, no button may lie under it.</summary>
        [Test]
        public void ThePaneOfTheChatCoversNoButton()
        {
            using var stage = Stage();
            var chat = stage.Hud.Room.Named("CommsDrawer");
            var pane = (RectTransform)chat.Find("CommsViewport");
            foreach (bool search in new[] { false, true })
            {
                if (search) stage.Hud.ToggleCommsSearch();
                var screen = new Vector2(1920f, 1080f);
                var place = stage.Hud.Room.Place(pane, screen);
                foreach (var button in chat.GetComponentsInChildren<Selectable>().Where(one => !one.transform.IsChildOf(pane)))
                {
                    var row = button.transform;
                    while (row.parent != chat) row = row.parent;
                    // A later row is drawn above the pane and gets its clicks first.
                    if (row.GetSiblingIndex() < pane.GetSiblingIndex())
                        Assert.IsFalse(place.Overlaps(stage.Hud.Room.Place((RectTransform)row, screen)), row.name);
                }
            }
        }

        private static void Type(TacSimHudController hud, string line)
        {
            hud.ChatInputForTests.text = line;
            hud.ChatInputForTests.onSubmit.Invoke(line);
        }

        [Test]
        public void WhatThePlayerTypesGoesToTheEnd_AndHelpOpensAtItsCommand()
        {
            using var stage = Stage();
            var hud = stage.Hud;
            var pane = (RectTransform)hud.Room.Named("CommsDrawer").Find("CommsViewport");
            if (pane.rect.height < 1f) pane.sizeDelta = new Vector2(400f, ViewHeight);
            for (int i = 0; i < 60; i++) hud.AppendLogLine($"line {i}");
            hud.CommsLog.Page(-1);
            hud.AppendLogLine("one more");
            Assert.IsTrue(hud.CommsLog.SaysNewBelow);
            Type(hud, "look");
            Assert.IsTrue(hud.CommsLog.AtEnd);
            Type(hud, "help cockpit");
            foreach (string line in Page("cockpit").Split(new[] { '\n' }, 2)) stage.Game.SimulateServerSystemLineForTests(line);
            Assert.IsFalse(hud.CommsLog.AtEnd);
            Assert.IsFalse(hud.CommsLog.SaysNewBelow, "the rest of the page is no news");
        }

        [Test]
        public void ThePageKeysAreForTheChat_WhileItIsSeenAndNoOtherFieldIsWrittenIn()
        {
            using var stage = Stage();
            var hud = stage.Hud;
            Assert.IsTrue(hud.CommsTakesPageKeys);
            TacSimWindowRoom.StepBack(hud.Room.Named("CommsDrawer").gameObject, true);
            Assert.IsFalse(hud.CommsTakesPageKeys, "a window covers it");
            TacSimWindowRoom.StepBack(hud.Room.Named("CommsDrawer").gameObject, false);
            hud.ToggleCommsSearch();
            Assert.IsFalse(hud.CommsTakesPageKeys, "the player writes in another field");
        }
    }
}
