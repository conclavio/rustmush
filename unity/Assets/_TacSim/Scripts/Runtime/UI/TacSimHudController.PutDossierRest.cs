namespace TacSim.UI
{
    /// <summary>The pages `Rigs` and `Sheet` of the dossier.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimRigsPage RigsPage { get; private set; }
        internal TacSimSheetPage SheetPage { get; private set; }

        partial void PutDossierRest()
        {
            RigsPage = new TacSimRigsPage(this, _uiFont);
            Dossier.Put(TacSimDossierPage.Rigs, RigsPage);
            SheetPage = new TacSimSheetPage(this, _uiFont);
            Dossier.Put(TacSimDossierPage.Sheet, SheetPage);
        }
    }
}
