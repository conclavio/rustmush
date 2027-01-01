#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>The pictures of the helm of a ship under way.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] HelmVoyagePictures() => new[]
        {
            Approach("space-approach-site", "Ahuna Flank"),
            Approach("space-approach-port", "Stickney Yards"),
        };

        /// <summary>The view from outside the ship, at the end of her passage from Ceres.</summary>
        private static ScreenPicture Approach(string id, string port) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "ShipHelmSeated", Words = $"FINAL APPROACH (95%)  ·  {port}", Go = Ways(Press("Take helm")),
            Before = stage =>
            {
                OnTheFirstLeg(stage);
                var voyage = stage.Server.Frames["port.trade"]["ship"]["voyage"];
                voyage["destination"] = JsonNode.FromString(port);
                voyage["leg"] = voyage["legs"] = JsonNode.FromLong(1);
                voyage["progress_permille"] = JsonNode.FromLong(950);
                // So long that she comes no nearer while the picture is taken.
                voyage["eta_real_seconds"] = JsonNode.FromLong(3600);
            },
        };
    }
}
#endif
