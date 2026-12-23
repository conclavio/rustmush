// Pure DOM-free C# Combat Duel, Armor Breach / Time-to-Kill (TTK), Doc 49
// CC.2/CC.3 ballistics & beam-vs-armor rules, Thermal Sustainability & Space
// Torpedo Screen Saturation engine (parity with web combat-duel-sim.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class DuelWeaponBreakdown
    {
        public string SlotId = string.Empty;
        public string WeaponRef = string.Empty;
        public string Label = string.Empty;
        public string Delivery = "direct";
        /// <summary>False when no pack gives the gun's figures: it then adds nothing to the duel.</summary>
        public bool Simulated = true;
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

        /// <summary>The band that holds the range: the first whose reach is not passed. Null past the last.</summary>
        private static double? DispersionAtRange(GunFigures gun, double rangeM)
        {
            for (int i = 0; i < gun.Bands.Count; i++)
            {
                if (rangeM <= gun.Bands[i].MaxRangeM) return gun.Bands[i].DispersionMrad;
            }
            return null;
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
            GunCatalog guns = null,
            UnitShipModel targetUnit = null)
        {
            var res = new DuelSimulationResult
            {
                RangeM = Math.Max(50.0, Math.Min(4000.0, rangeM)),
                TargetFacet = targetFacet ?? "front",
            };
            if (attacker == null) return res;

            bool isMirror = targetUnit == null && targetPresetId == "mirror";
            var target = targetUnit ?? (isMirror ? attacker : BuildBenchmarkOpponentModel(targetPresetId));
            string targetName = string.IsNullOrEmpty(target.Label) ? target.UnitId : target.Label;
            res.TargetLabel = isMirror ? targetName + " (Mirror)" : targetName;
            res.TargetArmor = FacetArmorForUnit(target, res.TargetFacet);
            res.TargetInternals = target.Sections.Count > 0 ? Math.Max(40, target.Sections[0].Internals) : 160;
            double targetWidthM = SilhouetteWidthForUnit(target, res.TargetFacet);

            double totalEffDps = 0.0;
            double totalArmorEffDps = 0.0;
            double totalHeatS = 0.0;
            int? maxInRangeEnduranceS = null;

            for (int i = 0; i < attacker.Components.Count; i++)
            {
                var comp = attacker.Components[i];
                if (!string.Equals(comp.RoleKind, "weapon", StringComparison.Ordinal)) continue;
                var wp = TacSimGunCatalogModel.Figures(comp.RefId, guns);
                if (wp == null)
                {
                    string refId = comp.RefId ?? string.Empty;
                    res.Weapons.Add(new DuelWeaponBreakdown
                    {
                        SlotId = comp.Id,
                        WeaponRef = refId,
                        Label = refId.StartsWith("tacsim.weapon.", StringComparison.Ordinal) ? refId.Substring("tacsim.weapon.".Length) : refId,
                        Simulated = false,
                    });
                    continue;
                }
                double? mrad = DispersionAtRange(wp, res.RangeM);
                bool inRange = mrad.HasValue;
                int hitPct = inRange ? TacSimComponentStudioModel.ComputeEngineHitProbPct(res.RangeM, mrad.Value, targetWidthM) : 0;
                double cycleS = Math.Max(1.0, wp.CycleMs / 1000.0);
                double burst = Math.Max(1.0, wp.BurstRounds);
                double dmg = Math.Max(0.0, wp.DamagePerHit);
                double rawDps = Math.Round((dmg * burst) / cycleS, 2, MidpointRounding.AwayFromZero);
                double effDps = Math.Round(rawDps * (hitPct / 100.0), 2, MidpointRounding.AwayFromZero);
                double armorMult = wp.Delivery == "beam" ? BeamArmorMultiplier : 1.0;
                double armorEffDps = Math.Round(effDps * armorMult, 2, MidpointRounding.AwayFromZero);
                // One trigger pull adds heat_per_shot once, whatever the burst: arena/heat.rs.
                double heatS = Math.Round(Math.Max(0.0, wp.HeatPerShot) / cycleS, 2, MidpointRounding.AwayFromZero);
                double pulls = Math.Max(1.0, Math.Floor(Math.Max(0.0, wp.CountPerLoad) / burst));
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

            // The one kill time: none when the guns run dry first. Past the ceiling a gun that makes heat fires
            // only as fast as the unit sheds it, and a gun that makes none is never refused (refuses_heat,
            // crates/tacsim/src/arena/heat.rs).
            if (res.RunsDryBeforeKill) res.TimeToKillS = null;
            if (res.TimeToKillS.HasValue && res.OverheatTimeS > 0.0 && res.TimeToKillS > res.OverheatTimeS)
            {
                double overheatS = res.OverheatTimeS.Value;
                double lost = 1.0 - diss / totalHeatS;
                double effDps = res.TotalEffectiveDps;
                double armorDps = res.TotalArmorEffectiveDps;
                foreach (var w in res.Weapons)
                {
                    if (!w.InRange || w.HeatPerSec <= 0.0) continue;
                    effDps -= w.EffectiveDps * lost;
                    armorDps -= w.ArmorEffectiveDps * lost;
                }
                double armorLeft = Math.Max(0.0, res.TargetArmor - res.TotalArmorEffectiveDps * overheatS);
                double internalsLeft = res.TargetInternals
                    - res.TotalEffectiveDps * Math.Max(0.0, overheatS - res.TargetArmor / res.TotalArmorEffectiveDps);
                double restS = (armorLeft > 0.0 ? armorLeft / armorDps : 0.0) + internalsLeft / effDps;
                // With nothing left that may fire, there is no kill.
                res.TimeToKillS = effDps > 0.005 && !double.IsInfinity(restS)
                    ? (double?)Math.Round(overheatS + restS, 1, MidpointRounding.AwayFromZero)
                    : null;
            }

            int ownFront = FacetArmorForUnit(attacker, "front");
            int ownSide = FacetArmorForUnit(attacker, "side");
            double ownFrontWidthM = SilhouetteWidthForUnit(attacker, "front");
            string[] benchIds = { "tacsim.weapon.cannon_105", "tacsim.weapon.autocannon_30", "tacsim.weapon.laser_mk1" };
            for (int b = 0; b < benchIds.Length; b++)
            {
                var wp = TacSimGunCatalogModel.Figures(benchIds[b], guns);
                if (wp == null) continue;
                double? mrad = DispersionAtRange(wp, res.RangeM);
                int hitPct = mrad.HasValue ? TacSimComponentStudioModel.ComputeEngineHitProbPct(res.RangeM, mrad.Value, ownFrontWidthM) : 0;
                double rawDps = (Math.Max(0.0, wp.DamagePerHit) * Math.Max(1.0, wp.BurstRounds)) / Math.Max(1.0, wp.CycleMs / 1000.0);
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

        /// <summary>The guns in these duels that no pack gives figures for, each once.</summary>
        public static List<string> GunsNotSimulated(params DuelSimulationResult[] duels)
        {
            var res = new List<string>();
            foreach (var duel in duels)
            {
                if (duel == null) continue;
                foreach (var w in duel.Weapons)
                {
                    if (!w.Simulated && !res.Contains(w.WeaponRef)) res.Add(w.WeaponRef);
                }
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
            GunCatalog guns = null,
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
                var sim = SimulateUnitDuel(attacker, targetPresetId, sweepRanges[i], normFacet, guns, targetUnit);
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

        /// <summary>The shipped units offered as built-in opponents, by short id.</summary>
        public static readonly IReadOnlyList<string> BenchmarkIds =
            new[] { "line_tank", "heavy_mk1", "scout_mk1", "biped_mk1", "dray", "corvette" };

        private static readonly Lazy<Dictionary<string, UnitShipModel>> BenchmarkUnits = new Lazy<Dictionary<string, UnitShipModel>>(() =>
        {
            var res = new Dictionary<string, UnitShipModel>(StringComparer.Ordinal);
            foreach (string id in BenchmarkIds)
            {
                string unitId = "tacsim.unit." + id;
                if (!TacSimGunCatalogModel.Shipped.Units.TryGetValue(unitId, out var entry))
                    throw new InvalidOperationException($"The shipped unit packs hold no {unitId}.");
                var doc = JsonNode.NewObject();
                doc["manifest"] = JsonNode.NewObject();
                doc["manifest"]["id"] = JsonNode.FromString(entry.PackId);
                doc["entries"] = JsonNode.NewObject();
                doc["entries"][unitId] = JsonNode.NewObject();
                doc["entries"][unitId]["kind"] = JsonNode.FromString("unit");
                doc["entries"][unitId]["def"] = entry.Def;
                res[id] = TacSimUnitDesignerModel.Parse(doc);
            }
            return res;
        });

        /// <summary>A shipped unit as an opponent, by its short id. An unknown id gives the line tank.</summary>
        public static UnitShipModel BuildBenchmarkOpponentModel(string presetId)
        {
            return presetId != null && BenchmarkUnits.Value.TryGetValue(presetId, out var unit)
                ? unit
                : BenchmarkUnits.Value["line_tank"];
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
            GunCatalog guns = null)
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

            foreach (string oppId in BenchmarkIds)
            {
                var opp = BuildBenchmarkOpponentModel(oppId);
                var outSim = SimulateUnitDuel(attacker, oppId, clampedRange, normFacet, guns, opp);
                var inSim = SimulateUnitDuel(opp, attacker.UnitId, clampedRange, normFacet, guns, attacker);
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
                        rep.FastestKillTargetId = oppId;
                    }
                }

                double dom = MatchupDominanceMetric(outSim.TimeToKillS, inSim.TimeToKillS, pair.deltaS);
                if (dom < lowestDom)
                {
                    lowestDom = dom;
                    rep.ToughestMatchupTargetId = oppId;
                }

                rep.Rows.Add(new StudioUnitBenchmarkMatchupRow
                {
                    OpponentId = oppId,
                    OpponentLabel = opp.Label,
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
            GunCatalog guns = null)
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
                    var simAB = SimulateUnitDuel(a, b.UnitId, clampedRange, normFacet, guns, b);
                    var simBA = SimulateUnitDuel(b, a.UnitId, clampedRange, normFacet, guns, a);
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
            GunCatalog guns = null,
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

            foreach (string oppId in BenchmarkIds)
            {
                var opp = BuildBenchmarkOpponentModel(oppId);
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
                    var outSim = SimulateUnitDuel(attacker, oppId, rangeM, normFacet, guns, opp);
                    var inSim = SimulateUnitDuel(opp, attacker != null ? attacker.UnitId : string.Empty, rangeM, normFacet, guns, attacker);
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

                if (bestDom > highestDom || (bestDom == highestDom && !string.IsNullOrEmpty(rep.BestMatchupId) && string.CompareOrdinal(oppId, rep.BestMatchupId) < 0))
                {
                    highestDom = bestDom;
                    rep.BestMatchupId = oppId;
                }
                if (bestDom < lowestDom || (bestDom == lowestDom && !string.IsNullOrEmpty(rep.WorstCounterId) && string.CompareOrdinal(oppId, rep.WorstCounterId) < 0))
                {
                    lowestDom = bestDom;
                    rep.WorstCounterId = oppId;
                }

                rep.Rows.Add(new StudioUnitCounterPickRow
                {
                    OpponentId = oppId,
                    OpponentLabel = opp.Label,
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
