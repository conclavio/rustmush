using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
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
        private TacSimTerminalHelp _tradeHelp;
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
            _tradeHelp?.Close();
            EconomyPanels?.BatchQueue.Stop("The window closed.");
            BatchQueue.Stop("The window closed.");
        }

        /// <summary>
        /// The first Esc in a field of any tab: it gives the keys back, keeps its words, and a first press waits no longer. A run goes on.
        /// </summary>
        /// <returns>False when no field had the keys, or another window lies over it.</returns>
        private bool LeavesTerminalField()
        {
            if (!_terminalHadKeys || WindowStack.TopName != TacSimTerminal.Name) return false;
            _terminalHadKeys = false;
            // The engine can have taken the keys away already. It keeps the field as the selected one, and Enter would open it again.
            TacSimTextFields.Focused?.DeactivateInputField();
            EventSystem.current?.SetSelectedGameObject(null);
            TacSimSecondPress.DropWaiting();
            return true;
        }

        /// <summary>Esc: what lies in the window goes first, and then the window. A field with the keys has let go of them before (<see cref="HandleEscape"/>).</summary>
        internal void LeaveTradeTerminal()
        {
            if (Exchange.LeavesList()) return;
            if (_tradeHelp.IsOpen) _tradeHelp.Close();
            else CloseTradeTerminal();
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

        private void BuildTradeHelpView() => _tradeHelp = new TacSimTerminalHelp(Terminal, _uiFont, () => WhyNothingGoes, AskForTradeHelp, TradeHelpChanged);

        /// <summary>The help page stands in place of the open tab, so that nothing looks out from under it and no press of the tab waits there.</summary>
        private void TradeHelpChanged()
        {
            if (_tradeHelp.IsOpen)
            {
                Exchange.LeavesField();
                Exchange.LeavesList();
                EconomyPanels?.DisarmConfirm();
                TacSimSecondPress.DropWaiting();
            }
            ShowTradeBody();
            DrawTerminalHead();
        }

        /// <summary>One body is on the screen: that of the open tab, or none while the help page is there.</summary>
        private void ShowTradeBody()
        {
            bool isHelp = _tradeHelp != null && _tradeHelp.IsOpen;
            void Show(GameObject body, TradeTerminalTab tab)
            {
                bool on = tab == ActiveTradeTab && !isHelp;
                if (body != null && body.activeSelf != on) body.SetActive(on);
            }
            Show(_exchangeTabBody, TradeTerminalTab.Exchange);
            Show(EconomyPanels?.HistoryTabBody, TradeTerminalTab.History);
            Show(EconomyPanels?.JobsTabBody, TradeTerminalTab.Jobs);
            Show(EconomyPanels?.IndustryTabBody, TradeTerminalTab.Industry);
            Show(_sailingTabBody, TradeTerminalTab.Sailing);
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
            string title = last >= 0 ? TacSimEconomyPanels.StripRichTags(tabLines[last]) : string.Empty;
            if (last >= 0) tabLines.RemoveAt(last);
            ShowTabLines(tabLines);
            _tradeHelp.Show(title, plainLine);
            return true;
        }

        public bool IsTradePanelOpen => _tradePanel != null && _tradePanel.activeSelf;

        /// <summary>Opens the window as <see cref="OpenTerminal"/> does. Nothing reads the title: the window says what it is by itself.</summary>
        /// <param name="shopId">The shop whose rows the board lists, or null for the whole port.</param>
        public void OpenTradeAndSailingModal(string header, bool openSailingTab, string shopId = null) =>
            OpenTerminal(openSailingTab ? TradeTerminalTab.Sailing : TradeTerminalTab.Exchange, shopId);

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
            _tradeHelp?.Close();
            // A first press in one tab does not wait behind another one, whichever desk it is on.
            EconomyPanels?.DisarmConfirm();
            TacSimSecondPress.DropWaiting();
            RefreshEconomyPanelsQuestGuidance();
            ShowTradeBody();

            if (autoQuery)
            {
                if (tab == TradeTerminalTab.History)
                    EconomyPanels?.SelectQuestHistoryCommodityIfAvailable();
            }

            if (tab == TradeTerminalTab.History || tab == TradeTerminalTab.Jobs || tab == TradeTerminalTab.Industry)
            {
                EconomyPanels?.ShowTabLog(tab, _tabEchoLines[tab], opens: true);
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
            Terminal.Show(TacSimTerminalWords.Of(ActiveTradeTab, Exchange.View, _place, _boundTradeState, NeedOfTheShip, Time.unscaledTime), ActiveTradeTab, _tradeHelp != null && _tradeHelp.IsOpen);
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
            Terminal = new TacSimTerminal(parent, _uiFont, tab => SwitchTradeTerminalTab(tab, autoQuery: true), CloseTradeTerminal, () => _tradeHelp.Press(TacSimEconomyPanels.HelpPageFor(ActiveTradeTab)), () => OnRefreshTradeRequested?.Invoke());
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
                // The player reads the search, and it holds for all views, so it has the name as the board or the hold has it.
                string code = TacSimTradeAndShipState.CanonicalCargoGoodSlug(goodCode);
                string label = _boundTradeState?.Listings.Find(row => TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.GoodCode) == code)?.ItemName ??
                    _boundTradeState?.CargoLots.FirstOrDefault(lot => TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId) == code)?.Label;
                JumpFromHistoryToExchange(TacSimTradeWords.NameOf(_boundTradeState, goodCode, label, isAsset: false), preferSellBids);
            };
            EconomyPanels.OnPassageRequested += port => PlanTripTo(port);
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
            EconomyPanels.SizeTo(Terminal.BodyWidth, Terminal.BodyHeight);
            LayOutSailingOutput();
            _tradeHelp.Draw();
            if (IsTradePanelOpen) DrawTerminal();
        }

        private void AskForTradeHelp(string page)
        {
            _askingForTradeHelp = true;
            try { OnCommandSubmitted?.Invoke($"help {page}"); }
            finally { _askingForTradeHelp = false; }
        }
    }
}
