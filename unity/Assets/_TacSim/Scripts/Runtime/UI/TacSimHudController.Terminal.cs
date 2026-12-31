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
        // `tools/tacsim-shot` and the exporter of the screens read the window and its first two texts by these names.
        private GameObject _tradePanel;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;
        private Text _tradeHeaderText;
        private Text _tradeCreditsText;
        private GameObject _exchangeTabBody;
        private GameObject _sailingTabBody;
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
        public string TradeTitleSnapshot => _tradeHeaderText != null ? _tradeHeaderText.text : string.Empty;
        /// <summary>The second press of every button here that spends or ends something. Closing the trade window drops it.</summary>
        private TacSimSecondPress _twiceHere;
        private TacSimSecondPress _twice => _twiceHere ??= new TacSimSecondPress(() => Terminal != null && Terminal.IsSeen);

        /// <summary>The one way out of the window, from every place that closes it: a run that goes on in it stops, and no first press waits.</summary>
        internal void CloseTradeTerminal()
        {
            if (!IsTradePanelOpen) return;
            Terminal.SetOpen(false);
            Exchange.LeavesList();
            EconomyPanels?.DisarmConfirm();
            _twice.Disarm();
            EconomyPanels?.BatchQueue.Stop("The window closed.");
            BatchQueue.Stop("The window closed.");
        }

        /// <summary>Esc: what lies in the window goes first, and then the window. A field with the keys has let go of them before (<see cref="HandleEscape"/>).</summary>
        internal void LeaveTradeTerminal()
        {
            if (Exchange.LeavesList()) return;
            if (_tradeHelpView.activeSelf) ShowTradeHelp(false);
            else CloseTradeTerminal();
        }

        private void ShowTradeHelp(bool on)
        {
            if (_tradeHelpView == null) return;
            _tradeHelpView.SetActive(on);
            DrawTerminalHead();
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
            _tradeHelpView = CreatePanel(_tradePanel.transform, "TradeHelpView", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, TacSimPalette.PanelSolid);
            var page = _tradeHelpView.GetComponent<RectTransform>();
            Terminal.Seat(page);
            // The row with the views stands a little higher than the bodies, and may not look out over it.
            page.offsetMax += new Vector2(0f, 4f);
            _tradeHelpTitle = CreateText(_tradeHelpView.transform, string.Empty, 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.92f, 1f));
            SetRect(_tradeHelpTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -34f), new Vector2(-130f, -2f));
            var closeBtn = CreateButton(_tradeHelpView.transform, "CLOSE HELP", new Color(0.45f, 0.16f, 0.18f), () => ShowTradeHelp(false));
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
            ShowTradeHelp(true);
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            _tradeHelpScroll.verticalNormalizedPosition = 1f;
            return true;
        }

        public bool IsTradePanelOpen => _tradePanel != null && _tradePanel.activeSelf;

        /// <summary>Opens the window as <see cref="OpenTerminal"/> does. Nothing reads the title: the window says what it is by itself.</summary>
        /// <param name="shopId">The shop whose rows the board lists, or null for the whole port.</param>
        public void OpenTradeAndSailingModal(string header, bool openSailingTab, string shopId = null) =>
            OpenTerminal(openSailingTab ? TradeTerminalTab.Sailing : TradeTerminalTab.Exchange, shopId);

        /// <summary>The same with one side of the board, and with a lot. For <see cref="ExchangeListingFilter.All"/> the window picks the view.</summary>
        public void OpenVendorShopModal(string vendorHeader, ExchangeListingFilter defaultFilter, int suggestedQty = 0, string shopId = null) =>
            OpenTerminal(TradeTerminalTab.Exchange, shopId, defaultFilter == ExchangeListingFilter.All ? (TacSimTradeView?)null : ViewOf(defaultFilter), suggestedQty);

        /// <summary>Lists the rows of one shop, or those of the whole port for null.</summary>
        public void ShowShop(string shopId) => Exchange?.ShowShop(shopId);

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

        public void SwitchTradeTerminalTab(TradeTerminalTab tab, bool autoQuery = true)
        {
            ActiveTradeTab = tab;
            if (_tradeHelpView != null) _tradeHelpView.SetActive(false);
            // A first press in one tab does not wait behind another one, whichever desk it is on.
            EconomyPanels?.DisarmConfirm();
            TacSimSecondPress.DropWaiting();
            RefreshEconomyPanelsQuestGuidance();
            if (_exchangeTabBody != null) _exchangeTabBody.SetActive(tab == TradeTerminalTab.Exchange);
            if (EconomyPanels?.HistoryTabBody != null) EconomyPanels.HistoryTabBody.SetActive(tab == TradeTerminalTab.History);
            if (EconomyPanels?.JobsTabBody != null) EconomyPanels.JobsTabBody.SetActive(tab == TradeTerminalTab.Jobs);
            if (EconomyPanels?.IndustryTabBody != null) EconomyPanels.IndustryTabBody.SetActive(tab == TradeTerminalTab.Industry);
            if (_sailingTabBody != null) _sailingTabBody.SetActive(tab == TradeTerminalTab.Sailing);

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
                // What the player picked stays.
                if (_boundTradeState?.PickedTrip == null && TryResolveSailingQuestDestination(out var sailingHint))
                {
                    if (_boundTradeState != null && _boundTradeState.Passages.CanClearFor(sailingHint.PortId))
                        SelectDestinationPort(sailingHint.PortId);
                }
                RefreshSailingQuestGuidance();
                RefreshSailingOutputBox();
            }
            RefreshTradeTerminal();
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
            if (Exchange == null) return;
            ShowShop(null);
            SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
            Exchange.Pick(preferSellBids ? TacSimTradeView.Wanted : TacSimTradeView.ForSale);
            Exchange.Find((goodCode ?? string.Empty).Trim());
        }

        public string TradeStowageQuestSummarySnapshot { get; private set; } = string.Empty;

        /// <summary>Draws the ship in the frame around the windows and the quick bar anew, and the window with its open tab.</summary>
        public void RefreshTradeTerminal()
        {
            FollowTrip();
            RefreshTopBarShipVitals();
            RefreshEconomyPanelsQuestGuidance();
            // The strips of a tab are drawn while it is the open one. Another tab draws its own when it opens (`SwitchTradeTerminalTab`).
            if (ActiveTradeTab == TradeTerminalTab.History) EconomyPanels?.RefreshHistoryLiveStrip(_boundTradeState);
            if (ActiveTradeTab == TradeTerminalTab.Jobs) EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
            if (ActiveTradeTab == TradeTerminalTab.Industry)
            {
                EconomyPanels?.RefreshIndustryMarginStrip(_boundTradeState);
                EconomyPanels?.RefreshIndustryCards();
            }
            if (EconomyPanels != null && EconomyPanels.IsPersonalBidOpen) EconomyPanels.RefreshPersonalBidEscrowPreview();
            if (ActiveTradeTab == TradeTerminalTab.Sailing) RefreshSailingLegPreview();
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
            if (IsTradePanelOpen) DrawTerminal();
        }

        /// <summary>Draws the head of the window and the open tab.</summary>
        internal void DrawTerminal()
        {
            if (Terminal == null) return;
            // The player can be at another port now, and then the Exchange shows another view.
            Exchange.FollowPort();
            ReadStowageOfTheQuest();
            DrawTerminalHead();
            if (_boundTradeState == null) return;
            if (ActiveTradeTab == TradeTerminalTab.Exchange) Exchange.Draw();
            else if (ActiveTradeTab == TradeTerminalTab.Sailing)
            {
                RefreshSailingQuestGuidance();
                RefreshSailingOutputBox();
            }
        }

        private void DrawTerminalHead()
        {
            if (Terminal == null) return;
            QuestTradeNeed? need = _boundTradeState != null && TryResolveShopNeed(out var open, out _) ? open : (QuestTradeNeed?)null;
            Terminal.Show(TacSimTerminalWords.Of(ActiveTradeTab, Exchange.View, _place, _boundTradeState, need, Time.unscaledTime), ActiveTradeTab, _tradeHelpView != null && _tradeHelpView.activeSelf);
        }

        /// <summary>How much of the good of the quest is aboard (<see cref="TradeStowageQuestSummarySnapshot"/>).</summary>
        private void ReadStowageOfTheQuest()
        {
            TradeStowageQuestSummarySnapshot = string.Empty;
            if (_boundTradeState == null) return;
            if (!TryResolveShopNeed(out var need, out var needs)) return;
            int target = Mathf.Max(1, need.TargetQuantity), have = need.Aboard(_boundTradeState);
            bool aboard = have >= target, unrecorded = aboard && need.IsPurchaseOpenIn(needs);
            string good = need.CommoditySlug;
            string unit = string.Equals(good, "propellant", StringComparison.OrdinalIgnoreCase) ? "t" : string.Equals(good, "provisions", StringComparison.OrdinalIgnoreCase) ? "d" : "u";
            string tag = !aboard ? "[QUEST]" : unrecorded ? "[ABOARD]" : "[READY]";
            TradeStowageQuestSummarySnapshot = $"{tag} {good.Replace('_', ' ').ToUpperInvariant()}: {have}/{target} {unit}{(unrecorded ? ", not recorded yet" : string.Empty)}";
        }

        private void BuildTradeAndSailingTerminal(Transform parent)
        {
            Terminal = new TacSimTerminal(parent, _uiFont, tab => SwitchTradeTerminalTab(tab, autoQuery: true), CloseTradeTerminal, AskForTradeHelp, () => OnRefreshTradeRequested?.Invoke());
            _tradePanel = Terminal.Root;
            _tradeHeaderText = Terminal.TitleText;
            _tradeCreditsText = Terminal.CreditsText;

            BuildExchange();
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
                CloseTradeTerminal();
                PrefillChatInput(line);
            };
            EconomyPanels.BuildSubPanels(_tradePanel.transform);
            EconomyPanels.OnIndustryQuestTurnInDispatched += CloseTradeTerminal;
            EconomyPanels.OnIndustryQuestWayfinderRequested += () =>
            {
                CloseTradeTerminal();
                QuestJournal?.TriggerTrackerWayfinder();
            };
            EconomyPanels.OnIndustryQuestClearHoldRequested += () =>
            {
                OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.InHold);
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

            foreach (var body in new[] { EconomyPanels.HistoryTabBody, EconomyPanels.JobsTabBody, EconomyPanels.IndustryTabBody, _sailingTabBody })
                Terminal.Seat(body.GetComponent<RectTransform>());
            _sailingTabBody.SetActive(false);
            BuildTradeHelpView();
            Terminal.OnSized += LayOutTerminalTabs;
            LayOutTerminalTabs();
        }

        /// <summary>The window has another size. Nothing in a tab reads its own.</summary>
        private void LayOutTerminalTabs()
        {
            EconomyPanels.BodyHeight = Terminal.BodyHeight;
            LayOutSailingOutput();
            if (IsTradePanelOpen) DrawTerminal();
        }

        private void AskForTradeHelp()
        {
            _askingForTradeHelp = true;
            try { OnCommandSubmitted?.Invoke($"help {TacSimEconomyPanels.HelpPageFor(ActiveTradeTab)}"); }
            finally { _askingForTradeHelp = false; }
        }
    }
}
