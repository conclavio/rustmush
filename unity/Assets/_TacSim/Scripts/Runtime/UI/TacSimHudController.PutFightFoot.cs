namespace TacSim.UI
{
    /// <summary>The foot of a fight: the slots, the strip of the drive with its lists, and the line of alerts.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutFightFoot()
        {
            Fight.Put(TacSimFightPlace.Slots, new TacSimFightSlotsView(this, Fight, _uiFont));
            Fight.Put(TacSimFightPlace.Drive, new TacSimDriveStrip(Fight, _uiFont));
            Fight.Put(TacSimFightPlace.Alert, new TacSimAlertLine(this, Fight, _uiFont));
        }
    }
}
