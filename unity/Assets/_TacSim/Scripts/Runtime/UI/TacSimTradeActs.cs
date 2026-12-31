using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The two acts of the trade terminal, a purchase and a sale, with their words, their price and why they are off. Every view asks here, so
    /// that the same trade reads the same everywhere. Nothing is sent from here: the desk of a view sends with <see cref="TacSimHudController.SendTrade"/>.
    /// </summary>
    internal static class TacSimTradeActs
    {
        private const string BuyWord = "+market/buy", SellWord = "+market/sell";
        /// <summary>Why the hold neither takes nor gives goods, for a button.</summary>
        internal const string Cleared = "Cleared to leave";
        /// <summary>The same as a sentence, for a button that keeps its own name.</summary>
        internal const string ClearedReason = "Your ship is cleared to leave, so nothing goes into the hold or out of it now.";

        /// <summary>Whether a line is a purchase or a sale on the board of a port.</summary>
        internal static bool IsTrade(string line) => line != null && (line.StartsWith(BuyWord + " ", StringComparison.Ordinal) || line.StartsWith(SellWord + " ", StringComparison.Ordinal));

        /// <summary>
        /// What a trade is about without its amount: <c>+market/sell 17=all</c> and <c>+market/sell 17=20</c> are both
        /// <c>+market/sell 17</c>. Any other line is itself.
        /// </summary>
        internal static string ListingOf(string line)
        {
            line = line?.Trim() ?? string.Empty;
            int amount = IsTrade(line) ? line.IndexOf('=') : -1;
            return amount < 0 ? line : line.Substring(0, amount).TrimEnd();
        }

        /// <summary>The number of the listing that a trade names, or 0.</summary>
        internal static ulong NumberOf(string line)
        {
            string trade = IsTrade(line?.Trim()) ? ListingOf(line) : string.Empty;
            return ulong.TryParse(trade.Substring(trade.IndexOf(' ') + 1).TrimStart('#'), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ? id : 0UL;
        }

        private static long UnitMinor(MarketListingRow row) => row.UnitPriceMinor > 0L ? row.UnitPriceMinor : TacSimTradeAndShipState.RoundHalfUp((double)(row.UnitPriceMajor * 100m));

        /// <summary>The good with its amount, for the sentence of the deed: "25 t of reaction mass", "2 × survey rover", and a hull by its name.</summary>
        private static string Goods(TacSimTradeAndShipState trade, MarketListingRow row, int amount)
        {
            string name = TacSimTradeWords.NameOf(trade, row.GoodCode, row.ItemName, row.IsAsset, row.ListingId);
            return row.IsAsset ? name : TacSimTradeWords.Goods(amount, trade.FindGoodByNameOrCode(row.GoodCode)?.LedgerUnit, name);
        }

        /// <summary>
        /// Buys so many units of an offer, on the second press. Its number is <c>#65:buy</c>. Off, the reason stands on the button. Only one
        /// for which the money is short has its price then.
        /// </summary>
        /// <param name="after">A sentence that stands behind the deed, or null (<see cref="TacSimQuestJournal.NotForTheRun"/>).</param>
        internal static TacSimAct Buy(TacSimTradeAndShipState trade, MarketListingRow row, int amount, string after = null)
        {
            if (row.SoldWhole && row.Quantity > 0) amount = row.Quantity;
            amount = Math.Max(1, amount);
            var act = new TacSimAct { Id = $"#{row.ListingId}:buy", Label = $"Buy {TacSimTradeWords.Count(amount)}" };
            long unit = UnitMinor(row);
            string command = trade.FormatOneClickAtomicBuyCommand(row.ListingId, amount, unit);
            if (command == null || row.QuantityUnknown)
            {
                (act.Label, act.IsUnknown) = ("Unknown", true);
                return act;
            }
            string price = TacSimKitWords.Credits(unit * amount);
            act.IsOut = trade.IsSent(command);
            if (WhyNoRoom(trade, row, amount) is { } why)
            {
                act.Label = why;
                return act;
            }
            act.Price = price;
            string shortBy = trade.ShortText(unit * amount);
            if (shortBy.Length > 0) act.Label = shortBy;
            // The server takes one act of a player at a time. The view says once that a run goes.
            if (shortBy.Length > 0 || trade.IsRunOut) return act;
            act.Command = command;
            act.Names = $"buys {Goods(trade, row, amount)}{(string.IsNullOrEmpty(row.VendorName) ? string.Empty : $" from {row.VendorName}")} for {price}{(after == null ? string.Empty : $". {after}")}";
            return act;
        }

        /// <summary>Why so many units cannot be bought, for the button, or null. It says nothing of the money.</summary>
        private static string WhyNoRoom(TacSimTradeAndShipState trade, MarketListingRow row, int amount)
        {
            if (row.Quantity <= 0) return "Sold out";
            // A hull passes by title.
            if (row.IsAsset) return null;
            if (trade.IsClearedToLeave) return Cleared;
            if (trade.CanTakeGoodsHere == false) return "No locker";
            if (!(RoomHere(trade, row) is { } room) || room >= amount) return null;
            if (room == 0 && !trade.IsShipDockedHere) return "Locker full";
            var good = trade.FindGoodByNameOrCode(row.GoodCode);
            return room == 0 && good?.Stowage != "stow.propellant" && good?.Stowage != "stow.provisions" ? "Hold full" : $"Room for {TacSimTradeWords.Amount(room, good?.LedgerUnit)}";
        }

        /// <summary>How much more of it fits where goods that are bought here go, or null when nothing tells.</summary>
        private static int? RoomHere(TacSimTradeAndShipState trade, MarketListingRow row) =>
            row.IsAsset ? null : trade.IsShipDockedHere ? trade.RoomFor(row.GoodCode) : trade.LockerRoomFor(row.GoodCode);

        /// <summary>Sells so many units into a bid, on one press and once. The price is what the player gets (<see cref="TacSimTradeAndShipState.NetOfSale"/>).</summary>
        /// <param name="all">All that the bid takes, by the server's own count. The button still says how many that are.</param>
        /// <param name="id">The number of the act, for a lot of the hold or a row of the board.</param>
        internal static TacSimAct Sell(TacSimTradeAndShipState trade, MarketListingRow bid, int amount, bool all, string id)
        {
            // A part goes alone, whatever the player has of it.
            if (TacSimTradeAndShipState.IsPartGood(bid.GoodCode)) (amount, all) = (1, false);
            amount = Math.Max(1, amount);
            int? free = trade.SellableInto(bid);
            string command = TacSimTradeAndShipState.SellCommandFor(bid, amount, all);
            var act = new TacSimAct { Id = id, Label = all && amount >= free ? "Sell all" : $"Sell {TacSimTradeWords.Count(amount)}", IsOut = trade.IsSent(command), GoesOnce = true, IsIncome = true };
            if (bid.QuantityUnknown)
            {
                (act.Label, act.IsUnknown) = ("Unknown", true);
                return act;
            }
            string why = !bid.IsFunded ? "Unfunded" : free == null ? "No ship here" : bid.Quantity <= 0 ? "Takes no more" : trade.IsClearedToLeave ? Cleared : null;
            if (why != null)
            {
                act.Label = why;
                return act;
            }
            act.Price = TacSimTradeWords.Signed(TacSimSale.Said(trade, bid, amount));
            if (free > 0 && !trade.IsRunOut) act.Command = command;
            return act;
        }

        /// <summary>
        /// The most that one trade can be for, and never less than 1: of an offer what is there, what has room and what the money covers, and
        /// of a bid what it takes and what the player has. The one rule for Max.
        /// </summary>
        internal static int Most(TacSimTradeAndShipState trade, MarketListingRow row)
        {
            if (trade == null || row == null) return 1;
            if (row.IsWantedBid)
                return TacSimTradeAndShipState.IsPartGood(row.GoodCode) ? 1 : Math.Max(1, Math.Min(trade.SellableInto(row) ?? 0, row.Quantity));
            if (row.SoldWhole || row.IsAsset) return Math.Max(1, row.Quantity);
            long most = row.Quantity;
            if (RoomHere(trade, row) is { } room) most = Math.Min(most, room);
            long unit = UnitMinor(row);
            if (trade.HasCreditBalance && unit > 0L) most = Math.Min(most, Math.Max(0L, trade.CreditsMinor) / unit);
            return (int)Math.Max(1L, most);
        }
    }
}
