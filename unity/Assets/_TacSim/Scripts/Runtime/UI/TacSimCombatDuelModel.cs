// Pure DOM-free C# Combat Duel, Armor Breach / Time-to-Kill (TTK), Thermal
// Sustainability & Space Torpedo Screen Saturation engine (Content Studio PR 12).
using System;
using System.Collections.Generic;
using System.Globalization;

namespace TacSim.UI
{
    public sealed class DuelWeaponBreakdown
    {
        public string SlotId = string.Empty;
        public string WeaponRef = string.Empty;
        public string Label = string.Empty;
        public bool InRange;
        public int HitProbPct;
        public double RawDps;
        public double EffectiveDps;
        public double HeatPerSec;
    }

    public sealed class DuelSimulationResult
    {
        public string TargetLabel = string.Empty;
        public double RangeM;
        public string TargetFacet = "front";
        public int TargetArmor;
        public int TargetInternals;
        public double TotalEffectiveDps;
        public double? TimeToBreachS;
        public double? TimeToKillS;
        public double NetHeatPerSec;
        public double? OverheatTimeS;
        public string ThermalStatus = string.Empty;
        public readonly List<DuelWeaponBreakdown> Weapons = new List<DuelWeaponBreakdown>();
    }

    public sealed class SpaceScreenSimulation
    {
        public int SalvoSize;
        public int DefenceLasers;
        public int RotaryPds;
        public int InterceptedCount;
        public int LeakerCount;
        public int ExpectedHullDamage;
        public string ScreenRating = string.Empty;
    }

    public static class TacSimCombatDuelModel
    {
        private struct WeaponSpec
        {
            public string Label;
            public int CycleMs;
            public int Burst;
            public double Damage;
            public double Heat;
            public double MaxRangeM;
            public double InnerRangeM;
            public double InnerMrad;
            public double OuterMrad;
        }

        private static WeaponSpec LookupWeapon(string refId)
        {
            switch (refId)
            {
                case "tacsim.weapon.cannon_105":
                    return new WeaponSpec { Label = "105 mm Cannon", CycleMs = 15000, Burst = 1, Damage = 45, Heat = 0, MaxRangeM = 3000, InnerRangeM = 1500, InnerMrad = 3, OuterMrad = 6 };
                case "tacsim.weapon.autocannon_30":
                    return new WeaponSpec { Label = "30 mm Autocannon", CycleMs = 4000, Burst = 3, Damage = 10, Heat = 0, MaxRangeM = 2000, InnerRangeM = 1000, InnerMrad = 4, OuterMrad = 8 };
                case "tacsim.weapon.laser_mk1":
                    return new WeaponSpec { Label = "Mk1 Pulse Laser", CycleMs = 5000, Burst = 1, Damage = 28, Heat = 24, MaxRangeM = 2200, InnerRangeM = 1100, InnerMrad = 1.5, OuterMrad = 3 };
                case "tacsim.weapon.mg_coax":
                    return new WeaponSpec { Label = "7.62 mm Coax MG", CycleMs = 2500, Burst = 5, Damage = 2, Heat = 0, MaxRangeM = 900, InnerRangeM = 450, InnerMrad = 6, OuterMrad = 12 };
                case "tacsim.weapon.missile_lr":
                    return new WeaponSpec { Label = "Long-Range Missile", CycleMs = 18000, Burst = 1, Damage = 60, Heat = 4, MaxRangeM = 3500, InnerRangeM = 1800, InnerMrad = 2, OuterMrad = 3.5 };
                default:
                    return new WeaponSpec { Label = refId ?? "weapon", CycleMs = 8000, Burst = 1, Damage = 25, Heat = 0, MaxRangeM = 2000, InnerRangeM = 1000, InnerMrad = 4, OuterMrad = 8 };
            }
        }

        private static int FacetArmorForUnit(UnitShipModel unit, string facet)
        {
            int best = 0;
            for (int i = 0; i < unit.Sections.Count; i++)
            {
                var sec = unit.Sections[i];
                for (int f = 0; f < sec.Facets.Count; f++)
                {
                    if (string.Equals(sec.Facets[f].Id, facet, StringComparison.Ordinal) && sec.Facets[f].Armor > best)
                        best = sec.Facets[f].Armor;
                }
            }
            if (best > 0) return best;
            return unit.Sections.Count > 0 && unit.Sections[0].Facets.Count > 0 ? unit.Sections[0].Facets[0].Armor : 80;
        }

