using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old Exchange: the runs of the bulletin.</summary>
    public sealed partial class TacSimHudController
    {
        private sealed class PooledSpreadCard
        {
            public GameObject Root;
            public Image Background;
            public Image IconImage;
            public Text TitleText;
            public Text SubText;
            public Button PrimaryButton;
            public Image PrimaryButtonBg;
            public Text PrimaryButtonLabel;
            public Action OnPrimaryClick;
            public Button SellPlotButton;
            public Image SellPlotButtonBg;
            public Text SellPlotButtonLabel;
            public Action OnSellPlotClick;
            // Wave NY: 2-click armed Load Plan into Sailing Plan (`+ship/order buy/depart/sell`)
            public Button LoadPlanButton;
            public Image LoadPlanButtonBg;
            public Text LoadPlanButtonLabel;
            public Action OnLoadPlanClick;
        }

        private bool _exchangeSpreadSortByNetPerDay;
        public bool ExchangeSpreadSortByNetPerDay => _exchangeSpreadSortByNetPerDay;
        public void SetExchangeSpreadSortByNetPerDayForTests(bool sortByNetPerDay)
        {
            _exchangeSpreadSortByNetPerDay = sortByNetPerDay;
            RebuildListingCards();
        }
        public bool TriggerBulletinSpreadLoadPlanForTests(int index)
        {
            if (index < 0 || index >= _spreadCardPool.Count) return false;
            var slot = _spreadCardPool[index];
            if (slot == null || slot.Root == null || !slot.Root.activeSelf || slot.LoadPlanButton == null || !slot.LoadPlanButton.gameObject.activeSelf || !slot.LoadPlanButton.interactable)
                return false;
            slot.LoadPlanButton.onClick.Invoke();
            return true;
        }

        private readonly List<PooledSpreadCard> _spreadCardPool = new List<PooledSpreadCard>();
        public int VisibleBulletinSpreadCardCount { get; private set; }
        public string FirstBulletinSpreadSummarySnapshot { get; private set; } = string.Empty;
        public bool IsBulletinRoundTripVisible => _bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf;
        public bool IsBulletinRoundTripInteractable => _bulletinRoundTripBtn != null && _bulletinRoundTripBtn.gameObject.activeSelf && _bulletinRoundTripBtn.interactable;
        public string BulletinRoundTripSummarySnapshot { get; private set; } = string.Empty;
        public string BulletinRoundTripButtonLabelSnapshot => _bulletinRoundTripBtnLbl != null ? _bulletinRoundTripBtnLbl.text : string.Empty;
        public bool TriggerQueueBulletinRoundTripForTests() => TriggerQueueBulletinRoundTrip();
        private GameObject _bulletinRoundTripBanner;
        private Text _bulletinRoundTripText;
        private Button _bulletinRoundTripBtn;
        private Image _bulletinRoundTripBtnBg;
        private Text _bulletinRoundTripBtnLbl;
        private bool _hasBulletinRoundTrip;
        private TacSimTradeAndShipState.BulletinRoundTripLoop _boundBulletinRoundTrip;

        public void SetExchangeSpreadsFromHereOnly(bool enabled)
        {
            _exchangeSpreadsFromHereOnly = enabled;
            RefreshExchangeQuickFilterVisuals();
            _lastListingsSignature = null;
            if (_boundTradeState != null)
                RebuildListingCards();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        public bool TriggerBulletinSpreadActionForTests(int index, bool sellPort)
        {
            if (index < 0 || index >= _spreadCardPool.Count) return false;
            var slot = _spreadCardPool[index];
            if (slot == null || slot.Root == null || !slot.Root.activeSelf) return false;
            var btn = sellPort ? slot.SellPlotButton : slot.PrimaryButton;
            if (btn == null || !btn.gameObject.activeSelf || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private PooledSpreadCard GetOrCreatePooledSpreadCard(int index)
        {
            while (_spreadCardPool.Count <= index)
            {
                var card = CreatePanel(_listingsContentRoot, $"PooledSpreadCard_{_spreadCardPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.14f, 0.19f, 0.95f));
                var cardRt = card.GetComponent<RectTransform>();
                cardRt.pivot = new Vector2(0.5f, 1f);
                cardRt.sizeDelta = new Vector2(0f, 62f);
                var cardLe = card.AddComponent<LayoutElement>();
                cardLe.minHeight = 62f;
                cardLe.preferredHeight = 62f;
                cardLe.flexibleHeight = 0f;

                var slot = new PooledSpreadCard
                {
                    Root = card,
                    Background = card.GetComponent<Image>()
                };

                var iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconObj.transform.SetParent(card.transform, false);
                SetRect(iconObj.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, -18f), new Vector2(46f, 18f));
                slot.IconImage = iconObj.GetComponent<Image>();

                slot.TitleText = CreateText(card.transform, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.92f, 0.97f, 1f));
                slot.TitleText.supportRichText = true;
                SetRect(slot.TitleText.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 1f), new Vector2(54f, 2f), new Vector2(-334f, -2f));

                slot.SubText = CreateText(card.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.70f, 0.86f, 0.94f));
                slot.SubText.supportRichText = true;
                SetRect(slot.SubText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.5f), new Vector2(54f, 4f), new Vector2(-334f, -1f));

                slot.LoadPlanButton = CreateButton(card.transform, "LOAD PLAN", new Color(0.18f, 0.48f, 0.42f), () => slot.OnLoadPlanClick?.Invoke());
                SetRect(slot.LoadPlanButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-328f, 10f), new Vector2(-230f, -10f));
                ConfigureTopStripButtonLabel(slot.LoadPlanButton);
                slot.LoadPlanButtonBg = slot.LoadPlanButton.GetComponent<Image>();
                slot.LoadPlanButtonLabel = slot.LoadPlanButton.GetComponentInChildren<Text>();
                slot.LoadPlanButton.gameObject.SetActive(false);

                slot.PrimaryButton = CreateButton(card.transform, "PLOT BUY", new Color(0.14f, 0.50f, 0.36f), () => slot.OnPrimaryClick?.Invoke());
                SetRect(slot.PrimaryButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-224f, 10f), new Vector2(-118f, -10f));
                ConfigureTopStripButtonLabel(slot.PrimaryButton);
                slot.PrimaryButtonBg = slot.PrimaryButton.GetComponent<Image>();
                slot.PrimaryButtonLabel = slot.PrimaryButton.GetComponentInChildren<Text>();

                slot.SellPlotButton = CreateButton(card.transform, "PLOT SELL", new Color(0.18f, 0.44f, 0.62f), () => slot.OnSellPlotClick?.Invoke());
                SetRect(slot.SellPlotButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 10f), new Vector2(-8f, -10f));
                ConfigureTopStripButtonLabel(slot.SellPlotButton);
                slot.SellPlotButtonBg = slot.SellPlotButton.GetComponent<Image>();
                slot.SellPlotButtonLabel = slot.SellPlotButton.GetComponentInChildren<Text>();

                card.SetActive(false);
                _spreadCardPool.Add(slot);
            }
            return _spreadCardPool[index];
        }

        public bool TriggerQueueBulletinRoundTrip()
        {
            if (!_hasBulletinRoundTrip || !IsBulletinRoundTripVisible || !IsBulletinRoundTripInteractable)
                return false;
            if (IsSailingPlanBlocked(out _))
                return false;

            var lp = _boundBulletinRoundTrip;
            if (!lp.StartsAtCurrentPort)
                return false;

            var commands = RoundTripCommands();
            if (!HasRoomForRun(commands.Count)) return false;
            return DraftRun($"{lp.PortAName} → {lp.PortBName} → {lp.PortAName}", commands);
        }

        /// <summary>Both legs, or nothing when one of them cannot be ordered.</summary>
        private List<string> RoundTripCommands()
        {
            var lp = _boundBulletinRoundTrip;
            var outCmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                lp.OutGoodSlug,
                lp.OutQty,
                lp.OutBuyAskMinor,
                lp.PortBId,
                lp.OutSellBidMinor,
                includeConsumableFill: false,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(SailingPlan, lp.PortAId, lp.PortAId));
            var backCmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                lp.BackGoodSlug,
                lp.BackQty,
                lp.BackBuyAskMinor,
                lp.PortAId,
                lp.BackSellBidMinor,
                includeConsumableFill: false);
            if (outCmds.Count == 0 || backCmds.Count == 0) return new List<string>();
            outCmds.AddRange(backCmds);
            return outCmds;
        }

        partial void BuildOldSpreads()
        {
            // Wave MP: Best Two-Leg Round-Trip Trade Loop banner (shown at top of Spreads view)
            _bulletinRoundTripBanner = CreatePanel(_listingsContentRoot, "BulletinRoundTripLoopBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 46f), new Color(0.06f, 0.20f, 0.18f, 0.96f));
            var rtLe = _bulletinRoundTripBanner.AddComponent<LayoutElement>();
            rtLe.minHeight = 46f;
            rtLe.preferredHeight = 46f;
            CreatePanel(_bulletinRoundTripBanner.transform, "RoundTripAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.98f, 0.80f, 0.24f, 1f));
            _bulletinRoundTripText = CreateText(_bulletinRoundTripBanner.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.98f, 0.92f));
            _bulletinRoundTripText.supportRichText = true;
            _bulletinRoundTripText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(_bulletinRoundTripText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
            _bulletinRoundTripBtn = CreateButton(_bulletinRoundTripBanner.transform, "QUEUE ROUND-TRIP", new Color(0.56f, 0.42f, 0.10f), () => TriggerQueueBulletinRoundTrip());
            _bulletinRoundTripBtnBg = _bulletinRoundTripBtn.GetComponent<Image>();
            _bulletinRoundTripBtnLbl = _bulletinRoundTripBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_bulletinRoundTripBtn);
            SetRect(_bulletinRoundTripBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 6f), new Vector2(-6f, -6f));
            _bulletinRoundTripBanner.SetActive(false);
        }

        partial void DrawOldSpreads(BoardDraw d)
        {
            if (_exchangeListingFilter == ExchangeListingFilter.Spreads)
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                _loadMoreListingsRow.SetActive(false);

                var visibleSpreads = (!string.IsNullOrEmpty(_exchangeSearchQuery) || _exchangeSpreadsFromHereOnly)
                    ? _boundTradeState.ComputeBulletinSpreadMatrix(_exchangeSearchQuery, _exchangeSpreadsFromHereOnly, _exchangeSpreadSortByNetPerDay)
                    : d.allBulletinSpreads;
                VisibleBulletinSpreadCardCount = visibleSpreads.Count;

                if (visibleSpreads.Count == 0)
                {
                    if (_bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf)
                _bulletinRoundTripBanner.SetActive(false);
            for (int i = 0; i < _spreadCardPool.Count; i++)
                        _spreadCardPool[i].Root.SetActive(false);
                    _emptyListingsText.text = d.allBulletinSpreads.Count > 0
                        ? $"No bulletin spreads match the current search/filter ({d.allBulletinSpreads.Count} system-wide corridors available)."
                        : "No profitable multi-port bulletin spreads cached yet — click <b>REFRESH BOARD</b> to pull the Daily Port Bulletin.";
                    _emptyListingsRow.SetActive(true);
                    if (d.contentRt != null)
                    {
                        d.contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f);
                        LayoutRebuilder.ForceRebuildLayoutImmediate(d.contentRt);
                    }
                    d.IsDone = true;
                    return;
                }

                _emptyListingsRow.SetActive(false);
                bool planBlocked = IsSailingPlanBlocked(out string planBlockedLabel);

                // Wave MP: Two-Leg Round-Trip Trade Loop Finder (A -> B -> A)
                _hasBulletinRoundTrip = false;
                _boundBulletinRoundTrip = default;
                BulletinRoundTripSummarySnapshot = string.Empty;
                // Which ports the others clear for, only the check of the whole plan says.
                var rtLoops = _boundTradeState.ComputeBestRoundTripBulletinLoops(_exchangeSpreadsFromHereOnly)
                    .FindAll(loop => !loop.StartsAtCurrentPort || _boundTradeState.Passages.CanClearFor(loop.PortBId));
                bool showRtBanner = rtLoops.Count > 0;
                if (showRtBanner && _bulletinRoundTripBanner != null)
                {
                    var lp = rtLoops[0];
                    _hasBulletinRoundTrip = true;
                    _boundBulletinRoundTrip = lp;
                    long outCr = (long)Math.Round(lp.OutProfitMinor / 100.0);
                    long backCr = (long)Math.Round(lp.BackProfitMinor / 100.0);
                    long totalCr = (long)Math.Round(lp.CombinedProfitMinor / 100.0);
                    BulletinRoundTripSummarySnapshot =
                        $"ROUND-TRIP LOOP: {lp.PortAName} -> {lp.PortBName} -> {lp.PortAName} | Out {lp.OutQty}t {lp.OutGoodLabel} (+{outCr}cr) · Back {lp.BackQty}t {lp.BackGoodLabel} (+{backCr}cr) · Total +{totalCr}cr, before fuel";
                    if (_bulletinRoundTripText != null)
                    {
                        _bulletinRoundTripText.text =
                            $"<color=#FFDD55><b>[ROUND-TRIP LOOP]</b></color> <b>{MushProtocol.EscapeUnityRichText(lp.PortAName)} → {MushProtocol.EscapeUnityRichText(lp.PortBName)} → {MushProtocol.EscapeUnityRichText(lp.PortAName)}</b> · Out {lp.OutQty}t {MushProtocol.EscapeUnityRichText(lp.OutGoodLabel)} (+{outCr}cr) · Back {lp.BackQty}t {MushProtocol.EscapeUnityRichText(lp.BackGoodLabel)} (+{backCr}cr) · <color=#66FFAA><b>Total +{totalCr}cr</b></color>, before fuel";
                    }
                    if (_bulletinRoundTripBtn != null)
                    {
                        bool canQueueHere = !planBlocked && lp.StartsAtCurrentPort;
                        _bulletinRoundTripBtn.interactable = canQueueHere;
                        if (_bulletinRoundTripBtnLbl != null)
                        {
                            _bulletinRoundTripBtnLbl.text = planBlocked
                                ? planBlockedLabel
                                : (!lp.StartsAtCurrentPort
                                    ? $"STARTS AT {lp.PortAName.ToUpperInvariant()}"
                                    : $"QUEUE ROUND-TRIP (+{totalCr}cr, before fuel)");
                        }
                        if (_bulletinRoundTripBtnBg != null)
                        {
                            _bulletinRoundTripBtnBg.color = !canQueueHere
                                ? new Color(0.24f, 0.24f, 0.28f)
                                : new Color(0.56f, 0.42f, 0.10f);
                        }
                    }
                    _bulletinRoundTripBanner.SetActive(true);
                }
                else if (_bulletinRoundTripBanner != null)
                {
                    _bulletinRoundTripBanner.SetActive(false);
                }

                for (int i = 0; i < visibleSpreads.Count; i++)
                {
                    var sp = visibleSpreads[i];
                    var slot = GetOrCreatePooledSpreadCard(i);
                    slot.Root.name = $"Spread_{sp.GoodSlug}_{sp.BuyPortId}_{sp.SellPortId}";
                    slot.Background.color = sp.IsBuyAtCurrentPort
                        ? new Color(0.06f, 0.22f, 0.17f, 0.96f)
                        : new Color(0.05f, 0.13f, 0.20f, 0.95f);
                    if (slot.IconImage != null)
                    {
                        var icon = TacSimUiTheme.GetCommodityIcon(sp.GoodSlug, out var tint);
                        slot.IconImage.sprite = icon;
                        slot.IconImage.color = tint;
                    }
                    string hereBadge = sp.IsBuyAtCurrentPort ? "<color=#55EE99><b>[BUY HERE]</b></color> " : string.Empty;
                    string titleLine = $"{hereBadge}<b>{MushProtocol.EscapeUnityRichText(sp.GoodLabel.ToUpperInvariant())}</b>  <color=#66EEAA>+{sp.UnitSpreadMinor / 100.0:0}cr/t (+{sp.RoiPercent:0}%)</color>";
                    string holdPart = sp.HoldLoadQty > 0
                        ? $"  |  <color=#FFEE88>Hold {sp.HoldLoadQty}t → Est. +{sp.EstLoadProfitMinor / 100.0:0}cr, before fuel</color>"
                        : $"  |  <color=#99B8CC>Book {sp.BookDepthQty}t</color>";
                    string netPart = sp.RouteDays > 0.0
                        ? $"  |  ~{sp.RouteDays:0.0}d (-{sp.EstTripCostMinor / 100.0:0}cr fuel/stores with a full hold) → Net {(sp.EstNetLoadProfitMinor >= 0 ? "+" : string.Empty)}{sp.EstNetLoadProfitMinor / 100.0:0}cr ({(sp.NetProfitPerDayMinor >= 0 ? "+" : string.Empty)}{sp.NetProfitPerDayMinor / 100.0:0}cr/d)"
                        : string.Empty;
                    string refinePart = !string.IsNullOrEmpty(sp.RefinedProductLabel) && sp.RefinedExtraPerInputMinor > 0L
                        ? $"  |  Refine → {MushProtocol.EscapeUnityRichText(sp.RefinedProductLabel)} (+{sp.RefinedExtraPerInputMinor / 100.0:0}cr/t {TacSimTradeAndShipState.BeforeWorksFee})"
                        : string.Empty;
                    string subLine = $"Buy {MushProtocol.EscapeUnityRichText(sp.BuyPortName)} @ {sp.BuyAskMinor / 100.0:0}cr → Sell {MushProtocol.EscapeUnityRichText(sp.SellPortName)} @ {sp.SellBidMinor / 100.0:0}cr{holdPart}{netPart}{refinePart}";
                    slot.TitleText.text = titleLine;
                    slot.SubText.text = subLine;
                    if (i == 0)
                        FirstBulletinSpreadSummarySnapshot = $"{sp.GoodLabel} | Buy {sp.BuyPortName} @ {sp.BuyAskMinor / 100}cr -> Sell {sp.SellPortName} @ {sp.SellBidMinor / 100}cr | +{sp.UnitSpreadMinor / 100}cr/t (+{sp.RoiPercent:0}%) | Hold {sp.HoldLoadQty}t -> +{sp.EstLoadProfitMinor / 100}cr{(sp.NetProfitPerDayMinor.HasValue ? $" | Net {(sp.NetProfitPerDayMinor >= 0 ? "+" : string.Empty)}{sp.NetProfitPerDayMinor / 100}cr/d" : string.Empty)}";

                    var capturedSp = sp;
                    bool showLoadPlan = sp.IsBuyAtCurrentPort && sp.HoldLoadQty > 0 && _boundTradeState.Passages.CanClearFor(sp.SellPortId);
                    if (slot.LoadPlanButton != null)
                    {
                        slot.LoadPlanButton.gameObject.SetActive(showLoadPlan);
                        if (showLoadPlan)
                        {
                            // The filed plan can change while the row stays as it is, so each press works the run out again.
                            Func<List<string>> run = () => TacSimEconomyParsers.BuildArbitrageLoopCommands(
                                capturedSp.GoodSlug,
                                capturedSp.HoldLoadQty,
                                capturedSp.BuyAskMinor,
                                capturedSp.SellPortId,
                                capturedSp.SellBidMinor,
                                includeConsumableFill: false,
                                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(SailingPlan, capturedSp.BuyPortId, capturedSp.BuyPortId));
                            slot.LoadPlanButton.interactable = !planBlocked;
                            if (slot.LoadPlanButtonLabel != null) slot.LoadPlanButtonLabel.text = planBlocked ? planBlockedLabel : "LOAD PLAN";
                            ApplyButtonNormalColor(slot.LoadPlanButton, planBlocked ? new Color(0.24f, 0.24f, 0.28f) : new Color(0.18f, 0.48f, 0.42f));
                            slot.OnLoadPlanClick = planBlocked ? null : (Action)(() =>
                            {
                                DraftRun($"{capturedSp.GoodLabel} → {capturedSp.SellPortName}", run());
                            });
                        }
                        else
                        {
                            slot.OnLoadPlanClick = null;
                        }
                    }
                    if (sp.IsBuyAtCurrentPort)
                    {
                        slot.PrimaryButtonLabel.text = "FILTER BUY";
                        ApplyButtonNormalColor(slot.PrimaryButton, new Color(0.14f, 0.54f, 0.36f));
                        slot.PrimaryButton.interactable = true;
                        slot.OnPrimaryClick = () =>
                        {
                            _exchangeOnlyInHold = false;
                            _exchangeOnlyProfitable = false;
                            _exchangeSearchQuery = capturedSp.GoodLabel;
                            if (_exchangeSearchInput != null)
                                _exchangeSearchInput.SetTextWithoutNotify(capturedSp.GoodLabel);
                            if (_exchangeSearchClearBtn != null)
                                _exchangeSearchClearBtn.gameObject.SetActive(true);
                            SelectExchangeListingFilter(ExchangeListingFilter.BuyAsks);
                        };
                    }
                    else
                    {
                        slot.PrimaryButtonLabel.text = $"PLOT {sp.BuyPortId.ToUpperInvariant()}";
                        ApplyButtonNormalColor(slot.PrimaryButton, planBlocked ? new Color(0.24f, 0.24f, 0.28f) : new Color(0.14f, 0.44f, 0.56f));
                        slot.PrimaryButton.interactable = !planBlocked;
                        slot.OnPrimaryClick = planBlocked ? null : (Action)(() => PlotCorridorPortFromExchange(capturedSp.BuyPortId));
                    }

                    slot.SellPlotButtonLabel.text = $"SELL {sp.SellPortId.ToUpperInvariant()}";
                    ApplyButtonNormalColor(slot.SellPlotButton, planBlocked ? new Color(0.24f, 0.24f, 0.28f) : new Color(0.56f, 0.36f, 0.12f));
                    slot.SellPlotButton.interactable = !planBlocked;
                    slot.OnSellPlotClick = planBlocked ? null : (Action)(() => PlotCorridorPortFromExchange(capturedSp.SellPortId));

                    if (!slot.Root.activeSelf) slot.Root.SetActive(true);
                }
                for (int i = visibleSpreads.Count; i < _spreadCardPool.Count; i++)
                {
                    if (_spreadCardPool[i].Root.activeSelf)
                        _spreadCardPool[i].Root.SetActive(false);
                }
                if (d.contentRt != null)
                {
                    float rtExtra = (_bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf) ? 52f : 0f;
                    float computedHeight = 16f + rtExtra + visibleSpreads.Count * 62f + Math.Max(0, visibleSpreads.Count - 1) * 6f;
                    d.contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, computedHeight);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(d.contentRt);
                }
                if (_listingsScrollbar != null && _listingsViewportRect != null && d.contentRt != null)
                {
                    float vpH = _listingsViewportRect.rect.height > 1f ? _listingsViewportRect.rect.height : 350f;
                    float ctH = Math.Max(vpH, d.contentRt.sizeDelta.y);
                    _listingsScrollbar.size = Mathf.Clamp(vpH / ctH, 0.12f, 1f);
                }
                d.IsDone = true;
                return;
            }

            if (_bulletinRoundTripBanner != null && _bulletinRoundTripBanner.activeSelf)
                _bulletinRoundTripBanner.SetActive(false);
            for (int i = 0; i < _spreadCardPool.Count; i++)
            {
                if (_spreadCardPool[i].Root.activeSelf)
                    _spreadCardPool[i].Root.SetActive(false);
            }
        }
    }
}
