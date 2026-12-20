// Ship Gravity-Well Landing Clearance, Corridor Brachistochrone Range & Payload Rail Auditor
// (doc 18 §4.2, doc 19 cut A.2, `crates/tacsim/src/definitions/logistics.rs`).
import type { JsonValue } from "../proto";

export const MAX_OCCUPANT_ALLOWANCE_KG = 1_000;
export const AU_METERS = 149_597_870_700;
export const STANDARD_G_MPS2 = 9.80665;
export const PROVISIONS_KG_PER_CREW_DAY = 2;

export interface GravityWellBody {
  id: string;
  label: string;
  surfaceMg: number;
}

export const CORRIDOR_GRAVITY_BODIES: ReadonlyArray<GravityWellBody> = [
  { id: "phobos", label: "Phobos", surfaceMg: 1 },
  { id: "vesta", label: "Vesta", surfaceMg: 25 },
  { id: "ceres", label: "Ceres", surfaceMg: 29 },
  { id: "titan", label: "Titan", surfaceMg: 138 },
  { id: "luna", label: "Luna", surfaceMg: 165 },
  { id: "mars", label: "Mars", surfaceMg: 379 },
];

export interface CorridorLegSpec {
  id: string;
  label: string;
  distanceAu: number;
}

export const CORRIDOR_BENCHMARK_LEGS: ReadonlyArray<CorridorLegSpec> = [
  { id: "ceres_kirkwood", label: "Ceres -> Kirkwood", distanceAu: 0.08 },
  { id: "ceres_vesta", label: "Ceres -> Vesta", distanceAu: 0.40 },
  { id: "phobos_luna", label: "Phobos -> Luna", distanceAu: 0.52 },
  { id: "ceres_phobos", label: "Ceres -> Phobos", distanceAu: 1.30 },
];

export type ShipLogisticsFindingCode =
  | "PAYLOAD_BELOW_STOWAGE_FLOOR"
  | "INVALID_OCCUPANT_ALLOWANCE"
  | "INVALID_BERTH_COUNT"
  | "INVALID_DRIVE_PARAMS"
  | "CANNOT_LAND_ON_CERES"
  | "PROVISIONS_UNDER_CROSSING";

export interface ShipLogisticsFinding {
  severity: "error" | "warning";
  code: ShipLogisticsFindingCode;
  message: string;
}

export interface GravityLandingClearance {
  bodyId: string;
  label: string;
  surfaceMg: number;
  canLand: boolean;
  twr: number;
}

export interface CorridorCrossingEstimate {
  legId: string;
  label: string;
  distanceAu: number;
  durationDays: number;
  deltaVKms: number;
  burnTonnes: number;
  burnPctOfTank: number | null;
  withinTank: boolean;
}

