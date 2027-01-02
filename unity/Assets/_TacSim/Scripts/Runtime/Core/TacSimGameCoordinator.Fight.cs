using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Arena;
using TacSim.Character;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>The fight on the ground: its frames, its notices, its unit frame, camera and optics.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>What the stage of a fight asks for and tells.</summary>
        private void BindArenaStage()
        {
            ArenaStage.OnLiveCockpitVerbRequested += verb =>
            {
                if (string.IsNullOrWhiteSpace(verb) || MushProtocol.ContainsControlChars(verb))
                    return;
                if (Audio != null) Audio.PlayForCommandLine(verb);
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine(verb);
            };
            ArenaStage.OnFireHeldBack += line =>
            {
                Hud?.AppendLogLine(TacSimLogLine.AtTheControls(null, MushProtocol.EscapeUnityRichText(line)));
            };
            ArenaStage.OnWeaponShotFired += isLaser =>
            {
                if (Audio != null)
                {
                    if (isLaser) Audio.PlayLaserPulse();
                    else Audio.PlayRailgunCrack();
                }
                CameraRig?.TriggerCameraShake(isLaser ? 0.14f : 0.38f, isLaser ? 0.16f : 0.28f);
                if (!TellsOverView) return;
                Hud?.FloatingCallouts?.ShowCallout(
                    isLaser ? "LASER STRIKE" : "MAIN GUN SALVO",
                    isLaser ? new Color(1f, 0.36f, 0.42f, 1f) : new Color(1f, 0.84f, 0.34f, 1f));
            };
            ArenaStage.OnPlayerArmorDamaged += (facetLabel, deltaPct, internalHit) =>
            {
                CameraRig?.TriggerCameraShake(internalHit ? 0.72f : 0.45f, internalHit ? 0.42f : 0.30f);
                if (Audio != null)
                {
                    if (internalHit) Audio.PlayRedAlertKlaxon();
                    else Audio.PlayArmorImpactThud();
                }
            };
            ArenaStage.OnArenaNoticeReceived += HandleArenaCombatNotice;
            ArenaStage.OnRequestArenaMapSubscribe += () =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendPanelSubscribe("arena.map");
            };
            ArenaStage.OnRequestReplayDocumentSubscribe += () =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendPanelSubscribe("arena.replay");
            };
            ArenaStage.OnReplayStateChanged += () =>
            {
                if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                {
                    _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                    BindCameraToArenaRig();
                    Hud?.ReplayHud?.RefreshView();
                }
            };
            ArenaStage.OnReplayClosed += HandleReplayOrObserverClosed;
            ArenaStage.OnArenaCombatLog += ln => { if (Hud != null) Hud.AppendLogLine(TacSimLogLine.AtTheControls(null, ln)); };
            ArenaStage.OnNoticesRead += notices => Hud?.CommsLog?.TakeSides(notices.Select(one => (one.Text, TacSimLogLine.SideOf(one.Kind))));
            ArenaStage.OnNewDetachmentOrderReceived += ord =>
            {
                if (ord != null) Audio?.PlayMarketChime();
            };
            ArenaStage.OnToggleCameraViewRequested += ToggleGroundVehicleCameraMode;
            ArenaStage.OnCycleOpticsZoomRequested += CycleArenaOpticsZoom;
            ArenaStage.OnFightFrame += frame =>
            {
                if (!(Hud?.Fight is { } screen)) return;
                var before = screen.Frame;
                screen.Hear(frame);
                ShowOwnHits(before, screen.Frame);
            };
            ArenaStage.OnGroundTold += () => Hud?.Fight?.Touch();
            ArenaStage.OnFightKey = (key, shift) => Hud?.Fight?.PressKey(key, shift) == true;
            ArenaStage.ScreenTakesVerb = verb => Hud?.Fight?.TakesVerb(verb) == true;
            if (Hud?.Fight is { } fight)
            {
                fight.OnVerb += SendArenaCockpitVerb;
                fight.OnCamera += ToggleGroundVehicleCameraMode;
                fight.OnOptics += CycleArenaOpticsZoom;
            }
        }

        /// <summary>The ground of a fight or of a replay.</summary>
        private void TakeArenaMap(JsonNode data)
        {
            if (ArenaStage != null)
            {
                ArenaStage.ApplyLiveArenaMap(data);
                if (ArenaStage.IsStageVisible)
                    BindCameraToArenaRig();
            }
        }

        /// <summary>The frame of the machine that the player drives. An empty one ends the fight.</summary>
        private void TakeArenaCockpit(JsonNode data)
        {
            if (ArenaStage != null)
            {
                bool wasActive = ArenaStage.IsArenaActive;
                if (Hud?.Fight != null) Hud.Fight.Room = FightRoom;
                ArenaStage.ApplyLiveCockpitFrame(data);
                if (ArenaStage.IsArenaActive)
                {
                    Hud?.Overlays?.ShowArenaLobbyModal(false);
                    _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                    BindCameraToArenaRig();
                    string arenaTitle = IsInOpenField
                        ? $"OPEN FIELD {ArenaStage.OpenField} — {ArenaStage.OpenFieldSite.ToUpperInvariant()} — {ArenaStage.State.Callsign}"
                        : (_isAboardShip || ArenaStage.IsShipSimBay)
                        ? $"ONBOARD SIMULATOR — {ArenaStage.State.Callsign} [{ArenaStage.State.Mode.ToUpperInvariant()}]"
                        : $"OOC SIMULATOR ARENA — {ArenaStage.State.Callsign} [{ArenaStage.State.Mode.ToUpperInvariant()}]";
                    string arenaSub = IsInOpenField
                        ? "WASD: Drive | LMB: Lock | SPACE: Fire"
                        : (_isAboardShip || ArenaStage.IsShipSimBay)
                        ? $"ENGINEERING SIM BAY · WASD: Drive | LMB: Lock | SPACE: Fire | EXIT: Step Out"
                        : $"LIVE MATCH #{ArenaStage.State.MatchId} | WASD: Drive | LMB: Lock | SPACE: Fire";
                    Hud.UpdateTopBar(arenaTitle, arenaSub);
                }
                else if (wasActive)
                {
                    _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                    CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                    if (Player != null) CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
                    Audio?.SetSoundscape(_isAboardShip ? AmbientSoundscape.ShipInterior : AmbientSoundscape.StationRing);
                    if (_isAboardShip) RequestPortTradeRefresh();
                }
            }
        }

        /// <summary>What the room says of the place of the machine, once it has come.</summary>
        private TacSimFightRoom FightRoom => _lastRoomView == null ? TacSimFightRoom.Unknown
            : _lastRoomView.TacSim != null && (_lastRoomView.TacSim.SimInPod || _lastRoomView.TacSim.HasShipSim || _lastRoomView.TacSim.Mode == "simulator") ? TacSimFightRoom.Simulator : TacSimFightRoom.Elsewhere;

        /// <summary>The machine stands on a site of the world. There is no pod to step out of, and the server says so.</summary>
        private bool IsInOpenField => ArenaStage != null && ArenaStage.OpenField != null;

        /// <summary>A line of the controls from any window. It is an act of the screen of the fight, with its reasons and its second press.</summary>
        private void HandleArenaCockpitVerb(string verb)
        {
            if (Hud?.Fight?.TakesVerb(verb) != true) SendArenaCockpitVerb(verb);
        }

        private void SendArenaCockpitVerb(string verb)
        {
            if (ArenaStage == null) return;
            ArenaStage.ExecuteCockpitAction(verb);
            if (!IsInOpenField && string.Equals(verb?.Trim(), "exit", StringComparison.OrdinalIgnoreCase) && ArenaStage.IsArenaActive)
                ArenaStage.ExitArena();

            if (!ArenaStage.IsArenaActive)
            {
                _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                if (Player != null) CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
                Audio?.SetSoundscape(AmbientSoundscape.StationRing);
                Hud.UpdateTopBar("OOC SIMULATOR POD BAY", ClockAndHull);
            }
        }

        /// <summary>
        /// What happens in a fight is seen and heard here: the mark of a hit, a shake, a sound. The words for it are the server's own line in the log, and what it
        /// changed stands on the cards and the slots, so nothing is called out over the view.
        /// </summary>
        private void HandleArenaCombatNotice(ArenaCombatNotice notice)
        {
            if (notice == null || string.IsNullOrEmpty(notice.Kind)) return;
            switch (notice.Kind)
            {
                case "kill":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Kill);
                    CameraRig?.TriggerCameraShake(0.32f, 0.28f);
                    Audio?.PlayKillConfirmChord();
                    break;
                case "target_section_lost":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.SectionCrit);
                    Audio?.PlayHitConfirmTick(isCrit: true);
                    break;
                case "locked":
                    Audio?.PlayTargetLockTone();
                    break;
                case "hit":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Hit);
                    Audio?.PlayHitConfirmTick(isCrit: false);
                    break;
                case "miss":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Miss);
                    break;
                case "struck":
                case "struck_spent":
                    Audio?.PlayArmorImpactThud();
                    CameraRig?.TriggerCameraShake(0.24f, 0.18f);
                    break;
                case "emcon_on":
                    Audio?.PlayRadarScanPing();
                    break;
                case "emcon_off":
                    Audio?.PlayUiClick();
                    break;
                case "section_lost":
                    CameraRig?.TriggerCameraShake(0.65f, 0.38f);
                    Audio?.PlayRedAlertKlaxon();
                    break;
                case "destroyed":
                    CameraRig?.TriggerCameraShake(0.90f, 0.55f);
                    Audio?.PlayRedAlertKlaxon();
                    break;
                case "disabled":
                    Audio?.PlayRedAlertKlaxon();
                    break;
                case "receiver_degraded":
                    Audio?.PlayRedAlertKlaxon();
                    break;
                case "drive_arrived":
                    Audio?.PlayUiClick();
                    break;
            }
        }

        /// <summary>A replay has no cards that say what the camera and a shot do, so there a word over the view does.</summary>
        private bool TellsOverView => ArenaStage == null || !ArenaStage.IsArenaActive;

        /// <summary>The edge of the picture at each side from which an own plate was hit, or all four where only the inside was: then nobody knows the side.</summary>
        private void ShowOwnHits(TacSimFightFrame before, TacSimFightFrame now)
        {
            var (sides, isHurt) = TacSimFightHits.Between(before, now);
            if (!isHurt || Hud.TacticalBrackets == null) return;
            foreach (string side in sides) Hud.TacticalBrackets.TriggerDirectionalDamageArc(side, internalBreach: false);
            if (sides.Count == 0) Hud.TacticalBrackets.TriggerDirectionalDamageArc("HULL", internalBreach: true);
        }

        private void BindCameraToArenaRig()
        {
            if (ArenaStage == null) return;
            Transform target = ArenaStage.IsArenaActive ? ArenaStage.PlayerVehicleTransform : ArenaStage.SpectatorFocusTransform;
            Transform cupola = ArenaStage.IsArenaActive ? ArenaStage.PlayerCupolaAnchor : ArenaStage.SpectatorFocusCupolaAnchor;
            if (target == null) return;
            CameraRig.GroundVehicleTarget = target;
            CameraRig.GroundCupolaAnchor = cupola;
            if (CameraRig.Mode != CameraRigMode.GroundVehicleChase &&
                CameraRig.Mode != CameraRigMode.GroundVehicleCupola &&
                CameraRig.Mode != CameraRigMode.GroundVehicleOverhead)
                CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
        }

        public void ToggleGroundVehicleCameraMode()
        {
            if (CameraRig == null) return;
            if (CameraRig.Mode == CameraRigMode.GroundVehicleChase)
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleCupola);
                if (TellsOverView) Hud?.FloatingCallouts?.ShowCallout("CAMERA: COMMANDER CUPOLA", new Color(0.56f, 0.92f, 1f, 1f), 1.3f);
            }
            else if (CameraRig.Mode == CameraRigMode.GroundVehicleCupola)
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleOverhead);
                if (TellsOverView) Hud?.FloatingCallouts?.ShowCallout("CAMERA: TACTICAL OVERHEAD", new Color(0.65f, 0.95f, 0.72f, 1f), 1.3f);
            }
            else
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
                if (TellsOverView) Hud?.FloatingCallouts?.ShowCallout("CAMERA: CHASE VIEW", new Color(0.75f, 0.90f, 1f, 1f), 1.3f);
            }
            Hud?.ReplayHud?.UpdateOpticsButton(CameraRig.ArenaOpticsZoomLevel);
        }

        public void CycleArenaOpticsZoom()
        {
            if (CameraRig == null) return;
            bool inArenaOrReplay = ActiveStage == TacSimActiveStage.SimulatorArena ||
                                   (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive);
            if (!inArenaOrReplay) return;

            int level = CameraRig.CycleArenaOpticsZoom();
            Audio?.PlayUiClick();
            Hud?.ReplayHud?.UpdateOpticsButton(level);
            if (!TellsOverView) return;
            string label = level == 2
                ? "OPTICS: 4.0x SNIPER ZOOM"
                : (level == 1 ? "OPTICS: 2.5x GUNNER ZOOM" : "OPTICS: 1.0x WIDE VIEW");
            Color col = level > 0 ? new Color(0.36f, 0.96f, 1f, 1f) : new Color(0.75f, 0.90f, 1f, 1f);
            Hud?.FloatingCallouts?.ShowCallout(label, col, 1.2f);
        }
    }
}
