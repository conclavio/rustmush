using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>The players in the room, for a box that asks for whom something is.</summary>
    public sealed partial class TacSimHudController
    {
        private MushRoomView _roomHere;

        /// <summary>
        /// Who is in the room with the player now, in the order of its last view. The player is not among them, and neither is anybody of the station. Who
        /// comes and goes is written into that same view, so this is read anew each time.
        /// </summary>
        internal IReadOnlyList<(string Id, string Name)> PeopleHere => _roomHere == null ? Array.Empty<(string Id, string Name)>()
            : _roomHere.Contents.Where(one => one != null && !string.IsNullOrEmpty(one.Id) && one.Id != OwnId && _roomHere.PlayerIds.Contains(one.Id)).Select(one => (one.Id, one.Name ?? string.Empty)).ToArray();
        /// <summary>The id of the player's character, such as `#895`, or null without one.</summary>
        internal string OwnId => _boundWs?.ActiveCharacter?.Id;
    }
}