        public static DuelSimulationResult SimulateUnitDuel(
            UnitShipModel attacker,
            string targetPresetId = "line_tank",
            double rangeM = 1000.0,
            string targetFacet = "front")
        {
            var res = new DuelSimulationResult
            {
                RangeM = Math.Max(50.0, Math.Min(4000.0, rangeM)),
                TargetFacet = targetFacet ?? "front",
            };
            if (attacker == null) return res;

            string targetLabel;
            int aFront, aSide, aRear, internals;
            double radius;
            switch (targetPresetId)
            {
                case "heavy_mk1":
                    targetLabel = "Heavy Tank Mk1"; aFront = 210; aSide = 140; aRear = 80; internals = 260; radius = 3.0; break;
                case "scout_mk1":
                    targetLabel = "Scout Recon Mk1"; aFront = 60; aSide = 40; aRear = 30; internals = 110; radius = 2.0; break;
                case "dray":
                    targetLabel = "Dray Bulk Hauler"; aFront = 110; aSide = 85; aRear = 65; internals = 450; radius = 6.0; break;
                case "corvette":
                    targetLabel = "Customs Corvette"; aFront = 220; aSide = 170; aRear = 130; internals = 700; radius = 8.0; break;
                case "mirror":
                    targetLabel = (string.IsNullOrEmpty(attacker.Label) ? attacker.UnitId : attacker.Label) + " (Mirror)";
                    aFront = FacetArmorForUnit(attacker, "front");
                    aSide = FacetArmorForUnit(attacker, "side");
                    aRear = FacetArmorForUnit(attacker, "rear");
                    internals = attacker.Sections.Count > 0 ? Math.Max(40, attacker.Sections[0].Internals) : 160;
                    radius = attacker.IsShip ? 6.5 : 2.5;
                    break;
                default:
                    targetLabel = "Line Tank"; aFront = 140; aSide = 95; aRear = 55; internals = 180; radius = 2.5; break;
            }

            res.TargetLabel = targetLabel;
            res.TargetArmor = targetFacet == "side" ? aSide : (targetFacet == "rear" ? aRear : aFront);
            res.TargetInternals = internals;

            double totalEffDps = 0.0;
            double totalHeatS = 0.0;

            for (int i = 0; i < attacker.Components.Count; i++)
            {
                var comp = attacker.Components[i];
                if (!string.Equals(comp.RoleKind, "weapon", StringComparison.Ordinal)) continue;
                var wp = LookupWeapon(comp.RefId);
                bool inRange = res.RangeM <= wp.MaxRangeM;
                double mrad = res.RangeM <= wp.InnerRangeM ? wp.InnerMrad : wp.OuterMrad;
                double sigmaM = (res.RangeM * mrad) / 1000.0;
                int hitPct = inRange ? TacSimComponentStudioModel.ComputeCircularHitProbPct(sigmaM, radius) : 0;
                double cycleS = Math.Max(1.0, wp.CycleMs / 1000.0);
                double rawDps = Math.Round((wp.Damage * wp.Burst) / cycleS, 2);
                double effDps = Math.Round(rawDps * (hitPct / 100.0), 2);
                double heatS = Math.Round(wp.Heat / cycleS, 2);
                totalEffDps += effDps;
                totalHeatS += heatS;

                res.Weapons.Add(new DuelWeaponBreakdown
                {
                    SlotId = comp.Id,
                    WeaponRef = comp.RefId,
                    Label = wp.Label,
                    InRange = inRange,
                    HitProbPct = hitPct,
                    RawDps = rawDps,
                    EffectiveDps = effDps,
                    HeatPerSec = heatS,
                });
            }

            res.TotalEffectiveDps = Math.Round(totalEffDps, 2);
            if (res.TotalEffectiveDps > 0.0)
            {
                res.TimeToBreachS = Math.Round(res.TargetArmor / res.TotalEffectiveDps, 1);
                res.TimeToKillS = Math.Round((res.TargetArmor + res.TargetInternals) / res.TotalEffectiveDps, 1);
            }

            double diss = attacker.HeatDissipationPerS ?? 0.0;
            double heatMax = attacker.HeatMax ?? 0.0;
            res.NetHeatPerSec = Math.Round(totalHeatS - diss, 2);
            if (totalHeatS <= 0.0)
            {
                res.ThermalStatus = "Cold (no heat weapons)";
            }
            else if (res.NetHeatPerSec <= 0.0)
            {
                res.ThermalStatus = string.Format(CultureInfo.InvariantCulture, "Sustained ({0:0.#} <= {1:0.#}/s)", totalHeatS, diss);
            }
            else if (heatMax > 0.0)
            {
                res.OverheatTimeS = Math.Round(heatMax / res.NetHeatPerSec, 1);
                res.ThermalStatus = string.Format(CultureInfo.InvariantCulture, "Overheats in {0:0.#} s", res.OverheatTimeS.Value);
            }
            else
            {
                res.OverheatTimeS = 0.0;
                res.ThermalStatus = "No thermal sink configured!";
            }

            return res;
        }

        public static SpaceScreenSimulation SimulateSpaceTorpedoScreen(int defenceLasers, int rotaryPds, int salvoSize)
        {
            int dl = Math.Max(0, defenceLasers);
            int pd = Math.Max(0, rotaryPds);
            int salvo = Math.Max(1, salvoSize);
            double cap = dl * 1.0 + pd * 0.5;
            int intercepted = Math.Min(salvo, (int)Math.Floor(cap));
            int leakers = Math.Max(0, salvo - intercepted);
            string rating = leakers == 0
                ? "Warship Screen (Stops Salvo)"
                : intercepted > 0 ? "Hauler Screen (Leaks)" : "Unscreened";
            return new SpaceScreenSimulation
            {
                SalvoSize = salvo,
                DefenceLasers = dl,
                RotaryPds = pd,
                InterceptedCount = intercepted,
                LeakerCount = leakers,
                ExpectedHullDamage = leakers * 180,
                ScreenRating = rating,
            };
        }
    }
}
