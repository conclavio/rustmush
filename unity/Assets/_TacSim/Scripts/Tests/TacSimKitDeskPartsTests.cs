using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The parts of the kit that the desks with a sidebar brought.</summary>
    [TestFixture]
    internal sealed class TacSimKitDeskPartsTests
    {
        private GameObject _root;
        private readonly List<string> _sent = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _sent.Clear();
            _root = new GameObject("KitDesk", typeof(RectTransform));
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private static Rect PlaceOf(RectTransform one) => new Rect(one.offsetMin.x, -one.offsetMax.y, one.offsetMax.x - one.offsetMin.x, one.offsetMax.y - one.offsetMin.y);
        private RectTransform Part(string name) => _root.GetComponentsInChildren<RectTransform>(true).First(one => one.name == name);
        private static void AMoment() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;

        // ---- The sidebar -----------------------------------------------------------------------------------------------

        private static TacSimKitSideGroup[] Groups(int? refining = 5, bool quest = false) => new[]
        {
            new TacSimKitSideGroup("Orders", new TacSimKitSideRow("orders", "Your orders", 1)),
            new TacSimKitSideGroup("Works", new TacSimKitSideRow("refining", "Refining", refining, quest), new TacSimKitSideRow("munitions", "Munitions", 8)),
            new TacSimKitSideGroup("Other", new TacSimKitSideRow("minds", "Minds", isLink: true)),
        };

        /// <summary>By board 9a-1: a label of 14, 5 under it, rows of 32, and 16 before the next label.</summary>
        [Test]
        public void TheSidebar_HasThePlacesOfTheBoard()
        {
            var side = new TacSimKitSidebar(_root.transform, "Side", null, _sent.Add);
            Assert.AreEqual(3 * (14f + 5f) + 4 * 32f + 2 * 16f, side.Show(Groups(), "refining"));
            Rect Of(string id) => PlaceOf((RectTransform)side.ButtonOf(id).transform);
            Assert.AreEqual(new Rect(0f, 19f, 180f, 32f), Of("orders"));
            Assert.AreEqual(new Rect(0f, 86f, 180f, 32f), Of("refining"));
            Assert.AreEqual(new Rect(0f, 118f, 180f, 32f), Of("munitions"));
            Assert.AreEqual("Orders\nYour orders 1\nWorks\n[Refining] 5\nMunitions 8\nOther\nMinds >", side.Shown);
            side.ButtonOf("munitions").onClick.Invoke();
            side.ButtonOf("minds").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "munitions", "minds" }, _sent);
        }

        [Test]
        public void ARowOfTheSidebar_KeepsItsButtonAndItsPlace_WhateverItsCountDoes()
        {
            var side = new TacSimKitSidebar(_root.transform, "Side", null, _sent.Add);
            side.Show(Groups(null), "orders");
            var button = side.ButtonOf("refining");
            var place = PlaceOf((RectTransform)button.transform);
            Assert.AreEqual(string.Empty, side.CountOf("refining"), "nobody has said how many there are, and that is never 0");
            foreach (int count in new[] { 5, 128 })
            {
                side.Show(Groups(count, quest: true), "orders");
                Assert.AreEqual((button, place, count.ToString()), (side.ButtonOf("refining"), PlaceOf((RectTransform)side.ButtonOf("refining").transform), side.CountOf("refining")));
                var texts = button.GetComponentsInChildren<Text>();
                Assert.AreEqual(170f, PlaceOf(texts[1].rectTransform).xMax, "the count ends ten before the edge");
                Assert.LessOrEqual(PlaceOf(texts[0].rectTransform).xMax, PlaceOf(texts[1].rectTransform).xMin - 8f, "a name does not run into its count");
                Assert.AreEqual(new Rect(10f, 12.5f, 7f, 7f), PlaceOf((RectTransform)button.transform.Find("Diamond")));
                StringAssert.Contains($"◆ Refining {count}", side.Shown);
            }
            side.Show(Groups().Take(1).ToList(), "orders");
            Assert.IsNull(side.ButtonOf("refining"));
            Assert.IsNull(side.CountOf("refining"));
        }

        /// <summary>The count is one that the server has said: a section with nothing in it says 0, and one that nobody has told of says nothing.</summary>
        [Test]
        public void ACountOfNothing_IsNoUnknownOne()
        {
            var side = new TacSimKitSidebar(_root.transform, "Side", null, _sent.Add);
            side.Show(Groups(0), "orders");
            Assert.AreEqual("0", side.CountOf("refining"));
            Assert.AreEqual(string.Empty, side.CountOf("minds"));
        }

        // ---- A row of a form -------------------------------------------------------------------------------------------

        [Test]
        public void TheHintOfAFormRow_StandsBesideTheControl_AndUnderItWithoutRoom()
        {
            var row = new TacSimKitFormRow(_root.transform, "Row", null);
            var control = TacSimKitChoices.Root(row.Root, "Control");
            Assert.AreEqual(36f, row.LayOut("Runs", control, 92f, "1 to 100", 5f, 7f, 400f));
            Assert.AreEqual(new Vector2(104f, 0f), control.anchoredPosition);
            Assert.AreEqual("RUNS | 1 to 100", row.Shown);
            var hint = row.Root.GetComponentsInChildren<Text>()[1];
            Assert.AreEqual(208f, PlaceOf(hint.rectTransform).x);
            // 104 for the label, 92 for the control and 12 between leave 92 of 300.
            float high = row.LayOut("Runs", control, 92f, "1 to 100", 5f, 7f, 300f);
            Assert.AreEqual((104f, 41f, 57f), (PlaceOf(hint.rectTransform).x, PlaceOf(hint.rectTransform).y, high));
            Assert.AreEqual(new Rect(5f, 7f, 300f, 57f), PlaceOf(row.Root));
            row.LayOut("Runs", control, 92f, null, 5f, 7f, 300f);
            Assert.AreEqual("RUNS", row.Shown);
        }

        // ---- The tick ---------------------------------------------------------------------------------------------------

        [Test]
        public void EachStateOfATick_HasAShapeOfItsOwn()
        {
            var tick = new TacSimKitTick(_root.transform);
            var seen = new HashSet<(bool HasMark, bool HasLine, bool IsDashed)>();
            foreach (TacSimTick state in System.Enum.GetValues(typeof(TacSimTick)))
            {
                tick.Show(state);
                var mark = tick.Root.Find(TacSimKitTick.MarkName);
                seen.Add((mark.gameObject.activeSelf, state != TacSimTick.Cannot, state == TacSimTick.Sent));
                Assert.AreEqual(state == TacSimTick.On || state == TacSimTick.Sent, mark.gameObject.activeSelf, $"{state}");
                Assert.AreEqual(new Vector2(18f, 18f), tick.Root.sizeDelta);
            }
            Assert.AreEqual(4, seen.Count);
            Assert.AreEqual(4, System.Enum.GetValues(typeof(TacSimTick)).Cast<TacSimTick>().Select(TacSimKitTick.WordsOf).Distinct().Count());
        }

        private TacSimKitTable Table(TacSimKitDesk desk)
        {
            var into = TacSimKitChoices.Root(_root.transform, "Rows");
            return new TacSimKitTable(TacSimKitChoices.Root(_root.transform, "Head"), into, null, desk, TacSimKitTable.Low)
            {
                Columns = new[] { new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Head = "Work", Grows = true }, new TacSimKitColumn() },
            };
        }

        [Test]
        public void ARowWithATick_IsWrittenAgainWhenItChanges_AndOpensAsAWhole()
        {
            var desk = new TacSimKitDesk(_sent.Add, () => null);
            var table = Table(desk);
            int picks = 0;
            TacSimKitTableRow Row(TacSimTick? tick) => new TacSimKitTableRow { Key = "job", Tick = tick, Open = tick == TacSimTick.Cannot ? (System.Action)null : () => picks++, Cells = new[] { null, new TacSimKitCell { Words = "Unjam the cannon" } } };
            table.Draw(new[] { Row(TacSimTick.Off) }, 400f, false);
            Assert.AreEqual("[ ] | Unjam the cannon", table.Shown[0]);
            var box = Part(TacSimKitTick.Name);
            Assert.AreEqual(new Rect(6f, 6f, 18f, 18f), PlaceOf(box));
            float name = PlaceOf(_root.GetComponentsInChildren<Text>().First(text => text.text == "Unjam the cannon").rectTransform).x;
            Assert.AreEqual(26f + TacSimKitTable.Side, name, "the names stand in a column of their own");
            table.OpenOf("job").onClick.Invoke();
            Assert.AreEqual(1, picks);
            int written = table.WrittenRows;
            table.Draw(new[] { Row(TacSimTick.Off) }, 400f, false);
            Assert.AreEqual(written, table.WrittenRows);
            foreach (var (state, says) in new[] { (TacSimTick.On, "[x]"), (TacSimTick.Sent, "[sent]"), (TacSimTick.Cannot, "[-]") })
            {
                table.Draw(new[] { Row(state) }, 400f, false);
                Assert.AreEqual($"{says} | Unjam the cannon", table.Shown[0]);
            }
            Assert.IsNull(table.OpenOf("job"), "a row that cannot be picked takes no press");
            table.Draw(new[] { Row(null) }, 400f, false);
            Assert.AreEqual(("Unjam the cannon", false), (table.Shown[0], box.gameObject.activeSelf));
        }

        // ---- An amount --------------------------------------------------------------------------------------------------

        private (TacSimKitAmount Box, List<(string, int)> Set) Amount(int value = 5, int most = 100)
        {
            var set = new List<(string, int)>();
            var box = new TacSimKitAmount(_root.transform, "Runs", null, (id, amount) => set.Add((id, amount)));
            box.Show("metals", value, most);
            return (box, set);
        }

        private static void Type(TacSimKitAmount box, string words)
        {
            box.Box.Number.onClick.Invoke();
            box.Input.ActivateInputField();
            box.Input.text = words;
        }

        [TestCase("12", 12)]
        [TestCase("1,200", 100)]
        [TestCase("250", 100)]
        [TestCase("0", null)]
        [TestCase("", null)]
        [TestCase("many", null)]
        public void ATypedAmount_IsTakenWhenTheFieldIsLeft_AndNeverMoreThanThereCanBe(string typed, int? taken)
        {
            var (box, set) = Amount();
            Type(box, typed);
            Assert.IsTrue(box.IsTyping);
            CollectionAssert.IsEmpty(set, "the player still types");
            box.Input.DeactivateInputField();
            Assert.AreEqual((false, (taken ?? 5).ToString()), (box.IsTyping, box.Says));
            CollectionAssert.AreEqual(taken is { } amount ? new[] { ("metals", amount) } : new (string, int)[0], set);
        }

        [Test]
        public void ATypedAmount_IsToldWithEachKey_AndDroppedWithAnotherThing()
        {
            var (box, set) = Amount();
            var typed = new List<(string, int)>();
            box.OnTyped += (id, amount) => typed.Add((id, amount));
            Type(box, "2");
            box.Input.text = "25";
            box.Input.text = "x";
            box.Input.text = "250";
            CollectionAssert.AreEqual(new[] { ("metals", 2), ("metals", 25), ("metals", 100) }, typed);
            box.Show("ice", 1, 6);
            Assert.AreEqual((false, "1"), (box.IsTyping, box.Says));
            CollectionAssert.IsEmpty(set, "what was typed was for the other one");
        }

        [Test]
        public void TheEndsOfAnAmount_TakeTheirButtonOff_AndAStepIsTakenAtOnce()
        {
            var (box, set) = Amount(1, 2);
            Assert.AreEqual((false, true), (box.Box.Less.interactable, box.Box.More.interactable));
            box.Box.More.onClick.Invoke();
            Assert.AreEqual((true, false, "2"), (box.Box.Less.interactable, box.Box.More.interactable, box.Says));
            box.Show("metals", 7, 2);
            Assert.AreEqual("2", box.Says, "one that the recipe does not take");
            box.Show("dray", 1, 1);
            Assert.AreEqual((false, false), (box.Box.Less.interactable, box.Box.More.interactable));
            CollectionAssert.AreEqual(new[] { ("metals", 2) }, set);
            Assert.AreEqual(new Vector2(92f, 30f), box.Root.sizeDelta);
        }

        // ---- A bar with its figure over it --------------------------------------------------------------------------------

        [Test]
        public void AMeterThatNobodyToldOf_IsNeitherFullNorEmpty()
        {
            var meter = new TacSimKitMeter(_root.transform, null);
            Assert.AreEqual(33f, meter.Show("Hull", null, null, null, null, 200f));
            Assert.AreEqual(("Hull unknown", true), (meter.Says, meter.IsUnknown));
            Assert.IsFalse(Part(TacSimKitMeter.FillName).gameObject.activeSelf);
            Assert.IsFalse(Part(TacSimKitMeter.MoreName).gameObject.activeSelf);
            Assert.AreEqual(new Rect(0f, 23f, 200f, 10f), PlaceOf(Part(TacSimKitMeter.TrackName)));
            // A section with no points left is told, and its track is whole.
            meter.Show("Hull", "0 of 1,350", 0f, null, null, 200f);
            Assert.AreEqual(("Hull 0 of 1,350", false, false), (meter.Says, meter.IsUnknown, Part(TacSimKitMeter.FillName).gameObject.activeSelf));
        }

        [Test]
        public void TheSecondPartOfAMeter_HasWordsOfItsOwn_OrIsNotThere()
        {
            var meter = new TacSimKitMeter(_root.transform, null);
            float high = meter.Show("Hull", "200 of 1,000", 0.2f, 1f, "with the ticked work 1,000", 400f, "needs work");
            Assert.AreEqual("Hull 200 of 1,000 needs work with the ticked work 1,000", meter.Says);
            Assert.AreEqual(33f + 4f + 16f, high);
            Assert.AreEqual((80f, 320f), (PlaceOf(Part(TacSimKitMeter.FillName)).width, PlaceOf(Part(TacSimKitMeter.MoreName)).width));
            meter.Show("Hull", "200 of 1,000", 0.2f, 1f, null, 400f);
            Assert.IsFalse(Part(TacSimKitMeter.MoreName).gameObject.activeSelf, "a hatch that nobody explains says nothing");
        }

        // ---- The card ---------------------------------------------------------------------------------------------------

        private TacSimKitCard Card(out TacSimKitDesk desk)
        {
            desk = new TacSimKitDesk(_sent.Add, () => null);
            return new TacSimKitCard((RectTransform)_root.transform, "Quote", null, desk, TacSimKitCardLook.Page);
        }

        [Test]
        public void WhatStandsUnderTheHead_Stays_WhileTheGridScrolls()
        {
            var card = Card(out _);
            var puts = new List<(RectTransform Into, float Width)>();
            void Draw(bool under, int rows)
            {
                card.Begin("dray");
                card.Head("Quote", TacSimKitInk.Plain, "Dray hull kit", null, false);
                if (under) card.Under(46f, (into, width) => puts.Add((into, width)));
                card.Grid(new[] { "It takes", "Needed", "In hold", "Missing" }, Enumerable.Range(0, rows).Select(i => new TacSimKitGridRow($"good {i}", "5 t", "3 t", i == 0 ? "2 t" : null)).ToList(), lossColumn: 2);
                card.End(0f, 0f, 370f, 300f);
            }
            Draw(false, 9);
            float without = card.MiddleRoom;
            Draw(true, 9);
            Assert.AreEqual(without - 46f, card.MiddleRoom);
            Assert.AreEqual(370f, puts.Single().Width);
            Assert.AreEqual(PlaceOf(puts[0].Into).yMax, PlaceOf(Part("CardMiddle")).y, "the middle begins where it ends");
            Assert.Greater(card.MiddleHeight, card.MiddleRoom, "the grid scrolls");
            StringAssert.Contains("It takes | Needed | In hold | Missing\ngood 0 | 5 t | 3 t | 2 t\ngood 1 | 5 t | 3 t | –", card.Shown);
            Draw(false, 1);
            Assert.IsFalse(puts[0].Into.gameObject.activeSelf);
        }

        /// <summary>What is missing is red, and so is the head of its column: the color does not stand alone. With nothing missing nothing is red.</summary>
        [TestCase("2 t", 2)]
        [TestCase(null, 0)]
        public void WhatIsMissing_IsRedWithItsHead(string missing, int reds)
        {
            var card = Card(out _);
            card.Begin("metals");
            card.Head("Quote", TacSimKitInk.Plain, "Metal ore milling", null, false);
            card.Grid(new[] { "It takes", "Needed", "Missing" }, new[] { new TacSimKitGridRow("metal ore", "5 t", missing) }, lossColumn: 1);
            card.End(0f, 0f, 370f, 300f);
            var texts = Part("CardContent").GetComponentsInChildren<Text>().Where(text => text.color.Equals(TacSimPalette.Red)).Select(text => text.text).ToList();
            CollectionAssert.AreEquivalent(reds == 0 ? new string[0] : new[] { "MISSING", "2 t" }, texts);
        }

        /// <summary>A figure is never cut: with a long one its column gets wider, and the words wrap.</summary>
        [Test]
        public void AFigureOfTheGrid_HasItsRoom()
        {
            var card = Card(out _);
            card.Begin("metals");
            card.Head("Quote", TacSimKitInk.Plain, "Metal ore milling", null, false);
            card.Grid(new[] { "It takes", "Needed" }, new[] { new TacSimKitGridRow("carbon ore, run-of-mine", "123,456,789 crew-days") });
            card.End(0f, 0f, 370f, 300f);
            var texts = Part("CardContent").GetComponentsInChildren<Text>().ToDictionary(text => text.text, text => PlaceOf(text.rectTransform));
            Assert.AreEqual(346f, texts["123,456,789 crew-days"].xMax);
            Assert.LessOrEqual(texts["carbon ore, run-of-mine"].xMax, texts["123,456,789 crew-days"].xMin);
            Assert.Greater(texts["carbon ore, run-of-mine"].height, 17f);
        }

        // ---- The foot of a page -------------------------------------------------------------------------------------------

        [Test]
        public void TheFootOfAPage_MovesNoButton_WhileOneWaitsOrIsOff()
        {
            var desk = new TacSimKitDesk(_sent.Add, () => null);
            var foot = new TacSimKitFoot((RectTransform)_root.transform, "Foot_", null, desk);
            string reason = null;
            float High()
            {
                foot.Begin();
                foot.Button(new TacSimAct { Id = "order", Label = "Order 2 jobs", Price = "247.20 cr", Names = "orders unjam cannon and rearm cannon", Command = reason == null ? "+bay/order" : null, Reason = reason }, "The rig is held until it is done.");
                foot.Button(new TacSimAct { Id = "all", Label = "Order all", Command = "+bay/all" });
                float high = foot.High(600f);
                foot.Lay(0f, 500f - high);
                return high;
            }
            High();
            (Vector2, Vector2) Places() => (foot.ButtonOf("order").Root.anchoredPosition, foot.ButtonOf("all").Root.anchoredPosition);
            var rest = Places();
            foot.ButtonOf("order").Button.onClick.Invoke();
            High();
            Assert.AreEqual(rest, Places());
            StringAssert.Contains("Press again to send: orders unjam cannon and rearm cannon. The rig is held until it is done.", foot.Words);
            CollectionAssert.IsEmpty(_sent);
            TacSimSecondPress.DropWaiting();
            reason = "Tick the work to order.";
            High();
            Assert.AreEqual(rest, Places());
            StringAssert.EndsWith(reason, foot.Words);
            AMoment();
            foot.ButtonOf("all").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+bay/all" }, _sent);
        }

        /// <summary>A foot says what its second press makes of it before the press, with what stands behind the deed, and then no more.</summary>
        [Test]
        public void TheRoomForTheDeed_IsKnownBeforeThePress_ForTheLongestOfItsActs()
        {
            var desk = new TacSimKitDesk(_sent.Add, () => null);
            var foot = new TacSimKitFoot((RectTransform)_root.transform, "Foot_", null, desk);
            bool isOff = false;
            (float High, float Room) Draw()
            {
                foot.Begin();
                foot.Button(new TacSimAct { Id = "short", Label = "Order", Names = "orders it", Command = "+bay/order 1" });
                foot.Button(new TacSimAct { Id = "long", Label = "Scrap", Names = "breaks the hull up for good, and nobody can take that back", Command = isOff ? null : "+bay/scrap 1", Reason = "Not now." }, "All that is in the hold goes with the hull.");
                float high = foot.High(300f);
                foot.Lay(0f, 0f);
                return (high, foot.RoomForDeed());
            }
            var rest = Draw();
            Assert.Greater(rest.Room, 0f);
            foreach (string id in new[] { "short", "long" })
            {
                foot.ButtonOf(id).Button.onClick.Invoke();
                var armed = Draw();
                Assert.AreEqual(rest.High + rest.Room, armed.High + armed.Room, id);
                Assert.AreEqual(id == "long", armed.Room == 0f);
                TacSimSecondPress.DropWaiting();
                AMoment();
            }
            isOff = true;
            Assert.Less(Draw().Room, rest.Room, "an act that is off is not pressed");
            CollectionAssert.IsEmpty(_sent);
        }

        // ---- A box over the rows of a list ---------------------------------------------------------------------------------

        private const float ListHigh = 200f;
        private string _whyNot;

        private (TacSimKitList List, TacSimKitDesk Desk, RectTransform Box) ListOf()
        {
            _whyNot = null;
            var desk = new TacSimKitDesk(_sent.Add, () => _whyNot);
            var box = TacSimKitChoices.Root(_root.transform, "List");
            var list = new TacSimKitList(box, null, desk, () => { }, new[] { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() }, TacSimKitTable.Low);
            list.Place(0f, 0f, 300f, ListHigh);
            return (list, desk, box);
        }

        private static PortSectionView Answer(string trouble = null) => new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse(@"{""now_utc"":27840}"), old: trouble != null, trouble: trouble);
        private static TacSimKitTableRow Part(int i, bool asks = false) => new TacSimKitTableRow
        {
            Key = $"{i}", Cells = new[] { new TacSimKitCell { Words = $"part {i}" } },
            Acts = new[] { new TacSimAct { Id = $"off:{i}", Label = "Take off", Command = $"+bay/strip 1={i}", Names = asks ? "takes it off" : null } },
        };

        private static void Draw(TacSimKitList list, float over, int rows = 20, bool asks = false)
        {
            list.Over(over, (_, _) => { });
            list.Draw(Answer(), Enumerable.Range(0, rows).Select(i => Part(i, asks)).ToList(), "No parts.");
        }

        /// <summary>How far down the button stands in the box of the list, as it is scrolled now.</summary>
        private float DownOf(TacSimKitList list, string key)
        {
            var button = list.Table.ButtonOf(key).Root;
            float down = -button.anchoredPosition.y - list.Down;
            foreach (var part in new[] { (RectTransform)button.parent, Part("ListRows"), Part("ListView") }) down -= part.offsetMax.y;
            return down;
        }

        /// <summary>The place of a button, which hangs from its upper left corner.</summary>
        private static Rect PlaceOf(TacSimKitButton button) => new Rect(button.Root.anchoredPosition.x, -button.Root.anchoredPosition.y, button.Root.sizeDelta.x, button.Height);

        [Test]
        public void ARow_KeepsItsPlaceOnTheScreen_WhileTheBoxOverItGrows()
        {
            var (list, _, box) = ListOf();
            Draw(list, 43f);
            AMoment();
            box.GetComponentInChildren<ScrollRect>().content.anchoredPosition += new Vector2(0f, 100f);
            float was = DownOf(list, "4"), down = list.Down;
            Draw(list, 86f);
            Assert.AreEqual((was, down + 43f), (DownOf(list, "4"), list.Down));
            list.Table.ButtonOf("4").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+bay/strip 1=4" }, _sent, "nothing moved under the mouse");
            Draw(list, 0f);
            Assert.AreEqual((was, down - 43f), (DownOf(list, "4"), list.Down));
        }

        /// <summary>At the very top a higher box shows itself, so the rows give way, and the button of another row can lie under the mouse.</summary>
        [Test]
        public void AnAct_UnderABoxThatGrew_IsHeldForAMoment()
        {
            var (list, _, box) = ListOf();
            Draw(list, 43f);
            AMoment();
            float was = DownOf(list, "1");
            Draw(list, 43f);
            list.Table.ButtonOf("1").Button.onClick.Invoke();
            Assert.AreEqual(1, _sent.Count, "the same box again moves nothing");
            Draw(list, 86f);
            Assert.AreEqual(was + 43f, DownOf(list, "1"));
            list.Table.ButtonOf("1").Button.onClick.Invoke();
            Assert.AreEqual(1, _sent.Count);
            AMoment();
            list.Table.ButtonOf("1").Button.onClick.Invoke();
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void TheBoxOverTheRows_StandsUnderTheNotices_AndWithoutARowToo()
        {
            var (list, _, box) = ListOf();
            int puts = 0;
            void Put(RectTransform into, float width)
            {
                puts++;
                Assert.AreEqual(300f, width);
                if (into.childCount == 0) TacSimBarParts.Word(into, null, "the bars", 12, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
            }
            bool IsThere() => box.GetComponentsInChildren<RectTransform>().Any(one => one.name == "OverRows");
            list.Over(50f, Put);
            list.Draw(Answer(), new TacSimKitTableRow[0], "No parts.");
            Assert.AreEqual("the bars\nNo parts.", string.Join("\n", list.Shown.Split('\n').OrderBy(line => line == "the bars" ? 0 : 1)));
            Assert.AreEqual(new Rect(4f, 0f, 300f, 50f), PlaceOf(Part("OverRows")));
            float empty = list.Needs;
            list.Draw(Answer(), (IReadOnlyList<TacSimKitTableRow>)null, "No parts.");
            StringAssert.Contains("the bars", list.Shown, "the last one stays until its owner sets another");
            Assert.AreEqual(2, puts);
            foreach (var state in new[] { PortSectionState.Loading, PortSectionState.NoAnswer, PortSectionState.Refused })
            {
                list.Draw(new PortSectionView(state, trouble: "No answer from the game."), (IReadOnlyList<TacSimKitTableRow>)null, "No parts.");
                Assert.IsFalse(IsThere(), $"{state}: bars without an answer would be bars of nothing");
            }
            list.Draw(Answer("No answer from the game."), new TacSimKitTableRow[0], "No parts.");
            Assert.AreEqual(TacSimKitRows.OldAlpha, Part("OverRows").GetComponent<CanvasGroup>().alpha);
            StringAssert.Contains("This may be out of date.", list.Shown);
            list.Over(0f, null);
            list.Draw(Answer(), new TacSimKitTableRow[0], "No parts.");
            Assert.IsFalse(IsThere());
            Assert.AreEqual(empty - 50f, list.Needs);
        }

        [Test]
        public void WhatAListNeeds_AndWhereItScrolls_CountTheBoxOverItsRows()
        {
            var (list, _, box) = ListOf();
            Draw(list, 0f, rows: 3, asks: true);
            float needs = list.Needs;
            AMoment();
            list.Table.ButtonOf("2").Button.onClick.Invoke();
            Draw(list, 0f, rows: 3, asks: true);
            float deed = list.Deed.Value.Needs;
            Draw(list, 43f, rows: 3, asks: true);
            Assert.AreEqual(deed + 43f, list.Deed.Value.Needs);
            TacSimSecondPress.DropWaiting();
            Draw(list, 43f, rows: 3, asks: true);
            Assert.AreEqual(needs + 43f, list.Needs);

            Draw(list, 43f);
            list.Show("15");
            float top = DownOf(list, "15");
            Assert.IsTrue(top > 0f && top + TacSimKitButton.InTable <= ListHigh && top > ListHigh - 2f * TacSimKitTable.Low, $"{top}: it is the last row that can be seen, whole");
            // A box of another height can change no row alone.
            Assert.IsTrue(list.DrawRow(Part(15)));
            list.Over(86f, (_, _) => { });
            Assert.IsFalse(list.DrawRow(Part(15)));
        }

        // ---- Two parts of a page beside each other -------------------------------------------------------------------------

        [Test]
        public void AListThatIsSilent_SaysNothingOfTheConnection_AndItsButtonsAreOffAllTheSame()
        {
            var (list, desk, _) = ListOf();
            list.SaysNotices = false;
            _whyNot = "You are not connected.";
            desk.Tick();
            list.Draw(Answer("No answer from the game."), new[] { Part(1) }, "No parts.");
            Assert.AreEqual("Take off\npart 1", list.Shown);
            Assert.IsFalse(list.Table.ButtonOf("1").Button.interactable);
            list.SaysNotices = true;
            list.Draw(Answer("No answer from the game."), new[] { Part(1) }, "No parts.");
            StringAssert.Contains(_whyNot, list.Shown);
            StringAssert.Contains("This may be out of date.", list.Shown);
        }

        [Test]
        public void AFootThatIsSilent_StillSaysTheReasonOfAnActItself()
        {
            _whyNot = "You are not connected.";
            var foot = new TacSimKitFoot((RectTransform)_root.transform, "Foot_", null, new TacSimKitDesk(_sent.Add, () => _whyNot)) { SaysWhyNot = false };
            string Says(string reason)
            {
                foot.Begin();
                foot.Button(new TacSimAct { Id = "scrap", Label = "Scrap", Command = reason == null ? "+bay/scrap 1" : null, Reason = reason });
                foot.High(300f);
                foot.Lay(0f, 0f);
                Assert.IsFalse(foot.ButtonOf("scrap").Button.interactable);
                return foot.Words;
            }
            Assert.AreEqual("Scrap", Says(null));
            Assert.AreEqual("Scrap\nThe hull is held.", Says("The hull is held."));
            foot.SaysWhyNot = true;
            Assert.AreEqual("Scrap\nYou are not connected.", Says(null));
        }

        // ---- A card of a page ----------------------------------------------------------------------------------------------

        private static TacSimAct Walk(string label = "Walk there") => new TacSimAct { Id = "walk", Label = label, Local = () => { } };

        [Test]
        public void TheButtonBesideTheLabelOfACard_TakesNoHeight_AndGoesUnderItWithoutRoom()
        {
            var block = new TacSimKitBlock((RectTransform)_root.transform, "Block", null, new TacSimKitDesk(_sent.Add, () => null));
            float Head(TacSimAct act, float width)
            {
                block.Begin(width);
                block.Label("Cores in your hands");
                block.Beside(act);
                float y = block.Y;
                block.Place(0f, 0f, block.High());
                return y;
            }
            // By the letters of CI: 19 of 8 and the button.
            float alone = Head(null, 400f);
            Assert.AreEqual(38f, alone);
            Assert.IsNull(block.ButtonOf("walk"));
            Assert.IsFalse(_root.GetComponentsInChildren<Button>().Any(one => one.name == "Block_Beside"));
            Assert.AreEqual(alone, Head(Walk(), 400f));
            var root = block.ButtonOf("walk");
            Assert.AreEqual((400f - TacSimKitBlock.Pad, 10f, TacSimKitButton.InTable), (PlaceOf(root).xMax, PlaceOf(root).yMin, PlaceOf(root).height));
            Assert.AreEqual("Cores in your hands\nWalk there", block.Words);
            float needs = 19f * 8f + 12f + root.Root.sizeDelta.x + 2f * TacSimKitBlock.Pad;
            Head(Walk(), needs);
            Assert.AreEqual(10f, PlaceOf(root).yMin, "just room enough");
            Assert.AreEqual(alone + 32f, Head(Walk(), needs - 1f));
            Assert.AreEqual((TacSimKitBlock.Pad, 36f, 62f), (PlaceOf(root).xMin, PlaceOf(root).yMin, PlaceOf(root).yMax));
            Head(Walk("Walk to the Visiting Berth Gallery of Ceres Freeport, over the long corridor"), 300f);
            Assert.AreEqual(300f - TacSimKitBlock.Pad, PlaceOf(root).xMax, "never over the edge");
            var off = TacSimAct.Off("Walk there", "The corridor is closed.");
            off.Id = "walk";
            Assert.AreEqual("Cores in your hands\nWalk there\nThe corridor is closed.", (Head(off, 400f) > alone ? block.Words : string.Empty));
            Head(null, 400f);
            Assert.IsNull(block.ButtonOf("walk"));
            Assert.IsFalse(_root.GetComponentsInChildren<Button>().Any(one => one.name == "Block_Beside"), "the way is gone");
        }

        [Test]
        public void ACard_IsAsHighBeforeThePressAsAfterIt_AndItsButtonDoesNotMove()
        {
            var block = new TacSimKitBlock((RectTransform)_root.transform, "Block", null, new TacSimKitDesk(_sent.Add, () => null));
            (float High, Rect Button) Draw(float least = 0f)
            {
                block.Begin(300f);
                block.Label("Work under way");
                block.Y += block.Pen.Text("Order 1", TacSimKitBlock.Pad, block.Y, block.Room);
                block.Foot.Button(new TacSimAct { Id = "cancel", Label = "Cancel", Command = "+bay/cancel 1", Names = "cancels order 1, and the fee of 950 cr goes back to you" });
                float high = block.High();
                block.Place(5f, 7f, Mathf.Max(least, high));
                return (high, PlaceOf(block.ButtonOf("cancel")));
            }
            var rest = Draw();
            Assert.AreEqual(new Rect(5f, 7f, 300f, rest.High), PlaceOf(block.Root));
            Assert.AreEqual(rest.High - TacSimKitBlock.Pad - TacSimKitFoot.ReasonPlace - TacSimKitFoot.UnderButtons, rest.Button.yMax, "the foot hangs on the lower edge");
            block.ButtonOf("cancel").Button.onClick.Invoke();
            Assert.AreEqual(rest, Draw());
            StringAssert.Contains("Press again to send: cancels order 1", block.Words);
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual(rest.Button.y + 40f, Draw(rest.High + 40f).Button.y, "as high as a card beside it");
            block.Hide();
            Assert.AreEqual(string.Empty, block.Words);
        }

        // ---- What the server says against an act ---------------------------------------------------------------------------

        private const string MoveFailed = ": the goods could not be moved; nothing moved.";
        private static TacSimLogLine Says(string topic, string words) => TacSimLogLine.OfServer(topic, words, words);
        private static string OrderIn(string line) => line.StartsWith("Order ") && line.EndsWith(MoveFailed) ? line.Substring(6, line.Length - 6 - MoveFailed.Length) : null;

        private (TacSimKitDesk Desk, TacSimActRefusals Refusals, System.Func<int> Changes) Refusals()
        {
            TacSimActRefusals refusals = null;
            TacSimKitDesk desk = null;
            int changes = 0;
            desk = new TacSimKitDesk(line =>
            {
                refusals.Went(desk.Pressing, line);
                _sent.Add(line);
            }, () => null);
            refusals = new TacSimActRefusals(id => desk.IsOut(id), () => changes++);
            refusals.Later(OrderIn);
            return (desk, refusals, () => changes);
        }

        private static TacSimAct Deliver(int order) => new TacSimAct { Id = $"order:{order}:deliver", Label = "Deliver", Command = $"+works/deliver {order}=all", GoesOnce = true };

        [Test]
        public void ARefusal_StandsUnderItsAct_UntilTheNextPress()
        {
            var (desk, refusals, changes) = Refusals();
            desk.Press(Deliver(172));
            refusals.Hear(Says("channel", "Somebody speaks."));
            refusals.Hear(Says("error", "Your hold is empty."));
            refusals.Hear(Says("error", "Another one."));
            Assert.AreEqual(("Your hold is empty.", (string)null, 1), (refusals.Of("order:172:deliver"), refusals.Of("order:173:deliver"), changes()));
            desk.Press(Deliver(173));
            Assert.IsNull(refusals.Of("order:172:deliver"));
        }

        [Test]
        public void AnErrorAfterTheAnswer_OrAboutAnotherLine_IsNotTheActs()
        {
            var (desk, refusals, _) = Refusals();
            desk.Press(Deliver(172));
            desk.WasRead();
            refusals.Hear(Says("error", "Too late."));
            Assert.IsNull(refusals.Of("order:172:deliver"));
            desk.Press(Deliver(173));
            refusals.Sent("+works/deliver 173=all");
            refusals.Sent("say hello");
            refusals.Hear(Says("error", "You cannot speak here."));
            Assert.IsNull(refusals.Of("order:173:deliver"));
        }

        /// <summary>The works tries a move again and again, and says much later that it failed, and not as an error.</summary>
        [Test]
        public void ALateLine_IsKeptForTheOrderThatItNames_UntilItIsForgotten()
        {
            var (desk, refusals, changes) = Refusals();
            desk.Press(Deliver(172));
            desk.WasRead();
            refusals.Hear(Says("system", "Order 172" + MoveFailed));
            refusals.Hear(Says("system", "Order 173 is booked."));
            Assert.AreEqual(("Order 172" + MoveFailed, (string)null, 1), (refusals.LateOf("172"), refusals.LateOf("173"), changes()));
            Assert.IsNull(refusals.Of("order:172:deliver"), "it is about the order, whichever act it was");
            desk.Press(Deliver(173));
            Assert.IsNotNull(refusals.LateOf("172"), "a press on another order changes nothing");
            refusals.Forget("172");
            Assert.IsNull(refusals.LateOf("172"));
        }

        /// <summary>A late line of one order does not take the refusal of the act that is out.</summary>
        /// <summary>What was said against one subject does not stand under the next one, and neither does what comes after the turn. Other acts keep theirs.</summary>
        [Test]
        public void ARefusal_GoesWhenThePlayerTurnsToSomethingElse()
        {
            var (desk, refusals, changes) = Refusals();
            desk.Press(new TacSimAct { Id = "bay:order", Label = "Order", Command = "+bay/order 1=all", GoesOnce = true });
            refusals.Went("bay:order");
            refusals.Turned("bay:orders", "book", "order:");
            Assert.AreEqual("bay:order", refusals.Hear(Says("error", "Your hold is empty.")));
            Assert.AreEqual(("Your hold is empty.", 1), (refusals.Of("bay:order"), changes()));
            refusals.Turned("bay:");
            Assert.IsNull(refusals.Of("bay:order"));
            refusals.Went("bay:order");
            refusals.Turned("bay:order");
            Assert.AreEqual("bay:order", refusals.Hear(Says("error", "It comes late.")), "the act is over all the same");
            Assert.AreEqual(((string)null, 1), (refusals.Of("bay:order"), changes()));
            refusals.Went("bay:order");
            refusals.Hear(Says("error", "Of this one."));
            Assert.AreEqual("Of this one.", refusals.Of("bay:order"));
        }

        [Test]
        public void ALateLine_TakesNoRefusalAway()
        {
            var (desk, refusals, _) = Refusals();
            desk.Press(Deliver(173));
            refusals.Hear(Says("error", "Order 172" + MoveFailed));
            refusals.Hear(Says("error", "Your hold is empty."));
            Assert.AreEqual(("Order 172" + MoveFailed, "Your hold is empty."), (refusals.LateOf("172"), refusals.Of("order:173:deliver")));
            refusals.Forget();
            Assert.AreEqual(((string)null, (string)null), (refusals.LateOf("172"), refusals.Of("order:173:deliver")));
        }
    }
}
