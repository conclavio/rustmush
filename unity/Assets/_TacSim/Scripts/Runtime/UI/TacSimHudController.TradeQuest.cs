using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What the open quest wants of the trade terminal: its rows, its amount and its port.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The need of the quest for which the player pressed a quantity on the strip. Until the next need, that number stands on its rows.</summary>
        private string _presetPressedFor;

        /// <summary>The row that the quest still trades here, in this shop if there is one, or null. It can be a row that is not read yet.</summary>
        public MarketListingRow QuestRow(string shopId)
        {
            if (_boundTradeState == null || _boundTradeState.Shops.Count == 0) return null;
            var isWanted = RowsOfTheQuest(shopId, stillOpen: true);
            var rows = _boundTradeState.RowsToFind().Where(row => _boundTradeState.ShopNamed(row.Shop) != null && isWanted(row)).ToList();
            // Of two supplies the band names the first.
            var supplies = SuppliesOfTheQuest(shopId);
            return rows.Find(row => row.Shop == shopId) ?? rows.Find(row => supplies.Count > 0 && supplies[0].MatchesListing(row, _boundTradeState)) ?? rows.FirstOrDefault();
        }

        /// <summary>The offer of what the quest needs in a shop of this port, or null. It can be a row that is not read yet.</summary>
        internal MarketListingRow OfferOf(QuestTradeNeed need) =>
            _boundTradeState.RowsToFind().FirstOrDefault(row => !row.IsWantedBid && _boundTradeState.ShopNamed(row.Shop) != null && need.MatchesListing(row, _boundTradeState));

        /// <summary>What the open quest needs of the open shop, and else of the port.</summary>
        internal bool TryResolveShopNeed(out QuestTradeNeed need, out List<QuestTradeNeed> all) => TryResolveNeedIn(_boundTradeState?.OpenShop?.Id, out need, out all);

        /// <summary>
        /// The same with a shop. What another quest trades waits while the tracked one has an act of its own here, so that the band over the
        /// board and the marks in it are about one quest. While the works is busy for the tracked one there is only to wait, so what another one
        /// trades here does not.
        /// </summary>
        private bool TryResolveNeedIn(string shopId, out QuestTradeNeed need, out List<QuestTradeNeed> all)
        {
            (need, all) = (default, null);
            if (QuestJournal == null || !QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var found, out var others, shopId)) return false;
            var tracked = QuestJournal.GetTrackedActiveQuest();
            // What has to be recorded or paid first comes before the goods of a later step too.
            if (tracked != null && (TacSimQuestJournal.RecordsNext(tracked) || TacSimQuestJournal.AllSoldOf(tracked) != null)) return false;
            if (tracked != null && found.QuestTitle != tracked.Title &&
                (tracked.CanFinishNow || tracked.ReadyToFinish || QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out _) || TryResolveRestock(tracked, out _) || QuestJournal.IsQuestRigRecoveryRequired(tracked)))
                return false;
            if (tracked != null && found.QuestTitle != tracked.Title && QuestJournal.WorksStepNow is { } works &&
                !(TacSimQuestProgress.IsWorksBusy(works) && _boundTradeState != null && _boundTradeState.RowsToFind().Any(row => found.MatchesListing(row, _boundTradeState))))
                return false;
            (need, all) = (found, others);
            return true;
        }

        /// <summary>
        /// What a quest that goes to a landing site still needs aboard for the flight, before anything is mined, and first what the open shop has.
        /// With the ship at another port it would go to the locker here, and what is next at the works comes before the flight.
        /// </summary>
        internal bool TryResolveRestock(MushActiveQuest quest, out List<QuestTradeNeed> supplies)
        {
            supplies = null;
            if (quest == null || !TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(quest, out var mining) || mining.MineDone || _boundTradeState?.IsShipKnownElsewhere == true || QuestJournal.WorksStepNow != null) return false;
            string shop = _boundTradeState?.OpenShop?.Id;
            supplies = QuestJournal.SuppliesFor(quest).OrderBy(need => shop != null && _boundTradeState.Listings.Exists(row => row.Shop == shop && need.MatchesListing(row, _boundTradeState)) ? 0 : 1).ToList();
            return supplies.Count > 0;
        }

        /// <summary>
        /// The fuel and the stores that the flight of the quest still lacks, in the order in which the band over the board names them: before an
        /// expedition, and with a load aboard for another port.
        /// </summary>
        internal List<QuestTradeNeed> SuppliesOfTheQuest(string shopId)
        {
            var none = new List<QuestTradeNeed>(0);
            var trade = _boundTradeState;
            if (trade == null || QuestJournal == null || trade.HasActiveVoyage || trade.IsShipKnownElsewhere) return none;
            if (TryResolveNeedIn(shopId, out var need, out _))
            {
                if (!TryResolveExchangeHaulDestination(need, out var to)) return none;
                var lacks = QuestJournal.SuppliesFor(need.QuestTitle, to.PortId, PortOfTheBoard);
                lacks.Reverse();
                return lacks;
            }
            return !QuestJournal.TryGetRefitHoldReadiness(trade, out _) && TryResolveRestock(QuestJournal.GetTrackedActiveQuest(), out var supplies) ? supplies : none;
        }

        /// <summary>What the line of the ship in the head marks: what the band says is still to be bought here, on every view and tab.</summary>
        internal QuestTradeNeed? NeedOfTheShip => TacSimTradeCall.Of(this, TacSimTradeView.ForSale)?.Wants;

        /// <summary>
        /// The rows that the quest wants traded now. That of a person is never one of them. Goods for another port are not traded here, and a run that is sold as well as
        /// bought is bought where it is for sale.
        /// </summary>
        /// <param name="stillOpen">Not what is bought already.</param>
        private Predicate<MarketListingRow> RowsOfTheQuest(string shopId, bool stillOpen)
        {
            var trade = _boundTradeState;
            if (QuestJournal == null) return row => false;
            var supplies = SuppliesOfTheQuest(shopId);
            bool IsSupply(MarketListingRow row) => supplies.Exists(one => one.MatchesListing(row, trade));
            if (TryResolveNeedIn(shopId, out var need, out _))
            {
                bool sails = TryResolveExchangeHaulDestination(need, out _);
                bool buys = !sails && trade.Listings.Exists(row => !row.IsWantedBid && need.MatchesListing(row, trade));
                bool isBought = stillOpen && need.StillNeeded(trade) == 0;
                return row => IsSupply(row) ||
                    (need.MatchesListing(row, trade) && !(row.IsWantedBid ? sails || buys : isBought));
            }
            if (QuestJournal.TryGetRefitHoldReadiness(trade, out var refit))
            {
                // What another quest wants later is no sale to make for this one.
                var keeps = QuestJournal.CargoToKeep(toAnyBuyer: false);
                return row => IsRefitClearBid(row, refit) && !keeps.Contains(TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.GoodCode));
            }
            return IsSupply;
        }

        /// <summary>
        /// What a keeper's counter in a talk marks for the quest: the good of the rows that the board marks too, whether the quest sells it there, and
        /// how much of it is still to be bought. No good when none of these rows is for the quest.
        /// </summary>
        internal (string Good, bool Sells, int Amount) QuestOfTheCounter(List<MarketListingRow> rows, string shopId)
        {
            if (_boundTradeState == null || !TryResolveNeedIn(shopId, out var need, out _)) return (string.Empty, false, 0);
            var isWanted = RowsOfTheQuest(shopId, stillOpen: false);
            var wanted = rows.FindAll(row => need.MatchesListing(row, _boundTradeState) && isWanted(row));
            if (wanted.Count == 0) return (string.Empty, false, 0);
            bool sells = wanted.TrueForAll(row => row.IsWantedBid);
            return (need.CommoditySlug, sells, sells ? 0 : Mathf.Max(1, need.StillNeeded(_boundTradeState)));
        }

        public void SelectCustomTradeQuantity(int qty)
        {
            _listingRowQuantities.Clear();
            _presetPressedFor = null;
            Exchange?.SetLot(qty);
        }

        /// <summary>The player picked a lot on the strip, so that of the quest gives way until its next need.</summary>
        private void LotPicked()
        {
            _listingRowQuantities.Clear();
            _presetPressedFor = TryResolveShopNeed(out var need, out _) ? NeedKey(need) : null;
        }

        internal bool TryResolveExchangeHaulDestination(QuestTradeNeed questNeed, out QuestDestinationHint haulDest)
        {
            haulDest = default;
            if (_boundTradeState == null || QuestJournal == null) return false;
            if (questNeed.WantsBuy || !questNeed.WantsSell) return false;
            if (_boundTradeState.GetHoldCommodityQuantity(questNeed.CommoditySlug) < Mathf.Max(1, questNeed.TargetQuantity))
                return false;
            // The step itself says where its goods are sold. An older server names the port in the words of the quest alone.
            if (questNeed.Step?.Objective?.SalePort is { Length: > 0 } sale)
                haulDest = new QuestDestinationHint(questNeed.QuestTitle, sale, TacSimTradeAndShipState.FormatArrivalPortDisplayName(sale));
            else if (!QuestJournal.TryGetActiveDestinationPort(out haulDest) || string.IsNullOrEmpty(haulDest.PortId))
                return false;
            string curPort = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : _activePortHint);
            string here = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(curPort);
            return !string.IsNullOrEmpty(here) && here != haulDest.PortId;
        }

        private bool IsRefitClearBid(MarketListingRow row, QuestRefitHoldReadiness refit)
        {
            if (row == null || !row.IsWantedBid || row.IsOfPerson || refit.Ready || _boundTradeState == null)
                return false;
            string gCode = row.GoodCode ?? string.Empty;
            string iName = row.ItemName ?? string.Empty;
            if (gCode.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                gCode.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                iName.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                iName.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (!refit.CargoEmpty)
            {
                if (!string.IsNullOrEmpty(gCode) && _boundTradeState.GetHoldCommodityQuantity(gCode) > 0)
                    return true;
                if (!string.IsNullOrEmpty(iName) && _boundTradeState.GetHoldCommodityQuantity(iName) > 0)
                    return true;
            }
            return false;
        }

        public bool ApplyQuestTradeQuantity()
        {
            if (_boundTradeState == null || QuestJournal == null)
                return false;
            QuestTradeNeed need = default;
            bool hasNeed = TryResolveShopNeed(out need, out _);
            if (!hasNeed && SuppliesOfTheQuest(_boundTradeState.OpenShop?.Id) is { Count: > 0 } supplies) (hasNeed, need) = (true, supplies[0]);
            if (!hasNeed)
            {
                var tracked = QuestJournal.GetTrackedActiveQuest();
                hasNeed = QuestJournal.TryGetOriginPortRestockNeed(tracked, out need);
            }
            if (!hasNeed || QuestQuantityHere(need) <= 0)
                return false;
            SelectCustomTradeQuantity(QuestQuantityHere(need));
            return true;
        }

        /// <summary>
        /// The quantity of a row that the quest needs, until the player chooses one: of an ask what is still missing, as far as it
        /// is listed and there is room for it, and of a bid the quest's amount, as far as it can be sold. 0 for every other row,
        /// and when nothing is missing.
        /// </summary>
        private int QuestRowQuantity(MarketListingRow row, QuestTradeNeed need)
        {
            if (row == null || !need.MatchesListing(row, _boundTradeState) || _presetPressedFor == NeedKey(need)) return 0;
            if (row.IsWantedBid) return Mathf.Min(need.TargetQuantity, TacSimTradeActs.Most(_boundTradeState, row));
            return Mathf.Min(need.StillNeeded(_boundTradeState), Mathf.Min(row.Quantity, _boundTradeState.RoomFor(row.GoodCode) ?? row.Quantity));
        }

        private static string NeedKey(QuestTradeNeed need) => $"{need.QuestTitle}|{need.CheckpointTitle}|{need.CommoditySlug}";

        /// <summary>
        /// The quest's quantity on this board: what is still to be bought, as far as there is room for it, or where only bids
        /// match, what is to be sold. 0 when nothing fits, and when there is nothing to buy or sell for it here.
        /// </summary>
        internal int QuestQuantityHere(QuestTradeNeed need)
        {
            var rows = _boundTradeState.Listings.FindAll(row => need.MatchesListing(row, _boundTradeState));
            bool sells = rows.Count > 0 && rows.TrueForAll(row => row.IsWantedBid);
            if (sells) return need.TargetQuantity;
            int left = LeftToBuy(need);
            return Mathf.Min(left, _boundTradeState.RoomFor(need.CommoditySlug) ?? left);
        }

        private int LeftToBuy(QuestTradeNeed need) => need.WantsBuy && !need.IsBoughtElsewhere(_boundTradeState) ? need.StillNeeded(_boundTradeState) : 0;
    }
}
