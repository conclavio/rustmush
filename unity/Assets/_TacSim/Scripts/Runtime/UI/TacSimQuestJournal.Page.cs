using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The page of one quest: how it opens and closes, and what a press on it does. <see cref="QuestPage"/> says what stands there.</summary>
    public sealed partial class TacSimQuestJournal
    {
        // The tools that read the client from outside know these three by name.
        private GameObject _questDialogRoot;
        private Text _dlgTitleText;
        private Text _dlgSubtitleText;

        private TacSimQuestSteps _stepRows;
        private TacSimQuestFold _about;
        private readonly TacSimQuestCheck _check = new TacSimQuestCheck();
        /// <summary>What the player opened or closed by hand, by the quest and the step.</summary>
        private readonly Dictionary<string, bool> _unfolded = new Dictionary<string, bool>(StringComparer.Ordinal);
        private bool _fromJournal;
        private string _pageTitle = string.Empty;
        /// <summary>The room of the frame that had the offer, or null while none was shown.</summary>
        private string _offeredIn;
        /// <summary>The room where the person of the page stood when it opened.</summary>
        private string _personRoom;
        /// <summary>The quest that was turned in last, and to whom. Its closing words stand on the next page of this person, until that closes.</summary>
        private (MushCompletedQuest Quest, string TakerId)? _closing;
        private bool _saidClosing;
        private float _drawPageAt;
        /// <summary>The room for which the page says how far each step is.</summary>
        private string _drawnIn = string.Empty;
        /// <summary>The way of the tracker with which the page was drawn. It becomes known only after the page has opened, and changes with each room.</summary>
        private string _drawnWay = string.Empty;
        private string TrackerWay => _card?.Main is { } main ? $"{main.Id} {main.Label}" : string.Empty;

        internal TacSimSidePanel QuestPanel { get; private set; }

        /// <summary>The shops that a person keeps, and what opens one of them.</summary>
        public Func<string, List<TacSimShop>> ShopsOfKeeper;
        public event Action<TacSimShop> OnOpenShopRequested;

        /// <summary>All that the page says, a line each, without markup.</summary>
        public string DialogBodySnapshot => QuestPanel?.Words ?? string.Empty;

        private void BuildNpcQuestDialogModal(Transform hudRoot)
        {
            var desk = new TacSimKitDesk(SendFromPage, () => _whyNot?.Invoke(), () => IsQuestDialogOpen);
            QuestPanel = new TacSimSidePanel(hudRoot, TacSimHudController.QuestPanelName, _font, Panels, desk, PageClosed);
            _questDialogRoot = QuestPanel.Root.gameObject;
            _dlgTitleText = QuestPanel.TitleText;
            _dlgSubtitleText = QuestPanel.LineText;
            // The page puts them into its column.
            _stepRows = new TacSimQuestSteps(QuestPanel.Root, _font, desk, Unfold, GoToStep);
            _about = new TacSimQuestFold(QuestPanel.Root, _font, () => Unfold("about"));
            _stepRows.Root.gameObject.SetActive(false);
            _about.Root.gameObject.SetActive(false);
        }

        // ---- It opens and closes ------------------------------------------------------------------------------

        /// <summary>
        /// Opens the page of this quest of the person, and not that of the one that <see cref="OpenNpcQuestDialog(string)"/> picks. The others
        /// are behind it. One that is gone by now does not count.
        /// </summary>
        internal bool OpenNpcQuestDialog(string npcId, string questKey)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(npcId) || FindActiveByKey(questKey) == null && FindAvailableByKey(questKey) == null) return OpenNpcQuestDialog(npcId);
            ShowPage(npcId, questKey);
            return true;
        }

        public bool OpenNpcQuestDialog(string npcId)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(npcId)) return false;
            string key = CollectNpcDialogKeys(npcId).FirstOrDefault() ??
                RoomMarkers.Where(mark => mark.NpcId == npcId && !string.IsNullOrEmpty(mark.QuestKey)).OrderBy(MarkerUrgencyRank).FirstOrDefault()?.QuestKey;
            if (string.IsNullOrEmpty(key)) return false;
            ShowPage(npcId, key);
            return true;
        }

        public bool OpenQuestDialogByKey(string questKey)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(questKey)) return false;
            ShowPage(string.Empty, questKey);
            return true;
        }

        /// <summary>Opens the page of a quest from the Journal, which that page leads back to.</summary>
        internal bool OpenQuestFromJournal(string key)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(key)) return false;
            ShowPage(string.Empty, key, fromJournal: true);
            return true;
        }

        private void ShowPage(string npcId, string questKey, bool fromJournal = false)
        {
            if (IsOpen) SetOpen(false);
            DialogNpcId = npcId;
            _fromJournal = fromJournal;
            _personRoom = _shownRoomId;
            TurnTo(questKey);
            QuestPanel?.Show(QuestPage);
        }

        /// <summary>Another quest stands on the page now. Nobody waits any more for what was pressed for the one before.</summary>
        private void TurnTo(string questKey)
        {
            if (questKey == DialogQuestKey) return;
            // The page before had the closing words, and they stand there once.
            if (_saidClosing) (_closing, _saidClosing) = (null, false);
            DropPress();
            DialogQuestKey = questKey;
            _pageTitle = string.Empty;
            _offeredIn = null;
        }

        private void BackToJournal() => SetOpen(true);

        public void CloseQuestDialog() => QuestPanel?.Close();

        /// <summary>For any reason, also since another window opened. What was pressed goes on at the server, and here nothing follows it by itself.</summary>
        private void PageClosed()
        {
            DropPress();
            _fromJournal = false;
            if (_saidClosing) _closing = null;
            _saidClosing = false;
        }

        /// <summary>Nothing goes on by itself any more after what the player pressed.</summary>
        private void DropPress()
        {
            EndPress();
            _pendingAutoFinishQuestKey = string.Empty;
            _pendingAutoFinishStepsRemaining = 0;
            _checkedBefore = -1;
            _pendingChainNpcId = string.Empty;
            _pendingChainCompletedQuestKey = string.Empty;
        }

        /// <summary>The press is answered, or nobody waits for it, so its button can be pressed again.</summary>
        private void EndPress()
        {
            string id = _check.Id;
            _check.Stop();
            if (id.Length > 0) QuestPanel?.Desk.WasRead(id);
        }

        public void CycleNpcDialogQuest()
        {
            var keys = CollectNpcDialogKeys(DialogNpcId);
            // From the page of a quest that is over it goes to the first one.
            if (!keys.Exists(key => key != DialogQuestKey)) return;
            TurnTo(keys[(keys.IndexOf(DialogQuestKey) + 1) % keys.Count]);
            RefreshQuestDialogUi();
        }

        private List<string> CollectNpcDialogKeys(string npcId)
        {
            if (LatestPanel == null || string.IsNullOrEmpty(npcId)) return new List<string>();
            var inHand = LatestPanel.Active.Where(quest => quest.TurnInId == npcId || quest.GiverId == npcId).ToList();
            var offers = LatestPanel.Available.Where(offer => offer.GiverId == npcId).ToList();
            // What can be handed in or recorded, then the offers with those of the tour in front, then the rest in hand.
            return inHand.Where(quest => quest.CanFinishNow || quest.ReadyToFinish || quest.CanCheckNow).Select(quest => quest.Key)
                .Concat(offers.Where(offer => IsOfTour(offer.Category, offer.Key)).Select(offer => offer.Key))
                .Concat(offers.Select(offer => offer.Key)).Concat(inHand.Select(quest => quest.Key)).Distinct().ToList();
        }

        /// <summary>The page is about a quest that can still be taken or is in hand, and not about one that is over.</summary>
        internal bool IsPageOfOpenQuest => IsQuestDialogOpen && (FindActiveByKey(DialogQuestKey) != null || FindAvailableByKey(DialogQuestKey) != null);

        /// <summary>Whether the person of the page is still in the room of the player.</summary>
        private bool IsPersonHere => !string.IsNullOrEmpty(DialogNpcId) && _personRoom == _shownRoomId;

        private void RefreshQuestDialogUi() => QuestPanel?.Redraw();

        // ---- Its rows -----------------------------------------------------------------------------------------

        private bool IsUnfolded(string id, bool byItself) => _unfolded.TryGetValue(id, out bool isOpen) ? isOpen : byItself;

        /// <param name="id">The step, or `about` for the introduction.</param>
        private void Unfold(string id)
        {
            var row = FindActiveByKey(DialogQuestKey) is { } quest ? RowsOf(quest).Find(one => one.Id == id)
                : FindAvailableByKey(DialogQuestKey) is { } offer ? RowsOf(offer).Find(one => one.Id == id) : null;
            string on = $"{DialogQuestKey}/{id}";
            _unfolded[on] = !(row?.IsOpen ?? IsUnfolded(on, false));
            RefreshQuestDialogUi();
        }

        private void GoToStep(string id)
        {
            // Rows have just moved, and another one can lie under the mouse.
            if (QuestPanel.Desk.IsHeld) return;
            var step = (FindActiveByKey(DialogQuestKey)?.Checkpoints ?? FindAvailableByKey(DialogQuestKey)?.Checkpoints)?.Find(one => one.Id == id);
            if (step != null) ShowRouteTo(DialogQuestKey, TacSimStepPlace.Of(step).Entry, isNext: false);
        }

        // ---- What is pressed ----------------------------------------------------------------------------------

        private static int RecordedOf(MushActiveQuest quest) => quest.Checkpoints.Count(step => step.Checked);

        /// <summary>A command of the page goes out. The page waits for its answer, and says how it ended.</summary>
        private void SendFromPage(string command)
        {
            var quest = FindActiveByKey(DialogQuestKey);
            var offer = quest == null ? FindAvailableByKey(DialogQuestKey) : null;
            string key = DialogQuestKey, id = $"quest:{key}:";
            float now = Time.unscaledTime;
            bool isOut = false;
            if (quest != null && command == quest.AbandonCmd)
            {
                // Nobody hands in later what is given up now.
                DropPress();
                _check.Begin(TacSimQuestCheck.What.Abandon, key, id + "end", command, now);
            }
            else if (quest != null && QuestNeedsRigRecovery(quest) && command == TacSimRecoverRig.Command) _check.Begin(TacSimQuestCheck.What.Recover, key, id + "recover", command, now);
            else if (quest != null && quest.CanFinishNow && command == quest.FinishCmd)
            {
                ChainAfter(quest, string.IsNullOrEmpty(DialogNpcId) ? quest.TurnInId : DialogNpcId);
                _check.Begin(TacSimQuestCheck.What.Finish, key, id + "finish", command, now);
            }
            else if (quest != null && command == quest.CheckCmd)
            {
                _pendingAutoFinishQuestKey = key;
                _pendingAutoFinishStepsRemaining = MostChecks;
                _checkedBefore = RecordedOf(quest);
                _pendingChainNpcId = (string.IsNullOrEmpty(DialogNpcId) ? quest.TurnInId : DialogNpcId) ?? string.Empty;
                _pendingChainCompletedQuestKey = string.Empty;
                // The client may have asked for the same a moment ago. A second answer to that would be a refusal.
                isOut = IsRecording(quest);
                _check.Begin(TacSimQuestCheck.What.Verify, key, id + "verify", command, now, isOut);
                _autoCheckedCheckpointTokens.Add(TokenOf(quest));
            }
            else if (offer != null && command == offer.AcceptCmd)
            {
                _check.Begin(TacSimQuestCheck.What.Accept, key, id + "accept", command, now);
            }
            else if (offer != null && command == offer.DeclineCmd) _check.Begin(TacSimQuestCheck.What.Decline, key, id + "end", command, now);
            else if (quest != null && !_check.Runs && RowsOf(quest).Find(row => row.Act?.Command == command)?.Act is { } act) _check.Begin(TacSimQuestCheck.What.Step, key, act.Id, command, now);
            if (!isOut) OnCommandRequested?.Invoke(command);
            RefreshQuestDialogUi();
        }

        /// <summary>A command has left the client while the page stands.</summary>
        private void SentFromPage(string command)
        {
            _check.NoteSent(command, Time.unscaledTime);
            // They wait for the answer to the request that follows the command.
            if (command == TacSimTreasury.BuyLicense)
            {
                _boundTradeState?.Charter.AskLicense();
                _licenseOut.Send(command, LicenseView, () => { });
            }
            else if (command == TacSimFieldAndRigsCommands.BuildTvLeaseCommand(null) && Hud != null)
            {
                Hud.RigOffers.Refresh();
                _leaseOut.Send(command, RigsView, () => { });
            }
        }

        private void HearOnPage(TacSimLogLine said)
        {
            if (!_check.NoteAnswer(said)) return;
            PressFailed();
            RefreshQuestDialogUi();
        }

        /// <summary>The press has ended without what was asked for. Its words stay, and its button is back.</summary>
        private void PressFailed()
        {
            _pendingAutoFinishQuestKey = string.Empty;
            _pendingAutoFinishStepsRemaining = 0;
            _checkedBefore = -1;
            _recording = default;
            // Only a refusal of this very purchase frees it. After any other end it may have gone through, and its section says so.
            if (_check.Ended == TacSimQuestCheck.End.Refused)
            {
                if (_check.Command == TacSimTreasury.BuyLicense) _licenseOut.Forget();
                else if (_check.Command == TacSimFieldAndRigsCommands.BuildTvLeaseCommand(null)) _leaseOut.Forget();
            }
            QuestPanel?.Desk.WasRead(_check.Id);
        }

        /// <summary>Another character plays: nothing of this one stays.</summary>
        private void ForgetQuestPage()
        {
            DropPress();
            QuestPanel?.Forget();
            _unfolded.Clear();
            (_closing, _saidClosing, _fromJournal, _offeredIn, _personRoom, _pageTitle) = (null, false, false, null, null, string.Empty);
            _recording = default;
            _licenseOut.Forget();
            _leaseOut.Forget();
        }

        private void LateUpdate() => FollowQuestPage();

        /// <summary>In each frame: an answer that does not come, a connection that is lost, and what counts down.</summary>
        internal void FollowQuestPage()
        {
            float now = Time.unscaledTime;
            bool draws = _pageCountsDown && now >= _drawPageAt || _drawnIn != _shownRoomEntry || IsQuestDialogOpen && _drawnWay != TrackerWay;
            if (_whyNot?.Invoke() != null)
            {
                // Commands are dropped, so no answer will come, and nothing may open later by itself.
                draws |= _check.Is != TacSimQuestCheck.What.None || _recording.Key != null;
                DropPress();
                _recording = default;
            }
            if (!IsQuestDialogOpen) return;
            if (_check.Tick(now))
            {
                draws = true;
                // The section that such an act changes says by itself what became of it.
                if (_check.Is == TacSimQuestCheck.What.Step && _check.Ended == TacSimQuestCheck.End.NoAnswer) EndPress();
                else PressFailed();
            }
            if (_recording.Key != null && now >= _recording.Until)
            {
                draws = true;
                _recording = default;
            }
            if (!draws) return;
            _drawPageAt = now + 1f;
            RefreshQuestDialogUi();
        }

        // ---- By name, for the windows that drive the page, and for the tests -------------------------------------

        private TacSimAct Primary
        {
            get
            {
                var quest = FindActiveByKey(DialogQuestKey);
                return PrimaryAct(quest, FindAvailableByKey(DialogQuestKey)) ?? (quest == null ? null : TrackAct(quest) is { Offered: true } track ? track : WayOn(quest));
            }
        }

        private TacSimAct Ends
        {
            get
            {
                var quest = FindActiveByKey(DialogQuestKey);
                var offer = quest == null ? FindAvailableByKey(DialogQuestKey) : null;
                return quest == null && offer == null ? null : EndAct(quest, offer);
            }
        }

        /// <summary>Presses it as the player does. False when it is off, or waits for the second press.</summary>
        private bool Press(TacSimAct act)
        {
            var desk = QuestPanel?.Desk;
            if (!IsQuestDialogOpen || act == null || !desk.CanGo(act) || desk.IsOut(act) || desk.IsHeld && !desk.IsArmed(act)) return false;
            bool goes = act.Names == null || desk.IsArmed(act);
            desk.Press(act);
            return goes;
        }

        public bool TriggerPrimaryDialogAction() => Press(Primary);
        public bool AbandonDialogQuest() => Press(Ends);

        public string DialogCycleLabelSnapshot => QuestPanel?.Page?.Head.Next ?? string.Empty;
        public string DialogPrimaryLabelSnapshot => IsQuestDialogOpen ? SaysOf(Primary) : string.Empty;
        public string DialogAbandonLabelSnapshot => IsQuestDialogOpen ? SaysOf(Ends) : string.Empty;
        public bool IsDialogAbandonVisible => IsQuestDialogOpen && Ends != null;

        /// <summary>The label of its button as it stands there now.</summary>
        private string SaysOf(TacSimAct act) => act == null ? string.Empty : QuestPanel.Desk.IsOut(act) ? act.OutWords : QuestPanel.Desk.IsArmed(act) ? act.Asks : act.Label;

        public void TriggerDialogWayfinder()
        {
            var quest = FindActiveByKey(DialogQuestKey);
            string to = quest != null ? NextPlaceOf(quest) : FindAvailableByKey(DialogQuestKey)?.Checkpoints.FirstOrDefault()?.RoomEntry;
            if (!string.IsNullOrEmpty(to)) ShowRouteTo(DialogQuestKey, to, isNext: quest != null);
        }
    }
}
