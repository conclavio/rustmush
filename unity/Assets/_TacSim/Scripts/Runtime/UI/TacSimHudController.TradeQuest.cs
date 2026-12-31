using System;
using System.Collections.Generic;
using System.Linq;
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
            return rows.Find(row => row.Shop == shopId) ?? rows.FirstOrDefault();
        }

        /// <summary>What the open quest needs of the open shop, and else of the port.</summary>
        private bool TryResolveShopNeed(out QuestTradeNeed need, out List<QuestTradeNeed> all)
        {
            need = default;
            all = null;
            return QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out need, out all, _boundTradeState?.OpenShop?.Id);
        }

        /// <summary>
        /// The rows that the quest wants traded now. Goods for another port are not traded here, and a run that is sold as well as
        /// bought is bought where it is for sale.
        /// </summary>
        /// <param name="stillOpen">Not what is bought already.</param>
        private Predicate<MarketListingRow> RowsOfTheQuest(string shopId, bool stillOpen)
        {
            var trade = _boundTradeState;
            if (QuestJournal == null) return row => false;
            if (QuestJournal.TryResolveContextualTradeNeed(trade, out var need, out _, shopId))
            {
                bool sails = TryResolveExchangeHaulDestination(need, out _);
                bool buys = !sails && trade.Listings.Exists(row => !row.IsWantedBid && need.MatchesListing(row, trade));
                bool isBought = stillOpen && need.StillNeeded(trade) == 0;
                return row => IsRestockAsk(row, sails) ||
                    (need.MatchesListing(row, trade) && !(row.IsWantedBid ? sails || buys : isBought));
            }
            if (QuestJournal.TryGetRefitHoldReadiness(trade, out var refit)) return row => IsRefitClearBid(row, refit);
            var tracked = QuestJournal.GetTrackedActiveQuest();
            bool restocks = tracked != null && TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(tracked, out var mining) && !mining.MineDone &&
                QuestJournal.TryGetOriginPortRestockNeed(tracked, out _);
            return row => IsRestockAsk(row, restocks);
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

        private bool TryResolveExchangeHaulDestination(QuestTradeNeed questNeed, out QuestDestinationHint haulDest)
        {
            haulDest = default;
            if (_boundTradeState == null || QuestJournal == null) return false;
            if (questNeed.WantsBuy || !questNeed.WantsSell) return false;
            if (_boundTradeState.GetHoldCommodityQuantity(questNeed.CommoditySlug) < Mathf.Max(1, questNeed.TargetQuantity))
                return false;
            if (!QuestJournal.TryGetActiveDestinationPort(out haulDest) || string.IsNullOrEmpty(haulDest.PortId))
                return false;
            string curPort = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : _activePortHint);
            string here = TacSimTradeAndShipState.ResolveCanonicalVenuePortId(curPort);
            return !string.IsNullOrEmpty(here) && here != haulDest.PortId;
        }

        public bool JumpFromExchangeToQuestSailing()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            return ApplyQuestDestinationPort();
        }

        public void JumpFromExchangeToRefitYard()
        {
            SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
            EconomyPanels?.ShowYard();
        }

        private bool IsRestockAsk(MarketListingRow row, bool showSailJump)
        {
            if (!showSailJump || row == null || row.IsWantedBid || _boundTradeState == null)
                return false;
            bool fuelMissing = _boundTradeState.TankTonnes <= 0;
            bool storesMissing = _boundTradeState.StoresCrewDays <= 0;
            if (!fuelMissing && !storesMissing) return false;
            string gCode = row.GoodCode ?? string.Empty;
            string iName = row.ItemName ?? string.Empty;
            if (storesMissing &&
                (gCode.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 iName.IndexOf("provisions", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            if (fuelMissing &&
                (gCode.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 iName.IndexOf("propellant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 iName.IndexOf("reaction mass", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            return false;
        }

        private bool IsRefitClearBid(MarketListingRow row, QuestRefitHoldReadiness refit)
        {
            if (row == null || !row.IsWantedBid || refit.Ready || _boundTradeState == null)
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

        private void ResolveExchangeRouteNeeds(
            out string destCode,
            out string destLabel,
            out int needFuelT,
            out int needStoresD)
        {
            destCode = BoundPort ?? string.Empty;
            destLabel = TacSimTradeAndShipState.FormatArrivalPortDisplayName(destCode);
            var passage = _boundTradeState?.Passages.To(destCode);
            needFuelT = passage != null ? _boundTradeState.FuelForVoyage(passage) ?? 0 : 0;
            needStoresD = passage?.StoresNeededDays ?? 0;
        }

        public bool ApplyQuestTradeQuantity()
        {
            if (_boundTradeState == null || QuestJournal == null)
                return false;
            QuestTradeNeed need = default;
            bool hasNeed = TryResolveShopNeed(out need, out _);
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
        private int QuestQuantityHere(QuestTradeNeed need)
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
