namespace TacSim.UI
{
    /// <summary>The pages `Ship` and `Space fit` of the dossier.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimShipPage ShipPage { get; private set; }
        internal TacSimSpaceFitPage SpaceFitPage { get; private set; }

        partial void PutDossierShip()
        {
            ShipPage = new TacSimShipPage(this, _uiFont);
            Dossier.Put(TacSimDossierPage.Ship, ShipPage);
            SpaceFitPage = new TacSimSpaceFitPage(this, _uiFont);
            Dossier.Put(TacSimDossierPage.SpaceFit, SpaceFitPage);
        }
    }
}
