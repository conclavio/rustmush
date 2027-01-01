using System;
using TacSim.Character;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>The seat at the helm: taking it, leaving it, and what its parts say.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>What the frames say of the ship while the player sits at the helm.</summary>
        private void SyncHelmFrames()
        {
            bool ownSpaceWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
            bool ownSpaceDocking = !ownSpaceWrecked && SpaceStage != null && SpaceStage.IsDockingActive;
            float throttleFrac = (!ownSpaceWrecked && !ownSpaceDocking && SpaceStage != null) ? Mathf.Clamp01(SpaceStage.ThrottlePermille / 1000f) : 0f;
            int tank = TradeState != null ? TradeState.TankTonnes : 0;
            int tankCap = TradeState != null ? Mathf.Max(1, TradeState.TankLimitTonnes) : 80;
            string emcon = SpaceStage != null ? SpaceStage.EmconPosture.ToUpperInvariant() : "STD";
            bool hasVoyage = TradeState != null && TradeState.HasPassage;
            bool tellsWhere = TradeState != null && TradeState.IsAwayOrCleared;
            var where = TradeState != null ? TacSimVoyageStrip.Words(TradeState, Time.unscaledTime) : (Place: string.Empty, Arrival: string.Empty);
            string vitalsTag = (!hasVoyage && SpaceStage != null && SpaceStage.HasHullVitals)
                ? $" | HULL {SpaceStage.HullIntegrityPct}%{(SpaceStage.HasDeltaV ? $" · dV {SpaceStage.DeltaVMps}" : string.Empty)}"
                : string.Empty;
            string orbSub = ownSpaceWrecked
                ? "HULL WRECKED | SYSTEMS OFFLINE"
                : (ownSpaceDocking
                    ? $"6-DOF DOCKING{vitalsTag}"
                    : (tellsWhere
                        ? where.Place
                        : $"EMCON {emcon}{vitalsTag}"));
            int contactsCount = SpaceStage?.RadarBlips?.Count ?? 0;
            string contacts = $"CONTACTS: {contactsCount} | [M] CHART";
            string orbFooter = ownSpaceWrecked
                ? "HULL WRECKED | SENSORS OFFLINE"
                : where.Arrival.Length == 0 ? contacts
                : contactsCount > 0 ? $"{where.Arrival} | TGT:{contactsCount}"
                : where.Arrival;
            bool isOrbitalCam = CameraRig != null &&
                (CameraRig.Mode == CameraRigMode.OrbitalExterior || CameraRig.Mode == CameraRigMode.OrbitalTacticalHigh);
            Hud.UpdateVoyageTransitBar(TradeState, isOrbitalCam, Time.unscaledTime, SpaceStage);
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            ShipInterior?.ApplyVoyageTransitToHolotank(
                hasVoyage,
                TradeState?.VoyageOrigin,
                TradeState?.VoyageDestination,
                hasVoyage ? TradeState.GetVoyageProgress01() : 0f,
                TradeState?.VoyageFlight);
            if (hasVoyage && TradeState.IsOnPassage && SpaceStage != null)
                SpaceStage.SetOrbitalTransitCruise(true, TradeState.VoyageDestination, TradeState.GetVoyageProgress01(), TradeState.VoyageOrigin, TradeState.VoyageFlight);
            // A ship that stopped, or left the lane, burns for no port any more. A departure is played to its end.
            else if (SpaceStage != null && SpaceStage.IsInOrbitalCruiseMode && !SpaceStage.IsDepartureSequenceActive)
                SpaceStage.SetOrbitalTransitCruise(false, string.Empty, 0f);
            string orbBaseTitle = !string.IsNullOrEmpty(HullBadge)
                ? HullBadge
                : "HELM ACTIVE";
            float displayDriveFrac = throttleFrac;
            string displayDriveLabel = $"TORCH {Mathf.RoundToInt(throttleFrac * 100f)}%";
            if (TradeState != null && TradeState.IsOnPassage && !ownSpaceWrecked && !ownSpaceDocking)
            {
                SpaceFlightController.ComputeFlipBurnTelemetry(
                    false,
                    TradeState.GetVoyageProgress01(),
                    out var hudBurnPhase,
                    out _,
                    out float hudPlumeMul,
                    TradeState.VoyageFlight);
                displayDriveFrac = Mathf.Clamp01(hudPlumeMul);
                displayDriveLabel = SpaceFlightController.FormatOrbitalBurnPhaseTag(hudBurnPhase);
            }
            Hud.UnitFrames.UpdatePlayerFrame(
                ownSpaceWrecked ? "WRECK" : (ownSpaceDocking ? "DOCK" : "ORB"),
                ownSpaceWrecked ? new Color(0.66f, 0.14f, 0.12f, 0.96f) : new Color(0.18f, 0.34f, 0.64f, 0.96f),
                ownSpaceWrecked ? $"{orbBaseTitle} [WRECK]" : orbBaseTitle,
                orbSub,
                ownSpaceWrecked ? 0f : displayDriveFrac,
                ownSpaceWrecked ? "DRIVE OFFLINE" : (ownSpaceDocking ? "RCS DOCKING" : displayDriveLabel),
                ownSpaceWrecked ? new Color(0.76f, 0.18f, 0.16f, 0.95f) : new Color(0.92f, 0.48f, 0.16f, 0.95f),
                tank / (float)tankCap,
                $"REACTION {tank}/{tankCap} t",
                new Color(0.24f, 0.72f, 0.94f, 0.95f),
                orbFooter);

            // On a voyage and at a berth there is nothing to lock on to. What is in tow stands on the panel.
            if (Hud.HelmState.IsQuiet)
            {
                Hud.UnitFrames.ClearTarget();
                return;
            }
            if (SpaceStage != null && SpaceStage.IsDockingActive && SpaceStage.ActiveDockingSession != null)
            {
                var dock = SpaceStage.ActiveDockingSession;
                var gates = dock.EvaluateGates();
                bool closureDanger = dock.VzMmps > DockingClientSession.GateClosureMaxMmps;
                string dockTitle = !string.IsNullOrEmpty(dock.TargetLabel) ? dock.TargetLabel : "DOCKING PORT";
                string dockSub = ownSpaceWrecked
                    ? $"Z {dock.DzMm}mm · RCS OFFLINE"
                    : $"Z {dock.DzMm}mm · Clos {dock.VzMmps}mm/s{(closureDanger ? " · OVER-SPEED!" : string.Empty)}";
                string dockBar = ownSpaceWrecked
                    ? "HULL WRECKED · RCS OFFLINE"
                    : (gates.AllGreen ? "5/5 CAPTURE READY" : $"{gates.GreenCount}/5 GATES");
                Color dockBadgeCol = (ownSpaceWrecked || closureDanger)
                    ? new Color(0.76f, 0.20f, 0.18f, 0.96f)
                    : (gates.AllGreen ? new Color(0.14f, 0.56f, 0.36f, 0.96f) : new Color(0.16f, 0.44f, 0.64f, 0.96f));
                Color dockBarCol = (ownSpaceWrecked || closureDanger)
                    ? new Color(0.92f, 0.28f, 0.24f, 0.95f)
                    : (gates.AllGreen ? new Color(0.22f, 0.88f, 0.52f, 0.95f) : new Color(0.28f, 0.78f, 0.96f, 0.95f));
                Hud.UnitFrames.SetTarget(
                    "DOCK",
                    dockBadgeCol,
                    dockTitle,
                    dockSub,
                    ownSpaceWrecked ? 0f : gates.GreenCount / 5f,
                    dockBar,
                    dockBarCol,
                    "BRAKE",
                    () => SpaceStage.TriggerDockingBrakePulse(),
                    ownSpaceWrecked ? "RCS OFF" : (dock.DampenersOn ? "DAMP ON" : "DAMP OFF"),
                    () => SpaceStage.TriggerDockingDampenerToggle(),
                    "ABORT",
                    () => SpaceStage.TriggerDockingAbort());
                var session = SpaceStage.OrderGate("+helm/dock abort");
                Hud.UnitFrames.ShowTargetOrders(SpaceStage,
                    (session, dock.VzMmps > 0), (session, true), (session, !SpaceStage.IsDockingTapeWithServer));
            }
            else if (SpaceStage?.ActiveLock != null && !string.IsNullOrEmpty(SpaceStage.ActiveLock.ShipId))
            {
                var lk = SpaceStage.ActiveLock;
                double rangeKm = lk.RangeM / 1000.0;
                bool spaceWrecked = ownSpaceWrecked;
                bool lockedNonThreat = SpaceStage.IsLockedContactDerelictOrFriendly(out bool lockedIsDerelict);
                bool lockedIsNeutral = lockedNonThreat && !lockedIsDerelict && SpaceStage.IsLockedContactNeutral();
                bool lockedIsFriendly = lockedNonThreat && !lockedIsDerelict && !lockedIsNeutral;
                bool inPdc = !spaceWrecked && !lockedNonThreat && SpaceStage.PdcRangeKm > 0.0 && lk.RangeM <= SpaceStage.PdcRangeKm * 1000.0;
                string pdcPart = inPdc ? " · [IN PDC]" : string.Empty;
                string closePart = SpaceStage.TryGetLockedContactClosingSpeedMps(out int closeMps) && closeMps != 0
                    ? (closeMps > 0 ? $" · +{closeMps}m/s" : $" · {closeMps}m/s")
                    : string.Empty;
                bool safeMatchToken = MushProtocol.TryValidateSafeCommandToken(lk.ShipId, out string safeMatchId, maxLen: 48);
                bool lockedIsTowed = lockedIsDerelict && SpaceStage.IsTowedContact(lk.ShipId);
                string tgtCrest = lockedIsDerelict ? "HULK" : (lockedIsFriendly ? "ALLY" : (lockedIsNeutral ? "NEUT" : "LOCK"));
                Color tgtCrestCol = lockedIsDerelict
                    ? new Color(0.14f, 0.56f, 0.42f, 0.96f)
                    : (lockedIsFriendly
                        ? new Color(0.16f, 0.48f, 0.72f, 0.96f)
                        : (lockedIsNeutral
                            ? new Color(0.32f, 0.48f, 0.58f, 0.96f)
                            : new Color(0.72f, 0.22f, 0.18f, 0.96f)));
                string tgtSubRole = spaceWrecked
                    ? "OFFLINE"
                    : (lockedIsDerelict ? "SALVAGE" : (lockedIsFriendly ? "FRIENDLY" : (lockedIsNeutral ? "NEUTRAL" : lk.Facet.ToUpperInvariant())));
                string tgtBarTxt = spaceWrecked
                    ? "HULL WRECKED"
                    : (lockedIsDerelict
                        ? (lockedIsTowed ? "TOWING HULK" : "SALVAGE HULK")
                        : (lockedIsFriendly ? "FRIENDLY SHIP" : (lockedIsNeutral ? "NEUTRAL SHIP" : $"LOCKED ({lk.Facet.ToUpperInvariant()})")));
                Color tgtBarCol = spaceWrecked
                    ? new Color(0.76f, 0.18f, 0.16f, 0.95f)
                    : (lockedIsDerelict
                        ? new Color(0.22f, 0.86f, 0.62f, 0.95f)
                        : (lockedIsFriendly
                            ? new Color(0.24f, 0.72f, 0.94f, 0.95f)
                            : (lockedIsNeutral
                                ? new Color(0.56f, 0.72f, 0.84f, 0.95f)
                                : new Color(0.88f, 0.32f, 0.24f, 0.95f))));
                string act1Label = lockedIsDerelict
                    ? (lockedIsTowed ? "RELEASE" : "TOW")
                    : ((lockedIsFriendly || lockedIsNeutral) ? "HAIL" : "BEAM");
                string safeLock = safeMatchToken ? " " + safeMatchId : string.Empty;
                string act1 = lockedIsDerelict
                    ? (lockedIsTowed ? "+helm/tow release" : "+helm/tow" + safeLock)
                    : ((lockedIsFriendly || lockedIsNeutral) ? "+tac/hail" : "+tac/beam") + safeLock;
                string act3 = (lockedIsDerelict ? "+helm/approach" : "+tac/hail") + safeLock;
                Hud.UnitFrames.SetTarget(
                    tgtCrest,
                    tgtCrestCol,
                    string.IsNullOrEmpty(lk.Label) ? lk.ShipId : lk.Label,
                    $"{rangeKm:0.0} km | {tgtSubRole}{pdcPart}{closePart}",
                    spaceWrecked ? 0f : 1.0f,
                    tgtBarTxt,
                    tgtBarCol,
                    act1Label,
                    () => GivePanelCommand(act1),
                    "SCAN",
                    () => GivePanelCommand("+tac/scan"),
                    lockedIsDerelict ? "APPROACH" : "HAIL",
                    () => GivePanelCommand(act3));
                Hud.UnitFrames.ShowTargetOrders(SpaceStage,
                    (lockedIsDerelict && !lockedIsTowed ? SpaceStage.TowGate(lk.ShipId) : SpaceStage.OrderGate(act1), true),
                    (SpaceStage.OrderGate("+tac/scan"), true),
                    (SpaceStage.OrderGate(act3), true));
            }
            else if (!string.IsNullOrEmpty(SpaceStage?.SelectedRockId))
            {
                string rk = SpaceStage.SelectedRockId;
                bool spaceWrecked = ownSpaceWrecked;
                Hud.UnitFrames.SetTarget(
                    "ROCK",
                    new Color(0.56f, 0.42f, 0.14f, 0.96f),
                    $"ASTEROID {rk}",
                    "Zero-G Ore Pocket",
                    spaceWrecked ? 0f : 1f,
                    spaceWrecked ? "HULL WRECKED" : "MINING TARGET",
                    spaceWrecked ? new Color(0.76f, 0.18f, 0.16f, 0.95f) : new Color(0.86f, 0.66f, 0.22f, 0.95f),
                    "MATCH VEL",
                    () => GivePanelCommand($"+helm/match {rk}"),
                    "LASER",
                    () => ExecutePlayerCommand("space:mine_laser"));
                Hud.UnitFrames.ShowTargetOrders(SpaceStage,
                    (SpaceStage.OrderGate("+helm/match"), true), (SpaceStage.OrderGate("+mine/laser"), true));
            }
            else
            {
                Hud.UnitFrames.ClearTarget();
            }
        }

        /// <summary>
        /// Before every part that asks which helm stands. The header on foot and the chart count the time that is left as well, so an encounter stops the
        /// clock for everybody aboard. Ashore no frame of the cockpit comes.
        /// </summary>
        private void FollowHelm()
        {
            TradeState?.HoldVoyageClock(SpaceStage != null && SpaceStage.FlightMode == "bubble");
            bool wasQuiet = Hud.HelmState.IsQuiet;
            Hud.FollowHelmState();
            if (wasQuiet != Hud.HelmState.IsQuiet) RefreshBridgeHoloControlsStrip();
            if (!Hud.HelmState.IsQuiet) return;
            ShowPlaceAtHelm();
            Hud.HoloTable = ShipInterior != null ? ShipInterior.ActiveHoloMode : BridgeHoloMode.Auto;
            Hud.IsBridgeViewed = CameraRig != null && CameraRig.Mode == CameraRigMode.ShipBridgeHolo;
        }

        /// <summary>The header at the quiet helm. The seat is on the bridge, wherever the server has the player.</summary>
        private void ShowPlaceAtHelm()
        {
            var place = (_lastRoomView, (object)ShipInterior?.Template, "bridge", string.Empty);
            if (_placeIsShown && place.Equals(_shownPlace)) return;
            (_placeIsShown, _shownPlace) = (true, place);
            string bridge = CompartmentName("bridge");
            Hud.ShowPlace(_lastRoomView == null ? default : TacSimPlaceLine.OnShip(_lastRoomView, bridge.Length > 0 ? bridge : "Bridge"));
        }

        /// <summary>What the holotank shows, by the three words of `Ops`. <c>ui:cycle_holo</c> steps through the same.</summary>
        private bool TurnsBridgeHoloTable(string command)
        {
            BridgeHoloMode mode;
            switch (command)
            {
                case "ui:holo_auto": mode = BridgeHoloMode.Auto; break;
                case "ui:holo_solar": mode = BridgeHoloMode.SolarSystem; break;
                case "ui:holo_local": mode = BridgeHoloMode.LocalBubble; break;
                default: return false;
            }
            if (ShipInterior != null)
            {
                ShipInterior.SetHoloDisplayMode(mode);
                TellBridgeHoloTable(mode);
            }
            RefreshBridgeHoloControlsStrip();
            return true;
        }

        private void CycleBridgeHoloTableMode()
        {
            if (ShipInterior != null) TellBridgeHoloTable(ShipInterior.CycleHoloDisplayMode());
        }

        private void TellBridgeHoloTable(BridgeHoloMode mode)
        {
            if (Audio != null) Audio.PlayUiClick();
            string shortLbl = mode == BridgeHoloMode.SolarSystem
                ? "HOLO: SOLAR"
                : (mode == BridgeHoloMode.LocalBubble ? "HOLO: LOCAL" : "HOLO: AUTO");
            Hud?.UpdateBridgeHoloModeLabel(shortLbl);
            if (Hud != null) Hud.HoloTable = mode;
            Hud?.FloatingCallouts?.ShowCallout($"BRIDGE HOLO-TABLE: {shortLbl}", new Color(0.38f, 0.92f, 1f, 1f), 1.5f);
        }

        private void SitAtBridgeHelm()
        {
            Player.IsSeatedAtHelm = true;
            Hud?.SetFocusedInteractable(null);
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            TakeStage();
            if (ShipInterior.HelmSeatStandSpot != null)
                Player.TeleportTo(ShipInterior.HelmSeatStandSpot.position, 0f);

            bool underWay = !_hullIsDocked;
            CameraRigMode targetCam = (underWay && !_playerChoseBridgeInteriorForCurrentVoyage)
                ? CameraRigMode.OrbitalExterior
                : CameraRigMode.ShipBridgeHolo;
            if (TradeState != null && TradeState.IsOnPassage && SpaceStage != null && !SpaceStage.IsInOrbitalCruiseMode)
            {
                SpaceStage.SetOrbitalTransitCruise(true, TradeState.VoyageDestination, TradeState.GetVoyageProgress01(), TradeState.VoyageOrigin, TradeState.VoyageFlight);
            }
            if (CameraRig != null)
            {
                CameraRig.AmbientOrbitalDriftEnabled = underWay && targetCam == CameraRigMode.OrbitalExterior;
                CameraRig.SetMode(targetCam);
            }
            _stageDirector?.ApplySoundscapeForCamera(targetCam, isAboardShip: true);
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            Hud.UpdateVoyageTransitBar(TradeState, targetCam == CameraRigMode.OrbitalExterior || targetCam == CameraRigMode.OrbitalTacticalHigh, Time.unscaledTime, SpaceStage);
            Hud.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);

            // Whoever may not assign the stations keeps the one they hold.
            const string takeCommand = "+helm/station command";
            if (_ws != null && _ws.IsConnected && (!SpaceStage.HasOrderFrame || SpaceStage.OrderGate(takeCommand).Interactable))
                _ws.SendLine(takeCommand);
        }

        /// <summary>The HUD knows of the seat at once, and not only with the next frame: its parts are drawn in this one.</summary>
        private void TakeStage()
        {
            if (Hud == null) return;
            Hud.Stage = ActiveStage;
            Hud.FollowHelmState();
        }

        private void StandFromHelm()
        {
            SpaceStage.StopDockingSession();
            Player.IsSeatedAtHelm = false;
            string activeComp = !string.IsNullOrEmpty(_serverShipCompartment)
                ? _serverShipCompartment
                : (ShipInterior != null && !string.IsNullOrEmpty(ShipInterior.ActiveCompartmentId)
                    ? ShipInterior.ActiveCompartmentId
                    : "bridge");
            if (string.Equals(activeComp, "bridge", StringComparison.OrdinalIgnoreCase))
            {
                if (ShipInterior != null && ShipInterior.HelmDismountSpot != null)
                    Player.TeleportTo(ShipInterior.HelmDismountSpot.position, -30f);
            }
            else if (ShipInterior != null && Player != null)
            {
                string physComp = ShipInterior.TryFindContainingCompartment(Player.transform.position, activeComp, hysteresisM: 0.35f);
                if (!string.Equals(physComp, activeComp, StringComparison.OrdinalIgnoreCase))
                    Player.TeleportTo(ShipInterior.GetCompartmentSpawnWorldPos(activeComp), 180f);
            }
            if (CameraRig != null) CameraRig.AmbientOrbitalDriftEnabled = false;
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            TakeStage();
            CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
            _stageDirector?.ApplySoundscapeForCamera(CameraRigMode.ThirdPersonWalk, isAboardShip: true);
            Hud.RefreshContextualQuickActions($"interior:{activeComp}", isSeatedAtHelm: false);
        }

        private void RefreshBridgeHoloControlsStrip()
        {
            if (Hud == null) return;
            bool showHoloStrip = Player != null &&
                                 Player.IsSeatedAtHelm &&
                                 CameraRig != null &&
                                 CameraRig.Mode == CameraRigMode.ShipBridgeHolo;
            float zoomFactor = CameraRig != null ? CameraRig.BridgeHoloZoomFactor : 1.0f;
            string modeLbl = ShipInterior != null ? $"Holo: {ShipInterior.ActiveHoloMode}" : "Holo: Auto";
            Hud.UpdateBridgeHoloControlsStrip(showHoloStrip, zoomFactor, modeLbl, TradeState);
        }
    }
}
