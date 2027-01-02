#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The character sheet: the page `Pilot and look`.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] DossierPilotPictures() => new[]
        {
            Sheet("sheet-pilot", null, "Pilot", "PILOT: Ann"),
            new ScreenPicture { Id = "avatar-hair", At = "sheet Pilot", Words = "HAIRSTYLE", Go = Ways(Named("Nav_Sheet")) },
        };
    }
}
#endif
