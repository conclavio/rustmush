using System;
using TacSim.UI;

namespace TacSim.Core
{
    /// <summary>The map of the deck, and the way to the room of the quest.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private void SyncMinimapQuestObjective()
        {
            if (Hud?.Minimap == null) return;
            string stepTag = ResolveCompactQuestStepTag();
            if (Hud.QuestJournal != null &&
                Hud.QuestJournal.TryGetMinimapObjective(out string roomEntry, out bool isTurnIn, out bool hasOffer))
            {
                string minimapRoom = roomEntry;
                bool recoverRigFirst = !isTurnIn && Hud.QuestJournal.HasActiveStep6RigRecovery(out _);
                bool minimapTurnIn = isTurnIn;
                if (!_isAboardShip && StationWorld != null)
                {
                    bool needsOrigin = Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
                    bool needsExp = Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
                    if (StationWorld.TryResolveLocalQuestRoom(roomEntry, needsOrigin, needsExp, out string localRoom, out _))
                    {
                        if (!string.Equals(localRoom, roomEntry, StringComparison.OrdinalIgnoreCase))
                            minimapTurnIn = false;
                        minimapRoom = localRoom;
                    }
                }
                Hud.Minimap.SetQuestObjectiveRoom(minimapRoom, minimapTurnIn, hasOffer, stepTag, recoverRigFirst: recoverRigFirst);
                SyncStationQuestBreadcrumb(roomEntry);
            }
            else
            {
                Hud.Minimap.SetQuestObjectiveRoom(string.Empty, isTurnIn: false, currentRoomHasOffer: false, stepTag: stepTag, recoverRigFirst: false);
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

        /// <summary>The deck of the ship where the tracked quest goes on.</summary>
        private bool TryGetQuestCompartment(out string deck)
        {
            deck = string.Empty;
            bool dockingActive = SpaceStage != null && SpaceStage.IsDockingActive;
            bool hullWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
            bool underWay = TradeState != null && TradeState.IsVoyageUnderWay;
            bool settledPad = TradeState != null && TradeState.IsOnPad;
            string dockedPortSlug = (_hullIsDocked && !settledPad && !dockingActive && !hullWrecked && !underWay)
                ? (NormalizeCorridorPortSlug(_lastRoomView?.TacSim?.Port)
                   ?? NormalizeCorridorPortSlug(_lastRoomView?.TacSim?.PortEntry)
                   ?? NormalizeCorridorPortSlug(TradeState?.AboardDockedPortHint))
                : null;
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
            if (_isAboardShip)
            {
                if ((Player != null && Player.IsSeatedAtHelm) ||
                    ShipInterior == null ||
                    !TryGetQuestCompartment(out string shipTarget))
                {
                    Hud.Minimap?.SetQuestShipCompartment(string.Empty, stepTag, recoverRigFirst, oreHoldReady);
                    Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                    Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                    return;
                }
                Hud.Minimap?.SetQuestShipCompartment(shipTarget, stepTag, recoverRigFirst, oreHoldReady);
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
            Hud.Minimap?.SetQuestShipCompartment(string.Empty, stepTag, recoverRigFirst, oreHoldReady);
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
