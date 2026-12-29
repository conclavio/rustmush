using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// How the windows put a row of a feed into words. A field that is not there is unknown, and that is never zero and
    /// never "no" (docs/interface/08-panel-feeds.md).
    /// </summary>
    internal static class TacSimFeedWords
    {
        public const string Unknown = "unknown";
        private static readonly List<JsonNode> NoRows = new List<JsonNode>();

        /// <summary>
        /// A field for a rich text label. <paramref name="whenNull"/> stands for a value that the server sent as `null`:
        /// it does not apply, or it is not for this player.
        /// </summary>
        public static string Of(JsonNode row, string key, string whenNull = "none")
        {
            if (!row.ContainsKey(key)) return Unknown;
            return row[key].IsNull ? whenNull : MushProtocol.EscapeUnityRichText(row[key].AsString(Unknown));
        }

        /// <summary>The rows of a list, and none while there is no list.</summary>
        public static List<JsonNode> Rows(JsonNode list) => list?["rows"].AsArray() ?? NoRows;

        /// <summary>The same for a list that can be a plain array.</summary>
        public static List<JsonNode> PlainRows(JsonNode list) => (list.IsArray ? list.AsArray() : list["rows"].AsArray()) ?? NoRows;

        public const string UnknownList = "What is in this list is unknown.";

        /// <summary>
        /// The line that stands in a list beside its rows, or null: that it loads, was refused or got no answer, that it is
        /// empty, or that the game sent only a part of it. Plain text.
        /// </summary>
        public static string ListLine(PortSectionView view, string empty)
        {
            if (view.Notice != null) return view.Notice;
            var rows = view.Data["rows"].AsArray();
            if (rows == null) return UnknownList;
            return CutLine(view.Data) ?? (rows.Count == 0 ? empty : null);
        }

        /// <summary>What a list that the server cut leaves out, or null for a whole one.</summary>
        public static string CutLine(JsonNode list)
        {
            if (!list.Bool("truncated")) return null;
            return list["total"].IsNumber
                ? $"{Math.Max(0, list.Long("total") - Rows(list).Count)} more not shown."
                : "There are more, which are not shown.";
        }

        /// <summary>The unit of a good in words. The code of a unit is never shown.</summary>
        public static string UnitWord(string unit) =>
            string.IsNullOrWhiteSpace(unit) ? "t" : unit == "crew_day" ? "crew-days" : unit.Replace('_', ' ');

        /// <summary>`70.00cr/t` or `300.00cr each`.</summary>
        public static string Rate(string price, string unit) => unit == "each" ? $"{price} each" : $"{price}/{unit}";

        /// <summary>`51 t`, `1 case` or `10 cases`; a good that is counted by itself is `3`.</summary>
        public static string Amount(long quantity, string unit)
        {
            if (unit == "each") return $"{quantity}";
            string word = UnitWord(unit);
            if (quantity == 1) return $"1 {(word == "crew-days" ? "crew-day" : word)}";
            return $"{quantity} {(word == "box" ? "boxes" : word == "case" || word == "canister" || word == "round" ? word + "s" : word)}";
        }

        /// <summary>`30t`, or `108 cases` of a good that is not counted by the tonne.</summary>
        public static string GoodAmount(string good, long quantity)
        {
            string unit = TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : "t";
            return unit == "t" ? $"{quantity}t" : Amount(quantity, unit);
        }

        /// <summary>How long ago, as the server says it: 42s, 5m, 3h, 2d.</summary>
        public static string Ago(JsonNode at, long nowUtc)
        {
            if (!at.IsNumber) return Unknown;
            long seconds = Math.Max(0, nowUtc - at.AsLong());
            if (seconds < 60) return $"{seconds}s";
            if (seconds < 3600) return $"{seconds / 60}m";
            return seconds < 86_400 ? $"{seconds / 3600}h" : $"{seconds / 86_400}d";
        }

        /// <summary>A word of the server as the first of a sentence or a label.</summary>
        public static string Capital(string word) =>
            string.IsNullOrEmpty(word) ? string.Empty : char.ToUpperInvariant(word[0]) + word.Substring(1);
    }
}
