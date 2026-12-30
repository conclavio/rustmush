using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>A client in a room of Ceres with people in it, for the frame of the target, the prompt and the names over people.</summary>
    internal sealed class PeopleRig : IDisposable
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        public const string Ceres = "neighborhood.ceres_freeport", Exchange = "room.c07_exchange", Registry = "room.c05_registry", Concourse = "room.c04_concourse";
        public const string Rosalind = "Rosalind Qureshi-Mbeki", Margit = "Margit Søndergaard-Achebe", Ilse = "Ilse Oduya-Brandt";
        public const string Mining = "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining";

        private readonly GameObject _root = new GameObject("People");
        public readonly TacSimGameCoordinator Game;
        public readonly List<string> Sent = new List<string>();

        public TacSimHudController Hud => Game.Hud;
        public ThirdPersonPlayerController Player => Game.Player;
        public TacSimTargetFrame Frame => Hud.TargetFrame;
        public StationWorldController Station => Game.StationWorld;

        public PeopleRig()
        {
            ScreenStage.GoneIsNull(true);
            TacSimSecondPress.DropWaiting();
            Game = _root.AddComponent<TacSimGameCoordinator>();
            var player = new GameObject("Player", typeof(CharacterController));
            player.transform.SetParent(_root.transform, false);
            Game.Player = player.AddComponent<ThirdPersonPlayerController>();
            typeof(ThirdPersonPlayerController).GetMethod("Awake", Hidden).Invoke(Game.Player, null);
            Game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Hud.OnCommandSubmitted += Sent.Add;
            Station.BuildStation(null, Ceres);
        }

        public void Dispose()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
            ScreenStage.GoneIsNull(false);
        }

        public static string Id(string name) => "#9" + name.Length + (int)name[0] + (int)name[name.Length - 1];

        /// <summary>The server shows the room. A name that begins with "Pilot" is another player's.</summary>
        public void Shows(string room, params string[] people)
        {
            string List(IEnumerable<string> of, Func<string, string> row) => string.Join(",", of.Select(row));
            bool IsPilot(string name) => name.StartsWith("Pilot", StringComparison.Ordinal);
            Game.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""#1"",""name"":""{room}"",
                ""contents"":[{List(people, name => $@"{{""id"":""{Id(name)}"",""name"":{JsonNode.FromString(name).ToJson()}}}")}],
                ""ambient"":{{""occupants"":{{""npcs"":[{List(people.Where(name => !IsPilot(name)), name => $"\"{Id(name)}\"")}],""players"":[{List(people.Where(IsPilot), name => $"\"{Id(name)}\"")}]}},
                ""atlas"":{{""entry"":""{room}"",""neighborhood_pack"":""{Ceres}""}}}}}}")));
        }

        public static string Mark(string name, string kind, string title = "A sample", string quest = "a/sample", int count = 1) =>
            $@"{{""npc_id"":""{Id(name)}"",""npc_name"":""{name}"",""marker"":""{kind}"",""title"":""{title}"",""quest_key"":""{quest}"",""count"":{count},""command"":""+about {Id(name)}""}}";

        public void Marks(params string[] marks)
        {
            Hud.QuestJournal.ApplyMarks("#1", MushProtocol.ParseQuestMarkers(JsonNode.Parse($"[{string.Join(",", marks)}]")));
            Station.ApplyQuestMarkers(Hud.QuestJournal.RoomMarkers);
        }

        /// <summary>The ore of the tour is mined, the rig is out, and so much of the ore is aboard.</summary>
        public void MinedWithTheRigOut(string who, int aboard)
        {
            Game.TradeState.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""balance_minor"":0,""next_after"":null,""listings"":[],
                ""ship"":{{""hull_id"":""#99"",""hull_name"":""Salt Moth"",""docked"":true,""port"":""ceres"",""stowage"":{{""cargo_kg"":{aboard * 1000},""cargo_limit_kg"":100000,""tank_kg"":12000,""tank_limit_kg"":80000,
                ""stores_days"":10,""stores_limit_days"":120,""items"":[{(aboard > 0 ? $@"{{""good"":""tacsim:carbon_ore"",""label"":""carbon ore"",""qty"":{aboard}}}" : string.Empty)}]}}}}}}"));
            Hud.QuestJournal.ObserveRoomRigs(new[] { (1, "out") });
            string Step(string id, string title, string done) => $@"{{""id"":""{id}"",""title"":""{title}"",""instructions"":"""",""room_entry"":""{Exchange}"",""checked"":{done},""live_ready"":false}}";
            Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""{Mining}"",""title"":""Scan, Sound, and Mine a Landing Site"",
                ""giver_id"":""{Id(who)}"",""giver_name"":""{who}"",""turn_in_id"":""{Id(who)}"",""turn_in_name"":""{who}"",""next_room_entry"":""{Exchange}"",""checkpoints"":[
                {Step("scan_landing_site", "Complete a surface scan", "true")},{Step("sound_ore_pocket", "Sound an ore pocket", "true")},{Step("mine_carbon_ore", "Mine 1 tonne of carbon ore", "true")}]}}]}}")));
        }

        public WorldInteractable Person(string name) => Station.GetActiveRoomTargetables().Single(one => one.kind == InteractableKind.NpcActor && TacSimNearby.NameOf(one) == name);

        public WorldInteractable Desk(string title) => Station.GetComponentsInChildren<WorldInteractable>().First(one =>
            one.kind == InteractableKind.StationServiceDesk && one.promptTitle == title &&
            Station.TryFindContainingRoomWithHysteresis(one.customTargetRingWorldPos, null, 0f) == Station.ActiveRoomEntryId);

        /// <summary>The player stands so far from it, and the client looks again at who is here.</summary>
        public void StandsFrom(WorldInteractable one, float metres)
        {
            Player.transform.position = one.transform.position + new Vector3(0f, 0f, -metres);
            Tick();
        }

        public void Picks(WorldInteractable one, float metres = 2f)
        {
            Player.transform.position = one.transform.position + new Vector3(0f, 0f, -metres);
            Player.SelectTarget(one);
            Tick();
        }

        /// <summary>The client looks at who is here, as it does several times in a second.</summary>
        public void Tick(TacSimActiveStage? stage = null) => Game.SyncMmorpgHudFramesForTests(stage);

        /// <summary>The part of a frame that the engine calls, and the tests do not have.</summary>
        public void Draw() => typeof(TacSimHudController).GetMethod("FollowPeople", Hidden).Invoke(Hud, null);

        /// <summary>The words of the keys: `E Ice and fuel / Open shop | F Talk to Rosalind Qureshi-Mbeki / 2.2 m`.</summary>
        public string Prompt => string.Join(" | ", new[] { Hud.Prompt.First, Hud.Prompt.Second }.Where(block => block.HasValue)
            .Select(block => $"{block.Value.Key} {block.Value.Title} / {TacSimNearby.Joined(block.Value.Line, block.Value.End)}".Trim()));
    }
}
