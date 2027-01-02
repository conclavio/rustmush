using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Arena
{
    /// <summary>Keys, mouse and driving, and the acts that go out from the controls.</summary>
    public sealed partial class OocArenaController
    {
        public bool TryGetLockedContact(out ArenaContactState contact)
        {
            contact = null;
            if (State?.Contacts == null) return false;
            // By its id, as the screen does: a name can change under the same lock.
            if (State.LockId.Length > 0) contact = State.Contacts.Find(one => one.Id == State.LockId);
            if (contact == null && !string.IsNullOrEmpty(State.LockedDesignator))
                contact = State.Contacts.Find(one => string.Equals(one.Designator, State.LockedDesignator, StringComparison.OrdinalIgnoreCase));
            return contact != null;
        }

        /// <summary>The neutral lock that the pilot was asked about, since when, and whether the answer was given. It stands until that lock ends.</summary>
        private string _neutralAsked = string.Empty;
        private float _neutralSince;
        private bool _neutralGiven;

        private void ForgetNeutral() => (_neutralAsked, _neutralSince, _neutralGiven) = (string.Empty, 0f, false);

        /// <summary>What is left of the time in which a second press fires at a neutral, from 1 down to 0, or null while nothing is asked.</summary>
        internal float? NeutralAskLeft
        {
            get
            {
                if (_neutralAsked.Length == 0 || _neutralGiven || NeutralLockKey() != _neutralAsked) return null;
                float left = 1f - (Time.unscaledTime - _neutralSince) / TacSim.UI.TacSimSecondPress.WindowSeconds;
                return left > 0f ? left : (float?)null;
            }
        }

        /// <summary>The locked contact while it reads neutral, as its match and its id, which stays when `X3` becomes `BA`. Else empty.</summary>
        private string NeutralLockKey() =>
            TryGetLockedContact(out var ct) && !ct.IsWreck && !TacSimGroundCombatTactics.IsFriendlyContact(ct) &&
            TacSimGroundCombatTactics.IsNeutralContact(ct)
                ? $"{State.MatchId}:{(State.LockId.Length > 0 ? State.LockId : ct.Designator)}"
                : string.Empty;

        /// <summary>
        /// Whether a fire control may send its order now (B-115, Q-53-14), asked once for each press. The first
        /// press on a neutral answers with one line that names the relation, and the next one within 8 s fires. After
        /// that this lock is not asked about again. A friendly or a wreck is refused with the reason. The web's
        /// `CockpitStore.fireHeldBack` holds the same rule, without the end of the question.
        /// </summary>
        public bool MayFireAtLock()
        {
            if (!TryGetLockedContact(out var ct)) return true;
            string neutral = NeutralLockKey();
            string line;
            if (ct.IsWreck)
                line = TacSimFightWords.IsWreck(ct.Designator);
            else if (TacSimGroundCombatTactics.IsFriendlyContact(ct))
                line = TacSimFightWords.IsFriend(ct.Designator);
            else if (neutral.Length == 0)
            {
                ForgetNeutral();
                return true;
            }
            else if (neutral == _neutralAsked && (_neutralGiven || NeutralAskLeft != null))
            {
                _neutralGiven = true;
                return true;
            }
            else
            {
                (_neutralAsked, _neutralSince, _neutralGiven) = (neutral, Time.unscaledTime, false);
                line = TacSimFightWords.IsNeutral(ct.Designator);
            }
            OnFireHeldBack?.Invoke(line);
            return false;
        }

        public bool IsPowerNotOnline
        {
            get
            {
                if (State == null || string.IsNullOrWhiteSpace(State.Power)) return false;
                string p = State.Power.Trim().ToLowerInvariant();
                return p == "off" || p == "offline" || p == "starting";
            }
        }

        public bool IsUnarmedHull => State != null && !State.Armed;

        public bool AreAllArenaWeaponsDry()
        {
            if (State == null || State.Weapons == null || State.Weapons.Count == 0)
                return false;
            for (int i = 0; i < State.Weapons.Count; i++)
            {
                var w = State.Weapons[i];
                if (w == null) continue;
                if (w.RoundsMax <= 0 || w.Rounds > 0)
                    return false;
            }
            return true;
        }

        private long _nextHeldThrottleBumpMs;

        private float _desiredLiveSpeedKph;
        private float _desiredLiveHeadingDeg = 90f;
        private float _lastSentSpeedKph;
        private float _lastSentHeadingDeg = -999f;

        public void ExecuteCockpitAction(string verbLine)
        {
            if (string.IsNullOrWhiteSpace(verbLine) || MushProtocol.ContainsControlChars(verbLine)) return;
            string trimmed = verbLine.Trim();
            string low = trimmed.ToLowerInvariant();
            bool wrecked = State != null && State.IsWreck;

            if (low.StartsWith("fire", StringComparison.Ordinal))
            {
                if (!wrecked)
                {
                    // A switch and a rule are no shot.
                    if (!low.StartsWith("fire hold", StringComparison.Ordinal) &&
                        !low.StartsWith("fire free", StringComparison.Ordinal) &&
                        low.IndexOf(" when ", StringComparison.Ordinal) < 0 &&
                        !low.EndsWith(" off", StringComparison.Ordinal))
                    {
                        PlayerRig?.PlayWeaponRecoil();
                        bool isLaser = low.IndexOf("laser", StringComparison.Ordinal) >= 0;
                        TriggerPlayerMuzzleFlash(isLaser);
                    }
                }
            }
            else if (low == "scan")
            {
                if (!wrecked) TriggerRadarPulseVfx();
            }
            else if (low.StartsWith("scan ", StringComparison.Ordinal))
            {
                string target = trimmed.Substring("scan ".Length).Trim();
                if (!MushProtocol.TryValidateSafeCommandToken(target, out string safeTarget))
                    return;
                trimmed = $"scan {safeTarget}";
                if (!wrecked) TriggerRadarPulseVfx();
            }
            else if (low == "stop" || low == "speed 0")
            {
                // COCKPIT_VERBS has no "stop" verb; stopping requires "speed 0" (cockpit.rs:217-235).
                _desiredLiveSpeedKph = 0f;
                _lastSentSpeedKph = 0f;
                State.HasDriveWaypoint = false;
                Throttle.SyncExternalSpeedOrder(0);
                trimmed = "speed 0";
                SyncArenaTacticalVisuals();
            }
            else if (low.StartsWith("drive ", StringComparison.Ordinal))
            {
                string dest = trimmed.Substring("drive ".Length).Trim();
                TryRecordDriveWaypoint(dest);
            }
            else if (low.StartsWith("heading ", StringComparison.Ordinal))
            {
                State.HasDriveWaypoint = false;
                SyncArenaTacticalVisuals();
            }
            else if (low == "emcon")
            {
                // Bare "emcon" is read-only status print (notices.rs:2005); emit explicit toggle "emcon on" / "emcon off".
                trimmed = State.EmconSilent ? "emcon on" : "emcon off";
            }
            // `LOCK nearest WHEN nolock` sets a rule, and goes out as it is.
            else if (low.StartsWith("lock ", StringComparison.Ordinal) && low.IndexOf(" when ", StringComparison.Ordinal) < 0)
            {
                string target = trimmed.Substring("lock ".Length).Trim();
                if (!MushProtocol.TryValidateSafeCommandToken(target, out string safeTarget))
                    return;
                trimmed = $"lock {safeTarget}";
            }

            OnLiveCockpitVerbRequested?.Invoke(trimmed);
        }

        /// <summary>Every key but those that drive goes to the screen of the fight.</summary>
        internal Func<KeyCode, bool, bool> OnFightKey;
        /// <summary>It takes a line that the mouse would send, and answers it with the act of the screen. While that is hidden for a picture, nothing goes out.</summary>
        internal Func<string, bool> ScreenTakesVerb;

        private static readonly KeyCode[] FightKeys =
        {
            KeyCode.Space, KeyCode.V, KeyCode.Q, KeyCode.X, KeyCode.F, KeyCode.G, KeyCode.N, KeyCode.M, KeyCode.Z, KeyCode.L, KeyCode.Y,
        };

        /// <summary>A press in the view is the same act as the button that does it, with its reasons and its question.</summary>
        private void OrderFromView(string verb)
        {
            if (ScreenTakesVerb != null) ScreenTakesVerb(verb);
            else ExecuteCockpitAction(verb);
        }

        private void Handle3DBattlefieldMouseAndKeys()
        {
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            foreach (var key in FightKeys)
                if (TakesKeys && Input.GetKeyDown(key))
                {
                    OnFightKey?.Invoke(key, shiftHeld);
                    break;
                }

            if (!overUi && Input.GetMouseButtonDown(0) && (State == null || !State.IsWreck))
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                    if (Physics.Raycast(ray, out RaycastHit hit, 3500f))
                    {
                        string hn = hit.collider.gameObject.name;
                        if (hn.StartsWith("ArenaContact_", StringComparison.OrdinalIgnoreCase))
                        {
                            string desig = hn.Substring("ArenaContact_".Length);
                            TryLock3DContactDesignator(desig);
                            return;
                        }
                        if (hn.StartsWith("KeySpot_", StringComparison.OrdinalIgnoreCase))
                        {
                            string letter = hn.Substring("KeySpot_".Length);
                            if (MushProtocol.TryValidateSafeCommandToken(letter, out string safeLetter, maxLen: 16))
                                OrderFromView($"drive {safeLetter}");
                            return;
                        }

                        if (shiftHeld)
                        {
                            Vector3 lp = hit.point - ArenaStageOrigin;
                            int cx = TerrainGrid.LocalPosToSiteCellX(lp.x);
                            int cy = TerrainGrid.LocalPosToSiteCellY(lp.z);
                            OrderFromView($"drive {cx},{cy}");
                        }
                    }
                }
            }
        }

        public bool TryLock3DContactDesignator(string designator)
        {
            if (State != null && State.IsWreck) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(designator, out string safeDesig))
                return false;
            // The lock has it already. As on the map, such a press is for nothing else either.
            if (TryGetLockedContact(out var locked) && string.Equals(locked.Designator, safeDesig, StringComparison.OrdinalIgnoreCase)) return true;
            // A friend and a neutral can be locked too: nothing is fired at them without a question.
            OrderFromView($"lock {safeDesig}");
            return true;
        }

        private bool IsDriving => !State.IsWreck && Mathf.Abs(State.SpeedKph) > 0.2f;

        private void StepLiveClientInterpolationAndHelm(float dt)
        {
            long nowMs = CurrentHelmClockMs();
            AskForGround();
            int turnDir = 0;
            bool wrecked = State != null && State.IsWreck;
            bool immobile = State != null && State.Immobile;

            if (!KeyboardSuspended && !wrecked && !IsPowerNotOnline)
            {
                if (!immobile)
                {
                    bool fwdDown = Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow);
                    bool revDown = Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow);
                    bool fwdHeld = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
                    bool revHeld = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);

                    if (fwdDown)
                    {
                        Throttle.Bump(+1, nowMs);
                        _nextHeldThrottleBumpMs = nowMs + ArenaCoalescedThrottle.CoalesceMs;
                    }
                    else if (revDown)
                    {
                        Throttle.Bump(-1, nowMs);
                        _nextHeldThrottleBumpMs = nowMs + ArenaCoalescedThrottle.CoalesceMs;
                    }
                    else if (fwdHeld && !revHeld && nowMs >= _nextHeldThrottleBumpMs)
                    {
                        Throttle.Bump(+1, nowMs);
                        _nextHeldThrottleBumpMs = nowMs + ArenaCoalescedThrottle.CoalesceMs;
                    }
                    else if (revHeld && !fwdHeld && nowMs >= _nextHeldThrottleBumpMs)
                    {
                        Throttle.Bump(-1, nowMs);
                        _nextHeldThrottleBumpMs = nowMs + ArenaCoalescedThrottle.CoalesceMs;
                    }
                }

                bool rightHeld = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
                bool leftHeld = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
                if (rightHeld && !leftHeld) turnDir = +1;
                else if (leftHeld && !rightHeld) turnDir = -1;
            }

            if (turnDir != Helm.Turning)
            {
                if (turnDir == 0) Helm.Stop(nowMs);
                else Helm.Start(turnDir, nowMs);
            }

            Helm.Tick(nowMs);
            Throttle.Tick(nowMs);

            var headingOrders = Helm.TakeOrders();
            for (int i = 0; i < headingOrders.Count; i++)
                OnLiveCockpitVerbRequested?.Invoke(headingOrders[i]);

            var speedOrders = Throttle.TakeOrders();
            for (int i = 0; i < speedOrders.Count; i++)
                OnLiveCockpitVerbRequested?.Invoke(speedOrders[i]);

            float smoothHeading = PredictedHeadingDeg;
            _desiredLiveHeadingDeg = smoothHeading;
            _desiredLiveSpeedKph = TargetCruiseSpeedKph;

            bool withinReckonCap = _lastFrameAnchorMs <= 0L || (nowMs - _lastFrameAnchorMs) <= Helm.ReckonCapMs;
            if (IsDriving && withinReckonCap)
            {
                float mps = State.SpeedKph / 3.6f;
                Vector3 fwd = Quaternion.Euler(0f, smoothHeading, 0f) * Vector3.forward;
                float siteCellM = TerrainGrid.CellSizeM / Math.Max(1, TerrainGrid.SpanCells);
                float minWorldX = TerrainGrid.OriginCellX * siteCellM + 10f;
                float minWorldZ = TerrainGrid.OriginCellY * siteCellM + 10f;
                float maxWorldX = minWorldX + Math.Max(10f, TerrainGrid.Width * TerrainGrid.CellSizeM - 20f);
                float maxWorldZ = minWorldZ + Math.Max(10f, TerrainGrid.Height * TerrainGrid.CellSizeM - 20f);
                State.Xm = Mathf.Clamp(State.Xm + fwd.x * mps * dt, minWorldX, maxWorldX);
                State.Zm = Mathf.Clamp(State.Zm + fwd.z * mps * dt, minWorldZ, maxWorldZ);
            }
            UpdateOwnPlayerRigPose(dt);

            long? secondsLeft = State.TimeLeftNowMs / 1000L;
            if (secondsLeft == _toldSecondsLeft) return;
            _toldSecondsLeft = secondsLeft;
            OnArenaStateUpdated?.Invoke();
        }

        private void TryRecordDriveWaypoint(string dest)
        {
            if (State == null || string.IsNullOrWhiteSpace(dest)) return;
            string clean = dest.Trim();
            int comma = clean.IndexOf(',');
            if (comma > 0 && comma < clean.Length - 1 &&
                int.TryParse(clean.Substring(0, comma).Trim(), out int cx) &&
                int.TryParse(clean.Substring(comma + 1).Trim(), out int cy))
            {
                State.HasDriveWaypoint = true;
                State.DriveWaypointCellX = cx;
                State.DriveWaypointCellY = cy;
                State.DriveWaypointLabel = $"CELL {cx},{cy}";
                SyncArenaTacticalVisuals();
                return;
            }
            if (TerrainGrid?.KeySpots != null)
            {
                for (int i = 0; i < TerrainGrid.KeySpots.Count; i++)
                {
                    var sp = TerrainGrid.KeySpots[i];
                    if (string.Equals(sp.Letter, clean, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(sp.Name, clean, StringComparison.OrdinalIgnoreCase))
                    {
                        State.HasDriveWaypoint = true;
                        State.DriveWaypointCellX = sp.CellX;
                        State.DriveWaypointCellY = sp.CellY;
                        State.DriveWaypointLabel = $"[{sp.Letter}] {(sp.Name ?? string.Empty).ToUpperInvariant()}";
                        SyncArenaTacticalVisuals();
                        return;
                    }
                }
            }
        }
    }
}
