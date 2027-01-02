#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>
    /// Frames of the prices, the listings and the lots for pictures and tests. The recorded answer of `port.finance` is of Stickney Yards and that of `port.trade`
    /// of Ceres Freeport. Here both are of Ceres, or the board and the book would speak of two ports. The shared samples are not changed.
    /// </summary>
    internal static class PricesFrames
    {
        internal const string Alloy = "structural_alloys", AlloyLabel = "structural alloy stock", Ice = "volatiles", MyLot = "lot#1459b1d360093774", Metals = "lot#331fd6009a6f598b", MetalsToo = "lot#6790e1917546a4e6";
        private const long Week = 604_800L;

        internal static JsonNode Finance(RecordedPortServer server) => server.Frames["port.finance"];
        internal static JsonNode Trade(RecordedPortServer server) => server.Frames["port.trade"];

        internal static JsonNode Num(long value) => JsonNode.FromLong(value);
        internal static JsonNode Text(string words) => words == null ? JsonNode.Null : JsonNode.FromString(words);
        internal static JsonNode Yes(bool on) => JsonNode.FromBool(on);

        internal static JsonNode Put(JsonNode row, params (string Key, JsonNode Value)[] fields)
        {
            foreach (var (key, value) in fields) row[key] = value;
            return row;
        }

        internal static JsonNode List(params JsonNode[] rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            return RecordedPortServer.Object(("rows", list), ("total", Num(rows.Length)), ("truncated", Yes(false)));
        }

        internal static JsonNode RowOf(RecordedPortServer server, string section, string good) => Finance(server)[section]["rows"].AsArray().First(row => row.Str("good") == good);
        internal static JsonNode RowOf(RecordedPortServer server, string section, int at) => Finance(server)[section]["rows"].AsArray()[at];

        internal static JsonNode AtPort(JsonNode row, bool isCeres) =>
            Put(row, ("venue", Text(isCeres ? "ceres" : "stickney")), ("port", Text(isCeres ? "ceres_port" : "stickney_port")), ("port_name", Text(isCeres ? "Ceres Freeport" : "Stickney Yards")));

        /// <summary>The book, the past prices and the own rows are of Ceres, and the board there has the offers of the book and no further page.</summary>
        internal static void AtCeres(RecordedPortServer server)
        {
            var finance = AtPort(Finance(server), true);
            foreach (string section in new[] { "my_listings", "my_orders", "my_sales" })
                foreach (var row in finance[section]["rows"].AsArray()) AtPort(row, true);
            foreach (var row in finance["market_history"]["rows"].AsArray()) row["venue"] = Text("ceres");
            var trade = Trade(server);
            trade["next_after"] = JsonNode.Null;
            Fresh(server);
            var board = trade["listings"].AsArray();
            board.RemoveAll(row => row.Str("good") == Alloy);
            board.Add(Offer(73, "ask", Alloy, AlloyLabel, 6_989, 45_000));
            board.Add(Put(Offer(88, "ask", Alloy, AlloyLabel, 20, 30_000, "person"), ("is_exact_lot", Yes(true)), ("grade", Num(4))));
            board.Add(Offer(74, "bid", Alloy, AlloyLabel, 10, 44_900));
        }

        /// <summary>The bulletin is twelve minutes old, in real time. The recorded one is so old that the client asks for another as soon as the page opens.</summary>
        private static void Fresh(RecordedPortServer server) => Trade(server)["market_bulletins"]["published_ic_secs"] = Num(Finance(server).Long("now_ic") - 12L * 60L * 24L);

        /// <summary>A row of the board.</summary>
        /// <param name="netMinor">Of a bid: what is left to the seller. Null for all of it.</param>
        internal static JsonNode Offer(int id, string side, string good, string label, int quantity, long minor, string party = "house", long? netMinor = null) => JsonNode.Parse(
            $@"{{""available_qty"":{quantity},""funded"":true,""good"":""{good}"",""good_label"":""{label}"",""grade"":0,""id"":{id},""is_exact_lot"":false,""is_personal"":{(party == "house" ? "false" : "true")},""is_private"":false,
                ""net_unit_minor"":{(side == "bid" ? (netMinor ?? minor).ToString() : "null")},""party"":""{party}"",""price_text"":""{minor / 100}.{minor % 100:00}cr"",""shop"":null,""side"":""{side}"",""supply_kind"":""{(side == "bid" ? "wanted" : "stock")}"",
                ""unit_price_minor"":{minor},""vendor_name"":""{(party == "house" ? "Freeport Works" : "Vex")}"",""wanted_qty"":null}}");

        /// <summary>A price in the book.</summary>
        internal static JsonNode Ask(long minor, long quantity, int listings = 1, int? grade = null) => JsonNode.Parse($@"{{""cumulative_qty"":{quantity},""grade"":{grade?.ToString() ?? "null"},""listing_count"":{listings},""price_text"":""{minor / 100}.{minor % 100:00}cr"",""qty"":{quantity},""unit_price_minor"":{minor}}}");
        internal static JsonNode Lot(long minor, long quantity, int? grade = null) => JsonNode.Parse($@"{{""grade"":{grade?.ToString() ?? "null"},""price_text"":""{minor / 100}.{minor % 100:00}cr"",""qty"":{quantity},""unit_price_minor"":{minor}}}");
        internal static JsonNode Bid(long minor, long quantity, long netMinor, int listings = 1, long more = 0) => JsonNode.Parse($@"{{""cumulative_qty"":{quantity},""funded_qty"":{quantity},""listing_count"":{listings},""net_unit_minor"":{netMinor},""price_text"":""{minor / 100}.{minor % 100:00}cr"",""unfunded_qty"":{more},""unit_price_minor"":{minor}}}");

        internal static JsonNode Book(string good, string label, JsonNode asks, JsonNode lots, JsonNode bids, long? last = null, long traded = 0) => RecordedPortServer.Object(
            ("good", Text(good)), ("good_label", Text(label)), ("asks", asks), ("whole_lots", lots), ("bids", bids), ("last_trade_minor", last == null ? JsonNode.Null : Num(last.Value)), ("traded_minor", Num(traded)));

        /// <summary>A kept week, so many weeks of the game before this one. Null is a price that nobody has kept.</summary>
        internal static JsonNode Kept(long week, long? ask, long? bid) => JsonNode.Parse($@"{{""start_ic"":{week * Week},""ask_minor"":{ask?.ToString() ?? "null"},""bid_minor"":{bid?.ToString() ?? "null"}}}");

        /// <summary>
        /// **Invented:** 24 weeks of the alloy, as board 10b-1 has them, with three in which no house bought it. The recorded world is one week old. It is this week of the
        /// game then, in this one answer.
        /// </summary>
        internal static void Invent24Weeks(RecordedPortServer server)
        {
            AtCeres(server);
            int[] asks = { 462, 462, 460, 458, 458, 455, 452, 452, 450, 448, 446, 444, 440, 440, 442, 445, 447, 450, 452, 452, 450, 450, 450, 450 };
            int[] bids = { 441, 441, 440, 438, 0, 0, 0, 436, 438, 440, 440, 438, 432, 430, 434, 438, 440, 444, 446, 447, 447, 448, 449, 449 };
            var periods = JsonNode.NewArray();
            for (int i = 0; i < asks.Length; i++) periods.Add(Kept(i, asks[i] * 100L, bids[i] == 0 ? (long?)null : bids[i] * 100L));
            Put(RowOf(server, "market_history", Alloy), ("periods", periods), ("period_count", Num(asks.Length)));
            Finance(server)["now_ic"] = Num(23L * Week + 200_000L);
            Fresh(server);
        }

        /// <summary>A listing of the player or of an organization.</summary>
        internal static JsonNode Mine(RecordedPortServer server, int id, string side, string good, string label, long quantity, long minor, params (string Key, JsonNode Value)[] more) => Put(Put(RecordedPortServer.Sample("port_finance.json")["my_listings"]["rows"].AsArray()[0].Clone(),
            ("id", Num(id)), ("side", Text(side)), ("good", Text(good)), ("good_label", Text(label)), ("quantity", Num(quantity)), ("unit_price_minor", Num(minor)), ("price_text", Text($"{minor / 100}.{minor % 100:00}cr")), ("grade", side == "bid" ? JsonNode.Null : Num(0)),
            ("venue", Text("ceres")), ("port", Text("ceres_port")), ("port_name", Text("Ceres Freeport"))), more);

        internal static (string, JsonNode)[] OfLarkline => new[] { ("is_personal", Yes(false)), ("organization_id", Num(30)), ("organization_name", Text("Larkline")) };
        internal static (string, JsonNode)[] NotOpen(bool canWithdraw) => new[] { ("is_open", Yes(false)), ("expires_utc", JsonNode.Null), ("can_withdraw", Yes(canWithdraw)), ("withdraw_blocked_text", canWithdraw ? JsonNode.Null : Text("A buyer has paid for that one. It goes out by itself.")) };

        internal static JsonNode Order(RecordedPortServer server, int id, long quantity, long minor, bool isCeres = true, string state = "open") => AtPort(Put(RecordedPortServer.Sample("port_finance.json")["my_orders"]["rows"].AsArray()[0].Clone(),
            ("id", Num(id)), ("state", Text(state)), ("quantity", Num(quantity)), ("unit_price_minor", Num(minor)), ("total_minor", Num(quantity * minor)), ("total_text", Text($"{quantity * minor / 100}.{quantity * minor % 100:00}cr"))), isCeres);

        /// <summary>The player has an open locker here.</summary>
        internal static void Locker(RecordedPortServer server, int vault = 161) => Put(Trade(server)["locker"], ("open", Yes(true)), ("vault_id", Num(vault)));

        /// <summary>A lot in the hold of the ship.</summary>
        internal static JsonNode LotRow(string word, string good, string label, long quantity, int grade, int vault, string store, params (string Key, JsonNode Value)[] more) => Put(Put(RecordedPortServer.Sample("port_finance.json")["lots"]["rows"].AsArray()[0].Clone(),
            ("lot", Text(word)), ("good", Text(good)), ("good_label", Text(label)), ("quantity", Num(quantity)), ("grade", Num(grade)), ("vault_id", Num(vault)), ("vault_name", Text(store))), more);

        /// <summary>A ship or a facility that belongs to the player.</summary>
        internal static JsonNode Asset(string id, string kind, string name) => Put(RecordedPortServer.Sample("port_finance_assets.json")["assets"]["rows"].AsArray()[0].Clone(), ("object_id", Text(id)), ("kind", Text(kind)), ("object_name", Text(name)), ("encumbrances", JsonNode.NewArray()), ("encumbrance_count", Num(0)), ("assignment", JsonNode.Null), ("stolen", JsonNode.Null));

        /// <summary>The player is aboard at the berth of Ceres, or under way: then no port tells of a board, a book or its past prices.</summary>
        internal static void NoMarket(RecordedPortServer server)
        {
            foreach (string key in new[] { "venue", "port", "port_name" }) Finance(server)[key] = JsonNode.Null;
            (Finance(server)["market_history"], Finance(server)["order_depth"]) = (List(), List());
        }

        internal static void Aboard(RecordedPortServer server)
        {
            NoMarket(server);
            FullHoldFeed.StepAboard(Trade(server));
        }
    }
}
#endif
