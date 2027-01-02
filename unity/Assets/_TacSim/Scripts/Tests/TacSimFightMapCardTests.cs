#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The map of a fight: what stands on it and at its edge, its sizes, its foot, and what a press does.</summary>
    public sealed class TacSimFightMapCardTests : FightSeat
    {
        private TacSimFightMapCard Card => (TacSimFightMapCard)Fight.PartOf(TacSimFightPlace.Map);
        private TacSimGroundMap Map => Card.Map;
        private void Size(string size)
        {
            Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(one => one.name == $"{TacSimFightMapCard.SizesName}_{size}").onClick.Invoke();
            Tick();
        }

        private void Crowd() => Push(ScreenPictures.Crowd(), FightFrames.Ground);
        private void PressAt(Vector2 meters)
        {
            Sent.Clear();
            Map.Press(Map.PlaceOf(meters));
        }

        private static Vector2 Middle(int x, int y) => TacSimFightMapData.Middle((x, y));

        // ---- The ground --------------------------------------------------------------------------------------

        /// <summary>The view draws a ground that stands in. Nothing of it reaches the card.</summary>
        [Test]
        public void WithoutTheRealGroundItSaysThatItAsks()
        {
            Push(FightFrames.Hold);
            Assert.IsNotEmpty(Game.ArenaStage.TerrainGrid.KeySpots);
            Assert.AreEqual("MAP\nAsking for the map.\nsight 600 m", Card.Words);
            Assert.IsNull(Map.Ground);
            Push(FightFrames.Hold, FightFrames.Ground);
            StringAssert.StartsWith("PROVING GROUND", Card.Words);
        }

        [Test]
        public void ItOpensAtAKilometerAroundTheMachineAndGoesWithIt()
        {
            Crowd();
            Assert.AreEqual(new Rect(745f, 475f, 1_000f, 1_000f), Map.View);
            Assert.AreEqual(Map.Picture.sizeDelta / 2f, Map.OwnPlace);
            Size(TacSimFightMapCard.Near);
            Assert.AreEqual(500f, Map.View.width);
            Size(TacSimFightMapCard.All);
            Assert.AreEqual(new Rect(0f, 0f, 2_560f, 2_560f), Map.View);
            int painted = Map.Painted;
            Push(ScreenPictures.Crowd().With(@"{ ""x_cm"": 150500 }"));
            Assert.AreEqual(painted, Map.Painted, "a drive paints nothing anew");
            Hud.ResetSessionState();
            Crowd();
            Assert.AreEqual(1_000f, Map.View.width, "the next player begins with that one");
        }

        [Test]
        public void AYardKeepsItsTrueShape()
        {
            Push(FightFrames.Tank, FightFrames.Yard);
            Size(TacSimFightMapCard.All);
            Assert.AreEqual(new Rect(0f, -160f, 960f, 960f), Map.View, "960 by 640 m in the middle of a square");
        }

        /// <summary>A window of a large ground: the third size is that of what is loaded, and what is not has stripes and its own words.</summary>
        [Test]
        public void AWindowSaysWhatIsLoaded()
        {
            Push(ScreenPictures.AtTheEdge(), ScreenPictures.Window());
            Size(TacSimFightMapCard.All);
            Assert.AreEqual(new Rect(600f, 480f, 960f, 960f), Map.View);
            Assert.IsTrue(Hud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Any(one => one.text == "all loaded"));
            Size(TacSimFightMapCard.Far);
            Map.Hover(Map.PlaceOf(Middle(160, 110)));
            Assert.AreEqual("not loaded · (160, 110)", Card.Under);
            PressAt(Middle(160, 110));
            CollectionAssert.AreEqual(new[] { "drive 160,110" }, Sent, "the ground under the pointer, and not the edge of the window");
        }

        // ---- What stands on it -------------------------------------------------------------------------------

        [Test]
        public void WhatLiesOutsideStandsAtTheEdgeButNoFriendAndNoWreck()
        {
            Crowd();
            string[] names = Map.Names.Select(name => name.Mark.Name).ToArray();
            foreach (string name in new[] { "BA", "C · 987 m", "A · 600 m", "BK · 689 m" }) CollectionAssert.Contains(names, name);
            Assert.IsTrue(Map.Marks.Any(mark => mark.Key == "X4"), "its arrow stands there also where its name has no room");
            Assert.IsFalse(names.Any(name => name.StartsWith("RK")), "a friend 900 m away");
            var things = TacSimFightMapCard.Things(Fight.Frame, Fight.Ground, Fight.Contacts, Fight.At, 0f);
            Assert.IsFalse(things.Single(one => one.Key == "W2").StaysAtEdge);
            Assert.IsTrue(things.Single(one => one.Key == "N1").StaysAtEdge);
            Assert.IsTrue(things.Where(one => one.IsRinged).Select(one => one.Key).SequenceEqual(new[] { "BA" }), "the lock alone");
            Assert.IsFalse(things.Any(one => one.IsOfQuest), "the diamond of the quest is not for a fight");
            int[] ranks = new[] { "own", "BA", "C", "A", "RC", "X3", "RB", "N1", "W2" }.Select(key => things.Single(one => one.Key == key).Rank).ToArray();
            CollectionAssert.IsOrdered(ranks);
            Assert.AreEqual(ranks.Length, ranks.Distinct().Count());
        }

        /// <summary>One that nobody can place has a row in the list and no mark.</summary>
        [Test]
        public void AContactWithoutAPlaceHasNoMark()
        {
            var frame = ScreenPictures.Crowd();
            frame["contacts"][0]["cell"] = JsonNode.Null;
            Push(frame, FightFrames.Ground);
            Assert.IsTrue(Fight.Contacts.Any(one => one.Id == "BA"));
            Assert.IsFalse(Map.Marks.Any(mark => mark.Key == "BA"));
        }

        /// <summary>130 m to a side: six cells on each side of the middle one.</summary>
        [Test]
        public void TheZoneIsASquareInItsTrueSize()
        {
            Crowd();
            var more = TacSimFightMapCard.More(Fight.Frame, Fight.Ground, TacSimFightMapCard.Far, Fight.At);
            Assert.AreEqual(new Rect(1_230f, 910f, 130f, 130f), more.Zone.Value);
            Assert.AreEqual(1, more.Ways.Count, "the way to the goal");
            Assert.AreEqual(Middle(106, 194), more.Ways[0].To);
            Assert.AreEqual(600f, more.Ring.Value.Radius);
            Push(FightFrames.Tank.With(@"{ ""sight_m"": 0 }"), FightFrames.Yard);
            more = TacSimFightMapCard.More(Fight.Frame, Fight.Ground, TacSimFightMapCard.Far, Fight.At);
            Assert.IsTrue(more.Zone == null && more.Ring == null && more.Ways.Count == 0);
            StringAssert.EndsWith(TacSimFightMapCard.NoSight, Card.Words);
            // The server sends the reach of the sight of a wreck too, and the contacts say that it has no sensors.
            Push(FightFrames.Tank.With(@"{ ""sight_m"": 450, ""wreck"": true }"), FightFrames.Yard);
            Assert.IsNull(TacSimFightMapCard.More(Fight.Frame, Fight.Ground, TacSimFightMapCard.Far, Fight.At).Ring);
            StringAssert.DoesNotContain("sight", Card.Words);
        }

        [Test]
        public void AGoalThatIsNoPlaceHasAMarkAndAPlaceIsLit()
        {
            Crowd();
            var things = TacSimFightMapCard.Things(Fight.Frame, Fight.Ground, Fight.Contacts, Fight.At, 0f);
            Assert.AreEqual("C", things.Single(one => one.IsLit).Key);
            Assert.IsFalse(things.Any(one => one.Key == TacSimFightMapCard.GoalKey));
            Push(ScreenPictures.Crowd().With(@"{ ""motor"": { ""goal"": [120, 110], ""outcome"": null } }"));
            things = TacSimFightMapCard.Things(Fight.Frame, Fight.Ground, Fight.Contacts, Fight.At, 0f);
            Assert.AreEqual(Middle(120, 110), things.Single(one => one.Key == TacSimFightMapCard.GoalKey).Meters);
            Assert.IsFalse(things.Any(one => one.IsLit));
        }

        // ---- A press -----------------------------------------------------------------------------------------

        [Test]
        public void APressIsTheActOfWhatIsUnderIt()
        {
            Crowd();
            PressAt(Middle(124 - 28, 97 - 15));
            CollectionAssert.AreEqual(new[] { "lock RC" }, Sent);
            PressAt(Middle(124 + 6, 97 - 5));
            CollectionAssert.AreEqual(new[] { "lock RB" }, Sent, "a friend too");
            PressAt(Middle(144, 111));
            CollectionAssert.AreEqual(new[] { "drive F" }, Sent);
            PressAt(Middle(110, 70));
            CollectionAssert.AreEqual(new[] { "drive 110,70" }, Sent);
            PressAt(Middle(119, 112));
            CollectionAssert.IsEmpty(Sent, "the lock has it already, and nobody drives onto it");
            Assert.IsTrue(Fight.Notice == null && Fight.WhyOff == null, "and nothing is refused");
            PressAt(Middle(124, 97));
            CollectionAssert.IsEmpty(Sent, "the own machine");
            PressAt(Middle(124 - 6, 97 + 34));
            CollectionAssert.IsEmpty(Sent, "a wreck");
            Assert.AreEqual("W2 is a wreck.", Fight.WhyOff);
        }

        [Test]
        public void APressWithThePowerOffSaysWhy()
        {
            Push(ScreenPictures.Crowd().With(@"{ ""power"": ""off"" }"), FightFrames.Ground);
            PressAt(Middle(110, 70));
            CollectionAssert.IsEmpty(Sent);
            Assert.AreEqual(TacSimFightWords.PowerOff, Fight.WhyOff);
            PressAt(Middle(124 - 28, 97 - 15));
            CollectionAssert.AreEqual(new[] { "lock RC" }, Sent, "a cold machine still locks");
        }

        [Test]
        public void BeyondTheEndOfTheGroundThereIsNothingToDriveTo()
        {
            Push(FightFrames.Tank, FightFrames.Yard);
            PressAt(new Vector2(-50f, 45f));
            CollectionAssert.IsEmpty(Sent);
            Map.Hover(Map.PlaceOf(new Vector2(-50f, 45f)));
            Assert.IsNull(Card.Under);
        }

        // ---- The foot ----------------------------------------------------------------------------------------

        [Test]
        public void TheFootNamesThePlacesOrWhatIsUnderThePointer()
        {
            Crowd();
            StringAssert.Contains("A The Ford    B The Crossroads    C North Barn\nE East Compound    F The Bluff    sight 600 m", Card.Words);
            Map.Hover(Map.PlaceOf(Middle(124 - 28, 97 - 15)));
            Assert.AreEqual("RC", Fight.PointedAt, "the list lights the same one");
            Assert.AreEqual("RC · line tank · hostile · 318 m", Card.Under);
            Map.Hover(Map.PlaceOf(Middle(124 - 14, 97 + 22)));
            Assert.AreEqual("X3 · not told apart · 261 m", Card.Under);
            Map.Hover(Map.PlaceOf(Middle(144, 111)));
            Assert.AreEqual("F · The Bluff · 244 m", Card.Under);
            Map.Hover(Map.PlaceOf(Middle(110, 97)));
            Assert.AreEqual("road · (110, 97)", Card.Under);
            Map.Hover(null);
            Assert.IsNull(Card.Under);
        }

        /// <summary>None is left out without a word.</summary>
        [Test]
        public void NamesWithoutRoomAreCounted()
        {
            var ground = FightFrames.Ground;
            foreach (var spot in ground["spots"].AsArray()) spot["name"] = JsonNode.FromString("The Old Waterworks Road");
            Push(FightFrames.Hold, ground);
            StringAssert.EndsWith("A The Old Waterworks Road\nB The Old Waterworks Road    4 more", Card.Words);
        }

        [Test]
        public void WithTheLogOpenTheNamesGoAndTheHeadStays()
        {
            Crowd();
            Hud.ToggleCommsExpanded();
            Tick();
            StringAssert.DoesNotContain("A The Ford", Card.Words);
            StringAssert.Contains("sight 600 m", Card.Words);
            StringAssert.StartsWith("PROVING GROUND", Card.Words);
        }

        [Test]
        public void TheArrowGoesOnBetweenTwoFrames()
        {
            Crowd();
            var before = Map.OwnPlace;
            Game.ArenaStage.State.Xm += 50f;
            Card.Follow();
            Assert.AreEqual(50f * Map.Picture.sizeDelta.x / 1_000f, Map.OwnPlace.x - before.x, 0.01f);
        }

        [TestCase("tacsim.arena.proving_ground", "Proving ground"), TestCase("fixture_yard", "Fixture yard"), TestCase("", "Map")]
        public void TheNameOfTheGround(string surface, string says) => Assert.AreEqual(says, TacSimFightMapCard.NameOf(surface));

        /// <summary>A figure never lies on a name: the one of the ring steps back, since the line under the map has it.</summary>
        [Test]
        public void TheFigureOfTheRingStepsBackForAName()
        {
            Push(ScreenPictures.Eleven(), FightFrames.Ground);
            var layer = Fight.Into(TacSimFightPlace.Map);
            var ring = layer.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == "GroundMapRing");
            Assert.IsFalse(ring.gameObject.activeSelf, "the name of a place at the edge stands there");
            StringAssert.Contains("sight 450 m", Fight.PartOf(TacSimFightPlace.Map).Words);
            Push(ScreenPictures.Eleven().With(@"{ ""x_cm"": 124000, ""y_cm"": 97000, ""cell"": [124, 97], ""sight_m"": 300, ""contacts"": [] }"));
            Tick();
            Assert.IsTrue(ring.gameObject.activeSelf);
        }
    }
}
#endif
