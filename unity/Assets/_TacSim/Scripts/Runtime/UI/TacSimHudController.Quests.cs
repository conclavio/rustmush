using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The banner of the quest in the room, and the badge of the Journal.</summary>
    public sealed partial class TacSimHudController
    {
        private Button _roomQuestBannerBtn;
        private Text _roomQuestBannerLabel;
        private Image _roomQuestBannerBg;
        private string _roomQuestBannerNpcId = string.Empty;
        private string _roomQuestBannerKey = string.Empty;
        private bool _roomQuestBannerIsRecoverRig;

        private void BuildQuestBanner()
        {
            // 1b. Center-Top Contextual Room Quest Action Banner (click to open NPC Quest Dialog directly)
            // Docked strictly between TargetUnitFrame (`x = 16..562`) and TacticalMinimap (`x = -232..-16`), under the line with the ship's figures.
            _roomQuestBannerBtn = CreateButton(_hudRoot.transform, "[!] QUEST AVAILABLE", new Color(0.56f, 0.39f, 0.10f, 0.94f), HandleRoomQuestBannerClicked);
            _roomQuestBannerBtn.name = "RoomQuestActionBanner";
            SetRect(_roomQuestBannerBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(572f, -150f), new Vector2(-244f, -114f));
            _roomQuestBannerLabel = _roomQuestBannerBtn.GetComponentInChildren<Text>();
            if (_roomQuestBannerLabel != null)
            {
                _roomQuestBannerLabel.fontSize = 13;
                _roomQuestBannerLabel.resizeTextForBestFit = true;
                _roomQuestBannerLabel.resizeTextMinSize = 10;
                _roomQuestBannerLabel.resizeTextMaxSize = 13;
                TacSimFonts.Dress(_roomQuestBannerLabel, FontStyle.Bold);
                _roomQuestBannerLabel.color = new Color(1f, 0.96f, 0.80f);
            }
            _roomQuestBannerBg = _roomQuestBannerBtn.GetComponent<Image>();
            _roomQuestBannerBtn.gameObject.SetActive(false);
        }

        public bool IsRoomQuestBannerVisible => _roomQuestBannerBtn != null && _roomQuestBannerBtn.gameObject.activeSelf;
        public string RoomQuestBannerLabelForTests => _roomQuestBannerLabel != null ? _roomQuestBannerLabel.text : string.Empty;
        public string RoomQuestBannerPrefillForTests => _chatInput != null ? _chatInput.text : string.Empty;

        public bool TriggerRoomQuestBannerForTests()
        {
            if (!IsRoomQuestBannerVisible) return false;
            HandleRoomQuestBannerClicked();
            return true;
        }

        private void HandleRoomQuestBannerClicked()
        {
            if (QuestJournal == null) return;
            if (_roomQuestBannerIsRecoverRig)
            {
                PrefillChatInput(TacSimRecoverRig.Command);
                return;
            }
            if (!string.IsNullOrEmpty(_roomQuestBannerNpcId) && QuestJournal.OpenNpcQuestDialog(_roomQuestBannerNpcId))
                return;
            if (!string.IsNullOrEmpty(_roomQuestBannerKey))
                QuestJournal.OpenQuestDialogByKey(_roomQuestBannerKey);
            else if (QuestJournal.TryGetNextGuidedOffer(out _))
            {
                QuestJournal.SetOpen(true);
                QuestJournal.SelectQuestSubTab("completed");
            }
            else
                QuestJournal.ToggleOpen();
        }

        private void RefreshQuestTopBadgeAndRoomBanner()
        {
            if (QuestJournal == null) return;
            int activeCount = QuestJournal.ActiveQuestCount;
            bool hasRoomAction = QuestJournal.TryGetTopRoomQuestAction(
                out string sym,
                out string npcName,
                out string questTitle,
                out string npcId,
                out string questKey,
                out bool isTurnIn);
            bool hasStep6Recover = QuestJournal.HasActiveStep6RigRecovery(out var recoverQuest);

            if (hasRoomAction && isTurnIn)
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = npcId;
                _roomQuestBannerKey = questKey;
                PanelBar.ShowQuests("?", asks: true);

                if (_roomQuestBannerBtn != null)
                {
                    string titleSuffix = string.IsNullOrEmpty(questTitle) ? string.Empty : $": {questTitle}";
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(questKey);
                    string stepSuffix = TacSimQuestJournal.StepSuffix(stepNo);
                    int extraRoomQuests = Math.Max(0, QuestJournal.CountActionableRoomQuests() - 1);
                    string moreSuffix = extraRoomQuests > 0 ? $" (+{extraRoomQuests} more)" : string.Empty;
                    string who = string.IsNullOrEmpty(npcName) ? "Quest Contact" : npcName;
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[{sym}] {who} — TURN IN{titleSuffix}{stepSuffix}{moreSuffix}";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.12f, 0.44f, 0.28f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (hasStep6Recover)
            {
                _roomQuestBannerIsRecoverRig = true;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = recoverQuest?.Key ?? string.Empty;
                int stepNo = TacSimQuestJournal.GuidedStepNumber(_roomQuestBannerKey);
                string stepSuffix = TacSimQuestJournal.StepSuffix(stepNo);
                PanelBar.ShowQuests("!", asks: true);
                if (_roomQuestBannerBtn != null)
                {
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[!] RECOVER RIG FIRST — {TacSimRecoverRig.Command}{stepSuffix}";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.56f, 0.20f, 0.16f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (hasRoomAction)
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = npcId;
                _roomQuestBannerKey = questKey;
                PanelBar.ShowQuests("!", asks: true);

                if (_roomQuestBannerBtn != null)
                {
                    string titleSuffix = string.IsNullOrEmpty(questTitle) ? string.Empty : $": {questTitle}";
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(questKey);
                    string stepSuffix = TacSimQuestJournal.StepSuffix(stepNo);
                    int extraRoomQuests = Math.Max(0, QuestJournal.CountActionableRoomQuests() - 1);
                    string moreSuffix = extraRoomQuests > 0 ? $" (+{extraRoomQuests} more)" : string.Empty;
                    string who = string.IsNullOrEmpty(npcName) ? "Quest Contact" : npcName;
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[{sym}] {who} — OFFER{titleSuffix}{stepSuffix}{moreSuffix}";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.56f, 0.39f, 0.10f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (QuestJournal.TryGetNextGuidedOffer(out var nextOffer))
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = string.Empty;
                PanelBar.ShowQuests("!", asks: true);
                if (_roomQuestBannerBtn != null)
                {
                    if (_roomQuestBannerLabel != null)
                        _roomQuestBannerLabel.text = $"[!] NEXT STEP {TacSimQuestJournal.StepOf(nextOffer.Step)}: {nextOffer.GiverLabel} — {nextOffer.GiverRoomName} ([J])";
                    if (_roomQuestBannerBg != null)
                        _roomQuestBannerBg.color = new Color(0.46f, 0.34f, 0.10f, 0.94f);
                    _roomQuestBannerBtn.gameObject.SetActive(!_isCinematicHudActive);
                }
            }
            else if (activeCount == 0 &&
                     QuestJournal.TryGetGuidedTourProgress(out _, out _, out _, out bool allTourDone) &&
                     allTourDone)
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = string.Empty;
                PanelBar.ShowQuests(string.Empty, asks: false);
                if (_roomQuestBannerBtn != null)
                    _roomQuestBannerBtn.gameObject.SetActive(false);
            }
            else
            {
                _roomQuestBannerIsRecoverRig = false;
                _roomQuestBannerNpcId = string.Empty;
                _roomQuestBannerKey = string.Empty;
                PanelBar.ShowQuests(activeCount > 0 ? activeCount.ToString() : string.Empty, asks: activeCount > 0);
                if (_roomQuestBannerBtn != null)
                    _roomQuestBannerBtn.gameObject.SetActive(false);
            }
        }
    }
}
