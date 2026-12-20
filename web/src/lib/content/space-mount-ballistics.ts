// Pure DOM-free Doc 49 CC.8 Space Mount Ballistics & Engagement Envelope
// Analyzer for `space/mounts.json` (Content Studio PR 52).
import type { JsonValue } from "../proto";

export type SpaceMountBallisticsFamily =
  | "tubes"
  | "laser"
  | "spinal"
  | "point_defence"
  | "unknown";

export const SPACE_MOUNT_BOUNDS = {
  firedCycleFloorMs: 5_000,
  autoCycleFloorMs: 250,
  maxCycleMs: 3_600_000,
  maxDamage: 100_000,
  maxRangeM: 2_000_000,
  minLaserFalloffM: 1_000,
  maxSalvo: 8,
  maxTorpedoAccelMps2: 10_000,
  maxTorpedoDvMps: 100_000,
  minSpinalMuzzleMps: 1_000,
  maxSpinalMuzzleMps: 1_000_000,
  maxBurstRounds: 10_000,
  maxPdBurstDamage: 1_000,
  maxHeatPermille: 1_000,
} as const;

export type SpaceMountFindingCode =
  | "FAST_RELOAD_FLOOR"
  | "LOW_TORPEDO_DV"
  | "DEFENSE_EXCEEDS_MAX_RANGE"
  | "LASER_CYCLE_UNDER_FLOOR"
  | "EXTREME_HEAT_RATE"
  | "SPINAL_CYCLE_UNDER_FLOOR"
  | "LOW_MUZZLE_VELOCITY"
  | "ZERO_BURST_DAMAGE"
  | "OUT_OF_LOADER_BOUNDS";

export interface SpaceMountFinding {
  code: SpaceMountFindingCode;
  severity: "error" | "warn";
  message: string;
}

export interface RangeEnvelopePoint {
  rangeKm: number;
  label: string;
  metricValue: string;
  numericValue: number;
}

export interface SpaceMountBallisticsReport {
  label: string;
  familyKind: SpaceMountBallisticsFamily;
  sustainedDpm: number;
  heatPerMinPermille: number;
  maxRangeKm: number;
  // Tubes
  accelG: number;
  burnDurationS: number;
  salvoDamage: number;
  // Point defense
  burstsToKillTorpedo: number;
  killTimeS: number;
  maxInterceptSpeedMps: number;
  // Range curve
  envelope: RangeEnvelopePoint[];
  findings: SpaceMountFinding[];
  errorCount: number;
  warnCount: number;
}

function isObject(val: unknown): val is Record<string, unknown> {
  return Boolean(val) && typeof val === "object" && !Array.isArray(val);
}

function asRecord(val: unknown): Record<string, unknown> {
  return isObject(val) ? val : {};
}

function asFiniteNum(val: unknown, fallback: number): number {
  if (val === null || val === undefined || (typeof val === "string" && val.trim() === "")) {
    return fallback;
  }
  const n = Number(val);
  return Number.isFinite(n) ? n : fallback;
}

function isFiniteField(val: unknown): boolean {
  if (val === null || val === undefined || (typeof val === "string" && val.trim() === "")) {
    return false;
  }
  return Number.isFinite(Number(val));
}

function torpedoTimeToDistanceS(
  distM: number,
  accelMps2: number,
  dvMps: number,
): number {
  const a = Math.max(1, accelMps2);
  const dv = Math.max(100, dvMps);
  const burnS = dv / a;
  const burnDistM = 0.5 * a * burnS * burnS;
  if (distM <= burnDistM) {
    return Math.sqrt((2 * distM) / a);
  }
  return burnS + (distM - burnDistM) / dv;
}

/**
 * Analyze a `space_mount` entry definition (`def`) for Doc 49 CC.8 engagement
 * envelopes, falloff curves, torpedo flight times, spinal dodge windows, and
 * point-defense intercept physics.
 */
