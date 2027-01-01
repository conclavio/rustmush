namespace TacSim.UI
{
    /// <summary>The page "Filed plan" of the tab Sailing plan.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The page with the filed orders and those under "To file".</summary>
        internal TacSimPlanView PlanPage { get; private set; }

        partial void PutPlan()
        {
            PlanPage = new TacSimPlanView(this, Sailing.Into, _uiFont, new TacSimPlanPassages(() => _boundWs?.PortFeeds));
            Sailing.Put(TacSimSailingPage.Plan, PlanPage);
        }

        // ---- Names of the old half, which the tests of the runs still call -------------------------------------------
        // Nobody picks the run that earns most any more, so there is nothing behind them. They go with those tests.

        public string TopBulletinLoopLabelSnapshot => string.Empty;
        public bool IsTopBulletinLoopInteractable => false;
        public bool TriggerQueueTopBulletinLoopForTests() => false;
        public string SailingBackhaulSummarySnapshot => string.Empty;
        public bool IsSailingBackhaulButtonVisible => false;
        public bool IsSailingBackhaulButtonInteractable => false;
        public string SailingBackhaulButtonLabelSnapshot => string.Empty;
        public bool TriggerQueueDestinationBackhaulForTests() => false;
    }
}
