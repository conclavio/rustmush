using System;
using TacSim.Character;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The older strip at the helm, with the line of the focus over it.</summary>
    public sealed partial class TacSimHudController
    {
        // The strip at the helm
        private GameObject _quickActionsStripPanel;
        private Image _quickActionsContextBadgeBg;
        private Text _quickActionsContextBadgeText;
        private GameObject _contextFocusStripPanel;
        private Text _contextFocusStripText;
        private Transform _quickStripSlots;

        private void BuildHelmStrip()
        {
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

            // Wave 194: Unified 5-Stance Focus / Target Telemetry & Stance-Swap Readout Strip
            _contextFocusStripPanel = CreatePanel(_hudRoot.transform, "ContextFocusStrip", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 68f), new Vector2(-16f, 92f), new Color(0.05f, 0.11f, 0.17f, 0.88f));
            _contextFocusStripText = CreateText(_contextFocusStripPanel.transform, "Station Walk | Ready", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.92f, 1f));
            SetRect(_contextFocusStripText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
        }

        /// <summary>The acts of the older helm, for whoever sits there.</summary>
        private void AddHelmButtons(bool questWantsSailing, bool questWantsMining, bool needsRigRecoveryNow, bool oreHoldReadyNow, bool originRestockBlockedNow,
            DockedStepAshoreReason stepAshoreReasonNow, bool onPadNow, bool atPortNow, bool sailBlockedNow, bool dockingActiveNow, int interiorSellCrNow)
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
