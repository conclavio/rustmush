using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;

namespace TacSim.World
{
    /// <summary>
    /// One arrival that a captain can choose (doc 54 unit DP.2), of `arrivals` in `port.passage`, for the weight that she leaves
    /// with. The twins are the web's `arrivals.ts` and the terminal's, and `fixtures/passage.json` has the same words for all three.
    /// </summary>
    public sealed class TacSimArrival
    {
        /// <summary>The arrivals that can be named for a voyage whose load nobody knows yet.</summary>
        public static readonly string[] Later = { "+4h", "+6h", "+8h", "+10h" };

        /// <summary>What `arrive=` takes, or null for the soonest.</summary>
        public string Arrive;
        /// <summary>The soonest one on what is aboard, or on a full tank where the soonest of all takes more than that.</summary>
        public bool Fits;
        public long IcSecs;
        public int BurnT, CrewDays, TankShortT, StoresShortDays;
        /// <summary>How long the drive is off, in seconds of the game, or null when the server did not say.</summary>
        public long? CoastIcSecs;

        /// <summary>For how much of a passage the drive is off, in percent, or null when one of the two times is unknown.</summary>
        public static int? DriveOffPercent(long? coastIcSecs, long? icSecs) =>
            coastIcSecs is long coast && icSecs > 0L ? (int)Math.Round(100.0 * coast / icSecs.Value, MidpointRounding.AwayFromZero) : (int?)null;

        public int? DriveOff => DriveOffPercent(CoastIcSecs, IcSecs);

        internal static List<TacSimArrival> In(JsonNode passage) =>
            (passage["arrivals"].AsArray() ?? new List<JsonNode>())
                .Where(row => row["total_ic_secs"].IsNumber && row["burn_t"].IsNumber && row["crew_days"].IsNumber)
                .Select(row => new TacSimArrival
                {
                    Arrive = row["arrive"].IsNull ? null : row.Str("arrive"),
                    Fits = row.Bool("fits"),
                    IcSecs = row.Long("total_ic_secs"),
                    BurnT = row.Int("burn_t"),
                    CrewDays = row.Int("crew_days"),
                    TankShortT = row.Int("tank_short_t"),
                    StoresShortDays = row.Int("stores_short_crew_days"),
                    CoastIcSecs = row["coast_ic_secs"].IsNumber ? row.Long("coast_ic_secs") : (long?)null
                }).ToList();

        /// <summary>`8 h` for `+8h`, `1 h 30 min` for `+90m`, and `Soonest` for null.</summary>
        public static string SpanName(string arrive)
        {
            var span = Regex.Match(arrive ?? string.Empty, @"^\+([0-9]{1,6})([hm])$");
            if (!span.Success) return "Soonest";
            int minutes = int.Parse(span.Groups[1].Value, CultureInfo.InvariantCulture) * (span.Groups[2].Value == "h" ? 60 : 1);
            return string.Join(" ", new[] { minutes >= 60 ? $"{minutes / 60} h" : string.Empty, minutes % 60 > 0 ? $"{minutes % 60} min" : string.Empty }.Where(part => part.Length > 0));
        }

        private string OnWhat => TankShortT > 0 ? "On a full tank" : "On the fuel aboard";

        private long There(long nowUtc) => (long)Math.Floor(nowUtc + IcSecs / TacSimIcRate.Now);

        /// <summary>`8 h: 31 t, 8 d, there 07:10 (14:10 UTC)`, and what is short for it.</summary>
        public string Words(long nowUtc)
        {
            long there = There(nowUtc);
            string day = TacSimOwnTime.Day(there, nowUtc);
            var missing = new[] { TankShortT > 0 ? $"{TankShortT} t" : string.Empty, StoresShortDays > 0 ? $"{StoresShortDays} d" : string.Empty }.Where(part => part.Length > 0).ToList();
            return $"{(Fits ? OnWhat : SpanName(Arrive))}: {BurnT} t, {CrewDays} d, there {TacSimOwnTime.Clock(there)}{(day == "today" ? string.Empty : $" {day}")}" +
                   (missing.Count > 0 ? $", {string.Join(" and ", missing)} short" : string.Empty);
        }

        /// <summary>What is enough for her when she is short of something: the row that fits.</summary>
        /// <param name="nowUtc">The hour of the answer.</param>
        public string FitsWords(long nowUtc)
        {
            long there = There(nowUtc);
            return $"{OnWhat} she is there about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, nowUtc)}: {BurnT} t of fuel and {CrewDays} d of provisions.";
        }

        private static readonly string[] Hours = { "No", "One hour", "Two hours", "Three hours", "Four hours" };

        /// <summary>
        /// `Two hours more saves 42 t of fuel.`: the first choice an hour or more after a passage of these figures, or nothing when it
        /// saves nothing.
        /// </summary>
        public static string SavesWords(IEnumerable<TacSimArrival> rows, long? icSecs, int? burnT)
        {
            if (icSecs == null || burnT == null) return string.Empty;
            long Minutes(TacSimArrival it) => (long)Math.Floor((it.IcSecs - icSecs.Value) / TacSimIcRate.Now / 60.0 + 0.5);
            var later = rows.FirstOrDefault(it => !it.Fits && Minutes(it) >= 60);
            if (later == null || later.BurnT >= burnT) return string.Empty;
            int hours = (int)Math.Floor(Minutes(later) / 60.0 + 0.5);
            string words = hours < Hours.Length ? Hours[hours] : $"{hours} hours";
            return $"{(Minutes(later) == hours * 60L ? words : $"About {words.ToLowerInvariant()}")} more saves {burnT - later.BurnT} t of fuel.";
        }
    }
}
