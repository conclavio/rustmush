using TacSim.Surface;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The screen of a rig on the ground, and the older parts that step back for it.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimGround Ground { get; private set; }

        internal SurfaceMiningController SurfaceStage => Overlays != null ? Overlays.Surface : null;
        /// <summary>The quiet screen of the ground stands. Then the older one does not, in any frame.</summary>
        internal bool IsOnGround => Ground != null && Ground.IsShown;

        // Each part puts itself in, from a file of its own, with `Ground.Put`. They are called once, in this order, while the HUD is built.
        partial void PutGroundLeft();
        partial void PutGroundFoot();
        partial void PutGroundRight();
        partial void PutGroundCards();

        private void BuildGround()
        {
            Ground = new TacSimGround(this, _hudRoot.transform);
            PutGroundLeft();
            PutGroundFoot();
            PutGroundRight();
            PutGroundCards();
        }

        /// <summary>The ground has come or gone: every other part that would say the same steps back or comes back.</summary>
        internal void ShowGround()
        {
            QuestJournal?.StandOnGround(HasMachine);
            StepOldPartsBack();
            StandPlace();
        }

        /// <summary>In each frame.</summary>
        internal void FollowGround() => Ground?.Follow();

        private void ResetGround() => Ground?.Reset();
    }
}
