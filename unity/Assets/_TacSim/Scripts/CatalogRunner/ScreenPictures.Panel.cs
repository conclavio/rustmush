#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The pictures of the side panel itself, with a sample of each block.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PanelPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "kit-panel", At = "StationWalk", Words = "Press again to send: abandons A Return Load for Ceres.",
                Go = Ways(KitPanelBoard.Panels, stage =>
                {
                    ScreenStage.AMoment();
                    stage.Press(KitPanelBoard.Abandon);
                }),
            },
            new ScreenPicture
            {
                Id = "kit-panel-place", At = "question", Words = "Type a question below or choose a topic.",
                Go = Ways(stage => stage.Hud.QuestionPanel.Show(() => KitPanelBoard.Talk(isShort: true))),
            },
        };
    }
}
#endif
