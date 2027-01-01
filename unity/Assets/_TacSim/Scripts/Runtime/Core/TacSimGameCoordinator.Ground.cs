using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Character;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>The ground of a site: its frames, the orders to a rig, and the way into the view and out of it.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>
        /// Wave MU: Resolves surface rig UI actions (<c>surface:scan</c>, <c>surface:mine_stop</c>,
        /// <c>surface:plan:&lt;targets&gt;[:&lt;family&gt;]</c>, <c>surface:plan_clear</c>, etc.)
        /// into canonical <c>mushd</c> <c>+tv/&lt;slot&gt;</c> commands.
        /// </summary>
        public static string ResolveSurfaceCommand(string cmd, int slot)
        {
            int safeSlot = Mathf.Max(1, slot);
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            if (cmd == "surface:scan") return $"+tv/{safeSlot} scan go";
            if (cmd == "surface:sound") return $"+tv/{safeSlot} sound go";
            if (cmd == "surface:sound_quiet") return TacSimEconomyParsers.FormatSurfaceQuietSoundCommand(safeSlot, confirm: true);
            if (cmd == "surface:quiet_on") return TacSimEconomyParsers.FormatSurfaceQuietAlertsCommand(mute: true);
            if (cmd == "surface:quiet_off") return TacSimEconomyParsers.FormatSurfaceQuietAlertsCommand(mute: false);
            if (cmd == "surface:mine") return $"+tv/{safeSlot} mine go";
            if (cmd == "surface:mine_stop") return $"+tv/{safeSlot} mine stop";
            if (cmd == "surface:plan_show") return TacSimEconomyParsers.FormatSurfacePlanShowCommand(safeSlot);
            if (cmd == "surface:plan_clear") return $"+tv/{safeSlot} plan clear";
            if (cmd == "surface:permissions") return TacSimEconomyParsers.FormatSurfacePermissionsCommand(safeSlot, confirm: false);
            if (cmd == "surface:launch") return $"+tv/{safeSlot} launch go";
            if (cmd == "surface:dump") return $"+tv/{safeSlot} dump go";
            if (cmd == "surface:unload") return $"+tv/{safeSlot} unload go";
            if (cmd == "surface:recover") return $"+tv/{safeSlot} recover go";
            if (cmd == "surface:release") return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "release", string.Empty, confirm: true);
            if (cmd == "surface:load") return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "load", string.Empty, confirm: true);
            if (cmd.StartsWith("surface:posture:", StringComparison.OrdinalIgnoreCase))
            {
                string mode = cmd.Substring("surface:posture:".Length).Trim();
                return TacSimEconomyParsers.FormatSurfacePostureCommand(safeSlot, mode);
            }
            if (cmd.StartsWith("surface:tow", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Length > "surface:tow:".Length && cmd["surface:tow".Length] == ':'
                    ? cmd.Substring("surface:tow:".Length).Trim()
                    : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "tow", target, confirm: true);
            }
            if (cmd.StartsWith("surface:pickup", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Length > "surface:pickup:".Length && cmd["surface:pickup".Length] == ':'
                    ? cmd.Substring("surface:pickup:".Length).Trim()
                    : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "pickup", target, confirm: true);
            }
            if (cmd.StartsWith("surface:scrap", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Length > "surface:scrap:".Length && cmd["surface:scrap".Length] == ':'
                    ? cmd.Substring("surface:scrap:".Length).Trim()
                    : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "scrap", target, confirm: true);
            }
            if (cmd.StartsWith("surface:mine_targeted:", StringComparison.OrdinalIgnoreCase))
            {
                string[] segs = cmd.Substring("surface:mine_targeted:".Length).Split(':');
                string fam = segs.Length > 0 ? segs[0] : string.Empty;
                int? cyc = segs.Length > 1 && int.TryParse(segs[1], out int parsedCyc) && parsedCyc > 0 ? parsedCyc : (int?)null;
                return TacSimEconomyParsers.FormatSurfaceTargetedMineCommand(safeSlot, fam, cyc, confirm: true);
            }
            if (cmd.StartsWith("surface:launch_mind:", StringComparison.OrdinalIgnoreCase))
            {
                string payload = cmd.Substring("surface:launch_mind:".Length);
                int pipeIdx = payload.IndexOf('|');
                string mind = pipeIdx >= 0 ? payload.Substring(0, pipeIdx) : payload;
                string org = pipeIdx >= 0 ? payload.Substring(pipeIdx + 1) : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceMindLaunchCommand(safeSlot, mind, org, confirm: true);
            }
            if (cmd.StartsWith("surface:plan:", StringComparison.OrdinalIgnoreCase))
            {
                string payload = cmd.Substring("surface:plan:".Length).Trim();
                if (string.IsNullOrEmpty(payload)) return null;
                int colonIdx = payload.IndexOf(':');
                string rawTargets = colonIdx >= 0 ? payload.Substring(0, colonIdx) : payload;
                string rawFam = colonIdx >= 0 ? payload.Substring(colonIdx + 1) : string.Empty;
                var cleanTargets = new List<string>(8);
                foreach (string part in rawTargets.Split(','))
                {
                    string tok = part.Trim().ToUpperInvariant();
                    if (tok.Length > 0 && tok.Length <= 8 && MushProtocol.TryValidateSafeCommandToken(tok, out string safeTok))
                        cleanTargets.Add(safeTok);
                }
                if (cleanTargets.Count == 0) return null;
                string targetList = string.Join(",", cleanTargets);
                string canonFam = TacSim.Surface.SurfaceMiningController.NormalizeCanonicalOreFamilyToken(rawFam);
                return string.IsNullOrEmpty(canonFam)
                    ? $"+tv/{safeSlot} plan {targetList} go"
                    : $"+tv/{safeSlot} plan {targetList} family={canonFam} go";
            }
            return null;
        }

        private string _toldOfRig = string.Empty;
        private float _tellsOfRigAgainAt;

        /// <summary>Whether the server would refuse this because of what the rig does now. The player is told what that is.</summary>
        private bool IsRigInTheWay(string cmd)
        {
            string why = Hud?.RigProgress?.WhyNot(ResolveSurfaceCommand(cmd, SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1) ?? cmd);
            if (why == null) return false;
            // A key that is held down asks for a drive twice a second.
            string rig = why.Split(',')[0];
            if (rig == _toldOfRig && Time.unscaledTime < _tellsOfRigAgainAt) return true;
            _toldOfRig = rig;
            _tellsOfRigAgainAt = Time.unscaledTime + 3f;
            Audio?.PlayUiClick();
            Hud.FloatingCallouts?.ShowCallout(why, new Color(1f, 0.72f, 0.24f, 1f), 2.4f);
            return true;
        }

        /// <summary>The player points at a place on the ground. False when no order went out.</summary>
        private bool DriveRigTo(int x, int y)
        {
            if (SurfaceStage == null || _ws == null || !_ws.IsConnected) return false;
            string order = $"+tv/{SurfaceStage.AddressedRigSlot} drive {x},{y} go";
            if (IsRigInTheWay(order)) return false;
            _ws.SendLine(order);
            return true;
        }

        /// <summary>Shows on the stage what the rig has begun to do.</summary>
        private void ShowRigAct(string kind)
        {
            if (!SurfaceStage.IsExcursionActive) return;
            bool sounds = kind == "sound";
            if (sounds || kind == "scan")
            {
                SurfaceStage.TriggerScanPulseVfx(seismicSounding: sounds);
                if (Audio != null) Audio.PlayRadarScanPing();
                Hud?.FloatingCallouts?.ShowCallout(sounds ? "SEISMIC SOUNDING PULSE" : "SURFACE RADAR SWEEP", sounds ? new Color(1f, 0.78f, 0.28f, 1f) : new Color(0.32f, 0.94f, 1f, 1f));
            }
            else if (kind == "mine")
            {
                SurfaceStage.TriggerDrillVfx(3.0f);
                Hud?.FloatingCallouts?.ShowCallout("CORE DRILL EXTRACTING ORE", new Color(0.35f, 1f, 0.62f, 1f));
            }
        }

        /// <summary>Asks what is read at this site of the ore of the quest, whichever ore the player looks at.</summary>
        private void AskQuestReadings()
        {
            if (TradeState == null || !TradeState.IsOnPad || SurfaceStage == null || SurfaceStage.QuestTargetFamily.Length == 0) return;
            // The map is of the ground around a rig, so without one there is none.
            var slots = TradeState.Rigs.Rigs.Select(rig => rig.Slot).ToList();
            if (slots.Count > 0) SendSiteMapPull(SurfaceStage.QuestTargetFamily, slots.Contains(SurfaceStage.AddressedRigSlot) ? SurfaceStage.AddressedRigSlot : slots[0]);
        }

        private void SendSiteMapPull(string family, int? rig = null)
        {
            if (_ws == null || !_ws.HasAdvertisedPanel("site.map")) return;
            var q = JsonNode.NewObject();
            q["view"] = JsonNode.FromString("drive");
            q["rig"] = JsonNode.FromLong(rig ?? (SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1));
            if (!string.IsNullOrEmpty(family))
                q["family"] = JsonNode.FromString(family);
            _ws.SendPanelSubscribe("site.map", q);
        }

        /// <summary>
        /// The player walked to another deck while a rig is out. The view of the ground then opens again only with their next
        /// order to a rig, and not with each frame that tells what the rig does.
        /// </summary>
        private bool _walkedFromTheGround;

        private void ShowRigsInTheBay()
        {
            if (ShipInterior != null && TradeState != null) ShipInterior.ShowRigs(TradeState.Rigs);
        }

        private void EnterPlanetarySurfaceStage()
        {
            if (SurfaceStage == null) return;
            if (ArenaStage != null && ArenaStage.IsArenaActive)
                ArenaStage.ExitArena();

            SurfaceStage.EnterSurfaceMode();
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            CameraRig.GroundVehicleTarget = SurfaceStage.RoverTransform;
            CameraRig.GroundCupolaAnchor = SurfaceStage.RoverCupolaAnchor;
            CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
            Hud.Overlays?.SetHelmSeatedVisible(false);
            Hud.UpdateTopBar(
                $"{SurfaceStage.ActiveSiteTitle.ToUpperInvariant()} — SURFACE ROVER RIG {SurfaceStage.AddressedRigSlot}",
                "WASD / LMB Terrain: Drive | RMB + Scroll: Camera | Scan -> Sound -> Core Drill");
        }

        private void ExitPlanetarySurfaceStage()
        {
            if (SurfaceStage == null) return;
            if (!SurfaceStage.RigOnGround)
            {
                ReconcileSurfaceExcursionEnded();
                return;
            }
            GivePanelCommand($"+tv/{SurfaceStage.AddressedRigSlot} recover go");
        }

        private void ReconcileSurfaceExcursionEnded()
        {
            if (SurfaceStage == null) return;
            SurfaceStage.ExitSurfaceMode();
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);

            bool seatedAtHelm = Player != null && Player.IsSeatedAtHelm;
            CameraRigMode restoredMode = seatedAtHelm
                ? (_hullIsDocked ? CameraRigMode.ShipBridgeHolo : CameraRigMode.OrbitalExterior)
                : CameraRigMode.ThirdPersonWalk;
            if (CameraRig != null)
            {
                CameraRig.SetMode(restoredMode);
                if (restoredMode == CameraRigMode.ThirdPersonWalk && Player != null)
                    CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
            }
            _stageDirector?.ApplySoundscapeForCamera(restoredMode, _isAboardShip);

            if (Hud != null)
            {
                Hud.Overlays?.SetHelmSeatedVisible(seatedAtHelm);
                Hud.UpdateTopBar("RETURNED FROM SURFACE EXCURSION", ClockAndHull);
                if (_isAboardShip && !string.IsNullOrEmpty(_serverShipCompartment))
                    Hud.RefreshContextualQuickActions($"interior:{_serverShipCompartment}", seatedAtHelm);
                else if (!string.IsNullOrEmpty(_serverStationRoomEntry))
                    Hud.RefreshContextualQuickActions(_serverStationRoomEntry, false);
            }
        }

        /// <summary>A `tv.status` frame: what one of the rigs of the player does.</summary>
        private void TakeRigStatus(JsonNode data)
        {
            Hud?.QuestJournal?.ObserveRigStatus(data);
            ShowRigsInTheBay();
            if (SurfaceStage != null)
            {
                SurfaceStage.ApplyTvStatusFrame(data);
                if (SurfaceStage.IsExcursionActive && !SurfaceStage.RigOnGround)
                    ReconcileSurfaceExcursionEnded();
            }
            if (_ws != null && _ws.IsConnected && data != null && data.IsObject && !data.Bool("cleared", false))
            {
                bool rigActiveOnGround = (SurfaceStage != null && SurfaceStage.RigOnGround) ||
                                         (data.ContainsKey("seated") && data.Bool("seated", false));
                if (rigActiveOnGround)
                    SendSiteMapPull(SurfaceStage != null ? SurfaceStage.ActiveOreFamily : "volatiles");
            }
            if (SurfaceStage != null && (!SurfaceStage.RigOnGround || SurfaceStage.ActiveOreFamily != SurfaceStage.QuestTargetFamily)) AskQuestReadings();
        }

        /// <summary>A `site.map` frame: the ground around a rig.</summary>
        private void TakeSiteMap(JsonNode data)
        {
            if (data != null && data.IsObject) Hud?.QuestJournal?.ObserveSiteRigs(data, _ws?.FrameSentMs ?? 0);
            if (SurfaceStage != null && data != null && data.IsObject && SurfaceStage.TakeQuestReadings(data)) return;
            if (SurfaceStage != null && data != null && data.IsObject && data["rows"].IsArray)
            {
                SurfaceStage.ApplySiteMapFrame(data);
                var youArr = data["you"].AsArray();
                if (!SurfaceStage.RigOnGround) _walkedFromTheGround = false;
                if (!SurfaceStage.IsExcursionActive && SurfaceStage.RigOnGround && !_walkedFromTheGround && youArr != null && youArr.Count >= 2)
                    EnterPlanetarySurfaceStage();
                else if (SurfaceStage.IsExcursionActive && (!SurfaceStage.RigOnGround || youArr == null || youArr.Count < 2))
                    ReconcileSurfaceExcursionEnded();
            }
        }
    }
}
