using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The words of the solar chart. The player's own time stands first, and that of the game behind it. The feed counts everything in the time of
    /// the game, the light too: its `lag_s` is of the game's clock.
    /// </summary>
    internal static class TacSimChartWords
    {
        private const double Day = 86_400.0;

        private static string Figure(double value, string form) => value.ToString(form, CultureInfo.InvariantCulture);

        /// <summary>`5 h 21 min`, `2 h 08 min` or `11 d 6 h` of the player's own time, for so many seconds of the game.</summary>
        internal static string Span(double icSecs) => TacSimPassage.OwnSpan((long)Math.Round(icSecs, MidpointRounding.AwayFromZero));

        /// <summary>`5.4 game days`, under a day `1.6 game hours`, and under an hour `1 game minute`.</summary>
        internal static string Game(double icSecs)
        {
            if (icSecs >= Day) return $"{Figure(icSecs / Day, "#,##0.0")} game days";
            if (icSecs >= 3_600.0) return $"{Figure(icSecs / 3_600.0, "0.0")} game hours";
            long minutes = Math.Max(1L, (long)Math.Round(icSecs / 60.0, MidpointRounding.AwayFromZero));
            return minutes == 1L ? "1 game minute" : $"{minutes} game minutes";
        }

        /// <summary>`5 h 21 min (5.4 game days)`.</summary>
        internal static string Flight(double icSecs) => $"{Span(icSecs)} ({Game(icSecs)})";

        private static string Days(long gameDays) => gameDays == 1L ? "1 game day" : $"{gameDays.ToString("#,##0", CultureInfo.InvariantCulture)} game days";

        /// <summary>`in 11 d 6 h (270 game days)`, and `today` for none.</summary>
        internal static string OnDay(int gameDays) => gameDays <= 0 ? "today" : $"in {Span(gameDays * Day)} ({Days(gameDays)})";

        /// <summary>`signal 1 min 17 s one way (30 min 46 s of game time)`.</summary>
        internal static string Signal(double lagSecs) => $"signal {Short(lagSecs / TacSimIcRate.Now)} one way ({Short(lagSecs)} of game time)";

        /// <summary>To the second below an hour, and to the minute above.</summary>
        private static string Short(double secs)
        {
            long all = Math.Max(1L, (long)Math.Round(secs, MidpointRounding.AwayFromZero));
            if (all < 60L) return $"{all} s";
            if (all < 3_600L) return $"{all / 60L} min {all % 60L:00} s";
            long minutes = (long)Math.Round(secs / 60.0, MidpointRounding.AwayFromZero);
            return $"{minutes / 60L} h {minutes % 60L:00} min";
        }

        /// <summary>`One orbit in 66 d 12 h (1,596 game days).`</summary>
        internal static string Orbit(double periodDays)
        {
            long days = Math.Max(1L, (long)Math.Round(periodDays, MidpointRounding.AwayFromZero));
            return $"One orbit in {Span(days * Day)} ({Days(days)}).";
        }

        /// <summary>`3.70 AU`.</summary>
        internal static string Far(double au) => $"{Figure(au, "0.00")} AU";

        /// <summary>`1 t is`, `28 t are`.</summary>
        internal static string TonnesAre(int tonnes) => tonnes == 1 ? "1 t is" : $"{tonnes.ToString("#,##0", CultureInfo.InvariantCulture)} t are";

        /// <summary>`Ceres, Kirkwood and Pallas`.</summary>
        internal static string And(IEnumerable<string> names)
        {
            var all = names.ToList();
            return all.Count < 2 ? string.Concat(all) : $"{string.Join(", ", all.Take(all.Count - 1))} and {all[all.Count - 1]}";
        }

        /// <summary>`1 crew-day`, `6 crew-days`.</summary>
        internal static string CrewDays(int days) => days == 1 ? "1 crew-day" : $"{days.ToString("#,##0", CultureInfo.InvariantCulture)} crew-days";

        /// <summary>`1 port`, `2 ports · 1 site`, `no port`.</summary>
        internal static string Places(int ports, int sites)
        {
            string harbors = ports == 1 ? "1 port" : $"{ports} ports", grounds = sites == 1 ? "1 site" : $"{sites} sites";
            return ports > 0 ? sites > 0 ? $"{harbors} · {grounds}" : harbors : sites > 0 ? grounds : "no port";
        }

        /// <summary>How many goods gain there, and none by its name (ruled on 2026-12-31).</summary>
        internal static string Gains(int goods) => goods <= 0 ? "no gain there" : goods == 1 ? "1 good gains there" : $"{goods} goods gain there";
    }
}
