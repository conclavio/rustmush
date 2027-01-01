#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the orders at the works and of the Co-op yard.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] WorksOrdersPictures() => new[]
        {
            Works("trade-refit", "[CO-OP YARD]", "[CO-OP YARD]", null, "Co-op Yard"),
        };
    }
}
#endif
