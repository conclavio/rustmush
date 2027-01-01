using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TacSim.World
{
    /// <summary>The words of the quiet helm for times, speeds and the words of `space.cockpit`. Plain text. What nobody has said is `unknown` or nothing, and never 0.</summary>
    internal static class TacSimHelmWords
    {
        internal const string Unknown = "unknown", DueNow = "due now", UnknownTime = "arrival time unknown", UnknownHour = "hour of arrival unknown", NoStation = "No station";

        /// <summary>What is left of the passage by the calendar of the game, or null. While the clock of the game stands the server sends this alone, and no real time.</summary>
        internal static string GameDays(TacSimTradeAndShipState trade) => string.IsNullOrEmpty(trade?.VoyageEtaIcDays) ? null : $"{trade.VoyageEtaIcDays} game days";

        /// <summary>`2 d 9 h`, `7 h 41 min`, `33:20` and `8:12` for less than an hour, `due now`, or `unknown`.</summary>
        /// <param name="gameDays">What stands there without a real time (<see cref="GameDays"/>).</param>
        internal static string TimeLeft(long? seconds, string gameDays = null) => !(seconds is { } left) ? gameDays ?? Unknown : left <= 0L ? DueNow
            : left < 3_600L ? $"{left / 60L}:{left % 60L:00}" : left < 86_400L ? $"{left / 3_600L} h {left % 3_600L / 60L:00} min" : $"{left / 86_400L} d {left % 86_400L / 3_600L} h";

        /// <summary>`about 01:06 (08:06 UTC) tomorrow (7.7 game days)`, or `was due about 01:06 (08:06 UTC) today`.</summary>
        /// <param name="seconds">The real seconds until then, below 0 when it has passed, or null.</param>
        /// <param name="gameDays">What stands over it without a real time.</param>
        internal static string UnderTime(long? seconds, long nowUtc, string gameDays = null)
        {
            if (!(seconds is { } left)) return gameDays == null ? UnknownTime : UnknownHour;
            long there = nowUtc + left;
            if (left > 0L) return $"about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, nowUtc)} ({(left * TacSimIcRate.Now / 86_400.0).ToString("0.0", CultureInfo.InvariantCulture)} game days)";
            int days = (TacSimOwnTime.DateOf(nowUtc) - TacSimOwnTime.DateOf(there)).Days;
            return $"was due about {TacSimOwnTime.Clock(there)} {(days <= 0 ? "today" : days == 1 ? "yesterday" : $"{days} days ago")}";
        }

        /// <summary>The same as a part of a line, such as the one in the header: `arrives in 4 h 00 min`.</summary>
        internal static string Arrives(long? seconds, string gameDays = null) => seconds == null && gameDays == null ? UnknownTime : seconds <= 0L ? DueNow : $"arrives in {TimeLeft(seconds, gameDays)}";

        /// <summary>The same for the ship of the player, for the header. Nothing when it is on no passage, or when nobody has said: then the header says something else there.</summary>
        internal static string ArrivalOf(TacSimTradeAndShipState trade, float now)
        {
            if (trade == null || !trade.IsOnPassage) return string.Empty;
            var (left, days) = (trade.SecondsUntilArrival(now), GameDays(trade));
            return left == null && days == null ? string.Empty : Arrives(left, days);
        }

        /// <summary>`559.9 km/s`, or `3,047 m/s` under 10 km/s. Nothing for a ship that does not move.</summary>
        internal static string Speed(float mps)
        {
            double whole = Math.Round(mps, MidpointRounding.AwayFromZero);
            return whole <= 0.0 ? string.Empty : whole < 10_000.0 ? $"{whole.ToString("#,0", CultureInfo.InvariantCulture)} m/s" : $"{(mps / 1000.0).ToString("#,0.0", CultureInfo.InvariantCulture)} km/s";
        }

        /// <summary>A station of the bridge, by the word of `+helm/station`.</summary>
        internal static string SeatName(string slug) => Word(slug) switch
        {
            "" or "none" or "off" => NoStation, "ew" => "Electronic warfare", "flight_ops" => "Flight ops", var other => Capital(Spaced(other)),
        };

        /// <summary>A part of the ship that has a fault, as it stands within a line.</summary>
        internal static string SystemName(string slug) => Word(slug) switch { "pdc" => "point defense", "sensor" => "sensors", var other => Spaced(other) };

        /// <summary>How much the ship gives away of itself, by the word of `+helm/emcon`. Nothing when nobody has said.</summary>
        internal static string Emissions(string slug) => Word(slug) switch { "std" => "Standard", var other => Capital(Spaced(other)) };

        /// <summary>`Damaged: radiator, drive`, with `Wreck.` before it for a wreck. Nothing for a ship without a fault.</summary>
        internal static string Faults(bool isWreck, IReadOnlyList<string> slugs)
        {
            string damaged = slugs == null || slugs.Count == 0 ? string.Empty : $"Damaged: {string.Join(", ", slugs.Select(SystemName))}";
            return !isWreck ? damaged : damaged.Length == 0 ? "Wreck." : $"Wreck. {damaged}";
        }

        /// <summary>Where the ship is, for the line over its name: `docked at Ceres Freeport`, `under way for Stickney Yards · leg 1 of 2`.</summary>
        /// <param name="helm">At the quiet helm its board counts, so that the line and the panel say the same. Without one the trade feed alone does.</param>
        /// <param name="stoppedOnTheWayTo">The end of the passage that has stopped, when somebody has said it.</param>
        internal static string Where(TacSimHelmState helm, TacSimTradeAndShipState trade, string stoppedOnTheWayTo = null)
        {
            string port = trade?.ShipPortName ?? string.Empty, bound = stoppedOnTheWayTo ?? trade?.VoyageDestination ?? string.Empty;
            string At(string words) => port.Length == 0 ? words : $"{words} at {port}";
            string For(string words) => bound.Length == 0 ? words : $"{words} for {bound}";
            var board = helm.IsQuiet ? helm.Board : TacSimHelmState.Of(TacSim.Core.TacSimActiveStage.ShipHelmSeated, null, trade, false, default, 0f).Board;
            switch (board)
            {
                case TacSimHelmBoard.Berth: case TacSimHelmBoard.Arrived: return At("docked");
                case TacSimHelmBoard.Pad: return At("settled on the pad");
                case TacSimHelmBoard.Held: return At("held");
                case TacSimHelmBoard.Cleared: return bound.Length == 0 ? "cleared to leave" : For("cleared");
                case TacSimHelmBoard.Voyage: return trade != null && trade.VoyageLeg > 0 && trade.VoyageTotalLegs > 1 ? $"{For("under way")} · leg {trade.VoyageLeg} of {trade.VoyageTotalLegs}" : For("under way");
                case TacSimHelmBoard.Stopped: return !helm.IsWreck ? "stopped, at no port" : bound.Length == 0 ? "a wreck" : $"a wreck, on the way to {bound}";
                case TacSimHelmBoard.Old: return "in free flight";
                default: return "place of the ship: unknown";
            }
        }

        private static string Word(string slug) => (slug ?? string.Empty).Trim().ToLowerInvariant();
        /// <summary>A word that this client does not know stands as it came, but for its underscores.</summary>
        private static string Spaced(string word) => word.Replace('_', ' ');
        private static string Capital(string word) => word.Length == 0 ? word : word.Substring(0, 1).ToUpperInvariant() + word.Substring(1);
    }
}
