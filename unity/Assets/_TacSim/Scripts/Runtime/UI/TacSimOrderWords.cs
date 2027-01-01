using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// The sentence of an order that the server has not read yet, or has refused: then it gives none. It has the form and the order of the parts that
    /// the server's own sentence has (`order_summary` in `crates/tacsim/src/port/orders.rs`), so that a row reads the same after the check. Plain
    /// text, with its hours in the player's own time first.
    /// </summary>
    internal static class TacSimOrderWords
    {
        private const long DaySecs = 86_400L;

        /// <param name="trade">For the names that the feeds have, or null.</param>
        internal static string SentenceOf(TacSimDraftOrder order, TacSimTradeAndShipState trade, long nowUtc)
        {
            var words = order.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            switch (order.Kind)
            {
                case "buy":
                case "sell": return Trades(order, words, trade);
                case "depart": return TacSimOwnTime.Said(Departs(order, words, trade, nowUtc), nowUtc);
                case "await":
                    string which = words.ElementAtOrDefault(2), until = After(words, "until=");
                    string hours = until == null ? TacSimEconomyParsers.MaxAwaitRigIcHours.ToString(CultureInfo.InvariantCulture) : until.TrimEnd('h');
                    return $"await {(which == null || which == "all" ? "every rig" : $"rig {which}")}, at most {hours} IC h";
                default: return order.Text;
            }
        }

        private static string After(List<string> words, string key) => words.Find(word => word.StartsWith(key, StringComparison.Ordinal))?.Substring(key.Length);

        /// <summary>The id of a good, as the reference has it.</summary>
        internal static string IdOf(string good) => (good ?? string.Empty).ToLowerInvariant() is var id && id.StartsWith("tacsim:", StringComparison.Ordinal) ? id.Substring(7) : id;

        /// <summary>Its unit behind a number in the sentence of an order: `t`, `crew-days`, or the word of the ledger.</summary>
        internal static string UnitOf(string good) => Ledger(good) == "crew_day" ? "crew-days" : Ledger(good);

        /// <summary>The unit as the other windows take it, such as `t` and `crew_day`. Empty for a good that the reference does not have.</summary>
        internal static string Ledger(string good) => Ref.HasGood(IdOf(good)) ? Ref.Text("goods", IdOf(good), "unit") : string.Empty;

        internal static string NameOf(TacSimTradeAndShipState trade, string good) => TacSimTradeWords.NameOf(trade, good, null, isAsset: false);

        private static string Trades(TacSimDraftOrder order, List<string> words, TacSimTradeAndShipState trade)
        {
            string amount = words.ElementAtOrDefault(2) ?? "1", unit = UnitOf(order.Good), shorts = After(words, "short=");
            if (amount != "all" && amount != "fill") amount = $"{amount} {unit}".TrimEnd();
            // A limit that cannot be sent stands there as it was typed.
            string limit = order.Limit.Length == 0 ? string.Empty
                : $", not {(order.Kind == "buy" ? "over" : "under")} {order.Limit}{(TacSimDraftOrder.IsGoodLimit(order.Limit) ? ".00" : string.Empty)}cr/{unit}";
            return $"{order.Kind} {NameOf(trade, order.Good)}, {amount}{limit}{(shorts == "skip" || shorts == "hold" ? $", if short {shorts}" : string.Empty)}";
        }

        private static string Departs(TacSimDraftOrder order, List<string> words, TacSimTradeAndShipState trade, long nowUtc)
        {
            string at = After(words, "at="), when = " now";
            long? leaves = order.LeavesUtc ?? (SecondsOf(at) is long span ? nowUtc + span : (long?)null);
            if (leaves is long moment) when = $" at {Moment(moment, nowUtc)}";
            // The hour of a daily departure is a word of its own.
            else if (at == "daily") when = $" daily at {words.ElementAtOrDefault(words.IndexOf("at=daily") + 1)} UTC";
            string until = SecondsOf(After(words, "until=")) is long late ? $", until {Span(late)} after" : string.Empty;
            string via = After(words, "via=") is { } way ? $", via {ViaName(trade, order.To, way)}" : string.Empty;
            string throttle = After(words, "throttle=") is { } permille ? $", throttle {permille}‰" : string.Empty;
            string arrive = order.ArrivesUtc is long there ? $", to be there by {Moment(there, nowUtc)}" : SecondsOf(After(words, "arrive=")) is long takes ? $", to be there in {Span(takes)}" : string.Empty;
            string fuel = After(words, "fuel=") is { } tonnes ? $", on {tonnes} t of fuel at most" : string.Empty;
            string port = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(order.To);
            return $"depart for {(Ref.HasPort(port) ? Ref.PortName(port) : order.To)}{when}{until}{via}{throttle}{arrive}{fuel}";
        }

        /// <summary>Of `+15m` or `+8h`, or null for any other word.</summary>
        private static long? SecondsOf(string span)
        {
            var found = Regex.Match(span ?? string.Empty, @"^\+([0-9]{1,6})([hm])$");
            return found.Success ? long.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture) * (found.Groups[2].Value == "h" ? 3_600L : 60L) : (long?)null;
        }

        /// <summary>As the server writes a span: `8 h 0 min` and `15 min`.</summary>
        private static string Span(long secs) => secs >= 3_600L ? $"{secs / 3_600L} h {secs % 3_600L / 60L} min" : $"{secs / 60L} min";

        /// <summary>As the server writes a moment: `11:24 UTC today`, and with its date from the day after tomorrow on.</summary>
        private static string Moment(long utc, long nowUtc)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(utc).UtcDateTime;
            long days = utc / DaySecs - nowUtc / DaySecs;
            return $"{at.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC {(days == 0L ? "today" : days == 1L ? "tomorrow" : $"on {at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}")}";
        }

        /// <summary>The name of a place on the way: as the passage has it, else out of its id.</summary>
        internal static string ViaName(TacSimTradeAndShipState trade, string to, string via)
        {
            var ways = trade?.Passages.Ports?.SelectMany(port => port.Via.Select(way => (port.Venue, way.Id, way.Label))).OrderBy(way => way.Venue != to).ToList() ?? new List<(string Venue, string Id, string Label)>();
            string label = ways.Find(way => way.Id == via).Label ?? ways.Find(way => way.Id.StartsWith(via + "_", StringComparison.Ordinal)).Label;
            return label ?? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(via.Replace('_', ' '));
        }
    }
}
