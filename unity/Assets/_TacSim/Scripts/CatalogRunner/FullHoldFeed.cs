#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Linq;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>
    /// What `port.trade` sends a pilot whose chartered hold is full of ore while their quest wants metals, for the tests and the
    /// pictures. The bids for the ores are on the second page of the board, and the goods name them (`bid_here`).
    /// </summary>
    internal static class FullHoldFeed
    {
        public const string StaysAboard = "Cargo on a Co-op charter is sold from the ship, so the Co-op gets its share. It cannot go into a locker.";
        public const string OreBid = @"{""listing"":1,""unit_price_minor"":7000,""price_text"":""70.00cr"",""qty"":240,""net_unit_minor"":7000}";

        /// <summary>One good in the hold. <paramref name="bidHere"/> is null for a server that does not say.</summary>
        public static JsonNode Lot(string good, string label, int tonnes, string source, string bidHere)
        {
            var lot = JsonNode.Parse($@"{{""good"":""{good}"",""label"":""{label}"",""category"":""ore"",""unit"":""t"",""stowage"":""stow.bulk"",""qty"":{tonnes},""movable_qty"":{tonnes},
                ""unit_mass_kg"":1000,""unit_volume_l"":400,""total_mass_kg"":{tonnes * 1000},""total_volume_l"":{tonnes * 400},""reference_minor"":7000,""note"":"""",
                ""avg_cost_minor"":null,""avg_cost_text"":null,""total_cost_minor"":null,""total_cost_text"":null,""cost_source"":""{source}""}}");
            if (bidHere != null) lot["bid_here"] = JsonNode.Parse(bidHere);
            return lot;
        }

        /// <summary>51 t of metal ore and 35 t of metals in a hold of 86 t, and 5230 credits.</summary>
        public static void Fill(RecordedPortServer server)
        {
            var trade = server.Frames["port.trade"];
            trade["balance_minor"] = JsonNode.FromLong(523_051);
            trade["balance_text"] = JsonNode.FromString("5230.51cr");
            Load(trade, 86, Lot("metal_ore", "metal ore, run-of-mine", 51, "mined", OreBid), Lot("metals", "metal concentrate", 35, "unknown", "null"));
            var stowage = trade["ship"]["stowage"];
            stowage["stays_aboard"] = JsonNode.FromString(StaysAboard);
            stowage["tank_kg"] = JsonNode.FromLong(78_000);
            stowage["stores_days"] = JsonNode.FromLong(117);

            var more = trade.Clone();
            var rows = JsonNode.NewArray();
            foreach (var (id, good, label, wanted, price) in new[] { (3, "strategic_ore", "strategic ore, run-of-mine", 200, 750), (2, "ice_ore", "ice ore, run-of-mine", 229, 32), (1, "metal_ore", "metal ore, run-of-mine", 240, 70) })
            {
                var row = trade["listings"].AsArray().First(one => one.Str("side") == "bid").Clone();
                row["id"] = JsonNode.FromLong(id);
                row["good"] = JsonNode.FromString(good);
                row["good_label"] = JsonNode.FromString(label);
                row["available_qty"] = row["wanted_qty"] = JsonNode.FromLong(wanted);
                row["unit_price_minor"] = row["net_unit_minor"] = JsonNode.FromLong(price * 100);
                row["price_text"] = JsonNode.FromString($"{price}.00cr");
                rows.Add(row);
            }
            more["listings"] = rows;
            more["next_after"] = JsonNode.Null;
            server.Frames["port.trade after"] = more;
        }

        /// <summary>What is in the hold, and how much it takes.</summary>
        public static void Load(JsonNode trade, int limit, params JsonNode[] lots)
        {
            var stowage = trade["ship"]["stowage"];
            stowage["items"] = JsonNode.NewArray();
            foreach (var lot in lots) stowage["items"].Add(lot);
            stowage["cargo_kg"] = JsonNode.FromLong(lots.Sum(lot => lot.Long("total_mass_kg")));
            stowage["cargo_l"] = JsonNode.FromLong(lots.Sum(lot => lot.Long("total_volume_l")));
            stowage["cargo_limit_kg"] = JsonNode.FromLong(limit * 1000L);
        }

        /// <summary>The quest that wants the metals bought here and sold at Stickney.</summary>
        public static JsonNode Quest() => JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[{
            ""key"":""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",""title"":""Metals Down the Corridor"",""category"":""guided"",
            ""giver_name"":""Ilse Oduya-Brandt"",""turn_in_name"":""Jonas Achterberg-Nkemelu"",""next_step"":""Buy 60 tonnes of metals at Ceres Exchange Hall"",
            ""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[
            {""id"":""buy_metals"",""title"":""Buy 60 tonnes of metals at Ceres Exchange Hall"",""instructions"":"""",""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall"",
             ""checked"":false,""live_ready"":false,""objective"":{""kind"":""market_purchase"",""commodity"":""metals"",""quantity"":60}},
            {""id"":""deliver_metals"",""title"":""Deliver 60 tonnes of metals to Stickney Yards and sell them"",""instructions"":"""",""room_entry"":""room.p08_exchange"",""room_name"":""Materials Exchange"",
             ""checked"":false,""live_ready"":false,""objective"":{""kind"":""trade"",""commodity"":""metals"",""quantity"":60}}]}]}");
    }
}
#endif
