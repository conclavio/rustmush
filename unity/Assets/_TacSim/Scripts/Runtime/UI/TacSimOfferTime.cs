using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>
    /// How long an offer still stands, always in the player's real time. The server says its end by one of two clocks: that of the world
    /// outside, or that of the game, which runs faster.
    /// </summary>
    internal static class TacSimOfferTime
    {
        private const long Minute = 60, Hour = 60 * Minute, Day = 24 * Hour;

        /// <summary>`8 min left`, or empty for an offer without an end, or while nobody has said the time.</summary>
        /// <param name="ends">`{ clock, at }`, with the seconds of its clock.</param>
        /// <param name="nowUtc">The time of the server in seconds since 1970, or null.</param>
        /// <param name="nowIc">The time of the game in its seconds, or null.</param>
        /// <param name="icRate">How many seconds of the game go by in a real one.</param>
        public static string Left(JsonNode ends, double? nowUtc, double? nowIc, double icRate)
        {
            if (ends == null || !ends.IsObject || !ends["at"].IsNumber) return string.Empty;
            double at = ends["at"].AsDouble();
            switch (ends.Str("clock"))
            {
                case "utc": return nowUtc is double utc ? Words((long)(at - utc)) : string.Empty;
                case "ic": return nowIc is double ic && icRate > 0 ? Words((long)((at - ic) / icRate)) : string.Empty;
                default: return string.Empty;
            }
        }

        /// <summary>In whole units, rounded down, so that nobody counts on more than there is. The server takes the offer away at its end.</summary>
        internal static string Words(long realSeconds)
        {
            if (realSeconds < Minute) return "under 1 min left";
            if (realSeconds < Hour) return $"{realSeconds / Minute} min left";
            if (realSeconds < 3 * Hour) return $"{realSeconds / Hour} h {realSeconds % Hour / Minute:00} min left";
            return realSeconds < 2 * Day ? $"{realSeconds / Hour} h left" : $"{realSeconds / Day} days left";
        }
    }
}
