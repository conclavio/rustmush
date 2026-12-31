#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of For sale and Wanted, on the Exchange.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] SalePictures() => Array.Empty<ScreenPicture>();
    }
}
#endif
