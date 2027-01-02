using TacSim.Character;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The foot of the ground: the slots of the rig, the line of what goes on, and the card of the drill.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>Why nothing can be sent, in the words of the line of the log, or null.</summary>
        internal string WhyTheGroundStands => WhyTheLineStays();

        partial void PutGroundFoot()
        {
            Ground.Put(TacSimGroundPlace.Slots, new TacSimRigSlotsView(Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.GoesOn, new TacSimGoesOnView(this, Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.Drill, new TacSimDrillCard(Ground, _uiFont));
        }
    }
}
