using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The list of the kit: its states, its rows, and what gives way when there is no room.</summary>
    [TestFixture]
    internal sealed class TacSimKitListTests
    {
        private const float Width = 370f;
        private readonly List<string> _sent = new List<string>();
        private GameObject _root;
        private string _whyNot;
        private int _asked;
        private TacSimKitDesk _desk;
        private TacSimKitList _list;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("KitList", typeof(RectTransform));
            _sent.Clear();
            _whyNot = null;
            _asked = 0;
            _desk = new TacSimKitDesk(_sent.Add, () => _whyNot);
            var box = (RectTransform)_root.transform;
            TacSimKitWords.Stand(box, 0f, 0f, Width, 320f);
            _list = new TacSimKitList(box, null, _desk, () => _asked++) { Title = "Ice and fuel" };
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            TacSimOwnTime.ZoneMinutesForTests = null;
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private static TacSimKitRow Row(string name = "water ice", string id = "1", string reason = null, string names = null) => new TacSimKitRow
        {
            Key = id, Name = name, Second = "Occator Water & Propellant", Figure = "97 cr/t",
            Act = new TacSimAct { Label = "Buy", Command = reason == null ? $"+market/buy {id}" : null, Reason = reason, Names = names },
        };

        private static PortSectionView Data(string data, string trouble = null, string frame = @"{""now_utc"":27840}") =>
            new PortSectionView(PortSectionState.Data, JsonNode.Parse(data), JsonNode.Parse(frame), old: trouble != null, trouble: trouble);

        private const string Whole = @"{""rows"":[],""total"":3,""truncated"":false}";

        private Button Named(string name) => _root.GetComponentsInChildren<Button>(true).Single(one => one.name == name);
        private bool IsSeen(string name) => _root.GetComponentsInChildren<Transform>(true).Any(one => one.name == name && one.gameObject.activeInHierarchy);

        // ---- The states -------------------------------------------------------------------------------------

        [Test]
        public void EachStateHasItsWords_AndOnlyTroubleHasAWayToAskAgain()
        {
            void Draw(PortSectionView view, IReadOnlyList<TacSimKitRow> rows = null) => _list.Draw(view, rows, "Nothing is for sale.");
            Draw(PortSectionView.Loading);
            Assert.AreEqual("Ice and fuel\nLoading...", _list.Shown);
            Assert.AreEqual(3, _root.GetComponentsInChildren<Transform>(true).Count(one => one.name == "RowShape" && one.gameObject.activeSelf));
            Draw(PortSectionView.NotHere);
            Assert.AreEqual("Ice and fuel\nThere is nothing here for you.", _list.Shown);
            Assert.IsFalse(IsSeen("RowShape"));
            Draw(Data(Whole), new TacSimKitRow[0]);
            Assert.AreEqual("Ice and fuel\nNothing is for sale.", _list.Shown);
            Draw(Data("{}"));
            Assert.AreEqual($"Ice and fuel\n{TacSimFeedWords.UnknownList}", _list.Shown, "an unknown list is not an empty one");
            Assert.IsFalse(IsSeen("ListTryAgain"));

            foreach (var state in new[] { PortSectionState.NoAnswer, PortSectionState.Refused })
            {
                Draw(new PortSectionView(state, trouble: "No answer from the game."));
                StringAssert.Contains("No answer from the game.", _list.Shown);
                Assert.IsTrue(IsSeen("ListTryAgain"), state.ToString());
                Named("ListTryAgain").onClick.Invoke();
            }
            Assert.AreEqual(2, _asked);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ALongRefusalIsWhole_AndStandsBesideTheButton()
        {
            string line = "No good goes by that name; the goods are " + string.Join(", ", Enumerable.Repeat("structural_alloys", 20)) + ".";
            _list.Draw(new PortSectionView(PortSectionState.Refused, trouble: line), (IReadOnlyList<TacSimKitRow>)null, "Nothing.");
            StringAssert.Contains(line, _list.Shown);
            Assert.Greater(_list.ContentHeight, 100f);
            var button = (RectTransform)Named("ListTryAgain").transform.parent;
            Assert.AreEqual(Width - 14f, button.anchoredPosition.x + button.sizeDelta.x, 0.01f);
        }

        [Test]
        public void RowsThatMayBeOutOfDate_StayUnderTheNotice()
        {
            TacSimOwnTime.ZoneMinutesForTests = 0;
            _list.Draw(Data(Whole, trouble: "No answer from the game."), new[] { Row() }, "Nothing.");
            StringAssert.Contains("read 07:44", _list.Shown);
            StringAssert.Contains("This may be out of date. No answer from the game.", _list.Shown);
            StringAssert.Contains("water ice", _list.Shown);
            Assert.IsTrue(IsSeen("ListTryAgain"));
            Assert.AreEqual(TacSimKitRows.OldAlpha, _root.GetComponentsInChildren<CanvasGroup>(true).Single().alpha);
            Assert.IsTrue(Named("RowAct").interactable, "the server still answers its act");
            _list.Draw(Data(Whole), new[] { Row() }, "Nothing.");
            Assert.AreEqual(1f, _root.GetComponentsInChildren<CanvasGroup>(true).Single().alpha);
            Assert.IsFalse(IsSeen("TroubleBar"));
        }

        [TestCase(@"{""rows"":[],""total"":16,""truncated"":true}", false, "2 of 16", "14 more not shown.")]
        [TestCase(@"{""rows"":[],""total"":null,""truncated"":true}", false, "2 shown", "There are more, which are not shown.")]
        [TestCase(Whole, false, "", "")]
        [TestCase("[]", true, "2 shown", "")]
        public void AListThatWasCutSaysHowMuchIsHere(string data, bool inPages, string aside, string foot)
        {
            var node = JsonNode.Parse(data);
            if (node.IsObject) for (int i = 0; i < 2; i++) node["rows"].Add(JsonNode.Parse("{}"));
            _list.Draw(new PortSectionView(PortSectionState.Data, node, JsonNode.Parse("{}")), new[] { Row(), Row("metal", "2") }, "Nothing.",
                page: inPages ? new TacSimKitPage { Label = "Load more listings", Ask = () => _asked++ } : null);
            var words = _list.Shown.Split('\n');
            Assert.AreEqual(aside, words[1] == "Occator Water & Propellant" || words[1] == "water ice" ? string.Empty : words[1]);
            Assert.AreEqual(foot.Length > 0, words.Contains(foot));
        }

        [Test]
        public void AFurtherPage_IsAskedFor_IsOnItsWay_AndCanFail()
        {
            var page = new TacSimKitPage { Label = "Load more listings", Ask = () => _asked++ };
            void Draw() => _list.Draw(Data("[]"), new[] { Row() }, "Nothing.", page: page);
            Draw();
            Named("ListNextPage").onClick.Invoke();
            Assert.AreEqual(1, _asked);
            page.IsOut = true;
            Draw();
            StringAssert.Contains("Loading more...", _list.Shown);
            Assert.IsFalse(IsSeen("ListNextPage"));
            Assert.IsFalse(Named("ListPageOut").interactable);
            Assert.IsTrue(IsSeen("RowShape"));
            page.IsOut = false;
            page.Failed = "Too many requests. Wait a moment.";
            Draw();
            StringAssert.Contains("Too many requests. Wait a moment.\nLoad more listings", _list.Shown.Replace("Load more listings\nToo many requests. Wait a moment.", "Too many requests. Wait a moment.\nLoad more listings"));
            StringAssert.Contains("water ice", _list.Shown, "the rows that are here stay");
            Assert.IsFalse(IsSeen("ListPageOut"));
            Assert.IsTrue(IsSeen("ListNextPage"));
        }

        [Test]
        public void WithoutAConnection_TheListSaysSoOnce_AndNothingIsAsked()
        {
            _list.Draw(Data("[]"), new[] { Row(), Row("metal", "2"), Row("ore", "3", reason: "Your hold is full.") }, "Nothing.",
                page: new TacSimKitPage { Label = "Load more listings", Ask = () => _asked++ });
            _whyNot = "Reconnecting. Nothing can be sent now.";
            _desk.Tick();
            Assert.AreEqual(1, _list.Shown.Split('\n').Count(line => line == _whyNot), _list.Shown);
            StringAssert.Contains("Your hold is full.", _list.Shown, "the server's own reason stays");
            Assert.IsTrue(_root.GetComponentsInChildren<Button>(true).Where(one => one.gameObject.activeInHierarchy).All(one => !one.interactable));
            _whyNot = null;
            _desk.Tick();
            Assert.IsTrue(Named("ListNextPage").interactable);
            StringAssert.DoesNotContain("Reconnecting", _list.Shown);
        }

        // ---- The rows ---------------------------------------------------------------------------------------

        [Test]
        public void TheDeedAndTheReasonStandUnderTheRow_AndTheRowsBelowMoveDown()
        {
            var rows = new[] { Row(names: "Buy 1 t of water ice for 97.00cr"), Row("surface rig, lease", "2", reason: "Occator leases its rigs into a bay docked at Ceres Freeport.") };
            _list.Draw(Data(Whole), rows, "Nothing.");
            CollectionAssert.AreEqual(new[]
            {
                "water ice | Occator Water… | 97 cr/t | Buy",
                "surface rig, lease | Occator Water… | 97 cr/t | Buy | Occator leases its rigs into a bay docked at Ceres Freeport.",
            }, _list.Rows.Shown.Select(row => row.Replace("Occator Water & Propellant", "Occator Water…")));
            float before = _list.ContentHeight;
            _list.Rows.ButtonOf("1").Button.onClick.Invoke();
            StringAssert.EndsWith("Confirm | Press again to send: Buy 1 t of water ice for 97.00cr", _list.Rows.Shown[0]);
            Assert.AreEqual("1", _list.Rows.Armed?.Key);
            Assert.Greater(_list.ContentHeight, before);
            Assert.IsFalse(_list.Rows.ButtonOf("2").Button.interactable);
            _list.Rows.ButtonOf("1").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/buy 1" }, _sent);
            Assert.AreEqual(before, _list.ContentHeight);
        }

        [Test]
        public void ANameTakesTwoLinesAndIsThenCut_AndAFigureNeverIs()
        {
            var row = Row("anti-armor missiles, canistered, of the second series, for the long launcher of the Belt Gunnery");
            row.Figure = "1,240,000 cr";
            _list.Draw(Data(Whole), new[] { row }, "Nothing.");
            string shown = _list.Rows.Shown.Single();
            StringAssert.EndsWith("…", shown.Split(new[] { " | " }, StringSplitOptions.None)[0]);
            StringAssert.Contains(" | 1,240,000 cr | Buy", shown);
            Assert.AreEqual(2f * 17f + 16f + 11f, _list.ContentHeight, "two lines, and the one under them");
            row.Name = "water ice";
            _list.Draw(Data(Whole), new[] { row }, "Nothing.");
            Assert.AreEqual(TacSimKitRows.ListRow, _list.ContentHeight);
        }

        [Test]
        public void ARowInACardHasOneLine_AndTheEndOfTheSecondOneStays()
        {
            var rows = new TacSimKitRows((RectTransform)_root.transform, null, _desk, TacSimKitRowForm.Card);
            var row = new TacSimKitRow
            {
                Key = "a", Name = "Passage · Margit Søndergaard-Achebe of the Occator Works", Second = "to the Visiting berth gallery at Stickney Yards", SecondEnd = "8 min left",
                Mark = TacSimMark.Passenger, Act = new TacSimAct { Label = "Accept", Command = "+passage/accept 1", Price = "+300 cr" },
            };
            Assert.AreEqual(TacSimKitRows.CardRow, rows.Draw(new[] { row }, 396f));
            StringAssert.IsMatch("^Passage · .*… \\| to .*… · 8 min left \\| Accept \\+300 cr$", rows.Shown.Single());
            row.Second = null;
            rows.Draw(new[] { row }, 396f);
            StringAssert.Contains(" | 8 min left | ", rows.Shown.Single());
            row.Mark = TacSimMark.None;
            Assert.AreEqual(2f * TacSimKitRows.CardRow + TacSimKitRows.CardGap, rows.Draw(new[] { row, Row() }, 396f));
        }

        [Test]
        public void ARowKeepsItsPlaceInTheSceneWhileItsKeyStays()
        {
            _list.Draw(Data(Whole), new[] { Row(), Row("metal", "2") }, "Nothing.");
            var metal = _list.Rows.ButtonOf("2");
            _list.Draw(Data(Whole), new[] { Row("metal", "2"), Row("new", "3") }, "Nothing.");
            Assert.AreSame(metal, _list.Rows.ButtonOf("2"));
            Assert.IsNull(_list.Rows.ButtonOf("1"));
            // Two rows of the same key are two rows.
            _list.Draw(Data(Whole), new[] { Row(), Row(), new TacSimKitRow { Name = "only words" } }, "Nothing.");
            Assert.AreEqual(3, _list.Rows.Shown.Count);
            Assert.AreEqual("only words", _list.Rows.Shown[2]);
        }

        [Test]
        public void APressOnTheRowOpensIt_AndItsButtonIsAnother()
        {
            int opened = 0;
            var row = Row();
            row.Open = () => opened++;
            _list.Draw(Data(Whole), new[] { row }, "Nothing.");
            Named("RowOpen").onClick.Invoke();
            Assert.AreEqual((1, 0), (opened, _sent.Count));
            Assert.Less(Named("RowOpen").transform.GetSiblingIndex(), Named("RowAct").transform.parent.GetSiblingIndex(), "the button lies over the row");
            row.Open = null;
            _list.Draw(Data(Whole), new[] { row }, "Nothing.");
            Assert.IsFalse(IsSeen("RowOpen"));
        }

        [Test]
        public void ALongListScrollsUnderItsHead_AndStaysWhereThePlayerIs()
        {
            var rows = Enumerable.Range(0, 30).Select(i => Row($"good {i}", $"{i}")).ToList();
            _list.Draw(Data(Whole), rows, "Nothing.");
            Assert.AreEqual(30f * TacSimKitRows.ListRow, _list.ContentHeight);
            var pane = _root.GetComponentsInChildren<ScrollRect>(true).Single();
            pane.content.anchoredPosition = new Vector2(0f, 400f);
            _list.Draw(Data(Whole), rows, "Nothing.");
            Assert.AreEqual(400f, pane.content.anchoredPosition.y);
            _list.Draw(Data(Whole), rows.Take(3).ToList(), "Nothing.");
            Assert.AreEqual(0f, pane.content.anchoredPosition.y);
        }

        [Test]
        public void TheSameRowsAgain_SwitchNothingOff_AndOnlyWhatChangedIsWritten()
        {
            var page = new TacSimKitPage { Label = "Load more listings", Ask = () => _asked++ };
            var rows = Enumerable.Range(0, 5).Select(i => Row($"good {i}", $"{i}", names: "buys it")).ToList();
            void Draw() => _list.Draw(Data(Whole, trouble: "No answer from the game."), rows, "Nothing.", page: page);
            Draw();
            Assert.AreEqual(5, _list.Rows.Written);
            var switched = new List<string>();
            var hears = typeof(GameObject).GetField("Switched");
            hears?.SetValue(null, (Action<GameObject>)(one => switched.Add(one.name)));
            try
            {
                Draw();
                Assert.AreEqual(5, _list.Rows.Written);
                rows[2].Figure = "98 cr/t";
                Draw();
                Assert.AreEqual(6, _list.Rows.Written);
                StringAssert.Contains("98 cr/t", _list.Rows.Shown[2]);
                CollectionAssert.IsEmpty(switched);
            }
            finally
            {
                hears?.SetValue(null, null);
            }
        }

        [Test]
        public void RowsThatMoved_HoldThePressesOfOtherActs_AndTheRowThatIsReadStays()
        {
            TacSimKitRow At(int i)
            {
                var row = Row($"good {i}", $"{i}");
                row.Act.Id = $"#{i}:buy";
                return row;
            }
            void Draw(int from) => _list.Draw(Data(Whole), Enumerable.Range(from, 40 - from).Select(At).ToList(), "Nothing.");
            void Press(int i) => _list.Rows.ButtonOf($"{i}").Button.onClick.Invoke();
            Draw(10);
            Press(10);
            CollectionAssert.IsEmpty(_sent, "all of it came under the mouse just now");
            Time.unscaledTime += 0.6f;
            Draw(10);
            Press(10);
            Assert.AreEqual(1, _sent.Count);
            Draw(9);
            Press(9);
            Assert.AreEqual(1, _sent.Count, "a row came above");
            Time.unscaledTime += 0.6f;
            var pane = _root.GetComponentsInChildren<ScrollRect>(true).Single();
            pane.content.anchoredPosition = new Vector2(0f, 100f);
            Draw(7);
            Assert.AreEqual(100f + 2f * TacSimKitRows.ListRow, pane.content.anchoredPosition.y);
            Press(12);
            Assert.AreEqual(2, _sent.Count, "nothing moved on the screen");
        }

        [Test]
        public void AListThatIsNotSeen_IsDrawnOnceWhenItComesBack()
        {
            _list.Draw(Data(Whole), new[] { Row() }, "Nothing.");
            int drawn = _list.Drawings;
            _root.SetActive(false);
            _whyNot = "Reconnecting. Nothing can be sent now.";
            _desk.Tick();
            Assert.AreEqual(drawn, _list.Drawings);
            _root.SetActive(true);
            _list.Follow();
            _list.Follow();
            Assert.AreEqual(drawn + 1, _list.Drawings);
            StringAssert.Contains(_whyNot, _list.Shown);
        }
    }
}
