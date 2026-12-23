using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;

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

        /// <summary>
        /// The line that stands in a list beside its rows, or null: that it loads, was refused or got no answer, that it is
        /// empty, or that the game sent only a part of it. Plain text. <paramref name="shown"/> is how many rows of it the
        /// window draws, when that is not all of them.
        /// </summary>
        public static string ListLine(PortSectionView view, string empty, int? shown = null)
        {
            if (view.Notice != null) return view.Notice;
            var rows = view.Data["rows"].AsArray();
            if (rows == null) return "What is in this list is unknown.";
            if (view.Data.Bool("truncated")) return $"This list has {Of(view.Data, "total", Unknown)} rows. The game sent the first {rows.Count}.";
            return (shown ?? rows.Count) == 0 ? empty : null;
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
