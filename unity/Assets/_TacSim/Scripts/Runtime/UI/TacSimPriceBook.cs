using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The order book of one good at the port of the player, from `order_depth`: who sells from the lowest price up and who buys from the highest down, in the order
    /// of the server. Who stands behind a row the book does not tell. It is joined from the board by the key that the server makes its rows with
    /// (`order_depth.rs`), and a word stands there only when the two agree to the last listing.
    /// </summary>
    internal static class TacSimPriceBook
    {
        internal const string Sellers = "Sellers", Buyers = "Buyers", NobodySells = "Nobody sells it here.", NobodyBuys = "Nobody buys it here.", LeftOut = "The server sent a part of its list, and this good is not in it.";
        private const string Mine = "yours";
        /// <summary>A side has so many rows at most, as the lists of the server have. The sellers come in two lists, and past the end of the shorter one a price between them could be missing.</summary>
        private const int MostRows = 12;

        internal static readonly TacSimKitColumn[] Columns =
        {
            new TacSimKitColumn { Least = 78f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn { Least = 62f, IsRight = true }, new TacSimKitColumn { Air = 0f },
        };

        /// <summary>The row of a good in a list of the feed, or null.</summary>
        internal static JsonNode RowOf(JsonNode list, string good) => good == null ? null : TacSimFeedWords.Rows(list).Find(row => TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good")) == good);

        /// <summary>What the book says of the good: its row, or null when nobody deals in it, and whether that is known.</summary>
        internal static (bool IsKnown, JsonNode Row) Of(JsonNode depth, string good)
        {
            var row = RowOf(depth, good);
            return (row != null || depth?["rows"].AsArray() != null && TacSimFeedWords.CutLine(depth) == null, row);
        }

        internal static long? Minor(JsonNode row, string key) => row != null && row[key].IsNumber ? row.Long(key) : (long?)null;
        internal static string UnitOf(string good) => Ref.HasGood(good) ? Ref.Text("goods", good, "unit") : string.Empty;
        private static string Amount(JsonNode row, string key, string unit) => Minor(row, key) is { } many ? TacSimTradeWords.Amount(many, unit) : TacSimFeedWords.Unknown;
        private static int? GradeOf(JsonNode row) => Minor(row, "grade") is { } grade && grade > 0L ? (int)grade : (int?)null;

        // ---- Who stands behind a row ------------------------------------------------------------------------------------

        /// <summary>The offers of the board for one good that the book has too: no private one, and no ship.</summary>
        internal sealed class Board
        {
            internal static readonly Board None = new Board();
            /// <summary>Null while the board cannot tell: it is of another port, or has further pages.</summary>
            internal List<MarketListingRow> Rows;
            internal HashSet<ulong> Mine = new HashSet<ulong>();

            /// <param name="venue">Of the book. The board can be that of another port for a moment.</param>
            /// <param name="listings">`my_listings`, for the word `yours`, or null while nobody has said.</param>
            internal static Board Of(TacSimTradeAndShipState trade, string venue, string good, JsonNode listings) =>
                trade == null || listings == null || TacSimFeedWords.CutLine(listings) != null || string.IsNullOrEmpty(venue) || trade.ActiveVenue.Length == 0 || trade.NextAfterListingId.HasValue
                || TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue) != TacSimTradeAndShipState.ResolveCanonicalVenuePortId(venue) ? None
                : new Board
                {
                    Rows = trade.Listings.Where(row => row != null && !row.IsPrivate && !row.IsAsset && TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.GoodCode) == good).ToList(),
                    Mine = new HashSet<ulong>(TacSimFeedWords.Rows(listings).Where(row => row["id"].IsNumber).Select(row => (ulong)row.Long("id"))),
                };
        }

        private static string PartyOf(MarketListingRow row) => row.Party == "house" ? "a house" : row.Party == "organization" ? "an organization" : row.Party == "person" ? "a player" : null;

        /// <summary>The cell for who it is, or null for no word: the board has one listing more or fewer than the book, or does not say whose one is.</summary>
        private static TacSimKitCell Who(IReadOnlyList<MarketListingRow> found, long? count, HashSet<ulong> mine)
        {
            if (count == null || found.Count != count || found.Count == 0 || found.Any(row => PartyOf(row) == null)) return null;
            bool isMine = found.Any(row => mine.Contains(row.ListingId));
            var others = found.Where(row => !mine.Contains(row.ListingId)).Select(PartyOf).Distinct().OrderBy(word => word == "a house" ? 0 : word == "an organization" ? 1 : 2).ToList();
            return new TacSimKitCell
            {
                Words = others.Count == 0 ? null : string.Join(", ", others), IsWhole = others.Count == 1, Ink = TacSimKitInk.Second,
                Tag = isMine ? (Mine, TacSimKitTone.Live) : ((string, TacSimKitTone)?)null, OverTag = isMine && others.Count > 0 ? 18f : 0f,
            };
        }

        // ---- The rows ---------------------------------------------------------------------------------------------------

        private static TacSimKitTableRow Head(string side, string order) => new TacSimKitTableRow { Key = $"book:{side}", Group = side, Aside = order };
        private static TacSimKitTableRow Says(string key, string words) => new TacSimKitTableRow { Key = key, Says = words };

        private static TacSimKitTableRow Row(string key, JsonNode row, string amount, string notes, TacSimKitCell who) => new TacSimKitTableRow
        {
            Key = key, FromTop = true,
            Cells = new[]
            {
                // A price of something else than credits stands in the words of the server.
                new TacSimKitCell { Words = TacSimMoneyWords.Amount(Priced(row), "price"), IsFigure = true },
                new TacSimKitCell { Words = amount, IsWhole = true, Ink = TacSimKitInk.Second, Second = notes },
                who,
            },
        };

        /// <summary>The book says `price_text` beside `unit_price_minor`, and the words of a sum want both under one name.</summary>
        internal static JsonNode Priced(JsonNode row, string minor = "unit_price_minor", string text = "price_text")
        {
            var priced = JsonNode.NewObject();
            if (row.ContainsKey(minor)) priced["price_minor"] = row[minor];
            if (row.ContainsKey(text)) priced["price_text"] = row[text];
            return priced;
        }

        /// <param name="isKnown">False while the list of the server was cut and does not have the good.</param>
        /// <param name="row">Of the good in `order_depth`, or null when nobody deals in it.</param>
        internal static List<TacSimKitTableRow> Rows(bool isKnown, JsonNode row, Board board, string good)
        {
            string unit = UnitOf(good), per = TacSimTradeWords.PerUnit(unit);
            string Aside(string order) => per.Length == 0 ? order : $"{per} · {order}";
            if (!isKnown) return new List<TacSimKitTableRow> { Says("book:unknown", LeftOut) };

            var rows = new List<TacSimKitTableRow> { Head(Sellers, Aside("the lowest first")) };
            var (asks, whole, bids) = (row?["asks"], row?["whole_lots"], row?["bids"]);
            var sellers = TacSimFeedWords.Rows(asks).Select(one => (Row: one, IsWhole: false)).Concat(TacSimFeedWords.Rows(whole).Select(one => (Row: one, IsWhole: true))).ToList();
            var taken = new HashSet<ulong>();
            int at = 0;
            // The sort keeps the order of the server where two prices are the same, and the parts stand before the whole lots.
            foreach (var (one, isWhole) in sellers.OrderBy(seller => Minor(seller.Row, "unit_price_minor") ?? long.MaxValue).ThenBy(seller => seller.IsWhole).Take(MostRows))
            {
                var notes = new List<string>();
                if (GradeOf(one) is { } grade) notes.Add($"grade {grade}");
                if (isWhole) notes.Add("a whole lot");
                rows.Add(Row($"book:ask:{at++}", one, Amount(one, "qty", unit), notes.Count == 0 ? null : string.Join(", ", notes), isWhole ? WhoseLot(one, sellers.Where(other => other.IsWhole).Select(other => other.Row), board, taken) : WhoseAsk(one, board)));
            }
            // The words of an empty side are those of the whole book, with the players in it. The figures over the chart are of the houses alone.
            if (sellers.Count == 0) rows.Add(Says("book:nobody sells", row == null || asks?["rows"].AsArray() != null ? NobodySells : TacSimFeedWords.UnknownList));
            long? All(JsonNode list) => list == null || TacSimFeedWords.CutLine(list) == null ? TacSimFeedWords.Rows(list).Count : Minor(list, "total");
            long? left = All(asks) + All(whole) - at;
            if (left != 0L) rows.Add(Says("book:cut asks", left == null ? "There are more, which are not shown." : $"{left} more not shown."));

            rows.Add(Head(Buyers, Aside("the highest first")));
            at = 0;
            foreach (var one in TacSimFeedWords.Rows(bids))
            {
                var notes = new List<string>();
                if (Minor(one, "unfunded_qty") is { } more && more > 0L) notes.Add($"wants {TacSimTradeWords.Amount(more, unit)} more");
                if (Minor(one, "net_unit_minor") is { } net && net < Minor(one, "unit_price_minor")) notes.Add($"{TacSimKitWords.Credits(net)} is left to the seller");
                // One that can pay for nothing now takes nothing, and the server has it last.
                rows.Add(Row($"book:bid:{at++}", one, Amount(one, "funded_qty", unit), notes.Count == 0 ? null : string.Join(" · ", notes), WhoseBid(one, board)));
            }
            if (at == 0) rows.Add(Says("book:nobody buys", row == null || bids?["rows"].AsArray() != null ? NobodyBuys : TacSimFeedWords.UnknownList));
            if (bids != null && TacSimFeedWords.CutLine(bids) is { } rest) rows.Add(Says("book:cut bids", rest));
            return rows;
        }

        private static TacSimKitCell WhoseAsk(JsonNode row, Board board) => board.Rows == null ? null
            : Who(board.Rows.Where(one => !one.IsWantedBid && !one.TakesNoPart && one.UnitPriceMinor == Minor(row, "unit_price_minor") && one.Grade == GradeOf(row)).ToList(), Minor(row, "listing_count"), board.Mine);

        private static TacSimKitCell WhoseBid(JsonNode row, Board board) => board.Rows == null || !row.ContainsKey("net_unit_minor") ? null
            : Who(board.Rows.Where(one => one.IsWantedBid && one.UnitPriceMinor == Minor(row, "unit_price_minor") && one.NetUnitMinor == Minor(row, "net_unit_minor")).ToList(), Minor(row, "listing_count"), board.Mine);

        /// <summary>A whole lot is a row of its own. Of several alike each takes one, when the board has as many.</summary>
        private static TacSimKitCell WhoseLot(JsonNode row, IEnumerable<JsonNode> lots, Board board, HashSet<ulong> taken)
        {
            if (board.Rows == null) return null;
            bool IsAlike(JsonNode other) => Minor(other, "unit_price_minor") == Minor(row, "unit_price_minor") && GradeOf(other) == GradeOf(row) && Minor(other, "qty") == Minor(row, "qty");
            var found = board.Rows.Where(one => !one.IsWantedBid && one.TakesNoPart && one.UnitPriceMinor == Minor(row, "unit_price_minor") && one.Grade == GradeOf(row) && one.Quantity == Minor(row, "qty")).ToList();
            if (found.Count != lots.Count(IsAlike)) return null;
            var mine = found.Find(one => !taken.Contains(one.ListingId));
            if (mine == null) return null;
            taken.Add(mine.ListingId);
            return Who(new[] { mine }, 1L, board.Mine);
        }

        // ---- The prices of the book, for the form -----------------------------------------------------------------------

        /// <summary>The lowest ask of somebody else, parts and whole lots alike, or null for none.</summary>
        /// <param name="mine">`my_listings`: an own one is no price to go by.</param>
        /// <param name="venue">Of the book.</param>
        internal static long? LowestAsk(JsonNode row, JsonNode mine, string venue, string good)
        {
            var own = TacSimFeedWords.Rows(mine).Where(one => one.Str("side") == "ask" && IsTrue(one, "is_open") && one["private_to"].IsNull && one.Str("venue") == venue && TacSimTradeAndShipState.CanonicalCargoGoodSlug(one.Str("good")) == good).ToList();
            bool IsSame(JsonNode one, JsonNode level) => Minor(one, "unit_price_minor") == Minor(level, "unit_price_minor") && GradeOf(one) == GradeOf(level);
            var prices = TacSimFeedWords.Rows(row?["asks"]).Where(level => own.Count(one => Minor(one, "quantity") == 1L && IsSame(one, level)) < (Minor(level, "listing_count") ?? long.MaxValue)).Select(level => Minor(level, "unit_price_minor")).ToList();
            foreach (var lot in TacSimFeedWords.Rows(row?["whole_lots"]))
            {
                // Of two that are alike one alone is the player's.
                var its = own.Find(one => Minor(one, "quantity") == Minor(lot, "qty") && IsSame(one, lot));
                if (its != null) own.Remove(its);
                else prices.Add(Minor(lot, "unit_price_minor"));
            }
            return prices.Where(price => price > 0L).Min();
        }

        /// <summary>The highest bid that can pay for something now, and is not the player's own, or null for none.</summary>
        internal static long? HighestBid(JsonNode row, JsonNode mine, string venue, string good)
        {
            var own = TacSimFeedWords.Rows(mine).Where(one => one.Str("side") == "bid" && IsTrue(one, "is_open") && one["private_to"].IsNull && one.Str("venue") == venue && TacSimTradeAndShipState.CanonicalCargoGoodSlug(one.Str("good")) == good).ToList();
            return TacSimFeedWords.Rows(row?["bids"]).Where(level => Minor(level, "funded_qty") > 0L && !(Minor(level, "listing_count") == 1L && IsLessNet(level) && own.Exists(one => Minor(one, "unit_price_minor") == Minor(level, "unit_price_minor"))))
                .Select(level => Minor(level, "unit_price_minor")).Where(price => price > 0L).Max();
        }

        /// <summary>A bid of a person: the port takes more of it.</summary>
        private static bool IsLessNet(JsonNode level) => Minor(level, "net_unit_minor") < Minor(level, "unit_price_minor");
    }
}
