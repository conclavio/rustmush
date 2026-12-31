using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>
    /// A shop of a port: a view over the goods that one keeper deals in. No shop refuses a trade, for all of the port's goods are
    /// traded from every room of it.
    /// </summary>
    public sealed class TacSimShop
    {
        public string Id;
        public string Name;
        /// <summary>Null while the person is not in this world, and in the reference data.</summary>
        public string KeeperId;
        public string KeeperName;
        /// <summary>The entries of its rooms in the station's pack, the keeper's first.</summary>
        public List<string> RoomEntries = new List<string>();
        /// <summary>The name of the keeper's room, or nothing in the reference data.</summary>
        public string RoomName = string.Empty;
        /// <summary>Its list stands apart: of its bids the whole port has only those for what lies in the hold.</summary>
        public bool OwnList;

        /// <summary>What opens a desk that is no shop of the server's, such as the one of the room itself. Null for a shop.</summary>
        public string DeskCommand;

        /// <summary>The button that leads from the keeper to it. Plain text.</summary>
        public string OpenLabel => (DeskCommand == null || DeskCommand.StartsWith(TacSimShops.Desk, StringComparison.Ordinal) ? "Open shop: " : "Open desk: ") + Name;

        /// <summary>`ICE AND FUEL (ROSALIND QURESHI-MBEKI)`. Plain text.</summary>
        public string Title => (string.IsNullOrEmpty(KeeperName) ? Name : $"{Name} ({KeeperName})").ToUpperInvariant();
        /// <summary>`Ice and fuel, Exchange Hall`. Plain text.</summary>
        public string Place => RoomName.Length > 0 ? $"{Name}, {RoomName}" : Name;
    }

    /// <summary>
    /// The shops of the ports. `port.trade` says which there are where the player stands. The desks of a station are built before any
    /// answer, so they go by the reference data.
    /// </summary>
    public static class TacSimShops
    {
        /// <summary>Opens the Trade window on all that the port trades. `ui:open_exchange` picks the shop that the player needs.</summary>
        public const string OpenWholePort = "ui:open_whole_port";
        /// <summary>The same with what is in the hold.</summary>
        public const string OpenHold = "ui:open_hold_sales";
        private const string TopUp = "ui:top_up ";
        /// <summary>Picks a trip to this port and opens what is for sale, where the supplies for it can be bought.</summary>
        internal static string TopUpFor(string port) => TopUp + port;
        /// <summary>The port of <see cref="TopUpFor"/>, or null for any other command.</summary>
        internal static string TopUpPort(string command) => command != null && command.StartsWith(TopUp, StringComparison.Ordinal) ? command.Substring(TopUp.Length).Trim() : null;
        /// <summary>What a counter does, with the id of its shop behind it.</summary>
        public const string Desk = "desk:shop:";

        /// <summary>The shops of a frame of `port.trade`.</summary>
        public static List<TacSimShop> Read(JsonNode shops)
        {
            var read = new List<TacSimShop>();
            foreach (var shop in shops.AsArray() ?? new List<JsonNode>())
            {
                var rooms = shop["rooms"].AsArray() ?? new List<JsonNode>();
                read.Add(new TacSimShop
                {
                    Id = shop.Str("id", string.Empty),
                    Name = shop.Str("name", string.Empty),
                    KeeperId = shop.Str("keeper_id", null),
                    KeeperName = shop.Str("keeper_name", null),
                    RoomEntries = rooms.Select(room => room.Str("room_entry", string.Empty)).ToList(),
                    RoomName = rooms.Count > 0 ? rooms[0].Str("room_name", string.Empty) : string.Empty,
                    OwnList = shop.Bool("own_list")
                });
            }
            return read;
        }

        private static IEnumerable<JsonNode> OfPort(string port) => TacSimReference.HasPort(port) ? TacSimReference.At("ports", port, "shops").AsArray() : new List<JsonNode>();

        private static IEnumerable<JsonNode> InRoom(string roomEntry) => TacSimReference.MarketPortIds.SelectMany(OfPort)
            .Where(shop => shop["rooms"].AsArray().Exists(room => room.AsString() == roomEntry));

        private static bool DealsIn(JsonNode shop, string good) =>
            (shop.Bool("parts") && TacSimTradeAndShipState.IsPartGood(good)) || shop["goods"].AsArray().Exists(one => one.AsString() == good);

        /// <summary>The shops with a counter in this room of a station, in their order there: the id, the name and the goods.</summary>
        public static List<(string Id, string Name, string Goods)> CountersIn(string roomEntry) =>
            InRoom(roomEntry).Select(shop => (shop.Str("id", ""), shop.Str("name", ""), GoodsLine(shop))).ToList();

        /// <summary>The shop with a counter in this room that deals in a good, or null.</summary>
        public static string CounterFor(string roomEntry, string good) => InRoom(roomEntry).FirstOrDefault(shop => DealsIn(shop, good))?.Str("id", null);

        /// <summary>The shop that someone of this name keeps from this room, or null. Of two shops it is the first.</summary>
        public static string CounterOf(string roomEntry, string keeperName) =>
            InRoom(roomEntry).FirstOrDefault(shop => shop["rooms"].AsArray()[0].AsString() == roomEntry && shop.Str("keeper_name", null) == keeperName)?.Str("id", null);

        /// <summary>Who keeps a shop with a counter in this room, by name, or null. The keeper of two rooms is in one of them.</summary>
        public static string KeeperOf(string roomEntry, string shopId) => InRoom(roomEntry).FirstOrDefault(shop => shop.Str("id", null) == shopId)?.Str("keeper_name", null);

        private static string GoodsLine(JsonNode shop)
        {
            const int named = 4;
            var goods = shop["goods"].AsArray().Select(good => LabelOf(good.AsString())).ToList();
            if (shop.Bool("parts")) goods.Insert(Math.Min(goods.Count, named - 1), "parts");
            string line = string.Join(", ", goods.Take(named)) + (goods.Count > named ? " and more" : string.Empty);
            return line.Length > 0 ? char.ToUpper(line[0], CultureInfo.InvariantCulture) + line.Substring(1) : line;
        }

        /// <summary>`metal ore, run-of-mine` is metal ore.</summary>
        public static string ShortLabel(string label) => (label ?? string.Empty).Split(',')[0];

        private static string LabelOf(string good) => TacSimReference.HasGood(good) ? ShortLabel(TacSimReference.Text("goods", good, "label")) : good.Replace('_', ' ');

        /// <summary>
        /// What the houses of a port post, each with its shop, for rows that the client has not read yet. They have no number and no
        /// quantity: they say only where a good is traded.
        /// </summary>
        public static IEnumerable<MarketListingRow> PostedRows(string port)
        {
            foreach (var shop in OfPort(port))
            {
                string id = shop.Str("id", string.Empty);
                MarketListingRow Row(string good, bool isBid) => new MarketListingRow { GoodCode = good, ItemName = LabelOf(good), Venue = port, IsWantedBid = isBid, Shop = id };
                foreach (string good in TacSimReference.At("ports", port, "asks").AsObject().Keys.Where(good => DealsIn(shop, good)))
                    yield return Row(good, false);
                foreach (var bid in TacSimReference.PostedBids(port).Where(bid => DealsIn(shop, bid.Good)))
                    yield return Row(bid.Good, true);
            }
        }

        /// <summary>
        /// `22 bids at the Registry & Co-op Desk`, or `20 more bids` with some of them shown: what a shop with a list of its own has that the
        /// whole port does not list. Plain text.
        /// </summary>
        /// <param name="unread">Whether there are pages that were not read.</param>
        internal static string FoldWords(TacSimShop shop, int count, bool isMore, bool unread) =>
            $"{count}{(unread ? "+" : string.Empty)}{(isMore ? " more" : string.Empty)} {(count == 1 && !unread ? "bid" : "bids")}{(shop.RoomName.Length > 0 ? $" at the {shop.RoomName}" : string.Empty)}";

        /// <summary>
        /// `Your quest's reaction mass is at Ice and fuel, Exchange Hall.` Of a bid: `... is bought at ...`. Plain text.
        /// </summary>
        internal static string QuestLine(TacSimTradeAndShipState trade, MarketListingRow row, TacSimShop shop)
        {
            string good = ShortLabel(TacSimTradeWords.NameOf(trade, row.GoodCode, row.ItemName, row.IsAsset, row.ListingId));
            bool many = good.EndsWith("s", StringComparison.Ordinal) && !good.EndsWith("ss", StringComparison.Ordinal);
            return $"Your quest's {good} {(many ? "are" : "is")} {(row.IsWantedBid ? "bought " : string.Empty)}at {shop.Place}.";
        }
    }
}
