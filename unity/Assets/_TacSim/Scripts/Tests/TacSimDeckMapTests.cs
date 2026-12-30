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
    /// <summary>The map of the deck: the rooms of every port that there is, the compartments of every hull, and what a player sees and presses on it.</summary>
    [TestFixture]
    internal sealed class TacSimDeckMapTests
    {
        private static readonly FontFile Bold = new FontFile("IBMPlexSansCondensed-SemiBold");
        private static float WidthOf(string words) => Bold.Width(words, 12);

        private static IEnumerable<AtlasNeighborhoodPack> Packs() =>
            Directory.GetFiles(Path.Combine(TacSimStationTestGround.ContentDir(), "atlas"), "neighborhood.*.json")
                .Concat(Directory.GetFiles(Path.Combine(RecordedPortServer.Root("crates/mush-atlas/content/region.limbo.json"), "crates/mush-atlas/content"), "neighborhood.*.json"))
                .Select(file => TacSimContentLoader.ParseNeighborhoodJson(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file)));

        /// <summary>Each deck that has a room for players.</summary>
        private static IEnumerable<object[]> Decks() =>
            from pack in Packs()
            from floor in pack.Rooms.Values.Where(room => !room.Restricted).Select(room => room.FloorIndex).Distinct()
            select new object[] { pack.PackId.Replace("neighborhood.", string.Empty), floor };

        private static AtlasNeighborhoodPack Port(string name) => TacSimContentLoader.LoadNeighborhoodPackById(name);

        private static string NameOf(DeckCell cell) => string.Join(" ", cell.Lines);

        [TestCaseSource(nameof(Decks))]
        public void EveryDeckFitsIntoThePicture_WithItsNamesWhole(string port, int floor)
        {
            var pack = Port(port);
            var picture = TacSimDeckLayout.Lay(AtlasFloorPlan.Of(pack, floor, null), WidthOf);
            CollectionAssert.AreEquivalent(pack.Rooms.Values.Where(room => room.FloorIndex == floor && !room.Restricted).Select(room => room.EntryId), picture.Cells.Select(cell => cell.Id));
            Assert.AreEqual(picture.Cells.Count, picture.Cells.Select(NameOf).Distinct().Count(), "two rooms with one name");
            foreach (var cell in picture.Cells)
            {
                Assert.IsTrue(cell.Place.xMin >= -0.01f && cell.Place.yMin >= -0.01f && cell.Place.xMax <= TacSimDeckLayout.Width + 0.01f && cell.Place.yMax <= TacSimDeckLayout.Height + 0.01f, $"{cell.Id} is outside: {cell.Place}");
                Assert.GreaterOrEqual(cell.Place.height, 25.5f, cell.Id);
                foreach (var other in picture.Cells.Where(other => other != cell))
                    Assert.IsFalse(Shrunk(cell.Place).Overlaps(Shrunk(other.Place)), $"{cell.Id} lies over {other.Id}");
                StringAssert.DoesNotContain("<", NameOf(cell));
                Assert.AreEqual(NameOf(cell).StartsWith("Studio", StringComparison.Ordinal), cell.IsCut, $"{NameOf(cell)} at {cell.Place}");
                var stair = new Rect(8f - cell.Inset, cell.Box.height + cell.Inset - 18f, TacSimDeckLayout.StairWidth + 23f, TacSimDeckLayout.StairHeight);
                // Nothing, the diamond, "You", and both.
                foreach (float marks in new[] { 0f, 10f, 20f, 34f })
                {
                    var (name, mark) = TacSimDeckLayout.WordsIn(cell, marks);
                    if (marks > 0f && mark.yMin >= name.yMax - 0.01f && (name.yMin < TacSimDeckLayout.Air || cell.Box.height - mark.yMax < TacSimDeckLayout.Air) && cell.Stairs == 0)
                        Assert.Greater(name.width + TacSimDeckLayout.Gap + marks, cell.Box.width - 2f * TacSimDeckLayout.Air, $"\"{NameOf(cell)}\" is pressed against the wall, and a mark of {marks} has room beside it");
                    foreach (var words in marks > 0f ? new[] { name, mark } : new[] { name })
                    {
                        string where = $"\"{NameOf(cell)}\" with a mark of {marks}: {words} in {cell.Box.size}, {cell.Stairs} stair";
                        Assert.IsTrue(words.xMin >= 0f && words.xMax <= cell.Box.width && words.yMin >= -0.3f && words.yMax <= cell.Box.height + 0.3f, where);
                        if (cell.Stairs > 0) Assert.IsFalse(Shrunk(words).Overlaps(stair), where);
                    }
                }
                Assert.LessOrEqual(cell.Stairs, 1);
            }
        }

        private static Rect Shrunk(Rect place) => new Rect(place.x + 0.05f, place.y + 0.05f, place.width - 0.1f, place.height - 0.1f);

        [TestCaseSource(nameof(Decks))]
        public void TheMapStandsStillWhileThePlayerWalks(string port, int floor) => OnAMap(map =>
        {
            var pack = Port(port);
            string Drawn() => string.Join("|", map.Picture.Cells.Select(cell => $"{cell.Id} {cell.Place} {NameOf(cell)}"));
            var rooms = pack.Rooms.Values.Where(room => room.FloorIndex == floor && !room.Restricted).ToList();
            map.ShowStation(pack, rooms[0].EntryId);
            string first = Drawn();
            foreach (var room in rooms)
            {
                map.ShowStation(pack, room.EntryId);
                Assert.AreEqual(first, Drawn(), room.EntryId);
                Assert.AreEqual(room.EntryId, map.Here);
            }
        });

        [Test]
        public void EveryPackIsLookedAt()
        {
            Assert.AreEqual(19, Packs().Count());
            Assert.AreEqual(24, Decks().Count());
        }

        [Test]
        public void ARoomHasTheNameThatTheWaysIntoItHave()
        {
            string Names(string port, int floor) => string.Join(", ", AtlasFloorPlan.Of(Port(port), floor, null).Rooms.OrderBy(room => room.Id, StringComparer.Ordinal).Select(room => room.Name));
            Assert.AreEqual("Berth Gallery, Pressure Lobby, Arrivals, Concourse, Registry, Clearing, Exchange, Chandlery, Tycho, Slack Line", Names("ceres_freeport", 1));
            Assert.AreEqual("Berth Gallery, Pressure Lobby, Customs Hall, Concourse, Harbourmaster, Exchange, Commissary, Shift Board, Service Counter, Observation",
                string.Join(", ", new[] { "Berth Gallery", "Pressure Lobby", "Customs Hall", "Concourse", "Harbourmaster", "Exchange", "Commissary", "Shift Board", "Service Counter", "Observation" }
                    .Where(name => AtlasFloorPlan.Of(Port("stickney_yards"), 1, null).Rooms.Any(room => room.Name == name))));
            Assert.AreEqual("Kasei Receiving Office", Names("stickney_yards", 0), "no way in has a word of it");
        }

        [TestCase("Registry & Co-op Desk", "Registry <N>", ExpectedResult = "Registry")]
        [TestCase("Dockmaster's Office", "Dockmaster <DM>", ExpectedResult = "Dockmaster")]
        [TestCase("Habitat Board Receiving", "Receiving Stair <RS>|Receiving <RC>", ExpectedResult = "Receiving")]
        [TestCase("Kasei Receiving Office", "Exchange Stair <ES>", ExpectedResult = "Kasei Receiving Office")]
        [TestCase("Bridge", "", ExpectedResult = "Bridge")]
        [TestCase("Bridge", "<U>|Exit", ExpectedResult = "Bridge")]
        public string TheShortNameIsOneOfWhichEveryWordIsInTheLong(string full, string labels) => AtlasFloorPlan.NameOf(full, labels.Split('|'));

        [Test]
        public void ADeckWithoutANameHasTheNameOfThePlace()
        {
            Assert.AreEqual("Public Deck", AtlasFloorPlan.Of(Port("ceres_freeport"), 1, null).Title);
            Assert.AreEqual("Ahuna Flank", AtlasFloorPlan.Of(Port("ahuna_flank"), 0, null).Title);
            foreach (var pack in Packs())
                foreach (int floor in pack.Rooms.Values.Select(room => room.FloorIndex).Distinct())
                    StringAssert.DoesNotMatch(@"^Deck \d|^$", AtlasFloorPlan.Of(pack, floor, null).Title, pack.PackId);
        }

        [Test]
        public void WhatIsForTheStaffIsNotOnTheMap_ButForWhoStandsInIt()
        {
            var ceres = Port("ceres_freeport");
            var freight = AtlasFloorPlan.Of(ceres, 0, null);
            Assert.AreEqual("room.c14_dockmaster", freight.Rooms.Single().Id);
            Assert.AreEqual(0, freight.Doors.Count);
            Assert.AreEqual(("room.c14_dockmaster", "room.c03_arrivals", true), freight.Stairs.Select(stair => (stair.Room, stair.Leads, stair.Up)).Single());
            Assert.AreEqual(2, AtlasFloorPlan.Of(ceres, 0, "room.c15_maintenance").Rooms.Count);
            Assert.AreEqual(0, AtlasFloorPlan.Of(ceres, 0, "room.c15_maintenance").Doors.Count, "the hatch is hidden and locked");
            // The ladder from the Registry to the office deck is hidden as well.
            Assert.AreEqual(("room.c03_arrivals", false), AtlasFloorPlan.Of(ceres, 1, null).Stairs.Select(stair => (stair.Room, stair.Up)).Single());
        }

        [TestCase(false, false, 1, 1)]
        [TestCase(true, false, 0, 0)]
        [TestCase(false, true, 0, 0)]
        public void AWayThatIsHiddenOrLockedIsNeitherADoorNorAStair(bool hidden, bool locked, int doors, int stairs)
        {
            var pack = new AtlasNeighborhoodPack { Name = "Test" };
            void Add(string id, int floor, float x) => pack.Rooms[id] = new AtlasRoomDef { EntryId = id, Name = id, FloorIndex = floor, MinX = x, MaxX = x + 20f, MaxY = 20f };
            Add("a", 0, 0f);
            Add("b", 0, 20f);
            Add("up", 1, 0f);
            foreach (string to in new[] { "b", "up" })
                pack.Exits.Add(new AtlasExitDef { FromRoom = "a", ToRoom = to, Mode = "door", Hidden = hidden, Locked = locked });
            var plan = AtlasFloorPlan.Of(pack, 0, null);
            Assert.AreEqual((2, doors, stairs), (plan.Rooms.Count, plan.Doors.Count, plan.Stairs.Count));
        }

        [Test]
        public void ADoorIsAGapWithTwoJambs_AnOpenSideHasNoWall_AndNoExitIsAWholeWall()
        {
            var plan = AtlasFloorPlan.Of(Port("ceres_freeport"), 1, null);
            var picture = TacSimDeckLayout.Lay(plan, WidthOf);
            Rect Of(string room) => picture.Cells.Single(cell => cell.Id == room).Place;
            // How much of the wall between two rooms is drawn, of 1.
            float Upright(string west, string east)
            {
                var a = Of(west);
                var b = Of(east);
                Assert.AreEqual(a.xMax, b.xMin, 0.01f);
                float from = Mathf.Max(a.yMin, b.yMin), to = Mathf.Min(a.yMax, b.yMax);
                return Drawn(at => new Vector2(a.xMax, Mathf.Lerp(from, to, at)));
            }
            float Level(string south, string north)
            {
                var a = Of(south);
                var b = Of(north);
                Assert.AreEqual(a.yMin, b.yMax, 0.01f);
                float from = Mathf.Max(a.xMin, b.xMin), to = Mathf.Min(a.xMax, b.xMax);
                return Drawn(at => new Vector2(Mathf.Lerp(from, to, at), a.yMin));
            }
            float Drawn(Func<float, Vector2> at) => Enumerable.Range(0, 400).Count(i => picture.Walls.Any(wall => On(wall, at((i + 0.5f) / 400f)))) / 400f;
            bool On((Vector2 From, Vector2 To) wall, Vector2 point) =>
                point.x >= Mathf.Min(wall.From.x, wall.To.x) - 0.01f && point.x <= Mathf.Max(wall.From.x, wall.To.x) + 0.01f &&
                point.y >= Mathf.Min(wall.From.y, wall.To.y) - 0.01f && point.y <= Mathf.Max(wall.From.y, wall.To.y) + 0.01f;

            Assert.AreEqual(1f, Upright("room.c05_registry", "room.c06_clearing"), "no way between them");
            float wide = Of("room.c03_arrivals").width;
            Assert.AreEqual(1f - 20f / wide, Level("room.c03_arrivals", "room.c05_registry"), 0.01f, "a door of 20");
            float high = Of("room.c03_arrivals").height;
            Assert.AreEqual(16f / high, Upright("room.c03_arrivals", "room.c04_concourse"), 0.01f, "a short piece at both ends");
            int Jambs() => picture.Walls.Count(wall => Mathf.Abs((wall.To - wall.From).magnitude - 8f) < 0.01f && picture.Cells.All(cell => !IsCorner(cell.Place, wall.From) && !IsCorner(cell.Place, wall.To)));
            Assert.AreEqual(2 * plan.Doors.Count(door => !door.IsOpen), Jambs());
        }

        private static bool IsCorner(Rect place, Vector2 point) =>
            (Mathf.Abs(point.x - place.xMin) < 0.01f || Mathf.Abs(point.x - place.xMax) < 0.01f) && (Mathf.Abs(point.y - place.yMin) < 0.01f || Mathf.Abs(point.y - place.yMax) < 0.01f);

        // ---- The hull ------------------------------------------------------------------------------------------

        private static string Places(ShipUnitTemplate hull) => string.Join(" ", TacSimDeckLayout.LayHull(hull, WidthOf).Cells
            .Select(cell => (cell.Id, x: Mathf.RoundToInt(cell.Place.x / 132.67f), y: Mathf.RoundToInt(cell.Place.y / 62f))).OrderBy(one => one.y * 3 + one.x).Select(one => $"{one.Id}:{one.x}{one.y}"));

        [TestCase("dray", "bridge:10 crew:01 passage:11 airlock:21 hold:12 engineering:22")]
        [TestCase("dray_p", "bridge:10 crew:01 passage:11 airlock:21 bay:02 hold:12 engineering:22")]
        [TestCase("halcyon", "bridge:10 relay:20 crew:01 passage:11 airlock:21 bay:02 hold:12 engineering:22")]
        [TestCase("tycho_crawler", "cab:11")]
        public void AHullHasEveryCompartmentInItsPlace(string unit, string places)
        {
            var hull = TacSimContentLoader.LoadShipTemplate(unit);
            Assert.AreEqual(places, Places(hull));
            foreach (var cell in TacSimDeckLayout.LayHull(hull, WidthOf).Cells)
            {
                Assert.IsFalse(cell.IsCut || cell.MarkBeside, NameOf(cell));
                // The bay also says how many rigs are in it.
                Assert.LessOrEqual(cell.Lines.Length * TacSimDeckLayout.LineHeight + 2f * TacSimDeckLayout.MarkHeight, cell.Place.height, NameOf(cell));
            }
        }

        [Test]
        public void ACompartmentThatThisClientDoesNotKnowTakesAFreePlace_AndAMadeUpShipHasNoCab()
        {
            var hull = TacSimContentLoader.LoadShipTemplate("dray");
            hull.Compartments["brig"] = new ShipCompartmentDef { Id = "brig", Name = "Brig" };
            hull.Compartments["lab"] = new ShipCompartmentDef { Id = "lab", Name = "Laboratory" };
            Assert.AreEqual("brig:00 bridge:10 lab:20 crew:01 passage:11 airlock:21 hold:12 engineering:22", Places(hull));
            foreach (string more in new[] { "one", "two", "three" }) hull.Compartments[more] = new ShipCompartmentDef { Id = more, Name = more };
            var cells = TacSimDeckLayout.LayHull(hull, WidthOf).Cells;
            Assert.AreEqual((11, true), (cells.Count, cells.All(cell => cell.Place.yMax <= TacSimDeckLayout.Height + 0.01f && cell.Place.height >= 40f)));
            StringAssert.DoesNotContain("cab", Places(TacSimContentLoader.LoadShipTemplate("no_such_ship")));
            Assert.AreEqual(0, TacSimDeckLayout.LayHull(null, WidthOf).Cells.Count);
        }

        // ---- What the player sees --------------------------------------------------------------------------------

        private static void OnAMap(Action<TacSimDeckMap> check) => OnAMap((map, _) => check(map));

        private static void OnAMap(Action<TacSimDeckMap, GameObject> check)
        {
            var root = new GameObject("DeckMapTest", typeof(RectTransform));
            try
            {
                root.AddComponent<Canvas>();
                var map = new TacSimDeckMap();
                map.Build(root.transform, TacSimFonts.Base);
                check(map, root);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static Button Room(GameObject root, string id) => root.GetComponentsInChildren<Button>().Single(one => one.name == TacSimDeckMap.RoomPrefix + id);
        private static string Says(GameObject root, string id) => string.Join(" ", Room(root, id).GetComponentsInChildren<Text>().Select(text => text.text.Replace('\n', ' ')));
        /// <summary>The rooms with the diamond of the quest.</summary>
        private static string Marked(GameObject root) => string.Join(" ", root.GetComponentsInChildren<Image>().Where(one => one.name == "QuestMark").Select(one => one.transform.parent.name.Replace(TacSimDeckMap.RoomPrefix, string.Empty)));

        [Test]
        public void ThePlayerIsInABox_AndTheQuestIsAmberWithADiamond() => OnAMap((map, root) =>
        {
            map.ShowStation(Port("ceres_freeport"), "room.c03_arrivals");
            map.SetQuest("room.c05_registry");
            Assert.AreEqual(("PUBLIC DECK", "N ↑", string.Empty), (map.Title, map.Head, map.Elsewhere));
            Assert.AreEqual(("Arrivals You", "Registry", "room.c05_registry"), (Says(root, "room.c03_arrivals"), Says(root, "room.c05_registry"), Marked(root)));
            Color Name(string id) => Room(root, id).GetComponentInChildren<Text>().color;
            Assert.AreEqual((TacSimPalette.Text, TacSimPalette.Amber, TacSimPalette.TextMuted), (Name("room.c03_arrivals"), Name("room.c05_registry"), Name("room.c06_clearing")));
            map.ShowStation(Port("ceres_freeport"), "room.c05_registry");
            Assert.AreEqual(("Arrivals", "Registry You", "room.c05_registry"), (Says(root, "room.c03_arrivals"), Says(root, "room.c05_registry"), Marked(root)));
            Assert.AreEqual(TacSimPalette.Text, Name("room.c05_registry"), "the box of the player counts first");
            map.SetQuest(null);
            Assert.AreEqual(string.Empty, Marked(root));
        });

        [Test]
        public void InALowRoomTheDiamondStandsBesideTheName_AndInAHighOneUnderIt()
        {
            var picture = TacSimDeckLayout.Lay(AtlasFloorPlan.Of(Port("ceres_freeport"), Port("ceres_freeport").Rooms["room.c07_exchange"].FloorIndex, null), WidthOf);
            var low = picture.Cells.Single(cell => NameOf(cell) == "Chandlery");
            Assert.Less(low.Box.height, TacSimDeckLayout.LineHeight + TacSimDeckLayout.MarkHeight + 2f * TacSimDeckLayout.Air);
            var (name, mark) = TacSimDeckLayout.WordsIn(low, 10f);
            Assert.AreEqual(name.xMax + TacSimDeckLayout.Gap, mark.xMin, 0.01f);
            Assert.AreEqual(name.center.y, mark.center.y, 0.01f);
            Assert.AreEqual(low.Box.height * 0.5f, name.center.y, 0.01f, "the name is in the middle and not at the wall");
            Assert.AreEqual(low.Box.width, name.xMin + mark.xMax, 0.01f);
            var high = picture.Cells.Single(cell => NameOf(cell) == "Exchange");
            (name, mark) = TacSimDeckLayout.WordsIn(high, 10f);
            Assert.AreEqual(name.yMax, mark.yMin, 0.01f);
            Assert.GreaterOrEqual(name.yMin, TacSimDeckLayout.Air);
        }

        [Test]
        public void InALowRoomWithAStairTheMarkStaysClearOfTheStair()
        {
            var cell = new DeckCell { Id = "a", Lines = new[] { "Sales Floor" }, NameWidth = 60f, Place = new Rect(0f, 0f, 100f, 36f), Inset = 4f, Stairs = 1 };
            var stair = new Rect(4f, 14f, TacSimDeckLayout.StairWidth, TacSimDeckLayout.StairHeight);
            var (name, mark) = TacSimDeckLayout.WordsIn(cell, 10f);
            Assert.IsFalse(name.Overlaps(stair), "beside the mark the name would lie over it");
            Assert.IsFalse(mark.Overlaps(stair));
            cell.Stairs = 0;
            (name, mark) = TacSimDeckLayout.WordsIn(cell, 10f);
            Assert.AreEqual(name.center.y, mark.center.y, 0.01f);
        }

        [Test]
        public void AQuestOnAnotherDeckStandsInTheHeadAndAtTheStair() => OnAMap((map, root) =>
        {
            map.ShowStation(Port("ceres_freeport"), "room.c07_exchange");
            map.SetQuest("room.c14_dockmaster");
            Assert.AreEqual("Dockmaster ↓", map.Elsewhere);
            Assert.AreEqual("DeckMap DeckPicture", string.Join(" ", root.GetComponentsInChildren<Image>().Where(one => one.name == "QuestMark").Select(one => one.transform.parent.name)));
            map.ShowStation(Port("ceres_freeport"), "room.c14_dockmaster");
            Assert.AreEqual(("FREIGHT DECK", string.Empty, "room.c14_dockmaster"), (map.Title, map.Elsewhere, Marked(root)));
            map.SetQuest("room.c07_exchange");
            Assert.AreEqual("Exchange ↑", map.Elsewhere);
            map.SetQuest("room.p08_exchange");
            Assert.AreEqual((string.Empty, string.Empty), (map.Elsewhere, Marked(root)), "a room of another port");
        });

        [Test]
        public void EveryQuestRoomOfAPortCanBeShownFromEveryOther()
        {
            foreach (var pack in Packs())
            {
                var rooms = pack.Rooms.Values.Where(room => !room.Restricted).ToList();
                foreach (var from in rooms)
                    foreach (var to in rooms.Where(to => to.FloorIndex != from.FloorIndex))
                    {
                        var stair = AtlasFloorPlan.StairTo(pack, from.EntryId, to.EntryId);
                        Assert.IsNotNull(stair, $"{from.EntryId} to {to.EntryId}");
                        Assert.IsTrue(AtlasFloorPlan.Of(pack, from.FloorIndex, null).Stairs.Exists(one => one.Room == stair.Value.Room && one.Leads == stair.Value.Leads), $"{pack.PackId} {stair}");
                    }
            }
        }

        [Test]
        public void ThePlanOfAHullSaysHowManyRigsAreInTheBay_AndWhatIsWrong() => OnAMap((map, root) =>
        {
            var hull = TacSimContentLoader.LoadShipTemplate("dray_p");
            map.ShowShip(hull, "bridge", "Dray-P", 1, string.Empty);
            map.SetQuest("bay");
            Assert.AreEqual(("HULL DECKPLAN · DRAY-P", "FORE ↑", "Vehicle Bay 1 rig", "bay"), (map.Title, map.Head, Says(root, "bay"), Marked(root)));
            Assert.AreEqual(TacSimPalette.TextMuted, Room(root, "bay").GetComponentsInChildren<Text>().Last().color, "that is no next step");
            map.ShowShip(hull, "bay", "Dray-P", 2, string.Empty);
            Assert.AreEqual("Vehicle Bay You 2 rigs", Says(root, "bay"));
            map.ShowShip(hull, "bay", "Dray-P", 0, TacSimDeckMap.Wreck);
            Assert.AreEqual(("WRECK", "Vehicle Bay You", true), (map.Head, Says(root, "bay"), Room(root, "hold").interactable));
            map.ShowShip(hull, "bay", "", 0, TacSimDeckMap.Docking);
            Assert.AreEqual(("HULL DECKPLAN", "DOCKING", string.Empty), (map.Title, map.Head, Marked(root)));
            Assert.IsFalse(root.GetComponentsInChildren<Button>().Any(one => one.interactable), "nobody walks while she docks");
        });

        [Test]
        public void APressOnARoomAsksForTheWayThere() => OnAMap((map, root) =>
        {
            var asked = new List<string>();
            map.OnRoomPressed += room => asked.Add($"room {room}");
            map.OnCompartmentPressed += room => asked.Add($"compartment {room}");
            map.ShowStation(Port("ceres_freeport"), "room.c03_arrivals");
            Room(root, "room.c07_exchange").onClick.Invoke();
            Assert.IsFalse(Room(root, "room.c03_arrivals").interactable, "the player is there");
            map.ShowShip(TacSimContentLoader.LoadShipTemplate("dray"), "bridge", "Dray", 0, string.Empty);
            Room(root, "hold").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "room room.c07_exchange", "compartment hold" }, asked);
            map.SetPressable(false);
            Assert.IsFalse(root.GetComponentsInChildren<Button>().Any(one => one.interactable));
            map.SetPressable(true);
            Assert.IsTrue(Room(root, "hold").interactable);
        });

        [Test]
        public void WithoutAMapItKeepsItsPlace_AndANewCharacterFindsItEmpty() => OnAMap((map, root) =>
        {
            float High() => root.GetComponentsInChildren<RectTransform>().Single(one => one.name == TacSimDeckMap.PanelName).sizeDelta.y;
            Assert.AreEqual((string.Empty, string.Empty, TacSimFrameLayout.MapHeight), (map.Title, map.Head, High()));
            map.ShowStation(Port("ceres_freeport"), "room.c03_arrivals");
            map.SetQuest("room.c14_dockmaster");
            map.Forget();
            Assert.AreEqual((string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, TacSimFrameLayout.MapHeight), (map.Title, map.Head, map.Elsewhere, map.Here, map.QuestRoom, High()));
            CollectionAssert.IsEmpty(root.GetComponentsInChildren<Button>());
            Assert.AreEqual(string.Empty, Marked(root));
            map.ShowStation(Port("ceres_freeport"), "room.of_another_port");
            Assert.AreEqual(string.Empty, map.Title);
        });

        [TestCase(1f, 2, 1)]
        [TestCase(1.25f, 2, 1)]
        [TestCase(2f, 3, 2)]
        public void EachLineIsAWholeNumberOfPixels(float scale, int wall, int hull)
        {
            Assert.AreEqual((wall, hull), (TacSimDeckLines.Pixels(1.5f, scale), TacSimDeckLines.Pixels(1f, scale)));
            OnAMap((map, root) =>
            {
                root.GetComponent<Canvas>().scaleFactor = scale;
                map.Follow();
                map.ShowStation(Port("ceres_freeport"), "room.c03_arrivals");
                map.SetQuest("room.c05_registry");
                var mesh = new VertexHelper();
                root.GetComponentInChildren<TacSimDeckLines>().ModifyMesh(mesh);
                var colors = new HashSet<Color32>();
                int walls = 0;
                for (int at = 0; at < mesh.currentVertCount; at += 4)
                {
                    UIVertex a = default, b = default;
                    mesh.PopulateUIVertex(ref a, at);
                    mesh.PopulateUIVertex(ref b, at + 2);
                    colors.Add(a.color);
                    if (!a.color.Equals((Color32)TacSimPalette.Wall)) continue;
                    walls++;
                    Assert.AreEqual(wall, Mathf.Min(b.position.x - a.position.x, b.position.y - a.position.y) * scale, 0.01f);
                }
                Assert.AreEqual(map.Picture.Walls.Count, walls);
                foreach (var color in new[] { TacSimPalette.Cyan, TacSimPalette.Amber, TacSimPalette.TextMuted, TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.16f) })
                    CollectionAssert.Contains(colors, (Color32)color);
            });
        }
    }
}
