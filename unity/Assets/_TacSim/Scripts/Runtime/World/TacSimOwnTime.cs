using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.World
{
    /// <summary>
    /// Every hour in the player's own time with UTC in brackets (doc 54 unit DP.2). The server knows no player's zone, so all its
    /// hours are UTC, also those in its lines. The twin is the web's `ownTime.ts`, and `fixtures/passage.json` has the same words
    /// for both. The terminal is drawn on the server, so it stays in UTC. All seconds here are UTC.
    /// </summary>
    public static class TacSimOwnTime
    {
        private const long DaySecs = 86_400;
        /// <summary>The minutes from UTC in place of those of this computer, for tests.</summary>
        internal static int? ZoneMinutesForTests;
        /// <summary>The zone in place of that of this computer, for tests of a day on which the clock changes.</summary>
        internal static TimeZoneInfo ZoneForTests;

        /// <summary>The second of now in place of that of this computer, for tests.</summary>
        internal static long? NowForTests;

        public static long Now => NowForTests ?? new DateTimeOffset(Time.UtcNow).ToUnixTimeSeconds();

        private static DateTime At(long secs) => DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime;
        private static string Hour(long secs) => At(secs).ToString("HH:mm", CultureInfo.InvariantCulture);
        private static long Zone(long utc) => ZoneMinutesForTests is int minutes ? minutes * 60L : (long)(ZoneForTests ?? TimeZoneInfo.Local).GetUtcOffset(At(utc)).TotalSeconds;
        private static long Own(long utc) => utc + Zone(utc);
        /// <summary>How many days <paramref name="utc"/> is after <paramref name="nowUtc"/> on the player's calendar.</summary>
        private static long DaysFrom(long nowUtc, long utc) => (At(Own(utc)).Date - At(Own(nowUtc)).Date).Days;

        /// <summary>`07:30 (14:30 UTC)`, or `14:30 UTC` for a player whose own time that is.</summary>
        public static string Clock(long utc) => Zone(utc) == 0 ? $"{Hour(utc)} UTC" : $"{Hour(Own(utc))} ({Hour(utc)} UTC)";

        /// <summary>`Tue 5 Jan, 21:30`, for a day further off, in the player's own time alone.</summary>
        public static string DayAndHour(long utc) => At(Own(utc)).ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);

        /// <summary>`today`, `tomorrow` or `in 2 days`.</summary>
        public static string Day(long utc, long nowUtc)
        {
            long days = DaysFrom(nowUtc, utc);
            return days <= 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days";
        }

        /// <summary>A line of the server with its hours said anew. It was written at <paramref name="nowUtc"/>.</summary>
        public static string Said(string line, long nowUtc) =>
            Regex.Replace(line ?? string.Empty, @"([0-9]{2}):([0-9]{2}) UTC(?: (today|tomorrow|on ([0-9]{4}-[0-9]{2}-[0-9]{2})))?", found =>
            {
                string day = found.Groups[3].Value;
                long midnight = nowUtc - nowUtc % DaySecs + (day == "tomorrow" ? DaySecs : 0L);
                if (found.Groups[4].Success)
                {
                    if (!DateTimeOffset.TryParseExact(found.Groups[4].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
                        return found.Value;
                    midnight = date.ToUnixTimeSeconds();
                }
                long at = midnight + int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture) * 3_600L + int.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture) * 60L;
                if (day.Length == 0) return Clock(at);
                long days = DaysFrom(nowUtc, at);
                return $"{Clock(at)} {(days == 0 ? "today" : days == 1 ? "tomorrow" : $"on {At(Own(at)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}")}";
            });

        /// <summary>What the player typed for `at=`, such as `daily 07:10`, with its hour in UTC.</summary>
        public static string TokenAsUtc(string token, long nowUtc) =>
            Regex.Replace(token ?? string.Empty, "[0-9]{1,2}:[0-9]{2}$", hour => TypedAsUtc(hour.Value, nowUtc) ?? hour.Value);

        /// <summary>An hour that the player typed in their own time, such as `07:10`, as `arrive=` takes it, or null when it is none. It is the next such hour, by the clock of its own day.</summary>
        public static string TypedAsUtc(string typed, long nowUtc) =>
            MomentOf(typed, 0, nowUtc) is long today ? Hour(today >= nowUtc ? today : MomentOf(typed, 1, nowUtc).Value) : null;

        /// <summary>
        /// The second in UTC of an hour that the player typed in their own time, such as `07:10`, on the day so many after today, or null when
        /// it is no hour. It goes by the clock of that day, which can be another one than today's. An hour that the clock leaves out is as much
        /// later as the clock goes forward, and of one that comes twice it is the first that is still ahead.
        /// </summary>
        public static long? MomentOf(string typed, int daysAhead, long nowUtc)
        {
            var hour = Regex.Match((typed ?? string.Empty).Trim(), "^([01]?[0-9]|2[0-3]):([0-5][0-9])$");
            if (!hour.Success) return null;
            long own = Own(nowUtc), day = own - own % DaySecs + daysAhead * DaySecs;
            long wanted = day + int.Parse(hour.Groups[1].Value, CultureInfo.InvariantCulture) * 3_600L + int.Parse(hour.Groups[2].Value, CultureInfo.InvariantCulture) * 60L;
            long before = Zone(wanted - DaySecs), after = Zone(wanted + DaySecs);
            long early = wanted - Math.Max(before, after), late = wanted - Math.Min(before, after);
            bool isEarly = Own(early) == wanted, isLate = Own(late) == wanted;
            if (isEarly && (!isLate || early >= nowUtc)) return early;
            return isLate ? late : wanted - before;
        }
    }
}
