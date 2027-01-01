namespace TacSim.UI
{
    /// <summary>The orders at the works, the Co-op yard, the band of the quest and the strip, as parts of the tab Works &amp; yard.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutWorksOrders()
        {
            // The list, the strip and the band read the same orders, so each act of an order is one act.
            var orders = new TacSimWorksOrders(Works.State, () => QuestJournal?.TrackedWorksStep, () => Trade?.IsRunOut == true);
            Works.Put(TacSimWorksSection.Orders, new TacSimWorksOrdersView(this, orders, _uiFont));
            Works.Put(TacSimWorksSection.CoopYard, new TacSimCoopYardView(this, _uiFont));
            Works.Host.PutBand(new TacSimWorksCall(this, orders, _uiFont));
            Works.Host.PutStrip(new TacSimWorksStrip(this, orders, _uiFont));
        }
    }
}
