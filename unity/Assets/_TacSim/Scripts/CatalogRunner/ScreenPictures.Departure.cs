#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of the page Departure of the tab Sailing plan.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] DeparturePictures() => new[]
        {
            Sailing("sailing-route", null, "CORRIDOR PORT:", null),
            new ScreenPicture
            {
                Id = "sailing-under-way", Room = "underWay", At = "trade Sailing", Words = "Next due: nothing; the plan is done.", Go = Ways(Press("Sailing plan")),
                Before = stage => stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth."),
            },
            Sailing("sailing-stopped", stage => stage.AtSea("port_fleet_stopped.json", "The Salt Moth is not at a berth."), "She can clear for no port from here.", null),
        };

        private static ScreenPicture Sailing(string id, Action<ScreenStage> before, string words, string top) => Trade(id, "Sailing", words, top, before, "TradeTab_Sailing");
    }
}
#endif
