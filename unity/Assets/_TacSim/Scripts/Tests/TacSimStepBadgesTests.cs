using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The numbers of the steps of a quest on the map of the deck.</summary>
    [TestFixture]
    internal sealed class TacSimStepBadgesTests
    {
        private const string Registry = "room.c05_registry", Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Arrivals = "room.c03_arrivals";
        private static readonly FontFile Bold = new FontFile("IBMPlexSansCondensed-SemiBold"), Figures = new FontFile("IBMPlexMono-SemiBold");
        private static float WidthOf(string words) => Bold.Width(words, 12);
        private static float MoreWidth(int count) => Mathf.Ceil(Figures.Width($"+{count}", 11));

        private static AtlasNeighborhoodPack Port(string name) => TacSimContentLoader.LoadNeighborhoodPackById(name);

        private static IEnumerable<object[]> Decks() =>
            from file in Directory.GetFiles(Path.Combine(TacSimStationTestGround.ContentDir(), "atlas"), "neighborhood.*.json")
                .Concat(Directory.GetFiles(Path.Combine(RecordedPortServer.Root("crates/mush-atlas/content/region.limbo.json"), "crates/mush-atlas/content"), "neighborhood.*.json"))
            let pack = TacSimContentLoader.ParseNeighborhoodJson(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file))
            from floor in pack.Rooms.Values.Where(room => !room.Restricted).Select(room => room.FloorIndex).Distinct()
            select new object[] { pack.PackId.Replace("neighborhood.", string.Empty), floor };

        [TestCaseSource(nameof(Decks))]
        public void InEveryRoomOfEveryDeckTheyHaveRoom(string port, int floor)
        {
            var picture = TacSimDeckLayout.Lay(AtlasFloorPlan.Of(Port(port), floor, null), WidthOf);
            CollectionAssert.IsNotEmpty(picture.Cells);
            foreach (var cell in picture.Cells)
                foreach (float you in new[] { 0f, 19f + TacSimDeckLayout.Gap, 19f + 10f + 2f * TacSimDeckLayout.Gap })
                    foreach (int wants in new[] { 1, 2, 3, 8 })
                    {
                        string where = $"{string.Join(" ", cell.Lines)}, {wants} steps after {you}, in {cell.Box.width} x {cell.Box.height}";
                        var (size, count, more) = TacSimDeckLayout.BadgesIn(cell, you, wants, MoreWidth);
                        // Beside "You" and the diamond there can be no room for one. Then the diamond says enough.
                        Assert.That(count, Is.InRange(you > 23f ? 0 : 1, wants), where);
                        if (count == 0) continue;
                        Assert.That(size, Is.InRange(TacSimDeckLayout.LeastBadge, TacSimDeckLayout.Badge), where);
                        float marks = you + TacSimDeckLayout.BadgesWidth(size, count, more ? wants - count : 0, MoreWidth);
                        var (name, at) = TacSimDeckLayout.WordsIn(cell, marks, 0, size);
                        foreach (var part in new[] { name, at })
                            Assert.IsTrue(part.xMin >= -0.01f && part.xMax <= cell.Box.width + 0.01f && part.yMin >= -0.31f && part.yMax <= cell.Box.height + 0.31f, $"{where}: {part.x} {part.y} {part.width} {part.height}");
                        Assert.IsFalse(new Rect(name.x + 0.05f, name.y + 0.05f, name.width - 0.1f, name.height - 0.1f).Overlaps(at), where);
                        if (cell.Stairs > 0) Assert.IsFalse(at.Overlaps(new Rect(8f - cell.Inset, cell.Box.height + cell.Inset - 18f, TacSimDeckLayout.StairWidth + 23f, TacSimDeckLayout.StairHeight)), $"{where}, over the stair");
                    }
        }

        [Test]
        public void WhereNotAllFit_TheRestIsCounted()
        {
            var picture = TacSimDeckLayout.Lay(AtlasFloorPlan.Of(Port("ceres_freeport"), Port("ceres_freeport").Rooms[Exchange].FloorIndex, null), WidthOf);
            var hall = picture.Cells.Single(cell => cell.Id == Exchange);
            Assert.AreEqual((18f, 2, false), TacSimDeckLayout.BadgesIn(hall, 23f, 2, MoreWidth), "as on the board");
            var (size, count, more) = TacSimDeckLayout.BadgesIn(hall, 23f, 8, MoreWidth);
            Assert.IsTrue(more);
            Assert.That(count, Is.InRange(2, 5));
            Assert.LessOrEqual(23f + TacSimDeckLayout.BadgesWidth(size, count, 8 - count, MoreWidth), hall.Box.width);
        }

        [Test]
        public void WhereTheStairIsInTheWay_TheyGoUpOverIt()
        {
            var yards = Port("stickney_yards");
            var cell = TacSimDeckLayout.Lay(AtlasFloorPlan.Of(yards, yards.Rooms["room.p08_exchange"].FloorIndex, null), WidthOf).Cells.Single(one => one.Id == "room.p08_exchange");
            Assert.AreEqual(1, cell.Stairs);
            Assert.AreEqual(2, TacSimDeckLayout.BadgesIn(cell, 23f, 2, MoreWidth).count);
        }

        // ---- What the player sees --------------------------------------------------------------------------------

        private static void OnAMap(Action<TacSimDeckMap, GameObject> check)
        {
            var root = new GameObject("StepBadges", typeof(RectTransform));
            try
            {
                root.AddComponent<Canvas>();
                var map = new TacSimDeckMap();
                map.Build(root.transform, TacSimFonts.Base);
                map.ShowStation(Port("ceres_freeport"), Exchange);
                check(map, root);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static Button Room(GameObject root, string id) => root.GetComponentsInChildren<Button>().Single(one => one.name == TacSimDeckMap.RoomPrefix + id);
        /// <summary>Its words, and the diamond as "*".</summary>
        private static string Says(GameObject root, string id) => string.Join(" ", Room(root, id).GetComponentsInChildren<Text>().Select(text => text.text.Replace('\n', ' '))
            .Concat(Room(root, id).GetComponentsInChildren<Image>().Where(one => one.name == "QuestMark").Select(_ => "*")));
        private static Color Badge(GameObject root, string room, string number) =>
            Room(root, room).GetComponentsInChildren<Text>().Single(text => text.text == number && text.transform.parent.name == "StepBadge").color;

        [Test]
        public void ARoomHasTheNumbersOfItsSteps_InPlaceOfTheDiamond() => OnAMap((map, root) =>
        {
            var lines = root.GetComponentInChildren<TacSimDeckLines>();
            map.SetQuest(Chandlery);
            Assert.AreEqual(("Exchange You", "Chandlery *"), (Says(root, Exchange), Says(root, Chandlery)));
            map.SetSteps(new[] { new DeckStep(2, Exchange, false), new DeckStep(3, Chandlery, false), new DeckStep(4, Exchange, true) });
            Assert.AreEqual(("Exchange You 2 4", "Chandlery 3"), (Says(root, Exchange), Says(root, Chandlery)));
            Assert.AreEqual((TacSimPalette.Amber, TacSimPalette.Green, TacSimPalette.Amber), (Badge(root, Exchange, "2"), Badge(root, Exchange, "4"), Badge(root, Chandlery, "3")));
            Assert.AreEqual((false, true, false), (lines.HasQuestBox(Exchange), lines.HasQuestBox(Chandlery), lines.HasQuestBox(Registry)), "the box of the player is cyan");

            // One that only has to be recorded gives the room no box, and what is fetched elsewhere first has the diamond.
            map.SetSteps(new[] { new DeckStep(4, Chandlery, true) });
            map.SetQuest(Registry);
            Assert.AreEqual(("Chandlery 4", "Registry *", "Exchange You"), (Says(root, Chandlery), Says(root, Registry), Says(root, Exchange)));
            Assert.AreEqual((false, true), (lines.HasQuestBox(Chandlery), lines.HasQuestBox(Registry)));
            map.SetSteps(null);
            Assert.AreEqual("Chandlery", Says(root, Chandlery));
        });

        [Test]
        public void TheRoomsStandStillWhileTheQuestGoesOn_AndTheSameStepsDrawNothing() => OnAMap((map, root) =>
        {
            string Drawn() => string.Join("|", map.Picture.Cells.Select(cell => $"{cell.Id} {cell.Place}"));
            string first = Drawn();
            var picture = map.Picture;
            map.SetSteps(Enumerable.Range(1, 12).Select(i => new DeckStep(i, i > 1 ? Chandlery : Arrivals, i > 6)).ToList());
            Assert.AreEqual(first, Drawn());
            Assert.AreSame(picture, map.Picture);
            StringAssert.IsMatch(@"\+\d", Says(root, Chandlery), "the low room says how many more there are");
            var badge = Room(root, Chandlery).GetComponentsInChildren<Text>().First(text => text.transform.parent.name == "StepBadge");
            badge.text = "mark";
            map.SetSteps(Enumerable.Range(1, 12).Select(i => new DeckStep(i, i > 1 ? Chandlery : Arrivals, i > 6)).ToList());
            Assert.AreEqual("mark", badge.text, "it is told in each frame");
            map.SetSteps(new[] { new DeckStep(2, Chandlery, false) });
            Assert.AreEqual("2", badge.text);
        });

        [Test]
        public void WhereTheyDoNotFit_TheOpenOnesStay() => OnAMap((map, root) =>
        {
            map.SetSteps(Enumerable.Range(1, 12).Select(i => new DeckStep(i, Chandlery, i < 12)).ToList());
            StringAssert.Contains(" 1 2 ", Says(root, Chandlery));
            StringAssert.DoesNotContain(" 11", Says(root, Chandlery));
            Assert.AreEqual(TacSimPalette.Amber, Badge(root, Chandlery, "12"));
        });

        [Test]
        public void AnotherCharacterSeesNoneOfThem() => OnAMap((map, root) =>
        {
            map.SetSteps(new[] { new DeckStep(2, Exchange, false) });
            map.Forget();
            map.ShowStation(Port("ceres_freeport"), Exchange);
            Assert.AreEqual("Exchange You", Says(root, Exchange));
        });

        // ---- From the quest ----------------------------------------------------------------------------------------

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        private static string Steps(ScreenStage stage) => string.Join(" ", stage.Hud.DeckMap.Steps.Select(step => $"{step.Number}{(step.IsReady ? "ready" : string.Empty)}@{step.Room.Substring(5, 3)}"));

        [Test]
        public void TheMapAndTheTrackerHaveTheSameNumbers_AndALicenseHasNoRoom() => With("main-map-steps", stage =>
        {
            Assert.AreEqual("2@c07 3@c08 4ready@c07", Steps(stage));
            Assert.AreEqual(string.Empty, stage.Hud.DeckMap.QuestRoom, "the next step is the license, which can be got anywhere");
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, stage.Hud.QuestJournal.ShownCard.Steps.Select(step => step.Number));
            var journal = stage.Hud.QuestJournal;
            var quest = journal.LatestPanel.Active[0];

            // All that is left is to hand it in: the diamond leads there.
            foreach (var step in quest.Checkpoints) step.LiveReady = true;
            quest.ReadyToFinish = true;
            quest.NextRoomEntry = Registry;
            stage.Pass(100);
            Assert.AreEqual((string.Empty, Registry), (Steps(stage), stage.Hud.DeckMap.QuestRoom));

            quest.ReadyToFinish = false;
            foreach (var step in quest.Checkpoints) step.LiveReady = step.Id == "buy_propellant";
            stage.Pass(100);
            Assert.AreEqual("2@c07 3@c08 4ready@c07", Steps(stage));
            quest.Checkpoints.RemoveRange(1, 3);
            stage.Pass(100);
            Assert.AreEqual(string.Empty, Steps(stage), "one step needs no number");
        });

        [Test]
        public void AboardThereIsOnlyTheDiamond() => With("main-bridge", stage => Assert.AreEqual(string.Empty, Steps(stage)));
    }
}
