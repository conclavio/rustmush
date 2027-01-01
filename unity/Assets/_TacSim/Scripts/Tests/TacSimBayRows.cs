using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>Rows of `bay` for tests. The twins of `bayRow` and `bayJob` in `heldFeeds.ts`.</summary>
    internal static class TacSimBayRows
    {
        private static JsonNode With(string json, string over)
        {
            var row = JsonNode.Parse(json);
            foreach (var entry in JsonNode.Parse($"{{{over}}}").AsObject()) row[entry.Key] = entry.Value;
            return row;
        }

        /// <summary>A job of a bay's quote. The kind is the first word of its selector.</summary>
        public static JsonNode Job(string selector, int credits, string over = "")
        {
            string[] words = selector.Split(':');
            return With($@"{{""selector"":""{selector}"",""target"":""{words[1]}"",""text"":""{words[0]} {words[1]}"",""job"":{{""kind"":""{words[0]}""}},
                ""needs_facility"":""carrier bay"",""cost_minor"":{credits}00,""cost_text"":""{credits}.00cr"",""part_minor"":0,""part_text"":""0.00cr"",
                ""duration_ic_secs"":1800,""can_order"":true,""order_blocked_text"":null,""fits"":null}}", over);
        }

        /// <summary>The row of a sound hull in a workshop, with these jobs in her quote.</summary>
        public static JsonNode Row(string over = "", params JsonNode[] jobs)
        {
            var row = With($@"{{""hull_id"":""#77"",""hull_name"":""Phoenix"",""mark"":""RIG-01"",""right"":{{""kind"":""title"",""text"":""title (everything)""}},
                ""facility"":{{""facility_id"":""#4"",""class"":""workshop"",""away"":false,""multiplier_permille"":1000}},""facility_blocked_text"":null,
                ""condition"":""operational"",""needs_repair"":{(jobs.Length > 0 ? "true" : "false")},""sections"":[],""components"":[],""magazines"":[],""last_order"":null,""bale"":null,
                ""quote"":{{""jobs"":[],""total"":null,""draws"":[],""bale_after"":null,""berth_cost_minor"":null}},
                ""can_order"":true,""order_blocked_text"":null,""can_cancel"":false,""cancel_blocked_text"":""That hull has no open order."",
                ""can_berth"":false,""berth_blocked_text"":""That hull is in the workshop already."",""stow_targets"":null,""scrap"":null,""bale_return"":null}}", over);
            foreach (var job in jobs) row["quote"]["jobs"].Add(job);
            return row;
        }
    }
}
