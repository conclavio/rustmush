using TacSim.Arena;

namespace TacSim.UI
{
    /// <summary>The screen of a machine in a fight, and the older parts that step back for it.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimFight Fight { get; private set; }

        internal OocArenaController ArenaStage => Overlays != null ? Overlays.BoundArena : null;
        /// <summary>The screen of a fight stands. A replay and the view of staff are no fight.</summary>
        internal bool IsFighting => Fight != null && Fight.IsShown;
        /// <summary>The player sits in a fight, also while the HUD is hidden. The numbers belong to the guns then and to nothing else.</summary>
        private bool IsInFight => Overlays != null && Overlays.IsArenaLiveCombatActive;
        /// <summary>A machine of the player has the quiet screen: a rig on the ground, or one in a fight.</summary>
        private bool HasMachine => IsOnGround || IsFighting;

        // Each part puts itself in, from a file of its own, with `Fight.Put`. They are called once, in this order, while the HUD is built.
        partial void PutFightLeft();
        partial void PutFightFoot();
        partial void PutFightRight();
        partial void PutFightCommand();

        private void BuildFight()
        {
            Fight = new TacSimFight(this, _hudRoot.transform);
            PutFightLeft();
            PutFightFoot();
            PutFightRight();
            PutFightCommand();
        }

        /// <summary>The fight has come or gone: every other part that would say the same steps back or comes back.</summary>
        internal void ShowFight()
        {
            QuestJournal?.StandOnGround(HasMachine);
            StepOldPartsBack();
            StandPlace();
        }

        /// <summary>In each frame.</summary>
        internal void FollowFight() => Fight?.Follow();

        private void ResetFight() => Fight?.Reset();
    }
}
