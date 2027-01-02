#if !UNITY_5_3_OR_NEWER
using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The header of a fight and the card of the own machine.</summary>
    public sealed class TacSimUnitCardTests : FightSeat
    {
        private string Card => Fight.PartOf(TacSimFightPlace.Unit).Words;
        private string[] Header => Fight.PartOf(TacSimFightPlace.Header).Words.Split('\n');
        private static TacSimFightFrame Read(JsonNode frame) => TacSimFightFrame.Read(frame);

        // ---- The header --------------------------------------------------------------------------------------

        [Test]
        public void TheHeaderNamesThePlaceAndWhatIsPlayed()
        {
            string Kicker(JsonNode frame, TacSimFightWhere where, (int, int)? size = null) => TacSimFightHeader.Kicker(Read(frame), where, size);
            Assert.AreEqual("Simulator center · Hold 6 v 6", Kicker(FightFrames.Hold, TacSimFightWhere.Center, (6, 6)));
            Assert.AreEqual("Simulator center · Hold", Kicker(FightFrames.Hold, TacSimFightWhere.Center), "nobody told the size");
            Assert.AreEqual("Simulator center · Range", Kicker(FightFrames.Tank.With(@"{ ""mode"": ""range"" }"), TacSimFightWhere.Center, (1, 1)), "a range has no sides");
            Assert.AreEqual("Onboard simulator · Salt Moth · Skirmish 1 v 1", Kicker(FightFrames.Tank.With(FightFrames.Ship), TacSimFightWhere.Bay, (1, 1)));
            Assert.AreEqual("Open field 1 · Ahuna Flank", Kicker(FightFrames.Field, TacSimFightWhere.Field, (6, 6)), "a field is no match");
        }

        [Test]
        public void TheHeaderStandsOnTheScreenWithPlaceAndHeading()
        {
            Push(FightFrames.Hold, FightFrames.Ground);
            Assert.AreEqual("RU", Header[1]);
            StringAssert.EndsWith(" your time · near The Crossroads · heading 090°", Header[2]);
            Hud.ShowPlace(default);
            StringAssert.Contains("near The Crossroads", Hud.PlaceWords);
            Push(FightFrames.Hold.With(@"{ ""x_cm"": 124500, ""y_cm"": 60500, ""t_ms"": 9250, ""cell"": [124, 60] }"));
            StringAssert.Contains(" · (124, 60) · ", Header[2], "no place within 300 m");
        }

        [Test]
        public void WithoutTheRealGroundNoPlaceIsNear()
        {
            Push(FightFrames.Hold);
            Assert.IsNotNull(Game.ArenaStage.TerrainGrid, "the view has one that stands in");
            StringAssert.Contains(" · (124, 97) · ", Header[2]);
        }

        // ---- The card ----------------------------------------------------------------------------------------

        [Test]
        public void TheCardSaysWhatTheFrameSays()
        {
            Push(FightFrames.Tank);
            StringAssert.Contains("RA Line tank · red team", Card);
            foreach (string line in new[] { "Power online", "Speed 43 of 54 kph", "Heading 045°", "Heat 40 of 100", "! Right track gone · left track, armor 4 of 24" }) CollectionAssert.Contains(Card.Split('\n'), line);
            Push(FightFrames.Field);
            StringAssert.Contains("Line tank · party R", Card, "no team in a field");
        }

        /// <summary>A machine without heat has no gauge, also after a frame that had one, and never 0.</summary>
        [Test]
        public void WithoutHeatThereIsNoColumn()
        {
            Push(FightFrames.Tank);
            StringAssert.Contains("Heat", Card);
            Push(FightFrames.Tank.With(@"{ ""heat"": null }"));
            StringAssert.DoesNotContain("Heat", Card);
        }

        [Test]
        public void WhatNobodyToldIsUnknownAndNeverNothing()
        {
            Push(FightFrames.Tank.With(@"{ ""speed_kph"": null, ""power"": ""odd"" }"));
            StringAssert.Contains("Speed unknown", Card);
            StringAssert.Contains("Power unknown", Card);
            Assert.AreEqual("12 kph", TacSimUnitCard.Speed(Read(FightFrames.Tank.With(@"{ ""speed_kph"": 12, ""max_speed_kph"": null }"))));
            Assert.AreEqual("back 5 kph", TacSimUnitCard.Speed(Read(FightFrames.Tank.With(@"{ ""speed_kph"": -5 }"))));
            Assert.AreEqual(5f / 27f, TacSimUnitCard.SpeedShare(Read(FightFrames.Tank.With(@"{ ""speed_kph"": -5 }"))).Value, 0.001f, "against the most that it goes back");
        }

        [TestCase("off", "off"), TestCase("starting", "coming up"), TestCase("online", "online")]
        public void Power(string told, string says) => Assert.AreEqual(says, TacSimUnitCard.Power(Read(FightFrames.Tank.With($@"{{ ""power"": ""{told}"" }}"))));

        [TestCase(50, false, false), TestCase(51, false, true), TestCase(20, true, true)]
        public void RedHeatHasASign(int heat, bool over, bool hot)
        {
            Push(FightFrames.Tank.With($@"{{ ""heat"": {{ ""heat"": {heat}, ""max"": 60, ""overheated"": {(over ? "true" : "false")} }} }}"));
            var sign = Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == TacSimUnitCard.HeatSignName);
            Assert.AreEqual(hot, sign.gameObject.activeSelf);
        }

        private static string Part(string id, string condition, int armor, int most, string inside) => $@"{{ ""id"": ""{id}"", ""condition"": ""{condition}"", ""internals"": {inside}, ""internals_max"": {(inside == "null" ? "null" : "130")}, ""facets"": {(most == 0 ? "[]" : $@"[{{ ""id"": ""front"", ""armor"": {armor}, ""armor_max"": {most} }}]")} }}";

        private static string[] Trouble(params string[] parts) => TacSimUnitCard.Trouble(Read(FightFrames.Tank.With($@"{{ ""sections"": [{string.Join(",", parts)}] }}"))).ToArray();

        /// <summary>`gone` is a part that the server calls destroyed. One with its plate at 0 is still there.</summary>
        [Test]
        public void TroubleIsSaidByThePart()
        {
            CollectionAssert.AreEqual(new[] { "left arm gone" }, Trouble(Part("left_arm", "destroyed", 0, 230, "0")));
            CollectionAssert.AreEqual(new[] { "left arm: no front armor, 90 of 130 inside" }, Trouble(Part("left_arm", "damaged", 0, 230, "90")));
            CollectionAssert.AreEqual(new[] { "left arm: no front armor" }, Trouble(Part("left_arm", "damaged", 0, 230, "null")), "nothing inside is not 100");
            CollectionAssert.AreEqual(new[] { "right arm, front 5 of 200" }, Trouble(Part("right_arm", "damaged", 5, 200, "130")));
            CollectionAssert.AreEqual(new[] { "engine, 20 of 130 inside" }, Trouble(Part("engine", "damaged", 0, 0, "20")), "it has no plate");
            CollectionAssert.IsEmpty(Trouble(Part("torso", "intact", 101, 400, "130")));
            CollectionAssert.AreEqual(new[] { "head gone", "left arm: no front armor, 130 of 130 inside", "torso, front 90 of 400" },
                Trouble(Part("torso", "damaged", 90, 400, "130"), Part("head", "destroyed", 0, 170, "0"), Part("left_arm", "damaged", 0, 230, "130")), "the worst first");
        }

        [Test]
        public void TheLineHasTheWorstTwoAndCountsTheRest()
        {
            string Hit(params string[] parts) => $@"{{ ""sections"": [{string.Join(",", parts)}] }}";
            Push(FightFrames.Tank.With(Hit(Part("a", "destroyed", 0, 9, "0"), Part("b", "destroyed", 0, 9, "0"), Part("c", "destroyed", 0, 9, "0"))));
            StringAssert.Contains("! A gone · b gone · 1 more", Card);
            Push(FightFrames.Tank.With(Hit(Part("left_arm", "damaged", 0, 230, "90"), Part("right_arm", "damaged", 0, 230, "90"))));
            StringAssert.Contains("! Left arm: no front armor, 90 of 130 inside · 1 more", Card, "no room for both");
        }

        [Test]
        public void JammerAndJammedAreWords()
        {
            Push(FightFrames.Tank.With(@"{ ""ecm"": ""on"", ""receiver"": { ""reach_percent"": 40 } }"));
            StringAssert.Contains("sight jammed · jammer on", Card);
            Push(FightFrames.Tank.With(@"{ ""ecm"": ""off"" }"));
            StringAssert.DoesNotContain("jam", Card);
            Push(FightFrames.Tank.With(@"{ ""wreck"": true }"));
            StringAssert.Contains("! Your machine is a wreck.", Card);
        }

        [Test]
        public void TheHeadingGoesOnBetweenTwoFrames()
        {
            Push(FightFrames.Tank);
            var figure = Hud.GetComponentsInChildren<UnityEngine.UI.Text>(true);
            Game.ArenaStage.State.HeadingDeg = 190f;
            Game.ArenaStage.Helm.Reset();
            Fight.PartOf(TacSimFightPlace.Unit).Follow();
            Assert.IsTrue(figure.Any(one => one.text == "190°" && one.gameObject.activeSelf));
            Assert.AreEqual("000°", TacSimUnitCard.Degrees(359.7f));
        }
    }
}
#endif
