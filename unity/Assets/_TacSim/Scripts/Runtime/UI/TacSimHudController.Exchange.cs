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
    /// <summary>
    /// The old Exchange, until each of its views has a new one: its list, and what its parts share. A view that is built takes one file with its
    /// part of the old one away, and this file goes with the last of them.
    /// </summary>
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

            public bool IsShown(MarketListingRow row) => Hud.IsOfOldView(row) && Hud.PassesOldSearch(row);
        }

        // The parts of the old Exchange, each in the file of the view that takes its place. A part whose file is gone draws nothing.
        partial void BuildOldQuest();
        partial void BuildOldHold();
        partial void BuildOldLoad();
        partial void BuildOldSpreads();
        partial void BuildOldHoldPane();
        partial void ForgetOldSale();
        partial void ForgetOldHold();
        partial void ForgetOldSpreads();
        partial void HideOldCards();
        /// <summary>What a part adds to the inputs of the list (<see cref="BuildListingsSignature"/>).</summary>
        partial void SignOldSpreads(StringBuilder sign);
        partial void DrawOldQuest(BoardDraw d);
        partial void DrawOldTopUp(BoardDraw d);
        partial void DrawOldHold(BoardDraw d);
        partial void DrawOldHoldPane(float top);
        partial void DrawOldLoad(BoardDraw d);
        partial void DrawOldSpreads(BoardDraw d);
        partial void DrawOldSale(BoardDraw d);

        /// <summary>What all of it stands in.</summary>
        private Transform _oldBoard;
        private Transform _listingsContentRoot;
        private ScrollRect _listingsScrollRect;
        private Scrollbar _listingsScrollbar;
        public enum ExchangeListingFilter
        {
            All = 0,
            BuyAsks = 1,
            SellBids = 2,
            Spreads = 3
        }

        /// <summary>The view that a filter of the old Exchange was.</summary>
        private static TacSimTradeView ViewOf(ExchangeListingFilter filter) =>
            filter == ExchangeListingFilter.SellBids ? TacSimTradeView.Wanted : filter == ExchangeListingFilter.Spreads ? TacSimTradeView.Spreads : TacSimTradeView.ForSale;

        public ScrollRect ListingsScrollRectForTests => _listingsScrollRect;
        public Scrollbar ListingsScrollbarForTests => _listingsScrollbar;
        private GameObject _emptyListingsRow;
        private Text _emptyListingsText;
        private GameObject _loadMoreListingsRow;
        private Text _loadMoreListingsText;
        /// <summary>One for each shop whose bids the whole port does not list.</summary>
        private readonly List<GameObject> _foldedShopRows = new List<GameObject>();
        private RectTransform _listingsViewportRect;
        private GameObject _exchangeHiddenBanner;
        private Text _exchangeHiddenText;
        private Text _exchangeHiddenBtnLbl;
        /// <summary>The shop that the strip leads to, or null while the strip is about a filter.</summary>
        private string _exchangeHiddenShopId;
        private Action _loadMoreAction;
        private string _lastListingsSignature;

        public void SelectExchangeListingFilter(ExchangeListingFilter filter) => Exchange?.Pick(ViewOf(filter));

        /// <summary>The old board as a view of the new window. It shows of the list what the pill says, and beside it the hold as before.</summary>
        private sealed class OldExchange : ITacSimTradeView, ITacSimTradeCall
        {
            private readonly TacSimHudController _hud;
            private (TacSimTradeView View, string Shop, string Search)? _drawn;

            internal OldExchange(TacSimHudController hud) => _hud = hud;

            internal bool IsShown { get; private set; }

            public void SetShown(bool on)
            {
                IsShown = on;
                TacSimKitWords.Switch(_hud._oldBoard, on || _stands);
                _drawn = null;
            }

            /// <summary>It is drawn beside For sale and Wanted, which have a view of their own.</summary>
            private bool _stands;

            /// <summary>
            /// Until the callout is built, the old banners and the old hold still stand over For sale and Wanted: the tests of the parts that are
            /// not built yet read them there. Whoever sets <see cref="TacSimExchange.Call"/> ends it.
            /// </summary>
            float ITacSimTradeCall.Draw(TacSimTradeView view, float width)
            {
                _stands = view == TacSimTradeView.ForSale || view == TacSimTradeView.Wanted;
                if (!_stands)
                {
                    if (!IsShown) TacSimKitWords.Switch(_hud._oldBoard, false);
                    return 0f;
                }
                TacSimKitWords.Switch(_hud._oldBoard, true);
                _hud.RebuildListingCards();
                return 0f;
            }

            string ITacSimTradeCall.Words => string.Empty;
            internal bool IsDrawn => IsShown || _stands;

            public void Draw(TacSimTradeView view, Vector2 size)
            {
                _hud.RebuildListingCards();
                var now = (view, _hud.Trade.OpenShopId, _hud.Exchange.Search);
                if (_drawn == now) return;
                _drawn = now;
                _hud._listingsScrollRect.verticalNormalizedPosition = 1f;
            }

            /// <summary>It has no desk of the kit that could hold its presses.</summary>
            public void Moved()
            {
            }

            public void Reset()
            {
                _hud.ForgetOldBoard();
                _hud.ForgetOldSpreads();
            }

            public string Words => string.Join("\n", _hud._oldBoard.GetComponentsInChildren<Text>().Where(text => text.text.Length > 0).Select(text => TacSimButtonWords.Plain(text.text)));
        }

        private OldExchange _oldExchange;

        private void PutOldExchange()
        {
            BuildOldExchange();
            _oldExchange = new OldExchange(this);
            _oldExchange.SetShown(false);
            Exchange.Put(_oldExchange, TacSimTradeView.ForSale, TacSimTradeView.Wanted, TacSimTradeView.InHold, TacSimTradeView.Spreads);
            Exchange.Call = _oldExchange;
        }

        /// <summary>The amounts in its rows go, and it is drawn whole the next time.</summary>
        private void ForgetOldBoard()
        {
            _listingRowQuantities.Clear();
            _lastListingsSignature = null;
        }

        /// <summary>Something changed that only the old board has.</summary>
        private void DrawOldBoardAgain()
        {
            _lastListingsSignature = null;
            Exchange.Draw();
        }

        /// <summary>Whether a row of the board belongs to the open view. In the hold both sides of what is aboard do.</summary>
        private bool IsOfOldView(MarketListingRow row) => Exchange.View switch
        {
            TacSimTradeView.ForSale => !row.IsWantedBid,
            TacSimTradeView.Wanted => row.IsWantedBid,
            _ => Math.Max(_boundTradeState.GetHoldCommodityQuantity(row.GoodCode), _boundTradeState.GetHoldCommodityQuantity(row.ItemName)) > 0,
        };

        private bool PassesOldSearch(MarketListingRow row)
        {
            string search = Exchange.Search;
            bool Has(string words) => !string.IsNullOrEmpty(words) && words.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
            return search.Length == 0 || Has(row.ItemName) || Has(row.GoodCode) || Has(row.VendorName) || Has(row.Venue) || Has("#" + row.ListingId);
        }

        /// <summary>How many rows of the view the search hides, in words.</summary>
        private string HiddenBySearchText(int hidden)
        {
            string rows = Exchange.View == TacSimTradeView.Wanted ? hidden == 1 ? "bid" : "bids" : Exchange.View == TacSimTradeView.ForSale ? hidden == 1 ? "offer" : "offers" : hidden == 1 ? "row" : "rows";
            return $"Showing only what matches \"{Exchange.Search}\". {hidden} {rows} {(hidden == 1 ? "is" : "are")} hidden.";
        }

        private string BuildListingsSignature()
        {
            if (_boundTradeState == null) return string.Empty;
            var sb = new StringBuilder(256);
            sb.Append(_boundTradeState.BoardNotice).Append('|').Append(_boundTradeState.FurtherPageNotice).Append('|').Append(_boundTradeState.TradesOut).Append('|')
              .Append(_boundTradeState.Listings.Count).Append('|')
              .Append((int)Exchange.View).Append('|')
              .Append(Exchange.Search).Append('|')
              .Append(_boundTradeState.OpenShopId).Append('|').Append(_lastQuickActionKey).Append('|')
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
            SignOldSpreads(sb);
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

        private void BuildOldExchange()
        {
            _oldBoard = CreatePanel(Exchange.Into, "OldExchange", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear).transform;

            BuildOldQuest();
            BuildOldHold();
            BuildOldLoad();

            _exchangeHiddenBanner = CreatePanel(_oldBoard, "ExchangeHiddenBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _exchangeHiddenText = CreateText(_exchangeHiddenBanner.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.88f, 0.44f));
            SetRect(_exchangeHiddenText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-176f, 0f));
            var showAllBtn = CreateButton(_exchangeHiddenBanner.transform, "SHOW ALL", new Color(0.64f, 0.46f, 0.12f), () =>
            {
                if (_exchangeHiddenShopId != null) ShowShop(_exchangeHiddenShopId);
                else Exchange.Find(string.Empty);
            });
            _exchangeHiddenBtnLbl = showAllBtn.GetComponentInChildren<Text>();
            SetRect(showAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 3f), new Vector2(-6f, -3f));
            _exchangeHiddenBanner.SetActive(false);

            // Split-Pane Vendor Shop: Left Pane = Vendor Stock Listings (`ListingsViewport`, kept as direct child of OldExchange)
            var listViewport = CreatePanel(_oldBoard, "ListingsViewport", new Vector2(0f, 0f), new Vector2(0.655f, 1f), new Vector2(0f, 0f), new Vector2(-4f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.85f));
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

        /// <summary>The window is built again, so nothing of the last one counts.</summary>
        private void ForgetOldExchange()
        {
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
            if (_listingsContentRoot == null || _boundTradeState == null || _oldExchange == null || !_oldExchange.IsDrawn) return;
            string sig = BuildListingsSignature();
            if (sig == _lastListingsSignature)
                return;
            _lastListingsSignature = sig;

            EnsureEmptyAndLoadMoreRows();

            var d = new BoardDraw { Hud = this };
            d.shop = _boundTradeState.OpenShop;
            d.listings = _boundTradeState.RowsOf(d.shop);
            d.folded = (d.shop == null ? _boundTradeState.Listings.Where(row => _boundTradeState.IsFolded(row) && d.IsShown(row)) : Enumerable.Empty<MarketListingRow>())
                .GroupBy(row => row.Shop).ToList();
            _foldedShopRows.ForEach(row => row.SetActive(false));
            d.isWantedNow = RowsOfTheQuest(d.shop?.Id, stillOpen: false);
            DrawOldQuest(d);
            d.bannerCursorTop = d.showBanner ? -36f : 0f;
            DrawOldTopUp(d);
            DrawOldHold(d);
            DrawOldLoad(d);

            int hidden = Exchange.View == TacSimTradeView.Spreads ? 0 : d.listings.Count(row => IsOfOldView(row) && !PassesOldSearch(row));
            var strip = new List<string>(2);
            var questRow = d.shop != null ? QuestRow(d.shop.Id) : null;
            _exchangeHiddenShopId = questRow != null && questRow.Shop != d.shop.Id ? questRow.Shop : null;
            if (_exchangeHiddenShopId != null) strip.Add(TacSimShops.QuestLine(questRow, _boundTradeState.ShopNamed(_exchangeHiddenShopId)));
            if (hidden > 0) strip.Add(HiddenBySearchText(hidden));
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
            DrawOldHoldPane(d.bannerCursorTop - 4f);

            d.totalListingCount = d.listings.Count;
            d.contentRt = _listingsContentRoot.GetComponent<RectTransform>();
            DrawOldSpreads(d);
            if (d.IsDone) return;
            DrawOldSale(d);
        }
    }
}
