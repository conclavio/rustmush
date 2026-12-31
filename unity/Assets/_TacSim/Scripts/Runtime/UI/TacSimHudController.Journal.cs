namespace TacSim.UI
{
    /// <summary>What the Journal shows beside the quests, which the HUD follows.</summary>
    public sealed partial class TacSimHudController
    {
        private void BindJournal()
        {
            QuestJournal.FiledPlan = () => (SailingPlan, _hullsView);
            QuestJournal.AskFiledPlan = _hullsFeed.Refresh;
            QuestJournal.ServerNow = () => _boundWs?.ServerNow;
        }
    }
}
