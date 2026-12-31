using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Space;

namespace TacSim.UI
{
    /// <summary>The lines under the picture of the sky.</summary>
    internal static class TacSimChartSkyWords
    {
        private const double Minute = 60.0;

        /// <summary>`Ceres, Kirkwood and Pallas`.</summary>
        internal static string List(IReadOnlyList<string> names) =>
            names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[names.Count - 1]}";

        /// <summary>Which bodies one dot stands for, or how many dots stand for several. Null when each stands for one.</summary>
        internal static string Shared(IReadOnlyList<TacSimChartDot> dots, Func<string, bool> fits)
        {
            var shared = dots.Where(dot => dot.IsShared).ToList();
            if (shared.Count == 0) return null;
            string names = $"{List(shared[0].Stars.Select(star => star.Name).ToList())} share one dot. Press the name to open the list.";
            if (shared.Count == 1 && fits(names)) return names;
            return shared.Count == 1 ? $"{shared[0].Stars.Count} bodies share one dot. Press the name to open the list." : $"{shared.Count} dots stand for several bodies each. Press the name of one to open its list.";
        }

        /// <summary>The home port is at the same body, or the ship stands on another one, whose sky this is.</summary>
        internal static string OnPad(TacSimSolarChartFrame frame)
        {
            string body = frame.PrimaryBodyId(frame.Vantage.Body);
            var home = frame.Places.FirstOrDefault(place => place.Route != null && !place.IsSite && string.Equals(frame.PrimaryBodyId(place.Body), body, StringComparison.OrdinalIgnoreCase));
            return home != null ? $"The ship stands on {frame.NameOf(body)}: the sky is the one of {home.Name}." : $"The ship stands on {frame.NameOf(body)}.";
        }

        internal static string Scale(double from, bool isTilted) =>
            $"Distances are on a log scale beyond {from.ToString("0.##", CultureInfo.InvariantCulture)} AU. Drag to turn{(isTilted ? " and to tilt" : string.Empty)}, scroll to zoom.";

        /// <summary>`Rings: as far as a signal gets in 8, 15, 30 and 60 s (3, 6, 12 and 24 min of game time).`</summary>
        /// <param name="around">The body in their middle, where that is not where the player or the ship is, or null.</param>
        internal static string Rings(IReadOnlyList<int> gameMinutes, double rate, string around)
        {
            string game = List(gameMinutes.Select(minutes => minutes.ToString(CultureInfo.InvariantCulture)).ToList());
            var secs = gameMinutes.Select(minutes => minutes * Minute / rate).ToList();
            bool inMinutes = secs[secs.Count - 1] > 2.0 * Minute;
            string Figure(double value) => value >= 1.0 ? Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) : value.ToString("0.##", CultureInfo.InvariantCulture);
            string own = $"{List(secs.Select(value => Figure(inMinutes ? value / Minute : value)).ToList())} {(inMinutes ? "min" : "s")}";
            return around == null ? $"Rings: as far as a signal gets in {own} ({game} min of game time)." : $"Rings around {around}: {own} of signal ({game} min of game time).";
        }
    }
}
