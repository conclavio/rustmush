using System;
using System.Collections.Generic;

namespace TacSim.World
{
    /// <summary>What a quest wants of a lot in the hold.</summary>
    internal enum TacSimHoldNote
    {
        /// <summary>It is sold at another port.</summary>
        SellThere,
        /// <summary>It is put into the works.</summary>
        TheWorksNeedsIt,
        /// <summary>It is sold here, which is the next act of the quest: the lot is marked, and neither kept aboard nor kept out of what can be sold to make room.</summary>
        SellsHere
    }

    /// <summary>
    /// What "Sell all" leaves aboard. Each of these lots has a button of its own. The run and the callout of the quest both ask here, so that
    /// the words before it are true after it.
    /// </summary>
    internal static class TacSimHoldStays
    {
        /// <summary>
        /// The goods that stay aboard for a quest, of all that the quests want (<see cref="TacSim.UI.TacSimQuestJournal.CargoOfTheQuests"/>). What a quest sells here is
        /// among them only while a person bids the most for it: a run sells each lot into its best bid, and that sale would not count. The lot's own button goes by the bid that counts.
        /// </summary>
        internal static ICollection<string> KeptOf(IReadOnlyDictionary<string, (TacSimHoldNote Note, string Port)> wants, TacSimTradeAndShipState trade)
        {
            var kept = new HashSet<string>(StringComparer.Ordinal);
            if (wants != null)
                foreach (var one in wants)
                    if (one.Value.Note != TacSimHoldNote.SellsHere || trade != null && trade.CargoLots.Exists(lot =>
                            lot != null && TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId) == one.Key && trade.BestBidHere(lot)?.IsOfPerson == true)) kept.Add(one.Key);
            return kept;
        }

        /// <param name="cargoOfTheQuests">The goods that an open quest wants elsewhere or in the works, by their code, or null.</param>
        /// <returns>The lots in the order of the hold, each with the words why.</returns>
        internal static IReadOnlyList<(HoldCargoLot Lot, string Why)> Of(TacSimTradeAndShipState trade, ICollection<string> cargoOfTheQuests)
        {
            var stays = new List<(HoldCargoLot, string)>();
            if (trade == null) return stays;
            foreach (var lot in trade.CargoLots)
                if (lot != null && !lot.IsSupply && WhyOf(trade, lot, cargoOfTheQuests) is { } why) stays.Add((lot, why));
            return stays;
        }

        private static string WhyOf(TacSimTradeAndShipState trade, HoldCargoLot lot, ICollection<string> cargoOfTheQuests)
        {
            string good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId);
            if (cargoOfTheQuests != null && cargoOfTheQuests.Contains(good)) return "for the quest";
            if (TacSimReference.IsFind(good)) return "a find is sold by itself";
            if (TacSimTradeAndShipState.IsPartGood(good) || lot.Category == "part") return "sold one at a time";
            var row = trade.FindGoodByNameOrCode(lot.GoodId);
            if (row?.GoodClass == "kit" || lot.Category == "kit") return "a kit is sold by itself";
            // What is counted by the round, the box or the canister is for the guns and the launchers of a unit.
            string unit = string.IsNullOrEmpty(lot.Unit) ? row?.LedgerUnit : lot.Unit;
            return unit == "round" || unit == "box" || unit == "canister" ? "munitions are sold by themselves" : null;
        }
    }
}
