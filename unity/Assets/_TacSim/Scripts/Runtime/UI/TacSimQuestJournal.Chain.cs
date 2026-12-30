using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>What the frame of the quests changes, and what follows a turn-in by itself.</summary>
    public sealed partial class TacSimQuestJournal
    {
        private string _pendingAutoFinishQuestKey = string.Empty;
        private int _pendingAutoFinishStepsRemaining;
        private string _pendingChainNpcId = string.Empty;
        private string _pendingChainCompletedQuestKey = string.Empty;
        private readonly HashSet<string> _autoCheckedCheckpointTokens = new HashSet<string>(StringComparer.Ordinal);
        public string PendingAutoFinishQuestKey => _pendingAutoFinishQuestKey;

        public void ApplyQuestsPanel(MushQuestsPanel panel)
        {
            if (panel == null) return;
            LatestPanel = panel;
            _worksForQuest = panel.Active.Exists(q => TacSimQuestProgress.IsWorks(NextStepOf(q)));
            // A server that counts says itself what is on its way.
            _buysForQuest = panel.Active.Any(q => q.Checkpoints.Any(cp => !cp.Checked && !cp.LiveReady && cp.Progress == null &&
                TryExtractTradeNeedFromCheckpoint(q.Title, cp, out var need) && need.WantsBuy && !need.WantsSell));
            MarkRigOut(panel);
            _twice.Disarm();

            // Detect genuine server-side quest transitions after initial login hydration
            // so celebration callouts and chimes never spam on reconnect.
            var currentActiveKeys = new HashSet<string>(StringComparer.Ordinal);
            var currentCompletedKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < panel.Active.Count; i++)
            {
                if (!string.IsNullOrEmpty(panel.Active[i].Key))
                    currentActiveKeys.Add(panel.Active[i].Key);
            }
            for (int i = 0; i < panel.Completed.Count; i++)
            {
                if (!string.IsNullOrEmpty(panel.Completed[i].Key))
                    currentCompletedKeys.Add(panel.Completed[i].Key);
            }

            List<(string kind, string title, int step, string nextHint)> milestones = null;
            if (_hasHydratedPanel)
            {
                for (int i = 0; i < panel.Completed.Count; i++)
                {
                    var c = panel.Completed[i];
                    if (!string.IsNullOrEmpty(c.Key) && !_seenCompletedKeys.Contains(c.Key))
                    {
                        string nextHintStr = TryGetFollowingGuidedStepHint(c.Key, out string nextHint)
                            ? nextHint
                            : string.Empty;
                        LastCompletedNextStepHint = nextHintStr;
                        milestones ??= new List<(string, string, int, string)>(4);
                        milestones.Add(("completed", c.Title, GuidedStepNumber(c.Key), nextHintStr));
                    }
                }
                for (int i = 0; i < panel.Active.Count; i++)
                {
                    var a = panel.Active[i];
                    if (string.IsNullOrEmpty(a.Key)) continue;
                    bool wasActive = _seenActiveKeys.Contains(a.Key);
                    bool needsRec = TryGetQuestHoldReadinessSummary(a, out string mHold, out _) &&
                                    IsRecoverRigFirst(mHold);
                    bool isReady = (a.ReadyToFinish || a.CanFinishNow) && !needsRec;
                    bool becameReady = isReady && !_seenReadyKeys.Contains(a.Key);
                    bool becameRecover = needsRec && !_seenRecoverRigKeys.Contains(a.Key);
                    int activeStep = GuidedStepNumber(a.Key);
                    if (!wasActive)
                    {
                        milestones ??= new List<(string, string, int, string)>(4);
                        milestones.Add(("accepted", a.Title, activeStep, string.Empty));
                    }
                    else if (becameRecover)
                    {
                        milestones ??= new List<(string, string, int, string)>(4);
                        milestones.Add(("recover_rig", a.Title, activeStep, string.Empty));
                    }
                    else if (!becameReady && a.Checkpoints != null)
                    {
                        for (int cIdx = 0; cIdx < a.Checkpoints.Count; cIdx++)
                        {
                            var cp = a.Checkpoints[cIdx];
                            // Only announce OBJECTIVE COMPLETE once the checkpoint is actually recorded
                            // on the server (`Checked`), not for transient room-presence `LiveReady` toggles.
                            if (!cp.Checked) continue;
                            string cpId = string.IsNullOrEmpty(cp.Id) ? cp.Title : cp.Id;
                            string cpKey = $"{a.Key}:{cpId}";
                            if (!_seenCheckpointKeys.Contains(cpKey))
                            {
                                milestones ??= new List<(string, string, int, string)>(4);
                                milestones.Add(("checkpoint", cp.Title, activeStep, string.Empty));
                            }
                        }
                    }
                    if (becameReady)
                    {
                        milestones ??= new List<(string, string, int, string)>(4);
                        string readyLabel = !string.IsNullOrEmpty(a.TurnInName)
                            ? (!string.IsNullOrEmpty(a.NextRoomName)
                                ? $"{a.Title} -> {a.TurnInName} ({a.NextRoomName})"
                                : $"{a.Title} -> {a.TurnInName}")
                            : a.Title;
                        milestones.Add(("ready", readyLabel, activeStep, string.Empty));
                    }
                }
                foreach (var prev in _seenActiveMeta)
                {
                    if (!currentActiveKeys.Contains(prev.Key) && !currentCompletedKeys.Contains(prev.Key))
                    {
                        milestones ??= new List<(string, string, int, string)>(4);
                        int guidedStep = GuidedStepNumber(prev.Key);
                        string abandonedLabel;
                        if (guidedStep > 0 && guidedStep <= GuidedTourRoadmapMeta.Length)
                        {
                            var meta = GuidedTourRoadmapMeta[guidedStep - 1];
                            abandonedLabel = $"{prev.Value.title} (restartable — {meta.giverLabel} in {meta.giverRoomName})";
                        }
                        else if (prev.Value.allowRestart && !string.IsNullOrEmpty(prev.Value.giverName))
                        {
                            abandonedLabel = $"{prev.Value.title} (restartable — {prev.Value.giverName})";
                        }
                        else if (prev.Value.allowRestart)
                        {
                            abandonedLabel = $"{prev.Value.title} (restartable)";
                        }
                        else
                        {
                            abandonedLabel = prev.Value.title;
                        }
                        milestones.Add(("abandoned", abandonedLabel, guidedStep, string.Empty));
                    }
                }
            }

            _hasHydratedPanel = true;
            _seenActiveKeys.Clear();
            _seenActiveMeta.Clear();
            _seenRecoverRigKeys.Clear();
            _seenReadyKeys.Clear();
            _seenCheckpointKeys.Clear();
            for (int i = 0; i < panel.Active.Count; i++)
            {
                var a = panel.Active[i];
                if (string.IsNullOrEmpty(a.Key)) continue;
                _seenActiveKeys.Add(a.Key);
                _seenActiveMeta[a.Key] = (a.Title ?? string.Empty, a.AllowRestart, a.GiverName ?? string.Empty);
                bool needsRec = TryGetQuestHoldReadinessSummary(a, out string sHold, out _) &&
                                IsRecoverRigFirst(sHold);
                if (needsRec)
                    _seenRecoverRigKeys.Add(a.Key);
                else if (a.ReadyToFinish || a.CanFinishNow)
                    _seenReadyKeys.Add(a.Key);
                if (a.Checkpoints != null)
                {
                    for (int cIdx = 0; cIdx < a.Checkpoints.Count; cIdx++)
                    {
                        var cp = a.Checkpoints[cIdx];
                        if (!cp.Checked) continue;
                        string cpId = string.IsNullOrEmpty(cp.Id) ? cp.Title : cp.Id;
                        _seenCheckpointKeys.Add($"{a.Key}:{cpId}");
                    }
                }
            }
            for (int i = 0; i < panel.Completed.Count; i++)
            {
                if (!string.IsNullOrEmpty(panel.Completed[i].Key))
                    _seenCompletedKeys.Add(panel.Completed[i].Key);
            }

            // A quest that the player picked stays in the tracker until it is over. Without one it is the next step of the tour.
            _tourStepWaits = !panel.Active.Exists(quest => IsOfTour(quest.Category, quest.Key)) &&
                (panel.Available.Exists(offer => IsOfTour(offer.Category, offer.Key)) || TryGetUpcomingTourStep(out _));
            if (FindActiveByKey(TrackedQuestKey) == null || (_tourStepWaits && !_trackedByHand)) TrackByHand(string.Empty);
            if (TrackedQuestKey.Length == 0 && !_tourStepWaits) TrackedQuestKey = PickDefaultTrackedKey(panel.Active);

            SyncStructuredTrackerCard();
            RefreshJournalBody();
            if (IsQuestDialogOpen)
                RefreshQuestDialogUi();

            // Wave 162: 1-click "Verify & Turn In" auto-chain (+quest/check -> +quest/finish)
            string chainedAutoCmd = null;
            if (!string.IsNullOrEmpty(_pendingAutoFinishQuestKey))
            {
                var chainedActive = FindActiveByKey(_pendingAutoFinishQuestKey);
                if (chainedActive == null || QuestNeedsRigRecovery(chainedActive) || _pendingAutoFinishStepsRemaining <= 0)
                {
                    _pendingAutoFinishQuestKey = string.Empty;
                    _pendingAutoFinishStepsRemaining = 0;
                }
                else if (chainedActive.CanFinishNow && !string.IsNullOrEmpty(chainedActive.FinishCmd))
                {
                    _pendingAutoFinishStepsRemaining--;
                    _pendingAutoFinishQuestKey = string.Empty;
                    _pendingChainCompletedQuestKey = chainedActive.Key;
                    if (string.IsNullOrEmpty(_pendingChainNpcId))
                        _pendingChainNpcId = chainedActive.TurnInId ?? string.Empty;
                    chainedAutoCmd = chainedActive.FinishCmd;
                    if (IsQuestDialogOpen)
                        CloseQuestDialogInternal(preserveChainState: true);
                }
                else if (chainedActive.CanCheckNow && !string.IsNullOrEmpty(chainedActive.CheckCmd))
                {
                    _pendingAutoFinishStepsRemaining--;
                    chainedAutoCmd = chainedActive.CheckCmd;
                }
                else
                {
                    _pendingAutoFinishQuestKey = string.Empty;
                    _pendingAutoFinishStepsRemaining = 0;
                }
            }

            // A step that is met is recorded by itself, beside the person who takes the quest too: the player
            // walks on, and then it may not be met any more. To turn the quest in stays a press.
            if (string.IsNullOrEmpty(chainedAutoCmd))
            {
                for (int i = 0; i < panel.Active.Count; i++)
                {
                    var a = panel.Active[i];
                    if (a == null || !a.CanCheckNow || a.CanFinishNow || string.IsNullOrEmpty(a.CheckCmd))
                        continue;
                    int checkedCount = 0;
                    if (a.Checkpoints != null)
                    {
                        for (int cIdx = 0; cIdx < a.Checkpoints.Count; cIdx++)
                        {
                            if (a.Checkpoints[cIdx] != null && a.Checkpoints[cIdx].Checked)
                                checkedCount++;
                        }
                    }
                    string autoToken = $"{a.Key}|{checkedCount}|{a.CheckCmd}";
                    if (_autoCheckedCheckpointTokens.Add(autoToken))
                    {
                        chainedAutoCmd = a.CheckCmd;
                        break;
                    }
                }
            }

            // Wave 162: Same-NPC Next-Step handoff — if turning in a quest immediately unlocked a new
            // offer from the same NPC in this room, reopen the NPC Quest Dialog right onto that offer!
            if (string.IsNullOrEmpty(chainedAutoCmd) &&
                !string.IsNullOrEmpty(_pendingChainNpcId) &&
                !string.IsNullOrEmpty(_pendingChainCompletedQuestKey) &&
                currentCompletedKeys.Contains(_pendingChainCompletedQuestKey) &&
                !currentActiveKeys.Contains(_pendingChainCompletedQuestKey))
            {
                string chainNpc = _pendingChainNpcId;
                _pendingChainNpcId = string.Empty;
                _pendingChainCompletedQuestKey = string.Empty;
                if (!IsOpen)
                {
                    bool hasFollowupOffer = false;
                    for (int i = 0; i < panel.Available.Count; i++)
                    {
                        if (string.Equals(panel.Available[i].GiverId, chainNpc, StringComparison.Ordinal))
                        {
                            hasFollowupOffer = true;
                            break;
                        }
                    }
                    if (hasFollowupOffer)
                        OpenNpcQuestDialog(chainNpc);
                }
            }

            OnQuestsPanelUpdated?.Invoke();

            if (milestones != null)
            {
                for (int i = 0; i < milestones.Count; i++)
                {
                    LastMilestoneStep = milestones[i].step;
                    if (milestones[i].kind == "completed")
                        LastCompletedNextStepHint = milestones[i].nextHint;
                    OnQuestMilestoneReached?.Invoke(milestones[i].kind, milestones[i].title);
                }
            }

            if (!string.IsNullOrEmpty(chainedAutoCmd))
                OnCommandRequested?.Invoke(chainedAutoCmd);
        }

        /// <summary>
        /// A command goes out, from whichever window has the button. The quest that it accepts is one that the player picked, but it
        /// does not take the tracker from a step of the tour that is under way. When the command turns a quest in and the same person has another quest after it, that offer opens by itself.
        /// </summary>
        public void NoteSent(string command)
        {
            var offer = LatestPanel?.Available.Find(available => available.AcceptCmd.Length > 0 && available.AcceptCmd == command);
            var tracked = GetTrackedActiveQuest();
            bool onTour = tracked != null && IsOfTour(tracked.Category, tracked.Key);
            if (offer != null && (!onTour || IsOfTour(offer.Category, offer.Key))) TrackByHand(offer.Key);
            var quest = LatestPanel?.Active.Find(active => active.FinishCmd.Length > 0 && active.FinishCmd == command);
            if (quest != null && quest.Key != _pendingChainCompletedQuestKey) ChainAfter(quest, quest.TurnInId);
        }

        private void ChainAfter(MushActiveQuest quest, string npcId)
        {
            _pendingAutoFinishQuestKey = string.Empty;
            _pendingAutoFinishStepsRemaining = 0;
            _pendingChainNpcId = npcId ?? string.Empty;
            _pendingChainCompletedQuestKey = quest.Key ?? string.Empty;
        }
    }
}
