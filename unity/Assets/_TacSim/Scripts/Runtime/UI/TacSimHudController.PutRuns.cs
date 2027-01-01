namespace TacSim.UI
{
    /// <summary>The page Runs from here of the tab Sailing plan.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutRuns() => Sailing.Put(TacSimSailingPage.Runs, new TacSimRunsView(this, Sailing.Into, _uiFont));
    }
}
