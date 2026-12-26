using System;
using System.Collections.Generic;
using TacSim.Character;
using TacSim.Net;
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

        /// <summary>The room or compartment that the body stands in. The one it leaves counts until it is well past the door.</summary>
        private string BodyRoom() => _isAboardShip
            ? ShipInterior.TryFindContainingCompartment(Player.transform.position, ShipInterior.ActiveCompartmentId, hysteresisM: 0.55f)
            : StationWorld.TryFindContainingRoomWithHysteresis(Player.transform.position, StationWorld.ActiveRoomEntryId);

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

        /// <summary>Walks to the end of the trail. False when that cannot be now.</summary>
        private bool StartFootWalk()
        {
            StopFootWalk();
            if (Player == null || Wayfinder == null || Wayfinder.Scope != (_isAboardShip ? WayfinderScope.Ship : WayfinderScope.Station)) return false;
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

            string goal = Wayfinder.TargetId;
            string body = BodyRoom();
            var legs = FootRoute(body, goal);
            if (legs.Count == 0 && body != goal) return false;
            var behind = FootRoute(ServerRoom, body);
            _footWalk.Start(legs, goal, _isAboardShip ? ShipInterior.GetCompartmentSpawnWorldPos(goal) : StationWorld.GetRoomSpawnPosition(goal),
                behind.Count > 0 ? behind[behind.Count - 1] : (FootLeg?)null, Time.time);
            _footWalkAboard = _isAboardShip;
            _footWalkWaitsForWindow = Hud != null && Hud.IsModalOpen;
            return true;
        }

        private string ServerRoom => _isAboardShip ? _serverShipCompartment : _serverStationRoomEntry;

        private void StepFootWalk()
        {
            if (Hud?.OpsDirectory != null) Hud.OpsDirectory.IsWalking = _footWalk.Active;
            if (!_footWalk.Active) return;
            bool windowOpen = Hud != null && Hud.IsModalOpen;
            _footWalkWaitsForWindow &= windowOpen;
            if (((_ws == null || !_ws.IsConnected) && !_simulateConnectedForTests) ||
                Player.PhysicsSuspended || Player.IsSeatedAtHelm || SpaceStage.IsDockingActive ||
                _isAboardShip != _footWalkAboard || (windowOpen && !_footWalkWaitsForWindow))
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
            StopFootWalk();
            if (end == FootWalkEnd.Stuck)
                Hud?.AppendLogLine("<color=#FFAA55>[WALK]</color> Something is in the way. Walk around it, or press WALK again.");
            if (end != FootWalkEnd.Refused) return;
            if (_footWalk.StepBackTo.HasValue)
            {
                _navWalker.Cancel();
                Player.TeleportTo(_footWalk.StepBackTo.Value, Player.CurrentYawDeg);
            }
            Hud?.AppendLogLine($"<color=#FFAA55>[WALK]</color> The way to <b>{MushProtocol.EscapeUnityRichText(RoomName(_footWalk.ShutRoom))}</b> is shut to you.");
        }

        /// <summary>The character stands still. The trail stays, and the way ashore that waited for the walk is forgotten.</summary>
        private void StopFootWalk()
        {
            _footWalk.Stop();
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
            Hud?.AppendLogLine($"<color=#FFAA55>[WAYFINDER]</color> There is no way on foot to <b>{MushProtocol.EscapeUnityRichText(RoomName(room))}</b>.");
    }
}
