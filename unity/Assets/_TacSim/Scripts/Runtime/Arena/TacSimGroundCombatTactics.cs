using System;
using System.Collections.Generic;
using TacSim.World;

namespace TacSim.Arena
{
    public enum WeaponRangeFitKind
    {
        Unknown = 0,
        NoLock = 1,
        Close = 2,
        Effective = 3,
        Far = 4,
        OutOfRange = 5
    }

    public struct WeaponFitResult
    {
        public WeaponRangeFitKind Fit;
        public string ShortBadge;
        public string LongLabel;
        public int MaxRangeM;
        public int AmmoPercent;
        public bool LowAmmo;
        public bool OutOfAmmo;
        public bool IsColdGun;
        public bool WouldOverheat;
        public int ProjectedHeatPercent;
    }

    public struct ThermalTelemetryResult
    {
        public int Current;
        public int Max;
        public int Percent;
        public int Headroom;
        public bool Overheated;
        public int ReadyVolleyHeat;
        public int VolleyProjectedPercent;
        public bool VolleyWouldOverheat;
    }

    public struct BestWeaponMatchupResult
    {
        public bool Found;
        public string WeaponId;
        public int HitPercent;
        public WeaponRangeFitKind RangeFit;
        public string RangeShortBadge;
        public bool Ready;
        public int ReadyInMs;
        public bool WouldOverheat;
    }

    public struct GroundCombatAlertItem
    {
        public string Id;
        public bool IsDanger;
        public string Label;
        public string Detail;
        public bool CanVent;
        public bool CanStartup;
        public bool CanWeaponsFree;
        public string RescanDesignator;
        public string NextTargetDesignator;
    }

    /// <summary>
    /// Pure ground-combat ballistic, thermal, and target-matchup calculations mirroring
    /// `web/src/lib/tacsim/groundCombatTactics.ts`. Reads strictly from the active cockpit frame
    /// to preserve the arena observer rule (doc 16 §1).
    /// </summary>
    public static class TacSimGroundCombatTactics
    {
        public static WeaponFitResult EvaluateWeaponFit(
            ArenaWeaponSlotState weapon,
            float? lockRangeM,
            int currentHeat,
            int maxHeat,
            bool overheated)
        {
            var result = new WeaponFitResult
            {
                Fit = WeaponRangeFitKind.Unknown,
                ShortBadge = "--",
                LongLabel = "No data",
                AmmoPercent = 100
            };
            if (weapon == null) return result;

            var bands = weapon.BandsCm;
            int maxBandCm = 0;
            int validBandCount = 0;
            if (bands != null)
            {
                for (int i = 0; i < bands.Count; i++)
                {
                    if (bands[i] > 0)
                    {
                        validBandCount++;
                        if (bands[i] > maxBandCm) maxBandCm = bands[i];
                    }
                }
            }
            if (maxBandCm <= 0 && weapon.MaxRangeM > 0.5f)
            {
                maxBandCm = (int)Math.Round(weapon.MaxRangeM * 100.0);
                validBandCount = 1;
            }
            result.MaxRangeM = maxBandCm > 0 ? (int)Math.Round(maxBandCm / 100.0) : 0;

            if (!lockRangeM.HasValue || lockRangeM.Value < 0f)
            {
                result.Fit = WeaponRangeFitKind.NoLock;
                result.ShortBadge = result.MaxRangeM > 0 ? $"{result.MaxRangeM}m" : "--";
                result.LongLabel = result.MaxRangeM > 0 ? $"Max {result.MaxRangeM}m" : "No lock";
            }
            else if (maxBandCm > 0)
            {
                double rangeCm = lockRangeM.Value * 100.0;
                if (rangeCm > maxBandCm)
                {
                    result.Fit = WeaponRangeFitKind.OutOfRange;
                    result.ShortBadge = "OOR";
                    result.LongLabel = "Out of range";
                }
                else if (bands == null || validBandCount <= 1)
                {
                    result.Fit = WeaponRangeFitKind.Effective;
                    result.ShortBadge = "EFF";
                    result.LongLabel = "Effective";
                }
                else
                {
                    var positive = new List<int>(validBandCount);
                    for (int i = 0; i < bands.Count; i++)
                    {
                        if (bands[i] > 0) positive.Add(bands[i]);
                    }
                    if (positive.Count == 2)
                    {
                        if (rangeCm <= positive[0])
                        {
                            result.Fit = WeaponRangeFitKind.Close;
                            result.ShortBadge = "CLS";
                            result.LongLabel = "Close";
                        }
                        else
                        {
                            result.Fit = WeaponRangeFitKind.Far;
                            result.ShortBadge = "FAR";
                            result.LongLabel = "Far";
                        }
                    }
                    else
                    {
                        int closeEdge = positive[0];
                        int effectiveEdge = positive[(positive.Count - 1) / 2];
                        if (rangeCm <= closeEdge)
                        {
                            result.Fit = WeaponRangeFitKind.Close;
                            result.ShortBadge = "CLS";
                            result.LongLabel = "Close";
                        }
                        else if (rangeCm <= effectiveEdge)
                        {
                            result.Fit = WeaponRangeFitKind.Effective;
                            result.ShortBadge = "EFF";
                            result.LongLabel = "Effective";
                        }
                        else
                        {
                            result.Fit = WeaponRangeFitKind.Far;
                            result.ShortBadge = "FAR";
                            result.LongLabel = "Far";
                        }
                    }
                }
            }

            bool hasFiniteAmmo = weapon.RoundsMax > 0;
            if (hasFiniteAmmo)
            {
                int pct = TacSimTradeAndShipState.RoundHalfUpInt((weapon.Rounds * 100.0) / weapon.RoundsMax);
                result.AmmoPercent = Math.Max(0, Math.Min(100, pct));
                result.OutOfAmmo = weapon.Rounds <= 0;
                result.LowAmmo = !result.OutOfAmmo && result.AmmoPercent <= 20;
            }

            result.IsColdGun = weapon.HeatPerShot <= 0;
            if (maxHeat > 0)
            {
                int nextHeat = currentHeat + weapon.HeatPerShot;
                int proj = TacSimTradeAndShipState.RoundHalfUpInt((nextHeat * 100.0) / maxHeat);
                result.ProjectedHeatPercent = Math.Max(0, Math.Min(150, proj));
                // Review B-40: Server refuses heat strictly above ceiling (`now + per_shot > max`, `tacsim/src/arena/heat.rs:143`).
                result.WouldOverheat = !result.IsColdGun && (overheated || nextHeat > maxHeat);
            }

            return result;
        }

        public static ThermalTelemetryResult EvaluateThermalTelemetry(
            int currentHeat,
            int maxHeat,
            bool overheated,
            IReadOnlyList<ArenaWeaponSlotState> weapons)
        {
            var res = new ThermalTelemetryResult
            {
                Current = Math.Max(0, currentHeat),
                Max = Math.Max(0, maxHeat),
                Overheated = overheated
            };
            if (res.Max <= 0) return res;

            res.Percent = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((res.Current * 100.0) / res.Max)));
            res.Headroom = Math.Max(0, res.Max - res.Current);

