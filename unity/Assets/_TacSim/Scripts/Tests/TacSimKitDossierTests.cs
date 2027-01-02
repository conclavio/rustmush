using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The parts of the kit that the dossier brought, and what the frame of a window got for it.</summary>
    public sealed class TacSimKitDossierTests
    {
        private GameObject _root;

        [SetUp]
        public void Open() => _root = new GameObject("KitDossierRoot", typeof(RectTransform));

        [TearDown]
        public void Close() => Object.DestroyImmediate(_root);

        private static Rect PlaceOf(RectTransform one) => Rect.MinMaxRect(one.offsetMin.x, one.offsetMin.y, one.offsetMax.x, one.offsetMax.y);

        // ---- The row that steps ---------------------------------------------------------------------------------------------

        [Test]
        public void ARowStepsBothWays_AndNamesThePickWithItsPlace()
        {
            var steps = new List<int>();
            var row = new TacSimKitCycle(_root.transform, "Row", TacSimFonts.Base, steps.Add);
            Assert.AreEqual(40f, row.Show("Face and skin", "Fair skin", 0, 3, 388f));
            Assert.AreEqual("Fair skin· 1 of 3", row.Says);
            row.Back.onClick.Invoke();
            row.On.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { -1, 1 }, steps);
            row.Show("Bangs", "On", 1, 2, 388f, "shows");
            StringAssert.EndsWith("· 2 of 2 · shows", row.Says);
            row.Show("Face", "Standard", 0, 1, 388f);
            Assert.IsFalse(row.Back.interactable || row.On.interactable, "there is nothing to step to");
        }

        // ---- The colors -----------------------------------------------------------------------------------------------------

        [Test]
        public void ThePickedColorHasARingAndATick_AndTheOthersNeither()
        {
            var picked = new List<int>();
            var row = new TacSimKitSwatches(_root.transform, "Colors", TacSimFonts.Base, picked.Add);
            var colors = TacSimAvatarProfile.HairSwatches.Select(one => one.Color).ToList();
            row.Show(colors, 1, 388f);
            var ring = row.Root.Find(TacSimKitSwatches.RingName);
            bool Ticked(int at) => row.ButtonOf(at).GetComponentsInChildren<Image>(true).Single(one => one.name == "Check").gameObject.activeSelf;
            Assert.IsTrue(ring.gameObject.activeSelf && Ticked(1));
            Assert.AreEqual(1, Enumerable.Range(0, 12).Count(Ticked));
            row.ButtonOf(5).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { 5 }, picked);
            row.Show(colors, null, 388f);
            Assert.IsFalse(ring.gameObject.activeSelf);
            Assert.AreEqual(0, Enumerable.Range(0, 12).Count(Ticked));
            row.Show(colors.Take(8).ToList(), 2, 388f);
            Assert.IsFalse(row.ButtonOf(8).gameObject.activeSelf);
        }

        [Test]
        public void TwelveColorsFitBesideTheWords_AndTheWordsAreAChoice()
        {
            var picked = new List<int>();
            var row = new TacSimKitSwatches(_root.transform, "Tips", TacSimFonts.Base, picked.Add, "As the roots");
            row.Show(TacSimAvatarProfile.HairSwatches.Select(one => one.Color).ToList(), TacSimKitSwatches.First, 388f);
            Assert.LessOrEqual(PlaceOf((RectTransform)row.ButtonOf(11).transform).xMax, 388f);
            Assert.Greater(PlaceOf((RectTransform)row.ButtonOf(0).transform).xMin, PlaceOf((RectTransform)row.ButtonOf(TacSimKitSwatches.First).transform).xMax);
            Assert.IsFalse(row.Root.Find(TacSimKitSwatches.RingName).gameObject.activeSelf);
            row.ButtonOf(TacSimKitSwatches.First).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { TacSimKitSwatches.First }, picked);
        }

        // ---- The dots -------------------------------------------------------------------------------------------------------

        [Test]
        public void AnUnknownNumberHasNoDots_AndNoneIsRings()
        {
            var dots = new TacSimKitDots(_root.transform, "Dots");
            Assert.AreEqual(0f, dots.Show(null, 5));
            Assert.AreEqual((0, 0), dots.Shown);
            Assert.AreEqual(66f, dots.Show(0, 5));
            Assert.AreEqual((0, 5), dots.Shown);
            dots.Show(7, 5);
            Assert.AreEqual((5, 5), dots.Shown);
            dots.Show(2, 5);
            Assert.AreEqual(2, dots.Root.GetComponentsInChildren<Image>().Count(one => one.sprite == TacSimPanelShapes.Of(TacSimPanelShape.Disc)));
        }

        // ---- The box for a long text -------------------------------------------------------------------------------------------

        private TacSimKitTextArea Area(string stored)
        {
            var area = new TacSimKitTextArea(_root.transform, "Area", TacSimFonts.Base);
            area.Tell(stored);
            area.LayOut("Your own words", 342f, 300f);
            return area;
        }

        private static void Key(TacSimKitTextArea area, KeyCode key, char letter = '\0') => area.Input.ProcessEvent(new Event { keyCode = key, character = letter });

        [Test]
        public void EnterAndTabDoNothing_AndAPastedBreakIsASpaceAtOnce()
        {
            var area = Area(null);
            area.Input.Paste("a\r\nb");
            Assert.AreEqual("a b", area.Input.text);
            Key(area, KeyCode.Return);
            Key(area, KeyCode.Tab, '\t');
            Key(area, KeyCode.C, 'c');
            area.Input.Paste("d \n\n\t e");
            Assert.AreEqual("a bcd e", area.Input.text);
            Assert.AreEqual("a bcd e", area.Goes);
            Assert.AreEqual("7 of 8,000", area.Count, "the count is what goes out");
        }

        [Test]
        public void EnterDoesNotLeaveTheBox()
        {
            var area = Area("A scar.");
            bool edited = false;
            area.OnEdit += () => edited = true;
            area.Input.ActivateInputField();
            Key(area, KeyCode.Return);
            Assert.IsTrue(area.Input.isFocused);
            Assert.IsFalse(edited);
            area.Leave();
            Assert.IsFalse(area.Input.isFocused);
            Assert.AreEqual("A scar.", area.Input.text);
        }

        [Test]
        public void EightThousandLettersGoIn_AndNotOneMore()
        {
            var area = Area(null);
            area.Input.Paste(new string('x', 7_999));
            Assert.IsFalse(area.IsFull);
            area.Input.Paste("yz");
            Assert.AreEqual(8_000, area.Goes.Length);
            Assert.IsTrue(area.IsFull && !area.IsTooLong);
            StringAssert.EndsWith("xy", area.Goes);
        }

        [Test]
        public void AStoredTextIsNeitherCutNorCalledChanged()
        {
            var area = Area(new string('x', 8_100));
            Assert.AreEqual(8_100, area.Input.text.Length);
            Assert.IsFalse(area.IsChanged);
            Assert.IsTrue(area.IsTooLong);
            area.Empty();
            area.Tell("Two lines.\n And a space. ");
            Assert.IsFalse(area.IsChanged, "another client wrote the break");
            area.Input.Paste("x");
            Assert.AreEqual("Two lines. And a space. x", area.Goes);
            Assert.IsTrue(area.IsChanged);
        }

        [Test]
        public void WhatIsTypedStaysWhenTheServerTellsAgain_AndGoesWithTheCharacter()
        {
            var area = Area("A scar.");
            area.Input.Paste(" And half a sent");
            area.Tell("A scar.");
            area.Tell("Another text.");
            StringAssert.EndsWith("half a sent", area.Input.text);
            area.Empty();
            Assert.AreEqual(string.Empty, area.Input.text);
            Assert.IsFalse(area.IsChanged);
            area.Tell("Tall.");
            Assert.AreEqual("Tall.", area.Input.text);
            area.Input.text = string.Empty;
            Assert.IsTrue(area.IsChanged, "an emptied box takes the text away");
            Assert.AreEqual(string.Empty, area.Goes);
            area.Input.text = "Tall.";
            Assert.IsFalse(area.IsChanged);
        }

        [Test]
        public void TheBoxIsAsHighAsItsLines_ButNotLowerThanFive_NorHigherThanItsRoom()
        {
            var area = Area(null);
            Assert.AreEqual(TacSimKitTextArea.LeastBox, area.BoxHeight);
            area.Input.Paste(string.Join(" ", Enumerable.Repeat("word", 80)));
            float high = area.BoxHeight;
            Assert.Greater(high, TacSimKitTextArea.LeastBox);
            Assert.Less(high, 300f);
            area.Input.Paste(" " + string.Join(" ", Enumerable.Repeat("word", 400)));
            Assert.AreEqual(300f, area.BoxHeight);
            area.Input.ActivateInputField();
            area.Input.caretPosition = area.Input.text.Length;
            area.Follow();
            area.Follow();
            Assert.Greater(area.Down, 0f, "the pane follows the cursor");
            area.Input.caretPosition = 0;
            area.Follow();
            area.Follow();
            Assert.AreEqual(0f, area.Down);
        }

        // ---- The frame of a window ---------------------------------------------------------------------------------------------

        private TacSimWindowFrame Frame(bool hasTabs)
        {
            var frame = new TacSimWindowFrame(_root.transform, hasTabs ? "WithTabs" : "Plain", TacSimFonts.Base, () => { });
            if (hasTabs) frame.PutTabs(new[] { ("one", "One"), ("two", "Two") }, _ => { });
            return frame;
        }

        /// <summary>Each part of the frame by its path, where it stands and what it says.</summary>
        private static List<string> PartsOf(TacSimWindowFrame frame) => frame.Root.GetComponentsInChildren<RectTransform>(true)
            .Select(one => $"{one.parent.name}/{one.name} {one.gameObject.activeSelf} {PlaceOf(one)} {one.GetComponent<Text>()?.text} {one.GetComponent<Graphic>()?.color}").ToList();

        [Test]
        public void WithoutAShipAndWithoutWordsAtTheRight_TheFrameIsAsItWas()
        {
            var frame = Frame(false);
            frame.Show("Cargo", "Salt Moth", "23,493 cr", true);
            CollectionAssert.AreEquivalent(new[] { "Title", "Credits", "Kicker", TacSimWindowFrame.CloseName }.Concat(new[] { "Plain" }),
                frame.Root.GetComponentsInChildren<RectTransform>(true).Where(one => one == frame.Root.transform || one.parent == frame.Root.transform).Select(one => one.name).Where(name => name != "Hairline" && name != "Rule"),
                string.Join("\n", PartsOf(frame)));
            Assert.AreEqual((string.Empty, string.Empty), frame.Ship);
            // The title has all the room up to the money.
            var title = frame.TitleText.rectTransform;
            var money = (RectTransform)frame.CreditsText.transform.parent;
            Assert.AreEqual(PlaceOf(money).xMin - 28f, PlaceOf(title).xMax, 0.01f);
        }

        [Test]
        public void TheShipStandsBeforeTheMoney_AndTheTitleGivesWay()
        {
            var frame = Frame(true);
            frame.Show("Dossier", "Ann Marchetti", "23,493 cr", true, "one", ("Salt Moth", "hold 0/100 t"));
            Assert.AreEqual(("SALT MOTH", "hold 0/100 t"), frame.Ship);
            RectTransform Part(string name) => (RectTransform)frame.Root.transform.Find(name);
            Rect name = PlaceOf(Part("ShipName")), line = PlaceOf(Part("ShipLine")), money = PlaceOf(Part(TacSimWindowFrame.CreditsName)), title = PlaceOf(frame.TitleText.rectTransform);
            Assert.AreEqual(money.xMin - 28f, name.xMax, 0.01f);
            Assert.AreEqual(-17f, name.yMax);
            Assert.AreEqual(-35f, line.yMax);
            Assert.AreEqual(name.xMin - 28f, title.xMax, 0.01f);
            frame.Show("Dossier", "Ann Marchetti", "23,493 cr", true, "one");
            Assert.AreEqual((string.Empty, string.Empty), frame.Ship);
            Assert.AreEqual(money.xMin - 28f, PlaceOf(frame.TitleText.rectTransform).xMax, 0.01f);
        }

        [Test]
        public void WordsAtTheRightEndOfTheTabs_SayWhyTheyAreOff()
        {
            var frame = Frame(true);
            var pressed = new List<string>();
            frame.PutRight(new[] { "way", "refresh" }, pressed.Add);
            Button At(string id) => frame.Root.transform.Find(TacSimWindowFrame.RightName + id).GetComponent<Button>();
            Assert.IsFalse(At("way").gameObject.activeSelf);
            frame.ShowRight("refresh", "Refresh");
            frame.ShowRight("way", "Step out of character", "from a port only");
            Assert.AreEqual("Step out of character: from a port only", At("way").GetComponentInChildren<Text>().text);
            Assert.IsFalse(At("way").interactable);
            Assert.AreEqual(frame.Width - TacSimWindowFrame.Side, PlaceOf((RectTransform)At("refresh").transform).xMax, 0.01f);
            Assert.AreEqual(PlaceOf((RectTransform)At("refresh").transform).xMin - 24f, PlaceOf((RectTransform)At("way").transform).xMax, 0.01f);
            frame.ShowRight("way", "Return to character");
            Assert.IsTrue(At("way").interactable);
            At("way").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "way" }, pressed);
            frame.ShowRight("way", null);
            Assert.IsFalse(At("way").gameObject.activeSelf);
        }
    }
}
