using System.Collections.Generic;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>Which goods in the hold the quests of the player want, and where.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>What the open steps of all quests want of the goods in the hold, by the code of the good, with the port where it is sold.</summary>
        /// <param name="portHere">The port where the player trades now.</param>
        internal Dictionary<string, (TacSimHoldNote Note, string Port)> CargoOfTheQuests(string portHere) => new Dictionary<string, (TacSimHoldNote Note, string Port)>();
    }
}
