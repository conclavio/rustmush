#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The pictures of the people, the target and the keys E and F.</summary>
    internal static partial class ScreenPictures
    {
        private const string Nadia = "Nadia Okafor-Sato", Sana = "Sana Okonkwo", Rosalind = "Rosalind Qureshi-Mbeki", Ilse = "Ilse Oduya-Brandt";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PeoplePictures() => new[]
        {
            // The longest line that the server has said of a person.
            new ScreenPicture
            {
                Id = "main-target-crew", At = "StationWalk", Words = "Crew terms", Before = Beside("#804", Sana), Go = Ways(StandBefore(Sana, 2.3f, picks: true)),
            },
            new ScreenPicture { Id = "main-target-far", At = "StationWalk", Words = "11.0 m · walk closer", Go = Ways(StandBefore(Nadia, 11f, picks: true)) },
            new ScreenPicture
            {
                Id = "main-target-blocked", Room = "underWay", At = "ShipInteriorWalk", Words = "The ship is under way. The airlock is sealed.",
                Before = InTheAirlock, Go = Ways(PickTheAirlock),
            },
            new ScreenPicture
            {
                Id = "main-prompt-two-keys", At = "StationWalk", Words = $"Talk to {Rosalind}", Before = Beside("#326", Rosalind),
                Go = Ways(stage =>
                {
                    var desk = Someone(stage, Rosalind).Desks.First();
                    Stand(stage, desk.customTargetRingWorldPos, desk.transform.position, desk);
                }),
            },
            new ScreenPicture
            {
                Id = "main-prompt-turn-in", At = "StationWalk", Words = $"Turn in to {Ilse}\nDeliver Your Mined Ore to Market",
                Before = stage => { Beside("#318", Ilse)(stage); HasOreToTurnIn(stage); }, Go = Ways(StandBefore(Ilse, 2f, picks: false)),
            },
        };

        /// <summary>One more person stands in the Exchange Hall.</summary>
        private static Action<ScreenStage> Beside(string id, string name) => stage =>
        {
            var room = stage.Parts["rooms"]["exchange"];
            room["contents"].AsArray().Add(JsonNode.Parse($@"{{""id"":""{id}"",""name"":""{name}"",""kind"":""npc""}}"));
            room["ambient"]["occupants"]["npcs"].AsArray().Add(JsonNode.FromString(id));
        };

        /// <summary>The ore of the tour is sold, and the person in the hall takes the quest in.</summary>
        private static void HasOreToTurnIn(ScreenStage stage)
        {
            const string quest = @"""tacsim.quests.guided_onboarding/quest.guide_07_deliver_ore""", title = @"""Deliver Your Mined Ore to Market""";
            stage.Server.Frames["tacsim.marks"]["marks"].AsArray().Add(JsonNode.Parse(
                $@"{{""category"":""guided"",""command"":""+quest/finish #318"",""count"":1,""marker"":""turn_in"",""npc_id"":""#318"",""npc_name"":""{Ilse}"",""quest_key"":{quest},""title"":{title}}}"));
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":{quest},""title"":{title},""category"":""guided"",
                ""giver_id"":""#326"",""giver_name"":""{Rosalind}"",""turn_in_id"":""#318"",""turn_in_name"":""{Ilse}"",""can_finish_now"":true,""ready_to_finish"":true,""finish_cmd"":""+quest/finish #318"",
                ""next_step"":""Turn in to {Ilse}"",""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[{{""id"":""sell"",""title"":""Sell at least 1 tonne of carbon ore at the Ceres Exchange"",""checked"":true}}]}}]}}");
        }

        private static WorldInteractable Someone(ScreenStage stage, string name) =>
            stage.Game.StationWorld.GetActiveRoomTargetables().Single(one => one.kind == InteractableKind.NpcActor && TacSimNearby.NameOf(one) == name);

        /// <summary>The player stands so far from somebody that nothing is between them, and looks at them.</summary>
        private static Action<ScreenStage> StandBefore(string name, float metres, bool picks) => stage =>
        {
            var station = stage.Game.StationWorld;
            var who = Someone(stage, name);
            var room = station.Pack.Rooms[station.ActiveRoomEntryId];
            float floor = station.Pack.GetFloorElevationY(room.FloorIndex);
            Vector3 low = station.AtlasToUnity(room.MinX + 1f, floor, room.MinY + 1f), high = station.AtlasToUnity(room.MaxX - 1f, floor, room.MaxY - 1f);
            for (int turn = 0; turn < 16; turn++)
            {
                // From the south first, which is before the counter.
                float angle = Mathf.PI * (1f + turn / 8f);
                Vector3 at = who.transform.position + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * metres;
                if (at.x < low.x || at.x > high.x || at.z < low.z || at.z > high.z) continue;
                if (station.FootPathIn(room.EntryId, at, who.transform.position + (at - who.transform.position).normalized)?.Count != 1) continue;
                Stand(stage, at, who.transform.position, who);
                if (picks) stage.Game.Player.SelectTarget(who);
                return;
            }
            throw new InvalidOperationException($"there is no free place {metres} m from {name}");
        };

        /// <summary>The engine finds by itself what is at hand. CI's stand-in has no physics, so it is told.</summary>
        private static void Stand(ScreenStage stage, Vector3 at, Vector3 lookAt, WorldInteractable near)
        {
            float yaw = Mathf.Atan2(lookAt.x - at.x, lookAt.z - at.z) * Mathf.Rad2Deg;
            stage.Game.Player.TeleportTo(at, yaw);
            stage.Game.CameraRig.SnapBehindTarget(yaw);
            stage.Game.Player.FocusAmong(new[] { near });
        }

        private static void InTheAirlock(ScreenStage stage)
        {
            OnTheFirstLeg(stage);
            var room = stage.Parts["rooms"]["underWay"];
            room["name"] = JsonNode.FromString("Salt Moth — Airlock");
            room["ambient"]["tacsim"]["room"] = JsonNode.FromString("airlock");
        }

        private static void PickTheAirlock(ScreenStage stage)
        {
            var ship = stage.Game.ShipInterior;
            var door = ship.GetComponentsInChildren<WorldInteractable>().First(one => one.kind == InteractableKind.AirlockDisembark);
            var middle = ship.GetCompartmentSpawnWorldPos("airlock");
            Vector3 way = middle - door.transform.position;
            way.y = 0f;
            Stand(stage, new Vector3(door.transform.position.x, middle.y, door.transform.position.z) + way.normalized * 1.8f, door.transform.position, door);
            stage.Game.Player.SelectTarget(door);
        }
    }
}
#endif
