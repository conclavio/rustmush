using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Gives the windows what `port.fleet` `hulls` would send of the ship that the player commands, for tests without a
    /// server. The twin is `web/src/lib/fixtures/hulls.ts`.
    /// </summary>
    internal static class HullsFeed
    {
        /// <summary>The `hulls` of a sample file, with the values of <paramref name="set"/> put into it and those of <paramref name="drop"/> taken out.</summary>
        public static PortSectionView Sampled(string file, JsonNode set = null, JsonNode drop = null)
        {
            var frame = RecordedPortServer.Sample($"{file}.json");
            foreach (var change in set?.AsObject() ?? new System.Collections.Generic.Dictionary<string, JsonNode>()) At(frame, change.Key, out string key)[key] = change.Value;
            foreach (var pointer in drop?.AsArray() ?? new System.Collections.Generic.List<JsonNode>()) At(frame, pointer.AsString(), out string key).AsObject().Remove(key);
            return Of(frame["hulls"], frame);
        }

        private static JsonNode At(JsonNode node, string pointer, out string last)
        {
            var keys = pointer.Split('/').Skip(1).ToList();
            last = keys.Last();
            foreach (string key in keys.Take(keys.Count - 1)) node = node.IsArray ? node.AsArray()[int.Parse(key)] : node[key];
            return node;
        }

        private static PortSectionView Of(JsonNode hulls, JsonNode frame) => new PortSectionView(PortSectionState.Data, hulls, frame);

        /// <summary>The section with this plan, or with none.</summary>
        public static PortSectionView With(JsonNode plan = null)
        {
            var ship = JsonNode.Parse(@"{ ""hull_id"": ""#99"", ""hull_name"": ""Starling"", ""is_commanded"": true, ""can_order"": true, ""order_blocked_text"": null, ""orders_plan"": null }");
            if (plan != null) ship["orders_plan"] = plan;
            return Of(BookFeed.List(ship), JsonNode.Parse(@"{ ""now_utc"": 1000 }"));
        }

        /// <summary>A plan with these steps, of which the first is next. <paramref name="finished"/> more are over.</summary>
        public static JsonNode Plan(string state, int finished, params JsonNode[] steps)
        {
            for (int i = 0; i < steps.Length; i++)
            {
                steps[i]["position"] = JsonNode.FromLong(finished + i + 1);
                steps[i]["move_min"] = JsonNode.FromLong(1);
                steps[i]["move_max"] = JsonNode.FromLong(finished + steps.Length);
            }
            string id = steps.Length > 0 ? steps[0]["id"].ToJson() : "null";
            string next = state == "running" ? "next_tick" : state;
            var plan = JsonNode.Parse($@"{{
                ""record_unreadable"": false, ""rev"": 3, ""state"": ""{state}"", ""hold"": {{ ""step_id"": {id}, ""reason"": ""The hold is full."", ""retry"": false }},
                ""forecasts_from_utc"": null, ""can_pause"": true, ""pause_blocked_text"": null, ""can_resume"": {(state == "running" ? "false" : "true")}, ""resume_blocked_text"": null,
                ""max_step_count"": 16, ""unfinished_step_count"": {steps.Length}, ""total_step_count"": {finished + steps.Length},
                ""next_due"": {{ ""step_id"": {id}, ""state"": ""{next}"", ""due_utc"": null, ""waits_for"": null, ""text"": ""order {id}."" }} }}");
            plan["steps"] = BookFeed.List(steps);
            return plan;
        }

        /// <summary>One step that can be edited, at the market <paramref name="venue"/>. <paramref name="what"/> is an object without its braces.</summary>
        public static JsonNode Step(int id, string summary, string what, string venue = null, string state = "pending")
        {
            string at = venue == null ? "null" : $@"""{venue}""";
            return JsonNode.Parse($@"{{ ""id"": {id}, ""summary"": ""{summary}"", ""what"": {{ {what} }}, ""venue"": {at}, ""port_name"": {at}, ""state"": ""{state}"", ""forecast"": null,
                ""can_strike"": true, ""strike_blocked_text"": null, ""can_skip"": true, ""skip_blocked_text"": null, ""can_move"": true, ""move_blocked_text"": null }}");
        }

        public static string Buy(string good, int qty, string limit = "null") => $@"""kind"": ""buy"", ""good"": ""{good}"", ""qty"": {qty}, ""max_unit_price_minor"": {limit}";
        /// <param name="qty">A number, or `"all"` with its quotes.</param>
        public static string Sell(string good, string qty = @"""all""", string limit = "null") => $@"""kind"": ""sell"", ""good"": ""{good}"", ""qty"": {qty}, ""min_unit_price_minor"": {limit}";
        public static string Depart(string venue) => $@"""kind"": ""depart"", ""to"": {{ ""port"": ""{venue}_port"", ""venue"": ""{venue}"", ""port_name"": ""{venue}"" }}";
        public const string Stop = @"""kind"": ""stop""";

        public static TacSimSailingPlan Read(string state, params JsonNode[] steps) => TacSimSailingPlan.Read(With(Plan(state, 0, steps)));
    }
}
