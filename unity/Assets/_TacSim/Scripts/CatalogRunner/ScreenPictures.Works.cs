#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the catalog of the works and of the quote.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] WorksPictures() => new[]
        {
            Works("trade-works", "[WORKS & YARD]", "[WORKS & YARD]", null),
            Works("trade-works-quote", "What an order takes", "What an order takes", stage => stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json"), "QUOTE"),
        };
    }
}
#endif
