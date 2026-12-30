using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The page of one quest: an offer, a quest in hand, and the closing words.</summary>
    public sealed partial class TacSimQuestJournal
    {
        // WoW-style NPC Quest Dialog Modal
        private GameObject _questDialogRoot;
        private Text _dlgCrestText;
        private Image _dlgCrestBg;
        private Text _dlgTitleText;
        private Text _dlgSubtitleText;
        private Text _dlgBodyText;
        private Text _dlgRewardText;
        private Button _dlgPrimaryBtn;
        private Text _dlgPrimaryLbl;
        private Button _dlgWayfinderBtn;
        private Button _dlgAbandonBtn;
        private Text _dlgAbandonLbl;
        private Button _dlgCycleBtn;
        private Text _dlgCycleLbl;

        public string DialogBodySnapshot => _dlgBodyText != null ? _dlgBodyText.text : string.Empty;

        private void BuildNpcQuestDialogModal(Transform hudRoot)
        {
            _questDialogRoot = CreatePanel(
                hudRoot,
                "NpcQuestDialogModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-355f, -260f),
                new Vector2(355f, 260f),
                new Color(0.04f, 0.06f, 0.10f, 0.99f));

            CreatePanel(_questDialogRoot.transform, "GoldBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -4f), Vector2.zero, new Color(1f, 0.80f, 0.24f, 1f));

            var crestGo = CreatePanel(_questDialogRoot.transform, "QuestCrest", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -60f), new Vector2(60f, -18f), new Color(0.95f, 0.72f, 0.18f, 1f));
            _dlgCrestBg = crestGo.GetComponent<Image>();
            _dlgCrestText = CreateText(crestGo.transform, "!", 26, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.08f, 0.05f, 0.01f, 1f));
            SetRect(_dlgCrestText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _dlgTitleText = CreateText(_questDialogRoot.transform, "QUEST DIALOG", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.88f, 0.48f));
            SetRect(_dlgTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(72f, -42f), new Vector2(-118f, -14f));

            _dlgSubtitleText = CreateText(_questDialogRoot.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.62f, 0.86f, 0.98f));
            SetRect(_dlgSubtitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(72f, -64f), new Vector2(-118f, -42f));

            var closeBtn = CreateButton(_questDialogRoot.transform, "CLOSE [ESC]", new Color(0.42f, 0.16f, 0.18f), CloseQuestDialog);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-110f, -46f), new Vector2(-14f, -16f));

            _dlgBody = CreatePanel(_questDialogRoot.transform, "DialogBody", Vector2.zero, Vector2.one, new Vector2(18f, DialogBodyBottom), new Vector2(-18f, -74f), new Color(0.02f, 0.04f, 0.08f, 0.95f));
            _dlgBodyText = CreateText(_dlgBody.transform, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.90f, 0.95f, 1f));
            _dlgBodyText.supportRichText = true;
            _dlgBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _dlgBodyText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_dlgBodyText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 12f), new Vector2(-14f, -12f));

            _dlgShopRow = CreatePanel(_questDialogRoot.transform, "DialogShops", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(18f, DialogBodyBottom), new Vector2(-18f, DialogBodyBottom + 32f), Color.clear);
            var shopHlg = _dlgShopRow.AddComponent<HorizontalLayoutGroup>();
            shopHlg.spacing = 8f;
            shopHlg.childControlWidth = true;
            shopHlg.childControlHeight = true;
            shopHlg.childForceExpandWidth = true;
            _dlgShopRow.SetActive(false);

            var rewardPanel = CreatePanel(_questDialogRoot.transform, "RewardBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(18f, 62f), new Vector2(-18f, 100f), new Color(0.14f, 0.11f, 0.05f, 0.95f));
            _dlgRewardText = CreateText(rewardPanel.transform, "REWARD: —", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.86f, 0.44f));
            _dlgRewardText.supportRichText = true;
            SetRect(_dlgRewardText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));

            var btnRow = CreatePanel(_questDialogRoot.transform, "DialogActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(18f, 14f), new Vector2(-18f, 54f), Color.clear);
            var hlg = btnRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            _dlgPrimaryBtn = CreateLabeledButton(btnRow.transform, "ACCEPT QUEST", new Color(0.72f, 0.50f, 0.12f), () => TriggerPrimaryDialogAction(), out _dlgPrimaryLbl);
            WatchRecover(_dlgPrimaryBtn, () => LatestPanel != null ? FindActiveByKey(DialogQuestKey) : null);
            _dlgWayfinderBtn = CreateButton(btnRow.transform, "WAYFINDER", new Color(0.14f, 0.44f, 0.56f), TriggerDialogWayfinder);
            _dlgCycleBtn = CreateLabeledButton(btnRow.transform, "OTHER QUEST", new Color(0.16f, 0.28f, 0.42f), CycleNpcDialogQuest, out _dlgCycleLbl);
            _dlgAbandonBtn = CreateLabeledButton(btnRow.transform, "ABANDON", new Color(0.46f, 0.16f, 0.18f), () => AbandonDialogQuest(), out _dlgAbandonLbl);
            CreateButton(btnRow.transform, "NOT NOW", new Color(0.20f, 0.24f, 0.30f), CloseQuestDialog);

            _questDialogRoot.SetActive(false);
        }

        /// <summary>The shops that a person keeps, and what opens one of them.</summary>
        public Func<string, List<TacSimShop>> ShopsOfKeeper;
        public event Action<TacSimShop> OnOpenShopRequested;
        private const float DialogBodyBottom = 108f;
        private GameObject _dlgBody;
        private GameObject _dlgShopRow;
        private readonly List<(Button Button, Text Label)> _dlgShopBtns = new List<(Button Button, Text Label)>();
        private List<TacSimShop> _dlgShops = new List<TacSimShop>();

        /// <summary>A keeper with a quest still has their shop: a button for each stands under the words of the quest.</summary>
        private void DrawDialogShops()
        {
            _dlgShops = ShopsOfKeeper?.Invoke(DialogNpcId) ?? new List<TacSimShop>();
            while (_dlgShopBtns.Count < _dlgShops.Count)
            {
                int at = _dlgShopBtns.Count;
                var button = CreateLabeledButton(_dlgShopRow.transform, "OPEN SHOP", new Color(0.14f, 0.44f, 0.56f), () =>
                {
                    var shop = _dlgShops[at];
                    CloseQuestDialog();
                    OnOpenShopRequested?.Invoke(shop);
                }, out var label);
                _dlgShopBtns.Add((button, label));
            }
            for (int i = 0; i < _dlgShopBtns.Count; i++)
            {
                _dlgShopBtns[i].Button.gameObject.SetActive(i < _dlgShops.Count);
                if (i < _dlgShops.Count) _dlgShopBtns[i].Label.text = MushProtocol.EscapeUnityRichText(_dlgShops[i].OpenLabel);
            }
            _dlgShopRow.SetActive(_dlgShops.Count > 0);
            _dlgBody.GetComponent<RectTransform>().offsetMin = new Vector2(18f, _dlgShops.Count > 0 ? DialogBodyBottom + 38f : DialogBodyBottom);
        }

        /// <summary>
        /// Opens the page of this quest of the person, and not that of the one that <see cref="OpenNpcQuestDialog(string)"/> picks. The others
        /// are behind it. One that is gone by now does not count.
        /// </summary>
        internal bool OpenNpcQuestDialog(string npcId, string questKey)
        {
            if (!OpenNpcQuestDialog(npcId)) return false;
            if (DialogQuestKey == questKey || FindActiveByKey(questKey) == null && FindAvailableByKey(questKey) == null) return true;
            DialogQuestKey = questKey;
            RefreshQuestDialogUi();
            return true;
        }

        public bool OpenNpcQuestDialog(string npcId)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(npcId)) return false;
            var orderedKeys = CollectNpcDialogKeys(npcId);
            string pickKey = orderedKeys.Count > 0 ? orderedKeys[0] : string.Empty;
            if (string.IsNullOrEmpty(pickKey))
            {
                int bestRank = int.MaxValue;
                for (int i = 0; i < RoomMarkers.Count; i++)
                {
                    var m = RoomMarkers[i];
                    if (m.NpcId != npcId || string.IsNullOrEmpty(m.QuestKey)) continue;
                    int rank = m.Marker == "turn_in" ? 0 : (m.Marker == "available" ? 1 : 2);
                    if (rank < bestRank)
                    {
                        bestRank = rank;
                        pickKey = m.QuestKey;
                    }
                }
            }
            if (string.IsNullOrEmpty(pickKey)) return false;

            DialogNpcId = npcId;
            DialogQuestKey = pickKey;
            _twice.Disarm();
            if (_modalRoot != null) _modalRoot.SetActive(false);
            if (_questDialogRoot != null) _questDialogRoot.SetActive(true);
            RefreshQuestDialogUi();
            return true;
        }

        public bool OpenQuestDialogByKey(string questKey)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(questKey)) return false;
            DialogNpcId = string.Empty;
            DialogQuestKey = questKey;
            _twice.Disarm();
            if (_modalRoot != null) _modalRoot.SetActive(false);
            if (_questDialogRoot != null) _questDialogRoot.SetActive(true);
            RefreshQuestDialogUi();
            return true;
        }

        public void CloseQuestDialog() => CloseQuestDialogInternal(preserveChainState: false);

        private void CloseQuestDialogInternal(bool preserveChainState)
        {
            _twice.Disarm();
            if (!preserveChainState)
            {
                _pendingAutoFinishQuestKey = string.Empty;
                _pendingAutoFinishStepsRemaining = 0;
                _pendingChainNpcId = string.Empty;
                _pendingChainCompletedQuestKey = string.Empty;
            }
            if (_questDialogRoot != null)
                _questDialogRoot.SetActive(false);
        }

        public bool TriggerPrimaryDialogAction()
        {
            if (LatestPanel == null) return false;
            var active = FindActiveByKey(DialogQuestKey);
            if (active != null)
            {
                if (QuestNeedsRigRecovery(active))
                {
                    OnCommandRequested?.Invoke(TacSimRecoverRig.Command);
                    CloseQuestDialog();
                    return true;
                }
                if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
                {
                    ChainAfter(active, !string.IsNullOrEmpty(DialogNpcId) ? DialogNpcId : active.TurnInId);
                    OnCommandRequested?.Invoke(active.FinishCmd);
                    CloseQuestDialogInternal(preserveChainState: true);
                    return true;
                }
                if (active.CanCheckNow && !string.IsNullOrEmpty(active.CheckCmd))
                {
                    _pendingAutoFinishQuestKey = active.Key ?? string.Empty;
                    _pendingAutoFinishStepsRemaining = 4;
                    _pendingChainNpcId = !string.IsNullOrEmpty(DialogNpcId) ? DialogNpcId : (active.TurnInId ?? string.Empty);
                    _pendingChainCompletedQuestKey = string.Empty;
                    OnCommandRequested?.Invoke(active.CheckCmd);
                    return true;
                }
                TrackQuest(active.Key);
                CloseQuestDialog();
                return true;
            }
            var offer = FindAvailableByKey(DialogQuestKey);
            if (offer != null && !string.IsNullOrEmpty(offer.AcceptCmd))
            {
                _manualPinActive = false;
                OnCommandRequested?.Invoke(offer.AcceptCmd);
                CloseQuestDialog();
                return true;
            }
            return false;
        }

        public bool AbandonDialogQuest()
        {
            var active = FindActiveByKey(DialogQuestKey);
            if (active != null && !string.IsNullOrEmpty(active.AbandonCmd))
            {
                if (!_twice.Press(active.AbandonCmd, active.Title, _ => RefreshQuestDialogUi())) return false;
                OnCommandRequested?.Invoke(active.AbandonCmd);
                CloseQuestDialog();
                return true;
            }
            var offer = FindAvailableByKey(DialogQuestKey);
            if (offer != null && !offer.AllowRestart && !string.IsNullOrEmpty(offer.DeclineCmd))
            {
                if (!_twice.Press(offer.DeclineCmd, offer.Title, _ => RefreshQuestDialogUi())) return false;
                OnCommandRequested?.Invoke(offer.DeclineCmd);
                CloseQuestDialog();
                return true;
            }
            return false;
        }

        public string DialogCycleLabelSnapshot => _dlgCycleLbl != null ? _dlgCycleLbl.text : string.Empty;
        public string DialogPrimaryLabelSnapshot => _dlgPrimaryLbl != null ? _dlgPrimaryLbl.text : string.Empty;
        public string DialogAbandonLabelSnapshot => _dlgAbandonLbl != null ? _dlgAbandonLbl.text : string.Empty;
        public bool IsDialogAbandonVisible => _dlgAbandonBtn != null && _dlgAbandonBtn.gameObject.activeSelf;

        public void TriggerDialogWayfinder()
        {
            var active = FindActiveByKey(DialogQuestKey);
            if (active != null && WayOf(active).Length > 0)
            {
                OnWayfinderRoomRequested?.Invoke(WayOf(active));
                CloseQuestDialog();
                return;
            }
            var offer = FindAvailableByKey(DialogQuestKey);
            if (offer != null && offer.Checkpoints.Count > 0 && !string.IsNullOrEmpty(offer.Checkpoints[0].RoomEntry))
            {
                OnWayfinderRoomRequested?.Invoke(offer.Checkpoints[0].RoomEntry);
                CloseQuestDialog();
            }
        }

        public void CycleNpcDialogQuest()
        {
            var keys = CollectNpcDialogKeys(DialogNpcId);
            if (keys.Count <= 1) return;
            int idx = keys.IndexOf(DialogQuestKey);
            DialogQuestKey = keys[(idx + 1) % keys.Count];
            _twice.Disarm();
            RefreshQuestDialogUi();
        }

        private List<string> CollectNpcDialogKeys(string npcId)
        {
            var keys = new List<string>();
            if (LatestPanel == null || string.IsNullOrEmpty(npcId)) return keys;
            // 1. Ready turn-in / verifiable active quests first (`?` gold)
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                var a = LatestPanel.Active[i];
                if ((a.TurnInId == npcId || a.GiverId == npcId) &&
                    (a.CanFinishNow || a.ReadyToFinish || a.CanCheckNow) &&
                    !keys.Contains(a.Key))
                {
                    keys.Add(a.Key);
                }
            }
            // 2. Available quest offers next (`!` gold), guided tour offers before optional offers
            for (int i = 0; i < LatestPanel.Available.Count; i++)
            {
                var av = LatestPanel.Available[i];
                if (av.GiverId == npcId &&
                    (string.Equals(av.Category, "guided", StringComparison.OrdinalIgnoreCase) || GuidedStepNumber(av.Key) > 0) &&
                    !keys.Contains(av.Key))
                {
                    keys.Add(av.Key);
                }
            }
            for (int i = 0; i < LatestPanel.Available.Count; i++)
            {
                var av = LatestPanel.Available[i];
                if (av.GiverId == npcId && !keys.Contains(av.Key))
                    keys.Add(av.Key);
            }
            // 3. Remaining in-progress active quests (`?` silver)
            for (int i = 0; i < LatestPanel.Active.Count; i++)
            {
                var a = LatestPanel.Active[i];
                if ((a.TurnInId == npcId || a.GiverId == npcId) && !keys.Contains(a.Key))
                    keys.Add(a.Key);
            }
            return keys;
        }

        private void RefreshQuestDialogUi()
        {
            if (LatestPanel == null) return;
            var active = FindActiveByKey(DialogQuestKey);
            var offer = active == null ? FindAvailableByKey(DialogQuestKey) : null;
            var npcKeys = CollectNpcDialogKeys(DialogNpcId);
            if (_dlgShopRow != null) DrawDialogShops();

            if (_dlgCycleBtn != null)
            {
                _dlgCycleBtn.gameObject.SetActive(npcKeys.Count > 1);
                if (_dlgCycleLbl != null)
                {
                    int pos = Mathf.Max(0, npcKeys.IndexOf(DialogQuestKey)) + 1;
                    _dlgCycleLbl.text = $"QUEST {pos}/{npcKeys.Count}";
                }
            }

            if (offer != null)
            {
                if (_dlgCrestText != null) _dlgCrestText.text = "!";
                if (_dlgCrestBg != null) _dlgCrestBg.color = new Color(0.96f, 0.74f, 0.18f, 1f);
                if (_dlgTitleText != null) _dlgTitleText.text = offer.Title.ToUpperInvariant();
                if (_dlgSubtitleText != null)
                {
                    string turnIn = offer.TurnInId != offer.GiverId ? $"  ·  Turn in to: {offer.TurnInName}" : string.Empty;
                    _dlgSubtitleText.text = $"Offered by {offer.GiverName}{turnIn}";
                }
                if (_dlgBodyText != null)
                {
                    var sb = new StringBuilder(512);
                    int offerStep = GuidedStepNumber(offer.Key);
                    if (offerStep > 0)
                        sb.Append($"<b><color=#66EEAA>{StepTag(offerStep)}</color></b>\n");
                    sb.Append(MushProtocol.EscapeUnityRichText(offer.Introduction)).Append("\n\n");
                    sb.Append("<b><color=#FFDF77>REQUIREMENTS & STEPS</color></b>\n");
                    for (int i = 0; i < offer.Checkpoints.Count; i++)
                    {
                        var cp = offer.Checkpoints[i];
                        sb.Append("• <b>").Append(MushProtocol.EscapeUnityRichText(cp.Title)).Append("</b>");
                        if (!string.IsNullOrEmpty(cp.RoomName))
                            sb.Append(" <color=#77DDFF>(").Append(MushProtocol.EscapeUnityRichText(cp.RoomName)).Append(")</color>");
                        sb.Append('\n').Append("<color=#99B8CC>  ").Append(MushProtocol.EscapeUnityRichText(cp.Instructions)).Append("</color>\n");
                    }
                    if (offer.AllowRestart)
                        sb.Append("\n<color=#88AAC8>Optional · Restartable (abandon and restart any time without penalty)</color>");
                    _dlgBodyText.text = sb.ToString();
                }
                if (_dlgRewardText != null)
                    _dlgRewardText.text = $"<b>REWARD:</b> {MushProtocol.EscapeUnityRichText(offer.RewardSummary)}";
                if (_dlgPrimaryBtn != null) _dlgPrimaryBtn.gameObject.SetActive(true);
                if (_dlgPrimaryLbl != null) _dlgPrimaryLbl.text = "ACCEPT QUEST";
                if (_dlgWayfinderBtn != null) _dlgWayfinderBtn.gameObject.SetActive(offer.Checkpoints.Count > 0 && !string.IsNullOrEmpty(offer.Checkpoints[0].RoomEntry));
                bool canDecline = !offer.AllowRestart && !string.IsNullOrEmpty(offer.DeclineCmd);
                if (_dlgAbandonBtn != null) _dlgAbandonBtn.gameObject.SetActive(canDecline);
                if (canDecline && _dlgAbandonLbl != null)
                    _dlgAbandonLbl.text = _twice.IsArmed(offer.DeclineCmd, offer.Title) ? "CONFIRM DECLINE" : "DECLINE";
                TacSimKitLook.Dress(_dlgAbandonBtn, canDecline && _twice.IsArmed(offer.DeclineCmd, offer.Title), false, () => _twice.TimeLeft);
                return;
            }

            if (active != null)
            {
                bool hasHoldSummary = TryGetQuestHoldReadinessSummary(active, out string holdSummary, out bool holdReady);
                bool needsRigRecovery = hasHoldSummary && IsRecoverRigFirst(holdSummary);
                bool goldenQ = !needsRigRecovery && (active.CanFinishNow || active.ReadyToFinish || active.CanCheckNow);
                if (_dlgCrestText != null) _dlgCrestText.text = needsRigRecovery ? "!" : "?";
                if (_dlgCrestBg != null)
                {
                    _dlgCrestBg.color = needsRigRecovery
                        ? new Color(0.92f, 0.34f, 0.30f, 1f)
                        : (goldenQ ? new Color(0.98f, 0.78f, 0.18f, 1f) : new Color(0.45f, 0.52f, 0.62f, 1f));
                }
                if (_dlgTitleText != null) _dlgTitleText.text = active.Title.ToUpperInvariant();
                if (_dlgSubtitleText != null)
                {
                    string turnIn = active.TurnInId != active.GiverId ? $"  ·  Turn in to: {active.TurnInName}" : string.Empty;
                    _dlgSubtitleText.text = $"Giver: {active.GiverName}{turnIn}";
                }
                if (_dlgBodyText != null)
                {
                    var sb = new StringBuilder(512);
                    int activeStep = GuidedStepNumber(active.Key);
                    if (activeStep > 0)
                        sb.Append($"<b><color=#66EEAA>{StepTag(activeStep)}</color></b>");
                    if (needsRigRecovery)
                    {
                        if (activeStep > 0) sb.Append("  ");
                        sb.Append("<color=#FF7766><b>[!] RECOVER RIG FIRST</b></color>");
                    }
                    else if (active.CanFinishNow)
                    {
                        if (activeStep > 0) sb.Append("  ");
                        sb.Append("<color=#55EE99><b>[?] READY TO COMPLETE HERE</b></color>");
                    }
                    if (activeStep > 0 || active.CanFinishNow || needsRigRecovery) sb.Append('\n');
                    sb.Append(MushProtocol.EscapeUnityRichText(active.Introduction)).Append("\n\n");
                    sb.Append("<b><color=#FFDF77>OBJECTIVES</color></b>\n");
                    for (int i = 0; i < active.Checkpoints.Count; i++)
                    {
                        var cp = active.Checkpoints[i];
                        bool hasLiveBadge = TryGetCheckpointLiveBadge(cp, out string liveBadge, out string liveCol);
                        string mark = cp.Checked ? "<color=#55EE99>[✓]</color>" : (cp.LiveReady ? "<color=#FFDD55>[◆]</color>" : "<color=#99BBCC>[ ]</color>");
                        sb.Append(mark).Append(" <b>").Append(MushProtocol.EscapeUnityRichText(cp.Title)).Append("</b>");
                        if (hasLiveBadge)
                            sb.Append(" <color=").Append(liveCol).Append("><b>").Append(MushProtocol.EscapeUnityRichText(liveBadge)).Append("</b></color>");
                        if (!string.IsNullOrEmpty(cp.RoomName))
                            sb.Append(" <color=#77DDFF>(").Append(MushProtocol.EscapeUnityRichText(cp.RoomName)).Append(")</color>");
                        sb.Append('\n');
                        AppendWorksLine(sb, active, cp);
                        if (!string.IsNullOrEmpty(cp.DetailText))
                            sb.Append("<color=#66EEAA>  ").Append(MushProtocol.EscapeUnityRichText(cp.DetailText)).Append("</color>\n");
                        else
                            sb.Append("<color=#99B8CC>  ").Append(MushProtocol.EscapeUnityRichText(cp.Instructions)).Append("</color>\n");
                    }
                    if (hasHoldSummary)
                    {
                        string holdCol = HoldReadinessColorHex(holdSummary, holdReady);
                        sb.Append($"\n<color={holdCol}><b>{MushProtocol.EscapeUnityRichText(holdSummary)}</b></color>\n");
                    }
                    if (!needsRigRecovery && TryGetQuestPreflightReadinessSummary(active, out string pfSummary, out _))
                    {
                        string pfCol = PreflightColorHex(pfSummary);
                        sb.Append($"<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(pfSummary)}</b></color>\n");
                    }
                    string shipHoldLine = FormatLiveShipHoldTelemetryLine();
                    if (!string.IsNullOrEmpty(shipHoldLine))
                    {
                        sb.Append($"<color=#88AAC8>{MushProtocol.EscapeUnityRichText(shipHoldLine)}</color>\n");
                    }
                    if (TryGetStowageAwareSuggestedCommand(active, out string sugLbl, out string sugCmd))
                    {
                        sb.Append($"\n<color=#FFDD44><b>SUGGESTED CMD:</b></color> <color=#66EEAA>{MushProtocol.EscapeUnityRichText(sugCmd.Trim())}</color> ({MushProtocol.EscapeUnityRichText(sugLbl)})\n");
                    }
                    if (((!active.CanFinishNow && !active.ReadyToFinish) || needsRigRecovery) &&
                        TryGetSurfaceMiningStatusForQuest(active, out var dlgMining) &&
                        !IsMiningOreStowed(dlgMining))
                    {
                        sb.Append($"<color=#FFDD44><b>PROSPECTING:</b></color> <color=#77DDFF>{MushProtocol.EscapeUnityRichText(PrepLine(dlgMining))}</color>\n");
                    }
                    if (active.AllowRestart)
                        sb.Append("\n<color=#88AAC8>Optional · Restartable (abandon and restart any time without penalty)</color>");
                    _dlgBodyText.text = sb.ToString();
                }
                if (_dlgRewardText != null)
                    _dlgRewardText.text = $"<b>REWARD:</b> {MushProtocol.EscapeUnityRichText(active.RewardSummary)}";
                if (_dlgPrimaryBtn != null) _dlgPrimaryBtn.gameObject.SetActive(true);
                if (_dlgPrimaryLbl != null)
                {
                    if (needsRigRecovery) _dlgPrimaryLbl.text = "RECOVER RIG [!]";
                    else if (active.CanFinishNow) _dlgPrimaryLbl.text = "COMPLETE QUEST";
                    else if (active.CanCheckNow)
                        _dlgPrimaryLbl.text = active.TurnInHere ? "VERIFY & TURN IN" : "VERIFY OBJECTIVE";
                    else _dlgPrimaryLbl.text = "TRACK ON HUD";
                }
                if (_dlgWayfinderBtn != null) _dlgWayfinderBtn.gameObject.SetActive(WayOf(active).Length > 0);
                if (_dlgAbandonBtn != null) _dlgAbandonBtn.gameObject.SetActive(true);
                if (_dlgAbandonLbl != null)
                    _dlgAbandonLbl.text = _twice.IsArmed(active.AbandonCmd, active.Title) ? "CONFIRM ABANDON" : "ABANDON QUEST";
                TacSimKitLook.Dress(_dlgAbandonBtn, _twice.IsArmed(active.AbandonCmd, active.Title), false, () => _twice.TimeLeft);
            }
        }
    }
}
