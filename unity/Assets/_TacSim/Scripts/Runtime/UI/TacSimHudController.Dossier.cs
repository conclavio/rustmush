namespace TacSim.UI
{
    /// <summary>The player's own character: the look, and the window about it.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The look of the player, which the login, the server and the window share.</summary>
        internal TacSimLookDraft Look { get; } = new TacSimLookDraft();
    }
}
