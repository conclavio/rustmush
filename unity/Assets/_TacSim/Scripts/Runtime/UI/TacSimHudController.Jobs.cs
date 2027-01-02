namespace TacSim.UI
{
    /// <summary>The tab Jobs &amp; crew as a desk: what it reads, and every way in.</summary>
    public sealed partial class TacSimHudController
    {
        internal const string JobsBodyName = "JobsTabBody", JobsBandName = "JobsCall";
        internal TacSimDeskTab Jobs { get; private set; }
        internal TacSimJobsState JobsState { get; private set; }

        private void BuildJobsTab()
        {
            Jobs = new TacSimDeskTab(this, TradeTerminalTab.Jobs, JobsBodyName, _uiFont, TacSimMoneySections.Ids(TacSimJobsSection.Board));
            JobsState = new TacSimJobsState(this, Jobs);
            Jobs.Sides = () => TacSimMoneySections.SidesOf<TacSimJobsSection>(TacSimJobsSections.NameOf, JobsState.CountOf);
            Jobs.Host.PutBand(new TacSimJobsBand(this, Jobs, JobsState, _uiFont, JobsBandName));
            PutJobsBoard();
            PutJobsPeople();
        }

        /// <summary>The pages `Board` and `In hand`, from a file of their own.</summary>
        partial void PutJobsBoard();
        /// <summary>The pages `Crew`, `Passengers`, `Salvage` and `Post a job`, from a file of their own.</summary>
        partial void PutJobsPeople();

        /// <summary>Opens the tab, from everywhere.</summary>
        /// <param name="section">Null leaves the one that was open last.</param>
        /// <param name="kind">For the board: the one kind of jobs that it shows then, such as `survey`. Null leaves what was picked last.</param>
        internal void OpenJobs(TacSimJobsSection? section = null, string kind = null)
        {
            if (Terminal == null) return;
            if (section == TacSimJobsSection.Board && kind != null) JobsBoard.Turn(JobsState.Venue, kind);
            Jobs.Turn(section?.ToString());
            ShowDeskTab(TradeTerminalTab.Jobs);
        }
    }
}
