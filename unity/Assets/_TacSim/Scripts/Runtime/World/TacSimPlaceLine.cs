using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Net;

namespace TacSim.World
{
    /// <summary>
    /// Where the player stands, for the header of the HUD while they walk or sit at the quiet helm: the port and the deck, or the ship, then the name of the
    /// place, then the time. What nobody has said is left out.
    /// </summary>
    public readonly struct TacSimPlaceLine
    {
        /// <summary>The state of the ship that the third line says in place of the time of the game.</summary>
        internal const string Wrecked = "Wrecked. All systems are off.";
        internal const string Docking = "Docking. The deck is locked.";
        private const string Between = " · ";

        /// <summary>What stands small over the title. Aboard, <see cref="KickerWith"/> adds where the ship is.</summary>
        public string Kicker => _kicker ?? string.Empty;
        public string Title => _title ?? string.Empty;
        /// <summary>Ashore, the name of the port or the site alone, without its deck.</summary>
        public string Port => _port ?? string.Empty;
        /// <summary>Aboard, the compartment. The title is the ship then.</summary>
        public string Compartment => _compartment ?? string.Empty;
        public bool Aboard { get; }
        /// <summary><see cref="Wrecked"/>, <see cref="Docking"/> or nothing.</summary>
        public string Trouble => _trouble ?? string.Empty;

        // The place that nobody has told yet is the empty one, and has none of them.
        private readonly string _kicker, _title, _compartment, _trouble, _port;

        private TacSimPlaceLine(string kicker, string title, string compartment = "", bool aboard = false, string trouble = "", string port = "")
        {
            _kicker = kicker;
            _title = title;
            _compartment = compartment;
            Aboard = aboard;
            _trouble = trouble;
            _port = port;
        }

        /// <param name="entry">The room where the player's body is. It can be one step ahead of <paramref name="view"/>, the last room that the server told of.</param>
        public static TacSimPlaceLine Ashore(MushRoomView view, AtlasNeighborhoodPack pack, string entry)
        {
            AtlasRoomDef room = null;
            if (pack != null && !string.IsNullOrEmpty(entry)) pack.Rooms.TryGetValue(entry, out room);
            string told = view?.Atlas != null && view.Atlas.Entry == entry ? view.Name : null;
            string title = !string.IsNullOrEmpty(told) ? told : room?.Name ?? view?.Name;
            return new TacSimPlaceLine(room == null ? pack?.Name : Join(pack.Name, AtlasFloorPlan.DeckName(pack, room.FloorIndex)), title, port: pack?.Name);
        }

        /// <param name="compartment">Its name, as the map of the hull has it.</param>
        public static TacSimPlaceLine OnShip(MushRoomView view, string compartment, string trouble = "")
        {
            var ship = view?.TacSim;
            bool named = !string.IsNullOrEmpty(ship?.HullName);
            return new TacSimPlaceLine(Join(ship?.ClassWord, ship?.Mark), named ? ship.HullName : view?.Name, compartment, true, trouble);
        }

        /// <summary>A room that is on no map, such as limbo.</summary>
        public static TacSimPlaceLine Elsewhere(MushRoomView view) => new TacSimPlaceLine(string.Empty, view?.Name);

        /// <param name="where">Where the ship is (<see cref="TacSimHelmWords.Where"/>).</param>
        internal string KickerWith(string where) => Aboard ? Join(Kicker, where) : Kicker;

        /// <summary>
        /// The player's own time comes first, and the time of the game beside it. It is known only since a room or a window has said it.
        /// </summary>
        /// <param name="ic">In seconds of the game.</param>
        /// <param name="arrival">When a ship on her way arrives, which counts more than the hour aboard.</param>
        /// <param name="withCompartment">The map says it too, so it gives way where the line is too long.</param>
        internal string TimeLine(DateTime own, double? ic, string arrival = "", bool withCompartment = true)
        {
            string mine = $"{own.ToString("HH:mm", CultureInfo.InvariantCulture)} your time";
            if (Trouble.Length > 0) return Join(mine, Trouble);
            string game = ic is { } now ? HourOf(now) : string.Empty;
            if (!Aboard) return game.Length == 0 ? mine : Join(mine, $"{game} station time", PartOfDay((int)(SecondOfDay(ic.Value) / 3600)));
            string last = !string.IsNullOrEmpty(arrival) ? arrival : game.Length > 0 ? $"{game} ship time" : string.Empty;
            return Join(mine, withCompartment ? Compartment.ToLowerInvariant() : string.Empty, last);
        }

        private static long SecondOfDay(double ic)
        {
            const long day = 86_400;
            return ((long)Math.Floor(ic) % day + day) % day;
        }

        private static string HourOf(double ic)
        {
            long second = SecondOfDay(ic);
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", second / 3600, second / 60 % 60);
        }

        /// <summary>The twin of `time_of_day` in `crates/mush-core/src/clock.rs`. The server says the word with a room alone, and the clock runs on.</summary>
        internal static string PartOfDay(int hour) =>
            hour < 6 ? "night" : hour < 8 ? "dawn" : hour < 12 ? "morning" : hour < 18 ? "afternoon" : hour < 20 ? "dusk" : "evening";

        private static string Join(params string[] parts)
        {
            var said = new List<string>(parts.Length);
            foreach (string part in parts)
                if (!string.IsNullOrEmpty(part)) said.Add(part);
            return string.Join(Between, said);
        }
    }
}
