namespace TacSim.UI
{
    /// <summary>The page "Filed plan" of the tab Sailing plan.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The page with the filed orders and those under "To file".</summary>
        internal TacSimPlanView PlanPage { get; private set; }

        partial void PutPlan()
        {
            PlanPage = new TacSimPlanView(this, Sailing.Into, _uiFont);
            Sailing.Put(TacSimSailingPage.Plan, PlanPage);
        }
    }
}
