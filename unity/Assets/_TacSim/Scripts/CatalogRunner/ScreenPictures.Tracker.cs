#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of the tracker, the pill of a scene, and the badges on the deck map.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] TrackerPictures() => Array.Empty<ScreenPicture>();
    }
}
#endif
