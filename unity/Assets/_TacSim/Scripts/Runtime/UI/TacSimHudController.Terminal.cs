using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The trade terminal: the window, its head and its tabs, the shop that is open, and its help page.</summary>
    public sealed partial class TacSimHudController
    {
        // Slice 1C: Visual Commodity Exchange, Dual Hold Bars & Sailing Plan Terminal
        private GameObject _tradePanel;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;
        private bool _tradeSailingTabActive;
        private Text _tradeHeaderText;
        private Text _tradeCreditsText;
        private Image _massBarFill;
        private Text _massBarLabel;
        private Image _volBarFill;
        private Text _volBarLabel;
        private Image _tankBarFill;
        private Text _tankBarLabel;
        private Image _storesBarFill;
        private Text _storesBarLabel;
        private GameObject _exchangeTabBody;
        private GameObject _sailingTabBody;
        private readonly List<Image> _tradeTabBtnImages = new List<Image>();
        private Text _tradeHelpBtnLabel;
        private GameObject _tradeHelpView;
        private Text _tradeHelpTitle;
        private ScrollRect _tradeHelpScroll;
        private bool _askingForTradeHelp;
        private const int MaxTabEchoLines = 64;
        private readonly Dictionary<TradeTerminalTab, List<string>> _tabEchoLines = new Dictionary<TradeTerminalTab, List<string>>
        {
            { TradeTerminalTab.Exchange, new List<string>() },
            { TradeTerminalTab.History, new List<string>() },
            { TradeTerminalTab.Jobs, new List<string>() },
            { TradeTerminalTab.Industry, new List<string>() },
            { TradeTerminalTab.Sailing, new List<string>() },
        };
        /// <summary>The shop that was listed before the whole port.</summary>
        private string _lastShopId;
        /// <summary>The title of the window when it is about no single shop.</summary>
        private string _tradeTitle = "CERES PORT EXCHANGE & SHIP LOGISTICS";
        public string TradeTitleSnapshot => _tradeHeaderText != null ? _tradeHeaderText.text : string.Empty;
        /// <summary>The second press of every button here that spends or ends something. Closing the trade window drops it.</summary>
        private TacSimSecondPress _twiceHere;
        private TacSimSecondPress _twice => _twiceHere ??= new TacSimSecondPress(() => IsTradePanelOpen);

        internal void CloseTradeTerminal()
        {
            _tradePanel.SetActive(false);
            EconomyPanels?.DisarmConfirm();
            _twice.Disarm();
            EconomyPanels?.BatchQueue.Stop("The window closed.");
            BatchQueue.Stop("The window closed.");
        }

        /// <summary>She has left, and the sailing desk would stand before the view of it.</summary>
        internal void CloseSailingDesk()
        {
            if (IsTradePanelOpen && ActiveTradeTab == TradeTerminalTab.Sailing) CloseTradeTerminal();
        }

        /// <summary>Opens the claims of the player, where a block is staked, renewed and given up.</summary>
        internal void OpenClaims()
        {
            GroundChart.SetOpen(true);
            GroundChart.SetClaimsPaneOpen(true);
        }

        /// <summary>The help page of the trade terminal. It lies over the open tab until it is closed.</summary>
        private void BuildTradeHelpView()
        {
            _tradeHelpView = CreatePanel(_tradePanel.transform, "TradeHelpView", Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -152f), new Color(0.03f, 0.07f, 0.12f, 1f));
            _tradeHelpTitle = CreateText(_tradeHelpView.transform, string.Empty, 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.92f, 1f));
            SetRect(_tradeHelpTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -34f), new Vector2(-130f, -2f));
            var closeBtn = CreateButton(_tradeHelpView.transform, "CLOSE HELP", new Color(0.45f, 0.16f, 0.18f), () => _tradeHelpView.SetActive(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-122f, -34f), new Vector2(-4f, -2f));

            var viewport = CreatePanel(_tradeHelpView.transform, "TradeHelpViewport", Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -38f), new Color(0.02f, 0.05f, 0.09f, 0.85f));
            viewport.AddComponent<RectMask2D>();
            _tradeHelpScroll = TacSimScroll.AddTo(viewport);
            var content = new GameObject("TradeHelpContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            var contentRt = content.GetComponent<RectTransform>();
            contentRt.pivot = new Vector2(0.5f, 1f);
            SetRect(contentRt, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            var vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.padding = new RectOffset(12, 12, 8, 8);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _tradeHelpScroll.viewport = viewport.GetComponent<RectTransform>();
            _tradeHelpScroll.content = contentRt;
            _tradeHelpScroll.horizontal = false;
            _tradeHelpScroll.movementType = ScrollRect.MovementType.Clamped;
            _tradeHelpScroll.scrollSensitivity = 36f;
            _tradeHelpView.SetActive(false);
        }

        /// <summary>
        /// Shows a help page if this line is one and the trade terminal is open. `help` sends a page as one line
        /// with headings in it, right after a line with its title. The page never goes into the tab's log, which is
        /// short.
        /// </summary>
        public bool TryShowTradeHelp(string plainLine)
        {
            if (_tradePanel == null || !_tradePanel.activeSelf || plainLine == null ||
                plainLine.IndexOf("\n## ", StringComparison.Ordinal) < 0)
                return false;
            var tabLines = _tabEchoLines[ActiveTradeTab];
            int last = tabLines.Count - 1;
            _tradeHelpTitle.text = last >= 0 ? TacSimEconomyPanels.StripRichTags(tabLines[last]) : string.Empty;
            if (last >= 0) tabLines.RemoveAt(last);
            ShowTabLines(tabLines);

            // One text for each section: Unity cuts a single text at about 16,000 characters.
            var content = _tradeHelpScroll.content;
            for (int i = content.childCount - 1; i >= 0; i--)
                DestroySafe(content.GetChild(i).gameObject);
            foreach (string section in TacSimHelpText.Sections(plainLine))
            {
                var text = CreateText(content, section, 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.93f, 0.97f));
                text.supportRichText = true;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Overflow;
            }
            _tradeHelpView.SetActive(true);
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            _tradeHelpScroll.verticalNormalizedPosition = 1f;
            return true;
        }

        private void BuildGaugeCell(Transform strip, int index, string title, string initialVal, Color barColor, out Image fillImg, out Text valText)
        {
            float a0 = index * 0.25f;
            float a1 = (index + 1) * 0.25f;
            var cell = CreatePanel(strip, $"Gauge_{title}", new Vector2(a0, 0f), new Vector2(a1, 1f), new Vector2(8f, 6f), new Vector2(-8f, -6f), Color.clear);

            var hdr = CreateText(cell.transform, title, 11, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.68f, 0.82f, 0.92f));
            SetRect(hdr.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.52f, 1f), Vector2.zero, Vector2.zero);

            valText = CreateText(cell.transform, initialVal, 12, FontStyle.Bold, TextAnchor.UpperRight, Color.white);
            SetRect(valText.rectTransform, new Vector2(0.48f, 0.5f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

            var track = CreatePanel(cell.transform, "BarTrack", new Vector2(0f, 0f), new Vector2(1f, 0.42f), new Vector2(0f, 2f), new Vector2(0f, -2f), new Color(0.08f, 0.14f, 0.20f, 1f));
            var fillGo = CreatePanel(track.transform, "BarFill", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, barColor);
            fillImg = fillGo.GetComponent<Image>();
        }

        public bool IsTradePanelOpen => _tradePanel != null && _tradePanel.activeSelf;

        /// <param name="shopId">The shop whose rows the board lists, or null for the whole port.</param>
        public void OpenTradeAndSailingModal(string header, bool openSailingTab, string shopId = null)
        {
            if (_tradePanel == null) return;
            CloseDetailModal();
            _tradePanel.SetActive(true);
            _tradePanel.transform.SetAsLastSibling();
            TakeShop(header, shopId);
            ShowBoard(ExchangeListingFilter.All);
            _presetPressedFor = null;
            if (!openSailingTab && _boundTradeState != null && QuestJournal != null &&
                TryResolveShopNeed(out var qNeed, out _) &&
                qNeed.WantsBuy && qNeed.TargetQuantity > 0)
            {
                SelectCustomTradeQuantity(Mathf.Max(1, QuestQuantityHere(qNeed)));
            }
            SwitchTradeTab(openSailingTab);
            RefreshTradeTerminal();
            if (!openSailingTab && _listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// Opens the Exchange directly from a vendor NPC interaction, pre-filtering to BUY/SELL
        /// and pre-selecting the exact needed lot quantity so the player hits BUY once and is done.
        /// </summary>
        /// <param name="shopId">The shop whose rows the board lists, or null for the whole port.</param>
        public void OpenVendorShopModal(string vendorHeader, ExchangeListingFilter defaultFilter, int suggestedQty = 0, string shopId = null)
        {
            if (_tradePanel == null) return;
            CloseDetailModal();
            _tradePanel.SetActive(true);
            _tradePanel.transform.SetAsLastSibling();
            TakeShop(vendorHeader, shopId);
            // First the board, which forgets the port where it was open before.
            ShowBoard(defaultFilter);
            _presetPressedFor = null;
            if (suggestedQty > 0)
                SelectCustomTradeQuantity(suggestedQty);
            SwitchTradeTab(sailingTab: false);
            RefreshTradeTerminal();
            if (_listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        private void TakeShop(string title, string shopId)
        {
            if (!string.IsNullOrEmpty(title)) _tradeTitle = title;
            _lastShopId = null;
            if (_boundTradeState != null) _boundTradeState.OpenShopId = shopId;
            RefreshTradeTitle();
        }

        private void RefreshTradeTitle()
        {
            if (_tradeHeaderText == null) return;
            var shop = ActiveTradeTab == TradeTerminalTab.Exchange ? _boundTradeState?.OpenShop : null;
            _tradeHeaderText.text = shop != null ? MushProtocol.EscapeUnityRichText(shop.Title) : _tradeTitle;
        }

        /// <summary>Lists the rows of one shop, or those of the whole port for null.</summary>
        public void ShowShop(string shopId)
        {
            if (_boundTradeState == null) return;
            if (_boundTradeState.OpenShop != null) _lastShopId = _boundTradeState.OpenShopId;
            _boundTradeState.OpenShopId = shopId;
            _twice.Disarm();
            ShowBoard(ExchangeListingFilter.All);
        }

        /// <summary>The shop that the one button leads to from the whole port, or null when there is none to go to.</summary>
        private TacSimShop ShopToReturnTo() => _boundTradeState.ShopNamed(_lastShopId ?? PickShop());

        private void SwitchShopAndPort() => ShowShop(_boundTradeState?.OpenShop != null ? null : ShopToReturnTo()?.Id);

        /// <summary>
        /// The shop for a button that belongs to no keeper: the one that trades what the quest wants, or the only one whose keeper
        /// stands in this room, or null for the whole port.
        /// </summary>
        public string PickShop()
        {
            if (_boundTradeState == null) return null;
            var quests = QuestRow(null);
            if (quests != null) return quests.Shop;
            var here = _boundTradeState.Shops.Where(shop => shop.RoomEntries.Count > 0 && shop.RoomEntries[0] == _lastQuickActionKey).ToList();
            return here.Count == 1 ? here[0].Id : null;
        }

        /// <summary>The shops that a person keeps, the one with the quest's good first.</summary>
        public List<TacSimShop> ShopsOfKeeper(string npcId) => _boundTradeState == null || string.IsNullOrEmpty(npcId)
            ? new List<TacSimShop>()
            : _boundTradeState.Shops.Where(shop => shop.KeeperId == npcId).OrderBy(shop => QuestRow(shop.Id)?.Shop == shop.Id ? 0 : 1).ToList();

        private void SwitchTradeTab(bool sailingTab)
        {
            SwitchTradeTerminalTab(sailingTab ? TradeTerminalTab.Sailing : TradeTerminalTab.Exchange, autoQuery: false);
        }

        private string ResolveActiveQuestStepTag()
        {
            if (QuestJournal == null) return string.Empty;
            var tracked = QuestJournal.GetTrackedActiveQuest();
            int step = tracked != null ? TacSimQuestJournal.GuidedStepNumber(tracked.Key) : 0;
            if (step <= 0 && QuestJournal.TryGetNextGuidedOffer(out var nextOffer))
                step = nextOffer.Step;
            return TacSimQuestJournal.StepTag(step);
        }

        private void RefreshEconomyPanelsQuestGuidance()
        {
            if (EconomyPanels == null || QuestJournal == null) return;
            EconomyPanels.FollowWorksStep(QuestJournal.TrackedWorksStep);
            string tradeSlug = string.Empty;
            string tradeTitle = string.Empty;
            if (QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var need, out _))
            {
                tradeSlug = need.CommoditySlug;
                tradeTitle = need.QuestTitle;
            }
            string coopLabel = string.Empty;
            string coopCmd = string.Empty;
            string refitSummary = string.Empty;
            bool refitReady = false;
            var active = QuestJournal.GetTrackedActiveQuest();
            if (active != null &&
                QuestJournal.TryGetSuggestedCommand(active, out string sugLbl, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                coopLabel = sugLbl;
                coopCmd = sugCmd;
                QuestJournal.TryGetQuestHoldReadinessSummary(active, out refitSummary, out refitReady);
            }
            bool hasMining = QuestJournal.TryGetActiveSurfaceMiningStatus(out var miningStatus);
            bool needsRigRecovery = active != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(active, out string activeHoldSummary, out _) &&
                activeHoldSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            string recoverRigSummary = string.Empty;
            if (needsRigRecovery)
            {
                string oreName = hasMining && !string.IsNullOrEmpty(miningStatus.TargetOreSlug)
                    ? miningStatus.TargetOreSlug.Replace('_', ' ')
                    : "ore";
                recoverRigSummary = $"[RECOVER RIG FIRST] Stow mined {oreName} before turn-in ({TacSimRecoverRig.Command})";
            }
            string destPortLabel = QuestJournal.TryGetActiveDestinationPort(out var destHint)
                ? destHint.PortLabel
                : string.Empty;
            string readyTurnInSummary = string.Empty;
            string readyTurnInCommand = string.Empty;
            bool readyTurnInWayfinder = false;
            string readyTurnInStepTag = null;
            if (!needsRigRecovery && string.IsNullOrEmpty(coopCmd) && active != null && (active.CanFinishNow || active.ReadyToFinish))
            {
                string npcName = string.IsNullOrEmpty(active.TurnInName) ? "quest contact" : active.TurnInName;
                if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
                {
                    readyTurnInSummary = $"[QUEST READY] {active.Title} — Ready to turn in to {npcName} here";
                    readyTurnInCommand = active.FinishCmd;
                }
                else
                {
                    string roomPart = string.IsNullOrEmpty(active.NextRoomName) ? string.Empty : $" ({active.NextRoomName})";
                    readyTurnInSummary = $"[QUEST READY] {active.Title} — Return to {npcName}{roomPart}";
                    readyTurnInWayfinder = true;
                }
            }
            else if (!needsRigRecovery && string.IsNullOrEmpty(coopCmd))
            {
                var secReady = QuestJournal.FindSecondaryReadyTurnInQuest();
                if (secReady != null)
                {
                    string npcName = string.IsNullOrEmpty(secReady.TurnInName) ? "quest contact" : secReady.TurnInName;
                    readyTurnInSummary = $"[QUEST READY] {secReady.Title} — Ready to turn in to {npcName} here";
                    readyTurnInCommand = secReady.FinishCmd;
                    int secStep = TacSimQuestJournal.GuidedStepNumber(secReady.Key);
                    readyTurnInStepTag = TacSimQuestJournal.StepTag(secStep);
                }
            }
            bool tourMastered = QuestJournal.TryGetGuidedTourProgress(out _, out _, out _, out bool allDone) && allDone;
            EconomyPanels.ApplyQuestGuidance(
                tradeSlug,
                tradeTitle,
                coopLabel,
                coopCmd,
                refitSummary,
                refitReady,
                questDestPortLabel: destPortLabel,
                hasSurfaceMiningQuest: hasMining,
                questStepTag: ResolveActiveQuestStepTag(),
                readyTurnInSummary: readyTurnInSummary,
                readyTurnInCommand: readyTurnInCommand,
                readyTurnInWayfinder: readyTurnInWayfinder,
                guidedTourMastered: tourMastered,
                recoverRigSummary: recoverRigSummary,
                readyTurnInStepTag: readyTurnInStepTag);
        }

        private void RefreshTradeHelpLabel()
        {
            if (_tradeHelpBtnLabel != null)
                _tradeHelpBtnLabel.text = $"HELP: {TacSimEconomyPanels.HelpPageFor(ActiveTradeTab).ToUpperInvariant()}";
        }

        public void SwitchTradeTerminalTab(TradeTerminalTab tab, bool autoQuery = true)
        {
            ActiveTradeTab = tab;
            RefreshTradeTitle();
            RefreshTradeHelpLabel();
            if (_tradeHelpView != null) _tradeHelpView.SetActive(false);
            _tradeSailingTabActive = tab == TradeTerminalTab.Sailing;
            EconomyPanels?.DisarmConfirm();
            _twice.Disarm();
            RefreshEconomyPanelsQuestGuidance();
            if (_exchangeTabBody != null) _exchangeTabBody.SetActive(tab == TradeTerminalTab.Exchange);
            if (EconomyPanels?.HistoryTabBody != null) EconomyPanels.HistoryTabBody.SetActive(tab == TradeTerminalTab.History);
            if (EconomyPanels?.JobsTabBody != null) EconomyPanels.JobsTabBody.SetActive(tab == TradeTerminalTab.Jobs);
            if (EconomyPanels?.IndustryTabBody != null) EconomyPanels.IndustryTabBody.SetActive(tab == TradeTerminalTab.Industry);
            if (_sailingTabBody != null) _sailingTabBody.SetActive(tab == TradeTerminalTab.Sailing);

            for (int i = 0; i < _tradeTabBtnImages.Count; i++)
            {
                if (_tradeTabBtnImages[i] == null) continue;
                _tradeTabBtnImages[i].color = ((int)tab == i)
                    ? new Color(0.20f, 0.58f, 0.74f, 1f)
                    : new Color(0.11f, 0.22f, 0.32f, 0.9f);
            }

            if (autoQuery)
            {
                if (tab == TradeTerminalTab.History)
                    EconomyPanels?.SelectQuestHistoryCommodityIfAvailable();
            }

            if (tab == TradeTerminalTab.History || tab == TradeTerminalTab.Jobs || tab == TradeTerminalTab.Industry)
            {
                EconomyPanels?.ShowTabLog(tab, _tabEchoLines[tab]);
                if (tab == TradeTerminalTab.History)
                    EconomyPanels?.RefreshHistoryLiveStrip(_boundTradeState);
                else if (tab == TradeTerminalTab.Jobs)
                    EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
                else if (tab == TradeTerminalTab.Industry)
                    EconomyPanels?.RefreshIndustryMarginStrip(_boundTradeState);
            }
            else if (tab == TradeTerminalTab.Sailing)
            {
                if (TryResolveSailingQuestDestination(out var sailingHint))
                {
                    if (_boundTradeState != null && _boundTradeState.Passages.CanClearFor(sailingHint.PortId))
                        SelectDestinationPort(sailingHint.PortId);
                }
                RefreshSailingQuestGuidance();
                RefreshSailingOutputBox();
            }
            if (tab == TradeTerminalTab.Exchange)
                _lastListingsSignature = null;
            RefreshTradeTerminal();
            if (tab == TradeTerminalTab.Exchange && _listingsScrollRect != null)
                _listingsScrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// The advisor names these commands on its buttons. Their desks read the feeds now, so the button opens the desk and sends
        /// nothing.
        /// </summary>
        private bool ShowMovedDesk(string command)
        {
            var words = (command ?? string.Empty).Split(' ');
            switch (words[0])
            {
                case "+debts":
                case "+market/mine":
                case "+market/orders":
                    break;
                case "+market/history":
                case "+market/depth":
                    if (words.Length < 2) return false;
                    EconomyPanels.SelectDepthVenue(words.Length > 2 && words[2].StartsWith("market=", StringComparison.Ordinal) ? words[2].Substring(7) : string.Empty);
                    EconomyPanels.ShowGood(words[1].StartsWith("tacsim:", StringComparison.Ordinal) ? words[1].Substring(7) : words[1]);
                    break;
                default:
                    return false;
            }
            SwitchTradeTerminalTab(TradeTerminalTab.History, autoQuery: false);
            return true;
        }

        public void JumpFromHistoryToExchange(string goodCode, bool preferSellBids = false)
        {
            string normalized = (goodCode ?? string.Empty).Trim();
            _exchangeOnlyInHold = false;
            _exchangeOnlyProfitable = false;
            _exchangeSpreadsFromHereOnly = false;
            RefreshExchangeQuickFilterVisuals();
            ShowShop(null);
            SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
            SelectExchangeListingFilter(preferSellBids ? ExchangeListingFilter.SellBids : ExchangeListingFilter.BuyAsks);
            SetExchangeSearchQuery(normalized);
        }

        public string TradeStowageQuestSummarySnapshot { get; private set; } = string.Empty;

        public void RefreshTradeTerminal()
        {
            RefreshTopBarShipVitals();
            RefreshEconomyPanelsQuestGuidance();
            EconomyPanels?.RefreshHistoryLiveStrip(_boundTradeState);
            EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
            EconomyPanels?.RefreshIndustryMarginStrip(_boundTradeState);
            EconomyPanels?.RefreshIndustryCards();
            if (EconomyPanels != null && EconomyPanels.IsPersonalBidOpen) EconomyPanels.RefreshPersonalBidEscrowPreview();
            RefreshSailingLegPreview();
            if (_quickActionsContainer != null &&
                _lastQuickActionKey != null &&
                _lastQuickActionSeated.HasValue)
            {
                ComputeStep6MiningReadiness(out bool curNeedsRec, out bool curOreReady);
                ComputeOriginPortDockedQuickActionState(out bool curRestockBlocked, out bool curDockedBeforeSurf, out var curStepAshore);
                ComputeBerthBoardingReadiness(
                    _lastQuickActionKey,
                    out bool curBerthLowSupplies,
                    out bool curBerthLowFuel,
                    out bool curBerthReady,
                    out string curBerthSummary);
                ComputeDockedInteriorCommercialCues(
                    out int curIntSellCr,
                    out int curIntFuelAdd,
                    out int curIntStoresAdd);
                BerthBoardingSummarySnapshot = curBerthSummary;
                IsBerthLowSuppliesWarning = curBerthLowSupplies;
                if (_lastQuickActionOnPad != (_boundTradeState != null && _boundTradeState.IsOnPad) ||
                    _lastQuickActionRefitBlocked != ComputeRegistryRefitHoldBlocked() ||
                    _lastQuickActionNeedsRigRecovery != curNeedsRec ||
                    _lastQuickActionOreHoldReady != curOreReady ||
                    _lastQuickActionOriginRestockBlocked != curRestockBlocked ||
                    _lastQuickActionDockedBeforeSurface != curDockedBeforeSurf ||
                    _lastQuickActionStepAshoreReason != curStepAshore ||
                    _lastQuickActionBerthLowSupplies != curBerthLowSupplies ||
                    _lastQuickActionBerthLowFuel != curBerthLowFuel ||
                    _lastQuickActionBerthReady != curBerthReady ||
                    _lastQuickActionInteriorSellCr != curIntSellCr ||
                    _lastQuickActionInteriorFuelAdd != curIntFuelAdd ||
                    _lastQuickActionInteriorStoresAdd != curIntStoresAdd)
                {
                    RefreshContextualQuickActions(_lastQuickActionKey, _lastQuickActionSeated.Value);
                }
            }
            if (_boundTradeState == null || _tradePanel == null || !_tradePanel.activeSelf)
                return;

            if (_tradeCreditsText != null)
                _tradeCreditsText.text = $"CREDITS: {_boundTradeState.CreditsText}";

            QuestTradeNeed qNeed = default;
            List<QuestTradeNeed> qNeeds = null;
            bool hasQuestNeed = TryResolveShopNeed(out qNeed, out qNeeds);
            string qGaugeKind = string.Empty;
            int qCurQty = 0;
            int qTargetQty = 1;
            bool qReady = false;
            string qTagShort = " [Q]";
            if (hasQuestNeed)
            {
                qTargetQty = Mathf.Max(1, qNeed.TargetQuantity);
                qCurQty = qNeed.Aboard(_boundTradeState);
                bool qAboard = qCurQty >= qTargetQty;
                bool qUnrecorded = qAboard && qNeed.IsPurchaseOpenIn(qNeeds);
                qReady = qAboard && !qUnrecorded;
                if (qAboard) qTagShort = qReady ? " [READY]" : " [ABOARD]";
                qGaugeKind = string.Equals(qNeed.CommoditySlug, "propellant", StringComparison.OrdinalIgnoreCase)
                    ? "propellant"
                    : (string.Equals(qNeed.CommoditySlug, "provisions", StringComparison.OrdinalIgnoreCase)
                        ? "provisions"
                        : "cargo");
                string unit = qGaugeKind == "propellant" ? "t" : (qGaugeKind == "provisions" ? "d" : "u");
                string tag = qReady ? "[READY]" : qUnrecorded ? "[ABOARD]" : "[QUEST]";
                string itemLabel = qNeed.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                TradeStowageQuestSummarySnapshot = $"{tag} {itemLabel}: {qCurQty}/{qTargetQty} {unit}{(qUnrecorded ? ", not recorded yet" : string.Empty)}";
            }
            else
            {
                TradeStowageQuestSummarySnapshot = string.Empty;
            }

            Color qHighlight = qReady ? new Color(0.26f, 0.90f, 0.58f) : new Color(0.98f, 0.80f, 0.22f);

            string massText = _boundTradeState.HoldMassText +
                (qGaugeKind == "cargo" ? $"{qTagShort} {qCurQty}/{qTargetQty}" : string.Empty);
            UpdateGaugeBar(_massBarFill, _massBarLabel,
                _boundTradeState.HoldMassTonnes / (float)Mathf.Max(1, _boundTradeState.HoldMassLimitTonnes),
                massText,
                qGaugeKind == "cargo" ? qHighlight : new Color(0.22f, 0.72f, 0.95f));

            UpdateGaugeBar(_volBarFill, _volBarLabel,
                _boundTradeState.HoldVolumeM3 / Mathf.Max(1f, _boundTradeState.HoldVolumeLimitM3),
                _boundTradeState.HoldVolumeText,
                new Color(0.32f, 0.85f, 0.65f));

            string tankText = _boundTradeState.TankText +
                (qGaugeKind == "propellant" ? $"{qTagShort} {qCurQty}/{qTargetQty}" : string.Empty);
            UpdateGaugeBar(_tankBarFill, _tankBarLabel,
                _boundTradeState.TankTonnes / (float)Mathf.Max(1, _boundTradeState.TankLimitTonnes),
                tankText,
                qGaugeKind == "propellant" ? qHighlight : new Color(0.92f, 0.58f, 0.18f));

            string storesText = _boundTradeState.StoresText +
                (qGaugeKind == "provisions" ? $"{qTagShort} {qCurQty}/{qTargetQty}" : string.Empty);
            UpdateGaugeBar(_storesBarFill, _storesBarLabel,
                _boundTradeState.StoresCrewDays / (float)Mathf.Max(1, _boundTradeState.StoresLimitCrewDays),
                storesText,
                qGaugeKind == "provisions" ? qHighlight : new Color(0.68f, 0.55f, 0.95f));

            if (!_tradeSailingTabActive)
                RebuildListingCards();
            else
            {
                RefreshSailingQuestGuidance();
                RefreshSailingOutputBox();
            }
        }

        private static void UpdateGaugeBar(Image fill, Text label, float ratio, string text, Color normalColor)
        {
            float clamped = Mathf.Clamp01(ratio);
            if (fill != null)
            {
                fill.rectTransform.anchorMax = new Vector2(clamped, 1f);
                fill.color = clamped >= 0.99f ? new Color(0.95f, 0.28f, 0.24f)
                           : clamped >= 0.80f ? new Color(0.95f, 0.72f, 0.20f)
                           : normalColor;
            }
            if (label != null) label.text = text;
        }

        private void BuildTradeAndSailingTerminal(Transform parent)
        {
            _tradePanel = CreatePanel(parent, "TradeAndSailingTerminal", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-520f, -310f), new Vector2(520f, 310f), new Color(0.03f, 0.07f, 0.12f, 0.99f));

            _tradeHeaderText = CreateText(_tradePanel.transform, _tradeTitle, 19, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.92f, 1f));
            SetRect(_tradeHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(0.62f, 1f), new Vector2(20f, -44f), new Vector2(0f, -8f));

            _tradeCreditsText = CreateText(_tradePanel.transform, "CREDITS: — cr", 16, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.45f, 1.0f, 0.72f));
            SetRect(_tradeCreditsText.rectTransform, new Vector2(0.62f, 1f), new Vector2(1f, 1f), new Vector2(0f, -44f), new Vector2(-132f, -8f));

            var closeBtn = CreateButton(_tradePanel.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), CloseTradeTerminal);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -42f), new Vector2(-16f, -10f));

            // Dual Dray Hold Mass / Volume + Tank + Stores Gauges Strip
            var gaugesStrip = CreatePanel(_tradePanel.transform, "HoldGaugesStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -106f), new Vector2(-16f, -48f), new Color(0.05f, 0.11f, 0.17f, 0.96f));
            BuildGaugeCell(gaugesStrip.transform, 0, "HOLD MASS", "0 / 100 t", new Color(0.22f, 0.72f, 0.95f), out _massBarFill, out _massBarLabel);
            BuildGaugeCell(gaugesStrip.transform, 1, "PACKED VOL", "0.0 / 120 m³", new Color(0.32f, 0.85f, 0.65f), out _volBarFill, out _volBarLabel);
            BuildGaugeCell(gaugesStrip.transform, 2, "REACTION TANK", "0 / 80 t", new Color(0.92f, 0.58f, 0.18f), out _tankBarFill, out _tankBarLabel);
            BuildGaugeCell(gaugesStrip.transform, 3, "CREW STORES", "0 / 120 d", new Color(0.68f, 0.55f, 0.95f), out _storesBarFill, out _storesBarLabel);

            // Mode Tabs: [0] Exchange | [1] 24w History | [2] Jobs & Crew | [3] Works & Yard | [4] Sailing Plan
            var tabStrip = CreatePanel(_tradePanel.transform, "TerminalTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -146f), new Vector2(-16f, -112f), Color.clear);
            var tabHlg = tabStrip.AddComponent<HorizontalLayoutGroup>();
            tabHlg.spacing = 6f;
            tabHlg.childControlWidth = true;
            tabHlg.childControlHeight = true;
            tabHlg.childForceExpandWidth = true;

            (TradeTerminalTab tab, string label)[] tabs =
            {
                (TradeTerminalTab.Exchange, "EXCHANGE BOOK"),
                (TradeTerminalTab.History, "24W HISTORY"),
                (TradeTerminalTab.Jobs, "JOBS & CREW"),
                (TradeTerminalTab.Industry, "WORKS & YARD"),
                (TradeTerminalTab.Sailing, "SAILING PLAN")
            };
            for (int i = 0; i < tabs.Length; i++)
            {
                var capturedTab = tabs[i].tab;
                var tb = CreateButton(tabStrip.transform, tabs[i].label, new Color(0.14f, 0.34f, 0.46f), () => SwitchTradeTerminalTab(capturedTab, autoQuery: true));
                _tradeTabBtnImages.Add(tb.GetComponent<Image>());
            }
            var helpBtn = CreateButton(tabStrip.transform, string.Empty, new Color(0.18f, 0.26f, 0.34f), () =>
            {
                _askingForTradeHelp = true;
                try { OnCommandSubmitted?.Invoke($"help {TacSimEconomyPanels.HelpPageFor(ActiveTradeTab)}"); }
                finally { _askingForTradeHelp = false; }
            });
            helpBtn.name = "TradeHelpBtn";
            _tradeHelpBtnLabel = helpBtn.GetComponentInChildren<Text>();
            RefreshTradeHelpLabel();

            BuildOldExchange();
            BuildSailingTab();

            EconomyPanels = new TacSimEconomyPanels(
                _uiFont,
                cmd =>
                {
                    if (!ShowMovedDesk(cmd)) OnCommandSubmitted?.Invoke(cmd);
                },
                () => _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.SelectedDestinationPort)
                    ? _boundTradeState.SelectedDestinationPort
                    : "stickney",
                () => _activeHullRef,
                // `+escort/post` takes only `#<dbref>`; prefer structured `port.trade` ship.hull_id, falling back to HUD active hull ref.
                () => _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ShipHullId)
                    ? _boundTradeState.ShipHullId
                    : _activeHullRef,
                () => _boundTradeState);
            EconomyPanels.FillInputLine = line =>
            {
                _tradePanel.SetActive(false);
                PrefillChatInput(line);
            };
            EconomyPanels.BuildSubPanels(_tradePanel.transform);
            EconomyPanels.OnIndustryQuestTurnInDispatched += () =>
            {
                if (_tradePanel != null) _tradePanel.SetActive(false);
            };
            EconomyPanels.OnIndustryQuestWayfinderRequested += () =>
            {
                if (_tradePanel != null) _tradePanel.SetActive(false);
                QuestJournal?.TriggerTrackerWayfinder();
            };
            EconomyPanels.OnIndustryQuestClearHoldRequested += () =>
            {
                JumpFromSailingToExchange();
                OnRefreshTradeRequested?.Invoke();
            };
            EconomyPanels.OnJumpToExchangeRequested += (goodCode, preferSellBids) =>
            {
                JumpFromHistoryToExchange(goodCode, preferSellBids);
            };
            EconomyPanels.OnPassageRequested += port => PlotCorridorPortFromExchange(port);
            EconomyPanels.OnDraftRequested += (label, commands) => DraftRun(label, commands);
            EconomyPanels.OnBoardRefreshRequested += () => OnRefreshTradeRequested?.Invoke();
            EconomyPanels.OnTreasuryRequested += () =>
            {
                SwitchTradeTerminalTab(TradeTerminalTab.History);
                EconomyPanels.SetTreasuryDeskOpen(true);
            };
            EconomyPanels.OnTabRequested += tab => SwitchTradeTerminalTab(tab);
            EconomyPanels.OnWorldTabRequested += tab =>
            {
                SceneIntelModal.SetOpen(true);
                SceneIntelModal.SelectTab(tab);
            };
            EconomyPanels.OnClaimsRequested += OpenClaims;
            EconomyPanels.OnConditionRequested += () =>
            {
                CharacterSheet.SetOpen(true);
                CharacterSheet.SelectTab(CharacterSheetTab.Pilot);
            };
            EconomyPanels.OnLawReceiptsRequested += () => SocialModal.SetOpen(true, SocialModalTab.LogAndLaw);

            _sailingTabBody.SetActive(false);
            BuildTradeHelpView();
            _tradePanel.SetActive(false);
        }
    }
}
