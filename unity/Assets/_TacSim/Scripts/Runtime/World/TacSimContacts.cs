using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>The one order of the contacts, and what can be locked. Nothing here knows a chance to hit: no order and no pick goes by one.</summary>
    internal static class TacSimContacts
    {
        private static int Rank(TacSimFightFrame.Contact one) => one.IsWreck ? 4 : one.Side switch { TacSimFightSide.Hostile => 0, TacSimFightSide.NotToldApart => 1, TacSimFightSide.Friend => 2, _ => 3 };

        /// <summary>By side, then by distance, then by name. The lock has no place of its own here, or the next one would always be the nearest.</summary>
        private static IEnumerable<TacSimFightFrame.Contact> Placed(TacSimFightFrame frame) => (frame?.IsWreck != false ? Array.Empty<TacSimFightFrame.Contact>() : frame.Contacts)
            .OrderBy(Rank).ThenBy(one => one.RangeM ?? int.MaxValue).ThenBy(one => one.Name, StringComparer.Ordinal);

        /// <summary>The rows of the list: the lock first, then by side and distance. A wreck of the player's own has no sensors, so there are none.</summary>
        internal static IReadOnlyList<TacSimFightFrame.Contact> Ordered(TacSimFightFrame frame) => Placed(frame).OrderBy(one => one.Id == frame.LockId ? 0 : 1).ToList();

        /// <summary>A wreck is no target, and the lock has it already.</summary>
        internal static bool CanLock(TacSimFightFrame frame, TacSimFightFrame.Contact one) => one != null && !one.IsWreck && one.Id != frame.LockId;

        /// <summary>What `Next` goes through: hostile ones and those that nobody has told apart, in the order of side and distance, whatever is locked.</summary>
        private static List<TacSimFightFrame.Contact> Round(TacSimFightFrame frame) => Placed(frame).Where(one => !one.IsWreck && (one.Side is TacSimFightSide.Hostile or TacSimFightSide.NotToldApart)).ToList();

        /// <summary>The one after the lock, or before it, or null where there is none but the lock.</summary>
        internal static TacSimFightFrame.Contact Next(TacSimFightFrame frame, int way)
        {
            var round = Round(frame);
            int at = round.FindIndex(one => one.Id == frame?.LockId), step = way < 0 ? -1 : 1;
            if (round.Count == 0 || round.Count == 1 && at == 0) return null;
            return round[at < 0 ? step < 0 ? round.Count - 1 : 0 : (at + step + round.Count) % round.Count];
        }

        /// <summary>Why there is no next one, or null.</summary>
        internal static string WhyNoNext(TacSimFightFrame frame) => Next(frame, 1) != null ? null : Round(frame).Count == 0 ? "no target on sensors" : "one target only";

        /// <summary>The name of a contact that a line names, as `BA`.</summary>
        internal static TacSimFightFrame.Contact Named(TacSimFightFrame frame, string name) => frame?.Contacts.FirstOrDefault(one => string.Equals(one.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

        internal static string WordOf(TacSimFightSide side) => side switch
        {
            TacSimFightSide.Hostile => "hostile",
            TacSimFightSide.Friend => "friend",
            TacSimFightSide.Neutral => "neutral",
            _ => "not told apart",
        };
    }
}
