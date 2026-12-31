using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old Exchange: its strips, its list and what its parts share.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>What several parts of the old Exchange read while it is drawn once.</summary>
        private sealed class BoardDraw
        {
            public TacSimHudController Hud;
            public TacSimShop shop;
            public List<MarketListingRow> listings;
            public List<IGrouping<string, MarketListingRow>> folded;
            public List<TacSimTradeAndShipState.BulletinCommoditySpreadRow> allBulletinSpreads;
            public Predicate<MarketListingRow> isWantedNow;
            public QuestTradeNeed questNeed;
            public QuestRefitHoldReadiness refitReadiness;
            public RectTransform contentRt;
            public bool hasQuestNeed, showSailJump, hasRefitPrep, hasPreExpRestock, allowRestockAsks, questTradesHere, showBanner;
            public int needFuelT, needStoresD, totalListingCount;
            public float bannerCursorTop;
            /// <summary>The list is drawn, and no further part has anything to add.</summary>
            public bool IsDone;

            public bool IsShown(MarketListingRow row) => Hud.PassesExchangeFilter(row, isWantedNow(row));
        }

        // The parts of the old Exchange, each in the file of the view that takes its place. A part whose file is gone draws nothing.
        partial void BuildOldQuest();
        partial void BuildOldHold();
        partial void BuildOldLoad();
        partial void BuildOldSpreads();
        partial void BuildOldHoldPane();
        partial void ForgetOldSale();
        partial void ForgetOldHold();
        partial void DrawOldQuest(BoardDraw d);
        partial void DrawOldTopUp(BoardDraw d);
        partial void DrawOldHold(BoardDraw d);
        partial void DrawOldLoad(BoardDraw d);
        partial void DrawOldSpreads(BoardDraw d);
        partial void DrawOldSale(BoardDraw d);

        private Transform _listingsContentRoot;
        private ScrollRect _listingsScrollRect;
        private Scrollbar _listingsScrollbar;
        private readonly List<Image> _qtyPresetImages = new List<Image>();
        private readonly List<Image> _exchangeFilterImages = new List<Image>();
        private readonly List<Text> _exchangeFilterLabels = new List<Text>();

        public enum ExchangeListingFilter
        {
            All = 0,
            BuyAsks = 1,
            SellBids = 2,
            Spreads = 3
        }

        private ExchangeListingFilter _exchangeListingFilter = ExchangeListingFilter.All;
        private InputField _exchangeSearchInput;
        private Button _exchangeSearchClearBtn;
        private Button _exchangeQuickInHoldBtn;
        private Image _exchangeQuickInHoldImg;
        private Button _exchangeQuickProfitableBtn;
        private Image _exchangeQuickProfitableImg;
        private Button _exchangeSpreadsFromHereBtn;
        private Image _exchangeSpreadsFromHereImg;
        private string _exchangeSearchQuery = string.Empty;
        private bool _exchangeOnlyInHold;
        private bool _exchangeOnlyProfitable;
        private bool _exchangeSpreadsFromHereOnly;

        public ScrollRect ListingsScrollRectForTests => _listingsScrollRect;
        public Scrollbar ListingsScrollbarForTests => _listingsScrollbar;
        public ExchangeListingFilter ActiveExchangeListingFilter => _exchangeListingFilter;
        public string ActiveExchangeSearchQuery => _exchangeSearchQuery;
        public bool ExchangeOnlyInHold => _exchangeOnlyInHold;
        public bool ExchangeOnlyProfitable => _exchangeOnlyProfitable;
        public bool ExchangeSpreadsFromHereOnly => _exchangeSpreadsFromHereOnly;
        public InputField ExchangeSearchInputForTests => _exchangeSearchInput;
        public int VisibleExchangeListingCardCount { get; private set; }
        private readonly Dictionary<ulong, int> _listingRowQuantities = new Dictionary<ulong, int>();
        private GameObject _emptyListingsRow;
        private Text _emptyListingsText;
        private GameObject _loadMoreListingsRow;
        private Text _loadMoreListingsText;
        /// <summary>One for each shop whose bids the whole port does not list.</summary>
        private readonly List<GameObject> _foldedShopRows = new List<GameObject>();
        private RectTransform _listingsViewportRect;
        private GameObject _exchangeHiddenBanner;
        private Text _exchangeHiddenText;
        /// <summary>The port whose board the filter was set for.</summary>
        private string _filteredVenue = string.Empty;
        private Text _exchangeHiddenBtnLbl;
        /// <summary>The shop that the strip leads to, or null while the strip is about a filter.</summary>
        private string _exchangeHiddenShopId;
        private Button _exchangeShopBtn;
        private Text _exchangeShopBtnLbl;
        private Action _loadMoreAction;
        private string _lastListingsSignature;

        public int HighlightedQuestListingCount { get; private set; }
        public ulong FirstExchangeListingIdSnapshot { get; private set; }
        public string FirstExchangeListingTextSnapshot { get; private set; } = string.Empty;

        /// <summary>The board as it opens: one side of it or all, and nothing of an earlier search.</summary>
        private void ShowBoard(ExchangeListingFilter side)
        {
            ResetExchangeSearchFilters(rebuild: false);
            SelectExchangeListingFilter(side);
        }

        public void SelectExchangeListingFilter(ExchangeListingFilter filter)
        {
            _exchangeListingFilter = filter;
            if (!string.IsNullOrEmpty(_boundTradeState?.ActiveVenue)) _filteredVenue = _boundTradeState.ActiveVenue;
            RefreshExchangeFilterVisuals();
            _lastListingsSignature = null;
            if (_tradePanel != null && _tradePanel.activeSelf)
                RebuildListingCards();
            else if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SetExchangeSearchQuery(string query)
        {
            string normalized = (query ?? string.Empty).Trim();
            _exchangeSearchQuery = normalized;
            if (_exchangeSearchInput != null && _exchangeSearchInput.text != (query ?? string.Empty))
                _exchangeSearchInput.SetTextWithoutNotify(query ?? string.Empty);
            if (_exchangeSearchClearBtn != null)
                _exchangeSearchClearBtn.gameObject.SetActive(!string.IsNullOrEmpty(normalized));
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SetExchangeOnlyInHold(bool enabled)
        {
            _exchangeOnlyInHold = enabled;
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void SetExchangeOnlyProfitable(bool enabled)
        {
            _exchangeOnlyProfitable = enabled;
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public void ResetExchangeSearchFilters(bool rebuild = true)
        {
            _exchangeSearchQuery = string.Empty;
            _exchangeOnlyInHold = false;
            _exchangeOnlyProfitable = false;
            _exchangeSpreadsFromHereOnly = false;
            if (_exchangeSearchInput != null)
                _exchangeSearchInput.SetTextWithoutNotify(string.Empty);
            if (_exchangeSearchClearBtn != null)
                _exchangeSearchClearBtn.gameObject.SetActive(false);
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (rebuild && _boundTradeState != null)
                RebuildListingCards();
        }

        private void RefreshExchangeQuickFilterVisuals()
        {
            bool spreadsActive = _exchangeListingFilter == ExchangeListingFilter.Spreads;
            if (_exchangeQuickInHoldBtn != null)
                _exchangeQuickInHoldBtn.gameObject.SetActive(!spreadsActive);
            if (_exchangeQuickProfitableBtn != null)
                _exchangeQuickProfitableBtn.gameObject.SetActive(!spreadsActive);
            if (_exchangeSpreadsFromHereBtn != null)
                _exchangeSpreadsFromHereBtn.gameObject.SetActive(spreadsActive);
            if (_exchangeQuickInHoldImg != null)
                _exchangeQuickInHoldImg.color = _exchangeOnlyInHold
                    ? new Color(0.18f, 0.50f, 0.68f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            if (_exchangeQuickProfitableImg != null)
                _exchangeQuickProfitableImg.color = _exchangeOnlyProfitable
                    ? new Color(0.14f, 0.54f, 0.36f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            if (_exchangeSpreadsFromHereImg != null)
                _exchangeSpreadsFromHereImg.color = _exchangeSpreadsFromHereOnly
                    ? new Color(0.14f, 0.54f, 0.36f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
        }

        /// <summary>What the filter shows and what it hides, in words.</summary>
        private string HiddenByFilterText(int asks, int bids)
        {
            var only = new List<string>(3);
            if (_exchangeListingFilter == ExchangeListingFilter.BuyAsks) only.Add("offers to buy");
            if (_exchangeListingFilter == ExchangeListingFilter.SellBids) only.Add("bids you can sell to");
            if (_exchangeOnlyInHold) only.Add("what is in your hold");
            if (_exchangeOnlyProfitable) only.Add("what pays a profit");
            if (_exchangeSearchQuery.Length > 0) only.Add($"what matches \"{_exchangeSearchQuery}\"");
            var hidden = new List<string>(2);
            if (asks > 0) hidden.Add($"{asks} {(asks == 1 ? "offer" : "offers")} to buy");
            if (bids > 0) hidden.Add($"{bids} {(bids == 1 ? "bid" : "bids")} to sell to");
            return $"Showing only {string.Join(" and ", only)}. {string.Join(" and ", hidden)} {(asks + bids == 1 ? "is" : "are")} hidden.";
        }

        /// <param name="ofTheQuest">Whether the open step of the quest trades this row. Then only a search and IN HOLD hide it.</param>
        private bool PassesExchangeFilter(MarketListingRow row, bool ofTheQuest)
        {
            if (!ofTheQuest && _exchangeListingFilter != ExchangeListingFilter.All && row.IsWantedBid != (_exchangeListingFilter == ExchangeListingFilter.SellBids))
                return false;
            if (!string.IsNullOrEmpty(_exchangeSearchQuery))
            {
                string q = _exchangeSearchQuery;
                string idToken = "#" + row.ListingId.ToString();
                bool textHit =
                    (!string.IsNullOrEmpty(row.ItemName) && row.ItemName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(row.GoodCode) && row.GoodCode.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(row.VendorName) && row.VendorName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(row.Venue) && row.Venue.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    idToken.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    row.ListingId.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!textHit) return false;
            }
            if (_exchangeOnlyInHold)
            {
                int held = Math.Max(
                    _boundTradeState.GetHoldCommodityQuantity(row.GoodCode),
                    _boundTradeState.GetHoldCommodityQuantity(row.ItemName));
                if (held <= 0) return false;
            }
            if (_exchangeOnlyProfitable && !ofTheQuest)
            {
                if (!row.IsWantedBid)
                {
                    string venueForHint = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue) ? _boundTradeState.ActiveVenue : row.Venue;
                    if (!_boundTradeState.TryComputeAskResaleProfit(venueForHint, row, 1, out long projMinor, out _) || projMinor <= 0)
                        return false;
                }
                else
                {
                    if (!row.IsFunded) return false;
                    int held = Math.Max(
                        _boundTradeState.GetHoldCommodityQuantity(row.GoodCode),
                        _boundTradeState.GetHoldCommodityQuantity(row.ItemName));
                    if (held <= 0) return false;
                    if (!_boundTradeState.TryComputeBidProfitPreview(row, 1, out _, out long netMinor, out _, out bool hasBasis) ||
                        !hasBasis || netMinor <= 0)
                        return false;
                }
            }
            return true;
        }

        private void RefreshExchangeFilterVisuals()
        {
            for (int i = 0; i < _exchangeFilterImages.Count; i++)
            {
                if (_exchangeFilterImages[i] == null) continue;
                bool active = i == (int)_exchangeListingFilter;
                Color activeColor = i == (int)ExchangeListingFilter.BuyAsks
                    ? new Color(0.14f, 0.52f, 0.36f, 1f)
                    : (i == (int)ExchangeListingFilter.SellBids
                        ? new Color(0.56f, 0.36f, 0.12f, 1f)
                        : (i == (int)ExchangeListingFilter.Spreads
                            ? new Color(0.14f, 0.48f, 0.58f, 1f)
                            : new Color(0.20f, 0.58f, 0.74f, 1f)));
                _exchangeFilterImages[i].color = active ? activeColor : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            }
            RefreshExchangeQuickFilterVisuals();
        }

        private void UpdateExchangeFilterCounts(int totalCount, int askCount, int bidCount, int spreadCount)
        {
            if (_exchangeFilterLabels.Count >= 3)
            {
                // There are pages that were not read.
                string more = _boundTradeState.NextAfterListingId.HasValue ? "+" : string.Empty;
                if (_exchangeFilterLabels[0] != null) _exchangeFilterLabels[0].text = $"ALL ({totalCount}{more})";
                if (_exchangeFilterLabels[1] != null) _exchangeFilterLabels[1].text = $"BUY ({askCount}{more})";
                if (_exchangeFilterLabels[2] != null) _exchangeFilterLabels[2].text = $"SELL ({bidCount}{more})";
            }
            if (_exchangeFilterLabels.Count >= 4 && _exchangeFilterLabels[3] != null)
            {
                _exchangeFilterLabels[3].text = $"SPREADS ({spreadCount})";
            }
        }

        private void SelectTradeQuantityPreset(int index, int val, bool pressed = false)
        {
            _listingRowQuantities.Clear();
            _presetPressedFor = pressed && _boundTradeState != null && QuestJournal != null &&
                TryResolveShopNeed(out var need, out _) ? NeedKey(need) : null;
            if (_boundTradeState != null)
            {
                if (val <= 0)
                {
                    _boundTradeState.SelectedSellAll = true;
                }
                else
                {
                    _boundTradeState.SelectedSellAll = false;
                    _boundTradeState.SelectedTradeQuantity = val;
                }
            }
            for (int i = 0; i < _qtyPresetImages.Count; i++)
            {
                _qtyPresetImages[i].color = (i == index)
                    ? new Color(0.22f, 0.66f, 0.88f, 1f)
                    : new Color(0.13f, 0.24f, 0.35f, 0.92f);
            }
            _lastListingsSignature = null;
            if (_tradePanel != null && _tradePanel.activeSelf)
                RebuildListingCards();
        }

        private string BuildListingsSignature()
        {
            if (_boundTradeState == null) return string.Empty;
            var sb = new StringBuilder(256);
            sb.Append(_boundTradeState.BoardNotice).Append('|').Append(_boundTradeState.FurtherPageNotice).Append('|').Append(_boundTradeState.TradesOut).Append('|')
              .Append(_boundTradeState.Listings.Count).Append('|')
              .Append((int)_exchangeListingFilter).Append('|')
              .Append(_exchangeSearchQuery ?? string.Empty).Append('|')
              .Append(_exchangeOnlyInHold ? '1' : '0').Append('|')
              .Append(_exchangeOnlyProfitable ? '1' : '0').Append('|')
              .Append(_exchangeSpreadsFromHereOnly ? '1' : '0').Append('|')
              .Append(_boundTradeState.OpenShopId).Append('|').Append(_lastShopId).Append('|').Append(_lastQuickActionKey).Append('|')
              .Append(string.Join(",", _boundTradeState.Shops.Select(shop => shop.Id + shop.Title + shop.Place))).Append('|')
              .Append(_boundTradeState.BulletinByGood.Count).Append('|')
              .Append(IsSailingPlanBlocked(out _) ? '1' : '0').Append('|')
              .Append(_boundTradeState.SelectedSellAll).Append('|')
              .Append(_boundTradeState.SelectedTradeQuantity).Append('|')
              .Append(_boundTradeState.HoldMassTonnes).Append('/')
              .Append(_boundTradeState.HoldMassLimitTonnes).Append('|')
              .Append(_boundTradeState.HoldVolumeM3.ToString("0.0")).Append('/')
              .Append(_boundTradeState.HoldVolumeLimitM3.ToString("0.0")).Append('|')
              .Append(_boundTradeState.TankTonnes).Append('/')
              .Append(_boundTradeState.TankLimitTonnes).Append('|')
              .Append(_boundTradeState.StoresCrewDays).Append('/')
              .Append(_boundTradeState.StoresLimitCrewDays).Append('|')
              .Append(_boundTradeState.CreditsMinor).Append('|')
              .Append(_boundTradeState.NextAfterListingId ?? 0UL).Append('|')
              .Append(_boundTradeState.ActiveVenue ?? string.Empty).Append('|')
              .Append(_boundTradeState.AboardDockedPortHint ?? string.Empty).Append('|')
              .Append(_activePortHint ?? string.Empty).Append('|')
              .Append(_boundTradeState.CargoLots.Count).Append(':').Append(_boundTradeState.SupplyLots.Count).Append('|')
              .Append(_boundTradeState.BulletinPublishedIcDay);
            foreach (var rq in _listingRowQuantities)
                sb.Append("|RQ:").Append(rq.Key).Append('=').Append(rq.Value);
            for (int cIdx = 0; cIdx < _boundTradeState.CargoLots.Count; cIdx++)
            {
                var lot = _boundTradeState.CargoLots[cIdx];
                if (lot == null) continue;
                sb.Append("|H:").Append(lot.GoodId).Append('=').Append(lot.Quantity)
                  .Append(':').Append(lot.KnowsBidHere).Append(lot.BidHere?.ListingId).Append('/').Append(lot.BidHere?.UnitPriceMinor).Append('/').Append(lot.BidHere?.Quantity);
            }
            foreach (var lot in _boundTradeState.CargoLots.Concat(_boundTradeState.SupplyLots))
                sb.Append("|C:").Append(lot.GoodId).Append('=').Append(lot.UnitCostMinor?.ToString(CultureInfo.InvariantCulture) ?? _boundTradeState.NoCostWords(lot));
            sb.Append(_boundTradeState.IsShipDockedHere ? "|HERE" : "|AWAY").Append('|').Append(_boundTradeState.CharterSharePermille);
            foreach (var lot in _boundTradeState.DeskStock)
                if (lot != null) sb.Append("|D:").Append(lot.GoodId).Append('=').Append(lot.SellableQuantity);
            ResolveExchangeRouteNeeds(out string sigDestCode, out _, out int sigNeedFuel, out int sigNeedStores);
            sb.Append("|RT:").Append(sigDestCode).Append(':').Append(sigNeedFuel).Append(':').Append(sigNeedStores);
            if (TryResolveShopNeed(out var qNeed, out var qAllNeeds))
            {
                sb.Append("|Q:").Append(qNeed.CommoditySlug).Append(':').Append(qNeed.TargetQuantity).Append('-').Append(qNeed.StillNeeded(_boundTradeState))
                  .Append(':').Append(qNeed.WantsBuy ? 'B' : '-').Append(qNeed.WantsSell ? 'S' : '-')
                  .Append(':').Append(qNeed.QuestTitle).Append(':').Append(qAllNeeds.Count);
            }
            else if (QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out var qRefit))
            {
                sb.Append("|R:").Append(qRefit.Ready ? '1' : '0')
                  .Append(':').Append(qRefit.CargoTonnes)
                  .Append(':').Append(qRefit.ProvisionsDays);
            }
            else if (QuestJournal != null)
            {
                var qReady = QuestJournal.GetTrackedActiveQuest();
                if (qReady != null &&
                    QuestJournal.TryGetQuestHoldReadinessSummary(qReady, out string sigHold, out _) &&
                    sigHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal))
                {
                    sb.Append("|REC:").Append(qReady.Key);
                }
                else if (qReady != null && (qReady.CanFinishNow || qReady.ReadyToFinish))
                {
                    sb.Append("|F:").Append(qReady.Key)
                      .Append(':').Append(qReady.CanFinishNow ? '1' : '0')
                      .Append(':').Append(qReady.FinishCmd ?? string.Empty)
                      .Append(':').Append(qReady.NextRoomName ?? string.Empty);
                }
            }
            var qSecReady = QuestJournal?.FindSecondaryReadyTurnInQuest();
            if (qSecReady != null)
            {
                sb.Append("|SEC:").Append(qSecReady.Key).Append(':').Append(qSecReady.FinishCmd ?? string.Empty);
            }
            for (int i = 0; i < _boundTradeState.Listings.Count; i++)
            {
                var r = _boundTradeState.Listings[i];
                sb.Append(';').Append(r.ListingId).Append(':')
                  .Append(r.Quantity).Append(':')
                  .Append(r.UnitPriceMinor).Append(':')
                  .Append(r.IsWantedBid ? 'B' : 'A').Append(':')
                  .Append(r.IsFunded ? '1' : '0').Append(':')
                  .Append(r.Shop).Append(':')
                  .Append(r.UnitPriceText);
            }
            return sb.ToString();
        }

        private void EnsureEmptyAndLoadMoreRows()
        {
            if (_emptyListingsRow == null)
            {
                _emptyListingsRow = CreatePanel(_listingsContentRoot, "EmptyNotice", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.06f, 0.11f, 0.17f, 0.9f));
                var emptyRt = _emptyListingsRow.GetComponent<RectTransform>();
                emptyRt.pivot = new Vector2(0.5f, 1f);
                emptyRt.sizeDelta = new Vector2(0f, 58f);
                var emptyLe = _emptyListingsRow.AddComponent<LayoutElement>();
                emptyLe.minHeight = 58f;
                emptyLe.preferredHeight = 58f;
                emptyLe.flexibleHeight = 0f;
                _emptyListingsText = CreateText(_emptyListingsRow.transform, string.Empty, 14, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.75f, 0.88f, 0.98f));
                _emptyListingsText.supportRichText = true;
                SetRect(_emptyListingsText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-12f, 0f));
                _emptyListingsRow.SetActive(false);
            }
            if (_loadMoreListingsRow == null)
            {
                _loadMoreListingsRow = CreatePanel(_listingsContentRoot, "LoadMoreRow", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.08f, 0.16f, 0.24f, 0.94f));
                var moreRt = _loadMoreListingsRow.GetComponent<RectTransform>();
                moreRt.pivot = new Vector2(0.5f, 1f);
                moreRt.sizeDelta = new Vector2(0f, 42f);
                var moreLe = _loadMoreListingsRow.AddComponent<LayoutElement>();
                moreLe.minHeight = 42f;
                moreLe.preferredHeight = 42f;
                moreLe.flexibleHeight = 0f;
                var moreBtn = CreateButton(_loadMoreListingsRow.transform, "LOAD MORE LISTINGS", new Color(0.16f, 0.42f, 0.58f), () => _loadMoreAction?.Invoke());
                SetRect(moreBtn.GetComponent<RectTransform>(), new Vector2(0.25f, 0f), new Vector2(0.75f, 0f), new Vector2(0f, 4f), new Vector2(0f, 38f));
                _loadMoreListingsText = CreateText(_loadMoreListingsRow.transform, string.Empty, 14, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.75f, 0.88f, 0.98f));
                SetRect(_loadMoreListingsText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 42f), new Vector2(-12f, 0f));
                _loadMoreListingsRow.SetActive(false);
            }
        }

        private static void ApplyButtonNormalColor(Button btn, Color bg)
        {
            if (btn != null && btn.targetGraphic != null) btn.targetGraphic.color = bg;
        }

        /// <summary>The button at the end of the board that asks for its next page. Returns how much height it takes.</summary>
        private float DrawLoadMoreRow(RectTransform contentRt, bool isShown)
        {
            _loadMoreListingsRow.SetActive(isShown);
            if (!isShown)
            {
                _loadMoreAction = null;
                return 0f;
            }
            float height = 42f;
            ulong afterId = _boundTradeState.NextAfterListingId.Value;
            _loadMoreAction = () => OnLoadMoreTradeRequested?.Invoke(afterId);
            _loadMoreListingsRow.transform.SetAsLastSibling();
            // The words of a page that failed stand over its button, where the player pressed.
            string failed = _boundTradeState.FurtherPageNotice;
            _loadMoreListingsText.text = failed == null ? string.Empty : MushProtocol.EscapeUnityRichText(failed);
            if (failed != null) height += 36f;
            var moreLe = _loadMoreListingsRow.GetComponent<LayoutElement>();
            float grows = height - moreLe.preferredHeight;
            moreLe.minHeight = moreLe.preferredHeight = height;
            // A player at the end of the list stays there, so the button does not leave the view.
            if (grows > 0f && contentRt != null && _listingsScrollRect != null && _listingsScrollRect.verticalNormalizedPosition < 0.01f)
                contentRt.anchoredPosition += new Vector2(0f, grows);
            return height + 6f;
        }

        private const float ShopButtonEnd = 150f;

        /// <summary>The button between a shop and the whole port. Spreads are about the whole port, so a shop has none.</summary>
        private void DrawShopButton(TacSimShop shop)
        {
            var back = shop == null ? ShopToReturnTo() : null;
            bool isShown = shop != null || back != null;
            _exchangeShopBtn.gameObject.SetActive(isShown);
            if (isShown) _exchangeShopBtnLbl.text = back != null ? MushProtocol.EscapeUnityRichText(back.Name.ToUpperInvariant()) : "WHOLE PORT";
            _exchangeSearchInput.GetComponent<RectTransform>().offsetMin = new Vector2(isShown ? ShopButtonEnd + 6f : 6f, 2f);
            _exchangeFilterImages[(int)ExchangeListingFilter.Spreads].gameObject.SetActive(shop == null);
        }

        private void BuildOldExchange()
        {
            // ---- TAB 1: EXCHANGE & CHANDLERY ----
            _exchangeTabBody = CreatePanel(_tradePanel.transform, "ExchangeTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var qtyStrip = CreatePanel(_exchangeTabBody.transform, "QuantitySelectorBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -38f), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var qLabel = CreateText(qtyStrip.transform, "LOT QTY:", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 0.88f, 0.96f));
            SetRect(qLabel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(10f, 0f), new Vector2(78f, 0f));

            int[] presets = { 1, 5, 10, 25, -1 };
            string[] presetLabels = { "1", "5", "10", "25", "MAX FIT / ALL" };
            float cursorX = 82f;
            for (int i = 0; i < presets.Length; i++)
            {
                int capturedIdx = i;
                int val = presets[i];
                float w = (i == 4) ? 120f : 44f;
                var qb = CreateButton(qtyStrip.transform, presetLabels[i], new Color(0.14f, 0.26f, 0.38f), () => SelectTradeQuantityPreset(capturedIdx, val, pressed: true));
                SetRect(qb.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(cursorX, 4f), new Vector2(cursorX + w, -4f));
                ConfigureTopStripButtonLabel(qb);
                _qtyPresetImages.Add(qb.GetComponent<Image>());
                cursorX += w + 4f;
            }

            // Side filter pills (`ALL`, `BUY`, `SELL`, `SPREADS`) so players can isolate buyable asks,
            // funded bids, or scan system-wide multi-port Daily Bulletin arbitrage spreads.
            (ExchangeListingFilter filter, string label, float width)[] filterSpecs =
            {
                (ExchangeListingFilter.All, "ALL", 74f),
                (ExchangeListingFilter.BuyAsks, "BUY", 96f),
                (ExchangeListingFilter.SellBids, "SELL", 96f),
                (ExchangeListingFilter.Spreads, "SPREADS", 112f),
            };
            float filterX = 408f;
            for (int i = 0; i < filterSpecs.Length; i++)
            {
                var capturedFilter = filterSpecs[i].filter;
                float fw = filterSpecs[i].width;
                var fb = CreateButton(qtyStrip.transform, filterSpecs[i].label, new Color(0.13f, 0.24f, 0.35f), () => SelectExchangeListingFilter(capturedFilter));
                fb.name = $"ExchangeFilter_{capturedFilter}";
                SetRect(fb.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(filterX, 4f), new Vector2(filterX + fw, -4f));
                ConfigureTopStripButtonLabel(fb);
                _exchangeFilterImages.Add(fb.GetComponent<Image>());
                _exchangeFilterLabels.Add(fb.GetComponentInChildren<Text>());
                filterX += fw + 5f;
            }
            RefreshExchangeFilterVisuals();

            var refreshBtn = CreateButton(qtyStrip.transform, "REFRESH BOARD", new Color(0.15f, 0.42f, 0.48f), () => OnRefreshTradeRequested?.Invoke());
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-152f, 4f), new Vector2(-6f, -4f));
            ConfigureTopStripButtonLabel(refreshBtn);

            // Wave LU: Instant commodity/vendor search + In Hold / Profitable quick filter strip
            var searchStrip = CreatePanel(_exchangeTabBody.transform, "ExchangeSearchBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -70f), new Vector2(0f, -42f), new Color(0.04f, 0.09f, 0.14f, 0.94f));
            _exchangeSearchInput = CreateInputField(searchStrip.transform, "Filter listings by commodity, vendor, or #id...", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 2f), new Vector2(-260f, -2f));
            _exchangeSearchInput.name = "ExchangeSearchInput";
            _exchangeSearchInput.onValueChanged.AddListener(SetExchangeSearchQuery);

            _exchangeShopBtn = CreateButton(searchStrip.transform, "WHOLE PORT", new Color(0.11f, 0.21f, 0.31f), SwitchShopAndPort);
            _exchangeShopBtn.name = "ExchangeShopBtn";
            SetRect(_exchangeShopBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(6f, 2f), new Vector2(ShopButtonEnd, -2f));
            _exchangeShopBtnLbl = _exchangeShopBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeShopBtn);
            _exchangeShopBtn.gameObject.SetActive(false);

            _exchangeSearchClearBtn = CreateButton(searchStrip.transform, "X", new Color(0.32f, 0.18f, 0.20f), () => SetExchangeSearchQuery(string.Empty));
            _exchangeSearchClearBtn.name = "ExchangeSearchClearBtn";
            SetRect(_exchangeSearchClearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-254f, 2f), new Vector2(-226f, -2f));
            ConfigureTopStripButtonLabel(_exchangeSearchClearBtn);
            _exchangeSearchClearBtn.gameObject.SetActive(false);

            _exchangeQuickInHoldBtn = CreateButton(searchStrip.transform, "IN HOLD", new Color(0.11f, 0.21f, 0.31f), () => SetExchangeOnlyInHold(!_exchangeOnlyInHold));
            _exchangeQuickInHoldBtn.name = "ExchangeQuickInHoldBtn";
            SetRect(_exchangeQuickInHoldBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 2f), new Vector2(-120f, -2f));
            ConfigureTopStripButtonLabel(_exchangeQuickInHoldBtn);
            _exchangeQuickInHoldImg = _exchangeQuickInHoldBtn.GetComponent<Image>();

            _exchangeQuickProfitableBtn = CreateButton(searchStrip.transform, "PROFITABLE", new Color(0.11f, 0.21f, 0.31f), () => SetExchangeOnlyProfitable(!_exchangeOnlyProfitable));
            _exchangeQuickProfitableBtn.name = "ExchangeQuickProfitableBtn";
            SetRect(_exchangeQuickProfitableBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 2f), new Vector2(-6f, -2f));
            ConfigureTopStripButtonLabel(_exchangeQuickProfitableBtn);
            _exchangeQuickProfitableImg = _exchangeQuickProfitableBtn.GetComponent<Image>();

            _exchangeSpreadsFromHereBtn = CreateButton(searchStrip.transform, "BUY FROM HERE", new Color(0.11f, 0.21f, 0.31f), () => SetExchangeSpreadsFromHereOnly(!_exchangeSpreadsFromHereOnly));
            _exchangeSpreadsFromHereBtn.name = "ExchangeSpreadsFromHereBtn";
            SetRect(_exchangeSpreadsFromHereBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 2f), new Vector2(-6f, -2f));
            ConfigureTopStripButtonLabel(_exchangeSpreadsFromHereBtn);
            _exchangeSpreadsFromHereImg = _exchangeSpreadsFromHereBtn.GetComponent<Image>();
            _exchangeSpreadsFromHereBtn.gameObject.SetActive(false);
            RefreshExchangeQuickFilterVisuals();

            BuildOldQuest();
            BuildOldHold();
            BuildOldLoad();

            _exchangeHiddenBanner = CreatePanel(_exchangeTabBody.transform, "ExchangeHiddenBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _exchangeHiddenText = CreateText(_exchangeHiddenBanner.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.88f, 0.44f));
            SetRect(_exchangeHiddenText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-176f, 0f));
            var showAllBtn = CreateButton(_exchangeHiddenBanner.transform, "SHOW ALL", new Color(0.64f, 0.46f, 0.12f), () =>
            {
                if (_exchangeHiddenShopId != null) ShowShop(_exchangeHiddenShopId);
                else ShowBoard(ExchangeListingFilter.All);
            });
            _exchangeHiddenBtnLbl = showAllBtn.GetComponentInChildren<Text>();
            SetRect(showAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 3f), new Vector2(-6f, -3f));
            _exchangeHiddenBanner.SetActive(false);

            // Split-Pane Vendor Shop: Left Pane = Vendor Stock Listings (`ListingsViewport`, kept as direct child of ExchangeTabBody)
            var listViewport = CreatePanel(_exchangeTabBody.transform, "ListingsViewport", new Vector2(0f, 0f), new Vector2(0.655f, 1f), new Vector2(0f, 0f), new Vector2(-4f, -78f), new Color(0.02f, 0.05f, 0.09f, 0.85f));
            _listingsViewportRect = listViewport.GetComponent<RectTransform>();
            listViewport.AddComponent<RectMask2D>();
            var listScroll = TacSimScroll.AddTo(listViewport);
            _listingsScrollRect = listScroll;

            var contentGo = new GameObject("ListingsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(listViewport.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;

            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.padding = new RectOffset(8, 22, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = contentGo.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollbarGo = CreatePanel(listViewport.transform, "ListingsScrollbar", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-14f, 4f), new Vector2(-2f, -4f), new Color(0.08f, 0.14f, 0.20f, 0.92f));
            var handleGo = CreatePanel(scrollbarGo.transform, "Handle", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.28f, 0.72f, 0.92f, 0.95f));
            var scrollbar = TacSimScroll.AddBar(listScroll, scrollbarGo, handleGo);
            scrollbar.size = 0.35f;
            _listingsScrollbar = scrollbar;

            listScroll.viewport = listViewport.GetComponent<RectTransform>();
            listScroll.content = contentRt;
            scrollbar.value = 1f;
            listScroll.horizontal = false;
            listScroll.vertical = true;
            listScroll.movementType = ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity = 36f;
            listScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            listScroll.verticalNormalizedPosition = 1f;
            _listingsContentRoot = contentGo.transform;

            BuildOldSpreads();
            BuildOldHoldPane();
        }

        private void ResetOldExchange()
        {
            _exchangeListingFilter = ExchangeListingFilter.All;
            ResetExchangeSearchFilters(rebuild: false);
            RefreshExchangeFilterVisuals();
            _listingRowQuantities.Clear();
        }

        /// <summary>The window is built again, so nothing of the last one counts.</summary>
        private void ForgetOldExchange()
        {
            _qtyPresetImages.Clear();
            _listingRowQuantities.Clear();
            _emptyListingsRow = null;
            _emptyListingsText = null;
            _loadMoreListingsRow = null;
            _loadMoreListingsText = null;
            _foldedShopRows.Clear();
            _loadMoreAction = null;
            _lastListingsSignature = null;
        }

        private void RebuildListingCards()
        {
            if (_listingsContentRoot == null || _boundTradeState == null) return;
            // A filter is for the board where it was set.
            string venue = _boundTradeState.ActiveVenue;
            if (venue.Length > 0 && venue != _filteredVenue)
            {
                bool isOther = _filteredVenue.Length > 0;
                _filteredVenue = venue;
                if (isOther)
                {
                    _lastShopId = null;
                    _boundTradeState.OpenShopId = null;
                    ShowBoard(ExchangeListingFilter.All);
                }
            }
            RefreshTradeTitle();
            string sig = BuildListingsSignature();
            if (sig == _lastListingsSignature)
                return;
            _lastListingsSignature = sig;

            EnsureEmptyAndLoadMoreRows();

            var d = new BoardDraw { Hud = this };
            d.shop = _boundTradeState.OpenShop;
            d.listings = _boundTradeState.RowsOf(d.shop);
            d.folded = (d.shop == null ? _boundTradeState.Listings.Where(row => _boundTradeState.IsFolded(row) && PassesExchangeFilter(row, false)) : Enumerable.Empty<MarketListingRow>())
                .GroupBy(row => row.Shop).ToList();
            _foldedShopRows.ForEach(row => row.SetActive(false));
            DrawShopButton(d.shop);
            d.isWantedNow = RowsOfTheQuest(d.shop?.Id, stillOpen: false);
            DrawOldQuest(d);
            d.bannerCursorTop = d.showBanner ? -110f : -74f;
            DrawOldTopUp(d);
            DrawOldHold(d);
            DrawOldLoad(d);

            int hiddenAsks = 0;
            int hiddenBids = 0;
            if (_exchangeListingFilter != ExchangeListingFilter.Spreads)
            {
                hiddenAsks = d.listings.Count(row => !row.IsWantedBid && !d.IsShown(row));
                hiddenBids = d.listings.Count(row => row.IsWantedBid && !d.IsShown(row));
            }
            var strip = new List<string>(2);
            var questRow = d.shop != null ? QuestRow(d.shop.Id) : null;
            _exchangeHiddenShopId = questRow != null && questRow.Shop != d.shop.Id ? questRow.Shop : null;
            if (_exchangeHiddenShopId != null) strip.Add(TacSimShops.QuestLine(questRow, _boundTradeState.ShopNamed(_exchangeHiddenShopId)));
            if (hiddenAsks + hiddenBids > 0) strip.Add(HiddenByFilterText(hiddenAsks, hiddenBids));
            _exchangeHiddenBanner.SetActive(strip.Count > 0);
            if (strip.Count > 0)
            {
                _exchangeHiddenText.text = MushProtocol.EscapeUnityRichText(string.Join(" ", strip));
                _exchangeHiddenBtnLbl.text = _exchangeHiddenShopId != null ? "OPEN SHOP" : "SHOW ALL";
                var hiddenRt = _exchangeHiddenBanner.GetComponent<RectTransform>();
                hiddenRt.offsetMax = new Vector2(0f, d.bannerCursorTop);
                hiddenRt.offsetMin = new Vector2(0f, d.bannerCursorTop - 32f);
                d.bannerCursorTop -= 36f;
            }

            if (_listingsViewportRect != null)
            {
                _listingsViewportRect.offsetMax = new Vector2(-4f, d.bannerCursorTop - 4f);
            }
            if (_vendorHoldPaneRect != null)
            {
                _vendorHoldPaneRect.offsetMax = new Vector2(0f, d.bannerCursorTop - 4f);
            }
            RebuildVendorHoldPane();

            HighlightedQuestListingCount = 0;
            FirstExchangeListingIdSnapshot = 0;
            FirstExchangeListingTextSnapshot = string.Empty;
            VisibleExchangeListingCardCount = 0;
            VisibleBulletinSpreadCardCount = 0;
            FirstBulletinSpreadSummarySnapshot = string.Empty;

            d.totalListingCount = d.listings.Count;
            int askListingCount = 0;
            int bidListingCount = 0;
            for (int i = 0; i < d.totalListingCount; i++)
            {
                if (d.listings[i].IsWantedBid) bidListingCount++;
                else askListingCount++;
            }
            d.allBulletinSpreads = _boundTradeState.ComputeBulletinSpreadMatrix(
                searchQuery: null,
                onlyFromCurrentPort: false,
                sortByNetPerDay: _exchangeSpreadSortByNetPerDay);
            UpdateExchangeFilterCounts(d.totalListingCount, askListingCount, bidListingCount, d.allBulletinSpreads.Count);

            d.contentRt = _listingsContentRoot.GetComponent<RectTransform>();
            DrawOldSpreads(d);
            if (d.IsDone) return;
            DrawOldSale(d);
        }
    }
}
