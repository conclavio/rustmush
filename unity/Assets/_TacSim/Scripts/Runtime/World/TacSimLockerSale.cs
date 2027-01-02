using System;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>
    /// A sale out of the player's locker at a port where the ship lies too (`+market/sell ... from=`). Without the word behind it a sale there takes out of
    /// the hold. Nothing is sent from here. The gate of the server asks nothing of the ship for such a sale: it goes also while she is cleared to leave.
    /// </summary>
    internal static class TacSimLockerSale
    {
        /// <summary>
        /// How much of the locker one sale into this bid can take, or 0 where there is no such sale: a house of the port buys only out of a hold
        /// (`HOLD_ONLY_SOURCE`), and with the ship elsewhere every sale is out of the locker by itself.
        /// </summary>
        internal static int FreeFor(TacSimTradeAndShipState trade, MarketListingRow bid)
        {
            if (trade == null || bid == null || !bid.IsWantedBid || !bid.IsPersonal || !bid.IsFunded || bid.QuantityUnknown || bid.Quantity <= 0 || !trade.IsShipDockedHere || !IsHere(trade)) return 0;
            return TacSimTradeAndShipState.UnitsOf(trade.PortLockerItems, GoodOf(bid), lot => lot.SellableQuantity);
        }

        /// <summary>What of it lies there and is not sold. Of a part that can be more than one sale takes.</summary>
        internal static int ThereOf(TacSimTradeAndShipState trade, MarketListingRow bid) => TacSimTradeAndShipState.IsPartGood(GoodOf(bid))
            ? TacSimTradeAndShipState.UnitsOf(trade.PortLockerItems, GoodOf(bid), lot => Math.Max(0, lot.Quantity - lot.HandingOverQuantity)) : FreeFor(trade, bid);

        /// <summary>The locker that was read last is open, and at the port where the player stands.</summary>
        internal static bool IsHere(TacSimTradeAndShipState trade) =>
            trade.PortLockerOpen && trade.PortLockerVaultId > 0UL && trade.ActiveVenue.Length > 0 &&
            TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.PortLockerVenue) == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue);

        /// <summary>The most that the amount can be: what lies there free, and no more than the bid takes.</summary>
        internal static int Most(TacSimTradeAndShipState trade, MarketListingRow bid) => Math.Max(1, Math.Min(FreeFor(trade, bid), bid.Quantity));

        /// <summary>What of the good is sold out of the locker already, and lies there until it is handed over.</summary>
        internal static int GoingOf(TacSimTradeAndShipState trade, MarketListingRow bid) => TacSimTradeAndShipState.UnitsOf(trade.PortLockerItems, GoodOf(bid), lot => lot.HandingOverQuantity);

        /// <summary>What the player gets for so many: the Co-op takes its share out of a chartered hold, and never out of a locker.</summary>
        internal static long Brings(MarketListingRow bid, int amount) => TacSimSale.Said((bid.NetUnitMinor ?? bid.UnitPriceMinor) * amount, bid.UnitPriceMinor * amount);

        /// <summary>One press, as every sale. Its number is not that of the sale out of the hold, and both are one trade into one bid: when one is on its way the other one is too.</summary>
        /// <param name="all">The lot is as much as the bid takes. Else the amount goes out as the button says it.</param>
        internal static TacSimAct Act(TacSimTradeAndShipState trade, MarketListingRow bid, int amount, bool all)
        {
            if (TacSimTradeAndShipState.IsPartGood(GoodOf(bid))) (amount, all) = (1, false);
            string command = TacSimTradeAndShipState.FormatOneClickSellCommand(bid.ListingId, amount, all, trade.PortLockerVaultId);
            var act = new TacSimAct { Id = $"#{bid.ListingId}:locker", Label = $"Sell {TacSimTradeWords.Count(amount)} from the locker", IsOut = trade.IsSent(command), GoesOnce = true, IsIncome = true };
            if (bid.UnitPriceMinor <= 0L)
            {
                (act.Label, act.IsUnknown) = ("Unknown", true);
                return act;
            }
            act.Price = TacSimTradeWords.Signed(Brings(bid, amount));
            // The server takes one act of a player at a time. The view says once that a run goes.
            if (!trade.IsRunOut) act.Command = command;
            return act;
        }

        private static string GoodOf(MarketListingRow bid) => string.IsNullOrEmpty(bid.GoodCode) ? bid.ItemName : bid.GoodCode;
    }
}
