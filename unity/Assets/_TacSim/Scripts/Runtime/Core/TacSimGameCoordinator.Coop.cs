using TacSim.UI;
using TacSim.World;

namespace TacSim.Core
{
    /// <summary>The desk of the Co-op charter: how it opens, and what the world knows of it.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private const string CoopDeskKey = "desk:coop";

        private void WireCoopDesk() => Hud.CoopDesk.Place = PlaceOfCoopDesk;

        private void OpenCoopDesk()
        {
            // The desk takes the place of the talk that leads to it.
            Hud?.CloseDetailModal();
            Hud?.CoopDesk.Open();
        }

        private TacSimCoopPlace PlaceOfCoopDesk()
        {
            var at = new TacSimCoopPlace();
            if (_isAboardShip || StationWorld == null) return at;
            var person = StationWorld.GetActiveRoomTargetables().Find(who => who.kind == InteractableKind.NpcActor && who.Desks.Exists(desk => desk != null && desk.commandOrKey == CoopDeskKey));
            if (person != null) (at.PersonId, at.PersonName) = (person.actorId, TacSimNearby.NameOf(person));
            if (TradeState != null && TradeState.IsShipDockedHere) at.HullHere = TradeState.ShipHullId;
            string berths = StationWorld.Pack?.GetBerthGalleryRoomEntry();
            if (string.IsNullOrEmpty(berths)) return at;
            var way = WayToRoom(berths);
            at.IsAtBerths = way.IsHere;
            if (!way.IsHere && way.Rooms is int rooms) (at.Walk, at.Rooms) = ($"{WalkToCommand} {berths}", rooms);
            return at;
        }
    }
}
