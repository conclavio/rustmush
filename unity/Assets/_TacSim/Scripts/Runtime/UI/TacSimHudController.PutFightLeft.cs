namespace TacSim.UI
{
    /// <summary>The left column of a fight: the header, the card of the own machine and the map. And the names over the scene, which have no card.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutFightLeft()
        {
            var header = new TacSimFightHeader(this, () => _placeHeader.Again(), new TacSimFightNames(this, _hudRoot.transform, _uiFont));
            _placeHeader.InFight = () => header.Now;
            Fight.Put(TacSimFightPlace.Header, header);
            Fight.Put(TacSimFightPlace.Unit, new TacSimUnitCard(Fight, Fight.Into(TacSimFightPlace.Unit), _uiFont));
            Fight.Put(TacSimFightPlace.Map, new TacSimFightMapCard(Fight, Fight.Into(TacSimFightPlace.Map), _uiFont));
        }
    }
}
