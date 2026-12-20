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

        public sealed class StudioShipMissionProfileSpec
        {
            public string Id = string.Empty;
            public string Label = string.Empty;
            public double DistanceAu;
            public bool RoundTrip;
            public double ProvisionsMultiplier;
            public int ReserveMarginPct;
        }

        public static readonly StudioShipMissionProfileSpec[] MissionProfiles =
        {
            new StudioShipMissionProfileSpec
            {
                Id = "belt_local", Label = "Belt Local Hauler (0.40 AU)", DistanceAu = 0.40,
                RoundTrip = false, ProvisionsMultiplier = 2.0, ReserveMarginPct = 15,
            },
            new StudioShipMissionProfileSpec
            {
                Id = "inner_corridor", Label = "Inner Corridor (1.30 AU)", DistanceAu = 1.30,
                RoundTrip = false, ProvisionsMultiplier = 2.0, ReserveMarginPct = 15,
            },
            new StudioShipMissionProfileSpec
            {
                Id = "deep_roundtrip", Label = "Deep Round-Trip (1.30 AU x2)", DistanceAu = 1.30,
                RoundTrip = true, ProvisionsMultiplier = 2.4, ReserveMarginPct = 15,
            },
        };

        public sealed class StudioShipLoadRangePoint
        {
            public int LoadPct;
            public double CargoTonnes;
            public double WetMassTonnes;
            public double DeltaVKms;
            public double MaxOneWayAu;
            public double MaxOneWayDays;
            public double MaxRoundTripAu;
        }

        public sealed class StudioShipCorridorLegCapability
        {
            public string LegId = string.Empty;
            public string Label = string.Empty;
            public double DistanceAu;
            public double DurationDays;
            public double OneWayBurnT;
            public double RoundTripDeadheadBurnT;
            public double RoundTripLoadedBurnT;
            public bool CanClearOneWay;
            public bool CanClearRoundTripDeadhead;
            public bool CanClearRoundTripLoaded;
        }

        public sealed class StudioShipMissionEnvelopeReport
        {
            public bool HasMissionProfile;
            public string TargetId = "inner_corridor";
            public string TargetLabel = string.Empty;
            public double DryMassT;
            public double CargoCapT;
            public double PropellantTankT;
            public int ProvisionsKg;
            public double WetToDryMassRatio = 1.0;
            public double PropellantMassFractionPct;
            public double UnladenDeltaVKms;
            public double FullLoadDeltaVKms;
            public double UnladenMaxRangeAu;
            public double FullLoadMaxRangeAu;
            public double FullLoadRoundTripAu;
            public int OneWayClearedCount;
            public int RoundTripClearedCount;
            public int RequiredPropellantT;
            public double PropellantDeficitT;
            public int RequiredProvisionsKg;
            public int ProvisionsDeficitKg;
            public bool MeetsTargetMission;
            public int EnduranceScore;
            public string EnduranceGrade = "F";
            public readonly List<StudioShipLoadRangePoint> LoadCurve = new List<StudioShipLoadRangePoint>();
            public readonly List<StudioShipCorridorLegCapability> LegCapabilities = new List<StudioShipCorridorLegCapability>();
        }

        public sealed class StudioShipMissionResizeResult
        {
            public bool Resized;
            public string TargetId = "inner_corridor";
            public double PreviousPropellantT;
            public double NextPropellantT;
            public int PreviousProvisionsKg;
            public int NextProvisionsKg;
            public long PreviousPayloadCeilingKg;
            public long NextPayloadCeilingKg;
            public int ScoreBefore;
            public int ScoreAfter;
        }

        private static StudioShipMissionProfileSpec ResolveMissionProfile(string targetId)
        {
            for (int i = 0; i < MissionProfiles.Length; i++)
                if (string.Equals(MissionProfiles[i].Id, targetId, StringComparison.Ordinal))
                    return MissionProfiles[i];
            return MissionProfiles[1];
        }

        public static StudioShipMissionEnvelopeReport AnalyzeMissionEnvelope(JsonNode doc, string targetId = "inner_corridor")
        {
            var profile = ResolveMissionProfile(targetId);
            var rep = new StudioShipMissionEnvelopeReport
            {
                TargetId = profile.Id,
                TargetLabel = profile.Label,
            };

            var def = FindUnitDef(doc);
            if (def == null || !def["logistics"].IsObject) return rep;
            var log = def["logistics"];
            var flip = log["drive"].IsObject && log["drive"]["law"].IsObject && log["drive"]["law"]["flip"].IsObject
                ? log["drive"]["law"]["flip"]
                : null;
            if (flip == null) return rep;

            double accelMg = flip.Double("accel_mg", 0.0);
            double exhaustKms = flip.Double("exhaust_kms", 0.0);
            if (accelMg <= 0.0 || exhaustKms <= 0.0) return rep;

            double dryMassT = Math.Max(1.0, log.Double("dry_mass_t", 0.0));
            int berths = Math.Max(1, log.Int("berths", 1));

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
                    if (kv.Key == "propellant" || BayAcceptsAny(bay, "stow.propellant")) propKg += massKg;
                    else if (kv.Key == "provisions" || BayAcceptsAny(bay, "stow.provisions")) provKg += massKg;
                    else if (kv.Key == "cargo" || BayAcceptsAny(bay, "stow.bulk", "stow.general", "stow.ore", "stow.cargo", "stow.container")) cargoKg += massKg;
                }
            }

            double cargoCapT = Math.Round(cargoKg / 1000.0, 1, MidpointRounding.AwayFromZero);
            double propellantTankT = Math.Round(propKg / 1000.0, 1, MidpointRounding.AwayFromZero);
            int provisionsKg = (int)provKg;
            double aMps2 = (accelMg / 1000.0) * StandardGMps2;

            int[] loadSteps = { 0, 25, 50, 75, 100 };
            for (int i = 0; i < loadSteps.Length; i++)
            {
                int loadPct = loadSteps[i];
                double cargoT = Math.Round(cargoCapT * (loadPct / 100.0), 1, MidpointRounding.AwayFromZero);
                double finalMassT = Math.Max(1.0, dryMassT + cargoT);
                double wetMassT = Math.Round(finalMassT + propellantTankT, 1, MidpointRounding.AwayFromZero);
                double dvKms = propellantTankT > 0.0 ? exhaustKms * Math.Log((finalMassT + propellantTankT) / finalMassT) : 0.0;
                double dvMps = dvKms * 1000.0;
                double maxOneWayAu = dvMps > 0.0 ? Math.Round(((dvMps * dvMps) / (4.0 * aMps2)) / AuMeters, 2, MidpointRounding.AwayFromZero) : 0.0;
                double maxOneWayDays = dvMps > 0.0 ? Math.Round((dvMps / aMps2) / 86_400.0, 1, MidpointRounding.AwayFromZero) : 0.0;
                double halfDvMps = dvMps * 0.5;
                double maxRoundTripAu = halfDvMps > 0.0 ? Math.Round(((halfDvMps * halfDvMps) / (4.0 * aMps2)) / AuMeters, 2, MidpointRounding.AwayFromZero) : 0.0;
                rep.LoadCurve.Add(new StudioShipLoadRangePoint
                {
                    LoadPct = loadPct,
                    CargoTonnes = cargoT,
                    WetMassTonnes = wetMassT,
                    DeltaVKms = Math.Round(dvKms, 1, MidpointRounding.AwayFromZero),
                    MaxOneWayAu = maxOneWayAu,
                    MaxOneWayDays = maxOneWayDays,
                    MaxRoundTripAu = maxRoundTripAu,
                });
            }

            double finalFullT = Math.Max(1.0, dryMassT + cargoCapT);
            double fullWetMassT = finalFullT + propellantTankT;
            rep.HasMissionProfile = true;
            rep.DryMassT = dryMassT;
            rep.CargoCapT = cargoCapT;
            rep.PropellantTankT = propellantTankT;
            rep.ProvisionsKg = provisionsKg;
            rep.WetToDryMassRatio = Math.Round(fullWetMassT / finalFullT, 2, MidpointRounding.AwayFromZero);
            rep.PropellantMassFractionPct = Math.Round((propellantTankT / fullWetMassT) * 100.0, 1, MidpointRounding.AwayFromZero);
            rep.UnladenDeltaVKms = rep.LoadCurve[0].DeltaVKms;
            rep.FullLoadDeltaVKms = rep.LoadCurve[4].DeltaVKms;
            rep.UnladenMaxRangeAu = rep.LoadCurve[0].MaxOneWayAu;
            rep.FullLoadMaxRangeAu = rep.LoadCurve[4].MaxOneWayAu;
            rep.FullLoadRoundTripAu = rep.LoadCurve[4].MaxRoundTripAu;

            for (int i = 0; i < CorridorLegs.Length; i++)
            {
                var leg = CorridorLegs[i];
                double distM = leg.au * AuMeters;
                double durS = 2.0 * Math.Sqrt(distM / aMps2);
                double durDays = Math.Round(durS / 86_400.0, 1, MidpointRounding.AwayFromZero);
                double dvKms = (aMps2 * durS) / 1000.0;
                double oneWayBurnT = Math.Round(finalFullT * (Math.Exp(dvKms / exhaustKms) - 1.0), 1, MidpointRounding.AwayFromZero);
                double retEmptyFuel = dryMassT * (Math.Exp(dvKms / exhaustKms) - 1.0);
                double rtDeadheadBurnT = Math.Round((finalFullT + retEmptyFuel) * Math.Exp(dvKms / exhaustKms) - finalFullT, 1, MidpointRounding.AwayFromZero);
                double rtLoadedBurnT = Math.Round(finalFullT * (Math.Exp((2.0 * dvKms) / exhaustKms) - 1.0), 1, MidpointRounding.AwayFromZero);
                bool canOne = propellantTankT >= oneWayBurnT - 1e-6;
                bool canRtD = propellantTankT >= rtDeadheadBurnT - 1e-6;
                bool canRtL = propellantTankT >= rtLoadedBurnT - 1e-6;
                if (canOne) rep.OneWayClearedCount++;
                if (canRtD) rep.RoundTripClearedCount++;
                rep.LegCapabilities.Add(new StudioShipCorridorLegCapability
                {
                    LegId = leg.id,
                    Label = leg.label,
                    DistanceAu = leg.au,
                    DurationDays = durDays,
                    OneWayBurnT = oneWayBurnT,
                    RoundTripDeadheadBurnT = rtDeadheadBurnT,
                    RoundTripLoadedBurnT = rtLoadedBurnT,
                    CanClearOneWay = canOne,
                    CanClearRoundTripDeadhead = canRtD,
                    CanClearRoundTripLoaded = canRtL,
                });
            }

            double targetDistM = profile.DistanceAu * AuMeters;
            double targetDurS = 2.0 * Math.Sqrt(targetDistM / aMps2);
            double targetDurDays = targetDurS / 86_400.0;
            double targetDvKms = (aMps2 * targetDurS) / 1000.0;
            double targetBasePropT = profile.RoundTrip
                ? finalFullT * (Math.Exp((2.0 * targetDvKms) / exhaustKms) - 1.0)
                : finalFullT * (Math.Exp(targetDvKms / exhaustKms) - 1.0);
            rep.RequiredPropellantT = Math.Max(1, (int)Math.Ceiling(targetBasePropT * (1.0 + profile.ReserveMarginPct / 100.0)));
            rep.PropellantDeficitT = Math.Round(Math.Max(0.0, rep.RequiredPropellantT - propellantTankT), 1, MidpointRounding.AwayFromZero);
            rep.RequiredProvisionsKg = Math.Max(100, (int)Math.Ceiling((targetDurDays * profile.ProvisionsMultiplier * berths * ProvisionsKgPerCrewDay) / 100.0) * 100);
            rep.ProvisionsDeficitKg = Math.Max(0, rep.RequiredProvisionsKg - provisionsKg);
            rep.MeetsTargetMission = rep.PropellantDeficitT <= 0.0 && rep.ProvisionsDeficitKg <= 0;

            int penalty = 0;
            if (rep.PropellantDeficitT > 0.0)
                penalty += Math.Min(45, Math.Max(10, (int)Math.Round((rep.PropellantDeficitT / Math.Max(1.0, rep.RequiredPropellantT)) * 55.0, MidpointRounding.AwayFromZero)));
            if (rep.ProvisionsDeficitKg > 0)
                penalty += Math.Min(25, Math.Max(8, (int)Math.Round((rep.ProvisionsDeficitKg / Math.Max(100.0, rep.RequiredProvisionsKg)) * 30.0, MidpointRounding.AwayFromZero)));
            if (rep.OneWayClearedCount < CorridorLegs.Length)
                penalty += (CorridorLegs.Length - rep.OneWayClearedCount) * 8;

            rep.EnduranceScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.EnduranceGrade = rep.EnduranceScore >= 90 ? "A" : rep.EnduranceScore >= 75 ? "B" : rep.EnduranceScore >= 60 ? "C" : rep.EnduranceScore >= 40 ? "D" : "F";
            return rep;
        }

        public static JsonNode AutoSizeForMission(
            JsonNode doc,
            out StudioShipMissionResizeResult result,
            string targetId = "inner_corridor")
        {
            var profile = ResolveMissionProfile(targetId);
            var before = AnalyzeMissionEnvelope(doc, profile.Id);
            var railBefore = Analyze(doc);
            result = new StudioShipMissionResizeResult
            {
                TargetId = profile.Id,
                PreviousPropellantT = before.PropellantTankT,
                NextPropellantT = before.PropellantTankT,
                PreviousProvisionsKg = before.ProvisionsKg,
                NextProvisionsKg = before.ProvisionsKg,
                PreviousPayloadCeilingKg = railBefore.PayloadCeilingKg,
                NextPayloadCeilingKg = railBefore.PayloadCeilingKg,
                ScoreBefore = before.EnduranceScore,
                ScoreAfter = before.EnduranceScore,
            };
            if (!before.HasMissionProfile) return doc;
            if (before.MeetsTargetMission && railBefore.PayloadHeadroomKg >= 0L) return doc;

            var cloned = doc.Clone();
            var def = FindUnitDef(cloned);
            if (def == null || !def["logistics"].IsObject) return doc;
            var log = def["logistics"];
            var logObj = log.AsObject();
            if (logObj == null) return doc;
            if (!log["stowage"].IsObject) logObj["stowage"] = JsonNode.NewObject();
            var stowObj = log["stowage"].AsObject();

            bool changed = false;

            if (before.PropellantDeficitT > 0.0)
            {
                string propKey = null;
                foreach (var kv in stowObj)
                {
                    if (kv.Key == "propellant" || BayAcceptsAny(kv.Value, "stow.propellant"))
                    {
                        propKey = kv.Key;
                        break;
                    }
                }
                if (propKey == null)
                {
                    propKey = "propellant";
                    var bayNew = JsonNode.NewObject();
                    bayNew["accepts"] = JsonNode.FromString("stow.propellant");
                    var limNew = JsonNode.NewObject();
                    limNew["si.mass_kg"] = JsonNode.FromLong(0L);
                    limNew["si.volume_l"] = JsonNode.FromLong(0L);
                    bayNew["limits"] = limNew;
                    stowObj[propKey] = bayNew;
                }
                var bay = stowObj[propKey];
                if (!bay["limits"].IsObject) bay["limits"] = JsonNode.NewObject();
                var lim = bay["limits"].AsObject();
                long curMass = Math.Max(0L, bay["limits"].Long("si.mass_kg", 0L));
                long addKg = (long)Math.Round(before.PropellantDeficitT * 1000.0, MidpointRounding.AwayFromZero);
                long nextMass = curMass + addKg;
                lim["si.mass_kg"] = JsonNode.FromLong(nextMass);
                long curVol = Math.Max(0L, bay["limits"].Long("si.volume_l", 0L));
                if (curVol < nextMass) lim["si.volume_l"] = JsonNode.FromLong(nextMass);
                changed = true;
            }

            if (before.ProvisionsDeficitKg > 0)
            {
                string provKey = null;
                foreach (var kv in stowObj)
                {
                    if (kv.Key == "provisions" || BayAcceptsAny(kv.Value, "stow.provisions"))
                    {
                        provKey = kv.Key;
                        break;
                    }
                }
                if (provKey == null)
                {
                    provKey = "provisions";
                    var bayNew = JsonNode.NewObject();
                    bayNew["accepts"] = JsonNode.FromString("stow.provisions");
                    var limNew = JsonNode.NewObject();
                    limNew["si.mass_kg"] = JsonNode.FromLong(0L);
                    limNew["si.volume_l"] = JsonNode.FromLong(0L);
                    bayNew["limits"] = limNew;
                    stowObj[provKey] = bayNew;
                }
                var bay = stowObj[provKey];
                if (!bay["limits"].IsObject) bay["limits"] = JsonNode.NewObject();
                var lim = bay["limits"].AsObject();
                long curMass = Math.Max(0L, bay["limits"].Long("si.mass_kg", 0L));
                long nextMass = curMass + before.ProvisionsDeficitKg;
                lim["si.mass_kg"] = JsonNode.FromLong(nextMass);
                long curVol = Math.Max(0L, bay["limits"].Long("si.volume_l", 0L));
                long minVol = (long)Math.Round(nextMass * 2.5, MidpointRounding.AwayFromZero);
                if (curVol < minVol) lim["si.volume_l"] = JsonNode.FromLong(minVol);
                changed = true;
            }

            long stowageTotal = 0L;
            foreach (var kv in stowObj)
            {
                if (kv.Value.IsObject && kv.Value["limits"].IsObject)
                    stowageTotal += Math.Max(0L, kv.Value["limits"].Long("si.mass_kg", 0L));
            }
            int berths = Math.Max(1, log.Int("berths", 1));
            int occKg = Math.Max(1, log.Int("occupant_allowance_kg", 100));
            long floorKg = stowageTotal + (long)berths * occKg;
            long curCeiling = log.Long("payload_ceiling_kg", 0L);
            if (curCeiling < floorKg)
            {
                logObj["payload_ceiling_kg"] = JsonNode.FromLong(((floorKg + 999L) / 1000L) * 1000L);
                changed = true;
            }

            if (!changed) return doc;
            var after = AnalyzeMissionEnvelope(cloned, profile.Id);
            var railAfter = Analyze(cloned);
            result.Resized = true;
            result.NextPropellantT = after.PropellantTankT;
            result.NextProvisionsKg = after.ProvisionsKg;
            result.NextPayloadCeilingKg = railAfter.PayloadCeilingKg;
            result.ScoreAfter = after.EnduranceScore;
            return cloned;
        }

        // =========================================================================
        // Unified Ship Flight & Logistics Readiness Scorecard & 5-Stage Healer (PR 204)
        // =========================================================================

        public sealed class StudioShipFlightReadinessReport
        {
            public bool HasLogistics;
            public string TargetId = "inner_corridor";
            public StudioShipLogisticsRailReport Rail;
            public StudioShipMissionEnvelopeReport Envelope;
            public bool DryMassInvalid;
            public bool CannotLandOnCeres;
            public bool ProvisionsUnderCrossing;
            public bool MissingDriveLaw;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForFlight;
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioShipFlightHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public string TargetId = "inner_corridor";
            public int RepairedDryMass;
            public int SynthesizedDriveLaw;
            public int RepairedRailFields;
            public int BoostedLandingThrusters;
            public bool MissionResized;
            public int TotalActions;
            public int ScoreBefore;
            public int ScoreAfter;
            public string GradeBefore = "F";
            public string GradeAfter = "F";
            public string Summary = string.Empty;
        }

        private static string FlightGradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioShipFlightReadinessReport AnalyzeFlightReadiness(
            JsonNode doc,
            string targetId = "inner_corridor")
        {
            var profile = ResolveMissionProfile(targetId);
            var rail = Analyze(doc);
            var envelope = AnalyzeMissionEnvelope(doc, profile.Id);

            bool hasLogistics = rail.HasLogistics;
            bool dryMassInvalid = hasLogistics && rail.DryMassT <= 0.0;
            bool cannotLandOnCeres = rail.HasFlipDrive && rail.EffectiveLandingMg <= 29;
            bool provisionsUnderCrossing = rail.Findings.Exists(f => f.Code == "PROVISIONS_UNDER_CROSSING");
            bool missingDriveLaw = hasLogistics && !rail.HasFlipDrive;

            int totalErrors = rail.ErrorCount + (dryMassInvalid ? 1 : 0);
            int totalWarnings = rail.WarningCount
                + (missingDriveLaw ? 1 : 0)
                + (envelope.HasMissionProfile && !envelope.MeetsTargetMission ? 1 : 0);
            int autoFixableCount = hasLogistics ? (totalErrors + totalWarnings) : 0;

            int readinessScore = 0;
            if (hasLogistics)
            {
                if (!envelope.HasMissionProfile)
                {
                    readinessScore = Math.Max(0, Math.Min(100, Math.Min(rail.RailHealthScore, 100 - totalErrors * 18 - totalWarnings * 8)));
                }
                else
                {
                    int railPart = Math.Max(0, Math.Min(100, 100 - totalErrors * 20 - rail.WarningCount * 8));
                    int endurancePart = envelope.EnduranceScore;
                    readinessScore = Math.Max(0, Math.Min(100, (int)Math.Round((railPart * 55 + endurancePart * 45) / 100.0, MidpointRounding.AwayFromZero)));
                }
            }
            string grade = FlightGradeFromScore(readinessScore);
            bool readyForFlight = hasLogistics && rail.HasFlipDrive && totalErrors == 0 && totalWarnings == 0 && envelope.MeetsTargetMission && readinessScore >= 90;

            string nextAction;
            if (!hasLogistics)
                nextAction = "Add a logistics block to configure ship mass, stowage, and flip drive.";
            else if (dryMassInvalid)
                nextAction = "Set positive dry_mass_t on ship logistics.";
            else if (missingDriveLaw)
                nextAction = "Install a flip drive law (accel_mg, exhaust_kms, landing_accel_mg).";
            else if (rail.ErrorCount > 0)
                nextAction = $"Repair {rail.ErrorCount} logistics rail / drive bound error(s).";
            else if (cannotLandOnCeres)
                nextAction = "Boost landing_accel_mg above 29 mg (50 mg standard) for Ceres gravity clearance.";
            else if (envelope.HasMissionProfile && !envelope.MeetsTargetMission)
                nextAction = $"Expand tankage (+{envelope.PropellantDeficitT:0.#}t) and provisions (+{envelope.ProvisionsDeficitKg} kg) for {envelope.TargetLabel}.";
            else if (provisionsUnderCrossing)
                nextAction = "Top up provisions locker to cover the Ceres-Phobos crossing duration.";
            else
                nextAction = $"Ship clears payload rail, Ceres landing gravity, and {envelope.TargetLabel} endurance with reserve.";

            return new StudioShipFlightReadinessReport
            {
                HasLogistics = hasLogistics,
                TargetId = profile.Id,
                Rail = rail,
                Envelope = envelope,
                DryMassInvalid = dryMassInvalid,
                CannotLandOnCeres = cannotLandOnCeres,
                ProvisionsUnderCrossing = provisionsUnderCrossing,
                MissingDriveLaw = missingDriveLaw,
                TotalErrors = totalErrors,
                TotalWarnings = totalWarnings,
                AutoFixableCount = autoFixableCount,
                ReadinessScore = readinessScore,
                Grade = grade,
                ReadyForFlight = readyForFlight,
                NextPriorityAction = nextAction,
            };
        }

        public static StudioShipFlightHealResult HealFlightLogistics(
            JsonNode doc,
            string targetId = "inner_corridor")
        {
            var profile = ResolveMissionProfile(targetId);
            var before = AnalyzeFlightReadiness(doc, profile.Id);
            if (!before.HasLogistics || doc == null || !doc.IsObject)
            {
                return new StudioShipFlightHealResult
                {
                    Doc = doc,
                    Changed = false,
                    TargetId = profile.Id,
                    ScoreBefore = before.ReadinessScore,
                    ScoreAfter = before.ReadinessScore,
                    GradeBefore = before.Grade,
                    GradeAfter = before.Grade,
                    Summary = "No ship logistics block available to heal.",
                };
            }

            var workingDoc = doc.Clone();
            int repairedDryMass = 0;
            int synthesizedDriveLaw = 0;
            int repairedRailFields = 0;
            int boostedLandingThrusters = 0;
            bool missionResized = false;

            // Stage 1: Repair non-positive dry_mass_t
            {
                var def = FindUnitDef(workingDoc);
                var log = def != null && def["logistics"].IsObject ? def["logistics"] : null;
                if (log != null && log.Double("dry_mass_t", 0.0) <= 0.0)
                {
                    log["dry_mass_t"] = JsonNode.FromLong(240L);
                    repairedDryMass = 1;
                }
            }

            // Stage 2: Synthesize canonical flip drive law if missing
            {
                var def = FindUnitDef(workingDoc);
                var log = def != null && def["logistics"].IsObject ? def["logistics"] : null;
                if (log != null)
                {
                    bool hasFlip = log["drive"].IsObject && log["drive"]["law"].IsObject && log["drive"]["law"]["flip"].IsObject;
                    if (!hasFlip)
                    {
                        if (!log["drive"].IsObject) log["drive"] = JsonNode.NewObject();
                        var drive = log["drive"];
                        if (string.IsNullOrWhiteSpace(drive.Str("class", string.Empty)))
                            drive["class"] = JsonNode.FromString("coast_hauler");
                        if (!drive["law"].IsObject) drive["law"] = JsonNode.NewObject();
                        var flip = JsonNode.NewObject();
                        flip["accel_mg"] = JsonNode.FromLong(1000L);
                        flip["exhaust_kms"] = JsonNode.FromLong(26833L);
                        flip["landing_accel_mg"] = JsonNode.FromLong(50L);
                        drive["law"]["flip"] = flip;
                        synthesizedDriveLaw = 1;
                    }
                }
            }

            // Stage 3: Run Repair
            {
                var repaired = Repair(workingDoc, out int fixedCount);
                if (fixedCount > 0)
                {
                    workingDoc = repaired;
                    repairedRailFields = fixedCount;
                }
            }

            // Stage 4: Boost landing_accel_mg above Ceres gravity (> 29 mg -> 50 mg)
            {
                var railMid = Analyze(workingDoc);
                if (railMid.HasFlipDrive && railMid.EffectiveLandingMg <= 29)
                {
                    var def = FindUnitDef(workingDoc);
                    var log = def != null && def["logistics"].IsObject ? def["logistics"] : null;
                    if (log != null && log["drive"].IsObject && log["drive"]["law"].IsObject && log["drive"]["law"]["flip"].IsObject)
                    {
                        log["drive"]["law"]["flip"]["landing_accel_mg"] = JsonNode.FromLong(50L);
                        boostedLandingThrusters = 1;
                    }
                }
            }

            // Stage 5: Auto-size tankage & provisions for target mission + ensure Ceres-Phobos crossing provisions + sync ceiling
            {
                var sizedDoc = AutoSizeForMission(workingDoc, out var sized, profile.Id);
                if (sized.Resized)
                {
                    workingDoc = sizedDoc;
                    missionResized = true;
                }
                var postRail = Analyze(workingDoc);
                StudioCorridorCrossingEstimate ceresPhobos = null;
                for (int i = 0; i < postRail.Crossings.Count; i++)
                    if (postRail.Crossings[i].LegId == "ceres_phobos") { ceresPhobos = postRail.Crossings[i]; break; }
                if (ceresPhobos != null && postRail.Findings.Exists(f => f.Code == "PROVISIONS_UNDER_CROSSING"))
                {
                    var def = FindUnitDef(workingDoc);
                    var log = def != null && def["logistics"].IsObject ? def["logistics"] : null;
                    if (log != null)
                    {
                        if (!log["stowage"].IsObject) log["stowage"] = JsonNode.NewObject();
                        var stowObj = log["stowage"].AsObject();
                        string provKey = null;
                        foreach (var kv in stowObj)
                        {
                            if (kv.Key == "provisions" || BayAcceptsAny(kv.Value, "stow.provisions"))
                            {
                                provKey = kv.Key;
                                break;
                            }
                        }
                        if (provKey == null)
                        {
                            provKey = "provisions";
                            var bayNew = JsonNode.NewObject();
                            bayNew["accepts"] = JsonNode.FromString("stow.provisions");
                            var limNew = JsonNode.NewObject();
                            limNew["si.mass_kg"] = JsonNode.FromLong(0L);
                            limNew["si.volume_l"] = JsonNode.FromLong(0L);
                            bayNew["limits"] = limNew;
                            stowObj[provKey] = bayNew;
                        }
                        var bay = stowObj[provKey];
                        if (!bay["limits"].IsObject) bay["limits"] = JsonNode.NewObject();
                        var lim = bay["limits"].AsObject();
                        int berths = Math.Max(1, log.Int("berths", 1));
                        long reqCrossingKg = Math.Max(100L, (long)Math.Ceiling((ceresPhobos.DurationDays * berths * ProvisionsKgPerCrewDay) / 100.0) * 100L);
                        long curMassKg = Math.Max(0L, bay["limits"].Long("si.mass_kg", 0L));
                        if (curMassKg < reqCrossingKg)
                        {
                            lim["si.mass_kg"] = JsonNode.FromLong(reqCrossingKg);
                            long minVol = (long)Math.Round(reqCrossingKg * 2.5, MidpointRounding.AwayFromZero);
                            if (bay["limits"].Long("si.volume_l", 0L) < minVol)
                                lim["si.volume_l"] = JsonNode.FromLong(minVol);
                            long stowageTotal = 0L;
                            foreach (var kv in stowObj)
                                if (kv.Value.IsObject && kv.Value["limits"].IsObject)
                                    stowageTotal += Math.Max(0L, kv.Value["limits"].Long("si.mass_kg", 0L));
                            int occKg = Math.Max(1, log.Int("occupant_allowance_kg", 100));
                            long floorKg = stowageTotal + (long)berths * occKg;
                            if (log.Long("payload_ceiling_kg", 0L) < floorKg)
                                log["payload_ceiling_kg"] = JsonNode.FromLong(((floorKg + 999L) / 1000L) * 1000L);
                            missionResized = true;
                        }
                    }
                }
            }

            int totalActions = repairedDryMass + synthesizedDriveLaw + repairedRailFields + boostedLandingThrusters + (missionResized ? 1 : 0);
            bool changed = totalActions > 0;
            var outDoc = changed ? workingDoc : doc;
            var after = AnalyzeFlightReadiness(outDoc, profile.Id);
            string summary = changed
                ? $"Healed ship flight logistics for {profile.Id} ({totalActions} action(s): {repairedDryMass} dry-mass, {synthesizedDriveLaw} drive-law, {repairedRailFields} rail field(s), {boostedLandingThrusters} Ceres thruster boost, {(missionResized ? 1 : 0)} mission resize; {before.ReadinessScore}% {before.Grade} -> {after.ReadinessScore}% {after.Grade})."
                : $"Ship flight logistics already clear for {profile.Id} ({after.ReadinessScore}% Grade {after.Grade}).";

            return new StudioShipFlightHealResult
            {
                Doc = outDoc,
                Changed = changed,
                TargetId = profile.Id,
                RepairedDryMass = repairedDryMass,
                SynthesizedDriveLaw = synthesizedDriveLaw,
                RepairedRailFields = repairedRailFields,
                BoostedLandingThrusters = boostedLandingThrusters,
                MissionResized = missionResized,
                TotalActions = totalActions,
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = after.ReadinessScore,
                GradeBefore = before.Grade,
                GradeAfter = after.Grade,
                Summary = summary,
            };
        }
    }
}
