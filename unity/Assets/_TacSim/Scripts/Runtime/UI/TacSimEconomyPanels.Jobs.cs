using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The Jobs tab: the job board, the player's own jobs, the crew, the passengers and the salvage (doc 53 unit CL.37). What
    /// their lines say is in <see cref="TacSimJobsDesk"/>, and here is what they ask for and what a press does. The twins are
    /// `JobsDesk.svelte` and `SalvageDesk.svelte`.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _boardFeed = new PortFeedPane(TacSimJobsDesk.JobsFeed, "board");
        private readonly PortFeedPane _peopleFeed = new PortFeedPane(TacSimJobsDesk.JobsFeed, "work", "crew_for_hire", "crew");
        private readonly PortFeedPane _passengersFeed = new PortFeedPane(TacSimJobsDesk.FleetFeed, "passengers");
        private readonly PortFeedPane _salvageFeed = new PortFeedPane("port.operations", "salvage", "used_hulls");
        /// <summary>What the profit advisor reads: the whole board here, and the crew.</summary>
        private readonly PortFeedPane _advisorJobsFeed = new PortFeedPane(TacSimJobsDesk.JobsFeed, "board", "crew");
        private readonly TacSimSentWords _sentBoard = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentWork = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentHire = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentCrew = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentPassenger = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentSalvage = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentHull = new TacSimSentWords((_, _) => new List<string>());
        private readonly TacSimSentWords _sentStacked = new TacSimSentWords((_, _) => new List<string>());
        /// <summary>Whose board, and of which kind. Null for every job of the port here.</summary>
        private JsonNode _boardAsks;
        private DeskSheet _jobsSheet;
        private DeskSheet JobsSheet => _jobsSheet ??= new DeskSheet { Root = () => _jobCardsRoot, Redraw = DrawJobs };

        private (PortFeedPane Feed, string Section, TacSimSentWords Sent)[] JobSections => new[]
        {
            (_boardFeed, "board", _sentBoard), (_peopleFeed, "work", _sentWork), (_peopleFeed, "crew_for_hire", _sentHire), (_peopleFeed, "crew", _sentCrew),
            (_passengersFeed, "passengers", _sentPassenger), (_salvageFeed, "salvage", _sentSalvage), (_salvageFeed, "used_hulls", _sentHull),
        };

        private ActDesk JobActs(PortFeedPane feed, string section, TacSimSentWords sent) =>
            new ActDesk { View = () => feed.View(section), Refresh = RefreshJobs, Sent = sent, On = JobsSheet };

        /// <summary>A job that the cargo planner puts beside the cargo.</summary>
        private ActDesk AdvisorJobActs => new ActDesk { View = () => _advisorJobsFeed.View("board"), Refresh = RefreshJobs, Sent = _sentStacked };

        /// <summary>The lines of the tab as they show.</summary>
        /// <summary>The board that the player picked, empty for every job of the port here.</summary>
        internal string BoardAskedForTests => _boardAsks?.ToJson() ?? string.Empty;
        internal string JobsTextForTests => string.Join("\n", JobsSheet.Texts.ConvertAll(text => text.text));
        internal Button JobActForTests(string command) => JobsSheet.Acts.TryGetValue(command, out var button) ? button : null;

        private void FollowJobs(bool onScreen, bool advisor, PortFeedStore feeds)
        {
            _boardFeed.Follow(onScreen, feeds, _boardAsks);
            _peopleFeed.Follow(onScreen, feeds);
            _salvageFeed.Follow(onScreen, feeds);
            _passengersFeed.Follow(onScreen || advisor, feeds);
            _advisorJobsFeed.Follow(advisor, feeds);
        }

        /// <summary>
        /// The board, the people for hire and the hulls for sale change without a hint, and what the player can do hangs on their
        /// hold and on where they are.
        /// </summary>
        public void RefreshJobs()
        {
            _feedsHere?.Refresh(TacSimJobsDesk.JobsFeed, "board", "work", "crew_for_hire", "crew");
            _feedsHere?.Refresh(TacSimJobsDesk.FleetFeed, "passengers");
            _feedsHere?.Refresh("port.operations", "salvage", "used_hulls");
        }

        /// <summary>Asks for the board that the player picked: whose, and which kind of job.</summary>
        private void AskBoard()
        {
            bool all = _selectedJobsFilterKind.Length == 0 && SelectedJobsVenue.Length == 0;
            _boardAsks = all ? null : TacSimJobsDesk.BoardOf(SelectedJobsVenue, _selectedJobsFilterKind);
            _boardFeed.Follow(_boardFeed.IsShown, _feedsHere, _boardAsks);
            DrawJobs();
        }

        /// <summary>The board with the jobs of one kind, empty for all.</summary>
        private void ShowJobsOf(string kind)
        {
            _selectedJobsFilterKind = kind;
            AskBoard();
        }

        private void ForgetJobs()
        {
            _boardAsks = null;
            foreach (var (_, _, sent) in JobSections) sent.Forget();
            _sentStacked.Forget();
        }

        private void DrawJobs()
        {
            if (_jobCardsRoot == null || _jobCardsPanel == null) return;
            ClearCardsContainer(_jobCardsRoot, _jobCardsPanel);
            JobsSheet.Texts.Clear();
            JobsSheet.Acts.Clear();
            _jobCardsPanel.SetActive(_boardFeed.IsShown);
            UpdateJobsVerticalLayout();
            if (!_boardFeed.IsShown) return;

            DeskHead(_selectedJobsFilterKind.Length == 0 ? "[JOBS & CREW]" : $"[JOBS & CREW] {_selectedJobsFilterKind}", RefreshJobs, JobsSheet);
            DrawSection(_boardFeed, "board", _sentBoard, (board, frame) =>
            {
                var shown = _jobsTakeableOnly ? TacSimJobsDesk.TakeableOf(board) : board;
                return shown == null
                    ? new List<TacSimBayGroup> { new TacSimBayGroup { Title = "Jobs", Lines = { TacSimBayDesk.Line("You can take none of these jobs now.") } } }
                    : TacSimJobsDesk.BoardDesk(shown, TacSimBayDesk.Number(frame, "now_ic"), _resolveSelectedPort?.Invoke());
            });
            DrawSection(_peopleFeed, "work", _sentWork, (work, frame) => TacSimJobsDesk.WorkDesk(work, TacSimBayDesk.Number(frame, "now_ic")));
            DrawSection(_peopleFeed, "crew_for_hire", _sentHire, (people, _) => new List<TacSimBayGroup> { TacSimJobsDesk.ForHireDesk(people) });
            DrawSection(_peopleFeed, "crew", _sentCrew, (crew, _) => TacSimJobsDesk.CrewDesk(crew));
            DrawSection(_passengersFeed, "passengers", _sentPassenger, (passengers, _) => TacSimJobsDesk.PassengersDesk(passengers));
            DeskHead("[SALVAGE CLAIMS & RESTORED HULLS]", RefreshJobs, JobsSheet);
            DrawSection(_salvageFeed, "salvage", _sentSalvage, (salvage, frame) => TacSimJobsDesk.SalvageDesk(salvage, TacSimBayDesk.Number(frame, "now_utc")));
            DrawSection(_salvageFeed, "used_hulls", _sentHull, (hulls, _) => new List<TacSimBayGroup> { TacSimJobsDesk.UsedHullsDesk(hulls) });
            DrawSalvageForm();
        }

        private void DrawSection(PortFeedPane feed, string section, TacSimSentWords sent, Func<JsonNode, JsonNode, List<TacSimBayGroup>> desk)
        {
            var view = feed.View(section);
            if (view.Notice != null) BayRow(view.Notice, Color.clear, on: JobsSheet);
            if (view.Data == null) return;
            foreach (var group in desk(view.Data, view.Frame)) DrawGroup(group, JobActs(feed, section, sent));
        }

        /// <summary>
        /// What the player writes a hull for: a retrieval job, the authority to recover her, a contest on a ground of their choice,
        /// her black box, and the hand-over of evidence. None of these has a gate, so the server says what they do.
        /// </summary>
        private void DrawSalvageForm()
        {
            Transform Row(string name)
            {
                var row = CreateCardRow(_jobCardsRoot, name, new Color(0.10f, 0.16f, 0.24f, 0.94f), 40f);
                var layout = row.AddComponent<HorizontalLayoutGroup>();
                layout.spacing = 4f;
                layout.padding = new RectOffset(6, 6, 4, 4);
                layout.childControlWidth = true;
                layout.childControlHeight = true;
                layout.childForceExpandWidth = true;
                return row.transform;
            }
            string Hull() => _salvageTargetInput?.text;
            string Who() => _salvageWhoOrPortInput?.text;
            int? Fee() => int.TryParse(_salvageFeeInput?.text?.Trim(), out int fee) && fee > 0 ? fee : (int?)null;
            void Preview(string command)
            {
                if (!string.IsNullOrEmpty(command)) _emitCommand?.Invoke(command);
            }
            var words = Row("SalvageActionComposerRow");
            _salvageTargetInput = CreateCardInput(words, "#hull / site/blk", string.Empty);
            _salvageWhoOrPortInput = CreateCardInput(words, "Who / Port", string.Empty);
            _salvageFeeInput = CreateCardInput(words, "Fee cr", string.Empty);
            CreateConfirmButton(words, "RETRIEVE", "CONFIRM RET", new Color(0.18f, 0.42f, 0.48f),
                () => Preview(TacSimEconomyParsers.FormatSalvageRetrieveCommand(Hull(), Who(), Fee(), false)),
                () => TacSimEconomyParsers.FormatSalvageRetrieveCommand(Hull(), Who(), Fee(), true), RefreshJobs);
            CreateConfirmButton(words, "AUTHORIZE", "CONFIRM AUTH", new Color(0.16f, 0.44f, 0.34f),
                () => Preview(TacSimEconomyParsers.FormatSalvageAuthorizeCommand(Hull(), Who(), null, false)),
                () => TacSimEconomyParsers.FormatSalvageAuthorizeCommand(Hull(), Who(), null, true));
            var acts = Row("SalvageEvidenceRow");
            CreateButton(acts, "BLACK BOX", new Color(0.18f, 0.34f, 0.48f), () => Preview(TacSimEconomyParsers.FormatSalvageInspectCommand(Hull())));
            CreateButton(acts, $"Ground: {_salvageContestGround}", new Color(0.24f, 0.26f, 0.42f), () =>
            {
                _salvageContestGround = _salvageContestGround == "recovery" ? "procedure" : _salvageContestGround == "procedure" ? "right" : "recovery";
                DrawJobs();
            });
            CreateConfirmButton(acts, "CONTEST", "CONFIRM CONTEST", new Color(0.54f, 0.22f, 0.16f), null,
                () => TacSimEconomyParsers.FormatSalvageContestCommand(Hull(), _salvageContestGround, true));
            CreateConfirmButton(acts, "HAND OVER EVIDENCE", "CONFIRM HAND-OVER", new Color(0.30f, 0.32f, 0.20f), null,
                () => TacSimEconomyParsers.FormatSalvageReportCommand(Hull(), Who(), true));
        }

        /// <summary>What the cards of the advisor are drawn from.</summary>
        private string JobsAdvisorDrawnFrom()
        {
            var board = _advisorJobsFeed.View("board");
            return string.Join("\n", board.Data?.ToJson(), _advisorJobsFeed.View("crew").Data?.ToJson(), _passengersFeed.View("passengers").Data?.ToJson(), _sentStacked.IsOut(board));
        }

        private void DrawPayrollCard(CrewPayrollBurnPlan plan)
        {
            if (plan == null)
            {
                BayRow("What your crew and your passengers cost was not read.", new Color(0.08f, 0.24f, 0.26f, 0.96f));
                return;
            }
            string Credits(long minor) => TacSimEconomyParsers.FormatMinorCreditsCompact(minor);
            string fares = plan.PendingPassengerFareMinor > 0L ? $" · Fares +{Credits(plan.PendingPassengerFareMinor)}" : string.Empty;
            string text = $"[PAYROLL: {plan.StatusLabel}] {plan.TotalSoulsAboard} aboard ({plan.CrewCount}c/{plan.ActivePassengerCount}p) · Burn {Credits(plan.DailyOperatingBurnMinor)}/d (Wages {Credits(plan.DailyCrewWageMinor)}) · Galley {plan.ProvisionsRunwayDays}d{fares}";
            var card = BayRow(text, new Color(0.08f, 0.24f, 0.26f, 0.96f), 216f, FontStyle.Bold);
            if (plan.InviteNextPassenger != null)
            {
                string invite = plan.InviteNextPassenger.Command;
                _payrollBoardPaxBtn = CreateButton(card.transform, "INVITE PAX", new Color(0.14f, 0.50f, 0.34f), () =>
                {
                    _emitCommand?.Invoke(invite);
                    RefreshJobs();
                });
                PlaceBayButton(_payrollBoardPaxBtn, -210f, -114f);
            }
            if (string.IsNullOrEmpty(plan.TopUpProvisionsCommand)) return;
            string stores = plan.TopUpProvisionsCommand;
            _payrollTopUpStoresBtn = CreateButton(card.transform, $"STORES +{plan.MissingProvisionsDays}", new Color(0.24f, 0.38f, 0.54f), () => _emitCommand?.Invoke(stores));
            PlaceBayButton(_payrollTopUpStoresBtn, -108f, -6f);
        }
    }
}
