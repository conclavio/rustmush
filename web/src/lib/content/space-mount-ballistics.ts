// Pure DOM-free Doc 49 CC.8 Space Mount Ballistics & Engagement Envelope
// Analyzer for `space/mounts.json` (Content Studio PR 52).
import type { JsonValue } from "../proto";

export type SpaceMountBallisticsFamily =
  | "tubes"
  | "laser"
  | "spinal"
  | "point_defence"
  | "unknown";

export type SpaceMountFindingCode =
  | "FAST_RELOAD_FLOOR"
  | "LOW_TORPEDO_DV"
  | "DEFENSE_EXCEEDS_MAX_RANGE"
  | "LASER_CYCLE_UNDER_FLOOR"
  | "EXTREME_HEAT_RATE"
  | "SPINAL_CYCLE_UNDER_FLOOR"
  | "LOW_MUZZLE_VELOCITY"
  | "ZERO_BURST_DAMAGE";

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
    const salvo = Math.max(1, asFiniteNum(t.salvo, 2));
    const reloadMs = Math.max(100, asFiniteNum(t.reload_ms, 8000));
    const accel = Math.max(1, asFiniteNum(t.accel_mps2, 250));
    const dv = Math.max(100, asFiniteNum(t.dv_mps, 12000));
    const dmg = Math.max(0, asFiniteNum(t.warhead_damage, 180));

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

    if (reloadMs < 4000) {
      rep.findings.push({
        code: "FAST_RELOAD_FLOOR",
        severity: "warn",
        message: `Tube reload (${reloadMs} ms) is faster than the 4,000 ms tactical salvo floor.`,
      });
    }
    if (dv < 4000) {
      rep.findings.push({
        code: "LOW_TORPEDO_DV",
        severity: "warn",
        message: `Torpedo delta-v (${dv} m/s) is below 4,000 m/s interception threshold.`,
      });
    }
  } else if (isObject(family.laser)) {
    rep.familyKind = "laser";
    const l = family.laser;
    const baseDmg = Math.max(0, asFiniteNum(l.base_damage, 30));
    const halfM = Math.max(1000, asFiniteNum(l.falloff_half_m, 25000));
    const maxM = Math.max(1000, asFiniteNum(l.max_range_m, 150000));
    const defM = Math.max(0, asFiniteNum(l.defence_range_m, 45000));
    const heat = Math.max(0, asFiniteNum(l.heat_per_shot_permille, 140));
    const modes = asRecord(l.modes);
    const offCycle = Math.max(100, asFiniteNum(asRecord(modes.offence).cycle_ms, 5000));
    const defCycle = Math.max(100, asFiniteNum(asRecord(modes.defence).cycle_ms, 4000));

    rep.maxRangeKm = Number((maxM / 1000).toFixed(1));
    rep.sustainedDpm = Math.round(baseDmg * (60_000 / offCycle));
    rep.heatPerMinPermille = Math.round(heat * (60_000 / Math.min(offCycle, defCycle)));

    const probeKm = [0, Math.round(halfM / 1000), Math.round(defM / 1000), Math.round(maxM / 1000)];
    const uniqueKm = [...new Set(probeKm)].sort((a, b) => a - b);
    for (const km of uniqueKm) {
      const attenDmg = Number(
        (baseDmg * Math.pow(0.5, (km * 1000) / halfM)).toFixed(1),
      );
      rep.envelope.push({
        rangeKm: km,
        label: `${km} km`,
        metricValue: `${attenDmg} dmg`,
        numericValue: attenDmg,
      });
    }

    if (defM > maxM) {
      rep.findings.push({
        code: "DEFENSE_EXCEEDS_MAX_RANGE",
        severity: "error",
        message: `Defense intercept range (${Math.round(defM / 1000)} km) exceeds max range (${Math.round(maxM / 1000)} km).`,
      });
    }
    if (offCycle < 5000 || defCycle < 1000) {
      rep.findings.push({
        code: "LASER_CYCLE_UNDER_FLOOR",
        severity: "error",
        message: `Laser cycle (${offCycle} ms offense / ${defCycle} ms defense) violates Doc 49 floor (5,000 ms offense / 1,000 ms defense).`,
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
    const muzzle = Math.max(100, asFiniteNum(s.muzzle_mps, 20000));
    const maxM = Math.max(1000, asFiniteNum(s.max_range_m, 250000));
    const dmg = Math.max(0, asFiniteNum(s.round_damage, 145));
    const heat = Math.max(0, asFiniteNum(s.heat_per_shot_permille, 220));
    const cycle = Math.max(100, asFiniteNum(s.cycle_ms, 6000));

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

    if (cycle < 4000) {
      rep.findings.push({
        code: "SPINAL_CYCLE_UNDER_FLOOR",
        severity: "warn",
        message: `Spinal cycle (${cycle} ms) is below the 4,000 ms capacitor recharge floor.`,
      });
    }
    if (muzzle < 5000) {
      rep.findings.push({
        code: "LOW_MUZZLE_VELOCITY",
        severity: "warn",
        message: `Spinal muzzle velocity (${muzzle} m/s) makes shots trivially dodgeable past 50 km.`,
      });
    }
  } else if (isObject(family.point_defence)) {
    rep.familyKind = "point_defence";
    const pd = family.point_defence;
    const envM = asFiniteNum(pd.envelope_m, 4000);
    const cycle = Math.max(100, asFiniteNum(pd.cycle_ms, 500));
    const burstDmg = asFiniteNum(pd.damage_per_burst, 50);

    rep.maxRangeKm = Number((Math.max(0, envM) / 1000).toFixed(1));
    rep.sustainedDpm = Math.round(Math.max(0, burstDmg) * (60_000 / cycle));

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
    }
    if ((t.reload_ms !== undefined && !isFiniteField(t.reload_ms)) || asFiniteNum(t.reload_ms, 8000) < 4000) {
      t.reload_ms = 4000;
      fixedCount++;
    }
    if ((t.dv_mps !== undefined && !isFiniteField(t.dv_mps)) || asFiniteNum(t.dv_mps, 12000) < 4000) {
      t.dv_mps = 4000;
      fixedCount++;
    }
    if ((t.warhead_damage !== undefined && !isFiniteField(t.warhead_damage)) || asFiniteNum(t.warhead_damage, 180) <= 0) {
      t.warhead_damage = 180;
      fixedCount++;
    }
    family.tubes = t;
  } else if (isObject(family.laser)) {
    const l = family.laser;
    const maxM = Math.max(1000, Math.round(asFiniteNum(l.max_range_m, 150000)));
    if (l.defence_range_m !== undefined && !isFiniteField(l.defence_range_m)) {
      l.defence_range_m = 0;
      fixedCount++;
    } else {
      const defM = asFiniteNum(l.defence_range_m, 0);
      if (defM < 0) {
        l.defence_range_m = 0;
        fixedCount++;
      } else if (defM > maxM) {
        l.defence_range_m = maxM;
        fixedCount++;
      }
    }
    const modes = asRecord(l.modes);
    if (isObject(modes.offence)) {
      const off = modes.offence;
      if ((off.cycle_ms !== undefined && !isFiniteField(off.cycle_ms)) || asFiniteNum(off.cycle_ms, 5000) < 5000) {
        off.cycle_ms = 5000;
        modes.offence = off;
        fixedCount++;
      }
    }
    if (isObject(modes.defence)) {
      const df = modes.defence;
      if ((df.cycle_ms !== undefined && !isFiniteField(df.cycle_ms)) || asFiniteNum(df.cycle_ms, 4000) < 1000) {
        df.cycle_ms = 1000;
        modes.defence = df;
        fixedCount++;
      }
    }
    if (Object.keys(modes).length > 0) l.modes = modes;
    family.laser = l;
  } else if (isObject(family.spinal)) {
    const s = family.spinal;
    if ((s.cycle_ms !== undefined && !isFiniteField(s.cycle_ms)) || asFiniteNum(s.cycle_ms, 6000) < 4000) {
      s.cycle_ms = 4000;
      fixedCount++;
    }
    if ((s.muzzle_mps !== undefined && !isFiniteField(s.muzzle_mps)) || asFiniteNum(s.muzzle_mps, 20000) < 5000) {
      s.muzzle_mps = 5000;
      fixedCount++;
    }
    if ((s.round_damage !== undefined && !isFiniteField(s.round_damage)) || asFiniteNum(s.round_damage, 145) <= 0) {
      s.round_damage = 145;
      fixedCount++;
    }
    family.spinal = s;
  } else if (isObject(family.point_defence)) {
    const pd = family.point_defence;
    if ((pd.envelope_m !== undefined && !isFiniteField(pd.envelope_m)) || asFiniteNum(pd.envelope_m, 0) <= 0) {
      pd.envelope_m = 4000;
      fixedCount++;
    }
    if ((pd.damage_per_burst !== undefined && !isFiniteField(pd.damage_per_burst)) || asFiniteNum(pd.damage_per_burst, 0) <= 0) {
      pd.damage_per_burst = 50;
      fixedCount++;
    }
    if (pd.cycle_ms !== undefined && (!isFiniteField(pd.cycle_ms) || asFiniteNum(pd.cycle_ms, 500) < 100)) {
      pd.cycle_ms = 500;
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
