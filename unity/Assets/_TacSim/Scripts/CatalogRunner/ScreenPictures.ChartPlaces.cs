#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the ports and sites of the solar chart, and of the ground charts that open from it.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] ChartPlacesPictures() => new[]
        {
            new ScreenPicture { Id = "chart-sky", At = "chart", Words = "CORRIDOR DESTINATIONS", Go = Ways(Named("Nav_Map")) },
            new ScreenPicture { Id = "quarry-ground", At = "ground", Words = "PROSPECTING SITES", Go = Ways(Named("Nav_Map"), Press("GROUND [G]")) },
            new ScreenPicture
            {
                Id = "quarry-claims", At = "ground", Words = "The Registry at Ahuna Flank",
                Before = stage =>
                {
                    // The Registry of one site has that site alone.
                    var one = RecordedPortServer.Sample("port_operations.json");
                    foreach (string list in new[] { "rows", "sites" })
                    {
                        var ofSite = JsonNode.NewArray();
                        foreach (var row in one["claims"][list].AsArray().Where(row => row.Str("venue") == "ahuna")) ofSite.Add(row);
                        one["claims"][list] = ofSite;
                    }
                    stage.Server.Frames["port.operations site"] = one;
                },
                Go = Ways(Named("Nav_Map"), Press("GROUND [G]"), stage => stage.Hud.GroundChart.SelectSite("ahuna", string.Empty), Press("CLAIMS")),
            },
        };
    }
}
#endif
