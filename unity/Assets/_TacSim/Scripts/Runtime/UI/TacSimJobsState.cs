using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// All that the tab Jobs &amp; crew reads, and the only place that asks for it. The board, the jobs in hand and the passengers come when the tab opens, whichever
    /// section it opens on, since the sidebar counts them. The rest is asked for only while its section, or the form that needs it, is on the screen.
    /// </summary>
    internal sealed class TacSimJobsState
    {
        internal const string JobsFeed = "port.jobs", FleetFeed = "port.fleet", OperationsFeed = "port.operations";
        private const string BoardOf = "board", WorkOf = "work", ForHireOf = "crew_for_hire", CrewOf = "crew", PassengersOf = "passengers", SalvageOf = "salvage", UsedHullsOf = "used_hulls";
        private const string HullsOf = "hulls", RigsOf = "rigs", AccountsOf = "accounts", AssetsOf = "assets", PartiesOf = "parties", VenueKey = "venue", KindKey = "kind";
        private static readonly JsonNode WithFinished = JsonNode.Parse(@"{""include_completed_passengers"":true}");

        private readonly TacSimHudController _hud;
        private readonly PortFeedPane _board = new PortFeedPane(JobsFeed, BoardOf), _work = new PortFeedPane(JobsFeed, WorkOf), _people = new PortFeedPane(JobsFeed, ForHireOf, CrewOf);
        private readonly PortFeedPane _passengers = new PortFeedPane(FleetFeed, PassengersOf), _finished = new PortFeedPane(FleetFeed, PassengersOf);
        private readonly PortFeedPane _salvage = new PortFeedPane(OperationsFeed, SalvageOf, UsedHullsOf);
        // What the lists of a form offer.
        private readonly PortFeedPane _ships = new PortFeedPane(FleetFeed, HullsOf), _rigs = new PortFeedPane(OperationsFeed, RigsOf);
        private readonly PortFeedPane _money = new PortFeedPane(TacSimMarketBooks.Feed, AccountsOf, AssetsOf), _party = new PortFeedPane(TacSimSquadFeeds.PartyFeed, PartiesOf);
        /// <summary>When each answer was first seen.</summary>
        private readonly ConditionalWeakTable<JsonNode, object> _readAt = new ConditionalWeakTable<JsonNode, object>();
        private PortFeedStore _feeds;
        /// <summary>The parameters of the board, or null for all jobs of the port here. A pane compares them by reference, so they are made once for each question.</summary>
        private JsonNode _asks;
        /// <summary>What they ask for.</summary>
        private (string Venue, string Kind) _askedFor;
        /// <summary>When a time passes that the jobs in hand or the board count down to.</summary>
        private (JsonNode Frame, float At) _workDue, _boardDue;
        /// <summary>What the ships were like when they were last read while the passengers are on the screen, or null.</summary>
        private string _shipsSeen;
        private bool _showsPassengers;
        /// <summary>The port where the player was last.</summary>
        private string _port;

        /// <param name="tab">Its events drive this: nobody else has to.</param>
        internal TacSimJobsState(TacSimHudController hud, TacSimDeskTab tab)
        {
            _hud = hud;
            tab.OnFollow += () => Follow(tab.IsOpen, Enum.TryParse(tab.OpenSection, out TacSimJobsSection open) ? open : TacSimJobsSection.Board, tab.Feeds);
            tab.OnRead += Read;
            tab.OnAsk += () => AskAgain();
            tab.OnRoom += RoomChanged;
            tab.OnReset += Reset;
        }

        // ---- The answers ------------------------------------------------------------------------------------------------

        /// <summary>The board of <see cref="Venue"/>, with all jobs that came, and with those of <see cref="Kind"/> alone when they were asked for by themselves (<see cref="AsksForOneKind"/>). It is never the answer of another pick. That of the port which the player has just left is none either.</summary>
        internal PortSectionView Board
        {
            get
            {
                var view = _feeds?.View(JobsFeed, BoardOf, _asks) ?? PortSectionView.Loading;
                bool isLeft = Venue == null && _port != null && view.Old && view.Trouble == null && view.Data?[VenueKey].Kind == JsonKind.String && view.Data.Str(VenueKey) != _port;
                return isLeft ? PortSectionView.Loading : view;
            }
        }
        /// <summary>The jobs that the player posted or took.</summary>
        internal PortSectionView Work => _work.View(WorkOf);
        /// <summary>The people for hire in the room, and those whom the player has hired. One question has both.</summary>
        internal PortSectionView ForHire => _people.View(ForHireOf);
        internal PortSectionView Crew => _people.View(CrewOf);
        /// <summary>The passages that go on, and the same with those that are over. The second is asked for with <see cref="ShowsFinished"/>.</summary>
        internal PortSectionView Passengers => _passengers.View(PassengersOf);
        internal PortSectionView Finished => _finished.View(PassengersOf);
        /// <summary>The section `salvage`. Its rows are in the list `custody` in it. The hulls for sale come with the same question.</summary>
        internal PortSectionView Salvage => _salvage.View(SalvageOf);
        internal PortSectionView UsedHulls => _salvage.View(UsedHullsOf);
        /// <summary>For the lists of a form: the ships, the leased and the own rigs, the accounts, the things of the player, and the party.</summary>
        internal PortSectionView Ships => _ships.View(HullsOf);
        internal PortSectionView Rigs => _rigs.View(RigsOf);
        internal PortSectionView Accounts => _money.View(AccountsOf);
        internal PortSectionView Assets => _money.View(AssetsOf);
        internal PortSectionView Parties => _party.View(PartiesOf);

        /// <summary>The last board with the jobs of all kinds at the port that is picked, or null before its answer. It stays while only one kind is asked for.</summary>
        internal JsonNode Whole { get; private set; }

        /// <summary>How many real seconds ago this answer came. Everything that counts down begins there.</summary>
        internal double PassedOf(PortSectionView view) => view.Frame == null ? 0d : Math.Max(0d, Time.unscaledTime - (float)_readAt.GetValue(view.Frame, _ => Time.unscaledTime));

        // ---- What is picked ---------------------------------------------------------------------------------------------

        /// <summary>The port whose board is read, or null for the one where the player stands.</summary>
        internal string Venue { get; private set; }
        /// <summary>The one kind of job that the player looks at, or null for all.</summary>
        internal string Kind { get; private set; }
        /// <summary>The server sends 32 jobs at most. When there are more, those of the picked kind are another question, and else they are all here already.</summary>
        internal bool AsksForOneKind => _askedFor.Kind != null;
        /// <summary>Hides the jobs that the player cannot take. The server is not asked for that.</summary>
        internal bool OnlyMine { get; set; }
        /// <summary>The passages that are over are shown too. They are another question.</summary>
        internal bool ShowsFinished { get; set; }
        /// <summary>The form that lies open. It counts only in its own section.</summary>
        internal TacSimJobsForm Form { get; set; }

        /// <summary>Picks a board, and what of it is shown. What is not here yet is asked for at once while the tab is open, and else when it opens.</summary>
        /// <param name="venue">A port, or null for the one where the player stands.</param>
        /// <param name="kind">Such as `survey`, or null for all.</param>
        internal void Ask(string venue, string kind)
        {
            (venue, kind) = (string.IsNullOrEmpty(venue) ? null : venue, string.IsNullOrEmpty(kind) ? null : kind);
            if (venue == Venue && kind == Kind) return;
            if (venue != Venue) Whole = null;
            (Venue, Kind) = (venue, kind);
            SetQuestion();
            KeepWhole();
            _board.Follow(_board.IsShown, _feeds, _asks);
        }

        private void SetQuestion()
        {
            var now = (Venue, Kind: Whole != null && Whole.Bool("more_posted") ? Kind : null);
            if (now == _askedFor) return;
            (_askedFor, _asks) = (now, null);
            if (now.Venue != null || now.Kind != null) _asks = JsonNode.NewObject();
            if (now.Venue != null) _asks[VenueKey] = JsonNode.FromString(now.Venue);
            if (now.Kind != null) _asks[KindKey] = JsonNode.FromString(now.Kind);
        }

        // ---- The sidebar ------------------------------------------------------------------------------------------------

        /// <summary>How much is in a section, or null: nobody has said it, a record cannot be read, or there is nothing to count. It is never 0 for that.</summary>
        internal int? CountOf(TacSimJobsSection section)
        {
            switch (section)
            {
                case TacSimJobsSection.Board:
                    var board = AsksForOneKind ? Whole : Board.Data;
                    // Away from every market the list is empty, and no board was read.
                    return board != null && board[VenueKey].Kind == JsonKind.String ? TotalOf(board) : null;
                case TacSimJobsSection.InHand: return TotalOf(Work.Data);
                case TacSimJobsSection.Passengers: return TotalOf(Passengers.Data);
                default: return null;
            }
        }

        private static int? TotalOf(JsonNode list) => list == null || !list["total"].IsNumber || list.Bool("record_unreadable") ? (int?)null : (int)list.Long("total");

        // ---- The feeds --------------------------------------------------------------------------------------------------

        private PortFeedPane[] Panes => new[] { _board, _work, _people, _passengers, _finished, _salvage, _ships, _rigs, _money, _party };

        private static TacSimJobsSection SectionOf(TacSimJobsForm form) => form == TacSimJobsForm.Haul || form == TacSimJobsForm.Escort ? TacSimJobsSection.Post : TacSimJobsSection.Salvage;

        /// <summary>In every frame, also while the tab is closed: then it asks for nothing.</summary>
        internal void Follow(bool isOpen, TacSimJobsSection section, PortFeedStore feeds)
        {
            _feeds = feeds;
            FollowThePort();
            bool Is(TacSimJobsSection one) => isOpen && section == one;
            _board.Follow(isOpen, feeds, _asks);
            _work.Follow(isOpen, feeds);
            _passengers.Follow(isOpen, feeds);
            _showsPassengers = Is(TacSimJobsSection.Passengers);
            _finished.Follow(ShowsFinished && _showsPassengers, feeds, WithFinished);
            if (isOpen) AskWhatPassed();
            _people.Follow(Is(TacSimJobsSection.Crew), feeds);
            _salvage.Follow(Is(TacSimJobsSection.Salvage), feeds);
            var form = Form != TacSimJobsForm.None && Is(SectionOf(Form)) ? Form : TacSimJobsForm.None;
            _ships.Follow(form == TacSimJobsForm.Escort || form == TacSimJobsForm.Authorize || form == TacSimJobsForm.Retrieval || _showsPassengers, feeds);
            _rigs.Follow(form == TacSimJobsForm.Escort || form == TacSimJobsForm.Authorize, feeds);
            // A haul and an escort can be posted for an organization, and somebody of one can be named.
            _money.Follow(form != TacSimJobsForm.None && form != TacSimJobsForm.Evidence, feeds);
            _party.Follow(form == TacSimJobsForm.Authorize || form == TacSimJobsForm.Evidence, feeds);
        }

        /// <summary>At another port the board is that of the player's port again. A walk in the same one leaves the pick.</summary>
        private void FollowThePort()
        {
            string here = _hud.Trade?.ActiveVenue;
            if (string.IsNullOrEmpty(here) || here == _port) return;
            bool isFirst = _port == null;
            _port = here;
            if (isFirst) return;
            (Venue, Whole) = (null, null);
            SetQuestion();
            _board.Follow(_board.IsShown, _feeds, _asks);
            _board.Refresh();
        }

        private void Read()
        {
            foreach (var view in new[] { Board, Work, ForHire, Passengers, Finished, Salvage }) PassedOf(view);
            KeepWhole();
            ReadTheShips();
        }

        /// <summary>Whether a passenger can come aboard goes by where the ship is, and only the ships tell that it has moved (`docs/interface/08-panel-feeds.md`).</summary>
        private void ReadTheShips()
        {
            string ships = _showsPassengers ? Ships.Data?.ToJson() : null;
            bool isNews = _shipsSeen != null && ships != null && ships != _shipsSeen;
            _shipsSeen = ships;
            if (isNews) AskAgain(TacSimJobsSection.Passengers);
        }

        private void KeepWhole()
        {
            // One that is asked for anew can be that of the port that the player has left.
            if (AsksForOneKind || !(Board is { Data: { } board, Old: false })) return;
            Whole = board;
            // Now it is known whether the picked kind is all here. The next frame asks for it if not.
            SetQuestion();
        }

        /// <summary>No hint tells that the time of a job is over. So each answer is asked for anew, once, when the first of its times has passed.</summary>
        private void AskWhatPassed()
        {
            if (IsDue(ref _workDue, Work, row => TacSimInHandRows.DeadlineOf(row))) _work.Refresh();
            if (IsDue(ref _boardDue, Board, row => row["term"]["deadline_ic"])) _board.Refresh();
        }

        private static bool IsDue(ref (JsonNode Frame, float At) next, PortSectionView view, Func<JsonNode, JsonNode> deadlineOf)
        {
            if (view.Frame == null) return false;
            if (!ReferenceEquals(next.Frame, view.Frame))
            {
                double first = double.MaxValue;
                foreach (var row in TacSimFeedWords.Rows(view.Data))
                    if (TacSimJobWords.SecsTo(deadlineOf(row), view.Frame) is { } secs && secs > 0.0 && !TacSimIcRate.IsStopped) first = Math.Min(first, secs / TacSimIcRate.Now);
                // One second later it is over for the server too.
                next = (view.Frame, first < float.MaxValue ? Time.unscaledTime + (float)first + 1f : float.MaxValue);
            }
            if (Time.unscaledTime < next.At) return false;
            next.At = float.MaxValue;
            return true;
        }

        /// <summary>What a person or a hull can do goes by the place, and no hint says it. None tells of the board either.</summary>
        private void RoomChanged() => AskAgain(TacSimJobsSection.Board, TacSimJobsSection.Crew, TacSimJobsSection.Passengers, TacSimJobsSection.Salvage);

        /// <summary>Asks the server again for what these sections show, as far as it is on the screen. Without one for all of it.</summary>
        internal void AskAgain(params TacSimJobsSection[] of)
        {
            bool all = of.Length == 0;
            foreach (var pane in Panes)
                if (pane.IsShown && (all || Array.IndexOf(of, SectionOf(pane)) >= 0)) pane.Refresh();
        }

        private TacSimJobsSection? SectionOf(PortFeedPane pane) => pane == _board ? TacSimJobsSection.Board : pane == _work ? TacSimJobsSection.InHand : pane == _people ? TacSimJobsSection.Crew
            : pane == _passengers || pane == _finished ? TacSimJobsSection.Passengers : pane == _salvage ? TacSimJobsSection.Salvage : (TacSimJobsSection?)null;

        /// <summary>An act is done when the section that has its row was read again, and it is off while that one may be out of date. After it the board and these sections are asked for anew.</summary>
        /// <param name="view">The answer that has the row of the act.</param>
        internal TacSimAct Wire(TacSimAct act, Func<PortSectionView> view, params TacSimJobsSection[] changes)
        {
            var of = new List<TacSimJobsSection>(changes) { TacSimJobsSection.Board }.ToArray();
            (act.Reads, act.After) = (view, () => AskAgain(of));
            act.WaitForNews(view());
            return act;
        }

        /// <summary>Another character plays, and finds nothing of the last one.</summary>
        internal void Reset()
        {
            Ask(null, null);
            (OnlyMine, ShowsFinished, Form, Whole, _port, _shipsSeen) = (false, false, TacSimJobsForm.None, null, null, null);
        }
    }
}
