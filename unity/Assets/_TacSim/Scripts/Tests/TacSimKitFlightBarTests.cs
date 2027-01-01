using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Part = TacSim.World.TacSimFlight.Part;

namespace TacSim.Tests
{
    /// <summary>The bar of a flight: what is over is light and what is ahead is dark, leg by leg.</summary>
    [TestFixture]
    internal sealed class TacSimKitFlightBarTests
    {
        private static readonly (Part Kind, float From, float Until)[] TwoLegs =
        {
            (Part.Burn, 0f, 0.1f), (Part.Coast, 0.1f, 0.3f), (Part.Brake, 0.3f, 0.4f), (Part.Burn, 0.4f, 0.5f), (Part.Coast, 0.5f, 0.9f), (Part.Brake, 0.9f, 1f),
        };

        private GameObject _root;
        private TacSimKitFlightBar _bar;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("FlightBar", typeof(RectTransform));
            _bar = new TacSimKitFlightBar(_root.transform, null);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private (string Name, float From, float Until)[] Shown => _bar.Root.GetComponentsInChildren<Image>(true).Where(image => image.gameObject.activeSelf && image.name.Contains("_"))
            .Select(image => (image.name, image.rectTransform.offsetMin.x, image.rectTransform.offsetMax.x)).OrderBy(one => one.Item2).ToArray();
        private Image Piece(string name) => _bar.Root.GetComponentsInChildren<Image>(true).First(image => image.name == name);

        [Test]
        public void TwoLegsWithACoastHaveSixParts_AndAGapBetweenTheLegs()
        {
            var legs = TacSimKitFlightBar.LegsOf(TwoLegs);
            CollectionAssert.AreEqual(new[] { 0.4f, 1f }, legs);
            Assert.AreEqual(39f, _bar.Show(TwoLegs, legs, 0.6f, 600f));
            CollectionAssert.AreEqual(new[]
            {
                ("Over_0", 0f, 60f), ("Over_1", 60f, 180f), ("Over_2", 180f, 238f), ("Over_3", 240f, 300f), ("Over_4", 300f, 360f), ("Ahead_4", 360f, 540f), ("Ahead_5", 540f, 600f),
            }, Shown);
            Assert.AreEqual((359f, 2f, 26f), (Piece("Mark").rectTransform.offsetMin.x, Piece("Mark").rectTransform.sizeDelta.x, Piece("Mark").rectTransform.sizeDelta.y));
            Assert.AreSame(TacSimKitBar.Hatch(mirrored: false, dark: false), Piece("Over_0").sprite);
            Assert.AreSame(TacSimKitBar.Hatch(mirrored: true, dark: false), Piece("Over_2").sprite);
            Assert.AreSame(TacSimKitBar.Hatch(mirrored: true, dark: true), Piece("Ahead_5").sprite);
            Assert.AreEqual(((Sprite)null, TacSimPalette.TextSecondary, TacSimPalette.Track), (Piece("Over_4").sprite, Piece("Over_4").color, Piece("Ahead_4").color), "the drive is off: flat");
            Assert.AreEqual("Burn | Coast | Brake | Burn | Coast | Brake", _bar.Shown);
        }

        [TestCase(0f, "Ahead_0 Ahead_1")]
        [TestCase(1f, "Over_0 Over_1")]
        [TestCase(0.75f, "Over_0 Over_1 Ahead_1")]
        public void AShortFlightHasNoCoast_AndItsMarkStaysOnIt(float progress, string pieces)
        {
            _bar.Show(new[] { (Part.Burn, 0f, 0.5f), (Part.Brake, 0.5f, 1f) }, null, progress, 200f);
            Assert.AreEqual(pieces, string.Join(" ", Shown.Select(one => one.Name)));
            var mark = Piece("Mark").rectTransform;
            Assert.IsTrue(mark.offsetMin.x >= 0f && mark.offsetMax.x <= 200f);
        }

        /// <summary>In CI a letter is 8 wide: `Burn` has no room in 30.</summary>
        [Test]
        public void AWordWithoutRoomIsLeftOut()
        {
            _bar.Show(new[] { (Part.Burn, 0f, 0.05f), (Part.Coast, 0.05f, 0.95f), (Part.Brake, 0.95f, 1f) }, null, 0.5f, 600f);
            Assert.AreEqual("Coast", _bar.Shown);
        }

        [Test]
        public void WithoutAPlanItIsPlain_AndAStoppedShipHasAPieceForEachLegAndNoMark()
        {
            Assert.AreEqual(14f, _bar.Show(null, null, 0.25f, 400f));
            CollectionAssert.AreEqual(new[] { ("Over_0", 0f, 100f), ("Ahead_0", 100f, 400f) }, Shown);
            _bar.Show(null, new[] { 0.25f, 1f }, null, 400f);
            CollectionAssert.AreEqual(new[] { ("Ahead_0", 0f, 98f), ("Ahead_1", 100f, 400f) }, Shown);
            Assert.AreEqual((false, string.Empty), (Piece("Mark").gameObject.activeSelf, _bar.Shown));
        }
    }
}