export function analyzeSpaceMountBallistics(
  def: JsonValue | null,
): SpaceMountBallisticsReport {
  const d = asRecord(def);
  const label = String(d.label ?? "Space mount");
  const family = asRecord(d.family);

  const rep: SpaceMountBallisticsReport = {
    label,
    familyKind: "unknown",
    sustainedDpm: 0,
    heatPerMinPermille: 0,
    maxRangeKm: 0,
    accelG: 0,
    burnDurationS: 0,
    salvoDamage: 0,
    burstsToKillTorpedo: 0,
    killTimeS: 0,
    maxInterceptSpeedMps: 0,
    envelope: [],
    findings: [],
    errorCount: 0,
    warnCount: 0,
  };

  if (isObject(family.tubes)) {
    rep.familyKind = "tubes";
    const t = family.tubes;
    const rawSalvo = asFiniteNum(t.salvo, 2);
    const rawReloadMs = asFiniteNum(t.reload_ms, 8000);
    const rawAccel = asFiniteNum(t.accel_mps2, 250);
    const rawDv = asFiniteNum(t.dv_mps, 12000);
    const rawDmg = asFiniteNum(t.warhead_damage, 180);
    const salvo = Math.max(1, rawSalvo);
    const reloadMs = Math.max(100, rawReloadMs);
    const accel = Math.max(1, rawAccel);
    const dv = Math.max(100, rawDv);
    const dmg = Math.max(0, rawDmg);

    rep.accelG = Number((accel / 9.81).toFixed(1));
    rep.burnDurationS = Number((dv / accel).toFixed(1));
    rep.salvoDamage = salvo * dmg;
    rep.sustainedDpm = Math.round(rep.salvoDamage * (60_000 / reloadMs));
    rep.maxRangeKm = 250;

    for (const km of [50, 100, 200]) {
      const tof = Number(
        torpedoTimeToDistanceS(km * 1000, accel, dv).toFixed(1),
      );
      rep.envelope.push({
        rangeKm: km,
        label: `${km} km`,
        metricValue: `${tof}s flight`,
        numericValue: tof,
      });
    }

    if (
      rawReloadMs < SPACE_MOUNT_BOUNDS.firedCycleFloorMs ||
      rawReloadMs > SPACE_MOUNT_BOUNDS.maxCycleMs
    ) {
      rep.findings.push({
        code: "FAST_RELOAD_FLOOR",
        severity: "error",
        message: `Tube reload (${rawReloadMs} ms) violates loader bounds (${SPACE_MOUNT_BOUNDS.firedCycleFloorMs}..${SPACE_MOUNT_BOUNDS.maxCycleMs} ms).`,
      });
    }
    if (rawSalvo < 1 || rawSalvo > SPACE_MOUNT_BOUNDS.maxSalvo) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Tube salvo (${rawSalvo}) must lie in 1..${SPACE_MOUNT_BOUNDS.maxSalvo}.`,
      });
    }
    if (rawAccel < 1 || rawAccel > SPACE_MOUNT_BOUNDS.maxTorpedoAccelMps2) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Torpedo accel (${rawAccel} m/s^2) must lie in 1..${SPACE_MOUNT_BOUNDS.maxTorpedoAccelMps2}.`,
      });
    }
    if (rawDv < 1 || rawDv > SPACE_MOUNT_BOUNDS.maxTorpedoDvMps) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Torpedo delta-v (${rawDv} m/s) must lie in 1..${SPACE_MOUNT_BOUNDS.maxTorpedoDvMps}.`,
      });
    } else if (rawDv < 4000) {
      rep.findings.push({
        code: "LOW_TORPEDO_DV",
        severity: "warn",
        message: `Torpedo delta-v (${rawDv} m/s) is below 4,000 m/s interception threshold.`,
      });
    }
    if (rawDmg < 1 || rawDmg > SPACE_MOUNT_BOUNDS.maxDamage) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Warhead damage (${rawDmg}) must lie in 1..${SPACE_MOUNT_BOUNDS.maxDamage}.`,
      });
    }
  } else if (isObject(family.laser)) {
    rep.familyKind = "laser";
    const l = family.laser;
    const rawBaseDmg = asFiniteNum(l.base_damage, 30);
    const rawHalfM = asFiniteNum(l.falloff_half_m, 25000);
    const rawMaxM = asFiniteNum(l.max_range_m, 150000);
    const rawDefM = asFiniteNum(l.defence_range_m, 45000);
    const rawHeat = asFiniteNum(l.heat_per_shot_permille, 140);
    const baseDmg = Math.max(0, rawBaseDmg);
    const halfM = Math.max(1000, rawHalfM);
    const maxM = Math.max(1000, rawMaxM);
    const defM = Math.max(0, rawDefM);
    const heat = Math.max(0, rawHeat);
    const modes = asRecord(l.modes);
    const offObj = isObject(modes.offence) ? modes.offence : null;
    const defObj = isObject(modes.defence) ? modes.defence : null;
    const hasOff = offObj !== null;
    const hasDef = defObj !== null;
    const rawOffCycle = offObj ? asFiniteNum(offObj.cycle_ms, 5000) : null;
    const rawDefCycle = defObj ? asFiniteNum(defObj.cycle_ms, 4000) : null;
    const offCycle = Math.max(100, rawOffCycle ?? 5000);
    const defCycle = Math.max(100, rawDefCycle ?? 4000);

    rep.maxRangeKm = Number((maxM / 1000).toFixed(1));
    rep.sustainedDpm = Math.round(baseDmg * (60_000 / offCycle));
    const fastestCycle =
      hasOff && hasDef ? Math.min(offCycle, defCycle) : hasDef ? defCycle : offCycle;
    rep.heatPerMinPermille = Math.round(heat * (60_000 / fastestCycle));

    // Exact `crates/tacsim/src/definitions/space_mount.rs:165` Lorentzian falloff in whole km:
    // `base_damage * R0^2 / (R0^2 + R^2)`.
    const r0Km = Math.max(1, Math.floor(halfM / 1000));
    const probeKm = [0, Math.round(halfM / 1000), Math.round(defM / 1000), Math.round(maxM / 1000)];
    const uniqueKm = [...new Set(probeKm)].sort((a, b) => a - b);
    for (const km of uniqueKm) {
      const r0Sq = r0Km * r0Km;
      const attenDmg = Math.floor((baseDmg * r0Sq) / (r0Sq + km * km));
      rep.envelope.push({
        rangeKm: km,
        label: `${km} km`,
        metricValue: `${attenDmg} dmg`,
        numericValue: attenDmg,
      });
    }

    if (rawBaseDmg < 1 || rawBaseDmg > SPACE_MOUNT_BOUNDS.maxDamage) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Laser base_damage (${rawBaseDmg}) must lie in 1..${SPACE_MOUNT_BOUNDS.maxDamage}.`,
      });
    }
    if (
      rawHalfM < SPACE_MOUNT_BOUNDS.minLaserFalloffM ||
      rawHalfM > SPACE_MOUNT_BOUNDS.maxRangeM
    ) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Laser falloff_half_m (${rawHalfM} m) must lie in ${SPACE_MOUNT_BOUNDS.minLaserFalloffM}..${SPACE_MOUNT_BOUNDS.maxRangeM}.`,
      });
    }
    if (
      rawMaxM < 1 ||
      rawMaxM > SPACE_MOUNT_BOUNDS.maxRangeM ||
      rawDefM < 1 ||
      rawDefM > SPACE_MOUNT_BOUNDS.maxRangeM
    ) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Laser range fields must lie in 1..${SPACE_MOUNT_BOUNDS.maxRangeM} m.`,
      });
    }
    if (rawHeat < 0 || rawHeat > SPACE_MOUNT_BOUNDS.maxHeatPermille) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Laser heat_per_shot_permille (${rawHeat}) must lie in 0..${SPACE_MOUNT_BOUNDS.maxHeatPermille}.`,
      });
    }
    if (defM > maxM) {
      rep.findings.push({
        code: "DEFENSE_EXCEEDS_MAX_RANGE",
        severity: "error",
        message: `Defense intercept range (${Math.round(defM / 1000)} km) exceeds max range (${Math.round(maxM / 1000)} km).`,
      });
    }
    if (!hasOff && !hasDef) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: "Laser must declare at least one mode (offence or defence).",
      });
    }
    if (
      (rawOffCycle !== null &&
        (rawOffCycle < SPACE_MOUNT_BOUNDS.firedCycleFloorMs ||
          rawOffCycle > SPACE_MOUNT_BOUNDS.maxCycleMs)) ||
      (rawDefCycle !== null &&
        (rawDefCycle < SPACE_MOUNT_BOUNDS.autoCycleFloorMs ||
          rawDefCycle > SPACE_MOUNT_BOUNDS.maxCycleMs))
    ) {
      rep.findings.push({
        code: "LASER_CYCLE_UNDER_FLOOR",
        severity: "error",
        message: `Laser cycle (${rawOffCycle ?? "n/a"} ms offense / ${rawDefCycle ?? "n/a"} ms defense) violates loader floor (5,000 ms offense / 250 ms defense).`,
      });
    }
    if (rep.heatPerMinPermille > 2400) {
      rep.findings.push({
        code: "EXTREME_HEAT_RATE",
        severity: "warn",
        message: `Peak laser thermal load (${rep.heatPerMinPermille} permille/min) rapidly saturates radiators.`,
      });
    }
  } else if (isObject(family.spinal)) {
    rep.familyKind = "spinal";
    const s = family.spinal;
    const rawMuzzle = asFiniteNum(s.muzzle_mps, 20000);
    const rawMaxM = asFiniteNum(s.max_range_m, 250000);
    const rawDmg = asFiniteNum(s.round_damage, 145);
    const rawHeat = asFiniteNum(s.heat_per_shot_permille, 220);
    const rawCycle = asFiniteNum(s.cycle_ms, 6000);
    const muzzle = Math.max(100, rawMuzzle);
    const maxM = Math.max(1000, rawMaxM);
    const dmg = Math.max(0, rawDmg);
    const heat = Math.max(0, rawHeat);
    const cycle = Math.max(100, rawCycle);

    rep.maxRangeKm = Number((maxM / 1000).toFixed(1));
    rep.sustainedDpm = Math.round(dmg * (60_000 / cycle));
    rep.heatPerMinPermille = Math.round(heat * (60_000 / cycle));

    const spinalProbes = [...new Set([50, 100, Math.round(maxM / 1000)])].sort((a, b) => a - b);
    for (const km of spinalProbes) {
      const tof = Number(((km * 1000) / muzzle).toFixed(1));
      const dodgeM = Math.round(0.5 * 20 * tof * tof); // 2g lateral evasion
      rep.envelope.push({
        rangeKm: km,
        label: `${km} km`,
        metricValue: `${tof}s flight (${dodgeM}m 2g dodge)`,
        numericValue: tof,
      });
    }

    if (
      rawCycle < SPACE_MOUNT_BOUNDS.firedCycleFloorMs ||
      rawCycle > SPACE_MOUNT_BOUNDS.maxCycleMs
    ) {
      rep.findings.push({
        code: "SPINAL_CYCLE_UNDER_FLOOR",
        severity: "error",
        message: `Spinal cycle (${rawCycle} ms) violates loader bounds (${SPACE_MOUNT_BOUNDS.firedCycleFloorMs}..${SPACE_MOUNT_BOUNDS.maxCycleMs} ms).`,
      });
    }
    if (
      rawMuzzle < SPACE_MOUNT_BOUNDS.minSpinalMuzzleMps ||
      rawMuzzle > SPACE_MOUNT_BOUNDS.maxSpinalMuzzleMps
    ) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Spinal muzzle velocity (${rawMuzzle} m/s) must lie in ${SPACE_MOUNT_BOUNDS.minSpinalMuzzleMps}..${SPACE_MOUNT_BOUNDS.maxSpinalMuzzleMps}.`,
      });
    } else if (rawMuzzle < 5000) {
      rep.findings.push({
        code: "LOW_MUZZLE_VELOCITY",
        severity: "warn",
        message: `Spinal muzzle velocity (${rawMuzzle} m/s) makes shots trivially dodgeable past 50 km.`,
      });
    }
    if (rawMaxM < 1 || rawMaxM > SPACE_MOUNT_BOUNDS.maxRangeM) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Spinal max_range_m (${rawMaxM} m) must lie in 1..${SPACE_MOUNT_BOUNDS.maxRangeM}.`,
      });
    }
    if (rawDmg < 1 || rawDmg > SPACE_MOUNT_BOUNDS.maxDamage) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Spinal round_damage (${rawDmg}) must lie in 1..${SPACE_MOUNT_BOUNDS.maxDamage}.`,
      });
    }
    if (rawHeat < 0 || rawHeat > SPACE_MOUNT_BOUNDS.maxHeatPermille) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Spinal heat_per_shot_permille (${rawHeat}) must lie in 0..${SPACE_MOUNT_BOUNDS.maxHeatPermille}.`,
      });
    }
  } else if (isObject(family.point_defence)) {
    rep.familyKind = "point_defence";
    const pd = family.point_defence;
    const envM = asFiniteNum(pd.envelope_m, 4000);
    const rawCycle = asFiniteNum(pd.cycle_ms, 500);
    const cycle = Math.max(100, rawCycle);
    const burstDmg = asFiniteNum(pd.damage_per_burst, 50);
    const rawBurstRounds = asFiniteNum(pd.burst_rounds, 50);

    rep.maxRangeKm = Number((Math.max(0, envM) / 1000).toFixed(1));
    rep.sustainedDpm = Math.round(Math.max(0, burstDmg) * (60_000 / cycle));

    if (
      rawCycle < SPACE_MOUNT_BOUNDS.autoCycleFloorMs ||
      rawCycle > SPACE_MOUNT_BOUNDS.maxCycleMs
    ) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Point-defense cycle_ms (${rawCycle} ms) must lie in ${SPACE_MOUNT_BOUNDS.autoCycleFloorMs}..${SPACE_MOUNT_BOUNDS.maxCycleMs}.`,
      });
    }
    if (rawBurstRounds < 1 || rawBurstRounds > SPACE_MOUNT_BOUNDS.maxBurstRounds) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Point-defense burst_rounds (${rawBurstRounds}) must lie in 1..${SPACE_MOUNT_BOUNDS.maxBurstRounds}.`,
      });
    }
    if (envM > SPACE_MOUNT_BOUNDS.maxRangeM) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Point-defense envelope_m (${envM} m) exceeds max ${SPACE_MOUNT_BOUNDS.maxRangeM} m.`,
      });
    }
    if (burstDmg > SPACE_MOUNT_BOUNDS.maxPdBurstDamage) {
      rep.findings.push({
        code: "OUT_OF_LOADER_BOUNDS",
        severity: "error",
        message: `Point-defense damage_per_burst (${burstDmg}) exceeds max ${SPACE_MOUNT_BOUNDS.maxPdBurstDamage}.`,
      });
    }
    if (burstDmg <= 0 || envM <= 0) {
      rep.findings.push({
        code: "ZERO_BURST_DAMAGE",
        severity: "error",
        message: "Point-defense envelope and damage_per_burst must both be positive.",
      });
    } else {
      rep.burstsToKillTorpedo = Math.ceil(100 / burstDmg);
      rep.killTimeS = Number(((rep.burstsToKillTorpedo * cycle) / 1000).toFixed(2));
      rep.maxInterceptSpeedMps = Math.round(envM / Math.max(0.1, rep.killTimeS));
      rep.envelope.push(
        {
          rangeKm: rep.maxRangeKm,
          label: "Intercept Window",
          metricValue: `${rep.burstsToKillTorpedo} bursts (${rep.killTimeS}s)`,
          numericValue: rep.killTimeS,
        },
        {
          rangeKm: rep.maxRangeKm,
          label: "Max Target Speed",
          metricValue: `${(rep.maxInterceptSpeedMps / 1000).toFixed(1)} km/s solo`,
          numericValue: rep.maxInterceptSpeedMps,
        },
      );
    }
  }

  rep.errorCount = rep.findings.filter((f) => f.severity === "error").length;
  rep.warnCount = rep.findings.filter((f) => f.severity === "warn").length;
  return rep;
}

/**
 * 1-click repair: enforce Doc 49 space mount bounds (`laser` 5s offense / 1s
 * defense cycle floor and `defence_range_m <= max_range_m`, `point_defence`
 * positive envelope/burst damage).
 */
export function normalizeSpaceMountBounds(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; fixedCount: number } {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  if (entry.kind !== "space_mount") return { doc, fixedCount: 0 };
  const def = asRecord(entry.def);
  const family = asRecord(def.family);
  let fixedCount = 0;

  if (isObject(family.tubes)) {
    const t = family.tubes;
    if ((t.salvo !== undefined && !isFiniteField(t.salvo)) || asFiniteNum(t.salvo, 2) < 1) {
      t.salvo = 1;
      fixedCount++;
    } else if (asFiniteNum(t.salvo, 2) > SPACE_MOUNT_BOUNDS.maxSalvo) {
      t.salvo = SPACE_MOUNT_BOUNDS.maxSalvo;
      fixedCount++;
    }
    if (
      (t.reload_ms !== undefined && !isFiniteField(t.reload_ms)) ||
      asFiniteNum(t.reload_ms, 8000) < SPACE_MOUNT_BOUNDS.firedCycleFloorMs
    ) {
      t.reload_ms = SPACE_MOUNT_BOUNDS.firedCycleFloorMs;
      fixedCount++;
    } else if (asFiniteNum(t.reload_ms, 8000) > SPACE_MOUNT_BOUNDS.maxCycleMs) {
      t.reload_ms = SPACE_MOUNT_BOUNDS.maxCycleMs;
      fixedCount++;
    }
    if (
      (t.accel_mps2 !== undefined && !isFiniteField(t.accel_mps2)) ||
      asFiniteNum(t.accel_mps2, 250) < 1
    ) {
      t.accel_mps2 = 1;
      fixedCount++;
    } else if (asFiniteNum(t.accel_mps2, 250) > SPACE_MOUNT_BOUNDS.maxTorpedoAccelMps2) {
      t.accel_mps2 = SPACE_MOUNT_BOUNDS.maxTorpedoAccelMps2;
      fixedCount++;
    }
    if ((t.dv_mps !== undefined && !isFiniteField(t.dv_mps)) || asFiniteNum(t.dv_mps, 12000) < 4000) {
      t.dv_mps = 4000;
      fixedCount++;
    } else if (asFiniteNum(t.dv_mps, 12000) > SPACE_MOUNT_BOUNDS.maxTorpedoDvMps) {
      t.dv_mps = SPACE_MOUNT_BOUNDS.maxTorpedoDvMps;
      fixedCount++;
    }
    if ((t.warhead_damage !== undefined && !isFiniteField(t.warhead_damage)) || asFiniteNum(t.warhead_damage, 180) <= 0) {
      t.warhead_damage = 180;
      fixedCount++;
    } else if (asFiniteNum(t.warhead_damage, 180) > SPACE_MOUNT_BOUNDS.maxDamage) {
      t.warhead_damage = SPACE_MOUNT_BOUNDS.maxDamage;
      fixedCount++;
    }
    family.tubes = t;
  } else if (isObject(family.laser)) {
    const l = family.laser;
    if ((l.base_damage !== undefined && !isFiniteField(l.base_damage)) || asFiniteNum(l.base_damage, 30) < 1) {
      l.base_damage = 1;
      fixedCount++;
    } else if (asFiniteNum(l.base_damage, 30) > SPACE_MOUNT_BOUNDS.maxDamage) {
      l.base_damage = SPACE_MOUNT_BOUNDS.maxDamage;
      fixedCount++;
    }
    if ((l.max_range_m !== undefined && !isFiniteField(l.max_range_m)) || asFiniteNum(l.max_range_m, 150000) < 1) {
      l.max_range_m = 1000;
      fixedCount++;
    } else if (asFiniteNum(l.max_range_m, 150000) > SPACE_MOUNT_BOUNDS.maxRangeM) {
      l.max_range_m = SPACE_MOUNT_BOUNDS.maxRangeM;
      fixedCount++;
    }
    const maxM = Math.min(
      SPACE_MOUNT_BOUNDS.maxRangeM,
      Math.max(1000, Math.round(asFiniteNum(l.max_range_m, 150000))),
    );
    if (
      (l.falloff_half_m !== undefined && !isFiniteField(l.falloff_half_m)) ||
      asFiniteNum(l.falloff_half_m, 25000) < SPACE_MOUNT_BOUNDS.minLaserFalloffM
    ) {
      l.falloff_half_m = SPACE_MOUNT_BOUNDS.minLaserFalloffM;
      fixedCount++;
    } else if (asFiniteNum(l.falloff_half_m, 25000) > SPACE_MOUNT_BOUNDS.maxRangeM) {
      l.falloff_half_m = SPACE_MOUNT_BOUNDS.maxRangeM;
      fixedCount++;
    }
    if (l.defence_range_m !== undefined && !isFiniteField(l.defence_range_m)) {
      l.defence_range_m = 1000;
      fixedCount++;
    } else {
      const defM = asFiniteNum(l.defence_range_m, 1000);
      if (defM < 1) {
        l.defence_range_m = 1;
        fixedCount++;
      } else if (defM > maxM) {
        l.defence_range_m = maxM;
        fixedCount++;
      }
    }
    if (
      (l.heat_per_shot_permille !== undefined && !isFiniteField(l.heat_per_shot_permille)) ||
      asFiniteNum(l.heat_per_shot_permille, 140) < 0
    ) {
      l.heat_per_shot_permille = 0;
      fixedCount++;
    } else if (asFiniteNum(l.heat_per_shot_permille, 140) > SPACE_MOUNT_BOUNDS.maxHeatPermille) {
      l.heat_per_shot_permille = SPACE_MOUNT_BOUNDS.maxHeatPermille;
      fixedCount++;
    }
    const modes = asRecord(l.modes);
    if (isObject(modes.offence)) {
      const off = modes.offence;
      if (
        (off.cycle_ms !== undefined && !isFiniteField(off.cycle_ms)) ||
        asFiniteNum(off.cycle_ms, 5000) < SPACE_MOUNT_BOUNDS.firedCycleFloorMs
      ) {
        off.cycle_ms = SPACE_MOUNT_BOUNDS.firedCycleFloorMs;
        modes.offence = off;
        fixedCount++;
      } else if (asFiniteNum(off.cycle_ms, 5000) > SPACE_MOUNT_BOUNDS.maxCycleMs) {
        off.cycle_ms = SPACE_MOUNT_BOUNDS.maxCycleMs;
        modes.offence = off;
        fixedCount++;
      }
    }
    if (isObject(modes.defence)) {
      const df = modes.defence;
      if (
        (df.cycle_ms !== undefined && !isFiniteField(df.cycle_ms)) ||
        asFiniteNum(df.cycle_ms, 4000) < SPACE_MOUNT_BOUNDS.autoCycleFloorMs
      ) {
        df.cycle_ms = SPACE_MOUNT_BOUNDS.autoCycleFloorMs;
        modes.defence = df;
        fixedCount++;
      } else if (asFiniteNum(df.cycle_ms, 4000) > SPACE_MOUNT_BOUNDS.maxCycleMs) {
        df.cycle_ms = SPACE_MOUNT_BOUNDS.maxCycleMs;
        modes.defence = df;
        fixedCount++;
      }
    }
    if (!isObject(modes.offence) && !isObject(modes.defence)) {
      modes.offence = { cycle_ms: SPACE_MOUNT_BOUNDS.firedCycleFloorMs };
      fixedCount++;
    }
    if (Object.keys(modes).length > 0) l.modes = modes;
    family.laser = l;
  } else if (isObject(family.spinal)) {
    const s = family.spinal;
    if (
      (s.cycle_ms !== undefined && !isFiniteField(s.cycle_ms)) ||
      asFiniteNum(s.cycle_ms, 6000) < SPACE_MOUNT_BOUNDS.firedCycleFloorMs
    ) {
      s.cycle_ms = SPACE_MOUNT_BOUNDS.firedCycleFloorMs;
      fixedCount++;
    } else if (asFiniteNum(s.cycle_ms, 6000) > SPACE_MOUNT_BOUNDS.maxCycleMs) {
      s.cycle_ms = SPACE_MOUNT_BOUNDS.maxCycleMs;
      fixedCount++;
    }
    if ((s.muzzle_mps !== undefined && !isFiniteField(s.muzzle_mps)) || asFiniteNum(s.muzzle_mps, 20000) < 5000) {
      s.muzzle_mps = 5000;
      fixedCount++;
    } else if (asFiniteNum(s.muzzle_mps, 20000) > SPACE_MOUNT_BOUNDS.maxSpinalMuzzleMps) {
      s.muzzle_mps = SPACE_MOUNT_BOUNDS.maxSpinalMuzzleMps;
      fixedCount++;
    }
    if ((s.max_range_m !== undefined && !isFiniteField(s.max_range_m)) || asFiniteNum(s.max_range_m, 250000) < 1) {
      s.max_range_m = 1000;
      fixedCount++;
    } else if (asFiniteNum(s.max_range_m, 250000) > SPACE_MOUNT_BOUNDS.maxRangeM) {
      s.max_range_m = SPACE_MOUNT_BOUNDS.maxRangeM;
      fixedCount++;
    }
    if ((s.round_damage !== undefined && !isFiniteField(s.round_damage)) || asFiniteNum(s.round_damage, 145) <= 0) {
      s.round_damage = 145;
      fixedCount++;
    } else if (asFiniteNum(s.round_damage, 145) > SPACE_MOUNT_BOUNDS.maxDamage) {
      s.round_damage = SPACE_MOUNT_BOUNDS.maxDamage;
      fixedCount++;
    }
    if (
      (s.heat_per_shot_permille !== undefined && !isFiniteField(s.heat_per_shot_permille)) ||
      asFiniteNum(s.heat_per_shot_permille, 220) < 0
    ) {
      s.heat_per_shot_permille = 0;
      fixedCount++;
    } else if (asFiniteNum(s.heat_per_shot_permille, 220) > SPACE_MOUNT_BOUNDS.maxHeatPermille) {
      s.heat_per_shot_permille = SPACE_MOUNT_BOUNDS.maxHeatPermille;
      fixedCount++;
    }
    family.spinal = s;
  } else if (isObject(family.point_defence)) {
    const pd = family.point_defence;
    if ((pd.envelope_m !== undefined && !isFiniteField(pd.envelope_m)) || asFiniteNum(pd.envelope_m, 0) <= 0) {
      pd.envelope_m = 4000;
      fixedCount++;
    } else if (asFiniteNum(pd.envelope_m, 4000) > SPACE_MOUNT_BOUNDS.maxRangeM) {
      pd.envelope_m = SPACE_MOUNT_BOUNDS.maxRangeM;
      fixedCount++;
    }
    if ((pd.damage_per_burst !== undefined && !isFiniteField(pd.damage_per_burst)) || asFiniteNum(pd.damage_per_burst, 0) <= 0) {
      pd.damage_per_burst = 50;
      fixedCount++;
    } else if (asFiniteNum(pd.damage_per_burst, 50) > SPACE_MOUNT_BOUNDS.maxPdBurstDamage) {
      pd.damage_per_burst = SPACE_MOUNT_BOUNDS.maxPdBurstDamage;
      fixedCount++;
    }
    if (
      pd.cycle_ms !== undefined &&
      (!isFiniteField(pd.cycle_ms) || asFiniteNum(pd.cycle_ms, 500) < SPACE_MOUNT_BOUNDS.autoCycleFloorMs)
    ) {
      pd.cycle_ms = SPACE_MOUNT_BOUNDS.autoCycleFloorMs;
      fixedCount++;
    } else if (pd.cycle_ms !== undefined && asFiniteNum(pd.cycle_ms, 500) > SPACE_MOUNT_BOUNDS.maxCycleMs) {
      pd.cycle_ms = SPACE_MOUNT_BOUNDS.maxCycleMs;
      fixedCount++;
    }
    if (pd.burst_rounds !== undefined && (!isFiniteField(pd.burst_rounds) || asFiniteNum(pd.burst_rounds, 50) < 1)) {
      pd.burst_rounds = 1;
      fixedCount++;
    } else if (pd.burst_rounds !== undefined && asFiniteNum(pd.burst_rounds, 50) > SPACE_MOUNT_BOUNDS.maxBurstRounds) {
      pd.burst_rounds = SPACE_MOUNT_BOUNDS.maxBurstRounds;
      fixedCount++;
    }
    family.point_defence = pd;
  }

  def.family = family;
  entry.def = def;
  entries[entryId] = entry;
  clone.entries = entries;
  return { doc: fixedCount > 0 ? (clone as unknown as JsonValue) : doc, fixedCount };
}

// =========================================================================
// Space Mount Archetype Presets (PR 154)
// =========================================================================

export type SpaceMountPresetId =
  | "twin_tubes"
  | "turret_laser"
  | "spinal_gun"
  | "rotary_pd";

export interface SpaceMountPresetMeta {
  id: SpaceMountPresetId;
  shortLabel: string;
  label: string;
  familyKind: SpaceMountBallisticsFamily;
}

export const SPACE_MOUNT_PRESETS: ReadonlyArray<SpaceMountPresetMeta> = [
  { id: "twin_tubes", shortLabel: "Twin Tubes", label: "Twin torpedo tubes", familyKind: "tubes" },
  { id: "turret_laser", shortLabel: "Turret Laser", label: "Dual-mode turret laser", familyKind: "laser" },
  { id: "spinal_gun", shortLabel: "Spinal Gun", label: "Spinal gun", familyKind: "spinal" },
  { id: "rotary_pd", shortLabel: "Rotary PD", label: "Point-defense rotary", familyKind: "point_defence" },
];

export function buildSpaceMountPresetDef(presetId: SpaceMountPresetId): Record<string, unknown> {
  if (presetId === "turret_laser") {
    return {
      label: "Dual-mode turret laser",
      family: {
        laser: {
          base_damage: 30,
          falloff_half_m: 25000,
          max_range_m: 150000,
          defence_range_m: 45000,
          heat_per_shot_permille: 140,
          modes: {
            offence: { cycle_ms: 5000 },
            defence: { cycle_ms: 4000 },
          },
        },
      },
    };
  }
  if (presetId === "spinal_gun") {
    return {
      label: "Spinal gun",
      family: {
        spinal: {
          muzzle_mps: 20000,
          max_range_m: 250000,
          round_damage: 145,
          heat_per_shot_permille: 220,
          cycle_ms: 6000,
        },
      },
    };
  }
  if (presetId === "rotary_pd") {
    return {
      label: "Point-defense rotary",
      family: {
        point_defence: {
          envelope_m: 4000,
          burst_rounds: 50,
          cycle_ms: 500,
          damage_per_burst: 50,
        },
      },
    };
  }
  return {
    label: "Twin torpedo tubes",
    family: {
      tubes: {
        salvo: 2,
        reload_ms: 8000,
        accel_mps2: 250,
        dv_mps: 12000,
        warhead_damage: 180,
      },
    },
  };
}

/** Immutably applies a canonical zero-warning Doc 49 CC.8 space_mount preset. */
export function applySpaceMountPreset(
  doc: JsonValue,
  entryId: string,
  presetId: SpaceMountPresetId,
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  if (entry.kind !== "space_mount") return doc;
  const oldDef = asRecord(entry.def);
  const nextDef = buildSpaceMountPresetDef(presetId);
  if (typeof oldDef.note === "string" && oldDef.note.length > 0) {
    nextDef.note = oldDef.note;
  }
  entry.def = nextDef;
  entries[entryId] = entry;
  clone.entries = entries;
  return clone as unknown as JsonValue;
}

// =========================================================================
// Space Mount Ordnance Pack Readiness Scorecard & 4-Stage Pack Healer (PR 202)
// =========================================================================

export const LASER_EXTREME_HEAT_RATE_LIMIT = 2400;

export const CANONICAL_SPACE_MOUNT_FAMILIES: ReadonlyArray<SpaceMountBallisticsFamily> = [
  "tubes",
  "laser",
  "spinal",
  "point_defence",
];

export type SpaceMountReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface SpaceMountPackReadinessReport {
  isSpaceMountPack: boolean;
  mountCount: number;
  tubesCount: number;
  laserCount: number;
  spinalCount: number;
  pointDefenceCount: number;
  unknownFamilyMountIds: string[];
  missingFamilies: SpaceMountBallisticsFamily[];
  familyCoveragePct: number;
  maxReachKm: number;
  peakSustainedDpm: number;
  overheatingLaserIds: string[];
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: SpaceMountReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface SpaceMountPackHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedUnknownFamilies: number;
  normalizedBoundFields: number;
  clampedThermalLasers: number;
  synthesizedFamilyMounts: number;
  synthesizedMountIds: string[];
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: SpaceMountReadinessGrade;
  gradeAfter: SpaceMountReadinessGrade;
  summary: string;
}

function ordinalCompare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function spaceMountGradeFromScore(score: number): SpaceMountReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function inferPresetForUnknownMount(entryId: string, label: string): SpaceMountPresetId {
  const hay = `${entryId} ${label}`.toLowerCase();
  if (hay.includes("laser") || hay.includes("beam") || hay.includes("turret")) {
    return "turret_laser";
  }
  if (hay.includes("tube") || hay.includes("torp") || hay.includes("missile")) {
    return "twin_tubes";
  }
  if (hay.includes("spinal") || hay.includes("rail") || hay.includes("coil")) {
    return "spinal_gun";
  }
  return "rotary_pd";
}

function canonicalEntryAndPresetForFamily(
  fam: SpaceMountBallisticsFamily,
): { baseId: string; presetId: SpaceMountPresetId } {
  if (fam === "tubes") {
    return { baseId: "tacsim.space_mount.twin_tubes", presetId: "twin_tubes" };
  }
  if (fam === "laser") {
    return { baseId: "tacsim.space_mount.turret_laser", presetId: "turret_laser" };
  }
  if (fam === "spinal") {
    return { baseId: "tacsim.space_mount.spinal_gun", presetId: "spinal_gun" };
  }
  return { baseId: "tacsim.space_mount.rotary_pd", presetId: "rotary_pd" };
}

/**
 * Evaluates catalog-wide Doc 49 readiness across all `kind: "space_mount"` entries:
 * 4-family coverage (tubes, laser, spinal, point_defence), loader bounds,
 * laser radiator thermal load (<= 2,400 permille/min), max reach, and peak DPM.
 */
export function analyzeSpaceMountPackReadiness(
  doc: JsonValue | null,
): SpaceMountPackReadinessReport {
  const obj = asRecord(doc);
  const entries = asRecord(obj.entries);
  const manifest = asRecord(obj.manifest);
  const manifestId = typeof manifest.id === "string" ? manifest.id : "";

  const mountIds = Object.keys(entries)
    .filter((k) => asRecord(entries[k]).kind === "space_mount")
    .sort(ordinalCompare);

  let tubesCount = 0;
  let laserCount = 0;
  let spinalCount = 0;
  let pointDefenceCount = 0;
  const unknownFamilyMountIds: string[] = [];
  const overheatingLaserIds: string[] = [];
  let maxReachKm = 0;
  let peakSustainedDpm = 0;
  let totalErrors = 0;
  let totalWarnings = 0;

  for (const id of mountIds) {
    const def = asRecord(entries[id]).def as JsonValue | null;
    const rep = analyzeSpaceMountBallistics(def);
    if (rep.familyKind === "tubes") tubesCount++;
    else if (rep.familyKind === "laser") laserCount++;
    else if (rep.familyKind === "spinal") spinalCount++;
    else if (rep.familyKind === "point_defence") pointDefenceCount++;
    else {
      unknownFamilyMountIds.push(id);
      totalErrors++;
    }

    if (rep.maxRangeKm > maxReachKm) maxReachKm = rep.maxRangeKm;
    if (rep.sustainedDpm > peakSustainedDpm) peakSustainedDpm = rep.sustainedDpm;
    totalErrors += rep.errorCount;
    totalWarnings += rep.warnCount;
    if (rep.findings.some((f) => f.code === "EXTREME_HEAT_RATE")) {
      overheatingLaserIds.push(id);
    }
  }

  const missingFamilies: SpaceMountBallisticsFamily[] = [];
  if (tubesCount === 0) missingFamilies.push("tubes");
  if (laserCount === 0) missingFamilies.push("laser");
  if (spinalCount === 0) missingFamilies.push("spinal");
  if (pointDefenceCount === 0) missingFamilies.push("point_defence");
  totalWarnings += missingFamilies.length;

  const mountCount = mountIds.length;
  const isSpaceMountPack = mountCount > 0 || manifestId.includes("space_mount");
  const coveredFamilies = 4 - missingFamilies.length;
  const familyCoveragePct =
    mountCount === 0 ? 0 : roundAwayFromZero((coveredFamilies / 4) * 100);
  const readinessScore =
    mountCount === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - totalErrors * 15 - totalWarnings * 6));
  const grade = spaceMountGradeFromScore(readinessScore);
  const readyForRelease =
    mountCount > 0 && totalErrors === 0 && totalWarnings === 0 && readinessScore >= 90;
  const autoFixableCount = isSpaceMountPack ? totalErrors + totalWarnings : 0;

  let nextPriorityAction: string;
  if (mountCount === 0) {
    nextPriorityAction =
      "Synthesize the 4 canonical Doc 49 space mount families (tubes, laser, spinal, point_defence).";
  } else if (unknownFamilyMountIds.length > 0) {
    nextPriorityAction = `Repair ${unknownFamilyMountIds.length} space mount(s) with unrecognized family blocks.`;
  } else if (totalErrors > 0) {
    nextPriorityAction = `Normalize ${totalErrors} Doc 49 space mount loader-bound violation(s).`;
  } else if (overheatingLaserIds.length > 0) {
    nextPriorityAction = `Clamp thermal load on ${overheatingLaserIds.length} overheating laser mount(s) to <= 2,400 permille/min.`;
  } else if (missingFamilies.length > 0) {
    nextPriorityAction = `Synthesize ${missingFamilies.length} missing ordnance family(s): ${missingFamilies.join(", ")}.`;
  } else if (totalWarnings > 0) {
    nextPriorityAction = `Resolve ${totalWarnings} remaining space mount warning(s) (torpedo delta-v or spinal velocity).`;
  } else {
    nextPriorityAction = `All ${mountCount} space mount(s) across 4 families pass Doc 49 ballistics, thermal, and loader checks.`;
  }

  return {
    isSpaceMountPack,
    mountCount,
    tubesCount,
    laserCount,
    spinalCount,
    pointDefenceCount,
    unknownFamilyMountIds,
    missingFamilies,
    familyCoveragePct,
    maxReachKm: Number(maxReachKm.toFixed(1)),
    peakSustainedDpm,
    overheatingLaserIds,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent 4-stage Space Mount ordnance pack compliance healer:
 * 1. Repairs mounts with unrecognized/missing `family` blocks via canonical presets.
 * 2. Normalizes Doc 49 loader bounds on every `space_mount` entry.
 * 3. Clamps laser `heat_per_shot_permille` to eliminate `EXTREME_HEAT_RATE` (> 2,400/min).
 * 4. Synthesizes missing canonical ordnance families (`tubes`, `laser`, `spinal`, `point_defence`).
 */
export function healSpaceMountPack(doc: JsonValue): SpaceMountPackHealResult {
  const before = analyzeSpaceMountPackReadiness(doc);
  if (!isObject(doc)) {
    return {
      doc,
      changed: false,
      repairedUnknownFamilies: 0,
      normalizedBoundFields: 0,
      clampedThermalLasers: 0,
      synthesizedFamilyMounts: 0,
      synthesizedMountIds: [],
      totalActions: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
      gradeBefore: before.grade,
      gradeAfter: before.grade,
      summary: "No space-mount document available to heal.",
    };
  }

  let workingDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entriesObj = asRecord(workingDoc.entries);
  workingDoc.entries = entriesObj;

  const existingMountIds = Object.keys(entriesObj)
    .filter((k) => asRecord(entriesObj[k]).kind === "space_mount")
    .sort(ordinalCompare);

  let repairedUnknownFamilies = 0;
  let normalizedBoundFields = 0;
  let clampedThermalLasers = 0;
  let synthesizedFamilyMounts = 0;
  const synthesizedMountIds: string[] = [];

  // Stage 1: Repair unrecognized/missing family blocks
  for (const id of existingMountIds) {
    const entry = asRecord(entriesObj[id]);
    const def = asRecord(entry.def);
    const rep = analyzeSpaceMountBallistics(def as JsonValue);
    if (rep.familyKind !== "unknown") continue;

    const label = typeof def.label === "string" ? def.label.trim() : "";
    const note = typeof def.note === "string" ? def.note : "";
    const presetId = inferPresetForUnknownMount(id, label);
    const rebuilt = buildSpaceMountPresetDef(presetId);
    if (label.length > 0) rebuilt.label = label;
    if (note.length > 0) rebuilt.note = note;
    entry.def = rebuilt;
    entriesObj[id] = entry;
    repairedUnknownFamilies++;
  }

  // Stage 2: Normalize Doc 49 loader bounds on every existing space_mount
  for (const id of existingMountIds) {
    const res = normalizeSpaceMountBounds(workingDoc as unknown as JsonValue, id);
    if (res.fixedCount > 0) {
      workingDoc = res.doc as unknown as Record<string, unknown>;
      normalizedBoundFields += res.fixedCount;
    }
  }

  // Stage 3: Clamp laser heat_per_shot_permille when EXTREME_HEAT_RATE (> 2,400/min)
  const entriesAfterBounds = asRecord(workingDoc.entries);
  for (const id of existingMountIds) {
    const entry = asRecord(entriesAfterBounds[id]);
    const def = asRecord(entry.def);
    const rep = analyzeSpaceMountBallistics(def as JsonValue);
    if (rep.familyKind !== "laser" || rep.heatPerMinPermille <= LASER_EXTREME_HEAT_RATE_LIMIT) {
      continue;
    }
    const family = asRecord(def.family);
    const l = asRecord(family.laser);
    const modes = asRecord(l.modes);
    const offObj = isObject(modes.offence) ? modes.offence : null;
    const defObj = isObject(modes.defence) ? modes.defence : null;
    const hasOff = offObj !== null;
    const hasDef = defObj !== null;
    const offCycle = Math.max(100, offObj ? asFiniteNum(offObj.cycle_ms, 5000) : 5000);
    const defCycle = Math.max(100, defObj ? asFiniteNum(defObj.cycle_ms, 4000) : 4000);
    const fastest = hasOff && hasDef ? Math.min(offCycle, defCycle) : hasDef ? defCycle : offCycle;
    const maxSafeHeat = Math.max(
      0,
      Math.min(
        SPACE_MOUNT_BOUNDS.maxHeatPermille,
        Math.floor((LASER_EXTREME_HEAT_RATE_LIMIT * fastest) / 60_000),
      ),
    );
    l.heat_per_shot_permille = maxSafeHeat;
    family.laser = l;
    def.family = family;
    entry.def = def;
    entriesAfterBounds[id] = entry;
    clampedThermalLasers++;
  }
  workingDoc.entries = entriesAfterBounds;

  // Stage 4: Synthesize missing canonical ordnance families
  const presentFamilies = new Set<SpaceMountBallisticsFamily>();
  for (const k of Object.keys(entriesAfterBounds)) {
    const entry = asRecord(entriesAfterBounds[k]);
    if (entry.kind !== "space_mount") continue;
    const fam = analyzeSpaceMountBallistics(entry.def as JsonValue | null).familyKind;
    if (fam !== "unknown") presentFamilies.add(fam);
  }
  if (before.isSpaceMountPack) {
    for (const fam of CANONICAL_SPACE_MOUNT_FAMILIES) {
      if (presentFamilies.has(fam)) continue;
      const { baseId, presetId } = canonicalEntryAndPresetForFamily(fam);
      let newId = baseId;
      let suffix = 2;
      while (Object.prototype.hasOwnProperty.call(entriesAfterBounds, newId)) {
        newId = `${baseId}_${suffix}`;
        suffix++;
      }
      entriesAfterBounds[newId] = {
        kind: "space_mount",
        def: buildSpaceMountPresetDef(presetId),
      };
      presentFamilies.add(fam);
      synthesizedMountIds.push(newId);
      synthesizedFamilyMounts++;
    }
  }
  synthesizedMountIds.sort(ordinalCompare);
  workingDoc.entries = entriesAfterBounds;

  const totalActions =
    repairedUnknownFamilies +
    normalizedBoundFields +
    clampedThermalLasers +
    synthesizedFamilyMounts;
  const changed = totalActions > 0;
  const outDoc = changed ? (workingDoc as unknown as JsonValue) : doc;
  const after = analyzeSpaceMountPackReadiness(outDoc);
  const summary = changed
    ? `Healed space mount ordnance pack (${totalActions} action(s): ${repairedUnknownFamilies} family repair(s), ${normalizedBoundFields} bound fix(es), ${clampedThermalLasers} laser thermal clamp(s), ${synthesizedFamilyMounts} synthesized family mount(s); ${before.readinessScore}% ${before.grade} -> ${after.readinessScore}% ${after.grade}).`
    : `Space mount ordnance pack already clean (${after.readinessScore}% Grade ${after.grade}).`;

  return {
    doc: outDoc,
    changed,
    repairedUnknownFamilies,
    normalizedBoundFields,
    clampedThermalLasers,
    synthesizedFamilyMounts,
    synthesizedMountIds,
    totalActions,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    gradeBefore: before.grade,
    gradeAfter: after.grade,
    summary,
  };
}
