using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The panel at the right edge: where its parts stand, what stays when it is drawn again, its buttons and its field.</summary>
    [TestFixture]
    internal sealed class TacSimSidePanelTests
    {
        private readonly List<string> _sent = new List<string>();
        private GameObject _root;
        private RectTransform _hud;
        private TacSimSidePanels _host;
        private string _whyNot;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Hud", typeof(RectTransform));
            _hud = (RectTransform)_root.transform;
            _hud.sizeDelta = new Vector2(1600f, 900f);
            _host = new TacSimSidePanels();
            _sent.Clear();
            _whyNot = null;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private TacSimSidePanel Panel(string name = "One", Action onClosed = null)
        {
            TacSimSidePanel panel = null;
            var desk = new TacSimKitDesk(_sent.Add, () => _whyNot, () => panel.IsOpen);
            return panel = new TacSimSidePanel(_hud, name, null, _host, desk, onClosed);
        }

        private static void AMoment() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        private static TacSimAct Act(string id, string label = null, string names = null, string reason = null, string price = null) => new TacSimAct
        {
            Id = id, Label = label ?? id, Names = names, Reason = reason, Price = price, Command = reason == null ? $"do {id}" : null,
        };

        private static TacSimPanelPage Page(string key = "a", Action<TacSimPanelColumn> body = null, Action<TacSimPanelColumn> acts = null, Action<TacSimPanelColumn> foot = null) => new TacSimPanelPage
        {
            Key = key, Head = new TacSimPanelHead { Kicker = "Talk", Title = "Rosalind", Line = "A factor" }, Body = body, Acts = acts, Foot = foot,
        };

        private static Action<TacSimPanelColumn> Rows(int count, string words = "a row", Func<int, TacSimAct> act = null) => column =>
        {
            for (int i = 0; i < count; i++)
                if (act == null) column.Words($"{words} {i}");
                else column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, act(i));
        };

        /// <summary>How far down the upper edge of the button of this act stands in the panel.</summary>
        private static float TopOf(TacSimSidePanel panel, string label)
        {
            var pane = new[] { panel.Body, panel.ActsPane, panel.FootPane }.First(one => one.Column.Labeled().Any(act => act.Label == label));
            var root = (RectTransform)panel.ButtonOf(label).transform.parent;
            return pane.Top - pane.Down - ((RectTransform)root.parent.parent).anchoredPosition.y - root.anchoredPosition.y;
        }

        private static RectTransform Under(Transform on, params string[] names) => (RectTransform)names.Aggregate(on, (at, name) => at.Find(name));
        private static RectTransform Part(TacSimSidePanel panel, params string[] names) => Under(panel.Root, names);

        private static float LeftOf(TacSimSidePanel panel, string label) => ((RectTransform)panel.ButtonOf(label).transform.parent).anchoredPosition.x;

        private static string Says(Button button) => button.GetComponentInChildren<Text>(true).text;

        // ---- The parts ----------------------------------------------------------------------------------------

        [Test]
        public void ThePartsFillThePanel_AndTheHeadGrowsWithItsTitle()
        {
            var panel = Panel();
            var page = Page(body: Rows(2), acts: Rows(1, act: i => Act("buy")), foot: Rows(1, act: i => Act("ask")));
            page.Field = new TacSimKitFieldLook { Hint = "Ask something" };
            panel.Show(() => page);
            Assert.AreEqual(900f - 124f - 20f, panel.Height);
            Assert.AreEqual(113f, panel.Body.Top, "kicker, title and a line, with the hairline");
            Assert.AreEqual(panel.Body.Top + panel.Body.Room, panel.ActsPane.Top);
            Assert.AreEqual(panel.ActsPane.Top + panel.ActsPane.Room, panel.FootPane.Top);
            Assert.AreEqual(panel.Height, panel.FootPane.Top + panel.FootPane.Room + 42f + 16f, "the field, and 16 under it");

            page.Head.Title = string.Join(" ", Enumerable.Repeat("Refit the Dray", 6));
            page.Head.Ticks = (3, 8, false);
            panel.Redraw();
            Assert.AreEqual(113f + 30f + 4f + 8f + 2f * 3f, panel.Body.Top, "a quest has more air between the rows of its head");
            Assert.AreEqual(page.Head.Title, panel.TitleText.text, "it wraps, and nothing of it is cut");
            Assert.AreEqual(panel.Height, panel.FootPane.Top + panel.FootPane.Room + 42f + 16f);

            // The board of a quest that was opened from the Journal: the button, kicker, ticks, title and line, 10 apart.
            page.Head.Title = "Refit";
            page.Head.BackTo = "Journal";
            panel.Redraw();
            Assert.AreEqual(13f + 30f + 10f + 15f + 10f + 4f + 10f + 30f + 10f + 18f + 12f + 1f, panel.Body.Top);
            float Top(string name) => -Part(panel, name).offsetMax.y;
            Assert.AreEqual((13f, 13f + 30f + 10f + 15f + 10f), (Top("PanelBack"), Top("Tick")));
        }

        [Test]
        public void TheBodyOfATalkKeepsItsRoom_AndTheActsScroll()
        {
            var panel = Panel();
            panel.Show(() => Page(body: Rows(1), acts: Rows(20, act: i => Act($"act {i}")), foot: Rows(1, act: i => Act("ask"))));
            Assert.AreEqual(TacSimSidePanel.LeastBody, panel.Body.Room);
            Assert.Less(panel.ActsPane.Room, panel.ActsPane.Height);
            Assert.AreEqual(0f, panel.ActsPane.Down, "the first of them is in sight");
            Assert.AreEqual(panel.FootPane.Height, panel.FootPane.Room);

            panel.Show(() => Page("b", Rows(1), Rows(20, act: i => Act($"act {i}")), Rows(30, act: i => Act($"foot {i}"))));
            Assert.Greater(panel.Body.Room, 0f, "also a foot without end leaves something of the body");
            Assert.Less(panel.FootPane.Room, panel.FootPane.Height);
        }

        [Test]
        public void ATalkStandsAtItsFoot_AndStaysThereWhileTheReaderIsThere()
        {
            var panel = Panel();
            int lines = 1;
            var page = Page(body: column => Rows(lines)(column));
            page.HangsFromFoot = true;
            panel.Show(() => page);
            var hung = Part(panel, "PanelBody", "Content", "Hung");
            Assert.AreEqual(panel.Body.Height - panel.Body.Room, hung.anchoredPosition.y, "short words stand at the lower end");
            lines = 60;
            panel.Redraw();
            Assert.IsTrue(panel.Body.IsAtEnd);
            float end = panel.Body.Down;
            Assert.Greater(end, 0f);
            lines = 61;
            panel.Redraw();
            Assert.IsTrue(panel.Body.IsAtEnd, "a new line comes into sight");
            Assert.Greater(panel.Body.Down, end);

            ((RectTransform)hung.parent).anchoredPosition = new Vector2(0f, 100f);
            lines = 62;
            panel.Redraw();
            Assert.AreEqual(100f, panel.Body.Down, "who reads further up is left there");
            panel.ToEnd();
            Assert.IsTrue(panel.Body.IsAtEnd);
        }

        [Test]
        public void TheScrollStaysWithTheKey()
        {
            var panel = Panel();
            string key = "a";
            panel.Show(() => Page(key, Rows(60)));
            var content = Part(panel, "PanelBody", "Content");
            content.anchoredPosition = new Vector2(0f, 200f);
            panel.Redraw();
            Assert.AreEqual(200f, panel.Body.Down);
            panel.Close();
            panel.Show(() => Page(key, Rows(60)));
            Assert.AreEqual(200f, panel.Body.Down, "also over a visit to another page");
            key = "b";
            panel.Redraw();
            Assert.AreEqual(0f, panel.Body.Down);
        }

        // ---- The buttons --------------------------------------------------------------------------------------

        [TestCase(true)]
        [TestCase(false)]
        public void AButtonThatWaitsStaysUnderThePointer_AndItsLineStandsOverIt(bool inFoot)
        {
            var panel = Panel();
            Action<TacSimPanelColumn> acts = column =>
            {
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("first"));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("buy", names: "buys 5 t reaction mass"), Act("sell"));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("off", reason: "There is no bay."));
            };
            panel.Show(() => inFoot ? Page(foot: acts) : Page(acts: acts, foot: Rows(1, act: i => Act("ask"))));
            AMoment();
            var before = new[] { "first", "buy", "sell", "off" }.Select(label => TopOf(panel, label)).ToArray();
            Assert.IsTrue(panel.Press("buy"));
            Assert.AreEqual("Confirm", Says(panel.ButtonOf("buy")));
            StringAssert.Contains("Press again to send: buys 5 t reaction mass", panel.Words);
            Assert.AreEqual(before[0] - 23f, TopOf(panel, "first"), "the row over it makes room for the line");
            CollectionAssert.AreEqual(before.Skip(1), new[] { "buy", "sell", "off" }.Select(label => TopOf(panel, label)));

            // The row over it has come nearer, and another act can lie under the mouse.
            Assert.IsTrue(panel.Press("sell"));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(panel.Press("buy"));
            CollectionAssert.AreEqual(new[] { "do buy" }, _sent);
            CollectionAssert.AreEqual(before, new[] { "first", "buy", "sell", "off" }.Select(label => TopOf(panel, label)));
        }

        [Test]
        public void InTheBodyTheLineStandsUnderItsButton()
        {
            var panel = Panel();
            panel.Show(() => Page(body: Rows(2, act: i => Act($"act {i}", names: "does it"))));
            AMoment();
            float first = TopOf(panel, "act 0"), second = TopOf(panel, "act 1");
            panel.Press("act 0");
            Assert.AreEqual(first, TopOf(panel, "act 0"));
            Assert.AreEqual(second + 23f, TopOf(panel, "act 1"));
        }

        [Test]
        public void ARowThatWaitsIsWholeInSight()
        {
            var panel = Panel();
            panel.Show(() => Page(acts: Rows(20, act: i => Act($"act {i}", names: "does it"))));
            AMoment();
            var content = Part(panel, "PanelActs", "Content");
            // The upper edge of the fifth is just at the upper edge of the pane.
            content.anchoredPosition = new Vector2(0f, TopOf(panel, "act 4") - panel.ActsPane.Top);
            panel.Press("act 4");
            var line = panel.ActsPane.Column.Armed.Value;
            Assert.LessOrEqual(panel.ActsPane.Down, line.Top);
            float down = panel.ActsPane.Down - 60f;
            content.anchoredPosition = new Vector2(0f, down);
            panel.Redraw();
            Assert.AreEqual(down, panel.ActsPane.Down, "once: the player can scroll on");
        }

        [Test]
        public void InScrolledActsTheButtonStaysUnderThePointerToo()
        {
            var panel = Panel();
            panel.Show(() => Page(acts: Rows(20, act: i => Act($"act {i}", names: "does it"))));
            AMoment();
            Part(panel, "PanelActs", "Content").anchoredPosition = new Vector2(0f, 100f);
            float before = TopOf(panel, "act 7"), under = TopOf(panel, "act 9"), over = TopOf(panel, "act 5");
            panel.Press("act 7");
            Assert.AreEqual((before, under, over - 23f), (TopOf(panel, "act 7"), TopOf(panel, "act 9"), TopOf(panel, "act 5")));
        }

        [Test]
        public void ActsThatComeAfterTheTalkOpenedLeaveTheFirstOneInSight()
        {
            var panel = Panel();
            int rows = 1;
            panel.Show(() => Page(body: Rows(1), acts: column => Rows(rows, act: i => Act($"act {i}", names: "does it"))(column), foot: Rows(1, act: i => Act("ask"))));
            foreach (int now in new[] { 14, 0, 14 })
            {
                rows = now;
                panel.Redraw();
                if (now == 0) continue;
                Assert.Greater(panel.ActsPane.Height, panel.ActsPane.Room);
                Assert.AreEqual(0f, panel.ActsPane.Down);
            }

            // The line of an act still comes in over it, and goes, without moving it.
            AMoment();
            float before = TopOf(panel, "act 2");
            panel.Press("act 2");
            Assert.AreEqual((23f, before), (panel.ActsPane.Down, TopOf(panel, "act 2")));
            panel.Desk.Disarm();
            panel.Redraw();
            Assert.AreEqual((0f, before), (panel.ActsPane.Down, TopOf(panel, "act 2")));
        }

        [Test]
        public void AnActThatMovesSidewaysStopsThePressToo()
        {
            var panel = Panel();
            bool isOffer = true;
            string price = "200 cr";
            panel.Show(() => Page(foot: column =>
            {
                column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Primary, isOffer ? Act("accept") : null, Act("decline"), Act("later"));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, isOffer ? Act("yes") : null, Act("no"));
                column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Wide, Act("track"), Act("buy", price: price));
            }));
            AMoment();
            float decline = LeftOf(panel, "decline"), top = TopOf(panel, "decline"), buy = LeftOf(panel, "buy");
            // CI gives each letter 8 units, and a price that is one letter longer covers no other act.
            price = "1200 cr";
            panel.Redraw();
            Assert.AreEqual(buy - 8f, LeftOf(panel, "buy"));
            Assert.IsFalse(panel.Desk.IsHeld);

            panel.Press("accept");
            isOffer = false;
            panel.Redraw();
            Assert.AreEqual((TacSimPanelColumn.Side, top), (LeftOf(panel, "decline"), TopOf(panel, "decline")));
            Assert.Less(LeftOf(panel, "decline"), decline);
            panel.Press("decline");
            panel.Press("no");
            CollectionAssert.AreEqual(new[] { "do accept" }, _sent, "it lies where the other one was");
            AMoment();
            panel.Press("decline");
            CollectionAssert.AreEqual(new[] { "do accept", "do decline" }, _sent);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnActThatGetsTheWholeWidthStopsThePressToo(bool firstGoes)
        {
            var panel = Panel();
            bool both = true;
            panel.Show(() => Page(foot: column => column.Acts(TacSimActRow.Even, TacSimKitButton.Primary, both || !firstGoes ? Act("yes") : null, both || firstGoes ? Act("no") : null)));
            AMoment();
            both = false;
            panel.Redraw();
            Assert.IsTrue(panel.Desk.IsHeld);
        }

        [Test]
        public void TheMarkOfAQuestThatIsNotDoneIsGray()
        {
            var panel = Panel();
            var page = Page();
            page.Head.Accent = TacSimPanelAccent.Amber;
            Color Mark()
            {
                panel.Redraw();
                return panel.Root.GetComponentsInChildren<Text>().First(text => text.text == "?" || text.text == "!").color;
            }
            page.Head.Mark = TacSimMark.InHand;
            panel.Show(() => page);
            Assert.AreEqual(TacSimPalette.TextMuted, Mark(), "as over the person");
            page.Head.Accent = TacSimPanelAccent.Green;
            page.Head.Mark = TacSimMark.TurnIn;
            Assert.AreEqual(TacSimPanelHeadView.ColorsOf(TacSimPanelAccent.Green).Kicker, Mark());
        }

        [Test]
        public void AfterAnotherPageASecondClickGoesToNothing()
        {
            var panel = Panel();
            string key = "a";
            panel.Show(() => Page(key, foot: Rows(1, act: i => Act($"{key}:yes", "Yes"))));
            AMoment();
            panel.Press("Yes");
            key = "b";
            panel.Redraw();
            Assert.IsTrue(panel.Press("Yes"));
            CollectionAssert.AreEqual(new[] { "do a:yes" }, _sent);
            AMoment();
            panel.Press("Yes");
            CollectionAssert.AreEqual(new[] { "do a:yes", "do b:yes" }, _sent);
        }

        [Test]
        public void ARowThatComesStopsThePressForAMoment()
        {
            var panel = Panel();
            int rows = 1;
            panel.Show(() => Page(foot: column => Rows(rows, act: i => Act($"act {i}"))(column)));
            AMoment();
            panel.Redraw();
            Assert.IsFalse(panel.Desk.IsHeld, "nothing has moved");
            var button = panel.ButtonOf("act 0");
            rows = 2;
            panel.Redraw();
            Assert.IsTrue(panel.Desk.IsHeld);
            Assert.AreSame(button, panel.ButtonOf("act 0"), "it keeps its object, for whoever holds the mouse on it");
        }

        [Test]
        public void AnotherKeyAndTheEndDropTheFirstPress()
        {
            var panel = Panel();
            string key = "a";
            panel.Show(() => Page(key, foot: Rows(1, act: i => Act("buy", names: "buys it"))));
            AMoment();
            panel.Press("buy");
            key = "b";
            panel.Redraw();
            Assert.AreEqual("buy", Says(panel.ButtonOf("buy")));
            AMoment();
            panel.Press("buy");
            panel.Close();
            panel.Show(() => Page(key, foot: Rows(1, act: i => Act("buy", names: "buys it"))));
            Assert.AreEqual("buy", Says(panel.ButtonOf("buy")));
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void NamesThatDoNotFitStandUnderEachOther()
        {
            var panel = Panel();
            const string first = "Open shop: Ice and fuel at the second counter", second = "Open shop: Ship's stores";
            panel.Show(() => Page(body: column =>
            {
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("a", "Ground chart"), Act("b", "Open desk"), new TacSimAct { Label = "Not for you", Command = "x", Offered = false });
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("c", first), Act("d", second));
                column.Acts(TacSimActRow.FirstWide, TacSimKitButton.Primary, Act("e", "Accept quest"), Act("f", "Not now"), Act("g", "Decline", names: "declines it"));
            }));
            float Wide(string label) => ((RectTransform)panel.ButtonOf(label).transform).sizeDelta.x;
            Assert.AreEqual((235f, 235f), (Wide("Ground chart"), Wide("Open desk")));
            Assert.AreEqual(TopOf(panel, "Ground chart"), TopOf(panel, "Open desk"));
            Assert.IsNull(panel.ButtonOf("Not for you"));
            Assert.AreEqual((478f, 478f), (Wide(first), Wide(second)));
            Assert.AreEqual(first, Says(panel.ButtonOf(first)));
            Assert.AreEqual(44f, TopOf(panel, second) - TopOf(panel, first));
            Assert.AreEqual(478f, Wide("Accept quest") + Wide("Not now") + Wide("Decline") + 16f);
            float decline = Wide("Decline");
            AMoment();
            panel.Press("Decline");
            Assert.AreEqual(decline, Wide("Decline"), "it is as wide while it waits");
        }

        [Test]
        public void AButtonIsFoundByItsWholeLabel()
        {
            var panel = Panel();
            const string label = "Sell 30 t metal concentrate from the hold of the Drift Barge 31 at Ice and fuel";
            panel.Show(() => Page(body: Rows(1, act: i => Act("sell", label, price: "8,400 cr")), foot: column =>
            {
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("later", "Ask later"));
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, Act("ask", "Ask", reason: "Nobody is here."));
            }));
            StringAssert.EndsWith("…", Says(panel.ButtonOf("at Ice and fuel")));
            StringAssert.Contains($"{label} 8,400 cr", panel.Words);
            Assert.AreEqual("Ask", Says(panel.ButtonOf("ask")), "the whole label goes before one that has these words");
            Assert.IsFalse(panel.Press("Ask"), "it is off");
            Assert.IsFalse(panel.Press("Dance"));
            StringAssert.Contains("Nobody is here.", panel.Words);
            Assert.IsTrue(panel.Press("Close"));
            Assert.IsFalse(panel.IsOpen);
        }

        // ---- The connection -----------------------------------------------------------------------------------

        [Test]
        public void WhyNothingGoesIsSaidOnce()
        {
            var panel = Panel();
            var page = Page(body: Rows(1, act: i => Act("in the body")), acts: Rows(2, act: i => Act($"act {i}")), foot: Rows(1, act: i => Act("ask")));
            page.Field = new TacSimKitFieldLook { Hint = "Ask something" };
            panel.Show(() => page);
            float ask = TopOf(panel, "ask");
            void Lose(string why)
            {
                _whyNot = why;
                panel.Desk.Tick();
            }
            int Said() => panel.Words.Split('\n').Count(line => line == "Reconnecting.");
            Lose("Reconnecting.");
            Assert.AreEqual(1, Said());
            Assert.IsFalse(panel.Press("ask"));
            Assert.AreEqual(ask, TopOf(panel, "ask"), "no button moves for it");
            Lose(null);
            Assert.AreEqual(0, Said());
            Assert.IsTrue(panel.Press("ask"));

            foreach (var one in new[] { Page("body", body: page.Body), Page("acts", acts: page.Acts), new TacSimPanelPage { Key = "field", Field = page.Field } })
            {
                panel.Show(() => one);
                Lose("Reconnecting.");
                Assert.AreEqual(1, Said(), one.Key);
                Lose(null);
            }
            panel.Show(() => Page("read", Rows(3), foot: column => column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, new TacSimAct { Label = "Show route", Local = () => { } })));
            Lose("Reconnecting.");
            Assert.AreEqual(0, Said(), "nothing here sends anything");
        }

        // ---- One at a time ------------------------------------------------------------------------------------

        [Test]
        public void OnePanelStandsAtATime()
        {
            var closed = new List<string>();
            TacSimSidePanel one = null, other = null;
            one = Panel("One", () =>
            {
                closed.Add("one");
                // It wants to go back, but the player opened something else.
                one.Show(() => Page());
            });
            other = Panel("Other", () => closed.Add("other"));
            other.Show(() => Page());
            Assert.AreSame(other, _host.Shown);
            one.Show(() => Page());
            Assert.AreSame(one, _host.Shown);
            CollectionAssert.AreEqual(new[] { "other" }, closed);
            Assert.IsNull(other.Page);
            Assert.IsFalse(other.IsOpen);
            one.OnClosed = () => closed.Add("one");
            one.Close();
            Assert.IsNull(_host.Shown);
            one.Close();
            CollectionAssert.AreEqual(new[] { "other", "one" }, closed);
        }

        [Test]
        public void APageThatIsGoneClosesThePanel_AndOneThatDrawsAgainDoesNotGoOnForEver()
        {
            var panel = Panel();
            int asked = 0;
            bool isThere = true;
            panel.Show(() =>
            {
                asked++;
                panel.Redraw();
                return isThere ? Page() : null;
            });
            Assert.AreEqual(2, asked);
            isThere = false;
            panel.Redraw();
            Assert.IsFalse(panel.IsOpen);
            panel.Redraw();
            Assert.IsFalse(panel.IsOpen);
        }

        [Test]
        public void TheOpenPageHearsWhatHappens()
        {
            var panel = Panel();
            var heard = new List<string>();
            var page = Page();
            page.Feeds = TacSimPanelFeeds.Charter | TacSimPanelFeeds.Board;
            page.Hear = line => heard.Add(line.Markup);
            page.Sent = heard.Add;
            panel.Show(() => page);
            var line = TacSimLogLine.Note("Bug report", "it works");
            _host.Hear(line);
            _host.Sent("say hi");
            CollectionAssert.AreEqual(new[] { line.Markup, "say hi" }, heard);
            Assert.AreEqual((true, false), (_host.Wants(TacSimPanelFeeds.Charter), _host.Wants(TacSimPanelFeeds.Rigs)));
            _host.LeaveRoom(null);
            Assert.IsTrue(panel.IsOpen);
            page.EndsWithRoom = true;
            string room = "b";
            _host.RoomOfBody = () => room;
            panel.Show(() => page);
            _host.LeaveRoom("b");
            Assert.IsTrue(panel.IsOpen, "it was opened in this room");
            _host.LeaveRoom("c");
            Assert.IsFalse(panel.IsOpen);
            room = null;
            panel.Show(() => page);
            _host.LeaveRoom(null);
            Assert.IsFalse(panel.IsOpen, "nobody knows the room");
            _host.Hear(line);
            _host.Sent("say hi");
            Assert.AreEqual(2, heard.Count);
            Assert.IsFalse(_host.Wants(TacSimPanelFeeds.Charter));
        }

        // ---- The field ----------------------------------------------------------------------------------------

        /// <summary>Esc in a field that was empty when the player came, before the client hears the key.</summary>
        internal static void Escapes(InputField field)
        {
            string words = field.text;
            field.DeactivateInputField();
            field.SetTextWithoutNotify(string.Empty);
            field.ActivateInputField();
            field.SetTextWithoutNotify(words);
            TacSimTerminalTabsTests.InAFrame(string.Empty, () => field.OnUpdateSelected(new UnityEngine.EventSystems.BaseEventData(null)));
        }

        private static void HoldEnter(bool isDown)
        {
            if (!(typeof(UnityEngine.Input).GetField("Held")?.GetValue(null) is ICollection<KeyCode> held))
            {
                Assert.Ignore("Unity's keys cannot be set. The CI project runs this test.");
                return;
            }
            held.Clear();
            if (isDown) held.Add(KeyCode.Return);
        }

        [Test]
        public void EscKeepsTheWordsOfTheField()
        {
            var panel = Panel();
            string draft = string.Empty;
            var page = Page();
            page.Field = new TacSimKitFieldLook { Hint = "Ask something", OnEdit = words => draft = words };
            panel.Show(() =>
            {
                page.Field.Words = draft;
                return page;
            });
            Assert.IsFalse(panel.Field.Input.isFocused, "the letter of the key that opened it would be written");
            Assert.IsTrue(_host.TakesEnter());
            panel.Field.Input.text = "half a sentence";
            _host.Follow(onFoot: true);
            Escapes(panel.Field.Input);
            Assert.AreEqual(("half a sentence", "half a sentence"), (draft, panel.Field.Input.text));
            Assert.IsFalse(panel.Field.Input.isFocused, "the next Esc is for the panel");
            panel.Redraw();
            StringAssert.Contains("half a sentence", panel.Words);
        }

        [Test]
        public void EnterSendsOnce_AndNotWithoutWordsOrAConnection()
        {
            var panel = Panel();
            var said = new List<string>();
            var page = Page();
            page.Field = new TacSimKitFieldLook { OnEnter = said.Add, KeepsKeys = true };
            panel.Show(() => page);
            AMoment();
            void Enter(string words = null)
            {
                if (words != null) panel.Field.Input.text = words;
                panel.Field.Input.DeactivateInputField();
                panel.Field.Input.onSubmit.Invoke(panel.Field.Input.text);
            }
            Enter("  ");
            CollectionAssert.IsEmpty(said);
            Enter(" what of the ice? ");
            CollectionAssert.AreEqual(new[] { "what of the ice?" }, said);
            Assert.AreEqual((string.Empty, true), (panel.Field.Input.text, panel.Field.Input.isFocused), "ready for the next line");

            _whyNot = "Reconnecting.";
            panel.Desk.Tick();
            Enter("and the fuel?");
            Assert.AreEqual((1, "and the fuel?"), (said.Count, panel.Field.Input.text));
            _whyNot = null;
            panel.Desk.Tick();
            Enter();
            Assert.AreEqual(1, said.Count, "the key is still held down");
            Time.unscaledTime += TacSimKitField.RepeatSeconds + 0.1f;
            Enter();
            Assert.AreEqual(2, said.Count);

            // The words of a name stay, and the owner says what stands there.
            page.Field.Words = "Drift Barge 31";
            page.Field.KeepsKeys = false;
            panel.Redraw();
            Time.unscaledTime += TacSimKitField.RepeatSeconds + 0.1f;
            Enter();
            Enter();
            Enter();
            Assert.AreEqual((3, "Drift Barge 31", false), (said.Count, panel.Field.Input.text, panel.Field.Input.isFocused));
            page.Field.Words = null;
            page.Key = "other";
            panel.Redraw();
            Assert.AreEqual(string.Empty, panel.Field.Input.text);
        }

        [Test]
        public void EnterCountsAgainAsSoonAsTheKeyWasUp()
        {
            var panel = Panel();
            int pressed = 0;
            var page = Page();
            page.Field = new TacSimKitFieldLook { Words = "Drift Barge 31", OnEnter = _ => pressed++ };
            panel.Show(() => page);
            AMoment();
            void Enter(bool isHeld = false)
            {
                // The key goes down, stays down for three frames, and comes again in each of them when it is held.
                HoldEnter(true);
                for (int i = 0; i < 3; i++)
                {
                    if (i == 0 || isHeld) panel.Field.Input.onSubmit.Invoke(string.Empty);
                    _host.Follow(onFoot: true);
                    Time.unscaledTime += 0.05f;
                }
                HoldEnter(false);
                _host.Follow(onFoot: true);
            }
            try
            {
                for (int i = 0; i < 4; i++) Enter();
                Assert.AreEqual(4, pressed, "0.15 s apart");
                Enter(isHeld: true);
                Assert.AreEqual(5, pressed);
            }
            finally
            {
                HoldEnter(false);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WhatWasMeantForOnePageIsNotSentFromTheNext(bool byKey)
        {
            var panel = Panel();
            var said = new List<string>();
            string key = "q1";
            var drafts = new Dictionary<string, string> { ["q1"] = "for one", ["q2"] = "draft of two" };
            panel.Show(() =>
            {
                string at = key;
                var page = Page(at);
                page.Field = new TacSimKitFieldLook
                {
                    Submit = "Send", KeepsKeys = true, Words = drafts[at], OnEdit = words => drafts[at] = words,
                    OnEnter = words =>
                    {
                        said.Add($"{at}:{words}");
                        key = "q2";
                        panel.Redraw();
                    },
                };
                return page;
            });
            void Send()
            {
                if (byKey) panel.Field.Input.DeactivateInputField();
                if (byKey) panel.Field.Input.onSubmit.Invoke(string.Empty);
                else Part(panel, "PanelField", "PanelField_Box", "PanelField_Enter").GetComponent<Button>().onClick.Invoke();
            }
            AMoment();
            if (byKey) HoldEnter(true);
            try
            {
                Send();
                // Enter stays down for longer than the pause.
                for (int i = 0; i < (byKey ? 9 : 4); i++)
                {
                    _host.Follow(onFoot: true);
                    Time.unscaledTime += 0.1f;
                    Send();
                }
            }
            finally
            {
                HoldEnter(false);
            }
            CollectionAssert.AreEqual(new[] { "q1:for one" }, said);
            Assert.AreEqual(("draft of two", "draft of two"), (drafts["q2"], panel.Field.Input.text));
            if (byKey) Assert.IsTrue(panel.Field.Input.isFocused);

            _host.Follow(onFoot: true);
            AMoment();
            Send();
            CollectionAssert.AreEqual(new[] { "q1:for one", "q2:draft of two" }, said);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EnterTwiceInARowAnswersOneQuestion(bool inBody)
        {
            var panel = Panel();
            var said = new List<string>();
            int at = 1;
            var own = new TacSimKitField(panel.Root, "Answer", null, () => null);
            TacSimKitFieldLook Look(int of) => new TacSimKitFieldLook
            {
                Words = $"draft {of}", KeepsKeys = true, OnEnter = words =>
                {
                    said.Add(words);
                    at++;
                    panel.Redraw();
                },
            };
            panel.Show(() =>
            {
                int of = at;
                var page = Page($"q{of}", inBody ? column => column.Put(own.Root, own.LayOut(Look(of), column.Width)) : (Action<TacSimPanelColumn>)null);
                if (!inBody) page.Field = Look(of);
                return page;
            });
            AMoment();
            var field = inBody ? own : panel.Field;
            for (int i = 0; i < 2; i++)
            {
                field.Input.onSubmit.Invoke(string.Empty);
                // The key is up again by the next frame.
                _host.Follow(onFoot: true);
                Time.unscaledTime += 0.2f;
            }
            CollectionAssert.AreEqual(new[] { "draft 1" }, said);
            Assert.AreEqual("draft 2", field.Input.text);
        }

        [Test]
        public void AClickOnTheCapWaitsWhenRowsMoved_AndEnterDoesNot()
        {
            var panel = Panel();
            var said = new List<string>();
            int rows = 1;
            var field = new TacSimKitField(panel.Root, "Answer", null, () => null);
            var look = new TacSimKitFieldLook { Submit = "Send", OnEnter = said.Add };
            panel.Show(() => Page(body: column =>
            {
                Rows(rows, act: i => Act($"act {i}"))(column);
                column.Put(field.Root, field.LayOut(look, column.Width));
            }));
            AMoment();
            field.Input.text = "yes";
            rows = 2;
            panel.Redraw();
            var cap = (RectTransform)Under(field.Root, "Answer_Box", "Answer_Enter");
            cap.GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual((0, "yes"), (said.Count, field.Input.text));
            field.Input.onSubmit.Invoke("yes");
            CollectionAssert.AreEqual(new[] { "yes" }, said);
        }

        [Test]
        public void ARefusalStandsUnderTheField_AndTheWordsStay()
        {
            var parent = new GameObject("Field", typeof(RectTransform));
            parent.transform.SetParent(_hud, false);
            int rolled = 0;
            var field = new TacSimKitField(parent.transform, "ShipName", null, () => _whyNot);
            var look = new TacSimKitFieldLook
            {
                Caption = "Ship name", IsName = true, Words = "Drift Barge 31", Under = "No other ship may have it.", Most = 32, Beside = new TacSimAct { Label = "Roll a name", Local = () => rolled++ },
            };
            Assert.AreEqual(15f + 6f + 44f + 6f + 17f, field.LayOut(look, 478f));
            Assert.AreEqual(("No other ship may have it.", 32), (field.Line, field.Input.characterLimit));
            look.Refused = string.Join(" ", Enumerable.Repeat("This name is taken.", 6));
            Assert.AreEqual(15f + 6f + 44f + 6f + 51f, field.LayOut(look, 478f));
            Assert.AreEqual((look.Refused, "Drift Barge 31"), (field.Line, field.Input.text));
            look.Refused = null;
            look.Beside = new TacSimAct { Label = "Send", Reason = "Write an answer first." };
            field.LayOut(look, 478f);
            Assert.AreEqual("Write an answer first.", field.Line);
            look.Beside = new TacSimAct { Label = "Roll a name", Local = () => rolled++ };
            field.LayOut(look, 478f);
            field.BesideButton.Button.onClick.Invoke();
            Assert.AreEqual(1, rolled);
            _whyNot = "Reconnecting.";
            field.LayOut(look, 478f);
            Assert.AreEqual("Reconnecting.", field.Line);
            field.SaysWhy = false;
            field.LayOut(look, 478f);
            Assert.AreEqual("No other ship may have it.", field.Line);
        }

        [Test]
        public void AFieldInTheBodyGetsTheKeysToo_AndAPartThatIsNotPutIsOff()
        {
            var panel = Panel();
            var field = new TacSimKitField(panel.Root, "ShipName", null, () => null);
            bool put = true;
            panel.Show(() => Page(body: column =>
            {
                column.Words("before");
                if (put) column.Put(field.Root, field.LayOut(new TacSimKitFieldLook { Caption = "Ship name", IsName = true }, column.Width));
                column.Words("after");
            }));
            Assert.IsTrue(_host.TakesEnter());
            Assert.IsTrue(field.Input.isFocused);
            field.Leave();
            Assert.IsFalse(field.Input.isFocused);
            StringAssert.Contains("before\nSHIP NAME\n", panel.Words);
            float height = panel.Body.Height;
            put = false;
            panel.Redraw();
            Assert.IsFalse(field.Root.gameObject.activeSelf);
            Assert.AreEqual(height - (15f + 6f + 44f) - 10f, panel.Body.Height);
            Assert.IsFalse(_host.TakesEnter());
        }

        [Test]
        public void AnotherCharacterFindsNothing()
        {
            var panel = Panel();
            var page = Page(body: Rows(60), foot: Rows(1, act: i => Act("buy", names: "buys it")));
            page.Field = new TacSimKitFieldLook();
            panel.Show(() => page);
            panel.Field.Input.text = "a secret";
            (Part(panel, "PanelBody", "Content")).anchoredPosition = new Vector2(0f, 200f);
            AMoment();
            panel.Press("buy");
            panel.Press("buy");
            _host.Reset();
            Assert.AreEqual((false, string.Empty, string.Empty), (panel.IsOpen, panel.Words, panel.WordsText.text));
            panel.Show(() => page);
            Assert.AreEqual((string.Empty, 0f, true), (panel.Field.Input.text, panel.Body.Down, panel.ButtonOf("buy").interactable));
        }

        // ---- The blocks ---------------------------------------------------------------------------------------

        [Test]
        public void EverythingThatStandsThereIsInTheWords()
        {
            var panel = Panel();
            panel.Show(() => new TacSimPanelPage
            {
                Key = "a",
                Head = new TacSimPanelHead { Kicker = "In hand", Title = "A title", Line = "From X", BackTo = "Journal", Next = "Quest 1 of 2", Tabs = new[] { ("In progress", 3) } },
                Body = column =>
                {
                    column.Band(TacSimPanelTone.Done, "Well done.");
                    column.Words("<b>Bold</b> words", isMarkup: true);
                    column.Words("a < b", lead: "Reward");
                    column.Words("What of it?", TacSimPanelInk.Asked);
                    column.Label("Still to pay");
                    column.Amounts(new (string, string, bool, Color?)[] { ("Fuel", "200 cr", true, null) });
                    column.Quest(new TacSimPanelQuest { Title = "Refit", Line = "Step 2", Ready = "0 of 1", Open = new TacSimAct { Label = "Open quest", Local = () => { } }, Next = Act("n", "Clear the hold") });
                    column.Line("It is refused.", TacSimKitLine.Tone.Refused);
                },
            });
            Assert.AreEqual("Journal\nIn hand\nQuest 1 of 2\nA title\nFrom X\nIn progress 3\nWell done.\nBold words\nReward a < b\n> What of it?\nSTILL TO PAY\nFuel 200 cr\nRefit\nStep 2\n0 of 1\nOpen quest\nClear the hold\nIt is refused.", panel.Words);
            Assert.AreEqual(panel.Words, panel.WordsText.text);
            Assert.IsFalse(panel.WordsText.gameObject.activeSelf);
        }

        private static IEnumerable<string> Samples => new[] { "KitPanel0", "KitPanel1", "KitPanel2" };

        /// <summary>Every part of the samples stands in the panel and on no other.</summary>
        [TestCaseSource(nameof(Samples))]
        public void NoBlockLiesOnAnother(string name)
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "kit-panel"));
            KitPanelBoard.Panels(stage);
            var root = stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
            int seen = 0;
            foreach (string pane in new[] { "PanelBody", "PanelActs", "PanelFoot" })
            {
                var content = Under(root, pane, "Content", "Hung");
                if (!content.gameObject.activeInHierarchy) continue;
                var spans = new List<(float Top, float Foot, float Left, float Right)>();
                foreach (string layer in new[] { "Blocks", "Acts" })
                    foreach (Transform child in content.Find(layer))
                    {
                        var one = (RectTransform)child;
                        // The button of the quest stands in its row.
                        if (!one.gameObject.activeSelf || one.sizeDelta.y == 34f) continue;
                        bool placed = one.anchoredPosition != Vector2.zero;
                        float top = placed ? -one.anchoredPosition.y : -one.offsetMax.y, left = placed ? one.anchoredPosition.x : one.offsetMin.x;
                        spans.Add((top, top + one.sizeDelta.y, left, left + one.sizeDelta.x));
                    }
                seen += spans.Count;
                foreach (var one in spans)
                {
                    Assert.GreaterOrEqual(one.Left, 0f);
                    Assert.LessOrEqual(one.Right, 518.01f);
                    Assert.LessOrEqual(one.Foot, content.sizeDelta.y + 0.01f, pane);
                    foreach (var other in spans)
                        if (!one.Equals(other) && one.Top < other.Foot - 0.01f && other.Top < one.Foot - 0.01f)
                            Assert.IsTrue(one.Right <= other.Left || other.Right <= one.Left, $"{pane}: {one} lies on {other}");
                }
            }
            Assert.Greater(seen, 5);
        }

        [Test]
        public void TheShapesOfThePanelAreThere()
        {
            foreach (TacSimPanelShape shape in Enum.GetValues(typeof(TacSimPanelShape)))
            {
                float covered = 0f;
                for (int y = 0; y < 64; y += 2)
                    for (int x = 0; x < 64; x += 2) covered += TacSimPanelShapes.Covered(shape, x, y);
                Assert.Greater(covered, 40f, $"{shape}");
                Assert.NotNull(TacSimPanelShapes.Of(shape));
            }
            Assert.AreEqual((1f, 0f), (TacSimPanelShapes.Covered(TacSimPanelShape.ChevronDown, 32, 21), TacSimPanelShapes.Covered(TacSimPanelShape.ChevronUp, 32, 21)));
            Assert.AreEqual((1f, 0f), (TacSimPanelShapes.Covered(TacSimPanelShape.ChevronLeft, 21, 32), TacSimPanelShapes.Covered(TacSimPanelShape.ChevronRight, 21, 32)));
        }
    }
}