            int readyHeat = 0;
            if (weapons != null)
            {
                for (int i = 0; i < weapons.Count; i++)
                {
                    var w = weapons[i];
                    if (w == null) continue;
                    bool hasAmmo = w.RoundsMax <= 0 || w.Rounds > 0;
                    if (w.Ready && hasAmmo && w.HeatPerShot > 0)
                        readyHeat += w.HeatPerShot;
                }
            }
            res.ReadyVolleyHeat = readyHeat;
            int proj = TacSimTradeAndShipState.RoundHalfUpInt(((res.Current + readyHeat) * 100.0) / res.Max);
            res.VolleyProjectedPercent = Math.Max(res.Percent, Math.Min(100, proj));
            res.VolleyWouldOverheat = readyHeat > 0 && (overheated || (res.Current + readyHeat) > res.Max);
            return res;
        }

        public static BestWeaponMatchupResult EvaluateBestWeaponForLock(
            IReadOnlyList<ArenaWeaponSlotState> weapons,
            float? lockRangeM,
            int currentHeat,
            int maxHeat,
            bool overheated)
        {
            var best = new BestWeaponMatchupResult();
            if (weapons == null || !lockRangeM.HasValue || lockRangeM.Value < 0f)
                return best;

            for (int i = 0; i < weapons.Count; i++)
            {
                var w = weapons[i];
                if (w == null) continue;
                bool outOfAmmo = w.RoundsMax > 0 && w.Rounds <= 0;
                if (outOfAmmo) continue;
                var fit = EvaluateWeaponFit(w, lockRangeM, currentHeat, maxHeat, overheated);
                if (fit.Fit == WeaponRangeFitKind.OutOfRange) continue;

                bool better = !best.Found;
                if (!better)
                {
                    if (w.Ready != best.Ready)
                        better = w.Ready;
                    else if (w.HitPercent != best.HitPercent)
                        better = w.HitPercent > best.HitPercent;
                    else if (!w.Ready && w.ReadyInMs < best.ReadyInMs)
                        better = true;
                }

                if (better)
                {
                    best.Found = true;
                    best.WeaponId = w.Id ?? string.Empty;
                    best.HitPercent = w.HitPercent;
                    best.RangeFit = fit.Fit;
                    best.RangeShortBadge = fit.ShortBadge;
                    best.Ready = w.Ready;
                    best.ReadyInMs = Math.Max(0, w.ReadyInMs);
                    best.WouldOverheat = fit.WouldOverheat;
                }
            }
            return best;
        }

        /// <summary>
        /// Selects the highest-priority weapon for Gunner Optics &amp; 3D weapon envelope display:
        /// ready loaded weapon (highest hit odds) &gt; soonest cycling loaded weapon &gt; any loaded weapon &gt; first slot.
        /// </summary>
        public static ArenaWeaponSlotState PickActiveDisplayWeapon(IReadOnlyList<ArenaWeaponSlotState> weapons)
        {
            if (weapons == null || weapons.Count == 0) return null;

            ArenaWeaponSlotState bestReady = null;
            ArenaWeaponSlotState soonestCycling = null;
            ArenaWeaponSlotState firstLoaded = null;
            ArenaWeaponSlotState firstAny = null;

            for (int i = 0; i < weapons.Count; i++)
            {
                var w = weapons[i];
                if (w == null) continue;
                if (firstAny == null) firstAny = w;
                bool isDry = w.RoundsMax > 0 && w.Rounds <= 0;
                if (isDry) continue;
                if (firstLoaded == null) firstLoaded = w;
                if (w.Ready)
                {
                    if (bestReady == null || w.HitPercent > bestReady.HitPercent)
                        bestReady = w;
                }
                else if (w.ReadyInMs > 0)
                {
                    if (soonestCycling == null || w.ReadyInMs < soonestCycling.ReadyInMs)
                        soonestCycling = w;
                }
            }

            return bestReady ?? soonestCycling ?? firstLoaded ?? firstAny;
        }

        public static void ComputeSpeedPresets(
            float maxSpeedKph,
            float reverseSpeedKph,
            out int revKph,
            out int halfKph,
            out int maxKph)
        {
            int safeMax = Math.Max(0, (int)Math.Round(maxSpeedKph));
            int safeRev = Math.Abs((int)Math.Round(reverseSpeedKph));
            revKph = safeRev > 0 ? -safeRev : 0;
            halfKph = safeMax >= 10 ? Math.Max(5, (int)Math.Round(safeMax * 0.5)) : safeMax;
            maxKph = safeMax;
        }

        public static string FormatSquadOrderCommand(string allOrderPrefill, string objective, string arg = null)
        {
            string prefix = !string.IsNullOrWhiteSpace(allOrderPrefill)
                ? (allOrderPrefill.EndsWith(" ", StringComparison.Ordinal) ? allOrderPrefill : allOrderPrefill + " ")
                : "ORDER ALL ";
            string obj = (objective ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(obj)) return string.Empty;
            string suffix = !string.IsNullOrWhiteSpace(arg) ? " " + arg.Trim() : string.Empty;
            return $"{prefix}{obj}{suffix}";
        }

        public static string BuildSimAiClassCommand(string tier)
        {
            string norm = (tier ?? string.Empty).Trim().ToUpperInvariant();
            if (norm == "0" || norm == "I" || norm == "II" || norm == "III")
                return $"sim ai class {norm}";
            return "sim ai class I";
        }

        public static readonly string[] SimDoctrineProfiles =
        {
            "Line", "Hunter", "Sniper", "Skirmisher", "Sentry", "Rearguard"
        };

        public static string BuildSimMindProfileCommand(string profile, bool forAiFill)
        {
            string prefix = forAiFill ? "sim ai mind" : "sim mind";
            string raw = (profile ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(raw) || string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
                return $"{prefix} none";
            for (int i = 0; i < SimDoctrineProfiles.Length; i++)
            {
                if (string.Equals(SimDoctrineProfiles[i], raw, StringComparison.OrdinalIgnoreCase))
                    return $"{prefix} Standard profile {SimDoctrineProfiles[i]}";
            }
            return $"{prefix} Standard profile Line";
        }

        public static bool IsFriendlyContact(ArenaContactState c)
        {
            if (c == null) return false;
            if (c.Friendly) return true;
            string rel = (c.Relation ?? string.Empty).Trim().ToLowerInvariant();
            return rel == "friend" || rel == "friendly" || rel == "own" || rel == "ally";
        }

        public static bool IsNeutralContact(ArenaContactState c)
        {
            if (c == null) return false;
            string rel = (c.Relation ?? string.Empty).Trim().ToLowerInvariant();
            return rel == "neutral" || rel == "civilian" || rel == "noncombatant" || rel == "non_combatant" || rel == "unaligned";
        }

        public static List<GroundCombatAlertItem> EvaluateGroundCombatAlerts(ArenaCockpitState s)
        {
            var alerts = new List<GroundCombatAlertItem>(5);
            if (s == null || s.IsWreck) return alerts;

            bool powerCold = string.Equals(s.Power, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Power, "offline", StringComparison.OrdinalIgnoreCase);
            bool powerStarting = string.Equals(s.Power, "starting", StringComparison.OrdinalIgnoreCase);
            bool powerNotOnline = powerCold || powerStarting;
            if (powerCold)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "power_off",
                    IsDanger = false,
                    Label = "REACTOR COLD",
                    Detail = "POWER OFFLINE",
                    CanStartup = true
                });
            }
            else if (powerStarting)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "power_starting",
                    IsDanger = false,
                    Label = "REACTOR STARTING",
                    Detail = "WARMING UP"
                });
            }

            if (s.HeatMax > 0)
            {
                int heatPct = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((s.Heat * 100.0) / s.HeatMax)));
                bool canVent = s.Armed || (!s.Immobile && !powerNotOnline);
                if (s.Overheated)
                {
                    alerts.Add(new GroundCombatAlertItem
                    {
                        Id = "overheat",
                        IsDanger = true,
                        Label = "OVERHEATED",
                        Detail = $"{s.Heat}/{s.HeatMax} ({heatPct}%)",
                        CanVent = canVent
                    });
                }
                else if (heatPct >= 85)
                {
                    alerts.Add(new GroundCombatAlertItem
                    {
                        Id = "heat_critical",
                        IsDanger = false,
                        Label = "HEAT CRITICAL",
                        Detail = $"{s.Heat}/{s.HeatMax} ({heatPct}%)",
                        CanVent = canVent
                    });
                }
            }

            if (s.Immobile)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "immobile",
                    IsDanger = true,
                    Label = "IMMOBILIZED",
                    Detail = "DRIVE DISABLED"
                });
            }
            else if (!powerNotOnline && s.MovementBlocked)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "movement_blocked",
                    IsDanger = false,
                    Label = "PATH BLOCKED",
                    Detail = "OBSTACLE AHEAD"
                });
            }

            if (s.HasReceiver && s.ReceiverReachPercent < 100)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "sensors_jammed",
                    IsDanger = s.ReceiverReachPercent < 50,
                    Label = "SENSORS JAMMED",
                    Detail = $"{s.ReceiverReachPercent}% REACH"
                });
            }

            ArenaContactState lockedContact = null;
            if (!string.IsNullOrEmpty(s.LockedDesignator) && s.Contacts != null)
            {
                for (int ci = 0; ci < s.Contacts.Count; ci++)
                {
                    var ct = s.Contacts[ci];
                    if (ct != null && string.Equals(ct.Designator, s.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                    {
                        lockedContact = ct;
                        break;
                    }
                }
            }
            bool lockedIsWreck = lockedContact != null && lockedContact.IsWreck;
            bool lockedIsFriendly = IsFriendlyContact(lockedContact);
            bool lockedIsNeutral = !lockedIsFriendly && IsNeutralContact(lockedContact);
            bool allWeaponsDry = s.Weapons != null && s.Weapons.Count > 0;
            if (allWeaponsDry)
            {
                for (int wi = 0; wi < s.Weapons.Count; wi++)
                {
                    var wp = s.Weapons[wi];
                    if (wp != null && (wp.RoundsMax <= 0 || wp.Rounds > 0))
                    {
                        allWeaponsDry = false;
                        break;
                    }
                }
            }

            if (!powerNotOnline &&
                s.Armed &&
                !s.WeaponsFree &&
                !string.IsNullOrEmpty(s.LockedDesignator) &&
                !lockedIsWreck &&
                !lockedIsFriendly &&
                !lockedIsNeutral &&
                !allWeaponsDry &&
                !s.Overheated &&
                ((s.Weapons != null && s.Weapons.Count > 0) || (s.Rules != null && s.Rules.Count > 0)))
            {
                int rCount = s.Rules != null ? s.Rules.Count : 0;
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "weapons_hold_lock",
                    IsDanger = false,
                    Label = "HOLD FIRE",
                    Detail = rCount > 0 ? $"{rCount} RULES GATED" : "AUTO-FIRE GATED",
                    CanWeaponsFree = true
                });
            }

            if (lockedIsWreck)
            {
                string nextLiveDesig = string.Empty;
                float bestNextRange = float.PositiveInfinity;
                if (s.Contacts != null)
                {
                    for (int ci = 0; ci < s.Contacts.Count; ci++)
                    {
                        var ct = s.Contacts[ci];
                        if (ct == null || IsFriendlyContact(ct) || IsNeutralContact(ct) || ct.IsWreck || string.IsNullOrEmpty(ct.Designator)) continue;
                        if (string.Equals(ct.Designator, s.LockedDesignator, StringComparison.OrdinalIgnoreCase)) continue;
                        if (ct.RangeM < bestNextRange)
                        {
                            bestNextRange = ct.RangeM;
                            nextLiveDesig = ct.Designator;
                        }
                    }
                }
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "locked_wreck",
                    IsDanger = false,
                    Label = "TARGET WRECKED",
                    Detail = $"{lockedContact.Designator} DESTROYED",
                    NextTargetDesignator = nextLiveDesig
                });
            }
            else if (lockedIsFriendly && lockedContact != null)
            {
                string nextLiveDesig = string.Empty;
                float bestNextRange = float.PositiveInfinity;
                if (s.Contacts != null)
                {
                    for (int ci = 0; ci < s.Contacts.Count; ci++)
                    {
                        var ct = s.Contacts[ci];
                        if (ct == null || IsFriendlyContact(ct) || IsNeutralContact(ct) || ct.IsWreck || string.IsNullOrEmpty(ct.Designator)) continue;
                        if (string.Equals(ct.Designator, s.LockedDesignator, StringComparison.OrdinalIgnoreCase)) continue;
                        if (ct.RangeM < bestNextRange)
                        {
                            bestNextRange = ct.RangeM;
                            nextLiveDesig = ct.Designator;
                        }
                    }
                }
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "locked_friendly",
                    IsDanger = false,
                    Label = "FRIENDLY LOCKED",
                    Detail = $"{lockedContact.Designator} ALLIED",
                    NextTargetDesignator = nextLiveDesig
                });
            }
            else if (lockedIsNeutral && lockedContact != null)
            {
                string nextLiveDesig = string.Empty;
                float bestNextRange = float.PositiveInfinity;
                if (s.Contacts != null)
                {
                    for (int ci = 0; ci < s.Contacts.Count; ci++)
                    {
                        var ct = s.Contacts[ci];
                        if (ct == null || IsFriendlyContact(ct) || IsNeutralContact(ct) || ct.IsWreck || string.IsNullOrEmpty(ct.Designator)) continue;
                        if (string.Equals(ct.Designator, s.LockedDesignator, StringComparison.OrdinalIgnoreCase)) continue;
                        if (ct.RangeM < bestNextRange)
                        {
                            bestNextRange = ct.RangeM;
                            nextLiveDesig = ct.Designator;
                        }
                    }
                }
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "locked_neutral",
                    IsDanger = false,
                    Label = "NEUTRAL LOCKED",
                    Detail = $"{lockedContact.Designator} NEUTRAL",
                    NextTargetDesignator = nextLiveDesig
                });
            }
            else if (lockedContact != null && !lockedIsFriendly && !lockedIsNeutral)
            {
                int ageS = lockedContact.AgeMs / 1000;
                if (ageS >= 10)
                {
                    alerts.Add(new GroundCombatAlertItem
                    {
                        Id = "stale_lock",
                        IsDanger = false,
                        Label = "STALE TARGET PLOT",
                        Detail = $"{lockedContact.Designator} ({ageS}s OLD)",
                        RescanDesignator = lockedContact.Designator
                    });
                }
            }

            var critSections = new List<string>(2);
            if (s.Sections != null)
            {
                for (int i = 0; i < s.Sections.Count; i++)
                {
                    var sec = s.Sections[i];
                    if (sec == null) continue;
                    string cond = (sec.Condition ?? string.Empty).ToLowerInvariant();
                    bool internalDamaged = sec.InternalsMax > 0 && sec.Internals < sec.InternalsMax;
                    bool facetLow = false;
                    if (sec.Facets != null)
                    {
                        for (int f = 0; f < sec.Facets.Count; f++)
                        {
                            var fac = sec.Facets[f];
                            if (fac != null && fac.ArmorMax > 0 && (double)fac.Armor / fac.ArmorMax <= 0.25)
                            {
                                facetLow = true;
                                break;
                            }
                        }
                    }
                    if (cond == "destroyed" || cond == "crippled" || internalDamaged || facetLow)
                    {
                        if (critSections.Count < 2)
                            critSections.Add((sec.Id ?? "SEC").Replace("_", " ").ToUpperInvariant());
                    }
                }
            }
            if (critSections.Count > 0)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "hull_critical",
                    IsDanger = true,
                    Label = "HULL CRITICAL",
                    Detail = string.Join(", ", critSections)
                });
            }

            var dryWeapons = new List<string>(2);
            var lowWeapons = new List<string>(2);
            if (s.Weapons != null)
            {
                for (int i = 0; i < s.Weapons.Count; i++)
                {
                    var w = s.Weapons[i];
                    if (w == null || w.RoundsMax <= 0) continue;
                    if (w.Rounds <= 0)
                    {
                        if (dryWeapons.Count < 2) dryWeapons.Add((w.Id ?? "WPN").ToUpperInvariant());
                    }
                    else if ((double)w.Rounds / w.RoundsMax <= 0.20)
                    {
                        if (lowWeapons.Count < 2) lowWeapons.Add((w.Id ?? "WPN").ToUpperInvariant());
                    }
                }
            }
            if (dryWeapons.Count > 0)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "ammo_empty",
                    IsDanger = true,
                    Label = "AMMO DRY",
                    Detail = string.Join(", ", dryWeapons)
                });
            }
            else if (lowWeapons.Count > 0)
            {
                alerts.Add(new GroundCombatAlertItem
                {
                    Id = "ammo_low",
                    IsDanger = false,
                    Label = "LOW AMMO",
                    Detail = string.Join(", ", lowWeapons)
                });
            }

            return alerts;
        }

        public struct GroundWeaponsReadiness
        {
            public int Total;
            public int Ready;
            public int Cycling;
            public int Dry;
            public int NextReadyMs;
            public bool HasAmmoTracked;
            public int TotalRounds;
            public bool LowAmmo;
            public string Summary;
        }

        public static GroundWeaponsReadiness SummarizeWeaponsReadiness(IReadOnlyList<ArenaWeaponSlotState> weapons)
        {
            var res = new GroundWeaponsReadiness { Summary = string.Empty };
            if (weapons == null || weapons.Count == 0)
                return res;

            res.Total = weapons.Count;
            int minCycleMs = int.MaxValue;
            for (int i = 0; i < weapons.Count; i++)
            {
                var w = weapons[i];
                if (w == null) continue;
                bool isAmmo = w.RoundsMax > 0;
                if (isAmmo)
                {
                    res.HasAmmoTracked = true;
                    res.TotalRounds += Math.Max(0, w.Rounds);
                    if (w.Rounds <= 0)
                        res.Dry++;
                    else if ((double)w.Rounds / w.RoundsMax <= 0.25)
                        res.LowAmmo = true;
                }
                if (w.Ready && (!isAmmo || w.Rounds > 0))
                    res.Ready++;
                else if (w.ReadyInMs > 0 && (!isAmmo || w.Rounds > 0))
                {
                    res.Cycling++;
                    if (w.ReadyInMs < minCycleMs)
                        minCycleMs = w.ReadyInMs;
                }
            }
            if (res.Ready == 0 && minCycleMs < int.MaxValue)
                res.NextReadyMs = minCycleMs;

            var parts = new List<string>(5) { $"{res.Ready}/{res.Total} RDY" };
            if (res.Cycling > 0) parts.Add($"{res.Cycling} CYC");
            if (res.NextReadyMs > 0) parts.Add($"NEXT {res.NextReadyMs / 1000f:0.0}s");
            if (res.Dry > 0) parts.Add($"{res.Dry} DRY");
            if (res.HasAmmoTracked) parts.Add($"{res.TotalRounds} RDS");
            res.Summary = string.Join(" · ", parts);
            return res;
        }

        public static string FormatWeaponsReadinessRich(IReadOnlyList<ArenaWeaponSlotState> weapons)
        {
            var r = SummarizeWeaponsReadiness(weapons);
            if (r.Total == 0) return string.Empty;
            string col = r.Dry > 0 ? "#FF6655" : (r.LowAmmo || r.Ready == 0 ? "#FFCC55" : "#77EEAA");
            return $"<color={col}><b>WPN {r.Summary}</b></color>";
        }

        public struct RangeAdviceResult
        {
            public bool HasAdvice;
            public bool Optimal;
            public int CloseMeters;
            public string Label;
        }

        public static RangeAdviceResult EvaluateRangeAdvice(
            IReadOnlyList<ArenaWeaponSlotState> weapons,
            float? lockRangeM)
        {
            var res = new RangeAdviceResult { Label = string.Empty };
            if (weapons == null || !lockRangeM.HasValue || lockRangeM.Value < 0f)
                return res;

            double rangeCm = lockRangeM.Value * 100.0;
            int bestOptimalEdgeCm = 0;

            for (int i = 0; i < weapons.Count; i++)
            {
                var w = weapons[i];
                if (w == null) continue;
                bool outOfAmmo = w.RoundsMax > 0 && w.Rounds <= 0;
                if (outOfAmmo) continue;

                var positive = new List<int>(4);
                if (w.BandsCm != null)
                {
                    for (int b = 0; b < w.BandsCm.Count; b++)
                    {
                        if (w.BandsCm[b] > 0) positive.Add(w.BandsCm[b]);
                    }
                }
                if (positive.Count == 0 && w.MaxRangeM > 0.5f)
                    positive.Add((int)Math.Round(w.MaxRangeM * 100.0));
                if (positive.Count == 0) continue;

                int optimalEdgeCm = positive.Count <= 2
                    ? positive[0]
                    : positive[(positive.Count - 1) / 2];

                if (rangeCm <= optimalEdgeCm)
                {
                    return new RangeAdviceResult
                    {
                        HasAdvice = true,
                        Optimal = true,
                        CloseMeters = 0,
                        Label = "OPTIMAL"
                    };
                }
                if (optimalEdgeCm > bestOptimalEdgeCm)
                    bestOptimalEdgeCm = optimalEdgeCm;
            }

            if (bestOptimalEdgeCm <= 0)
                return res;

            int closeM = Math.Max(1, (int)Math.Ceiling((rangeCm - bestOptimalEdgeCm) / 100.0));
            return new RangeAdviceResult
            {
                HasAdvice = true,
                Optimal = false,
                CloseMeters = closeM,
                Label = $"CLOSE {closeM}m"
            };
        }

        public static string FormatRangeAdviceRich(
            IReadOnlyList<ArenaWeaponSlotState> weapons,
            float? lockRangeM)
        {
            var adv = EvaluateRangeAdvice(weapons, lockRangeM);
            if (!adv.HasAdvice) return string.Empty;
            string col = adv.Optimal ? "#77EEAA" : "#FFCC55";
            return $"<color={col}>[{adv.Label}]</color>";
        }

        public static string[] BuildGroundStancePresetCommands(string preset, bool hasEcm = true, bool canMove = true)
        {
            string norm = (preset ?? string.Empty).Trim().ToLowerInvariant();
            var cmds = new List<string>(3);
            if (norm == "ambush" || norm == "silent")
            {
                if (hasEcm) cmds.Add("emcon off");
                cmds.Add("fire hold");
                if (canMove) cmds.Add("speed 0");
                return cmds.ToArray();
            }
            if (hasEcm) cmds.Add("emcon on");
            cmds.Add("fire free");
            return cmds.ToArray();
        }

        public struct GroundVolleyPlanResult
        {
            public string[] SafeCommands;
            public int SafeCount;
            public int TotalCount;
            public bool WouldOverheat;
            public string ButtonLabel;
        }

        public static GroundVolleyPlanResult EvaluateGroundVolleyPlan(
            ArenaCockpitState s,
            float? lockRangeM)
        {
            var empty = new GroundVolleyPlanResult { SafeCommands = Array.Empty<string>(), ButtonLabel = "VOLLEY" };
            if (s == null || s.IsWreck || !s.Armed || s.Weapons == null || s.Weapons.Count == 0)
                return empty;
            bool powerNotOnline = string.Equals(s.Power, "off", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Power, "offline", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Power, "starting", StringComparison.OrdinalIgnoreCase);
            if (powerNotOnline)
                return empty;
            if (!string.IsNullOrEmpty(s.LockedDesignator) && s.Contacts != null)
            {
                for (int ci = 0; ci < s.Contacts.Count; ci++)
                {
                    var ct = s.Contacts[ci];
                    if (ct != null && string.Equals(ct.Designator, s.LockedDesignator, StringComparison.OrdinalIgnoreCase))
                    {
                        if (ct.IsWreck || IsFriendlyContact(ct) || IsNeutralContact(ct))
                            return empty;
                        break;
                    }
                }
            }

            var eligible = new List<(string id, int hitPct, int heat)>(s.Weapons.Count);
            for (int i = 0; i < s.Weapons.Count; i++)
            {
                var w = s.Weapons[i];
                if (w == null || !w.Ready || string.IsNullOrEmpty(w.Id)) continue;
                bool outOfAmmo = w.RoundsMax > 0 && w.Rounds <= 0;
                if (outOfAmmo) continue;
                var fit = EvaluateWeaponFit(w, lockRangeM, s.Heat, s.HeatMax, s.Overheated);
                if (fit.Fit == WeaponRangeFitKind.OutOfRange) continue;
                if (!TacSim.Net.MushProtocol.TryValidateSafeCommandToken(w.Id, out string safeId)) continue;
                eligible.Add((safeId, w.HitPercent, Math.Max(0, w.HeatPerShot)));
            }
            if (eligible.Count == 0) return empty;

            eligible.Sort((a, b) => b.hitPct.CompareTo(a.hitPct));
            var safeCmds = new List<string>(eligible.Count);
            int runningHeat = s.Heat;
            for (int i = 0; i < eligible.Count; i++)
            {
                var e = eligible[i];
                if (e.heat <= 0 || s.HeatMax <= 0)
                {
                    safeCmds.Add($"fire {e.id}");
                }
                // Review B-197 / B-40: Server `heat.rs:143` overheats only strictly `heat > heat_max`.
                else if (!s.Overheated && runningHeat + e.heat <= s.HeatMax)
                {
                    runningHeat += e.heat;
                    safeCmds.Add($"fire {e.id}");
                }
            }
            if (safeCmds.Count == 0) return empty;

            bool wouldOverheat = safeCmds.Count < eligible.Count;
            return new GroundVolleyPlanResult
            {
                SafeCommands = safeCmds.ToArray(),
                SafeCount = safeCmds.Count,
                TotalCount = eligible.Count,
                WouldOverheat = wouldOverheat,
                ButtonLabel = wouldOverheat ? $"SAFE x{safeCmds.Count}" : $"VOLLEY x{safeCmds.Count}"
            };
        }

        public struct OwnArmorAdvisoryResult
        {
            public bool Valid;
            public int OverallPct;
            public string WeakestFacet;
            public int WeakestPct;
            public bool Critical;
            public int AngleOffsetDeg;
            public string AngleLabel;
            public string SummaryRich;
        }

        /// <summary>
        /// The armor left on each facing, as a percentage of the plate of every section that faces that way.
        /// `allCur` and `allMax` are the armor left and the whole armor over all facings.
        /// </summary>
        public static Dictionary<string, int> ArmorPctByFacet(IReadOnlyList<ArenaSectionState> sections, out int allCur, out int allMax)
        {
            var curByFacet = new Dictionary<string, int>(6, StringComparer.OrdinalIgnoreCase);
            var maxByFacet = new Dictionary<string, int>(6, StringComparer.OrdinalIgnoreCase);
            allCur = 0;
            allMax = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                if (sec?.Facets == null) continue;
                for (int f = 0; f < sec.Facets.Count; f++)
                {
                    var fac = sec.Facets[f];
                    if (fac == null || fac.ArmorMax <= 0) continue;
                    string key = (fac.Id ?? "front").Trim().ToLowerInvariant();
                    curByFacet.TryGetValue(key, out int pc);
                    maxByFacet.TryGetValue(key, out int pm);
                    int clamped = Math.Max(0, fac.Armor);
                    curByFacet[key] = pc + clamped;
                    maxByFacet[key] = pm + fac.ArmorMax;
                    allCur += clamped;
                    allMax += fac.ArmorMax;
                }
            }
            var pctByFacet = new Dictionary<string, int>(6, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in maxByFacet)
                pctByFacet[kv.Key] = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((curByFacet[kv.Key] * 100.0) / kv.Value)));
            return pctByFacet;
        }

        public static OwnArmorAdvisoryResult EvaluateOwnArmorAdvisory(IReadOnlyList<ArenaSectionState> sections)
        {
            var res = new OwnArmorAdvisoryResult { WeakestFacet = string.Empty, AngleLabel = string.Empty, SummaryRich = string.Empty };
            if (sections == null || sections.Count == 0) return res;

            var pctByFacet = ArmorPctByFacet(sections, out int allCur, out int allMax);
            if (allMax <= 0) return res;

            bool internalDmg = false;
            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                if (sec != null && sec.InternalsMax > 0 && sec.Internals < sec.InternalsMax)
                    internalDmg = true;
            }

            int overallPct = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((allCur * 100.0) / allMax)));
            string weakestFacet = "front";
            int weakestPct = 101;
            foreach (var kv in pctByFacet)
            {
                if (kv.Value < weakestPct)
                {
                    weakestPct = kv.Value;
                    weakestFacet = kv.Key;
                }
            }

            int frontPct = pctByFacet.TryGetValue("front", out int fp) ? fp : 100;
            int leftPct = pctByFacet.TryGetValue("left", out int lp) ? lp : 0;
            int rightPct = pctByFacet.TryGetValue("right", out int rp) ? rp : 0;
            int angleOffset = 0;
            string angleLbl = string.Empty;
            if (frontPct <= 30 && (leftPct >= 50 || rightPct >= 50))
            {
                if (leftPct >= rightPct)
                {
                    angleOffset = 60;
                    angleLbl = "ANGLE L";
                }
                else
                {
                    angleOffset = -60;
                    angleLbl = "ANGLE R";
                }
            }

            bool crit = weakestPct <= 30 || internalDmg;
            string weakUp = weakestFacet.ToUpperInvariant();
            string angleTag = angleOffset != 0 ? $" · {angleLbl}" : string.Empty;
            string rich = weakestPct < 80
                ? $"<color={(crit ? "#FF6655" : "#FFCC55")}><b>WEAK {weakUp} {weakestPct}%{angleTag}</b></color>"
                : string.Empty;

            return new OwnArmorAdvisoryResult
            {
                Valid = true,
                OverallPct = overallPct,
                WeakestFacet = weakestFacet,
                WeakestPct = weakestPct,
                Critical = crit,
                AngleOffsetDeg = angleOffset,
                AngleLabel = angleLbl,
                SummaryRich = rich
            };
        }

        public struct ClosestThreatAdvisoryResult
        {
            public bool Found;
            public string Designator;
            public int RangeM;
            public int BearingDeg;
            public bool RearOrFlank;
            public bool DangerClose;
            public string RichTag;
        }

        public static ClosestThreatAdvisoryResult EvaluateClosestThreatAdvisory(
            IReadOnlyList<ArenaContactState> contacts,
            float ownHeadingDeg)
        {
            var res = new ClosestThreatAdvisoryResult { Designator = string.Empty, RichTag = string.Empty };
            if (contacts == null || contacts.Count == 0) return res;

            ArenaContactState nearest = null;
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                if (c == null || c.IsWreck || IsFriendlyContact(c) || IsNeutralContact(c) || string.IsNullOrEmpty(c.Designator)) continue;
                if (nearest == null || c.RangeM < nearest.RangeM)
                    nearest = c;
            }
            if (nearest == null) return res;

            int rangeM = Math.Max(0, (int)Math.Round(nearest.RangeM));
            int brg = (((int)Math.Round(nearest.BearingDeg) % 360) + 360) % 360;
            float signedRel = ((nearest.BearingDeg - ownHeadingDeg + 540f) % 360f) - 180f;
            bool rearOrFlank = Math.Abs(signedRel) >= 120f;
            bool dangerClose = rangeM <= 150;
            string safeDesig = TacSim.Net.MushProtocol.EscapeUnityRichText(nearest.Designator);
            string suffix = rearOrFlank ? " REAR!" : (dangerClose ? " CLOSE!" : string.Empty);
            string col = (rearOrFlank || dangerClose) ? "#FF6655" : "#FFCC55";
            return new ClosestThreatAdvisoryResult
            {
                Found = true,
                Designator = nearest.Designator,
                RangeM = rangeM,
                BearingDeg = brg,
                RearOrFlank = rearOrFlank,
                DangerClose = dangerClose,
                RichTag = $"<color={col}><b>FOE {safeDesig} {rangeM}m @ {brg:000}°{suffix}</b></color>"
            };
        }

        public struct ExposedRearOpportunityResult
        {
            public bool Found;
            public string Designator;
            public int RangeM;
            public int HitOddsPct;
            public string RichTag;
        }

        public static ExposedRearOpportunityResult EvaluateExposedRearOpportunity(
            IReadOnlyList<ArenaContactState> contacts,
            string currentLockDesignator = null)
        {
            var res = new ExposedRearOpportunityResult { Designator = string.Empty, RichTag = string.Empty };
            if (contacts == null || contacts.Count == 0) return res;

            string curLock = (currentLockDesignator ?? string.Empty).Trim();
            ArenaContactState best = null;
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                if (c == null || c.IsWreck || IsFriendlyContact(c) || IsNeutralContact(c) || string.IsNullOrEmpty(c.Designator)) continue;
                if (!string.Equals(c.Aspect, "rear", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(curLock) && string.Equals(c.Designator, curLock, StringComparison.OrdinalIgnoreCase)) continue;
                if (best == null || c.HitOddsPct > best.HitOddsPct ||
                    (c.HitOddsPct == best.HitOddsPct && c.RangeM < best.RangeM))
                {
                    best = c;
                }
            }
            if (best == null) return res;

            int rangeM = Math.Max(0, (int)Math.Round(best.RangeM));
            string safeDesig = TacSim.Net.MushProtocol.EscapeUnityRichText(best.Designator);
            return new ExposedRearOpportunityResult
            {
                Found = true,
                Designator = best.Designator,
                RangeM = rangeM,
                HitOddsPct = best.HitOddsPct,
                RichTag = $"<color=#66FFAA><b>REAR OPEN: {safeDesig} ({rangeM}m)</b></color>"
            };
        }

        public static bool HasPendingDetachmentOrder(ArenaDetachmentState det)
        {
            return det != null &&
                   det.MyOrder != null &&
                   string.IsNullOrEmpty(det.MyOrder.Response) &&
                   (!string.IsNullOrEmpty(det.WilcoCommand) || !string.IsNullOrEmpty(det.NegativeCommand));
        }

        public struct UnscannedContactAdvisoryResult
        {
            public bool Found;
            public string Designator;
            public int RangeM;
            public bool Unclassified;
            public string RichTag;
        }

        public static UnscannedContactAdvisoryResult EvaluateUnscannedContactAdvisory(
            IReadOnlyList<ArenaContactState> contacts)
        {
            var res = new UnscannedContactAdvisoryResult { Designator = string.Empty, RichTag = string.Empty };
            if (contacts == null || contacts.Count == 0) return res;

            ArenaContactState bestUnid = null;
            ArenaContactState bestUnscanned = null;
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                if (c == null || c.IsWreck || IsFriendlyContact(c) || IsNeutralContact(c) || string.IsNullOrEmpty(c.Designator)) continue;
                string rel = (c.Relation ?? string.Empty).Trim().ToLowerInvariant();
                string cls = (c.ClassLabel ?? string.Empty).Trim().ToLowerInvariant();
                bool isUnid = rel == "unknown" || string.IsNullOrEmpty(cls) || cls == "unknown" || cls == "unidentified";
                if (isUnid)
                {
                    if (bestUnid == null || c.RangeM < bestUnid.RangeM)
                        bestUnid = c;
                }
                else if (string.IsNullOrEmpty(c.ConditionBands))
                {
                    if (bestUnscanned == null || c.RangeM < bestUnscanned.RangeM)
                        bestUnscanned = c;
                }
            }

            var pick = bestUnid ?? bestUnscanned;
            if (pick == null) return res;
            int rangeM = Math.Max(0, (int)Math.Round(pick.RangeM));
            string safeDesig = TacSim.Net.MushProtocol.EscapeUnityRichText(pick.Designator);
            bool unid = bestUnid != null;
            return new UnscannedContactAdvisoryResult
            {
                Found = true,
                Designator = pick.Designator,
                RangeM = rangeM,
                Unclassified = unid,
                RichTag = unid
                    ? $"<color=#77DDFF><b>UNID {safeDesig} ({rangeM}m)</b></color>"
                    : $"<color=#77DDFF><b>SCAN {safeDesig} ({rangeM}m)</b></color>"
            };
        }

        public struct CrippledFinishOpportunityResult
        {
            public bool Found;
            public string Designator;
            public int RangeM;
            public int CriticalSections;
            public int HitOddsPct;
            public string RichTag;
        }

        public static CrippledFinishOpportunityResult EvaluateCrippledFinishOpportunity(
            IReadOnlyList<ArenaContactState> contacts,
            string currentLockDesignator = null)
        {
            var res = new CrippledFinishOpportunityResult { Designator = string.Empty, RichTag = string.Empty };
            if (contacts == null || contacts.Count == 0) return res;

            string curLock = (currentLockDesignator ?? string.Empty).Trim();
            ArenaContactState best = null;
            int bestCrit = 0;

            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                if (c == null || c.IsWreck || IsFriendlyContact(c) || IsNeutralContact(c) || string.IsNullOrEmpty(c.Designator)) continue;
                if (!string.IsNullOrEmpty(curLock) && string.Equals(c.Designator, curLock, StringComparison.OrdinalIgnoreCase)) continue;

                int critCount = 0;
                string bands = c.ConditionBands ?? string.Empty;
                for (int b = 0; b < bands.Length; b++)
                {
                    char ch = char.ToLowerInvariant(bands[b]);
                    if (ch == 'r' || ch == 'd') critCount++;
                }
                if (critCount == 0 && string.Equals(c.HealthWord, "crippled", StringComparison.OrdinalIgnoreCase))
                    critCount = 1;
                if (critCount == 0) continue;

                if (best == null ||
                    critCount > bestCrit ||
                    (critCount == bestCrit && c.HitOddsPct > best.HitOddsPct) ||
                    (critCount == bestCrit && c.HitOddsPct == best.HitOddsPct && c.RangeM < best.RangeM))
                {
                    best = c;
                    bestCrit = critCount;
                }
            }

            if (best == null) return res;
            int rangeM = Math.Max(0, (int)Math.Round(best.RangeM));
            string safeDesig = TacSim.Net.MushProtocol.EscapeUnityRichText(best.Designator);
            return new CrippledFinishOpportunityResult
            {
                Found = true,
                Designator = best.Designator,
                RangeM = rangeM,
                CriticalSections = bestCrit,
                HitOddsPct = best.HitOddsPct,
                RichTag = $"<color=#FFAA44><b>FINISH: {safeDesig} ({rangeM}m)</b></color>"
            };
        }

        public static string FormatScopeAndEcmBadgeRich(string scope, bool hasEcm, bool emconSilent)
        {
            string low = (scope ?? "clear").Trim().ToLowerInvariant();
            string scopePart = low == "hostile"
                ? "<color=#FF6655><b>SCOPE HOSTILE</b></color>"
                : (low == "unidentified"
                    ? "<color=#FFCC55><b>SCOPE UNID</b></color>"
                    : "<color=#66EEAA>SCOPE CLEAR</color>");
            if (!hasEcm) return scopePart;
            string ecmPart = emconSilent
                ? " · <color=#99AABB>ECM SILENT</color>"
                : " · <color=#55EEFF><b>ECM JAM</b></color>";
            return scopePart + ecmPart;
        }

        public static string FormatRelativeArcBadge(float targetBearingDeg, float ownHeadingDeg)
        {
            float signed = (((targetBearingDeg - ownHeadingDeg + 540f) % 360f) + 360f) % 360f - 180f;
            int rel = (int)Math.Round(signed);
            int abs = Math.Abs(rel);
            if (abs <= 15) return "AHEAD";
            if (abs >= 165) return "ASTERN";
            return rel > 0 ? $"STBD {abs}°" : $"PORT {abs}°";
        }

        public static string FormatMindStatusBadgeRich(ArenaMindState mind)
        {
            if (mind == null) return string.Empty;
            string cls = (mind.ClassWord ?? "0").Trim();
            if (mind.IsOff || cls == "0")
                return "<color=#FFAA44><b>MIND: ROM FALLBACK</b></color>";
            string prof = mind.ActiveProfileName;
            string safeCls = TacSim.Net.MushProtocol.EscapeUnityRichText(cls.ToUpperInvariant());
            if (!string.IsNullOrEmpty(prof))
            {
                string safeProf = TacSim.Net.MushProtocol.EscapeUnityRichText(prof.ToUpperInvariant());
                return $"<color=#88CCFF>MIND: {safeProf} ({safeCls})</color>";
            }
            return $"<color=#88CCFF>MIND: CLASS {safeCls}</color>";
        }

        public static string FormatSectionHealthSummary(IReadOnlyList<ArenaSectionState> sections)
        {
            if (sections == null || sections.Count == 0) return string.Empty;
            int intact = 0, scarred = 0, crit = 0, destroyed = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                if (sec == null) continue;
                string cond = (sec.Condition ?? string.Empty).Trim().ToLowerInvariant();
                int pct = sec.InternalsMax > 0 ? TacSimTradeAndShipState.RoundHalfUpInt(sec.Internals * 100.0 / sec.InternalsMax) : 100;
                if (pct <= 0 || cond == "destroyed") destroyed++;
                else if (pct < 45 || cond == "crippled") crit++;
                else if (pct < 80 || cond == "damaged" || cond == "scarred") scarred++;
                else intact++;
            }
            var parts = new List<string>(4) { $"{intact}/{sections.Count} INTACT" };
            if (scarred > 0) parts.Add($"{scarred} SCAR");
            if (crit > 0) parts.Add($"{crit} CRIT");
            if (destroyed > 0) parts.Add($"{destroyed} LOST");
            return string.Join(" · ", parts);
        }

        public static string FormatGroundMotorStatusRich(string motorGoal, string motorOutcome, string posture)
        {
            var parts = new List<string>(2);
            string goal = (motorGoal ?? string.Empty).Trim();
            string outcome = (motorOutcome ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(goal))
            {
                string safeGoal = TacSim.Net.MushProtocol.EscapeUnityRichText(goal.ToUpperInvariant());
                if (string.IsNullOrEmpty(outcome))
                    parts.Add($"<color=#66EEFF><b>AUTO-DRIVE: {safeGoal}</b></color>");
                else if (outcome == "arrived")
                    parts.Add($"<color=#77FF99><b>ARRIVED: {safeGoal}</b></color>");
                else if (outcome == "no_route")
                    parts.Add($"<color=#FFAA44><b>NO ROUTE: {safeGoal}</b></color>");
                else
                    parts.Add($"<color=#AABBCC>DRIVE {safeGoal}: {TacSim.Net.MushProtocol.EscapeUnityRichText(outcome.Replace("_", " ").ToUpperInvariant())}</color>");
            }

            string rawPosture = (posture ?? string.Empty).Trim().ToLowerInvariant();
            if (rawPosture == "return" || rawPosture == "guard" || rawPosture == "hold")
            {
                parts.Add($"<color=#AADDFF>POSTURE: {rawPosture.ToUpperInvariant()}</color>");
            }

            return parts.Count > 0 ? string.Join("  ·  ", parts) : string.Empty;
        }

        public static void BuildGroundEvadeBreakCommands(
            float targetBearingDeg,
            float maxSpeedKph,
            out string headingCmd,
            out string speedCmd)
        {
            int opp = ((((int)Math.Round(targetBearingDeg) + 180) % 360) + 360) % 360;
            int spd = maxSpeedKph > 0.5f ? (int)Math.Round(maxSpeedKph) : 60;
            headingCmd = $"HEADING {opp} QUIET";
            speedCmd = $"SPEED {spd} QUIET";
        }

        public static string FormatIncomingHullImpactRich(IReadOnlyList<ArenaCombatNotice> notices)
        {
            if (notices == null || notices.Count == 0) return string.Empty;
            string best = string.Empty;
            int bestRank = 0;
            for (int i = 0; i < notices.Count; i++)
            {
                var n = notices[i];
                if (n == null || string.IsNullOrEmpty(n.Kind)) continue;
                string sec = TacSim.Net.MushProtocol.EscapeUnityRichText((n.Section ?? string.Empty).Replace("_", " ").Trim().ToUpperInvariant());
                if (n.Kind == "section_lost")
                {
                    best = !string.IsNullOrEmpty(sec)
                        ? $"<color=#FF4444><b>BREACH: {sec} LOST!</b></color>"
                        : "<color=#FF4444><b>SECTION BREACHED!</b></color>";
                    bestRank = 3;
                }
                else if (n.Kind == "disabled" && bestRank < 2)
                {
                    best = "<color=#FF6633><b>DRIVE DISABLED!</b></color>";
                    bestRank = 2;
                }
                else if ((n.Kind == "struck" || n.Kind == "struck_spent") && bestRank < 1)
                {
                    best = !string.IsNullOrEmpty(sec)
                        ? $"<color=#FFAA44><b>IMPACT: {sec} STRUCK</b></color>"
                        : "<color=#FFAA44><b>HULL IMPACT!</b></color>";
                    bestRank = 1;
                }
            }
            return best;
        }

        public static string FormatGroundForceBalanceRich(IReadOnlyList<ArenaContactState> contacts, bool ownIsWreck)
        {
            if (contacts == null || contacts.Count == 0) return string.Empty;
            int allies = 0;
            int hostiles = 0;
            for (int i = 0; i < contacts.Count; i++)
            {
                var c = contacts[i];
                if (c == null || c.IsWreck) continue;
                string rel = (c.Relation ?? string.Empty).Trim().ToLowerInvariant();
                if (IsFriendlyContact(c))
                    allies++;
                else if (!IsNeutralContact(c) && (rel == "hostile" || rel != "unknown"))
                    hostiles++;
            }
            if (hostiles == 0) return string.Empty;
            int ownSide = (ownIsWreck ? 0 : 1) + allies;
            if (ownSide > hostiles)
                return $"<color=#66FF99><b>ODDS {ownSide}v{hostiles} ADV</b></color>";
            if (ownSide < hostiles)
                return $"<color=#FF7766><b>OUTNUMBERED {ownSide}v{hostiles}</b></color>";
            return $"<color=#AADDFF>ODDS {ownSide}v{hostiles}</color>";
        }

        public static string FormatWeaponArmedSpecRich(ArenaWeaponSlotState w)
        {
            if (w == null || w.ArmedSlot <= 0) return string.Empty;
            var sb = new System.Text.StringBuilder(48);
            sb.Append($"AUTO #{w.ArmedSlot}");
            if (w.ArmedMinPercent > 0)
                sb.Append($" >={w.ArmedMinPercent}%");
            if (!string.IsNullOrWhiteSpace(w.ArmedAspects))
                sb.Append($" {TacSim.Net.MushProtocol.EscapeUnityRichText(w.ArmedAspects.Trim().ToUpperInvariant())}");
            if (w.ArmedKeeps > 0)
                sb.Append($" KEEP {w.ArmedKeeps}");
            if (w.ArmedMinRangeM >= 0 && w.ArmedMaxRangeM >= 0)
                sb.Append($" {w.ArmedMinRangeM}-{w.ArmedMaxRangeM}m");
            else if (w.ArmedMaxRangeM >= 0)
                sb.Append($" <={w.ArmedMaxRangeM}m");
            else if (w.ArmedMinRangeM >= 0)
                sb.Append($" >={w.ArmedMinRangeM}m");
            return $"<color=#77DDFF>[{sb}]</color>";
        }

        public static string FormatDetachmentRosterSummary(ArenaDetachmentState det)
        {
            if (det == null || det.Slots == null || det.Slots.Count == 0) return string.Empty;
            int players = 0;
            int npcs = 0;
            int bots = 0;
            string leaderCs = string.Empty;
            for (int i = 0; i < det.Slots.Count; i++)
            {
                var s = det.Slots[i];
                if (s == null) continue;
                string ctrl = (s.Controller ?? string.Empty).Trim().ToLowerInvariant();
                if (ctrl == "player") players++;
                else if (ctrl == "npc") npcs++;
                else bots++;
                if (det.LeaderSlot.HasValue && s.Slot == det.LeaderSlot.Value)
                    leaderCs = s.Callsign ?? string.Empty;
            }
            var mix = new List<string>(3);
            if (players > 0) mix.Add($"{players}P");
            if (npcs > 0) mix.Add($"{npcs}NPC");
            if (bots > 0) mix.Add($"{bots}AI");
            string mixPart = mix.Count > 0 ? $" ({string.Join("/", mix)})" : string.Empty;
            string ldrPart = !string.IsNullOrEmpty(leaderCs) ? $" · LDR {leaderCs.ToUpperInvariant()}" : string.Empty;
            return $"SQUAD {det.Slots.Count}{mixPart}{ldrPart}";
        }

        public static string FormatCriticalFatalVitalsRich(ArenaContactState ct, IReadOnlyList<string> scanSections)
        {
            if (ct == null || ct.FatalSections == null || ct.FatalSections.Count == 0 ||
                scanSections == null || scanSections.Count == 0 || string.IsNullOrEmpty(ct.ConditionBands))
                return string.Empty;
            var crits = new List<string>(2);
            int lim = Math.Min(scanSections.Count, ct.ConditionBands.Length);
            for (int i = 0; i < lim; i++)
            {
                char band = char.ToLowerInvariant(ct.ConditionBands[i]);
                if (band != 'r' && band != 'd') continue;
                string secName = (scanSections[i] ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(secName)) continue;
                for (int fi = 0; fi < ct.FatalSections.Count; fi++)
                {
                    if (string.Equals(ct.FatalSections[fi]?.Trim(), secName, StringComparison.OrdinalIgnoreCase))
                    {
                        crits.Add(TacSim.Net.MushProtocol.EscapeUnityRichText(secName.Replace("_", " ").ToUpperInvariant()));
                        break;
                    }
                }
            }
            if (crits.Count == 0) return string.Empty;
            return $"<color=#FF5544><b>KILL SHOT: {string.Join(", ", crits)} CRITICAL!</b></color>";
        }

        public static string FormatGroundWreckDebriefSummary(ArenaCockpitState s)
        {
            if (s == null) return string.Empty;
            int shots = s.MatchHits + s.MatchMisses;
            int accPct = shots > 0 ? TacSimTradeAndShipState.RoundHalfUpInt((s.MatchHits * 100.0) / shots) : 0;
            string accStr = shots > 0 ? $"{s.MatchHits}/{shots} ({accPct}%)" : "0/0";
            string modeWord = string.IsNullOrWhiteSpace(s.Mode) ? "SKIRMISH" : s.Mode.Trim().ToUpperInvariant();
            string matchLabel = s.MatchId > 0 ? $"Match #{s.MatchId}" : "Arena";
            string timePart = s.ArenaClockMs > 0
                ? $" · Time {TacSimArenaReplayModel.FormatClockText(s.ArenaClockMs)}"
                : string.Empty;
            string heatPart = s.HeatMax > 0 ? $" · Heat {s.Heat}/{s.HeatMax}" : string.Empty;
            return $"{matchLabel} Debrief ({modeWord}) · Kills {s.MatchKills} · Hits {accStr}{timePart} · Red {s.RedAliveCount} vs Blue {s.BlueAliveCount}{heatPart}";
        }

        public static string FormatGroundThrottleGearBadge(
            float speedKph,
            float maxSpeedKph,
            float reverseSpeedKph,
            bool immobile)
        {
            if (immobile) return "[IMMOBILE]";
            if (Math.Abs(speedKph) < 0.5f) return "[STOP]";
            if (speedKph < 0f)
            {
                float revCap = Math.Max(1f, Math.Abs(reverseSpeedKph));
                int pct = Math.Min(100, Math.Max(1, TacSimTradeAndShipState.RoundHalfUpInt(Math.Abs(speedKph) * 100.0 / revCap)));
                return $"[REV {pct}%]";
            }
            float fwdCap = Math.Max(1f, maxSpeedKph);
            int fwdPct = Math.Min(100, Math.Max(1, TacSimTradeAndShipState.RoundHalfUpInt(speedKph * 100.0 / fwdCap)));
            return fwdPct >= 85 ? $"[FLANK {fwdPct}%]" : $"[CRUISE {fwdPct}%]";
        }

        public static string FormatLockedWeaponOddsRich(IReadOnlyList<ArenaWeaponSlotState> weapons)
        {
            if (weapons == null || weapons.Count == 0) return string.Empty;
            var parts = new List<string>(4);
            int lim = Math.Min(4, weapons.Count);
            for (int i = 0; i < lim; i++)
            {
                var w = weapons[i];
                if (w == null || string.IsNullOrEmpty(w.Id) || w.HitPercent <= 0) continue;
                if (w.RoundsMax > 0 && w.Rounds <= 0) continue;
                string col = w.HitPercent >= 65 ? "#66FF99" : (w.HitPercent >= 40 ? "#FFCC55" : "#FF8877");
                string safeId = TacSim.Net.MushProtocol.EscapeUnityRichText(w.Id.Replace("_", " ").ToUpperInvariant());
                parts.Add($"<color={col}>{safeId} {w.HitPercent}%</color>");
            }
            if (parts.Count == 0) return string.Empty;
            return $"<color=#99CCEE>ODDS:</color> {string.Join(" · ", parts)}";
        }

        public static string FormatClockPosition(double bearingDeg, double headingDeg)
        {
            double delta = ((bearingDeg - headingDeg) % 360.0 + 360.0) % 360.0;
            int hour = ((int)Math.Round(delta / 30.0)) % 12;
            return $"{(hour == 0 ? 12 : hour)} O'CLOCK";
        }
    }
}
