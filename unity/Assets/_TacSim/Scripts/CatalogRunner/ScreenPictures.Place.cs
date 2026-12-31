#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>The pictures of the place, the clock and the map of the deck.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PlacePictures() => new[]
        {
            new ScreenPicture
            {
                Id = "main-no-ship", At = "StationWalk", Words = "No charter · no ship",
                Before = stage => stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null,
            },
            new ScreenPicture
            {
                Id = "main-deck-below", At = "StationWalk", Words = "Registry ↑", Before = OrderAtTheWorks,
                Go = Ways(stage => stage.StandIn("neighborhood.ceres_freeport", "room.c14_dockmaster")),
            },
            new ScreenPicture
            {
                Id = "main-deck-crowded", At = "StationWalk", Words = "Harbourmaster",
                Go = Ways(stage => stage.StandIn("neighborhood.stickney_yards", "room.p02_pressure")),
            },
        };
    }
}
#endif
