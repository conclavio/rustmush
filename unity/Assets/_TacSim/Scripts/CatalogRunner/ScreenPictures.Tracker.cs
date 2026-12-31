#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the tracker, the pill of a scene, and the badges on the deck map.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] TrackerPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "main-tracker-offer", At = "StationWalk", Words = "Maren Halvorsen offers a quest. It is optional.", Before = stage => Quests(stage),
                Go = Ways(stage => stage.StandIn("ceres_freeport", "room.c03_arrivals"), stage =>
                {
                    Quests(stage, offered: QuestFrames.Offer(QuestFrames.Tour, QuestFrames.Papers));
                    stage.Push("tacsim.quests", stage.Server.Frames["tacsim.quests"]);
                }),
            },
            new ScreenPicture
            {
                Id = "main-tracker-next-port", At = "StationWalk", Words = "Sail to Stickney Yards",
                Before = stage =>
                {
                    Quests(stage, done: 7);
                    // The ship has what the flight needs, so nothing has to be bought here first.
                    var hold = stage.Server.Frames["port.trade"]["ship"]["stowage"];
                    hold["stores_days"] = JsonNode.FromLong(40);
                    hold["tank_kg"] = JsonNode.FromLong(70_000);
                },
            },
            new ScreenPicture { Id = "main-tracker-finished", At = "StationWalk", Words = "The whole corridor is yours to chart.", Before = stage => Quests(stage, done: 8) },
            // The steps go away then, and the title stays. The badge of the Journal and the map still lead on.
            new ScreenPicture { Id = "main-tracker-small", At = "StationWalk", Words = "Someone at the next table", Before = stage => Quests(stage, done: 6, active: QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0)), Go = Ways(Named(TacSimTrackerPanel.SizeButton), Named(TacSimTrackerPanel.NextButton)) },
            // Of the four steps the license can be got anywhere, and the fuel is aboard.
            new ScreenPicture { Id = "main-map-steps", At = "StationWalk", Words = "Have at least 10 provisions aboard", Before = stage => Quests(stage, done: 2, active: QuestFrames.InHand(QuestFrames.Tour, QuestFrames.FitOut, 0, alsoMet: "buy_propellant")) },
        };

        /// <summary>The quests of a player who has done so many steps of the tour.</summary>
        private static void Quests(ScreenStage stage, int done = 0, JsonNode active = null, JsonNode offered = null) =>
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(active == null ? null : new[] { active }, offered == null ? null : new[] { offered }, QuestFrames.TourUpTo(done));
    }
}
#endif
