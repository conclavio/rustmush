namespace TacSim.UI
{
    /// <summary>The pages `Board` and `In hand` of the tab Jobs &amp; crew.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimJobsBoardView JobsBoard { get; private set; }
        internal TacSimInHandView JobsInHand { get; private set; }

        partial void PutJobsBoard()
        {
            Jobs.Put(nameof(TacSimJobsSection.Board), JobsBoard = new TacSimJobsBoardView(this, Jobs, JobsState, _uiFont));
            Jobs.Put(nameof(TacSimJobsSection.InHand), JobsInHand = new TacSimInHandView(this, Jobs, JobsState, _uiFont));
        }
    }
}
