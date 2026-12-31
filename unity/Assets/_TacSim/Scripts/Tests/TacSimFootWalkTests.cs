using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>WALK walks the character to a room, and the server follows the body.</summary>
    [TestFixture]
    public sealed class TacSimFootWalkTests
    {
        // --- The way around what stands in a room ---

        private static readonly Rect Room = new Rect(0f, 0f, 20f, 20f);

        private static float Clearance(Vector2 from, List<Vector2> way, Rect block)
        {
            float least = float.MaxValue;
            foreach (var place in way)
            {
                for (int i = 0; i <= 200; i++)
                {
                    Vector2 at = Vector2.Lerp(from, place, i / 200f);
                    float dx = Mathf.Max(0f, Mathf.Max(block.xMin - at.x, at.x - block.xMax)), dy = Mathf.Max(0f, Mathf.Max(block.yMin - at.y, at.y - block.yMax));
                    least = Mathf.Min(least, Mathf.Sqrt(dx * dx + dy * dy));
                }
                from = place;
            }
            return least;
        }

        [Test]
        public void ThroughAFreeRoomTheWayIsStraight()
        {
            CollectionAssert.AreEqual(new[] { new Vector2(18f, 9f) },
                TacSimFootPath.Around(new Vector2(1f, 1f), new Vector2(18f, 9f), Room, new[] { new Rect(2f, 12f, 4f, 4f) }));
        }

        [Test]
        public void TheWayGoesAroundACounterWithRoomForTheBody()
        {
            var counter = new Rect(8f, 2f, 1f, 14f);
            var from = new Vector2(2f, 10f);
            var way = TacSimFootPath.Around(from, new Vector2(17f, 10f), Room, new[] { counter });
            Assert.AreEqual(3, way.Count, string.Join(" ", way.Select(p => $"{p.x},{p.y}")));
            Assert.Greater(way[0].y, 16f, "the north end of the counter is nearer than the south end");
            Assert.GreaterOrEqual(Clearance(from, way, counter), TacSimFootPath.BodyM - 0.001f);
            Assert.AreEqual(new Vector2(17f, 10f), way[2]);
        }

        [Test]
        public void WhoStandsAgainstACounterStepsAwayFromItFirst()
        {
            var counter = new Rect(8f, 2f, 1f, 14f);
            var way = TacSimFootPath.Around(new Vector2(7.9f, 10f), new Vector2(2f, 10f), Room, new[] { counter });
            Assert.AreEqual(2, way.Count);
            Assert.AreEqual(7.56f, way[0].x, 0.001f);
            // A place in the middle of a thing is reached as near as the body can come.
            way = TacSimFootPath.Around(new Vector2(2f, 10f), new Vector2(8.2f, 10f), Room, new[] { counter });
            Assert.AreEqual(7.56f, way[way.Count - 1].x, 0.001f);
        }

        [Test]
        public void ThroughAClosedRingThereIsNoWay()
        {
            var ring = new[] { new Rect(5f, 5f, 10f, 1f), new Rect(5f, 14f, 10f, 1f), new Rect(5f, 5f, 1f, 10f), new Rect(14f, 5f, 1f, 10f) };
            Assert.IsNull(TacSimFootPath.Around(new Vector2(1f, 1f), new Vector2(10f, 10f), Room, ring));
        }

        [Test]
        public void OnlyWhatStandsBetweenKneeAndHeadIsInTheWay_AndPeopleOnlyWhileThereIsAnotherWay()
        {
            var root = new GameObject("Things");
            try
            {
                void Box(float x, float y, float height, bool trigger = false)
                {
                    var go = new GameObject("Box");
                    go.transform.SetParent(root.transform, false);
                    go.transform.position = new Vector3(x, y + height * 0.5f, 10f);
                    var box = go.AddComponent<BoxCollider>();
                    box.size = new Vector3(1f, height, 1f);
                    box.isTrigger = trigger;
                }
                Box(2f, 0f, 0.4f);              // a step
                Box(4f, 2f, 1f);                // a lintel
                Box(6f, 0f, 3f, trigger: true); // the place of an exit
                Box(8f, 0f, 1.1f);              // a counter
                Box(40f, 0f, 1.1f);             // in another room
                Physics.SyncTransforms();
                var blocks = TacSimFootPath.Blocks(root.transform, Room, 0f);
                Assert.AreEqual(1, blocks.Count);
                Assert.AreEqual(8f, blocks[0].center.x, 0.001f);

                // A row of people from wall to wall.
                for (float z = 0f; z <= 20f; z += 0.7f)
                {
                    var person = new GameObject("Person");
                    person.transform.SetParent(root.transform, false);
                    person.transform.position = new Vector3(14f, 0f, z);
                    var body = person.AddComponent<CapsuleCollider>();
                    body.radius = 0.38f;
                    body.height = 1.8f;
                    body.center = new Vector3(0f, 0.9f, 0f);
                }
                var from = new Vector2(12f, 10f);
                var to = new Vector2(18f, 10f);
                Physics.SyncTransforms();
                Assert.IsNull(TacSimFootPath.Around(from, to, Room, TacSimFootPath.Blocks(root.transform, Room, 0f)));
                CollectionAssert.AreEqual(new[] { to }, TacSimFootPath.InRoom(root.transform, Room, 0f, null, null, from, to));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // --- The shipped stations and ships ---

        private static IEnumerable<string> ShippedStations()
        {
            string tacsim = TacSimStationTestGround.ContentDir();
            string atlas = Path.Combine(tacsim, "..", "..", "mush-atlas", "content");
            return Directory.GetFiles(Path.Combine(tacsim, "atlas"), "neighborhood.*.json")
                .Concat(Directory.GetFiles(atlas, "neighborhood.*.json"))
                .Select(Path.GetFileNameWithoutExtension);
        }

        private static StationWorldController BuildStation(GameObject root, string packId)
        {
            var go = new GameObject("Station");
            go.transform.SetParent(root.transform, false);
            var station = go.AddComponent<StationWorldController>();
            station.BuildStation(null, packId);
            return station;
        }

        [TestCaseSource(nameof(ShippedStations))]
        public void InEveryStationThereIsAWayOnFootFromEveryRoomToEveryOther(string packId)
        {
            var root = new GameObject("Root");
            try
            {
                var station = BuildStation(root, packId);
                Assert.AreEqual(packId, station.Pack.PackId);
                // Each way through a room only once: from where one may come in, to where one may go out.
                var seen = new HashSet<string>();
                foreach (string from in station.Pack.Rooms.Keys)
                {
                    foreach (string to in station.Pack.Rooms.Keys)
                    {
                        var legs = station.FootRoute(from, to);
                        Assert.AreEqual(station.FindExitPath(from, to).Count, legs.Count);
                        if (legs.Count == 0) continue;
                        Vector3 at = station.GetRoomSpawnPosition(from);
                        foreach (var leg in legs)
                        {
                            Assert.AreEqual(!HasArch(station, leg), leg.OnFoot, $"{leg.From} to {leg.To}");
                            AssertStands(station, leg.From, leg.Near);
                            AssertStands(station, leg.To, leg.Far);
                            AssertWay(station, leg.From, at, leg.Near, seen);
                            if (leg.OnFoot && leg.Near.y == leg.Far.y) AssertClear(station.transform, leg);
                            at = leg.Far;
                        }
                        AssertWay(station, to, at, station.GetRoomSpawnPosition(to), seen);
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>Through the doorway the way is straight, and nothing stands in it.</summary>
        private static void AssertClear(Transform world, FootLeg leg)
        {
            var near = new Vector2(leg.Near.x, leg.Near.z);
            var far = new Vector2(leg.Far.x, leg.Far.z);
            foreach (var block in TacSimFootPath.Blocks(world, new Rect(Vector2.Lerp(near, far, 0.5f), Vector2.zero), leg.Near.y - 0.2f))
                Assert.GreaterOrEqual(Clearance(near, new List<Vector2> { far }, block), 0.34f, $"{leg.From} to {leg.To}");
        }

        /// <summary>Two rooms with a gap between them have an arch, and the server's command leads through it.</summary>
        private static bool HasArch(StationWorldController station, FootLeg leg) => station.Pack.Exits.Any(ex =>
            ((ex.FromRoom == leg.From && ex.ToRoom == leg.To) || (ex.FromRoom == leg.To && ex.ToRoom == leg.From)) &&
            station.transform.Find("ExitPortals").Find($"TransitPortal_{ex.EntryId}_Fwd") != null);

        private static void AssertStands(StationWorldController station, string room, Vector3 place) =>
            Assert.AreEqual(room, station.TryFindContainingRoomWithHysteresis(place, room, 0f), $"{place} is not in {room}");

        private static void AssertWay(StationWorldController station, string room, Vector3 from, Vector3 to, HashSet<string> seen)
        {
            if (!seen.Add($"{room} {from.x} {from.z} {to.x} {to.z}")) return;
            string what = $"{room}: ({from.x}, {from.z}) to ({to.x}, {to.z})";
            var way = station.FootPathIn(room, from, to);
            Assert.IsNotNull(way, what);
            var def = station.Pack.Rooms[room];
            Vector3 min = station.AtlasToUnity(def.MinX, 0f, def.MinY), max = station.AtlasToUnity(def.MaxX, 0f, def.MaxY);
            var blocks = TacSimFootPath.Blocks(station.transform, Rect.MinMaxRect(min.x, min.z, max.x, max.z), station.Pack.GetFloorElevationY(def.FloorIndex));
            foreach (var block in blocks)
                Assert.GreaterOrEqual(Clearance(new Vector2(from.x, from.z), way, block), 0.34f, $"{what} at {block.center.x}, {block.center.y}");
            // Under the feet there is a floor, and no hole of a stair.
            // Two rooms have a stair in their middle, where the character appears after a typed name: there the way leads off it first.
            var at = new Vector2(from.x, from.z);
            if (!HasFloor(station, room, at)) at = way[0];
            foreach (var place in way)
            {
                for (float t = 0f; t <= 1f; t += 0.01f)
                {
                    Vector2 step = Vector2.Lerp(at, place, t);
                    Assert.IsTrue(HasFloor(station, room, step), $"{what}: no floor at {step.x}, {step.y}");
                }
                at = place;
            }
        }

        private static bool HasFloor(StationWorldController station, string room, Vector2 at) =>
            station.transform.Find(room).GetComponentsInChildren<BoxCollider>().Any(floor => floor.name.StartsWith("Floor", StringComparison.Ordinal) &&
                at.x >= floor.bounds.min.x - 0.01f && at.x <= floor.bounds.max.x + 0.01f && at.y >= floor.bounds.min.z - 0.01f && at.y <= floor.bounds.max.z + 0.01f);

        [Test]
        public void InCeresTheWayFromTheSouthDoorOfArrivalsGoesAroundTheStair()
        {
            var root = new GameObject("Root");
            try
            {
                var station = BuildStation(root, "neighborhood.ceres_freeport");
                var into = station.FootRoute("room.c02_pressure", "room.c03_arrivals").Single();
                var on = station.FootRoute("room.c03_arrivals", "room.c05_registry").Single();
                Assert.AreEqual(station.AtlasToUnity(125f, 6.15f, 141.4f), into.Far);
                var way = station.FootPathIn("room.c03_arrivals", into.Far, on.Near);
                Assert.Greater(way.Count, 1, "the hole of the stair lies between the two doors");

                // From half way up the stair: first to the end of it on the side of the room that counts.
                var down = station.FootRoute("room.c03_arrivals", FreightRoomBelowArrivals(station)).Single();
                Vector3 onStair = Vector3.Lerp(down.Near, down.Far, 0.5f);
                way = station.FootPathIn("room.c03_arrivals", onStair, on.Near);
                Assert.AreEqual(new Vector2(down.Near.x, down.Near.z), way[0]);
                way = station.FootPathIn(down.To, onStair, station.GetRoomSpawnPosition(down.To));
                Assert.AreEqual(new Vector2(down.Far.x, down.Far.z), way[0]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static string FreightRoomBelowArrivals(StationWorldController station)
        {
            var stair = station.Pack.Exits.Single(ex => !ex.Locked && (ex.FromRoom == "room.c03_arrivals" || ex.ToRoom == "room.c03_arrivals") &&
                station.Pack.Rooms[ex.FromRoom].FloorIndex != station.Pack.Rooms[ex.ToRoom].FloorIndex);
            return stair.FromRoom == "room.c03_arrivals" ? stair.ToRoom : stair.FromRoom;
        }

        [TestCase("dray")]
        [TestCase("dray_p")]
        [TestCase("halcyon")]
        [TestCase("corvette")]
        [TestCase("raider_heavy")]
        [TestCase("tycho_lifter")]
        public void InEveryShipThereIsAWayOnFootButIntoTheVehicleBay(string unit)
        {
            var root = new GameObject("Ship");
            try
            {
                var ship = root.AddComponent<ShipInteriorController>();
                ship.BuildInterior(null, "tacsim.unit." + unit);
                PlaceInTheWorld(ship);
                var hole = new Dictionary<string, Rect> { ["passage"] = new Rect(0.75f, -0.10f, 1.70f, 3.60f), ["bridge"] = new Rect(-2.45f, 2.15f, 1.70f, 4.05f) };
                Vector3 origin = ShipInteriorController.ShipInteriorWorldOrigin, airlock = ship.GetCompartmentSpawnWorldPos("airlock");
                Assert.AreEqual(ship.Template.Compartments.ContainsKey("bay") ? "bay" : "hold", ship.QuestCompartmentOf("bay"));
                // Half way up to the bridge, and half way down to the hold.
                AssertFirst(new Vector2(origin.x - 1.6f, origin.z + 1.9f), ship.FootPathIn("passage", origin + new Vector3(-1.6f, 0.1f, 4.3f), airlock));
                AssertFirst(new Vector2(origin.x + 1.6f, origin.z + 3.95f), ship.FootPathIn("passage", origin + new Vector3(1.6f, -1.7f, 3.3f), airlock));
                AssertFirst(new Vector2(origin.x + 1.6f, origin.z - 0.4f), ship.FootPathIn("hold", origin + new Vector3(1.6f, -3.4f, 1.8f), ship.GetCompartmentSpawnWorldPos("hold")));
                foreach (string from in ship.Template.Compartments.Keys)
                {
                    foreach (string to in ship.Template.Compartments.Keys)
                    {
                        var legs = ship.FootRoute(from, to);
                        Assert.AreEqual(ship.FindExitPath(from, to).Count, legs.Count, $"{from} to {to}");
                        Assert.IsTrue(from == to || legs.Count > 0, $"{from} to {to}");
                        Vector3 at = ship.GetCompartmentSpawnWorldPos(from);
                        foreach (var leg in legs)
                        {
                            bool bay = (leg.From == "hold" && leg.To == "bay") || (leg.From == "bay" && leg.To == "hold");
                            Assert.AreEqual(!bay, leg.OnFoot, $"{leg.From} to {leg.To}");
                            Assert.AreEqual(leg.From, ship.TryFindContainingCompartment(leg.Near, null, 0f), $"{leg.From} to {leg.To}");
                            Assert.AreEqual(leg.To, ship.TryFindContainingCompartment(leg.Far, leg.From, 0.55f), $"{leg.From} to {leg.To}");
                            AssertClearOfHole(hole, leg.From, at, ship.FootPathIn(leg.From, at, leg.Near));
                            if (leg.OnFoot && leg.Near.y == leg.Far.y) AssertClear(ship.transform, leg);
                            at = leg.Far;
                        }
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void AssertFirst(Vector2 place, List<Vector2> way) => Assert.Less(Vector2.Distance(place, way[0]), 0.01f);

        /// <summary>The stub knows no place in the world of a thing that was given its place inside another. Here it gets one.</summary>
        internal static void PlaceInTheWorld(ShipInteriorController ship)
        {
            foreach (var box in ship.GetComponentsInChildren<BoxCollider>()) Place(box.transform);
            Vector3 Place(Transform part)
            {
                if (part != ship.transform && part.position == Vector3.zero) part.position = Place(part.parent) + part.localPosition;
                return part.position;
            }
        }

        private static void AssertClearOfHole(Dictionary<string, Rect> holes, string room, Vector3 from, List<Vector2> way)
        {
            Assert.IsNotNull(way, room);
            if (!holes.TryGetValue(room, out Rect hole)) return;
            Vector3 origin = ShipInteriorController.ShipInteriorWorldOrigin;
            hole = new Rect(hole.min + new Vector2(origin.x, origin.z), hole.size);
            Assert.GreaterOrEqual(Clearance(new Vector2(from.x, from.z), way, hole), 0.34f, room);
        }

        // --- The walk, without a world ---

        private sealed class Track
        {
            public readonly TacSimFootWalk Walk = new TacSimFootWalk();
            public readonly List<FootLeg> Legs = new List<FootLeg>();
            public Vector3 At;
            public string Server = "a";
            public float Now;
            public float SpeedMps = 4.6f;
            public bool Blocked;
            public int Plans, Sent;
            public bool Ran;
            public float LongestWalkedLastM;
            public FootWalkEnd? End;

            /// <summary>Rooms of 20 m in a row, with a door at each 20 m.</summary>
            public Track(int rooms, float startX = 2f)
            {
                At = new Vector3(startX, 0f, 0f);
                for (int i = 1; i < rooms; i++)
                    Legs.Add(new FootLeg(Name(i - 1), Name(i), "goto " + Name(i), new Vector3(i * 20f - 0.9f, 0f, 0f), new Vector3(i * 20f + 1.4f, 0f, 0f), onFoot: true));
                Walk.Start(Legs, Name(rooms - 1), new Vector3(rooms * 20f - 2f, 0f, 0f), null, 0f);
            }

            public static string Name(int room) => ((char)('a' + room)).ToString();
            public string Body => Name(Mathf.FloorToInt((At.x - 0.85f) / 20f));

            public void Step(float dt)
            {
                Now += dt;
                var (dir, run, send, end) = Walk.Step(At, Body, Server, Now, (room, from, to) =>
                {
                    Plans++;
                    return new List<Vector2> { new Vector2(to.x, to.z) };
                });
                if (send.HasValue) Sent++;
                if (end.HasValue) End = end;
                Ran |= run;
                if (run) LongestWalkedLastM = 0f;
                else if (dir != Vector3.zero && !Blocked) LongestWalkedLastM += dir.magnitude * SpeedMps * dt;
                if (!Blocked) At += dir * ((run ? 7.8f : SpeedMps) * dt);
            }

            public void Run(float seconds, float dt = 0.02f, bool answers = true)
            {
                for (float t = 0f; t < seconds && !End.HasValue; t += dt)
                {
                    Step(dt);
                    if (answers) Server = Body;
                }
            }
        }

        [TestCase(0.02f)]
        [TestCase(0.1f)]
        public void ALongWayIsRun_TheLastEightMetersAreWalked(float dt)
        {
            var track = new Track(4);
            track.Run(60f, dt);
            Assert.AreEqual(FootWalkEnd.Arrived, track.End);
            Assert.AreEqual(78f, track.At.x, 0.8f);
            Assert.IsTrue(track.Ran);
            Assert.AreEqual(8f, track.LongestWalkedLastM, 1f);

            var near = new Track(1);
            near.Run(60f, dt);
            Assert.AreEqual(FootWalkEnd.Arrived, near.End);
            Assert.IsFalse(near.Ran, "16 m is no way to run");
        }

        [Test]
        public void WithoutAnAnswerTheBodyStandsAfterHalfASecond_AndTheDoorIsShutAfterThree()
        {
            var track = new Track(3);
            track.Run(10f, answers: false);
            Assert.AreEqual(FootWalkEnd.Refused, track.End);
            Assert.AreEqual("b", track.Walk.ShutRoom);
            Assert.AreEqual(new Vector3(19.1f, 0f, 0f), track.Walk.StepBackTo);
            Assert.Less(track.At.x, 20.85f + 7.8f * 0.6f, "it runs on for half a second and no more");
        }

        [Test]
        public void AtTheNextDoorTheWalkWaitsForTheServer()
        {
            var track = new Track(3, startX: 18f);
            while (track.Body == "a") track.Step(0.02f);
            Assert.IsTrue(track.Walk.IsAheadOf("a", "b"), "the body is through and the server does not know it");
            Assert.IsFalse(track.Walk.IsAheadOf("b", "b"));
            track.Server = "b";
            track.Step(0.02f);
            Assert.IsFalse(track.Walk.IsAheadOf("a", "b"), "the server has answered. If it says the old room now, it has moved the character back");
            // The server is still at the first door when the body comes to the second.
            track.At = new Vector3(39f, 0f, 0f);
            track.Server = "a";
            for (int i = 0; i < 20; i++) track.Step(0.02f);
            Assert.AreEqual(39f, track.At.x, 0.2f);
            track.Server = "b";
            track.Run(20f);
            Assert.AreEqual(FootWalkEnd.Arrived, track.End);
        }

        [Test]
        public void StuckItPlansOnceMore_AndThenGivesUp()
        {
            var track = new Track(1) { Blocked = true };
            track.Run(10f);
            Assert.AreEqual(FootWalkEnd.Stuck, track.End);
            Assert.AreEqual(2, track.Plans);
            Assert.AreEqual(3f, track.Now, 0.2f);
        }

        [Test]
        public void WhereThereIsNoOpeningTheCommandGoesOutOnce()
        {
            var track = new Track(2);
            track.Legs[0] = new FootLeg("a", "b", "+tv/bay in", new Vector3(6f, 0f, 0f), new Vector3(30f, 0f, 0f), onFoot: false);
            for (int i = 0; i < 100; i++) track.Step(0.02f);
            Assert.AreEqual(1, track.Sent);
            Assert.AreEqual(6f, track.At.x, 0.4f, "it stands before it and waits for the act");
            Assert.AreEqual("b", track.Walk.ActRoom);
            track.At = new Vector3(30f, 0f, 0f);
            track.Server = "b";
            track.Run(20f);
            Assert.AreEqual(FootWalkEnd.Arrived, track.End);
            Assert.AreEqual(1, track.Sent);

            var shut = new Track(2);
            shut.Legs[0] = track.Legs[0];
            shut.Run(10f, answers: false);
            Assert.AreEqual(FootWalkEnd.Refused, shut.End);
            Assert.IsNull(shut.Walk.StepBackTo);
        }

        // --- The view and the keys of the player ---

        [Test]
        public void TheViewTurnsBehindTheCharacterOnAWalk_UntilThePlayerTurnsIt()
        {
            var go = new GameObject("Rig", typeof(Camera));
            var walker = new GameObject("Walker");
            try
            {
                var rig = go.AddComponent<TacSimCameraRig>();
                rig.ControlledCamera = go.GetComponent<Camera>();
                rig.WalkFollowTarget = walker.transform;
                rig.SnapBehindTarget(90f);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                float Yaw() => (float)typeof(TacSimCameraRig).GetField("_yawDeg", flags).GetValue(rig);
                void LateUpdate() => typeof(TacSimCameraRig).GetMethod("LateUpdate", flags).Invoke(rig, null);
                LateUpdate();
                Assert.AreEqual(90f, Yaw());
                rig.WalksByItself = true;
                LateUpdate();
                float turned = Yaw();
                Assert.Less(turned, 90f, "the character looks north");
                typeof(TacSimCameraRig).GetField("_turnedOnWalk", flags).SetValue(rig, true);
                rig.WalksByItself = true;
                LateUpdate();
                Assert.AreEqual(turned, Yaw(), "the view is the player's for the rest of this walk");
                rig.WalksByItself = false;
                rig.WalksByItself = true;
                LateUpdate();
                Assert.Less(Yaw(), turned);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(walker);
            }
        }

        [Test]
        public void AMovementKeyTakesOver_AndShiftOnlyRuns()
        {
            var go = new GameObject("Player", typeof(CharacterController));
            try
            {
                var player = go.AddComponent<ThirdPersonPlayerController>();
                int takenOver = 0;
                player.OnAutoWalkTakenOver += () => takenOver++;
                bool sprinting = false;
                Assert.AreEqual(Vector3.right, player.TakeWalkDir(new Vector2(1f, 0f), Vector3.right, ref sprinting));
                Assert.AreEqual(0, takenOver, "nothing to take over");

                player.AutoWalkDir = Vector3.forward;
                sprinting = true;
                Assert.AreEqual(Vector3.forward, player.TakeWalkDir(Vector2.zero, Vector3.zero, ref sprinting));
                Assert.IsTrue(sprinting, "Shift runs along the walk");
                sprinting = false;
                player.AutoWalkRuns = true;
                player.TakeWalkDir(Vector2.zero, Vector3.zero, ref sprinting);
                Assert.IsTrue(sprinting);

                // Also while the walk waits at a door.
                player.AutoWalkDir = Vector3.zero;
                sprinting = false;
                Assert.AreEqual(Vector3.right, player.TakeWalkDir(new Vector2(1f, 0f), Vector3.right, ref sprinting));
                Assert.IsFalse(sprinting);
                Assert.AreEqual(1, takenOver);
                Assert.IsNull(player.AutoWalkDir);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }

#if !UNITY_5_3_OR_NEWER
    /// <summary>The same in the whole client, against a server that is played here. The engine's clock can be set only in the headless check.</summary>
    [TestFixture]
    public sealed class TacSimFootWalkInTheClientTests
    {
        private const float Frame = 0.05f;
        private const float BodyM = 0.34f;

        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private readonly List<string> _sent = new List<string>();
        private List<Bounds> _ground;
        private string _server;
        /// <summary>The server lets nobody through.</summary>
        private bool _shut;
        /// <summary>How many of the sent lines it has dealt with.</summary>
        private int _answered;
        private float _longestStepM;

        private static object Call(object on, string method, params object[] args) =>
            on.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(on, args);
        private static void Set(object on, string field, object value) =>
            on.GetType().GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(on, value);

        [SetUp]
        public void Build()
        {
            _root = new GameObject("FootWalk");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            var player = new GameObject("Player", typeof(CharacterController));
            player.transform.SetParent(_root.transform, false);
            _coord.Player = player.AddComponent<ThirdPersonPlayerController>();
            Call(_coord.Player, "Awake");
            _coord.EnsureSubsystems();
            _coord.Hud.ShowLoginOverlay(false);
            Set(_coord, "_simulateConnectedForTests", true);
            Set(_coord, "_awaitingInitialRoomSync", true);
            _ground = null;
            _sent.Clear();
            _answered = 0;
            _shut = false;
            _coord.OnCommandDispatched += _sent.Add;
            Time.time += 100f;
        }

        [TearDown]
        public void Drop() => Object.DestroyImmediate(_root);

        private bool Aboard => !_server.StartsWith("room.", StringComparison.Ordinal);
        private Vector3 At => _coord.Player.transform.position;
        private bool Walks => _coord.Player.AutoWalkDir.HasValue;
        private string Log => _coord.Hud.ChatLogSnapshot;

        /// <summary>The server shows a room. It does so for a move of the player and for a look.</summary>
        private void Show(string room, string unit = "dray")
        {
            _server = room;
            _answered = _sent.Count;
            string pack = room.StartsWith("room.c0", StringComparison.Ordinal) || room.StartsWith("room.c1", StringComparison.Ordinal) ? "ceres_freeport" : "ooc_area";
            string ambient = Aboard
                ? $@"""tacsim"":{{""mode"":""interior"",""hull_id"":""#77"",""hull_name"":""Phoenix"",""unit"":""tacsim.unit.{unit}"",""class"":""Dray"",""room"":""{room}"",""docked"":true,""port"":""ceres""}}"
                : $@"""atlas"":{{""pack"":""neighborhood.{pack}"",""entry"":""{room}"",""surface"":""station""}}";
            Call(_coord, "HandleServerRoomView", MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""#{room}"",""name"":""{room}"",""ambient"":{{{ambient}}}}}")));
            _ground = null;
        }

        private void StepFrame()
        {
            Time.time += Frame;
            Call(_coord, "Update");
            Vector3 before = At;
            _coord.Player.SimulateStep(Frame);
            Vector3 after = At;
            _longestStepM = Mathf.Max(_longestStepM, Vector2.Distance(new Vector2(before.x, before.z), new Vector2(after.x, after.z)));
            // The stub has no floor: the body is set on the highest thing that it can step on.
            _ground ??= Ground().ToList();
            float floor = float.MinValue;
            foreach (var box in _ground)
                if (after.x >= box.min.x - BodyM && after.x <= box.max.x + BodyM && after.z >= box.min.z - BodyM && after.z <= box.max.z + BodyM && box.max.y <= before.y + 0.5f)
                    floor = Mathf.Max(floor, box.max.y);
            Assert.Greater(floor, float.MinValue, $"fell at {after.x}, {after.z}");
            _coord.Player.transform.position = new Vector3(after.x, floor, after.z);
        }

        /// <summary>What carries the body.</summary>
        private IEnumerable<Bounds> Ground()
        {
            TacSimFootWalkTests.PlaceInTheWorld(_coord.ShipInterior);
            return (Aboard ? (Component)_coord.ShipInterior : _coord.StationWorld).GetComponentsInChildren<BoxCollider>()
                .Where(box => !box.isTrigger).Select(box => box.bounds);
        }

        /// <summary>The server answers each step through an exit, three frames later.</summary>
        private void Run(float seconds, Func<bool> until = null)
        {
            int age = 0;
            for (float t = 0f; t < seconds && (until == null || !until()); t += Frame)
            {
                StepFrame();
                if (_shut || _sent.Count == _answered || ++age < 3) continue;
                age = 0;
                string next = Leads(_sent[_answered++]);
                if (next != null) Show(next, _coord.ShipInterior.LoadedUnitId.Replace("tacsim.unit.", string.Empty));
            }
        }

        private string Leads(string command)
        {
            var exits = Aboard
                ? _coord.ShipInterior.Template.Exits.SelectMany(ex => new[]
                    {
                        (ex.From, ex.To, TacSimContentLoader.FormatShipTraversalCommand(ex.ForwardCommand, ex.IsStaticAction)),
                        (ex.To, ex.From, TacSimContentLoader.FormatShipTraversalCommand(ex.ReverseCommand, ex.IsStaticAction)),
                    })
                : _coord.StationWorld.Pack.Exits.SelectMany(ex => new[]
                    {
                        (ex.FromRoom, ex.ToRoom, TacSimContentLoader.FormatSafeExitCommand(ex.ForwardCommand)),
                        (ex.ToRoom, ex.FromRoom, TacSimContentLoader.FormatSafeExitCommand(ex.ReverseCommand)),
                    });
            return exits.Where(ex => ex.Item1 == _server && ex.Item3 == command).Select(ex => ex.Item2).FirstOrDefault();
        }

        private List<string> WayTo(string room) => _coord.StationWorld.FindExitPath(_server, room).Select(hop => hop.command).ToList();

        [TestCase("room.c01_berth_gallery", "room.c07_exchange")]
        [TestCase("room.c05_registry", "room.c01_berth_gallery")]
        [TestCase("room.c07_exchange", "freight")]
        [TestCase("freight", "room.c04_concourse")]
        public void TheCharacterWalksThroughEveryDoorAndTheServerFollows(string from, string to)
        {
            Show("room.c03_arrivals");
            // The deck below, down the stair.
            string freight = _coord.StationWorld.Pack.Rooms.Values.First(room => room.FloorIndex == 0 && _coord.StationWorld.FindExitPath("room.c07_exchange", room.EntryId).Count > 0).EntryId;
            if (from == "freight") from = freight;
            if (to == "freight") to = freight;
            Show(from);
            var commands = WayTo(to);
            Assert.Greater(commands.Count, 1);
            _coord.ExecutePlayerCommand("ui:walk_to " + to);
            Assert.IsEmpty(_sent, "the body has not moved yet");
            _longestStepM = 0f;
            Run(90f, () => !Walks && _server == to);
            CollectionAssert.AreEqual(commands, _sent);
            Assert.LessOrEqual(_longestStepM, 7.8f * Frame + 0.001f, "no jump");
            Vector3 goal = _coord.StationWorld.GetRoomSpawnPosition(to);
            Assert.Less(Vector2.Distance(new Vector2(At.x, At.z), new Vector2(goal.x, goal.z)), 1.5f, "in the concourse a thing stands on that very place");
            Assert.AreEqual(goal.y, At.y, 0.2f);
        }

        [Test]
        public void TheWalkToAKeeperEndsAtTheFrontOfTheirCounter()
        {
            Show("room.c05_registry");
            _coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[{""key"":""a/b"",""title"":""A sample"",
                ""turn_in_id"":""#5"",""turn_in_name"":""Rosalind Qureshi-Mbeki"",""ready_to_finish"":true,""next_room_entry"":""room.c07_exchange"",""checkpoints"":[]}]}")));
            _coord.DispatchCommandForTests("ui:walk_to room.c07_exchange");
            Run(60f, () => !Walks && _server == "room.c07_exchange");
            Assert.AreEqual("room.c07_exchange", _server);
            var desk = _coord.StationWorld.GetComponentsInChildren<WorldInteractable>().Where(one => one.promptTitle == "Ice and fuel")
                .OrderBy(one => Vector3.Distance(one.transform.position, At)).First();
            Assert.Less(Vector2.Distance(new Vector2(At.x, At.z), new Vector2(desk.customTargetRingWorldPos.x, desk.customTargetRingWorldPos.z)), 0.6f);
            Assert.Less(At.z, desk.transform.position.z, "on the side of the room");
        }

        // --- Walk closer, from the frame of the target ---

        private WorldInteractable Figure(string name, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_coord.StationWorld.transform, false);
            go.transform.position = at;
            var who = go.AddComponent<WorldInteractable>();
            (who.kind, who.commandOrKey, who.promptTitle, who.maxInteractDistance) = (InteractableKind.NpcActor, name, $"Talk to {name}", 4.2f);
            return who;
        }

        private WorldInteractable IceAndFuel() => _coord.StationWorld.GetComponentsInChildren<WorldInteractable>().First(one => one.promptTitle == "Ice and fuel" &&
            _coord.StationWorld.TryFindContainingRoomWithHysteresis(one.customTargetRingWorldPos, null, 0f) == _server);

        private bool Presses(string act) => _coord.Hud.TargetFrame.Press(act);

        [Test]
        public void WalkCloserEndsAsSoonAsThePersonIsInReach_AndOpensNothing()
        {
            Show("room.c07_exchange");
            var room = _coord.StationWorld.Pack.Rooms["room.c07_exchange"];
            float floor = _coord.StationWorld.Pack.GetFloorElevationY(room.FloorIndex);
            var who = Figure("A visitor", _coord.StationWorld.AtlasToUnity(room.MinX + 2f, floor, room.MinY + 2f));
            _coord.Player.transform.position = _coord.StationWorld.AtlasToUnity(room.MaxX - 2f, floor, room.MinY + 2f);
            Assert.Greater(Vector3.Distance(At, who.transform.position), 8f);
            _coord.Player.SelectTarget(who);
            Assert.IsTrue(Presses("Walk closer"));
            StepFrame();
            Run(20f, () => !Walks);
            float left = Vector3.Distance(At, who.transform.position);
            Assert.LessOrEqual(left, 4.2f);
            Assert.Greater(left, 3.5f, "no nearer than it takes");
            Assert.IsFalse(_coord.Hud.IsModalOpen);
            Assert.IsEmpty(_sent);
            CollectionAssert.AreEqual(new[] { "Talk", "Look", "Say" }, _coord.Hud.TargetFrame.ActWords);
        }

        [Test]
        public void OneWalksToTheFrontOfTheDeskOfAPerson_AndToAPersonWithoutOneFromWhereOneStands()
        {
            Show("room.c07_exchange");
            var desk = IceAndFuel();
            float side = Mathf.Sign(desk.customTargetRingWorldPos.z - desk.transform.position.z);
            var keeper = Figure("A keeper", new Vector3(desk.transform.position.x, 0f, desk.transform.position.z - side * 1.2f));
            keeper.Desks.Add(desk);
            foreach (float from in new[] { 9f, -9f })
                Assert.AreEqual(desk.customTargetRingWorldPos, TacSimDeskTalk.PlaceBefore(keeper, desk.customTargetRingWorldPos + new Vector3(from, 0f, side * 3f)));
            // One who stands before the counter is not walked around.
            var guest = Figure("A guest", desk.customTargetRingWorldPos + new Vector3(0f, 0f, side * 0.5f));
            guest.Desks.Add(desk);
            var place = TacSimDeskTalk.PlaceBefore(guest, guest.transform.position + new Vector3(6f, 0f, 0f));
            Assert.AreEqual(1.4f, place.x - guest.transform.position.x, 0.001f);
            Assert.AreEqual(guest.transform.position.z, place.z, 0.001f);
            Assert.AreEqual(desk.customTargetRingWorldPos, TacSimDeskTalk.PlaceBefore(desk, Vector3.zero));
        }

        [Test]
        public void AWalkThatIsStuckNamesTheButtonThatBeganIt([Values(true, false)] bool toATarget)
        {
            Show("room.c07_exchange");
            var room = _coord.StationWorld.Pack.Rooms["room.c07_exchange"];
            float floor = _coord.StationWorld.Pack.GetFloorElevationY(room.FloorIndex);
            var start = _coord.StationWorld.AtlasToUnity(room.MaxX - 2f, floor, room.MinY + 2f);
            _coord.Player.transform.position = start;
            _coord.Player.SelectTarget(Figure("A visitor", _coord.StationWorld.AtlasToUnity(room.MinX + 2f, floor, room.MinY + 2f)));
            if (toATarget) Assert.IsTrue(Presses("Walk closer"));
            else _coord.ExecutePlayerCommand("ui:walk_to room.c04_concourse");
            StepFrame();
            Assert.IsTrue(Walks);
            for (float t = 0f; t < 5f && Walks; t += Frame)
            {
                // Something holds the body where it is.
                _coord.Player.transform.position = start;
                StepFrame();
            }
            Assert.IsFalse(Walks);
            StringAssert.Contains($"or press {(toATarget ? "Walk closer" : "WALK")} again.", Log);
        }

        [Test]
        public void TheWalkToATargetEndsWithTheTarget([Values("clear", "another", "gone", "offline")] string how)
        {
            Show("room.c07_exchange");
            var room = _coord.StationWorld.Pack.Rooms["room.c07_exchange"];
            float floor = _coord.StationWorld.Pack.GetFloorElevationY(room.FloorIndex);
            var who = Figure("A visitor", _coord.StationWorld.AtlasToUnity(room.MinX + 2f, floor, room.MinY + 2f));
            _coord.Player.transform.position = _coord.StationWorld.AtlasToUnity(room.MaxX - 2f, floor, room.MinY + 2f);
            _coord.Player.SelectTarget(who);
            Assert.IsTrue(Presses("Walk closer"));
            Run(0.5f);
            Assert.IsTrue(Walks);
            if (how == "clear") _coord.Hud.TargetFrame.PressClear();
            else if (how == "another") _coord.Player.SelectTarget(IceAndFuel());
            else if (how == "gone") who.enabled = false; // The figure goes on into the next room.
            else Set(_coord, "_simulateConnectedForTests", false);
            StepFrame();
            Assert.IsFalse(Walks, how);
            // A walk to a room has no target, and a change of the target leaves it alone.
            if (how == "offline") return;
            _coord.ExecutePlayerCommand("ui:walk_to room.c04_concourse");
            _coord.Player.SelectTarget(IceAndFuel());
            StepFrame();
            Assert.IsTrue(Walks);
        }

        /// <summary>In the pressure lobby, on the way from the berth gallery to the Exchange, and through the door to arrivals.</summary>
        private void WalkUntilThroughTheSecondDoor()
        {
            Show("room.c01_berth_gallery");
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Run(60f, () => _server == "room.c02_pressure");
            _shut = true;
            int sent = _sent.Count;
            Run(60f, () => _sent.Count > sent);
            Assert.AreEqual("goto n", _sent[sent]);
        }

        [Test]
        public void AViewOfTheOldRoomAtADoorNeitherLeadsBackNorSendsTheStepAgain()
        {
            WalkUntilThroughTheSecondDoor();
            int sent = _sent.Count;
            Vector3 at = At;
            Show("room.c02_pressure");
            Assert.AreEqual(at, At);
            Assert.AreEqual("room.c03_arrivals", _coord.StationWorld.ActiveRoomEntryId, "the old room is not lit again");
            // Nor does a line of chat, which goes out while the step is on its way.
            _coord.ExecutePlayerCommand("say hello");
            _sent.RemoveAt(sent);
            Run(1f);
            Assert.AreEqual(sent, _sent.Count);
            Assert.IsTrue(Walks);
            _shut = false;
            Show("room.c03_arrivals");
            Run(60f, () => !Walks);
            Assert.AreEqual("room.c07_exchange", _server);
        }

        [Test]
        public void AboardAViewOfTheOldCompartmentIsTheSame()
        {
            Show("passage");
            _coord.ExecutePlayerCommand("ui:walk_to airlock");
            _shut = true;
            Run(60f, () => _sent.Count > 0);
            Vector3 at = At;
            Show("passage");
            Assert.AreEqual(at, At);
            Run(1f);
            Assert.AreEqual(1, _sent.Count);
            Assert.IsTrue(Walks);
        }

        [Test]
        public void InADoorwayAnActSendsNoStepAhead()
        {
            Show("room.c01_berth_gallery");
            _coord.ExecutePlayerCommand("ui:walk_to room.c02_pressure");
            float wall = _coord.StationWorld.AtlasToUnity(0f, 0f, 125f).z;
            Run(60f, () => At.z > wall + 0.2f);
            Assert.IsEmpty(_sent);
            Call(_coord, "FlushPendingRoomMovesBeforeAction");
            Assert.IsEmpty(_sent);
        }

        [Test]
        public void WithoutAConnectionThereIsNoWalk_AndOneThatIsLostEndsIt()
        {
            Show("room.c01_berth_gallery");
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Run(1f);
            Assert.IsTrue(Walks);
            Set(_coord, "_simulateConnectedForTests", false);
            Run(0.1f);
            Assert.IsFalse(Walks);
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Run(0.1f);
            Assert.IsFalse(Walks);
            StringAssert.Contains("no connection to the server", Log);
        }

        [Test]
        public void AWalkBringsTheViewBackFromOutsideTheShip()
        {
            Show("passage");
            _coord.CameraRig.SetMode(CameraRigMode.OrbitalExterior);
            _coord.ExecutePlayerCommand("ui:walk_to airlock");
            Assert.AreEqual(CameraRigMode.ThirdPersonWalk, _coord.CameraRig.Mode);
        }

        [Test]
        public void AnyOtherRoomFromTheServerEndsTheWalk()
        {
            WalkUntilThroughTheSecondDoor();
            Show("room.c05_registry");
            Assert.IsFalse(Walks);
            Assert.AreEqual(_coord.StationWorld.GetRoomSpawnPosition("room.c05_registry"), At);
        }

        [Test]
        public void ATypedNameOfTheNextRoomLeadsThere_AndNothingLeadsBack()
        {
            Show("room.c01_berth_gallery");
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Run(1f);
            Assert.IsTrue(Walks);
            _coord.ExecutePlayerCommand("n");
            Show("room.c02_pressure");
            Assert.IsFalse(Walks);
            Assert.AreEqual(_coord.StationWorld.GetRoomSpawnPosition("room.c02_pressure"), At);
            Run(5f);
            CollectionAssert.AreEqual(new[] { "n" }, _sent);
        }

        [Test]
        public void WhereTheServerSaysNoTheCharacterIsBackBeforeTheDoor()
        {
            WalkUntilThroughTheSecondDoor();
            Vector3 through = At;
            int sent = _sent.Count;
            Run(6f);
            Assert.IsFalse(Walks);
            var door = _coord.StationWorld.FootRoute("room.c02_pressure", "room.c03_arrivals")[0];
            Assert.Less(Vector3.Distance(door.Near, At), 0.3f);
            Assert.AreEqual(sent, _sent.Count, "the step is not sent again");
            StringAssert.Contains("is shut to you", Log);
            Assert.AreEqual("room.c02_pressure", _coord.StationWorld.ActiveRoomEntryId);
            Assert.AreNotEqual(through, At);
        }

        [Test]
        public void EscAndTheStopOfTheBannerEndTheWalk_AndTheTrailStays()
        {
            Show("room.c01_berth_gallery");
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Run(1f);
            string Banner() => _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Text>(true).Any(text => text.text == "STOP") ? "STOP" : "WALK";
            Assert.AreEqual("STOP", Banner());
            ((Func<bool>)typeof(TacSim.UI.TacSimHudController).GetField("OnEscapePressedWithNoModal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(_coord.Hud))();
            Run(1f);
            Assert.IsFalse(Walks);
            Assert.IsTrue(_coord.Wayfinder.HasActiveRoute);
            Assert.AreEqual("WALK", Banner());
            var button = _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(one =>
                one.transform.parent.name == TacSim.UI.TacSimWindowRoom.Wayfinder && one.GetComponentInChildren<UnityEngine.UI.Text>().text == "WALK");
            button.onClick.Invoke();
            Run(1f);
            Assert.IsTrue(Walks);
            button.onClick.Invoke();
            Assert.IsFalse(Walks);
            Assert.IsTrue(_coord.Wayfinder.HasActiveRoute);
        }

        [Test]
        public void AWindowThatOpensEndsTheWalk_AndOneThatWasOpenHoldsItBack_ButNotTheJournal()
        {
            Show("room.c01_berth_gallery");
            _coord.Hud.SocialModal.SetOpen(true);
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Vector3 at = At;
            Run(3f);
            Assert.AreEqual(at.x, At.x);
            Assert.IsTrue(Walks);
            _coord.Hud.SocialModal.SetOpen(false);
            Run(2f);
            Assert.Greater(Vector3.Distance(at, At), 5f);
            _coord.Hud.SocialModal.SetOpen(true);
            Run(0.2f);
            Assert.IsFalse(Walks);

            // The Journal is a side panel, and the player walks on beside it.
            _coord.Hud.SocialModal.SetOpen(false);
            _coord.Hud.ShowLoginOverlay(false);
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            _coord.Hud.QuestJournal.ToggleOpen();
            at = At;
            Run(2f);
            Assert.IsTrue(_coord.Hud.QuestJournal.IsOpen);
            Assert.Greater(Vector3.Distance(at, At), 5f);
        }

        [Test]
        public void ASidePanelStopsNoWalk()
        {
            Show("room.c01_berth_gallery");
            _coord.Hud.ShowLoginOverlay(false);
            _coord.Hud.QuestionPanel.Show(() => new TacSim.UI.TacSimPanelPage { Key = "a" });
            Assert.IsTrue(_coord.Hud.OnFoot);
            _coord.ExecutePlayerCommand("ui:walk_to room.c07_exchange");
            Vector3 at = At;
            Run(2f);
            Assert.IsTrue(Walks);
            Assert.Greater(Vector3.Distance(at, At), 5f);
        }

        [Test]
        public void WhereTwoRoomsShareNoWallTheWalkLeadsToTheArch_AndTheServerThroughIt()
        {
            Show("room.welcome_hall");
            _coord.ExecutePlayerCommand("ui:walk_to room.sim_red");
            Run(60f, () => _sent.Count > 0);
            CollectionAssert.AreEqual(new[] { "goto simulator" }, _sent);
            var arch = _coord.StationWorld.FootRoute("room.welcome_hall", "room.simulator_lobby")[0];
            Assert.IsFalse(arch.OnFoot);
            Assert.Less(Vector3.Distance(arch.Near, At), 0.6f);
            Run(60f, () => !Walks && _server == "room.sim_red");
            Assert.AreEqual("room.sim_red", _server);
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ToTheVehicleBayTheWalkLeadsToTheHold_AndTheServerInside()
        {
            Show("passage", "dray_p");
            _coord.ExecutePlayerCommand("ui:walk_to bay");
            Run(60f, () => !Walks && _server == "bay");
            CollectionAssert.AreEqual(new[] { _coord.ShipInterior.FindExitPath("passage", "hold")[0].command, "+tv/bay in" }, _sent);
            Assert.AreEqual("bay", _coord.ShipInterior.TryFindContainingCompartment(At, null, 0f));
            Run(5f);
            Assert.AreEqual(2, _sent.Count, "nothing leads out again");
        }

        [Test]
        public void GoToBridgeWalksUpTheRamp()
        {
            Show("airlock");
            _coord.ExecutePlayerCommand("action:goto_bridge");
            _longestStepM = 0f;
            Run(60f, () => !Walks && _server == "bridge");
            CollectionAssert.AreEqual(_coord.ShipInterior.FindExitPath("airlock", "bridge").Select(hop => hop.command), _sent);
            Assert.AreEqual("bridge", _server);
            Assert.LessOrEqual(_longestStepM, 7.8f * Frame + 0.001f, "no jump");
        }

        [Test]
        public void TheWalkToTheRedBayIsAButtonOfTheSimulator()
        {
            Show("room.c01_berth_gallery");
            var asked = new List<string>();
            _coord.Hud.Overlays.OnCommandRequested += asked.Add;
            foreach (string bay in new[] { "RED", "BLUE" })
                _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true)
                    .Single(one => one.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text == $"WALK TO {bay} BAY").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ui:walk_to room.sim_red", "ui:walk_to room.sim_blue" }, asked);
        }

        [Test]
        public void AshoreFromTheHelm_AndALineOfChatOnTheWayChangesNothing()
        {
            Show("bridge");
            Call(_coord, "SitAtBridgeHelm");
            _coord.ExecutePlayerCommand("+ship/leave");
            Assert.IsFalse(_coord.Player.IsSeatedAtHelm);
            Assert.AreEqual(CameraRigMode.ThirdPersonWalk, _coord.CameraRig.Mode);
            // The stub does not know where in the world the couch stands.
            _coord.Player.TeleportTo(_coord.ShipInterior.GetCompartmentSpawnWorldPos("bridge"));
            Run(1f);
            _coord.ExecutePlayerCommand("say going ashore");
            _sent.Remove("say going ashore");
            Run(60f, () => _sent.Contains("+ship/leave"));
            var way = _coord.ShipInterior.FindExitPath("bridge", "airlock").Select(hop => hop.command).Append("+ship/leave");
            CollectionAssert.AreEqual(way, _sent);
        }

        private void AQuestLeadsToTheExchange()
        {
            _coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                ""schema"": 1, ""available"": [], ""completed"": [],
                ""active"": [{ ""key"": ""other/quest.walk"", ""title"": ""Walk"", ""next_step"": ""Go"", ""next_room_entry"": ""room.c07_exchange"",
                    ""checkpoints"": [{ ""id"": ""go"", ""title"": ""Go"", ""checked"": false, ""live_ready"": false }] }]
            }")));
            Run(0.2f);
        }

        [Test]
        public void TheStepAshoreOfTheSolarMapClosesTheMap_AndTheWalkBegins()
        {
            Show("bridge");
            // Little fuel, and nobody aboard sells any.
            _coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""credits_minor"": 500000, ""asks"": [],
                ""ship"": { ""hull_id"": ""#77"", ""docked"": true, ""port"": ""ceres"",
                    ""stowage"": { ""cargo_kg"": 0, ""cargo_max_kg"": 100000, ""propellant_kg"": 5000, ""propellant_max_kg"": 80000, ""provisions_crew_days"": 1, ""provisions_max_crew_days"": 120 } }
            }"));
            var map = _coord.Hud.SolarMap;
            map.SetOpen(true);
            map.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{ ""chart"": {
                ""vantage"": { ""body"": ""ceres"", ""port"": ""ceres"" },
                ""bodies"": [{ ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true }, { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 }],
                ""routes"": [{ ""to"": ""stickney"", ""venue"": ""stickney"", ""body"": ""mars"", ""loaded"": { ""total_s"": 194400, ""burn_t"": 24, ""crew_days"": 6 } }]
            } }")));
            map.SelectBody("mars", "stickney");
            Assert.AreEqual("Step ashore to restock", map.InlineFixButtonLabelSnapshot);
            ChartRig.Wait();
            Assert.IsTrue(map.TriggerInlineTurnaroundFix());
            Assert.IsFalse(map.IsOpen);
            Run(60f, () => _sent.Contains("+ship/leave"));
            CollectionAssert.AreEqual(_coord.ShipInterior.FindExitPath("bridge", "airlock").Select(hop => hop.command).Append("+ship/leave"), _sent);
        }

        [Test]
        public void AboardTheButtonsNameTheAirlock_AndGoingAshoreIsNoRoomOnTheWay()
        {
            Show("bridge");
            AQuestLeadsToTheExchange();
            int rooms = _coord.ShipInterior.FindExitPath("bridge", "airlock").Count;
            Assert.Greater(rooms, 1);
            Assert.AreEqual("ui:walk_to airlock", _coord.Hud.QuestExitBreadcrumbCommand);
            Assert.AreEqual($"Walk to {_coord.ShipInterior.Template.Compartments["airlock"].Name}", _coord.Hud.QuestExitBreadcrumbLabel);
            Show("passage");
            Run(0.2f);
            StringAssert.Contains(" · 1 room", _coord.Hud.QuestJournal.TrackerDetailSnapshot);
            Assert.AreEqual("Show route", _coord.Hud.QuestJournal.TrackerActionLabelSnapshot);
            Show("airlock");
            Run(0.2f);
            Assert.AreEqual("Step ashore", _coord.Hud.QuestJournal.TrackerActionLabelSnapshot);
        }

        [Test]
        public void TheTrackerAndTheActionBarWalkAllTheWayToTheGoalOfTheQuest()
        {
            Show("room.c01_berth_gallery");
            AQuestLeadsToTheExchange();
            int hops = WayTo("room.c07_exchange").Count;
            Assert.AreEqual("ui:walk_to room.c07_exchange", _coord.Hud.QuestJournal.TrackerRouteCommand);
            Assert.AreEqual("ui:walk_to room.c07_exchange", _coord.Hud.QuestExitBreadcrumbCommand);
            Assert.AreEqual("Show route", _coord.Hud.QuestJournal.TrackerActionLabelSnapshot);
            string goal = $"-> {_coord.StationWorld.Pack.Rooms["room.c07_exchange"].Name} ({hops} rooms)";
            Assert.AreEqual($"Walk to {_coord.StationWorld.Pack.Rooms["room.c07_exchange"].Name}", _coord.Hud.QuestExitBreadcrumbLabel);
            StringAssert.Contains($"{_coord.StationWorld.Pack.Rooms["room.c07_exchange"].Name} · {hops} rooms", _coord.Hud.QuestJournal.TrackerDetailSnapshot);
            _coord.Hud.CommandPalette.SetOpen(true);
            _coord.Hud.CommandPalette.SetQuery("quest route walk");
            int row = _coord.Hud.CommandPalette.GetFilteredTitlesSnapshot().FindIndex(title => title.Contains(goal));
            Assert.GreaterOrEqual(row, 0);
            StringAssert.EndsWith("on foot", _coord.Hud.CommandPalette.GetFilteredSubtitlesSnapshot()[row]);
            _coord.Hud.CommandPalette.SetOpen(false);
            _coord.Hud.QuestJournal.TriggerTrackerQuickAction();
            Assert.IsTrue(_coord.Wayfinder.IsQuestTrail);
            Time.unscaledTime += 0.6f;
            _coord.Hud.BindWsClient(null);
            Assert.IsFalse(Walks, "the button only shows the way");
            _coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(one => one.name == TacSim.UI.TacSimTrackerPanel.RoomButton).onClick.Invoke();
            Assert.IsTrue(_coord.Wayfinder.IsQuestTrail);
            Assert.AreEqual(2 * hops + 2, _coord.Wayfinder.RenderedPointCount, "from the body through each door to the goal");
            Run(90f, () => !Walks && _server == "room.c07_exchange");
            Assert.AreEqual("room.c07_exchange", _server);
            Assert.AreEqual(hops, _sent.Count(line => line.StartsWith("goto ", StringComparison.Ordinal)));
        }

        [Test]
        public void ARoomThatNoWayLeadsToIsSaid()
        {
            Show("room.c01_berth_gallery");
            _coord.ExecutePlayerCommand("ui:walk_to room.<b>nowhere");
            Assert.IsFalse(Walks);
            Assert.IsEmpty(_sent);
            StringAssert.Contains("There is no way on foot to", Log);
        }
    }
#endif
}
