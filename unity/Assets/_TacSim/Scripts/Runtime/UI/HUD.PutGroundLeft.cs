namespace TacSim.UI
{
    /// <summary>The left column of the ground: the header, the card of the picked rig and the map. The log stands under them, as everywhere.</summary>
    public sealed partial class TacSimHudController
    {
        partial void PutGroundLeft()
        {
            var header = new TacSimGroundHeader(this, () => _placeHeader.Again());
            _placeHeader.OnGround = () => header.Now;
            Ground.Put(TacSimGroundPlace.Header, header);
            Ground.Put(TacSimGroundPlace.RigCard, new TacSimRigCard(Ground, Ground.Into(TacSimGroundPlace.RigCard), _uiFont));
            Ground.Put(TacSimGroundPlace.Map, new TacSimGroundMapCard(this, Ground.Into(TacSimGroundPlace.Map), _uiFont));
            ShowPlaceOnGround(true);
        }
    }
}
