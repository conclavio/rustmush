using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The people of the room as they come and go, `tacsim.people`, from the server's own sample. The tests of the
    /// web and the terminal hold the same file.
    /// </summary>
    public class TacSimPeopleTests
    {
        private const string Nadia = "Nadia Okafor-Sato";
        private const string Bar = "room.c10_slack_line";
        private const string Concourse = "room.c04_concourse";
        private const string Neighbor = "#893";

        private static string Sample()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", "port", "tacsim_people.json");
                if (File.Exists(path)) return File.ReadAllText(path);
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("tacsim_people.json was not found above the test directory");
            return null;
        }

        /// <summary>The sample without one person.</summary>
        private static JsonNode Without(string name)
        {
            var row = JsonNode.Parse(Sample())["rooms"][0];
            var left = MushProtocol.ParseRoomView(row).Contents.Where(o => o.Name != name)
                .Select(o => $@"{{ ""id"": ""{o.Id}"", ""name"": ""{o.Name.Replace("\"", "\\\"")}"" }}");
            return JsonNode.Parse($@"{{ ""rooms"": [{{ ""room_id"": ""{row.Str("room_id", "")}"",
                ""contents"": [{string.Join(",", left)}],
                ""occupants"": {{ ""npcs"": [""#325"", ""#803"", ""#804"", ""#805"", ""#806""], ""players"": [""#892""] }} }}] }}");
        }

        private static void Deliver(TacSimGameCoordinator coord, JsonNode data) =>
            typeof(TacSimGameCoordinator)
                .GetMethod("HandleServerPanelUpdated", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(coord, new object[] { "tacsim.people", data });

        private static MushRoomView View(string id, TacSimRoomAmbient ship = null) => new MushRoomView
        {
            Id = id,
            Name = ship == null ? "The Slack Line" : "Tether Cairn 52 - Crew Quarters",
            Atlas = ship == null
                ? new AtlasRoomAmbient { Pack = "neighborhood.ceres_freeport", Entry = Bar }
                : null,
            TacSim = ship
        };

        private static void WithCoordinator(System.Action<TacSimGameCoordinator> body)
        {
            var root = new GameObject("People");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                var hudGo = new GameObject("Hud");
                hudGo.transform.SetParent(root.transform, false);
                coord.Hud = hudGo.AddComponent<TacSimHudController>();
                coord.EnsureSubsystems();
                body(coord);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AFigureAChipAndAnOpenTalkWindowGoWithThePerson() => WithCoordinator(coord =>
        {
            string[] Figures() => coord.StationWorld.GetActiveRoomTargetables()
                .Where(w => w.kind == InteractableKind.NpcActor).Select(w => w.actorId).ToArray();
            var all = JsonNode.Parse(Sample());
            string roomId = all["rooms"][0].Str("room_id", string.Empty);
            coord.SimulateServerRoomViewForTests(View(roomId));
            Assert.IsEmpty(Figures());
            var stood = coord.Player.transform.position + new Vector3(0.4f, 0f, 0f);
            coord.Player.transform.position = stood;

            Deliver(coord, all);
            CollectionAssert.AreEquivalent(new[] { "#325", "#803", "#804", "#805", "#806", "#892" }, Figures());
            CollectionAssert.Contains(coord.Hud.RoomNpcNames, Nadia);

            // The talk goes on while somebody else leaves, and ends with the one it is with.
            coord.Hud.ShowDetailModal(Nadia, "At the bar", npcName: Nadia);
            Deliver(coord, Without("Guest"));
            Assert.AreEqual(Nadia, coord.Hud.OpenTalkName);
            CollectionAssert.DoesNotContain(Figures(), "#892");
            Deliver(coord, Without(Nadia));
            CollectionAssert.DoesNotContain(Figures(), "#806");
            CollectionAssert.DoesNotContain(coord.Hud.RoomNpcNames, Nadia);
            Assert.IsFalse(coord.Hud.IsDetailModalOpen);
            StringAssert.Contains($"{Nadia} is no longer here.", string.Join("\n", coord.Hud.GetRecentCommsLogLines()));
            Assert.AreEqual(stood, coord.Player.transform.position, "nobody moved the player");

            // A window about a thing is no talk, and a frame for another room is not for this one.
            Deliver(coord, all);
            coord.Hud.ShowDetailModal("A PLAQUE", "It is old.");
            Deliver(coord, Without(Nadia));
            Assert.IsTrue(coord.Hud.IsDetailModalOpen);
            coord.SimulateServerRoomViewForTests(View("#7"));
            Deliver(coord, all);
            Assert.IsEmpty(Figures());
        });

        [Test]
        public void ATalkWindowEndsWithARoomViewThatHasNotThePerson() => WithCoordinator(coord =>
        {
            var all = JsonNode.Parse(Sample());
            string roomId = all["rooms"][0].Str("room_id", string.Empty);
            coord.SimulateServerRoomViewForTests(View(roomId));
            Deliver(coord, all);
            coord.Hud.ShowDetailModal(Nadia, "At the bar", npcName: Nadia);
            coord.SimulateServerRoomViewForTests(View(roomId));
            Assert.IsFalse(coord.Hud.IsDetailModalOpen);
            StringAssert.Contains($"{Nadia} is no longer here.", string.Join("\n", coord.Hud.GetRecentCommsLogLines()));
        });

        [Test]
        public void ATravelerWhoComesAboardStandsInTheCompartment() => WithCoordinator(coord =>
        {
            var all = JsonNode.Parse(Sample());
            string roomId = all["rooms"][0].Str("room_id", string.Empty);
            var ship = new TacSimRoomAmbient { Mode = "interior", RoomTemplateId = "crew", HullName = "Tether Cairn 52", Unit = "dray", Docked = true };
            coord.SimulateServerRoomViewForTests(View(roomId, ship));
            bool Aboard() => coord.ShipInterior.GetActiveCompartmentTargetables().Any(w => w.actorId == "#806");
            Assert.IsFalse(Aboard());
            Deliver(coord, all);
            Assert.IsTrue(Aboard());
            Deliver(coord, Without(Nadia));
            Assert.IsFalse(Aboard());
        });

        // ---- the next rooms

        /// <summary>One row of a frame. A person whose id is under 100 is an NPC.</summary>
        private static string Row(string id, string entry, string pack, params int[] people)
        {
            string Ids(IEnumerable<int> of) => string.Join(",", of.Select(n => $@"""#{n}"""));
            string where = entry == null ? string.Empty
                : $@"""name"": ""{entry}"", ""entry"": ""{entry}"", {(pack == null ? string.Empty : $@"""pack"": ""{pack}"", ")}";
            return $@"{{ ""room_id"": ""{id}"", {where}
                ""contents"": [{string.Join(",", people.Select(n => $@"{{ ""id"": ""#{n}"", ""name"": ""P{n}"" }}"))}],
                ""occupants"": {{ ""npcs"": [{Ids(people.Where(n => n < 100))}], ""players"": [{Ids(people.Where(n => n >= 100))}] }} }}";
        }

        private static JsonNode Frame(string own, params string[] next) => JsonNode.Parse(
            $@"{{ ""rooms"": [{own}]{(next.Length == 0 ? string.Empty : $@", ""next"": [{string.Join(",", next)}]")} }}");

        private static T Private<T>(object of, string field) =>
            (T)of.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(of);

        private static Dictionary<string, GameObject> InStation(TacSimGameCoordinator coord) =>
            new Dictionary<string, GameObject>(Private<Dictionary<string, GameObject>>(coord.StationWorld, "_spawnedActors"));

        private static Dictionary<string, GameObject> Aboard(TacSimGameCoordinator coord) =>
            new Dictionary<string, GameObject>(Private<Dictionary<string, GameObject>>(coord.ShipInterior, "_crewActors"));

        private static string[] Targets(TacSimGameCoordinator coord) =>
            (coord.ShipInterior != null && Aboard(coord).Count > 0
                ? coord.ShipInterior.GetActiveCompartmentTargetables()
                : coord.StationWorld.GetActiveRoomTargetables())
            .Where(w => w.kind == InteractableKind.NpcActor).Select(w => w.actorId).OrderBy(id => id).ToArray();

        /// <summary>The view of a room of the station with the people of a frame's own row in it.</summary>
        private static MushRoomView ViewOf(JsonNode frame, string entry, string pack = "neighborhood.ceres_freeport")
        {
            var view = new MushRoomView
            {
                Id = frame["rooms"][0].Str("room_id", string.Empty),
                Name = entry,
                Atlas = new AtlasRoomAmbient { Pack = pack, Entry = entry }
            };
            Assert.IsTrue(MushProtocol.TryApplyPeople(frame, view));
            return view;
        }

        private static MushRoomView Compartment(JsonNode frame, string entry, string hull = "#7")
        {
            var view = new MushRoomView
            {
                Id = frame["rooms"][0].Str("room_id", string.Empty),
                Name = entry,
                TacSim = new TacSimRoomAmbient { Mode = "interior", RoomTemplateId = entry, HullId = hull, HullName = "Tether Cairn 52", Unit = "dray", Docked = true }
            };
            Assert.IsTrue(MushProtocol.TryApplyPeople(frame, view));
            return view;
        }

        private static bool IsIn(StationWorldController station, string entry, Vector3 at)
        {
            var room = station.Pack.Rooms[entry];
            Vector3 low = station.AtlasToUnity(room.MinX, 0f, room.MinY), high = station.AtlasToUnity(room.MaxX, 0f, room.MaxY);
            return at.x > low.x && at.x < high.x && at.z > low.z && at.z < high.z;
        }

        /// <summary>Lets the figures walk, and answers how near `who` came to `by` on the way.</summary>
        private static float Walk(MonoBehaviour world, GameObject who, Vector3 by)
        {
            var update = world.GetType().GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance);
            float nearest = float.MaxValue;
            for (int i = 0; i < 2000; i++)
            {
                update.Invoke(world, null);
                nearest = Mathf.Min(nearest, (who.transform.position - by).magnitude);
            }
            return nearest;
        }

        [Test]
        public void ANeighborStandsInTheirOwnRoomAndIsNotPresent() => WithCoordinator(coord =>
        {
            var all = JsonNode.Parse(Sample());
            coord.SimulateServerRoomViewForTests(ViewOf(all, Bar));
            Deliver(coord, all);
            var station = coord.StationWorld;
            var figure = InStation(coord)[Neighbor];
            Assert.IsTrue(IsIn(station, Concourse, figure.transform.position));
            StringAssert.Contains("Neighbor", figure.GetComponentInChildren<WorldBillboard>().NameplateText.text);
            Assert.IsTrue(station.HasRemoteAvatarForTests(Neighbor), "their look came with them");
            CollectionAssert.DoesNotContain(Targets(coord), Neighbor);
            CollectionAssert.DoesNotContain(coord.Hud.RoomNpcNames, "Neighbor");

            // A mark for a namesake is not for them, and one with their own id is not either.
            foreach (string id in new[] { "#1", Neighbor })
            {
                station.ApplyQuestMarkers(new[] { new MushNpcQuestMarker { NpcId = id, NpcName = "Neighbor", Marker = "available", Symbol = "!" } });
                Assert.IsNull(station.GetNpcQuestMarker(Neighbor));
            }

            // A server that sends no next rooms: nobody is there.
            Deliver(coord, Frame(Row(all["rooms"][0].Str("room_id", string.Empty), null, null, 5)));
            CollectionAssert.AreEquivalent(new[] { "#5" }, InStation(coord).Keys);
        });

        [Test]
        public void ThePlayerWhoCrossesFindsTheSameFiguresAtTheSamePlaces([Values] bool viewFirst) => WithCoordinator(coord =>
        {
            const string pack = "neighborhood.ceres_freeport";
            var before = Frame(Row("#1", null, null, 5, 105), Row("#2", Concourse, pack, 6, 106));
            var after = Frame(Row("#2", null, null, 6, 106), Row("#1", Bar, pack, 5, 105));
            coord.SimulateServerRoomViewForTests(ViewOf(before, Bar));
            Deliver(coord, before);
            var figures = InStation(coord);
            var places = figures.ToDictionary(kv => kv.Key, kv => kv.Value.transform.position);
            CollectionAssert.AreEquivalent(new[] { "#5", "#105", "#6", "#106" }, figures.Keys);
            CollectionAssert.AreEqual(new[] { "#105", "#5" }, Targets(coord));

            void Same(string when)
            {
                CollectionAssert.AreEquivalent(figures, InStation(coord), when);
                foreach (var kv in InStation(coord)) Assert.AreEqual(places[kv.Key], kv.Value.transform.position, when);
            }

            if (!viewFirst)
            {
                Deliver(coord, after);
                Same("the frame came first");
                CollectionAssert.AreEqual(new[] { "#105", "#5" }, Targets(coord), "the player is not there yet");
            }
            coord.SimulateServerRoomViewForTests(ViewOf(after, Concourse));
            Same("with the view");
            CollectionAssert.AreEqual(new[] { "#106", "#6" }, Targets(coord));
            Deliver(coord, after);
            Same("with the frame");
        });

        [Test]
        public void APersonWhoCrossesWalksThroughTheDoor() => WithCoordinator(coord =>
        {
            const string pack = "neighborhood.ceres_freeport";
            var before = Frame(Row("#1", null, null, 5, 105), Row("#2", Concourse, pack, 6));
            coord.SimulateServerRoomViewForTests(ViewOf(before, Bar));
            Deliver(coord, before);
            var station = coord.StationWorld;
            var who = InStation(coord)["#105"];
            Vector3 stood = who.transform.position;
            Deliver(coord, Frame(Row("#1", null, null, 5), Row("#2", Concourse, pack, 6, 105)));
            Assert.AreSame(who, InStation(coord)["#105"]);
            Assert.AreEqual(stood, who.transform.position, "they start from where they stood");
            CollectionAssert.AreEqual(new[] { "#5" }, Targets(coord));

            var concourse = station.Pack.Rooms[Concourse];
            var plate = who.GetComponentInChildren<WorldBillboard>();
            Assert.AreEqual(station.AtlasToUnity(concourse.MinX, 0f, concourse.MinY).z, Private<float>(plate, "_minWorldZ"), 0.01f);
            var door = station.AtlasToUnity(157.5f, station.Pack.GetFloorElevationY(concourse.FloorIndex), 140f);
            Assert.Less(Walk(station, who, door), 0.1f, "by way of the door");
            Assert.IsTrue(IsIn(station, Concourse, who.transform.position));

            // The Registry has no door to the Concourse: nobody walks through a wall.
            Deliver(coord, Frame(Row("#1", null, null, 5), Row("#3", "room.c05_registry", pack, 105)));
            Assert.AreSame(who, InStation(coord)["#105"]);
            Assert.IsTrue(IsIn(station, "room.c05_registry", who.transform.position));
        });

        [Test]
        public void NobodyOfTheOldPlaceStaysBehind() => WithCoordinator(coord =>
        {
            const string pack = "neighborhood.ceres_freeport";
            var here = Frame(Row("#1", null, null, 5), Row("#2", Concourse, pack, 6));
            void Arrive()
            {
                coord.SimulateServerRoomViewForTests(ViewOf(here, Bar));
                Deliver(coord, here);
                Assert.AreEqual(2, InStation(coord).Count);
            }

            Arrive();
            var there = Frame(Row("#9", null, null));
            coord.SimulateServerRoomViewForTests(ViewOf(there, "room.p10_shift_board", "neighborhood.stickney_yards"));
            Assert.IsEmpty(InStation(coord));

            Arrive();
            var aboard = Frame(Row("#8", null, null));
            coord.SimulateServerRoomViewForTests(Compartment(aboard, "crew"));
            Assert.IsEmpty(Aboard(coord));
            Assert.IsEmpty(coord.StationWorld.NextPeople);

            Arrive();
            coord.ResetSessionState();
            Assert.IsEmpty(InStation(coord));
            // The views of the next session come before its first frame.
            coord.SimulateServerRoomViewForTests(ViewOf(here, Bar));
            coord.SimulateServerRoomViewForTests(ViewOf(here, Bar));
            CollectionAssert.AreEquivalent(new[] { "#5" }, InStation(coord).Keys);
        });

        [Test]
        public void ALookIsDrawnOnceAndANeighborKeepsTheirs() => WithCoordinator(coord =>
        {
            var all = JsonNode.Parse(Sample());
            var view = ViewOf(all, Bar);
            coord.SimulateServerRoomViewForTests(view);
            Deliver(coord, all);
            Transform Body(string id) => InStation(coord)[id].GetComponentsInChildren<Transform>(true)
                .First(t => t.gameObject != InStation(coord)[id] && t.GetComponentInParent<WorldBillboard>() == null);
            string look = all["next"][0]["looks"].Str(Neighbor, string.Empty);
            var plain = Body("#892");
            var dressed = Body(Neighbor);

            // Each step brings a look again, and "none" for whoever has none.
            coord.ApplyServerAvatarPanel(JsonNode.Parse($@"{{ ""updates"": {{ ""#892"": null, ""{Neighbor}"": ""{look}"" }} }}"));
            coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""avatars"": {} }"));
            coord.SimulateServerRoomViewForTests(ViewOf(all, Bar));
            Deliver(coord, all);
            Assert.AreSame(plain, Body("#892"));
            Assert.AreSame(dressed, Body(Neighbor));
            Assert.IsTrue(coord.StationWorld.HasRemoteAvatarForTests(Neighbor));

            coord.ApplyServerAvatarPanel(JsonNode.Parse($@"{{ ""updates"": {{ ""{Neighbor}"": null }} }}"));
            Assert.IsFalse(coord.StationWorld.HasRemoteAvatarForTests(Neighbor));
            Assert.AreNotSame(dressed, Body(Neighbor));
        });

        [Test]
        public void AboardTheNextCompartmentHasItsPeopleToo() => WithCoordinator(coord =>
        {
            var before = Frame(Row("#1", null, null, 5, 105), Row("#2", "crew", null, 6), Row("#3", "bridge", null, 7));
            coord.SimulateServerRoomViewForTests(Compartment(before, "passage"));
            Deliver(coord, before);
            var figures = Aboard(coord);
            CollectionAssert.AreEquivalent(new[] { "#5", "#105", "#6", "#7" }, figures.Keys);
            CollectionAssert.AreEqual(new[] { "#105", "#5" }, Targets(coord));

            // The player goes aft: the view comes before the frame.
            var places = figures.ToDictionary(kv => kv.Key, kv => kv.Value.transform.position);
            var after = Frame(Row("#2", null, null, 6), Row("#1", "passage", null, 5, 105));
            coord.SimulateServerRoomViewForTests(Compartment(after, "crew"));
            Deliver(coord, after);
            foreach (string id in new[] { "#5", "#105", "#6" })
            {
                Assert.AreSame(figures[id], Aboard(coord)[id]);
                Assert.AreEqual(places[id], figures[id].transform.position);
            }
            CollectionAssert.AreEqual(new[] { "#6" }, Targets(coord));

            // Somebody comes after them through the door, and goes up a deck at once.
            var who = figures["#105"];
            Deliver(coord, Frame(Row("#2", null, null, 6, 105), Row("#1", "passage", null, 5)));
            Assert.AreEqual(places["#105"], who.transform.position);
            var doors = Private<Dictionary<string, Vector3>>(coord.ShipInterior, "_crewVia");
            var passage = coord.ShipInterior.Template.Compartments["passage"];
            float wall = ShipInteriorController.ShipInteriorWorldOrigin.z + passage.LocalCenter.z - passage.LocalSize.z * 0.5f;
            Assert.AreEqual(wall, doors["#105"].z, 0.31f, "the wall that the two share");
            Assert.Less(Walk(coord.ShipInterior, who, doors["#105"]), 0.1f);
            Assert.AreNotEqual(places["#105"], who.transform.position);
            var back = Frame(Row("#1", null, null, 5), Row("#3", "bridge", null, 105));
            coord.SimulateServerRoomViewForTests(Compartment(back, "passage"));
            Assert.AreSame(who, Aboard(coord)["#105"]);
            Deliver(coord, back);
            Assert.IsFalse(doors.ContainsKey("#105"));
            Assert.Greater(who.transform.position.y, figures["#5"].transform.position.y + 0.5f, "on the deck above");

            // Another hull has nobody of this one.
            var other = Frame(Row("#21", null, null));
            coord.SimulateServerRoomViewForTests(Compartment(other, "airlock", "#20"));
            Assert.IsEmpty(Aboard(coord));
        });
    }
}
