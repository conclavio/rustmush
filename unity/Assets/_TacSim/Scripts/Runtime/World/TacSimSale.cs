using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>
    /// One sale out of the hold, as the server takes it (`mush_market::sell_into_bid`): into which bid, how many units, and what the player
    /// gets for them. The counter of a talk goes by it, and so can every other window that sells.
    /// </summary>
    internal sealed class TacSimSale
    {
        /// <summary>The bid with its price and how much it takes now.</summary>
        public MarketListingRow Bid;
        /// <summary>The same bid as it stands on the board, which knows the shop and the buyer, or null while its page was not read.</summary>
        public MarketListingRow OnBoard;
        /// <summary>The loose units that the bid takes. A part goes alone.</summary>
        public int Units;
        /// <summary>What the bid pays, what the player gets of it, and what the port takes.</summary>
        public long GrossMinor, NetMinor, PortTakesMinor;
        /// <summary>Why the server takes no such sale now, in its words, or null.</summary>
        public string BlockedText;

        /// <summary>The share of the Co-op: the rest that the player does not get.</summary>
        public long CoopTakesMinor => Math.Max(0L, GrossMinor - PortTakesMinor - NetMinor);
        /// <summary>
        /// Something is taken off the price. What is left is not told by the server before the sale: it rounds once a sale, and measures the
        /// share of the Co-op by the price of the day.
        /// </summary>
        public bool IsEstimate => NetMinor != GrossMinor;

        /// <summary>
        /// The figure that the player reads in every window. With something taken off the price it is worked out here, so the parts of a credit
        /// would be a guess: they are left out.
        /// </summary>
        internal static long Said(long netMinor, long grossMinor) => netMinor == grossMinor || netMinor < 100L ? netMinor : netMinor / 100L * 100L;

        /// <summary>The same for so many units sold into this bid.</summary>
        internal static long Said(TacSimTradeAndShipState trade, MarketListingRow bid, int units) => Said(trade.NetOfSale(bid, units), bid.UnitPriceMinor * units);

        /// <summary>The sale of a good into the bid of these rows, or null when none of it can be sold there.</summary>
        /// <param name="rows">The board, or the part of it that one shop has.</param>
        /// <param name="forQuest">It has to count for a quest, so a bid of a person is none, whatever it pays.</param>
        internal static TacSimSale Of(TacSimTradeAndShipState trade, string good, IEnumerable<MarketListingRow> rows, bool forQuest = false)
        {
            string want = TacSimTradeAndShipState.CanonicalGoodSlug(good);
            // A house takes no goods from a locker, and a hold sells only in the port where the ship lies.
            if (trade == null || want.Length == 0 || !trade.IsShipDockedHere) return null;
            var lots = trade.HoldStock.Where(lot => lot != null && TacSimTradeAndShipState.CanonicalGoodSlug(lot.GoodId) == want).ToList();
            var bids = rows.Where(row => row != null && row.IsWantedBid && row.IsFunded && row.Quantity > 0 && row.UnitPriceMinor > 0L &&
                TacSimTradeAndShipState.CanonicalGoodSlug(string.IsNullOrEmpty(row.GoodCode) ? row.ItemName : row.GoodCode) == want).ToList();
            if (lots.Count == 0 || bids.Count == 0) return null;
            // The server names the bid that pays this player most. Theirs is not among those, nor one that they may not sell into. Without
            // its word the client cannot tell which bids of persons are the player's own, so only those of the houses are left.
            var told = lots.Find(lot => lot.KnowsBidHere);
            var bid = told != null ? told.BidHere : bids.Where(row => !row.IsPersonal).OrderByDescending(row => row.UnitPriceMinor).ThenBy(row => row.ListingId).FirstOrDefault();
            bool isTold = told != null;
            if (forQuest && bid?.IsOfPerson == true) (bid, isTold) = (TacSimTradeAndShipState.BestCountedBid(bids, want), false);
            if (bid == null) return null;
            int units = Math.Min(lots.Sum(lot => lot.SellableQuantity), bid.Quantity);
            // Parts sell one at a time, whatever the line says.
            if (TacSimTradeAndShipState.IsPartGood(want)) units = Math.Min(1, units);
            if (units <= 0) return null;
            long gross = bid.UnitPriceMinor * units;
            return new TacSimSale
            {
                Bid = bid, OnBoard = bids.Find(row => row.ListingId == bid.ListingId), Units = units, GrossMinor = gross,
                NetMinor = trade.NetOfSale(bid, units), PortTakesMinor = Math.Max(0L, gross - (bid.NetUnitMinor ?? bid.UnitPriceMinor) * units),
                BlockedText = isTold ? told.SaleBlockedText : null,
            };
        }
    }
}
