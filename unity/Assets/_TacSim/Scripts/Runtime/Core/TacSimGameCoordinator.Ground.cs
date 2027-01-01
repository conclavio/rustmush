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

        /// <summary>Shows on the ground what the rig has begun to do. The words for it stand on the screen of the rig.</summary>
        private void ShowRigAct(string kind)
        {
            if (!SurfaceStage.IsExcursionActive) return;
            if (kind is "sound" or "scan")
            {
                SurfaceStage.TriggerScanPulseVfx(seismicSounding: kind == "sound");
                if (Audio != null) Audio.PlayRadarScanPing();
            }
            else if (kind == "mine") SurfaceStage.TriggerDrillVfx(3.0f);
        }

        /// <summary>Asks what is read at this site of the ore of the quest, whichever ore the player looks at.</summary>
        private void AskQuestReadings()
        {
            if (TradeState == null || !TradeState.IsOnPad || SurfaceStage == null || SurfaceStage.QuestTargetFamily.Length == 0) return;
            // The map is of the ground around a rig, so without one there is none.
            var slots = TradeState.Rigs.Rigs.Select(rig => rig.Slot).ToList();
            if (slots.Count > 0) _siteAsks.Want(TacSimSiteAsks.Use.Quest, "drive", slots.Contains(SurfaceStage.AddressedRigSlot) ? SurfaceStage.AddressedRigSlot : slots[0], SurfaceStage.QuestTargetFamily);
        }

        private TacSimSiteAsks _siteAsksOfSession;
        private TacSimSiteAsks _siteAsks => _siteAsksOfSession ??= new TacSimSiteAsks(SendSiteMapQuery);

        private bool HasMaps => _ws != null && _ws.HasAdvertisedPanel("site.map");

        private void SendSiteMapQuery(TacSimSiteAsks.Use use, string view, int rig, string family)
        {
            if (!HasMaps) return;
            if (use == TacSimSiteAsks.Use.Near) SurfaceStage?.Ground.HasAsked();
            var q = JsonNode.NewObject();
            q["view"] = JsonNode.FromString(view);
            q["rig"] = JsonNode.FromLong(rig);
            if (family.Length > 0)
                q["family"] = JsonNode.FromString(family);
            _ws.SendPanelSubscribe("site.map", q);
        }

        /// <summary>Asks for the map around the picked rig, with what is read of this ore.</summary>
        private void AskForTheGround(string family)
        {
            if (!HasMaps) return;
            int rig = SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1;
            SurfaceStage?.Ground.Wants(rig, family);
            _groundAskedAt = Time.unscaledTime;
            _siteAsks.Want(TacSimSiteAsks.Use.Near, "drive", rig, family);
        }

        /// <summary>
        /// Asks for the map of the whole site. Its distances are from the pad and its cells are wide, so nothing but the picture of the whole site and the
        /// place of the ship comes out of it.
        /// </summary>
        internal void AskForTheWholeSite()
        {
            if (SurfaceStage == null || !HasMaps) return;
            SurfaceStage.Ground.AsksWhole();
            _siteAsks.Want(TacSimSiteAsks.Use.Whole, "site", SurfaceStage.AddressedRigSlot, SurfaceStage.ActiveOreFamily);
        }

        private float _groundAskedAt;
        /// <summary>So long after an answer without a map the client asks again, while the player looks at the ground.</summary>
        internal const float AsksAgainAfter = 5f;
        /// <summary>The compartment of the ship where the player stood when the view opened.</summary>
        private string _groundSeenFrom;

        /// <summary>In each frame.</summary>
        internal void FollowGround()
        {
            if (SurfaceStage == null) return;
            _siteAsks.Step();
            if (!SurfaceStage.IsExcursionActive) return;
            AimAtThePickedRig();
            var ground = SurfaceStage.Ground;
            if ((ground.Site == null || ground.Refused != null) && Time.unscaledTime - _groundAskedAt >= AsksAgainAfter) AskForTheGround(SurfaceStage.ActiveOreFamily);
        }

        /// <summary>The camera goes by the picked rig, and looks at the ship on its pad while that one is in the bay.</summary>
        private void AimAtThePickedRig()
        {
            if (CameraRig == null || SurfaceStage.LooksAt is not { } at || CameraRig.GroundVehicleTarget == at) return;
            CameraRig.GroundVehicleTarget = at;
            // There is no cab in the ship.
            if (SurfaceStage.IsPickedInBay) CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
        }

        /// <summary>
        /// A rig of the player is on the ground of this site. The view goes by it, and not by the rig that the player looks at: that one can be in the bay
        /// while another one works.
        /// </summary>
        private bool AnyRigOut => TradeState != null && TradeState.Rigs.AnyOnSite;

        /// <summary>Leaves the view of the ground. The rigs stay where they are and go on with what they do.</summary>
        private void LeaveTheGround()
        {
            if (SurfaceStage == null || !SurfaceStage.IsExcursionActive) return;
            _walkedFromTheGround = true;
            ReconcileSurfaceExcursionEnded();
        }

        /// <summary>Opens the view of the ground while the ship stands on a pad and a rig is out there.</summary>
        private void ShowTheRig()
        {
            if (SurfaceStage == null || SurfaceStage.IsExcursionActive || !AnyRigOut || TradeState.SiteOfShip.Length == 0) return;
            _walkedFromTheGround = false;
            // The rig that reported last can be in the bay.
            if (TradeState.Rigs.Rigs.FirstOrDefault(rig => rig.Slot == SurfaceStage.AddressedRigSlot)?.IsOnSite != true && TradeState.Rigs.Rigs.FirstOrDefault(rig => rig.IsOnSite) is { } isOut)
                SurfaceStage.SelectRigSlot(isOut.Slot);
            EnterPlanetarySurfaceStage();
            AskForTheGround(SurfaceStage.ActiveOreFamily);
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
            _groundSeenFrom = _serverShipCompartment;
            // The map around a rig has the ship only while the pad is in its window.
            AskForTheWholeSite();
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
            if (data != null && data["rig"].IsObject && TradeState != null && TradeState.Rigs.IsOfThisShip(data["rig"])) Hud?.Ground?.HearStatus(data["rig"].Int("slot"));
            if (SurfaceStage != null)
            {
                SurfaceStage.ApplyTvStatusFrame(data);
                if (SurfaceStage.IsExcursionActive && !AnyRigOut)
                    ReconcileSurfaceExcursionEnded();
            }
            if (SurfaceStage == null || data == null || !data.IsObject) return;
            // While the player looks at the ground each rig of the ship counts, also one in the bay: the chips and the hopper are all in that map.
            bool isSeen = SurfaceStage.IsExcursionActive && TradeState != null && TradeState.Rigs.IsOfThisShip(data["rig"]);
            bool asks = _ws != null && _ws.IsConnected && !data.Bool("cleared", false) && (isSeen || SurfaceStage.RigOnGround || data.Bool("seated", false));
            if (asks) AskForTheGround(SurfaceStage.ActiveOreFamily);
            if (isSeen && SurfaceStage.Ground.ShowsWhole) AskForTheWholeSite();
            if (!asks || SurfaceStage.ActiveOreFamily != SurfaceStage.QuestTargetFamily) AskQuestReadings();
        }

        /// <summary>A `site.map` frame: the ground around a rig, or the whole site, or why there is none.</summary>
        private void TakeSiteMap(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            if (!data["site"].IsObject && data.Int("width") == 0)
            {
                // No map is no news of where a rig is, so the view stays.
                SurfaceStage?.Ground.TakeRefusal(data.Str("title", string.Empty));
                return;
            }
            Hud?.QuestJournal?.ObserveSiteRigs(data, _ws?.FrameSentMs ?? 0);
            if (SurfaceStage == null) return;
            if (data["site"].Str("view") == "site")
            {
                SurfaceStage.Ground.TakeWhole(data);
                return;
            }
            if (SurfaceStage.TakeQuestReadings(data)) return;
            if (!data["rows"].IsArray || !SurfaceStage.Ground.TakeNear(data)) return;
            SurfaceStage.ApplySiteMapFrame(data);
            var youArr = data["you"].AsArray();
            if (!AnyRigOut) _walkedFromTheGround = false;
            if (!SurfaceStage.IsExcursionActive && SurfaceStage.RigOnGround && !_walkedFromTheGround && youArr != null && youArr.Count >= 2)
                EnterPlanetarySurfaceStage();
            else if (SurfaceStage.IsExcursionActive && !AnyRigOut)
                ReconcileSurfaceExcursionEnded();
        }
    }
}
