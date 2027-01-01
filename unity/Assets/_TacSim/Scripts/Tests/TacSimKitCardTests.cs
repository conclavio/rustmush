using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The frame of a card of the solar chart: how it shares the room with the table, what stands and what scrolls, and its buttons.</summary>
    [TestFixture]
    internal sealed class TacSimKitCardTests
    {
        private const float Width = 482f;
        private GameObject _root;
        private readonly List<string> _sent = new List<string>();
        private TacSimKitDesk _desk;
        private TacSimKitCard _card;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ChartCard", typeof(RectTransform));
            _sent.Clear();
            _desk = new TacSimKitDesk(_sent.Add, () => null);
            _card = new TacSimKitCard((RectTransform)_root.transform, "PlaceCard", null, _desk);
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private static void Wait() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
        private RectTransform Part(string name) => _root.GetComponentsInChildren<RectTransform>(true).First(one => one.name == name);
        private static float Top(RectTransform part) => -part.offsetMax.y;

        // ---- The table and the card -------------------------------------------------------------------------

        [TestCase(657f, 72f, 72f, 575f)]
        [TestCase(657f, 290f, 276f, 371f)]
        [TestCase(657f, 700f, 276f, 371f)]
        [TestCase(837f, 72f, 72f, 755f)]
        [TestCase(837f, 290f, 290f, 537f)]
        [TestCase(837f, 700f, 456f, 371f)]
        [TestCase(630f, 700f, 249f, 371f)]
        [TestCase(300f, 700f, 0f, 290f)]
        public void TheTableGetsWhatItNeeds_AndAtMostWhatTheCardLeaves(float room, float needs, float table, float card) =>
            Assert.AreEqual((table, card), TacSimKitCard.Share(room, needs));

        // ---- The foot ---------------------------------------------------------------------------------------

        private static TacSimAct Depart(string names = "leaves for Stickney Yards at once") => new TacSimAct { Id = "chart:depart", Label = "Queue depart", Command = "+ship/order depart stickney", Names = names };
        private static TacSimAct Go(string id, string label) => new TacSimAct { Id = id, Label = label, Local = () => { } };
        private static (string, TacSimKitLine.Tone)[] Why(params string[] lines) => lines.Select(line => (line, TacSimKitLine.Tone.Refused)).ToArray();

        private void Draw((string, TacSimKitLine.Tone)[] why, TacSimAct[] left, TacSimAct[] right, string then = null, float height = 357f, string key = "stickney", int rows = 3, string under = null)
        {
            _card.Begin(key);
            _card.Head("Shipyard on Phobos, Mars", TacSimKitInk.Plain, "Stickney Yards", "3.70 AU", false);
            for (int i = 0; i < rows; i++) _card.Figure($"Row {i}", "5 of 50 t");
            _card.Foot(why, _ => then, left, right, under);
            _card.End(0f, 0f, Width, height);
        }

        private Rect PlaceOf(string id)
        {
            var root = _card.ButtonOf(id).Root;
            return new Rect(root.anchoredPosition.x, Top((RectTransform)root.parent) - root.anchoredPosition.y, root.sizeDelta.x, root.sizeDelta.y);
        }

        [Test]
        public void TheFootStands_WithTheReasonsOverItsButtons()
        {
            Draw(Why("The tank is short."), new[] { Go("chart:departure", "Open the departure"), Depart() }, new[] { Go("chart:rig", "Top up") });
            Assert.AreEqual("Shipyard on Phobos, Mars\nStickney Yards\n3.70 AU\nRow 0 5 of 50 t\nRow 1 5 of 50 t\nRow 2 5 of 50 t\nThe tank is short.\nOpen the departure\nQueue depart\nTop up", _card.Shown);
            Rect open = PlaceOf("chart:departure"), depart = PlaceOf("chart:depart"), top = PlaceOf("chart:rig");
            Assert.AreEqual((15f, 357f - 12f - 32f), (open.x, open.y));
            Assert.AreEqual((open.xMax + 8f, open.y), (depart.x, depart.y));
            Assert.AreEqual((Width - 15f, open.y), (top.xMax, top.y));
        }

        [Test]
        public void WhatHasNoRoomStandsInARowOver_AtItsSide()
        {
            // In CI a letter is 8 wide: 162 and 114 at the left, and 170 and 130 at the right, of 452.
            Draw(null, new[] { Go("a", "Open the departure"), Depart() }, new[] { Go("supply", "Step ashore to go"), Go("ground", "Ground chart") });
            Rect ground = PlaceOf("ground"), supply = PlaceOf("supply"), open = PlaceOf("a");
            Assert.AreEqual((Width - 15f, open.y), (ground.xMax, ground.y));
            Assert.AreEqual((Width - 15f, open.y - 40f), (supply.xMax, supply.y));
        }

        [Test]
        public void TheDeedTakesThePlaceOfTheReasons_AndNoButtonMoves()
        {
            var left = new[] { Go("chart:departure", "Open the departure"), Depart() };
            Draw(Why("First.", "Second."), left, null, "3 h 05 min.");
            var before = PlaceOf("chart:depart");
            float middle = _card.MiddleRoom;
            Wait();
            _card.ButtonOf("chart:depart").Button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Draw(Why("First.", "Second."), left, null, "3 h 05 min.");
            StringAssert.Contains("\nPress again to send: leaves for Stickney Yards at once. 3 h 05 min.\n", _card.Shown);
            StringAssert.DoesNotContain("First.", _card.Shown);
            Assert.AreEqual(before, PlaceOf("chart:depart"));
            Assert.AreNotEqual(middle, _card.MiddleRoom, "the middle gives way");
            // The hour in it moves on. It is still the same act.
            Draw(Why("First.", "Second."), left, null, "3 h 06 min.");
            _card.ButtonOf("chart:depart").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, _sent);
        }

        [Test]
        public void ReasonsThatLeaveTheMiddleTooLittleGoIntoIt_Whole()
        {
            string three = string.Join(" ", Enumerable.Repeat("reason", 18));
            Draw(Why(three), new[] { Depart() }, null);
            StringAssert.Contains("Row 2 5 of 50 t\n" + three + "\nQueue depart", _card.Shown);
            Assert.GreaterOrEqual(_card.MiddleRoom, TacSimKitCard.LeastMiddle);
            var button = PlaceOf("chart:depart");
            float high = _card.MiddleHeight;
            Draw(Why(three, three + " two", three + " three"), new[] { Depart() }, null);
            Assert.AreEqual(button, PlaceOf("chart:depart"));
            Assert.Greater(_card.MiddleRoom, TacSimKitCard.LeastMiddle);
            Assert.Greater(_card.MiddleHeight, high + 9 * 17f - 1f, "they scroll there");
            Assert.AreEqual(3, Part("CardContent").GetComponentsInChildren<RectTransform>().Count(one => one.name == "KitLine"));
        }

        [Test]
        public void AReasonOfAButtonThatIsOffStandsOnce_AndWithoutAFootThereIsNone()
        {
            var off = TacSimAct.Off("Undock", "The ship is wrecked.");
            off.Id = "chart:undock";
            Draw(null, new[] { off }, null, under: "A pad has no market.");
            StringAssert.EndsWith("The ship is wrecked.\nUndock\nA pad has no market.", _card.Shown);
            Draw(new[] { ("The ship is wrecked.", TacSimKitLine.Tone.Refused) }, new[] { off }, null);
            Assert.AreEqual(1, _card.Shown.Split('\n').Count(line => line == "The ship is wrecked."));
            _card.Begin("juno");
            _card.Head("A body with no port", TacSimKitInk.Quiet, "Juno", null, false);
            _card.Line("No route from here.", TacSimKitLine.Tone.Reason);
            _card.End(0f, 0f, Width, 357f);
            Assert.AreEqual("A body with no port\nJuno\nNo route from here.", _card.Shown);
            Assert.IsNull(_card.ButtonOf("chart:undock"));
            Assert.AreEqual(357f - 69f, _card.MiddleRoom, "the head is lower, and the middle has the rest");
        }

        [Test]
        public void ANewButtonUnderTheMouseTakesNoPressForAMoment()
        {
            Draw(null, new[] { Depart() }, null);
            Wait();
            Draw(null, new[] { Depart() }, null);
            Assert.IsFalse(_desk.IsHeld, "nothing has moved");
            Draw(null, new[] { Go("chart:departure", "Open the departure"), Depart() }, null);
            Assert.IsTrue(_desk.IsHeld);
        }

        // ---- The head ---------------------------------------------------------------------------------------

        [TestCase("The chart starts here · Bonded anchorage on Deimos, Mars", false)]
        [TestCase("The ship lies here · Bonded anchorage on Deimos, Mars", false)]
        [TestCase("The chart starts here · Company port over Titan, Saturn", false)]
        [TestCase("The ship lies here · Company port over Titan, Saturn", false)]
        [TestCase("You are here · Bonded anchorage on Deimos, Mars", true)]
        [TestCase("Mining ground, ice volcano", true)]
        public void TheKickerIsNeverCut_AndNamesTheQuestWhereItHasRoom(string words, bool hasRoom)
        {
            // In the letters of the game, with the 1 that stands between two of them.
            var letters = new FontFile("IBMPlexSansCondensed-SemiBold");
            float Wide(string says) => letters.Width(says, 11) + says.Length;
            Assert.AreEqual(hasRoom ? $"{words} · the quest's place" : words, TacSimKitCard.KickerOf(words, "the quest's place", 452f, Wide));
            Assert.LessOrEqual(Wide(words.ToUpperInvariant()), 452f);
        }

        // ---- The middle -------------------------------------------------------------------------------------

        [Test]
        public void TheMiddleStaysWhereThePlayerReads_AndBeginsAtItsTopForAnotherPlace()
        {
            Draw(null, new[] { Depart() }, null, rows: 20);
            Assert.AreEqual(10f + 20f * 18f + 19f * 8f + 10f, _card.MiddleHeight);
            Part("CardContent").anchoredPosition = new Vector2(0f, 60f);
            Draw(null, new[] { Depart() }, null, rows: 20);
            Assert.AreEqual(60f, _card.Down);
            Draw(null, new[] { Depart() }, null, rows: 20, key: "luna");
            Assert.AreEqual(0f, _card.Down);
        }

        [Test]
        public void EachPartOfTheMiddleSaysItsWords()
        {
            string opened = null;
            _card.Begin("ahuna");
            _card.Head("Mining ground, ice volcano · the quest's place", TacSimKitInk.Plain, "Ahuna Flank", null, true);
            _card.Figure("Fuel", "80 of 107 t · 27 t short", isShort: true, atRight: true);
            _card.Bar(66, 40, 1, 107, 80, isShort: true);
            _card.Figure("Provisions", "60 of 5 crew-days", right: ("Hold", "0/86 t"));
            _card.Small("9 of them held back for the way home");
            _card.Figure("Your cargo there", "about 21,400 cr", aside: "+5,300 cr", asideInk: TacSimKitInk.Gain);
            _card.Label("Launch window");
            _card.Rows(("Now", "5 h 21 min · 56 t", null), ("Slowest", null, "today"));
            _card.Words("The lower slope of Ahuna Mons.");
            _card.Quest("The quest goes on here.");
            _card.Links(("Stickney Yards", "port", () => opened = "stickney"));
            _card.End(0f, 0f, Width, 575f);
            Assert.AreEqual(string.Join("\n", "Mining ground, ice volcano · the quest's place", "◆ Ahuna Flank", "Fuel 80 of 107 t · 27 t short",
                "out 66 t | held back for home 40 t | kept for maneuvers 1 t | in the tank 80 t", "Provisions 60 of 5 crew-days Hold 0/86 t", "9 of them held back for the way home",
                "Your cargo there about 21,400 cr +5,300 cr", "Launch window", "Now 5 h 21 min · 56 t", "Slowest today", "The lower slope of Ahuna Mons.", "◆ The quest goes on here.", "Stickney Yards port"), _card.Shown);
            Wait();
            _card.LinkOf("Stickney Yards").onClick.Invoke();
            Assert.AreEqual("stickney", opened);
            var texts = Part("CardContent").GetComponentsInChildren<Text>().ToDictionary(text => text.text);
            Assert.AreEqual((TacSimPalette.Red, TacSimPalette.Green, TacSimPalette.Amber), (texts["80 of 107 t · 27 t short"].color, texts["+5,300 cr"].color, texts["The quest goes on here."].color));
            Assert.AreEqual(Width - 15f, texts["0/86 t"].rectTransform.offsetMax.x);
            // One red rule beside the fuel, its bar and its legend.
            var rule = Part("CardContent").GetComponentsInChildren<Image>().Single(image => image.color.Equals(TacSimPalette.Red)).rectTransform;
            Assert.AreEqual((10f, 10f + 18f + 9f + 10f + 7f + 2f * 16f), (Top(rule), -rule.offsetMin.y));
        }

        // ---- The bar ----------------------------------------------------------------------------------------

        [TestCase(66, 40, 1, 108, 80, 300f, "Part_0 0 183 | Part_1 183 111 | Part_2 294 3 | Part_3 297 3 | Mark 221 2")]
        [TestCase(66, 40, 0, 108, 80, 300f, "Part_0 0 183 | Part_1 183 111 | Part_2 294 6 | Mark 221 2")]
        [TestCase(1, 1, 1, 3, 5, 300f, "Part_0 0 60 | Part_1 60 60 | Part_2 120 60 | Mark 298 2")]
        [TestCase(1, 1, 0, 2, 5, 300f, "Part_0 0 60 | Part_1 60 60 | Mark 298 2")]
        [TestCase(1, 1, 0, 2, 0, 300f, "Part_0 0 150 | Part_1 150 150 | Mark 0 2")]
        public void TheBarIsAsLongAsTheLargerOfTheNeedAndTheTank(int way, int home, int kept, int need, int tank, float width, string says)
        {
            var bar = new TacSimKitBar(_root.transform, null);
            bar.Show(way, home, kept, need, tank, width);
            Assert.AreEqual(says, string.Join(" | ", new[] { "Part_0", "Part_1", "Part_2", "Part_3", "Mark" }.Select(name => bar.Root.Find(name)).Where(part => part != null && part.gameObject.activeSelf)
                .Select(part => (RectTransform)part).Select(part => $"{part.name} {part.offsetMin.x} {part.sizeDelta.x}")));
            Assert.AreEqual(kept > 0, bar.Shown.Contains($"kept for maneuvers {kept} t"));
            Assert.AreEqual(need > way + home + kept, bar.Shown.Contains("also counted"));
        }
    }
}
