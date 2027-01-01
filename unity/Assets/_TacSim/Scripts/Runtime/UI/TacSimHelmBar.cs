using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>An entry of the bar at the quiet helm. Its place in the bar is its number, and `Ops` comes behind all of them.</summary>
    internal enum TacSimHelmEntry { Bay, Ashore, Trade, Map, Plan, Sim, View, Stand }

    /// <summary>What the entries go by.</summary>
    internal readonly struct TacSimHelmBarFacts
    {
        internal readonly bool HasBay, IsOutside, IsHullWrecked, GoesOnAshore;

        /// <param name="isOutside">The player looks at the ship from outside.</param>
        /// <param name="goesOnAshore">The next step of the quest is ashore.</param>
        internal TacSimHelmBarFacts(bool hasBay, bool isOutside, bool isHullWrecked, bool goesOnAshore) =>
            (HasBay, IsOutside, IsHullWrecked, GoesOnAshore) = (hasBay, isOutside, isHullWrecked, goesOnAshore);
    }

    /// <summary>The acts on 1 to 9 at the quiet helm, by its board. None of them has a price or a sum.</summary>
    internal static class TacSimHelmBar
    {
        internal const string LastWord = "Ops", HullWrecked = "Hull wrecked";

        private static readonly TacSimHelmEntry[] OnThePad = { TacSimHelmEntry.Bay, TacSimHelmEntry.Plan, TacSimHelmEntry.Map, TacSimHelmEntry.View, TacSimHelmEntry.Stand };
        private static readonly TacSimHelmEntry[] AtTheBerth = { TacSimHelmEntry.Ashore, TacSimHelmEntry.Trade, TacSimHelmEntry.Plan, TacSimHelmEntry.Map, TacSimHelmEntry.Sim, TacSimHelmEntry.View, TacSimHelmEntry.Stand };
        private static readonly TacSimHelmEntry[] OnTheWay = { TacSimHelmEntry.Trade, TacSimHelmEntry.Map, TacSimHelmEntry.Plan, TacSimHelmEntry.Sim, TacSimHelmEntry.View, TacSimHelmEntry.Stand };
        private static readonly TacSimHelmEntry[] Lost = { TacSimHelmEntry.Map, TacSimHelmEntry.Plan, TacSimHelmEntry.View, TacSimHelmEntry.Stand };

        /// <summary>The entries of a board in their order. Two boards with the same ones are the same bar for the keys.</summary>
        internal static IReadOnlyList<TacSimHelmEntry> Of(TacSimHelmBoard board, bool hasBay) => board switch
        {
            TacSimHelmBoard.None or TacSimHelmBoard.Old => Array.Empty<TacSimHelmEntry>(),
            TacSimHelmBoard.Pad => hasBay ? OnThePad : OnThePad.Skip(1).ToArray(),
            TacSimHelmBoard.Berth or TacSimHelmBoard.Arrived => AtTheBerth,
            TacSimHelmBoard.Stopped => Lost,
            _ => OnTheWay,
        };

        /// <param name="stand">Leaves the seat.</param>
        /// <param name="view">Goes outside the ship, or back to the bridge.</param>
        internal static TacSimQuickSlot SlotOf(TacSimHelmEntry entry, in TacSimHelmBarFacts facts, Action stand, Action view) => entry switch
        {
            TacSimHelmEntry.Bay => new TacSimQuickSlot { Word = "Go to vehicle bay", Command = "action:goto_bay" },
            TacSimHelmEntry.Ashore => new TacSimQuickSlot { Word = "Step ashore", Command = "+ship/leave", IsQuest = facts.GoesOnAshore },
            TacSimHelmEntry.Trade => new TacSimQuickSlot { Word = "Trade terminal", Command = "ui:open_exchange" },
            TacSimHelmEntry.Map => new TacSimQuickSlot { Word = "Solar map", Command = "ui:open_map" },
            TacSimHelmEntry.Plan => new TacSimQuickSlot { Word = "Sailing plan", Command = "ui:open_sailing" },
            TacSimHelmEntry.Sim => new TacSimQuickSlot { Word = "Sim bay", Command = "ui:goto_engineering", WhyOff = facts.IsHullWrecked ? HullWrecked : null },
            TacSimHelmEntry.View => new TacSimQuickSlot { Word = facts.IsOutside ? "Bridge view" : "Orbital view", Press = view },
            _ => new TacSimQuickSlot { Word = "Stand up", Press = stand },
        };
    }
}
