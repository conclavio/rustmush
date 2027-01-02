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
            new ScreenPicture
            {
                Id = "kit-table", At = "StationWalk", Words = "Press again to send: buys 25 t of reaction mass",
                Go = Ways(KitTableBoard.Tables, stage =>
                {
                    ScreenStage.AMoment();
                    stage.Press("Buy 25");
                    stage.PressNamed(KitTableBoard.Shops);
                }),
            },
            new ScreenPicture
            {
                Id = "kit-chart", At = "StationWalk", Words = "Press again to send: leaves for Stickney Yards at once. 5 h 21 min",
                Go = Ways(KitChartBoard.Cards, stage =>
                {
                    ScreenStage.AMoment();
                    stage.PressNamed("kit:depart");
                }),
            },
            new ScreenPicture { Id = "kit-chart-reasons", At = "StationWalk", Words = KitChartBoard.Title, Go = Ways(KitChartBoard.Cards) },
            new ScreenPicture
            {
                Id = "kit-plan", At = "StationWalk", Words = "Press again to send: puts \"await every rig\" first", Go = Ways(KitPlanBoard.Orders, stage =>
                {
                    ScreenStage.AMoment();
                    stage.PressAct("4:up");
                }),
            },
            new ScreenPicture
            {
                Id = "kit-plan-cards", At = "StationWalk", Words = "Press again to send: takes her out now", Go = Ways(KitPlanBoard.Cards, stage =>
                {
                    ScreenStage.AMoment();
                    stage.PressNamed("kit:undock");
                }),
            },
            new ScreenPicture { Id = "kit-helm", At = "StationWalk", Words = "Sim bay: Hull wrecked", Go = Ways(KitHelmBoard.Helm) },
            new ScreenPicture
            {
                Id = "kit-desk", At = "StationWalk", Words = "Press again to send: orders unjam cannon and rearm cannon", Go = Ways(KitDeskBoard.Desk, stage =>
                {
                    ScreenStage.AMoment();
                    stage.PressAct("kit:order");
                }),
            },
            new ScreenPicture { Id = "kit-dossier", At = "StationWalk", Words = "And one thing more.", Go = Ways(KitDossierBoard.Dossier, KitDossierBoard.Focus, KitDossierBoard.Write) },
            new ScreenPicture { Id = "kit-ground", At = "StationWalk", Words = "Rig 1: Mining metal ore at J45, cycle 1 of 4", Go = Ways(KitGroundBoard.Ground) },
            new ScreenPicture { Id = "kit-fight", At = "StationWalk", Words = "Power is off. A thermal sight finds a cold machine only from close by.", Go = Ways(KitFightBoard.Fight) },
            new ScreenPicture { Id = "kit-table-long", At = "StationWalk", Words = KitTableBoard.LongTitle, Go = Ways(KitTableBoard.Long) },
        };
    }
}
#endif
