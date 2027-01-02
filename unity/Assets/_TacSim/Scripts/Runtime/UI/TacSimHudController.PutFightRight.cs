namespace TacSim.UI
{
    /// <summary>The right column of a fight: the match, the target with its row of acts, the contacts, and the own machine.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutFightRight()
        {
            Fight.Put(TacSimFightPlace.Match, new TacSimMatchCard(Fight, _uiFont));
            Fight.Put(TacSimFightPlace.Target, new TacSimFightTargetCard(Fight, _uiFont));
            Fight.Put(TacSimFightPlace.Contacts, new TacSimContactList(Fight, _uiFont));
            Fight.Put(TacSimFightPlace.Body, new TacSimBodyCard(Fight, _uiFont));
        }
    }
}
