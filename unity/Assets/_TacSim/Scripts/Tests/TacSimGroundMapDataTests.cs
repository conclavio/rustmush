using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimGroundMapDataTests
    {
        private static TacSimGroundMapData Read(JsonNode frame) => TacSimGroundMapData.Read(frame);

        [Test]
        public void BothViewsOfBothSizes_KnowTheSideOfTheSite()
        {
            foreach (var (frame, side, span) in new[]
            {
                (TacSimGroundFrames.Site("rest"), 256, 1), (TacSimGroundFrames.Site("whole"), 256, 8), (TacSimGroundFrames.Of512("drive"), 512, 1), (TacSimGroundFrames.Of512("site"), 512, 16),
            }) Assert.AreEqual((side, span), (Read(frame).SideOfSite, Read(frame).Span));
            Assert.AreEqual(new Rect(0f, 0f, 2_560f, 2_560f), Read(TacSimGroundFrames.Site("whole")).Shown);
            Assert.AreEqual(new Rect(40f, 80f, 280f, 280f), Read(TacSimGroundFrames.Site("rest")).Shown);
            Assert.IsNull(Read(TacSimGroundFrames.Refused));
        }

        /// <summary>The letters that the server draws, each in the corner of its block, hold the rule of this client at both sizes.</summary>
        [Test]
        public void TheLettersOfTheServer_StandInTheBlocksOfThisClient()
        {
            foreach (var frame in new[] { TacSimGroundFrames.Site("whole"), TacSimGroundFrames.Of512("site"), TacSimGroundFrames.Of512("drive") })
            {
                var map = Read(frame);
                var letters = frame["site"]["marks"]["letters"].AsArray();
                CollectionAssert.IsNotEmpty(letters);
                foreach (var letter in letters)
                {
                    var (x, y) = map.SiteCellAt(map.OfFrameCell(letter[0].AsInt(), letter[1].AsInt()));
                    Assert.AreEqual(letter[2].AsString(), map.BlockOf((x, y)), $"{letter.ToJson()} of {map.SideOfSite}");
                    var block = map.RectOf(letter[2].AsString()).Value;
                    Assert.IsTrue(block.Contains(map.OfFrameCell(letter[0].AsInt(), letter[1].AsInt())));
                    Assert.AreEqual(map.SideOfSite * 10f / 4f, block.width);
                }
            }
            var whole = Read(TacSimGroundFrames.Site("whole"));
            Assert.AreEqual(("A", "P", (string)null, (string)null), (whole.BlockOf((0, 255)), whole.BlockOf((255, 0)), whole.BlockOf((-1, 0)), whole.BlockOf((0, 256))));
            Assert.IsTrue(whole.RectOf("Q") == null && whole.RectOf("a") == null && whole.RectOf(string.Empty) == null && whole.RectOf(null) == null);
        }

        /// <summary>A rig and the ship lie at the same place in both views. The wide cells give the ship to half of their width.</summary>
        [Test]
        public void TheSameThings_LieAtTheSameMeters_InBothViews()
        {
            var (near, whole) = (TacSimGroundFrames.Of512("drive"), TacSimGroundFrames.Of512("site"));
            Assert.AreEqual(new Vector2(2_565f, 2_565f), Read(near).Ship);
            float wide = Read(whole).Span * 10f;
            Assert.LessOrEqual(Mathf.Abs(Read(near).Ship.Value.x - Read(whole).Ship.Value.x), wide / 2f);
            Assert.LessOrEqual(Mathf.Abs(Read(near).Ship.Value.y - Read(whole).Ship.Value.y), wide / 2f);
            // The cell of a rig is a cell of the site in both.
            foreach (var frame in new[] { near, whole })
            {
                var cell = TacSimSiteView.Read(frame).RigOf(1).Cell.Value;
                Assert.AreEqual(new Vector2(2_565f, 2_525f), TacSimGroundMapData.OfSiteCell(cell.X, cell.Y));
                var you = frame["you"];
                var drawn = Read(frame).OfFrameCell(you[0].AsInt(), you[1].AsInt());
                Assert.LessOrEqual(Mathf.Abs(drawn.x - 2_565f), Read(frame).Span * 5f, "the sign in the rows");
                Assert.LessOrEqual(Mathf.Abs(drawn.y - 2_525f), Read(frame).Span * 5f);
            }
            Assert.AreEqual(new Vector2(185f, 225f), TacSimGroundMapData.OfSiteCell(18, 22));
            Assert.AreEqual(Read(TacSimGroundFrames.Site("rest")).OfFrameCell(14, 14), TacSimGroundMapData.OfSiteCell(18, 22));
        }

        /// <summary>A mark says nothing of the ground under it, and no neighbor does. Of the player's own rig the server says it.</summary>
        [Test]
        public void TheGroundUnderAMark_IsNotTold()
        {
            var frame = TacSimGroundFrames.Of512("drive");
            var map = Read(frame);
            Assert.AreEqual(TacSimGroundClass.Rock, map.GroundAt(14, 14), "under the rig, by `under`");
            Assert.AreEqual(TacSimGroundClass.Untold, map.GroundAt(14, 18), "under the ship");
            Assert.AreEqual(TacSimGroundClass.Untold, map.GroundOfSiteCell(256, 256));
            Assert.IsNull(map.GroundOfSiteCell(10, 10), "outside the picture");
            Assert.IsNull(TacSimGroundMapData.WordOf(TacSimGroundClass.Untold));

            var rest = TacSimGroundFrames.Site("rest");
            Assert.AreEqual(TacSimGroundClass.Untold, Read(rest).GroundAt(14, 14), "what lies under the rig can be a reading");
            rest["rows"] = JsonNode.Parse(@"[[["","", 3], [""^"", 2], [""="", 2], [""_"", 1], [""O"", 1], ["" "", 1], [""v"", 1], [""V"", 1], [""2"", 1]]]");
            (rest["width"], rest["height"]) = (JsonNode.FromLong(13), JsonNode.FromLong(1));
            rest["site"]["under"] = JsonNode.NewArray();
            var row = Read(rest);
            CollectionAssert.AreEqual(new[] { "loose", "loose", "loose", "rock", "rock", "ice", "ice", "other", "crater", "closed", null, null, null },
                Enumerable.Range(0, 13).Select(x => TacSimGroundMapData.WordOf(row.GroundAt(x, 0))));
            CollectionAssert.AreEqual(new[] { (145f, false), (155f, true) }, row.Pits.Select(pit => (pit.At.x, pit.IsWorkedOut)));
        }

        [Test]
        public void APitUnderTheRig_IsStillThere_AndOthersHaveTheirCell()
        {
            var frame = TacSimGroundFrames.Site("ended");
            frame["site"]["under"] = JsonNode.Parse(@"[[14, 14, ""V""]]");
            frame["site"]["others"] = JsonNode.Parse(@"[{ ""cell"": [20, 30], ""m"": 80, ""dir"": ""N"", ""sounding"": true }]");
            var map = Read(frame);
            Assert.IsTrue(map.Pits.Any(pit => pit.At == TacSimGroundMapData.OfSiteCell(18, 22) && pit.IsWorkedOut));
            Assert.AreEqual((TacSimGroundMapData.OfSiteCell(20, 30), true), (map.Others.Single().At, map.Others.Single().IsSounding));
        }

        [Test]
        public void TheSameGround_IsNotDrawnTwice()
        {
            var (rest, run) = (Read(TacSimGroundFrames.Site("rest")), Read(TacSimGroundFrames.Site("run")));
            Assert.IsTrue(rest.HasGroundOf(run));
            Assert.IsFalse(rest.HasGroundOf(Read(TacSimGroundFrames.Site("whole"))) || rest.HasGroundOf(null));
            var frame = TacSimGroundFrames.Site("rest");
            frame["rows"].AsArray()[0] = JsonNode.Parse(@"[[""^"", 28]]");
            Assert.IsFalse(rest.HasGroundOf(Read(frame)));
        }
    }
}
