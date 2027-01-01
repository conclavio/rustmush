using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>The rigs of the player in `port.operations`: where each is, and its posture. The map of a site tells neither.</summary>
    public sealed partial class TacSimMissionOverlays
    {
        private readonly PortFeedPane _rigsFeed = new PortFeedPane(TacSimFieldDesk.OperationsFeed, "rigs");

        /// <summary>All rows, or null while nobody has said them.</summary>
        internal JsonNode RigRows => _rigsFeed.View("rigs").Data;
        /// <summary>The row of a rig, by its mark, or null.</summary>
        internal JsonNode RigRowOf(string mark) => TacSimFeedWords.Rows(RigRows).Find(row => row.Str("mark") == mark);
        internal void AskForRigsAgain() => _rigsFeed.Refresh();
    }
}
