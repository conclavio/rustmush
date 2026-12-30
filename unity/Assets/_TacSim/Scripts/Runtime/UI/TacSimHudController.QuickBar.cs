using System;
using System.Collections.Generic;
using TacSim.Character;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The acts on the keys 1 to 9 while the player walks or sits at the helm.</summary>
    public sealed partial class TacSimHudController
    {
        // Contextual Quick Actions strip (WoW/EQ 1-8 Unified Action Hotbar) & Bridge Helm Flight Deck bar
        private GameObject _quickActionsStripPanel;
        private Image _quickActionsContextBadgeBg;
        private Text _quickActionsContextBadgeText;
        private GameObject _contextFocusStripPanel;
        private Text _contextFocusStripText;
        private string _lastAnnouncedActionBarContext;
        private string _lastStanceTransitionNotice = string.Empty;
        private int _lastTriggeredActionSlotIndex = -1;
        private string _lastTriggeredActionSlotContext = string.Empty;
        private float _stancePulseUntilTime = -1f;
        private Transform _quickActionsContainer;
        private readonly List<Action> _quickSlotActions = new List<Action>();
        private readonly List<string> _quickSlotLabels = new List<string>();
        private readonly List<Button> _quickSlotButtons = new List<Button>();

        /// <summary>How far up from the lower edge of the screen the bar reaches, for what stands over it.</summary>
        internal float QuickBarTop => 88f;

        private enum QuickActionTone { Default, Quest, Ready, Warn, Recover }

        /// <summary>The color of an act that a quest asks for, in the action bar and in a talk window.</summary>
        private static readonly Color QuestActionColor = new Color(0.42f, 0.30f, 0.08f, 0.98f);

        private string _lastQuickActionKey;
        private bool _lastQuickActionQuestTrade;
        private bool _lastQuickActionQuestWorks;
        private bool? _lastQuickActionSeated;
        private bool? _lastQuickActionUnderWay;
        private bool? _lastQuickActionHullWrecked;
        private bool? _lastQuickActionDockingActive;
        private bool? _lastQuickActionRefitBlocked;
        private bool? _lastQuickActionNeedsRigRecovery;
        private bool? _lastQuickActionOreHoldReady;
        private bool? _lastQuickActionOriginRestockBlocked;
        private enum DockedStepAshoreReason { None, ClearHold, BuyCargo, Refit, Arrived }
        private bool? _lastQuickActionDockedBeforeSurface;
        private DockedStepAshoreReason _lastQuickActionStepAshoreReason;
        private string _lastQuickActionSecondaryTurnInKey;
        private string _lastQuickActionArrival = string.Empty;
        private bool _lastQuickActionOnPad;
        private bool _lastQuickActionAtPort;
        private bool? _lastQuickActionBerthLowSupplies;
        private bool? _lastQuickActionBerthLowFuel;
        private bool? _lastQuickActionBerthReady;
        private int _lastQuickActionInteriorSellCr = -1;
        private int _lastQuickActionInteriorFuelAdd = -1;
        private int _lastQuickActionInteriorStoresAdd = -1;
        private string _questBreadcrumbLabel = string.Empty;
        private string _questBreadcrumbCommand = string.Empty;

        private void BuildQuickBar()
        {
            _quickSlotActions.Clear();
            _quickSlotLabels.Clear();
            _quickSlotButtons.Clear();
            _lastQuickActionKey = null;
            _lastQuickActionSeated = null;
            _lastQuickActionUnderWay = null;
            _lastQuickActionHullWrecked = null;
            _lastQuickActionDockingActive = null;
            _lastQuickActionRefitBlocked = null;
            _lastQuickActionNeedsRigRecovery = null;
            _lastQuickActionOreHoldReady = null;
            _lastQuickActionOriginRestockBlocked = null;
            _lastQuickActionDockedBeforeSurface = null;
            _lastQuickActionStepAshoreReason = DockedStepAshoreReason.None;
            _lastQuickActionSecondaryTurnInKey = null;
            _lastQuickActionBerthLowSupplies = null;
            _lastQuickActionBerthLowFuel = null;
            _lastQuickActionBerthReady = null;
            _lastQuickActionInteriorSellCr = -1;
            _lastQuickActionInteriorFuelAdd = -1;
            _lastQuickActionInteriorStoresAdd = -1;
            BerthBoardingSummarySnapshot = string.Empty;
            IsBerthLowSuppliesWarning = false;

            // 3. Bottom-Right Diegetic Unified Context Action Strip + Seated Bridge Flight Strip
            // Anchored strictly to the right of CommsDrawer (`x = 452 .. -16`) so narrow aspect ratios (e.g. 1100x756) never overlap!
            _quickActionsStripPanel = CreatePanel(_hudRoot.transform, "QuickActionStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 16f), new Vector2(-16f, 64f), new Color(0.04f, 0.07f, 0.11f, 0.90f));
            var badgeGo = CreatePanel(_quickActionsStripPanel.transform, "ContextStanceBadge", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(8f, 8f), new Vector2(116f, -8f), new Color(0.10f, 0.42f, 0.58f, 0.96f));
            _quickActionsContextBadgeBg = badgeGo.GetComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(_quickActionsContextBadgeBg, _quickActionsContextBadgeBg.color);
            _quickActionsContextBadgeText = CreateText(badgeGo.transform, "Station Walk", 10, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.98f, 1f));
            SetRect(_quickActionsContextBadgeText.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));

            var slotsRow = CreatePanel(_quickActionsStripPanel.transform, "QuickActionSlots", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(124f, 0f), Vector2.zero, Color.clear);
            var hlg = slotsRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 7f;
            hlg.padding = new RectOffset(0, 10, 7, 7);
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            _quickActionsContainer = slotsRow.transform;

            // Wave 194: Unified 5-Stance Focus / Target Telemetry & Stance-Swap Readout Strip
            _contextFocusStripPanel = CreatePanel(_hudRoot.transform, "ContextFocusStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 68f), new Vector2(-16f, 92f), new Color(0.05f, 0.11f, 0.17f, 0.88f));
            _contextFocusStripText = CreateText(_contextFocusStripPanel.transform, "Station Walk | Ready", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.92f, 1f));
            SetRect(_contextFocusStripText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
        }

        partial void HideQuickBar(bool h)
        {
            if (_quickActionsStripPanel != null && h)
                _quickActionsStripPanel.SetActive(false);
        }

        public bool TriggerQuickActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _quickSlotActions.Count || !_quickSlotButtons[slotIndex].interactable)
                return false;
            _quickSlotActions[slotIndex]?.Invoke();
            return true;
        }

        public string GetQuickActionLabelForTests(int slotIndex)
        {
            if (_quickActionsContainer == null || slotIndex < 0 || slotIndex >= _quickActionsContainer.childCount)
                return string.Empty;
            var txt = _quickActionsContainer.GetChild(slotIndex).GetComponentInChildren<Text>();
            return txt != null ? txt.text : string.Empty;
        }

        public Color GetQuickActionColorForTests(int slotIndex)
        {
            if (_quickActionsContainer == null || slotIndex < 0 || slotIndex >= _quickActionsContainer.childCount)
                return Color.clear;
            var img = _quickActionsContainer.GetChild(slotIndex).GetComponent<Image>();
            return img != null ? img.color : Color.clear;
        }

        private void ComputeDockedInteriorCommercialCues(
            out int localSellCr,
            out int routeFuelAdd,
            out int routeStoresAdd)
        {
            localSellCr = 0;
            routeFuelAdd = 0;
            routeStoresAdd = 0;
            if (_boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId) ||
                _boundTradeState.HasActiveVoyage)
            {
                return;
            }
            string dockedPort = (_boundTradeState.AboardDockedPortHint ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(dockedPort) || _boundTradeState.IsOnPad || TacSimQuestJournal.IsSurfaceLandingPadPort(dockedPort))
                return;
            bool isStation =
                string.Equals(dockedPort, "ceres", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dockedPort, "stickney", StringComparison.OrdinalIgnoreCase);
            if (!isStation) return;

            ComputeStep6MiningReadiness(out bool needsRigRecovery, out _);
            if (needsRigRecovery) return;
            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            if (activeQuest != null &&
                QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_boundTradeState.TryEstimateDestinationCargoPayout(dockedPort, out var localPayout) &&
                localPayout.EstimatedGrossMinor > 0)
            {
                localSellCr = (int)(localPayout.EstimatedGrossMinor / 100);
                return;
            }

            var passage = _boundTradeState.Passages.To(BoundPort);
            if (passage.TankShortT > 0) routeFuelAdd = passage.TankShortT.Value;
            else if (passage.StoresShortDays > 0) routeStoresAdd = passage.StoresShortDays.Value;
        }

        public string BerthBoardingSummarySnapshot { get; private set; } = string.Empty;
        public bool IsBerthLowSuppliesWarning { get; private set; }

        private void ComputeBerthBoardingReadiness(
            string roomOrModeKey,
            out bool lowSupplies,
            out bool lowFuel,
            out bool ready,
            out string summary)
        {
            lowSupplies = false;
            lowFuel = false;
            ready = false;
            summary = string.Empty;
            bool isBerthRoom =
                string.Equals(roomOrModeKey, "room.c01_berth_gallery", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(roomOrModeKey, "room.p01_berth_gallery", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(roomOrModeKey, "room.l01_berth_gallery", StringComparison.OrdinalIgnoreCase);
            if (!isBerthRoom ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId) ||
                _boundTradeState.HasActiveVoyage ||
                !string.IsNullOrEmpty(_boundTradeState.RecentArrivalPort))
            {
                return;
            }
            ComputeStep6MiningReadiness(out bool needsRigRecovery, out _);
            if (needsRigRecovery) return;
            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            if (activeQuest != null &&
                QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out string sugCmd) &&
                sugCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            string bound = BoundPort;
            if (bound == null) return;
            var passage = _boundTradeState.Passages.To(bound);
            lowFuel = passage.TankShortT > 0;
            lowSupplies = passage.IsShort;
            ready = !lowSupplies;
            summary = TacSimQuestJournal.DepartureLine(_boundTradeState, bound);
            bool isEmptyHold = !_boundTradeState.TryEstimateDestinationCargoPayout(bound, out _) && _boundTradeState.HoldMassTonnes <= 0 &&
                !(QuestJournal != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var qm) && !qm.MineDone);
            if (isEmptyHold) summary += " · Hold empty";
        }

        private bool ComputeRegistryRefitHoldBlocked()
        {
            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            if (activeQuest == null ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return false;
            }
            return QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out string suggestedCmd) &&
                   suggestedCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase) &&
                   QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out var regRefit) &&
                   !regRefit.Ready;
        }

        private void ComputeStep6MiningReadiness(out bool needsRigRecovery, out bool oreHoldReady)
        {
            needsRigRecovery = false;
            oreHoldReady = false;
            if (QuestJournal == null ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return;
            }
            if (QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining) && mining.MineDone)
            {
                int oreQty = _boundTradeState.GetHoldCommodityQuantity(mining.TargetOreSlug);
                needsRigRecovery = QuestJournal.TryGetPadAct(out var padAct) ? padAct.Step == TacSimPadStep.Recover : mining.RecoverRig && oreQty == 0;
                oreHoldReady = oreQty > 0;
            }
        }

        private void ComputeOriginPortDockedQuickActionState(
            out bool originRestockBlocked,
            out bool dockedStationBeforeSurface,
            out DockedStepAshoreReason stepAshoreReason)
        {
            originRestockBlocked = false;
            dockedStationBeforeSurface = false;
            stepAshoreReason = DockedStepAshoreReason.None;
            if (QuestJournal == null ||
                _boundTradeState == null ||
                string.IsNullOrEmpty(_boundTradeState.ShipHullId))
            {
                return;
            }
            string dockedPort = (_boundTradeState.AboardDockedPortHint ?? string.Empty).Trim();
            if (_boundTradeState.IsOnPad || TacSimQuestJournal.IsSurfaceLandingPadPort(dockedPort))
                return;
            bool atStationPort =
                string.Equals(dockedPort, "ceres", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dockedPort, "stickney", StringComparison.OrdinalIgnoreCase) ||
                dockedPort.IndexOf("freeport", StringComparison.OrdinalIgnoreCase) >= 0 ||
                dockedPort.IndexOf("phobos", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!atStationPort) return;

            var activeQuest = QuestJournal.GetTrackedActiveQuest();
            if (QuestJournal.TryGetOriginPortRestockNeed(activeQuest, out _, dockedPort))
            {
                originRestockBlocked = true;
                return;
            }
            if (QuestJournal.TryGetActiveCoopAction(out _, out _, out string coopCmd) &&
                coopCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
            {
                stepAshoreReason = ComputeRegistryRefitHoldBlocked()
                    ? DockedStepAshoreReason.ClearHold
                    : DockedStepAshoreReason.Refit;
                return;
            }
            if (QuestJournal.TryGetActiveShipTargetCompartment(dockedPort, out string targetComp, settledPad: false) &&
                string.Equals(targetComp, "airlock", StringComparison.OrdinalIgnoreCase))
            {
                stepAshoreReason = QuestJournal.NeedsOriginPortProcurement(_boundTradeState)
                    ? DockedStepAshoreReason.BuyCargo
                    : DockedStepAshoreReason.Arrived;
                return;
            }
            if (activeQuest != null &&
                !activeQuest.ReadyToFinish &&
                !activeQuest.CanFinishNow &&
                QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMine) &&
                !qMine.MineDone)
            {
                dockedStationBeforeSurface = true;
            }
        }

        private void AddDockedStepAshoreQuickBtn(DockedStepAshoreReason reason)
        {
            switch (reason)
            {
                case DockedStepAshoreReason.ClearHold:
                    AddQuickBtn("[!] Step Ashore (Clear Hold)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    break;
                case DockedStepAshoreReason.BuyCargo:
                    AddQuickBtn("[!] Step Ashore (Buy Cargo)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    break;
                case DockedStepAshoreReason.Refit:
                    AddQuickBtn("[Q] Step Ashore (Refit Dray-P)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                    break;
                case DockedStepAshoreReason.Arrived:
                    AddQuickBtn("[Q] Step Ashore (+ship/leave)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                    break;
            }
        }

        /// <summary>Whether the ship where the player is has a vehicle bay. The scene of the ship knows it.</summary>
        internal Func<bool> ShipHasBay = () => true;

        /// <summary>She can carry a rig to a landing site, and she is known to have none.</summary>
        private bool HasProspectorWithoutRig =>
            _boundTradeState != null && _boundTradeState.ShipUnitId.IndexOf("dray_p", StringComparison.OrdinalIgnoreCase) >= 0 &&
            _boundTradeState.IsBayEmpty;

        /// <summary>What the mining quest asks for on the pad, or nothing while a rig is at work.</summary>
        private void AddPadActButton(bool onBridge)
        {
            if (QuestJournal == null || !QuestJournal.TryGetPadAct(out var act) || act.Command.Length == 0) return;
            bool recover = act.Step == TacSimPadStep.Recover;
            AddQuickBtn($"{(recover ? "[!]" : "[Q]")} {act.Label}", () => OnCommandSubmitted?.Invoke(act.AtHelm && !onBridge ? "action:goto_bridge" : act.Command),
                isQuestHighlight: !recover, tone: recover ? QuickActionTone.Recover : QuickActionTone.Ready);
        }

        private void AddBayWalkButton(string label, bool isQuest = false)
        {
            if (ShipHasBay()) AddQuickBtn(label, () => OnCommandSubmitted?.Invoke("action:goto_bay"), isQuest);
        }

        /// <summary>At the helm on a landing pad. The work is in the vehicle bay, and there is nothing to depart for before it is done.</summary>
        private void AddPadHelmButtons(bool questWantsMining, bool sailBlocked)
        {
            bool goesHome = QuestJournal != null && QuestJournal.TryGetPadAct(out var act) && act.AtHelm;
            if (goesHome) AddPadActButton(onBridge: true);
            AddBayWalkButton(questWantsMining && !goesHome ? "[Q] Go to Vehicle Bay" : "Go to Vehicle Bay", questWantsMining && !goesHome);
            if (!goesHome) AddPadActButton(onBridge: true);
            AddQuickBtn("Stand Up", () => OnStandFromHelmRequested?.Invoke());
            AddQuickBtn("Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), goesHome);
            if (!sailBlocked) AddQuickBtn("Depart / Undock", () => OnCommandSubmitted?.Invoke("action:undock_selected"), goesHome, QuickActionTone.Ready);
            AddQuickBtn("Bridge Holo", () => OnCameraModeRequested?.Invoke(CameraRigMode.ShipBridgeHolo));
        }

        /// <summary>On the decks of a ship on a landing pad whose buttons would lead ashore. False on the other decks.</summary>
        private bool AddPadDeckButtons(string deck)
        {
            switch (deck)
            {
                case "interior:airlock":
                    AddPadActButton(onBridge: false);
                    AddBayWalkButton("Go to Vehicle Bay");
                    AddQuickBtn("Go to Bridge", () => OnCommandSubmitted?.Invoke("action:goto_bridge"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    return true;
                case "interior:hold":
                    AddPadActButton(onBridge: false);
                    AddQuickBtn("Hold Manifest", () => OnCommandSubmitted?.Invoke("ui:open_ship_hold"), tone: QuickActionTone.Ready);
                    AddQuickBtn("Hold Load Cells", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    if (ShipHasBay()) AddQuickBtn("Vehicle Bay", () => OnCommandSubmitted?.Invoke("+tv/bay in"));
                    AddQuickBtn("Go to Bridge", () => OnCommandSubmitted?.Invoke("action:goto_bridge"));
                    return true;
                case "interior:bay":
                    AddPadActButton(onBridge: false);
                    AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                    if (!_boundTradeState.Rigs.NoneAboard) AddQuickBtn("Launch Rig", () => OnCommandSubmitted?.Invoke("surface:launch"), rigOrder: "surface:launch");
                    AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                    return true;
                case "interior:bridge":
                    AddPadActButton(onBridge: true);
                    AddQuickBtn("Take Helm", () => OnCommandSubmitted?.Invoke("seat:helm"));
                    AddQuickBtn("Sailing & Route Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"));
                    AddBayWalkButton("Go to Vehicle Bay");
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Whether nobody steps ashore from the ship now, and why.</summary>
        private bool IsAshoreBlocked(out string label)
        {
            if (IsSailingUndockBlocked(out label)) return true;
            if (_boundTradeState == null || !_boundTradeState.IsOnPad) return false;
            label = TacSimPadRule.LockReason;
            return true;
        }

        public string QuestExitBreadcrumbLabel => _questBreadcrumbLabel;
        public string QuestExitBreadcrumbCommand => _questBreadcrumbCommand;
        public int HighlightedQuestQuickActionCount { get; private set; }

        /// <summary>
        /// The station room whose own buttons in the action bar carry a [Q] now, or empty. The way to another room
        /// is no act at this one's desk.
        /// </summary>
        public string QuestDeskRoom { get; private set; } = string.Empty;
        /// <summary>The good that the quest trades at that desk, or empty when it is there for something else.</summary>
        public string QuestDeskGood { get; private set; } = string.Empty;
        /// <summary>The room and the good.</summary>
        public event Action<string, string> OnQuestDeskChanged;
        private const string QuestBoardLabel = "[Q] Visual Trade Board";

        private void SetQuestDeskRoom(string roomEntryId, string good = "")
        {
            if (QuestDeskRoom == roomEntryId && QuestDeskGood == good) return;
            QuestDeskRoom = roomEntryId;
            QuestDeskGood = good;
            OnQuestDeskChanged?.Invoke(roomEntryId, good);
        }

        public void SetQuestExitBreadcrumb(string nextRoomName, string command, int hops)
        {
            string trimmedCmd = !string.IsNullOrWhiteSpace(command) ? command.Trim() : string.Empty;
            string nextLabel = string.Empty;
            if (!string.IsNullOrWhiteSpace(nextRoomName) && !string.IsNullOrEmpty(trimmedCmd) && hops > 0)
            {
                if (string.Equals(trimmedCmd, "+ship/board", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "[Q] Board Ship";
                else if (string.Equals(trimmedCmd, "+ship/leave", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "[Q] Cycle Ashore";
                else if (string.Equals(trimmedCmd, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(trimmedCmd, "+tv/bay", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "[Q] Enter Vehicle Bay";
                else
                    nextLabel = $"[Q] -> {nextRoomName.Trim()} ({TacSimQuestJournal.RoomsAway(hops)})";
            }
            string nextCmd = !string.IsNullOrEmpty(nextLabel) ? trimmedCmd : string.Empty;
            if (string.Equals(_questBreadcrumbLabel, nextLabel, StringComparison.Ordinal) &&
                string.Equals(_questBreadcrumbCommand, nextCmd, StringComparison.Ordinal))
                return;

            _questBreadcrumbLabel = nextLabel;
            _questBreadcrumbCommand = nextCmd;
            if (_quickActionsContainer != null && _lastQuickActionKey != null && _lastQuickActionSeated.HasValue)
            {
                string key = _lastQuickActionKey;
                bool seated = _lastQuickActionSeated.Value;
                _lastQuickActionKey = null;
                RefreshContextualQuickActions(key, seated);
            }
        }

        public bool IsWalkQuickActionsVisible => _quickActionsStripPanel != null && _quickActionsStripPanel.activeSelf;

        /// <summary>
        /// Wave 191: Unified WoW-style active stance badge across Station Walk, Ship Deck, Space Helm,
        /// Surface Rig, and Ground Combat.
        /// </summary>
        public string ActiveActionBarContext
        {
            get
            {
                if (Overlays != null && Overlays.IsArenaActionBarActive) return "Ground Combat";
                if (Overlays != null && Overlays.IsSurfaceActionBarActive) return "Surface Rig";
                if ((_lastQuickActionSeated ?? false) || (Overlays != null && Overlays.IsSpaceHelmActionBarActive)) return "Space Helm";
                string k = _lastQuickActionKey ?? string.Empty;
                if (k.StartsWith("interior:", StringComparison.OrdinalIgnoreCase)) return "Ship Deck";
                return "Station Walk";
            }
        }

        public string WalkContextBadgeLabelSnapshot => _quickActionsContextBadgeText != null ? _quickActionsContextBadgeText.text : string.Empty;
        public string ActiveFocusSummarySnapshot => _contextFocusStripText != null ? _contextFocusStripText.text : string.Empty;
        public string LastStanceTransitionNotice => _lastStanceTransitionNotice;
        public int LastTriggeredActionSlotIndex => _lastTriggeredActionSlotIndex;
        public string LastTriggeredActionSlotContext => _lastTriggeredActionSlotContext;
        public bool IsStancePulseActive => Time.unscaledTime <= _stancePulseUntilTime;

        /// <summary>
        /// Wave 194: Refreshes the unified 5-stance Focus/Target readout strip and triggers
        /// stance-swap transition feedback whenever the active stance changes.
        /// </summary>
        public void RefreshUnifiedFocusAndStanceFeedback(string explicitFocusLabel = null)
        {
            string stance = ActiveActionBarContext;
            if (!string.IsNullOrEmpty(_lastAnnouncedActionBarContext) &&
                !string.Equals(_lastAnnouncedActionBarContext, stance, StringComparison.Ordinal))
            {
                _lastStanceTransitionNotice = $"Stance -> {stance} ([1]-[8] Hotbar Ready)";
                _stancePulseUntilTime = Time.unscaledTime + 0.60f;
            }
            _lastAnnouncedActionBarContext = stance;

            string detail;
            string arrival = string.Empty;
            if (!string.IsNullOrWhiteSpace(explicitFocusLabel))
            {
                detail = explicitFocusLabel.Trim();
            }
            else if (stance == "Ground Combat")
            {
                string lockLbl = Overlays != null ? Overlays.LockBestHostileButtonSnapshot : string.Empty;
                detail = !string.IsNullOrWhiteSpace(lockLbl) ? $"Target: {lockLbl}" : "Scope Active · Press [3] Lock";
            }
            else if (stance == "Surface Rig")
            {
                string site = Overlays != null && Overlays.IsSurfaceReturnPortButtonVisible
                    ? "Ore Stowed · Return Ready"
                    : "Surface Prospector Rig Active";
                detail = site;
            }
            else if (stance == "Space Helm")
            {
                string dest = _boundTradeState != null && !string.IsNullOrWhiteSpace(_boundTradeState.SelectedDestinationPort)
                    ? _boundTradeState.SelectedDestinationPort
                    : "stickney";
                detail = (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
                    ? $"Voyage Active -> {dest}"
                    : $"Route -> {dest}";
            }
            else if (stance == "Ship Deck")
            {
                string port = _boundTradeState != null && _boundTradeState.IsOnPad ? $"On the pad at {_boundTradeState.ShipPortName}"
                    : !string.IsNullOrWhiteSpace(_activePortHint) ? _activePortHint.ToUpperInvariant() : "DOCKED";
                arrival = ArrivalMarkup(_boundTradeState);
                detail = _boundTradeState != null && _boundTradeState.HasActiveVoyage
                    ? "Ship Deck · Under Way"
                    : arrival.Length > 0 ? arrival : $"Ship Deck · {port}";
            }
            else
            {
                string focusTitle = _interactBanner != null && _interactBanner.activeSelf && _interactTitleText != null
                    ? _interactTitleText.text
                    : string.Empty;
                detail = !string.IsNullOrWhiteSpace(focusTitle)
                    ? $"Focus: {focusTitle} [E]"
                    : $"Room: {(_lastQuickActionKey ?? "Station")}";
            }

            if (_contextFocusStripText != null)
            {
                // Only the line of the arrival is markup. The others hold names as they come.
                _contextFocusStripText.supportRichText = arrival.Length > 0;
                _contextFocusStripText.text = $"{stance} | {detail}";
            }
        }

        public void SetWalkQuickActionsVisible(bool visible)
        {
            if (_quickActionsStripPanel != null && _quickActionsStripPanel.activeSelf != visible)
                _quickActionsStripPanel.SetActive(visible);
            if (_contextFocusStripPanel != null && _contextFocusStripPanel.activeSelf != visible)
                _contextFocusStripPanel.SetActive(visible);
        }

        public void RefreshContextualQuickActions(string roomOrModeKey, bool isSeatedAtHelm)
        {
            if (_quickActionsContainer == null) return;
            string normalizedKey = roomOrModeKey ?? string.Empty;
            bool isUnderWayNow = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
            bool hullWreckedNow = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
            bool dockingActiveNow = _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
            bool onPadNow = _boundTradeState != null && _boundTradeState.IsOnPad;
            bool ashoreBlockedNow = hullWreckedNow || dockingActiveNow || isUnderWayNow || onPadNow;
            bool sailBlockedNow = hullWreckedNow || dockingActiveNow;
            bool atPortNow = !ashoreBlockedNow && _boundTradeState != null && _boundTradeState.AtBerth && _boundTradeState.ShipDockedPort.Length > 0;
            bool refitHoldBlockedNow = ComputeRegistryRefitHoldBlocked();
            ComputeStep6MiningReadiness(out bool needsRigRecoveryNow, out bool oreHoldReadyNow);
            ComputeOriginPortDockedQuickActionState(out bool originRestockBlockedNow, out bool dockedStationBeforeSurfaceNow, out var stepAshoreReasonNow);
            if (ashoreBlockedNow)
            {
                originRestockBlockedNow = false;
                stepAshoreReasonNow = DockedStepAshoreReason.None;
            }
            MushActiveQuest secondaryReadyNow = QuestJournal?.FindSecondaryReadyTurnInQuest();
            string secondaryKeyNow = secondaryReadyNow != null ? (secondaryReadyNow.Key ?? string.Empty) : string.Empty;
            ComputeBerthBoardingReadiness(
                normalizedKey,
                out bool berthLowSuppliesNow,
                out bool berthLowFuelNow,
                out bool berthReadyNow,
                out string berthSummaryNow);
            ComputeDockedInteriorCommercialCues(
                out int interiorSellCrNow,
                out int interiorFuelAddNow,
                out int interiorStoresAddNow);
            if (ashoreBlockedNow)
            {
                interiorSellCrNow = 0;
                interiorFuelAddNow = 0;
                interiorStoresAddNow = 0;
            }
            BerthBoardingSummarySnapshot = berthSummaryNow;
            IsBerthLowSuppliesWarning = berthLowSuppliesNow;
            string arrivalNow = atPortNow && !isSeatedAtHelm ? ArrivalMarkup(_boundTradeState) : string.Empty;
            // A walk is ahead of the server: what can be done in the room is known once the server has the player there.
            bool questWantsTrade = !needsRigRecoveryNow && QuestJournal != null && QuestJournal.TradesIn(_boundTradeState, normalizedKey);
            bool questWantsWorks = QuestJournal != null && QuestJournal.WantsWorksIn(normalizedKey);
            if (_lastQuickActionKey == normalizedKey &&
                _lastQuickActionQuestTrade == questWantsTrade &&
                _lastQuickActionQuestWorks == questWantsWorks &&
                _lastQuickActionArrival == arrivalNow &&
                _lastQuickActionSeated == isSeatedAtHelm &&
                _lastQuickActionUnderWay == isUnderWayNow &&
                _lastQuickActionOnPad == onPadNow &&
                _lastQuickActionAtPort == atPortNow &&
                _lastQuickActionHullWrecked == hullWreckedNow &&
                _lastQuickActionDockingActive == dockingActiveNow &&
                _lastQuickActionRefitBlocked == refitHoldBlockedNow &&
                _lastQuickActionNeedsRigRecovery == needsRigRecoveryNow &&
                _lastQuickActionOreHoldReady == oreHoldReadyNow &&
                _lastQuickActionOriginRestockBlocked == originRestockBlockedNow &&
                _lastQuickActionDockedBeforeSurface == dockedStationBeforeSurfaceNow &&
                _lastQuickActionStepAshoreReason == stepAshoreReasonNow &&
                _lastQuickActionBerthLowSupplies == berthLowSuppliesNow &&
                _lastQuickActionBerthLowFuel == berthLowFuelNow &&
                _lastQuickActionBerthReady == berthReadyNow &&
                _lastQuickActionInteriorSellCr == interiorSellCrNow &&
                _lastQuickActionInteriorFuelAdd == interiorFuelAddNow &&
                _lastQuickActionInteriorStoresAdd == interiorStoresAddNow &&
                string.Equals(_lastQuickActionSecondaryTurnInKey ?? string.Empty, secondaryKeyNow, StringComparison.Ordinal))
            {
                if (_helmFlightBar != null)
                    _helmFlightBar.SetActive(isSeatedAtHelm);
                if (!isSeatedAtHelm && _bridgeHoloCtrlStrip != null)
                    _bridgeHoloCtrlStrip.SetActive(false);
                Overlays?.SetHelmSeatedVisible(isSeatedAtHelm);
                return;
            }
            _lastQuickActionKey = normalizedKey;
            _lastQuickActionQuestTrade = questWantsTrade;
            _lastQuickActionQuestWorks = questWantsWorks;
            _lastQuickActionSeated = isSeatedAtHelm;
            _lastQuickActionUnderWay = isUnderWayNow;
            _lastQuickActionOnPad = onPadNow;
            _lastQuickActionAtPort = atPortNow;
            _lastQuickActionHullWrecked = hullWreckedNow;
            _lastQuickActionDockingActive = dockingActiveNow;
            _lastQuickActionRefitBlocked = refitHoldBlockedNow;
            _lastQuickActionNeedsRigRecovery = needsRigRecoveryNow;
            _lastQuickActionOreHoldReady = oreHoldReadyNow;
            _lastQuickActionOriginRestockBlocked = originRestockBlockedNow;
            _lastQuickActionDockedBeforeSurface = dockedStationBeforeSurfaceNow;
            _lastQuickActionStepAshoreReason = stepAshoreReasonNow;
            _lastQuickActionSecondaryTurnInKey = secondaryKeyNow;
            _lastQuickActionArrival = arrivalNow;
            _lastQuickActionBerthLowSupplies = berthLowSuppliesNow;
            _lastQuickActionBerthLowFuel = berthLowFuelNow;
            _lastQuickActionBerthReady = berthReadyNow;
            _lastQuickActionInteriorSellCr = interiorSellCrNow;
            _lastQuickActionInteriorFuelAdd = interiorFuelAddNow;
            _lastQuickActionInteriorStoresAdd = interiorStoresAddNow;

            for (int i = _quickActionsContainer.childCount - 1; i >= 0; i--)
                DestroySafe(_quickActionsContainer.GetChild(i).gameObject);
            _quickSlotActions.Clear();
            _quickSlotLabels.Clear();
            _quickSlotButtons.Clear();
            HighlightedQuestQuickActionCount = 0;

            bool isShipDeck = normalizedKey.StartsWith("interior:", StringComparison.OrdinalIgnoreCase);
            if (_quickActionsContextBadgeText != null)
                _quickActionsContextBadgeText.text = isShipDeck ? "Ship Deck" : "Station Walk";
            if (_quickActionsContextBadgeBg != null)
                _quickActionsContextBadgeBg.color = isShipDeck
                    ? new Color(0.60f, 0.40f, 0.08f, 0.96f)
                    : new Color(0.10f, 0.42f, 0.58f, 0.96f);

            if (_helmFlightBar != null)
                _helmFlightBar.SetActive(isSeatedAtHelm);
            Overlays?.SetHelmSeatedVisible(isSeatedAtHelm);
            RefreshUnifiedFocusAndStanceFeedback();

            var activeQuest = QuestJournal?.GetTrackedActiveQuest();
            string suggestedCmd = string.Empty;
            bool hasSuggested = activeQuest != null && QuestJournal.TryGetSuggestedCommand(activeQuest, out _, out suggestedCmd);
            bool questWantsEnroll = hasSuggested && suggestedCmd.StartsWith("+coop/enroll", StringComparison.OrdinalIgnoreCase);
            bool questWantsRefit = hasSuggested && suggestedCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase);

            // A captain who stands in the port that the quest names does not sail for it, unless they have
            // still to fetch the goods that they sell there.
            bool questWantsSailing = !needsRigRecoveryNow && QuestJournal != null && QuestJournal.TryGetActiveDestinationPort(out var questPort) && questPort.QuestTitle == activeQuest?.Title &&
                (!string.Equals(questPort.PortId, TacSimQuestJournal.InferStationPortFromRoomEntry(roomOrModeKey), StringComparison.OrdinalIgnoreCase) ||
                 (QuestJournal.TryGetActiveTradeNeed(out var questGoods) && questGoods.WantsSell && questGoods.QuestTitle == questPort.QuestTitle &&
                  questGoods.Aboard(_boundTradeState) < questGoods.TargetQuantity));
            // Not while the next step of the tour waits elsewhere.
            bool questWantsMining = activeQuest != null && QuestJournal.TryGetActiveSurfaceMiningStatus(out var activeMining) && !activeMining.MineDone;

            if (isSeatedAtHelm)
            {
                SetQuestDeskRoom(string.Empty);
                if (_interactBanner != null)
                    _interactBanner.SetActive(false);
                SyncHelmBarMode();
                bool hasStepAshoreNow = !needsRigRecoveryNow && !originRestockBlockedNow && stepAshoreReasonNow != DockedStepAshoreReason.None;
                bool sailQ = !needsRigRecoveryNow && !originRestockBlockedNow && !hasStepAshoreNow && (questWantsSailing || questWantsMining || oreHoldReadyNow);
                bool isUnderWay = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
                if (onPadNow)
                {
                    AddPadHelmButtons(questWantsMining, sailBlockedNow);
                    return;
                }
                AddQuickBtn("Stand Up", () => OnStandFromHelmRequested?.Invoke());
                if (needsRigRecoveryNow)
                    AddQuickBtn($"[!] Recover Rig {TacSimRecoverRig.Slot ?? 1}", () => OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command), tone: QuickActionTone.Recover, rigOrder: TacSimRecoverRig.Command);
                else if (originRestockBlockedNow)
                    AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                else if (hasStepAshoreNow)
                    AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                else if (atPortNow)
                    AddQuickBtn(interiorSellCrNow > 0 ? $"Step Ashore — Sell ~{interiorSellCrNow}cr" : "Step Ashore",
                        () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: interiorSellCrNow > 0 ? QuickActionTone.Ready : QuickActionTone.Default);
                if (!isUnderWay)
                {
                    AddQuickBtn(
                        sailQ ? "[Q] Sailing Plan" : "Sailing Plan",
                        () => OnCommandSubmitted?.Invoke("ui:open_sailing"),
                        sailQ,
                        oreHoldReadyNow ? QuickActionTone.Ready : (sailQ ? QuickActionTone.Quest : QuickActionTone.Default));
                    if (!sailBlockedNow)
                        AddQuickBtn("Depart / Undock", () => OnCommandSubmitted?.Invoke("action:undock_selected"), isQuestHighlight: sailQ, tone: QuickActionTone.Ready);
                }
                else
                {
                    AddQuickBtn("Solar Map [M]", () => OnCommandSubmitted?.Invoke("ui:open_map"));
                    AddQuickBtn("Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"));
                    if (!sailBlockedNow)
                        AddQuickBtn("Eng Sim Bay", () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: QuickActionTone.Ready);
                }
                if (!dockingActiveNow)
                    AddQuickBtn("Orbital View", () => OnCameraModeRequested?.Invoke(CameraRigMode.OrbitalExterior));
                AddQuickBtn("Bridge Holo", () => OnCameraModeRequested?.Invoke(CameraRigMode.ShipBridgeHolo));
                return;
            }

            bool suppressCrumb = isShipDeck &&
                (sailBlockedNow || (onPadNow && normalizedKey is ("interior:airlock" or "interior:hold" or "interior:bay" or "interior:bridge")) || (ashoreBlockedNow && string.Equals(_questBreadcrumbCommand, "+ship/leave", StringComparison.OrdinalIgnoreCase)));
            if (!suppressCrumb && !string.IsNullOrEmpty(_questBreadcrumbLabel) && !string.IsNullOrEmpty(_questBreadcrumbCommand))
            {
                string crumbCmd = _questBreadcrumbCommand;
                AddQuickBtn(_questBreadcrumbLabel, () => OnCommandSubmitted?.Invoke(crumbCmd), isQuestHighlight: true);
            }
            if (secondaryReadyNow != null &&
                !normalizedKey.StartsWith("interior:", StringComparison.OrdinalIgnoreCase))
            {
                string secFinishCmd = secondaryReadyNow.FinishCmd;
                AddQuickBtn($"[?] Turn In: {secondaryReadyNow.Title}", () => OnCommandSubmitted?.Invoke(secFinishCmd), isQuestHighlight: true, tone: QuickActionTone.Ready);
            }

            bool crumbIsBoard = string.Equals(_questBreadcrumbCommand, "+ship/board", StringComparison.OrdinalIgnoreCase);
            bool crumbIsLeave = string.Equals(_questBreadcrumbCommand, "+ship/leave", StringComparison.OrdinalIgnoreCase);
            bool crumbIsBay = string.Equals(_questBreadcrumbCommand, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(_questBreadcrumbCommand, "+tv/bay", StringComparison.OrdinalIgnoreCase);

            // The works takes orders from every room of its port, so this marks no desk.
            if (questWantsWorks)
                AddQuickBtn("[Q] Works Desk", () => OnCommandSubmitted?.Invoke(TacSimQuestProgress.OpenWorks), isQuestHighlight: true);

            int firstRoomSlot = _quickSlotLabels.Count;
            switch (onPadNow && AddPadDeckButtons(roomOrModeKey) ? string.Empty : roomOrModeKey)
            {
                case "" when onPadNow:
                    break;
                case "room.welcome_hall":
                    AddQuickBtn("Simulator Annexe", () => OnCommandSubmitted?.Invoke("simulator"));
                    AddQuickBtn("Tutorial East", () => OnCommandSubmitted?.Invoke("east"));
                    AddQuickBtn("OOC Lounge", () => OnCommandSubmitted?.Invoke("south"));
                    AddQuickBtn("Return to Station", () => OnCommandSubmitted?.Invoke("+ic"));
                    break;
                case "room.simulator_lobby":
                    AddQuickBtn("Simulator Console", () => Overlays?.ShowArenaLobbyModal(true));
                    AddQuickBtn("Red Bay (North)", () => OnCommandSubmitted?.Invoke("red"));
                    AddQuickBtn("Blue Bay (South)", () => OnCommandSubmitted?.Invoke("blue"));
                    AddQuickBtn("Sim Status", () => OnCommandSubmitted?.Invoke("sim status"));
                    AddQuickBtn("Match History", () => OnCommandSubmitted?.Invoke("sim history"));
                    AddQuickBtn("Start Match", () => OnCommandSubmitted?.Invoke("sim start"));
                    AddQuickBtn("Return to Station", () => OnCommandSubmitted?.Invoke("+ic"));
                    break;
                case "room.sim_red":
                case "room.sim_blue":
                    AddQuickBtn("Board Sim Pod", () => OnCommandSubmitted?.Invoke("board"));
                    AddQuickBtn("Simulator Console", () => Overlays?.ShowArenaLobbyModal(true));
                    AddQuickBtn("Sim Status", () => OnCommandSubmitted?.Invoke("sim status"));
                    AddQuickBtn("Match History", () => OnCommandSubmitted?.Invoke("sim history"));
                    AddQuickBtn("Back to Lobby", () => OnCommandSubmitted?.Invoke("lobby"));
                    AddQuickBtn("Return to Station", () => OnCommandSubmitted?.Invoke("+ic"));
                    break;
                case "room.p11_service":
                    AddQuickBtn("Shipyard", () => OnCommandSubmitted?.Invoke("ui:open_industry"));
                    AddQuickBtn("Shipyard Bay", () => OnCommandSubmitted?.Invoke("+bay ship"));
                    AddQuickBtn(questWantsTrade ? QuestBoardLabel : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "room.c05_registry":
                    bool refitHoldBlocked = refitHoldBlockedNow;
                    AddQuickBtn("Co-op Terms", () => OnCommandSubmitted?.Invoke("+coop"));
                    AddQuickBtn(questWantsEnroll ? "[Q] Enroll Charter Hull" : "Enrol Charter Hull", () => OnCommandSubmitted?.Invoke("ui:open_coop_enrol"), questWantsEnroll);
                    if (refitHoldBlocked)
                    {
                        AddQuickBtn("[Q] Clear Hold (Exchange)", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                        AddQuickBtn("Co-op Yard", () => OnCommandSubmitted?.Invoke("ui:open_yard"));
                    }
                    else
                    {
                        AddQuickBtn(
                            questWantsRefit ? "[Q] Co-op Yard" : "Co-op Yard",
                            () => OnCommandSubmitted?.Invoke("ui:open_yard"),
                            questWantsRefit,
                            questWantsRefit ? QuickActionTone.Ready : QuickActionTone.Default);
                    }
                    AddQuickBtn("Statement", () => OnCommandSubmitted?.Invoke("+coop/statement"));
                    break;
                case "room.l05_registry":
                    AddQuickBtn("Co-op Terms", () => OnCommandSubmitted?.Invoke("+coop"));
                    AddQuickBtn(questWantsEnroll ? "[Q] Enroll Charter Hull" : "Enrol Charter Hull", () => OnCommandSubmitted?.Invoke("ui:open_coop_enrol"), questWantsEnroll);
                    AddQuickBtn("Statement", () => OnCommandSubmitted?.Invoke("+coop/statement"));
                    break;
                case "room.c07_exchange":
                    if (needsRigRecoveryNow)
                        AddQuickBtn($"[!] Recover Rig {TacSimRecoverRig.Slot ?? 1}", () => OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command), tone: QuickActionTone.Recover, rigOrder: TacSimRecoverRig.Command);
                    AddQuickBtn(questWantsTrade ? QuestBoardLabel : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    // These open a window whose buttons ask for a second press, so a number key spends nothing (Q-53-7).
                    bool wantsLicense = QuestJournal != null && QuestJournal.Wants(TacSimQuestJournal.LicenseStep);
                    bool wantsRig = QuestJournal != null && QuestJournal.Wants(TacSimQuestJournal.RigStep);
                    bool licenseNow = wantsLicense && QuestJournal.Wants(TacSimQuestJournal.LicenseStep, tracked: true);
                    bool rigNow = wantsRig && QuestJournal.Wants(TacSimQuestJournal.RigStep, tracked: true);
                    if (wantsLicense) AddQuickBtn(licenseNow ? "[Q] Buy License" : "Buy License", () => OnCommandSubmitted?.Invoke(TacSimQuestJournal.OpenFitOut), licenseNow);
                    if (wantsRig) AddQuickBtn(rigNow ? "[Q] Lease Rig" : "Lease Rig", () => OnCommandSubmitted?.Invoke(TacSimQuestJournal.OpenFitOut), rigNow);
                    if (!wantsLicense && !wantsRig && HasProspectorWithoutRig) AddQuickBtn("License & Rig", () => OnCommandSubmitted?.Invoke(TacSimQuestJournal.OpenFitOut));
                    AddQuickBtn("Credits", () => OnCommandSubmitted?.Invoke("+credit"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    break;
                case "room.c08_chandlery":
                case "room.p07_receiving":
                case "room.p08_exchange":
                case "room.p09_commissary":
                case "room.l07_exchange":
                    AddQuickBtn(questWantsTrade ? QuestBoardLabel : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    AddQuickBtn("Credits", () => OnCommandSubmitted?.Invoke("+credit"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    break;
                case "room.c14_dockmaster":
                case "room.p05_harbourmaster":
                case "room.l12_dockmaster":
                    AddQuickBtn((questWantsSailing || questWantsMining || oreHoldReadyNow) ? "[Q] Sailing & Route Plan" : "Sailing & Route Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), questWantsSailing || questWantsMining || oreHoldReadyNow, oreHoldReadyNow ? QuickActionTone.Ready : QuickActionTone.Default);
                    AddQuickBtn(questWantsTrade ? QuestBoardLabel : "Visual Trade Board", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "room.c01_berth_gallery":
                case "room.p01_berth_gallery":
                case "room.l01_berth_gallery":
                    if (!needsRigRecoveryNow && berthLowSuppliesNow)
                    {
                        AddQuickBtn("[!] Top Up Supplies (Exchange)", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), tone: QuickActionTone.Warn);
                    }
                    if (!crumbIsBoard)
                    {
                        if (needsRigRecoveryNow)
                            AddQuickBtn("[!] Board Ship (Recover)", () => OnCommandSubmitted?.Invoke("+ship/board"), tone: QuickActionTone.Recover);
                        else if (berthLowSuppliesNow)
                            AddQuickBtn(berthLowFuelNow ? "Board Ship (Low Fuel)" : "Board Ship (Low Stores)", () => OnCommandSubmitted?.Invoke("+ship/board"), tone: QuickActionTone.Warn);
                        else
                            AddQuickBtn("Board Ship", () => OnCommandSubmitted?.Invoke("+ship/board"));
                    }
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn((questWantsSailing || questWantsMining || oreHoldReadyNow) ? "[Q] Sailing Plan" : "Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), questWantsSailing || questWantsMining || oreHoldReadyNow, oreHoldReadyNow ? QuickActionTone.Ready : QuickActionTone.Default);
                    break;
                case "interior:airlock":
                    if (!crumbIsLeave && !ashoreBlockedNow)
                    {
                        if (!needsRigRecoveryNow && originRestockBlockedNow)
                            AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                        else if (!needsRigRecoveryNow && stepAshoreReasonNow != DockedStepAshoreReason.None)
                            AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                        else if (!needsRigRecoveryNow && interiorSellCrNow > 0)
                            AddQuickBtn($"Step Ashore — Sell ~{interiorSellCrNow}cr", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
                        else if (!needsRigRecoveryNow && interiorFuelAddNow > 0)
                            AddQuickBtn($"Step Ashore (Refuel +{interiorFuelAddNow}t)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                        else if (!needsRigRecoveryNow && interiorStoresAddNow > 0)
                            AddQuickBtn($"Step Ashore (Restock +{interiorStoresAddNow}d)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                        else
                            AddQuickBtn("Cycle Ashore", () => OnCommandSubmitted?.Invoke("+ship/leave"));
                    }
                    AddQuickBtn("Go to Bridge", () => OnCommandSubmitted?.Invoke("action:goto_bridge"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "interior:hold":
                    if (!needsRigRecoveryNow && !oreHoldReadyNow && originRestockBlockedNow)
                        AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    else if (!needsRigRecoveryNow && stepAshoreReasonNow != DockedStepAshoreReason.None)
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && dockedStationBeforeSurfaceNow)
                        AddQuickBtn("[Q] Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorSellCrNow > 0)
                        AddQuickBtn($"Step Ashore — Sell ~{interiorSellCrNow}cr", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorFuelAddNow > 0)
                        AddQuickBtn($"Step Ashore (Refuel +{interiorFuelAddNow}t)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorStoresAddNow > 0)
                        AddQuickBtn($"Step Ashore (Restock +{interiorStoresAddNow}d)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    AddQuickBtn("Hold Manifest", () => OnCommandSubmitted?.Invoke("ui:open_ship_hold"), tone: QuickActionTone.Ready);
                    AddQuickBtn("Hold Load Cells", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    AddQuickBtn(questWantsTrade ? "[Q] Trade Summary" : "Trade Summary", () => OnCommandSubmitted?.Invoke("ui:open_exchange"), questWantsTrade);
                    if (needsRigRecoveryNow)
                        AddQuickBtn("[!] Vehicle Bay (Recover)", () => OnCommandSubmitted?.Invoke("+tv/bay in"), tone: QuickActionTone.Recover);
                    else if (!crumbIsBay)
                    {
                        bool highlightBay = questWantsMining && !originRestockBlockedNow && !dockedStationBeforeSurfaceNow && stepAshoreReasonNow == DockedStepAshoreReason.None;
                        AddQuickBtn(highlightBay ? "[Q] Vehicle Bay" : "Vehicle Bay", () => OnCommandSubmitted?.Invoke("+tv/bay in"), highlightBay);
                    }
                    if (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None)
                        AddQuickBtn("[Q] Sailing Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), tone: QuickActionTone.Ready);
                    break;
                case "interior:bay":
                    if (needsRigRecoveryNow)
                    {
                        AddQuickBtn($"[!] Recover Rig {TacSimRecoverRig.Slot ?? 1}", () => OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command), tone: QuickActionTone.Recover, rigOrder: TacSimRecoverRig.Command);
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                    }
                    else if (originRestockBlockedNow)
                    {
                        AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                    }
                    else if (stepAshoreReasonNow != DockedStepAshoreReason.None)
                    {
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                    }
                    else if (oreHoldReadyNow)
                    {
                        AddQuickBtn("[Q] Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"), tone: QuickActionTone.Ready);
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                    }
                    else if (dockedStationBeforeSurfaceNow)
                    {
                        if (!sailBlockedNow && QuestJournal.TryGetActiveDestinationPort(out var mineSite))
                            AddQuickBtn($"[Q] Plan: {mineSite.PortLabel}", () => OnCommandSubmitted?.Invoke(TacSimPassages.Command(_boundTradeState, "+ship/plan", mineSite.PortId)), isQuestHighlight: true, tone: QuickActionTone.Ready);
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                    }
                    else
                    {
                        AddQuickBtn("Rig Status", () => OnCommandSubmitted?.Invoke("+tv"));
                        AddQuickBtn("Back to Hold", () => OnCommandSubmitted?.Invoke("+tv/bay out"));
                    }
                    break;
                case "interior:bridge":
                    if (needsRigRecoveryNow)
                        AddQuickBtn($"[!] Recover Rig {TacSimRecoverRig.Slot ?? 1}", () => OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command), tone: QuickActionTone.Recover, rigOrder: TacSimRecoverRig.Command);
                    else if (originRestockBlockedNow)
                        AddQuickBtn("[!] Step Ashore (Restock)", () => OnCommandSubmitted?.Invoke("+ship/leave"), isQuestHighlight: true, tone: QuickActionTone.Warn);
                    else if (stepAshoreReasonNow != DockedStepAshoreReason.None)
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                    else if (!oreHoldReadyNow && interiorSellCrNow > 0)
                        AddQuickBtn($"Step Ashore — Sell ~{interiorSellCrNow}cr", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
                    else if (!oreHoldReadyNow && interiorFuelAddNow > 0)
                        AddQuickBtn($"Step Ashore (Refuel +{interiorFuelAddNow}t)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    else if (!oreHoldReadyNow && interiorStoresAddNow > 0)
                        AddQuickBtn($"Step Ashore (Restock +{interiorStoresAddNow}d)", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Warn);
                    bool bridgeFlightQ = !needsRigRecoveryNow && !originRestockBlockedNow && stepAshoreReasonNow == DockedStepAshoreReason.None && (questWantsSailing || questWantsMining);
                    AddQuickBtn(bridgeFlightQ ? "[Q] Take Helm" : "Take Helm", () => OnCommandSubmitted?.Invoke("seat:helm"), bridgeFlightQ);
                    AddQuickBtn((bridgeFlightQ || (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None)) ? "[Q] Sailing & Route Plan" : "Sailing & Route Plan", () => OnCommandSubmitted?.Invoke("ui:open_sailing"), bridgeFlightQ || (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None), (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None) ? QuickActionTone.Ready : QuickActionTone.Default);
                    if (!sailBlockedNow)
                    {
                        AddQuickBtn("Preview Route", () => OnCommandSubmitted?.Invoke("+ship/plan"));
                        var bridgeSimCareer = Overlays?.BoundArena != null
                            ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                            : null;
                        string engSimLabel = bridgeSimCareer != null
                            ? $"Eng Sim Bay ({(bridgeSimCareer.AllAce ? "All Ace" : $"{bridgeSimCareer.ClearedDrills}/{bridgeSimCareer.TotalDrills}")})"
                            : "Eng Sim Bay";
                        if (_boundTradeState != null && _boundTradeState.HasActiveVoyage)
                            AddQuickBtn(engSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: QuickActionTone.Ready);
                        else
                            AddQuickBtn(engSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"));
                    }
                    break;
                case "interior:crew":
                    var crewSimCareer = Overlays?.BoundArena != null
                        ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                        : null;
                    string crewEngSimLabel = crewSimCareer != null
                        ? $"Eng Sim Bay ({(crewSimCareer.AllAce ? "All Ace" : $"{crewSimCareer.ClearedDrills}/{crewSimCareer.TotalDrills}")})"
                        : "Eng Sim Bay";
                    AddQuickBtn("Ship Log & Board", () => OnCommandSubmitted?.Invoke("ui:open_ship_log"), tone: QuickActionTone.Ready);
                    AddQuickBtn("Async Leaderboard", () => OnCommandSubmitted?.Invoke("sim tournament"));
                    if (!sailBlockedNow)
                        AddQuickBtn(crewEngSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: (_boundTradeState != null && _boundTradeState.HasActiveVoyage) ? QuickActionTone.Ready : QuickActionTone.Default);
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    break;
                case "interior:passage":
                    var passageSimCareer = Overlays?.BoundArena != null
                        ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                        : null;
                    string passageEngSimLabel = passageSimCareer != null
                        ? $"Eng Sim Bay ({(passageSimCareer.AllAce ? "All Ace" : $"{passageSimCareer.ClearedDrills}/{passageSimCareer.TotalDrills}")})"
                        : "Eng Sim Bay";
                    AddQuickBtn("Look Around", () => OnCommandSubmitted?.Invoke("look"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    if (!sailBlockedNow)
                        AddQuickBtn(passageEngSimLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), tone: (_boundTradeState != null && _boundTradeState.HasActiveVoyage) ? QuickActionTone.Ready : QuickActionTone.Default);
                    break;
                case "interior:engineering":
                    // Wave 196 + Wave 207: Engineering houses the hull-isolated Combat Simulator Bay
                    // and surfaces live career medal progress + 1-click recommended next drill on slot [2].
                    if (!sailBlockedNow)
                    {
                        var engSimCareer = Overlays?.BoundArena != null
                            ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills)
                            : null;
                        string simBayBtnLabel = engSimCareer != null
                            ? $"Combat Sim Bay ({(engSimCareer.AllAce ? "All Ace" : $"{engSimCareer.ClearedDrills}/{engSimCareer.TotalDrills}")})"
                            : "Combat Sim Bay";
                        AddQuickBtn(simBayBtnLabel, () => OnCommandSubmitted?.Invoke("ui:goto_engineering"), isQuestHighlight: true, tone: QuickActionTone.Ready);
                        if (engSimCareer != null && !string.IsNullOrEmpty(engSimCareer.RecommendedDrillId))
                        {
                            string recId = engSimCareer.RecommendedDrillId;
                            AddQuickBtn(engSimCareer.RecommendedActionLabel, () => OnCommandSubmitted?.Invoke($"sim drill {recId}"), tone: QuickActionTone.Quest);
                        }
                    }
                    else
                    {
                        AddQuickBtn("Drill: Gunnery", () => OnCommandSubmitted?.Invoke("sim drill gunnery"));
                    }
                    AddQuickBtn("Async Leaderboard", () => OnCommandSubmitted?.Invoke("sim tournament"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn("Ship Hold", () => OnCommandSubmitted?.Invoke("+ship/hold"));
                    break;
                default:
                    AddQuickBtn("Look Around", () => OnCommandSubmitted?.Invoke("look"));
                    AddQuickBtn("Ship Status", () => OnCommandSubmitted?.Invoke("+ship"));
                    AddQuickBtn("Credits", () => OnCommandSubmitted?.Invoke("+credit"));
                    AddQuickBtn("OOC Portal (ooc)", () => OnCommandSubmitted?.Invoke("ooc"));
                    break;
            }
            if (isShipDeck && arrivalNow.Length > 0 && !_quickSlotLabels.Exists(label => label.Contains("Ashore")))
                AddQuickBtn("Step Ashore", () => OnCommandSubmitted?.Invoke("+ship/leave"), tone: QuickActionTone.Ready);
            int questSlot = isShipDeck ? -1 : _quickSlotLabels.FindIndex(firstRoomSlot, l => l.StartsWith("[Q]", StringComparison.Ordinal));
            // A counter can have several shops, and the mark goes over the one that trades the good.
            string questGood = questSlot >= 0 && _quickSlotLabels[questSlot] == QuestBoardLabel && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var deskNeed, out _)
                ? deskNeed.CommoditySlug
                : string.Empty;
            SetQuestDeskRoom(questSlot >= 0 ? roomOrModeKey : string.Empty, questGood);
        }

        /// <param name="rigOrder">The order of a rig that it gives, if it gives one.</param>
        private void AddQuickBtn(string label, Action onClick, bool isQuestHighlight = false, QuickActionTone tone = QuickActionTone.Default, string rigOrder = null)
        {
            int slotNum = _quickSlotActions.Count + 1;
            _quickSlotActions.Add(onClick);
            _quickSlotLabels.Add(label ?? string.Empty);
            if (tone == QuickActionTone.Default && isQuestHighlight)
                tone = QuickActionTone.Quest;
            if (tone != QuickActionTone.Default)
                HighlightedQuestQuickActionCount++;
            Color bg;
            Color badgeColor;
            switch (tone)
            {
                case QuickActionTone.Recover:
                    bg = new Color(0.46f, 0.12f, 0.12f, 0.98f);
                    badgeColor = new Color(1f, 0.56f, 0.50f, 0.98f);
                    break;
                case QuickActionTone.Ready:
                    bg = new Color(0.08f, 0.36f, 0.24f, 0.98f);
                    badgeColor = new Color(0.42f, 0.98f, 0.70f, 0.98f);
                    break;
                case QuickActionTone.Warn:
                    bg = new Color(0.44f, 0.24f, 0.06f, 0.98f);
                    badgeColor = new Color(1f, 0.84f, 0.44f, 0.98f);
                    break;
                case QuickActionTone.Quest:
                    bg = QuestActionColor;
                    badgeColor = new Color(1f, 0.92f, 0.48f, 0.98f);
                    break;
                default:
                    bg = new Color(0.11f, 0.24f, 0.34f, 0.95f);
                    badgeColor = new Color(0.55f, 0.92f, 1f, 0.92f);
                    break;
            }
            var btn = CreateButton(_quickActionsContainer, label, bg, onClick);
            if (slotNum <= 9)
            {
                var badge = CreateText(btn.transform, slotNum.ToString(), 10, FontStyle.Bold, TextAnchor.UpperLeft, badgeColor);
                SetRect(badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -15f), new Vector2(18f, -1f));
                btn.GetComponentInChildren<Text>().rectTransform.offsetMin = new Vector2(14f, 2f);
            }
            _quickSlotButtons.Add(btn);
            if (rigOrder != null) RigProgress.Watch(btn, () => Overlays.SurfaceLine(rigOrder) ?? rigOrder);
        }
    }
}
