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
                ""occupants"": {{ ""npcs"": [""#325"", ""#802"", ""#803"", ""#804"", ""#805""], ""players"": [""#891""] }} }}] }}");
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
                ? new AtlasRoomAmbient { Pack = "neighborhood.ceres_freeport", Entry = "room.c05_registry" }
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
            CollectionAssert.AreEquivalent(new[] { "#325", "#802", "#803", "#804", "#805", "#891" }, Figures());
            CollectionAssert.Contains(coord.Hud.RoomNpcNames, Nadia);

            // The talk goes on while somebody else leaves, and ends with the one it is with.
            coord.Hud.ShowDetailModal(Nadia, "At the bar", npcName: Nadia);
            Deliver(coord, Without("Guest"));
            Assert.AreEqual(Nadia, coord.Hud.OpenTalkName);
            CollectionAssert.DoesNotContain(Figures(), "#891");
            Deliver(coord, Without(Nadia));
            CollectionAssert.DoesNotContain(Figures(), "#805");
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
            bool Aboard() => coord.ShipInterior.GetActiveCompartmentTargetables().Any(w => w.actorId == "#805");
            Assert.IsFalse(Aboard());
            Deliver(coord, all);
            Assert.IsTrue(Aboard());
            Deliver(coord, Without(Nadia));
            Assert.IsFalse(Aboard());
        });
    }
}
