namespace TacSim.UI
{
    /// <summary>The ship bay and the core shop of the tab Works &amp; yard.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutBay()
        {
            Works.Put(TacSimWorksSection.ShipBay, new TacSimBayView(this, Works, _uiFont));
            Works.Put(TacSimWorksSection.CoreShop, new TacSimCoreView(this, Works, _uiFont));
        }
    }
}
