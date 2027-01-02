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
            // The recorded ship is a Dray, whose hold takes no ore. One that has ore aboard is another ship.
            if (lots.Any(lot => World.TacSimReference.HasGood(lot.Str("good")) && World.TacSimReference.Text("goods", lot.Str("good"), "stowage") == "stow.ore")) Accepts(trade, "stow.bulk", "stow.ore", "stow.propellant", "stow.provisions");
        }

        /// <summary>The kinds of stowage that the ship takes.</summary>
        public static void Accepts(JsonNode trade, params string[] kinds)
        {
            var accepts = trade["ship"]["stowage"]["accepts"] = JsonNode.NewArray();
            foreach (string kind in kinds) accepts.Add(JsonNode.FromString(kind));
        }

        /// <summary>What the server says while sales of the player have to settle first, and that ends by itself.</summary>
        public const string TooManySales = "That buyer is still settling your last sales, so nothing was sold. Sell more in a minute or two.";

        /// <summary>The bid of the port for a good, as the hold names it. <paramref name="blocked"/> is why the server takes no sale now.</summary>
        public static string Bid(int listing, long priceMinor, int takes, string blocked = null, bool waits = false, long? netMinor = null) =>
            $@"{{""can_sell"":{(blocked == null ? "true" : "false")},""sell_blocked_text"":{(blocked == null ? "null" : JsonNode.FromString(blocked).ToJson())},""sell_waits"":{(waits ? "true" : "false")},
                ""listing"":{listing},""unit_price_minor"":{priceMinor},""price_text"":""{priceMinor / 100}.{priceMinor % 100:00}cr"",""qty"":{takes},""net_unit_minor"":{netMinor ?? priceMinor}}}";

        /// <summary>A good of the real table in the hold, with what a unit cost, or null for a cost that nobody knows.</summary>
        /// <param name="loose">How much of it can be moved, or all.</param>
        /// <param name="goingOut">How much of it is sold already.</param>
        public static JsonNode Held(string good, int quantity, long? costMinor, string bidHere = "null", int? loose = null, int goingOut = 0, string source = null)
        {
            var row = World.TacSimReference.At("goods", good);
            var lot = Lot(good, row.Str("label"), quantity, source ?? (costMinor == null ? "unknown" : "purchased"), bidHere);
            bool isPart = row.Str("class") == "part";
            lot["category"] = JsonNode.FromString(row.Str("class"));
            lot["unit"] = JsonNode.FromString(row.Str("unit"));
            lot["movable_qty"] = JsonNode.FromLong(loose ?? (isPart ? 0 : quantity));
            lot["handing_over_qty"] = JsonNode.FromLong(goingOut);
            lot["reference_minor"] = JsonNode.FromLong(row.Long("reference_minor"));
            foreach (string measure in new[] { "mass_kg", "volume_l" })
            {
                lot[$"unit_{measure}"] = JsonNode.FromLong(row.Long(measure));
                lot[$"total_{measure}"] = JsonNode.FromLong(row.Long(measure) * quantity);
            }
            if (costMinor is { } cost) (lot["avg_cost_minor"], lot["total_cost_minor"]) = (JsonNode.FromLong(cost), JsonNode.FromLong(cost * quantity));
            return lot;
        }

        /// <summary>The hold of the board Exchange-hold: a gain, a loss, a cost that is not known, and a lot that nobody here buys.</summary>
        public static JsonNode[] FourLots() => new[]
        {
            Held("industrial_parts", 20, 52_000, Bid(18, 60_000, 5_166)), Held("volatiles", 10, 10_000, Bid(31, 9_700, 400)), Held("carbon_ore", 18, null, Bid(3, 5_000, 120)), Held("metals", 3, 20_000),
        };

        /// <summary>Twelve lots with everything that the hold can say of one. The quests are <see cref="ThreeWants"/>.</summary>
        public static JsonNode[] TwelveLots() => new[]
        {
            Held("industrial_parts", 20, 52_000, Bid(18, 60_000, 5_166), goingOut: 5), Held("metals", 35, 20_000), Held("metal_ore", 51, 0, Bid(1, 7_000, 24), source: "mined"),
            Held("carbon_ore", 18, 4_000, Bid(3, 5_000, 120), source: "mixed"), Held("structural_alloys", 12, 45_000, Bid(8, 52_000, 7_000, "Ceres Freeport does not let you trade this good, so nothing was sold.")),
            Held("strategic_ore", 9, 80_000, Bid(5, 60_000, 12, TooManySales, waits: true)), Held("volatiles", 10, 10_000, Bid(31, 9_700, 400), loose: 6), Held("tacsim.part.weapon.autocannon_30", 2, 400_000, Bid(7, 420_000, 1)),
            Held("survey_rover", 1, null, Bid(9, 30_000, 1)), Held("star_iron_ore", 10, null, loose: 0), Held("ammo_missile", 40, 150_000), Held("boot_clay_ore", 8, null, goingOut: 8),
        };

        /// <summary>One quest wants the metals sold at Stickney, one the metal ore in the works here, and one the carbon ore sold here.</summary>
        public static JsonNode ThreeWants()
        {
            var quests = Quest();
            var delivery = quests["active"][0]["checkpoints"][1]["objective"];
            (delivery["origin"], delivery["destination"]) = (JsonNode.FromString("ceres"), JsonNode.FromString("stickney"));
            quests["active"].Add(JsonNode.Parse(@"{""key"":""tacsim.quests.guided_onboarding/quest.guide_06"",""title"":""Work for the works"",""category"":""guided"",""checkpoints"":[
                {""id"":""mill_ore"",""title"":""Mill 5 runs of ore"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""works_order"",""market"":""ceres"",""recipe"":""metals"",""runs"":5}},
                {""id"":""sell_carbon_ore"",""title"":""Sell carbon ore"",""checked"":false,""live_ready"":false,""objective"":{""kind"":""market_sale"",""market"":""ceres"",""commodity"":""carbon_ore"",""quantity"":1}}]}"));
            return quests;
        }

        /// <summary>She lies at Ceres and can clear for these ports, so each buyer there is a link.</summary>
        public static void ClearsFor(RecordedPortServer server, params string[] ports)
        {
            var passage = server.Frames[Net.PortFeedStore.PassageFeed];
            passage["from"] = JsonNode.Parse(@"{""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""venue"":""ceres""}");
            passage["aboard_docked_port_name"] = JsonNode.FromString("Ceres Freeport");
            passage["destinations"] = JsonNode.NewArray();
            foreach (string port in ports)
                passage["destinations"].Add(JsonNode.Parse($@"{{""venue"":""{port}"",""port"":""{port}_port"",""port_name"":""{World.TacSimReference.PortName(port)}"",""is_site"":false,""about"":null,""via_options"":[]}}"));
        }

        /// <summary>The player is aboard at the berth, where nothing has a price but what the bulletin says.</summary>
        public static void StepAboard(JsonNode trade)
        {
            foreach (string key in new[] { "venue", "port_name", "locker" }) trade[key] = JsonNode.Null;
            trade["aboard_docked_port"] = JsonNode.FromString("Ceres Freeport");
            trade["listings"] = JsonNode.NewArray();
            trade["next_after"] = JsonNode.Null;
            foreach (var lot in trade["ship"]["stowage"]["items"].AsArray()) lot["bid_here"] = JsonNode.Null;
            foreach (var good in trade["market_bulletins"]["by_good"].AsObject())
                foreach (var quote in good.Value.AsArray()) quote["is_current_port"] = JsonNode.FromBool(false);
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
