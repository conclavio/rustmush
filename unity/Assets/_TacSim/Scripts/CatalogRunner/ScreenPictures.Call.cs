#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of what the quest says over the Exchange, and the supplies for a trip.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] CallPictures() => Array.Empty<ScreenPicture>();
    }
}
#endif
