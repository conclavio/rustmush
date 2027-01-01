namespace TacSim.UI
{
    /// <summary>The pages of the helm for a ship that is away from its berth, or about to leave it.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutHelmVoyage()
        {
            var voyage = new TacSimHelmVoyage(this, () => _boundSpaceStage, _uiFont);
            foreach (var board in new[] { World.TacSimHelmBoard.Voyage, World.TacSimHelmBoard.Cleared, World.TacSimHelmBoard.Held, World.TacSimHelmBoard.Unknown }) Helm.Put(board, voyage);
            Helm.Put(World.TacSimHelmBoard.Stopped, new TacSimHelmStopped(this, () => _boundSpaceStage, _uiFont));
        }
    }
}
