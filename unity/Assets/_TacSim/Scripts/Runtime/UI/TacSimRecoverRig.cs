namespace TacSim.UI
{
    /// <summary>
    /// The command that brings a rig home, for each button and hint that offers it (53a B-469). The journal reads from
    /// `tv.status` which rig is out, and the quest itself speaks of rig 1.
    /// </summary>
    public static class TacSimRecoverRig
    {
        /// <summary>The rig to bring home, or null while none is known to be out. Of several it is the lowest that can drive.</summary>
        public static int? Slot { get; internal set; }

        public static string Command => $"+tv/{Slot ?? 1} recover go";
    }
}
