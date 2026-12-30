using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The Journal: the list of the quests in its three tabs.</summary>
    public sealed partial class TacSimQuestJournal
    {
        private GameObject _modalRoot;
        private Text _bodyText;
        private Text _tabHintText;

        // Structured Quests sub-tab bar & action controls inside [J] modal
        private GameObject _questSubBar;
        private Image _subActiveImg;
        private Image _subAvailImg;
        private Image _subDoneImg;
        private Text _subActiveLbl;
        private Text _subAvailLbl;
        private Text _subDoneLbl;
        private GameObject _questStructActions;
        private Button _qPrimaryBtn;
        private Text _qPrimaryLbl;
        private Button _qPrefillBtn;
        private Text _qPrefillLbl;
        private Button _qWayfinderBtn;
        private Button _qAbandonBtn;
        private Text _qAbandonLbl;
        private Button _qNextBtn;

        public string JournalBodySnapshot => _bodyText != null ? _bodyText.text : string.Empty;
        private void BuildJournalModal(Transform hudRoot)
        {
            _modalRoot = CreatePanel(
                hudRoot,
                "QuestAndOpsJournalModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-465f, -305f),
                new Vector2(465f, 305f),
                new Color(0.03f, 0.06f, 0.11f, 0.985f));

            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(1f, 0.82f, 0.36f, 0.95f));

            var hdr = CreateText(_modalRoot.transform, "QUEST LOG, PASSAGES, SURVEYS & CLAIMS [J]", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.86f, 0.44f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.76f, 1f), new Vector2(18f, -42f), new Vector2(0f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.46f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -40f), new Vector2(-14f, -10f));

            // Sub-tab bar for structured Quests (Active / Available Here / Completed)
            _questSubBar = CreatePanel(_modalRoot.transform, "QuestSubTabs", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -78f), new Vector2(-16f, -50f), Color.clear);
            var shlg = _questSubBar.AddComponent<HorizontalLayoutGroup>();
            shlg.spacing = 6f;
            shlg.childControlWidth = true;
            shlg.childControlHeight = true;
            shlg.childForceExpandWidth = true;

            var bAct = CreateLabeledButton(_questSubBar.transform, "ACTIVE (0)", new Color(0.48f, 0.36f, 0.14f), () => SelectQuestSubTab("active"), out _subActiveLbl);
            _subActiveImg = bAct.GetComponent<Image>();
            var bAv = CreateLabeledButton(_questSubBar.transform, "AVAILABLE HERE (0)", new Color(0.12f, 0.22f, 0.32f), () => SelectQuestSubTab("available"), out _subAvailLbl);
            _subAvailImg = bAv.GetComponent<Image>();
            var bDn = CreateLabeledButton(_questSubBar.transform, "COMPLETED (0)", new Color(0.12f, 0.22f, 0.32f), () => SelectQuestSubTab("completed"), out _subDoneLbl);
            _subDoneImg = bDn.GetComponent<Image>();

            _tabHintText = CreateText(_modalRoot.transform, "Live ledger synchronized via +quest", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.96f));
            SetRect(_tabHintText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -100f), new Vector2(-18f, -80f));

            var bodyPanel = CreatePanel(_modalRoot.transform, "JournalBody", Vector2.zero, Vector2.one, new Vector2(16f, 98f), new Vector2(-16f, -104f), new Color(0.02f, 0.05f, 0.09f, 0.94f));
            _bodyText = CreateText(bodyPanel.transform, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.94f, 0.99f));
            _bodyText.supportRichText = true;
            _bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _bodyText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_bodyText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 12f), new Vector2(-14f, -12f));

            // Structured Quest contextual actions row
            _questStructActions = CreatePanel(_modalRoot.transform, "QuestStructActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 56f), new Vector2(-16f, 92f), Color.clear);
            var qHlg = _questStructActions.AddComponent<HorizontalLayoutGroup>();
            qHlg.spacing = 6f;
            qHlg.childControlWidth = true;
            qHlg.childControlHeight = true;
            qHlg.childForceExpandWidth = true;

            _qNextBtn = CreateButton(_questStructActions.transform, "NEXT QUEST ▸", new Color(0.14f, 0.28f, 0.40f), CycleSelectedJournalQuest);
            _qPrimaryBtn = CreateLabeledButton(_questStructActions.transform, "ACCEPT / VERIFY", new Color(0.66f, 0.46f, 0.12f), TriggerJournalPrimaryAction, out _qPrimaryLbl);
            WatchRecover(_qPrimaryBtn, () => ActiveQuestSubTab == "active" && LatestPanel?.Active.Count > 0 ? LatestPanel.Active[_selectedQuestIndex % LatestPanel.Active.Count] : null);
            _qPrefillBtn = CreateLabeledButton(_questStructActions.transform, "PREFILL CMD", new Color(0.22f, 0.46f, 0.24f), () => TriggerJournalSuggestedPrefill(), out _qPrefillLbl);
            _qPrefillBtn.gameObject.SetActive(false);
            _qWayfinderBtn = CreateButton(_questStructActions.transform, "WAYFINDER ROUTE", new Color(0.12f, 0.44f, 0.56f), TriggerJournalWayfinder);
            _qAbandonBtn = CreateLabeledButton(_questStructActions.transform, "ABANDON QUEST", new Color(0.46f, 0.16f, 0.18f), TriggerJournalAbandon, out _qAbandonLbl);

            // Bottom action strip
            var actRow = CreatePanel(_modalRoot.transform, "JournalActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 14f), new Vector2(-16f, 50f), Color.clear);
            var aHlg = actRow.AddComponent<HorizontalLayoutGroup>();
            aHlg.spacing = 8f;
            aHlg.childControlWidth = true;
            aHlg.childControlHeight = true;
            aHlg.childForceExpandWidth = true;

            CreateButton(actRow.transform, "REFRESH", new Color(0.14f, 0.44f, 0.56f), () => OnRefreshRequested?.Invoke());
            CreateButton(actRow.transform, "PIN ACTIVE TO HUD", new Color(0.46f, 0.36f, 0.14f), PinActiveQuestSummary);
            CreateButton(actRow.transform, "CLEAR PIN", new Color(0.36f, 0.18f, 0.20f), ClearPinnedObjective);
            CreateButton(actRow.transform, "HAUL BOARD (+haul)", new Color(0.16f, 0.38f, 0.48f), () => OnCommandRequested?.Invoke("+haul"));
            CreateButton(actRow.transform, "ESCORT (+escort)", new Color(0.18f, 0.36f, 0.52f), () => OnCommandRequested?.Invoke("+escort"));

            RefreshJournalBody();
            _modalRoot.SetActive(false);
        }

        public void SelectQuestSubTab(string subTab)
        {
            ActiveQuestSubTab = subTab ?? "active";
            _selectedQuestIndex = ResolveDefaultJournalIndex(ActiveQuestSubTab);
            _twice.Disarm();
            RefreshJournalBody();
        }

        private int ResolveDefaultJournalIndex(string subTab)
        {
            if (LatestPanel == null) return 0;
            if (string.Equals(subTab, "active", StringComparison.OrdinalIgnoreCase) && LatestPanel.Active.Count > 0)
            {
                for (int i = 0; i < LatestPanel.Active.Count; i++)
                    if (LatestPanel.Active[i].CanFinishNow) return i;
                for (int i = 0; i < LatestPanel.Active.Count; i++)
                    if (LatestPanel.Active[i].CanCheckNow || LatestPanel.Active[i].ReadyToFinish) return i;
                if (!string.IsNullOrEmpty(TrackedQuestKey))
                {
                    for (int i = 0; i < LatestPanel.Active.Count; i++)
                        if (string.Equals(LatestPanel.Active[i].Key, TrackedQuestKey, StringComparison.Ordinal)) return i;
                }
                return 0;
            }
            if (string.Equals(subTab, "available", StringComparison.OrdinalIgnoreCase) && LatestPanel.Available.Count > 0)
            {
                for (int i = 0; i < LatestPanel.Available.Count; i++)
                {
                    var av = LatestPanel.Available[i];
                    if (av != null &&
                        (string.Equals(av.Category, "guided", StringComparison.OrdinalIgnoreCase) ||
                         GuidedStepNumber(av.Key) > 0))
                    {
                        return i;
                    }
                }
            }
            return 0;
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            if (open) CloseQuestDialog();
            if (!open) _twice.Disarm();
            _modalRoot.SetActive(open);
            if (!open) return;
            OnRefreshRequested?.Invoke();
            RefreshJournalBody();
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public bool TriggerJournalSuggestedPrefill()
        {
            if (LatestPanel == null) return false;
            if (ActiveQuestSubTab == "completed" &&
                TryGetGuidedTourProgress(out _, out _, out _, out bool completedAllDone) &&
                completedAllDone)
            {
                SetOpen(false);
                OnPrefillCommandRequested?.Invoke("+market/jobs");
                return true;
            }
            if (LatestPanel.Active.Count == 0)
            {
                if ((ActiveQuestSubTab == "active" || ActiveQuestSubTab == "completed") && TryGetNextGuidedOffer(out _))
                {
                    string curPort = _boundTradeState != null
                        ? (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                            ? _boundTradeState.ActiveVenue
                            : _boundTradeState.AboardDockedPortHint)
                        : string.Empty;
                    if (!IsAboardSailBlocked &&
                        !string.IsNullOrEmpty(curPort) &&
                        TryGetNextGuidedOfferDestination(curPort, out var sailDest))
                    {
                        SetOpen(false);
                        OnPrefillCommandRequested?.Invoke(TacSimPassages.Command(_boundTradeState, "+ship/plan", sailDest.PortId));
                        return true;
                    }
                }
                if (ActiveQuestSubTab == "active" &&
                    TryGetGuidedTourProgress(out _, out _, out _, out bool allTourDone) &&
                    allTourDone)
                {
                    SetOpen(false);
                    OnPrefillCommandRequested?.Invoke("+market/jobs");
                    return true;
                }
                return false;
            }
            var active = LatestPanel.Active[_selectedQuestIndex % LatestPanel.Active.Count];
            if (!TryGetStowageAwareSuggestedCommand(active, out _, out string cmd))
                return false;
            SetOpen(false);
            OnPrefillCommandRequested?.Invoke(cmd);
            return true;
        }

        private void CycleSelectedJournalQuest()
        {
            if (LatestPanel == null) return;
            int count = ActiveQuestSubTab == "available"
                ? LatestPanel.Available.Count
                : ActiveQuestSubTab == "completed"
                    ? LatestPanel.Completed.Count
                    : LatestPanel.Active.Count;
            if (count <= 1) return;
            _selectedQuestIndex = (_selectedQuestIndex + 1) % count;
            _twice.Disarm();
            RefreshJournalBody();
        }

        private void TriggerJournalPrimaryAction()
        {
            if (LatestPanel == null) return;
            if (ActiveQuestSubTab == "available" && LatestPanel.Available.Count > 0)
            {
                var offer = LatestPanel.Available[_selectedQuestIndex % LatestPanel.Available.Count];
                if (!string.IsNullOrEmpty(offer.AcceptCmd))
                {
                    _manualPinActive = false;
                    OnCommandRequested?.Invoke(offer.AcceptCmd);
                }
                return;
            }
            if (ActiveQuestSubTab == "active" && LatestPanel.Active.Count > 0)
            {
                var active = LatestPanel.Active[_selectedQuestIndex % LatestPanel.Active.Count];
                if (QuestNeedsRigRecovery(active))
                    OnCommandRequested?.Invoke(TacSimRecoverRig.Command);
                else if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
                    OnCommandRequested?.Invoke(active.FinishCmd);
                else if (active.CanCheckNow && !string.IsNullOrEmpty(active.CheckCmd))
                    OnCommandRequested?.Invoke(active.CheckCmd);
                else
                    TrackQuest(active.Key);
            }
            else if (ActiveQuestSubTab == "active" && LatestPanel.Active.Count == 0 && LatestPanel.Available.Count > 0)
            {
                SelectQuestSubTab("available");
            }
            else if (ActiveQuestSubTab == "active" &&
                     LatestPanel.Active.Count == 0 &&
                     TryGetGuidedTourProgress(out _, out _, out _, out bool allTourDone) &&
                     allTourDone)
            {
                SelectQuestSubTab("completed");
            }
        }

        public void TriggerJournalPrimaryActionForTests() => TriggerJournalPrimaryAction();

        public void TriggerJournalWayfinder()
        {
            if (LatestPanel == null) return;
            if (ActiveQuestSubTab == "active" && LatestPanel.Active.Count > 0)
            {
                var active = LatestPanel.Active[_selectedQuestIndex % LatestPanel.Active.Count];
                if (WayOf(active).Length > 0)
                {
                    OnWayfinderRoomRequested?.Invoke(WayOf(active));
                    SetOpen(false);
                }
            }
            else if ((ActiveQuestSubTab == "active" || ActiveQuestSubTab == "completed") && LatestPanel.Active.Count == 0 &&
                TryGetNextGuidedOffer(out var nextOffer) && !string.IsNullOrEmpty(nextOffer.GiverRoomEntry))
            {
                OnWayfinderRoomRequested?.Invoke(nextOffer.GiverRoomEntry);
                SetOpen(false);
            }
            else if (ActiveQuestSubTab == "available" && LatestPanel.Available.Count > 0)
            {
                var offer = LatestPanel.Available[_selectedQuestIndex % LatestPanel.Available.Count];
                if (offer.Checkpoints.Count > 0 && !string.IsNullOrEmpty(offer.Checkpoints[0].RoomEntry))
                {
                    OnWayfinderRoomRequested?.Invoke(offer.Checkpoints[0].RoomEntry);
                    SetOpen(false);
                }
            }
        }

        private void TriggerJournalAbandon()
        {
            if (LatestPanel == null) return;
            if (ActiveQuestSubTab == "active" && LatestPanel.Active.Count > 0)
            {
                var active = LatestPanel.Active[_selectedQuestIndex % LatestPanel.Active.Count];
                if (string.IsNullOrEmpty(active.AbandonCmd)) return;
                if (!_twice.Press(active.AbandonCmd, active.Title, _ => RefreshJournalBody())) return;
                OnCommandRequested?.Invoke(active.AbandonCmd);
                return;
            }
            if (ActiveQuestSubTab == "available" && LatestPanel.Available.Count > 0)
            {
                var offer = LatestPanel.Available[_selectedQuestIndex % LatestPanel.Available.Count];
                if (offer.AllowRestart || string.IsNullOrEmpty(offer.DeclineCmd)) return;
                if (!_twice.Press(offer.DeclineCmd, offer.Title, _ => RefreshJournalBody())) return;
                OnCommandRequested?.Invoke(offer.DeclineCmd);
            }
        }

        private void RefreshJournalBody()
        {
            bool structuredQuests = LatestPanel != null;
            if (_questSubBar != null) _questSubBar.SetActive(structuredQuests);
            if (_questStructActions != null) _questStructActions.SetActive(structuredQuests);

            if (structuredQuests)
            {
                if (_subActiveLbl != null) _subActiveLbl.text = $"ACTIVE ({LatestPanel.Active.Count})";
                if (_subAvailLbl != null) _subAvailLbl.text = $"AVAILABLE HERE ({LatestPanel.Available.Count})";
                if (_subDoneLbl != null) _subDoneLbl.text = $"COMPLETED ({LatestPanel.Completed.Count})";
                if (_subActiveImg != null) _subActiveImg.color = ActiveQuestSubTab == "active" ? new Color(0.56f, 0.42f, 0.14f, 1f) : new Color(0.10f, 0.20f, 0.30f, 0.94f);
                if (_subAvailImg != null) _subAvailImg.color = ActiveQuestSubTab == "available" ? new Color(0.56f, 0.42f, 0.14f, 1f) : new Color(0.10f, 0.20f, 0.30f, 0.94f);
                if (_subDoneImg != null) _subDoneImg.color = ActiveQuestSubTab == "completed" ? new Color(0.14f, 0.46f, 0.32f, 1f) : new Color(0.10f, 0.20f, 0.30f, 0.94f);

                if (_tabHintText != null)
                {
                    string tourSnap = GuidedTourProgressSnapshot;
                    string tourPrefix = !string.IsNullOrEmpty(tourSnap) ? $"GUIDED {tourSnap}  ·  " : string.Empty;
                    _tabHintText.text = $"{tourPrefix}Room: {LatestPanel.RoomName}  ·  {LatestPanel.Active.Count} active / {LatestPanel.Completed.Count} completed";
                }

                var sb = new StringBuilder(512);
                var roadmapSteps = new List<GuidedTourRoadmapStep>(GuidedTourRoadmapMeta.Length);
                if (TryGetGuidedTourRoadmap(roadmapSteps))
                {
                    sb.Append("<b><color=#FFDF77>GUIDED CORRIDOR TOUR:</color></b> ");
                    for (int i = 0; i < roadmapSteps.Count; i++)
                    {
                        if (i > 0) sb.Append("  ");
                        var s = roadmapSteps[i];
                        string color;
                        string badge;
                        if (s.Status == GuidedTourStepStatus.Completed)
                        {
                            color = "#55EE99";
                            badge = "[✓]";
                        }
                        else if (s.Status == GuidedTourStepStatus.Active)
                        {
                            bool stepRec = QuestNeedsRigRecovery(FindActiveByKey(s.Key));
                            color = stepRec ? "#FF7766" : (s.ReadyToTurnIn ? "#55EE99" : "#FFDF77");
                            badge = stepRec ? "[!]" : (s.ReadyToTurnIn ? "[?]" : "[▸]");
                        }
                        else if (s.Status == GuidedTourStepStatus.Available)
                        {
                            color = "#FFEE55";
                            badge = "[!]";
                        }
                        else
                        {
                            color = "#6E859C";
                            badge = "[○]";
                        }
                        sb.Append("<color=").Append(color).Append('>').Append(badge).Append(' ')
                          .Append(s.Step).Append(". ").Append(MushProtocol.EscapeUnityRichText(s.ShortLabel))
                          .Append("</color>");
                    }
                    sb.Append("\n\n");
                }
                if (ActiveQuestSubTab == "active")
                {
                    if (LatestPanel.Active.Count == 0)
                    {
                        bool showPrefill = false;
                        bool showWayfinder = false;
                        bool tourMastered = false;
                        if (TryGetNextGuidedOffer(out var nextOffer))
                        {
                            sb.Append($"<color=#88AAC8>No active quests. <b><color=#FFDD44>Next Guided Step ({StepOf(nextOffer.Step)}): {MushProtocol.EscapeUnityRichText(nextOffer.ShortLabel)}</color></b> — speak with <b>{MushProtocol.EscapeUnityRichText(nextOffer.GiverLabel)}</b> in <color=#77DDFF>{MushProtocol.EscapeUnityRichText(nextOffer.GiverRoomName)}</color> ({MushProtocol.EscapeUnityRichText(nextOffer.LocationLabel)}).</color>");
                            showWayfinder = !string.IsNullOrEmpty(nextOffer.GiverRoomEntry);
                            string curPort = _boundTradeState != null
                                ? (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                                    ? _boundTradeState.ActiveVenue
                                    : _boundTradeState.AboardDockedPortHint)
                                : string.Empty;
                            if (!IsAboardSailBlocked &&
                                !string.IsNullOrEmpty(curPort) &&
                                TryGetNextGuidedOfferDestination(curPort, out var sailDest))
                            {
                                sb.Append($"\n<color=#77DDFF>Sail:</color> +ship/plan {MushProtocol.EscapeUnityRichText(sailDest.PortId)} ({MushProtocol.EscapeUnityRichText(sailDest.PortLabel)})");
                                if (TryGetNextGuidedOfferPreflightSummary(curPort, out string pfSum, out _))
                                {
                                    string pfCol = PreflightColorHex(pfSum);
                                    sb.Append($"\n<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(pfSum)}</b></color>");
                                }
                                showPrefill = true;
                                if (_qPrefillLbl != null)
                                    _qPrefillLbl.text = $"SAIL {sailDest.PortId.ToUpperInvariant()}";
                            }
                        }
                        else if (TryGetGuidedTourProgress(out int tourDone, out int tourTotal, out _, out bool allTourDone) && allTourDone)
                        {
                            tourMastered = true;
                            sb.Append($"<color=#55EE99><b>★ CORRIDOR CAPTAIN — GUIDED TOUR COMPLETE ({tourDone}/{tourTotal}) ★</b></color>\n");
                            sb.Append($"<color=#88AAC8>All {tourTotal} guided onboarding steps complete. Browse corridor haulage, survey commissions (+market/jobs), or optional NPC contracts next.</color>");
                            showPrefill = true;
                            if (_qPrefillLbl != null)
                                _qPrefillLbl.text = "JOBS BOARD";
                        }
                        else
                        {
                            sb.Append("<color=#88AAC8>No active quests. Look for NPCs with a floating golden <b>!</b> marker (such as Maren Halvorsen in Port Watch Arrivals).</color>");
                        }
                        bool showViewOffers = LatestPanel.Available.Count > 0;
                        bool showPrimary = showViewOffers || tourMastered;
                        if (showViewOffers)
                        {
                            sb.Append($"\n<color=#FFDD44><b>[!] {LatestPanel.Available.Count} {(LatestPanel.Available.Count == 1 ? "offer" : "offers")} available here</b></color>");
                            if (_qPrimaryLbl != null)
                                _qPrimaryLbl.text = $"VIEW OFFERS ({LatestPanel.Available.Count})";
                        }
                        else if (tourMastered && _qPrimaryLbl != null)
                        {
                            _qPrimaryLbl.text = $"COMPLETED ({LatestPanel.Completed.Count})";
                        }
                        if (_qPrimaryBtn != null) _qPrimaryBtn.gameObject.SetActive(showPrimary);
                        if (_qPrefillBtn != null) _qPrefillBtn.gameObject.SetActive(showPrefill);
                        if (_qWayfinderBtn != null) _qWayfinderBtn.gameObject.SetActive(showWayfinder);
                        if (_qAbandonBtn != null) _qAbandonBtn.gameObject.SetActive(false);
                        if (_qNextBtn != null) _qNextBtn.gameObject.SetActive(false);
                    }
                    else
                    {
                        int sel = _selectedQuestIndex % LatestPanel.Active.Count;
                        var q = LatestPanel.Active[sel];
                        int activeStep = GuidedStepNumber(q.Key);
                        bool jHasHold = TryGetQuestHoldReadinessSummary(q, out string jHoldSummary, out bool jHoldReady);
                        bool jNeedsRigRecovery = jHasHold && IsRecoverRigFirst(jHoldSummary);
                        string activeStepTag = activeStep > 0 ? $" <color=#66EEAA>{StepTag(activeStep)}</color>" : string.Empty;
                        string readyLead = jNeedsRigRecovery
                            ? "<color=#FF7766>[!]</color> "
                            : (q.CanFinishNow ? "<color=#55EE99>[?]</color> " : string.Empty);
                        sb.Append($"{readyLead}<b><color=#FFDF77>[{sel + 1}/{LatestPanel.Active.Count}] {MushProtocol.EscapeUnityRichText(q.Title)}</color></b>{activeStepTag}\n");
                        if (jNeedsRigRecovery)
                            sb.Append($"<color=#FF7766><b>[!] RECOVER RIG FIRST — RUN {TacSimRecoverRig.Command} BEFORE TURNING IN</b></color>\n");
                        else if (q.CanFinishNow)
                            sb.Append("<color=#55EE99><b>READY TO COMPLETE HERE</b></color>\n");
                        sb.Append($"<color=#77DDFF>Giver: {MushProtocol.EscapeUnityRichText(q.GiverName)}  ·  Turn in: {MushProtocol.EscapeUnityRichText(q.TurnInName)}</color>\n");
                        sb.Append(MushProtocol.EscapeUnityRichText(q.Introduction)).Append("\n\n");
                        for (int i = 0; i < q.Checkpoints.Count; i++)
                        {
                            var cp = q.Checkpoints[i];
                            bool hasLiveBadge = TryGetCheckpointLiveBadge(cp, out string liveBadge, out string liveCol);
                            string mark = cp.Checked ? "<color=#55EE99>[✓]</color>" : (cp.LiveReady ? "<color=#FFDD55>[◆]</color>" : "<color=#99BBCC>[ ]</color>");
                            sb.Append($"{mark} <b>{MushProtocol.EscapeUnityRichText(cp.Title)}</b>");
                            if (hasLiveBadge)
                                sb.Append($" <color={liveCol}><b>{MushProtocol.EscapeUnityRichText(liveBadge)}</b></color>");
                            if (!string.IsNullOrEmpty(cp.RoomName))
                                sb.Append($" <color=#77DDFF>({MushProtocol.EscapeUnityRichText(cp.RoomName)})</color>");
                            sb.Append('\n');
                            AppendWorksLine(sb, q, cp);
                            if (!string.IsNullOrEmpty(cp.DetailText))
                                sb.Append($"<color=#66EEAA>  {MushProtocol.EscapeUnityRichText(cp.DetailText)}</color>\n");
                            else
                                sb.Append($"<color=#99B8CC>  {MushProtocol.EscapeUnityRichText(cp.Instructions)}</color>\n");
                        }
                        if (jHasHold)
                        {
                            string holdCol = HoldReadinessColorHex(jHoldSummary, jHoldReady);
                            sb.Append($"\n<color={holdCol}><b>{MushProtocol.EscapeUnityRichText(jHoldSummary)}</b></color>");
                        }
                        if (!jNeedsRigRecovery && TryGetQuestPreflightReadinessSummary(q, out string jPfSummary, out _))
                        {
                            string pfCol = PreflightColorHex(jPfSummary);
                            sb.Append($"\n<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(jPfSummary)}</b></color>");
                        }
                        string jShipHoldLine = FormatLiveShipHoldTelemetryLine();
                        if (!string.IsNullOrEmpty(jShipHoldLine))
                        {
                            sb.Append($"\n<color=#88AAC8>{MushProtocol.EscapeUnityRichText(jShipHoldLine)}</color>");
                        }
                        if (((!q.CanFinishNow && !q.ReadyToFinish) || jNeedsRigRecovery) &&
                            TryGetSurfaceMiningStatusForQuest(q, out var jMining) &&
                            !IsMiningOreStowed(jMining))
                        {
                            sb.Append($"\n<color=#FFDD44><b>PROSPECTING:</b></color> <color=#77DDFF>{MushProtocol.EscapeUnityRichText(PrepLine(jMining))}</color>");
                        }
                        sb.Append($"\n<color=#FFDF77><b>REWARD:</b> {MushProtocol.EscapeUnityRichText(q.RewardSummary)}</color>");
                        if (q.AllowRestart)
                            sb.Append("\n<color=#88AAC8>Optional · Restartable (abandon and restart any time without penalty)</color>");
                        if (_qNextBtn != null) _qNextBtn.gameObject.SetActive(LatestPanel.Active.Count > 1);
                        if (_qPrimaryBtn != null) _qPrimaryBtn.gameObject.SetActive(true);
                        if (_qPrimaryLbl != null)
                        {
                            if (jNeedsRigRecovery) _qPrimaryLbl.text = "RECOVER RIG [!]";
                            else if (q.CanFinishNow) _qPrimaryLbl.text = "COMPLETE QUEST";
                            else if (q.CanCheckNow) _qPrimaryLbl.text = "VERIFY OBJECTIVE";
                            else _qPrimaryLbl.text = "TRACK ON HUD";
                        }
                        if (_qPrefillBtn != null)
                        {
                            bool hasSuggested = TryGetStowageAwareSuggestedCommand(q, out string sugLbl, out _);
                            _qPrefillBtn.gameObject.SetActive(hasSuggested);
                            if (hasSuggested && _qPrefillLbl != null)
                                _qPrefillLbl.text = sugLbl.ToUpperInvariant();
                        }
                        if (_qWayfinderBtn != null) _qWayfinderBtn.gameObject.SetActive(WayOf(q).Length > 0);
                        if (_qAbandonBtn != null) _qAbandonBtn.gameObject.SetActive(true);
                        if (_qAbandonLbl != null) _qAbandonLbl.text = _twice.IsArmed(q.AbandonCmd, q.Title) ? "CONFIRM ABANDON" : "ABANDON QUEST";
                        TacSimKitLook.Dress(_qAbandonBtn, _twice.IsArmed(q.AbandonCmd, q.Title), false, () => _twice.TimeLeft);
                    }
                }
                else if (ActiveQuestSubTab == "available")
                {
                    if (_qPrefillBtn != null) _qPrefillBtn.gameObject.SetActive(false);
                    if (LatestPanel.Available.Count == 0)
                    {
                        sb.Append("<color=#88AAC8>No quests are offered in this room right now.</color>");
                        if (_qPrimaryBtn != null) _qPrimaryBtn.gameObject.SetActive(false);
                        if (_qWayfinderBtn != null) _qWayfinderBtn.gameObject.SetActive(false);
                        if (_qAbandonBtn != null) _qAbandonBtn.gameObject.SetActive(false);
                        if (_qNextBtn != null) _qNextBtn.gameObject.SetActive(false);
                    }
                    else
                    {
                        int sel = _selectedQuestIndex % LatestPanel.Available.Count;
                        var q = LatestPanel.Available[sel];
                        int availStep = GuidedStepNumber(q.Key);
                        string availStepTag = availStep > 0 ? $" <color=#66EEAA>{StepTag(availStep)}</color>" : string.Empty;
                        sb.Append($"<b><color=#FFDD44>[!] [{sel + 1}/{LatestPanel.Available.Count}] {MushProtocol.EscapeUnityRichText(q.Title)}</color></b>{availStepTag}\n");
                        sb.Append($"<color=#77DDFF>Offered by: {MushProtocol.EscapeUnityRichText(q.GiverName)}  ·  Turn in: {MushProtocol.EscapeUnityRichText(q.TurnInName)}</color>\n");
                        sb.Append(MushProtocol.EscapeUnityRichText(q.Introduction)).Append("\n\n");
                        for (int i = 0; i < q.Checkpoints.Count; i++)
                        {
                            var cp = q.Checkpoints[i];
                            sb.Append($"• <b>{MushProtocol.EscapeUnityRichText(cp.Title)}</b> <color=#77DDFF>({MushProtocol.EscapeUnityRichText(cp.RoomName)})</color>\n");
                            sb.Append($"<color=#99B8CC>  {MushProtocol.EscapeUnityRichText(cp.Instructions)}</color>\n");
                        }
                        sb.Append($"\n<color=#FFDF77><b>REWARD:</b> {MushProtocol.EscapeUnityRichText(q.RewardSummary)}</color>");
                        if (q.AllowRestart)
                            sb.Append("\n<color=#88AAC8>Optional · Restartable (abandon and restart any time without penalty)</color>");
                        if (_qNextBtn != null) _qNextBtn.gameObject.SetActive(LatestPanel.Available.Count > 1);
                        if (_qPrimaryBtn != null) _qPrimaryBtn.gameObject.SetActive(true);
                        if (_qPrimaryLbl != null) _qPrimaryLbl.text = "ACCEPT QUEST";
                        if (_qWayfinderBtn != null) _qWayfinderBtn.gameObject.SetActive(q.Checkpoints.Count > 0 && !string.IsNullOrEmpty(q.Checkpoints[0].RoomEntry));
                        bool canDeclineOffer = !q.AllowRestart && !string.IsNullOrEmpty(q.DeclineCmd);
                        if (_qAbandonBtn != null) _qAbandonBtn.gameObject.SetActive(canDeclineOffer);
                        if (canDeclineOffer && _qAbandonLbl != null)
                            _qAbandonLbl.text = _twice.IsArmed(q.DeclineCmd, q.Title) ? "CONFIRM DECLINE" : "DECLINE";
                        TacSimKitLook.Dress(_qAbandonBtn, canDeclineOffer && _twice.IsArmed(q.DeclineCmd, q.Title), false, () => _twice.TimeLeft);
                    }
                }
                else
                {
                    bool showCompPrefill = false;
                    bool showCompWayfinder = false;
                    if (TryGetGuidedTourProgress(out _, out _, out _, out bool allTourDone) && allTourDone)
                    {
                        sb.Append($"<color=#55EE99><b>★ GUIDED CORRIDOR TOUR COMPLETE ({StepOf(TourSteps)}) — CORRIDOR CAPTAIN ★</b></color>\n");
                        sb.Append("<color=#88AAC8>Jobs Board: click JOBS BOARD (+market/jobs)</color>\n\n");
                        showCompPrefill = true;
                        if (_qPrefillLbl != null) _qPrefillLbl.text = "JOBS BOARD";
                    }
                    else if (TryGetNextGuidedOffer(out var nextOffer))
                    {
                        sb.Append($"<color=#FFDD44><b>[!] Next Guided Step ({StepOf(nextOffer.Step)}): {MushProtocol.EscapeUnityRichText(nextOffer.ShortLabel)}</b></color> — speak with <b>{MushProtocol.EscapeUnityRichText(nextOffer.GiverLabel)}</b> in <color=#77DDFF>{MushProtocol.EscapeUnityRichText(nextOffer.GiverRoomName)}</color> ({MushProtocol.EscapeUnityRichText(nextOffer.LocationLabel)})\n");
                        showCompWayfinder = !string.IsNullOrEmpty(nextOffer.GiverRoomEntry);
                        string curPort = _boundTradeState != null
                            ? (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                                ? _boundTradeState.ActiveVenue
                                : _boundTradeState.AboardDockedPortHint)
                            : string.Empty;
                        if (!IsAboardSailBlocked &&
                            !string.IsNullOrEmpty(curPort) &&
                            TryGetNextGuidedOfferDestination(curPort, out var sailDest))
                        {
                            sb.Append($"<color=#77DDFF>Sail:</color> +ship/plan {MushProtocol.EscapeUnityRichText(sailDest.PortId)} ({MushProtocol.EscapeUnityRichText(sailDest.PortLabel)})\n");
                            if (TryGetNextGuidedOfferPreflightSummary(curPort, out string pfSum, out _))
                            {
                                string pfCol = PreflightColorHex(pfSum);
                                sb.Append($"<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(pfSum)}</b></color>\n");
                            }
                            showCompPrefill = true;
                            if (_qPrefillLbl != null) _qPrefillLbl.text = $"SAIL {sailDest.PortId.ToUpperInvariant()}";
                        }
                        sb.Append("\n");
                    }
                    if (_qPrimaryBtn != null) _qPrimaryBtn.gameObject.SetActive(false);
                    if (_qPrefillBtn != null) _qPrefillBtn.gameObject.SetActive(showCompPrefill);
                    if (_qWayfinderBtn != null) _qWayfinderBtn.gameObject.SetActive(showCompWayfinder);
                    if (_qAbandonBtn != null) _qAbandonBtn.gameObject.SetActive(false);
                    if (_qNextBtn != null) _qNextBtn.gameObject.SetActive(false);
                    if (LatestPanel.Completed.Count == 0)
                    {
                        sb.Append("<color=#88AAC8>No completed quests recorded yet.</color>");
                    }
                    else
                    {
                        for (int i = 0; i < LatestPanel.Completed.Count; i++)
                        {
                            var c = LatestPanel.Completed[i];
                            int stepNo = GuidedStepNumber(c.Key);
                            string stepTag = stepNo > 0 ? $" <color=#66EEAA>{StepTag(stepNo)}</color>" : string.Empty;
                            sb.Append($"<color=#55EE99>[✓]</color> <b>{MushProtocol.EscapeUnityRichText(c.Title)}</b>{stepTag} <color=#77DDFF>({MushProtocol.EscapeUnityRichText(c.TurnInName)})</color>\n");
                            sb.Append($"<color=#99B8CC>  {MushProtocol.EscapeUnityRichText(c.Completion)}</color>\n");
                            if (!string.IsNullOrEmpty(c.RewardSummary))
                                sb.Append($"<color=#FFDF77>  REWARD: {MushProtocol.EscapeUnityRichText(c.RewardSummary)}</color>\n");
                        }
                    }
                }

                if (_bodyText != null) _bodyText.text = sb.ToString();
                return;
            }

            if (_tabHintText != null)
                _tabHintText.text = QuestsTitle;
            if (_bodyText != null)
                _bodyText.text = "<color=#88AAC8>The game has not sent your quests. Press <b>REFRESH</b> to ask again.</color>";
        }
    }
}
