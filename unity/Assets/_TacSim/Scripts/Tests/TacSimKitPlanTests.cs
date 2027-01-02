using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The parts of the kit that the tab Sailing plan brought: what each shows in each state, and that nothing beside it moves.</summary>
    [TestFixture]
    internal sealed class TacSimKitPlanTests
    {
        private GameObject _root;
        private readonly List<string> _sent = new List<string>(), _picked = new List<string>();
        private TacSimKitDesk _desk;
        private static readonly Action Nowhere = () => { };

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("KitPlan", typeof(RectTransform));
            _sent.Clear();
            _picked.Clear();
            _desk = new TacSimKitDesk(_sent.Add, () => null);
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private RectTransform Into => (RectTransform)_root.transform;
        private static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
        private static float X(RectTransform part) => part.offsetMin.x;
        private static float Right(RectTransform part) => part.offsetMax.x;
        private static float Top(RectTransform part) => -part.offsetMax.y;
        private static float Foot(RectTransform part) => -part.offsetMin.y;
        private static TacSimSkin Skin(Component on) => on.GetComponent<TacSimChrome>().SkinFor(on.GetComponent<Image>().color, 100f, 30f);
        private static TacSimAct Go(string id, string label, string names = null) => new TacSimAct { Id = id, Label = label, Names = names, Command = names == null ? null : "+example", Local = names == null ? Nowhere : null };
        private Transform Named(string name) => _root.GetComponentsInChildren<Transform>(true).First(one => one.name == name);

        // ---- Off on a raised card ---------------------------------------------------------------------------

        [Test]
        public void WhatIsOffOnARaisedCardIsAsDarkAsThePanel()
        {
            var button = new TacSimKitButton(_root.transform, "Here", null, _desk, ownLine: false);
            button.Show(TacSimAct.Off("Save", "why"));
            Assert.AreEqual(TacSimPalette.Raised(0.08f), Skin(button.Button).Fill);
            button.OnRaised = true;
            Assert.AreEqual(TacSimPalette.PanelSolid, Skin(button.Button).Fill);
            var segments = new TacSimKitSegments(_root.transform, "Seg", null, _picked.Add, shares: true, onRaised: true);
            segments.Show(new[] { new TacSimKitChoice("a", "All"), new TacSimKitChoice("b", "Rig 1", whyOff: "out") }, "a");
            Assert.AreEqual(TacSimPalette.PanelSolid, Skin(Named("Seg_b")).Fill);
            Assert.IsFalse(Named("Seg_b").GetComponent<Button>().interactable);
            var card = new TacSimKitCard(Into, "Card", null, _desk);
            card.Begin("a");
            card.Foot(null, null, new[] { TacSimAct.Off("Off", "why") }, null);
            card.End(0f, 0f, 480f, 400f);
            Assert.AreEqual(TacSimPalette.PanelSolid, Skin(card.ButtonOf("Off").Button).Fill);
        }

        // ---- Segments ---------------------------------------------------------------------------------------

        [Test]
        public void SegmentsAsWideAsTheirWords_LeaveTheReasonToTheirOwnerWhenItWantsThat()
        {
            var alone = new TacSimKitSegments(_root.transform, "Alone", null, _picked.Add, wordsAlone: true);
            alone.Show(new[] { new TacSimKitChoice("a", "4 h", whyOff: "too soon"), new TacSimKitChoice("b", "When I am back") }, "b");
            alone.LayOut(0f, 0f);
            CollectionAssert.AreEqual(new[] { "4 h", "When I am back" }, alone.Root.GetComponentsInChildren<Text>().Select(text => text.text), "as wide as its words, which the reason would stretch");
            Assert.IsFalse(Named("Alone_a").GetComponent<Button>().interactable);
            var told = new TacSimKitSegments(_root.transform, "Told", null, _picked.Add);
            told.Show(new[] { new TacSimKitChoice("a", "4 h", whyOff: "too soon") }, null);
            Assert.AreEqual("4 h · too soon", Named("Told_a").GetComponentInChildren<Text>().text);
        }

        [TestCase(330f, 4, 36f, 3f, 79.5f)]
        [TestCase(330f, 5, 36f, 3f, 63.2f)]
        [TestCase(330f, 4, 24f, 2f, 80f)]
        public void SegmentsShareTheirWidth(float width, int count, float height, float inset, float share)
        {
            var segments = new TacSimKitSegments(_root.transform, "Seg", null, _picked.Add, shares: true);
            segments.Show(Enumerable.Range(0, count).Select(i => new TacSimKitChoice($"{i}", $"c{i}")).ToArray(), null);
            segments.LayOut(10f, 20f, width, height);
            var parts = Enumerable.Range(0, count).Select(i => (RectTransform)Named($"Seg_{i}")).ToArray();
            Assert.AreEqual((inset, width - inset), (X(parts[0]), Right(parts[count - 1])));
            foreach (var part in parts)
            {
                Assert.AreEqual(share, part.sizeDelta.x, 1f);
                Assert.AreEqual(height - 2f * inset, part.sizeDelta.y);
                Assert.AreNotEqual(TacSimPalette.Text, Skin(part).Fill, "none is picked");
            }
            Assert.AreEqual((new Vector2(10f, -20f), new Vector2(width, height)), (segments.Root.anchoredPosition, segments.Root.sizeDelta));
        }

        // ---- The box ----------------------------------------------------------------------------------------

        [Test]
        public void ABoxSaysWhatIsPicked_AndLeavesOutAQuietWordThatHasNoRoom()
        {
            var box = new TacSimKitBox(_root.transform, "To", null, () => _picked.Add("opened"));
            void Draw(TacSimKitBoxLook look, float width = 440f)
            {
                box.Show(look);
                box.LayOut(24f, 0f, width);
            }
            Draw(new TacSimKitBoxLook { Words = "Stickney Yards", Aside = "Shipyard on Phobos, Mars" });
            Assert.AreEqual("Stickney Yards | Shipyard on Phobos, Mars", box.Shown);
            Assert.IsTrue(box.SaysAll);
            Assert.AreEqual(TacSimPalette.ControlBorder, Skin(box.Root).Ring);
            // In CI a letter is 8 wide: 112 and 192.
            Draw(new TacSimKitBoxLook { Words = "Stickney Yards", Aside = "Shipyard on Phobos, Mars" }, 330f);
            Assert.AreEqual("Stickney Yards", box.Shown, "it is not cut");
            Assert.IsFalse(box.SaysAll);
            Draw(new TacSimKitBoxLook { Words = "Stickney Yards" }, 100f);
            Assert.IsFalse(box.SaysAll, "its own words are cut");
            Draw(new TacSimKitBoxLook { Words = "Stickney Yards" }, 330f);
            Assert.IsTrue(box.SaysAll);
            Draw(new TacSimKitBoxLook { Words = "Stickney Yards", IsOpen = true });
            Assert.AreEqual(TacSimPalette.Cyan, Skin(box.Root).Ring);
            Draw(new TacSimKitBoxLook { Hint = "Pick a place" });
            Assert.AreEqual(("Pick a place", TacSimPalette.TextMuted), (box.Shown, box.Root.GetComponentInChildren<Text>().color));
            Draw(new TacSimKitBoxLook { Words = "Ahuna Flank", IsOfQuest = true });
            Assert.AreEqual(("◆ Ahuna Flank", TacSimPalette.Amber), (box.Shown, box.Root.GetComponentInChildren<Text>().color));
            box.Button.onClick.Invoke();
            Draw(new TacSimKitBoxLook { Words = "Ahuna Flank", Aside = "its kind", WhyOff = "not read yet" });
            Assert.AreEqual(("Ahuna Flank | not read yet", false), (box.Shown, box.Button.interactable));
            CollectionAssert.AreEqual(new[] { "opened" }, _picked);
        }

        // ---- The list with a search -------------------------------------------------------------------------

        private static TacSimKitPick Good(string id, string name, string aside = null) => new TacSimKitPick { Id = id, Words = name, Aside = aside, Figure = "1 t" };
        private static List<TacSimKitPickGroup> Goods(int count = 43) => new List<TacSimKitPickGroup>
        {
            new TacSimKitPickGroup { Head = "Ice and fuel", Aside = "by name", Rows = Enumerable.Range(0, 2).Select(i => Good($"ice{i}", $"ice {i}")).ToList() },
            new TacSimKitPickGroup { Head = "Minerals", Rows = Enumerable.Range(0, count - 2).Select(i => Good($"mineral{i}", $"mineral {i}")).ToList() },
        };

        private TacSimKitPicker Picker(string hint = "type to filter") => new TacSimKitPicker(Into, "Goods", null, _picked.Add, hint);
        private static readonly Rect Window = new Rect(0f, 0f, 1066f, 617f);

        [Test]
        public void AListOf43Scrolls_AndASearchLeavesTheGroupsThatHaveAFind()
        {
            var picker = Picker();
            picker.Open(new Vector2(700f, 200f), 356f, Window, Goods(), "ice1");
            Assert.AreEqual((46f + 442f + 2f, 490f - 617f), (picker.Root.sizeDelta.y, picker.Root.anchoredPosition.y), "it stays in the window");
            Assert.AreEqual(2 * 26f + 43 * 32f, ((RectTransform)Named("Goods_Content")).sizeDelta.y);
            StringAssert.StartsWith("Ice and fuel · by name\nice 0 | 1 t\n✓ ice 1 | 1 t\nMinerals\nmineral 0", picker.Shown);
            picker.Search.Input.text = "MINERAL 4";
            Assert.AreEqual("Minerals\nmineral 4 | 1 t\nmineral 40 | 1 t", picker.Shown);
            Assert.AreEqual(46f + 26f + 2 * 32f + 2f, picker.Root.sizeDelta.y);
            Assert.AreEqual(490f - 617f, picker.Root.anchoredPosition.y, "its search stays under the hand");
            picker.Search.Input.text = "gold";
            Assert.AreEqual(TacSimKitPicker.Nothing, picker.Shown);
            picker.Search.Input.text = string.Empty;
            Named("Goods_mineral7").GetComponent<Button>().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "mineral7" }, _picked);
            Assert.IsFalse(picker.IsOpen);
            picker.Open(new Vector2(0f, 0f), 356f, Window, Goods(), null);
            picker.Search.Input.text = "mineral 4";
            picker.Leave();
            picker.Open(new Vector2(0f, 0f), 356f, Window, Goods(), null);
            Assert.AreEqual(string.Empty, picker.Search.Input.text, "a new one begins without a search");
        }

        [Test]
        public void TheRowThatIsPickedCanBeSeen_AndOtherFiguresMoveNothing()
        {
            var picker = Picker();
            picker.Open(Vector2.zero, 356f, Window, Goods(), "mineral40");
            var content = (RectTransform)Named("Goods_Content");
            float down = content.anchoredPosition.y;
            Assert.AreEqual(2 * 26f + 43 * 32f - 442f, down);
            var others = Goods();
            others[1].Rows[3].Figure = "2 t";
            picker.Show(others, "mineral40");
            Assert.AreEqual(down, content.anchoredPosition.y);
            StringAssert.Contains("mineral 3 | 2 t", picker.Shown);
        }

        [Test]
        public void QuietWordsWithoutRoomGoUnderTheNamesInTheWholeList()
        {
            var picker = Picker();
            var groups = new List<TacSimKitPickGroup>
            {
                new TacSimKitPickGroup { Head = "Ports", Rows = { Good("a", "Aitken", "Moon"), Good("v", "Voltaire Anchorage", "Bonded anchorage on Deimos, Mars"), new TacSimKitPick { Id = "c", Words = "Ceres", WhyOff = "the ship lies here" } } },
            };
            // 32 + 18 x 8 + 10 + 32 x 8 + 16 + 24 + 12 = 494.
            picker.Open(Vector2.zero, 500f, Window, groups, null);
            Assert.AreEqual(TacSimKitPicker.Low, picker.RowHeight);
            picker.Leave();
            picker.Open(Vector2.zero, 490f, Window, groups, null);
            Assert.AreEqual(TacSimKitPicker.Tall, picker.RowHeight);
            Assert.AreEqual("Ports\nAitken | Moon | 1 t\nVoltaire Anchorage | Bonded anchorage on Deimos, Mars | 1 t\nCeres | the ship lies here", picker.Shown);
            // A row with nothing under its name stays low.
            CollectionAssert.AreEqual(new[] { 44f, 44f, 32f }, new[] { "a", "v", "c" }.Select(id => ((RectTransform)Named($"Goods_{id}")).sizeDelta.y));
            picker.Search.Input.text = "aitken";
            Assert.AreEqual(TacSimKitPicker.Tall, picker.RowHeight, "the rows do not change their height while the player types");
            Assert.IsFalse(Named("Goods_c").GetComponent<Button>().interactable);
        }

        [Test]
        public void EscapeClosesAList_AndOneWhoseRowsAreActsHasNoSearch()
        {
            var picker = Picker(hint: null);
            Assert.IsNull(picker.Search);
            picker.Open(new Vector2(300f, 10f), 356f, Window, new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Head = "From here", Rows = { new TacSimKitPick { Id = "a", Words = "alloy", Second = "450 cr there", Figure = "+70 cr" } } } }, null);
            Assert.AreEqual("From here\nalloy | 450 cr there | +70 cr", picker.Shown);
            Assert.AreEqual(2f + 26f + 44f, picker.Root.sizeDelta.y);
            Assert.IsTrue(picker.Leave());
            Assert.IsFalse(picker.Leave(), "the next one is for the window");
        }

        [Test]
        public void AMenuThatOpensUpwardHasItsLowerRightCornerAtItsButton()
        {
            var menu = new TacSimKitMenu(Into, "Ops", null, _picked.Add);
            menu.Open(new Vector2(900f, 600f), Window, null, new[] { new TacSimKitChoice("a", "Dock"), new TacSimKitChoice("b", "Hail") }, null, upward: true);
            Assert.AreEqual((900f, 600f), (menu.Root.anchoredPosition.x + menu.Root.sizeDelta.x, menu.Root.sizeDelta.y - menu.Root.anchoredPosition.y));
        }

        // ---- Fields and pills -------------------------------------------------------------------------------

        [Test]
        public void AFieldOfAFormHasQuietWordsBeforeAndBehind_AndNoCap()
        {
            string typed = null;
            var field = new TacSimKitField(_root.transform, "Limit", null, () => null);
            field.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = 26f, Before = "not over", Unit = "cr", Words = "105", OnEdit = words => typed = words }, 126f);
            var says = field.Root.GetComponentsInChildren<Text>().Select(text => text.text).Where(text => text.Length > 0).ToArray();
            CollectionAssert.AreEquivalent(new[] { "105", "not over", "cr" }, says);
            Assert.IsFalse(Named("Limit_Enter").gameObject.activeSelf);
            // 8 and 64 before it, and 8 and 16 behind it, with 6 between.
            Assert.AreEqual((78f, 126f - 8f - 16f - 6f), (field.Input.textComponent.rectTransform.offsetMin.x, ((RectTransform)field.Input.transform).sizeDelta.x));
            var box = Named("Limit_Box");
            Assert.AreNotEqual(TacSimPalette.Red, Skin(box).Ring);
            field.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = 26f, Words = "1.5", IsWrong = true, OnEdit = words => typed = words }, 126f);
            Assert.AreEqual((TacSimPalette.Red, string.Empty, 26f), (Skin(box).Ring, field.Line, field.Root.sizeDelta.y), "its owner says why");
            field.Input.text = "12";
            Assert.AreEqual("12", typed);
        }

        [TestCase(TacSimKitTone.Plain, false)]
        [TestCase(TacSimKitTone.Live, false)]
        [TestCase(TacSimKitTone.Good, false)]
        [TestCase(TacSimKitTone.Bad, false)]
        [TestCase(TacSimKitTone.Open, true)]
        public void APillSaysItsWordInCapitals(TacSimKitTone tone, bool dashed)
        {
            var tag = new TacSimKitTag(_root.transform, null);
            Assert.AreEqual(7 * 8f + 16f, tag.Show("checked", tone));
            tag.Stand(0f, 0f);
            var text = tag.Root.GetComponentInChildren<Text>();
            Assert.AreEqual(("CHECKED", "checked", 20f), (text.text, tag.Says, tag.Root.sizeDelta.y));
            Assert.AreEqual(dashed, typeof(TacSimChrome).GetField("_dashed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(tag.Root.GetComponent<TacSimChrome>()));
            Assert.AreEqual(0f, tag.Show(null, tone));
            Assert.IsFalse(tag.Root.gameObject.activeSelf);
        }

        // ---- An arrow ---------------------------------------------------------------------------------------

        private static TacSimAct Arrow(string id, string names = null)
        {
            var act = Go(id, "Up", names);
            act.Shape = TacSimPanelShape.ChevronUp;
            return act;
        }

        [Test]
        public void AnArrowKeepsItsSizeAndItsShapeWhileItWaits()
        {
            var button = new TacSimKitButton(_root.transform, "Up", null, _desk, TacSimKitButton.InTable, ownLine: false);
            var act = Arrow("1:up", "puts it first");
            button.Show(act);
            Assert.AreEqual((26f, new Vector2(26f, 26f), "Up"), (button.WidthFor(act), button.Root.sizeDelta, button.Says));
            button.Button.onClick.Invoke();
            Assert.AreEqual((TacSimKitState.Armed, "Press again to send: puts it first", new Vector2(26f, 26f)), (button.State, button.Line, button.Root.sizeDelta));
            Assert.IsEmpty(button.Root.GetComponentsInChildren<Text>().Where(text => text.text.Length > 0), "no words");
            Assert.AreEqual(TacSimPalette.OnLight, button.Root.GetComponentsInChildren<Image>().Single(image => image.name == "Shape").color);
            button.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+example" }, _sent);
            var off = Arrow("2:up");
            (off.Local, off.Command) = (null, null);
            button.Show(off);
            Assert.AreEqual((TacSimKitState.Off, string.Empty), (button.State, button.Line), "one that leads nowhere says nothing");
        }

        // ---- The table --------------------------------------------------------------------------------------

        private static PortSectionView Data => new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse("{}"));

        private static TacSimKitColumn[] Orders(float pill) => new[]
        {
            new TacSimKitColumn { Least = 37f, IsRight = true, Air = 5f }, new TacSimKitColumn { Grows = true, Air = 5f }, new TacSimKitColumn { Least = pill, Air = 5f }, new TacSimKitColumn { Air = 5f },
        };

        private TacSimKitList OrderList()
        {
            var list = new TacSimKitList(TacSimBarParts.Box(_root.transform, "Orders"), null, _desk, Nowhere, Orders(116f), TacSimKitTable.Low);
            list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { Orders(101f), Orders(101f) };
            list.Table.MakePart = into => new TacSimKitFieldPart(into, "Limit", null, 126f, TacSimKitField.LowHeight, (id, words) => _picked.Add($"{id}={words}"));
            list.Place(0f, 0f, 712f, 500f);
            return list;
        }

        private static TacSimKitTableRow Order(string key, string says, string pill, int set = 0, string strikes = null) => new TacSimKitTableRow
        {
            Key = key, Set = set, FromTop = true, LineFrom = 1, IsNew = set > 0,
            Cells = new[] { new TacSimKitCell { Words = key, IsFigure = true }, new TacSimKitCell { Words = says, IsStrong = true, Second = "at Ceres Freeport" }, new TacSimKitCell { Tag = (pill, TacSimKitTone.Bad) } },
            Acts = new[] { Arrow($"{key}:up"), Go($"{key}:strike", "Strike", strikes) }, Part = set == 2 ? (object)new TacSimKitFieldWords { Id = key, Words = "105", Unit = "cr" } : null,
        };

        private RectTransform Row(string key) => _root.GetComponentsInChildren<RectTransform>().First(one => one.name == key);
        private static RectTransform TagOf(RectTransform row) => row.GetComponentsInChildren<RectTransform>().First(one => one.name == "Tag");
        private static RectTransform WordOf(RectTransform row, string says) => row.GetComponentsInChildren<Text>().First(text => text.text == says).rectTransform;

        [Test]
        public void ATableWithoutAHeadHasOnlyALine_AndItsRowsFillTheRest()
        {
            var list = OrderList();
            list.Draw(Data, new[] { Order("1", "stop", "held") }, string.Empty);
            Assert.AreEqual(1f, list.Table.HeadHigh);
            Assert.AreEqual(1f, Top((RectTransform)Named("ListView")));
            Assert.IsEmpty(Named("TableHead").GetComponentsInChildren<Text>());
        }

        [Test]
        public void AnOrderHangsFromItsUpperEdge_AndAnotherPillMovesNothing()
        {
            var list = OrderList();
            list.Draw(Data, new[] { Order("1", "stop", "held"), Order("2", string.Join(" ", Enumerable.Repeat("depart", 12)), "pending") }, string.Empty);
            var row = Row("2");
            RectTransform words = row.GetComponentsInChildren<Text>().First(text => text.text.StartsWith("depart")).rectTransform, tag = TagOf(row);
            var up = list.Table.ButtonOf("2").Root;
            Assert.AreEqual((8f, 9f, -8f), (Top(words), Top(tag), up.anchoredPosition.y));
            Assert.AreEqual(42f, X(words));
            Assert.AreEqual(32f, Right(WordOf(row, "2")));
            Assert.AreEqual(8f + 2 * 17f + 16f + 8f + 1f, row.sizeDelta.y);
            Assert.AreEqual(10f, up.anchoredPosition.x - Right(tag), "the pill stands at the right end of its column");
            var before = (up.anchoredPosition, words.sizeDelta, Right(tag));
            list.Draw(Data, new[] { Order("1", "stop", "held"), Order("2", string.Join(" ", Enumerable.Repeat("depart", 12)), "not checked") }, string.Empty);
            Assert.AreEqual(before, (up.anchoredPosition, words.sizeDelta, Right(tag)));
        }

        [Test]
        public void EachSetOfColumnsHasItsOwnWidths_AndOnlyTheOneWithALimitKeepsRoomForIt()
        {
            var list = OrderList();
            list.Draw(Data, new[] { Order("1", "stop", "held"), Order("8", "depart", "checked", 1), Order("9", "buy", "checked", 2) }, string.Empty);
            float Words(string key, string says) => WordOf(Row(key), says).sizeDelta.x;
            Assert.AreEqual(15f, Words("8", "depart") - Words("1", "stop"), "a narrower column of pills");
            Assert.AreEqual(126f + TacSimKitTable.Between, Words("8", "depart") - Words("9", "buy"));
            var limit = Row("9").GetComponentsInChildren<RectTransform>().First(one => one.name == "Limit");
            var up = list.Table.ButtonOf("9").Root;
            Assert.AreEqual((up.anchoredPosition.x, -8f), (limit.anchoredPosition.x + 126f + TacSimKitTable.Between, limit.anchoredPosition.y));
            Assert.AreEqual(list.Table.ButtonOf("8").Root.anchoredPosition.x, up.anchoredPosition.x);
            limit.GetComponentInChildren<InputField>().text = "12";
            CollectionAssert.AreEqual(new[] { "9=12" }, _picked);
            var typed = Order("9", "buy", "refused", 2);
            typed.Part = new TacSimKitFieldWords { Id = "9", Words = "12", Unit = "cr" };
            float pill = Right(TagOf(Row("9")));
            list.Draw(Data, new[] { Order("1", "stop", "held"), Order("8", "depart", "checked", 1), typed }, string.Empty);
            Assert.AreEqual((pill, "12"), (Right(TagOf(Row("9"))), limit.GetComponentInChildren<InputField>().text));
        }

        [Test]
        public void TheSentenceUnderAnOrderBeginsWhereItsWordsDo()
        {
            var list = OrderList();
            var rows = new[] { Order("1", "stop", "held", strikes: "strikes it"), Order("2", "buy", "pending") };
            list.Draw(Data, rows, string.Empty);
            Wait();
            float high = Row("1").sizeDelta.y;
            var strike = list.Table.ButtonOf("1", 1);
            var at = strike.Root.anchoredPosition;
            strike.Button.onClick.Invoke();
            var line = Row("1").GetComponentsInChildren<RectTransform>().First(one => one.name == "KitLine");
            Assert.AreEqual((42f, -high, 712f - 42f - 8f), (line.anchoredPosition.x, line.anchoredPosition.y, line.sizeDelta.x));
            Assert.AreEqual(at, strike.Root.anchoredPosition);
            var rule = Row("1").GetComponentsInChildren<RectTransform>().First(one => one.name == "Rule" && one.parent == Row("1"));
            Assert.AreEqual(Row("1").sizeDelta.y, Foot(rule), "the line between two rows runs under it");
        }

        [Test]
        public void ARowThatIsOnlyATextWraps_AndANewOneHasAFillOfItsOwn()
        {
            var list = OrderList();
            var says = new TacSimKitTableRow { Key = "says", Says = string.Join(" ", Enumerable.Repeat("words", 20)) };
            list.Draw(Data, new[] { says, Order("8", "buy", "checked", 1) }, string.Empty);
            // 119 letters of 8 in 696.
            Assert.AreEqual(7f + 2 * 16f + 8f + 1f, Row("says").sizeDelta.y);
            Assert.AreEqual(says.Says, list.Table.Shown[0]);
            var fill = Row("8").GetComponentsInChildren<Image>().First(image => image.name == "Fill");
            Assert.AreEqual(TacSimPalette.Raised(0.02f), fill.color);
            list.Draw(Data, new[] { new TacSimKitTableRow { Key = "says", Cells = new[] { new TacSimKitCell { Words = "1", IsFigure = true } } }, Order("8", "buy", "checked", 1) }, string.Empty);
            Assert.AreEqual("1", list.Table.Shown[0], "the text goes with the row that had it");
            foreach (string words in new[] { "one", "two" }) list.Draw(Data, new[] { new TacSimKitTableRow { Key = "says", Says = words } }, string.Empty);
            Assert.AreEqual("two", list.Table.Shown[0], "another text is written anew");
        }

        private TacSimKitList Arrivals()
        {
            var list = new TacSimKitList(TacSimBarParts.Box(_root.transform, "Arrivals"), null, _desk, Nowhere, new[]
            {
                new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Head = "Arrival", Least = 126f }, new TacSimKitColumn { Head = "There", Least = 210f, Grows = true }, new TacSimKitColumn { Head = "Missing", Least = 70f, IsRight = true }, new TacSimKitColumn(),
            }, TacSimKitTable.Low);
            list.Table.PartColumn = 2;
            list.Table.MakePart = into => new TacSimKitFieldPart(into, "Hour", null, 74f, 32f, (_, _) => { });
            list.Place(0f, 0f, 500f, 300f);
            return list;
        }

        private TacSimKitTableRow Arrival(string key, string there, bool isPicked, object part = null) => new TacSimKitTableRow
        {
            Key = key, Radio = isPicked, IsPicked = isPicked, Open = () => _picked.Add(key), Part = part, LeastHeight = key == "hour" ? TacSimKitTable.Tall : 0f,
            Cells = new[] { null, new TacSimKitCell { Words = key }, new TacSimKitCell { Words = there, IsFigure = true }, new TacSimKitCell { Words = "31 t", IsFigure = true, Ink = TacSimKitInk.Loss } },
        };

        [Test]
        public void ARadioIsARing_AndADiskWhenItIsPicked()
        {
            var list = Arrivals();
            list.Draw(Data, new[] { Arrival("soonest", "06:45", true), Arrival("4 h", "07:29", false) }, string.Empty);
            Image[] Of(string key) => Row(key).GetComponentsInChildren<Image>().Where(image => image.name == "Ring" || image.name == "Disc").ToArray();
            CollectionAssert.AreEqual(new[] { TacSimPalette.Cyan, TacSimPalette.Cyan }, Of("soonest").Select(image => image.color));
            CollectionAssert.AreEqual(new[] { TacSimPalette.ControlBorder }, Of("4 h").Select(image => image.color));
            Assert.AreEqual((8f, 8f, 14f), (X(Of("4 h")[0].rectTransform), Top(Of("4 h")[0].rectTransform), Of("4 h")[0].rectTransform.sizeDelta.x));
            Wait();
            list.Table.OpenOf("4 h").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "4 h" }, _picked);
        }

        [Test]
        public void AnHourIsTypedInItsColumn_AndTheWordsStandBehindIt()
        {
            var list = Arrivals();
            list.Draw(Data, new[] { Arrival("soonest", "06:45", true), Arrival("hour", "(18:30 UTC)", false) }, string.Empty);
            var words = WordOf(Row("hour"), "(18:30 UTC)");
            float none = X(words), missing = X(WordOf(Row("hour"), "31 t"));
            Assert.AreEqual(44f, Row("hour").sizeDelta.y);
            list.Draw(Data, new[] { Arrival("soonest", "06:45", false), Arrival("hour", "(18:30 UTC)", true, new TacSimKitFieldWords { Id = "hour", Words = "11:30" }) }, string.Empty);
            var field = Row("hour").GetComponentsInChildren<RectTransform>().First(one => one.name == "Hour");
            Assert.AreEqual((none, 74f, -6f), (field.anchoredPosition.x, field.sizeDelta.x, field.anchoredPosition.y));
            Assert.AreEqual(none + 74f + 8f, X(words));
            Assert.AreEqual((44f, missing), (Row("hour").sizeDelta.y, X(WordOf(Row("hour"), "31 t"))));
            list.Draw(Data, new[] { Arrival("soonest", "06:45", false), Arrival("hour", null, true, new TacSimKitFieldWords { Id = "hour", Hint = "07:10, your time", Width = 150f }) }, string.Empty);
            Assert.AreEqual(150f, field.sizeDelta.x);
        }

        // ---- The card of a page -----------------------------------------------------------------------------

        private TacSimKitCard _card;
        private void DrawCard(TacSimAct main, TacSimAct left, TacSimAct right, string verdict = null, float height = 617f, string under = null, (string, Action)? link = null, params string[] why)
        {
            _card ??= new TacSimKitCard(Into, "Page", null, _desk, TacSimKitCardLook.Page);
            _card.Begin("stickney");
            _card.Head("Shipyard", TacSimKitInk.Plain, "Stickney Yards", "not on a page", false);
            _card.Words("Its text.");
            _card.FootOfPage(verdict, main, why.Select(line => (line, TacSimKitLine.Tone.Refused)).ToArray(), left, right, _ => "8 h 00 min.", under, link);
            _card.End(0f, 0f, 400f, height);
        }

        private Rect PlaceOf(string id)
        {
            var root = _card.ButtonOf(id).Root;
            return new Rect(root.anchoredPosition.x, Top((RectTransform)root.parent) - root.anchoredPosition.y, root.sizeDelta.x, root.sizeDelta.y);
        }

        [SetUp]
        public void NoCard() => _card = null;

        [Test]
        public void TheFootOfAPageStandsFromItsLowerEdgeUp()
        {
            DrawCard(Go("undock", "Clear and undock", "takes it out"), Go("add", "Add to the plan"), null, "Ready to leave");
            Assert.AreEqual("Shipyard\nStickney Yards\nIts text.\nReady to leave\nClear and undock\nAdd to the plan", _card.Shown);
            Rect main = PlaceOf("undock"), add = PlaceOf("add");
            Assert.AreEqual(new Rect(16f, 617f - 15f - 40f, 180f, 40f), add);
            Assert.AreEqual(new Rect(16f, add.y - 9f - 44f, 368f, 44f), main);
            Assert.AreEqual(71f, Top(_root.GetComponentsInChildren<RectTransform>().Where(one => one.name == "Hairline" || one.name == "Rule").First(one => one.parent == _card.Root)), "the head is lower than that of the chart");
            Assert.AreEqual(617f - 72f - (1f + 12f + 20f + 9f + 44f + 9f + 40f + 15f), _card.MiddleRoom);
        }

        [Test]
        public void NoButtonOfAPageMovesWhileItWaits_AndADeedOfAHalfTakesThePlaceOfTheReasons()
        {
            var main = Go("undock", "Clear and undock", "takes it out");
            var half = Go("supplies", "Top up", "buys 4 t");
            void Draw() => DrawCard(main, half, Go("add", "Add to the plan"), "Ready to leave", why: new[] { "One reason." });
            Draw();
            var before = (PlaceOf("undock"), PlaceOf("supplies"), PlaceOf("add"));
            Wait();
            _card.ButtonOf("undock").Button.onClick.Invoke();
            Draw();
            StringAssert.Contains("Ready to leave\nPress again to send: takes it out. 8 h 00 min.\nConfirm\nOne reason.\nTop up", _card.Shown);
            Assert.AreEqual(before, (PlaceOf("undock"), PlaceOf("supplies"), PlaceOf("add")));
            Wait();
            _card.ButtonOf("supplies").Button.onClick.Invoke();
            Draw();
            StringAssert.Contains("Clear and undock\nPress again to send: buys 4 t. 8 h 00 min.\nConfirm\nAdd to the plan", _card.Shown);
            StringAssert.DoesNotContain("One reason.", _card.Shown);
            Assert.AreEqual((before.Item2, before.Item3), (PlaceOf("supplies"), PlaceOf("add")));
            _card.ButtonOf("supplies").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+example" }, _sent);
        }

        [Test]
        public void EachReasonStandsWholeUnderTheMainButton_OrInTheMiddleWithoutRoom()
        {
            var off = TacSimAct.Off("Clear and undock", "You undock from aboard.");
            off.Id = "undock";
            string opened = null;
            void Draw(float height) => DrawCard(off, Go("add", "Add to the plan"), null, height: height, under: "Figures as if aboard.", link: ("Walk to the berth", () => opened = "berth"), why: new[] { "The tank is short.", "The locker is short." });
            Draw(617f);
            StringAssert.EndsWith("Its text.\nClear and undock\nThe tank is short.\nThe locker is short.\nYou undock from aboard.\nAdd to the plan\nFigures as if aboard.\nWalk to the berth", _card.Shown);
            Assert.AreEqual(617f - 15f - 17f - 9f - 40f, PlaceOf("add").y);
            Assert.AreEqual(PlaceOf("add").y - 9f - 3 * 17f - 2 * 9f - 9f - 44f, PlaceOf("undock").y);
            Wait();
            _card.LinkOf("Walk to the berth").onClick.Invoke();
            Assert.AreEqual("berth", opened);
            Draw(300f);
            Assert.AreEqual(300f - 15f - 17f - 9f - 40f - 9f - 44f, PlaceOf("undock").y, "the buttons stand together");
            StringAssert.Contains("Its text.\n", _card.Shown);
            StringAssert.Contains("The locker is short.", _card.Shown);
            Assert.GreaterOrEqual(_card.MiddleRoom, TacSimKitCard.LeastMiddle);
        }

        [Test]
        public void ValuesStandAtTheRightEnd_AndALongOneUnderItsName()
        {
            _card = new TacSimKitCard(Into, "Page", null, _desk, TacSimKitCardLook.Page);
            _card.Begin("run");
            _card.Head(null, TacSimKitInk.Plain, string.Join(" ", Enumerable.Repeat("Highport", 6)), null, false);
            _card.Values(new TacSimKitValue("Load", "85 t"), TacSimKitValue.Line, new TacSimKitValue("Is left", "+6,065 cr", TacSimKitInk.Gain), new TacSimKitValue("Fuel and provisions for it", "49 t and 5 crew-days and more"));
            _card.End(0f, 0f, 352f, 500f);
            StringAssert.EndsWith("Load 85 t\nIs left +6,065 cr\nFuel and provisions for it 49 t and 5 crew-days and more", _card.Shown);
            RectTransform Of(string says) => _root.GetComponentsInChildren<Text>().First(text => text.text == says).rectTransform;
            Assert.AreEqual((336f, 336f, 336f), (Right(Of("85 t")), Right(Of("+6,065 cr")), Right(Of("49 t and 5 crew-days and more"))));
            Assert.AreEqual(12f, Top(Of("Load")));
            Assert.AreEqual(12f + 18f + 5f + 7f + 5f, Top(Of("Is left")));
            Assert.AreEqual(Top(Of("Fuel and provisions for it")) + 18f, Top(Of("49 t and 5 crew-days and more")));
            // 53 letters in 320, and no kicker over them.
            var title = Of(string.Join(" ", Enumerable.Repeat("Highport", 6)));
            Assert.AreEqual((15f, 2 * 24f), (Top(title), title.sizeDelta.y), "a name wraps and is not cut");
        }

        // ---- The bar and the verdict ------------------------------------------------------------------------

        [Test]
        public void ABarWithOnePart_AndOneWithoutAMark()
        {
            var bar = new TacSimKitBar(_root.transform, null);
            Assert.AreEqual(10f + 7f + 16f, bar.Show(new[] { new TacSimKitBarPart("takes", "9", 9f) }, ("aboard", "5", 5f), 9f, 298f));
            Assert.AreEqual("takes 9 | aboard 5", bar.Shown);
            var mark = (RectTransform)bar.Root.Find(TacSimKitBar.MarkName);
            Assert.AreEqual((166f - 1f, true), (X(mark), mark.gameObject.activeSelf));
            bar.Show(new[] { new TacSimKitBarPart("takes", "9", 9f) }, null, 9f, 298f);
            Assert.AreEqual(("takes 9", false), (bar.Shown, mark.gameObject.activeSelf), "nobody can read the tank");
            Assert.AreEqual(4, new[] { TacSimKitBar.Hatch(false, false), TacSimKitBar.Hatch(true, false), TacSimKitBar.Hatch(false, true), TacSimKitBar.Hatch(true, true) }.Distinct().Count());
        }

        [Test]
        public void AVerdictAndAFormFieldSayHowHighTheyAre()
        {
            var verdict = new TacSimKitVerdict(_root.transform, null);
            Assert.AreEqual(20f, verdict.Show("Ready to leave", 300f));
            Assert.AreEqual(40f, verdict.Show("Filed: orders 3 to 5 are on the plan.", 222f));
            Assert.AreEqual((0f, false), (verdict.Show(null, 300f), verdict.Root.gameObject.activeSelf));
            var field = new TacSimKitFormField(_root.transform, "Good", null);
            Assert.AreEqual(19f + 36f, field.LayOut("Good", null, 0f, 0f, 330f));
            Assert.AreEqual(19f + 36f + 5f + 16f, field.LayOut("Amount", "Fill: only for fuel.", 0f, 0f, 330f));
            Assert.AreEqual("AMOUNT | Fill: only for fuel.", field.Shown);
        }
    }
}
