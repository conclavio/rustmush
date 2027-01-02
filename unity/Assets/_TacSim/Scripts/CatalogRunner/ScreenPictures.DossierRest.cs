#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The character sheet: the pages `Rigs` and `Sheet`.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] DossierRestPictures() => new[]
        {
            Sheet("sheet-ground", "GROUND & ARENA RIGS", "GroundArena", "OOC SIMULATOR COMBAT RIG"),
            Sheet("unit-sections", "SHEET & CHASSIS", "RulesetAndUnit", "SECTIONS & FACETS"),
        };
    }
}
#endif
