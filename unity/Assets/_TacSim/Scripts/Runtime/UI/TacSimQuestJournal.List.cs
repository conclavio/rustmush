using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The Journal: the quests, the filed plan and the charter in its three tabs, in a side panel.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>The names of the tabs in their order. The other windows open one of them by it.</summary>
        private static readonly string[] JournalTabs = { "active", "available", "completed" };
        /// <summary>How long the client waits for the first frame before it says that none came.</summary>
        private const float QuestsWaitSeconds = 5f;

        /// <summary>The panel of the Journal. The tools read by this name whether it is open.</summary>
        private GameObject _modalRoot;
        private TacSimSidePanel _journal;
        private TacSimJournalPage _journalPage;
        /// <summary>It is another list with each opening, which begins at its top. A look at a quest is no other opening.</summary>
        private int _journalOpening;
        private bool _looksAtQuest;
        private float _questsAskedAt;
        /// <summary>When something in the list changes by the clock alone.</summary>
        private float _journalDrawAt = float.MaxValue;

        /// <summary>The filed plan of the ship that the player commands, and the section that it was read from. The HUD sets it.</summary>
        internal Func<(TacSimSailingPlan Plan, PortSectionView Hulls)> FiledPlan = () => (null, PortSectionView.Loading);
        /// <summary>Asks for that again.</summary>
        internal Action AskFiledPlan = () => { };
        /// <summary>The time of the server, or null while nobody has said it.</summary>
        internal Func<double?> ServerNow = () => null;

        /// <summary>All that stands in the open Journal, a line each, without markup.</summary>
        public string JournalBodySnapshot => IsOpen ? _journal.Words : string.Empty;
        internal TacSimSidePanel JournalPanel => _journal;

        private void BuildJournalModal(Transform hudRoot)
        {
            _journal = MakePanel(hudRoot, TacSimHudController.JournalPanelName, () => _journalDrawAt = float.MaxValue);
            _journalPage = new TacSimJournalPage(_journal.Root, _font, _journal.Desk);
            _modalRoot = _journal.Root.gameObject;
        }

        public void SelectQuestSubTab(string subTab)
        {
            ActiveQuestSubTab = Array.Find(JournalTabs, tab => string.Equals(tab, subTab, StringComparison.OrdinalIgnoreCase)) ?? JournalTabs[0];
            RefreshJournalBody();
        }

        public void SetOpen(bool open)
        {
            if (_journal == null) return;
            if (!open)
            {
                _journal.Close();
                return;
            }
            bool wasOpen = IsOpen;
            CloseQuestDialog();
            if (!wasOpen && !_looksAtQuest) _journalOpening++;
            _looksAtQuest = false;
            AskForQuests();
            _journal.Show(JournalPageNow);
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        private void AskForQuests()
        {
            _questsAskedAt = Time.unscaledTime;
            OnRefreshRequested?.Invoke();
        }

        private void RefreshJournalBody() => _journal?.Redraw();

        /// <summary>In each frame: what is left of the time for a departure, and a first frame that does not come.</summary>
        private void FollowJournal()
        {
            if (Time.unscaledTime < _journalDrawAt) return;
            _journalDrawAt = float.MaxValue;
            RefreshJournalBody();
        }

        /// <summary>Another character plays.</summary>
        private void ForgetJournal()
        {
            ActiveQuestSubTab = JournalTabs[0];
            _looksAtQuest = false;
            _journal?.Forget();
        }

        // ---- The page -----------------------------------------------------------------------------------------

        private TacSimPanelPage JournalPageNow()
        {
            var charter = CharterNow();
            var rows = LatestPanel == null ? new List<TacSimJournalRow>() : RowsInProgress(charter);
            var done = LatestPanel == null ? new List<TacSimJournalRow>() : TacSimJournalRows.Completed(LatestPanel, charter);
            _journalDrawAt = LatestPanel == null && !IsQuestsLate ? _questsAskedAt + QuestsWaitSeconds
                : rows.Exists(row => row.IsTime) ? Time.unscaledTime + 10f : float.MaxValue;
            int tab = Mathf.Max(0, Array.IndexOf(JournalTabs, ActiveQuestSubTab));
            return new TacSimPanelPage
            {
                Key = $"journal:{_journalOpening}:{JournalTabs[tab]}",
                Feeds = TacSimPanelFeeds.Charter | TacSimPanelFeeds.Hulls,
                Head = new TacSimPanelHead
                {
                    Accent = TacSimPanelAccent.Amber, Kicker = "Quests, plans and charters", Title = "Journal", Tab = tab, PickTab = at => SelectQuestSubTab(JournalTabs[at]),
                    // Nobody has said how many there are before the first frame.
                    Tabs = LatestPanel == null ? null : new[] { ("In progress", rows.Count), ("Available here", LatestPanel.Available.Count), ("Completed", done.Count) },
                },
                Body = column =>
                {
                    if (LatestPanel == null) DrawNoQuests(column);
                    else if (tab == 1) DrawOffersHere(column);
                    else if (tab == 2) DrawCompleted(column, done);
                    else DrawInProgress(column, rows, charter);
                },
                Foot = column => column.Acts(TacSimActRow.Even, TacSimKitButton.Normal, Asks("Haul board", "+haul"), Asks("Escort jobs", "+escort")),
            };
        }

        private bool IsQuestsLate => Time.unscaledTime >= _questsAskedAt + QuestsWaitSeconds;

        /// <summary>A question to the game. Its answer stands in the log.</summary>
        private static TacSimAct Asks(string label, string command) => new TacSimAct { Id = $"journal:{command}", Label = label, Command = command, GoesOnce = true };

        private void DrawNoQuests(TacSimPanelColumn column)
        {
            _journalPage.Draw(column, Array.Empty<TacSimJournalRow>(), _journal.LinesOf);
            if (!IsQuestsLate)
            {
                column.Words("Loading...", TacSimPanelInk.Muted);
                return;
            }
            column.Line("The game has not sent your quests.", TacSimKitLine.Tone.Refused);
            column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, new TacSimAct { Id = "journal:quests", Label = "Try again", Local = () => { AskForQuests(); RefreshJournalBody(); } });
        }

        // ---- In progress --------------------------------------------------------------------------------------

        private TacSimCharterView CharterNow()
        {
            var feeds = _boundTradeState?.Charter;
            return TacSimCharterView.Read(feeds?.Coop, feeds?.Offer, FiledPlan().Hulls);
        }

        private List<TacSimJournalRow> RowsInProgress(TacSimCharterView charter)
        {
            (GuidedTourRoadmapStep Step, TacSimJournalPlace Place)? next = null;
            if (TryGetWaitingTourStep(out var step)) next = (step, PlaceOf(step.GiverRoomEntry, step.GiverRoomName));
            var rows = TacSimJournalRows.InProgress(LatestPanel.Active.Select(RowFactsOf), next, LatestPanel.RoomName, PortHere);
            foreach (var row in rows)
            {
                if (row.Kind == TacSimJournalKind.Quest) row.Open = OpensQuest(row);
                else row.Act = ActOfNextStep(step, next.Value.Place);
            }
            if (TacSimJournalRows.Of(FiledPlan().Plan) is { } plan)
            {
                plan.Open = OpensDesk(plan, "ui:open_sailing");
                rows.Add(plan);
            }
            if (TacSimJournalRows.Of(charter, ServerNow()) is { } leased)
            {
                leased.Open = OpensDesk(leased, "ui:open_coop_enrol");
                rows.Add(leased);
            }
            return rows;
        }

        private void DrawInProgress(TacSimPanelColumn column, List<TacSimJournalRow> rows, TacSimCharterView charter)
        {
            if (!rows.Exists(row => row.Kind == TacSimJournalKind.Quest || row.Kind == TacSimJournalKind.NextStep)) DrawNoneInHand(column);
            var troubles = TroublesOf(charter);
            _journalPage.Draw(column, rows, _journal.LinesOf, group =>
            {
                if (group != TacSimJournalRows.PlanAndCharter || troubles.Count == 0) return;
                foreach (string trouble in troubles) column.Line(trouble, TacSimKitLine.Tone.Refused);
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, new TacSimAct { Id = "journal:feeds", Label = "Try again", GoesOnce = true, OutWords = "Asking again", Local = AskPlanAndCharter });
            }, troubles.Count > 0 ? new[] { TacSimJournalRows.PlanAndCharter } : Array.Empty<string>());
        }

        /// <summary>Why the plan or the charter is not on the list, or may be out of date. The quests stay in sight.</summary>
        private List<string> TroublesOf(TacSimCharterView charter)
        {
            var (plan, hulls) = FiledPlan();
            var coop = _boundTradeState?.Charter.Coop;
            string Of(string what, PortSectionView view, string unread) =>
                view == null || view.State == PortSectionState.Loading || view.State == PortSectionState.NotHere ? null
                : view.Notice != null ? $"{what}: {view.Notice}" : unread;
            return new[] { Of("Sailing plan", hulls, plan is { IsUnread: true } ? plan.Title : null), Of("Co-op charter", coop, charter.Trouble) }.Where(line => line != null).ToList();
        }

        private void AskPlanAndCharter()
        {
            AskFiledPlan();
            _boundTradeState?.Charter.AskCharter();
            _boundTradeState?.Charter.AskOffer();
        }

        /// <summary>The player has no quest: what there is to do about that.</summary>
        private void DrawNoneInHand(TacSimPanelColumn column)
        {
            int offers = LatestPanel.Available.Count;
            bool toured = TryGetGuidedTourProgress(out _, out int steps, out _, out bool isTourDone);
            if (offers > 0)
            {
                column.Words($"You have no quest in hand. {(offers == 1 ? "One is" : $"{offers} are")} offered {TacSimJournalRows.In(RoomHere)}.", TacSimPanelInk.Muted);
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, new TacSimAct { Id = "journal:offers", Label = offers == 1 ? "See the offer" : "See the offers", Kind = TacSimKitKind.Way, Local = () => SelectQuestSubTab(JournalTabs[1]) });
            }
            else if (isTourDone)
            {
                column.Words($"You have no quest in hand. All {steps} steps of the guided tour are done.", TacSimPanelInk.Muted);
                column.Acts(TacSimActRow.Even, TacSimKitButton.Wide, JobsBoard("journal:jobs:none"));
            }
            else
            {
                var first = GuidedTourRoadmapMeta[0];
                column.Words($"You have no quest in hand. A person who offers one has a mark with ! over them.{(toured ? string.Empty : $" The guided tour begins with {first.giverLabel}, {first.giverRoomName}.")}", TacSimPanelInk.Muted);
            }
        }

        private static TacSimAct JobsBoard(string id) => new TacSimAct { Id = id, Label = "Jobs board", Command = "+market/jobs", GoesOnce = true };

        private string RoomHere => string.IsNullOrEmpty(LatestPanel?.RoomName) ? "room where you are" : LatestPanel.RoomName;
        private string PortHere => InferStationPortFromRoomEntry(_shownRoomEntry) is { } port ? FormatPortDisplayName(port) : _boundTradeState?.PortHereName ?? string.Empty;

        /// <summary>The step of the tour that no quest in hand and no offer in this room is about, whatever else the player tracks.</summary>
        private bool TryGetWaitingTourStep(out GuidedTourRoadmapStep step)
        {
            step = default;
            return !LatestPanel.Active.Exists(quest => IsOfTour(quest.Category, quest.Key)) && !LatestPanel.Available.Exists(offer => IsOfTour(offer.Category, offer.Key)) &&
                TryGetUpcomingTourStep(out step);
        }

        private TacSimJournalQuest RowFactsOf(MushActiveQuest quest)
        {
            // The kicker of the row says the first words of it.
            const string rigFirst = "Recover rig first: ";
            string rig = QuestNeedsRigRecovery(quest) ? ReadinessOf(quest)?.Words : null;
            if (rig != null && rig.StartsWith(rigFirst, StringComparison.Ordinal)) rig = TacSimFeedWords.Capital(rig.Substring(rigFirst.Length));
            return new TacSimJournalQuest
            {
                Key = quest.Key, Title = quest.Title, Category = quest.Category, NextStep = quest.NextStep, TurnInName = quest.TurnInName,
                IsReady = quest.CanFinishNow || quest.ReadyToFinish, IsOnHud = IsOnHud(quest.Key), RigFirst = rig,
                Steps = StepsOf(quest).Select(step => step.State).ToList(), Place = PlaceOf(quest),
            };
        }

        /// <summary>Where the player goes for this quest next, by the kind of its next step: not each of them is done in the room that the server names.</summary>
        private TacSimJournalPlace PlaceOf(MushActiveQuest quest)
        {
            bool rigFirst = QuestNeedsRigRecovery(quest);
            var next = quest.CanFinishNow || quest.ReadyToFinish ? null : NextStepOf(quest);
            if ((next != null || rigFirst) && TryGetPadAct(quest, out _)) return new TacSimJournalPlace(TacSimJournalPlace.Kind.Here, null, null);
            // The rig stands where it dug, and not in the room that the server names for later.
            if (rigFirst) return new TacSimJournalPlace(TacSimJournalPlace.Kind.Away, null, null);
            if (next != null)
            {
                var place = TacSimStepPlace.Of(next);
                if (place.Is == TacSimStepPlace.Kind.Anywhere) return new TacSimJournalPlace(TacSimJournalPlace.Kind.Here, null, "anywhere");
                // The work at a landing site. No feed names the site.
                if (place.Is == TacSimStepPlace.Kind.None && !string.IsNullOrEmpty(next.RoomEntry)) return new TacSimJournalPlace(TacSimJournalPlace.Kind.Away, null, null);
            }
            string entry = WayOf(quest);
            if (entry.Length == 0 && !IsSaleSettling(quest) && !string.IsNullOrEmpty(next?.RoomEntry)) return PlaceOf(next.RoomEntry, next.RoomName);
            // Nothing says that the player has to go anywhere.
            if (entry.Length == 0) return new TacSimJournalPlace(TacSimJournalPlace.Kind.Here, null, null);
            return PlaceOf(entry, entry == quest.NextRoomEntry ? quest.NextRoomName : LatestPanel.RoomName);
        }

        private TacSimJournalPlace PlaceOf(string entry, string name)
        {
            string port = InferStationPortFromRoomEntry(entry);
            return TacSimJournalPlace.Of(name, WayTo(entry), port != null ? FormatPortDisplayName(port) : null);
        }

        // ---- What a press does --------------------------------------------------------------------------------

        private TacSimAct OpensQuest(TacSimJournalRow row) => new TacSimAct
        {
            Id = $"quest:{row.Key}:row", Label = row.Title, Local = () =>
            {
                _looksAtQuest = true;
                if (!OpenQuestFromJournal(row.Key)) _looksAtQuest = false;
            },
        };

        /// <summary>The desk that has all acts of it.</summary>
        private TacSimAct OpensDesk(TacSimJournalRow row, string command) => new TacSimAct { Id = $"journal:{row.Key}:row", Label = row.Title, Local = () => OnCommandRequested?.Invoke(command) };

        /// <summary>No feed has the offer of a person elsewhere, so the row leads to them: over the way, or over the desk for a voyage.</summary>
        private TacSimAct ActOfNextStep(GuidedTourRoadmapStep step, TacSimJournalPlace place)
        {
            if (place.Is == TacSimJournalPlace.Kind.Here || string.IsNullOrEmpty(step.GiverRoomEntry)) return null;
            if (place.Is != TacSimJournalPlace.Kind.Away)
                return new TacSimAct
                {
                    Id = $"quest:{step.Key}:way", Label = "Show route", Kind = TacSimKitKind.Way, Local = () =>
                    {
                        OnWayfinderRoomRequested?.Invoke(step.GiverRoomEntry);
                        SetOpen(false);
                    },
                };
            // Where she cannot sail the row still says where it goes on.
            if (IsAboardSailBlocked || IsAboardUnderWay || _boundTradeState == null) return null;
            return new TacSimAct
            {
                Id = $"quest:{step.Key}:sail", Label = $"Sail to {place.Port}", Kind = TacSimKitKind.Way, Local = () =>
                {
                    _boundTradeState.SelectedDestinationPort = InferStationPortFromRoomEntry(step.GiverRoomEntry);
                    OnCommandRequested?.Invoke("ui:open_sailing");
                },
            };
        }

        // ---- The other tabs -----------------------------------------------------------------------------------

        private void DrawOffersHere(TacSimPanelColumn column)
        {
            var rows = TacSimJournalRows.Here(LatestPanel);
            foreach (var row in rows) row.Open = OpensQuest(row);
            if (rows.Count == 0) column.Words($"Nothing on offer {TacSimJournalRows.In(RoomHere)} right now.", TacSimPanelInk.Muted);
            _journalPage.Draw(column, rows, _journal.LinesOf);
        }

        private void DrawCompleted(TacSimPanelColumn column, List<TacSimJournalRow> rows)
        {
            if (rows.Count == 0) column.Words("You have not completed a quest yet.", TacSimPanelInk.Muted);
            if (TryGetGuidedTourProgress(out _, out int steps, out _, out bool isTourDone) && isTourDone)
            {
                var tour = TacSimJournalRows.TourDone(steps);
                tour.Act = JobsBoard("journal:jobs");
                rows = rows.Prepend(tour).ToList();
            }
            _journalPage.Draw(column, rows, _journal.LinesOf);
        }
    }
}
