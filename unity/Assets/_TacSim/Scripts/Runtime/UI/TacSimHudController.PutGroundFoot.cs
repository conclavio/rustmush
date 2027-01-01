using TacSim.Character;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The foot of the ground: the slots of the rig, the line of what goes on, and the card of the drill.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>Why nothing can be sent, in the words of the line of the log, or null.</summary>
        internal string WhyTheGroundStands => WhyTheLineStays();

        private TacSimCameraRig _groundCamera;

        /// <summary>The camera of the ground aims lower while a card stands where the rig is.</summary>
        private void AimLower(bool on)
        {
            if (_groundCamera == null) _groundCamera = FindAnyObjectByType<TacSimCameraRig>();
            if (_groundCamera != null) _groundCamera.AimLower = on;
        }

        partial void PutGroundFoot()
        {
            Ground.Put(TacSimGroundPlace.Slots, new TacSimRigSlotsView(Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.GoesOn, new TacSimGoesOnView(this, Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.Drill, new TacSimDrillCard(Ground, _uiFont, AimLower));
        }
    }
}
