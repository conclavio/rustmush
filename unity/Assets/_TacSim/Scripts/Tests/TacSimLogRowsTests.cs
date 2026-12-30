using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The rows of the log: only those in sight are objects, each is measured once, and what is read does not move.</summary>
    [TestFixture]
    internal sealed class TacSimLogRowsTests
    {
        private GameObject _root;
        private TacSimCommsLog _log;
        private readonly List<string> _measured = new List<string>();

        /// <summary>Ten letters to a line.</summary>
        private float Measure(string words, TacSimFace face, int size, float width)
        {
            _measured.Add(words);
            return TacSimLogRows.LineHeight * words.Split('\n').Sum(line => Math.Max(1, (line.Length + 9) / 10));
        }

        private void Open(float high)
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = new GameObject("Chat", typeof(RectTransform), typeof(Image));
            _root.GetComponent<RectTransform>().sizeDelta = new Vector2(420f, high);
            var pane = TacSimLogRows.AddPane(_root);
            var below = new GameObject("Below", typeof(RectTransform), typeof(Button)).GetComponent<Button>();
            below.transform.SetParent(_root.transform, false);
            TacSimBarParts.Word(below.transform, null, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _log = new TacSimCommsLog(pane, TacSimFonts.Base, below, Measure);
            _measured.Clear();
        }

        [SetUp]
        public void SetUp() => Open(300f);

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private TacSimLogRows Rows => _log.Rows;
        private static TacSimLogLine Local(string words) => TacSimLogLine.OnTheWay(words);

        private void Say(int from, int count)
        {
            for (int i = from; i < from + count; i++) _log.Append(Local($"line {i}"));
        }

        private List<string> InSight => Rows.WordsInSight.Select(text => text.text).ToList();

        private RectTransform Box(string words) => (RectTransform)Rows.WordsInSight.Single(text => text.text == words).transform.parent;

        [Test]
        public void OnlyTheRowsInSightAreObjects_AndTheyAreUsedAgain()
        {
            Say(0, TacSimCommsLog.MaxLines);
            CollectionAssert.Contains(InSight, "line 299");
            Assert.LessOrEqual(InSight.Count, 11, "300 high, 31 for each");
            for (int page = 0; page < 60; page++) _log.Page(-1);
            CollectionAssert.Contains(InSight, "line 0");
            CollectionAssert.DoesNotContain(InSight, "line 299");
            Assert.LessOrEqual(Rows.Objects, 12);
        }

        [Test]
        public void ALineIsMeasuredOnce()
        {
            Say(0, 50);
            Assert.AreEqual(50, _measured.Count);
            for (int page = 0; page < 9; page++) _log.Page(-1);
            _log.Show(ChatLogTab.Local, "line 1");
            Assert.AreEqual(11, _log.Matches);
            _log.Show(ChatLogTab.All, string.Empty);
            Assert.AreEqual(50, _measured.Count(words => words.StartsWith("line", StringComparison.Ordinal)));
        }

        [Test]
        public void EachRowStandsUnderTheLast()
        {
            _log.Append(Local("short"));
            _log.Append(Local("a line that takes three"));
            _log.Append(Local("the last"));
            float Top(string words) => -Box(words).offsetMax.y;
            Assert.AreEqual(TacSimLogRows.Margin, Top("short"), 0.01f);
            Assert.AreEqual(12f + 21f + 10f, Top("a line that takes three"), 0.01f);
            Assert.AreEqual(12f + 21f + 10f + 63f + 10f, Top("the last"), 0.01f);
            Assert.AreEqual(12f + 21f + 10f + 63f + 10f + 21f + 12f, Rows.Height, 0.01f);
        }

        [Test]
        public void WithoutAPaneTheLastRowsAreThere()
        {
            Open(0f);
            Say(0, 100);
            Assert.AreEqual(TacSimLogRows.WithoutAPane, InSight.Count);
            CollectionAssert.Contains(InSight, "line 99");
            CollectionAssert.Contains(InSight, "line 40");
        }

        [Test]
        public void TheTimesGoAndComeOnEveryLine_AndNoLineGetsAnother()
        {
            var at = new DateTimeOffset(2026, 12, 29, 8, 44, 0, TimeSpan.Zero);
            _log.Append(TacSimLogLine.OfServer("tacsim", "old", "old", at.ToUnixTimeMilliseconds()));
            _log.Append(Local("own"));
            var own = _log.Lines.Last().line;
            Assert.Greater(own.AtMs, 0, "the client's own line keeps the time when it came");
            string Time(string words) => Box(words).GetComponentsInChildren<Text>(true).First().text;
            Assert.AreEqual($"{at.ToLocalTime():HH:mm}", Time("old"));
            float narrow = Box("old").Find("Words").GetComponent<RectTransform>().rect.width;
            Assert.AreEqual(TacSimLogRows.WordsWidth, narrow, 0.01f);
            _log.WithTimes = false;
            foreach (string words in new[] { "old", "own" }) Assert.IsFalse(Box(words).GetComponentsInChildren<Text>(true).First().gameObject.activeSelf, words);
            Assert.Greater(Box("old").Find("Words").GetComponent<RectTransform>().rect.width, narrow, "the words get the room");
            _log.WithTimes = true;
            Assert.AreEqual($"{at.ToLocalTime():HH:mm}", Time("old"));
            Assert.AreEqual(own.Clock, Time("own"));
        }

        [Test]
        public void ACommandHasItsOwnLetters_AndNoSignBeforeIt()
        {
            _log.Append(TacSimLogLine.Sent("+market/buy propellant 5 go"));
            _log.Append(Local("an answer"));
            var words = Rows.WordsInSight.Single(text => text.text == "+market/buy propellant 5 go");
            Assert.AreEqual((Color32)TacSimPalette.Cyan, (Color32)words.color);
            Assert.AreEqual(13, words.fontSize);
            if (TacSimFonts.Of(TacSimFace.Code) is { } code) Assert.AreEqual(code, words.font);
            StringAssert.Contains("> +market/buy propellant 5 go", _log.Shown, "the bug report still has it");
            Assert.AreEqual((Color32)TacSimPalette.Text, (Color32)Rows.WordsInSight.Single(text => text.text == "an answer").color);
        }

        [Test]
        public void ALongPageGoesOnWithoutAGapAndWithoutASecondTime()
        {
            _log.Append(Local(string.Join("\n", Enumerable.Repeat("a row of the page", 600))));
            Assert.Greater(Rows.Rows.Count, 2);
            Assert.AreEqual(1, Rows.Rows.Count(row => row.Time.Length > 0));
            for (int i = 1; i < Rows.Rows.Count; i++) Assert.AreEqual(Rows.TopOf(i - 1) + Rows.Rows[i - 1].Height, Rows.TopOf(i), 0.01f);
        }

        // ---- New lines below ----------------------------------------------------------------------------------

        [Test]
        public void TheBarCountsWhatTheTabAndTheSearchLetThrough()
        {
            string Bar() => _root.transform.Find("Below").GetComponentInChildren<Text>(true).text;
            int told = 0;
            _log.OnNewBelow += () => told++;
            Say(0, 50);
            _log.Show(ChatLogTab.Local, "line");
            _log.Page(-1);
            _log.Append(Local("another word"));
            _log.Append(TacSimLogLine.Note(null, "line of the system"));
            Assert.IsFalse(_log.SaysNewBelow);
            Say(50, 1);
            Assert.AreEqual("1 new line below ↓", Bar());
            Say(51, 3);
            Assert.AreEqual("4 new lines below ↓", Bar());
            Assert.AreEqual(1, told, "the pane gets another height once");
            while (!_log.AtEnd) _log.Page(1);
            Assert.AreEqual(0, _log.NewLines);
            Assert.AreEqual(2, told);
        }

        // ---- The ways out -------------------------------------------------------------------------------------

        private static TacSimLogLine Room(string name, params string[] exits) =>
            TacSimLogLine.OfRoom(name, "A room.", "A room.", 0, exits.Select(one => new MushExitRef { Name = one, Aliases = { "north" } }).ToList());

        private List<Button> Exits => _root.GetComponentsInChildren<Button>(true).Where(one => one.name == "LogExit" && one.gameObject.activeInHierarchy).ToList();

        [Test]
        public void OnlyTheRoomWhereThePlayerIsHasButtons()
        {
            var pressed = new List<string>();
            Rows.OnExitPressed += exit => pressed.Add(exit.Name);
            _log.Append(Room("Arrivals", "Registry", "Concourse"));
            CollectionAssert.AreEqual(new[] { "Registry", "Concourse" }, Exits.Select(one => one.GetComponentInChildren<Text>().text));
            Exits[1].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "Concourse" }, pressed);

            _log.Append(Room("Concourse", "Arrivals"));
            CollectionAssert.AreEqual(new[] { "Arrivals" }, Exits.Select(one => one.GetComponentInChildren<Text>().text));
            Assert.IsTrue(InSight.Any(words => words.Contains("Exits: Registry north, Concourse north")), "the others are words");

            _log.Append(Room("A cell"));
            CollectionAssert.IsEmpty(Exits);
        }

        [Test]
        public void InASeatTheWaysOutAreWords_AndWithoutAConnectionTheyAreOff()
        {
            _log.Append(Room("Bridge", "Passage"));
            Assert.IsTrue(Exits.Single().interactable);
            Rows.CanAsk = false;
            Assert.IsFalse(Exits.Single().interactable);
            Rows.CanAsk = true;
            Assert.IsTrue(Exits.Single().interactable);
            _log.InRoom = false;
            CollectionAssert.IsEmpty(Exits);
            Assert.IsTrue(InSight.Single().EndsWith("Exits: Passage north</color>", StringComparison.Ordinal));
            _log.InRoom = true;
            Assert.AreEqual(1, Exits.Count);
        }

        [Test]
        public void ASearchFindsAnExit_AndOneThatHidesTheRoomHidesItsButtons()
        {
            _log.Append(Room("Arrivals", "Registry"));
            Say(0, 1);
            _log.Show(ChatLogTab.All, "registry");
            Assert.AreEqual(1, _log.Matches);
            Assert.AreEqual(1, Exits.Count);
            _log.Show(ChatLogTab.All, "line");
            Assert.AreEqual(1, _log.Matches);
            CollectionAssert.IsEmpty(Exits);
            _log.Show(ChatLogTab.All, string.Empty);
            Assert.AreEqual(1, Exits.Count);
        }

        [Test]
        public void ManyExitsStandBelowOneAnother_InsideTheColumn()
        {
            _log.Append(Room("Concourse", Enumerable.Range(1, 9).Select(i => $"The {i}. Exchange Hall of the Port").ToArray()));
            var row = Rows.Rows.Single();
            Assert.Greater(row.Height, row.WordsHeight + 9f * 26f);
            foreach (var exit in Exits)
            {
                var box = (RectTransform)exit.transform;
                Assert.GreaterOrEqual(box.offsetMin.x, 0f);
                Assert.LessOrEqual(box.offsetMax.x, TacSimLogRows.WordsWidth);
            }
            CollectionAssert.AllItemsAreUnique(Exits.Select(one => (((RectTransform)one.transform).offsetMin.x, ((RectTransform)one.transform).offsetMin.y)));
        }

        [Test]
        public void ALongNameOfAnExitIsCut_AndItsWayIsNot()
        {
            _log.Append(Room("Concourse", new string('W', 80)));
            var words = Exits.Single().GetComponentsInChildren<Text>().Select(text => text.text).ToList();
            StringAssert.EndsWith("…", words[0]);
            Assert.AreEqual("north", words[1]);
            Assert.LessOrEqual(((RectTransform)Exits.Single().transform).offsetMax.x, TacSimLogRows.WordsWidth);
        }

        /// <summary>The room above gets other words when the player goes on, and may not push what they read.</summary>
        [Test]
        public void ARoomThatThePlayerLeftMovesNoTextThatIsRead()
        {
            _log.Append(Room("Arrivals", Enumerable.Range(1, 9).Select(i => $"The {i}. Exchange Hall of the Port").ToArray()));
            Say(0, 60);
            _log.Page(-1);
            string read = InSight.OrderBy(words => words.Length).ThenBy(words => words, StringComparer.Ordinal).First();
            // How far up in the pane it stands.
            float At() => Rows.Height + _log.Place + Box(read).offsetMax.y;
            float before = At(), grew = Rows.RowsHeight;
            _log.Append(Room("Concourse", "Arrivals"));
            Assert.AreNotEqual(grew, Rows.RowsHeight);
            Assert.AreEqual(before, At(), 0.5f);
        }

        // ---- Older lines --------------------------------------------------------------------------------------

        private TacSimLogButtonSeen Older => new TacSimLogButtonSeen(_root.GetComponentsInChildren<Button>(true).Single(one => one.name == "LogOlder"));

        private readonly struct TacSimLogButtonSeen
        {
            internal TacSimLogButtonSeen(Button button)
            {
                Shown = button.gameObject.activeSelf;
                Says = button.GetComponentInChildren<Text>(true).text;
                Live = button.interactable;
            }

            internal readonly bool Shown, Live;
            internal readonly string Says;
        }

        [Test]
        public void TheOlderLinesStandAboveTheFirst_AndTakeTheirRoomWithThem()
        {
            Say(0, 2);
            float without = Rows.Height;
            Assert.IsFalse(Older.Shown);
            Rows.ShowOlder(TacSimOlderLines.More);
            Assert.AreEqual((true, "Older lines", true), (Older.Shown, Older.Says, Older.Live));
            Assert.AreEqual(without + 36f, Rows.Height, 0.01f);
            Rows.ShowOlder(TacSimOlderLines.Loading);
            Assert.AreEqual(("Loading...", false), (Older.Says, Older.Live));
            Rows.ShowOlder(TacSimOlderLines.NoAnswer);
            Assert.AreEqual(("No answer. Try again", true), (Older.Says, Older.Live));
            Rows.ShowOlder(TacSimOlderLines.None);
            Assert.IsFalse(Older.Shown);
            Assert.AreEqual(without, Rows.Height, 0.01f);
        }

        /// <summary>The numbers of a session grow. Where they fall another one ends, and its speech is no more to be had.</summary>
        [Test]
        public void TheOldestSpeechIsThatOfThisSession()
        {
            Assert.IsNull(_log.OldestSeq);
            foreach (ulong seq in new ulong[] { 90, 95, 0, 4, 9 }) _log.Append(Local("said").Numbered(seq));
            Assert.AreEqual(4UL, _log.OldestSeq);
            Assert.IsTrue(_log.HasSeq(9));
            Assert.IsFalse(_log.HasSeq(95));
            Assert.IsFalse(_log.HasSeq(0));
        }
    }
}
