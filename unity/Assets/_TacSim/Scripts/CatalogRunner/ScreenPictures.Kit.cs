#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The pictures of the parts that all windows are made of.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] KitPictures() => new[]
        {
            new ScreenPicture { Id = "kit-buttons", At = "StationWalk", Words = KitBoard.Title, Go = Ways(KitBoard.Buttons) },
        };
    }
}
#endif
