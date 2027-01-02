using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The ground of a fight as the server tells it: the whole of it, or a window around the machine.</summary>
    public sealed class TacSimFightMapDataTests
    {
        internal static TacSimFightMapData Yard => TacSimFightMapData.Read(TacSimFightFrameTests.Json("arena_map"));
        internal static TacSimFightMapData Ground => TacSimFightMapData.Read(TacSimFightFrameTests.Json("arena_map_ground"));

        /// <summary>A window of 64 by 64 cells of a ground that has 512, with a road in its first row.</summary>
        internal static TacSimFightMapData Window(int x0, int y0, long match = 7) => TacSimFightMapData.Read(JsonNode.Parse($@"{{ ""match"": {match}, ""surface"": ""tacsim.site.ahuna"", ""width"": 64, ""height"": 64, ""cell_cm"": 1000,
            ""origin_cell"": [{x0}, {y0}], ""extent"": [512, 512], ""legend"": [["","", ""ground""], [""="", ""road""]], ""spots"": [],
            ""rows"": [[[""="", 64]]{string.Concat(Enumerable.Repeat(@", [["","", 64]]", 63))}] }}"));

        [Test]
        public void TheRecordedGroundBeginsInTheSouth()
        {
            var ground = Ground;
            Assert.AreEqual((256, 256, false), (ground.Width, ground.Height, ground.IsWindow));
            Assert.AreEqual(new Rect(0f, 0f, 2_560f, 2_560f), ground.Shown);
            CollectionAssert.AreEqual(new[] { "A", "B", "C", "E", "F" }, ground.Places.Select(one => one.Letter), "as sent, without a D");
            Assert.AreEqual("The Ford", ground.Places[0].Name);
            Assert.AreEqual((64, 97), ground.Places[0].Cell);
            Assert.AreEqual("The Crossroads", ground.Near((129, 100), 300f).Name);
            Assert.IsNull(ground.Near((0, 0), 300f));
            Assert.AreEqual(TacSimFightGround.Road, ground.GroundAt(129, 97));
            Assert.Greater(Enumerable.Range(0, 256).Max(x => ground.HeightAt(x, 111)), 0.5f, "it has hills");
            Assert.IsFalse(ground.WantsAnother((2, 2)), "the whole of it is there");
        }

        [Test]
        public void TheFirstRowIsTheSouthEdge()
        {
            var window = Window(0, 0);
            Assert.AreEqual(TacSimFightGround.Road, window.GroundAt(5, 0));
            Assert.AreEqual(TacSimFightGround.Open, window.GroundAt(5, 1));
            Assert.AreEqual((5, 0), window.CellAt(new Vector2(55f, 5f)));
        }

        [Test]
        public void WhatIsOutsideAWindowIsNotOpenGround()
        {
            var window = Window(100, 200);
            Assert.IsTrue(window.IsWindow);
            Assert.AreEqual(new Rect(1_000f, 2_000f, 640f, 640f), window.Shown);
            Assert.AreEqual(5_120f, window.Whole.width);
            Assert.AreEqual(TacSimFightGround.Road, window.GroundAt(100, 200));
            Assert.AreEqual(TacSimFightGround.Untold, window.GroundAt(99, 200));
            Assert.IsNull(window.WordAt(99, 200));
            Assert.AreEqual("road", window.WordAt(100, 200));
            Assert.AreEqual((100, 263), window.CellAt(new Vector2(0f, 9_000f)), "kept on what is loaded");
        }

        [Test]
        public void AWindowIsAskedForAgainNearAnEdgeThatIsNoEdgeOfTheGround()
        {
            var window = Window(100, 200);
            Assert.IsFalse(window.WantsAnother((132, 232)));
            Assert.IsFalse(window.WantsAnother((116, 232)));
            Assert.IsTrue(window.WantsAnother((115, 232)), "nearer than a quarter of its side");
            Assert.IsTrue(window.WantsAnother((132, 250)));
            Assert.IsFalse(Window(0, 0).WantsAnother((3, 3)), "the ground ends there");
            Assert.IsTrue(Window(0, 0).WantsAnother((3, 60)));
            Assert.IsFalse(Window(448, 448).WantsAnother((508, 508)));
        }

        [Test]
        public void TheGroundIsAskedForUntilItIsThere()
        {
            var asks = new TacSimFightMapAsks();
            Assert.IsTrue(asks.IsDue(7, null, null, 100.0));
            Assert.IsFalse(asks.IsDue(7, null, null, 104.9));
            Assert.IsTrue(asks.IsDue(7, null, null, 105.0));
            Assert.IsFalse(asks.IsDue(7, (132, 232), Window(100, 200), 200.0), "it is there");
            Assert.IsTrue(asks.IsDue(7, (110, 232), Window(100, 200), 200.0), "near its edge");
            Assert.IsFalse(asks.IsDue(7, (108, 232), Window(100, 200), 229.0), "not oftener than every 30 s");
            Assert.IsTrue(asks.IsDue(7, (108, 232), Window(100, 200), 230.0));
            Assert.IsFalse(asks.IsDue(7, (108, 232), Window(76, 200), 300.0), "the next window has it in the middle");
            Assert.IsTrue(asks.IsDue(8, (108, 232), Window(76, 200), 300.1), "another match has another ground");
        }

        [Test]
        public void TheWordsOfTheServerAreCut()
        {
            var ground = Ground;
            var woods = (from y in Enumerable.Range(0, 256) from x in Enumerable.Range(0, 256) where ground.GroundAt(x, y) == TacSimFightGround.Woods select (x, y)).First();
            Assert.AreEqual("woods, light", ground.WordAt(woods.x, woods.y));
        }

        [Test]
        public void AFrameWithoutGroundHasNone()
        {
            Assert.IsNull(TacSimFightMapData.Read(null));
            Assert.IsNull(TacSimFightMapData.Read(JsonNode.Parse(@"{ ""seated"": false }")));
            Assert.IsTrue(Yard.HasGroundOf(Yard));
            Assert.IsFalse(Window(0, 0).HasGroundOf(Window(1, 0)));
        }
    }
}
