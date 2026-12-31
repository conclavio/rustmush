#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of the hold on the Exchange, and the run that sells all of it.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] HoldPictures() => Array.Empty<ScreenPicture>();
    }
}
#endif
