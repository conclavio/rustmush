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

        public static long Now => new DateTimeOffset(Time.UtcNow).ToUnixTimeSeconds();

        private static DateTime At(long secs) => DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime;
        private static string Hour(long secs) => At(secs).ToString("HH:mm", CultureInfo.InvariantCulture);
        private static long Zone(long utc) => ZoneMinutesForTests is int minutes ? minutes * 60L : (long)TimeZoneInfo.Local.GetUtcOffset(At(utc)).TotalSeconds;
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

        /// <summary>An hour that the player typed in their own time, such as `07:10`, as `arrive=` takes it, or null when it is none.</summary>
        public static string TypedAsUtc(string typed, long nowUtc)
        {
            var hour = Regex.Match((typed ?? string.Empty).Trim(), "^([01]?[0-9]|2[0-3]):([0-5][0-9])$");
            if (!hour.Success) return null;
            long own = int.Parse(hour.Groups[1].Value, CultureInfo.InvariantCulture) * 3_600L + int.Parse(hour.Groups[2].Value, CultureInfo.InvariantCulture) * 60L;
            return Hour(DaySecs + own - Zone(nowUtc));
        }
    }
}
