namespace TacSim.UI
{
    /// <summary>The card of the picked rig in the right column of the ground, and the form of a plan.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutGroundCards()
        {
            var plan = new TacSimRigPlan();
            Ground.Put(TacSimGroundPlace.Card, new TacSimRigStateCard(Ground, _uiFont, plan));
            Ground.Put(TacSimGroundPlace.Plan, new TacSimRigPlanForm(Ground, _uiFont, plan));
        }
    }
}
