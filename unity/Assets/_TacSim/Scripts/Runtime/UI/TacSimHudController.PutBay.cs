using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The ship bay and the core shop of the tab Works &amp; yard, and what the bay asks of the other tabs.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutBay()
        {
            Works.Put(TacSimWorksSection.ShipBay, new TacSimBayView(this, Works, _uiFont));
            Works.Put(TacSimWorksSection.CoreShop, new TacSimCoreView(this, Works, _uiFont));
        }

        /// <summary>
        /// How much of a good lies in the hold of this ship, sold and held goods too, as the workshop counts it, and how much of that is free. Null when
        /// nobody has told what is in there: it is not the ship of the player, it is not docked here, its hold is not theirs to read, or the last try to read it
        /// failed. A figure of before would have them buy twice what they have bought since.
        /// </summary>
        /// <param name="hull">The number of its hull, such as `#411`.</param>
        internal (long All, long Free)? AboardOf(string hull, string good)
        {
            if (string.IsNullOrEmpty(hull) || !(Trade is { IsShipDockedHere: true, HasAuthoritativeStowage: true } trade) || trade.ShipHullId != hull || trade.ShipView.Trouble != null) return null;
            bool isPart = TacSimTradeAndShipState.IsPartGood(good);
            return (TacSimTradeAndShipState.UnitsOf(trade.HoldStock, good, lot => lot.Quantity),
                TacSimTradeAndShipState.UnitsOf(trade.HoldStock, good, lot => System.Math.Max(0, (isPart ? lot.Quantity : lot.MovableQuantity) - lot.HandingOverQuantity)));
        }

        /// <summary>Opens the Exchange with a good in its search, by the name that the board or the hold has for it: the player reads that search.</summary>
        /// <param name="label">What the server calls it, for one that neither of them has.</param>
        internal void FindOnExchange(string good, string label)
        {
            string code = TacSimTradeAndShipState.CanonicalCargoGoodSlug(good);
            label = Trade?.Listings.Find(row => TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.GoodCode) == code)?.ItemName ??
                Trade?.HoldStock.FirstOrDefault(lot => TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId) == code)?.Label ?? label;
            JumpFromHistoryToExchange(TacSimTradeWords.NameOf(Trade, good, label, isAsset: false));
        }
    }
}
