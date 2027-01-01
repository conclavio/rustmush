#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the page Departure of the tab Sailing plan.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] DeparturePictures() => new[]
        {
            Sailing("sailing-route", TacSimSailingPage.Departure, null, "CORRIDOR PORT:", null),
            new ScreenPicture
            {
                Id = "sailing-under-way", Room = "underWay", At = "trade Sailing", Words = "CORRIDOR PORT:", Go = Ways(Press("Sailing plan")),
                Before = stage => stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth."),
            },
            Sailing("sailing-stopped", TacSimSailingPage.Departure, stage => stage.AtSea("port_fleet_stopped.json", "The Salt Moth is not at a berth."), "She can clear for no port from here.", null),
        };

        /// <summary>A page of the tab Sailing plan, which opens on the runs from here.</summary>
        private static ScreenPicture Sailing(string id, TacSimSailingPage page, Action<ScreenStage> before, string words, string top) => Trade(id, "Sailing", words, top, before, "TradeTab_Sailing", $"{TacSimSailingDesk.ViewsName}_{page}");
    }
}
#endif
