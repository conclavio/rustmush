#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of what the quest says over the Exchange, and the supplies for a trip.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] CallPictures() => new[]
        {
            // As the board has it: the player has picked 25, and the quest needs 5.
            Trade("trade-quest-lot", "Exchange", "Set the lot to 5", null, stage => Quests(stage, done: 2, active: QuestFrames.InHand(QuestFrames.Tour, QuestFrames.FitOut, 2, alsoMet: "buy_provisions")),
                "ExchangeShopBtn", "ExchangeShopBtn_port", "ExchangeLot_25"),
            Trade("trade-quest-ready", "Exchange", "ready to turn in to", null, stage => Quests(stage, done: 2, active: QuestFrames.InHand(QuestFrames.Tour, QuestFrames.FitOut, 4, isTakerHere: true))),
            Trade("trade-quest-works", "Exchange", "bring the rest of the metal ore to the works · 0 of 5 runs collected", null, stage => Quests(stage, done: 8, active: Milled())),
            new ScreenPicture
            {
                Id = "trade-top-up", At = "trade Exchange", Words = "Press again to send: buys 52 t of reaction mass and 10 crew-days of provisions for 2,180 cr",
                Go = Ways(stage => stage.Game.ExecutePlayerCommand(TacSimShops.TopUpFor("stickney")), _ => ScreenStage.AMoment(), Press("Top up for Stickney Yards")),
            },
        };
    }
}
#endif
