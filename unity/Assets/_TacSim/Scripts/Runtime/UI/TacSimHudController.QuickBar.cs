using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using TacSim.Character;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The acts on the keys 1 to 9 while the player walks (<see cref="TacSimQuickBar"/>) or sits at the helm (the older strip, with
    /// the line of the focus over it). Only one of the two is on the screen, and both take their words from here.
    /// </summary>
    public sealed partial class TacSimHudController
    {
        private TacSimQuickBar _quickBar;
        private readonly List<TacSimQuickSlot> _quickSlots = new List<TacSimQuickSlot>();
        /// <summary>The stage has a bar: the player walks or sits at the helm.</summary>
        private bool _stageHasQuickBar = true;
        private string _quickWhyOff;

        // The strip at the helm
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
        private Transform _quickStripSlots;
        /// <summary>What holds the buttons of the bar that is in use.</summary>
        private Transform _quickActionsContainer;
        private readonly List<Action> _quickSlotActions = new List<Action>();
        private readonly List<string> _quickSlotLabels = new List<string>();
        private readonly List<Button> _quickSlotButtons = new List<Button>();

        /// <summary>How far up from the lower edge of the screen the bar reaches, for what stands over it.</summary>
        internal float QuickBarTop => _lastQuickActionSeated == true || _quickBar == null ? 88f : _quickBar.Top;

        /// <summary>The color of an act that a quest asks for, in the action bar and in a talk window.</summary>
        private static readonly Color QuestActionColor = new Color(0.42f, 0.30f, 0.08f, 0.98f);

        private string _lastQuickActionKey;
        private bool _lastQuickActionQuestTrade;
        private bool _lastQuickActionQuestWorks;
        private bool _lastQuickActionCanEnroll;
        private bool? _lastQuickActionSeated;
        private bool? _lastQuickActionUnderWay;
        private bool? _lastQuickActionHullWrecked;
        private bool? _lastQuickActionDockingActive;
        private bool? _lastQuickActionRefitBlocked;
        private bool? _lastQuickActionNeedsRigRecovery;
        private int? _lastQuickActionRig;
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
            ClearQuickSlots();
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

            _quickBar = new TacSimQuickBar(_hudRoot.transform, _uiFont);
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
            _quickStripSlots = slotsRow.transform;
            _quickActionsContainer = _quickBar.Root;

            // Wave 194: Unified 5-Stance Focus / Target Telemetry & Stance-Swap Readout Strip
            _contextFocusStripPanel = CreatePanel(_hudRoot.transform, "ContextFocusStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 68f), new Vector2(-16f, 92f), new Color(0.05f, 0.11f, 0.17f, 0.88f));
            _contextFocusStripText = CreateText(_contextFocusStripPanel.transform, "Station Walk | Ready", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.92f, 1f));
            SetRect(_contextFocusStripText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            ShowQuickBar();
        }

        partial void HideQuickBar(bool h) => ShowQuickBar();

        /// <summary>The bar of the walk or the strip of the helm, and neither in the clean view or where the stage has bars of its own.</summary>
        private void ShowQuickBar()
        {
            if (_quickBar == null) return;
            bool on = _stageHasQuickBar && !_isCinematicHudActive;
            bool seated = _lastQuickActionSeated == true;
            void Show(GameObject one, bool shown)
            {
                if (one != null && one.activeSelf != shown) one.SetActive(shown);
            }
            Show(_quickBar.Root.gameObject, on && !seated && _quickSlots.Count > 0);
            Show(_quickActionsStripPanel, on && seated);
            Show(_contextFocusStripPanel, on && seated);
        }

        partial void FollowQuickBar() => StepQuickBar();

        /// <summary>In each frame: the size of the screen, what a rig wrote on its button, and the connection.</summary>
        internal void StepQuickBar()
        {
            if (_quickBar == null || !_quickBar.Root.gameObject.activeSelf) return;
            if (_quickWhyOff != WhyNothingGoes) SwitchQuickSlots();
            _quickBar.Follow(QuickBarScreen, SideWidth);
        }

        private float QuickBarScreen => ((RectTransform)_hudRoot.transform).rect.width;

        /// <summary>Without a connection the acts are off that send something, and the bar says why once.</summary>
        private void SwitchQuickSlots()
        {
            _quickWhyOff = WhyNothingGoes;
            bool any = false;
            for (int i = 0; i < _quickSlots.Count; i++)
            {
                if (!_quickSlots[i].NeedsConnection) continue;
                any = true;
                if (_quickSlots[i].RigOrder != null) RigProgress.SetOn(_quickSlotButtons[i], _quickWhyOff == null);
                else _quickSlotButtons[i].interactable = _quickWhyOff == null;
            }
            _quickBar.ShowWhy(any ? _quickWhyOff : null);
        }

        private void ClearQuickSlots()
        {
            foreach (var button in _quickSlotButtons)
            {
                if (button == null) continue;
                // It is gone at the end of the frame only, and the new one stands in its place already.
                button.gameObject.SetActive(false);
                DestroySafe(button.gameObject);
            }
            _quickSlots.Clear();
            _quickSlotActions.Clear();
            _quickSlotLabels.Clear();
            _quickSlotButtons.Clear();
            _quickBar?.Clear();
            HighlightedQuestQuickActionCount = 0;
        }

        /// <summary>Another character plays. The acts come back with the first room.</summary>
        partial void ResetQuickBar()
        {
            ClearQuickSlots();
            _lastQuickActionKey = null;
            _lastQuickActionSeated = null;
            _questBreadcrumbLabel = _questBreadcrumbCommand = string.Empty;
            SetQuestDeskRoom(string.Empty);
            ShowQuickBar();
        }

        public bool TriggerQuickActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _quickSlotActions.Count || !_quickSlotButtons[slotIndex].interactable)
                return false;
            _quickSlotActions[slotIndex]?.Invoke();
            return true;
        }

        internal IReadOnlyList<TacSimQuickSlot> QuickSlots => _quickSlots;

        /// <summary>What the button says now, and its mark before that: `[Q]` for the quest, and `[!]` where something is missing.</summary>
        public string GetQuickActionLabelForTests(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _quickSlotButtons.Count) return string.Empty;
            string says = _quickSlotButtons[slotIndex].GetComponentInChildren<Text>().text;
            return _lastQuickActionSeated == true ? says : _quickSlots[slotIndex].Mark + says;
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
                    AddQuickBtn("Ashore: clear hold", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                    break;
                case DockedStepAshoreReason.BuyCargo:
                    AddQuickBtn("Ashore: buy cargo", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                    break;
                case DockedStepAshoreReason.Refit:
                    AddQuickBtn("Ashore: refit", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Ready);
                    break;
                case DockedStepAshoreReason.Arrived:
                    AddQuickBtn("Step ashore", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Ready);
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
            AddQuickBtn(SentenceCase(act.Label), act.AtHelm && !onBridge ? "action:goto_bridge" : act.Command,
                isQuest: !recover, tone: recover ? TacSimQuickTone.Recover : TacSimQuickTone.Ready);
        }

        private void AddBayWalkButton(string label, bool isQuest = false)
        {
            if (ShipHasBay()) AddQuickBtn(label, "action:goto_bay", isQuest);
        }

        /// <summary>At the helm on a landing pad. The work is in the vehicle bay, and there is nothing to depart for before it is done.</summary>
        private void AddPadHelmButtons(bool questWantsMining, bool sailBlocked)
        {
            bool goesHome = QuestJournal != null && QuestJournal.TryGetPadAct(out var act) && act.AtHelm;
            if (goesHome) AddPadActButton(onBridge: true);
            AddBayWalkButton("Go to vehicle bay", questWantsMining && !goesHome);
            if (!goesHome) AddPadActButton(onBridge: true);
            AddQuickBtn("Stand up", () => OnStandFromHelmRequested?.Invoke());
            AddQuickBtn("Sailing plan", "ui:open_sailing", goesHome);
            if (!sailBlocked) AddQuickBtn("Depart / undock", "action:undock_selected", goesHome, TacSimQuickTone.Ready);
            AddQuickBtn("Bridge holo", () => OnCameraModeRequested?.Invoke(CameraRigMode.ShipBridgeHolo));
        }

        /// <summary>On the decks of a ship on a landing pad whose buttons would lead ashore. False on the other decks.</summary>
        private bool AddPadDeckButtons(string deck)
        {
            switch (deck)
            {
                case "interior:airlock":
                    AddPadActButton(onBridge: false);
                    AddBayWalkButton("Go to vehicle bay");
                    AddQuickBtn("Go to bridge", "action:goto_bridge");
                    AddQuickBtn("Ship status", "+ship");
                    return true;
                case "interior:hold":
                    AddPadActButton(onBridge: false);
                    AddQuickBtn("Cargo", "ui:open_ship_hold");
                    AddQuickBtn("Load cells", "+ship/hold");
                    if (ShipHasBay()) AddQuickBtn("Vehicle bay", "+tv/bay in");
                    AddQuickBtn("Go to bridge", "action:goto_bridge");
                    return true;
                case "interior:bay":
                    AddPadActButton(onBridge: false);
                    AddQuickBtn("Rig status", "+tv");
                    if (!_boundTradeState.Rigs.NoneAboard) AddQuickBtn("Launch rig", "surface:launch", rigOrder: "surface:launch");
                    AddQuickBtn("Back to hold", "+tv/bay out");
                    return true;
                case "interior:bridge":
                    AddPadActButton(onBridge: true);
                    AddQuickBtn("Take helm", "seat:helm");
                    AddQuickBtn("Sailing plan", "ui:open_sailing");
                    AddBayWalkButton("Go to vehicle bay");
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
        /// The station room where an act of its own in the quick bar has the mark of the quest now, or empty. The way to another room
        /// is no act at this one's desk.
        /// </summary>
        public string QuestDeskRoom { get; private set; } = string.Empty;
        /// <summary>The good that the quest trades at that desk, or empty when it is there for something else.</summary>
        public string QuestDeskGood { get; private set; } = string.Empty;
        /// <summary>The room and the good.</summary>
        public event Action<string, string> OnQuestDeskChanged;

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
                    nextLabel = "Board ship";
                else if (string.Equals(trimmedCmd, "+ship/leave", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "Step ashore";
                else if (string.Equals(trimmedCmd, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(trimmedCmd, "+tv/bay", StringComparison.OrdinalIgnoreCase))
                    nextLabel = "Enter vehicle bay";
                else
                    nextLabel = $"Walk to {nextRoomName.Trim()}";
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

        public bool IsWalkQuickActionsVisible =>
            _quickBar != null && _quickBar.Root.gameObject.activeSelf || _quickActionsStripPanel != null && _quickActionsStripPanel.activeSelf;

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
            _stageHasQuickBar = visible;
            ShowQuickBar();
        }

        /// <summary>The charter came, or it ended, and no news of the ship or the quests has said so.</summary>
        private void FollowCharterOnQuickBar()
        {
            if (_lastQuickActionKey != null && _lastQuickActionSeated.HasValue && _lastQuickActionCanEnroll != CanEnrollShip)
                RefreshContextualQuickActions(_lastQuickActionKey, _lastQuickActionSeated.Value);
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
            bool canEnrollNow = CanEnrollShip;
            if (_lastQuickActionKey == normalizedKey &&
                _lastQuickActionCanEnroll == canEnrollNow &&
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
                _lastQuickActionRig == TacSimRecoverRig.Slot &&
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
            _lastQuickActionCanEnroll = canEnrollNow;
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
            _lastQuickActionRig = TacSimRecoverRig.Slot;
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

            ClearQuickSlots();
            _quickActionsContainer = isSeatedAtHelm ? _quickStripSlots : _quickBar.Root;
            ShowQuickBar();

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
                AddQuickBtn("Stand up", () => OnStandFromHelmRequested?.Invoke());
                if (needsRigRecoveryNow)
                    AddQuickBtn($"Recover rig {TacSimRecoverRig.Slot ?? 1}", TacSimRecoverRig.Command, tone: TacSimQuickTone.Recover, rigOrder: TacSimRecoverRig.Command);
                else if (originRestockBlockedNow)
                    AddQuickBtn("Ashore: restock", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                else if (hasStepAshoreNow)
                    AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                else if (atPortNow)
                    AddQuickBtn(interiorSellCrNow > 0 ? SellAshore(interiorSellCrNow) : "Step ashore",
                        "+ship/leave", tone: interiorSellCrNow > 0 ? TacSimQuickTone.Ready : TacSimQuickTone.Plain);
                if (!isUnderWay)
                {
                    AddQuickBtn("Sailing plan", "ui:open_sailing", sailQ, oreHoldReadyNow ? TacSimQuickTone.Ready : TacSimQuickTone.Plain);
                    if (!sailBlockedNow)
                        AddQuickBtn("Depart / undock", "action:undock_selected", isQuest: sailQ, tone: TacSimQuickTone.Ready);
                }
                else
                {
                    AddQuickBtn("Solar map", "ui:open_map");
                    AddQuickBtn("Sailing plan", "ui:open_sailing");
                    if (!sailBlockedNow)
                        AddQuickBtn("Sim bay", "ui:goto_engineering");
                }
                if (!dockingActiveNow)
                    AddQuickBtn("Orbital view", () => OnCameraModeRequested?.Invoke(CameraRigMode.OrbitalExterior));
                AddQuickBtn("Bridge holo", () => OnCameraModeRequested?.Invoke(CameraRigMode.ShipBridgeHolo));
                return;
            }

            bool suppressCrumb = isShipDeck &&
                (sailBlockedNow || (onPadNow && normalizedKey is ("interior:airlock" or "interior:hold" or "interior:bay" or "interior:bridge")) || (ashoreBlockedNow && string.Equals(_questBreadcrumbCommand, "+ship/leave", StringComparison.OrdinalIgnoreCase)));
            if (!suppressCrumb && !string.IsNullOrEmpty(_questBreadcrumbLabel) && !string.IsNullOrEmpty(_questBreadcrumbCommand))
            {
                AddQuickBtn(_questBreadcrumbLabel, _questBreadcrumbCommand, isQuest: true);
            }
            if (secondaryReadyNow != null &&
                !normalizedKey.StartsWith("interior:", StringComparison.OrdinalIgnoreCase))
            {
                AddQuickBtn($"Turn in: {secondaryReadyNow.Title}", secondaryReadyNow.FinishCmd, isQuest: true, tone: TacSimQuickTone.Ready);
            }

            bool crumbIsBoard = string.Equals(_questBreadcrumbCommand, "+ship/board", StringComparison.OrdinalIgnoreCase);
            bool crumbIsLeave = string.Equals(_questBreadcrumbCommand, "+ship/leave", StringComparison.OrdinalIgnoreCase);
            bool crumbIsBay = string.Equals(_questBreadcrumbCommand, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(_questBreadcrumbCommand, "+tv/bay", StringComparison.OrdinalIgnoreCase);

            // The works takes orders from every room of its port, so this marks no desk.
            if (questWantsWorks)
                AddQuickBtn("Works desk", TacSimQuestProgress.OpenWorks, isQuest: true);

            int firstRoomSlot = _quickSlotLabels.Count;
            switch (onPadNow && AddPadDeckButtons(roomOrModeKey) ? string.Empty : roomOrModeKey)
            {
                case "" when onPadNow:
                    break;
                case "room.welcome_hall":
                    AddQuickBtn("Simulator annex", "simulator");
                    AddQuickBtn("Tutorial east", "east");
                    AddQuickBtn("OOC lounge", "south");
                    AddQuickBtn("Back to station", "+ic");
                    break;
                case "room.simulator_lobby":
                    AddQuickBtn("Console", () => Overlays?.ShowArenaLobbyModal(true));
                    AddQuickBtn("Red bay", "red");
                    AddQuickBtn("Blue bay", "blue");
                    AddQuickBtn("Status", "sim status");
                    AddQuickBtn("History", "sim history");
                    AddQuickBtn("Start match", "sim start");
                    AddQuickBtn("Back to station", "+ic");
                    break;
                case "room.sim_red":
                case "room.sim_blue":
                    AddQuickBtn("Board the pod", "board");
                    AddQuickBtn("Console", () => Overlays?.ShowArenaLobbyModal(true));
                    AddQuickBtn("Status", "sim status");
                    AddQuickBtn("History", "sim history");
                    AddQuickBtn("Back to lobby", "lobby");
                    AddQuickBtn("Back to station", "+ic");
                    break;
                case "room.p11_service":
                    AddQuickBtn("Shipyard", "ui:open_industry");
                    AddQuickBtn("Shipyard bay", "+bay ship");
                    AddBoardBtn(questWantsTrade);
                    AddQuickBtn("Ship status", "+ship");
                    break;
                case "room.c05_registry":
                    bool refitHoldBlocked = refitHoldBlockedNow;
                    AddQuickBtn("Co-op terms", "+coop");
                    if (canEnrollNow || questWantsEnroll) AddQuickBtn("Enroll a ship", "ui:open_coop_enrol", questWantsEnroll);
                    if (refitHoldBlocked)
                    {
                        AddQuickBtn("Clear the hold", TacSimShops.OpenHold, isQuest: true, tone: TacSimQuickTone.Warn);
                        AddQuickBtn("Co-op yard", "ui:open_yard");
                    }
                    else
                    {
                        AddQuickBtn(
                            "Co-op yard",
                            "ui:open_yard",
                            questWantsRefit,
                            questWantsRefit ? TacSimQuickTone.Ready : TacSimQuickTone.Plain);
                    }
                    AddQuickBtn("Statement", "+coop/statement");
                    break;
                case "room.l05_registry":
                    AddQuickBtn("Co-op terms", "+coop");
                    if (canEnrollNow || questWantsEnroll) AddQuickBtn("Enroll a ship", "ui:open_coop_enrol", questWantsEnroll);
                    AddQuickBtn("Statement", "+coop/statement");
                    break;
                case "room.c07_exchange":
                    if (needsRigRecoveryNow)
                        AddQuickBtn($"Recover rig {TacSimRecoverRig.Slot ?? 1}", TacSimRecoverRig.Command, tone: TacSimQuickTone.Recover, rigOrder: TacSimRecoverRig.Command);
                    AddBoardBtn(questWantsTrade);
                    // These open a window whose buttons ask for a second press, so a number key spends nothing (Q-53-7).
                    bool wantsLicense = QuestJournal != null && QuestJournal.Wants(TacSimQuestJournal.LicenseStep);
                    bool wantsRig = QuestJournal != null && QuestJournal.Wants(TacSimQuestJournal.RigStep);
                    bool licenseNow = wantsLicense && QuestJournal.Wants(TacSimQuestJournal.LicenseStep, tracked: true);
                    bool rigNow = wantsRig && QuestJournal.Wants(TacSimQuestJournal.RigStep, tracked: true);
                    if (wantsLicense) AddQuickBtn("Buy license", TacSimQuestJournal.OpenFitOut, licenseNow);
                    if (wantsRig) AddQuickBtn("Lease rig", TacSimQuestJournal.OpenFitOut, rigNow);
                    if (!wantsLicense && !wantsRig && HasProspectorWithoutRig) AddQuickBtn("License and rig", TacSimQuestJournal.OpenFitOut);
                    AddQuickBtn("Credits", "+credit");
                    AddQuickBtn("Ship hold", "+ship/hold");
                    break;
                case "room.c08_chandlery":
                case "room.p07_receiving":
                case "room.p08_exchange":
                case "room.p09_commissary":
                case "room.l07_exchange":
                    AddBoardBtn(questWantsTrade);
                    AddQuickBtn("Credits", "+credit");
                    AddQuickBtn("Ship hold", "+ship/hold");
                    break;
                case "room.c14_dockmaster":
                case "room.p05_harbourmaster":
                case "room.l12_dockmaster":
                    AddQuickBtn("Sailing plan", "ui:open_sailing", questWantsSailing || questWantsMining || oreHoldReadyNow, oreHoldReadyNow ? TacSimQuickTone.Ready : TacSimQuickTone.Plain);
                    AddBoardBtn(questWantsTrade);
                    AddQuickBtn("Ship status", "+ship");
                    break;
                case "room.c01_berth_gallery":
                case "room.p01_berth_gallery":
                case "room.l01_berth_gallery":
                    if (!needsRigRecoveryNow && berthLowSuppliesNow)
                    {
                        // The bar stays while she is bound for another port that she is short for as well, so the port is that of the press.
                        AddQuickBtn(new TacSimQuickSlot
                        {
                            Word = "Top up supplies", Tone = TacSimQuickTone.Warn,
                            Press = () => OnCommandSubmitted?.Invoke(BoundPort is { } bound ? TacSimShops.TopUpFor(bound) : TacSimShops.OpenWholePort),
                        });
                    }
                    if (!crumbIsBoard)
                    {
                        if (needsRigRecoveryNow)
                            AddQuickBtn("Board: recover rig", "+ship/board", tone: TacSimQuickTone.Recover);
                        else if (berthLowSuppliesNow)
                            AddQuickBtn(berthLowFuelNow ? "Board: low fuel" : "Board: low stores", "+ship/board", tone: TacSimQuickTone.Warn);
                        else
                            AddQuickBtn("Board ship", "+ship/board");
                    }
                    AddQuickBtn("Ship status", "+ship");
                    AddQuickBtn("Sailing plan", "ui:open_sailing", questWantsSailing || questWantsMining || oreHoldReadyNow, oreHoldReadyNow ? TacSimQuickTone.Ready : TacSimQuickTone.Plain);
                    break;
                case "interior:airlock":
                    if (!crumbIsLeave && !ashoreBlockedNow)
                    {
                        if (!needsRigRecoveryNow && originRestockBlockedNow)
                            AddQuickBtn("Ashore: restock", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                        else if (!needsRigRecoveryNow && stepAshoreReasonNow != DockedStepAshoreReason.None)
                            AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                        else if (!needsRigRecoveryNow && interiorSellCrNow > 0)
                            AddQuickBtn(SellAshore(interiorSellCrNow), "+ship/leave", tone: TacSimQuickTone.Ready);
                        else if (!needsRigRecoveryNow && interiorFuelAddNow > 0)
                            AddQuickBtn($"Refuel ashore: {interiorFuelAddNow} t", "+ship/leave", tone: TacSimQuickTone.Warn);
                        else if (!needsRigRecoveryNow && interiorStoresAddNow > 0)
                            AddQuickBtn($"Restock ashore: {interiorStoresAddNow} d", "+ship/leave", tone: TacSimQuickTone.Warn);
                        else
                            AddQuickBtn("Step ashore", "+ship/leave");
                    }
                    AddQuickBtn("Go to bridge", "action:goto_bridge");
                    AddQuickBtn("Ship status", "+ship");
                    break;
                case "interior:hold":
                    if (!needsRigRecoveryNow && !oreHoldReadyNow && originRestockBlockedNow)
                        AddQuickBtn("Ashore: restock", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                    else if (!needsRigRecoveryNow && stepAshoreReasonNow != DockedStepAshoreReason.None)
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && dockedStationBeforeSurfaceNow)
                        AddQuickBtn("Sailing plan", "ui:open_sailing", isQuest: true, tone: TacSimQuickTone.Ready);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorSellCrNow > 0)
                        AddQuickBtn(SellAshore(interiorSellCrNow), "+ship/leave", tone: TacSimQuickTone.Ready);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorFuelAddNow > 0)
                        AddQuickBtn($"Refuel ashore: {interiorFuelAddNow} t", "+ship/leave", tone: TacSimQuickTone.Warn);
                    else if (!needsRigRecoveryNow && !oreHoldReadyNow && interiorStoresAddNow > 0)
                        AddQuickBtn($"Restock ashore: {interiorStoresAddNow} d", "+ship/leave", tone: TacSimQuickTone.Warn);
                    AddQuickBtn("Cargo", "ui:open_ship_hold");
                    AddQuickBtn("Load cells", "+ship/hold");
                    AddQuickBtn("Trade board", "ui:open_exchange", questWantsTrade);
                    if (needsRigRecoveryNow)
                        AddQuickBtn("Bay: recover rig", "+tv/bay in", tone: TacSimQuickTone.Recover);
                    else if (!crumbIsBay)
                    {
                        bool highlightBay = questWantsMining && !originRestockBlockedNow && !dockedStationBeforeSurfaceNow && stepAshoreReasonNow == DockedStepAshoreReason.None;
                        AddQuickBtn("Vehicle bay", "+tv/bay in", highlightBay);
                    }
                    if (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None)
                        AddQuickBtn("Sailing plan", "ui:open_sailing", isQuest: true, tone: TacSimQuickTone.Ready);
                    break;
                case "interior:bay":
                    if (needsRigRecoveryNow)
                    {
                        AddQuickBtn($"Recover rig {TacSimRecoverRig.Slot ?? 1}", TacSimRecoverRig.Command, tone: TacSimQuickTone.Recover, rigOrder: TacSimRecoverRig.Command);
                        AddQuickBtn("Rig status", "+tv");
                        AddQuickBtn("Back to hold", "+tv/bay out");
                    }
                    else if (originRestockBlockedNow)
                    {
                        AddQuickBtn("Ashore: restock", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                        AddQuickBtn("Back to hold", "+tv/bay out");
                        AddQuickBtn("Rig status", "+tv");
                    }
                    else if (stepAshoreReasonNow != DockedStepAshoreReason.None)
                    {
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                        AddQuickBtn("Back to hold", "+tv/bay out");
                        AddQuickBtn("Rig status", "+tv");
                    }
                    else if (oreHoldReadyNow)
                    {
                        AddQuickBtn("Back to hold", "+tv/bay out", isQuest: true, tone: TacSimQuickTone.Ready);
                        AddQuickBtn("Rig status", "+tv");
                    }
                    else if (dockedStationBeforeSurfaceNow)
                    {
                        if (!sailBlockedNow && QuestJournal.TryGetActiveDestinationPort(out var mineSite))
                            AddQuickBtn(new TacSimQuickSlot
                            {
                                Word = $"Plan: {mineSite.PortLabel}", IsQuest = true, Tone = TacSimQuickTone.Ready, Command = "+ship/plan",
                                // With the hour of arrival as it is chosen when the player presses.
                                Press = () => OnCommandSubmitted?.Invoke(TacSimPassages.Command(_boundTradeState, "+ship/plan", mineSite.PortId)),
                            });
                        AddQuickBtn("Back to hold", "+tv/bay out");
                        AddQuickBtn("Rig status", "+tv");
                    }
                    else
                    {
                        AddQuickBtn("Rig status", "+tv");
                        AddQuickBtn("Back to hold", "+tv/bay out");
                    }
                    break;
                case "interior:bridge":
                    if (needsRigRecoveryNow)
                        AddQuickBtn($"Recover rig {TacSimRecoverRig.Slot ?? 1}", TacSimRecoverRig.Command, tone: TacSimQuickTone.Recover, rigOrder: TacSimRecoverRig.Command);
                    else if (originRestockBlockedNow)
                        AddQuickBtn("Ashore: restock", "+ship/leave", isQuest: true, tone: TacSimQuickTone.Warn);
                    else if (stepAshoreReasonNow != DockedStepAshoreReason.None)
                        AddDockedStepAshoreQuickBtn(stepAshoreReasonNow);
                    else if (!oreHoldReadyNow && interiorSellCrNow > 0)
                        AddQuickBtn(SellAshore(interiorSellCrNow), "+ship/leave", tone: TacSimQuickTone.Ready);
                    else if (!oreHoldReadyNow && interiorFuelAddNow > 0)
                        AddQuickBtn($"Refuel ashore: {interiorFuelAddNow} t", "+ship/leave", tone: TacSimQuickTone.Warn);
                    else if (!oreHoldReadyNow && interiorStoresAddNow > 0)
                        AddQuickBtn($"Restock ashore: {interiorStoresAddNow} d", "+ship/leave", tone: TacSimQuickTone.Warn);
                    bool bridgeFlightQ = !needsRigRecoveryNow && !originRestockBlockedNow && stepAshoreReasonNow == DockedStepAshoreReason.None && (questWantsSailing || questWantsMining);
                    AddQuickBtn("Take helm", "seat:helm", bridgeFlightQ);
                    AddQuickBtn("Sailing plan", "ui:open_sailing", bridgeFlightQ || (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None), (oreHoldReadyNow && stepAshoreReasonNow == DockedStepAshoreReason.None) ? TacSimQuickTone.Ready : TacSimQuickTone.Plain);
                    if (!sailBlockedNow)
                    {
                        AddQuickBtn("Preview route", "+ship/plan");
                        AddSimBayBtn(out _);
                    }
                    break;
                case "interior:crew":
                    AddQuickBtn("Ship log", "ui:open_ship_log");
                    AddQuickBtn("Leaderboard", "sim tournament");
                    if (!sailBlockedNow)
                        AddSimBayBtn(out _);
                    AddQuickBtn("Ship status", "+ship");
                    break;
                case "interior:passage":
                    AddQuickBtn("Look around", "look");
                    AddQuickBtn("Ship status", "+ship");
                    AddQuickBtn("Ship hold", "+ship/hold");
                    if (!sailBlockedNow)
                        AddSimBayBtn(out _);
                    break;
                case "interior:engineering":
                    // Wave 196 + Wave 207: Engineering houses the hull-isolated Combat Simulator Bay
                    // and surfaces live career medal progress + 1-click recommended next drill on slot [2].
                    if (!sailBlockedNow)
                    {
                        AddSimBayBtn(out var career);
                        // A drill is no quest, so neither of the two has a mark.
                        if (career != null && !string.IsNullOrEmpty(career.RecommendedDrillId))
                            AddQuickBtn(career.RecommendedActionLabel, $"sim drill {career.RecommendedDrillId}");
                    }
                    else
                    {
                        AddQuickBtn("Drill: gunnery", "sim drill gunnery");
                    }
                    AddQuickBtn("Leaderboard", "sim tournament");
                    AddQuickBtn("Ship status", "+ship");
                    AddQuickBtn("Ship hold", "+ship/hold");
                    break;
                default:
                    AddQuickBtn("Look around", "look");
                    AddQuickBtn("Ship status", "+ship");
                    AddQuickBtn("Credits", "+credit");
                    AddQuickBtn("OOC portal", "ooc");
                    break;
            }
            if (isShipDeck && arrivalNow.Length > 0 && !_quickSlots.Exists(slot => slot.LeadsAshore))
                AddQuickBtn("Step ashore", "+ship/leave", tone: TacSimQuickTone.Ready);
            int questSlot = isShipDeck ? -1 : _quickSlots.FindIndex(firstRoomSlot, slot => slot.IsQuest);
            // A counter can have several shops, and the mark goes over the one that trades the good.
            string questGood = questSlot >= 0 && _quickSlots[questSlot].IsBoard && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var deskNeed, out _)
                ? deskNeed.CommoditySlug
                : string.Empty;
            SetQuestDeskRoom(questSlot >= 0 ? roomOrModeKey : string.Empty, questGood);
            _quickWhyOff = null;
            if (WhyNothingGoes != null) SwitchQuickSlots();
            else _quickBar.ShowWhy(null);
            _quickBar.Follow(QuickBarScreen, SideWidth);
            ShowQuickBar();
        }

        // ---- The words, one set for both bars ------------------------------------------------------------------

        private static string SellAshore(int credits) => $"Sell ashore: ~{credits.ToString("N0", CultureInfo.InvariantCulture)} cr";

        /// <summary>The rule of the pad has capitals in the middle, as the tracker shows them. Names of goods and places stay as they are.</summary>
        private static string SentenceCase(string label) =>
            Regex.Replace(label, @"(?<=\s)(Rig|Home|Scan|Site|Pockets|On|Sound)\b", word => word.Value.ToLowerInvariant());

        private void AddBoardBtn(bool isQuest) => AddQuickBtn(new TacSimQuickSlot { Word = "Trade board", Command = "ui:open_exchange", IsQuest = isQuest, IsBoard = true });

        /// <summary>The way to the simulator of the ship, with how many of its drills are done.</summary>
        private void AddSimBayBtn(out TacSimMissionOverlays.ShipSimCareerSummary career)
        {
            career = Overlays?.BoundArena != null ? TacSimMissionOverlays.ComputeShipSimCareerSummary(Overlays.BoundArena.TournamentDrills) : null;
            AddQuickBtn(career == null ? "Sim bay" : career.AllAce ? "Sim bay: all ace" : $"Sim bay: {career.ClearedDrills} of {career.TotalDrills}", "ui:goto_engineering");
        }

        /// <param name="rigOrder">The order of a rig that it gives, if it gives one.</param>
        private void AddQuickBtn(string word, string command, bool isQuest = false, TacSimQuickTone tone = TacSimQuickTone.Plain, string rigOrder = null) =>
            AddQuickBtn(new TacSimQuickSlot { Word = word, Command = command, IsQuest = isQuest, Tone = tone, RigOrder = rigOrder });

        private void AddQuickBtn(string word, Action press) => AddQuickBtn(new TacSimQuickSlot { Word = word, Press = press });

        private void AddQuickBtn(TacSimQuickSlot slot)
        {
            slot.Press ??= () => OnCommandSubmitted?.Invoke(slot.Command);
            _quickSlots.Add(slot);
            _quickSlotActions.Add(slot.Press);
            _quickSlotLabels.Add(slot.Word);
            if (slot.StandsOut) HighlightedQuestQuickActionCount++;
            var button = _lastQuickActionSeated == true ? AddToHelmStrip(slot) : _quickBar.Add(slot);
            _quickSlotButtons.Add(button);
            if (slot.RigOrder != null) RigProgress.Watch(button, () => Overlays.SurfaceLine(slot.RigOrder) ?? slot.RigOrder);
        }

        /// <summary>The strip has no place for the diamond or the red cap, so its words begin with a mark.</summary>
        private Button AddToHelmStrip(TacSimQuickSlot slot)
        {
            int number = _quickSlotActions.Count;
            var (bg, ink) = slot.Tone switch
            {
                TacSimQuickTone.Recover => (new Color(0.46f, 0.12f, 0.12f, 0.98f), new Color(1f, 0.56f, 0.50f, 0.98f)),
                TacSimQuickTone.Ready => (new Color(0.08f, 0.36f, 0.24f, 0.98f), new Color(0.42f, 0.98f, 0.70f, 0.98f)),
                TacSimQuickTone.Warn => (new Color(0.44f, 0.24f, 0.06f, 0.98f), new Color(1f, 0.84f, 0.44f, 0.98f)),
                _ => slot.IsQuest ? (QuestActionColor, new Color(1f, 0.92f, 0.48f, 0.98f)) : (new Color(0.11f, 0.24f, 0.34f, 0.95f), new Color(0.55f, 0.92f, 1f, 0.92f)),
            };
            var button = CreateButton(_quickStripSlots, slot.Mark + slot.Word, bg, slot.Press);
            if (number > 9) return button;
            var badge = CreateText(button.transform, number.ToString(), 10, FontStyle.Bold, TextAnchor.UpperLeft, ink);
            SetRect(badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(4f, -15f), new Vector2(18f, -1f));
            button.GetComponentInChildren<Text>().rectTransform.offsetMin = new Vector2(14f, 2f);
            return button;
        }
    }
}
