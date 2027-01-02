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
            if (State == null || string.IsNullOrEmpty(State.LockedDesignator) || State.Contacts == null)
                return false;
            for (int i = 0; i < State.Contacts.Count; i++)
            {
                if (string.Equals(State.Contacts[i].Designator, State.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                {
                    contact = State.Contacts[i];
                    return true;
                }
            }
            return false;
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

        /// <summary>
        /// Wave 209: Returns the 1-based index and total count of live hostile contacts for the active lock.
        /// </summary>
        public bool TryGetLockedHostileIndex(out int indexOneBased, out int totalHostiles)
        {
            indexOneBased = 0;
            totalHostiles = 0;
            if (State?.Contacts == null) return false;
            string locked = State.LockedDesignator ?? string.Empty;
            for (int i = 0; i < State.Contacts.Count; i++)
            {
                var ct = State.Contacts[i];
                if (ct == null || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct) || ct.IsWreck || string.IsNullOrEmpty(ct.Designator))
                    continue;
                totalHostiles++;
                if (!string.IsNullOrEmpty(locked) &&
                    string.Equals(ct.Designator, locked, StringComparison.OrdinalIgnoreCase))
                {
                    indexOneBased = totalHostiles;
                }
            }
            return indexOneBased > 0;
        }

        /// <summary>
        /// Wave 209: Deterministically cycles live hostile contacts forward (`+1`, `[Tab]`) or reverse (`-1`, `[Shift+Tab]`)
        /// starting from the currently locked designator.
        /// </summary>
        public bool TryCycleHostileDesignator(int direction, out string designator, out int indexOneBased, out int totalHostiles)
        {
            designator = string.Empty;
            indexOneBased = 0;
            totalHostiles = 0;
            if (State?.Contacts == null || State.Contacts.Count == 0)
                return false;

            var hostiles = new List<string>(State.Contacts.Count);
            string locked = State.LockedDesignator ?? string.Empty;
            int curIdx = -1;
            for (int i = 0; i < State.Contacts.Count; i++)
            {
                var ct = State.Contacts[i];
                if (ct == null || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct) || ct.IsWreck || string.IsNullOrEmpty(ct.Designator))
                    continue;
                if (!string.IsNullOrEmpty(locked) &&
                    string.Equals(ct.Designator, locked, StringComparison.OrdinalIgnoreCase))
                {
                    curIdx = hostiles.Count;
                }
                hostiles.Add(ct.Designator);
            }

            totalHostiles = hostiles.Count;
            if (totalHostiles == 0) return false;

            int dir = direction < 0 ? -1 : 1;
            int nextIdx = curIdx < 0
                ? (dir < 0 ? totalHostiles - 1 : 0)
                : (curIdx + dir + totalHostiles) % totalHostiles;
            designator = hostiles[nextIdx];
            indexOneBased = nextIdx + 1;
            return true;
        }

        public int? AutoLockRuleSlot
        {
            get
            {
                if (State?.Rules == null) return null;
                for (int i = 0; i < State.Rules.Count; i++)
                {
                    if (string.Equals(State.Rules[i].Action, "lock", StringComparison.OrdinalIgnoreCase))
                        return State.Rules[i].Slot;
                }
                return null;
            }
        }

        public bool HasAutoLockRule => AutoLockRuleSlot.HasValue;

        public bool HasAutoFireRule
        {
            get
            {
                if (State?.Rules == null) return false;
                for (int i = 0; i < State.Rules.Count; i++)
                {
                    if (string.Equals(State.Rules[i].Action, "fire", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
        }

        public void ToggleAutoLockRule()
        {
            int? slot = AutoLockRuleSlot;
            if (slot.HasValue)
            {
                OnLiveCockpitVerbRequested?.Invoke($"MIND RULE {slot.Value} OFF");
            }
            else
            {
                OnLiveCockpitVerbRequested?.Invoke("LOCK nearest WHEN nolock");
            }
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

        public void SetAutoFireRule(int minOddsPct, bool enable, string weaponId = "ALL")
        {
            if (State != null && State.IsWreck) return;
            if (enable && IsUnarmedHull) return;
            string safeWeapon = "ALL";
            if (!string.IsNullOrWhiteSpace(weaponId) && !string.Equals(weaponId, "ALL", StringComparison.OrdinalIgnoreCase))
            {
                if (!MushProtocol.TryValidateSafeCommandToken(weaponId, out string validWpn, maxLen: 32))
                    return;
                safeWeapon = validWpn;
            }

            int floorPct = State != null ? Mathf.Clamp(State.OddsFloorPercent, 0, 100) : 0;
            int clampedOdds = Mathf.Clamp(Mathf.Max(minOddsPct, floorPct), 10, 100);
            if (enable)
            {
                if (State != null && !State.WeaponsFree)
                    OnLiveCockpitVerbRequested?.Invoke("FIRE FREE");
                // A standing rule cannot ask about a neutral, so it fires only at a lock known to be hostile.
                OnLiveCockpitVerbRequested?.Invoke($"FIRE {safeWeapon} WHEN odds >= {clampedOdds} AND target = best_hostile");
                return;
            }

            bool clearedAny = false;
            if (State?.Rules != null)
            {
                for (int i = 0; i < State.Rules.Count; i++)
                {
                    if (string.Equals(State.Rules[i].Action, "fire", StringComparison.OrdinalIgnoreCase))
                    {
                        OnLiveCockpitVerbRequested?.Invoke($"MIND RULE {State.Rules[i].Slot} OFF");
                        clearedAny = true;
                    }
                }
            }
            if (!clearedAny)
                OnLiveCockpitVerbRequested?.Invoke($"FIRE {safeWeapon} OFF");
        }

        public void ToggleAutoFireRule(int minOddsPct, string weaponId = "ALL")
        {
            SetAutoFireRule(minOddsPct, enable: !HasAutoFireRule, weaponId: weaponId);
        }

        public bool SwitchMindProfile(string profileName)
        {
            if (State == null || State.IsWreck || State.Mind == null || string.IsNullOrWhiteSpace(profileName)) return false;
            bool mindOnRom = State.Mind.IsOff || string.Equals(State.Mind.ClassWord, "0", StringComparison.OrdinalIgnoreCase);
            if (mindOnRom) return false;
            if (State.IsMindSwitchCoolingDown) return false;
            if (!MushProtocol.TryValidateSafeCommandToken(profileName, out string safeName, maxLen: 32))
                return false;
            if (string.Equals(State.Mind.ActiveProfileName, safeName, StringComparison.OrdinalIgnoreCase))
                return false;
            OnLiveCockpitVerbRequested?.Invoke($"MIND PROFILE {safeName}");
            return true;
        }

        public bool SetHullPosture(string postureWord)
        {
            if (State == null || State.IsWreck || string.IsNullOrWhiteSpace(postureWord)) return false;
            string low = postureWord.Trim().ToLowerInvariant();
            if (low != "return" && low != "guard" && low != "hold") return false;
            if (string.Equals(State.Posture, low, StringComparison.OrdinalIgnoreCase))
                return false;
            OnLiveCockpitVerbRequested?.Invoke($"MIND POSTURE {low}");
            return true;
        }

        public bool ClearStandingRuleSlot(int slot)
        {
            if (State != null && State.IsWreck) return false;
            if (slot <= 0 || slot > 32) return false;
            OnLiveCockpitVerbRequested?.Invoke($"MIND RULE {slot} OFF");
            return true;
        }

        public bool TryGetLockedContactBearingDeg(out float bearingDeg)
        {
            bearingDeg = 0f;
            if (State == null || string.IsNullOrEmpty(State.LockedDesignator)) return false;
            if (PlayerRig?.Root != null && TryGetContactWorldPosition(State.LockedDesignator, out Vector3 targetPos))
            {
                Vector3 d = targetPos - PlayerRig.Root.transform.position;
                if (d.sqrMagnitude > 0.25f)
                {
                    bearingDeg = ((Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg) % 360f + 360f) % 360f;
                    return true;
                }
            }
            for (int i = 0; i < State.Contacts.Count; i++)
            {
                if (string.Equals(State.Contacts[i].Designator, State.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                {
                    bearingDeg = ((State.Contacts[i].BearingDeg % 360f) + 360f) % 360f;
                    return true;
                }
            }
            return false;
        }

        public bool FaceLockedTarget()
        {
            return SteerRelativeToLockedTarget(0);
        }

        public bool FlankLockedTarget(int deltaDeg)
        {
            if (TryGetLockedContact(out var ct) && ct != null &&
                (ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct)))
                return false;
            return SteerRelativeToLockedTarget(deltaDeg);
        }

        public bool EvadeBreakLockedTarget()
        {
            if (State == null || State.IsWreck || State.Immobile || IsPowerNotOnline || !TryGetLockedContactBearingDeg(out float bearingDeg))
                return false;
            if (TryGetLockedContact(out var ct) && ct != null &&
                (ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct)))
                return false;
            TacSimGroundCombatTactics.BuildGroundEvadeBreakCommands(bearingDeg, State.MaxSpeedKph, out _, out _);
            bool turned = SteerRelativeToLockedTarget(180);
            int maxKph = State.MaxSpeedKph > 0.5f ? Mathf.RoundToInt(State.MaxSpeedKph) : 60;
            SetPresetSpeedKph(maxKph);
            return turned;
        }

        private bool SteerRelativeToLockedTarget(int deltaDeg)
        {
            if (State == null || State.IsWreck || State.Immobile || IsPowerNotOnline || !TryGetLockedContactBearingDeg(out float bearingDeg))
                return false;
            int rounded = (((Mathf.RoundToInt(bearingDeg) + deltaDeg) % 360) + 360) % 360;
            Helm.Steer(rounded * 1000, CurrentHelmClockMs());
            var orders = Helm.TakeOrders();
            if (orders.Count > 0)
            {
                for (int i = 0; i < orders.Count; i++)
                    OnLiveCockpitVerbRequested?.Invoke(orders[i]);
            }
            else
            {
                OnLiveCockpitVerbRequested?.Invoke($"HEADING {rounded} QUIET");
            }
            return true;
        }

        public bool EngageLockedTargetWithSquad()
        {
            if (State == null || State.IsWreck || string.IsNullOrEmpty(State.LockedDesignator))
                return false;
            if (TryGetLockedContact(out var ct) && ct != null &&
                (ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct)))
                return false;
            if (!MushProtocol.TryValidateSafeCommandToken(State.LockedDesignator, out string safeDesig))
                return false;
            string cmd = TacSimGroundCombatTactics.FormatSquadOrderCommand(
                State.Detachment?.AllOrderPrefill, "ENGAGE", safeDesig);
            OnLiveCockpitVerbRequested?.Invoke(cmd);
            return true;
        }

        public bool InterceptLockedTarget()
        {
            if (State == null || State.IsWreck || State.Immobile || IsPowerNotOnline || !TryGetLockedContact(out var ct) || ct == null || ct.IsWreck)
                return false;
            if (ct.CellX < 0 || ct.CellY < 0)
                return false;
            OnLiveCockpitVerbRequested?.Invoke($"drive {ct.CellX},{ct.CellY}");
            return true;
        }

        public bool SetPresetSpeedKph(int targetKph)
        {
            if (State == null || State.IsWreck || State.Immobile || IsPowerNotOnline) return false;
            long nowMs = CurrentHelmClockMs();
            Throttle.Set(targetKph, nowMs);
            Throttle.Flush(nowMs);
            var orders = Throttle.TakeOrders();
            if (orders.Count > 0)
            {
                for (int i = 0; i < orders.Count; i++)
                    OnLiveCockpitVerbRequested?.Invoke(orders[i]);
            }
            else
            {
                int clamped = Mathf.Clamp(targetKph, -Mathf.Abs(Mathf.RoundToInt(State.ReverseSpeedKph)), Mathf.Max(0, Mathf.RoundToInt(State.MaxSpeedKph)));
                OnLiveCockpitVerbRequested?.Invoke($"SPEED {clamped} QUIET");
            }
            return true;
        }

        public bool SteerCardinalHeading(int headingDeg)
        {
            if (State == null || State.IsWreck || State.Immobile || IsPowerNotOnline) return false;
            int norm = ((headingDeg % 360) + 360) % 360;
            Helm.Steer(norm * 1000, CurrentHelmClockMs());
            var orders = Helm.TakeOrders();
            if (orders.Count > 0)
            {
                for (int i = 0; i < orders.Count; i++)
                    OnLiveCockpitVerbRequested?.Invoke(orders[i]);
            }
            else
            {
                OnLiveCockpitVerbRequested?.Invoke($"HEADING {norm} QUIET");
            }
            return true;
        }

        public bool IssueSquadTacticalOrder(string objective, string arg = null)
        {
            if (State == null || State.IsWreck || string.IsNullOrWhiteSpace(objective)) return false;
            string effectiveArg = arg;
            if (string.IsNullOrWhiteSpace(effectiveArg) &&
                string.Equals(objective.Trim(), "SUPPORT", StringComparison.OrdinalIgnoreCase))
            {
                if (TryGetLockedContact(out var lockedCt) &&
                    lockedCt != null &&
                    !lockedCt.IsWreck &&
                    TacSimGroundCombatTactics.IsFriendlyContact(lockedCt) &&
                    !string.IsNullOrWhiteSpace(lockedCt.Designator))
                {
                    effectiveArg = lockedCt.Designator.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(State.Callsign))
                {
                    effectiveArg = State.Callsign.Trim();
                }
            }
            string cmd = TacSimGroundCombatTactics.FormatSquadOrderCommand(
                State.Detachment?.AllOrderPrefill, objective, effectiveArg);
            if (string.IsNullOrEmpty(cmd)) return false;
            OnLiveCockpitVerbRequested?.Invoke(cmd);
            return true;
        }

        public bool TryGetPrimaryWeaponGunnery(out ArenaWeaponSlotState primary)
        {
            primary = null;
            if (State?.Weapons == null || State.Weapons.Count == 0) return false;
            primary = State.Weapons[0];
            return primary != null;
        }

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

        public bool HasNoReadyArenaWeapon() =>
            State?.Weapons != null && State.Weapons.Count > 0 && MsUntilAMountIsReady() != 0;

        /// <summary>How long until the first loaded mount can fire, counted on from its frame: 0 when one can fire
        /// now, -1 when none has a time.</summary>
        private long MsUntilAMountIsReady()
        {
            long soonest = -1;
            long sinceFrameMs = CurrentHelmClockMs() - State.WeaponsReadAtMs;
            for (int i = 0; i < State.Weapons.Count; i++)
            {
                var w = State.Weapons[i];
                if (w == null || (w.RoundsMax > 0 && w.Rounds <= 0)) continue;
                if (w.Ready) return 0;
                if (w.ReadyInMs <= 0) continue;
                long left = Math.Max(0L, w.ReadyInMs - sinceFrameMs);
                if (soonest < 0 || left < soonest) soonest = left;
            }
            return soonest;
        }

        /// <summary>True when a mount can fire. If not, says when, so that a fire key is never dropped in silence.</summary>
        private bool HasReadyMountOrSaysWhen()
        {
            if (!HasNoReadyArenaWeapon()) return true;
            long ms = MsUntilAMountIsReady();
            OnFireHeldBack?.Invoke(ms > 0
                ? $"Reloading: ready in {ms / 1000f:0.0} s. Nothing was fired."
                : (AreAllArenaWeaponsDry() ? "Out of ammunition. Nothing was fired." : "No mount is ready. Nothing was fired."));
            return false;
        }

        /// <summary>
        /// Keys 1 to 4 set the throttle while a unit is driven in the arena. The action bar must leave them
        /// alone there, so that one press sends one command.
        /// </summary>
        public static bool IsThrottleKey(KeyCode key) => key >= KeyCode.Alpha1 && key <= KeyCode.Alpha4;

        public bool HandleArenaCombatHotkey(KeyCode key, bool shiftHeld = false)
        {
            if (KeyboardSuspended) return false;
            bool wrecked = State != null && State.IsWreck;
            bool immobile = State != null && State.Immobile;
            bool powerNotOnline = IsPowerNotOnline;
            bool unarmed = IsUnarmedHull;
            bool lockedTargetWrecked = TryGetLockedContact(out var lockedCt) && lockedCt != null && lockedCt.IsWreck;
            switch (key)
            {
                case KeyCode.Space:
                    if (wrecked || powerNotOnline || unarmed || !HasReadyMountOrSaysWhen() || !MayFireAtLock()) return false;
                    ExecuteCockpitAction("fire");
                    return true;
                case KeyCode.V:
                    OnToggleCameraViewRequested?.Invoke();
                    return true;
                case KeyCode.Q:
                    OnCycleOpticsZoomRequested?.Invoke();
                    return true;
                case KeyCode.Alpha1:
                    if (wrecked || immobile || powerNotOnline) return false;
                    ExecuteCockpitAction("throttle slow");
                    return true;
                case KeyCode.Alpha2:
                    if (wrecked || immobile || powerNotOnline) return false;
                    ExecuteCockpitAction("throttle half");
                    return true;
                case KeyCode.Alpha3:
                    if (wrecked || immobile || powerNotOnline) return false;
                    ExecuteCockpitAction("throttle cruise");
                    return true;
                case KeyCode.Alpha4:
                    if (wrecked || immobile || powerNotOnline) return false;
                    ExecuteCockpitAction("throttle full");
                    return true;
                case KeyCode.Alpha0:
                    if (wrecked || immobile || powerNotOnline) return false;
                    ExecuteCockpitAction("speed 0");
                    return true;
                case KeyCode.X:
                    if (wrecked || immobile || powerNotOnline) return false;
                    long stopNowMs = CurrentHelmClockMs();
                    Helm.Stop(stopNowMs);
                    Throttle.Stop(stopNowMs);
                    ExecuteCockpitAction("speed 0");
                    return true;
                case KeyCode.F:
                    if (wrecked) return false;
                    if (shiftHeld)
                    {
                        if (!HasAutoFireRule && (powerNotOnline || unarmed || AreAllArenaWeaponsDry())) return false;
                        ToggleAutoFireRule(minOddsPct: 60);
                        return true;
                    }
                    if (unarmed || powerNotOnline || AreAllArenaWeaponsDry()) return false;
                    ExecuteCockpitAction(State != null && State.WeaponsFree ? "fire hold" : "fire free");
                    return true;
                case KeyCode.G:
                    if (wrecked || powerNotOnline || unarmed || !HasReadyMountOrSaysWhen() || !MayFireAtLock()) return false;
                    ExecuteCockpitAction("fire all");
                    return true;
                case KeyCode.N:
                    if (shiftHeld)
                    {
                        if (wrecked) return false;
                        if (State?.Detachment != null &&
                            !State.DetachmentProjectionInvalid &&
                            State.Detachment.MyOrder != null &&
                            !string.Equals(State.Detachment.MyOrder.Response, "negative", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrEmpty(State.Detachment.NegativeCommand))
                        {
                            OnLiveCockpitVerbRequested?.Invoke(State.Detachment.NegativeCommand);
                            return true;
                        }
                        return false;
                    }
                    if (wrecked || lockedTargetWrecked) return false;
                    ExecuteCockpitAction("scan");
                    return true;
                case KeyCode.M:
                    if (wrecked || (State != null && State.EcmExplicitlyAbsent && !State.HasEcm)) return false;
                    ExecuteCockpitAction("emcon");
                    return true;
                case KeyCode.Z:
                    if (wrecked || (State != null && string.Equals(State.Power, "starting", StringComparison.OrdinalIgnoreCase)))
                        return false;
                    ExecuteCockpitAction("startup");
                    return true;
                case KeyCode.L:
                    if (wrecked) return false;
                    ToggleAutoLockRule();
                    return true;
                case KeyCode.Y:
                    if (wrecked) return false;
                    if (State?.Detachment != null &&
                        !State.DetachmentProjectionInvalid &&
                        State.Detachment.MyOrder != null &&
                        !string.Equals(State.Detachment.MyOrder.Response, "wilco", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(State.Detachment.WilcoCommand))
                    {
                        OnLiveCockpitVerbRequested?.Invoke(State.Detachment.WilcoCommand);
                        return true;
                    }
                    return false;
                default:
                    return false;
            }
        }
        private long _nextHeldThrottleBumpMs;

        private float _desiredLiveSpeedKph;
        private float _desiredLiveHeadingDeg = 90f;
        private float _lastSentSpeedKph;
        private float _lastSentHeadingDeg = -999f;
        private float _nextLiveHelmSendTime;

        /// <summary>Where a bare advance goes: the match's objective, or else the first named spot of the map.</summary>
        private bool TryResolveDefaultAdvanceSpot(out string spot)
        {
            spot = string.Empty;
            if (State != null && State.HasDynamicObjective &&
                MushProtocol.TryValidateSafeCommandToken(State.ObjectiveLetter, out spot, maxLen: 16))
                return true;
            return TerrainGrid?.KeySpots != null && TerrainGrid.KeySpots.Count > 0 &&
                   MushProtocol.TryValidateSafeCommandToken(TerrainGrid.KeySpots[0].Letter, out spot, maxLen: 16);
        }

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
            else if (low == "order all advance")
            {
                // ORDER <squad|ALL> ADVANCE <spot> requires a spot argument (orders.rs:191-193).
                if (TryResolveDefaultAdvanceSpot(out string advanceSpot)) trimmed = $"order all advance {advanceSpot}";
            }
            // `LOCK nearest WHEN nolock` sets a rule, and goes out as it is.
            else if (low.StartsWith("lock ", StringComparison.Ordinal) && low.IndexOf(" when ", StringComparison.Ordinal) < 0)
            {
                string target = trimmed.Substring("lock ".Length).Trim();
                if (!MushProtocol.TryValidateSafeCommandToken(target, out string safeTarget))
                    return;
                trimmed = $"lock {safeTarget}";
            }
            else if (low.StartsWith("throttle ", StringComparison.Ordinal))
            {
                string arg = low.Substring("throttle ".Length).Trim();
                if (arg == "slow") _desiredLiveSpeedKph = State.MaxSpeedKph * 0.25f;
                else if (arg == "half") _desiredLiveSpeedKph = State.MaxSpeedKph * 0.5f;
                else if (arg == "cruise") _desiredLiveSpeedKph = State.MaxSpeedKph * 0.75f;
                else if (arg == "full") _desiredLiveSpeedKph = State.MaxSpeedKph;
                int rounded = Mathf.RoundToInt(_desiredLiveSpeedKph);
                trimmed = $"speed {rounded}";
                _lastSentSpeedKph = rounded;
                Throttle.SyncExternalSpeedOrder(rounded);
            }

            OnLiveCockpitVerbRequested?.Invoke(trimmed);
        }

        /// <summary>The new screen of a fight stands: every key but those that drive goes to it, and a press in the view is an act of it.</summary>
        internal Func<bool> ScreenHasKeys;
        internal Func<KeyCode, bool, bool> OnFightKey;
        /// <summary>It takes a line that the mouse would send, and answers it with the act of the screen.</summary>
        internal Func<string, bool> ScreenTakesVerb;

        private static readonly KeyCode[] FightKeys =
        {
            KeyCode.Space, KeyCode.V, KeyCode.Q, KeyCode.X, KeyCode.F, KeyCode.G, KeyCode.N, KeyCode.M, KeyCode.Z, KeyCode.L, KeyCode.Y,
        };

        /// <summary>A press in the view: on the new screen it is the same act as the button that does it, with its reasons and its question.</summary>
        private void OrderFromView(string verb)
        {
            if (ScreenTakesVerb?.Invoke(verb) != true) ExecuteCockpitAction(verb);
        }

        private void Handle3DBattlefieldMouseAndKeys()
        {
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (ScreenHasKeys?.Invoke() == true)
            {
                bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                foreach (var key in FightKeys)
                    if (TakesKeys && Input.GetKeyDown(key))
                    {
                        OnFightKey?.Invoke(key, shiftHeld);
                        break;
                    }
            }
            else if (TakesKeys)
            {
                bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.Space)) HandleArenaCombatHotkey(KeyCode.Space);
                else if (Input.GetKeyDown(KeyCode.V)) HandleArenaCombatHotkey(KeyCode.V);
                else if (Input.GetKeyDown(KeyCode.Q)) HandleArenaCombatHotkey(KeyCode.Q);
                else if (Input.GetKeyDown(KeyCode.Alpha1)) HandleArenaCombatHotkey(KeyCode.Alpha1);
                else if (Input.GetKeyDown(KeyCode.Alpha2)) HandleArenaCombatHotkey(KeyCode.Alpha2);
                else if (Input.GetKeyDown(KeyCode.Alpha3)) HandleArenaCombatHotkey(KeyCode.Alpha3);
                else if (Input.GetKeyDown(KeyCode.Alpha4)) HandleArenaCombatHotkey(KeyCode.Alpha4);
                else if (Input.GetKeyDown(KeyCode.Alpha0)) HandleArenaCombatHotkey(KeyCode.Alpha0);
                else if (Input.GetKeyDown(KeyCode.X)) HandleArenaCombatHotkey(KeyCode.X);
                else if (Input.GetKeyDown(KeyCode.F)) HandleArenaCombatHotkey(KeyCode.F, shiftHeld);
                else if (Input.GetKeyDown(KeyCode.G)) HandleArenaCombatHotkey(KeyCode.G);
                else if (Input.GetKeyDown(KeyCode.N)) HandleArenaCombatHotkey(KeyCode.N, shiftHeld);
                else if (Input.GetKeyDown(KeyCode.M)) HandleArenaCombatHotkey(KeyCode.M);
                else if (Input.GetKeyDown(KeyCode.Z)) HandleArenaCombatHotkey(KeyCode.Z);
                else if (Input.GetKeyDown(KeyCode.L)) HandleArenaCombatHotkey(KeyCode.L);
                else if (Input.GetKeyDown(KeyCode.Y)) HandleArenaCombatHotkey(KeyCode.Y);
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
                        if (ScreenHasKeys?.Invoke() != true && ((State != null && State.Immobile) || IsPowerNotOnline))
                            return;
                        if (hn.StartsWith("KeySpot_", StringComparison.OrdinalIgnoreCase))
                        {
                            string letter = hn.Substring("KeySpot_".Length);
                            if (MushProtocol.TryValidateSafeCommandToken(letter, out string safeLetter, maxLen: 16))
                                OrderFromView($"drive {safeLetter}");
                            return;
                        }

                        if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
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
            // A friend and a neutral can be locked there: nothing is fired at them without a question.
            if (ScreenTakesVerb?.Invoke($"lock {safeDesig}") == true) return true;
            if (State?.Contacts != null)
            {
                for (int i = 0; i < State.Contacts.Count; i++)
                {
                    var ct = State.Contacts[i];
                    if (ct != null && string.Equals(ct.Designator, safeDesig, StringComparison.OrdinalIgnoreCase))
                    {
                        if (ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct))
                            return false;
                        break;
                    }
                }
            }
            ExecuteCockpitAction($"lock {safeDesig}");
            return true;
        }

        public bool CanSteerLiveArenaHelm => !KeyboardSuspended && (State == null || !State.IsWreck) && !IsPowerNotOnline;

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
