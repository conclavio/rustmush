namespace TacSim.UI
{
    /// <summary>The right column of the ground: the quest in one line, the rigs, what was read, and the hopper.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutGroundRight()
        {
            Ground.Put(TacSimGroundPlace.QuestLine, new TacSimQuestLine(this, Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.Chips, new TacSimRigChips(this, Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.Readings, new TacSimReadingsView(Ground, _uiFont));
            Ground.Put(TacSimGroundPlace.Hopper, new TacSimHopperCard(Ground, _uiFont));
        }
    }
}
