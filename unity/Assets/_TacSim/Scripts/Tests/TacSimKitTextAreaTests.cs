using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The box for the player's own words with the button under it. What the box does by itself is in <see cref="TacSimKitDossierTests"/>.</summary>
    public sealed class TacSimKitTextAreaTests
    {
        private GameObject _root;

        [SetUp]
        public void Open() => _root = new GameObject("TextAreaRoot", typeof(RectTransform));

        [TearDown]
        public void Close() => Object.DestroyImmediate(_root);

        private TacSimKitTextArea Area(string stored)
        {
            var area = new TacSimKitTextArea(_root.transform, "Area", TacSimFonts.Base);
            area.Tell(stored);
            return area;
        }

        private static (string, string, string) Of(TacSimKitTextArea area, bool isTold = true)
        {
            var act = TacSimReadCard.ActOf(area, isTold);
            return (act.Label, act.Command, act.Reason);
        }

        [Test]
        public void ItIsSavedAsOneLine_AndOnlyWhenItDiffers()
        {
            var area = Area("A scar.");
            Assert.AreEqual(("Save description", (string)null, "Nothing is changed."), Of(area));
            area.Input.Paste(" Two\r\nscars. ");
            Assert.AreEqual(("Save description", "@desc me=A scar. Two scars.", (string)null), Of(area));
            area.Tell("A scar. Two scars.");
            Assert.AreEqual(("Save description", (string)null, "Nothing is changed."), Of(area));
        }

        [Test]
        public void AnEmptyBoxTakesTheWordsAway()
        {
            var area = Area("A scar.");
            area.Input.text = "  ";
            Assert.AreEqual(("Clear description", "@desc me=", (string)null), Of(area));
            area.Tell(null);
            Assert.AreEqual(("Save description", (string)null, "Nothing is changed."), Of(area));
        }

        [Test]
        public void NothingGoesBeforeTheServerToldWhatItHolds()
        {
            var area = Area(null);
            area.Input.Paste("Tall.");
            Assert.AreEqual(("Save description", (string)null, TacSimReadCard.NotTold), Of(area, isTold: false));
        }

        [Test]
        public void EightThousandLettersGo_AndATextThatWasStoredLongerDoesNotGoWithMore()
        {
            var area = Area(null);
            area.Input.Paste(new string('x', 8_001));
            Assert.AreEqual("@desc me=" + new string('x', 8_000), Of(area).Item2);
            area = Area(new string('x', 8_100));
            Assert.AreEqual("Nothing is changed.", Of(area).Item3);
            area.Input.text = new string('x', 8_050);
            Assert.AreEqual(("Save description", (string)null, "The game takes 8,000 letters at most."), Of(area));
            area.Input.text = new string('x', 8_000);
            Assert.IsNotNull(Of(area).Item2);
        }

        [Test]
        public void TheEmptyBoxSaysWhatItsOwnerTellsIt()
        {
            var area = Area(null);
            area.Hint = "Not told.";
            area.LayOut("Your own words", 342f, 300f);
            StringAssert.EndsWith("Not told.", area.Words);
            Assert.AreEqual(TacSimKitTextArea.LeastBox, area.BoxHeight);
        }
    }
}
