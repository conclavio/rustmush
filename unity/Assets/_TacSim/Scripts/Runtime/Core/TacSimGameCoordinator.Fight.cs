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
                Hud?.FloatingCallouts?.ShowCallout(line, new Color(1f, 0.78f, 0.32f, 1f), 2.4f);
            };
            ArenaStage.OnWeaponShotFired += isLaser =>
            {
                if (Audio != null)
                {
                    if (isLaser) Audio.PlayLaserPulse();
                    else Audio.PlayRailgunCrack();
                }
                CameraRig?.TriggerCameraShake(isLaser ? 0.14f : 0.38f, isLaser ? 0.16f : 0.28f);
                Hud?.FloatingCallouts?.ShowCallout(
                    isLaser ? "LASER STRIKE" : "MAIN GUN SALVO",
                    isLaser ? new Color(1f, 0.36f, 0.42f, 1f) : new Color(1f, 0.84f, 0.34f, 1f));
            };
            ArenaStage.OnPlayerArmorDamaged += (facetLabel, deltaPct, internalHit) =>
            {
                CameraRig?.TriggerCameraShake(internalHit ? 0.72f : 0.45f, internalHit ? 0.42f : 0.30f);
                Hud?.TacticalBrackets?.TriggerDirectionalDamageArc(facetLabel, internalHit);
                if (Audio != null)
                {
                    if (internalHit) Audio.PlayRedAlertKlaxon();
                    else Audio.PlayArmorImpactThud();
                }
                string safeFacet = MushProtocol.EscapeUnityRichText(facetLabel ?? "HULL");
                Hud?.FloatingCallouts?.ShowCallout(
                    internalHit ? $"INTERNAL BREACH -{deltaPct}%!" : $"{safeFacet} ARMOR HIT -{deltaPct}%",
                    internalHit ? new Color(1f, 0.20f, 0.18f, 1f) : new Color(1f, 0.62f, 0.22f, 1f),
                    internalHit ? 2.4f : 1.7f);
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
                if (ord == null) return;
                Audio?.PlayMarketChime();
                Hud?.FloatingCallouts?.ShowCallout($"ORDER FROM {ord.From.ToUpperInvariant()}: {ord.Objective}", new Color(1.0f, 0.86f, 0.34f, 1f), 2.8f);
            };
            ArenaStage.OnToggleCameraViewRequested += ToggleGroundVehicleCameraMode;
            ArenaStage.OnCycleOpticsZoomRequested += CycleArenaOpticsZoom;
            ArenaStage.OnFightFrame += frame => Hud?.Fight?.Hear(frame);
            ArenaStage.OnGroundTold += () => Hud?.Fight?.Touch();
            ArenaStage.ScreenHasKeys = () => Hud != null && Hud.IsFighting;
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

        /// <summary>The frames of the own machine and of the lock, in a fight.</summary>
        private void SyncFightUnitFrames()
        {
            // The cards of the new screen say all of it.
            if (Hud.IsFighting) return;
            var st = ArenaStage?.State;
            if (st != null)
            {
                float avgArmor = st.IsWreck
                    ? 0f
                    : (st.ArmorFrontPct + st.ArmorLeftPct + st.ArmorRightPct + st.ArmorRearPct) * 0.25f;
                float heatFrac = (!st.IsWreck && st.HeatMax > 0) ? Mathf.Clamp01(st.Heat / (float)st.HeatMax) : 0f;
                bool isRed = string.Equals(st.Party, "R", StringComparison.OrdinalIgnoreCase);
                string coverTag = (!st.IsWreck && !string.IsNullOrEmpty(ArenaStage.CurrentTerrainIntel.CoverLabel))
                    ? $" | {ArenaStage.CurrentTerrainIntel.CoverLabel}"
                    : string.Empty;
                string clockTag = st.ClockText.Length > 0 ? $"{st.ClockText} | " : string.Empty;
                bool arenaPowerOff = string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase);
                bool arenaPowerStarting = string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase);
                bool arenaPowerNotOnline = arenaPowerOff || arenaPowerStarting;
                string ecmTag = (!st.IsWreck && !arenaPowerNotOnline && st.HasEcm) ? (st.EmconSilent ? " | SIL" : " | ECM") : string.Empty;
                string jamTag = (!st.IsWreck && st.ReceiverReachPercent > 0 && st.ReceiverReachPercent < 100) ? $" | JAM {st.ReceiverReachPercent}%" : string.Empty;
                bool arenaUnarmed = !st.IsWreck && ArenaStage.IsUnarmedHull;
                bool arenaAllDry = !st.IsWreck && !arenaUnarmed && ArenaStage.AreAllArenaWeaponsDry();
                string holdTag = (!st.IsWreck && !arenaPowerNotOnline && !arenaUnarmed && !arenaAllDry && !st.WeaponsFree) ? " | HOLD" : string.Empty;
                string killsTag = st.ScoreKills > 0 ? $" | {st.ScoreKills}K" : string.Empty;
                string wreckTitleTag = st.IsWreck
                    ? " [WRECK]"
                    : (arenaPowerOff
                        ? " [COLD]"
                        : (arenaPowerStarting
                            ? " [BOOT]"
                            : (st.Immobile
                                ? " [IMMOB]"
                                : (arenaUnarmed
                                    ? " [UNARM]"
                                    : (arenaAllDry ? " [DRY]" : string.Empty)))));
                Hud.UnitFrames.UpdatePlayerFrame(
                    isRed ? "RED" : "BLUE",
                    isRed ? new Color(0.68f, 0.20f, 0.20f, 0.96f) : new Color(0.18f, 0.38f, 0.72f, 0.96f),
                    $"{st.Callsign} [{st.Mode.ToUpperInvariant()}]{wreckTitleTag}",
                    st.IsWreck ? "0 kph | SYSTEMS OFFLINE" : $"{st.SpeedKph:0} kph | HDG {st.HeadingDeg:000}°{coverTag}",
                    avgArmor / 100f,
                    st.IsWreck ? "ARMOR 0% [WRECK]" : $"ARMOR {Mathf.RoundToInt(avgArmor)}% (F{st.ArmorFrontPct})",
                    avgArmor > 45f ? new Color(0.22f, 0.76f, 0.44f, 0.95f) : new Color(0.90f, 0.30f, 0.22f, 0.95f),
                    heatFrac,
                    st.IsWreck ? "HULL DESTROYED" : (st.Overheated ? "OVERHEATED!" : $"HEAT {Mathf.RoundToInt(heatFrac * 100f)}%"),
                    (st.IsWreck || st.Overheated) ? new Color(0.96f, 0.22f, 0.18f, 0.95f) : new Color(0.92f, 0.56f, 0.16f, 0.95f),
                    $"{clockTag}R{st.RedAliveCount}vB{st.BlueAliveCount}{ecmTag}{jamTag}{holdTag}{killsTag}");
                if (!string.IsNullOrEmpty(st.LockedDesignator))
                {
                    string des = st.LockedDesignator;
                    bool validScanDes = MushProtocol.TryValidateSafeCommandToken(des, out string safeDes);
                    string aspectInfo = string.Empty;
                    string healthBadge = string.Empty;
                    string bandMoveInfo = string.Empty;
                    string staleInfo = string.Empty;
                    bool targetWrecked = false;
                    bool targetFriendly = false;
                    bool targetNeutral = false;
                    if (ArenaStage.TryGetLockedContact(out var lockedCt) && lockedCt != null)
                    {
                        targetWrecked = lockedCt.IsWreck;
                        targetFriendly = !targetWrecked && TacSimGroundCombatTactics.IsFriendlyContact(lockedCt);
                        targetNeutral = !targetWrecked && !targetFriendly && TacSimGroundCombatTactics.IsNeutralContact(lockedCt);
                        string asp = !string.IsNullOrEmpty(lockedCt.Aspect) ? lockedCt.Aspect.ToUpperInvariant() : "FRONT";
                        aspectInfo = $" · {asp}";
                        string hw = (lockedCt.HealthWord ?? string.Empty).Trim().ToLowerInvariant();
                        if (lockedCt.IsWreck) healthBadge = " [WRECK]";
                        else if (targetFriendly) healthBadge = " [ALLY]";
                        else if (targetNeutral) healthBadge = " [NEUT]";
                        else if (hw == "crippled" || hw == "critical") healthBadge = " [CRIT]";
                        else if (hw == "scarred" || hw == "damaged") healthBadge = " [SCAR]";
                        else if (!string.IsNullOrEmpty(lockedCt.ConditionBands))
                        {
                            string lowBands = lockedCt.ConditionBands.ToLowerInvariant();
                            if (lowBands.IndexOf('r') >= 0 || lowBands.IndexOf('d') >= 0) healthBadge = " [CRIT]";
                            else if (lowBands.IndexOf('y') >= 0) healthBadge = " [SCAR]";
                        }
                        if (!string.IsNullOrEmpty(lockedCt.Band))
                            bandMoveInfo += $" · {lockedCt.Band.ToUpperInvariant()}";
                        if (lockedCt.Moving)
                            bandMoveInfo += " · MOV";
                        if (!lockedCt.IsWreck && !targetFriendly && !targetNeutral && lockedCt.AgeMs >= 10000)
                            staleInfo = $" · STALE {lockedCt.AgeMs / 1000}s";
                    }
                    bool canActOnTarget = !st.IsWreck && !targetWrecked;
                    bool canShowFireActions = canActOnTarget && !targetFriendly && !arenaUnarmed;
                    int totalArenaWeapons = st.Weapons != null ? st.Weapons.Count : 0;
                    int readyArenaWeapons = 0;
                    int bestLoadedHitPct = -1;
                    bool allArenaWeaponsDry = totalArenaWeapons > 0;
                    if (st.Weapons != null)
                    {
                        for (int wi = 0; wi < st.Weapons.Count; wi++)
                        {
                            var wp = st.Weapons[wi];
                            if (wp == null) continue;
                            bool wpDry = wp.RoundsMax > 0 && wp.Rounds <= 0;
                            if (!wpDry)
                            {
                                allArenaWeaponsDry = false;
                                if (wp.HitPercent > bestLoadedHitPct) bestLoadedHitPct = wp.HitPercent;
                                if (wp.Ready) readyArenaWeapons++;
                            }
                        }
                    }
                    int displayHitPct = bestLoadedHitPct > 0 ? bestLoadedHitPct : st.LockHitPercent;
                    bool canFireTarget = !targetFriendly && !arenaPowerNotOnline && !arenaUnarmed && (totalArenaWeapons == 0 || readyArenaWeapons > 0);
                    string targetCrest = targetWrecked ? "WRECK" : (targetFriendly ? "ALLY" : (targetNeutral ? "NEUT" : "LOCK"));
                    Color targetCrestCol = targetWrecked
                        ? new Color(0.36f, 0.34f, 0.38f, 0.96f)
                        : (targetFriendly
                            ? new Color(0.18f, 0.50f, 0.74f, 0.96f)
                            : (targetNeutral
                                ? new Color(0.32f, 0.48f, 0.58f, 0.96f)
                                : new Color(0.76f, 0.20f, 0.18f, 0.96f)));
                    float targetBarFill = (st.IsWreck || targetWrecked || targetFriendly || targetNeutral || arenaPowerNotOnline || arenaUnarmed || allArenaWeaponsDry) ? 0f : displayHitPct / 100f;
                    string targetBarTxt = st.IsWreck
                        ? "HULL WRECKED"
                        : (targetWrecked
                            ? "TARGET WRECKED"
                            : (targetFriendly
                                ? "FRIENDLY CONTACT"
                                : (targetNeutral
                                    ? "NEUTRAL CONTACT"
                                    : (arenaPowerOff
                                        ? "REACTOR COLD"
                                        : (arenaPowerStarting
                                            ? "REACTOR STARTING"
                                            : (arenaUnarmed
                                                ? "UNARMED HULL"
                                                : (allArenaWeaponsDry ? "NO AMMO" : $"SOLUTION {displayHitPct}%")))))));
                    Color targetBarCol = (st.IsWreck || targetWrecked)
                        ? new Color(0.45f, 0.42f, 0.46f, 0.95f)
                        : (targetFriendly
                            ? new Color(0.28f, 0.72f, 0.96f, 0.95f)
                            : (targetNeutral
                                ? new Color(0.56f, 0.72f, 0.84f, 0.95f)
                                : (arenaPowerNotOnline
                                    ? new Color(0.86f, 0.58f, 0.16f, 0.95f)
                                    : (arenaUnarmed
                                        ? new Color(0.42f, 0.56f, 0.68f, 0.95f)
                                        : (allArenaWeaponsDry ? new Color(0.76f, 0.20f, 0.18f, 0.95f) : new Color(0.92f, 0.42f, 0.24f, 0.95f))))));
                    Hud.UnitFrames.SetTarget(
                        targetCrest,
                        targetCrestCol,
                        $"CONTACT {des}{healthBadge}",
                        $"{st.LockRangeM:0}m{aspectInfo}{bandMoveInfo}{staleInfo}",
                        targetBarFill,
                        targetBarTxt,
                        targetBarCol,
                        canShowFireActions ? "FIRE" : null,
                        canShowFireActions ? (Action)(() => { if (ArenaStage.MayFireAtLock()) HandleArenaCockpitVerb("fire"); }) : null,
                        canActOnTarget ? "SCAN" : null,
                        canActOnTarget ? (Action)(() => HandleArenaCockpitVerb(validScanDes ? $"scan {safeDes}" : "scan")) : null,
                        canShowFireActions ? "VOLLEY" : null,
                        canShowFireActions ? (Action)(() => { if (ArenaStage.MayFireAtLock()) HandleArenaCockpitVerb("fire all"); }) : null,
                        action1Interactable: canFireTarget,
                        action2Interactable: true,
                        action3Interactable: canFireTarget);
                }
                else
                {
                    Hud.UnitFrames.ClearTarget();
                }
            }
        }

        /// <summary>What the room says of the place of the machine, once it has come.</summary>
        private TacSimFightRoom FightRoom => _lastRoomView == null ? TacSimFightRoom.Unknown
            : _lastRoomView.TacSim != null && (_lastRoomView.TacSim.SimInPod || _lastRoomView.TacSim.HasShipSim || _lastRoomView.TacSim.Mode == "simulator") ? TacSimFightRoom.Simulator : TacSimFightRoom.Elsewhere;

        /// <summary>The machine stands on a site of the world. There is no pod to step out of, and the server says so.</summary>
        private bool IsInOpenField => ArenaStage != null && ArenaStage.OpenField != null;

        /// <summary>A line of the controls from any window. While the new screen stands it is an act of that, with its reasons and its second press.</summary>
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

        private void HandleArenaCombatNotice(ArenaCombatNotice notice)
        {
            if (notice == null || string.IsNullOrEmpty(notice.Kind)) return;
            string safeDesig = MushProtocol.EscapeUnityRichText(notice.Designator ?? string.Empty);
            string safeSec = MushProtocol.EscapeUnityRichText((notice.Section ?? string.Empty).Replace("_", " ").ToUpperInvariant());
            switch (notice.Kind)
            {
                case "kill":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Kill);
                    CameraRig?.TriggerCameraShake(0.32f, 0.28f);
                    Audio?.PlayKillConfirmChord();
                    Hud?.FloatingCallouts?.ShowMilestoneBanner(
                        TacSimFloatingCallouts.FormatKillStreakTitle(ArenaStage?.State?.ScoreKills ?? 1, safeDesig),
                        new Color(1.0f, 0.30f, 0.20f, 0.96f),
                        3.0f);
                    break;
                case "target_section_lost":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.SectionCrit);
                    Audio?.PlayHitConfirmTick(isCrit: true);
                    Hud?.FloatingCallouts?.ShowCallout(
                        $"{safeDesig} {safeSec} DESTROYED!",
                        new Color(1.0f, 0.74f, 0.18f, 1f), 2.2f);
                    break;
                case "locked":
                    Audio?.PlayTargetLockTone();
                    if (!string.IsNullOrEmpty(safeDesig))
                        Hud?.FloatingCallouts?.ShowCallout($"LOCK ACQUIRED: {safeDesig}", new Color(1.0f, 0.88f, 0.36f, 1f), 1.3f);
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
                    Hud?.TacticalBrackets?.TriggerDirectionalDamageArc(string.IsNullOrEmpty(safeSec) ? "FRONT" : safeSec, internalBreach: false);
                    break;
                case "emcon_on":
                    Audio?.PlayRadarScanPing();
                    Hud?.FloatingCallouts?.ShowCallout(
                        notice.DetailRadiusM > 1f ? $"ECM POD ACTIVE ({notice.DetailRadiusM:0}m)" : "ECM POD ACTIVE",
                        new Color(0.80f, 0.54f, 1.0f, 1f), 1.8f);
                    break;
                case "emcon_off":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout("EMCON SILENT", new Color(0.54f, 0.82f, 0.96f, 1f), 1.6f);
                    break;
                case "section_lost":
                    Hud?.TacticalBrackets?.TriggerDirectionalDamageArc("INTERNALS", internalBreach: true);
                    CameraRig?.TriggerCameraShake(0.65f, 0.38f);
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout(
                        $"SECTION LOST: {(string.IsNullOrEmpty(safeSec) ? "HULL" : safeSec)}!",
                        new Color(1.0f, 0.20f, 0.18f, 1f), 2.6f);
                    break;
                case "destroyed":
                    Hud?.TacticalBrackets?.TriggerDirectionalDamageArc("INTERNALS", internalBreach: true);
                    CameraRig?.TriggerCameraShake(0.90f, 0.55f);
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("VEHICLE DESTROYED!", new Color(1.0f, 0.18f, 0.16f, 1f), 3.2f);
                    break;
                case "disabled":
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("MOBILITY DISABLED!", new Color(1.0f, 0.52f, 0.18f, 1f), 2.4f);
                    break;
                case "refused":
                case "blocked":
                    string reason = !string.IsNullOrEmpty(notice.Refusal) ? notice.Refusal : notice.Cause;
                    if (!string.IsNullOrEmpty(reason))
                        Hud?.FloatingCallouts?.ShowCallout($"ORDER {notice.Kind.ToUpperInvariant()}: {reason.ToUpperInvariant()}", new Color(1.0f, 0.62f, 0.22f, 1f), 1.8f);
                    break;
                case "receiver_degraded":
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("ECM JAMMING DETECTED!", new Color(1.0f, 0.72f, 0.22f, 1f), 2.2f);
                    break;
                case "drive_arrived":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout("WAYPOINT ARRIVED", new Color(0.32f, 0.96f, 1.0f, 1f), 1.6f);
                    break;
            }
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
                Hud?.FloatingCallouts?.ShowCallout("CAMERA: COMMANDER CUPOLA", new Color(0.56f, 0.92f, 1f, 1f), 1.3f);
            }
            else if (CameraRig.Mode == CameraRigMode.GroundVehicleCupola)
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleOverhead);
                Hud?.FloatingCallouts?.ShowCallout("CAMERA: TACTICAL OVERHEAD", new Color(0.65f, 0.95f, 0.72f, 1f), 1.3f);
            }
            else
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
                Hud?.FloatingCallouts?.ShowCallout("CAMERA: CHASE VIEW", new Color(0.75f, 0.90f, 1f, 1f), 1.3f);
            }
            Hud?.Overlays?.UpdateArenaOpticsButton(CameraRig.ArenaOpticsZoomLevel);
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
            Hud?.Overlays?.UpdateArenaOpticsButton(level);
            Hud?.ReplayHud?.UpdateOpticsButton(level);
            string label = level == 2
                ? "OPTICS: 4.0x SNIPER ZOOM"
                : (level == 1 ? "OPTICS: 2.5x GUNNER ZOOM" : "OPTICS: 1.0x WIDE VIEW");
            Color col = level > 0 ? new Color(0.36f, 0.96f, 1f, 1f) : new Color(0.75f, 0.90f, 1f, 1f);
            Hud?.FloatingCallouts?.ShowCallout(label, col, 1.2f);
        }
    }
}
