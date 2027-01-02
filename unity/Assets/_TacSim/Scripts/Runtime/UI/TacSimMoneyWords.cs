using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.World;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// How the tabs Money and Prices &amp; listings write a sum, a time and a store of `port.finance`, in one place for both. A field that is not there is
    /// unknown, never zero. What the server counts on a real clock has real time alone, and what it counts on the clock of the game has real time first.
    /// </summary>
    internal static class TacSimMoneyWords
    {
        private const string Unknown = TacSimFeedWords.Unknown;
        /// <summary>
        /// How the server begins a line when a payment waits for signatures: of `@econ/pay` and `@hold/place`, and of `@contract/accept`. It comes as a line
        /// of the system and not as an error, and no feed tells it to somebody who does not sign. A test holds it to the sentences in Rust.
        /// </summary>
        internal const string ApprovalStart = "Approval required";
        private const long Minute = 60L, Hour = 3_600L, Day = 86_400L;
        private static readonly Regex OrderStore = new Regex("^Order ([0-9]+) escrow$"), LockerAt = new Regex("^locker at (\\S+)$");

        internal static bool AsksForSignatures(string plain) => plain != null && plain.StartsWith(ApprovalStart, StringComparison.Ordinal);

        // ---- Sums -------------------------------------------------------------------------------------------------------

        /// <summary>
        /// `23,493 cr`, and `0.50 cr` with the cents. An account can hold something else than credits: then the words of the server stand whole.
        /// </summary>
        /// <param name="name">The field without its end: `amount` for `amount_minor` and `amount_text`.</param>
        /// <param name="whenNull">What null means there, such as an amount that was not kept.</param>
        internal static string Amount(JsonNode row, string name, string whenNull = Unknown)
        {
            string minor = name + "_minor", text = name + "_text";
            if (IsNullField(row, text) || IsNullField(row, minor) && !IsText(row, text)) return whenNull;
            if (!IsText(row, text)) return Unknown;
            string said = row.Str(text);
            return row[minor].IsNumber && said.EndsWith("cr", StringComparison.Ordinal) ? TacSimKitWords.Credits(row.Long(minor)) : said;
        }

        // ---- Times ------------------------------------------------------------------------------------------------------

        /// <summary>`13 d 23 h`, `23 h 57 min`, `59 min` and `under 1 min`, for so many real seconds. It never says more than there is.</summary>
        internal static string Span(double secs)
        {
            long left = (long)Math.Floor(Math.Max(0d, secs));
            if (left >= Day) return $"{left / Day} d {left % Day / Hour} h";
            if (left >= Hour) return $"{left / Hour} h {left % Hour / Minute:00} min";
            return left >= Minute ? $"{left / Minute} min" : "under 1 min";
        }

        /// <summary>How long a moment of the real clock is still away, such as `expires_utc`: `23 h 57 min`. Empty when it has passed, and null when nobody has said.</summary>
        /// <param name="passed">How many real seconds ago the answer came.</param>
        internal static string Left(JsonNode at, JsonNode frame, double passed) =>
            SecondsTo("utc", at, frame, passed) is { } secs ? secs <= 0d ? string.Empty : Span(secs) : null;

        /// <summary>When it is, behind a verb: `in 23 h 57 min`, by the clock of the game `in 59 min (23.6 game hours)`, `now` when it has come, and for a debt without a date when it is asked for.</summary>
        /// <param name="deadline">`{"clock": ..., "at": ...}` of the server.</param>
        internal static string Clock(JsonNode deadline, JsonNode frame, double passed)
        {
            string clock = deadline.Str("clock");
            if (clock == "manual") return "when the one who is owed says so";
            if (!(SecondsTo(deadline, frame, passed) is { } secs)) return $"at an {Unknown} time";
            if (secs <= 0d) return "now";
            return clock == "ic" ? $"in {Span(secs)} ({TacSimChartWords.Game(secs * TacSimIcRate.Now)})" : $"in {Span(secs)}";
        }

        /// <summary>How many real seconds it still is, on whichever clock, to put rows in an order. Not over 0 when it has come. Null when it has no time, or nobody has said.</summary>
        internal static double? SecondsTo(JsonNode deadline, JsonNode frame, double passed) => SecondsTo(deadline.Str("clock"), deadline["at"], frame, passed);

        private static double? SecondsTo(string clock, JsonNode at, JsonNode frame, double passed)
        {
            bool isGame = clock == "ic";
            var now = isGame ? frame["now_ic"] : clock == "utc" ? frame["now_utc"] : JsonNode.Null;
            if (!at.IsNumber || !now.IsNumber) return null;
            return (at.AsLong() - now.AsLong()) / (isGame ? TacSimIcRate.Now : 1d) - Math.Max(0d, passed);
        }

        // ---- Whose it is ------------------------------------------------------------------------------------------------

        /// <summary>`of Larkline`, and empty for what is the player's own.</summary>
        internal static string OfOrganization(JsonNode row) => Whose(row, string.Empty, name => $"of {name}");

        // ---- Stores -----------------------------------------------------------------------------------------------------

        /// <summary>A store by what it is, and not by the name of its record: `the hold of the Salt Moth`, `the goods of order 170`, `the locker at Ceres Freeport`. Every other one by its name, whole.</summary>
        /// <param name="vault">A row of `vaults`.</param>
        internal static string Store(JsonNode vault)
        {
            string name = Plain(vault, "vault_name");
            switch (vault.Str("kind"))
            {
                case "hold":
                case "lost_ship":
                    return IsText(vault, "hull_name") ? $"the hold of the {vault.Str("hull_name")}" : name;
                case "order_escrow":
                    return OrderStore.Match(name) is { Success: true } order ? $"the goods of order {order.Groups[1].Value}" : "the goods of an order";
                case "locker":
                    return LockerAt.Match(name) is { Success: true } locker && TacSimReference.HasPort(locker.Groups[1].Value) ? $"the locker at {TacSimReference.PortName(locker.Groups[1].Value)}" : name;
                default:
                    return name;
            }
        }

        /// <summary>The same for each row of `vaults`, by its number. Two that would read alike have that number as an aside, such as `#169`.</summary>
        internal static Dictionary<string, (string Words, string Aside)> StoresOf(JsonNode vaults)
        {
            var rows = TacSimFeedWords.Rows(vaults).Where(row => row["vault_id"].IsNumber).ToList();
            var twice = new HashSet<string>(rows.GroupBy(Store).Where(alike => alike.Count() > 1).Select(alike => alike.Key));
            return rows.GroupBy(row => Plain(row, "vault_id")).ToDictionary(same => same.Key, same => (Store(same.First()), twice.Contains(Store(same.First())) ? "#" + same.Key : null));
        }

        /// <summary>The name of the port that the ship of a hold lies at, or null. Of no other store does a feed tell where it is.</summary>
        /// <param name="hulls">`hulls` of `port.fleet`.</param>
        internal static string PortOf(JsonNode vault, JsonNode hulls)
        {
            if (vault.Str("kind") != "hold" || !IsText(vault, "hull_id")) return null;
            var hull = TacSimFeedWords.Rows(hulls).Find(row => row.Str("hull_id") == vault.Str("hull_id"));
            return hull != null && hull.Str("berth_state") == "docked" && IsText(hull, "port_name") ? hull.Str("port_name") : null;
        }
    }
}
