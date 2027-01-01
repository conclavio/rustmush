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
    /// <summary>The list of the readings: nearest first and never by their worth, its tabs, what each row can do, and what is said when there are none.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimReadingsView Readings => (TacSimReadingsView)NewGround.PartOf(TacSimGroundPlace.Readings);
        private string[] ReadingLines => Readings.Words.Split('\n');
        private string LineOf(string target) => ReadingLines.Single(line => line.StartsWith($"{target} | "));
        /// <summary>The names of the rows from top to foot, by where they stand.</summary>
        private string[] RowsInOrder => NewGround.Site.Rows.Select(row => row.Target).OrderBy(target => Readings.PlaceOf(target).Top).ToArray();

        private static JsonNode Echo(string target, int m, string strength, int drilled = 0, string cell = "[200, 200]") => JsonNode.Parse(
            $@"{{ ""target"": ""{target}"", ""cell"": {cell}, ""m"": {m}, ""dir"": ""E"", ""family"": ""metals"", ""grade"": null, ""grade_low"": null, ""text"": ""{target} metals: {strength} echo"",
               ""hint"": {{ ""strength"": ""{strength}"", ""group"": {(strength == "odd" ? "null" : @"""metallic""")}, ""depth"": ""middle"", ""drilled_t"": {drilled} }} }}");

        private static JsonNode Graded(string target, int m, string grade, string cell = "[200, 200]", bool isWorkedOut = false) => JsonNode.Parse(
            $@"{{ ""target"": ""{target}"", ""cell"": {cell}, ""m"": {m}, ""dir"": ""E"", ""family"": ""metals"", ""grade"": ""{grade}"", ""grade_low"": ""{grade}"", ""text"": ""{target} {grade} metals""{(isWorkedOut ? @", ""worked_out"": true" : string.Empty)} }}");

        private static JsonNode Reads(JsonNode frame, params JsonNode[] rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            frame["site"]["readings"] = list;
            return frame;
        }

        [Test]
        public void TheList_OfAnOrdinarySite()
        {
            TheColumnOf();
            CollectionAssert.AreEqual(new[]
            {
                "Readings, nearest first · 7", "Metals (picked) Volatiles Carbon Strategic", "M165 | fair | here", "M167 | rich | 80 m E | [Drive]", "M-SE | barren–lean (0–4 pockets) | 300 m E | [Drive]",
                "N-NW | lean–fair (1–8 pockets) | 620 m NE | [Drive]", "N-SW | lean–fair (1–8 pockets) | 620 m E | [Drive]", "N-NE | lean–fair (1–8 pockets) | 940 m E | [Drive]", "N-SE | lean–fair (1–8 pockets) | 940 m E | [Drive]",
                "pocket", "field, scanned",
            }, ReadingLines);
            Assert.AreEqual(TacSimPalette.SelectedFill, Readings.FillOf("M165"));
            Assert.AreEqual(0f, Readings.FillOf("M167").a);
            Readings.ActOf("M167").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1 drive M167 go" }, _sent);
            Frame();
            StringAssert.EndsWith("[Sent]", LineOf("M167"));
            StringAssert.EndsWith("[Drive]", LineOf("M-SE"), "the others stay on");
        }

        /// <summary>The server puts an odd echo first. Here the way there alone decides, and then the name.</summary>
        [Test]
        public void TheOrder_IsTheWay_AndNeverTheGradeOrTheStrength()
        {
            TheColumnOf();
            Maps2(Reads(TacSimGroundFrames.Trial("ask"), Echo("M21", 1_100, "odd"), Echo("M36", 1_060, "faint"), Echo("M7", 1_060, "strong"), Echo("M224", 80, "faint", drilled: 5)));
            CollectionAssert.AreEqual(new[] { "M224", "M36", "M7", "M21" }, RowsInOrder);
            Assert.AreEqual("M21 | odd, no match | 1,100 m E | [Drive]", LineOf("M21"));
            Assert.AreEqual("M224 | faint metallic · drilled to 5 t | 80 m E | [Drive]", LineOf("M224"));
            CollectionAssert.AreEqual(new[] { "faint", "strong", "odd", "hole" }, ReadingLines.Skip(ReadingLines.Length - 4), "the legend has what stands there, and no more");
            Maps2(Reads(TacSimGroundFrames.Site("rest"), Graded("M9", 500, "rich"), Graded("M8", 400, "lean"), Graded("M7", 400, "rich")));
            CollectionAssert.AreEqual(new[] { "M7", "M8", "M9" }, RowsInOrder);
            CollectionAssert.AreEqual(new[] { "pocket" }, ReadingLines.Skip(ReadingLines.Length - 1));
            Assert.AreEqual(1, NewGround.Site.Rows.Select(row => TacSimGroundMarks.InkOf(TacSimGroundMarks.Of(row))).Distinct().Count(), "none has a color of its own");
        }

        [Test]
        public void TheHead_CountsThem_AndSaysWhenThereMayBeMore()
        {
            TheColumnOf();
            JsonNode Of(int live, int over) => Reads(TacSimGroundFrames.Site("rest"), Enumerable.Range(0, live).Select(i => Graded($"M{i}", 100 + i, "fair")).Concat(Enumerable.Range(0, over).Select(i => Graded($"N{i}", 90, "fair", isWorkedOut: true))).ToArray());
            foreach (var (live, over, head) in new[] { (11, 0, "11"), (11, 2, "13"), (12, 0, "12 at most"), (12, 2, "12 at most, 2 worked out") })
            {
                Maps2(Of(live, over));
                Assert.AreEqual($"Readings, nearest first · {head}", ReadingLines[0]);
            }
            Assert.AreEqual("N0 | worked out | 90 m E", LineOf("N0"), "no way there, and no grade that is gone");
        }

        /// <summary>A pocket is 4 by 4 cells, and the rig drills it from each of them. A field is here from 40 m on.</summary>
        [Test]
        public void Here_IsTheWholePocket_AndAFieldWithin40Meters()
        {
            TheColumnOf();
            for (int x = 16; x < 20; x++)
                for (int y = 20; y < 24; y++)
                {
                    var frame = Reads(TacSimGroundFrames.Site("rest"), Graded("M165", 20, "fair", "[18, 22]"), Graded("M-SE", 40, "fair"), Graded("M-SW", 50, "fair"));
                    frame.Rig()["cell"] = JsonNode.Parse($"[{x}, {y}]");
                    Maps2(frame);
                    Assert.AreEqual(("M165 | fair | here", "M-SE | fair | here", "M-SW | fair | 50 m E | [Drive]"), (LineOf("M165"), LineOf("M-SE"), LineOf("M-SW")), $"{x}, {y}");
                }
        }

        [Test]
        public void WhatTheRigDoes_TakesEachDriveAway_AndKeepsItsName()
        {
            TheColumnOf(TacSimGroundFrames.Site("run"));
            Assert.AreEqual("M167 | rich | 80 m E | [Drive] (off)", LineOf("M167"));
            Readings.ActOf("M167").Button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.DoesNotContain("wait", Readings.Words, "why stands once, on the line of what goes on");
        }

        [Test]
        public void TheTabs_HaveTheDiamondOfTheQuest_AndARowOnlyWhenTheStepNamesIt()
        {
            TheColumnOf();
            HasQuest(Mines(2), "metals");
            Assert.AreEqual("Metals (picked) Volatiles Carbon ◆ Strategic", ReadingLines[1]);
            StringAssert.DoesNotContain("[◆", Readings.Words);
            Stage.SetOreFamilyFilter("carbon");
            Gets("site.map", CarbonHere());
            Frame();
            Assert.AreEqual("Metals Volatiles Carbon ◆ (picked) Strategic", ReadingLines[1]);
            Assert.AreEqual("M169 | fair | 80 m E | [◆ Drive]", LineOf("M169"));
        }

        /// <summary>The rows of the tab before stay, dim, until the new ones come, and nothing of them can be driven to.</summary>
        [Test]
        public void AnotherTab_KeepsTheOldRowsDim()
        {
            TheColumnOf();
            Asks();
            _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(one => one.name == $"{TacSimReadingsView.TabsName}_carbon").onClick.Invoke();
            Frame();
            CollectionAssert.AreEqual(new[] { "drive 1 carbon" }, Asks());
            Assert.AreEqual("Readings, nearest first · 7 | asking", ReadingLines[0]);
            StringAssert.Contains("Carbon (picked)", ReadingLines[1]);
            Assert.AreEqual("M167 | rich | 80 m E | [Drive] (off)", LineOf("M167"));
            Assert.AreEqual(TacSimKitRows.OldAlpha, Fade());
            Gets("site.map", CarbonHere());
            Frame();
            Assert.AreEqual(1f, Fade());
            CollectionAssert.DoesNotContain(ReadingLines.Select(line => line.Split(' ')[0]), "M167");
            Assert.AreEqual(7, _coord.Hud.GetComponentsInChildren<RectTransform>(true).Count(one => one.name.StartsWith(TacSimReadingsView.RowName)), "the rows are used again");
            Assert.AreEqual($"{TacSimReadingsView.ActName}M169", Readings.ActOf("M169").Button.name);
            Readings.ActOf("M169").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1 drive M169 go" }, _sent);

            float Fade() => _coord.Hud.GetComponentsInChildren<CanvasGroup>(true).Single(one => one.name == "ReadingsRows").alpha;
        }

        /// <summary>The newest answer has no map: the rows are old, and stay.</summary>
        [Test]
        public void ARefusedMap_LeavesTheRowsOfTheLastOne()
        {
            TheColumnOf();
            Maps2(TacSimGroundFrames.Refused);
            StringAssert.StartsWith("M167 | rich | 80 m E", LineOf("M167"));
            Assert.AreEqual(TacSimKitRows.OldAlpha, _coord.Hud.GetComponentsInChildren<CanvasGroup>(true).Single(one => one.name == "ReadingsRows").alpha);
        }

        [Test]
        public void WithNoReadings_TheServerSaysSo()
        {
            TheColumnOf();
            var frame = Reads(TacSimGroundFrames.Site("rest"));
            frame["site"]["no_readings"] = JsonNode.FromString("You have no readings of metals in view.");
            (frame["site"]["presence_line"], frame["site"]["other_rigs"]) = (JsonNode.FromString("Presence: N 200-500 m."), JsonNode.FromString("1 other rig in sight."));
            Maps2(frame);
            CollectionAssert.AreEqual(new[]
            {
                "Readings", "Metals (picked) Volatiles Carbon Strategic", "You have no readings of metals in view.", TacSimReadings.ScanReads, "Presence: N 200-500 m.", "1 other rig in sight.",
            }, ReadingLines);
            // Every key that an older server lacks.
            foreach (string key in new[] { "no_readings", "presence_line", "other_rigs", "families", "read_blocks", "hold" }) frame["site"].AsObject().Remove(key);
            Maps2(frame);
            CollectionAssert.AreEqual(new[] { "Readings", "No readings here.", TacSimReadings.ScanReads }, ReadingLines);
        }

        /// <summary>After `Leave it` the row of the hole has the way back, and so has a row of its own while the open tab does not show the hole.</summary>
        [Test]
        public void TheQuestionThatWasPutAside_IsOpenedFromItsHole()
        {
            TheColumnOf(TacSimGroundFrames.Trial("ask"), 9_984);
            Assert.AreEqual("N241 | strong metallic · drilled to 5 t | here", LineOf("N241"));
            NewGround.Acts.Press(NewGround.LeaveIt);
            Frame();
            Assert.AreEqual("N241 | strong metallic · drilled to 5 t | here | [Show the question]", LineOf("N241"));
            Readings.ActOf("N241").Button.onClick.Invoke();
            Frame();
            Assert.IsTrue(NewGround.AsksNow);
            Assert.AreEqual("N241 | strong metallic · drilled to 5 t | here", LineOf("N241"));
            NewGround.Leave();
            Stage.SetOreFamilyFilter("carbon");
            var other = TacSimGroundFrames.Trial("ask");
            other["site"]["family_word"] = JsonNode.FromString("carbon");
            Maps2(Reads(other, Echo("M21", 560, "odd")));
            Assert.AreEqual("N241 | the drill asks | here | [Show the question]", ReadingLines[2]);
            Readings.ActOf("N241").Button.onClick.Invoke();
            Assert.IsTrue(NewGround.AsksNow);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ARowAndItsMark_LightUpTogether()
        {
            TheColumnOf();
            Readings.PointForTests("M167", true);
            Assert.AreEqual("M167", NewGround.PointedAt);
            Assert.Greater(Readings.FillOf("M167").a, 0f);
            Readings.PointForTests("M167", false);
            Assert.IsNull(NewGround.PointedAt);
            Assert.AreEqual(0f, Readings.FillOf("M167").a);
            // From the map: a row below the edge comes into sight.
            Maps2(Reads(TacSimGroundFrames.Site("rest"), Enumerable.Range(0, 24).Select(i => Graded($"M{i}", 100 + i, "fair")).ToArray()));
            var (top, high, down, seen) = Readings.PlaceOf("M23");
            Assert.Greater(top, down + seen, "it is not in sight");
            NewGround.Point("M23");
            (top, high, down, seen) = Readings.PlaceOf("M23");
            Assert.LessOrEqual(top + high, down + seen + 0.5f);
            Assert.Greater(Readings.FillOf("M23").a, 0f);
        }

        /// <summary>No other button says the step while a row does, so that row has to be in sight.</summary>
        [Test]
        public void TheRowOfTheStep_ComesIntoSight()
        {
            TheColumnOf();
            HasQuest(Mines(2), "carbon");
            // Nearer ones are all worked out, so the step is the last row.
            var frame = Reads(TacSimGroundFrames.Site("rest"), Enumerable.Range(0, 24).Select(i => Graded($"M{i}", 100 + i, "fair", isWorkedOut: i < 23)).ToArray());
            frame["site"]["family_word"] = JsonNode.FromString("carbon");
            foreach (var row in frame["site"]["readings"].AsArray()) row["family"] = JsonNode.FromString("carbon");
            Maps2(frame);
            Assert.AreEqual(TacSimGround.DriveId + "M23", NewGround.StepId);
            Assert.IsNull(NewGround.StepAct);
            var (top, high, down, seen) = Readings.PlaceOf("M23");
            Assert.IsTrue(top >= down && top + high <= down + seen + 0.5f, "in sight");
        }

        [Test]
        public void FromTheBay_ADriveSaysThatTheRampComesFirst()
        {
            TheColumnOf();
            StringAssert.DoesNotContain(TacSimReadings.DownTheRamp, Readings.Words);
            Asks();
            NewGround.Acts.Press(NewGround.Pick(2));
            var frame = PickedRigTwo();
            Maps2(frame);
            if (NewGround.Site.Rows.Count == 0) Maps2(Reads(frame, Graded("M9", 500, "rich")));
            StringAssert.Contains(TacSimReadings.DownTheRamp, Readings.Words);
        }

        /// <summary>At the smallest window, with four chips, a card and a hopper, four rows stay in sight, and nothing stands on another.</summary>
        [Test]
        public void TheColumn_HasRoomForFourRows_AtTheSmallestWindow()
        {
            TheRigsAre((1, "out"), (2, "out"), (3, "out"), (4, "out"));
            var frame = WithRigs(TacSimGroundFrames.Site("rest"), 4);
            frame.Rig()["contents"] = TacSimGroundFrames.Trial("ask").Rig()["contents"];
            frame.Rig()["hopper_kg"] = JsonNode.FromLong(5_000);
            Maps2(frame);
            HasQuest(Mines(2), "metals");
            Assert.GreaterOrEqual(Readings.PlaceOf("M165").Seen, 4f * TacSimReadingsView.RowHigh);
            var boxes = new[] { TacSimQuestLine.Name, TacSimRigChips.Name, TacSimReadingsView.Name, TacSimHopperCard.Name }
                .Select(name => (RectTransform)_coord.Hud.GetComponentsInChildren<Transform>(true).Single(one => one.name == name)).Select(box => (Top: -box.offsetMax.y, End: -box.offsetMin.y)).ToArray();
            for (int i = 1; i < boxes.Length; i++) Assert.GreaterOrEqual(boxes[i].Top, boxes[i - 1].End + 8f);
            Assert.LessOrEqual(boxes.Last().End, 756f);
        }
    }
}
#endif
