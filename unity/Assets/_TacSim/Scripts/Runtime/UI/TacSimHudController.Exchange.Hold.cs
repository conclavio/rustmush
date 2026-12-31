using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old Exchange: the hold beside the board, and what sells all of it.</summary>
    public sealed partial class TacSimHudController
    {
        private sealed class PooledVendorHoldRow
        {
            public GameObject Root;
            public Image Background;
            public Image IconFrame;
            public Image IconImage;
            public Text InfoText;
            public Button SellOneButton;
            public Text SellOneLabel;
            public Button SellAllButton;
            public Text SellAllLabel;
            public Action OnSellOne;
            public Action OnSellAll;
        }
        private readonly List<PooledVendorHoldRow> _vendorHoldRowPool = new List<PooledVendorHoldRow>();
        private RectTransform _vendorHoldPaneRect;
        private Transform _vendorHoldContentRoot;
        private Text _vendorHoldHeaderText;
        private GameObject _vendorHoldEmptyRow;
        private Text _vendorHoldEmptyText;
        public int VisibleVendorHoldRowCount { get; private set; }
        public string VendorHoldSummarySnapshot { get; private set; } = string.Empty;

        private GameObject _exchangeSellCargoBanner;
        private RectTransform _exchangeSellCargoBannerRt;
        private Text _exchangeSellCargoText;
        private Button _exchangeSellCargoBtn;
        private Text _exchangeSellCargoBtnLbl;
        private Button _exchangeSellAllBtn;
        private Image _exchangeSellAllBtnBg;
        private Text _exchangeSellAllBtnLbl;
        private string _exchangeSellAllRestLabel = string.Empty;
        private readonly List<SellableCargoOffer> _exchangeLiquidationOffers = new List<SellableCargoOffer>();
        private bool _hasExchangeSellCargoOffer;
        private SellableCargoOffer _exchangeSellCargoOffer;

        public bool IsExchangeSellCargoVisible => _exchangeSellCargoBanner != null && _exchangeSellCargoBanner.activeSelf;
        public string ExchangeSellCargoTextSnapshot => _exchangeSellCargoText != null ? _exchangeSellCargoText.text : string.Empty;
        public string ExchangeSellCargoButtonLabelSnapshot => _exchangeSellCargoBtnLbl != null ? _exchangeSellCargoBtnLbl.text : string.Empty;
        public bool IsExchangeSellAllVisible => _exchangeSellAllBtn != null && _exchangeSellAllBtn.gameObject.activeSelf;
        public bool IsExchangeSellAllInteractable => _exchangeSellAllBtn != null && _exchangeSellAllBtn.gameObject.activeSelf && _exchangeSellAllBtn.interactable;
        public bool IsExchangeSellAllArmed => _twice.IsArmed(SellAllCommands(), _exchangeSellAllRestLabel);
        public string ExchangeSellAllButtonLabelSnapshot => _exchangeSellAllBtnLbl != null ? _exchangeSellAllBtnLbl.text : string.Empty;
        public string ExchangeHoldLiquidationSummarySnapshot { get; private set; } = string.Empty;
        public bool TriggerExchangeSellAllForTests() => TriggerExchangeSellAll();
        public RectTransform ExchangeSellCargoBannerRectForTests => _exchangeSellCargoBannerRt;

        public bool TriggerExchangeSellCargo()
        {
            if (!_hasExchangeSellCargoOffer || _exchangeSellCargoOffer.Bid == null || _exchangeSellCargoOffer.SellQuantity <= 0)
                return false;
            Sell(
                _exchangeSellCargoOffer.Bid,
                _exchangeSellCargoOffer.SellQuantity,
                _exchangeSellCargoOffer.SellAll);
            return true;
        }

        /// <summary>The server says whether `=all` can go out, and it sells as much as the buyer can pay for by then.</summary>
        private static string SellCommand(SellableCargoOffer o) =>
            TacSimTradeAndShipState.SellCommandFor(o.Bid, o.SellQuantity, sellAll: true);

        private string SellAllCommands()
        {
            var lines = new List<string>(_exchangeLiquidationOffers.Count);
            foreach (var o in _exchangeLiquidationOffers)
                if (o.Bid != null && o.SellQuantity > 0) lines.Add(SellCommand(o));
            return string.Join("\n", lines);
        }

        private void ShowSellAllWaits(bool waits)
        {
            if (_exchangeSellAllBtnLbl != null)
                _exchangeSellAllBtnLbl.text = waits ? $"CONFIRM SELL ALL ({_exchangeLiquidationOffers.Count})" : _exchangeSellAllRestLabel;
            if (_exchangeSellAllBtnBg != null)
                _exchangeSellAllBtnBg.color = waits ? new Color(0.76f, 0.24f, 0.14f, 1f) : new Color(0.16f, 0.50f, 0.36f, 0.96f);
            TacSimKitLook.Dress(_exchangeSellAllBtn, waits, false, () => _twice.TimeLeft);
        }

        public bool TriggerExchangeSellAll()
        {
            if (!IsExchangeSellAllVisible || !IsExchangeSellAllInteractable || _exchangeLiquidationOffers.Count < 2)
                return false;
            bool blocked = (_boundSpaceStage != null && (_boundSpaceStage.IsHullWrecked || _boundSpaceStage.IsDockingActive)) ||
                           (_boundTradeState != null && _boundTradeState.HasActiveVoyage);
            string sends = SellAllCommands();
            if (blocked || IsTradeOut(sends)) return false;
            bool second = _twice.Press(sends, _exchangeSellAllRestLabel, ShowSellAllWaits);
            if (!second) return !string.IsNullOrEmpty(sends);
            // Review B-154: Pace multi-lot Sell All authoritative commands sequentially on server commits.
            var sellCmds = new List<string>(_exchangeLiquidationOffers.Count);
            var offerByCmd = new Dictionary<string, SellableCargoOffer>(StringComparer.Ordinal);
            var sales = new Dictionary<string, TacSimBatchCommandQueue.HoldSale>(StringComparer.Ordinal);
            for (int i = 0; i < _exchangeLiquidationOffers.Count; i++)
            {
                var o = _exchangeLiquidationOffers[i];
                if (o.Bid != null && o.SellQuantity > 0)
                {
                    string key = SellCommand(o);
                    if (!offerByCmd.ContainsKey(key))
                    {
                        offerByCmd[key] = o;
                        sales[key] = new TacSimBatchCommandQueue.HoldSale { Good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(o.Bid.GoodCode), Label = o.Bid.ItemName };
                        sellCmds.Add(key);
                    }
                }
            }
            if (sellCmds.Count == 0) return false;
            BatchQueue.Enqueue(sellCmds, cmd =>
            {
                if (offerByCmd.TryGetValue(cmd, out var offer))
                    OnMarketSellRequested?.Invoke(offer.Bid, offer.SellQuantity, true);
            }, _ => OnRefreshTradeRequested?.Invoke(), sales);
            RefreshTradeTerminal();
            return true;
        }

        private PooledVendorHoldRow GetOrCreateVendorHoldRow(int index)
        {
            while (_vendorHoldRowPool.Count <= index)
            {
                var row = CreatePanel(_vendorHoldContentRoot, $"VendorHoldRow_{_vendorHoldRowPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.17f, 0.95f));
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = 52f;
                le.preferredHeight = 52f;
                le.flexibleHeight = 0f;

                var slot = new PooledVendorHoldRow
                {
                    Root = row,
                    Background = row.GetComponent<Image>()
                };

                var iconFrameGo = CreatePanel(row.transform, "HoldIconFrame", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, -18f), new Vector2(42f, 18f), new Color(0.09f, 0.17f, 0.26f, 0.96f));
                slot.IconFrame = iconFrameGo.GetComponent<Image>();
                TacSimUiTheme.ApplyItemFrameChrome(slot.IconFrame, slot.IconFrame.color);
                slot.IconFrame.raycastTarget = false;
                var iconGo = new GameObject("HoldIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(iconFrameGo.transform, false);
                slot.IconImage = iconGo.GetComponent<Image>();
                slot.IconImage.raycastTarget = false;
                SetRect(slot.IconImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));

                slot.InfoText = CreateText(row.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                slot.InfoText.supportRichText = true;
                SetRect(slot.InfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(48f, 2f), new Vector2(-104f, -2f));

                slot.SellOneButton = CreateButton(row.transform, "SELL 1", new Color(0.56f, 0.36f, 0.12f), () => slot.OnSellOne?.Invoke());
                SetRect(slot.SellOneButton.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 1f), new Vector2(-100f, 2f), new Vector2(-6f, -4f));
                slot.SellOneLabel = slot.SellOneButton.GetComponentInChildren<Text>();
                if (slot.SellOneLabel != null) slot.SellOneLabel.fontSize = 10;

                slot.SellAllButton = CreateButton(row.transform, "SELL ALL", new Color(0.66f, 0.42f, 0.10f), () => slot.OnSellAll?.Invoke());
                SetRect(slot.SellAllButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0.5f), new Vector2(-100f, 4f), new Vector2(-6f, -2f));
                slot.SellAllLabel = slot.SellAllButton.GetComponentInChildren<Text>();
                if (slot.SellAllLabel != null)
                {
                    slot.SellAllLabel.fontSize = 10;
                    slot.SellAllLabel.resizeTextForBestFit = true;
                    slot.SellAllLabel.resizeTextMinSize = 8;
                    slot.SellAllLabel.resizeTextMaxSize = 10;
                }

                row.SetActive(false);
                _vendorHoldRowPool.Add(slot);
            }
            return _vendorHoldRowPool[index];
        }

        partial void DrawOldHoldPane(float top)
        {
            if (_vendorHoldContentRoot == null || _boundTradeState == null) return;
            _vendorHoldPaneRect.offsetMax = new Vector2(0f, top);
            var allHeld = _boundTradeState.GetAllStowedItems();
            VisibleVendorHoldRowCount = allHeld.Count;

            if (_vendorHoldHeaderText != null)
            {
                _vendorHoldHeaderText.text = $"YOUR HOLD ({allHeld.Count}) · <color=#77FFBB>{MushProtocol.EscapeUnityRichText(_boundTradeState.CreditsText)}</color>";
            }

            if (allHeld.Count == 0)
            {
                for (int i = 0; i < _vendorHoldRowPool.Count; i++)
                    _vendorHoldRowPool[i].Root.SetActive(false);
                if (_vendorHoldEmptyRow != null) _vendorHoldEmptyRow.SetActive(true);
                VendorHoldSummarySnapshot = "EMPTY";
                return;
            }

            if (_vendorHoldEmptyRow != null) _vendorHoldEmptyRow.SetActive(false);
            var sumSb = new StringBuilder(160);
            for (int i = 0; i < allHeld.Count; i++)
            {
                var lot = allHeld[i];
                var slot = GetOrCreateVendorHoldRow(i);
                slot.Root.name = $"VendorHold_{lot.GoodId}";
                slot.Background.color = lot.IsSupply
                    ? new Color(0.07f, 0.10f, 0.17f, 0.94f)
                    : new Color(0.05f, 0.12f, 0.18f, 0.95f);

                var iconSprite = TacSimUiTheme.GetCommodityIcon(lot.GoodId, out var iconTint);
                slot.IconImage.sprite = iconSprite;
                slot.IconImage.color = iconTint;

                string unitWord = string.Equals(lot.Unit, "crew_day", StringComparison.OrdinalIgnoreCase) ? "d" : (string.IsNullOrEmpty(lot.Unit) ? "t" : lot.Unit);
                string safeName = MushProtocol.EscapeUnityRichText((lot.Label ?? lot.GoodId).ToUpperInvariant());
                string paidPart = !lot.UnitCostMinor.HasValue
                    ? $"{lot.TotalMassKg / 1000.0:0.0}t · cost {_boundTradeState.NoCostWords(lot)}"
                    : lot.CostSource == "mined" ? "Mined" : $"Paid {lot.UnitCostMinor.Value / 100.0:0}cr";

                var matchingBid = _boundTradeState.BestBidHere(lot);
                string bidSuffix;
                if (matchingBid != null)
                {
                    int previewQty = Mathf.Max(1, Mathf.Min(lot.SellableQuantity, matchingBid.Quantity));
                    string pnlPart = string.Empty;
                    if (_boundTradeState.TryComputeBidProfitPreview(matchingBid, previewQty, out long grossMinor, out long netMinor, out string src, out bool hasBasis) && hasBasis)
                    {
                        if (string.Equals(src, "mined", StringComparison.OrdinalIgnoreCase))
                            pnlPart = $" <color=#66EEAA>(+{grossMinor / 100.0:0}cr net)</color>";
                        else if (netMinor > 0)
                            pnlPart = $" <color=#66EEAA>(+{netMinor / 100.0:0}cr)</color>";
                        else if (netMinor < 0)
                            pnlPart = $" <color=#FF8877>(-{Math.Abs(netMinor) / 100.0:0}cr)</color>";
                    }
                    bidSuffix = $" · <color=#FFCC66>Sells here: {MushProtocol.EscapeUnityRichText(TacSimFeedWords.Rate(matchingBid.UnitPriceText, unitWord))}</color>{pnlPart}";
                }
                else if (!lot.IsSupply && _boundTradeState.TryGetBestBulletinBid(lot.GoodId, out var bestRemote, qty: lot.Quantity) &&
                         bestRemote.BestBidMinor.HasValue && bestRemote.BestBidMinor.Value > 0)
                {
                    long remoteBidMinor = bestRemote.BestBidMinor.Value;
                    string remotePnl = string.Empty;
                    if (lot.UnitCostMinor.HasValue)
                    {
                        long delta = (remoteBidMinor - lot.UnitCostMinor.Value) *
                                     Mathf.Min(lot.Quantity, bestRemote.BidQuantity);
                        if (delta > 0) remotePnl = $" (+{delta / 100.0:0}cr)";
                        else if (delta < 0) remotePnl = $" (-{Math.Abs(delta) / 100.0:0}cr)";
                    }
                    bidSuffix = $" · <color=#66EEAA>Best: {MushProtocol.EscapeUnityRichText(bestRemote.PortName)} {remoteBidMinor / 100.0:0}cr{remotePnl}</color>";
                }
                else
                {
                    bidSuffix = string.Empty;
                }
                slot.InfoText.text = $"<b>{safeName}</b>  <color=#77FFBB><b>×{(unitWord == "d" || unitWord == "t" ? lot.Quantity + unitWord : MushProtocol.EscapeUnityRichText(TacSimFeedWords.Amount(lot.Quantity, lot.Unit)))}</b></color>\n<color=#99B8CC>{paidPart}{bidSuffix}</color>";

                if (sumSb.Length > 0) sumSb.Append(", ");
                sumSb.Append(lot.GoodId).Append('=').Append(lot.Quantity);

                bool sells = matchingBid != null && _boundTradeState.IsShipDockedHere && !lot.IsSupply && lot.SellableQuantity > 0;
                // Beside the buttons the words need more lines.
                var height = slot.Root.GetComponent<LayoutElement>();
                height.minHeight = height.preferredHeight = sells ? 68f : 52f;
                if (sells)
                {
                    SetRect(slot.InfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(48f, 2f), new Vector2(-104f, -2f));
                    slot.SellOneButton.gameObject.SetActive(true);
                    slot.SellAllButton.gameObject.SetActive(true);
                    var capturedBid = matchingBid;
                    int sellAllQty = Mathf.Min(lot.SellableQuantity, matchingBid.Quantity);
                    long sellAllGrossMinor = matchingBid.UnitPriceMinor * sellAllQty;
                    slot.SellOneLabel.text = $"SELL 1 (+{matchingBid.UnitPriceMinor / 100.0:0}cr)";
                    if (slot.SellAllLabel != null)
                        slot.SellAllLabel.text = $"SELL {(sellAllQty >= lot.Quantity ? "ALL" : sellAllQty.ToString(CultureInfo.InvariantCulture))}{(sellAllGrossMinor > 0 ? $" (+{sellAllGrossMinor / 100.0:0}cr)" : string.Empty)}";
                    if (IsTradeOut(TacSimTradeAndShipState.SellCommandFor(capturedBid, 1, false))) slot.SellOneLabel.text = SentLabel;
                    if (slot.SellAllLabel != null && IsTradeOut(TacSimTradeAndShipState.SellCommandFor(capturedBid, sellAllQty, true))) slot.SellAllLabel.text = SentLabel;
                    slot.OnSellOne = () => Sell(capturedBid, 1, false);
                    // `=all` is all that the bid takes.
                    slot.OnSellAll = () => Sell(capturedBid, sellAllQty, true);
                }
                else
                {
                    SetRect(slot.InfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(48f, 2f), new Vector2(-8f, -2f));
                    slot.SellOneButton.gameObject.SetActive(false);
                    slot.SellAllButton.gameObject.SetActive(false);
                    slot.OnSellOne = null;
                    slot.OnSellAll = null;
                }

                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }
            for (int i = allHeld.Count; i < _vendorHoldRowPool.Count; i++)
            {
                if (_vendorHoldRowPool[i].Root.activeSelf) _vendorHoldRowPool[i].Root.SetActive(false);
            }
            VendorHoldSummarySnapshot = sumSb.ToString();
        }

        partial void BuildOldHold()
        {
            // Wave 172: 1-click arrival `[SELL CARGO]` payday strip for held cargo matching funded Port Bids
            _exchangeSellCargoBanner = CreatePanel(_oldBoard, "ExchangeSellCargoBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.24f, 0.17f, 0.05f, 0.96f));
            _exchangeSellCargoBannerRt = _exchangeSellCargoBanner.GetComponent<RectTransform>();
            CreatePanel(_exchangeSellCargoBanner.transform, "SellCargoAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.98f, 0.76f, 0.22f, 1f));
            _exchangeSellCargoText = CreateText(_exchangeSellCargoBanner.transform, "[SELL CARGO]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.95f, 0.78f));
            _exchangeSellCargoText.supportRichText = true;
            _exchangeSellCargoText.resizeTextForBestFit = true;
            _exchangeSellCargoText.resizeTextMinSize = 9;
            _exchangeSellCargoText.resizeTextMaxSize = 12;
            SetRect(_exchangeSellCargoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-248f, 0f));
            _exchangeSellAllBtn = CreateButton(_exchangeSellCargoBanner.transform, "SELL ALL", new Color(0.16f, 0.50f, 0.36f), () => TriggerExchangeSellAll());
            SetRect(_exchangeSellAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-450f, 3f), new Vector2(-246f, -3f));
            _exchangeSellAllBtnBg = _exchangeSellAllBtn.GetComponent<Image>();
            _exchangeSellAllBtnLbl = _exchangeSellAllBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeSellAllBtn);
            _exchangeSellAllBtn.gameObject.SetActive(false);
            _exchangeSellCargoBtn = CreateButton(_exchangeSellCargoBanner.transform, "SELL CARGO", new Color(0.68f, 0.46f, 0.10f), () => TriggerExchangeSellCargo());
            SetRect(_exchangeSellCargoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 3f), new Vector2(-6f, -3f));
            _exchangeSellCargoBtnLbl = _exchangeSellCargoBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeSellCargoBtn);
            _exchangeSellCargoBanner.SetActive(false);
        }

        partial void BuildOldHoldPane()
        {
            // Split-Pane Right Pane: Live Your Cargo Hold & Supplies (updates live as you buy/sell!)
            var holdPane = CreatePanel(_oldBoard, "VendorHoldPane", new Vector2(0.66f, 0f), new Vector2(1f, 1f), new Vector2(4f, 0f), new Vector2(0f, -78f), new Color(0.03f, 0.07f, 0.12f, 0.94f));
            _vendorHoldPaneRect = holdPane.GetComponent<RectTransform>();

            var holdHdr = CreatePanel(holdPane.transform, "VendorHoldHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -34f), Vector2.zero, new Color(0.06f, 0.13f, 0.20f, 0.96f));
            _vendorHoldHeaderText = CreateText(holdHdr.transform, "YOUR HOLD & SUPPLIES", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.50f, 0.94f, 1f));
            _vendorHoldHeaderText.supportRichText = true;
            SetRect(_vendorHoldHeaderText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-106f, 0f));

            var inspectHoldBtn = CreateButton(holdHdr.transform, "INSPECT [I]", new Color(0.16f, 0.44f, 0.48f), () =>
            {
                CloseTradeTerminal();
                InventoryModal?.SetOpen(true);
            });
            SetRect(inspectHoldBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 4f), new Vector2(-6f, -4f));
            ConfigureTopStripButtonLabel(inspectHoldBtn);

            var holdViewport = CreatePanel(holdPane.transform, "VendorHoldViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(-4f, -36f), new Color(0.02f, 0.05f, 0.09f, 0.88f));
            holdViewport.AddComponent<RectMask2D>();
            var holdScroll = TacSimScroll.AddTo(holdViewport);

            var holdContentGo = new GameObject("VendorHoldContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            holdContentGo.transform.SetParent(holdViewport.transform, false);
            var holdContentRt = holdContentGo.GetComponent<RectTransform>();
            holdContentRt.anchorMin = new Vector2(0f, 1f);
            holdContentRt.anchorMax = new Vector2(1f, 1f);
            holdContentRt.pivot = new Vector2(0.5f, 1f);
            holdContentRt.offsetMin = Vector2.zero;
            holdContentRt.offsetMax = Vector2.zero;
            var holdVlg = holdContentGo.GetComponent<VerticalLayoutGroup>();
            holdVlg.spacing = 5f;
            holdVlg.padding = new RectOffset(5, 5, 5, 5);
            holdVlg.childControlWidth = true;
            holdVlg.childControlHeight = true;
            holdVlg.childForceExpandWidth = true;
            holdVlg.childForceExpandHeight = false;
            var holdCsf = holdContentGo.GetComponent<ContentSizeFitter>();
            holdCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            holdCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            holdScroll.viewport = holdViewport.GetComponent<RectTransform>();
            holdScroll.content = holdContentRt;
            holdScroll.horizontal = false;
            holdScroll.vertical = true;
            holdScroll.movementType = ScrollRect.MovementType.Clamped;
            holdScroll.scrollSensitivity = 32f;
            _vendorHoldContentRoot = holdContentGo.transform;

            _vendorHoldEmptyRow = CreatePanel(_vendorHoldContentRoot, "VendorHoldEmpty", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var vheLe = _vendorHoldEmptyRow.AddComponent<LayoutElement>();
            vheLe.minHeight = 64f;
            vheLe.preferredHeight = 64f;
            _vendorHoldEmptyText = CreateText(_vendorHoldEmptyRow.transform, "Hold empty — click BUY on the left to watch items appear here live.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.72f, 0.86f, 0.95f));
            SetRect(_vendorHoldEmptyText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));
            _vendorHoldEmptyRow.SetActive(false);
        }

        partial void ForgetOldHold()
        {
            _vendorHoldRowPool.Clear();
            _vendorHoldPaneRect = null;
            _vendorHoldContentRoot = null;
            _vendorHoldHeaderText = null;
            _vendorHoldEmptyRow = null;
            _vendorHoldEmptyText = null;
        }

        partial void DrawOldHold(BoardDraw d)
        {
            // Wave 172 + Wave MO: Update 1-click `[SELL CARGO]` arrival payday & bulk multi-lot liquidation banner (suppressed during Step 2 Refit hold-clearing)
            _hasExchangeSellCargoOffer = false;
            _exchangeSellCargoOffer = default;
            _exchangeLiquidationOffers.Clear();
            ExchangeHoldLiquidationSummarySnapshot = string.Empty;
            bool showSellAllBtn = false;
            if (!d.hasRefitPrep && _boundTradeState != null && _exchangeSellCargoBanner != null)
            {
                if (_boundTradeState.TryEvaluateExchangeHoldLiquidation(out var liq) && liq.Offers != null && liq.Offers.Count > 0)
                {
                    var sellOffer = liq.Offers[0];
                    _hasExchangeSellCargoOffer = true;
                    _exchangeSellCargoOffer = sellOffer;
                    _exchangeLiquidationOffers.AddRange(liq.Offers);
                    string itemShort = string.IsNullOrEmpty(sellOffer.Bid.ItemName)
                        ? sellOffer.Bid.GoodCode
                        : sellOffer.Bid.ItemName;
                    string vendorPart = string.IsNullOrEmpty(sellOffer.Bid.VendorName)
                        ? string.Empty
                        : $" → {MushProtocol.EscapeUnityRichText(sellOffer.Bid.VendorName)}";
                    string capPart = sellOffer.SellAll
                        ? string.Empty
                        : $" · {sellOffer.SellQuantity} of {TacSimFeedWords.Amount(sellOffer.HeldQuantity, sellOffer.Unit)} aboard";
                    string grossTxt = $"{sellOffer.GrossMinor / 100.0:0.00}cr";

                    var plainSb = new StringBuilder(160);
                    plainSb.Append($"All {liq.TotalLotCount} lots: +{Math.Round(liq.TotalGrossMinor / 100.0):0}cr");
                    string pnlRich = string.Empty;
                    if (liq.HasCostBasis)
                    {
                        string sign = liq.EstRealizedNetPnlMinor >= 0 ? "+" : "-";
                        long absPnlCr = (long)Math.Round(Math.Abs(liq.EstRealizedNetPnlMinor) / 100.0);
                        string pnlCol = liq.EstRealizedNetPnlMinor >= 0 ? "#66FFAA" : "#FF8877";
                        pnlRich = $" · <color={pnlCol}>Net {sign}{absPnlCr:0}cr</color>";
                        plainSb.Append($" · Net {sign}{absPnlCr:0}cr");
                    }
                    if (liq.HasUnknownCost)
                    {
                        string unknown = liq.HasCostBasis ? " · some cost unknown" : " · cost unknown";
                        pnlRich += $"<color=#AABBCC>{unknown}</color>";
                        plainSb.Append(unknown);
                    }
                    string multiLotRich = liq.TotalLotCount >= 2
                        ? $" · <color=#99EEFF>All {liq.TotalLotCount} lots: +{Math.Round(liq.TotalGrossMinor / 100.0):0}cr</color>"
                        : string.Empty;
                    string holdBackRich = string.Empty;
                    if (liq.HoldBackCount > 0 && !string.IsNullOrEmpty(liq.TopHoldBackItemLabel))
                    {
                        long extraCr = (long)Math.Round(liq.TopHoldBackExtraMinor / 100.0);
                        holdBackRich = $" · <color=#FFAA55>[HOLD BACK: {MushProtocol.EscapeUnityRichText(liq.TopHoldBackItemLabel)} +{extraCr:0}cr @ {MushProtocol.EscapeUnityRichText(liq.TopHoldBackPortLabel)}]</color>";
                        plainSb.Append($" · HOLD BACK: {liq.TopHoldBackItemLabel} +{extraCr:0}cr @ {liq.TopHoldBackPortLabel}");
                    }
                    ExchangeHoldLiquidationSummarySnapshot = plainSb.ToString();

                    showSellAllBtn = liq.TotalLotCount >= 2;
                    if (_exchangeSellCargoText != null)
                    {
                        SetRect(_exchangeSellCargoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(showSellAllBtn ? -456f : -248f, 0f));
                        _exchangeSellCargoText.text =
                            $"<color=#FFCC44><b>[SELL CARGO]</b></color> <b>{TacSimFeedWords.Amount(sellOffer.SellQuantity, sellOffer.Unit)} {MushProtocol.EscapeUnityRichText(itemShort)}</b>{vendorPart}  <color=#88FFAA>(+{grossTxt}{capPart})</color>{pnlRich}{multiLotRich}{holdBackRich}";
                    }
                    if (_exchangeSellCargoBtnLbl != null)
                    {
                        _exchangeSellCargoBtnLbl.text =
                            $"SELL {TacSimFeedWords.Amount(sellOffer.SellQuantity, sellOffer.Unit)} (+{grossTxt})";
                    }
                    if (_exchangeSellAllBtn != null)
                    {
                        bool hullWreckedSell = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
                        bool dockingSell = _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
                        bool underWaySell = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
                        bool isRunOut = _boundTradeState != null && _boundTradeState.IsRunOut;
                        bool sellAllBlocked = hullWreckedSell || dockingSell || underWaySell || isRunOut;
                        _exchangeSellAllBtn.gameObject.SetActive(showSellAllBtn);
                        if (showSellAllBtn)
                        {
                            _exchangeSellAllBtn.interactable = !sellAllBlocked;
                            if (_exchangeSellAllBtnLbl != null)
                            {
                                _exchangeSellAllRestLabel = $"SELL ALL {liq.TotalLotCount} LOTS (+{Math.Round(liq.TotalGrossMinor / 100.0):0}cr)";
                                _exchangeSellAllBtnLbl.text = hullWreckedSell
                                    ? "HULL WRECKED"
                                    : dockingSell
                                        ? "DOCKING"
                                        : underWaySell
                                            ? "UNDER WAY"
                                            : isRunOut
                                                ? SentLabel
                                                : _exchangeSellAllRestLabel;
                            }
                            if (_exchangeSellAllBtnBg != null)
                            {
                                _exchangeSellAllBtnBg.color = sellAllBlocked
                                    ? new Color(0.26f, 0.22f, 0.22f, 0.88f)
                                    : new Color(0.16f, 0.50f, 0.36f, 0.96f);
                            }
                            if (!sellAllBlocked) _twice.Redrawn(SellAllCommands(), _exchangeSellAllRestLabel, ShowSellAllWaits);
                        }
                    }
                    if (_exchangeSellCargoBannerRt != null)
                    {
                        _exchangeSellCargoBannerRt.offsetMax = new Vector2(0f, d.bannerCursorTop);
                        _exchangeSellCargoBannerRt.offsetMin = new Vector2(0f, d.bannerCursorTop - 32f);
                    }
                    d.bannerCursorTop -= 36f;
                }
            }
            if (_exchangeSellAllBtn != null && !showSellAllBtn)
                _exchangeSellAllBtn.gameObject.SetActive(false);
            if (_exchangeSellCargoBanner != null)
                _exchangeSellCargoBanner.SetActive(_hasExchangeSellCargoOffer);
        }
    }
}
