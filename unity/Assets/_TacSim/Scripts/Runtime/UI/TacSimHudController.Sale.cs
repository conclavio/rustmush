using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>For sale and Wanted: what their view needs of the client, and what the tests ask of them.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimSaleView Sale { get; private set; }

        /// <summary>The amounts that the player set in rows of the board, by the key of the row (<see cref="TacSimSaleBoard.KeyOf"/>).</summary>
        private readonly Dictionary<string, int> _listingRowQuantities = new Dictionary<string, int>();

        private void PutSale()
        {
            _listingRowQuantities.Clear();
            Sale = new TacSimSaleView(this, Exchange.Into, _uiFont);
            Sale.SetShown(false);
            Exchange.Put(Sale, TacSimTradeView.ForSale, TacSimTradeView.Wanted);
        }

        internal void SetSaleAmount(ulong listingId, int amount)
        {
            KeepSaleAmount(TacSimSaleBoard.KeyOf(listingId), amount);
            if (Terminal.IsOpen) DrawTerminal();
        }

        /// <summary>The same for the view itself, which draws only that row.</summary>
        internal void KeepSaleAmount(string key, int amount) => _listingRowQuantities[key] = Math.Max(1, amount);

        internal void ForgetSaleAmounts() => _listingRowQuantities.Clear();

        internal void AskForMoreOfTheBoard(ulong afterListingId)
        {
            OnLoadMoreTradeRequested?.Invoke(afterListingId);
            // Nothing else says that the page is on its way now.
            if (Terminal.IsOpen) DrawTerminal();
        }

        // ---- The player's own listings ------------------------------------------------------------------------

        private readonly PortFeedPane _ownListings = new PortFeedPane(TacSimMarketBooks.Feed, TacSimListingRows.Listings);
        /// <summary>What the player has listed, and the organizations that they act for.</summary>
        internal PortSectionView OwnListings => _ownListings.View(TacSimListingRows.Listings);

        /// <summary>
        /// In each frame. `listings` has the player's own bids among the others and does not say which ones they are, so this section is asked for while that
        /// matters: under Wanted for somebody who has goods here, and while the cargo window needs it, and for the dossier, which says that a ship is for sale.
        /// </summary>
        private void FollowOwnListings(PortFeedStore feeds) => _ownListings.Follow(
            IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Exchange && Exchange.View == TacSimTradeView.Wanted && _boundTradeState is { } trade &&
            (trade.HoldStock.Any() || trade.LockerStock.Any()) || Cargo is { NeedsReasons: true } || Dossier is { } dossier && dossier.Shows(TacSimDossierPage.Ship), feeds);

        /// <summary>Null while nobody told. When it could not be read the sale stands, and the server answers it.</summary>
        private bool? IsOwnBid(ulong listing)
        {
            var view = OwnListings;
            if (view.Data != null) return (view.Data["rows"].AsArray() ?? new List<JsonNode>()).Exists(row => row.Str("side") == "bid" && row.Long("id", -1L) == (long)listing);
            return view.State == PortSectionState.Loading ? (bool?)null : false;
        }

        /// <summary>What the board is drawn for: what the player picked, and what the quest wants of it.</summary>
        internal TacSimSaleAsk AskOfTheSale(TacSimTradeView view, TacSimTradeTrip trip)
        {
            var trade = _boundTradeState;
            bool needs = TryResolveShopNeed(out var need, out _);
            var isWanted = RowsOfTheQuest(trade.OpenShop?.Id, stillOpen: true);
            var supplies = SuppliesOfTheQuest(trade.OpenShop?.Id);
            return new TacSimSaleAsk
            {
                View = view, Search = Exchange.Search, Lot = Exchange.Lot, IsMax = Exchange.IsMax, Typed = _listingRowQuantities, Trip = trip,
                OfQuest = row => isWanted(row) ? QuestWordsOf(row, needs ? need : (QuestTradeNeed?)null, supplies) : null,
                NotForTheRun = row => QuestJournal?.NotForTheRun(row),
                QuestAmount = row => needs ? QuestRowQuantity(row, need) : 0,
                IsOwn = row => IsOwnBid(row.ListingId), Refused = Exchange.Refusals.Of, Stop = ShipStop,
                OpenShop = OpenShopOfTheSearch,
            };
        }

        /// <summary>The next step of the quest is a row of another shop. What is bought there stands in one view, and what is for sale in the other.</summary>
        internal void ShowRowOfTheQuest(MarketListingRow row)
        {
            Exchange.Pick(row.IsWantedBid ? TacSimTradeView.Wanted : TacSimTradeView.ForSale);
            ShowShop(row.Shop);
        }

        /// <summary>The bids that the search has found are in that shop, so it holds there too.</summary>
        private void OpenShopOfTheSearch(string shopId)
        {
            string search = Exchange.Search;
            ShowShop(shopId);
            if (search.Length > 0) Exchange.Find(search);
        }

        private string QuestWordsOf(MarketListingRow row, QuestTradeNeed? need, List<QuestTradeNeed> supplies)
        {
            var trade = _boundTradeState;
            string Amount(QuestTradeNeed of, int units) => TacSimTradeWords.Amount(units, trade.FindGoodByNameOrCode(of.CommoditySlug)?.LedgerUnit);
            if (need is { } one && one.MatchesListing(row, trade))
                return row.IsWantedBid ? $"for the quest: {Amount(one, one.TargetQuantity)} to sell" : $"for the quest: {Amount(one, one.StillNeeded(trade))} to buy";
            if (row.IsWantedBid) return "for the quest: the yard needs an empty hold";
            var lack = supplies.Find(supply => supply.MatchesListing(row, trade));
            return $"for the quest: {Amount(lack, lack.StillNeeded(trade))} to buy for the flight";
        }

        // ---- What the client and the tests ask by the old names -----------------------------------------------

        public void SetExchangeSearchQuery(string query) => Exchange?.Find(query);
        public string ActiveExchangeSearchQuery => Exchange.Search;
        public InputField ExchangeSearchInputForTests => Exchange.SearchField.Input;

        /// <summary>How many listings the open view shows, how many of them the quest wants, and the first of them.</summary>
        public int VisibleExchangeListingCardCount => Sale?.Shown?.Listings.Count ?? 0;
        public int HighlightedQuestListingCount => Sale?.Shown?.OfQuest ?? 0;
        public ulong FirstExchangeListingIdSnapshot => Sale?.Shown?.Listings.FirstOrDefault()?.ListingId ?? 0UL;
        public string FirstExchangeListingTextSnapshot
        {
            get
            {
                var rows = Sale?.Shown?.Rows;
                for (int i = 0; rows != null && i < rows.Count; i++)
                    if (rows[i].Group == null) return Sale.List.Table.Shown[i];
                return string.Empty;
            }
        }

        public int GetListingEffectiveQuantityForTests(ulong listingId)
        {
            var row = _boundTradeState?.Listings.Find(one => one.ListingId == listingId);
            return row == null ? 1 : TacSimSaleBoard.AmountOf(_boundTradeState, row, AskOfTheSale(Exchange.View, null)).Amount;
        }

        public void StepListingQuantityForTests(ulong listingId, int delta)
        {
            var row = _boundTradeState?.Listings.Find(one => one.ListingId == listingId);
            if (row != null) SetSaleAmount(listingId, Mathf.Clamp(GetListingEffectiveQuantityForTests(listingId) + delta, 1, TacSimTradeActs.Most(_boundTradeState, row)));
        }

        public void SetListingMaxQuantityForTests(ulong listingId)
        {
            var row = _boundTradeState?.Listings.Find(one => one.ListingId == listingId);
            if (row != null) SetSaleAmount(listingId, TacSimTradeActs.Most(_boundTradeState, row));
        }
    }
}
