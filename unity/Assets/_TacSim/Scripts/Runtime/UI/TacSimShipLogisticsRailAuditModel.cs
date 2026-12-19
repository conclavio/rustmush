// Ship Gravity-Well Landing Clearance, Corridor Brachistochrone Range & Payload Rail Auditor
// (doc 18 s4.2, doc 19 cut A.2, crates/tacsim/src/definitions/logistics.rs).
// Unity parity with web/src/lib/content/ship-logistics-rail-audit.ts (PR 59).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioShipLogisticsFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioGravityLandingClearance
    {
        public string BodyId = string.Empty;
        public string Label = string.Empty;
        public int SurfaceMg;
        public bool CanLand;
        public double Twr;
    }

    public sealed class StudioCorridorCrossingEstimate
    {
        public string LegId = string.Empty;
        public string Label = string.Empty;
        public double DistanceAu;
        public double DurationDays;
        public double DeltaVKms;
        public double BurnTonnes;
        public int? BurnPctOfTank;
        public bool WithinTank;
    }

    public sealed class StudioShipLogisticsRailReport
    {
        public bool HasLogistics;
        public bool HasFlipDrive;
        public double DryMassT;
        public int Berths;
        public int OccupantAllowanceKg = 100;
        public long StowageMassTotalKg;
        public long PayloadFloorKg;
        public long PayloadCeilingKg;
        public long PayloadHeadroomKg;
        public int EffectiveLandingMg;
        public int ClearedBodyCount;
        public double? ProvisionsCrewDays;
        public int ErrorCount;
        public int WarningCount;
        public int RailHealthScore = 100;
        public readonly List<StudioGravityLandingClearance> LandingMatrix = new List<StudioGravityLandingClearance>();
        public readonly List<StudioCorridorCrossingEstimate> Crossings = new List<StudioCorridorCrossingEstimate>();
        public readonly List<StudioShipLogisticsFinding> Findings = new List<StudioShipLogisticsFinding>();
    }

    public static class TacSimShipLogisticsRailAuditModel
    {
        public const int MaxOccupantAllowanceKg = 1_000;
        public const double AuMeters = 149_597_870_700.0;
        public const double StandardGMps2 = 9.80665;
        public const double ProvisionsKgPerCrewDay = 2.0;

        private static readonly (string id, string label, int mg)[] GravityBodies =
        {
            ("phobos", "Phobos", 1),
            ("vesta", "Vesta", 25),
            ("ceres", "Ceres", 29),
            ("titan", "Titan", 138),
            ("luna", "Luna", 165),
            ("mars", "Mars", 379),
        };

        private static readonly (string id, string label, double au)[] CorridorLegs =
        {
            ("ceres_kirkwood", "Ceres -> Kirkwood", 0.08),
            ("ceres_vesta", "Ceres -> Vesta", 0.40),
            ("phobos_luna", "Phobos -> Luna", 0.52),
            ("ceres_phobos", "Ceres -> Phobos", 1.30),
        };

        private static JsonNode FindUnitDef(JsonNode doc)
        {
            if (doc == null || !doc["entries"].IsObject) return null;
            foreach (var kv in doc["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "unit" && kv.Value["def"].IsObject)
                    return kv.Value["def"];
            }
            return null;
        }

        private static bool BayAcceptsAny(JsonNode bay, params string[] tags)
        {
            if (bay == null || !bay.IsObject) return false;
            var acc = bay["accepts"];
            if (acc.Kind == JsonKind.String)
            {
                string val = acc.AsString();
                for (int i = 0; i < tags.Length; i++)
                    if (string.Equals(val, tags[i], StringComparison.Ordinal)) return true;
                return false;
            }
            var arr = acc.AsArray();
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i].Kind != JsonKind.String) continue;
                    string val = arr[i].AsString();
                    for (int j = 0; j < tags.Length; j++)
                        if (string.Equals(val, tags[j], StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        public static StudioShipLogisticsRailReport Analyze(JsonNode doc)
        {
            var rep = new StudioShipLogisticsRailReport();
            var def = FindUnitDef(doc);
            if (def == null || !def["logistics"].IsObject) return rep;
            var log = def["logistics"];

            rep.HasLogistics = true;
            rep.DryMassT = Math.Max(0.0, log.Double("dry_mass_t", 0.0));
            int berths = log.Int("berths", 0);
            int occKg = log.Int("occupant_allowance_kg", 100);
            long ceilingKg = log.Long("payload_ceiling_kg", 0L);

            long stowageMassTotalKg = 0L;
            long cargoKg = 0L;
            long propKg = 0L;
            long provKg = 0L;
            if (log["stowage"].IsObject)
            {
                foreach (var kv in log["stowage"].AsObject())
                {
                    var bay = kv.Value;
                    if (!bay.IsObject || !bay["limits"].IsObject) continue;
                    long massKg = Math.Max(0L, bay["limits"].Long("si.mass_kg", 0L));
                    stowageMassTotalKg += massKg;
                    if (kv.Key == "propellant" || BayAcceptsAny(bay, "stow.propellant")) propKg += massKg;
                    else if (kv.Key == "provisions" || BayAcceptsAny(bay, "stow.provisions")) provKg += massKg;
                    else if (kv.Key == "cargo" || BayAcceptsAny(bay, "stow.bulk", "stow.general", "stow.ore", "stow.cargo", "stow.container")) cargoKg += massKg;
                }
            }

            int safeBerths = Math.Max(0, berths);
            int safeOcc = Math.Max(0, occKg);
            long floorKg = stowageMassTotalKg + (long)safeBerths * safeOcc;

            rep.Berths = safeBerths;
            rep.OccupantAllowanceKg = safeOcc;
            rep.StowageMassTotalKg = stowageMassTotalKg;
            rep.PayloadFloorKg = floorKg;
            rep.PayloadCeilingKg = ceilingKg;
            rep.PayloadHeadroomKg = ceilingKg - floorKg;

            if (berths < 1)
                AddFinding(rep, "error", "INVALID_BERTH_COUNT", $"logistics.berths ({berths}) must be >= 1.");
            if (occKg < 1 || occKg > MaxOccupantAllowanceKg)
                AddFinding(rep, "error", "INVALID_OCCUPANT_ALLOWANCE", $"logistics.occupant_allowance_kg ({occKg}) must be in 1..{MaxOccupantAllowanceKg}.");
            if (ceilingKg < floorKg)
                AddFinding(rep, "error", "PAYLOAD_BELOW_STOWAGE_FLOOR", $"logistics.payload_ceiling_kg ({ceilingKg} kg) is below stowage + occupants floor ({floorKg} kg).");

            var flip = log["drive"].IsObject && log["drive"]["law"].IsObject && log["drive"]["law"]["flip"].IsObject
                ? log["drive"]["law"]["flip"]
                : null;
            rep.HasFlipDrive = flip != null;

            if (flip != null)
            {
                int accelMg = flip.Int("accel_mg", 0);
                double exhaustKms = flip.Double("exhaust_kms", 0.0);
                bool hasLanding = flip.ContainsKey("landing_accel_mg");
                int rawLanding = hasLanding ? flip.Int("landing_accel_mg", 0) : accelMg;
                rep.EffectiveLandingMg = rawLanding;

                if (accelMg <= 0 || exhaustKms <= 0.0 || (hasLanding && rawLanding <= 0))
                    AddFinding(rep, "error", "INVALID_DRIVE_PARAMS", "Flip drive requires positive accel_mg, exhaust_kms, and landing_accel_mg.");

                for (int i = 0; i < GravityBodies.Length; i++)
                {
                    var b = GravityBodies[i];
                    bool canLand = rep.EffectiveLandingMg > b.mg;
                    if (canLand) rep.ClearedBodyCount++;
                    rep.LandingMatrix.Add(new StudioGravityLandingClearance
                    {
                        BodyId = b.id,
                        Label = b.label,
                        SurfaceMg = b.mg,
                        CanLand = canLand,
                        Twr = b.mg > 0 ? Math.Round(rep.EffectiveLandingMg / (double)b.mg, 2, MidpointRounding.AwayFromZero) : 0.0,
                    });
                }

                if (rep.EffectiveLandingMg <= 29)
                    AddFinding(rep, "warning", "CANNOT_LAND_ON_CERES", $"Effective landing thrust ({rep.EffectiveLandingMg} mg) cannot clear Ceres gravity (29 mg).");

                if (accelMg > 0 && exhaustKms > 0.0)
                {
                    double aMps2 = (accelMg / 1000.0) * StandardGMps2;
                    double finalMassT = Math.Max(1.0, rep.DryMassT + cargoKg / 1000.0);
                    double tankT = propKg / 1000.0;

                    for (int i = 0; i < CorridorLegs.Length; i++)
                    {
                        var leg = CorridorLegs[i];
                        double distM = leg.au * AuMeters;
                        double durS = 2.0 * Math.Sqrt(distM / aMps2);
                        double durDays = Math.Round(durS / 86_400.0, 1, MidpointRounding.AwayFromZero);
                        double dvKms = Math.Round((aMps2 * durS) / 1000.0, 1, MidpointRounding.AwayFromZero);
                        double burnT = Math.Round(finalMassT * (Math.Exp(dvKms / exhaustKms) - 1.0), 1, MidpointRounding.AwayFromZero);
                        int? burnPct = tankT > 0.0 ? (int?)(int)Math.Round(burnT * 100.0 / tankT, MidpointRounding.AwayFromZero) : null;
                        rep.Crossings.Add(new StudioCorridorCrossingEstimate
                        {
                            LegId = leg.id,
                            Label = leg.label,
                            DistanceAu = leg.au,
                            DurationDays = durDays,
                            DeltaVKms = dvKms,
                            BurnTonnes = burnT,
                            BurnPctOfTank = burnPct,
                            WithinTank = tankT > 0.0 && burnT <= tankT,
                        });
                    }
                }
            }

            if (provKg > 0L && safeBerths > 0)
            {
                rep.ProvisionsCrewDays = Math.Round(provKg / (safeBerths * ProvisionsKgPerCrewDay), 1, MidpointRounding.AwayFromZero);
                for (int i = 0; i < rep.Crossings.Count; i++)
                {
                    if (rep.Crossings[i].LegId == "ceres_phobos" && rep.ProvisionsCrewDays.Value < rep.Crossings[i].DurationDays)
                    {
                        AddFinding(rep, "warning", "PROVISIONS_UNDER_CROSSING",
                            $"Full-crew provisions ({rep.ProvisionsCrewDays.Value:0.#}d) fall short of Ceres-Phobos crossing ({rep.Crossings[i].DurationDays:0.#}d).");
                    }
                }
            }

            rep.RailHealthScore = Math.Max(0, 100 - rep.ErrorCount * 20 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode Repair(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc["entries"].IsObject) return doc;
            var cloned = doc.Clone();
            var def = FindUnitDef(cloned);
            if (def == null || !def["logistics"].IsObject) return doc;
            var log = def["logistics"];
            var logObj = log.AsObject();
            if (logObj == null) return doc;

            int changes = 0;
            int berths = log.Int("berths", 0);
            if (berths < 1)
            {
                logObj["berths"] = JsonNode.FromLong(1L);
                berths = 1;
                changes++;
            }
            int occ = log.Int("occupant_allowance_kg", 100);
            if (occ < 1 || occ > MaxOccupantAllowanceKg)
            {
                int clamped = Math.Min(MaxOccupantAllowanceKg, Math.Max(1, occ > 0 ? occ : 100));
                logObj["occupant_allowance_kg"] = JsonNode.FromLong(clamped);
                occ = clamped;
                changes++;
            }

            long stowageTotal = 0L;
            if (log["stowage"].IsObject)
            {
                foreach (var kv in log["stowage"].AsObject())
                {
                    if (kv.Value.IsObject && kv.Value["limits"].IsObject)
                        stowageTotal += Math.Max(0L, kv.Value["limits"].Long("si.mass_kg", 0L));
                }
            }
            long floorKg = stowageTotal + (long)berths * occ;
            long curCeiling = log.Long("payload_ceiling_kg", 0L);
            if (curCeiling < floorKg)
            {
                long nextCeiling = ((floorKg + 999L) / 1000L) * 1000L;
                logObj["payload_ceiling_kg"] = JsonNode.FromLong(nextCeiling);
                changes++;
            }

            if (log["drive"].IsObject && log["drive"]["law"].IsObject && log["drive"]["law"]["flip"].IsObject)
            {
                var flip = log["drive"]["law"]["flip"];
                var flipObj = flip.AsObject();
                if (flip.Int("accel_mg", 0) <= 0)
                {
                    flipObj["accel_mg"] = JsonNode.FromLong(1000L);
                    changes++;
                }
                if (flip.Double("exhaust_kms", 0.0) <= 0.0)
                {
                    flipObj["exhaust_kms"] = JsonNode.FromLong(26833L);
                    changes++;
                }
                if (flip.ContainsKey("landing_accel_mg") && flip.Int("landing_accel_mg", 0) <= 0)
                {
                    flipObj["landing_accel_mg"] = JsonNode.FromLong(50L);
                    changes++;
                }
            }

            fixedCount = changes;
            return changes > 0 ? cloned : doc;
        }

        private static void AddFinding(StudioShipLogisticsRailReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioShipLogisticsFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
