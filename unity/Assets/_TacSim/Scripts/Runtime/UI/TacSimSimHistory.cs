using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The last matches of the simulator center, or the last runs in the bay of a ship, from `simulator_history` of
    /// `port.trade` (doc 53 unit CL.52): what `SIM HISTORY` tells where the player stands. The twins are `simHistory` in
    /// `tradeFeeds.ts` and `matches.rs` of the terminal, and all three say the same.
    /// </summary>
    internal static class TacSimSimHistory
    {
        public const string Feed = "port.trade";
        public const string Section = "simulator_history";

        public readonly struct Row
        {
            /// <summary>What `SIM HISTORY` tells of it, in one line for a rich text label.</summary>
            public readonly string Line;
            /// <summary>Not offered for a run in a ship's own simulator, which keeps no replay.</summary>
            public readonly PortGateButton Replay;
            public readonly string ReplayCommand;

            public Row(string line, PortGateButton replay, string replayCommand)
            {
                Line = line;
                Replay = replay;
                ReplayCommand = replayCommand;
            }
        }

        private static bool IsNull(JsonNode section, string key) => section.ContainsKey(key) && section[key].IsNull;

        private static bool InShip(JsonNode section) => section != null && IsNull(section, "matches") && !IsNull(section, "runs");

        public static string TitleOf(JsonNode section) => InShip(section) ? "Last runs" : "Last matches";

        private static List<JsonNode> ListOf(JsonNode section) => section?[InShip(section) ? "runs" : "matches"].AsArray();

        /// <summary>The newest first, and none while there is no list.</summary>
        public static List<Row> RowsOf(JsonNode section) =>
            (ListOf(section) ?? new List<JsonNode>()).ConvertAll(InShip(section) ? new Converter<JsonNode, Row>(RunRow) : MatchRow);

        /// <summary>The line that stands beside the rows, or null: why there are none, or that they may be old. Plain text.</summary>
        public static string ListLine(PortSectionView view)
        {
            if (view.Notice != null) return view.Notice;
            var rows = ListOf(view.Data);
            if (rows == null) return TacSimFeedWords.UnknownList;
            if (rows.Count > 0) return null;
            return InShip(view.Data) ? "No completed runs logged yet." : "The center has no finished match on record.";
        }

        private static Row MatchRow(JsonNode row)
        {
            string id = TacSimFeedWords.Of(row, "match_id");
            // A skirmish has no tag, and neither has a match whose record does not say.
            string mode = !row.ContainsKey("mode") ? " [mode unknown]"
                : row["mode"].IsNull || row.Str("mode") == "skirmish" ? string.Empty
                : $" [{TacSimFeedWords.Of(row, "mode")}]";
            string flew = row["you_flew"].Kind != JsonKind.Bool ? " · you flew: unknown" : row.Bool("you_flew") ? " · you flew" : string.Empty;
            string ended = row["ended_utc"].IsNumber
                ? DateTimeOffset.FromUnixTimeSeconds(row.Long("ended_utc")).UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC"
                : TacSimFeedWords.Unknown;
            string line = $"#{id} · {TacSimFeedWords.Of(row, "outcome_text")}{mode} · {TimeOf(row, "arena_ms")} · " +
                $"{TacSimFeedWords.Of(row, "red_count")} v {TacSimFeedWords.Of(row, "blue_count")} · {ended}{flew}";
            // Without its number there is nothing to ask for.
            var gate = PortGateButton.From(row["match_id"].IsNumber ? row : JsonNode.NewObject(), "can_replay");
            return new Row(line, gate, $"sim replay {id}");
        }

        private static Row RunRow(JsonNode row)
        {
            string score = IsNull(row, "score") ? "not scored" : $"{TacSimFeedWords.Of(row, "score")} pts";
            return new Row($"{TacSimFeedWords.Of(row, "label")} — {TacSimFeedWords.Of(row, "outcome")} · {TimeOf(row, "elapsed_ms")} · {score}", default, string.Empty);
        }

        /// <summary>`4 m 32 s`, as the server says it.</summary>
        private static string TimeOf(JsonNode row, string key)
        {
            if (!row[key].IsNumber) return TacSimFeedWords.Unknown;
            long secs = Math.Max(0, row.Long(key)) / 1000;
            string text = $"{secs % 60} s";
            if (secs >= 60) text = $"{secs % 3600 / 60} m {text}";
            return secs >= 3600 ? $"{secs / 3600} h {text}" : text;
        }
    }
}
