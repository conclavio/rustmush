using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The table of the kit, the list around it, and what stays where it is while the board changes under the mouse.</summary>
    [TestFixture]
    internal sealed class TacSimKitTableTests
    {
        private const float Width = 1066f, Room = 300f;
        private readonly List<string> _sent = new List<string>();
        private readonly List<string> _opened = new List<string>();
        private GameObject _root;
        private string _whyNot;
        private TacSimKitDesk _desk;
        private TacSimKitList _list;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("KitTable", typeof(RectTransform));
            _sent.Clear();
            _opened.Clear();
            _whyNot = null;
            _desk = new TacSimKitDesk(_sent.Add, () => _whyNot);
            _list = List(Sale(), TacSimKitTable.Tall);
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            HearSwitches(null);
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private TacSimKitList List(IReadOnlyList<TacSimKitColumn> columns, float rowHeight)
        {
            var list = new TacSimKitList(TacSimBarParts.Box(_root.transform, "List"), null, _desk, () => { }, columns, rowHeight);
            list.Place(0f, 0f, Width, Room);
            return list;
        }

        private static TacSimKitColumn[] Sale() => new[]
        {
            new TacSimKitColumn { Head = "For sale, by shop", Least = 370f, Grows = true }, new TacSimKitColumn { Head = "Price", Least = 213f, IsRight = true },
            new TacSimKitColumn { Head = "On offer", Least = 171f, IsRight = true }, new TacSimKitColumn { Head = "Lot of 25", Least = 312f },
        };

        private static TacSimAct Buy(string id, int amount = 25, int price = 40) => new TacSimAct
        {
            Id = $"#{id}:buy", Label = $"Buy {amount}", Price = TacSimKitWords.Credits(100L * amount * price), Command = $"+market/buy #{id}={amount}", Names = $"buys {amount} t",
        };

        private static TacSimKitTableRow Row(string id, params TacSimAct[] acts) => new TacSimKitTableRow
        {
            Key = id, Second = "Occator Water & Propellant", SecondSpan = 3, Acts = acts.Length > 0 ? acts : new[] { Buy(id) },
            Cells = new[]
            {
                new TacSimKitCell { Words = $"good {id}", IsStrong = true }, new TacSimKitCell { Words = "40", Unit = "cr a tonne", IsFigure = true },
                new TacSimKitCell { Words = "5,000 t", IsFigure = true, Ink = TacSimKitInk.Second },
            },
        };

        private static PortSectionView Data(string trouble = null) =>
            new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse(@"{""now_utc"":27840}"), old: trouble != null, trouble: trouble);

        private void Draw(params TacSimKitTableRow[] rows) => _list.Draw(Data(), rows, "Nothing is for sale.");
        private TacSimKitTable Table => _list.Table;
        private Button Press(string key, int act = 0)
        {
            var button = Table.ButtonOf(key, act).Button;
            button.onClick.Invoke();
            return button;
        }

        /// <summary>Where the button is in the box of the list: its left, its top and its width.</summary>
        private Vector3 PlaceOf(string key, int act = 0)
        {
            var button = Table.ButtonOf(key, act).Root;
            var row = (RectTransform)button.parent;
            return new Vector3(button.anchoredPosition.x, -row.offsetMax.y - button.anchoredPosition.y - _list.Down, button.sizeDelta.x);
        }

        /// <summary>CI's stand-in tells what goes on or off. The engine does not, and there this sees nothing.</summary>
        private static void HearSwitches(Action<GameObject> hear) => typeof(GameObject).GetField("Switched")?.SetValue(null, hear);

        private static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        // ---- The widths -------------------------------------------------------------------------------------

        [Test]
        public void EachColumnGetsWhatItNeeds_AndTheOneThatGrowsTheRest()
        {
            var columns = Sale();
            float[] Of(float width, params float[] needs) => TacSimKitTable.Widths(columns, needs, width);
            CollectionAssert.AreEqual(new[] { 370f, 213f, 171f, 312f }, Of(1066f, 100f, 80f, 60f, 200f));
            CollectionAssert.AreEqual(new[] { 953f, 213f, 171f, 312f }, Of(1649f, 100f, 80f, 60f, 200f), "a wide screen gives all of it to the name");
            CollectionAssert.AreEqual(new[] { 341f, 240f, 171f, 314f }, Of(1066f, 100f, 239.2f, 60f, 313.5f), "a long figure and a long act widen their own");
            // The name needs 200, and there are 104 beside the least widths of the others.
            var tight = Of(800f, 200f, 80f, 60f, 300f);
            Assert.GreaterOrEqual(tight[0], 200f);
            Assert.AreEqual(800f, tight.Sum());
            Assert.IsTrue(tight[1] >= 80f && tight[2] >= 60f && tight[3] >= 300f, "a figure and an act keep what they need");
            Assert.AreEqual(0f, Of(300f, 200f, 80f, 60f, 300f)[0], "never less than nothing");
            CollectionAssert.IsEmpty(TacSimKitTable.Widths(new TacSimKitColumn[0], new float[0], 500f));
        }

        [Test]
        public void ALongFigureWidensItsColumn_AndIsNeverCut()
        {
            var row = Row("1");
            Draw(row);
            var figure = Table.Shown.Single();
            StringAssert.StartsWith("good 1 | 40 cr a tonne | 5,000 t | Occator Water & Propellant | Buy 25 1,000 cr", figure);
            var head = _root.GetComponentsInChildren<Text>(true).Single(text => text.text == "ON OFFER").rectTransform;
            float before = head.offsetMax.x - head.offsetMin.x;
            row.Cells[2].Words = "1,240,000,000 crew-days";
            Draw(row);
            StringAssert.Contains("1,240,000,000 crew-days", Table.Shown.Single());
            Assert.AreEqual(23f * 8f, head.offsetMax.x - head.offsetMin.x);
            Assert.Greater(23f * 8f, before);
        }

        // ---- A row that can be picked -----------------------------------------------------------------------

        private TacSimKitTableRow Pickable(string id, bool isPicked = false)
        {
            var row = Row(id);
            row.Open = () => _opened.Add(id);
            row.IsPicked = isPicked;
            row.Cells[2] = new TacSimKitCell { Parts = new (string, Action)[] { ($"link {id}", () => _opened.Add($"link {id}")) } };
            return row;
        }

        private Image FillOf(string key) => Table.OpenOf(key).transform.parent.Find("Fill").GetComponent<Image>();

        [Test]
        public void APressOnARowPicksIt_AndNotOnItsLinkOrItsAct()
        {
            Draw(Pickable("1"), Pickable("2"), Row("3"));
            Wait();
            Table.OpenOf("2").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "2" }, _opened);
            Assert.IsNull(Table.OpenOf("3"), "a row that opens nothing takes no press");
            Table.LinkOf("1", "link 1").onClick.Invoke();
            Press("1");
            CollectionAssert.AreEqual(new[] { "2", "link 1" }, _opened);
            // It lies under the link and the act, and is as large as the row.
            var takes = (RectTransform)Table.OpenOf("1").transform;
            Assert.Less(takes.GetSiblingIndex(), Table.LinkOf("1", "link 1").transform.GetSiblingIndex());
            Assert.Less(takes.GetSiblingIndex(), Table.ButtonOf("1").Root.GetSiblingIndex());
            Assert.AreEqual(((RectTransform)takes.parent).sizeDelta, takes.sizeDelta);
        }

        [Test]
        public void ARowThatHasJustMovedTakesNoPress()
        {
            Draw(Pickable("1"), Pickable("2"));
            Wait();
            Draw(Pickable("0"), Pickable("1"), Pickable("2"));
            Table.OpenOf("1").onClick.Invoke();
            CollectionAssert.IsEmpty(_opened);
            Wait();
            Table.OpenOf("1").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "1" }, _opened);
        }

        [Test]
        public void ThePickedRowKeepsItsLookOverAFeed_AndLiesOverTheQuest()
        {
            var quest = Pickable("1", isPicked: true);
            quest.IsOfQuest = true;
            Draw(quest, Pickable("2"));
            Assert.AreEqual((true, TacSimPalette.SelectedFill), (FillOf("1").gameObject.activeSelf, FillOf("1").color));
            Assert.IsFalse(FillOf("2").gameObject.activeSelf);
            int written = Table.WrittenRows;
            Draw(quest.Copy(), Pickable("2"));
            Assert.AreEqual(written, Table.WrittenRows, "the same rows are not written again");
            Assert.IsTrue(FillOf("1").gameObject.activeSelf);
            Draw(Pickable("1"), Pickable("2", isPicked: true));
            Assert.IsFalse(FillOf("1").gameObject.activeSelf);
            Assert.AreEqual(TacSimPalette.SelectedFill, FillOf("2").color);
            Table.OpenOf("1").GetComponent<TacSimLogTouch>().OnPointerEnter(null);
            Assert.AreEqual((true, TacSimPalette.Raised(0.05f)), (FillOf("1").gameObject.activeSelf, FillOf("1").color));
            Table.OpenOf("1").GetComponent<TacSimLogTouch>().OnPointerExit(null);
            Assert.IsFalse(FillOf("1").gameObject.activeSelf);
        }

        [Test]
        public void ACellCanHaveASmallLineOverIt_AndAFigureUnderIt()
        {
            var row = Row("1");
            row.Cells[1] = new TacSimKitCell { First = "about", Words = "4,340 cr", IsFigure = true, Second = "50 t of something long that is a figure", SecondIsFigure = true };
            Draw(row);
            StringAssert.Contains("good 1 | about | 4,340 cr | 50 t of something long that is a figure", Table.Shown.Single());
            var words = Table.ButtonOf("1").Root.parent.GetComponentsInChildren<Text>().ToDictionary(text => text.text, text => text.rectTransform);
            float Top(string says) => -words[says].offsetMax.y;
            Assert.AreEqual((16f, 33f), (Top("4,340 cr") - Top("about"), Top("50 t of something long that is a figure") - Top("about")));
            Assert.AreEqual(39f * 8f, words["50 t of something long that is a figure"].sizeDelta.x, "it is never cut and never wraps");
        }

        [Test]
        public void ShowScrollsNoFartherThanItTakes()
        {
            Draw(Enumerable.Range(0, 30).Select(i => Pickable($"{i}")).ToArray());
            float high = Table.PlaceOf("0").Value.Height, room = Room - TacSimKitTable.HeadHeight;
            _list.Show("2");
            Assert.AreEqual(0f, _list.Down, "it is in sight");
            _list.Show("20");
            Assert.AreEqual(21f * high - room, _list.Down);
            _list.Show("19");
            Assert.AreEqual(21f * high - room, _list.Down);
            _list.Show("3");
            Assert.AreEqual(3f * high, _list.Down);
            _list.Show("none");
            Assert.AreEqual(3f * high, _list.Down);
        }

        [Test]
        public void AMenuOpensBesideAThing_WholeInItsRoom_WithAHead()
        {
            var parent = TacSimBarParts.Box(_root.transform, "Sky");
            var menu = new TacSimKitMenu(parent, "Dot", null, _opened.Add, countsAside: true);
            var bodies = new[] { new TacSimKitChoice("ceres", "Ceres", "you are here"), new TacSimKitChoice("kirkwood", "Kirkwood", "no port") };
            Assert.AreEqual(string.Empty, menu.Shown);
            menu.Open(new Vector2(500f, 540f), new Rect(0f, 0f, 560f, 560f), "2 bodies share this dot", bodies, "ceres");
            Assert.AreEqual("2 BODIES SHARE THIS DOT\n✓ Ceres | you are here\nKirkwood | no port", menu.Shown);
            var root = menu.Root;
            Assert.AreEqual((560f, 560f), (root.anchoredPosition.x + root.sizeDelta.x, -root.anchoredPosition.y + root.sizeDelta.y));
            Assert.GreaterOrEqual(root.sizeDelta.x, TacSimKitMenu.Least);
            menu.Open(new Vector2(100f, 50f), new Rect(0f, 0f, 560f, 560f), null, bodies, null);
            Assert.AreEqual(new Vector2(100f, -50f), root.anchoredPosition);
            Assert.AreEqual("Ceres | you are here\nKirkwood | no port", menu.Shown);
            Named("Dot_kirkwood").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "kirkwood" }, _opened);
            Assert.IsFalse(menu.IsOpen);
            Assert.IsFalse(menu.Leave());
        }

        // ---- The part before the act ------------------------------------------------------------------------

        private sealed class Amount : ITacSimKitPart
        {
            internal readonly Button Plus;
            internal object Shows;
            public Amount(Transform into, Action<Amount> press)
            {
                Root = TacSimBarParts.Box(into, "Amount");
                Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
                Root.sizeDelta = new Vector2(Width, 30f);
                Plus = TacSimBarParts.Flat(Root, "Plus", () => press(this));
            }
            public RectTransform Root { get; }
            public float Width => 92f;
            public void Show(object what) => Shows = what;
        }

        [TestCase(1)]
        [TestCase(95)]
        public void TenPressesOnPlus_MoveNeitherTheAmountNorItsButton(int from)
        {
            int amount = from;
            void Again()
            {
                TacSimKitTableRow At(string id, int now, int price)
                {
                    var row = Row(id, Buy(id, now, price));
                    row.Part = now;
                    row.Widest = new[] { Buy(id, 380, price) };
                    return row;
                }
                Draw(new TacSimKitTableRow { Key = "shop", Group = "Ice and fuel", Acts = new[] { new TacSimAct { Label = "Open shop", Local = () => { } } } },
                    At("65", amount, 97), Row("66", Buy("66", 1)), At("67", 25, 4000));
            }
            Table.MakePart = into => new Amount(into, _ =>
            {
                amount++;
                Again();
            });
            Again();
            var part = (Amount)Table.PartOf("65");
            var stood = (part.Root.anchoredPosition, PlaceOf("65"));
            string price = Table.ButtonOf("65").Says;
            Assert.AreEqual(Width - 312f + 12f, part.Root.anchoredPosition.x, "20 behind the figure before it, with the air of that column");
            Assert.AreEqual(Width - 312f + 12f + 92f + 6f, stood.Item2.x, "the button begins 6 behind it");
            for (int i = 0; i < 10; i++)
            {
                part.Plus.onClick.Invoke();
                Assert.AreEqual(stood, (part.Root.anchoredPosition, PlaceOf("65")), $"after {i + 1} presses");
                Assert.AreSame(part, Table.PartOf("65"));
                Assert.AreEqual(amount, part.Shows);
            }
            Assert.Greater(Table.ButtonOf("65").Says.Length, price.Length, "the price got longer meanwhile");
            Assert.AreEqual((stood.Item2.x, stood.Item2.z), (PlaceOf("66").x, PlaceOf("66").z), "a row without a part has its button at the same place");
            Assert.AreEqual((stood.Item2.x, stood.Item2.z), (PlaceOf("67").x, PlaceOf("67").z), "and one with a higher price");
            Assert.Less(PlaceOf("shop").z, 100f, "the act of a group keeps its own width");
            Assert.IsNull(Table.PartOf("66"));
        }

        /// <summary>A key in a field of a row changes that row alone, and the others are not even looked at.</summary>
        [Test]
        public void OneRowCanBeDrawnAlone_AndSaysSoWhenThatChangesMore()
        {
            Table.MakePart = into => new Amount(into, _ => { });
            TacSimKitTableRow At(string id, int amount, string under = null)
            {
                var row = Row(id, Buy(id, amount));
                (row.Part, row.Under, row.Widest) = (amount, under, new[] { Buy(id, 380) });
                return row;
            }
            Draw(At("1", 5), At("2", 5));
            int written = Table.WrittenRows, drawn = _list.Drawings;
            var stood = (PlaceOf("1"), PlaceOf("2"));
            Assert.IsTrue(_list.DrawRow(At("1", 12)));
            Assert.AreEqual((written + 1, drawn, 12), (Table.WrittenRows, _list.Drawings, ((Amount)Table.PartOf("1")).Shows));
            StringAssert.StartsWith("Buy 12 ", Table.ButtonOf("1").Says);
            Assert.AreEqual(stood, (PlaceOf("1"), PlaceOf("2")));
            Assert.IsFalse(_list.DrawRow(At("1", 12, "a sentence under it")), "the next row stands lower then");
            Assert.IsFalse(_list.DrawRow(At("3", 12)), "it is not there");
            var wider = At("2", 5);
            wider.Cells[1].Words = "1,234,567,890,123,456";
            Assert.IsFalse(_list.DrawRow(wider), "a column gets wider then");
        }

        [Test]
        public void APartIsUsedAgainForAnotherRow_AndShowsNothingOfTheOldOne()
        {
            Table.MakePart = into => new Amount(into, _ => { });
            TacSimKitTableRow At(string id, object part)
            {
                var row = Row(id);
                row.Part = part;
                return row;
            }
            Draw(At("1", 5));
            var part = (Amount)Table.PartOf("1");
            Draw(At("2", null));
            Assert.AreSame(part, Table.PartOf("2"));
            Assert.IsNull(part.Shows);
            Draw(At("3", 5));
            Assert.AreEqual(5, ((Amount)Table.PartOf("3")).Shows);
        }

        [Test]
        public void WhenThereIsNoRoomForBoth_ThePriceGoes_AndNeverALetterOfTheName()
        {
            Table.MakePart = into => new Amount(into, _ => { });
            var short_ = new TacSimAct { Id = "#1:buy", Label = "Short 104,200 cr", Price = "120,000 cr", IsIncome = false };
            var row = Row("1", short_);
            row.Widest = new[] { Buy("1", 1) };
            Draw(row);
            Assert.AreEqual("Short 104,200 cr", Table.ButtonOf("1").Says);
            Assert.AreEqual(TacSimKitState.Off, Table.ButtonOf("1").State);
            short_.Label = "Short 1 cr";
            short_.Price = "8 cr";
            Draw(row);
            Assert.AreEqual("Short 1 cr 8 cr", Table.ButtonOf("1").Says);
            // Elsewhere the price stays and the name gives way.
            var wide = new TacSimKitButton(_root.transform, "Wide", null, _desk, TacSimKitButton.Wide);
            wide.Show(new TacSimAct { Label = "Sell 30 t metal concentrate", Price = "+8,400 cr", Command = "x" });
            wide.LayOut(200f);
            StringAssert.EndsWith("+8,400 cr", wide.Says);
            StringAssert.Contains("…", wide.Button.GetComponentInChildren<Text>().text);
        }

        // ---- The second press -------------------------------------------------------------------------------

        [Test]
        public void TheDeedStandsUnderItsRow_AndTheButtonStaysInPlace()
        {
            Draw(Row("1"), Row("2"), Row("3"));
            Wait();
            var (first, second) = (PlaceOf("1"), PlaceOf("2"));
            Press("1");
            Assert.AreEqual(first, PlaceOf("1"));
            StringAssert.EndsWith("Confirm 1,000 cr | Press again to send: buys 25 t", Table.Shown[0]);
            var armed = Table.Armed.Value;
            Assert.AreEqual(("1", 0f), (armed.Key, armed.Top));
            Assert.AreEqual(44f + 17f + 8f, armed.Height);
            Assert.AreEqual(second.y + 25f, PlaceOf("2").y);
            var line = _root.GetComponentsInChildren<Text>(true).Single(text => text.text.StartsWith("Press again")).rectTransform.parent as RectTransform;
            Assert.AreEqual(Width - 8f, line.anchoredPosition.x + line.sizeDelta.x, "at the right edge");
            // The act that waits goes with its second press at once, and the one that came under the mouse does not.
            Press("2");
            CollectionAssert.IsEmpty(_sent);
            Press("1");
            CollectionAssert.AreEqual(new[] { "+market/buy #1=25" }, _sent);
            Assert.AreEqual(first, PlaceOf("1"));
            Assert.AreEqual("Sent", Table.ButtonOf("1").Says);
            Assert.AreEqual(second, PlaceOf("2"));
        }

        [Test]
        public void AnActThatFellBackByItself_CanBePressedAgainAtOnce()
        {
            Draw(Row("1"), Row("2"));
            Wait();
            Press("1");
            Time.unscaledTime += TacSimSecondPress.WindowSeconds + 1f;
            TacSimSecondPress.Tick();
            Assert.AreEqual(TacSimKitState.Rest, Table.ButtonOf("1").State);
            Press("2");
            Assert.AreEqual(TacSimKitState.Rest, Table.ButtonOf("2").State, "it came up under the mouse");
            Press("1");
            Assert.AreEqual(TacSimKitState.Armed, Table.ButtonOf("1").State, "it has not moved");
        }

        [Test]
        public void ALongHeadOverTheNames_TakesNothingFromTheOtherColumns()
        {
            var columns = Sale();
            columns[0].Head = string.Join(" ", Enumerable.Repeat("a very long head", 6));
            _list = List(columns, TacSimKitTable.Tall);
            Draw(Row("1"));
            var head = _root.GetComponentsInChildren<Text>(true).Last(text => text.text == "PRICE").rectTransform;
            Assert.AreEqual(213f - 16f, head.sizeDelta.x);
        }

        [Test]
        public void AnotherSentenceBehindTheDeed_DoesNotDropTheWait()
        {
            var row = Row("1");
            row.Then = "Then 1,500 cr stay.";
            Draw(row);
            StringAssert.DoesNotContain("1,500", Table.Shown[0]);
            Wait();
            Press("1");
            StringAssert.EndsWith("Press again to send: buys 25 t. Then 1,500 cr stay.", Table.Shown[0]);
            row.Then = "Then 1,400 cr stay.";
            Draw(row);
            Assert.AreEqual(TacSimKitState.Armed, Table.ButtonOf("1").State);
            StringAssert.EndsWith("Then 1,400 cr stay.", Table.Shown[0]);
            Press("1");
            Assert.AreEqual(1, _sent.Count);
        }

        [Test]
        public void ReasonsAndRefusalsStandWholeUnderTheRow_AndTheWayOutIsSaidOnce()
        {
            var off = Row("1", TacSimAct.Off("Sell 1", "It is sealed."), TacSimAct.Off("Sell all", "It is sealed."));
            var refused = Row("2");
            (refused.Under, refused.IsRefused) = ("No good goes by that name; the goods are " + string.Join(", ", Enumerable.Repeat("metals", 40)) + ".", true);
            Draw(off, refused);
            StringAssert.EndsWith("Sell 1 | Sell all | It is sealed.", Table.Shown[0], "two acts have one reason");
            StringAssert.EndsWith(refused.Under, Table.Shown[1]);
            Assert.Greater(_list.ContentHeight, 44f + 25f + 44f + 3f * 17f);
            _whyNot = "Reconnecting. Nothing can be sent now.";
            _desk.Tick();
            Assert.AreEqual(1, _list.Shown.Split('\n').Count(line => line == _whyNot));
            Assert.IsTrue(Table.Shown.All(row => !row.Contains(_whyNot)));
            Assert.IsFalse(Table.ButtonOf("2").Button.interactable);
        }

        // ---- What does not move -----------------------------------------------------------------------------

        [Test]
        public void AFeedThatSaysTheSame_WritesNothing_AndTheLightStaysUnderTheMouse()
        {
            TacSimKitTableRow[] Rows(Action press) => Enumerable.Range(1, 20).Select(i =>
            {
                var row = Row($"{i}", Buy($"{i}"), new TacSimAct { Id = $"#{i}:look", Label = "Look", Local = press });
                row.Cells[0].Parts = new (string, Action)[] { ("Ceres", press), (" → ", null), ("Stickney", press) };
                return row;
            }).ToArray();
            Draw(Rows(() => _opened.Add("old")));
            Assert.AreEqual(20, Table.WrittenRows);
            Wait();
            var button = Table.ButtonOf("3", 1).Button;
            button.GetComponent<TacSimKitTouch>().OnPointerEnter(null);
            var lit = SkinOf(button);
            Assert.AreEqual(TacSimPalette.Raised(0.10f), lit.Fill);

            var switched = new List<string>();
            HearSwitches(one => switched.Add(one.name));
            Draw(Rows(() => _opened.Add("new")));
            CollectionAssert.IsEmpty(switched);
            Assert.AreEqual(20, Table.WrittenRows);
            Assert.AreEqual(lit, SkinOf(button));
            // What the buttons call is of the new rows all the same, and nothing holds them.
            button.onClick.Invoke();
            Table.LinkOf("3", "Ceres").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "new", "new" }, _opened);

            var rows = Rows(() => { });
            rows[6].Cells[1].Words = "41";
            Draw(rows);
            Assert.AreEqual(21, Table.WrittenRows, "one price has changed");
            CollectionAssert.IsEmpty(switched);
            Assert.AreEqual(lit, SkinOf(button));
        }

        [Test]
        public void ALinkUnderThePointerStaysLight_WhenItsRowIsWrittenAnew()
        {
            var row = Row("1");
            row.Cells[0].Parts = new (string, Action)[] { ("Ceres", () => { }), (" and others", null) };
            Draw(row);
            var link = Table.LinkOf("1", "Ceres");
            var inks = new[] { link.GetComponentInChildren<Text>().color, link.GetComponentsInChildren<Image>().Single(one => one.name == "Underline").color };
            void Are(Color ink, string price)
            {
                row.Cells[1].Words = price;
                Draw(row);
                Assert.AreEqual((ink, ink), (link.GetComponentInChildren<Text>().color, link.GetComponentsInChildren<Image>().Single(one => one.name == "Underline").color), price);
            }
            CollectionAssert.AreEqual(new[] { TacSimPalette.Cyan, TacSimPalette.Cyan }, inks);
            link.GetComponent<TacSimLogTouch>().OnPointerEnter(null);
            Are(TacSimPalette.CyanLight, "41");
            link.GetComponent<TacSimLogTouch>().OnPointerExit(null);
            Are(TacSimPalette.Cyan, "42");
            // It was no link for a while, and the pointer has left it meanwhile.
            link.GetComponent<TacSimLogTouch>().OnPointerEnter(null);
            row.Cells[0].Parts = new (string, Action)[] { ("Ceres", null), (" and others", null) };
            Draw(row);
            link.GetComponent<TacSimLogTouch>().OnPointerExit(null);
            row.Cells[0].Parts = new (string, Action)[] { ("Ceres", () => { }), (" and others", null) };
            Are(TacSimPalette.Cyan, "43");
        }

        private static TacSimSkin SkinOf(Button button) => button.GetComponent<TacSimChrome>().SkinFor(button.GetComponent<Image>().color, 100f, 30f);

        [Test]
        public void TheOwnerCanChangeItsRowAndDrawItAgain()
        {
            var row = Row("1");
            Draw(row);
            row.Acts[0].Label = "Buy 5";
            row.Cells[0].Words = "water ice";
            Draw(row);
            StringAssert.StartsWith("water ice | ", Table.Shown[0]);
            StringAssert.Contains("Buy 5 ", Table.Shown[0]);
            row.Acts[0].Price = "777 cr";
            Draw(row);
            StringAssert.Contains("Buy 5 777 cr", Table.Shown[0]);
        }

        [Test]
        public void ARowKeepsItsButtonsInAnotherOrder()
        {
            Draw(Row("1"), Row("2"), Row("3"));
            var (one, three) = (Table.ButtonOf("1"), Table.ButtonOf("3"));
            Draw(Row("3"), new TacSimKitTableRow { Key = "1", Group = "a group with the same key" }, Row("4"), Row("4"));
            Assert.AreSame(three, Table.ButtonOf("3"));
            Assert.AreNotSame(one, Table.ButtonOf("1"));
            Assert.AreEqual(4, Table.Shown.Count, "two rows of one key are two rows");
            Assert.AreEqual("a group with the same key", Table.Shown[1]);
            CollectionAssert.AreEqual(new[] { 0f, 44f, 74f, 118f }, _list.Table.Standing.Select(row => row.Top));
            Assert.AreEqual(("1", 44f), Table.RowAt(60f));
            Assert.AreEqual(44f, Table.TopOf("1"));
            Assert.IsNull(Table.RowAt(500f));
            // The key is its name in the scene, also where another row had the same words.
            foreach (string key in new[] { "Listing_1", "Listing_2" })
            {
                Draw(new TacSimKitTableRow { Key = key, Cells = new[] { new TacSimKitCell { Words = "water ice" } } });
                Assert.AreEqual(1, _root.GetComponentsInChildren<Transform>(true).Count(one => one.name == key && one.gameObject.activeSelf), key);
            }
            Assert.IsNull(Table.TopOf("2"));
        }

        private ScrollRect Pane => _root.GetComponentsInChildren<ScrollRect>(true).Single();
        private void ScrollTo(float down) => Pane.content.anchoredPosition = new Vector2(0f, down);

        [Test]
        public void ARowAbove_MovesNothingThatThePlayerReads()
        {
            TacSimKitTableRow[] Rows(int from, int to) => Enumerable.Range(from, to - from + 1).Select(i => Row($"{i}")).ToArray();
            Draw(Rows(10, 60));
            ScrollTo(100f);
            var stood = PlaceOf("14");
            Draw(Rows(8, 60));
            Assert.AreEqual(188f, _list.Down);
            Assert.AreEqual(stood, PlaceOf("14"));
            // The first one that can be seen is gone: the next one counts.
            Draw(Rows(8, 60).Where(row => row.Key != "12").ToArray());
            Assert.AreEqual(stood, PlaceOf("14"));
            // At the very top a new row is seen.
            ScrollTo(0f);
            Draw(Rows(5, 60));
            Assert.AreEqual(0f, _list.Down);
            ScrollTo(200f);
            _list.ToTop();
            Assert.AreEqual(0f, _list.Down);
        }

        [Test]
        public void ADeedAboveThatFallsBack_LeavesTheRowUnderTheMouse()
        {
            Draw(Enumerable.Range(1, 40).Select(i => Row($"{i}")).ToArray());
            Wait();
            ScrollTo(100f);
            // The third row can be seen in part: its deed stands over the ones below.
            Press("4");
            Assert.AreEqual(100f, _list.Down);
            Wait();
            var pressed = PlaceOf("7");
            Press("7");
            Assert.AreEqual(pressed, PlaceOf("7"), "the deed of the other row is gone, and this button stays under the mouse");
            Assert.AreEqual(75f, _list.Down);
            Press("7");
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual(pressed, PlaceOf("7"));

            // Nobody presses again, and the row stays where it is as well.
            Wait();
            Press("6");
            var waits = PlaceOf("6");
            Time.unscaledTime += TacSimSecondPress.WindowSeconds + 1f;
            TacSimSecondPress.Tick();
            Assert.IsNull(Table.Armed);
            Assert.AreEqual(waits, PlaceOf("6"));
        }

        [Test]
        public void AClickThatFallsOnAnotherRow_GoesToNothing()
        {
            TacSimAct Sell(string id) => new TacSimAct { Id = $"#{id}:sell", Label = "Sell all", Command = $"+market/sell {id}=all" };
            Draw(Row("1", Sell("1")), Row("2", Sell("2")));
            Assert.IsTrue(_desk.IsHeld, "all of it is new under the mouse");
            Wait();
            Press("1");
            Assert.AreEqual(1, _sent.Count);
            // The lot is gone, and the next one lies there now.
            Draw(Row("2", Sell("2")));
            Press("2");
            Assert.AreEqual(1, _sent.Count);
            Wait();
            Press("2");
            Assert.AreEqual(2, _sent.Count);

            // A feed that moves nothing holds nothing, and neither does a further page below what can be seen.
            var many = Enumerable.Range(2, 20).Select(i => Row($"{i}", Sell($"{i}"))).ToArray();
            Draw(many);
            Wait();
            Draw(many.Concat(new[] { Row("99", Sell("99")) }).ToArray());
            Assert.IsFalse(_desk.IsHeld);
            // After the player scrolled a feed holds nothing either.
            ScrollTo(200f);
            Draw(many);
            Assert.IsFalse(_desk.IsHeld);
            Draw(many.Skip(6).ToArray());
            Assert.IsTrue(_desk.IsHeld, "the pane cannot keep the place that it had");
        }

        [Test]
        public void AClickOnANoticeThatHasGone_SellsNothing()
        {
            var rows = Enumerable.Range(1, 30).Select(i => Row($"{i}", new TacSimAct { Id = $"#{i}:sell", Label = "Sell 25", Command = $"+market/sell {i}=25" })).ToArray();
            void Shows(string trouble) => _list.Draw(Data(trouble), rows, "Nothing.");
            // One of them lies wholly behind the notice, and one in part.
            foreach (float down in new[] { 440f, 410f })
            {
                Shows(null);
                ScrollTo(down);
                Wait();
                Shows("No answer from the game.");
                Assert.IsFalse(_desk.IsHeld, "it only covers rows");
                Shows("No answer from the game.");
                Shows(null);
                Assert.AreEqual(down, _list.Down, "the rows stay where they are");
                Assert.IsTrue(_desk.IsHeld, "a button lies now where the notice was");
                Press("11");
                CollectionAssert.IsEmpty(_sent);
                Wait();
                Shows(null);
                Assert.IsFalse(_desk.IsHeld);
            }
            // The same for the words of a connection that is back, also when they hid the button but for its last two units.
            _whyNot = "Reconnecting. Nothing can be sent now.";
            _desk.Tick();
            float notice = ((RectTransform)_root.GetComponentsInChildren<Transform>(true).Single(one => one.name == "ListNotices")).sizeDelta.y;
            Assert.Less(notice, 44f, "no button lies behind it whole");
            ScrollTo(_list.Down + PlaceOf("11").y + 28f);
            Shows(null);
            Wait();
            _whyNot = null;
            _desk.Tick();
            Assert.AreEqual(notice - 28f, PlaceOf("11").y, "it stands where it stood");
            Press("11");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AListThatIsPutElsewhereOnTheScreen_HoldsThePresses()
        {
            void At(float x, float y)
            {
                _list.Place(x, y, Width, Room);
                Draw(Row("1"), Row("2"), Row("3"));
            }
            At(0f, 0f);
            Wait();
            foreach (var (x, y) in new[] { (0f, 44f), (0f, 0f), (40f, 0f) })
            {
                At(x, y);
                Assert.IsTrue(_desk.IsHeld, $"{x} {y}");
                Wait();
                At(x, y);
                Assert.IsFalse(_desk.IsHeld, $"{x} {y}");
            }
        }

        [Test]
        public void ALinkWaitsToo_WhenRowsMoved()
        {
            var row = Row("1");
            row.Cells[0].Parts = new (string, Action)[] { ("Ceres", () => _opened.Add("ceres")) };
            Draw(row);
            Table.LinkOf("1", "Ceres").onClick.Invoke();
            CollectionAssert.IsEmpty(_opened);
            Wait();
            Table.LinkOf("1", "Ceres").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ceres" }, _opened);
        }

        // ---- What a row can have ----------------------------------------------------------------------------

        [Test]
        public void TwoActsStandSideBySide_AndAnUnknownOneIsDashed()
        {
            var all = new TacSimAct { Id = "all", Label = "Sell all", Command = "a", Price = "+12,000 cr", IsIncome = true, GoesOnce = true };
            var unknown = new TacSimAct { Id = "one", Label = "Sell 1", IsUnknown = true };
            Draw(Row("1", unknown, all));
            Wait();
            var (left, right) = (PlaceOf("1", 0), PlaceOf("1", 1));
            Assert.AreEqual(Width - 8f, right.x + right.z);
            Assert.AreEqual(right.x - 6f, left.x + left.z);
            Assert.AreEqual(TacSimKitState.Unknown, Table.ButtonOf("1", 0).State);
            Press("1", 1);
            Assert.AreEqual("Sent", Table.ButtonOf("1", 1).Says);
            Assert.AreEqual((left, right), (PlaceOf("1", 0), PlaceOf("1", 1)), "one that has gone is as wide as before");
            Assert.IsNull(Table.ButtonOf("1", 2));
            Assert.IsNull(Table.ButtonOf("2"));
        }

        [Test]
        public void ASentenceStandsInPlaceOfTheFigures_AndLinksWrapWithoutBeingCut()
        {
            var columns = new[]
            {
                new TacSimKitColumn { Head = "Good · run", Least = 212f, Grows = true }, new TacSimKitColumn { Head = "Load", Least = 100f, IsRight = true },
                new TacSimKitColumn { Head = "Flight", Least = 100f, IsRight = true }, new TacSimKitColumn { Head = "Where else it sells", Least = 240f }, new TacSimKitColumn { Least = 88f },
            };
            var list = List(columns, TacSimKitTable.Low);
            const string no = "No route from Ceres Freeport, so no flight and nothing to work out.";
            var run = new TacSimKitTableRow
            {
                Key = "run", Dot = true, Acts = new[] { new TacSimAct { Id = "plan", Label = "Load plan", Local = () => _opened.Add("plan") } },
                Cells = new[]
                {
                    new TacSimKitCell { IsStrong = true, Parts = new (string, Action)[] { ("Ceres", () => _opened.Add("ceres")), (" → ", null), ("Stickney", () => _opened.Add("stickney")) } },
                    new TacSimKitCell { Words = no, Ink = TacSimKitInk.Quiet, Span = 2 },
                    null,
                    new TacSimKitCell { IsStacked = true, Parts = new (string, Action)[] { ("Stickney 280 cr, takes 2,142", () => _opened.Add("280")), ("Voltaire Anchorage 190 cr, takes 12,900 in all", null) } },
                },
            };
            var low = new TacSimKitTableRow { Key = "low", Dot = false, IsOfQuest = true, Cells = new[] { new TacSimKitCell { Words = "metal ore" } } };
            list.Draw(Data(), new[] { run, low }, "Nothing.");
            Assert.AreEqual($"Ceres → Stickney | {no} | Stickney 280 cr, takes 2,142 / Voltaire Anchorage 190 cr, takes 12,900 in all | Load plan", list.Table.Shown[0]);
            Assert.AreEqual("metal ore", list.Table.Shown[1]);
            // 67 letters of 8 in 184 units are four lines of 16. The second buyer has two lines.
            Assert.AreEqual(4f * 16f + 11f, list.Table.Standing[0].Height);
            Assert.AreEqual(TacSimKitTable.Low, list.Table.Standing[1].Height);
            Assert.IsTrue(list.Table.ButtonOf("run").Root.sizeDelta.y == TacSimKitButton.InTable);
            var sentence = _root.GetComponentsInChildren<Text>(true).Single(text => text.text == no).rectTransform;
            // "Load plan" needs 96 there with 8 a letter.
            Assert.AreEqual(1066f - 96f - 240f - 200f + 8f, sentence.offsetMin.x);
            Assert.AreEqual(200f - 16f, sentence.sizeDelta.x);
            Assert.AreEqual(TextAnchor.UpperLeft, sentence.GetComponent<Text>().alignment, "a sentence begins at the left, also where figures stand at the right");
            Wait();
            foreach (string link in new[] { "Ceres", "Stickney", "Stickney 280 cr, takes 2,142" }) list.Table.LinkOf("run", link).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ceres", "stickney", "280" }, _opened);
            Assert.IsNull(list.Table.LinkOf("run", "Voltaire Anchorage 190 cr, takes 12,900 in all"));
            var lines = _root.GetComponentsInChildren<Image>(true).Where(one => one.name == "Underline" && one.gameObject.activeSelf).ToList();
            Assert.AreEqual(3, lines.Count);
            Assert.IsTrue(lines.All(line => line.color.Equals(TacSimPalette.Cyan)));

            var marks = new[] { "Dot", "Diamond" }.Select(name => _root.GetComponentsInChildren<Image>(true).Where(one => one.name == name && one.gameObject.activeSelf).ToList()).ToList();
            CollectionAssert.AreEqual(new[] { TacSimBarParts.Of(TacSimBarParts.Shape.Dot), TacSimBarParts.Of(TacSimBarParts.Shape.Ring) }, marks[0].Select(dot => dot.sprite));
            Assert.AreEqual(1, marks[1].Count);
            Assert.IsTrue(_root.GetComponentsInChildren<Image>(true).Single(one => one.name == "Fill" && one.gameObject.activeSelf).color.Equals(TacSimPalette.QuestFill));
        }

        [Test]
        public void ANameWraps_AndTheRowGetsHigher()
        {
            var row = Row("1");
            row.Cells[0].Words = "anti-armor missiles, canistered, of the second series, for the long launcher of the Belt Gunnery";
            row.Second = "Occator Water & Propellant · Stickney 280, takes 2,142 · Aitken 270, takes 800 · Voltaire 190, takes 900 · Ligeia 760, takes 720 · #65";
            Draw(row);
            StringAssert.StartsWith(row.Cells[0].Words, Table.Shown[0]);
            StringAssert.Contains(row.Second, Table.Shown[0]);
            // 96 letters on lines of 354, and 134 on lines of 738.
            Assert.AreEqual(3f * 17f + 2f * 16f + 11f, _list.ContentHeight);
        }

        [Test]
        public void AGroupHasItsNameWhatStandsBesideIt_AndAnAct()
        {
            var group = new TacSimKitTableRow
            {
                Key = "minerals", Group = "Minerals and finds", Aside = "22 bids at the Registry & Co-op Desk",
                Acts = new[] { new TacSimAct { Id = "open", Label = "Open shop", Local = () => _opened.Add("shop") } },
            };
            Draw(group, Row("1"));
            Assert.AreEqual("Minerals and finds | 22 bids at the Registry & Co-op Desk | Open shop", Table.Shown[0]);
            Assert.AreEqual(TacSimKitTable.GroupHeight, Table.TopOf("1"));
            Assert.AreEqual(TacSimKitButton.InGroup, Table.ButtonOf("minerals").Root.sizeDelta.y);
            Wait();
            Press("minerals");
            CollectionAssert.AreEqual(new[] { "shop" }, _opened);
            group.Aside = string.Join(" ", Enumerable.Repeat("a long note about this good", 8));
            Draw(group, Row("1"));
            StringAssert.Contains(group.Aside, Table.Shown[0]);
            Assert.Greater(Table.TopOf("1"), TacSimKitTable.GroupHeight, "it wraps, and is not cut");
            // Its name can be a link.
            group.Cells = new[] { new TacSimKitCell { IsStrong = true, Parts = new (string, Action)[] { ("Minerals and finds", () => _opened.Add("name")) } } };
            Draw(group, Row("1"));
            StringAssert.StartsWith("Minerals and finds | a long", Table.Shown[0]);
            Wait();
            Table.LinkOf("minerals", "Minerals and finds").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "shop", "name" }, _opened);
        }

        // ---- The list around it -----------------------------------------------------------------------------

        [Test]
        public void TheHeadOfTheColumnsStandsInEachState_AndWhatIsWrongStandsUnderIt()
        {
            string[] head = { "FOR SALE, BY SHOP", "PRICE", "ON OFFER", "LOT OF 25" };
            void Is(PortSectionView view, IReadOnlyList<TacSimKitTableRow> rows, params string[] words)
            {
                _list.Draw(view, rows, "No listings match the current search.", new TacSimAct { Id = "all", Label = "Show all", Local = () => _opened.Add("all") });
                CollectionAssert.AreEqual(head.Concat(words), _list.Shown.Split('\n'));
            }
            Is(PortSectionView.Loading, null, "Loading...");
            Is(PortSectionView.NotHere, null, "There is nothing here for you.");
            Is(new PortSectionView(PortSectionState.NoAnswer, trouble: "No answer from the game."), null, "No answer from the game.", "Try again");
            Is(new PortSectionView(PortSectionState.Refused, trouble: "Too many requests."), null, "Too many requests.", "Try again");
            Is(Data(), null, TacSimFeedWords.UnknownList);
            Is(Data(), new TacSimKitTableRow[0], "No listings match the current search.", "Show all");
            Wait();
            _root.GetComponentsInChildren<Button>(true).Single(one => one.name == "ListEmptyAct").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "all" }, _opened);

            // The notice does not scroll away with the rows, and the rows do not jump when it comes.
            var many = Enumerable.Range(1, 40).Select(i => Row($"{i}")).ToArray();
            _list.Draw(Data(), many, "Nothing.");
            ScrollTo(300f);
            var stood = PlaceOf("9").y + 28f;
            _list.Draw(Data("No answer from the game."), many, "Nothing.");
            StringAssert.Contains("This may be out of date. No answer from the game.", _list.Shown);
            var notices = (RectTransform)_root.GetComponentsInChildren<Transform>(true).Single(one => one.name == "ListNotices");
            Assert.IsTrue(notices.gameObject.activeSelf);
            Assert.AreEqual(48f, notices.sizeDelta.y);
            Assert.AreEqual(stood, PlaceOf("9").y + 28f + 48f);
            Assert.AreEqual(TacSimKitRows.OldAlpha, _root.GetComponentsInChildren<CanvasGroup>(true).Single().alpha);
            Assert.AreEqual(Room - 28f - 48f, ((RectTransform)Pane.transform).sizeDelta.y);
            _list.Draw(Data(), many, "Nothing.");
            Assert.IsFalse(notices.gameObject.activeSelf);
            Assert.AreEqual(stood, PlaceOf("9").y + 28f);
        }

        [Test]
        public void AListThatIsNotSeen_DrawsNothing_AndOnceWhenItComesBack()
        {
            Draw(Row("1"), Row("2"));
            var other = List(Sale(), TacSimKitTable.Tall);
            other.Draw(Data(), new[] { Row("8") }, "Nothing.");
            Wait();
            var box = _root.transform.GetChild(1).gameObject;
            box.SetActive(false);
            int drawn = other.Drawings;
            Press("1");
            _whyNot = "Reconnecting. Nothing can be sent now.";
            _desk.Tick();
            Assert.AreEqual(drawn, other.Drawings);
            Assert.IsTrue(other.Table.ButtonOf("8").Button.interactable, "nobody sees it");
            box.SetActive(true);
            other.Follow();
            Assert.AreEqual(drawn + 1, other.Drawings);
            Assert.IsFalse(other.Table.ButtonOf("8").Button.interactable);
            // The engine tells that it came back: a double click that opened the window does not also press what lies there.
            Wait();
            Assert.IsFalse(_desk.IsHeld);
            typeof(TacSimKitListFrame).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(box.GetComponentInChildren<TacSimKitListFrame>(), null);
            Assert.IsTrue(_desk.IsHeld);
            other.Follow();
            Assert.AreEqual(drawn + 1, other.Drawings);
            // Another size of the window is drawn as well.
            other.Place(0f, 0f, Width + 500f, Room);
            other.Follow();
            Assert.AreEqual(drawn + 2, other.Drawings);
            Assert.AreEqual(Width + 500f - 8f, other.Table.ButtonOf("8").Root.anchoredPosition.x + other.Table.ButtonOf("8").Root.sizeDelta.x);
        }

        // ---- Pills, segments, chooser -----------------------------------------------------------------------

        private Button Named(string name) => _root.GetComponentsInChildren<Button>(true).Single(one => one.name == name);
        private bool IsSeen(string name) => _root.GetComponentsInChildren<Transform>(true).Any(one => one.name == name && one.gameObject.activeInHierarchy);

        [Test]
        public void PillsAndSegments_SayWhichOneIsOn_AndTellEachPress()
        {
            var pills = new TacSimKitPills(_root.transform, "Filter", null, _opened.Add);
            var views = new[] { new TacSimKitChoice("ForSale", "For sale"), new TacSimKitChoice("InHold", "In hold", "4 lots"), new TacSimKitChoice("Spreads", "Spreads", whyOff: "no ship") };
            pills.Show(views, "ForSale");
            Assert.AreEqual(20f + 3f * 22f + 12f + 8f * (8 + 16 + 17), pills.LayOut(20f, 5f));
            CollectionAssert.AreEqual(new[] { "For sale", "In hold · 4 lots", "Spreads · no ship" }, new[] { "ForSale", "InHold", "Spreads" }.Select(id => Named($"Filter_{id}").GetComponentInChildren<Text>().text));
            Assert.IsFalse(Named("Filter_Spreads").interactable);
            Assert.AreEqual(new TacSimSkin(TacSimPalette.SelectedFill, TacSimPalette.Cyan), SkinOf(Named("Filter_ForSale")));
            Assert.AreEqual(TacSimPalette.Raised(0.30f), SkinOf(Named("Filter_InHold")).Ring);
            Named("Filter_InHold").onClick.Invoke();
            Named("Filter_ForSale").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "InHold", "ForSale" }, _opened);
            var held = Named("Filter_InHold");
            pills.Show(views.Skip(1).Take(1).ToArray(), null);
            Assert.AreSame(held, Named("Filter_InHold"));
            Assert.IsFalse(IsSeen("Filter_ForSale"));

            var lots = new TacSimKitSegments(_root.transform, "Lot", null, _opened.Add);
            lots.Show(new[] { "1", "5", "Max" }.Select(one => new TacSimKitChoice(one, one)).ToList(), "5");
            Assert.AreEqual(1000f - (6f + 3f * 22f + 4f + 8f * 5), lots.LayOut(1000f, 0f));
            Assert.AreEqual(TacSimKitSegments.Height, lots.Root.sizeDelta.y);
            Assert.AreEqual(TacSimPalette.Text, SkinOf(Named("Lot_5")).Fill);
            Assert.AreEqual(TacSimPalette.OnLight, Named("Lot_5").GetComponentInChildren<Text>().color);
        }

        [Test]
        public void AChooserOpensItsList_AndAPressBesideItOnlyClosesIt()
        {
            var canvas = _root.AddComponent<Canvas>();
            canvas.sortingOrder = 20;
            var shops = new[] { new TacSimKitChoice("all", "Whole port"), new TacSimKitChoice("ice", "Ice and fuel", "Rosalind Qureshi-Mbeki"), new TacSimKitChoice("ore", "Metals and ore", "Margit", "closed") };
            var chooser = new TacSimKitChooser(_root.transform, "Shop", null, _opened.Add);
            chooser.Show(shops, "all");
            float left = chooser.LayOut(800f, 10f);
            Assert.AreEqual(800f - (22f + 80f + 8f + 14f), left);
            Assert.IsFalse(chooser.IsOpen);
            Assert.IsFalse(chooser.Leave());
            Named("Shop").onClick.Invoke();
            Assert.IsTrue(chooser.IsOpen && IsSeen("Shop_ice") && IsSeen("Shop_Beside"));
            var list = (RectTransform)Named("Shop_ice").transform.parent.parent;
            Assert.IsTrue(list.GetComponent<Canvas>().overrideSorting);
            Assert.AreEqual(21, list.GetComponent<Canvas>().sortingOrder);
            Assert.AreEqual(3f * 32f + 8f, list.sizeDelta.y);
            Assert.AreEqual(800f, left + list.anchoredPosition.x + list.sizeDelta.x, "it ends where the pill ends");
            Assert.IsFalse(Named("Shop_ore").interactable);
            StringAssert.Contains("closed", string.Join(" ", Named("Shop_ore").GetComponentsInChildren<Text>().Select(text => text.text)));

            Named("Shop_Beside").onClick.Invoke();
            Assert.IsFalse(chooser.IsOpen);
            Assert.IsFalse(IsSeen("Shop_ice"));
            CollectionAssert.IsEmpty(_opened);
            // For a moment it still takes the presses: under it can lie a button that sells.
            chooser.Follow();
            Assert.IsTrue(IsSeen("Shop_Beside"));
            Wait();
            chooser.Follow();
            Assert.IsFalse(IsSeen("Shop_Beside"));

            Named("Shop").onClick.Invoke();
            Named("Shop_ice").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ice" }, _opened);
            Assert.IsFalse(chooser.IsOpen);
            chooser.Show(shops, "ice");
            Assert.AreEqual("Ice and fuel", Named("Shop").GetComponentInChildren<Text>().text);
            chooser.Open();
            Assert.IsTrue(chooser.Leave(), "Esc");
        }

        // ---- A bold word before the words -------------------------------------------------------------------------

        [Test]
        public void ARowWithAnotherBoldWord_IsWrittenAnew()
        {
            void Draw(string lead) => _list.Draw(Data(), new[] { new TacSimKitTableRow { Key = "a", Cells = new[] { new TacSimKitCell { Lead = lead, Words = "carry it" } } } }, string.Empty);
            Draw("Haul");
            Draw("Escort");
            Assert.AreEqual("Escort carry it", _list.Table.Shown.Single());
            int written = _list.Table.WrittenRows;
            Draw("Escort");
            Assert.AreEqual(written, _list.Table.WrittenRows);
        }

        /// <summary>In CI a letter is 8 wide. What has no room behind the bold word goes on at the left edge, and all of it is there.</summary>
        [TestCase("carry it", 400f, "carry it", "")]
        [TestCase("carry it to the port", 130f, "carry it to", "the port")]
        [TestCase("Ahunafoundation to the port", 130f, "", "Ahunafoundation to the port")]
        [TestCase("", 130f, "", "")]
        public void WordsGoOnBehindABoldOne(string words, float width, string behind, string under)
        {
            var list = List(new[] { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() }, TacSimKitTable.Low);
            list.Place(0f, 0f, width + 16f, Room);
            list.Draw(Data(), new[] { new TacSimKitTableRow { Key = "a", Cells = new[] { new TacSimKitCell { Lead = "Haul", Words = words, Second = "from Ann" } } } }, string.Empty);
            Assert.AreEqual($"Haul {words}".Trim() + " | from Ann", list.Table.Shown.Single());
            var texts = _root.transform.GetComponentsInChildren<Text>().Where(text => text.gameObject.activeInHierarchy).ToList();
            var lead = texts.Single(text => text.text == "Haul").rectTransform;
            float Down(Text text) => lead.offsetMax.y - text.rectTransform.offsetMax.y;
            if (behind.Length > 0)
            {
                var first = texts.Single(text => text.text == behind);
                Assert.AreEqual((0f, 36f), (Down(first), first.rectTransform.offsetMin.x - lead.offsetMin.x));
            }
            if (under.Length > 0)
            {
                var rest = texts.Single(text => text.text.Replace('\n', ' ') == under);
                Assert.AreEqual((17f, 0f), (Down(rest), rest.rectTransform.offsetMin.x - lead.offsetMin.x));
            }
            var second = texts.Single(text => text.text == "from Ann");
            Assert.AreEqual(17f * (1 + (under.Length == 0 ? 0 : TacSimKitWords.Lines(texts.Single(text => text.text.Replace('\n', ' ') == under), under, width))), Down(second));
        }
    }

    /// <summary>The words of the trade window.</summary>
    [TestFixture]
    internal sealed class TacSimTradeWordsTests
    {
        [TestCase(5000, "t", "5,000 t")]
        [TestCase(1, "t", "1 t")]
        [TestCase(4, "box", "4 boxes")]
        [TestCase(1, "box", "1 box")]
        [TestCase(2400, "crew_day", "2,400 crew-days")]
        [TestCase(1, "crew_day", "1 crew-day")]
        [TestCase(12000, "round", "12,000 rounds")]
        [TestCase(2, "canister", "2 canisters")]
        [TestCase(0, "case", "0 cases")]
        [TestCase(3, "each", "3")]
        [TestCase(1200, "odd_unit", "1,200")]
        [TestCase(7, null, "7")]
        public void AnAmountHasItsUnit(long quantity, string unit, string says) => Assert.AreEqual(says, TacSimTradeWords.Amount(quantity, unit));

        [Test]
        public void EachUnitOfTheGoodsHasItsWords()
        {
            var units = TacSimReference.At("goods").AsObject().Keys.Select(good => TacSimReference.Text("goods", good, "unit")).Distinct().OrderBy(unit => unit).ToList();
            CollectionAssert.AreEquivalent(new[] { "t", "crew_day", "round", "box", "canister", "case", "each" }, units);
            CollectionAssert.AreEquivalent(new[] { "a tonne", "a crew-day", "a round", "a box", "a canister", "a case", "each" }, units.Select(TacSimTradeWords.PerUnit));
            Assert.AreEqual(string.Empty, TacSimTradeWords.PerUnit("odd_unit"));
            Assert.AreEqual(string.Empty, TacSimTradeWords.PerUnit(null));
        }

        [TestCase(120000, "+1,200 cr")]
        [TestCase(-3000, "\u221230 cr")]
        [TestCase(-3050, "\u221230.50 cr")]
        [TestCase(0, "0 cr")]
        public void MoneyHasItsSign(long minor, string says) => Assert.AreEqual(says, TacSimTradeWords.Signed(minor));

        [TestCase("metals", "metal concentrate", false, "metal concentrate")]
        [TestCase("metals", "metals", false, "metal concentrate")]
        [TestCase("provisions", "provisions", false, "voyage provisions")]
        [TestCase("tacsim.part.core.line", "tacsim.part.core.line", false, "line core module")]
        [TestCase("hull.tacsim.unit.dray", "hull.tacsim.unit.dray", true, "Dray-class bulk hauler")]
        [TestCase("hull.dray_p", "", true, "Dray-P prospecting hauler")]
        [TestCase("facility.refinery", "facility.refinery", true, "refinery")]
        [TestCase("facility.works", null, true, "works")]
        [TestCase("hull.tacsim.unit.unheard_of", "hull.tacsim.unit.unheard_of", true, "unknown good #65")]
        [TestCase("facility.odd_kind", "facility.odd_kind", true, "unknown good #65")]
        [TestCase("tacsim.part.weapon.odd", "Tacsim.Part.Weapon.Odd", false, "unknown good #65")]
        [TestCase(null, null, false, "unknown good #65")]
        [TestCase("metal", "metal", false, "unknown good #65")]
        public void ACodeIsNeverShown(string code, string label, bool isAsset, string name)
        {
            Assert.AreEqual(name, TacSimTradeWords.NameOf(new TacSimTradeAndShipState(), code, label, isAsset, 65));
            if (name.StartsWith("unknown")) Assert.AreEqual("unknown good", TacSimTradeWords.NameOf(null, code, label, isAsset));
        }

        [Test]
        public void APortIsItsFirstWord_WhileNoOtherMarketBeginsWithIt()
        {
            Assert.AreEqual("Stickney", TacSimTradeWords.ShortPort("stickney", "Stickney Yards", null));
            Assert.AreEqual("Ceres", TacSimTradeWords.ShortPort("ceres", null, TacSimReference.MarketPortIds));
            Assert.AreEqual("Ceres Freeport", TacSimTradeWords.ShortPort("ceres", "Ceres Freeport", new[] { "Ceres Freeport", "Ceres Low Dock" }));
            Assert.AreEqual("Voltaire", TacSimTradeWords.ShortPort("deimos", "Voltaire Anchorage", new[] { "ceres", "deimos" }));
            Assert.AreEqual("unknown port", TacSimTradeWords.ShortPort("odd_port", null, null));
        }
    }
}
