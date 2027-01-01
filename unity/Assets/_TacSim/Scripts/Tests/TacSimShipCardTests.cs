using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The seat and the state of the ship at the quiet helm. What the last frame did not have is not there, and is never 0.</summary>
    [TestFixture]
    internal sealed class TacSimShipCardTests
    {
        private HelmRig _rig;

        [SetUp]
        public void SetUp() => _rig = new HelmRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private string Words => _rig.Hud.ShipCard.Words;

        [Test]
        public void ItSaysTheSeatAndFourFigures()
        {
            _rig.Lies("under_way", HelmRig.UnderWay);
            _rig.Flies("passage");
            Assert.AreEqual("Seat Command\nHull 91%\nHeat 0%\nEmissions Standard\nDecoys 4", Words);
            var card = _rig.Part(TacSimWindowRoom.ShipCard);
            Assert.AreEqual((24f, -99f, 444f, -209f), (card.offsetMin.x, card.offsetMax.y, card.offsetMax.x, card.offsetMin.y));
            var gauges = card.GetComponentsInChildren<RectTransform>().Where(one => one.name == TacSimKitGauge.Name).ToList();
            CollectionAssert.AreEqual(new[] { 14f, 115f, 216f, 317f }, gauges.Select(one => one.offsetMin.x));
            CollectionAssert.AreEqual(new[] { true, true, false, false }, gauges.Select(one => one.Find(TacSimKitGauge.TrackName).gameObject.activeSelf), "only a share has a bar");
        }

        [TestCase(@",""heat_permille"":120,""emcon"":""std"",""decoys_remaining"":0", "Heat 12%\nEmissions Standard\nDecoys 0")]
        [TestCase(@",""hull_pct"":91,""emcon"":""ghost"",""decoys_remaining"":4", "Hull 91%\nEmissions Ghost\nDecoys 4")]
        [TestCase(@",""hull_pct"":91,""heat_permille"":0,""decoys_remaining"":4", "Hull 91%\nHeat 0%\nDecoys 4")]
        [TestCase(@",""hull_pct"":91,""heat_permille"":0,""emcon"":""passive"",""decoys_remaining"":null", "Hull 91%\nHeat 0%\nEmissions Passive")]
        [TestCase("", "")]
        public void AFrameWithoutAKey_HasNoFigureForIt(string told, string figures)
        {
            _rig.Lies("docked");
            _rig.Flies("docked");
            _rig.Flies("docked", told);
            Assert.AreEqual(figures.Length == 0 ? "Seat Command" : $"Seat Command\n{figures}", Words);
        }

        [TestCase(@"{""seat"":""ew"",""assigned"":true}", "Electronic warfare")]
        [TestCase(@"{""seat"":""flight_ops"",""assigned"":true}", "Flight ops")]
        [TestCase("null", "No station")]
        public void TheSeat_InWords(string bridge, string word)
        {
            _rig.Lies("docked");
            _rig.Flies("docked", bridge: bridge);
            StringAssert.StartsWith($"Seat {word}\n", Words);
        }

        [Test]
        public void AFault_IsALineWithASign_AndAWreckIsRed()
        {
            _rig.Lies("under_way", HelmRig.UnderWay);
            _rig.Flies("passage");
            var card = _rig.Part(TacSimWindowRoom.ShipCard);
            bool Sign() => card.Find("FaultSign").gameObject.activeSelf;
            Color Hull() => card.GetComponentsInChildren<Text>().First(text => text.text.EndsWith("%")).color;
            Assert.AreEqual((false, TacSimPalette.Text), (Sign(), Hull()));
            _rig.Flies("passage", HelmRig.Told + @",""damaged_subsystems"":[""radiator"",""pdc""]");
            StringAssert.EndsWith("\nDamaged: radiator, point defense", Words);
            Assert.AreEqual((true, TacSimPalette.Text), (Sign(), Hull()));
            _rig.Lies("elsewhere");
            _rig.Flies("adrift", @",""hull_pct"":40,""damaged_subsystems"":[""radiator"",""drive"",""pdc"",""sensor""]");
            Assert.AreEqual("Seat Command\nHull 40%\nWreck. Damaged: radiator, drive, point defense, sensors", Words, "a wreck by what the ship does, and not by its hull");
            Assert.AreEqual(TacSimPalette.Red, Hull());
            _rig.Flies("adrift", @",""hull_pct"":40");
            StringAssert.EndsWith("\nWreck.", Words);
            Assert.AreEqual("Damaged: warp core", TacSimHelmWords.Faults(false, new[] { "warp_core" }), "a word that this client does not know");
        }

        [Test]
        public void WithoutAFrame_ItSaysSo_AndHasNoFigure()
        {
            _rig.Lies("docked");
            _rig.Frame();
            Assert.AreEqual(TacSimShipCard.NotAnswered, Words);
            _rig.Lies("elsewhere");
            _rig.Game.SpaceStage.ApplyCockpitFeed(TacSim.Core.JsonNode.Parse(@"{""active"":false}"));
            _rig.Frame();
            Assert.AreEqual(TacSimShipCard.NothingTold, Words, "the server has answered, and nobody has to wait");
        }
    }
}
