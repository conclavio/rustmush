#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>
    /// Frames of the works for pictures and tests. The recorded frame is of Stickney Yards. That of Ceres is made of it: without the recipes that only the
    /// heavy yard makes, and with the names of Ceres. The orders are made of the recorded one.
    /// </summary>
    internal static class WorksFrames
    {
        internal const string Ore = "metal_ore", OreLabel = "metal ore, run-of-mine", Carbon = "carbon_ore", CarbonLabel = "carbon ore, run-of-mine", Alloy = "structural_alloys", AlloyLabel = "structural alloy stock";
        internal const string NothingHeld = "That hold carries none of order {0}'s short bill goods.", NothingYet = "That order has nothing to collect yet.", TooFar = "That order is past half its work; it can no longer be canceled.";

        internal static JsonNode Industry(RecordedPortServer server) => server.Frames["port.industry"];

        /// <summary>The player and the ship are at Ceres, and so is the works that answers.</summary>
        internal static void AtCeres(RecordedPortServer server)
        {
            var frame = Industry(server);
            (frame["venue"], frame["port"], frame["port_name"]) = (Text("ceres"), Text("ceres_port"), Text("Ceres Freeport"));
            frame["facilities"]["yard"]["is_heavy_yard"] = JsonNode.FromBool(false);
            frame["recipes"]["yard"]["rows"].AsArray().RemoveAll(row => row.Bool("requires_heavy_yard"));
            WorksHas(server, Order(170));
        }

        /// <summary>The player is aboard at the berth of Ceres, where the works takes no order.</summary>
        internal static void Aboard(RecordedPortServer server)
        {
            FullHoldFeed.StepAboard(server.Frames["port.trade"]);
            var frame = Industry(server);
            foreach (string key in new[] { "venue", "port", "port_name" }) frame[key] = JsonNode.Null;
            frame["aboard_docked_port_name"] = Text("Ceres Freeport");
            frame["facilities"] = JsonNode.NewObject();
            foreach (var order in frame["orders"]["rows"].AsArray()) order["at_current_port"] = JsonNode.FromBool(false);
        }

        internal static void WorksHas(RecordedPortServer server, params JsonNode[] orders)
        {
            var frame = Industry(server);
            frame["orders"]["rows"] = JsonNode.NewArray();
            foreach (var order in orders) frame["orders"]["rows"].Add(order);
            frame["orders"]["total"] = JsonNode.FromLong(orders.Length);
            frame["open_contract_count"] = JsonNode.FromLong(orders.Count(order => order["closed"].IsNull && order.Bool("is_requester")));
        }

        /// <summary>An order of the player at Ceres that has all its materials and waits for a place.</summary>
        internal static JsonNode Order(int id, string recipe = "fittings", int runs = 1, string phase = "supplied", string says = "supplied, waiting for a slot", string front = "works", long fee = 26_500)
        {
            var order = RecordedPortServer.Sample("port_industry.json")["orders"]["rows"][0];
            order["bill"] = JsonNode.NewArray();
            Put(order, ("id", JsonNode.FromLong(id)), ("recipe", Text(recipe)), ("quantity", JsonNode.FromLong(runs)), ("phase", Text(phase)), ("phase_text", Text(says)), ("front", Text(front)),
                ("pinned_fee_minor", JsonNode.FromLong(fee)), ("venue", Text("ceres")), ("port", Text("ceres_port")), ("port_name", Text("Ceres Freeport")),
                ("can_deliver", JsonNode.FromBool(false)), ("deliver_blocked_text", Text(string.Format(NothingHeld, id))), ("can_buy", JsonNode.FromBool(false)));
            return order;
        }

        internal static JsonNode Put(JsonNode row, params (string Key, JsonNode Value)[] fields)
        {
            foreach (var (key, value) in fields) row[key] = value;
            return row;
        }

        internal static JsonNode Text(string words) => words == null ? JsonNode.Null : JsonNode.FromString(words);

        /// <summary>A missing good.</summary>
        /// <param name="offer">`open`, `unlisted` or `private`. Null: nobody sells it, and the server says <paramref name="why"/>.</param>
        /// <param name="minutes">How long a private offer stays from now.</param>
        internal static JsonNode Lack(string good, string label, int delivered, int required, string offer = null, long unitMinor = 600, int? units = null, string why = null, int brings = 0, int minutes = 9, string seller = "Freeport Works")
        {
            int some = units ?? required - delivered;
            string next = offer == null ? "null" : $@"{{""offer"":""{offer}"",""offer_expires_utc"":{(offer == "private" ? $"{292_535 + minutes * 60 + 30}" : "null")},""quantity"":{some},""seller_name"":""{seller}"",""total_minor"":{some * unitMinor},""total_text"":"""",""unit_minor"":{unitMinor},""unit_text"":""""}}";
            return JsonNode.Parse($@"{{""good"":""{good}"",""good_label"":""{label}"",""required"":{required},""delivered"":{delivered},""shortfall"":{required - delivered},""deliverable_units"":{brings},""next_purchase"":{next},
                ""can_buy"":{(offer == null ? "false" : "true")},""buy_blocked_text"":{(offer == null ? $@"""{why}""" : "null")}}}");
        }

        /// <summary>The order lacks these goods.</summary>
        internal static JsonNode Short(JsonNode order, params JsonNode[] lacks)
        {
            foreach (var lack in lacks) order["bill"].Add(lack);
            string says = string.Join("; ", lacks.Select(lack => $"{lack.Long("shortfall")} of {lack.Str("good_label")}"));
            bool brings = lacks.Any(lack => lack.Long("deliverable_units") > 0);
            return Put(order, ("phase", Text("booked")), ("phase_text", Text($"booked, short {says}")), ("can_deliver", JsonNode.FromBool(brings)), ("deliver_blocked_text", brings ? JsonNode.Null : Text(string.Format(NothingHeld, order.Long("id")))));
        }

        /// <summary>The work is over, and what it made lies there.</summary>
        internal static JsonNode Ready(JsonNode order, double freeGameDays, string blocked = null) => Put(order, ("phase", Text("delivered")), ("phase_text", Text("delivered, ready to collect")), ("can_collect", JsonNode.FromBool(blocked == null)), ("collect_blocked_text", Text(blocked)),
            ("can_cancel", JsonNode.FromBool(false)), ("cancel_blocked_text", Text("That order is already finished.")), ("storage_grace_remaining_ic_secs", JsonNode.FromLong((long)(freeGameDays * 86_400))));

        internal static JsonNode Running(JsonNode order, int done, int total, long forfeit = 12_000) => Put(order, ("phase", Text("running")), ("phase_text", Text($"running, {done} of {total} work units")), ("progress_units", JsonNode.FromLong(done)), ("total_units", JsonNode.FromLong(total)),
            ("can_cancel", JsonNode.FromBool(done * 2 <= total)), ("cancel_blocked_text", done * 2 <= total ? JsonNode.Null : Text(TooFar)), ("cancel_forfeit_minor", done * 2 <= total ? JsonNode.FromLong(forfeit) : JsonNode.Null));

        internal static JsonNode Closed(JsonNode order, string word) => Put(order, ("closed", Text(word)), ("phase", Text(word)), ("phase_text", Text(word)));

        /// <summary>Somebody else booked it for an organization that the player acts for.</summary>
        internal static JsonNode OfLarkline(JsonNode order, bool byThePlayer = false) => byThePlayer ? Put(order, ("beneficiary", JsonNode.Parse(@"{""kind"":""organization"",""id"":""30"",""name"":""Larkline""}")))
            : Put(order, ("beneficiary", JsonNode.Parse(@"{""kind"":""organization"",""id"":""30"",""name"":""Larkline""}")), ("is_requester", JsonNode.FromBool(false)), ("requester", JsonNode.Null));

        /// <summary>At the other port that has a works.</summary>
        internal static JsonNode AtStickney(JsonNode order) => Put(order, ("at_current_port", JsonNode.FromBool(false)), ("venue", Text("stickney")), ("port", Text("stickney_port")), ("port_name", Text("Stickney Yards")));

        /// <summary>The quest that has five runs of metal ore milled at Ceres, at one of its stages.</summary>
        internal static JsonNode Quest(string stage, int have = 0, int pending = 0, string market = "ceres", string recipe = "metals", int need = 5) => JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[
            {{""key"":""tacsim.quests.guided_onboarding/quest.dov_milling"",""title"":""Make your ore worth more"",""category"":""optional"",""turn_in_name"":""Dov Akintola"",""next_step"":""Have {need} runs of metal ore milled"",
             ""next_room_entry"":""room.c08_chandlery"",""next_room_name"":""Co-op Chandlery"",""checkpoints"":[
             {{""id"":""mill"",""title"":""Have {need} runs of metal ore milled"",""room_entry"":""room.c08_chandlery"",""checked"":false,""live_ready"":false,""also_rooms"":[],
              ""progress"":{{""have"":{have},""need"":{need},""pending"":{pending},""stage"":""{stage}""}},""objective"":{{""kind"":""works_order"",""market"":""{market}"",""recipe"":""{recipe}"",""runs"":{need}}}}}]}}]}}");

        /// <summary>The quest that has the Dray refitted as a prospector.</summary>
        internal static JsonNode RefitQuest() => JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[{""key"":""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",""title"":""Refit the Dray for Surface Mining"",
            ""category"":""guided"",""next_room_entry"":""room.c05_registry"",""next_room_name"":""Registry & Co-op Desk"",""checkpoints"":[{""id"":""refit_dray_p"",""title"":""Refit your Dray into a Dray-P prospector"",
            ""instructions"":""Empty the hold, then run +coop/refit prospector."",""checked"":false,""live_ready"":false,""objective"":{""kind"":""ship_refit""}}]}]}");

        /// <summary>The ship lies at Ceres, and this is what the Co-op says to both fits.</summary>
        internal static void Refit(RecordedPortServer server, string unit, string shipClass, string toProspector, string toStandard)
        {
            var hull = server.Frames["port.fleet"]["hulls"]["rows"][0];
            JsonNode One(string to, string why) => RecordedPortServer.Object(("to", Text(to)), ("can_refit", JsonNode.FromBool(why == null)), ("refit_blocked_text", Text(why)));
            var choices = JsonNode.NewArray();
            choices.Add(One("prospector", toProspector));
            choices.Add(One("standard", toStandard));
            Put(hull, ("hull_name", Text("Salt Moth")), ("mark", Text("FPC-D-0401")), ("unit", Text(unit)), ("class", Text(shipClass)), ("port_name", Text("Ceres Freeport")), ("refit", choices));
        }
    }
}
#endif
