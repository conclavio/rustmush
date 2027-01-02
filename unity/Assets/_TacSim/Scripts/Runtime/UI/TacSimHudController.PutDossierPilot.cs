using TacSim.Core;

namespace TacSim.UI
{
    /// <summary>The page `Pilot and look` of the dossier.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The figures of the bought packs, for the picture of the player in that page. The game sets it once they are loaded.</summary>
        internal TacSimAssetCatalog LookCatalog { get; set; }

        partial void PutDossierPilot() => Dossier.Put(TacSimDossierPage.Pilot, new TacSimPilotPage(this, Dossier, _uiFont, () => LookCatalog));
    }
}
