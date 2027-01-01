#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The pictures of a rig on the ground: its card, the map and the view.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] GroundPictures() => new[]
        {
            new ScreenPicture { Id = "quarry-site", Room = "underWay", At = "PlanetarySurface", Words = "HOPPER:", Go = Ways(OnTheGround) },
        };

        private static void OnTheGround(ScreenStage stage) => stage.Push("site.map", ScreenStage.AroundTheRig("site/site_map.json"));
    }
}
#endif
