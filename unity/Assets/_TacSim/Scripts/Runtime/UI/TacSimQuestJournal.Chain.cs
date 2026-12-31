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

            List<(string kind, string title, int step, string nextHint, string key)> milestones = null;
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
                        milestones ??= new List<(string, string, int, string, string)>(4);
                        milestones.Add(("completed", c.Title, GuidedStepNumber(c.Key), nextHintStr, c.Key));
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
                        milestones ??= new List<(string, string, int, string, string)>(4);
                        milestones.Add(("accepted", a.Title, activeStep, string.Empty, a.Key));
                    }
                    else if (becameRecover)
                    {
                        milestones ??= new List<(string, string, int, string, string)>(4);
                        milestones.Add(("recover_rig", a.Title, activeStep, string.Empty, a.Key));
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
                                milestones ??= new List<(string, string, int, string, string)>(4);
                                milestones.Add(("checkpoint", cp.Title, activeStep, string.Empty, a.Key));
                            }
                        }
                    }
                    if (becameReady)
                    {
                        milestones ??= new List<(string, string, int, string, string)>(4);
                        milestones.Add(("ready", ReadyWords(a), activeStep, string.Empty, a.Key));
                    }
                }
                foreach (var prev in _seenActiveMeta)
                {
                    if (!currentActiveKeys.Contains(prev.Key) && !currentCompletedKeys.Contains(prev.Key))
                    {
                        milestones ??= new List<(string, string, int, string, string)>(4);
                        int guidedStep = GuidedStepNumber(prev.Key);
                        string abandonedLabel;
                        if (guidedStep > 0 && guidedStep <= GuidedTourRoadmapMeta.Length)
                        {
                            var meta = GuidedTourRoadmapMeta[guidedStep - 1];
                            abandonedLabel = $"{prev.Value.title}. {AgainWords} {meta.giverLabel}, {meta.giverRoomName}.";
                        }
                        else if (prev.Value.allowRestart && !string.IsNullOrEmpty(prev.Value.giverName))
                        {
                            abandonedLabel = $"{prev.Value.title}. {AgainWords} {prev.Value.giverName}.";
                        }
                        else if (prev.Value.allowRestart)
                        {
                            abandonedLabel = $"{prev.Value.title}. You can take it again at any time.";
                        }
                        else
                        {
                            abandonedLabel = prev.Value.title;
                        }
                        milestones.Add(("abandoned", abandonedLabel, guidedStep, string.Empty, prev.Key));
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

            string goesOut = GoOnAfterPress();

            // A step that is met is recorded by itself, beside the person who takes the quest too: the player
            // walks on, and then it may not be met any more. To turn the quest in stays a press.
            if (goesOut == null)
            {
                var met = panel.Active.Find(quest => quest.CanCheckNow && !quest.CanFinishNow && !string.IsNullOrEmpty(quest.CheckCmd) && _autoCheckedCheckpointTokens.Add(TokenOf(quest)));
                if (met != null)
                {
                    goesOut = met.CheckCmd;
                    _recording = (met.Key, RecordedOf(met), Time.unscaledTime + TacSimQuestCheck.AnswerSeconds);
                }
                ShowWhatFollows();
            }
            RefreshQuestDialogUi();

            OnQuestsPanelUpdated?.Invoke();

            if (milestones != null)
            {
                for (int i = 0; i < milestones.Count; i++)
                {
                    LastMilestoneStep = milestones[i].step;
                    LastMilestoneQuest = milestones[i].key;
                    if (milestones[i].kind == "completed")
                        LastCompletedNextStepHint = milestones[i].nextHint;
                    OnQuestMilestoneReached?.Invoke(milestones[i].kind, milestones[i].title);
                }
            }

            if (goesOut != null) OnCommandRequested?.Invoke(goesOut);
        }

        private const string AgainWords = "You can take it again from";

        /// <summary>`Fit Out for the Surface · Rosalind Qureshi-Mbeki, Exchange Hall`: who takes it in, and where.</summary>
        private static string ReadyWords(MushActiveQuest quest)
        {
            string where = string.Join(", ", new[] { quest.TurnInName, quest.NextRoomName }.Where(name => !string.IsNullOrEmpty(name)));
            return string.IsNullOrEmpty(quest.TurnInName) ? quest.Title : $"{quest.Title} · {where}";
        }

        /// <summary>The quest that the last milestone is about.</summary>
        internal string LastMilestoneQuest { get; private set; } = string.Empty;

        /// <summary>
        /// The player reads it on the page that stands in the panel: the page is about this quest, or begins with its closing words. Then no
        /// line in the middle of the screen says the same.
        /// </summary>
        internal bool IsSaidOnPage(string questKey) =>
            IsQuestDialogOpen && !string.IsNullOrEmpty(questKey) && (DialogQuestKey == questKey || _saidClosing && _closing?.Quest.Key == questKey);

        // ---- After a press ------------------------------------------------------------------------------------

        /// <summary>One press has the steps recorded, one after another, and the quest handed in. So many commands go out for it at most.</summary>
        private const int MostChecks = 4;
        /// <summary>How many steps were recorded when the last check went out, or -1 when nobody counted.</summary>
        private int _checkedBefore = -1;
        /// <summary>The quest whose next step the client has recorded by itself, how many were recorded then, and until when an answer can come.</summary>
        private (string Key, int Recorded, float Until) _recording;

        private static string TokenOf(MushActiveQuest quest) => $"{quest.Key}|{RecordedOf(quest)}|{quest.CheckCmd}";

        private bool IsRecording(MushActiveQuest quest) => _recording.Key == quest.Key && _recording.Recorded == RecordedOf(quest) && Time.unscaledTime < _recording.Until;

        /// <summary>The server is asked to record a step of this quest, by a press or by the client itself.</summary>
        private bool IsChecking(MushActiveQuest quest) => _check.RunsAs(TacSimQuestCheck.What.Verify, quest.Key) || quest.CanCheckNow && IsRecording(quest);

        /// <summary>What the new frame says to the last press: that it is done, or which command follows.</summary>
        /// <returns>The command that goes out now, or null.</returns>
        private string GoOnAfterPress()
        {
            string key = _check.Key;
            bool isDone = _check.Is switch
            {
                TacSimQuestCheck.What.Accept => FindActiveByKey(key) != null,
                TacSimQuestCheck.What.Decline => FindAvailableByKey(key) == null,
                TacSimQuestCheck.What.Abandon => FindActiveByKey(key) == null,
                _ => false,
            };
            // The tracker has a quest that was accepted, and a page about one that was given up has nothing to say.
            if (isDone) CloseQuestDialog();
            else if (_check.Is == TacSimQuestCheck.What.Finish && FindActiveByKey(key) == null) EndPress();
            if (_pendingAutoFinishQuestKey.Length == 0) return null;

            var quest = FindActiveByKey(_pendingAutoFinishQuestKey);
            bool onPage = _check.RunsAs(TacSimQuestCheck.What.Verify, _pendingAutoFinishQuestKey);
            if (quest != null && !QuestNeedsRigRecovery(quest) && _pendingAutoFinishStepsRemaining > 0)
            {
                if (quest.CanFinishNow && !string.IsNullOrEmpty(quest.FinishCmd))
                {
                    ChainAfter(quest, _pendingChainNpcId.Length > 0 ? _pendingChainNpcId : quest.TurnInId);
                    if (onPage) _check.Begin(TacSimQuestCheck.What.Finish, quest.Key, $"quest:{quest.Key}:finish", quest.FinishCmd, Time.unscaledTime);
                    return quest.FinishCmd;
                }
                // The feed also comes for other reasons. As long as no step more is recorded it is no answer.
                bool isAnswer = _checkedBefore < 0 || RecordedOf(quest) > _checkedBefore;
                if (quest.CanCheckNow && !isAnswer) return null;
                if (quest.CanCheckNow && !string.IsNullOrEmpty(quest.CheckCmd))
                {
                    _pendingAutoFinishStepsRemaining--;
                    _checkedBefore = _checkedBefore < 0 ? -1 : RecordedOf(quest);
                    if (onPage) _check.Begin(TacSimQuestCheck.What.Verify, quest.Key, _check.Id, quest.CheckCmd, Time.unscaledTime);
                    return quest.CheckCmd;
                }
            }
            _pendingAutoFinishQuestKey = string.Empty;
            _pendingAutoFinishStepsRemaining = 0;
            _checkedBefore = -1;
            if (onPage) EndPress();
            return null;
        }

        /// <summary>
        /// A quest was handed in, from any window or by a typed command: the closing words, with the next quest of the same person when there
        /// is one. It opens by itself only while the player walks with no window open, or on the page where it was handed in.
        /// </summary>
        private void ShowWhatFollows()
        {
            string key = _pendingChainCompletedQuestKey, taker = _pendingChainNpcId;
            if (key.Length == 0 || FindActiveByKey(key) != null) return;
            var done = LatestPanel.Completed.Find(quest => quest.Key == key);
            if (done == null) return;
            _pendingChainNpcId = _pendingChainCompletedQuestKey = string.Empty;
            _closing = (done, taker);
            _saidClosing = false;
            if (!MayOpenByItself(key)) return;
            // What this person offers comes after these words, before another quest of theirs that is ready too: that one is behind the pill.
            string next = CollectNpcDialogKeys(taker).Find(one => FindActiveByKey(one) == null);
            if (next != null) ShowPage(taker, next);
            else ShowPage(taker, key, IsQuestDialogOpen && _fromJournal);
        }

        private bool MayOpenByItself(string finishedKey)
        {
            if (IsQuestDialogOpen) return DialogQuestKey == finishedKey;
            return !IsOpen && (Hud == null || Hud.OnFoot && !Hud.IsModalOpen && !Hud.IsCinematicHudActive);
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
            _checkedBefore = -1;
            _pendingChainNpcId = npcId ?? string.Empty;
            _pendingChainCompletedQuestKey = quest.Key ?? string.Empty;
        }
    }
}
