using System;
using System.Linq;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Core
{
    /// <summary>What the log needs from the game: the room with its ways out, and where a press on one of them leads.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private void LogRoom(MushRoomView view, string markup)
        {
            Hud.ExitPressed = GoThrough;
            var exits = view.Exits.Where(exit => !string.IsNullOrWhiteSpace(exit.Name)).ToList();
            Hud.AppendLogLine(TacSimLogLine.OfRoom(view.Name, view.Desc, markup, _ws?.FrameSentMs ?? 0, exits));
        }

        /// <summary>
        /// The player pressed an exit of the room. The figure walks there, as it does from the map. Where the client has no plan of the
        /// place, the exit goes to the server by one of its names.
        /// </summary>
        internal void GoThrough(MushExitRef exit)
        {
            string room = RoomBehind(exit);
            string command = room != null ? $"{WalkToCommand} {room}" : TacSimContentLoader.FormatSafeExitCommand(TacSimExitWords.Typed(exit));
            if (command != null) ExecutePlayerCommand(command);
        }

        /// <summary>The room or the compartment behind the exit, by the plan of this place, or null when it has no such exit.</summary>
        private string RoomBehind(MushExitRef exit)
        {
            string here = ServerRoom;
            if (string.IsNullOrEmpty(here)) return null;
            var ways = _isAboardShip
                ? ShipInterior?.Template?.Exits.Where(one => !one.IsStaticAction).Select(one => (one.From, one.To, one.ForwardLabel, one.ReverseLabel, one.ForwardCommand, one.ReverseCommand))
                : StationWorld?.Pack?.Exits.Select(one => (From: one.FromRoom, To: one.ToRoom, one.ForwardLabel, one.ReverseLabel, one.ForwardCommand, one.ReverseCommand));
            var leaving = (ways ?? Enumerable.Empty<(string From, string To, string ForwardLabel, string ReverseLabel, string ForwardCommand, string ReverseCommand)>())
                .Where(one => one.From == here || one.To == here)
                .Select(one => one.From == here ? (to: one.To, label: one.ForwardLabel, typed: one.ForwardCommand) : (to: one.From, label: one.ReverseLabel, typed: one.ReverseCommand)).ToList();
            string byName = leaving.Find(one => TacSimExitWords.IsNamed(exit, one.label)).to;
            // An exit can have been given another name since. What a player types for it stays more often.
            return byName ?? leaving.Find(one => !string.IsNullOrEmpty(one.typed) && exit.Aliases.Contains(one.typed, StringComparer.OrdinalIgnoreCase)).to;
        }
    }
}
