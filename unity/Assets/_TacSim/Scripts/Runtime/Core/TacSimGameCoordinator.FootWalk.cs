using System;
using System.Collections.Generic;
using TacSim.Character;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>
    /// WALK: the character walks the plotted route. This only pushes the body. <see cref="Sync3DPositionWithServer"/> sends
    /// the exits, as it does when the player walks.
    /// </summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>The order of every button that walks to a room: this, a space, and the id of the room or compartment.</summary>
        internal const string WalkToCommand = "ui:walk_to";

        private readonly TacSimFootWalk _footWalk = new TacSimFootWalk();
        private bool _footWalkAboard;
        /// <summary>A window was open when WALK was pressed. The walk waits until it is closed.</summary>
        private bool _footWalkWaitsForWindow;
        /// <summary>Whom or what the character walks to, and the room that it is in. Null on a walk to a room.</summary>
        private WorldInteractable _footWalkTo;
        private string _footWalkToRoom;

        /// <summary>The room or compartment that the body stands in. The one it leaves counts until it is well past the door.</summary>
        private string BodyRoom() => _isAboardShip
            ? ShipInterior.TryFindContainingCompartment(Player.transform.position, ShipInterior.ActiveCompartmentId, hysteresisM: 0.55f)
            : StationWorld.TryFindContainingRoomWithHysteresis(Player.transform.position, StationWorld.ActiveRoomEntryId);

        /// <summary>
        /// The room where the body stands with both feet, from the door on, or null while nobody knows it. The body is ahead of the server
        /// there, whose room is still the last one.
        /// </summary>
        private string RoomUnderTheBody() => Player == null || string.IsNullOrEmpty(ServerRoom) ? null
            : _isAboardShip ? ShipInterior.TryFindContainingCompartment(Player.transform.position, ShipInterior.ActiveCompartmentId, 0f)
            : StationWorld.FindContainingRoomEntry(Player.transform.position);

        private List<FootLeg> FootRoute(string from, string to) =>
            _isAboardShip ? ShipInterior.FootRoute(from, to) : StationWorld.FootRoute(from, to);

        private void WalkTo(string room)
        {
            bool isQuest = $"{WalkToCommand} {room}" == Hud?.QuestJournal?.TrackerRouteCommand;
            if (_isAboardShip) PlotShipWayfinderRoute(room, autoWalk: true, isQuestObjective: isQuest);
            else PlotStationWayfinderRoute(room, autoWalk: true, isQuestObjective: isQuest);
        }

        /// <summary>
        /// The next step of the quest, on its buttons. An act of the server stays that act. Through a door the character walks,
        /// and all the way: the buttons then name the room where the walk ends, and count the rooms up to it.
        /// </summary>
        private void ShowQuestRoute(string name, string command, int rooms, string from, string goal)
        {
            if (command.StartsWith("goto ", StringComparison.Ordinal) && !string.IsNullOrEmpty(goal))
            {
                name = RoomName(goal);
                command = $"{WalkToCommand} {goal}";
                rooms = (_isAboardShip ? ShipInterior.FindExitPath(from, goal) : StationWorld.FindExitPath(from, goal)).Count;
            }
            Hud.SetQuestExitBreadcrumb(name, command, rooms);
            Hud.QuestJournal?.SetTrackerRouteBreadcrumb(name, command, rooms);
        }

        /// <summary>How far a room of a quest is from the player, by its entry.</summary>
        private TacSimWay WayToRoom(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return TacSimWay.Unknown;
            string here = ServerRoom;
            if (entry == here) return TacSimWay.Here;
            bool isKnown = _isAboardShip
                ? ShipInterior != null && ShipInterior.Template != null && ShipInterior.Template.Compartments.ContainsKey(entry)
                : StationWorld != null && StationWorld.Pack != null && StationWorld.Pack.Rooms.ContainsKey(entry);
            if (isKnown)
            {
                int rooms = string.IsNullOrEmpty(here) ? 0 : (_isAboardShip ? ShipInterior.FindExitPath(here, entry) : StationWorld.FindExitPath(here, entry)).Count;
                return rooms > 0 ? TacSimWay.Away(rooms) : TacSimWay.Unknown;
            }
            // Aboard, a room of the port where the ship lies is behind the airlock, and no walk leads there.
            string port = TacSimQuestJournal.InferStationPortFromRoomEntry(entry);
            string docked = !_isAboardShip ? TacSimQuestJournal.InferStationPortFromRoomEntry(here) : _hullIsDocked ? NormalizeCorridorPortSlug(TradeState?.AboardDockedPortHint) : null;
            return port == null || string.Equals(port, docked, StringComparison.OrdinalIgnoreCase) ? TacSimWay.Unknown : TacSimWay.At(TacSimQuestJournal.FormatPortDisplayName(port));
        }

        /// <summary>Walks to the end of the trail. False when that cannot be now.</summary>
        private bool StartFootWalk()
        {
            StopFootWalk();
            if (Player == null || Wayfinder == null || Wayfinder.Scope != (_isAboardShip ? WayfinderScope.Ship : WayfinderScope.Station)) return false;
            if (!CanSetOutOnFoot()) return false;
            string goal = Wayfinder.TargetId;
            return SetOutOnFoot(goal, _isAboardShip ? ShipInterior.GetCompartmentSpawnWorldPos(goal) : StationWorld.GetWalkGoal(goal));
        }

        /// <summary>
        /// Walks to somebody or to a thing, and stops as soon as it is in reach. It opens nothing. False when that cannot be now.
        /// </summary>
        private bool WalkToTarget(WorldInteractable wi)
        {
            StopFootWalk();
            if (Player == null || wi == null || !wi.isActiveAndEnabled || !CanSetOutOnFoot()) return false;
            Vector3 at = TacSimDeskTalk.PlaceBefore(wi, Player.transform.position);
            // Who can be picked is in the room of the player. A desk can also be seen through a door.
            string room = wi.kind == InteractableKind.NpcActor ? ServerRoom
                : _isAboardShip ? ShipInterior.TryFindContainingCompartment(at, ServerRoom, 0f)
                : StationWorld.TryFindContainingRoomWithHysteresis(at, ServerRoom, 0f);
            if (!SetOutOnFoot(room, at))
            {
                SayNoWayOnFoot(room);
                return false;
            }
            _footWalkTo = wi;
            _footWalkToRoom = room;
            return true;
        }

        /// <summary>Whether the character can walk now. One who sits at the helm stands up.</summary>
        private bool CanSetOutOnFoot()
        {
            if ((_ws == null || !_ws.IsConnected) && !_simulateConnectedForTests)
            {
                LogDisconnectedCommandNotice();
                return false;
            }
            if (_awaitingInitialRoomSync || string.IsNullOrEmpty(ServerRoom) || Player.PhysicsSuspended || SpaceStage.IsDockingActive) return false;
            if (Player.IsSeatedAtHelm)
            {
                StandFromHelm();
            }
            else if (CameraRig != null && CameraRig.Mode != CameraRigMode.ThirdPersonWalk)
            {
                CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                _stageDirector?.ApplySoundscapeForCamera(CameraRigMode.ThirdPersonWalk, _isAboardShip);
            }

            return true;
        }

        private bool SetOutOnFoot(string goal, Vector3 place)
        {
            string body = BodyRoom();
            var legs = FootRoute(body, goal);
            if (legs.Count == 0 && body != goal) return false;
            var behind = FootRoute(ServerRoom, body);
            _footWalk.Start(legs, goal, place,
                behind.Count > 0 ? behind[behind.Count - 1] : (FootLeg?)null, Time.time);
            _footWalkAboard = _isAboardShip;
            _footWalkWaitsForWindow = Hud != null && Hud.HoldsControls;
            return true;
        }

        private string ServerRoom => _isAboardShip ? _serverShipCompartment : _serverStationRoomEntry;

        private void StepFootWalk()
        {
            if (Hud?.OpsDirectory != null) Hud.OpsDirectory.IsWalking = _footWalk.Active;
            if (!_footWalk.Active) return;
            bool windowOpen = Hud != null && Hud.HoldsControls;
            _footWalkWaitsForWindow &= windowOpen;
            if (((_ws == null || !_ws.IsConnected) && !_simulateConnectedForTests) ||
                Player.PhysicsSuspended || Player.IsSeatedAtHelm || SpaceStage.IsDockingActive ||
                _isAboardShip != _footWalkAboard || (windowOpen && !_footWalkWaitsForWindow))
            {
                StopFootWalk();
                return;
            }
            // Whoever left the room is not walked to, and before somebody who is in reach the character stands still.
            if (_footWalkToRoom != null && (_footWalkTo == null || !_footWalkTo.isActiveAndEnabled ||
                BodyRoom() == _footWalkToRoom && ServerRoom == _footWalkToRoom && IsInReach(_footWalkTo)))
            {
                StopFootWalk();
                return;
            }

            Vector3 dir = Vector3.zero;
            bool run = false;
            if (!_footWalkWaitsForWindow)
            {
                FootLeg? send;
                FootWalkEnd? end;
                (dir, run, send, end) = _footWalk.Step(Player.transform.position, BodyRoom(), ServerRoom, Time.time,
                    _isAboardShip ? ShipInterior.FootPathIn : (Func<string, Vector3, Vector3, List<Vector2>>)StationWorld.FootPathIn);
                if (end.HasValue)
                {
                    EndFootWalk(end.Value);
                    return;
                }
                // Not through the walker of rooms: there the view is an answer to a step of the body, and the body would stay where it is.
                if (send.HasValue)
                    DispatchNavHop(new QueuedNavHop(_isAboardShip ? NavWalkerScope.Ship : NavWalkerScope.Station, send.Value.From, send.Value.To, send.Value.Command), 0.35f);
            }
            Player.AutoWalkDir = dir;
            Player.AutoWalkRuns = run;
            if (CameraRig != null) CameraRig.WalksByItself = true;
        }

        private void EndFootWalk(FootWalkEnd end)
        {
            // The walk to a target begins with another button, and its trail is not that of WALK.
            string button = _footWalkToRoom != null ? "Walk closer" : "WALK";
            StopFootWalk();
            if (end == FootWalkEnd.Stuck)
                Hud?.AppendLogLine(TacSimLogLine.OnTheWay($"Something is in the way. Walk around it, or press {button} again."));
            if (end != FootWalkEnd.Refused) return;
            if (_footWalk.StepBackTo.HasValue)
            {
                _navWalker.Cancel();
                Player.TeleportTo(_footWalk.StepBackTo.Value, Player.CurrentYawDeg);
            }
            Hud?.AppendLogLine(TacSimLogLine.OnTheWay($"The way to <b>{MushProtocol.EscapeUnityRichText(RoomName(_footWalk.ShutRoom))}</b> is shut to you."));
        }

        /// <summary>The character stands still. The trail stays, and the way ashore that waited for the walk is forgotten.</summary>
        private void StopFootWalk()
        {
            _footWalk.Stop();
            _footWalkTo = null;
            _footWalkToRoom = null;
            _pendingLeaveShipAtAirlock = false;
            if (Player != null)
            {
                Player.AutoWalkDir = null;
                Player.AutoWalkRuns = false;
            }
            if (CameraRig != null) CameraRig.WalksByItself = false;
        }

        private string RoomName(string room)
        {
            string name = _isAboardShip
                ? (ShipInterior.Template != null && ShipInterior.Template.Compartments.TryGetValue(room, out var comp) ? comp.Name : null)
                : (StationWorld.Pack != null && StationWorld.Pack.Rooms.TryGetValue(room, out var def) ? def.Name : null);
            return string.IsNullOrEmpty(name) ? room : name;
        }

        private void SayNoWayOnFoot(string room) =>
            Hud?.AppendLogLine(TacSimLogLine.OnTheWay($"There is no way on foot to <b>{MushProtocol.EscapeUnityRichText(RoomName(room))}</b>."));
    }
}
