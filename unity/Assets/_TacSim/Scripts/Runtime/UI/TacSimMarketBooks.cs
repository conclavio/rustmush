using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The books of a trader as `port.finance` sends them: what they owe, what they have listed and ordered, and what a good
    /// cost here before and costs now. The History tab draws them, and the advisor on the Industry tab reckons with them.
    /// The rules of the feed are in `docs/interface/08-panel-feeds.md`.
    /// </summary>
    internal static class TacSimMarketBooks
    {
        public const string Feed = "port.finance";
        private const long DaySecs = 86_400;

        public static string Money(long minor) => string.Format(CultureInfo.InvariantCulture, "{0:0.00}cr", minor / 100m);

        private static long? Minor(JsonNode row, string key) => row[key].IsNumber ? row.Long(key) : (long?)null;

        /// <summary>A price, or that there is none, or that the server did not say.</summary>
        private static string Price(JsonNode row, string key, string none) =>
            !row.ContainsKey(key) ? TacSimFeedWords.Unknown : Minor(row, key) is long minor ? Money(minor) : none;

        /// <summary>
        /// What the player owes themselves. What an organization owes is in the treasury, and what is owed to the player is no
        /// debt of theirs.
        /// </summary>
        public static List<ParsedDebtCard> DebtsOf(JsonNode obligations) =>
            TacSimFeedWords.Rows(obligations).Where(row => row.Str("role") == "debtor" && row.Bool("is_personal", true)).Select(row => new ParsedDebtCard
            {
                Id = row.Str("id"),
                AmountText = row.Str("amount_text", TacSimFeedWords.Unknown),
                AmountMinor = Minor(row, "amount_minor"),
                Creditor = row["counterparty"].IsObject ? row["counterparty"].Str("name", TacSimFeedWords.Unknown)
                    : row.ContainsKey("counterparty") ? row.Str("cause", TacSimFeedWords.Unknown) : TacSimFeedWords.Unknown,
                IsDelinquent = row.Str("status") == "delinquent",
                IsPaidByHand = row.Bool("in_debts"),
                // Nobody pays what they were not told (Q-53-7).
                Pay = row["amount_text"].IsNull
                    ? NamedGate(row, "can_pay").Off("The server did not say how much it is.")
                    : NamedGate(row, "can_pay"),
                PayCommand = $"+debts/pay {row.Str("id")}"
            }).ToList();

        /// <summary>The gate of a row that its command names by number. Without the number nobody can send it, so the gate is unknown.</summary>
        private static PortGateButton NamedGate(JsonNode row, string gate) => PortGateButton.From(row["id"].IsNumber ? row : JsonNode.Null, gate);

        public static List<ParsedPersonalListingCard> ListingsOf(JsonNode listings, JsonNode frame) =>
            TacSimFeedWords.Rows(listings).Select(row => new ParsedPersonalListingCard
            {
                ListingId = row.Str("id"),
                IsBid = row.Str("side") == "bid",
                IsOpen = row.Bool("is_open", true),
                Standing = StandingOf(row, frame),
                GoodCode = row.Str("good"),
                ItemName = row.Str("object_name", row.Str("good_label", row.Str("good", TacSimFeedWords.Unknown))),
                Quantity = Minor(row, "quantity"),
                UnitPriceMinor = Minor(row, "unit_price_minor"),
                UnitPriceText = row.Str("price_text", TacSimFeedWords.Unknown),
                Venue = row.Str("venue"),
                PortName = row.Str("port_name", row.Str("venue", TacSimFeedWords.Unknown)),
                IsPrivate = !row["private_to"].IsNull,
                OrgLabel = row.Str("organization_name"),
                Withdraw = NamedGate(row, "can_withdraw"),
                WithdrawCommand = $"+market/withdraw {row.Str("id")}",
                InspectCommand = $"+market/show {row.Str("id")}"
            }).ToList();

        private static string StandingOf(JsonNode row, JsonNode frame)
        {
            if (row["is_open"].Kind != JsonKind.Bool) return TacSimFeedWords.Unknown;
            if (!row.Bool("is_open")) return "run out or sold";
            return row["expires_utc"].IsNumber && frame["now_utc"].IsNumber
                ? $"open for {TacSimSquadFeeds.Span(row.Long("expires_utc") - frame.Long("now_utc"))}"
                : $"open for {TacSimFeedWords.Unknown}";
        }

        /// <summary>What the player buys: open, paid until the goods are in, and settled after that.</summary>
        public static List<ParsedOpenQuoteCard> OrdersOf(JsonNode orders) =>
            TacSimFeedWords.Rows(orders).Select(row => new ParsedOpenQuoteCard
            {
                QuoteId = row.Str("id"),
                Summary = $"{row.Str("quantity", TacSimFeedWords.Unknown)} × {row.Str("good_label", row.Str("good", TacSimFeedWords.Unknown))} = " +
                    $"{row.Str("total_text", TacSimFeedWords.Unknown)} at {row.Str("port_name", TacSimFeedWords.Unknown)}",
                StateText = StateOf(row),
                // The command that takes it up names it by its number.
                IsOpen = row.Str("state") == "open" && row["id"].IsNumber,
                Quantity = row.Int("quantity"),
                TotalMinor = Minor(row, "total_minor"),
                AcceptCommand = $"+market/accept #{row.Str("id")}"
            }).ToList();

        /// <summary>
        /// What the player sold into a bid and whose goods are still to be handed over. Who buys is not in the feed. The twins are
        /// `mySales` in `tradeFeeds.ts` and `exchange_desk.rs` of the terminal.
        /// </summary>
        public static List<ParsedSaleCard> SalesOf(JsonNode sales) =>
            TacSimFeedWords.Rows(sales).Select(row =>
            {
                string command = row.Str("ask_again_command");
                return new ParsedSaleCard
                {
                    SaleId = row.Str("id"),
                    Summary = $"{row.Str("quantity", TacSimFeedWords.Unknown)} × {row.Str("good_label", TacSimFeedWords.Unknown)} for " +
                        $"{row.Str("total_text", TacSimFeedWords.Unknown)} at {row.Str("port_name", TacSimFeedWords.Unknown)}",
                    AskAgain = PortGateButton.From(command != null ? row : JsonNode.Null, "can_ask_again"),
                    AskAgainCommand = command
                };
            }).ToList();

        private static string StateOf(JsonNode row)
        {
            switch (row.Str("state"))
            {
                case "open":
                    return row["expires_utc"].IsNumber
                        ? $"open until {DateTimeOffset.FromUnixTimeSeconds(row.Long("expires_utc")).UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC"
                        : "open";
                case "paid": return "paid, the goods are on their way";
                case "settled": return "settled";
                default: return TacSimFeedWords.Unknown;
            }
        }

        /// <summary>
        /// In how many real seconds a time in this list has passed that no hint tells of, or null: in `my_orders` the price of an
        /// open order runs out, in `my_listings` an open listing does, and the server takes a charge of `obligations` within a minute after it falls due.
        /// </summary>
        /// <param name="frame">The answer that the list came with.</param>
        public static double? NextTimeIn(JsonNode list, JsonNode frame)
        {
            var times = new List<double>();
            foreach (var row in TacSimFeedWords.Rows(list))
            {
                if ((row.Str("state") == "open" || row.Bool("is_open")) && row["expires_utc"].IsNumber) times.Add(row.Long("expires_utc") - frame.Long("now_utc"));
                string clock = row["due"].Str("clock");
                if (clock == "utc") times.Add(row["due"].Long("at") - frame.Long("now_utc") + 60);
                else if (clock == "ic") times.Add((row["due"].Long("at") - frame.Long("now_ic")) / IcRate + 60);
            }
            times.RemoveAll(seconds => seconds <= 0);
            return times.Count > 0 ? times.Min() + 1 : (double?)null;
        }

        /// <summary>The goods in `my_orders` that are paid for and may be aboard, and whose purchase has not settled.</summary>
        public static IEnumerable<string> SettlingGoods(JsonNode orders) =>
            TacSimFeedWords.Rows(orders).Where(row => row.Str("state") == "paid").Select(row => QuestTradeNeed.NormalizeGoodSlug(row.Str("good")));

        /// <summary>The game's clock runs this much faster than the real one.</summary>
        private const double IcRate = 24.0;

        private static JsonNode RowOf(JsonNode list, string good) =>
            TacSimFeedWords.Rows(list).Find(row => string.Equals(row.Str("good"), good, StringComparison.OrdinalIgnoreCase)) ?? JsonNode.Null;

        /// <summary>
        /// The weeks of one good at the port here. The latest price is the one on the board now, and there is none when no
        /// house has that side there, whatever the last week was.
        /// </summary>
        public static ParsedPriceHistorySummary HistoryOf(JsonNode history, JsonNode frame, string good)
        {
            var res = new ParsedPriceHistorySummary();
            var row = RowOf(history, good);
            if (!row.IsObject) return res;
            res.GoodId = row.Str("good");
            res.GoodLabel = row.Str("good_label", res.GoodId);
            res.VenueId = row.Str("venue");
            res.LatestAsk = Price(row, "latest_ask_minor", "none");
            res.LatestBid = Price(row, "latest_bid_minor", "none");
            long week = Math.Max(1, frame.Long("history_period_ic_secs", 7 * DaySecs));
            long thisWeek = frame.Long("now_ic") / week;
            var periods = row["periods"].AsArray() ?? new List<JsonNode>();
            for (int i = periods.Count - 1; i >= 0; i--)
            {
                long ago = thisWeek - periods[i].Long("start_ic") / week;
                res.RowsNewestFirst.Add(new ParsedPriceHistoryRow
                {
                    When = !frame["now_ic"].IsNumber || !periods[i]["start_ic"].IsNumber ? TacSimFeedWords.Unknown
                        : ago <= 0 ? "this IC week" : ago == 1 ? "last IC week" : $"{ago} IC weeks ago",
                    AskText = Price(periods[i], "ask_minor", "none"),
                    BidText = Price(periods[i], "bid_minor", "none"),
                    AskMajor = Minor(periods[i], "ask_minor") / 100.0,
                    BidMajor = Minor(periods[i], "bid_minor") / 100.0
                });
            }
            res.Reckon(Minor(row, "latest_ask_minor") / 100.0, Minor(row, "latest_bid_minor") / 100.0);
            return res;
        }

        /// <summary>The order book of one good at the port here. A good that nobody trades has no row, and so an empty book. One that a cut list leaves out is unknown.</summary>
        public static ParsedMarketDepthBook DepthOf(JsonNode depth, string good, string venue)
        {
            var row = RowOf(depth, good);
            if (!row.IsObject && TacSimFeedWords.CutLine(depth) != null) return new ParsedMarketDepthBook();
            var book = new ParsedMarketDepthBook { HasData = true, GoodCode = good ?? string.Empty, Venue = venue ?? string.Empty };
            if (depth["window_utc_secs"].IsNumber) book.WindowDays = (int)Math.Max(1, depth.Long("window_utc_secs") / DaySecs);
            if (!row.IsObject) return book;
            book.LastTradeText = Price(row, "last_trade_minor", "—");
            book.BandLoText = Price(row, "band_low_minor", "—");
            book.BandHiText = Price(row, "band_high_minor", "—");
            book.VolumeText = Price(row, "traded_minor", "—");
            var lots = row["whole_lots"];
            book.WholeLots = lots["total"].IsNumber ? lots.Int("total") : TacSimFeedWords.Rows(lots).Count;
            foreach (var level in TacSimFeedWords.Rows(row["asks"]))
            {
                book.Levels.Add(new ParsedMarketDepthLevel
                {
                    PriceText = level.Str("price_text", TacSimFeedWords.Unknown),
                    PriceMinor = level.Long("unit_price_minor"),
                    Quantity = QuantityOf(level, "qty"),
                    CumulativeQty = level.Int("cumulative_qty")
                });
            }
            foreach (var level in TacSimFeedWords.Rows(row["bids"]))
            {
                if (QuantityOf(level, "funded_qty") <= 0) continue;
                book.Bids.Add(new ParsedMarketDepthLevel
                {
                    PriceText = level.Str("price_text", TacSimFeedWords.Unknown),
                    PriceMinor = level.Long("unit_price_minor"),
                    Quantity = QuantityOf(level, "funded_qty"),
                    CumulativeQty = level.Int("cumulative_qty")
                });
            }
            if (book.Levels.Count == 0) return book;
            long most = book.Levels.Max(level => (long)(level.Quantity ?? 0));
            foreach (var level in book.Levels)
                level.SharePct = (int)Math.Max(8, most > 0 ? (level.Quantity ?? 0) * 100L / most : 100);
            if (book.Levels.Exists(level => level.Quantity == null)) return book;
            book.TotalDepthQty = book.Levels.Sum(level => level.Quantity.Value);
            if (book.TotalDepthQty > 0)
                book.WeightedAvgMinor = book.Levels.Sum(level => level.PriceMinor * level.Quantity.Value) / book.TotalDepthQty;
            return book;
        }

        private static int? QuantityOf(JsonNode level, string key) => level[key].IsNumber ? level.Int(key) : (int?)null;

        /// <summary>The credit line of the character sheet, for a rich text label.</summary>
        public static string CreditLine(PortSectionView view)
        {
            const string label = "<color=#88E5B8><b>CREDIT LINE:</b></color> ";
            if (view.State == PortSectionState.NotHere) return "<color=#FFAA66><b>CREDIT LINE:</b></color> No credit account open";
            string line = view.Data == null
                ? string.Empty
                : $"Posted {TacSimFeedWords.Of(view.Data, "posted_text")} · Held {TacSimFeedWords.Of(view.Data, "held_text")} · Available <b>{TacSimFeedWords.Of(view.Data, "available_text")}</b>";
            if (view.Notice == null) return label + line;
            return label + line + (line.Length > 0 ? " " : string.Empty) + MushProtocol.EscapeUnityRichText(view.Notice);
        }
    }
}
