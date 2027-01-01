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
