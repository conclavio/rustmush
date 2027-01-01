using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The card of the quest at the right of the HUD (boards Main, Frame-place and Offer-tracker): what it says now, and what its one
    /// button does. <see cref="TacSimTrackerPanel"/> draws it. It never accepts a quest and never hands one in: it opens the page of the
    /// quest, where the terms and the closing words are.
    /// </summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>How far down it begins: under the figures of the ship while the player walks, and under the minimap where that has the corner.</summary>
        private const float TrackerTopOnFoot = 124f, TrackerTopUnderMap = 354f;
        /// <summary>The most height under the minimap: down to the bar with the rocks and the lock, which stands over that of the helm.</summary>
        internal const float TrackerMostUnderMap = 310f;
        /// <summary>Of a quest with more steps than this the card shows only the open ones.</summary>
        private const int MostStepsWithDone = 4;
        private const string OpenSailing = "ui:open_sailing", CoopStep = "coop_enrolment";
        private const string TourPutAwayPref = "TacSim_TourCardPutAway_";

        private TacSimTrackerPanel _tracker;
        private TacSimKitDesk _trackerDesk;
        /// <summary>The kicker of the card, by the name that the tools know.</summary>
        private Text _trackerHeaderText;

        /// <summary>What there is to show now, also while it is put away. Null when there is nothing.</summary>
        private TacSimTrackerCard _card;
        /// <summary>The subject that the player has put away. It holds until the card has another one.</summary>
        private string _putAway = string.Empty;
        private bool _isPutAway;
        /// <summary>The player made the card small or large by hand. Else it goes by the density of the HUD.</summary>
        private bool? _isSmallByHand;
        private bool _isCompact;

        /// <summary>The id and the name of the character that plays, or null: another world can have the same ids. The HUD sets it.</summary>
        internal Func<string> PlayerId;

        private void BuildPinnedTrackerCard(Transform hudRoot)
        {
            _trackerDesk = new TacSimKitDesk(command => OnCommandRequested?.Invoke(command), () => _whyNot?.Invoke(), () => IsTrackerVisible);
            _tracker = new TacSimTrackerPanel(hudRoot, _font, _trackerDesk, () => CycleTrackedQuest(), ToggleTrackerCollapsed);
            _trackerHeaderText = _tracker.KickerText;
        }

        // ---- What the rest of the client asks and tells -------------------------------------------------------

        public bool IsTrackerVisible => _tracker != null && _tracker.IsShown;
        /// <summary>Only the head and the title stand there.</summary>
        public bool IsTrackerCollapsed => _isSmallByHand ?? _isCompact;
        /// <summary>Whether the card leads somewhere: by its button, or by the name of a room.</summary>
        public bool IsTrackerWayfinderVisible => ShownCard is { } card && (card.Walk.Length > 0 || card.Main?.Label == ShowRoute);
        public bool IsTrackerCycleVisible => ShownCard != null && HasOtherToTrack;

        internal TacSimTrackerPanel Tracker => _tracker;
        /// <summary>The card, or null while there is none or it is put away.</summary>
        internal TacSimTrackerCard ShownCard => _isPutAway ? null : _card;

        /// <summary>All that the card says, without its buttons, and the label of its main one.</summary>
        public string TrackerDetailSnapshot => ShownCard?.Plain ?? string.Empty;
        public string TrackerActionLabelSnapshot => ShownCard?.Main?.Label ?? string.Empty;

        public void TrackQuest(string questKey)
        {
            TrackByHand(questKey);
            _putAway = string.Empty;
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
        }

        public string CycleTrackedQuest()
        {
            var stops = LatestPanel == null ? new List<string>() : LatestPanel.Active.Select(quest => quest.Key).ToList();
            if (_tourStepWaits) stops.Add(string.Empty);
            if (stops.Count == 0)
            {
                TrackByHand(string.Empty);
                return string.Empty;
            }
            TrackByHand(stops[(Math.Max(0, stops.IndexOf(TrackedQuestKey)) + 1) % stops.Count]);
            _putAway = string.Empty;
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
            return TrackedQuestKey;
        }

        /// <summary>
        /// Unpin and Not now: the card goes, and stays away while it would be about the same thing. The quest is still the one that the
        /// trail and the amber buttons go by. The card of the finished tour does not come back for this character.
        /// </summary>
        public void PutTrackerAway()
        {
            if (_card == null) return;
            _putAway = _card.Subject;
            if (_card.IsFinished && TourPutAwayKey is { } key)
            {
                PlayerPrefs.SetInt(key, 1);
                PlayerPrefs.Save();
            }
            SyncStructuredTrackerCard();
            OnQuestsPanelUpdated?.Invoke();
        }

        private string TourPutAwayKey => PlayerId?.Invoke() is { Length: > 0 } id ? TourPutAwayPref + id : null;

        public void ToggleTrackerCollapsed()
        {
            _isSmallByHand = !IsTrackerCollapsed;
            _tracker?.SetSmall(IsTrackerCollapsed);
        }

        /// <summary>In each frame.</summary>
        /// <param name="rightCornerBusy">Another card has the place, or the HUD is hidden.</param>
        /// <param name="compact">The player wants a HUD with less in it, so the card is small.</param>
        public void SyncTrackerVisibility(TacSimActiveStage stage, bool rightCornerBusy, bool compact = false)
        {
            if (_tracker == null) return;
            bool walks = stage == TacSimActiveStage.StationWalk || stage == TacSimActiveStage.ShipInteriorWalk;
            if (compact != _isCompact)
            {
                _isCompact = compact;
                _isSmallByHand = null;
            }
            _tracker.SetSmall(IsTrackerCollapsed);
            // At the quiet helm the corner is free as on foot.
            bool isFree = walks || _isAtHelm;
            _tracker.StandAt(isFree ? TrackerTopOnFoot : TrackerTopUnderMap, isFree ? (float?)null : TrackerMostUnderMap);
            _tracker.SetShown(HasPinnedObjective && !rightCornerBusy && !_isOnGround && stage != TacSimActiveStage.SimulatorArena);
        }

        private bool _isOnGround;

        /// <summary>On the ground one line of the right column stands for the card, which stays away meanwhile. <see cref="ShownCard"/> is what that line says.</summary>
        internal void StandOnGround(bool on) => _isOnGround = on;

        /// <summary>The card reads another thing now, or its button does another one.</summary>
        internal event Action OnCardChanged;
        private string _cardTold = string.Empty;

        private void TellCard()
        {
            string now = ShownCard?.Signature ?? string.Empty;
            if (now == _cardTold) return;
            _cardTold = now;
            OnCardChanged?.Invoke();
        }

        /// <summary>
        /// The card in one line for the ground: the name of the quest, what comes next, and how much of that is done. Null while no card would stand there.
        /// The count is that of the next step, and not there when something else has to come first.
        /// </summary>
        internal (string Title, string Next, string Count)? GroundLine
        {
            get
            {
                if (ShownCard is not { } card) return null;
                string next = card.Next.Length > 0 ? card.Next : card.Words, count = card.Steps.FirstOrDefault(step => step.State == TacSimStepState.Next)?.Count ?? string.Empty;
                return (card.Title, next, next.Contains(count) ? string.Empty : count);
            }
        }

        /// <summary>The page of what the line on the ground is about: the quest, the offer, or the Journal.</summary>
        internal void OpenFromGround()
        {
            if (GetTrackedActiveQuest() is { } quest) OpensQuest(quest).Local();
            else if (ShownCard is { State: TacSimTrackerState.Offer, Main: { Local: { } read } }) read();
            else SetOpen(true);
        }

        /// <summary>`Turn in` or `Verify` of the card, or null: the rig has neither, and it is for this moment as the card says it.</summary>
        internal TacSimAct RecordsOnGround =>
            ShownCard?.Main is { } main && GetTrackedActiveQuest() is { } quest && (main.Kind == TacSimKitKind.Ready || main.Id == VerifyId(quest)) ? main : null;

        private bool _isAtHelm;
        private TacSimHelmBoard _helmBoard;
        private Func<string, bool> _helmHasFlight, _helmHasTrip;

        /// <summary>
        /// The quiet helm stands with this board, or none of it. Its panel has the next act of the quest then, so the card keeps to the steps, and its
        /// button opens the quest. It gives up a flight only where <paramref name="hasFlight"/> says that the panel leads there, and what the ship lacks
        /// for it only where <paramref name="hasTrip"/> says that the panel has the figures of that very trip.
        /// </summary>
        internal void StandAtHelm(TacSimHelmBoard board, Func<string, bool> hasFlight, Func<string, bool> hasTrip)
        {
            if (_helmBoard == board && _helmHasFlight != null) return;
            _helmBoard = board;
            (_helmHasFlight, _helmHasTrip) = (hasFlight, hasTrip);
            _isAtHelm = board != TacSimHelmBoard.None && board != TacSimHelmBoard.Old;
            SyncStructuredTrackerCard();
        }

        /// <summary>The trip of the panel is another one.</summary>
        internal void RedrawAtHelm() => SyncStructuredTrackerCard();

        /// <summary>What the button does at the quiet helm. Only handing in and verifying stay: the panel has neither.</summary>
        private TacSimAct AtHelm(TacSimAct main, TacSimAct opens, bool isVerify) =>
            !_isAtHelm || main == null || main.Kind == TacSimKitKind.Ready || isVerify || FlightOf(main) is { } port && !_helmHasFlight(port) ? main : opens;

        /// <summary>Another character plays.</summary>
        private void ForgetTracker()
        {
            _putAway = string.Empty;
            _isPutAway = false;
            (_card, _flight) = (null, null);
            TrackedQuestKey = PinnedCategory = PinnedTitle = PinnedDetail = string.Empty;
            _trackerDesk?.Forget();
            _tracker?.SetShown(false);
            TellCard();
        }

        // ---- The way ------------------------------------------------------------------------------------------

        private string _trackerRouteRoomName = string.Empty;
        private string _trackerRouteCommand = string.Empty;
        private int _trackerRouteHops;

        public string TrackerRouteRoomName => _trackerRouteRoomName;
        public string TrackerRouteCommand => _trackerRouteCommand;
        public int TrackerRouteHops => _trackerRouteHops;

        public void SetTrackerRouteBreadcrumb(string nextRoomName, string command, int hops)
        {
            string normName = hops > 0 && !string.IsNullOrWhiteSpace(nextRoomName) && !string.IsNullOrWhiteSpace(command)
                ? nextRoomName.Trim()
                : string.Empty;
            string normCmd = !string.IsNullOrEmpty(normName) ? command.Trim() : string.Empty;
            int normHops = !string.IsNullOrEmpty(normName) ? hops : 0;
            if (string.Equals(_trackerRouteRoomName, normName, StringComparison.Ordinal) &&
                string.Equals(_trackerRouteCommand, normCmd, StringComparison.Ordinal) &&
                _trackerRouteHops == normHops)
                return;

            _trackerRouteRoomName = normName;
            _trackerRouteCommand = normCmd;
            _trackerRouteHops = normHops;
            SyncStructuredTrackerCard();
        }

        /// <summary>
        /// The player can read where the tracked quest goes on, on the card or on the page of the quest. Then no line over the floor says it
        /// again when they come into that room.
        /// </summary>
        internal bool SaysWhereItGoesOn => IsTrackerVisible && !IsTrackerCollapsed && _tracker.CanBeSeen || IsQuestDialogOpen && DialogQuestKey.Length > 0 && DialogQuestKey == GetTrackedActiveQuest()?.Key;

        /// <summary>How far a room is, in words: "1 room" or "3 rooms".</summary>
        internal static string RoomsAway(int hops) => hops == 1 ? "1 room" : $"{hops} rooms";

        private static bool IsRecoverRigFirst(string holdSummary)
            => !string.IsNullOrEmpty(holdSummary) &&
               holdSummary.IndexOf("[RECOVER RIG FIRST]", StringComparison.OrdinalIgnoreCase) >= 0;

        // ---- Other quests -------------------------------------------------------------------------------------

        /// <summary>
        /// The quests besides the tracked one that wait for a person in another room, the steps of the tour first. A quest that is
        /// done is never out of sight.
        /// </summary>
        private List<MushActiveQuest> ReadyElsewhere()
        {
            var tracked = GetTrackedActiveQuest();
            return LatestPanel.Active.Where(quest => quest != tracked && !quest.CanFinishNow && !QuestNeedsRigRecovery(quest) &&
                    (quest.ReadyToFinish || (quest.Checkpoints.Count > 0 && NextStepOf(quest) == null)))
                .OrderBy(quest => IsOfTour(quest.Category, quest.Key) ? 0 : 1).ToList();
        }

        /// <summary>The offer in this room that the tracker shows without a quest to track. The next step of the tour comes before any other.</summary>
        private MushAvailableQuest GetOfferToTrack()
        {
            var offer = GetPrioritizedAvailableOffer(LatestPanel);
            return offer != null && !IsOfTour(offer.Category, offer.Key) && TryGetNextGuidedOffer(out _) ? null : offer;
        }

        /// <summary>
        /// The row at the foot: a quest that can be handed in to somebody here, else one that is done and waits elsewhere, else what is
        /// offered here. What the card itself is about is not in it.
        /// </summary>
        private TacSimTrackerNote NoteNow(MushActiveQuest tracked, MushAvailableQuest shown)
        {
            string More(int count) => count > 1 ? $" · {count - 1} more" : string.Empty;
            TacSimTrackerNote Ready(List<MushActiveQuest> quests, Action open) => new TacSimTrackerNote
            {
                Mark = TacSimMark.TurnIn, IsReady = true, Head = "Ready to hand in", Line = Join(quests[0].Title, quests[0].TurnInName) + More(quests.Count),
                Open = new TacSimAct { Id = $"q:{quests[0].Key}:note", Label = "Ready to hand in", Local = open },
            };
            var here = LatestPanel.Active.FindAll(quest => quest != tracked && quest.CanFinishNow && !QuestNeedsRigRecovery(quest));
            if (here.Count > 0) return Ready(here, () => OpenPage(here[0].TurnInId, here[0].Key));
            var ready = ReadyElsewhere();
            if (ready.Count > 0) return Ready(ready, () => GoHandIn(ready[0]));
            var offers = LatestPanel.Available.FindAll(offer => offer != shown);
            if (offers.Count == 0) return null;
            string more = shown != null ? " more" : string.Empty;
            return new TacSimTrackerNote
            {
                Mark = TacSimMark.Offer, Head = offers.Count == 1 ? $"1{more} offer here" : $"{offers.Count}{more} offers here",
                Line = Join(offers[0].Title, offers[0].GiverName) + More(offers.Count),
                Open = new TacSimAct { Id = $"offer:{offers[0].Key}:note", Label = "Offer here", Local = () => OpenPage(offers[0].GiverId, offers[0].Key) },
            };
        }

        /// <summary>The player takes up the quest that waits to be handed in, and the way leads to who takes it.</summary>
        private void GoHandIn(MushActiveQuest quest)
        {
            TrackQuest(quest.Key);
            // To another port no trail leads. The card has the button for that.
            if (WayTo(quest.NextRoomEntry).OtherPort.Length == 0) TriggerTrackerWayfinder();
        }

        /// <summary>The page of a quest, with the others of the person behind it.</summary>
        private void OpenPage(string npcId, string key)
        {
            if (!OpenNpcQuestDialog(npcId, key)) OpenQuestDialogByKey(key);
        }

        // ---- The card -----------------------------------------------------------------------------------------

        private void SyncStructuredTrackerCard()
        {
            _countsDown = false;
            if (LatestPanel == null) return;
            _card = CardNow();
            _isPutAway = _card == null || _card.Subject == _putAway || _card.IsFinished && TourPutAwayKey is { } key && PlayerPrefs.GetInt(key, 0) == 1;
            if (!_isPutAway) _putAway = string.Empty;
            var card = ShownCard;
            PinnedCategory = card?.Kicker ?? string.Empty;
            PinnedTitle = card?.Title ?? string.Empty;
            PinnedDetail = card?.Next ?? string.Empty;
            if (card == null) _tracker?.SetShown(false);
            else _tracker?.Show(card, HasOtherToTrack);
            TellCard();
        }

        private TacSimTrackerCard CardNow()
        {
            TacSimTrackerCard card;
            _flight = null;
            var active = GetTrackedActiveQuest();
            var offer = active == null ? GetOfferToTrack() : null;
            if (active != null) card = CardOf(active);
            else if (offer != null) card = CardOf(offer);
            else if (TryGetNextGuidedOffer(out var next)) card = CardOf(next);
            else if (TryGetGuidedTourProgress(out _, out _, out _, out bool allDone) && allDone) card = FinishedCard();
            else return null;
            // A card without a title would not be there at all.
            if (string.IsNullOrEmpty(card.Title)) card.Title = "A quest";
            card.Note = NoteNow(active, offer);
            return card;
        }

        /// <summary>The first row, with the ticks of the tour. A quest that is not one of its steps has nothing of it, so that it is not taken for one.</summary>
        private void PutTour(TacSimTrackerCard card, string key, string category)
        {
            var steps = new List<GuidedTourRoadmapStep>(TourSteps);
            bool ofTour = IsOfTour(category, key);
            if (ofTour && TryGetGuidedTourRoadmap(steps))
            {
                // Not by a count: who came later than a step has done it, and the steps that are done need not be the first ones.
                int now = steps.FindIndex(step => step.Status == GuidedTourStepStatus.Active);
                if (now < 0) now = steps.FindIndex(step => step.Status == GuidedTourStepStatus.Available);
                if (now < 0) now = steps.FindIndex(step => step.Status == GuidedTourStepStatus.Upcoming);
                card.Head = "Guided tour";
                card.Figure = $"{steps.Count(step => step.Status == GuidedTourStepStatus.Completed)} of {steps.Count}";
                card.Ticks = steps.Select((step, at) => step.Status == GuidedTourStepStatus.Completed ? TacSimTourTick.Done : at == now ? TacSimTourTick.Now : TacSimTourTick.Open).ToList();
            }
            else card.Head = ofTour ? "Guided tour" : "Quest";
        }

        /// <summary>`step 5` for one of the tour, and `optional` for any other.</summary>
        private static string StepWords(string key, string category) =>
            GuidedStepNumber(key) is var step && step > 0 ? $"step {step}" : IsOfTour(category, key) ? null : "optional";

        private TacSimTrackerCard CardOf(MushActiveQuest quest)
        {
            bool rigFirst = QuestNeedsRigRecovery(quest), turnsIn = IsReadyToTurnIn(quest);
            var card = new TacSimTrackerCard
            {
                State = rigFirst ? TacSimTrackerState.RecoverRig : turnsIn ? TacSimTrackerState.TurnIn : TacSimTrackerState.InHand,
                Subject = $"q:{quest.Key}", Title = quest.Title, SaysNext = true,
                Kicker = Join(rigFirst ? "Recover rig first" : turnsIn ? "Ready to turn in" : "In hand", StepWords(quest.Key, quest.Category)),
            };
            PutTour(card, quest.Key, quest.Category);
            if (card.Ticks.Count == 0 && quest.Checkpoints.Count > 1) card.Figure = $"{quest.Checkpoints.Count(step => step.Checked)} of {quest.Checkpoints.Count} recorded";

            var step = NextStepOf(quest);
            bool onPad = TryGetPadAct(quest, out var pad);
            string inTheWay = OpenStepIsBlockedBy(quest), works = WorksWords(step);
            card.Next = rigFirst ? "Bring the rig back into its bay"
                : inTheWay.Length > 0 ? inTheWay
                : works.Length > 0 ? works
                : IsSaleSettling(quest) ? TacSimQuestProgress.Count(OpenSteps(quest).First(TacSimQuestProgress.IsSaleSettling))
                // The page of the quest records what is left and hands it in with one press.
                : turnsIn && quest.TurnInHere && !quest.CanFinishNow && !string.IsNullOrEmpty(quest.TurnInName) ? $"Turn in to {quest.TurnInName}"
                : quest.NextStep ?? string.Empty;
            _countsDown = onPad && pad.Step == TacSimPadStep.Wait || step?.Progress?.Stage == "working";

            var steps = StepsOf(quest);
            if (steps.Count > MostStepsWithDone) steps.RemoveAll(one => one.State == TacSimStepState.Recorded);
            // The only step of a quest is what comes next, so it would stand there twice.
            if (steps.Count == 1 && steps[0].Count.Length == 0 && steps[0].State != TacSimStepState.Recorded && steps[0].Title == card.Next) steps.Clear();
            card.Steps = steps.Select(one => new TacSimTrackerStep { Number = one.Number, Title = one.Title, Count = one.Count, State = one.State }).ToList();

            var readiness = turnsIn ? null : ReadinessOf(quest);
            if (_isAtHelm && readiness != null && TryGetFlight(quest, out _, out var trip) && trip.Words == readiness?.Words && TryGetDestinationPortForQuest(quest, out var bound) && _helmHasTrip(bound.PortId))
                readiness = TryGetHold(quest, out _, out var goods) ? goods : (TacSimQuestReadiness?)null;
            card.Ship = onPad && pad.Line.Length > 0 ? pad.Line : readiness?.Words ?? string.Empty;
            card.IsShipShort = card.Ship == readiness?.Words && readiness is { IsShort: true };

            string entry = NextPlaceOf(quest);
            bool anywhere = step?.Objective?.Kind == LicenseStep && !turnsIn;
            if (rigFirst || onPad && !turnsIn || IsOffTheMap(quest, entry)) entry = string.Empty;
            PutWay(card, entry, RoomNameOf(quest, entry));
            if (anywhere) (card.Place, card.PlaceNote, card.Room, card.Far, card.Walk, card.IsElsewhere) = ("Anywhere", string.Empty, string.Empty, string.Empty, string.Empty, false);

            var main = MainOf(quest, card, rigFirst, onPad, pad, entry);
            _flight = FlightOf(main);
            card.Main = AtHelm(main, OpensQuest(quest), isVerify: main.Id == VerifyId(quest));
            card.Aside = Aside("Unpin");
            return card;
        }

        private TacSimTrackerCard CardOf(MushAvailableQuest offer)
        {
            var card = new TacSimTrackerCard
            {
                State = TacSimTrackerState.Offer, Subject = $"offer:{offer.Key}", Title = offer.Title,
                Kicker = Join("Quest offered", StepWords(offer.Key, offer.Category)),
                // The words of the server are longer than the card, and they are never cut. They stand in the offer.
                Words = $"{(string.IsNullOrEmpty(offer.GiverName) ? "Somebody here" : offer.GiverName)} offers a quest. It is optional.",
                Next = string.IsNullOrEmpty(offer.GiverName) ? string.Empty : $"{offer.GiverName} · here",
                Main = new TacSimAct { Id = $"offer:{offer.Key}:read", Label = "Read the offer", Kind = TacSimKitKind.Quest, Local = () => OpenPage(offer.GiverId, offer.Key) },
                Aside = Aside("Not now"),
            };
            PutTour(card, offer.Key, offer.Category);
            return card;
        }

        private TacSimTrackerCard CardOf(GuidedTourRoadmapStep next)
        {
            var card = new TacSimTrackerCard
            {
                State = TacSimTrackerState.NextStep, Subject = $"next:{next.Step}", Title = TourTitleOf(next.Step), Kicker = $"Next step · {next.Step} of {TourSteps}",
                Next = $"Speak to {next.GiverLabel}", Aside = Aside("Unpin"),
            };
            PutTour(card, next.Key, "guided");
            // The way leads to that first, and the flight is what it is for.
            if (TryGetOriginPortRestockNeed(null, out var restock) && !string.IsNullOrEmpty(restock.CommoditySlug))
                (card.Ship, card.IsShipShort) = ($"Buy {GoodWords(restock.CommoditySlug)} for the flight first", true);
            PutWay(card, next.GiverRoomEntry, next.GiverRoomName);
            QuestDestinationHint there = default;
            bool sails = CanSail && PortIdHere.Length > 0 && TryGetNextGuidedOfferDestination(PortIdHere, out there);
            var main = sails && (!card.IsShipShort || !HasRoute) ? SailTo(there)
                // On her way there is no plan to make, and from the room itself no way leads there.
                : RouteAct() ?? (LeadsTo(next.GiverRoomEntry) ? RouteTo(next.GiverRoomEntry) : OpensJournal());
            _flight = FlightOf(main);
            card.Main = AtHelm(main, OpensJournal(), isVerify: false);
            return card;
        }

        private TacSimTrackerCard FinishedCard()
        {
            var card = new TacSimTrackerCard
            {
                State = TacSimTrackerState.Finished, Subject = "done", Kicker = "Corridor Captain", Title = "Guided Tour Complete",
                Words = "The whole corridor is yours to chart. The jobs board has hauls and escorts.",
                Main = JobsBoard("done:jobs"), Aside = Aside("Unpin"),
            };
            PutTour(card, GuidedTourKeys[0], "guided");
            return card;
        }

        // ---- Where it goes on ---------------------------------------------------------------------------------

        /// <summary>
        /// A step of a landing site, whose place no feed tells: the server names the room where it is recorded, and there is nothing to do
        /// there before it is met.
        /// </summary>
        private bool IsOffTheMap(MushActiveQuest quest, string entry) =>
            NextStepOf(quest) is { } step && !quest.ReadyToFinish && !quest.CanFinishNow && TacSimStepPlace.Of(step).Is == TacSimStepPlace.Kind.None && entry == quest.NextRoomEntry;

        /// <summary>The name of a room that a quest names, or nothing.</summary>
        private static string RoomNameOf(MushActiveQuest quest, string entry) => string.IsNullOrEmpty(entry) ? string.Empty
            : entry == quest.NextRoomEntry ? quest.NextRoomName ?? string.Empty
            : quest.Checkpoints.Find(step => step.RoomEntry == entry)?.RoomName ?? Array.Find(Exchanges, one => one.Entry == entry).Name ?? string.Empty;

        private bool HasRoute => _trackerRouteRoomName.Length > 0 && _trackerRouteHops > 0 && !IsTrackerRouteSuppressed(_trackerRouteCommand);

        /// <summary>What a way of the server's own is called, such as through the lock of the ship. Null for a walk.</summary>
        private static string PassageLabel(string command)
        {
            bool Is(string other) => string.Equals(command, other, StringComparison.OrdinalIgnoreCase);
            return Is("+ship/board") ? "Board ship" : Is("+ship/leave") ? "Step ashore" : Is("+tv/bay in") || Is("+tv/bay") ? "Vehicle bay" : null;
        }

        /// <summary>
        /// The room, how far it is, and the walk there. Where the way leads to another room first, such as the gallery of the berths, both
        /// stand there.
        /// </summary>
        private void PutWay(TacSimTrackerCard card, string entry, string name)
        {
            bool walks = HasRoute && PassageLabel(_trackerRouteCommand) == null;
            if (walks) (card.Room, card.Far, card.Walk) = (_trackerRouteRoomName, RoomsAway(_trackerRouteHops), _trackerRouteCommand);
            if (string.IsNullOrEmpty(name)) return;
            var way = WayTo(entry);
            if (walks && (_trackerRouteCommand.EndsWith($" {entry}", StringComparison.Ordinal) || _trackerRouteRoomName == name)) return;
            card.Place = name;
            card.IsElsewhere = way.OtherPort.Length > 0;
            card.PlaceNote = way.IsHere ? "you are here" : card.IsElsewhere ? way.IsAnotherPort ? $"{way.OtherPort} · another port" : way.OtherPort : way.Rooms is { } rooms ? RoomsAway(rooms) : string.Empty;
        }

        private string PortIdHere => _boundTradeState == null ? string.Empty
            : (!string.IsNullOrEmpty(_boundTradeState.ActiveVenue) ? _boundTradeState.ActiveVenue : _boundTradeState.AboardDockedPortHint) ?? string.Empty;

        /// <summary>A plan can be made at a berth. On her way she has one, and on a pad the rig comes first.</summary>
        private bool CanSail => _boundTradeState != null && !IsAboardSailBlocked && !IsAboardUnderWay && !_boundTradeState.IsOnPad;

        // ---- The button ---------------------------------------------------------------------------------------

        private const string ShowRoute = "Show route";

        private TacSimAct Aside(string label) => new TacSimAct { Id = "tracker:away", Label = label, Local = PutTrackerAway };

        private TacSimAct OpensJournal() => new TacSimAct { Id = "tracker:journal", Label = "Open Journal", Local = () => SetOpen(true) };

        /// <summary>An order to a rig is off while the rig is at work, and says for how long.</summary>
        private TacSimAct OrdersRig(string id, string label, string command, TacSimKitKind kind)
        {
            var rigs = GetComponent<TacSimRigProgress>();
            string busy = rigs != null ? rigs.WhyNot(command) : null;
            _countsDown |= busy != null;
            return new TacSimAct { Id = id, Label = label, Kind = kind, Command = busy == null ? command : null, Reason = busy, GoesOnce = true };
        }

        /// <summary>The way that the client has found: through a lock, or on foot. Null without one.</summary>
        private TacSimAct RouteAct()
        {
            if (!HasRoute) return null;
            string command = _trackerRouteCommand, passage = PassageLabel(command);
            if (passage != null) return new TacSimAct { Id = $"way:{command}", Label = passage, Kind = TacSimKitKind.Way, Command = command, GoesOnce = true };
            return RouteTo(command.Substring(command.LastIndexOf(' ') + 1));
        }

        private TacSimAct RouteTo(string entry) => new TacSimAct
        {
            Id = "way", Label = ShowRoute, Kind = TacSimKitKind.Way, Local = () =>
            {
                if (!TriggerTrackerWayfinder()) OnWayfinderRoomRequested?.Invoke(entry, true);
            },
        };

        private const string Sails = "sail:";

        /// <summary>The port that the next step of the tracked quest is a flight to from this berth, by the card of the tracker, or null. It says so also while the card is put away.</summary>
        internal string NextFlight => CanSail && _card != null ? _flight : null;
        private string _flight;

        private static string FlightOf(TacSimAct act) => act?.Id is { } id && id.StartsWith(Sails, StringComparison.Ordinal) ? id.Substring(Sails.Length) : null;

        /// <summary>Picks the port and opens the desk where the departure is made. It never departs.</summary>
        private TacSimAct SailTo(QuestDestinationHint to) => new TacSimAct
        {
            Id = Sails + to.PortId, Label = $"Sail to {to.PortLabel}", Kind = TacSimKitKind.Way, Local = () =>
            {
                _boundTradeState?.PickTrip(to.PortId);
                OnCommandRequested?.Invoke(OpenSailing);
            },
        };

        private static string VerifyId(MushActiveQuest quest) => $"q:{quest.Key}:verify";

        private TacSimAct OpensQuest(MushActiveQuest quest) =>
            new TacSimAct { Id = $"q:{quest.Key}:open", Label = "Open quest", Local = () => OpenPage(quest.TurnInHere ? quest.TurnInId : null, quest.Key) };

        private TacSimAct MainOf(MushActiveQuest quest, TacSimTrackerCard card, bool rigFirst, bool onPad, TacSimPadAct pad, string entry)
        {
            string id = card.Subject;
            var opens = OpensQuest(quest);
            bool verifies = VerifiesNow(quest);
            if (onPad && (rigFirst || !(quest.CanFinishNow || verifies)))
            {
                if (pad.Command.Length == 0) return opens;
                if (pad.AtHelm && RouteAct() is { } toTheHelm) return toTheHelm;
                return pad.Step == TacSimPadStep.Recover ? Recovers(pad.Command)
                    : pad.AtHelm ? new TacSimAct { Id = $"{id}:{pad.Step}", Label = pad.Said, Kind = TacSimKitKind.Way, Command = pad.Command, GoesOnce = true }
                    : OrdersRig($"{id}:{pad.Step}", pad.Said, pad.Command, TacSimKitKind.Way);
            }
            if (rigFirst) return RouteAct() ?? Recovers(TacSimRecoverRig.Command);
            if (quest.CanFinishNow)
                return new TacSimAct { Id = $"{id}:turnin", Label = "Turn in", Kind = TacSimKitKind.Ready, Local = () => OpenPage(quest.TurnInId, quest.Key) };
            if (verifies)
                return new TacSimAct { Id = VerifyId(quest), Label = "Verify", Kind = IsReadyToTurnIn(quest) ? TacSimKitKind.Ready : TacSimKitKind.Way, Local = () => OpenPage(quest.TurnInHere ? quest.TurnInId : null, quest.Key) };
            if (DeskHere(quest, out string desk, out string command)) return Opens($"{id}:desk", desk, command, TacSimKitKind.Way);
            // Without the goods no counter is the next place. The page knows where they come from.
            if (LacksOre(quest) || !card.IsElsewhere && !RecordsNext(quest) && HasNoneToSell(NextStepOf(quest))) return WayOn(quest) ?? opens;

            // From a berth another port is a flight away, unless something has to be fetched here first.
            bool toFetch = TryGetStowageObjectiveRoom(quest, out _) || TryGetOriginPortRestockNeed(quest, out _);
            if (CanSail && TryGetDestinationPortForQuest(quest, out var to) && !IsQuestAtDestinationPort(quest) &&
                (card.IsElsewhere && !toFetch || !HasRoute && card.Place.Length == 0 && PortIdHere.Length > 0))
                return SailTo(to);
            if (RouteAct() is { } way) return way;
            return WayOf(quest).Length > 0 && LeadsTo(entry) ? RouteTo(entry) : opens;

            TacSimAct Recovers(string order) => OrdersRig($"{id}:recover", "Recover rig", order, TacSimKitKind.Quest);
        }

        /// <summary>Does what the main button of the card does, for the tests.</summary>
        public void TriggerTrackerQuickAction()
        {
            var act = ShownCard?.Main;
            if (act?.Local != null) act.Local();
            else if (act?.Command != null) OnCommandRequested?.Invoke(act.Command);
        }

        public string ResolveObjectiveRoomEntry(MushActiveQuest active) => NextPlaceOf(active);

        public bool TriggerTrackerWayfinder()
        {
            string roomEntry = NextPlaceOfTracked();
            if (roomEntry.Length == 0) return false;
            OnWayfinderRoomRequested?.Invoke(roomEntry, true);
            return true;
        }

        public bool TriggerWayfinderToRoom(string roomEntry)
        {
            if (string.IsNullOrWhiteSpace(roomEntry))
                return TriggerTrackerWayfinder();
            roomEntry = roomEntry.Trim();
            OnWayfinderRoomRequested?.Invoke(roomEntry, roomEntry == ResolveObjectiveRoomEntry(GetTrackedActiveQuest()));
            return true;
        }

        // ---- The map of the deck ------------------------------------------------------------------------------

        /// <summary>
        /// The steps of the tracked quest that are done in a room, for the badges on the map: only of a quest with two steps or more, and
        /// not when all that is left is to hand it in. A step that can be done where the player stands counts as here.
        /// </summary>
        internal void DeckStepsInto(List<DeckStep> steps)
        {
            steps.Clear();
            var quest = GetTrackedActiveQuest();
            if (quest == null || quest.Checkpoints.Count < 2 || quest.ReadyToFinish || IsReadyToTurnIn(quest)) return;
            for (int i = 0; i < quest.Checkpoints.Count; i++)
            {
                var step = quest.Checkpoints[i];
                if (step.Checked) continue;
                var place = TacSimStepPlace.Of(step);
                if (place.Is != TacSimStepPlace.Kind.Room) continue;
                steps.Add(new DeckStep(i + 1, step.AlsoRooms.Count > 0 ? RoomOf(step, place.Entry) : place.Entry, step.LiveReady));
            }
        }

        /// <summary>Whether the room that the server names for the next step says nothing: a license is bought anywhere, and a landing site is no room.</summary>
        internal bool HasNoRoomFor(string entry)
        {
            var quest = GetTrackedActiveQuest();
            return quest != null && !string.IsNullOrEmpty(entry) && entry == quest.NextRoomEntry && !quest.ReadyToFinish && !quest.CanFinishNow &&
                NextStepOf(quest) is { } step && TacSimStepPlace.Of(step).Is != TacSimStepPlace.Kind.Room;
        }
    }
}
