#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The pictures of the frame around the helm.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] HelmPictures() => new[]
        {
            new ScreenPicture { Id = "space-bridge", Room = "underWay", Before = InSpace, At = "ShipHelmSeated", Words = "TAC STATUS", Go = Ways(Press("Take helm")) },
            new ScreenPicture
            {
                Id = "space-docking", Room = "underWay", Before = InSpace, At = "docking", Words = "6-DOF BOW COLLAR ALIGNMENT",
                Go = Ways(Press("Take helm"), stage => stage.Push("space.docking", ScreenStage.Fixture("space/space_docking.json"))),
            },
        };

        private static void InSpace(ScreenStage stage)
        {
            foreach (string name in new[] { "cockpit", "holotank" }) stage.Server.Frames[$"space.{name}"] = ScreenStage.Fixture($"space/space_{name}.json");
        }
    }
}
#endif
