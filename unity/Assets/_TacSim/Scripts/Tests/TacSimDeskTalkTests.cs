using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>From the front of a counter the player reaches the desk and who stands behind it (playtest of 2026-12-29).</summary>
    [TestFixture]
    public sealed class TacSimDeskTalkTests
    {
        private const string Ceres = "neighborhood.ceres_freeport";
        private const string Exchange = "room.c07_exchange", Registry = "room.c05_registry", Dockmaster = "room.c14_dockmaster";
        private const string Rosalind = "Rosalind Qureshi-Mbeki", Margit = "Margit Søndergaard-Achebe", Ilse = "Ilse Oduya-Brandt", Ines = "Ines Zabala-Quinn";
        private const string Quest = "tacsim.quests.sample/quest.sample";

        private GameObject _root;
        private TacSimGameCoordinator _coord;

        private StationWorldController Station => _coord.StationWorld;
        private ThirdPersonPlayerController Player => _coord.Player;
        private TacSimHudController Hud => _coord.Hud;
        /// <summary>The keys and what they do: `E Ice and fuel | F Talk to Rosalind Qureshi-Mbeki`.</summary>
        private string Prompt => string.Join(" | ", new[] { Hud.Prompt.First, Hud.Prompt.Second }.Where(block => block.HasValue).Select(block => $"{block.Value.Key} {block.Value.Title}"));
        private TacSimPromptTone Tone => Hud.Prompt.First.Value.Tone;

        [SetUp]
        public void Open()
        {
            TacSimSecondPress.DropWaiting();
            _root = new GameObject("DeskTalk");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            var player = new GameObject("Player", typeof(CharacterController));
            player.transform.SetParent(_root.transform, false);
            _coord.Player = player.AddComponent<ThirdPersonPlayerController>();
            typeof(ThirdPersonPlayerController).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_coord.Player, null);
            _coord.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Station.BuildStation(null, Ceres);
            string shops = string.Join(",", TacSimReference.At("ports", "ceres", "shops").AsArray().Select(shop =>
                $@"{{""id"":""{shop.Str("id")}"",""name"":""{shop.Str("name")}"",""keeper_id"":""{Id(shop.Str("keeper_name"))}"",""keeper_name"":""{shop.Str("keeper_name")}"",
                ""rooms"":[{{""room_id"":""#1"",""room_entry"":""{shop["rooms"][0].AsString()}"",""room_name"":""A room""}}]}}"));
            _coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""balance_minor"":0,""next_after"":null,""listings"":[],""shops"":[{shops}]}}"));
        }

        [TearDown]
        public void Close()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        // ---- The room ----

        private static string Id(string name) => "#9" + name.Length + (int)name[0] + (int)name[name.Length - 1];

        private void Shows(string pack, string room, params string[] people)
        {
            string contents = string.Join(",", people.Select(name => $@"{{""id"":""{Id(name)}"",""name"":{JsonNode.FromString(name).ToJson()}}}"));
            string npcs = string.Join(",", people.Select(name => $"\"{Id(name)}\""));
            _coord.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""#1"",""name"":""{room}"",""contents"":[{contents}],
                ""ambient"":{{""occupants"":{{""npcs"":[{npcs}],""players"":[]}},""atlas"":{{""entry"":""{room}"",""neighborhood_pack"":""{pack}""}}}}}}")));
        }

        private void Marks(string name, string marker)
        {
            Hud.QuestJournal.ApplyMarks("#1", MushProtocol.ParseQuestMarkers(JsonNode.Parse(
                $@"[{{""npc_id"":""{Id(name)}"",""npc_name"":""{name}"",""marker"":""{marker}"",""symbol"":""{(marker == "available" ? "!" : "?")}"",""quest_key"":""{Quest}"",""title"":""A sample""}}]")));
            Station.ApplyQuestMarkers(Hud.QuestJournal.RoomMarkers);
        }

        private void Tracks(string who, string kind, string room, bool isReady = false) => Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
            $@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""{Quest}"",""title"":""A sample"",""giver_id"":""{Id(who)}"",""giver_name"":""{who}"",
                ""turn_in_id"":""{Id(who)}"",""turn_in_name"":""{who}"",""ready_to_finish"":{(isReady ? "true" : "false")},""next_room_entry"":""{room}"",
                ""checkpoints"":[{{""id"":""one"",""title"":""A step"",""room_entry"":""{room}"",""checked"":{(isReady ? "true" : "false")},""live_ready"":false,
                ""objective"":{{""kind"":""{kind}"",""market"":""ceres"",""commodity"":""propellant"",""quantity"":5}}}}]}}]}}")));

        private static WorldInteractable[] Desks(StationWorldController station) =>
            station.GetComponentsInChildren<WorldInteractable>().Where(one => one.kind == InteractableKind.StationServiceDesk).ToArray();

        private WorldInteractable Desk(string title) => Desks(Station).First(desk => desk.promptTitle == title && desk.transform.position.y > 0f && InRoom(desk));
        private bool InRoom(WorldInteractable desk) => Station.TryFindContainingRoomWithHysteresis(desk.customTargetRingWorldPos, null, 0f) == Station.ActiveRoomEntryId;
        private WorldInteractable Person(string name) => Station.GetActiveRoomTargetables().Single(one => one.kind == InteractableKind.NpcActor && one.commandOrKey == name);

        /// <summary>What the physics finds around a body, for the stub finds nothing.</summary>
        private static IEnumerable<WorldInteractable> Near(StationWorldController station, Vector3 eye) => station.GetComponentsInChildren<Collider>().Where(solid =>
        {
            var box = solid.bounds;
            var at = new Vector3(Mathf.Clamp(eye.x, box.min.x, box.max.x), Mathf.Clamp(eye.y, box.min.y, box.max.y), Mathf.Clamp(eye.z, box.min.z, box.max.z));
            return Vector3.Distance(at, eye) <= 4.6f;
        }).Select(solid => solid.GetComponentInParent<WorldInteractable>()).Where(one => one != null).ToList();

        /// <summary>The view of the camera rig from behind the shoulder of a body that faces north or south.</summary>
        private static (Vector3 From, Vector3 Dir) View(Vector3 feet, float north, float pitchDeg = 16f)
        {
            float pitch = pitchDeg * Mathf.Deg2Rad;
            var dir = new Vector3(0f, -Mathf.Sin(pitch), Mathf.Cos(pitch) * north);
            return (feet + new Vector3(0.42f * north, 1.58f, 0f) - dir * 3.6f, dir);
        }

        private static (WorldInteractable Use, WorldInteractable Talk) Pick(StationWorldController station, WorldInteractable desk, Vector3 feet, bool hasSomething,
            float pitchDeg = 16f, WorldInteractable selected = null)
        {
            var eye = ThirdPersonPlayerController.EyeAt(feet);
            var (from, dir) = View(feet, desk.transform.position.z > feet.z ? 1f : -1f, pitchDeg);
            return TacSimDeskTalk.Pick(Near(station, eye), selected, eye, from, dir, aims: true, _ => hasSomething);
        }

        /// <summary>The player stands at the front of a desk, and the client looks for what is there.</summary>
        private void StandsBefore(string desk)
        {
            Player.transform.position = Desk(desk).customTargetRingWorldPos;
            Player.FocusAmong(Near(Station, ThirdPersonPlayerController.EyeAt(Player.transform.position)));
        }

        private string[] Buttons => Hud.GetComponentsInChildren<Button>().Select(button => button.GetComponentInChildren<Text>(true)?.text).ToArray();
        private void Press(string label) => Hud.GetComponentsInChildren<Button>().First(button => button.GetComponentInChildren<Text>(true)?.text == label).onClick.Invoke();

        // ---- Margit and Rosalind ----

        [TestCase(Rosalind, "Ice and fuel", "ice")]
        [TestCase(Margit, "Metals and ore", "metals")]
        public void WithoutAQuestEOpensTheShop_AndFTalksToTheKeeper(string name, string desk, string shop)
        {
            Shows(Ceres, Exchange, Margit, Rosalind);
            StandsBefore(desk);
            Assert.AreEqual($"E {desk} | F Talk to {name}", Prompt);
            Player.PressUse();
            Assert.AreEqual((true, shop), (Hud.IsTradePanelOpen, _coord.TradeState.OpenShop?.Id));
            Hud.TryCloseTopmostModal();
            Player.PressTalk();
            Assert.IsTrue(Hud.IsDetailModalOpen);
            StringAssert.Contains(name, Hud.DetailModalBodySnapshot);
            CollectionAssert.Contains(Buttons, $"Open shop: {desk}");
        }

        [TestCase(Rosalind, "Ice and fuel", "ice", "available", "E Talk to Rosalind Qureshi-Mbeki")]
        [TestCase(Rosalind, "Ice and fuel", "ice", "turn_in", "E Turn in to Rosalind Qureshi-Mbeki")]
        [TestCase(Margit, "Metals and ore", "metals", "available", "E Talk to Margit Søndergaard-Achebe")]
        [TestCase(Margit, "Metals and ore", "metals", "turn_in", "E Turn in to Margit Søndergaard-Achebe")]
        public void WithAQuestEOpensIt_AndItsWindowHasTheShop(string name, string desk, string shop, string marker, string prompt)
        {
            Tracks(name, "market_purchase", Exchange, isReady: true);
            Shows(Ceres, Exchange, Margit, Rosalind);
            StandsBefore(desk);
            Assert.AreEqual(TacSimPromptTone.Plain, Tone);
            Marks(name, marker);
            StandsBefore(desk);
            Assert.AreEqual((prompt, TacSimPromptTone.Quest), (Prompt, Tone));
            Player.PressUse();
            Assert.AreEqual((true, Id(name)), (Hud.QuestJournal.IsQuestDialogOpen, Hud.QuestJournal.DialogNpcId));
            QuestPageRig.Later();
            Press($"Open shop: {desk}");
            Assert.AreEqual((false, shop), (Hud.QuestJournal.IsQuestDialogOpen, _coord.TradeState.OpenShop?.Id));

            // The quest of one is not that of the other.
            StandsBefore(name == Rosalind ? "Metals and ore" : "Ice and fuel");
            Assert.AreEqual(TacSimPromptTone.Plain, Tone);
        }

        [Test]
        public void AQuestThatIsOnlyUnderWayLeavesTheShopOnE()
        {
            Tracks(Rosalind, "market_purchase", Exchange);
            Shows(Ceres, Exchange, Margit, Rosalind);
            Marks(Rosalind, "in_progress");
            StandsBefore("Ice and fuel");
            Assert.AreEqual("E Ice and fuel | F Talk to Rosalind Qureshi-Mbeki", Prompt);
        }

        [TestCase("prospecting_license")]
        [TestCase("rig_aboard")]
        public void TheLicenseAndTheRigOfTheTourAreInRosalindsTalk_SoEOpensIt(string step)
        {
            Tracks(Rosalind, step, Exchange);
            Shows(Ceres, Exchange, Margit, Rosalind);
            StandsBefore("Ice and fuel");
            Assert.AreEqual("E Talk to Rosalind Qureshi-Mbeki", Prompt);
            Player.PressUse();
            CollectionAssert.Contains(Buttons, "Lease a surface rig");
            CollectionAssert.Contains(Buttons, "Open shop: Ice and fuel");
            StandsBefore("Metals and ore");
            StringAssert.StartsWith("E Metals and ore |", Prompt);
        }

        [Test]
        public void ThePersonThatIsTargetedIsTheOneThatETalksTo_AtTheirOwnDesk()
        {
            Shows(Ceres, Exchange, Margit, Rosalind);
            Player.SelectTarget(Person(Margit));
            StandsBefore("Ice and fuel");
            Assert.AreEqual("E Ice and fuel | F Talk to Rosalind Qureshi-Mbeki", Prompt, "the target stays when the player walks on");
            StandsBefore("Metals and ore");
            Assert.AreEqual("E Talk to Margit Søndergaard-Achebe", Prompt);
            Player.PressUse();
            StringAssert.Contains(Margit, Hud.DetailModalBodySnapshot);
            Hud.TryCloseTopmostModal();
            Player.ClearSelectedTarget();
            StandsBefore("Metals and ore");
            StringAssert.StartsWith("E Metals and ore |", Prompt);
        }

        [Test]
        public void ATargetFromTheNextDeskDoesNotKeepThePlayerFromMargit()
        {
            Tracks(Margit, "market_purchase", Exchange, isReady: true);
            Shows(Ceres, Exchange, Margit, Rosalind);
            Player.SelectTarget(Person(Rosalind));
            StandsBefore("Metals and ore");
            Assert.IsTrue(TacSimDeskTalk.IsInReach(Person(Rosalind), ThirdPersonPlayerController.EyeAt(Player.transform.position)), "she is in reach from here");
            Assert.AreEqual("E Metals and ore | F Talk to Margit Søndergaard-Achebe", Prompt);
            Assert.AreEqual(Rosalind, Hud.TargetFrame.Card.Name, "the frame is hers, and the keys are for the desk here");
            CollectionAssert.AreEqual(new[] { "Talk", "Look", "Say" }, Hud.TargetFrame.ActWords);
            Marks(Margit, "turn_in");
            StandsBefore("Metals and ore");
            Player.PressUse();
            Assert.AreEqual(Id(Margit), Hud.QuestJournal.DialogNpcId);
        }

        [Test]
        public void ATargetWithoutADeskGivesWayToAKeeperWhoHasSomethingOrIsLookedAt()
        {
            const string visitor = "A visitor";
            Shows(Ceres, Exchange, Margit, Rosalind, visitor);
            var desk = Desk("Ice and fuel");
            var other = Person(visitor);
            Assert.IsEmpty(other.Desks);
            Vector3 feet = desk.customTargetRingWorldPos + new Vector3(-0.42f, 0f, 0.3f);
            other.transform.position = feet + new Vector3(2f, 0f, 0f);
            Assert.AreSame(other, Pick(Station, desk, feet, false, selected: other).Use);
            Assert.AreSame(Person(Rosalind), Pick(Station, desk, feet, true, selected: other).Use, "she has something");
            Assert.AreSame(Person(Rosalind), Pick(Station, desk, feet, false, pitchDeg: 4f, selected: other).Use, "she is looked at");
        }

        [Test]
        public void TheFrameOfADeskStaysTheSameWhenItsPersonTakesTheKey()
        {
            Tracks(Rosalind, "market_purchase", Exchange, isReady: true);
            Shows(Ceres, Exchange, Margit, Rosalind);
            StandsBefore("Ice and fuel");
            Player.SelectTarget(Desk("Ice and fuel"));
            var frame = Hud.TargetFrame;
            CollectionAssert.AreEqual(new[] { "Use", "Look" }, frame.ActWords);
            Marks(Rosalind, "turn_in");
            StandsBefore("Ice and fuel");
            Assert.AreEqual("E Turn in to Rosalind Qureshi-Mbeki", Prompt);
            Assert.AreEqual("Ice and fuel", frame.Card.Name);
            Assert.IsTrue(frame.Press("Use"));
            Assert.AreEqual("ice", _coord.TradeState.OpenShop?.Id);
        }

        // ---- The desk of the room itself ----

        [Test]
        public void TheDeskOfTheRegistryGoesWithIlse_AndHerWindowOpensIt()
        {
            Tracks(Ilse, "coop_enrolment", Registry, isReady: true);
            Shows(Ceres, Registry, Ilse);
            StandsBefore("Registry & Co-op Desk");
            Assert.AreEqual("E Registry & Co-op Desk | F Talk to Ilse Oduya-Brandt", Prompt);
            Player.PressTalk();
            CollectionAssert.Contains(Buttons, "Open desk: Registry & Co-op Desk");
            Hud.TryCloseTopmostModal();

            Marks(Ilse, "turn_in");
            StandsBefore("Registry & Co-op Desk");
            Assert.AreEqual("E Turn in to Ilse Oduya-Brandt", Prompt);
            Player.PressUse();
            Assert.AreEqual(Id(Ilse), Hud.QuestJournal.DialogNpcId);
            QuestPageRig.Later();
            Press("Open desk: Registry & Co-op Desk");
            Assert.IsFalse(Hud.QuestJournal.IsQuestDialogOpen);
            Assert.IsTrue(Hud.CoopPanel.IsOpen);
            Assert.AreEqual(("First Captain charter", Id(Ilse)), (Hud.CoopPanel.TitleText.text, Hud.CoopPanel.Page.PersonId));
        }

        [Test]
        public void TheOpenDeskOfTheCoopIsNotOpenedAgain()
        {
            Shows(Ceres, Registry, Ilse);
            StandsBefore("Registry & Co-op Desk");
            Player.PressUse();
            Assert.IsTrue(Hud.CoopPanel.IsOpen);
            void Frame() => typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Hud, null);
            Frame();
            Assert.AreEqual("F Talk to Ilse Oduya-Brandt", Prompt);
            var page = Hud.CoopPanel.Page;
            Player.PressUse();
            Assert.AreSame(page, Hud.CoopPanel.Page);
            Hud.TryCloseTopmostModal();
            Frame();
            Assert.AreEqual("E Registry & Co-op Desk | F Talk to Ilse Oduya-Brandt", Prompt);
        }

        [Test]
        public void WithoutAShipIlseStillOffersToEnroll()
        {
            Shows(Ceres, Registry, Ilse);
            StandsBefore("Registry & Co-op Desk");
            Player.PressTalk();
            CollectionAssert.IsSubsetOf(new[] { "Enroll a ship", "Open desk: Registry & Co-op Desk" }, Buttons);
        }

        [Test]
        public void ADeskWithNobodyBehindItIsAsBefore()
        {
            Shows(Ceres, Dockmaster, Ines);
            StandsBefore("Harbourmaster / Sailing-Plan Counter");
            Assert.AreEqual("E Harbourmaster / Sailing-Plan Counter", Prompt);
            Assert.IsNull(Player.TalkPartner);
            StandsBefore("Arms and parts");
            StringAssert.EndsWith("F Talk to Ines Zabala-Quinn", Prompt);
            Shows(Ceres, Dockmaster);
            StandsBefore("Arms and parts");
            Assert.AreEqual("E Arms and parts", Prompt);
        }

        [Test]
        public void WhoeverElseStandsAtADeskWithoutAKeeperGoesWithIt()
        {
            Shows(Ceres, Dockmaster, "A visitor", "Another visitor");
            var served = Desks(Station).Where(InRoom).Select(desk => string.Join("+", desk.People.Select(who => who.promptTitle)));
            CollectionAssert.AreEquivalent(new[] { "Talk to A visitor", "Talk to Another visitor" }, served);
        }

        // ---- Every counter of every station ----

        private static IEnumerable<string> StationsWithDesks() =>
            Directory.GetFiles(Path.Combine(TacSimStationTestGround.ContentDir(), "atlas"), "neighborhood.*.json").Select(Path.GetFileNameWithoutExtension)
                .Where(pack => new[] { "ceres", "stickney", "aitken", "isidis", "ligeia", "voltaire" }.Any(pack.Contains));

        [TestCaseSource(nameof(StationsWithDesks))]
        public void AtEveryMannedCounterThePersonIsReachedFromAllAlongTheFront(string pack)
        {
            Station.BuildStation(null, pack);
            int manned = 0;
            foreach (var room in Station.Pack.Rooms.Values)
            {
                var people = Station.Pack.SeedNpcs.Where(npc => npc.RoomId == room.EntryId && npc.Enabled).Select(npc => npc.Name).ToArray();
                if (people.Length == 0) continue;
                Shows(pack, room.EntryId, people);
                var desks = Desks(Station).Where(InRoom).ToArray();
                if (desks.Length > 0)
                    CollectionAssert.AreEquivalent(people, desks.SelectMany(desk => desk.People).Select(who => who.commandOrKey).Distinct(), room.EntryId);
                foreach (var desk in desks.Where(desk => desk.People.Count > 0))
                {
                    manned++;
                    float half = desk.transform.localScale.x * 0.5f - 0.05f;
                    foreach (float along in new[] { -half, -half * 0.5f, 0f, half * 0.5f, half })
                    {
                        Vector3 feet = desk.customTargetRingWorldPos + new Vector3(along, 0f, 0f);
                        string where = $"{room.EntryId} {desk.promptTitle} at {along}";
                        var (use, talk) = Pick(Station, desk, feet, hasSomething: false);
                        CollectionAssert.Contains(desk.People, talk, where);
                        // Who stands before the counter may be nearer than the desk.
                        bool isBehind = (talk.transform.position.z - desk.transform.position.z) * (feet.z - desk.transform.position.z) < 0f;
                        if (isBehind && use.kind != InteractableKind.RoomDetailPlaque) Assert.AreSame(desk, use, where);
                        (use, talk) = Pick(Station, desk, feet, hasSomething: true);
                        CollectionAssert.Contains(desk.People, use, where);
                        Assert.AreSame(use, talk, where);
                    }
                }
            }
            Assert.Greater(manned, 0);
        }

        [Test]
        public void TheMiddleOfTheViewPicksThePerson_AndOnlyAboveTheCounter()
        {
            Shows(Ceres, Exchange, Margit, Rosalind);
            var desk = Desk("Ice and fuel");
            var her = Person(Rosalind);
            // The view goes over the right shoulder.
            Vector3 feet = desk.customTargetRingWorldPos + new Vector3(-0.42f, 0f, 0.3f);
            Assert.AreSame(her, Pick(Station, desk, feet, false, pitchDeg: 4f).Use);
            Assert.AreSame(desk, Pick(Station, desk, feet, false, pitchDeg: 16f).Use, "the usual view is on the counter");
            Assert.AreSame(desk, Pick(Station, desk, feet, false, pitchDeg: -20f).Use, "over her head");
            Assert.AreSame(desk, Pick(Station, desk, feet + new Vector3(0.9f, 0f, 0f), false, pitchDeg: 4f).Use, "beside her");
        }

        // ---- The walk to them ----

        [Test]
        public void AWalkToAPersonEndsBeforeTheirDesk()
        {
            Vector3 Front(string room, string desk)
            {
                var ring = Desks(Station).First(one => one.promptTitle == desk && Station.TryFindContainingRoomWithHysteresis(one.customTargetRingWorldPos, null, 0f) == room).customTargetRingWorldPos;
                return new Vector3(ring.x, Station.GetWalkGoal(room).y, ring.z);
            }
            Shows(Ceres, "room.c04_concourse");
            Tracks(Rosalind, "market_purchase", Exchange, isReady: true);
            Assert.AreEqual(Front(Exchange, "Ice and fuel"), Station.GetWalkGoal(Exchange));
            Tracks(Margit, "market_purchase", Exchange, isReady: true);
            Assert.AreEqual(Front(Exchange, "Metals and ore"), Station.GetWalkGoal(Exchange));
            Tracks(Rosalind, "rig_aboard", Exchange);
            Assert.AreEqual(Front(Exchange, "Ice and fuel"), Station.GetWalkGoal(Exchange));
            Tracks(Ilse, "coop_enrolment", Registry, isReady: true);
            Assert.AreEqual(Front(Registry, "Registry & Co-op Desk"), Station.GetWalkGoal(Registry));
            Assert.AreEqual(Station.GetRoomSpawnPosition(Exchange), Station.GetWalkGoal(Exchange), "the quest leads to another room");
            Tracks(Margit, "market_purchase", Exchange);
            Assert.AreEqual(Station.GetRoomSpawnPosition(Exchange), Station.GetWalkGoal(Exchange), "it leads to goods");
        }
    }
}
