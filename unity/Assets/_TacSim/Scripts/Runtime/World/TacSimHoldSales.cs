using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>A port that buys a good, by the bulletin: its best price, and how much it takes at that.</summary>
    internal readonly struct TacSimBuyer
    {
        /// <summary>The venue word, such as `luna`.</summary>
        internal readonly string Port;
        internal readonly string Name;
        internal readonly long PriceMinor;
        internal readonly int Takes;
        /// <summary>The ship lies there.</summary>
        internal readonly bool IsWhereTheShipLies;

        internal TacSimBuyer(string port, string name, long priceMinor, int takes, bool isWhereTheShipLies) =>
            (Port, Name, PriceMinor, Takes, IsWhereTheShipLies) = (port, name, priceMinor, takes, isWhereTheShipLies);
    }

    /// <summary>A lot in the hold, and what one press of "Sell all" of it brings here.</summary>
    internal sealed class TacSimHoldRow
    {
        /// <summary>The code of the good, and its name for the player.</summary>
        public string Good, Name;
        public string Unit;
        /// <summary>What lies in the hold, what of it is sold already, and what one sale can take.</summary>
        public int Aboard, GoingOut, Free;
        /// <summary>What a unit cost, or null while that is not known. <see cref="CostWords"/> stand in place of a figure: that it was mined, or that nobody knows.</summary>
        public long? CostMinor;
        public string CostWords;
        /// <summary>A part was mined, and the cost is the average of all of it.</summary>
        public bool IsPartlyMined;
        /// <summary>The best bid here that the player can sell into now, or null. Of goods that a quest sells here it is the best one that counts for it.</summary>
        public MarketListingRow Bid;
        /// <summary>The bid of a person that pays more than <see cref="Bid"/>, for goods that a quest sells here, or null: a sale to that person counts for nothing.</summary>
        public MarketListingRow PaysMore;
        /// <summary>A quest wants the goods sold, and <see cref="Bid"/> is that of a person.</summary>
        public bool CountsForNothing => (Quest == TacSimHoldNote.SellsHere || Quest == TacSimHoldNote.SellThere) && Bid?.IsOfPerson == true;
        /// <summary>How much of it one sale of all takes: what is free, and no more than the bid buys.</summary>
        public int Takes;
        /// <summary>What the player gets for that. It is worked out here when <see cref="IsAbout"/>, and not told by the server.</summary>
        public long NetMinor;
        public bool IsAbout;
        /// <summary>That less what it cost, or null while the cost is not known.</summary>
        public long? GainMinor;
        /// <summary>Why the server takes no sale now, in its words, or null, and whether that ends by itself.</summary>
        public string BlockedText;
        public bool Waits;
        public bool IsPart, IsFind;
        /// <summary>Nothing of it is loose, or what was is sold.</summary>
        public bool IsSealed;
        /// <summary>All of it is sold, and lies here until it is handed over.</summary>
        public bool IsSold;
        /// <summary>What a quest wants of it, and at which port, or null.</summary>
        public TacSimHoldNote? Quest;
        public string QuestPort;
        /// <summary>The other buyers, the nearest first.</summary>
        public IReadOnlyList<TacSimBuyer> Elsewhere = Array.Empty<TacSimBuyer>();
        /// <summary>The sale of the whole hold takes it.</summary>
        public bool InSellAll;

        /// <summary>It can be sold here now, or after a wait.</summary>
        public bool Sells => Bid != null && Takes > 0;
    }

    /// <summary>What is aboard, what it brings here after the Co-op's share, and who else buys it. Pure: nothing is sent from here.</summary>
    internal static class TacSimHoldSales
    {
        /// <summary>Whether goods are sold out of this hold now: the player stands at the market where the ship lies, and she is not cleared to leave.</summary>
        internal static bool SellsNow(TacSimTradeAndShipState trade) => trade.IsShipDockedHere && !trade.IsClearedToLeave;

        /// <summary>A row for each lot, in the order of the server.</summary>
        /// <param name="wants">What the quests want of the hold (<see cref="TacSimQuestJournal.CargoOfTheQuests()"/>), or null.</param>
        /// <param name="keeps">The goods that stay aboard for a quest, or null for those of <paramref name="wants"/>.</param>
        internal static List<TacSimHoldRow> Of(TacSimTradeAndShipState trade, IReadOnlyDictionary<string, (TacSimHoldNote Note, string Port)> wants, ICollection<string> keeps = null)
        {
            var rows = new List<TacSimHoldRow>();
            if (trade == null) return rows;
            bool sells = SellsNow(trade);
            string lies = TacSimTradeAndShipState.VenueNamed(trade.ShipDockedPort, out _);
            var stays = new HashSet<HoldCargoLot>(TacSimHoldStays.Of(trade, keeps ?? TacSimHoldStays.KeptOf(wants, trade)).Select(one => one.Lot));
            var inRun = new HashSet<ulong>();
            foreach (var lot in trade.CargoLots)
            {
                string good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot?.GoodId);
                // Fuel and stores are figures of the ship, and no cargo.
                if (lot == null || lot.IsSupply || lot.Quantity <= 0 || good == "propellant" || good == "provisions") continue;
                var row = new TacSimHoldRow
                {
                    Good = good, Name = TacSimTradeWords.NameOf(trade, lot.GoodId, lot.Label, isAsset: false), Unit = lot.Unit,
                    Aboard = lot.Quantity, GoingOut = Math.Min(lot.Quantity, lot.HandingOverQuantity), Free = lot.SellableQuantity,
                    IsPart = TacSimTradeAndShipState.IsPartGood(good), IsFind = TacSimReference.IsFind(good),
                };
                (row.CostMinor, row.CostWords, row.IsPartlyMined) = CostOf(trade, lot);
                row.IsSold = row.GoingOut == row.Aboard;
                row.IsSealed = row.Free == 0 && !row.IsSold && !row.IsPart;
                if (wants != null && wants.TryGetValue(good, out var want)) (row.Quest, row.QuestPort) = (want.Note, want.Port);
                if (sells) Price(trade, lot, row);
                // The run finds the bid with the goods, where an older server names none.
                row.InSellAll = row.Sells && !row.CountsForNothing && lot.KnowsBidHere && (row.BlockedText == null || row.Waits) && !stays.Contains(lot) && inRun.Add(row.Bid.ListingId);
                row.Elsewhere = BuyersOf(trade, good, lies, sells ? lies : null);
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>
        /// What a unit of a lot cost, or null while that is not known, the words that stand in place of a figure, or null, and whether a part was mined and
        /// the figure is the average of all. Every window that shows a lot asks here, so that it reads the same in all of them.
        /// </summary>
        internal static (long? UnitMinor, string Words, bool IsPartlyMined) CostOf(TacSimTradeAndShipState trade, HoldCargoLot lot)
        {
            if (!(lot.UnitCostMinor is { } cost)) return (null, trade.NoCostWords(lot) is var words && words == TacSimFeedWords.Unknown ? "not known" : words, false);
            return (cost, lot.CostSource == "mined" ? "mined" : null, lot.CostSource == "mixed");
        }

        private static void Price(TacSimTradeAndShipState trade, HoldCargoLot lot, TacSimHoldRow row)
        {
            var bid = trade.BestBidHere(lot);
            if (bid == null || bid.Quantity <= 0) return;
            (row.BlockedText, row.Waits) = (lot.SaleBlockedText, lot.SaleWaits);
            if (row.Quest == TacSimHoldNote.SellsHere && bid.IsOfPerson && TacSimTradeAndShipState.BestCountedBid(trade.Listings, lot.GoodId) is { } counted)
            {
                // What the server says against a sale is about the other bid.
                (row.PaysMore, bid, row.BlockedText, row.Waits) = (bid, counted, null, false);
            }
            (row.Bid, row.Takes) = (bid, Math.Min(row.Free, bid.Quantity));
            if (row.Takes == 0) return;
            long gross = bid.UnitPriceMinor * row.Takes, net = TacSimSale.Said(trade, bid, row.Takes);
            (row.NetMinor, row.IsAbout) = (net, net != gross || trade.CharterSharePermille > 0);
            if (row.CostMinor is { } cost) row.GainMinor = net - cost * row.Takes;
        }

        /// <summary>
        /// Every port that buys the good by the bulletin of the day, the nearest first, then by name. One whose flight nobody knows stands last.
        /// </summary>
        /// <param name="from">Where the ship lies.</param>
        /// <param name="leaveOut">The port that the row itself is about, or null. Where the ship lies is one of the buyers while nothing is sold out of the hold there.</param>
        internal static List<TacSimBuyer> BuyersOf(TacSimTradeAndShipState trade, string good, string from, string leaveOut)
        {
            var buyers = new List<TacSimBuyer>();
            foreach (var quote in trade.GetBulletinQuotesForGood(good) ?? new List<PortBulletinQuote>())
            {
                if (quote == null || !(quote.BestBidMinor is { } price) || price <= 0L || quote.BidQuantity <= 0) continue;
                string port = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(string.IsNullOrEmpty(quote.PortId) ? quote.Venue : quote.PortId);
                if (port == leaveOut) continue;
                buyers.Add(new TacSimBuyer(port, TacSimTradeWords.ShortPort(port, quote.PortName, null), price, quote.BidQuantity, port == from));
            }
            return buyers.OrderBy(one => trade.FlightOrder(from, one.Port)).ThenBy(one => one.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>What the player gets for all of these.</summary>
        internal static long NetOf(IEnumerable<TacSimHoldRow> rows) => rows.Sum(row => row.NetMinor);

        /// <summary>
        /// What the second press of "Sell all" does, without its first words: what goes with its amounts, what the player gets, and what stays:
        /// <c>sells 20 t of yard fittings and 18 t of carbon ore here. You get 12,500 cr. The metal concentrate stays aboard.</c>
        /// </summary>
        internal static string Deed(IReadOnlyList<TacSimHoldRow> rows)
        {
            var sells = rows.Where(row => row.InSellAll).ToList();
            var stays = rows.Where(row => !row.InSellAll && !row.IsSold).Select(NameIn).ToList();
            string deed = $"sells {Joined(sells.Select(AmountOf))} here. You get {(sells.Exists(row => row.IsAbout) ? "about " : string.Empty)}{TacSimKitWords.Credits(NetOf(sells))}.";
            if (sells.Exists(row => row.Takes < row.Free)) deed += " A buyer that takes more by then gets more, and the rest stays aboard.";
            return stays.Count == 0 ? deed : $"{deed} The {Joined(stays)} {(stays.Count == 1 ? "stays" : "stay")} aboard.";
        }

        /// <summary>In a sentence `metal ore, run-of-mine` is metal ore.</summary>
        private static string NameIn(TacSimHoldRow row) => TacSimShops.ShortLabel(row.Name);

        private static string AmountOf(TacSimHoldRow row) => TacSimTradeWords.Goods(row.Takes, row.Unit, NameIn(row));

        private static string Joined(IEnumerable<string> words)
        {
            var all = words.ToList();
            return all.Count < 2 ? string.Concat(all) : $"{string.Join(", ", all.Take(all.Count - 1))} and {all[all.Count - 1]}";
        }
    }
}