export interface ShipLogisticsRailReport {
  hasLogistics: boolean;
  hasFlipDrive: boolean;
  dryMassT: number;
  berths: number;
  occupantAllowanceKg: number;
  stowageMassTotalKg: number;
  payloadFloorKg: number;
  payloadCeilingKg: number;
  payloadHeadroomKg: number;
  effectiveLandingMg: number;
  clearedBodyCount: number;
  provisionsCrewDays: number | null;
  landingMatrix: GravityLandingClearance[];
  crossings: CorridorCrossingEstimate[];
  errorCount: number;
  warningCount: number;
  railHealthScore: number;
  findings: ShipLogisticsFinding[];
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value && typeof value === "object" && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function findUnitDef(doc: JsonValue | null): Record<string, unknown> | null {
  const root = asRecord(doc);
  const entries = asRecord(root?.entries);
  if (!entries) return null;
  for (const raw of Object.values(entries)) {
    const entry = asRecord(raw);
    if (entry && String(entry.kind ?? "") === "unit") {
      return asRecord(entry.def);
    }
  }
  return null;
}

function bayAcceptsAny(bay: Record<string, unknown> | null, tags: ReadonlyArray<string>): boolean {
  if (!bay) return false;
  if (typeof bay.accepts === "string") return tags.includes(bay.accepts);
  if (Array.isArray(bay.accepts)) {
    return bay.accepts.some((a) => typeof a === "string" && tags.includes(a));
  }
  return false;
}

export function auditShipLogisticsRail(doc: JsonValue | null): ShipLogisticsRailReport {
  const empty: ShipLogisticsRailReport = {
    hasLogistics: false,
    hasFlipDrive: false,
    dryMassT: 0,
    berths: 0,
    occupantAllowanceKg: 100,
    stowageMassTotalKg: 0,
    payloadFloorKg: 0,
    payloadCeilingKg: 0,
    payloadHeadroomKg: 0,
    effectiveLandingMg: 0,
    clearedBodyCount: 0,
    provisionsCrewDays: null,
    landingMatrix: [],
    crossings: [],
    errorCount: 0,
    warningCount: 0,
    railHealthScore: 100,
    findings: [],
  };

  const def = findUnitDef(doc);
  const log = asRecord(def?.logistics);
  if (!log) return empty;

  const dryMassT = Math.max(0, Number(log.dry_mass_t ?? 0));
  const berths = Number(log.berths ?? 0);
  const occupantAllowanceKg = Number(log.occupant_allowance_kg ?? 100);
  const payloadCeilingKg = Number(log.payload_ceiling_kg ?? 0);
  const stowage = asRecord(log.stowage) ?? {};

  let stowageMassTotalKg = 0;
  let cargoKg = 0;
  let propKg = 0;
  let provisionsKg = 0;
  for (const [bayId, rawBay] of Object.entries(stowage)) {
    const bay = asRecord(rawBay);
    const limits = asRecord(bay?.limits);
    const massKg = Math.max(0, Number(limits?.["si.mass_kg"] ?? 0));
    stowageMassTotalKg += massKg;
    if (bayId === "propellant" || bayAcceptsAny(bay, ["stow.propellant"])) {
      propKg += massKg;
    } else if (bayId === "provisions" || bayAcceptsAny(bay, ["stow.provisions"])) {
      provisionsKg += massKg;
    } else if (
      bayId === "cargo" ||
      bayAcceptsAny(bay, ["stow.bulk", "stow.general", "stow.ore", "stow.cargo", "stow.container"])
    ) {
      cargoKg += massKg;
    }
  }

  const safeBerths = Math.max(0, Math.round(Number.isFinite(berths) ? berths : 0));
  const safeOcc = Math.max(0, Math.round(Number.isFinite(occupantAllowanceKg) ? occupantAllowanceKg : 0));
  const payloadFloorKg = stowageMassTotalKg + safeBerths * safeOcc;
  const payloadHeadroomKg = payloadCeilingKg - payloadFloorKg;

  const drive = asRecord(log.drive);
  const law = asRecord(drive?.law);
  const flip = asRecord(law?.flip);
  const hasFlipDrive = flip !== null;

  const accelMg = Number(flip?.accel_mg ?? 0);
  const exhaustKms = Number(flip?.exhaust_kms ?? 0);
  const rawLanding = flip && flip.landing_accel_mg !== undefined ? Number(flip.landing_accel_mg) : null;
  const effectiveLandingMg = hasFlipDrive ? (rawLanding !== null ? rawLanding : accelMg) : 0;

  const findings: ShipLogisticsFinding[] = [];

  if (!Number.isFinite(berths) || berths < 1) {
    findings.push({
      severity: "error",
      code: "INVALID_BERTH_COUNT",
      message: `logistics.berths (${berths}) must be >= 1.`,
    });
  }
  if (
    !Number.isFinite(occupantAllowanceKg) ||
    occupantAllowanceKg < 1 ||
    occupantAllowanceKg > MAX_OCCUPANT_ALLOWANCE_KG
  ) {
    findings.push({
      severity: "error",
      code: "INVALID_OCCUPANT_ALLOWANCE",
      message: `logistics.occupant_allowance_kg (${occupantAllowanceKg}) must be in 1..${MAX_OCCUPANT_ALLOWANCE_KG}.`,
    });
  }
  if (payloadCeilingKg < payloadFloorKg) {
    findings.push({
      severity: "error",
      code: "PAYLOAD_BELOW_STOWAGE_FLOOR",
      message: `logistics.payload_ceiling_kg (${payloadCeilingKg} kg) is below stowage + occupants floor (${payloadFloorKg} kg).`,
    });
  }

  const landingMatrix: GravityLandingClearance[] = [];
  const crossings: CorridorCrossingEstimate[] = [];

  if (hasFlipDrive) {
    if (
      !Number.isFinite(accelMg) ||
      accelMg <= 0 ||
      !Number.isFinite(exhaustKms) ||
      exhaustKms <= 0 ||
      (rawLanding !== null && (!Number.isFinite(rawLanding) || rawLanding <= 0))
    ) {
      findings.push({
        severity: "error",
        code: "INVALID_DRIVE_PARAMS",
        message: "Flip drive requires positive accel_mg, exhaust_kms, and landing_accel_mg.",
      });
    }

    for (const body of CORRIDOR_GRAVITY_BODIES) {
      const twr =
        body.surfaceMg > 0 ? Math.round((effectiveLandingMg / body.surfaceMg) * 100) / 100 : 0;
      landingMatrix.push({
        bodyId: body.id,
        label: body.label,
        surfaceMg: body.surfaceMg,
        canLand: effectiveLandingMg > body.surfaceMg,
        twr,
      });
    }

    if (effectiveLandingMg <= 29) {
      findings.push({
        severity: "warning",
        code: "CANNOT_LAND_ON_CERES",
        message: `Effective landing thrust (${effectiveLandingMg} mg) cannot clear Ceres surface gravity (29 mg).`,
      });
    }

    if (accelMg > 0 && exhaustKms > 0) {
      const aMps2 = (accelMg / 1000) * STANDARD_G_MPS2;
      const finalMassT = Math.max(1, dryMassT + cargoKg / 1000);
      const tankT = propKg / 1000;

      for (const leg of CORRIDOR_BENCHMARK_LEGS) {
        const distM = leg.distanceAu * AU_METERS;
        const durationS = 2 * Math.sqrt(distM / aMps2);
        const durationDays = Math.round((durationS / 86_400) * 10) / 10;
        const deltaVKms = Math.round(((aMps2 * durationS) / 1000) * 10) / 10;
        const burnTonnes =
          Math.round(finalMassT * (Math.exp(deltaVKms / exhaustKms) - 1) * 10) / 10;
        const burnPctOfTank = tankT > 0 ? Math.round((burnTonnes / tankT) * 100) : null;
        crossings.push({
          legId: leg.id,
          label: leg.label,
          distanceAu: leg.distanceAu,
          durationDays,
          deltaVKms,
          burnTonnes,
          burnPctOfTank,
          withinTank: tankT > 0 && burnTonnes <= tankT,
        });
      }
    }
  }

  const provisionsCrewDays =
    provisionsKg > 0 && safeBerths > 0
      ? Math.round((provisionsKg / (safeBerths * PROVISIONS_KG_PER_CREW_DAY)) * 10) / 10
      : null;

  const ceresPhobos = crossings.find((c) => c.legId === "ceres_phobos");
  if (
    provisionsCrewDays !== null &&
    ceresPhobos &&
    provisionsCrewDays < ceresPhobos.durationDays
  ) {
    findings.push({
      severity: "warning",
      code: "PROVISIONS_UNDER_CROSSING",
      message: `Full-crew provisions (${provisionsCrewDays}d) fall short of Ceres-Phobos crossing (${ceresPhobos.durationDays}d).`,
    });
  }

  const clearedBodyCount = landingMatrix.filter((b) => b.canLand).length;
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const railHealthScore = Math.max(0, 100 - errorCount * 20 - warningCount * 8);

  return {
    hasLogistics: true,
    hasFlipDrive,
    dryMassT,
    berths: safeBerths,
    occupantAllowanceKg: safeOcc,
    stowageMassTotalKg,
    payloadFloorKg,
    payloadCeilingKg,
    payloadHeadroomKg,
    effectiveLandingMg,
    clearedBodyCount,
    provisionsCrewDays,
    landingMatrix,
    crossings,
    errorCount,
    warningCount,
    railHealthScore,
    findings,
  };
}

export function repairShipLogisticsRail(
  doc: JsonValue,
): { doc: JsonValue; fixedCount: number } {
  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const def = findUnitDef(cloned as JsonValue);
  const log = asRecord(def?.logistics);
  if (!log) return { doc, fixedCount: 0 };

  let fixedCount = 0;

  const berths = Number(log.berths ?? 0);
  if (!Number.isFinite(berths) || berths < 1) {
    log.berths = 1;
    fixedCount++;
  }
  const occ = Number(log.occupant_allowance_kg ?? 100);
  if (!Number.isFinite(occ) || occ < 1 || occ > MAX_OCCUPANT_ALLOWANCE_KG) {
    log.occupant_allowance_kg = Math.min(
      MAX_OCCUPANT_ALLOWANCE_KG,
      Math.max(1, Number.isFinite(occ) && occ > 0 ? Math.round(occ) : 100),
    );
    fixedCount++;
  }

  const stowage = asRecord(log.stowage) ?? {};
  let stowageMassTotalKg = 0;
  for (const rawBay of Object.values(stowage)) {
    const limits = asRecord(asRecord(rawBay)?.limits);
    stowageMassTotalKg += Math.max(0, Number(limits?.["si.mass_kg"] ?? 0));
  }
  const resolvedBerths = Math.max(1, Math.round(Number(log.berths ?? 1)));
  const resolvedOcc = Math.max(1, Math.round(Number(log.occupant_allowance_kg ?? 100)));
  const floorKg = stowageMassTotalKg + resolvedBerths * resolvedOcc;
  const curCeiling = Number(log.payload_ceiling_kg ?? 0);
  if (!Number.isFinite(curCeiling) || curCeiling < floorKg) {
    log.payload_ceiling_kg = Math.ceil(floorKg / 1000) * 1000;
    fixedCount++;
  }

  const flip = asRecord(asRecord(asRecord(log.drive)?.law)?.flip);
  if (flip) {
    if (!Number.isFinite(Number(flip.accel_mg)) || Number(flip.accel_mg) <= 0) {
      flip.accel_mg = 1000;
      fixedCount++;
    }
    if (!Number.isFinite(Number(flip.exhaust_kms)) || Number(flip.exhaust_kms) <= 0) {
      flip.exhaust_kms = 26833;
      fixedCount++;
    }
    if (
      flip.landing_accel_mg !== undefined &&
      (!Number.isFinite(Number(flip.landing_accel_mg)) || Number(flip.landing_accel_mg) <= 0)
    ) {
      flip.landing_accel_mg = 50;
      fixedCount++;
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}

export type ShipMissionProfileId = "belt_local" | "inner_corridor" | "deep_roundtrip";
export type ShipEnduranceGrade = "A" | "B" | "C" | "D" | "F";

export interface ShipMissionProfileSpec {
  id: ShipMissionProfileId;
  label: string;
  distanceAu: number;
  roundTrip: boolean;
  provisionsMultiplier: number;
  reserveMarginPct: number;
}

export const SHIP_MISSION_PROFILES: ReadonlyArray<ShipMissionProfileSpec> = [
  {
    id: "belt_local",
    label: "Belt Local Hauler (0.40 AU)",
    distanceAu: 0.4,
    roundTrip: false,
    provisionsMultiplier: 2.0,
    reserveMarginPct: 15,
  },
  {
    id: "inner_corridor",
    label: "Inner Corridor (1.30 AU)",
    distanceAu: 1.3,
    roundTrip: false,
    provisionsMultiplier: 2.0,
    reserveMarginPct: 15,
  },
  {
    id: "deep_roundtrip",
    label: "Deep Round-Trip (1.30 AU x2)",
    distanceAu: 1.3,
    roundTrip: true,
    provisionsMultiplier: 2.4,
    reserveMarginPct: 15,
  },
];

export interface ShipLoadRangePoint {
  loadPct: number;
  cargoTonnes: number;
  wetMassTonnes: number;
  deltaVKms: number;
  maxOneWayAu: number;
  maxOneWayDays: number;
  maxRoundTripAu: number;
}

export interface ShipCorridorLegCapability {
  legId: string;
  label: string;
  distanceAu: number;
  durationDays: number;
  oneWayBurnT: number;
  roundTripDeadheadBurnT: number;
  roundTripLoadedBurnT: number;
  canClearOneWay: boolean;
  canClearRoundTripDeadhead: boolean;
  canClearRoundTripLoaded: boolean;
}

export interface ShipMissionEnvelopeReport {
  hasMissionProfile: boolean;
  targetId: ShipMissionProfileId;
  targetLabel: string;
  dryMassT: number;
  cargoCapT: number;
  propellantTankT: number;
  provisionsKg: number;
  wetToDryMassRatio: number;
  propellantMassFractionPct: number;
  unladenDeltaVKms: number;
  fullLoadDeltaVKms: number;
  unladenMaxRangeAu: number;
  fullLoadMaxRangeAu: number;
  fullLoadRoundTripAu: number;
  oneWayClearedCount: number;
  roundTripClearedCount: number;
  requiredPropellantT: number;
  propellantDeficitT: number;
  requiredProvisionsKg: number;
  provisionsDeficitKg: number;
  meetsTargetMission: boolean;
  enduranceScore: number;
  enduranceGrade: ShipEnduranceGrade;
  loadCurve: ShipLoadRangePoint[];
  legCapabilities: ShipCorridorLegCapability[];
}

export interface ShipMissionResizeResult {
  doc: JsonValue;
  resized: boolean;
  targetId: ShipMissionProfileId;
  previousPropellantT: number;
  nextPropellantT: number;
  previousProvisionsKg: number;
  nextProvisionsKg: number;
  previousPayloadCeilingKg: number;
  nextPayloadCeilingKg: number;
  scoreBefore: number;
  scoreAfter: number;
}

function roundAwayFromZeroShip(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function round1Ship(val: number): number {
  return roundAwayFromZeroShip(val * 10) / 10;
}

function round2Ship(val: number): number {
  return roundAwayFromZeroShip(val * 100) / 100;
}

function resolveMissionProfile(targetId: string): ShipMissionProfileSpec {
  return (
    SHIP_MISSION_PROFILES.find((p) => p.id === targetId) ??
    SHIP_MISSION_PROFILES[1]!
  );
}

/**
 * Compute Tsiolkovsky delta-V budget, 5-point payload-vs-range brachistochrone tradeoff curve,
 * multi-stage round-trip corridor clearance, and target mission propellant/provisions sizing.
 */
export function analyzeShipMissionEnvelope(
  doc: JsonValue | null,
  targetId: ShipMissionProfileId | string = "inner_corridor",
): ShipMissionEnvelopeReport {
  const profile = resolveMissionProfile(targetId);
  const empty: ShipMissionEnvelopeReport = {
    hasMissionProfile: false,
    targetId: profile.id,
    targetLabel: profile.label,
    dryMassT: 0,
    cargoCapT: 0,
    propellantTankT: 0,
    provisionsKg: 0,
    wetToDryMassRatio: 1,
    propellantMassFractionPct: 0,
    unladenDeltaVKms: 0,
    fullLoadDeltaVKms: 0,
    unladenMaxRangeAu: 0,
    fullLoadMaxRangeAu: 0,
    fullLoadRoundTripAu: 0,
    oneWayClearedCount: 0,
    roundTripClearedCount: 0,
    requiredPropellantT: 0,
    propellantDeficitT: 0,
    requiredProvisionsKg: 0,
    provisionsDeficitKg: 0,
    meetsTargetMission: false,
    enduranceScore: 0,
    enduranceGrade: "F",
    loadCurve: [],
    legCapabilities: [],
  };

  const def = findUnitDef(doc);
  const log = asRecord(def?.logistics);
  if (!log) return empty;
  const flip = asRecord(asRecord(asRecord(log.drive)?.law)?.flip);
  if (!flip) return empty;

  const accelMg = Number(flip.accel_mg ?? 0);
  const exhaustKms = Number(flip.exhaust_kms ?? 0);
  if (!Number.isFinite(accelMg) || accelMg <= 0 || !Number.isFinite(exhaustKms) || exhaustKms <= 0) {
    return empty;
  }

  const dryMassT = Math.max(1, Number(log.dry_mass_t ?? 0));
  const rawBerths = Number(log.berths ?? 1);
  const berths = Math.max(1, Number.isFinite(rawBerths) && rawBerths > 0 ? roundAwayFromZeroShip(rawBerths) : 1);
  const stowage = asRecord(log.stowage) ?? {};

  let cargoKg = 0;
  let propKg = 0;
  let provKg = 0;
  for (const [bayId, rawBay] of Object.entries(stowage)) {
    const bay = asRecord(rawBay);
    const limits = asRecord(bay?.limits);
    const massKg = Math.max(0, Number(limits?.["si.mass_kg"] ?? 0));
    if (bayId === "propellant" || bayAcceptsAny(bay, ["stow.propellant"])) {
      propKg += massKg;
    } else if (bayId === "provisions" || bayAcceptsAny(bay, ["stow.provisions"])) {
      provKg += massKg;
    } else if (
      bayId === "cargo" ||
      bayAcceptsAny(bay, ["stow.bulk", "stow.general", "stow.ore", "stow.cargo", "stow.container"])
    ) {
      cargoKg += massKg;
    }
  }

  const cargoCapT = round1Ship(cargoKg / 1000);
  const propellantTankT = round1Ship(propKg / 1000);
  const provisionsKg = roundAwayFromZeroShip(provKg);
  const aMps2 = (accelMg / 1000) * STANDARD_G_MPS2;

  const loadSteps = [0, 25, 50, 75, 100];
  const loadCurve: ShipLoadRangePoint[] = [];
  for (const loadPct of loadSteps) {
    const cargoT = round1Ship(cargoCapT * (loadPct / 100));
    const finalMassT = Math.max(1, dryMassT + cargoT);
    const wetMassT = round1Ship(finalMassT + propellantTankT);
    const dvKms = propellantTankT > 0 ? exhaustKms * Math.log((finalMassT + propellantTankT) / finalMassT) : 0;
    const dvMps = dvKms * 1000;
    const maxOneWayAu = dvMps > 0 ? round2Ship(((dvMps * dvMps) / (4 * aMps2)) / AU_METERS) : 0;
    const maxOneWayDays = dvMps > 0 ? round1Ship((dvMps / aMps2) / 86_400) : 0;
    const halfDvMps = dvMps * 0.5;
    const maxRoundTripAu =
      halfDvMps > 0 ? round2Ship(((halfDvMps * halfDvMps) / (4 * aMps2)) / AU_METERS) : 0;
    loadCurve.push({
      loadPct,
      cargoTonnes: cargoT,
      wetMassTonnes: wetMassT,
      deltaVKms: round1Ship(dvKms),
      maxOneWayAu,
      maxOneWayDays,
      maxRoundTripAu,
    });
  }

  const finalFullT = Math.max(1, dryMassT + cargoCapT);
  const fullWetMassT = finalFullT + propellantTankT;
  const wetToDryMassRatio = round2Ship(fullWetMassT / finalFullT);
  const propellantMassFractionPct = round1Ship((propellantTankT / fullWetMassT) * 100);

  const legCapabilities: ShipCorridorLegCapability[] = [];
  let oneWayClearedCount = 0;
  let roundTripClearedCount = 0;
  for (const leg of CORRIDOR_BENCHMARK_LEGS) {
    const distM = leg.distanceAu * AU_METERS;
    const durS = 2 * Math.sqrt(distM / aMps2);
    const durationDays = round1Ship(durS / 86_400);
    const dvKms = (aMps2 * durS) / 1000;
    const oneWayBurnT = round1Ship(finalFullT * (Math.exp(dvKms / exhaustKms) - 1));
    const retEmptyFuel = dryMassT * (Math.exp(dvKms / exhaustKms) - 1);
    const roundTripDeadheadBurnT = round1Ship(
      (finalFullT + retEmptyFuel) * Math.exp(dvKms / exhaustKms) - finalFullT,
    );
    const roundTripLoadedBurnT = round1Ship(
      finalFullT * (Math.exp((2 * dvKms) / exhaustKms) - 1),
    );
    const canClearOneWay = propellantTankT >= oneWayBurnT - 1e-6;
    const canClearRoundTripDeadhead = propellantTankT >= roundTripDeadheadBurnT - 1e-6;
    const canClearRoundTripLoaded = propellantTankT >= roundTripLoadedBurnT - 1e-6;
    if (canClearOneWay) oneWayClearedCount += 1;
    if (canClearRoundTripDeadhead) roundTripClearedCount += 1;
    legCapabilities.push({
      legId: leg.id,
      label: leg.label,
      distanceAu: leg.distanceAu,
      durationDays,
      oneWayBurnT,
      roundTripDeadheadBurnT,
      roundTripLoadedBurnT,
      canClearOneWay,
      canClearRoundTripDeadhead,
      canClearRoundTripLoaded,
    });
  }

  const targetDistM = profile.distanceAu * AU_METERS;
  const targetDurS = 2 * Math.sqrt(targetDistM / aMps2);
  const targetDurDays = targetDurS / 86_400;
  const targetDvKms = (aMps2 * targetDurS) / 1000;
  const targetBasePropT = profile.roundTrip
    ? finalFullT * (Math.exp((2 * targetDvKms) / exhaustKms) - 1)
    : finalFullT * (Math.exp(targetDvKms / exhaustKms) - 1);
  const requiredPropellantT = Math.max(
    1,
    Math.ceil(targetBasePropT * (1 + profile.reserveMarginPct / 100)),
  );
  const propellantDeficitT = round1Ship(Math.max(0, requiredPropellantT - propellantTankT));

  const requiredProvisionsKg = Math.max(
    100,
    Math.ceil(
      (targetDurDays * profile.provisionsMultiplier * berths * PROVISIONS_KG_PER_CREW_DAY) / 100,
    ) * 100,
  );
  const provisionsDeficitKg = Math.max(0, requiredProvisionsKg - provisionsKg);
  const meetsTargetMission = propellantDeficitT <= 0 && provisionsDeficitKg <= 0;

  let penalty = 0;
  if (propellantDeficitT > 0) {
    penalty += Math.min(
      45,
      Math.max(10, roundAwayFromZeroShip((propellantDeficitT / Math.max(1, requiredPropellantT)) * 55)),
    );
  }
  if (provisionsDeficitKg > 0) {
    penalty += Math.min(
      25,
      Math.max(8, roundAwayFromZeroShip((provisionsDeficitKg / Math.max(100, requiredProvisionsKg)) * 30)),
    );
  }
  if (oneWayClearedCount < CORRIDOR_BENCHMARK_LEGS.length) {
    penalty += (CORRIDOR_BENCHMARK_LEGS.length - oneWayClearedCount) * 8;
  }
  const enduranceScore = Math.max(0, Math.min(100, 100 - penalty));
  const enduranceGrade: ShipEnduranceGrade =
    enduranceScore >= 90
      ? "A"
      : enduranceScore >= 75
        ? "B"
        : enduranceScore >= 60
          ? "C"
          : enduranceScore >= 40
            ? "D"
            : "F";

  return {
    hasMissionProfile: true,
    targetId: profile.id,
    targetLabel: profile.label,
    dryMassT,
    cargoCapT,
    propellantTankT,
    provisionsKg,
    wetToDryMassRatio,
    propellantMassFractionPct,
    unladenDeltaVKms: loadCurve[0]!.deltaVKms,
    fullLoadDeltaVKms: loadCurve[4]!.deltaVKms,
    unladenMaxRangeAu: loadCurve[0]!.maxOneWayAu,
    fullLoadMaxRangeAu: loadCurve[4]!.maxOneWayAu,
    fullLoadRoundTripAu: loadCurve[4]!.maxRoundTripAu,
    oneWayClearedCount,
    roundTripClearedCount,
    requiredPropellantT,
    propellantDeficitT,
    requiredProvisionsKg,
    provisionsDeficitKg,
    meetsTargetMission,
    enduranceScore,
    enduranceGrade,
    loadCurve,
    legCapabilities,
  };
}

/**
 * 1-click ship mission auto-sizer: expands propellant tankage, crew provisions locker,
 * and payload_ceiling_kg to clear the target mission profile with reserve margin while
 * keeping the logistics rail 100% error-free.
 */
export function autoSizeShipForMission(
  doc: JsonValue,
  targetId: ShipMissionProfileId | string = "inner_corridor",
): ShipMissionResizeResult {
  const profile = resolveMissionProfile(targetId);
  const before = analyzeShipMissionEnvelope(doc, profile.id);
  const railBefore = auditShipLogisticsRail(doc);
  const noop: ShipMissionResizeResult = {
    doc,
    resized: false,
    targetId: profile.id,
    previousPropellantT: before.propellantTankT,
    nextPropellantT: before.propellantTankT,
    previousProvisionsKg: before.provisionsKg,
    nextProvisionsKg: before.provisionsKg,
    previousPayloadCeilingKg: railBefore.payloadCeilingKg,
    nextPayloadCeilingKg: railBefore.payloadCeilingKg,
    scoreBefore: before.enduranceScore,
    scoreAfter: before.enduranceScore,
  };
  if (!before.hasMissionProfile) return noop;
  if (before.meetsTargetMission && railBefore.payloadHeadroomKg >= 0) return noop;

  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const def = findUnitDef(cloned as JsonValue);
  const log = asRecord(def?.logistics);
  if (!log) return noop;
  const stowage = (asRecord(log.stowage) ?? {}) as Record<string, Record<string, unknown>>;
  log.stowage = stowage;

  let changed = false;

  if (before.propellantDeficitT > 0) {
    let propKey = Object.keys(stowage).find(
      (k) => k === "propellant" || bayAcceptsAny(asRecord(stowage[k]), ["stow.propellant"]),
    );
    if (!propKey) {
      propKey = "propellant";
      stowage[propKey] = {
        accepts: "stow.propellant",
        limits: { "si.mass_kg": 0, "si.volume_l": 0 },
      };
    }
    const bay = stowage[propKey]!;
    const limits = (asRecord(bay.limits) ?? {}) as Record<string, unknown>;
    bay.limits = limits;
    const curMassKg = Math.max(0, Number(limits["si.mass_kg"] ?? 0));
    const addKg = roundAwayFromZeroShip(before.propellantDeficitT * 1000);
    const nextMassKg = curMassKg + addKg;
    limits["si.mass_kg"] = nextMassKg;
    const curVolL = Math.max(0, Number(limits["si.volume_l"] ?? 0));
    if (curVolL < nextMassKg) {
      limits["si.volume_l"] = nextMassKg;
    }
    changed = true;
  }

  if (before.provisionsDeficitKg > 0) {
    let provKey = Object.keys(stowage).find(
      (k) => k === "provisions" || bayAcceptsAny(asRecord(stowage[k]), ["stow.provisions"]),
    );
    if (!provKey) {
      provKey = "provisions";
      stowage[provKey] = {
        accepts: "stow.provisions",
        limits: { "si.mass_kg": 0, "si.volume_l": 0 },
      };
    }
    const bay = stowage[provKey]!;
    const limits = (asRecord(bay.limits) ?? {}) as Record<string, unknown>;
    bay.limits = limits;
    const curMassKg = Math.max(0, Number(limits["si.mass_kg"] ?? 0));
    const nextMassKg = curMassKg + before.provisionsDeficitKg;
    limits["si.mass_kg"] = nextMassKg;
    const curVolL = Math.max(0, Number(limits["si.volume_l"] ?? 0));
    const minVolL = roundAwayFromZeroShip(nextMassKg * 2.5);
    if (curVolL < minVolL) {
      limits["si.volume_l"] = minVolL;
    }
    changed = true;
  }

  let stowageTotalKg = 0;
  for (const rawBay of Object.values(stowage)) {
    const limits = asRecord(asRecord(rawBay)?.limits);
    stowageTotalKg += Math.max(0, Number(limits?.["si.mass_kg"] ?? 0));
  }
  const berths = Math.max(1, roundAwayFromZeroShip(Number(log.berths ?? 1)));
  const occKg = Math.max(1, roundAwayFromZeroShip(Number(log.occupant_allowance_kg ?? 100)));
  const floorKg = stowageTotalKg + berths * occKg;
  const curCeiling = Number(log.payload_ceiling_kg ?? 0);
  if (!Number.isFinite(curCeiling) || curCeiling < floorKg) {
    log.payload_ceiling_kg = Math.ceil(floorKg / 1000) * 1000;
    changed = true;
  }

  if (!changed) return noop;
  const nextDoc = cloned as JsonValue;
  const after = analyzeShipMissionEnvelope(nextDoc, profile.id);
  const railAfter = auditShipLogisticsRail(nextDoc);
  return {
    doc: nextDoc,
    resized: true,
    targetId: profile.id,
    previousPropellantT: before.propellantTankT,
    nextPropellantT: after.propellantTankT,
    previousProvisionsKg: before.provisionsKg,
    nextProvisionsKg: after.provisionsKg,
    previousPayloadCeilingKg: railBefore.payloadCeilingKg,
    nextPayloadCeilingKg: railAfter.payloadCeilingKg,
    scoreBefore: before.enduranceScore,
    scoreAfter: after.enduranceScore,
  };
}
