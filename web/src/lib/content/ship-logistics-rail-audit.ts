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
