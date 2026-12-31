using System;
using System.Collections.Generic;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>Who serves at which desk of a station, and where the player stands before it.</summary>
    public sealed partial class StationWorldController
    {
        /// <summary>Every desk with its room, and its shop or null for the desk of the room itself.</summary>
        private readonly List<(string Room, string Shop, WorldInteractable Desk)> _desks = new List<(string Room, string Shop, WorldInteractable Desk)>();

        /// <summary>The person whom the quest leads to in a room, by name, or null.</summary>
        internal Func<string, string> PersonToSeeIn;

        /// <summary>
        /// A shop belongs to its keeper. The desk of the room itself belongs to who has their place in the room and keeps no shop there.
        /// </summary>
        private bool ServesAt(string room, string shop, string name)
        {
            if (shop != null) return TacSimShops.KeeperOf(room, shop) == name;
            return Pack.FindSeedNpcByName(name)?.RoomId == room && TacSimShops.CounterOf(room, name) == null;
        }

        /// <summary>
        /// Gives each desk the people who serve there. Somebody else who stands at a desk goes with it when nobody serves there.
        /// Whoever is in a next room serves nobody yet.
        /// </summary>
        private void LinkPeopleToDesks()
        {
            foreach (var (_, _, desk) in _desks) if (desk != null) desk.People.Clear();
            var here = new List<(WorldInteractable Who, string Id)>();
            foreach (var pair in _spawnedActors)
            {
                var who = pair.Value != null ? pair.Value.GetComponent<WorldInteractable>() : null;
                if (who == null) continue;
                who.Desks.Clear();
                if (who.enabled && !who.isRemotePlayer) here.Add((who, pair.Key));
            }
            void Link(WorldInteractable who, WorldInteractable desk)
            {
                who.Desks.Add(desk);
                desk.People.Add(who);
            }
            foreach (var (room, shop, desk) in _desks)
                foreach (var (who, id) in here)
                    if (desk != null && _actorRooms[id] == room && ServesAt(room, shop, _actorDisplayNames[id])) Link(who, desk);
            foreach (var (room, _, desk) in _desks)
            {
                if (desk == null || desk.People.Count > 0) continue;
                foreach (var (who, id) in here)
                {
                    Vector3 off = _actorTargetPositions[id] - desk.transform.position;
                    if (who.Desks.Count == 0 && _actorRooms[id] == room && Mathf.Abs(off.x) <= desk.transform.lossyScale.x * 0.5f &&
                        Mathf.Abs(off.z) <= desk.transform.lossyScale.z * 0.5f + 1f)
                        Link(who, desk);
                }
            }
        }

        /// <summary>
        /// The desks where somebody serves. Empty for one who is not here, and for one who only stands at a desk that nobody serves.
        /// </summary>
        internal List<WorldInteractable> DesksOf(string npcId)
        {
            if (string.IsNullOrEmpty(npcId) || !_spawnedActors.TryGetValue(npcId, out var actor) || actor == null) return new List<WorldInteractable>();
            string name = _actorDisplayNames[npcId];
            return actor.GetComponent<WorldInteractable>().Desks.FindAll(desk => desk != null && desk.isActiveAndEnabled &&
                _desks.Exists(one => one.Desk == desk && ServesAt(one.Room, one.Shop, name)));
        }

        /// <summary>Whether the ◆ of the quest is over this desk.</summary>
        internal bool IsQuestDesk(WorldInteractable desk)
        {
            if (_questDeskMark == null) return false;
            var here = _desks.FindAll(one => one.Room == _questDeskRoom);
            int at = here.FindIndex(one => one.Desk == desk);
            if (at < 0 || here.Count == 1) return at == 0;
            string shop = _questDeskGood.Length > 0 ? TacSimShops.CounterFor(_questDeskRoom, _questDeskGood) : null;
            return here[at].Shop == shop && (shop != null || _questDeskGood.Length == 0);
        }

        /// <summary>Where a walk to a room ends: before the desk of the person whom the quest leads to there, and else where one comes in.</summary>
        internal Vector3 GetWalkGoal(string room)
        {
            Vector3 middle = GetRoomSpawnPosition(room);
            string name = PersonToSeeIn?.Invoke(room);
            if (string.IsNullOrEmpty(name)) return middle;
            var desk = _desks.Find(one => one.Room == room && one.Desk != null && ServesAt(room, one.Shop, name)).Desk;
            if (desk == null || !desk.hasCustomTargetRingWorldPos) return middle;
            Vector3 front = desk.customTargetRingWorldPos;
            return new Vector3(front.x, middle.y, front.z);
        }
    }
}
