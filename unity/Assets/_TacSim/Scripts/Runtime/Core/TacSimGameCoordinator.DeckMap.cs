using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Core
{
    /// <summary>The place in the header, the map of the deck, and the way to the room of the quest.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>What the header was made from.</summary>
        private (MushRoomView View, object Map, string Room, string Trouble) _shownPlace;
        private bool _placeIsShown;

        partial void FollowDeckMap(TacSimActiveStage stage)
        {
            Hud.StandPlace();
            if (!Hud.OnFoot) return;
            bool aboard = stage == TacSimActiveStage.ShipInteriorWalk;
            bool wrecked = aboard && SpaceStage != null && SpaceStage.IsHullWrecked;
            bool docking = aboard && !wrecked && SpaceStage != null && SpaceStage.IsDockingActive;
            Hud.DeckMap.SetPressable(Hud.WhyNothingGoes == null);
            string room;
            object map;
            if (aboard)
            {
                map = ShipInterior?.Template;
                room = ShipInterior?.ActiveCompartmentId;
                Hud.DeckMap.ShowShip(ShipInterior?.Template, room, _lastRoomView?.TacSim?.ClassWord, RigsInTheBay(),
                    wrecked ? TacSimDeckMap.Wreck : docking ? TacSimDeckMap.Docking : string.Empty);
            }
            else
            {
                // The room of the last port stays the active one of the world until a view names another, and the player can be somewhere else.
                bool known = !string.IsNullOrEmpty(_serverStationRoomEntry) && StationWorld != null;
                map = known ? StationWorld.Pack : null;
                room = known ? StationWorld.ActiveRoomEntryId : null;
                Hud.DeckMap.ShowStation((AtlasNeighborhoodPack)map, room);
            }

            var place = (_lastRoomView, map, room, wrecked ? TacSimPlaceLine.Wrecked : docking ? TacSimPlaceLine.Docking : string.Empty);
            if (_placeIsShown && place.Equals(_shownPlace)) return;
            _placeIsShown = true;
            _shownPlace = place;
            Hud.ShowPlace(
                _lastRoomView == null ? default
                : aboard ? TacSimPlaceLine.OnShip(_lastRoomView, CompartmentName(room), place.Item4)
                : map != null ? TacSimPlaceLine.Ashore(_lastRoomView, StationWorld.Pack, room)
                : TacSimPlaceLine.Elsewhere(_lastRoomView));
        }

        private int RigsInTheBay()
        {
            int count = 0;
            if (TradeState != null && TradeState.Rigs.IsKnown)
                foreach (var rig in TradeState.Rigs.Rigs)
                    if (rig.InBay) count++;
            return count;
        }

        private string CompartmentName(string id)
        {
            var hull = ShipInterior?.Template;
            return hull != null && id != null && hull.Compartments.TryGetValue(id, out var room) ? AtlasFloorPlan.NameOf(hull, room) : string.Empty;
        }

        /// <summary>Told to the map in each frame, so it is used again.</summary>
        private readonly List<DeckStep> _deckSteps = new List<DeckStep>();

        private void SyncMinimapQuestObjective()
        {
            if (Hud?.Minimap == null) return;
            _deckSteps.Clear();
            if (!_isAboardShip) Hud.QuestJournal?.DeckStepsInto(_deckSteps);
            Hud.DeckMap.SetSteps(_deckSteps);
            if (Hud.QuestJournal != null &&
                Hud.QuestJournal.TryGetMinimapObjective(out string roomEntry, out _, out bool hasOffer))
            {
                string marked = roomEntry;
                if (!_isAboardShip && StationWorld != null)
                {
                    bool needsOrigin = Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
                    bool needsExp = Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
                    if (StationWorld.TryResolveLocalQuestRoom(roomEntry, needsOrigin, needsExp, out string localRoom, out _))
                        marked = localRoom;
                    // Somebody in this room has a quest, and no other one is followed.
                    if (string.IsNullOrEmpty(marked) && hasOffer) marked = _serverStationRoomEntry;
                }
                // The server names a room for a license and for a landing site too, and there is nothing to do there.
                if (!_isAboardShip) Hud.DeckMap.SetQuest(marked == roomEntry && Hud.QuestJournal.HasNoRoomFor(marked) ? string.Empty : marked);
                SyncStationQuestBreadcrumb(roomEntry);
            }
            else
            {
                if (!_isAboardShip) Hud.DeckMap.SetQuest(string.Empty);
                SyncStationQuestBreadcrumb(string.Empty);
            }
        }

        private string ResolveCompactQuestStepTag()
        {
            if (Hud?.QuestJournal == null) return string.Empty;
            var tracked = Hud.QuestJournal.GetTrackedActiveQuest();
            int step = tracked != null ? TacSimQuestJournal.GuidedStepNumber(tracked.Key) : 0;
            if (step <= 0 && Hud.QuestJournal.TryGetNextGuidedOffer(out var nextOffer))
                step = nextOffer.Step;
            return TacSimQuestJournal.StepOf(step);
        }

        /// <summary>She lies at a berth, and the rooms of the port are behind her airlock.</summary>
        private bool CanStepAshore => _hullIsDocked && (SpaceStage == null || !SpaceStage.IsDockingActive && !SpaceStage.IsHullWrecked) &&
            (TradeState == null || !TradeState.IsOnPad && !TradeState.IsVoyageUnderWay);

        /// <summary>The port of the ship where the player is, by its id: as the room says it, and else as the feed of the port does.</summary>
        private string PortOfTheBerth => NormalizeCorridorPortSlug(_lastRoomView?.TacSim?.Port)
            ?? NormalizeCorridorPortSlug(_lastRoomView?.TacSim?.PortEntry)
            ?? NormalizeCorridorPortSlug(TradeState?.AboardDockedPortHint);

        /// <summary>Draws the way that a window of the quests asks for (<see cref="TacSimQuestJournal.OnWayfinderRoomRequested"/>).</summary>
        /// <param name="isObjective">It is the next place of the tracked quest. Only such a way can begin with a flight, or with goods to buy here.</param>
        private void ShowWayOfQuest(string room, bool isObjective)
        {
            if (_isAboardShip)
            {
                if (ShipInterior == null) return;
                string deck = null;
                // The rooms of a station are not on a route aboard, so the way there begins with the deck that leads to them.
                if (isObjective)
                {
                    if (!TryGetQuestCompartment(out deck)) return;
                }
                else if (ShipInterior.Template != null && ShipInterior.Template.Compartments.ContainsKey(room)) deck = room;
                else if (CanStepAshore) deck = "airlock";
                if (deck == null) SayNoWayOnFoot(room);
                else if (deck == "airlock" && ShipInterior.ActiveCompartmentId == deck)
                    Hud.AppendLogLine(TacSimLogLine.OnTheWay("You are at the airlock. Step ashore, and the way goes on from there."));
                else PlotShipWayfinderRoute(deck, autoWalk: false, isQuestObjective: true);
                return;
            }
            string resolvedRoom = room;
            if (StationWorld != null)
            {
                bool needsOrigin = isObjective && Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
                bool needsExp = isObjective && Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
                if (StationWorld.TryResolveLocalQuestRoom(room, needsOrigin, needsExp, out string localRoom, out _))
                    resolvedRoom = localRoom;
            }
            if (!string.IsNullOrEmpty(resolvedRoom))
                PlotStationWayfinderRoute(resolvedRoom, autoWalk: false, isQuestObjective: true);
        }

        /// <summary>The deck of the ship where the tracked quest goes on.</summary>
        private bool TryGetQuestCompartment(out string deck)
        {
            deck = string.Empty;
            bool dockingActive = SpaceStage != null && SpaceStage.IsDockingActive;
            bool hullWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
            bool settledPad = TradeState != null && TradeState.IsOnPad;
            string dockedPortSlug = CanStepAshore ? PortOfTheBerth : null;
            return !dockingActive && !hullWrecked && Hud?.QuestJournal != null &&
                   Hud.QuestJournal.TryGetActiveShipTargetCompartment(dockedPortSlug, out deck, settledPad: settledPad);
        }

        private void SyncStationQuestBreadcrumb(string targetRoomEntry)
        {
            if (Hud == null) return;
            string stepTag = ResolveCompactQuestStepTag();
            bool recoverRigFirst = false;
            bool oreHoldReady = false;
            var trackedForMinimap = Hud.QuestJournal?.GetTrackedActiveQuest();
            if (trackedForMinimap != null &&
                Hud.QuestJournal.TryGetQuestHoldReadinessSummary(trackedForMinimap, out string holdSummary, out _))
            {
                recoverRigFirst = holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                oreHoldReady = holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);
            }
            Hud.Minimap?.SetQuestStep(stepTag, recoverRigFirst, oreHoldReady);
            if (_isAboardShip)
            {
                if ((Player != null && Player.IsSeatedAtHelm) ||
                    ShipInterior == null ||
                    !TryGetQuestCompartment(out string shipTarget))
                {
                    Hud.DeckMap.SetQuest(string.Empty);
                    Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                    Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                    return;
                }
                Hud.DeckMap.SetQuest(ShipInterior.Template != null ? ShipInterior.QuestCompartmentOf(shipTarget) : string.Empty);
                string currentComp = !string.IsNullOrEmpty(ShipInterior.ActiveCompartmentId)
                    ? ShipInterior.ActiveCompartmentId
                    : _serverShipCompartment;
                if (ShipInterior.TryGetNextQuestCompartmentBreadcrumb(
                        currentComp,
                        shipTarget,
                        out _,
                        out string nextCompName,
                        out string nextShipCmd,
                        out int shipHops))
                {
                    ShowQuestRoute(nextCompName, nextShipCmd, shipHops, currentComp, ShipInterior.QuestCompartmentOf(shipTarget));
                }
                else
                {
                    Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                    Hud.QuestJournal.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                }
                return;
            }
            bool needsShipExpedition = Hud.QuestJournal != null && Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
            if (StationWorld == null || (string.IsNullOrEmpty(targetRoomEntry) && !needsShipExpedition))
            {
                Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                return;
            }
            string currentRoom = !string.IsNullOrEmpty(StationWorld.ActiveRoomEntryId)
                ? StationWorld.ActiveRoomEntryId
                : _serverStationRoomEntry;
            bool needsOriginExchange = Hud.QuestJournal != null && Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
            if (StationWorld.TryGetNextQuestExitBreadcrumb(
                    currentRoom,
                    targetRoomEntry,
                    out _,
                    out string nextRoomName,
                    out string nextCmd,
                    out int hops,
                    needsOriginExchangeFirst: needsOriginExchange,
                    needsShipExpedition: needsShipExpedition))
            {
                StationWorld.TryResolveLocalQuestRoom(targetRoomEntry, needsOriginExchange, needsShipExpedition, out string goalRoom, out _);
                ShowQuestRoute(nextRoomName, nextCmd, hops, currentRoom, goalRoom);
            }
            else
            {
                Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
            }
        }
    }
}
