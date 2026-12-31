using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old Exchange: the strips of the quest, of the supplies and of a load.</summary>
    public sealed partial class TacSimHudController
    {
        // Wave E: Interactive Sailing Plan Order Cards + Bulletin Arbitrage Plot button
        private Button _exchangeProfitPlotBtn;
        private Text _exchangeProfitPlotBtnLbl;
        private Button _exchangeProfitLoopBtn;
        private Text _exchangeProfitLoopBtnLbl;
        public bool TriggerExchangeProfitLoadPlotForTests() => TriggerExchangeProfitLoadPlot();
        public bool TriggerExchangeProfitLoadQueueLoopForTests(bool includeConsumableFill = false) =>
            TriggerExchangeProfitLoadQueueLoop(includeConsumableFill);
        private GameObject _exchangeQuestBanner;
        private Image _exchangeQuestBannerImg;
        private Text _exchangeQuestBannerText;
        private Button _exchangeQuestQtyBtn;
        private Text _exchangeQuestQtyBtnLbl;
        private Button _exchangeSailJumpBtn;
        private Text _exchangeSailJumpBtnLbl;
        private Button _exchangeRefitClearBtn;
        private Text _exchangeRefitClearBtnLbl;
        private MarketListingRow _exchangeRefitClearRow;
        private int _exchangeRefitClearQty;
        private GameObject _exchangeProfitLoadBanner;
        private RectTransform _exchangeProfitLoadBannerRt;
        private Text _exchangeProfitLoadText;
        private Button _exchangeProfitLoadBtn;
        private Text _exchangeProfitLoadBtnLbl;
        private bool _hasExchangeProfitLoadPlan;
        private ProfitableCorridorLoadPlan _exchangeProfitLoadPlan;

        private GameObject _exchangeRouteTopUpBanner;
        private RectTransform _exchangeRouteTopUpBannerRt;
        private Text _exchangeRouteTopUpText;
        private Button _exchangeRouteTopUpAllBtn;
        private Text _exchangeRouteTopUpAllBtnLbl;
        private Button _exchangeRouteTopUpFuelBtn;
        private Text _exchangeRouteTopUpFuelBtnLbl;
        private Button _exchangeRouteTopUpStoresBtn;
        private Text _exchangeRouteTopUpStoresBtnLbl;
        private bool _hasExchangeRouteTopUpPlan;
        private RouteSupplyTopUpPlan _exchangeRouteTopUpPlan;
        private enum ExchangeQuestJumpMode { Sail, RefitYard, TurnInNow, TurnInWayfinder, RecoverRig }
        private ExchangeQuestJumpMode _exchangeJumpMode;
        private string _exchangeTurnInCmd = string.Empty;
        private string _exchangeWayfinderRoomEntry = string.Empty;
        public bool IsExchangeQuestBannerVisible => _exchangeQuestBanner != null && _exchangeQuestBanner.activeSelf;
        public string ExchangeQuestBannerText => _exchangeQuestBannerText != null ? _exchangeQuestBannerText.text : string.Empty;
        public Color ExchangeQuestBannerColorSnapshot => _exchangeQuestBannerImg != null ? _exchangeQuestBannerImg.color : Color.clear;
        public bool IsExchangeSailJumpVisible => _exchangeSailJumpBtn != null && _exchangeSailJumpBtn.gameObject.activeSelf;
        public string ExchangeSailJumpLabelSnapshot => _exchangeSailJumpBtnLbl != null ? _exchangeSailJumpBtnLbl.text : string.Empty;
        public bool IsExchangeRefitClearVisible => _exchangeRefitClearBtn != null && _exchangeRefitClearBtn.gameObject.activeSelf;
        public string ExchangeRefitClearLabelSnapshot => _exchangeRefitClearBtnLbl != null ? _exchangeRefitClearBtnLbl.text : string.Empty;
        public bool TriggerExchangeRefitClearForTests()
        {
            if (_exchangeRefitClearRow == null || _exchangeRefitClearQty <= 0) return false;
            Sell(_exchangeRefitClearRow, _exchangeRefitClearQty, false);
            return true;
        }
        public bool IsExchangeRouteTopUpVisible => _exchangeRouteTopUpBanner != null && _exchangeRouteTopUpBanner.activeSelf;
        public string ExchangeRouteTopUpTextSnapshot => _exchangeRouteTopUpText != null ? _exchangeRouteTopUpText.text : string.Empty;
        public RectTransform ExchangeRouteTopUpBannerRectForTests => _exchangeRouteTopUpBannerRt;
        public bool IsExchangeRouteTopUpAllVisible => _exchangeRouteTopUpAllBtn != null && _exchangeRouteTopUpAllBtn.gameObject.activeSelf;
        public string ExchangeRouteTopUpAllLabelSnapshot => _exchangeRouteTopUpAllBtnLbl != null ? _exchangeRouteTopUpAllBtnLbl.text : string.Empty;
        public bool IsExchangeRouteTopUpFuelVisible => _exchangeRouteTopUpFuelBtn != null && _exchangeRouteTopUpFuelBtn.gameObject.activeSelf;
        public string ExchangeRouteTopUpFuelLabelSnapshot => _exchangeRouteTopUpFuelBtnLbl != null ? _exchangeRouteTopUpFuelBtnLbl.text : string.Empty;
        public bool IsExchangeRouteTopUpStoresVisible => _exchangeRouteTopUpStoresBtn != null && _exchangeRouteTopUpStoresBtn.gameObject.activeSelf;
        public string ExchangeRouteTopUpStoresLabelSnapshot => _exchangeRouteTopUpStoresBtnLbl != null ? _exchangeRouteTopUpStoresBtnLbl.text : string.Empty;

        public bool IsExchangeProfitLoadVisible => _exchangeProfitLoadBanner != null && _exchangeProfitLoadBanner.activeSelf;
        public string ExchangeProfitLoadTextSnapshot => _exchangeProfitLoadText != null ? _exchangeProfitLoadText.text : string.Empty;
        public string ExchangeProfitLoadButtonLabelSnapshot => _exchangeProfitLoadBtnLbl != null ? _exchangeProfitLoadBtnLbl.text : string.Empty;
        public RectTransform ExchangeProfitLoadBannerRectForTests => _exchangeProfitLoadBannerRt;
        public bool TriggerExchangeProfitLoadForTests() => TriggerExchangeProfitLoadBuy();

        private bool TriggerExchangeProfitLoadBuy()
        {
            if (!_hasExchangeProfitLoadPlan || _boundTradeState == null || _exchangeProfitLoadPlan.Ask == null || _exchangeProfitLoadPlan.Quantity <= 0)
                return false;
            return Spend(_exchangeProfitLoadBtnLbl, new List<string> { ProfitLoadBuy() }, _exchangeProfitLoadPlan.TotalCostMinor);
        }

        private string ProfitLoadBuy() => _boundTradeState.FormatOneClickAtomicBuyCommand(
            _exchangeProfitLoadPlan.Ask.ListingId, _exchangeProfitLoadPlan.Quantity, _exchangeProfitLoadPlan.Ask.UnitPriceMinor);

        private bool TriggerExchangeProfitLoadPlot()
        {
            if (!_hasExchangeProfitLoadPlan || _boundTradeState == null)
                return false;
            string destId = !string.IsNullOrEmpty(_exchangeProfitLoadPlan.DestinationPortId)
                ? _exchangeProfitLoadPlan.DestinationPortId
                : "stickney";
            SelectDestinationPort(destId);
            SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
            return true;
        }

        private bool TriggerExchangeProfitLoadQueueLoop(bool includeConsumableFill)
        {
            if (!_hasExchangeProfitLoadPlan || _boundTradeState == null || _exchangeProfitLoadPlan.Ask == null)
                return false;
            string destId = !string.IsNullOrEmpty(_exchangeProfitLoadPlan.DestinationPortId)
                ? _exchangeProfitLoadPlan.DestinationPortId
                : "stickney";
            string here = ResolveCurrentOriginPortForSailing();
            var cmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                _exchangeProfitLoadPlan.Ask.GoodCode,
                _exchangeProfitLoadPlan.Quantity,
                _exchangeProfitLoadPlan.Ask.UnitPriceMinor,
                destId,
                _exchangeProfitLoadPlan.RemoteUnitBidMinor,
                includeConsumableFill: includeConsumableFill,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(SailingPlan, here, here));
            if (!HasRoomForRun(cmds.Count)) return false;
            SelectDestinationPort(destId);
            return DraftRun($"{_exchangeProfitLoadPlan.Ask.ItemName} → {TacSimTradeAndShipState.FormatArrivalPortDisplayName(destId)}", cmds);
        }

        public bool TriggerExchangeRouteTopUpFuel() =>
            _hasExchangeRouteTopUpPlan && _boundTradeState != null &&
            Spend(_exchangeRouteTopUpFuelBtnLbl, TopUpBuys(_exchangeRouteTopUpPlan, true, false), _exchangeRouteTopUpPlan.Fuel.CostMinor);

        public bool TriggerExchangeRouteTopUpStores() =>
            _hasExchangeRouteTopUpPlan && _boundTradeState != null &&
            Spend(_exchangeRouteTopUpStoresBtnLbl, TopUpBuys(_exchangeRouteTopUpPlan, false, true), _exchangeRouteTopUpPlan.Stores.CostMinor);

        public bool TriggerExchangeRouteTopUpAll() =>
            _hasExchangeRouteTopUpPlan && _exchangeRouteTopUpPlan.CanBuyAll && _boundTradeState != null &&
            Spend(_exchangeRouteTopUpAllBtnLbl, TopUpBuys(_exchangeRouteTopUpPlan, true, true), _exchangeRouteTopUpPlan.TotalCostMinor);

        public bool TriggerExchangeQuestTurnIn()
        {
            if (_exchangeJumpMode != ExchangeQuestJumpMode.TurnInNow || string.IsNullOrEmpty(_exchangeTurnInCmd))
                return false;
            string cmd = _exchangeTurnInCmd;
            CloseTradeTerminal();
            OnCommandSubmitted?.Invoke(cmd);
            return true;
        }

        public bool TriggerExchangeQuestWayfinder()
        {
            if (_exchangeJumpMode != ExchangeQuestJumpMode.TurnInWayfinder || QuestJournal == null)
                return false;
            string roomEntry = _exchangeWayfinderRoomEntry;
            CloseTradeTerminal();
            return QuestJournal.TriggerWayfinderToRoom(roomEntry);
        }

        public bool TriggerExchangeQuestRecoverRig()
        {
            if (_exchangeJumpMode != ExchangeQuestJumpMode.RecoverRig)
                return false;
            CloseTradeTerminal();
            OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command);
            return true;
        }

        private void DrawQuestQuantityButton(QuestTradeNeed need)
        {
            int quantity = QuestQuantityHere(need);
            if (_exchangeQuestQtyBtnLbl != null) _exchangeQuestQtyBtnLbl.text = quantity > 0 ? $"SET QUEST QTY ({quantity})" : "NO ROOM";
            if (_exchangeQuestQtyBtn == null) return;
            _exchangeQuestQtyBtn.gameObject.SetActive(quantity > 0 || LeftToBuy(need) > 0);
            _exchangeQuestQtyBtn.interactable = quantity > 0;
        }

        partial void BuildOldQuest()
        {
            _exchangeQuestBanner = CreatePanel(_oldBoard, "ExchangeQuestNeedBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -32f), Vector2.zero, new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _exchangeQuestBannerImg = _exchangeQuestBanner.GetComponent<Image>();
            _exchangeQuestBannerText = CreateText(_exchangeQuestBanner.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.88f, 0.44f));
            _exchangeQuestBannerText.supportRichText = true;
            _exchangeQuestBannerText.resizeTextForBestFit = true;
            _exchangeQuestBannerText.resizeTextMinSize = 9;
            _exchangeQuestBannerText.resizeTextMaxSize = 12;
            SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-176f, 0f));
            _exchangeSailJumpBtn = CreateButton(_exchangeQuestBanner.transform, "SAIL TO BUYER", new Color(0.14f, 0.50f, 0.32f), () =>
            {
                if (_exchangeJumpMode == ExchangeQuestJumpMode.RecoverRig) TriggerExchangeQuestRecoverRig();
                else if (_exchangeJumpMode == ExchangeQuestJumpMode.RefitYard) JumpFromExchangeToRefitYard();
                else if (_exchangeJumpMode == ExchangeQuestJumpMode.TurnInNow) TriggerExchangeQuestTurnIn();
                else if (_exchangeJumpMode == ExchangeQuestJumpMode.TurnInWayfinder) TriggerExchangeQuestWayfinder();
                else JumpFromExchangeToQuestSailing();
            });
            SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-318f, 3f), new Vector2(-174f, -3f));
            _exchangeSailJumpBtnLbl = _exchangeSailJumpBtn.GetComponentInChildren<Text>();
            _exchangeSailJumpBtn.gameObject.SetActive(false);
            _exchangeQuestQtyBtn = CreateButton(_exchangeQuestBanner.transform, "SET QUEST QTY", new Color(0.64f, 0.46f, 0.12f), () => ApplyQuestTradeQuantity());
            SetRect(_exchangeQuestQtyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 3f), new Vector2(-6f, -3f));
            _exchangeQuestQtyBtnLbl = _exchangeQuestQtyBtn.GetComponentInChildren<Text>();
            _exchangeRefitClearBtn = CreateButton(_exchangeQuestBanner.transform, "SELL LEFTOVER", new Color(0.56f, 0.34f, 0.10f), () =>
            {
                if (_exchangeRefitClearRow != null && _exchangeRefitClearQty > 0)
                    Sell(_exchangeRefitClearRow, _exchangeRefitClearQty, false);
            });
            SetRect(_exchangeRefitClearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-236f, 3f), new Vector2(-6f, -3f));
            _exchangeRefitClearBtnLbl = _exchangeRefitClearBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRefitClearBtn);
            _exchangeRefitClearBtn.gameObject.SetActive(false);
            _exchangeQuestBanner.SetActive(false);

            // Wave 174: 1-click `[ROUTE TOP-UP]` Exchange banner from live sky.chart fuel/stores requirements
            _exchangeRouteTopUpBanner = CreatePanel(_oldBoard, "ExchangeRouteTopUpBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.05f, 0.16f, 0.24f, 0.96f));
            _exchangeRouteTopUpBannerRt = _exchangeRouteTopUpBanner.GetComponent<RectTransform>();
            CreatePanel(_exchangeRouteTopUpBanner.transform, "RouteTopUpAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.30f, 0.84f, 0.98f, 1f));
            _exchangeRouteTopUpText = CreateText(_exchangeRouteTopUpBanner.transform, "[ROUTE TOP-UP]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.86f, 0.96f, 1f));
            _exchangeRouteTopUpText.supportRichText = true;
            _exchangeRouteTopUpText.resizeTextForBestFit = true;
            _exchangeRouteTopUpText.resizeTextMinSize = 9;
            _exchangeRouteTopUpText.resizeTextMaxSize = 12;
            SetRect(_exchangeRouteTopUpText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-460f, 0f));

            _exchangeRouteTopUpAllBtn = CreateButton(_exchangeRouteTopUpBanner.transform, "Top Up All", new Color(0.66f, 0.48f, 0.12f), () => TriggerExchangeRouteTopUpAll());
            SetRect(_exchangeRouteTopUpAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-452f, 3f), new Vector2(-286f, -3f));
            _exchangeRouteTopUpAllBtnLbl = _exchangeRouteTopUpAllBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRouteTopUpAllBtn);
            _exchangeRouteTopUpAllBtn.gameObject.SetActive(false);

            _exchangeRouteTopUpFuelBtn = CreateButton(_exchangeRouteTopUpBanner.transform, "Top Up Fuel", new Color(0.14f, 0.50f, 0.64f), () => TriggerExchangeRouteTopUpFuel());
            SetRect(_exchangeRouteTopUpFuelBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 3f), new Vector2(-144f, -3f));
            _exchangeRouteTopUpFuelBtnLbl = _exchangeRouteTopUpFuelBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRouteTopUpFuelBtn);
            _exchangeRouteTopUpFuelBtn.gameObject.SetActive(false);

            _exchangeRouteTopUpStoresBtn = CreateButton(_exchangeRouteTopUpBanner.transform, "Top Up Stores", new Color(0.28f, 0.42f, 0.66f), () => TriggerExchangeRouteTopUpStores());
            SetRect(_exchangeRouteTopUpStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-138f, 3f), new Vector2(-6f, -3f));
            _exchangeRouteTopUpStoresBtnLbl = _exchangeRouteTopUpStoresBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeRouteTopUpStoresBtn);
            _exchangeRouteTopUpStoresBtn.gameObject.SetActive(false);

            _exchangeRouteTopUpBanner.SetActive(false);
        }

        partial void BuildOldLoad()
        {
            // Wave 171: Fuel-safe profitable corridor cargo loader strip (reserves credits for missing route fuel/stores)
            _exchangeProfitLoadBanner = CreatePanel(_oldBoard, "ExchangeProfitLoadBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -74f), new Vector2(0f, -42f), new Color(0.06f, 0.22f, 0.16f, 0.96f));
            _exchangeProfitLoadBannerRt = _exchangeProfitLoadBanner.GetComponent<RectTransform>();
            CreatePanel(_exchangeProfitLoadBanner.transform, "ProfitAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.28f, 0.94f, 0.62f, 1f));
            _exchangeProfitLoadText = CreateText(_exchangeProfitLoadBanner.transform, "[CORRIDOR CARGO]", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.98f, 0.90f));
            _exchangeProfitLoadText.supportRichText = true;
            _exchangeProfitLoadText.resizeTextForBestFit = true;
            _exchangeProfitLoadText.resizeTextMinSize = 9;
            _exchangeProfitLoadText.resizeTextMaxSize = 12;
            SetRect(_exchangeProfitLoadText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-478f, 0f));
            _exchangeProfitLoopBtn = CreateButton(_exchangeProfitLoadBanner.transform, "QUEUE LOOP", new Color(0.42f, 0.30f, 0.56f), () => TriggerExchangeProfitLoadQueueLoop(includeConsumableFill: false));
            SetRect(_exchangeProfitLoopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-472f, 3f), new Vector2(-364f, -3f));
            _exchangeProfitLoopBtnLbl = _exchangeProfitLoopBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeProfitLoopBtn);
            _exchangeProfitPlotBtn = CreateButton(_exchangeProfitLoadBanner.transform, "PLOT ROUTE", new Color(0.14f, 0.40f, 0.56f), () => TriggerExchangeProfitLoadPlot());
            SetRect(_exchangeProfitPlotBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-358f, 3f), new Vector2(-246f, -3f));
            _exchangeProfitPlotBtnLbl = _exchangeProfitPlotBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeProfitPlotBtn);
            _exchangeProfitLoadBtn = CreateButton(_exchangeProfitLoadBanner.transform, "LOAD CARGO", new Color(0.14f, 0.56f, 0.36f), () => TriggerExchangeProfitLoadBuy());
            SetRect(_exchangeProfitLoadBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 3f), new Vector2(-6f, -3f));
            _exchangeProfitLoadBtnLbl = _exchangeProfitLoadBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_exchangeProfitLoadBtn);
            _exchangeProfitLoadBanner.SetActive(false);
        }

        partial void DrawOldQuest(BoardDraw d)
        {
            d.questNeed = default;
            List<QuestTradeNeed> allQuestNeeds = null;
            d.hasQuestNeed = TryResolveShopNeed(out d.questNeed, out allQuestNeeds);
            QuestDestinationHint haulDest = default;
            d.showSailJump = d.hasQuestNeed && TryResolveExchangeHaulDestination(d.questNeed, out haulDest);
            d.refitReadiness = default;
            d.hasRefitPrep = !d.hasQuestNeed && QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out d.refitReadiness);
            MushActiveQuest trackedExchangeQuest = (!d.hasQuestNeed && !d.hasRefitPrep && QuestJournal != null) ? QuestJournal.GetTrackedActiveQuest() : null;
            QuestTradeNeed preExpRestock = default;
            d.hasPreExpRestock = trackedExchangeQuest != null &&
                TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(trackedExchangeQuest, out var exPreQm) &&
                !exPreQm.MineDone &&
                QuestJournal.TryGetOriginPortRestockNeed(trackedExchangeQuest, out preExpRestock);
            d.allowRestockAsks = d.showSailJump || d.hasPreExpRestock;
            // A load for another port is not traded here.
            d.questTradesHere = d.hasQuestNeed && !d.showSailJump && _boundTradeState.Listings.Exists(row => d.questNeed.MatchesListing(row, _boundTradeState));
            bool hasRestockAskHere = false;
            if (d.allowRestockAsks)
            {
                for (int rIdx = 0; rIdx < _boundTradeState.Listings.Count; rIdx++)
                {
                    if (IsRestockAsk(_boundTradeState.Listings[rIdx], true))
                    {
                        hasRestockAskHere = true;
                        break;
                    }
                }
            }
            bool hasRigRecovery = !d.hasPreExpRestock &&
                trackedExchangeQuest != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(trackedExchangeQuest, out string exHoldSummary, out _) &&
                exHoldSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            MushActiveQuest secondaryReadyQuest = QuestJournal?.FindSecondaryReadyTurnInQuest();
            bool isSecondaryReady = false;
            MushActiveQuest readyQuest = null;
            if (!hasRigRecovery && !d.hasPreExpRestock)
            {
                if (trackedExchangeQuest != null && (trackedExchangeQuest.CanFinishNow || trackedExchangeQuest.ReadyToFinish))
                {
                    readyQuest = trackedExchangeQuest;
                }
                else if (secondaryReadyQuest != null)
                {
                    readyQuest = secondaryReadyQuest;
                    isSecondaryReady = true;
                }
            }
            bool hasReadyTurnIn = readyQuest != null && (readyQuest.CanFinishNow || readyQuest.ReadyToFinish);
            d.showBanner = d.hasQuestNeed || d.hasRefitPrep || d.hasPreExpRestock || hasRigRecovery || hasReadyTurnIn;
            _exchangeJumpMode = ExchangeQuestJumpMode.Sail;
            _exchangeTurnInCmd = string.Empty;
            _exchangeWayfinderRoomEntry = string.Empty;
            _exchangeRefitClearRow = null;
            _exchangeRefitClearQty = 0;
            if (_exchangeRefitClearBtn != null)
                _exchangeRefitClearBtn.gameObject.SetActive(false);
            Color exchangeBannerBg = new Color(0.24f, 0.18f, 0.05f, 0.96f);
            Color exchangeJumpBtnBg = new Color(0.14f, 0.50f, 0.32f);
            if (_exchangeQuestBanner != null)
            {
                _exchangeQuestBanner.SetActive(d.showBanner);
                if (d.hasQuestNeed)
                {
                    bool boughtFirst = d.questNeed.IsBoughtFirst(_boundTradeState);
                    string verb = d.questNeed.WantsBuy && d.questNeed.WantsSell && !boughtFirst
                        ? "BUY / SELL"
                        : (d.questNeed.WantsSell && !boughtFirst ? "SELL" : "BUY");
                    string itemLabel = d.questNeed.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                    if (_exchangeQuestBannerText != null)
                    {
                        string holdPart = !string.IsNullOrEmpty(TradeStowageQuestSummarySnapshot)
                            ? $"  |  <color={(TradeStowageQuestSummarySnapshot.StartsWith("[READY]", StringComparison.Ordinal) ? "#55EE99" : "#FFDD44")}>{MushProtocol.EscapeUnityRichText(TradeStowageQuestSummarySnapshot)}</color>"
                            : string.Empty;
                        string extraPart = string.Empty;
                        if (allQuestNeeds != null && allQuestNeeds.Count > 1)
                        {
                            var esb = new StringBuilder(64);
                            for (int eIdx = 0; eIdx < allQuestNeeds.Count; eIdx++)
                            {
                                var ex = allQuestNeeds[eIdx];
                                if (string.Equals(ex.CommoditySlug, d.questNeed.CommoditySlug, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                bool exOk = ex.Aboard(_boundTradeState) >= Mathf.Max(1, ex.TargetQuantity);
                                string exLabel = ex.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                                esb.Append(esb.Length == 0 ? "  |  <color=#A9C6DA>Also: " : ", ");
                                esb.Append($"{ex.TargetQuantity} {MushProtocol.EscapeUnityRichText(exLabel)}{(exOk ? " [OK]" : string.Empty)}");
                            }
                            if (esb.Length > 0)
                            {
                                esb.Append("</color>");
                                extraPart = esb.ToString();
                            }
                        }
                        if ((d.showSailJump && !d.questNeed.IsPurchaseOpenIn(allQuestNeeds)) || TradeStowageQuestSummarySnapshot.StartsWith("[READY]", StringComparison.Ordinal))
                            exchangeBannerBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                        bool hasListingMatch = false;
                        for (int mIdx = 0; mIdx < _boundTradeState.Listings.Count; mIdx++)
                        {
                            if (d.questNeed.MatchesListing(_boundTradeState.Listings[mIdx], _boundTradeState))
                            {
                                hasListingMatch = true;
                                break;
                            }
                        }
                        // The room of a run is where it sells, which is no place to buy its goods.
                        bool countsElsewhere = d.questNeed.CountsElsewhere(_boundTradeState);
                        bool tradedElsewhere = !hasListingMatch && (countsElsewhere || d.questNeed.IsBoughtElsewhere(_boundTradeState));
                        string missingDeskLabel = (!d.showSailJump && !boughtFirst && !tradedElsewhere && _boundTradeState.Listings.Count > 0 && !hasListingMatch)
                            ? d.questNeed.FormatVenueHint()
                            : string.Empty;
                        bool showMissingDeskWayfinder = !string.IsNullOrEmpty(missingDeskLabel);
                        bool showSecondaryTurnInBtn = !d.showSailJump && !showMissingDeskWayfinder && secondaryReadyQuest != null;
                        bool showSecondBtn = d.showSailJump || showMissingDeskWayfinder || showSecondaryTurnInBtn;
                        if (showMissingDeskWayfinder)
                        {
                            _exchangeJumpMode = ExchangeQuestJumpMode.TurnInWayfinder;
                            _exchangeWayfinderRoomEntry = d.questNeed.ResolveVenueRoomEntry();
                        }
                        else if (showSecondaryTurnInBtn)
                        {
                            _exchangeJumpMode = ExchangeQuestJumpMode.TurnInNow;
                            _exchangeTurnInCmd = secondaryReadyQuest.FinishCmd;
                        }
                        if (_exchangeSailJumpBtn != null)
                        {
                            _exchangeSailJumpBtn.gameObject.SetActive(showSecondBtn);
                            SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-318f, 3f), new Vector2(-174f, -3f));
                        }
                        if (d.showSailJump && _exchangeSailJumpBtnLbl != null)
                            _exchangeSailJumpBtnLbl.text = $"SAIL: {haulDest.PortId.ToUpperInvariant()}";
                        else if (showMissingDeskWayfinder && _exchangeSailJumpBtnLbl != null)
                            _exchangeSailJumpBtnLbl.text = "WAYFINDER";
                        else if (showSecondaryTurnInBtn && _exchangeSailJumpBtnLbl != null)
                            _exchangeSailJumpBtnLbl.text = "TURN IN (?)";
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(showSecondBtn ? -324f : -176f, 0f));

                        string haulPart = string.Empty;
                        if (d.showSailJump)
                        {
                            bool fuelMissing = _boundTradeState.TankTonnes <= 0;
                            bool storesMissing = _boundTradeState.StoresCrewDays <= 0;
                            string topupSuffix = fuelMissing && storesMissing
                                ? " | Top up Fuel & Stores first"
                                : (fuelMissing ? " | Top up Fuel first" : (storesMissing ? " | Top up Stores first" : string.Empty));
                            string restockDeskSuffix = string.Empty;
                            if (!hasRestockAskHere &&
                                (fuelMissing || storesMissing) &&
                                QuestJournal != null &&
                                QuestJournal.TryGetOriginPortRestockNeed(QuestJournal.GetTrackedActiveQuest(), out var restockNeed) &&
                                !string.IsNullOrEmpty(restockNeed.RoomName))
                            {
                                restockDeskSuffix = $"  |  <color=#FFCC66>Restock at {MushProtocol.EscapeUnityRichText(restockNeed.RoomName)}</color>";
                            }
                            haulPart = $"  |  <color=#55EE99>Haul → {MushProtocol.EscapeUnityRichText(haulDest.PortLabel)} (do not sell here{topupSuffix})</color>{restockDeskSuffix}";
                        }
                        else if (showMissingDeskWayfinder)
                        {
                            haulPart = $"  |  <color=#FFCC66>Not listed here — try {MushProtocol.EscapeUnityRichText(missingDeskLabel)}</color>";
                        }
                        else if (tradedElsewhere)
                        {
                            var objective = d.questNeed.Step.Objective;
                            haulPart = $"  |  <color=#FFCC66>{(d.questNeed.WantsBuy ? "Bought" : "Sold")} at {MushProtocol.EscapeUnityRichText(TacSimReference.PortName(countsElsewhere ? objective.Market : objective.Origin))}</color>";
                        }
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        string secPart = secondaryReadyQuest != null
                            ? $"  |  <color=#55EE99><b>[? READY HERE]</b> {MushProtocol.EscapeUnityRichText(secondaryReadyQuest.Title)}</color>"
                            : string.Empty;
                        // What is in the way of the purchase takes the place of the rest: the strip has two lines.
                        string inTheWay = d.questNeed.InTheWay(_boundTradeState);
                        string rest = inTheWay.Length > 0
                            ? $"  |  <color=#FFAA55>{MushProtocol.EscapeUnityRichText(inTheWay)}</color>"
                            : $"  <color=#BBD4E6>— {MushProtocol.EscapeUnityRichText(d.questNeed.QuestTitle)}</color>{holdPart}{extraPart}{haulPart}{stepSuffix}{secPart}";
                        _exchangeQuestBannerText.text = $"<color=#FFDD44>[QUEST]</color> {verb} <b>{d.questNeed.TargetQuantity}</b> × <b>{MushProtocol.EscapeUnityRichText(itemLabel)}</b>{rest}";
                    }
                    DrawQuestQuantityButton(d.questNeed);
                }
                else if (d.hasRefitPrep)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(false);
                    bool showRefitJump = d.refitReadiness.Ready;
                    if (d.refitReadiness.Ready)
                        exchangeBannerBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                    _exchangeJumpMode = showRefitJump ? ExchangeQuestJumpMode.RefitYard : ExchangeQuestJumpMode.Sail;
                    if (_exchangeSailJumpBtn != null)
                    {
                        _exchangeSailJumpBtn.gameObject.SetActive(showRefitJump);
                        SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 3f), new Vector2(-6f, -3f));
                    }
                    if (showRefitJump && _exchangeSailJumpBtnLbl != null)
                        _exchangeSailJumpBtnLbl.text = "SHOW THE CO-OP YARD";
                    if (!d.refitReadiness.Ready && _boundTradeState != null && _boundTradeState.IsShipDockedHere && _exchangeRefitClearBtn != null)
                    {
                        for (int bIdx = 0; bIdx < _boundTradeState.Listings.Count; bIdx++)
                        {
                            var cand = _boundTradeState.Listings[bIdx];
                            if (!IsRefitClearBid(cand, d.refitReadiness) || !cand.IsFunded || cand.Quantity <= 0)
                                continue;
                            int sellQty = Mathf.Min(_boundTradeState.SellableInto(cand) ?? 0, cand.Quantity);
                            if (sellQty <= 0) continue;
                            _exchangeRefitClearRow = cand;
                            _exchangeRefitClearQty = sellQty;
                            long unitMinor = cand.UnitPriceMinor > 0 ? cand.UnitPriceMinor : (long)Math.Round(cand.UnitPriceMajor * 100m);
                            string itemShort = (cand.ItemName ?? cand.GoodCode ?? "LOT").ToUpperInvariant();
                            string revSuffix = unitMinor > 0 ? $" (+{(unitMinor * (long)sellQty / 100.0):0}cr)" : string.Empty;
                            if (_exchangeRefitClearBtnLbl != null)
                                _exchangeRefitClearBtnLbl.text = $"SELL {sellQty} {itemShort}{revSuffix}";
                            _exchangeRefitClearBtn.gameObject.SetActive(true);
                            break;
                        }
                    }
                    bool hasDirectRefitClear = _exchangeRefitClearBtn != null && _exchangeRefitClearBtn.gameObject.activeSelf;
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(showRefitJump ? -184f : (hasDirectRefitClear ? -244f : -12f), 0f));
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        if (d.refitReadiness.Ready)
                        {
                            _exchangeQuestBannerText.text = $"<color=#FFDD44>[QUEST]</color> <color=#55EE99><b>[REFIT HOLD CLEAR]</b></color> Cargo empty. The Co-op's yard says whether it refits her now.{stepSuffix}";
                        }
                        else
                        {
                            string rem = $"Cargo {d.refitReadiness.CargoTonnes}t";
                            _exchangeQuestBannerText.text = $"<color=#FFDD44>[QUEST]</color> <b>[REFIT PREP] EMPTY HOLD BEFORE REFIT</b> — {rem} remaining (tank & stores OK) · Sell stowed lots below before +coop/refit prospector{stepSuffix}";
                        }
                    }
                }
                else if (d.hasPreExpRestock)
                {
                    DrawQuestQuantityButton(preExpRestock);
                    if (_exchangeSailJumpBtn != null)
                        _exchangeSailJumpBtn.gameObject.SetActive(false);
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(-176f, 0f));
                        string itemLabel = preExpRestock.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                        string deskSuffix = !hasRestockAskHere && !string.IsNullOrEmpty(preExpRestock.RoomName)
                            ? $" at {MushProtocol.EscapeUnityRichText(preExpRestock.RoomName)}"
                            : string.Empty;
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        _exchangeQuestBannerText.text = $"<color=#FFDD44><b>[RESTOCK]</b></color> BUY <b>{MushProtocol.EscapeUnityRichText(itemLabel)}</b>  <color=#BBD4E6>— {MushProtocol.EscapeUnityRichText(preExpRestock.QuestTitle)} · Top up before surface expedition{deskSuffix}</color>{stepSuffix}";
                    }
                }
                else if (hasRigRecovery)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(false);
                    _exchangeJumpMode = ExchangeQuestJumpMode.RecoverRig;
                    exchangeBannerBg = new Color(0.34f, 0.10f, 0.10f, 0.96f);
                    exchangeJumpBtnBg = new Color(0.68f, 0.22f, 0.20f);
                    if (_exchangeSailJumpBtn != null)
                    {
                        _exchangeSailJumpBtn.gameObject.SetActive(true);
                        SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 3f), new Vector2(-6f, -3f));
                    }
                    if (_exchangeSailJumpBtnLbl != null)
                        _exchangeSailJumpBtnLbl.text = "RECOVER RIG";
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(-184f, 0f));
                        string oreName = QuestJournal != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var qm) && !string.IsNullOrEmpty(qm.TargetOreSlug)
                            ? qm.TargetOreSlug.Replace('_', ' ')
                            : "ore";
                        string stepTag = ResolveActiveQuestStepTag();
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FF9988>{stepTag}</color>";
                        _exchangeQuestBannerText.text = $"<color=#FF7766><b>[RECOVER RIG FIRST]</b></color> Stow mined <b>{MushProtocol.EscapeUnityRichText(oreName)}</b> before turn-in ({TacSimRecoverRig.Command}){stepSuffix}";
                    }
                }
                else if (hasReadyTurnIn)
                {
                    if (_exchangeQuestQtyBtn != null)
                        _exchangeQuestQtyBtn.gameObject.SetActive(false);
                    bool canFinishHere = readyQuest.CanFinishNow && !string.IsNullOrEmpty(readyQuest.FinishCmd);
                    if (canFinishHere)
                        exchangeBannerBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                    _exchangeJumpMode = canFinishHere ? ExchangeQuestJumpMode.TurnInNow : ExchangeQuestJumpMode.TurnInWayfinder;
                    _exchangeTurnInCmd = canFinishHere ? readyQuest.FinishCmd : string.Empty;
                    if (_exchangeSailJumpBtn != null)
                    {
                        _exchangeSailJumpBtn.gameObject.SetActive(true);
                        SetRect(_exchangeSailJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 3f), new Vector2(-6f, -3f));
                    }
                    if (_exchangeSailJumpBtnLbl != null)
                        _exchangeSailJumpBtnLbl.text = canFinishHere ? "TURN IN (?)" : "WAYFINDER";
                    if (_exchangeQuestBannerText != null)
                    {
                        SetRect(_exchangeQuestBannerText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(-184f, 0f));
                        string stepTag;
                        if (isSecondaryReady)
                        {
                            int secStep = TacSimQuestJournal.GuidedStepNumber(readyQuest.Key);
                            stepTag = TacSimQuestJournal.StepTag(secStep);
                        }
                        else
                        {
                            stepTag = ResolveActiveQuestStepTag();
                        }
                        string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" <color=#FFDD44>{stepTag}</color>";
                        string safeTitle = MushProtocol.EscapeUnityRichText(readyQuest.Title);
                        string safeNpc = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(readyQuest.TurnInName) ? "quest contact" : readyQuest.TurnInName);
                        if (canFinishHere)
                        {
                            _exchangeQuestBannerText.text = $"<color=#55EE99><b>[QUEST READY]</b></color> <b>{safeTitle}</b>  <color=#BBD4E6>— Ready to turn in to {safeNpc} here</color>{stepSuffix}";
                        }
                        else
                        {
                            string roomPart = string.IsNullOrEmpty(readyQuest.NextRoomName)
                                ? string.Empty
                                : $" ({MushProtocol.EscapeUnityRichText(readyQuest.NextRoomName)})";
                            _exchangeQuestBannerText.text = $"<color=#FFDD44><b>[QUEST READY]</b></color> <b>{safeTitle}</b>  <color=#BBD4E6>— Return to {safeNpc}{roomPart}</color>{stepSuffix}";
                        }
                    }
                }
                else if (_exchangeSailJumpBtn != null)
                {
                    _exchangeSailJumpBtn.gameObject.SetActive(false);
                }
                if (_exchangeQuestBannerImg != null)
                    _exchangeQuestBannerImg.color = exchangeBannerBg;
                if (_exchangeSailJumpBtn != null)
                {
                    var jImg = _exchangeSailJumpBtn.GetComponent<Image>();
                    if (jImg != null) jImg.color = exchangeJumpBtnBg;
                }
            }
        }

        partial void DrawOldTopUp(BoardDraw d)
        {
            // Wave 174: 1-click `[ROUTE TOP-UP]` fuel & provisions banner from live sky.chart
            // (suppressed during Step 2 Refit hold-clearing, which requires empty cargo & 0 stores)
            _hasExchangeRouteTopUpPlan = false;
            _exchangeRouteTopUpPlan = default;
            ResolveExchangeRouteNeeds(out _, out string routeDestLabel, out d.needFuelT, out d.needStoresD);
            if (!d.hasRefitPrep && _boundTradeState != null && _exchangeRouteTopUpBanner != null &&
                (d.needFuelT > 0 || d.needStoresD > 0))
            {
                if (_boundTradeState.TryComputeRouteSupplyTopUps(d.needFuelT, d.needStoresD, routeDestLabel, out var topUpPlan))
                {
                    _hasExchangeRouteTopUpPlan = true;
                    _exchangeRouteTopUpPlan = topUpPlan;
                    var tsb = new StringBuilder(160);
                    tsb.Append("<color=#4CE0FF><b>[ROUTE TOP-UP]</b></color> <b>")
                       .Append(MushProtocol.EscapeUnityRichText(topUpPlan.DestinationLabel))
                       .Append(":</b> ");
                    if (topUpPlan.HasFuel)
                    {
                        tsb.Append($"Fuel {topUpPlan.Fuel.HaveQuantity}/{topUpPlan.Fuel.NeedQuantity}t (+{topUpPlan.Fuel.BuyQuantity}t)");
                    }
                    if (topUpPlan.HasFuel && topUpPlan.HasStores)
                        tsb.Append(" · ");
                    if (topUpPlan.HasStores)
                    {
                        tsb.Append($"Stores {topUpPlan.Stores.HaveQuantity}/{topUpPlan.Stores.NeedQuantity}d (+{topUpPlan.Stores.BuyQuantity}d)");
                    }
                    if (_exchangeRouteTopUpText != null)
                        _exchangeRouteTopUpText.text = tsb.ToString();

                    float rightEdge = -6f;
                    bool bothShown = topUpPlan.HasFuel && topUpPlan.HasStores;
                    if (_exchangeRouteTopUpStoresBtn != null)
                    {
                        _exchangeRouteTopUpStoresBtn.gameObject.SetActive(topUpPlan.HasStores);
                        if (topUpPlan.HasStores)
                        {
                            float w = bothShown ? 148f : 236f;
                            SetRect(_exchangeRouteTopUpStoresBtn.GetComponent<RectTransform>(),
                                new Vector2(1f, 0f), new Vector2(1f, 1f),
                                new Vector2(rightEdge - w, 3f), new Vector2(rightEdge, -3f));
                            if (_exchangeRouteTopUpStoresBtnLbl != null)
                            {
                                _exchangeRouteTopUpStoresBtnLbl.text = bothShown
                                    ? $"Stores +{topUpPlan.Stores.BuyQuantity}d ({topUpPlan.Stores.CostMinor / 100.0:0.00}cr)"
                                    : $"Top Up +{topUpPlan.Stores.BuyQuantity}d Stores ({topUpPlan.Stores.CostMinor / 100.0:0.00}cr)";
                                DrawSpending(_exchangeRouteTopUpStoresBtnLbl, TopUpBuys(topUpPlan, false, true), topUpPlan.Stores.CostMinor);
                            }
                            rightEdge -= (w + 6f);
                        }
                    }
                    if (_exchangeRouteTopUpFuelBtn != null)
                    {
                        _exchangeRouteTopUpFuelBtn.gameObject.SetActive(topUpPlan.HasFuel);
                        if (topUpPlan.HasFuel)
                        {
                            float w = bothShown ? 148f : 236f;
                            SetRect(_exchangeRouteTopUpFuelBtn.GetComponent<RectTransform>(),
                                new Vector2(1f, 0f), new Vector2(1f, 1f),
                                new Vector2(rightEdge - w, 3f), new Vector2(rightEdge, -3f));
                            if (_exchangeRouteTopUpFuelBtnLbl != null)
                            {
                                _exchangeRouteTopUpFuelBtnLbl.text = bothShown
                                    ? $"Fuel +{topUpPlan.Fuel.BuyQuantity}t ({topUpPlan.Fuel.CostMinor / 100.0:0.00}cr)"
                                    : $"Top Up +{topUpPlan.Fuel.BuyQuantity}t Fuel ({topUpPlan.Fuel.CostMinor / 100.0:0.00}cr)";
                                DrawSpending(_exchangeRouteTopUpFuelBtnLbl, TopUpBuys(topUpPlan, true, false), topUpPlan.Fuel.CostMinor);
                            }
                            rightEdge -= (w + 6f);
                        }
                    }
                    if (_exchangeRouteTopUpAllBtn != null)
                    {
                        _exchangeRouteTopUpAllBtn.gameObject.SetActive(topUpPlan.CanBuyAll);
                        if (topUpPlan.CanBuyAll)
                        {
                            float w = 172f;
                            SetRect(_exchangeRouteTopUpAllBtn.GetComponent<RectTransform>(),
                                new Vector2(1f, 0f), new Vector2(1f, 1f),
                                new Vector2(rightEdge - w, 3f), new Vector2(rightEdge, -3f));
                            if (_exchangeRouteTopUpAllBtnLbl != null)
                            {
                                _exchangeRouteTopUpAllBtnLbl.text =
                                    $"Top Up All ({topUpPlan.TotalCostMinor / 100.0:0.00}cr)";
                                DrawSpending(_exchangeRouteTopUpAllBtnLbl, TopUpBuys(topUpPlan, true, true), topUpPlan.TotalCostMinor);
                            }
                            rightEdge -= (w + 6f);
                        }
                    }
                    if (_exchangeRouteTopUpText != null)
                    {
                        SetRect(_exchangeRouteTopUpText.rectTransform, Vector2.zero, Vector2.one,
                            new Vector2(12f, 0f), new Vector2(rightEdge - 4f, 0f));
                    }
                    if (_exchangeRouteTopUpBannerRt != null)
                    {
                        _exchangeRouteTopUpBannerRt.offsetMax = new Vector2(0f, d.bannerCursorTop);
                        _exchangeRouteTopUpBannerRt.offsetMin = new Vector2(0f, d.bannerCursorTop - 32f);
                    }
                    d.bannerCursorTop -= 36f;
                }
            }
            if (_exchangeRouteTopUpBanner != null)
                _exchangeRouteTopUpBanner.SetActive(_hasExchangeRouteTopUpPlan);
        }

        partial void DrawOldLoad(BoardDraw d)
        {
            // Wave 171: Update fuel-safe profitable corridor cargo loader banner (suppressed during Step 2 Refit hold-clearing,
            // and while the quest needs the hold for what it trades here)
            _hasExchangeProfitLoadPlan = false;
            _exchangeProfitLoadPlan = default;
            if (!d.hasRefitPrep && !d.questTradesHere && _boundTradeState != null && _exchangeProfitLoadBanner != null)
            {
                long reserveMinor = _boundTradeState.EstimateRouteSupplyReserveMinor(d.needFuelT, d.needStoresD);

                if (_boundTradeState.TryComputeProfitableCorridorLoad(reserveMinor, out var profitPlan) && (d.shop == null || profitPlan.Ask.Shop == d.shop.Id))
                {
                    _hasExchangeProfitLoadPlan = true;
                    _exchangeProfitLoadPlan = profitPlan;
                    long estProfitCr = profitPlan.EstimatedProfitMinor / 100;
                    string itemShort = string.IsNullOrEmpty(profitPlan.Ask.ItemName)
                        ? profitPlan.Ask.GoodCode
                        : profitPlan.Ask.ItemName;
                    string reserveNote = profitPlan.ReservedFuelMinor > 0
                        ? $" · reserving {profitPlan.ReservedFuelMinor / 100}cr for fuel/stores"
                        : string.Empty;
                    if (_exchangeProfitLoadText != null)
                    {
                        string badge = profitPlan.IsBulletinBacked ? "[BULLETIN TRADE RUN]" : "[CORRIDOR CARGO]";
                        string bidNote = profitPlan.IsBulletinBacked && profitPlan.RemoteUnitBidMinor > 0
                            ? $" @ {profitPlan.RemoteUnitBidMinor / 100.0:0}cr bid"
                            : string.Empty;
                        _exchangeProfitLoadText.text =
                            $"<color=#55EE99><b>{badge}</b></color> <b>{profitPlan.Quantity} {MushProtocol.EscapeUnityRichText(itemShort)}</b> → {MushProtocol.EscapeUnityRichText(profitPlan.DestinationLabel)}{bidNote}  <color=#FFEE88>(Est. +{estProfitCr}cr over cost, before fuel{reserveNote})</color>";
                    }
                    if (_exchangeProfitPlotBtnLbl != null)
                    {
                        string destBtnTag = !string.IsNullOrEmpty(profitPlan.DestinationPortId)
                            ? profitPlan.DestinationPortId.ToUpperInvariant()
                            : "ROUTE";
                        _exchangeProfitPlotBtnLbl.text = $"PLOT → {destBtnTag}";
                    }
                    if (_exchangeProfitLoadBtnLbl != null)
                    {
                        _exchangeProfitLoadBtnLbl.text =
                            $"LOAD {profitPlan.Quantity} {itemShort.ToUpperInvariant()} ({profitPlan.TotalCostMinor / 100.0:0.00}cr)";
                        DrawSpending(_exchangeProfitLoadBtnLbl, new List<string> { ProfitLoadBuy() }, profitPlan.TotalCostMinor);
                    }
                    if (_exchangeProfitLoadBannerRt != null)
                    {
                        _exchangeProfitLoadBannerRt.offsetMax = new Vector2(0f, d.bannerCursorTop);
                        _exchangeProfitLoadBannerRt.offsetMin = new Vector2(0f, d.bannerCursorTop - 32f);
                    }
                    d.bannerCursorTop -= 36f;
                }
            }
            if (_exchangeProfitLoadBanner != null)
                _exchangeProfitLoadBanner.SetActive(_hasExchangeProfitLoadPlan);
            if (_exchangeProfitLoopBtn != null)
                _exchangeProfitLoopBtn.gameObject.SetActive(_hasExchangeProfitLoadPlan && _boundTradeState.Passages.CanClearFor(_exchangeProfitLoadPlan.DestinationPortId));
        }
    }
}
