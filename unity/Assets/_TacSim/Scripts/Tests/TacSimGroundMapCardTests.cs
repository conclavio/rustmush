#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The map of the ground in the left column: two sizes, what stands on it, the words under the pointer, and a press that drives.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimGroundMapCard MapCard => (TacSimGroundMapCard)NewGround.PartOf(TacSimGroundPlace.Map);

        private void TheWholeSite(JsonNode frame)
        {
            NewGround.ShowsWhole = true;
            Gets("site.map", frame);
            Frame();
        }

        private TacSimMapThing ThingOf(string key, JsonNode frame = null)
        {
            frame ??= TacSimGroundFrames.Site("rest");
            return TacSimGroundMapCard.Things(TacSimGroundMapData.Read(frame), TacSimSiteView.Read(frame), null, 1, null, null).FirstOrDefault(thing => thing.Key == key);
        }

        [Test]
        public void TheHead_HasBothSizes_AndTheSmallMapStaysWhileTheOtherIsAskedFor()
        {
            TheNewGround();
            var words = MapCard.Words;
            StringAssert.StartsWith("AHUNA FLANK\n", words);
            Assert.AreEqual((280f, false), (MapCard.Map.Data.Shown.width, MapCard.IsWhole));
            string rows = string.Join(" ", NewGround.Site.Rows.Select(row => $"{row.Target} {row.M}"));
            NewGround.ShowsWhole = true;
            Frame();
            StringAssert.Contains("ASKING", MapCard.Words);
            Assert.AreEqual(280f, MapCard.Map.Data.Shown.width, "the small one stays");
            Gets("site.map", TacSimGroundFrames.Site("whole"));
            Frame();
            Assert.AreEqual((2_560f, true), (MapCard.Map.Data.Shown.width, MapCard.IsWhole));
            StringAssert.DoesNotContain("ASKING", MapCard.Words);
            Assert.AreEqual(rows, string.Join(" ", NewGround.Site.Rows.Select(row => $"{row.Target} {row.M}")), "its distances are from the pad and go nowhere");
            NewGround.ShowsWhole = false;
            Frame();
            Assert.AreEqual(280f, MapCard.Map.Data.Shown.width);
        }

        [Test]
        public void ARefusal_IsSaidWhole()
        {
            TheNewGround();
            NewGround.ShowsWhole = true;
            Gets("site.map", TacSimGroundFrames.Refused);
            Frame();
            string title = TacSimGroundFrames.Refused.Str("title");
            Assert.Greater(title.Length, 10);
            StringAssert.Contains(title, MapCard.Words);
            Assert.AreEqual(280f, MapCard.Map.Data.Shown.width);
            StringAssert.DoesNotContain("ASKING", MapCard.Words);
        }

        [Test]
        public void WithoutAnyMap_TheCardSaysWhy()
        {
            OnSiteWithTwoRigs(opens: false);
            Status(1, "out");
            _standIns = GroundStandIn.Fill(_coord.Hud);
            _coord.ExecutePlayerCommand("ui:show_rig");
            Frame();
            Assert.IsTrue(NewGround.IsShown);
            StringAssert.Contains(TacSimGroundState.AskingForMap, MapCard.Words);
            StringAssert.Contains("Charge unknown", RigCard.Words);
            Gets("site.map", TacSimGroundFrames.Refused);
            Frame();
            StringAssert.Contains(TacSimGroundFrames.Refused.Str("title"), MapCard.Words);
        }

        /// <summary>A press drives to the cell of its place, in both sizes of the map and of a site.</summary>
        [Test]
        public void APressOnTheMap_DrivesToItsCell()
        {
            TheNewGround();
            void Press(int x, int y)
            {
                _server.Pass(0);
                _server.Commands.Clear();
                MapCard.Map.Press(MapCard.Map.PlaceOf(TacSimGroundMapData.OfSiteCell(x, y)));
                _server.Pass(0);
                CollectionAssert.AreEqual(new[] { $"+tv/1 drive {x},{y} go" }, _server.Commands);
            }
            Press(26, 22);
            TheWholeSite(TacSimGroundFrames.Site("whole"));
            Press(200, 17);
            TheNewGroundOf512();
            Press(250, 260);
            TheWholeSite(TacSimGroundFrames.Of512("site"));
            Press(500, 3);
            Press(511, 511);
        }

        private void TheNewGroundOf512()
        {
            NewGround.ShowsWhole = false;
            Gets("site.map", TacSimGroundFrames.Of512("drive"));
            Frame();
        }

        /// <summary>Names never lie on each other, and the one that is pointed at has its name, also when it lost it for room.</summary>
        [Test]
        public void NamesGiveWay_ButForThePointedOne()
        {
            var frame = TacSimGroundFrames.Trial("ask");
            TheNewGround(frame, 2_000_000);
            var without = NewGround.Site.Rows.Where(row => !row.IsField).Select(row => row.Target).Except(MapCard.Map.Names.Select(name => name.Mark.Name)).ToList();
            CollectionAssert.IsNotEmpty(without, "M36, M37 and M21 lie behind each other at the edge");
            foreach (string target in without)
            {
                NewGround.Point(target);
                Assert.IsTrue(MapCard.Map.Names.Any(name => name.Mark.Name == target), target);
                StringAssert.StartsWith(target, MapCard.Under);
            }
            NewGround.Point(null);
            Assert.IsNull(MapCard.Under);
        }

        [Test]
        public void ThePointer_SaysThingOrGround_AndNoGroundThatNobodyTold()
        {
            TheNewGround();
            var map = MapCard.Map;
            void Over(int x, int y) => map.Hover(map.PlaceOf(TacSimGroundMapData.OfSiteCell(x, y)));
            Over(26, 22);
            Assert.AreEqual("M167 rich · 80 m E", MapCard.Under);
            Over(18, 22);
            Assert.AreEqual("M165 fair · here", MapCard.Under, "the arrow of the rig covers its mark");
            var cells = Enumerable.Range(4, 28).SelectMany(x => Enumerable.Range(8, 28).Select(y => (X: x, Y: y)));
            var plain = cells.First(cell => map.Data.GroundOfSiteCell(cell.X, cell.Y) is { } ground && ground != TacSimGroundClass.Untold && Mathf.Abs(cell.X - 18) > 4 && Mathf.Abs(cell.X - 26) > 4);
            Over(plain.X, plain.Y);
            Assert.AreEqual($"{TacSimGroundMapData.WordOf(map.Data.GroundOfSiteCell(plain.X, plain.Y).Value)} · ({plain.X}, {plain.Y})", MapCard.Under);
            var untold = cells.First(cell => map.Data.GroundOfSiteCell(cell.X, cell.Y) == TacSimGroundClass.Untold && Mathf.Abs(cell.X - 18) > 4 && Mathf.Abs(cell.X - 26) > 4);
            NewGround.Point(null);
            Over(untold.X, untold.Y);
            StringAssert.EndsWith($"({untold.X}, {untold.Y})", MapCard.Under);
            foreach (string word in new[] { "loose", "rock", "ice", "other" }) Assert.IsFalse(MapCard.Under.StartsWith(word + " ·"), MapCard.Under);
            map.Hover(null);
            StringAssert.Contains("loose rock ice", MapCard.Words, "the legend is back");
        }

        [Test]
        public void TheLegend_HasOtherGroundOnlyWhileItIsThere_AndGoesWithTheLogOpen()
        {
            TheNewGround();
            bool isThere = MapCard.Map.Data.Has(TacSimGroundClass.Other);
            Assert.AreEqual(isThere, MapCard.Words.Contains("ice other"));
            StringAssert.Contains(TacSimGroundMapCard.KeysWords, MapCard.Words);
            _coord.Hud.ToggleCommsExpanded();
            Frame();
            StringAssert.DoesNotContain("loose", MapCard.Words);
            StringAssert.Contains("Camera", MapCard.Words);
            StringAssert.Contains("Back to the ship", MapCard.Words);
        }

        private Color KeysInk => NewGround.Into(TacSimGroundPlace.Map).GetComponentsInChildren<UnityEngine.UI.Text>().Single(text => text.text == TacSimGroundMapCard.KeysWords).color;

        [Test]
        public void TheKeysAreDim_WhileTheyDoNothing()
        {
            TheNewGround();
            Assert.AreEqual(TacSimPalette.TextSecondary, KeysInk);
            Maps2(TacSimGroundFrames.Site("run"));
            Assert.AreEqual(TacSimPalette.TextOff, KeysInk, "a run holds the rig");
            Maps2(TacSimGroundFrames.Site("rest"));
            Assert.AreEqual(TacSimPalette.TextSecondary, KeysInk);
            Gets("site.map", Picked(2));
            Frame();
            Assert.AreEqual(TacSimPalette.TextOff, KeysInk, "it is in the bay");
            Assert.IsFalse(MapCard.Map.HasOwn, "and no arrow stands on the map");
        }

        /// <summary>The blocks have letters and thin edges, and a claimed one dashes and a word.</summary>
        [Test]
        public void Blocks_HaveLetters_AndAClaimItsWord()
        {
            var near = TacSimGroundFrames.Site("rest");
            near["site"]["claims"] = JsonNode.Parse(@"[{ ""letter"": ""M"", ""state"": ""held"", ""holder"": ""Me"", ""yours"": true }, { ""letter"": ""F"", ""state"": ""claimed"", ""holder"": ""Aster"", ""yours"": false }]");
            TheNewGround(near);
            CollectionAssert.AreEqual(new[] { "M yours" }, MapCard.Map.Letters.ToArray(), "the picture lies in one block, and the letter at its edge");
            TheWholeSite(TacSimGroundFrames.Site("whole"));
            var letters = MapCard.Map.Letters.ToList();
            Assert.AreEqual(16, letters.Count);
            CollectionAssert.IsSubsetOf(new[] { "M yours", "A" }, letters);
            CollectionAssert.DoesNotContain(letters, "F claimed by Aster", "the whole of it has no room there, and the pointer says it");
            StringAssert.DoesNotContain("…", string.Concat(letters));
            Assert.AreEqual("ABCDEFGHIJKLMNOP", string.Concat(letters.Select(letter => letter[0])));
            var squares = NewGround.Into(TacSimGroundPlace.Map).GetComponentsInChildren<TacSimChartLines>(true).First(one => one.name == "GroundMapSquares").Lines;
            Assert.AreEqual(2, squares.Count(line => line.Dash == 3f), "two claims");
            Assert.AreEqual(24, squares.Count(line => line.Dash == 0f), "each edge between two blocks once");
            MapCard.Map.Hover(MapCard.Map.PlaceOf(MapCard.Map.Data.RectOf("F").Value.center));
            NewGround.Point(null);
            StringAssert.EndsWith("· block F, claimed by Aster", MapCard.Under);
        }

        [Test]
        public void WhatTheStepNames_IsTheOnlyAmberOne()
        {
            TheNewGround();
            Assert.IsFalse(MapCard.Map.Marks.Any(mark => mark.HasDiamond), "without a step nothing is marked, and a rich one is none");
            Quest(1);
            var frame = JsonNode.Parse(TacSimGroundFrames.Site("rest").ToJson().Replace("metals", "carbon"));
            Stage.SetOreFamilyFilter("carbon");
            Maps2(frame);
            Assert.AreEqual("+tv/1 drive M167 go", NewGround.Step.Value.Command);
            Assert.AreEqual("M167", MapCard.Map.Marks.Single(mark => mark.HasDiamond).Name);
            var marks = Stage.GetComponentsInChildren<TMPro.TextMeshPro>(true).Where(text => text.transform.parent != null && text.transform.parent.name == "PocketLabel").ToList();
            CollectionAssert.AreEquivalent(new[] { "M165 fair", "M167 rich" }, marks.Select(text => text.text).Distinct());
            foreach (var text in marks) Assert.AreEqual(text.text.StartsWith("M167") ? TacSimPalette.Amber : TacSimPalette.Text, text.color, text.text);
            Assert.AreEqual(1, marks.Select(text => text.fontSize).Distinct().Count(), "a rich one is no larger");
        }

        [Test]
        public void ThingsOfTheGround_HaveTheirMarks()
        {
            Assert.AreEqual(320f, ThingOf("M-SE").Square);
            Assert.AreEqual(TacSimGroundSign.Pocket, ThingOf("M165").Mark.Sign);
            var frame = TacSimGroundFrames.Site("rest");
            frame["rows"].AsArray()[0] = JsonNode.Parse(@"[["","", 10], [""&"", 1], [""%"", 1], ["","", 16]]");
            frame.Rig(2)["cell"] = JsonNode.Parse("[10, 10]");
            Assert.AreEqual((TacSimGroundSign.Crate, TacSimGroundMapData.OfSiteCell(14, 8)), (ThingOf("left:0", frame).Mark.Sign, ThingOf("left:0", frame).Meters));
            Assert.AreEqual(TacSimGroundSign.Remains, ThingOf("left:1", frame).Mark.Sign);
            Assert.AreEqual(("Rig 2", TacSimGroundSign.OwnRig), (ThingOf("rig:2", frame).Name, ThingOf("rig:2", frame).Mark.Sign));
        }

        /// <summary>The bar of length never covers the player's own rig.</summary>
        [Test]
        public void TheBar_StepsAsideForTheRig()
        {
            TheNewGround();
            Assert.Less(MapCard.Map.Bar.x, 20f);
            TheWholeSite(TacSimGroundFrames.Site("whole"));
            var at = MapCard.Map.PlaceOf(TacSimGroundMapData.OfSiteCell(18, 22));
            Assert.Less(at.x, 40f, "the rig is in the south-west corner");
            Assert.IsFalse(MapCard.Map.Bar.Contains(at));
            Assert.Greater(MapCard.Map.Bar.x, MapCard.Map.Picture.sizeDelta.x / 2f);
        }

        /// <summary>A rig on its way has a place between two cells, and the arrow goes on without a new map.</summary>
        [Test]
        public void TheArrow_GoesAlongTheLeg()
        {
            TheNewGround();
            var frame = TacSimGroundFrames.Site("rest");
            frame.Rig()["leg"] = JsonNode.Parse(@"{""started_ic"":7900,""waypoints"":[{""x_cm"":18500,""y_cm"":22500,""at_s"":0},{""x_cm"":26500,""y_cm"":22500,""at_s"":4000}]}");
            frame["site"]["clock"] = JsonNode.Parse(@"{""now_ic"":8900,""rate"":24}");
            Maps2(frame);
            float quarter = MapCard.Map.PlaceOf(new Vector2(205f, 225f)).x;
            Assert.AreEqual(quarter, MapCard.Map.OwnPlace.x, 2f, "a quarter of the way has passed");
            Assert.AreEqual(90f, Stage.HeadingNow, 1f, "east");
            Assert.AreEqual(205f, Stage.RoverMetersNow.Value.x, 2f);
        }

        /// <summary>`Back to the ship` closes the view and sends no order.</summary>
        [Test]
        public void TheButtonsOfTheMap_SendNothing()
        {
            TheNewGround();
            NewGround.Acts.Press(NewGround.ToggleCamera);
            NewGround.Acts.Press(NewGround.BackToTheShip);
            Frame();
            Assert.IsFalse(NewGround.IsShown || Stage.IsExcursionActive);
            CollectionAssert.IsEmpty(_sent);
        }
    }
}
#endif
