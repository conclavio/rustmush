using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the rows of the own listings, orders and sales need to know beside the lists themselves.</summary>
    internal sealed class TacSimListingAsks
    {
        /// <summary>By the section: the whole answer that it came with, which has the time, and how many real seconds ago that was. A hint can bring one list alone.</summary>
        public Func<string, (JsonNode Frame, double Passed)> Clock = _ => (JsonNode.Null, 0d);
        /// <summary>The market where the player stands, or empty, and the one that the ship lies at while the player is aboard.</summary>
        public string Venue = string.Empty, AboardAt = string.Empty;
        /// <summary>All of the money, or null while nobody has said.</summary>
        public long? CreditsMinor;
        /// <summary>`hulls` of `port.fleet`, and the ship of `port.trade` with the port that it is docked at.</summary>
        public JsonNode Hulls;
        public (string Name, string Venue) Ship;
        /// <summary>Whether the player has an open locker at the port here, or null while nobody has said.</summary>
        public bool? HasLockerHere;
        /// <summary>Other trades go out now, one after another.</summary>
        public bool IsRunOut;
        public Func<string, string> Refused = _ => null;
        /// <summary>Tells an act what it waits for, by the section that has its row.</summary>
        public Action<TacSimAct, string> Wire = (_, _) => { };
    }

    /// <summary>
    /// What the player has listed, has bought and is still to hand over, as rows of a table: in `Yours` all of it, and under the prices of a good what is of that
    /// good. The server decides what can be done with each.
    /// </summary>
    internal static class TacSimListingRows
    {
        internal const string Listings = "my_listings", Orders = "my_orders", Sales = "my_sales";
        internal const string NothingListed = "You have nothing listed.", NothingBought = "You have bought nothing that is still on its way.", PayAllId = "orders:pay";
        internal const string RunOut = "A run of trades is on its way. It goes on by itself.", NotAllSaid = "The server did not say all of its terms.";
        internal const string NoPlace = "No ship of yours is docked here and you have no locker.";
        /// <summary>What the server has against a row that the player may no longer take from (`NO_SUCH_LISTING` in `mush-market/src/api.rs`). It says nothing of a sale.</summary>
        internal const string NoSuchListing = "No such listing.";
        private const string Unknown = TacSimFeedWords.Unknown;

        internal static readonly TacSimKitColumn[] Columns =
        {
            new TacSimKitColumn { Head = "What", Grows = true }, new TacSimKitColumn { Head = "State", Least = 170f }, new TacSimKitColumn { Head = "Time left", Least = 130f }, new TacSimKitColumn { Least = 150f },
        };

        internal static string WithdrawId(string listing) => $"yours:{listing}:withdraw";
        internal static string PayId(string order) => $"order:{order}:pay";
        internal static string AgainId(string sale) => $"sale:{sale}:again";

        // ---- Words ------------------------------------------------------------------------------------------------------

        private static string Id(JsonNode row) => row["id"].IsNumber ? row.Long("id").ToString(CultureInfo.InvariantCulture) : null;
        private static long? Minor(JsonNode row, string key) => TacSimPriceBook.Minor(row, key);

        /// <summary>`20 t structural alloy stock`, and `2 × survey rover` for what is counted by itself.</summary>
        internal static string Goods(long? quantity, string good, string label)
        {
            string unit = TacSimPriceBook.UnitOf(good);
            if (quantity == null) return $"an {Unknown} amount of {label}";
            return TacSimTradeWords.PerUnit(unit).Length == 0 || unit == "each" ? $"{TacSimTradeWords.Count(quantity.Value)} × {label}" : $"{TacSimTradeWords.Amount(quantity.Value, unit)} {label}";
        }

        private static bool IsAsset(JsonNode row) => TacSimTradeWords.IsAssetCode(row.Str("good"));

        /// <summary>`1 t structural alloy stock`, and `a Dray-class bulk hauler` for what passes by title.</summary>
        private static string Goods(JsonNode row) => IsAsset(row) ? TacSimTradeWords.OneAsset(row.Str("good"), row.Str("good_label")) : Goods(Minor(row, "quantity"), TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty)), Plain(row, "good_label"));
        private static string Sum(JsonNode row, string name) => TacSimMoneyWords.Amount(row, name);

        /// <summary>A name with its article, for a ship, and a thing that is no good as it is called.</summary>
        internal static string ThingOf(string good, string name) => good.StartsWith("hull.", StringComparison.Ordinal) ? $"the {name}" : name;

        /// <summary>`sells 20 t structural alloy stock, grade 4`, `buys 10 t water ice` and `sells the Salt Moth`.</summary>
        private static string WhatOf(JsonNode row)
        {
            if (IsText(row, "object_name")) return $"sells {ThingOf(row.Str("good", string.Empty), row.Str("object_name"))}";
            string side = row.Str("side") == "bid" ? "buys" : row.Str("side") == "ask" ? "sells" : $"{Unknown} side:";
            return $"{side} {Goods(row)}{(Minor(row, "grade") is { } grade && grade > 0L ? $", grade {grade}" : string.Empty)}";
        }

        private static string PriceOf(JsonNode row)
        {
            string price = Sum(TacSimPriceBook.Priced(row), "price");
            string per = IsText(row, "object_name") ? string.Empty : TacSimTradeWords.PerUnit(TacSimPriceBook.UnitOf(TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty))));
            return $"at {price} {per}".Trim();
        }

        private static string At(JsonNode row) => $"at {Plain(row, "port_name", "no port")}";
        private static bool IsAt(JsonNode row, string venue) => !string.IsNullOrEmpty(venue) && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(row.Str("venue", string.Empty)) == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(venue);

        private static string Line(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

        private static string LeftOf(JsonNode row, string section, TacSimListingAsks asks)
        {
            var (frame, passed) = asks.Clock(section);
            return TacSimMoneyWords.Left(row["expires_utc"], frame, passed);
        }

        /// <summary>How long it still is, on the real clock of the server. A span that has days says that they are real ones.</summary>
        private static TacSimKitCell TimeOf(JsonNode row, string section, TacSimListingAsks asks)
        {
            string left = LeftOf(row, section, asks);
            if (left == null) return new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };
            if (left.Length == 0) return new TacSimKitCell { Words = "its time is over", Ink = TacSimKitInk.Quiet };
            return new TacSimKitCell { Words = $"{left} left", IsWhole = true, Second = left.Contains(" d ") ? "in real days" : null };
        }

        private static TacSimAct Ready(TacSimAct act, TacSimListingAsks asks, string section)
        {
            // It is said once, over the rows.
            if (asks.IsRunOut) act.Command = null;
            asks.Wire(act, section);
            return act;
        }

        private static TacSimKitTableRow RowOf(string key, string what, string second, string state, TacSimKitCell time, TacSimAct act, TacSimListingAsks asks, bool isQuiet = false)
        {
            string refused = act?.Id == null ? null : asks.Refused(act.Id);
            return new TacSimKitTableRow
            {
                Key = key, Acts = act == null || !act.Offered ? null : new[] { act }, Under = refused, IsRefused = refused != null,
                Cells = new[]
                {
                    new TacSimKitCell { Words = what, IsStrong = !isQuiet, Ink = isQuiet ? TacSimKitInk.Quiet : TacSimKitInk.Plain, Second = second },
                    new TacSimKitCell { Words = state, Ink = isQuiet ? TacSimKitInk.Quiet : TacSimKitInk.Plain }, time,
                },
            };
        }

        // ---- A listing or a bid -----------------------------------------------------------------------------------------

        private static string StateOf(JsonNode row)
        {
            if (row["is_open"].Kind != JsonKind.Bool) return Unknown;
            if (row.Bool("is_open")) return "open";
            bool isBid = row.Str("side") == "bid";
            // The server says no for a sale, and also to somebody who may no longer take from that store. Only the first is a sale.
            if (!IsTrue(row, "can_withdraw")) return !IsFalse(row, "can_withdraw") || row.Str("withdraw_blocked_text") == NoSuchListing ? "over, whether it is sold is unknown" : isBid ? "filled, on its way" : "sold, on its way";
            return isBid ? "run out, the money is still held" : IsText(row, "object_name") || IsAsset(row) ? "run out, it is still held" : "run out, the lot is still held";
        }

        internal static TacSimKitTableRow Listing(JsonNode row, TacSimListingAsks asks)
        {
            string id = Id(row);
            bool isBid = row.Str("side") == "bid", isOpen = IsTrue(row, "is_open");
            string held = Minor(row, "quantity") * Minor(row, "unit_price_minor") is { } all ? TacSimKitWords.Credits(all) : "the money";
            string names = isBid ? $"ends the bid. What it still holds of {held} comes back, the fee does not" : "it ends the listing and forfeits its fee";
            var act = TacSimAct.From("Withdraw", PortGateButton.From(row, "can_withdraw"), id == null ? null : $"+market/withdraw {id}", names);
            (act.Id, act.Kind, act.Asks) = (WithdrawId(id), TacSimKitKind.Destructive, "Confirm withdraw");
            var to = row["private_to"];
            return RowOf($"listing:{id}", TacSimFeedWords.Capital(WhatOf(row)), Line(PriceOf(row), At(row), to.IsObject ? $"for {Plain(to, "name", "somebody who is not named to you")} alone" : null, TacSimMoneyWords.OfOrganization(row)),
                StateOf(row), isOpen ? TimeOf(row, Listings, asks) : null, Ready(act, asks, Listings), asks);
        }

        // ---- An order ---------------------------------------------------------------------------------------------------

        /// <summary>The ship of the player that is docked at the port of an order, or null.</summary>
        private static string ShipThere(JsonNode row, TacSimListingAsks asks)
        {
            if (IsAt(row, asks.Ship.Venue) && !string.IsNullOrEmpty(asks.Ship.Name)) return asks.Ship.Name;
            var hull = TacSimFeedWords.Rows(asks.Hulls).Find(one => one.Str("berth_state") == "docked" && IsText(one, "hull_name") && row.Str("port").Length > 0 && one.Str("port") == row.Str("port"));
            return hull?.Str("hull_name");
        }

        /// <summary>All ships of the player are in the list, so that one that is not there is not there.</summary>
        private static bool KnowsShips(TacSimListingAsks asks) => asks.Hulls != null && !TacSimMoneyRows.LeftOutOf(asks.Hulls).Any();

        /// <summary>
        /// Where the goods of an order go once it is paid, as the server picks it (`endpoint_for` in `port/market.rs`): into the ship of the player that is docked
        /// at that port, else into the locker there. Null where nobody can say.
        /// </summary>
        internal static string WhereTo(JsonNode row, TacSimListingAsks asks)
        {
            if (ShipThere(row, asks) is { } ship) return $"into the {ship}";
            bool? locker = IsAt(row, asks.Venue) ? asks.HasLockerHere : null;
            if (!KnowsShips(asks) || locker == false) return null;
            return locker == true ? "into your locker" : "into your locker there, if you have one";
        }

        /// <summary>Why the goods of it have no place at the port here, or null. A ship and a facility need none.</summary>
        private static string WhyNoPlace(JsonNode row, TacSimListingAsks asks) =>
            !IsAsset(row) && IsAt(row, asks.Venue) && asks.HasLockerHere == false && KnowsShips(asks) && ShipThere(row, asks) == null ? NoPlace : null;

        private static bool IsOpenOrder(JsonNode row) => row.Str("state") == "open";

        /// <summary>Why it cannot be paid where the player stands, or null.</summary>
        private static string WhyNotHere(JsonNode row, TacSimListingAsks asks) =>
            IsAt(row, asks.Venue) ? null : IsAt(row, asks.AboardAt) ? "Step ashore to pay it." : $"Pay it at {Plain(row, "port_name", "its port")}.";

        private static bool IsOver(JsonNode row, TacSimListingAsks asks) => LeftOf(row, Orders, asks) == string.Empty;

        /// <summary>It can be paid here and now, as far as place and time go.</summary>
        private static bool IsPayable(JsonNode row, TacSimListingAsks asks) => IsOpenOrder(row) && Id(row) != null && WhyNotHere(row, asks) == null && WhyNoPlace(row, asks) == null && !IsOver(row, asks);

        private static string Short(long total, TacSimListingAsks asks) => asks.CreditsMinor is { } has && has < total ? $"Short {TacSimKitWords.Credits(total - has)}." : null;

        internal static TacSimKitTableRow Order(JsonNode row, TacSimListingAsks asks)
        {
            string id = Id(row), state = row.Str("state", Unknown), total = Sum(row, "total");
            bool isSettled = state == "settled", isOpen = state == "open", isAsset = IsAsset(row);
            // Of one that is paid nobody says where its goods go: the ship can have left since.
            string into = isOpen && !isAsset ? WhereTo(row, asks) : null, goods = into == null ? null : $"the goods go {into}";
            TacSimAct act = null;
            if (isOpen)
            {
                string why = id == null || Minor(row, "total_minor") == null ? NotAllSaid : IsOver(row, asks) ? "Its price is no longer held." : WhyNotHere(row, asks) ?? WhyNoPlace(row, asks) ?? Short(row.Long("total_minor"), asks);
                string then = isAsset ? ". It is yours once the sale has settled" : goods == null ? string.Empty : $". {TacSimFeedWords.Capital(goods)}";
                act = new TacSimAct { Id = PayId(id), Label = "Pay", Price = total, Names = $"pays {total} for {Goods(row)}{then}", Command = why == null ? $"+market/accept #{id}" : null, Reason = why };
                Ready(act, asks, Orders);
            }
            string says = state == "paid" ? isAsset ? "paid, the sale has not settled yet" : "paid, the goods are on their way" : isSettled || isOpen ? state : TacSimFeedWords.Unknown == state ? Unknown : state.Replace('_', ' ');
            return RowOf($"order:{id}", TacSimFeedWords.Capital($"{Goods(row)} for {total}"),
                // An open one is a price that is kept for the player, and nothing is bought yet.
                Line(isOpen ? $"offered {At(row)}" : isSettled || state == "paid" ? $"bought {At(row)}" : At(row), isOpen && isAsset ? "its title comes to you with the sale" : goods), says, isOpen ? TimeOf(row, Orders, asks) : null, act, asks, isSettled);
        }

        /// <summary>Pays every order that can be paid here and now, from two up. Null for fewer.</summary>
        internal static TacSimAct PayAll(JsonNode orders, TacSimListingAsks asks)
        {
            var rows = TacSimFeedWords.Rows(orders).Where(row => IsPayable(row, asks)).ToList();
            if (rows.Count < 2) return null;
            bool isTold = rows.TrueForAll(row => Minor(row, "total_minor") != null);
            long all = rows.Sum(row => row.Long("total_minor"));
            string why = !isTold ? NotAllSaid : Short(all, asks), total = isTold ? TacSimKitWords.Credits(all) : null;
            return Ready(new TacSimAct
            {
                Id = PayAllId, Label = $"Pay all {rows.Count}", Price = total, Names = $"pays {rows.Count} orders, {total} in all", Reason = why,
                Command = why == null ? string.Join("\n", rows.Select(row => $"+market/accept #{Id(row)}")) : null,
            }, asks, Orders);
        }

        // ---- A sale that waits ------------------------------------------------------------------------------------------

        internal static TacSimKitTableRow Sale(JsonNode row, TacSimListingAsks asks)
        {
            string id = Id(row);
            var act = TacSimAct.From("Ask again", PortGateButton.From(row, "can_ask_again"), row.Str("ask_again_command", null), "asks for the goods again. It pays nothing");
            act.Id = AgainId(id);
            return RowOf($"sale:{id}", TacSimFeedWords.Capital($"{Goods(row)} for {Sum(row, "total")}"), $"sold {At(row)}", "waits for its goods", null, Ready(act, asks, Sales), asks);
        }

        // ---- All of it --------------------------------------------------------------------------------------------------

        private static bool IsSettled(JsonNode row) => row.Str("state") == "settled";
        private static TacSimKitTableRow Says(string key, string words) => new TacSimKitTableRow { Key = key, Says = words };
        private static bool IsList(JsonNode list) => list != null && list["rows"].AsArray() != null;

        /// <summary>`1 of 32 places used`. An organization's listings and those that are over do not count there.</summary>
        private static string Places(JsonNode listings) =>
            listings != null && listings["open_listing_count"].IsNumber && listings["max_listings"].IsNumber ? $"{listings.Long("open_listing_count")} of {listings.Long("max_listings")} places used" : null;

        /// <summary>The rows of `Yours`: three groups, and in the second the settled orders behind the others.</summary>
        internal static List<TacSimKitTableRow> All(JsonNode listings, JsonNode orders, JsonNode sales, TacSimListingAsks asks)
        {
            var rows = new List<TacSimKitTableRow>();
            if (asks.IsRunOut) rows.Add(Says("yours:run", RunOut));
            void Group(string name, string aside, JsonNode list, string empty, Func<JsonNode, TacSimKitTableRow> row, Func<IEnumerable<JsonNode>, IEnumerable<JsonNode>> order, TacSimAct act = null)
            {
                string refused = act == null ? null : asks.Refused(act.Id);
                rows.Add(new TacSimKitTableRow { Key = $"group:{name}", Group = name, Aside = aside, Acts = act == null ? null : new[] { act }, Under = refused, IsRefused = refused != null });
                var found = TacSimFeedWords.Rows(list);
                rows.AddRange(order(found).Select(row));
                if (!IsList(list)) rows.Add(Says($"empty:{name}", TacSimFeedWords.UnknownList));
                else if (found.Count == 0) rows.Add(Says($"empty:{name}", empty));
                if (list != null && TacSimFeedWords.CutLine(list) is { } cut) rows.Add(Says($"cut:{name}", cut));
            }
            IEnumerable<JsonNode> AsSent(IEnumerable<JsonNode> found) => found;
            Group("Listings and bids", Places(listings), listings, NothingListed, row => Listing(row, asks), AsSent);
            Group("Orders", null, orders, NothingBought, row => Order(row, asks), found => found.OrderBy(IsSettled), PayAll(orders, asks));
            // Nobody has to know that there can be sales that wait, until there is one.
            if (!IsList(sales) || TacSimFeedWords.Rows(sales).Count > 0) Group("Sales", "what a buyer has paid for and you still have", sales, string.Empty, row => Sale(row, asks), AsSent);
            return rows;
        }

        /// <summary>The same rows for one good, without groups.</summary>
        internal static List<TacSimKitTableRow> Of(string good, JsonNode listings, JsonNode orders, JsonNode sales, TacSimListingAsks asks)
        {
            bool Is(JsonNode row) => TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty)) == good && !IsText(row, "object_name");
            return TacSimFeedWords.Rows(listings).Where(Is).Select(row => Listing(row, asks))
                .Concat(TacSimFeedWords.Rows(orders).Where(row => Is(row) && !IsSettled(row)).Select(row => Order(row, asks))).Concat(TacSimFeedWords.Rows(sales).Where(Is).Select(row => Sale(row, asks))).ToList();
        }

        /// <summary>How much of it is open or paid for, for the sidebar: open listings and bids, orders that are not settled, and sales that wait for their goods. Null before the answer, and when a list was cut.</summary>
        internal static int? CountOf(JsonNode listings, JsonNode orders, JsonNode sales)
        {
            var all = new[] { listings, orders, sales };
            if (all.Any(list => !IsList(list) || TacSimFeedWords.CutLine(list) != null)) return null;
            return TacSimFeedWords.Rows(listings).Count(row => IsTrue(row, "is_open")) + TacSimFeedWords.Rows(orders).Count(row => !IsSettled(row)) + TacSimFeedWords.Rows(sales).Count;
        }
    }
}
