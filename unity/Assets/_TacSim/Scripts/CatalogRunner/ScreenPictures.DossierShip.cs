#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The character sheet: the pages `Ship` and `Space fit`.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] DossierShipPictures() => new[]
        {
            Sheet("sheet-ship", "SHIP & CARGO", "ShipCargo", "ACTIVE SAILING PLAN & BERTH REGISTRY"),
            Sheet("sheet-space-fit", "SPACE TACTICAL FIT", "SpaceFit", "HELD LOCK / TARGET"),
            new ScreenPicture { Id = "coop-charter", At = "sheet ShipCargo", Words = "BUY HER OUT", Go = Ways(Named("Nav_Sheet"), Press("SHIP & CARGO")) },
        };
    }
}
#endif
