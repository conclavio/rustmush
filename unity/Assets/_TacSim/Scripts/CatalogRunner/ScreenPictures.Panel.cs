#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of the side panel itself, with a sample of each block.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PanelPictures() => Array.Empty<ScreenPicture>();
    }
}
#endif
