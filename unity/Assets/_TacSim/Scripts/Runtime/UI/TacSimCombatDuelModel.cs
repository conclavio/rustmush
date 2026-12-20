// Pure DOM-free C# Combat Duel, Armor Breach / Time-to-Kill (TTK), Doc 49
// CC.2/CC.3 ballistics & beam-vs-armor rules, Thermal Sustainability & Space
// Torpedo Screen Saturation engine (parity with web combat-duel-sim.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TacSim.UI
{
    public sealed class DuelWeaponBreakdown
    {
        public string SlotId = string.Empty;
        public string WeaponRef = string.Empty;
        public string Label = string.Empty;
        public string Delivery = "direct";
        public bool InRange;
        public int HitProbPct;
        public double RawDps;
        public double EffectiveDps;
        public double ArmorEffectiveDps;
        public double HeatPerSec;
        public int AmmoEnduranceS;
        public bool RunsDryBeforeKill;
    }

    public sealed class DuelIncomingThreatRow
    {
        public string WeaponLabel = string.Empty;
        public string Delivery = "direct";
        public int HitProbPct;
        public double EffectiveDps;
        public double ArmorEffectiveDps;
        public double? BreachFrontS;
        public double? BreachSideS;
    }

    public sealed class DuelSimulationResult
    {
        public string TargetLabel = string.Empty;
        public double RangeM;
        public string TargetFacet = "front";
        public int TargetArmor;
        public int TargetInternals;
        public double TotalEffectiveDps;
        public double TotalArmorEffectiveDps;
        public double? TimeToBreachS;
        public double? TimeToKillS;
        public int? SustainedEnduranceS;
        public bool RunsDryBeforeKill;
        public double NetHeatPerSec;
        public double? OverheatTimeS;
        public string ThermalStatus = string.Empty;
        public readonly List<DuelWeaponBreakdown> Weapons = new List<DuelWeaponBreakdown>();
        public readonly List<DuelIncomingThreatRow> IncomingThreats = new List<DuelIncomingThreatRow>();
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

    public sealed class DuelWeaponSpec
    {
        public string Label = string.Empty;
        public string Delivery = "direct";
        public int CycleMs = 10000;
        public int Burst = 1;
        public double Damage = 40.0;
        public double Heat;
        public int CountPerLoad = 30;
        public double MaxRangeM = 2000.0;
        public double InnerRangeM = 1000.0;
        public double InnerMrad = 4.0;
        public double OuterMrad = 8.0;
    }

    public static class TacSimCombatDuelModel
    {
        public const string CatalogTargetPrefix = "catalog:";
        public const int BeamArmorPermille = 200; // crates/tacsim/src/arena/damage.rs:145
        public const double BeamArmorMultiplier = BeamArmorPermille / 1000.0;

        /// <summary>
        /// Build an approximate <see cref="UnitShipModel"/> duel target directly from a live
        /// catalog summary entry (parity with Web <c>buildDuelTargetFromCatalogEntry</c>).
        /// </summary>
        public static UnitShipModel BuildDuelTargetFromCatalogEntry(StudioUnitCatalogEntry entry)
        {
            if (entry == null) return null;
            int secCount = Math.Max(1, entry.SectionCount > 0 ? entry.SectionCount : 1);
            int perSecArmor = Math.Max(40, (int)Math.Round(entry.TotalArmor / (double)secCount, MidpointRounding.AwayFromZero));
            int frontArmor = entry.IsShip
                ? Math.Max(40, (int)Math.Round(perSecArmor * 0.35, MidpointRounding.AwayFromZero))
                : Math.Max(40, (int)Math.Round(perSecArmor * 0.42, MidpointRounding.AwayFromZero));
            int sideArmor = entry.IsShip
                ? Math.Max(40, (int)Math.Round(perSecArmor * 0.30, MidpointRounding.AwayFromZero))
                : Math.Max(30, (int)Math.Round(perSecArmor * 0.25, MidpointRounding.AwayFromZero));
            int rearArmor = entry.IsShip
                ? Math.Max(30, (int)Math.Round(perSecArmor * 0.22, MidpointRounding.AwayFromZero))
                : Math.Max(20, (int)Math.Round(perSecArmor * 0.14, MidpointRounding.AwayFromZero));
            int internals = Math.Max(40, (int)Math.Round((entry.TotalInternals > 0 ? entry.TotalInternals : 160) / (double)secCount, MidpointRounding.AwayFromZero));

            var model = new UnitShipModel
            {
                PackId = entry.PackId ?? string.Empty,
                UnitId = entry.UnitId ?? string.Empty,
                Label = !string.IsNullOrEmpty(entry.Label) ? entry.Label : (entry.UnitId ?? string.Empty),
                UnitClass = !string.IsNullOrEmpty(entry.UnitClass) ? entry.UnitClass : (entry.IsShip ? "ship" : "armour"),
                IsShip = entry.IsShip,
                HasLogistics = entry.IsShip,
                HasDrive = entry.IsShip,
                DryMassT = entry.DryMassT,
                HasInterior = entry.InteriorRoomCount > 0,
                TotalArmor = entry.TotalArmor > 0 ? entry.TotalArmor : (frontArmor + sideArmor * 2 + rearArmor),
                TotalInternals = entry.TotalInternals > 0 ? entry.TotalInternals : internals,
            };
            var sec = new UnitSectionInfo { Id = "hull", Internals = internals };
            sec.Facets.Add(new UnitFacetArmor { Id = "front", Armor = frontArmor });
            sec.Facets.Add(new UnitFacetArmor { Id = "left", Armor = sideArmor });
            sec.Facets.Add(new UnitFacetArmor { Id = "right", Armor = sideArmor });
            sec.Facets.Add(new UnitFacetArmor { Id = "rear", Armor = rearArmor });
            model.Sections.Add(sec);
            if (entry.IsShip)
            {
                model.Silhouettes.Add(new UnitSilhouetteBand { Band = "front", WidthCm = 1800, HeightCm = 1200 });
                model.Silhouettes.Add(new UnitSilhouetteBand { Band = "left", WidthCm = 6000, HeightCm = 1200 });
                model.Silhouettes.Add(new UnitSilhouetteBand { Band = "rear", WidthCm = 1800, HeightCm = 1200 });
            }
            else
            {
                model.Silhouettes.Add(new UnitSilhouetteBand { Band = "front", WidthCm = 350, HeightCm = 240 });
                model.Silhouettes.Add(new UnitSilhouetteBand { Band = "left", WidthCm = 700, HeightCm = 240 });
                model.Silhouettes.Add(new UnitSilhouetteBand { Band = "rear", WidthCm = 350, HeightCm = 240 });
            }
            return model;
        }

        public static UnitShipModel ResolveCatalogDuelTarget(
            string targetId,
            IReadOnlyList<StudioUnitCatalogEntry> catalogUnits,
            UnitShipModel loadedTarget = null)
        {
            if (string.IsNullOrEmpty(targetId) || !targetId.StartsWith(CatalogTargetPrefix, StringComparison.Ordinal))
                return null;
            string uid = targetId.Substring(CatalogTargetPrefix.Length);
            if (loadedTarget != null && string.Equals(loadedTarget.UnitId, uid, StringComparison.Ordinal))
                return loadedTarget;
            if (catalogUnits != null)
            {
                for (int i = 0; i < catalogUnits.Count; i++)
                {
                    if (string.Equals(catalogUnits[i].UnitId, uid, StringComparison.Ordinal))
                        return BuildDuelTargetFromCatalogEntry(catalogUnits[i]);
                }
            }
            return null;
        }

        /// <summary>Exact per-hit armor spend and internal overflow matching crates/tacsim/src/arena/damage.rs:1026-1047.</summary>
        public static void ResolveEngineHitDamage(int armorRemaining, int damage, bool isBeam, out int armorSpent, out int internalOverflow)
        {
            int room = Math.Max(0, armorRemaining);
            int dmg = Math.Max(0, damage);
            if (isBeam)
            {
                int against = (dmg * BeamArmorPermille) / 1000;
                if (against < room)
                {
                    armorSpent = against;
                    internalOverflow = 0;
                    return;
                }
                int used = (room * 1000 + BeamArmorPermille - 1) / BeamArmorPermille;
                armorSpent = room;
                internalOverflow = Math.Max(0, dmg - used);
                return;
            }
            int spent = Math.Min(dmg, room);
            armorSpent = spent;
            internalOverflow = Math.Max(0, dmg - spent);
        }

        private static DuelWeaponSpec LookupWeapon(string refId, Dictionary<string, DuelWeaponSpec> overrides)
        {
            if (overrides != null && !string.IsNullOrEmpty(refId) && overrides.TryGetValue(refId, out var custom) && custom != null)
                return custom;
            switch (refId)
            {
                case "tacsim.weapon.cannon_105":
                    return new DuelWeaponSpec { Label = "105 mm Cannon", Delivery = "direct", CycleMs = 15000, Burst = 1, Damage = 120, Heat = 0, CountPerLoad = 24, MaxRangeM = 3000, InnerRangeM = 1500, InnerMrad = 3, OuterMrad = 6 };
                case "tacsim.weapon.autocannon_30":
                    return new DuelWeaponSpec { Label = "30 mm Autocannon", Delivery = "direct", CycleMs = 10000, Burst = 3, Damage = 20, Heat = 0, CountPerLoad = 120, MaxRangeM = 2000, InnerRangeM = 1000, InnerMrad = 4, OuterMrad = 8 };
                case "tacsim.weapon.laser_mk1":
                    return new DuelWeaponSpec { Label = "Mk1 Pulse Laser", Delivery = "beam", CycleMs = 5000, Burst = 1, Damage = 120, Heat = 20, CountPerLoad = 500, MaxRangeM = 2400, InnerRangeM = 1200, InnerMrad = 2, OuterMrad = 5 };
                case "tacsim.weapon.mg_coax":
                    return new DuelWeaponSpec { Label = "7.62 mm Coax MG", Delivery = "direct", CycleMs = 5000, Burst = 10, Damage = 3, Heat = 0, CountPerLoad = 600, MaxRangeM = 1200, InnerRangeM = 600, InnerMrad = 8, OuterMrad = 16 };
                case "tacsim.weapon.missile_lr":
                    return new DuelWeaponSpec { Label = "Long-Range Missile", Delivery = "direct", CycleMs = 30000, Burst = 1, Damage = 350, Heat = 0, CountPerLoad = 4, MaxRangeM = 3000, InnerRangeM = 600, InnerMrad = 12, OuterMrad = 2 };
                default:
                    bool isBeam = refId != null && refId.IndexOf("laser", StringComparison.OrdinalIgnoreCase) >= 0;
                    string fallbackLabel = string.IsNullOrEmpty(refId)
                        ? "weapon"
                        : (refId.StartsWith("tacsim.weapon.", StringComparison.Ordinal) ? refId.Substring("tacsim.weapon.".Length) : refId);
                    return new DuelWeaponSpec { Label = fallbackLabel, Delivery = isBeam ? "beam" : "direct", CycleMs = 10000, Burst = 1, Damage = 40, Heat = 0, CountPerLoad = 30, MaxRangeM = 2000, InnerRangeM = 1000, InnerMrad = 4, OuterMrad = 8 };
            }
        }

        public static int FacetArmorForUnit(UnitShipModel unit, string facet)
        {
            if (unit == null) return 80;
            int best = 0;
            for (int i = 0; i < unit.Sections.Count; i++)
            {
                var sec = unit.Sections[i];
                if (string.Equals(facet, "side", StringComparison.Ordinal))
                {
                    int sideSum = 0;
                    int sideCount = 0;
                    for (int f = 0; f < sec.Facets.Count; f++)
                    {
                        string fid = sec.Facets[f].Id;
                        if (string.Equals(fid, "side", StringComparison.Ordinal) ||
                            string.Equals(fid, "left", StringComparison.Ordinal) ||
                            string.Equals(fid, "right", StringComparison.Ordinal))
                        {
                            sideSum += sec.Facets[f].Armor;
                            sideCount++;
                        }
                    }
                    if (sideCount > 0)
                    {
                        int avg = (int)Math.Round(sideSum / (double)sideCount, MidpointRounding.AwayFromZero);
                        if (avg > best) best = avg;
                    }
                }
                else
                {
                    for (int f = 0; f < sec.Facets.Count; f++)
                    {
                        if (string.Equals(sec.Facets[f].Id, facet, StringComparison.Ordinal) && sec.Facets[f].Armor > best)
                            best = sec.Facets[f].Armor;
                    }
                }
            }
            if (best > 0) return best;
            return unit.Sections.Count > 0 && unit.Sections[0].Facets.Count > 0 ? unit.Sections[0].Facets[0].Armor : 80;
        }

        private static double SilhouetteWidthForUnit(UnitShipModel unit, string facet)
        {
            if (unit != null && unit.Silhouettes != null)
            {
                string[] bands = string.Equals(facet, "side", StringComparison.Ordinal)
                    ? new[] { "left", "right", "side" }
                    : new[] { facet ?? "front" };
                for (int b = 0; b < bands.Length; b++)
                {
                    for (int i = 0; i < unit.Silhouettes.Count; i++)
                    {
                        var sil = unit.Silhouettes[i];
                        if (string.Equals(sil.Band, bands[b], StringComparison.Ordinal) && sil.WidthCm > 0)
                            return sil.WidthCm / 100.0;
                    }
                }
            }
            if (unit != null && unit.IsShip) return 18.0;
            return string.Equals(facet, "side", StringComparison.Ordinal) ? 7.0 : 3.5;
        }

        public static DuelSimulationResult SimulateUnitDuel(
            UnitShipModel attacker,
            string targetPresetId = "line_tank",
            double rangeM = 1000.0,
            string targetFacet = "front",
            Dictionary<string, DuelWeaponSpec> weaponOverrides = null,
            UnitShipModel targetUnit = null)
        {
            var res = new DuelSimulationResult
            {
                RangeM = Math.Max(50.0, Math.Min(4000.0, rangeM)),
                TargetFacet = targetFacet ?? "front",
            };
            if (attacker == null) return res;

            string targetLabel;
            int aFront, aSide, aRear, internals;
            double frontWidthM, sideWidthM, rearWidthM;
            if (targetUnit != null)
            {
                targetLabel = string.IsNullOrEmpty(targetUnit.Label) ? targetUnit.UnitId : targetUnit.Label;
                aFront = FacetArmorForUnit(targetUnit, "front");
                aSide = FacetArmorForUnit(targetUnit, "side");
                aRear = FacetArmorForUnit(targetUnit, "rear");
                internals = targetUnit.Sections.Count > 0 ? Math.Max(40, targetUnit.Sections[0].Internals) : 160;
                frontWidthM = SilhouetteWidthForUnit(targetUnit, "front");
                sideWidthM = SilhouetteWidthForUnit(targetUnit, "side");
                rearWidthM = SilhouetteWidthForUnit(targetUnit, "rear");
            }
            else
            {
                switch (targetPresetId)
                {
                    case "heavy_mk1":
                        targetLabel = "Heavy Tank Mk1"; aFront = 700; aSide = 450; aRear = 250; internals = 320; frontWidthM = 4.0; sideWidthM = 7.5; rearWidthM = 4.0; break;
                    case "scout_mk1":
                        targetLabel = "Scout Recon Mk1"; aFront = 200; aSide = 140; aRear = 100; internals = 120; frontWidthM = 2.4; sideWidthM = 4.8; rearWidthM = 2.4; break;
                    case "biped_mk1":
                        targetLabel = "Biped Walker Mk1"; aFront = 450; aSide = 300; aRear = 220; internals = 260; frontWidthM = 5.2; sideWidthM = 5.2; rearWidthM = 5.2; break;
                    case "dray":
                        targetLabel = "Dray Bulk Hauler"; aFront = 120; aSide = 80; aRear = 60; internals = 600; frontWidthM = 18.0; sideWidthM = 60.0; rearWidthM = 18.0; break;
                    case "corvette":
                        targetLabel = "Customs Corvette"; aFront = 120; aSide = 80; aRear = 60; internals = 600; frontWidthM = 18.0; sideWidthM = 60.0; rearWidthM = 18.0; break;
                    case "mirror":
                        targetLabel = (string.IsNullOrEmpty(attacker.Label) ? attacker.UnitId : attacker.Label) + " (Mirror)";
                        aFront = FacetArmorForUnit(attacker, "front");
                        aSide = FacetArmorForUnit(attacker, "side");
                        aRear = FacetArmorForUnit(attacker, "rear");
                        internals = attacker.Sections.Count > 0 ? Math.Max(40, attacker.Sections[0].Internals) : 160;
                        frontWidthM = SilhouetteWidthForUnit(attacker, "front");
                        sideWidthM = SilhouetteWidthForUnit(attacker, "side");
                        rearWidthM = SilhouetteWidthForUnit(attacker, "rear");
                        break;
                    default:
                        targetLabel = "Line Tank"; aFront = 400; aSide = 250; aRear = 150; internals = 200; frontWidthM = 3.5; sideWidthM = 7.0; rearWidthM = 3.5; break;
                }
            }

            res.TargetLabel = targetLabel;
            res.TargetArmor = targetFacet == "side" ? aSide : (targetFacet == "rear" ? aRear : aFront);
            res.TargetInternals = internals;
            double targetWidthM = targetFacet == "side" ? sideWidthM : (targetFacet == "rear" ? rearWidthM : frontWidthM);

            double totalEffDps = 0.0;
            double totalArmorEffDps = 0.0;
            double totalHeatS = 0.0;
            int? maxInRangeEnduranceS = null;

            for (int i = 0; i < attacker.Components.Count; i++)
            {
                var comp = attacker.Components[i];
                if (!string.Equals(comp.RoleKind, "weapon", StringComparison.Ordinal)) continue;
                var wp = LookupWeapon(comp.RefId, weaponOverrides);
                bool inRange = res.RangeM <= wp.MaxRangeM;
                double mrad = res.RangeM <= wp.InnerRangeM ? wp.InnerMrad : wp.OuterMrad;
                int hitPct = inRange ? TacSimComponentStudioModel.ComputeEngineHitProbPct(res.RangeM, mrad, targetWidthM) : 0;
                double cycleS = Math.Max(1.0, wp.CycleMs / 1000.0);
                int burst = Math.Max(1, wp.Burst);
                double dmg = Math.Max(0.0, wp.Damage);
                double rawDps = Math.Round((dmg * burst) / cycleS, 2, MidpointRounding.AwayFromZero);
                double effDps = Math.Round(rawDps * (hitPct / 100.0), 2, MidpointRounding.AwayFromZero);
                double armorMult = wp.Delivery == "beam" ? BeamArmorMultiplier : 1.0;
                double armorEffDps = Math.Round(effDps * armorMult, 2, MidpointRounding.AwayFromZero);
                double heatS = Math.Round((Math.Max(0.0, wp.Heat) * burst) / cycleS, 2, MidpointRounding.AwayFromZero);
                int pulls = Math.Max(1, Math.Max(0, wp.CountPerLoad) / burst);
                int enduranceS = (int)Math.Round(pulls * cycleS, MidpointRounding.AwayFromZero);

                totalEffDps += effDps;
                totalArmorEffDps += armorEffDps;
                if (inRange)
                {
                    totalHeatS += heatS;
                    maxInRangeEnduranceS = maxInRangeEnduranceS.HasValue
                        ? Math.Max(maxInRangeEnduranceS.Value, enduranceS)
                        : enduranceS;
                }

                res.Weapons.Add(new DuelWeaponBreakdown
                {
                    SlotId = comp.Id,
                    WeaponRef = comp.RefId,
                    Label = wp.Label,
                    Delivery = wp.Delivery,
                    InRange = inRange,
                    HitProbPct = hitPct,
                    RawDps = rawDps,
                    EffectiveDps = effDps,
                    ArmorEffectiveDps = armorEffDps,
                    HeatPerSec = heatS,
                    AmmoEnduranceS = enduranceS,
                });
            }

            res.TotalEffectiveDps = Math.Round(totalEffDps, 2, MidpointRounding.AwayFromZero);
            res.TotalArmorEffectiveDps = Math.Round(totalArmorEffDps, 2, MidpointRounding.AwayFromZero);
            if (res.TotalArmorEffectiveDps > 0.0)
            {
                res.TimeToBreachS = Math.Round(res.TargetArmor / res.TotalArmorEffectiveDps, 1, MidpointRounding.AwayFromZero);
                if (res.TotalEffectiveDps > 0.0)
                    res.TimeToKillS = Math.Round(res.TimeToBreachS.Value + res.TargetInternals / res.TotalEffectiveDps, 1, MidpointRounding.AwayFromZero);
            }
            res.SustainedEnduranceS = maxInRangeEnduranceS;
            for (int i = 0; i < res.Weapons.Count; i++)
            {
                var w = res.Weapons[i];
                w.RunsDryBeforeKill = w.InRange && res.TimeToKillS.HasValue && w.AmmoEnduranceS < res.TimeToKillS.Value;
            }
            res.RunsDryBeforeKill = res.TimeToKillS.HasValue && maxInRangeEnduranceS.HasValue && maxInRangeEnduranceS.Value < res.TimeToKillS.Value;

            double diss = attacker.HeatDissipationPerS ?? 0.0;
            double heatMax = attacker.HeatMax ?? 0.0;
            res.NetHeatPerSec = Math.Round(totalHeatS - diss, 2, MidpointRounding.AwayFromZero);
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
                res.OverheatTimeS = Math.Round(heatMax / res.NetHeatPerSec, 1, MidpointRounding.AwayFromZero);
                res.ThermalStatus = string.Format(CultureInfo.InvariantCulture, "Overheats in {0:0.#} s", res.OverheatTimeS.Value);
            }
            else
            {
                res.OverheatTimeS = 0.0;
                res.ThermalStatus = "No thermal sink configured!";
            }

            int ownFront = FacetArmorForUnit(attacker, "front");
            int ownSide = FacetArmorForUnit(attacker, "side");
            double ownFrontWidthM = SilhouetteWidthForUnit(attacker, "front");
            string[] benchIds = { "tacsim.weapon.cannon_105", "tacsim.weapon.autocannon_30", "tacsim.weapon.laser_mk1" };
            for (int b = 0; b < benchIds.Length; b++)
            {
                var wp = LookupWeapon(benchIds[b], weaponOverrides);
                bool inRange = res.RangeM <= wp.MaxRangeM;
                double mrad = res.RangeM <= wp.InnerRangeM ? wp.InnerMrad : wp.OuterMrad;
                int hitPct = inRange ? TacSimComponentStudioModel.ComputeEngineHitProbPct(res.RangeM, mrad, ownFrontWidthM) : 0;
                double rawDps = (Math.Max(0.0, wp.Damage) * Math.Max(1, wp.Burst)) / Math.Max(1.0, wp.CycleMs / 1000.0);
                double effDps = Math.Round(rawDps * (hitPct / 100.0), 2, MidpointRounding.AwayFromZero);
                double armorMult = wp.Delivery == "beam" ? BeamArmorMultiplier : 1.0;
                double armorEffDps = Math.Round(effDps * armorMult, 2, MidpointRounding.AwayFromZero);
                res.IncomingThreats.Add(new DuelIncomingThreatRow
                {
                    WeaponLabel = wp.Label,
                    Delivery = wp.Delivery,
                    HitProbPct = hitPct,
                    EffectiveDps = effDps,
                    ArmorEffectiveDps = armorEffDps,
                    BreachFrontS = armorEffDps > 0.0 ? (double?)Math.Round(ownFront / armorEffDps, 1, MidpointRounding.AwayFromZero) : null,
                    BreachSideS = armorEffDps > 0.0 ? (double?)Math.Round(ownSide / armorEffDps, 1, MidpointRounding.AwayFromZero) : null,
                });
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

        public static readonly double[] CanonicalSweepRangesM = { 250.0, 500.0, 1000.0, 1500.0, 2000.0 };

        public sealed class StudioDuelRangeSweepRow
        {
            public double RangeM;
            public int InRangeWeaponCount;
            public int MaxWeaponHitPct;
            public double TotalEffectiveDps;
            public double TotalArmorEffectiveDps;
            public double? TimeToBreachS;
            public double? TimeToKillS;
            public double? BestIncomingBreachS;
            public double? SurvivabilityMarginS;
            public bool Favorable;
            public bool RunsDryBeforeKill;
        }

        public sealed class StudioDuelRangeSweepReport
        {
            public string TargetLabel = string.Empty;
            public string TargetFacet = "front";
            public readonly List<StudioDuelRangeSweepRow> Rows = new List<StudioDuelRangeSweepRow>();
            public int EngagedRangeCount;
            public int FavorableRangeCount;
            public double BestTtkRangeM;
            public double? BestTtkS;
            public double OptimalStandOffRangeM;
            public double MaxEffectiveRangeM;
            public string EnvelopeVerdict = "unarmed";
        }

        public static StudioDuelRangeSweepReport SweepDuelAcrossRanges(
            UnitShipModel attacker,
            string targetPresetId,
            string targetFacet = "front",
            Dictionary<string, DuelWeaponSpec> weaponOverrides = null,
            UnitShipModel targetUnit = null,
            IReadOnlyList<double> rangesM = null)
        {
            string normFacet = targetFacet == "side" || targetFacet == "rear" ? targetFacet : "front";
            var sweepRanges = rangesM != null && rangesM.Count > 0 ? rangesM : (IReadOnlyList<double>)CanonicalSweepRangesM;
            var rep = new StudioDuelRangeSweepReport { TargetFacet = normFacet };

            double bestMarginRangeM = 0.0;
            double? bestMarginS = null;

            for (int i = 0; i < sweepRanges.Count; i++)
            {
                var sim = SimulateUnitDuel(attacker, targetPresetId, sweepRanges[i], normFacet, weaponOverrides, targetUnit);
                if (string.IsNullOrEmpty(rep.TargetLabel)) rep.TargetLabel = sim.TargetLabel;

                int inRangeCount = 0;
                int maxHit = 0;
                for (int w = 0; w < sim.Weapons.Count; w++)
                {
                    if (sim.Weapons[w].InRange) inRangeCount++;
                    if (sim.Weapons[w].HitProbPct > maxHit) maxHit = sim.Weapons[w].HitProbPct;
                }

                double? bestIncoming = null;
                for (int t = 0; t < sim.IncomingThreats.Count; t++)
                {
                    double? v = normFacet == "front" ? sim.IncomingThreats[t].BreachFrontS : sim.IncomingThreats[t].BreachSideS;
                    if (v.HasValue && (!bestIncoming.HasValue || v.Value < bestIncoming.Value))
                        bestIncoming = v.Value;
                }

                double? marginS = (sim.TimeToKillS.HasValue && bestIncoming.HasValue)
                    ? (double?)Math.Round(bestIncoming.Value - sim.TimeToKillS.Value, 1, MidpointRounding.AwayFromZero)
                    : null;
                bool favorable = sim.TimeToKillS.HasValue && (!bestIncoming.HasValue || sim.TimeToKillS.Value <= bestIncoming.Value);

                if (sim.TimeToKillS.HasValue)
                {
                    rep.EngagedRangeCount++;
                    if (sim.RangeM > rep.MaxEffectiveRangeM) rep.MaxEffectiveRangeM = sim.RangeM;
                    if (!rep.BestTtkS.HasValue || sim.TimeToKillS.Value < rep.BestTtkS.Value)
                    {
                        rep.BestTtkS = sim.TimeToKillS.Value;
                        rep.BestTtkRangeM = sim.RangeM;
                    }
                    if (marginS.HasValue && (!bestMarginS.HasValue || marginS.Value > bestMarginS.Value))
                    {
                        bestMarginS = marginS.Value;
                        bestMarginRangeM = sim.RangeM;
                    }
                }
                if (favorable) rep.FavorableRangeCount++;

                rep.Rows.Add(new StudioDuelRangeSweepRow
                {
                    RangeM = sim.RangeM,
                    InRangeWeaponCount = inRangeCount,
                    MaxWeaponHitPct = maxHit,
                    TotalEffectiveDps = sim.TotalEffectiveDps,
                    TotalArmorEffectiveDps = sim.TotalArmorEffectiveDps,
                    TimeToBreachS = sim.TimeToBreachS,
                    TimeToKillS = sim.TimeToKillS,
                    BestIncomingBreachS = bestIncoming,
                    SurvivabilityMarginS = marginS,
                    Favorable = favorable,
                    RunsDryBeforeKill = sim.RunsDryBeforeKill,
                });
            }

            rep.OptimalStandOffRangeM = bestMarginS.HasValue ? bestMarginRangeM : rep.BestTtkRangeM;
            rep.EnvelopeVerdict = rep.EngagedRangeCount == 0
                ? "unarmed"
                : rep.FavorableRangeCount == rep.Rows.Count
                    ? "dominant_all_range"
                    : rep.FavorableRangeCount == 0
                        ? "outmatched"
                        : rep.OptimalStandOffRangeM >= 1500.0
                            ? "long_range_specialist"
                            : rep.OptimalStandOffRangeM >= 1000.0
                                ? "mid_range_line"
                                : "close_brawler";
            return rep;
        }

        public sealed class StudioUnitBenchmarkMatchupRow
        {
            public string OpponentId = string.Empty;
            public string OpponentLabel = string.Empty;
            public double? AttackerTtkS;
            public double? OpponentTtkS;
            public double? TtkDeltaS;
            public string Outcome = "draw";
            public bool RunsDryBeforeKill;
        }

        public sealed class StudioUnitBenchmarkMatrixReport
        {
            public double RangeM;
            public string TargetFacet = "front";
            public readonly List<StudioUnitBenchmarkMatchupRow> Rows = new List<StudioUnitBenchmarkMatchupRow>();
            public int WinCount;
            public int DrawCount;
            public int LossCount;
            public int WinRatePct;
            public double? AvgAttackerTtkS;
            public string FastestKillTargetId = string.Empty;
            public string ToughestMatchupTargetId = string.Empty;
            public string MetaVerdict = "unarmed";
        }

        public sealed class StudioFleetTournamentStanding
        {
            public string UnitId = string.Empty;
            public string Label = string.Empty;
            public int Wins;
            public int Draws;
            public int Losses;
            public int WinRatePct;
            public double? AvgOutgoingTtkS;
            public double? AvgTtkDeltaS;
            public string Status = "balanced";
        }

        public sealed class StudioFleetRoundRobinReport
        {
            public double RangeM;
            public string TargetFacet = "front";
            public int CombatantCount;
            public int MatchCount;
            public readonly List<StudioFleetTournamentStanding> Standings = new List<StudioFleetTournamentStanding>();
            public readonly List<string> OvertunedIds = new List<string>();
            public readonly List<string> UnderpoweredIds = new List<string>();
            public int WinRateSpreadPct;
            public int MetaBalanceScore = 100;
            public string MetaGrade = "A";
        }

        private static readonly (string id, string label, int f, int s, int r, int ints, int fw, int sw, int rw, bool isShip, string uClass, string[] weapons)[] BenchmarkSpecs =
        {
            ("line_tank", "Line Tank", 400, 250, 150, 200, 350, 700, 350, false, "armour", new[] { "tacsim.weapon.cannon_105", "tacsim.weapon.mg_coax" }),
            ("heavy_mk1", "Heavy Tank Mk1", 700, 450, 250, 320, 400, 750, 400, false, "armour", new[] { "tacsim.weapon.cannon_105", "tacsim.weapon.autocannon_30" }),
            ("scout_mk1", "Scout Recon Mk1", 200, 140, 100, 120, 240, 480, 240, false, "armour", new[] { "tacsim.weapon.autocannon_30" }),
            ("biped_mk1", "Biped Walker Mk1", 450, 300, 220, 260, 520, 520, 520, false, "walker", new[] { "tacsim.weapon.laser_mk1", "tacsim.weapon.mg_coax" }),
            ("dray", "Dray Bulk Hauler", 120, 80, 60, 600, 1800, 6000, 1800, true, "ship", Array.Empty<string>()),
            ("corvette", "Customs Corvette", 120, 80, 60, 600, 1800, 6000, 1800, true, "ship", new[] { "tacsim.weapon.laser_mk1", "tacsim.weapon.missile_lr" }),
        };

        public static UnitShipModel BuildBenchmarkOpponentModel(string presetId)
        {
            var spec = BenchmarkSpecs[0];
            for (int i = 0; i < BenchmarkSpecs.Length; i++)
            {
                if (string.Equals(BenchmarkSpecs[i].id, presetId, StringComparison.Ordinal))
                {
                    spec = BenchmarkSpecs[i];
                    break;
                }
            }
            int totalArmor = spec.f + spec.s * 2 + spec.r;
            var model = new UnitShipModel
            {
                PackId = $"tacsim.benchmark.{spec.id}",
                UnitId = spec.id,
                Label = spec.label,
                UnitClass = spec.uClass,
                IsShip = spec.isShip,
                SensorHeightCm = spec.isShip ? 1200 : 220,
                HeatMax = 150,
                HeatDissipationPerS = 18,
                HasLogistics = spec.isShip,
                HasDrive = spec.isShip,
                TotalArmor = totalArmor,
                TotalInternals = spec.ints,
                MaxSectionArmor = spec.f,
            };
            var sec = new UnitSectionInfo { Id = "hull", Internals = spec.ints, TotalArmor = totalArmor };
            sec.Facets.Add(new UnitFacetArmor { Id = "front", Armor = spec.f });
            sec.Facets.Add(new UnitFacetArmor { Id = "left", Armor = spec.s });
            sec.Facets.Add(new UnitFacetArmor { Id = "right", Armor = spec.s });
            sec.Facets.Add(new UnitFacetArmor { Id = "rear", Armor = spec.r });
            model.Sections.Add(sec);
            for (int i = 0; i < spec.weapons.Length; i++)
            {
                model.Components.Add(new UnitComponentInfo
                {
                    Index = i,
                    Id = $"w_{i}",
                    Section = "hull",
                    RoleKind = "weapon",
                    RefId = spec.weapons[i],
                    Coaxial = spec.weapons[i] == "tacsim.weapon.mg_coax",
                });
            }
            int hCm = spec.isShip ? 1200 : 240;
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "front", WidthCm = spec.fw, HeightCm = hCm });
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "left", WidthCm = spec.sw, HeightCm = hCm });
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "rear", WidthCm = spec.rw, HeightCm = hCm });
            return model;
        }

        private static (string outcome, double? deltaS) ResolveHeadToHeadPair(double? attackerTtkS, double? opponentTtkS)
        {
            if (attackerTtkS.HasValue && opponentTtkS.HasValue)
            {
                int diffTenths = (int)Math.Round((opponentTtkS.Value - attackerTtkS.Value) * 10.0, MidpointRounding.AwayFromZero);
                double deltaS = diffTenths / 10.0;
                string outcome = diffTenths > 10 ? "win" : diffTenths < -10 ? "loss" : "draw";
                return (outcome, deltaS);
            }
            if (attackerTtkS.HasValue && !opponentTtkS.HasValue) return ("win", null);
            if (!attackerTtkS.HasValue && opponentTtkS.HasValue) return ("loss", null);
            return ("draw", null);
        }

        private static double MatchupDominanceMetric(double? attackerTtkS, double? opponentTtkS, double? ttkDeltaS)
        {
            if (ttkDeltaS.HasValue) return ttkDeltaS.Value;
            if (!attackerTtkS.HasValue && opponentTtkS.HasValue) return -10000.0 - (10000.0 - opponentTtkS.Value);
            if (attackerTtkS.HasValue && !opponentTtkS.HasValue) return 10000.0 - attackerTtkS.Value;
            return 0.0;
        }

        public static StudioUnitBenchmarkMatrixReport EvaluateUnitAgainstBenchmarks(
            UnitShipModel attacker,
            double rangeM = 1000.0,
            string targetFacet = "front",
            Dictionary<string, DuelWeaponSpec> weaponOverrides = null)
        {
            double clampedRange = Math.Max(50.0, Math.Min(4000.0, rangeM));
            string normFacet = targetFacet == "side" || targetFacet == "rear" ? targetFacet : "front";
            var rep = new StudioUnitBenchmarkMatrixReport
            {
                RangeM = clampedRange,
                TargetFacet = normFacet,
            };

            double ttkSum = 0.0;
            int killCount = 0;
            double fastestKill = double.PositiveInfinity;
            double lowestDom = double.PositiveInfinity;

            for (int i = 0; i < BenchmarkSpecs.Length; i++)
            {
                var spec = BenchmarkSpecs[i];
                var opp = BuildBenchmarkOpponentModel(spec.id);
                var outSim = SimulateUnitDuel(attacker, spec.id, clampedRange, normFacet, weaponOverrides, opp);
                var inSim = SimulateUnitDuel(opp, attacker.UnitId, clampedRange, normFacet, weaponOverrides, attacker);
                var pair = ResolveHeadToHeadPair(outSim.TimeToKillS, inSim.TimeToKillS);

                if (pair.outcome == "win") rep.WinCount++;
                else if (pair.outcome == "draw") rep.DrawCount++;
                else rep.LossCount++;

                if (outSim.TimeToKillS.HasValue)
                {
                    ttkSum += outSim.TimeToKillS.Value;
                    killCount++;
                    if (outSim.TimeToKillS.Value < fastestKill)
                    {
                        fastestKill = outSim.TimeToKillS.Value;
                        rep.FastestKillTargetId = spec.id;
                    }
                }

                double dom = MatchupDominanceMetric(outSim.TimeToKillS, inSim.TimeToKillS, pair.deltaS);
                if (dom < lowestDom)
                {
                    lowestDom = dom;
                    rep.ToughestMatchupTargetId = spec.id;
                }

                rep.Rows.Add(new StudioUnitBenchmarkMatchupRow
                {
                    OpponentId = spec.id,
                    OpponentLabel = spec.label,
                    AttackerTtkS = outSim.TimeToKillS,
                    OpponentTtkS = inSim.TimeToKillS,
                    TtkDeltaS = pair.deltaS,
                    Outcome = pair.outcome,
                    RunsDryBeforeKill = outSim.RunsDryBeforeKill,
                });
            }

            rep.WinRatePct = rep.Rows.Count > 0
                ? (int)Math.Round(((rep.WinCount + rep.DrawCount * 0.5) / rep.Rows.Count) * 100.0, MidpointRounding.AwayFromZero)
                : 0;
            rep.AvgAttackerTtkS = killCount > 0
                ? (double?)Math.Round(ttkSum / killCount, 1, MidpointRounding.AwayFromZero)
                : null;
            rep.MetaVerdict = killCount == 0
                ? "unarmed"
                : rep.WinRatePct >= 85
                    ? "overtuned"
                    : rep.WinRatePct >= 50
                        ? "competitive"
                        : rep.WinRatePct >= 25
                            ? "specialist"
                            : "underpowered";
            return rep;
        }

        public static StudioFleetRoundRobinReport RunFleetRoundRobinTournament(
            IReadOnlyList<UnitShipModel> combatants,
            double rangeM = 1000.0,
            string targetFacet = "front",
            Dictionary<string, DuelWeaponSpec> weaponOverrides = null)
        {
            double clampedRange = Math.Max(50.0, Math.Min(4000.0, rangeM));
            string normFacet = targetFacet == "side" || targetFacet == "rear" ? targetFacet : "front";
            int n = combatants != null ? combatants.Count : 0;
            var rep = new StudioFleetRoundRobinReport
            {
                RangeM = clampedRange,
                TargetFacet = normFacet,
                CombatantCount = n,
                MatchCount = n >= 2 ? (n * (n - 1)) / 2 : 0,
            };
            if (n < 2)
            {
                for (int i = 0; i < n; i++)
                {
                    var c = combatants[i];
                    rep.Standings.Add(new StudioFleetTournamentStanding
                    {
                        UnitId = c.UnitId,
                        Label = string.IsNullOrEmpty(c.Label) ? c.UnitId : c.Label,
                        Status = "balanced",
                    });
                }
                return rep;
            }

            var wins = new int[n];
            var draws = new int[n];
            var losses = new int[n];
            var ttkSum = new double[n];
            var ttkCnt = new int[n];
            var deltaSum = new double[n];
            var deltaCnt = new int[n];

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    var a = combatants[i];
                    var b = combatants[j];
                    var simAB = SimulateUnitDuel(a, b.UnitId, clampedRange, normFacet, weaponOverrides, b);
                    var simBA = SimulateUnitDuel(b, a.UnitId, clampedRange, normFacet, weaponOverrides, a);
                    if (simAB.TimeToKillS.HasValue) { ttkSum[i] += simAB.TimeToKillS.Value; ttkCnt[i]++; }
                    if (simBA.TimeToKillS.HasValue) { ttkSum[j] += simBA.TimeToKillS.Value; ttkCnt[j]++; }

                    var pair = ResolveHeadToHeadPair(simAB.TimeToKillS, simBA.TimeToKillS);
                    if (pair.outcome == "win") { wins[i]++; losses[j]++; }
                    else if (pair.outcome == "loss") { losses[i]++; wins[j]++; }
                    else { draws[i]++; draws[j]++; }

                    if (pair.deltaS.HasValue)
                    {
                        deltaSum[i] += pair.deltaS.Value; deltaCnt[i]++;
                        deltaSum[j] -= pair.deltaS.Value; deltaCnt[j]++;
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                var c = combatants[i];
                int wr = (int)Math.Round(((wins[i] + draws[i] * 0.5) / (n - 1)) * 100.0, MidpointRounding.AwayFromZero);
                double? avgTtk = ttkCnt[i] > 0 ? (double?)Math.Round(ttkSum[i] / ttkCnt[i], 1, MidpointRounding.AwayFromZero) : null;
                double? avgDelta = deltaCnt[i] > 0 ? (double?)Math.Round(deltaSum[i] / deltaCnt[i], 1, MidpointRounding.AwayFromZero) : null;
                string status = wr > 75 ? "overtuned" : wr < 25 ? "underpowered" : "balanced";
                rep.Standings.Add(new StudioFleetTournamentStanding
                {
                    UnitId = c.UnitId,
                    Label = string.IsNullOrEmpty(c.Label) ? c.UnitId : c.Label,
                    Wins = wins[i],
                    Draws = draws[i],
                    Losses = losses[i],
                    WinRatePct = wr,
                    AvgOutgoingTtkS = avgTtk,
                    AvgTtkDeltaS = avgDelta,
                    Status = status,
                });
            }

            rep.Standings.Sort((a, b) =>
            {
                int cmp = b.WinRatePct.CompareTo(a.WinRatePct);
                if (cmp != 0) return cmp;
                double da = a.AvgTtkDeltaS ?? -999999.0;
                double db = b.AvgTtkDeltaS ?? -999999.0;
                cmp = db.CompareTo(da);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.UnitId, b.UnitId);
            });

            for (int i = 0; i < rep.Standings.Count; i++)
            {
                var st = rep.Standings[i];
                if (st.Status == "overtuned") rep.OvertunedIds.Add(st.UnitId);
                else if (st.Status == "underpowered") rep.UnderpoweredIds.Add(st.UnitId);
            }

            rep.WinRateSpreadPct = rep.Standings.Count >= 2
                ? rep.Standings[0].WinRatePct - rep.Standings[rep.Standings.Count - 1].WinRatePct
                : 0;
            int spreadPenalty = Math.Max(0, (int)Math.Round((rep.WinRateSpreadPct - 40.0) * 0.5, MidpointRounding.AwayFromZero));
            rep.MetaBalanceScore = Math.Max(0, 100 - rep.OvertunedIds.Count * 18 - rep.UnderpoweredIds.Count * 15 - spreadPenalty);
            rep.MetaGrade = rep.MetaBalanceScore >= 90
                ? "A"
                : rep.MetaBalanceScore >= 75
                    ? "B"
                    : rep.MetaBalanceScore >= 55
                        ? "C"
                        : "D";
            return rep;
        }

        public sealed class StudioUnitCounterPickRow
        {
            public string OpponentId = string.Empty;
            public string OpponentLabel = string.Empty;
            public int WinRangesCount;
            public int DrawRangesCount;
            public int LossRangesCount;
            public int EngagedRangesCount;
            public int BestRangeM;
            public string BestOutcome = "draw";
            public double? BestAttackerTtkS;
            public double? BestOpponentTtkS;
            public double? BestTtkDeltaS;
            public string CounterVerdict = "contested";
            public string TacticalAdvice = string.Empty;
        }

        public sealed class StudioUnitCounterPickMatrixReport
        {
            public string TargetFacet = "front";
            public readonly List<int> RangesTested = new List<int>();
            public int TotalOpponents;
            public int HardCounterCount;
            public int FavorableCount;
            public int ContestedCount;
            public int HardCounteredCount;
            public int BandWinRatePct;
            public int PreferredRangeM;
            public string BestMatchupId = string.Empty;
            public string WorstCounterId = string.Empty;
            public string TacticalProfile = "unarmed";
            public readonly List<StudioUnitCounterPickRow> Rows = new List<StudioUnitCounterPickRow>();
            public string Summary = string.Empty;
            public string Markdown = string.Empty;
        }

        private static string FmtDuelTtkCell(double? val)
        {
            return val.HasValue
                ? val.Value.ToString("0.0", CultureInfo.InvariantCulture) + "s"
                : "n/a";
        }

        public static StudioUnitCounterPickMatrixReport BuildUnitCounterPickMatrix(
            UnitShipModel attacker,
            string targetFacet = "front",
            Dictionary<string, DuelWeaponSpec> weaponOverrides = null,
            double[] rangesM = null)
        {
            string normFacet = (targetFacet == "side" || targetFacet == "rear") ? targetFacet : "front";
            double[] srcRanges = (rangesM != null && rangesM.Length > 0) ? rangesM : CanonicalSweepRangesM;
            int bandCount = srcRanges.Length;
            var ranges = new int[bandCount];
            for (int i = 0; i < bandCount; i++)
                ranges[i] = Math.Max(50, Math.Min(4000, (int)Math.Round(srcRanges[i], MidpointRounding.AwayFromZero)));
            int hardThreshold = (int)Math.Ceiling(bandCount * 0.8);

            var rep = new StudioUnitCounterPickMatrixReport { TargetFacet = normFacet };
            rep.RangesTested.AddRange(ranges);

            var winsPerRange = new int[bandCount];
            var lossesPerRange = new int[bandCount];
            int overallWinCells = 0;
            int overallDrawCells = 0;
            bool anyEngaged = false;

            double highestDom = double.NegativeInfinity;
            double lowestDom = double.PositiveInfinity;

            for (int pi = 0; pi < BenchmarkSpecs.Length; pi++)
            {
                var preset = BenchmarkSpecs[pi];
                var opp = BuildBenchmarkOpponentModel(preset.id);
                int winRangesCount = 0;
                int drawRangesCount = 0;
                int lossRangesCount = 0;
                int engagedRangesCount = 0;

                int bestRangeM = bandCount > 0 ? ranges[0] : 250;
                string bestOutcome = "draw";
                double? bestAttackerTtkS = null;
                double? bestOpponentTtkS = null;
                double? bestTtkDeltaS = null;
                double bestDom = double.NegativeInfinity;

                for (int ri = 0; ri < bandCount; ri++)
                {
                    int rangeM = ranges[ri];
                    var outSim = SimulateUnitDuel(attacker, preset.id, rangeM, normFacet, weaponOverrides, opp);
                    var inSim = SimulateUnitDuel(opp, attacker != null ? attacker.UnitId : string.Empty, rangeM, normFacet, weaponOverrides, attacker);
                    if (outSim.TimeToKillS.HasValue)
                    {
                        engagedRangesCount++;
                        anyEngaged = true;
                    }

                    var pair = ResolveHeadToHeadPair(outSim.TimeToKillS, inSim.TimeToKillS);
                    if (pair.outcome == "win")
                    {
                        winRangesCount++;
                        overallWinCells++;
                        winsPerRange[ri]++;
                    }
                    else if (pair.outcome == "loss")
                    {
                        lossRangesCount++;
                        lossesPerRange[ri]++;
                    }
                    else
                    {
                        drawRangesCount++;
                        overallDrawCells++;
                    }

                    double dom = MatchupDominanceMetric(outSim.TimeToKillS, inSim.TimeToKillS, pair.deltaS);
                    if (dom > bestDom)
                    {
                        bestDom = dom;
                        bestRangeM = rangeM;
                        bestOutcome = pair.outcome;
                        bestAttackerTtkS = outSim.TimeToKillS;
                        bestOpponentTtkS = inSim.TimeToKillS;
                        bestTtkDeltaS = pair.deltaS;
                    }
                }

                string counterVerdict;
                if (winRangesCount >= hardThreshold)
                {
                    counterVerdict = "hard_counter";
                    rep.HardCounterCount++;
                }
                else if (winRangesCount > lossRangesCount && winRangesCount >= 1)
                {
                    counterVerdict = "favorable";
                    rep.FavorableCount++;
                }
                else if (bestOutcome == "win" || bestOutcome == "draw")
                {
                    counterVerdict = "contested";
                    rep.ContestedCount++;
                }
                else
                {
                    counterVerdict = "hard_countered";
                    rep.HardCounteredCount++;
                }

                string tacticalAdvice;
                if (engagedRangesCount == 0)
                    tacticalAdvice = "Out of range / unarmed vs target";
                else if (counterVerdict == "hard_counter")
                    tacticalAdvice = $"Dominates across {winRangesCount}/{bandCount} bands (peak @ {bestRangeM}m)";
                else if (counterVerdict == "favorable")
                    tacticalAdvice = $"Engage @ {bestRangeM}m ({winRangesCount}/{bandCount} winning bands)";
                else if (counterVerdict == "contested")
                    tacticalAdvice = $"Only contest @ {bestRangeM}m ({bestOutcome}); avoid other bands";
                else
                    tacticalAdvice = $"Avoid frontal duel; countered across all {bandCount} bands";

                if (bestDom > highestDom || (bestDom == highestDom && !string.IsNullOrEmpty(rep.BestMatchupId) && string.CompareOrdinal(preset.id, rep.BestMatchupId) < 0))
                {
                    highestDom = bestDom;
                    rep.BestMatchupId = preset.id;
                }
                if (bestDom < lowestDom || (bestDom == lowestDom && !string.IsNullOrEmpty(rep.WorstCounterId) && string.CompareOrdinal(preset.id, rep.WorstCounterId) < 0))
                {
                    lowestDom = bestDom;
                    rep.WorstCounterId = preset.id;
                }

                rep.Rows.Add(new StudioUnitCounterPickRow
                {
                    OpponentId = preset.id,
                    OpponentLabel = preset.label,
                    WinRangesCount = winRangesCount,
                    DrawRangesCount = drawRangesCount,
                    LossRangesCount = lossRangesCount,
                    EngagedRangesCount = engagedRangesCount,
                    BestRangeM = bestRangeM,
                    BestOutcome = bestOutcome,
                    BestAttackerTtkS = bestAttackerTtkS,
                    BestOpponentTtkS = bestOpponentTtkS,
                    BestTtkDeltaS = bestTtkDeltaS,
                    CounterVerdict = counterVerdict,
                    TacticalAdvice = tacticalAdvice,
                });
            }

            rep.TotalOpponents = rep.Rows.Count;
            int totalCells = rep.TotalOpponents * bandCount;
            rep.BandWinRatePct = totalCells > 0
                ? (int)Math.Round(((overallWinCells + overallDrawCells * 0.5) / totalCells) * 100.0, MidpointRounding.AwayFromZero)
                : 0;

            int bestRangeWins = 0;
            int bestRangeLosses = int.MaxValue;
            for (int ri = 0; ri < bandCount; ri++)
            {
                int w = winsPerRange[ri];
                int l = lossesPerRange[ri];
                if (w > 0 && (w > bestRangeWins || (w == bestRangeWins && l < bestRangeLosses)))
                {
                    bestRangeWins = w;
                    bestRangeLosses = l;
                    rep.PreferredRangeM = ranges[ri];
                }
            }

            if (!anyEngaged)
                rep.TacticalProfile = "unarmed";
            else if (rep.HardCounterCount >= 5)
                rep.TacticalProfile = "overtuned";
            else if (rep.HardCounterCount + rep.FavorableCount >= 4)
                rep.TacticalProfile = "versatile_line";
            else if (rep.HardCounterCount + rep.FavorableCount >= 2)
                rep.TacticalProfile = "range_specialist";
            else if (rep.HardCounterCount + rep.FavorableCount >= 1 || rep.ContestedCount >= 2)
                rep.TacticalProfile = "niche_support";
            else
                rep.TacticalProfile = "underpowered";

            rep.Summary = $"Counter-Pick Matrix ({rep.TacticalProfile}): {rep.HardCounterCount} dominant / {rep.FavorableCount} fav / {rep.ContestedCount} contested / {rep.HardCounteredCount} countered · Best band {rep.PreferredRangeM}m ({rep.BandWinRatePct}% cell win rate)";

            var sb = new StringBuilder();
            sb.Append($"### Multi-Range Counter-Pick Matrix ({normFacet} facet)\n\n");
            sb.Append(rep.Summary);
            sb.Append("\n\n| Opponent | Verdict | Best Band | Win Bands | Best Out TTK | Best In TTK | Guidance |\n");
            sb.Append("| --- | --- | ---: | ---: | ---: | ---: | --- |");
            for (int i = 0; i < rep.Rows.Count; i++)
            {
                var r = rep.Rows[i];
                sb.Append($"\n| {r.OpponentLabel} | {r.CounterVerdict} | {r.BestRangeM}m | {r.WinRangesCount}/{bandCount} | {FmtDuelTtkCell(r.BestAttackerTtkS)} | {FmtDuelTtkCell(r.BestOpponentTtkS)} | {r.TacticalAdvice} |");
            }
            rep.Markdown = sb.ToString();
            return rep;
        }
    }
}
