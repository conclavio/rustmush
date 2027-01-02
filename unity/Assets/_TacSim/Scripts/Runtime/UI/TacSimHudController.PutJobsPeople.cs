namespace TacSim.UI
{
    /// <summary>The pages `Crew`, `Passengers`, `Salvage` and `Post a job` of the tab Jobs &amp; crew.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimCrewView JobsCrew { get; private set; }
        internal TacSimPassengersView JobsPassengers { get; private set; }
        internal TacSimSalvageView JobsSalvage { get; private set; }
        internal TacSimPostJobView JobsPost { get; private set; }

        partial void PutJobsPeople()
        {
            Jobs.Put(nameof(TacSimJobsSection.Crew), JobsCrew = new TacSimCrewView(this, Jobs, JobsState, _uiFont));
            Jobs.Put(nameof(TacSimJobsSection.Passengers), JobsPassengers = new TacSimPassengersView(this, Jobs, JobsState, _uiFont));
            Jobs.Put(nameof(TacSimJobsSection.Salvage), JobsSalvage = new TacSimSalvageView(this, Jobs, JobsState, _uiFont));
            Jobs.Put(nameof(TacSimJobsSection.Post), JobsPost = new TacSimPostJobView(this, Jobs, JobsState, _uiFont));
        }
    }
}
