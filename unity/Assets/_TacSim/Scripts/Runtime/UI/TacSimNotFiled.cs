using System.Collections.Generic;
using System.Linq;

namespace TacSim.UI
{
    /// <summary>
    /// The orders under "To file" of all ships of this character, which are lost when the client closes or another character plays. The menu on Esc and
    /// the update of the client say so before the player goes.
    /// </summary>
    internal readonly struct TacSimNotFiled
    {
        internal readonly int Count;
        /// <summary>How many of them are for the ship that the player commands. Only those can be shown.</summary>
        internal readonly int Here;
        private readonly string _whose;

        /// <param name="others">The name of each other ship that has some, or null for one that nobody has named, and how many.</param>
        internal TacSimNotFiled(int here, IReadOnlyList<(string Ship, int Count)> others)
        {
            int away = others.Sum(ship => ship.Count);
            (Here, Count) = (here, here + away);
            string ship = others.Count == 1 ? string.IsNullOrEmpty(others[0].Ship) ? "another ship" : $"the {others[0].Ship}" : "other ships";
            _whose = away == 0 ? string.Empty : here == 0 ? $", for {ship}" : $", {away} of them for {ship}";
        }

        /// <summary>`3 orders are not filed, 2 of them for the Starling`, or nothing without one.</summary>
        internal string Line => Count == 0 ? string.Empty : $"{(Count == 1 ? "1 order is" : $"{Count} orders are")} not filed{_whose}";

        /// <summary>What becomes of them when the player goes now: `3 orders are not filed and will be lost.`, or nothing.</summary>
        internal string Fate => Count == 0 ? string.Empty : $"{Line}{(_whose.Length > 0 ? "," : string.Empty)} and will be lost.";
    }
}
