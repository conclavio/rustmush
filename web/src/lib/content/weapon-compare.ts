// Pure DOM-free Weapon Balance Role Presets & Side-by-Side Hit-Probability Curve
// Comparison engine (1:1 twin of Unity TacSimWeaponCompareModel.cs).
import type { JsonValue } from "../proto";
import {
  computeEngineHitProbPct,
  computeWeaponBallistics,
  updateRulesPackEntryDef,
} from "./catalog-editor";

export interface WeaponRolePreset {
  id: string;
  label: string;
  delivery: "direct" | "beam";
  cycleMs: number;
  burstRounds: number;
  muzzleSpeedCms: number;
  heatPerShot: number;
  bands: Array<{ maxRangeM: number; dispersionMrad: number }>;
}

export const WEAPON_ROLE_PRESETS: ReadonlyArray<WeaponRolePreset> = [
  {
    id: "tank_cannon",
    label: "Main Tank Cannon",
    delivery: "direct",
    cycleMs: 10000,
    burstRounds: 1,
    muzzleSpeedCms: 140000,
    heatPerShot: 14,
    bands: [
      { maxRangeM: 400, dispersionMrad: 2 },
      { maxRangeM: 1400, dispersionMrad: 5 },
      { maxRangeM: 2200, dispersionMrad: 9 },
    ],
  },
  {
    id: "autocannon",
    label: "Rapid Autocannon",
    delivery: "direct",
    cycleMs: 5000,
    burstRounds: 4,
    muzzleSpeedCms: 110000,
    heatPerShot: 8,
    bands: [
      { maxRangeM: 500, dispersionMrad: 4 },
      { maxRangeM: 1200, dispersionMrad: 8 },
      { maxRangeM: 1800, dispersionMrad: 14 },
    ],
  },
  {
    id: "beam_laser",
    label: "Tactical Pulse Laser",
    delivery: "beam",
    cycleMs: 5000,
    burstRounds: 1,
    muzzleSpeedCms: 0,
    heatPerShot: 22,
    bands: [
      { maxRangeM: 600, dispersionMrad: 1 },
      { maxRangeM: 1500, dispersionMrad: 3 },
      { maxRangeM: 2500, dispersionMrad: 6 },
    ],
  },
  {
    id: "sniper_rail",
    label: "Long-Range Railgun",
    delivery: "direct",
    cycleMs: 15000,
    burstRounds: 1,
    muzzleSpeedCms: 240000,
    heatPerShot: 28,
    bands: [
      { maxRangeM: 1000, dispersionMrad: 1 },
      { maxRangeM: 2200, dispersionMrad: 2 },
      { maxRangeM: 3200, dispersionMrad: 4 },
    ],
  },
  {
    id: "coax_mg",
    label: "Coaxial MG",
    delivery: "direct",
    cycleMs: 5000,
    burstRounds: 6,
    muzzleSpeedCms: 85000,
    heatPerShot: 3,
    bands: [
      { maxRangeM: 300, dispersionMrad: 6 },
      { maxRangeM: 800, dispersionMrad: 12 },
    ],
  },
];

export const SHIPPED_WEAPON_BENCHMARKS: ReadonlyArray<WeaponRolePreset> = [
  {
    id: "tacsim.weapon.cannon_105",
    label: "105 mm Cannon (Doc 49)",
    delivery: "direct",
    cycleMs: 10000,
    burstRounds: 1,
    muzzleSpeedCms: 140000,
    heatPerShot: 14,
    bands: [
      { maxRangeM: 1000, dispersionMrad: 2 },
      { maxRangeM: 2000, dispersionMrad: 6 },
    ],
  },
  {
    id: "tacsim.weapon.autocannon_30",
    label: "30 mm Autocannon (Doc 49)",
    delivery: "direct",
    cycleMs: 5000,
    burstRounds: 3,
    muzzleSpeedCms: 110000,
    heatPerShot: 6,
    bands: [
      { maxRangeM: 800, dispersionMrad: 5 },
      { maxRangeM: 1500, dispersionMrad: 10 },
    ],
  },
  {
    id: "tacsim.weapon.laser_mk1",
    label: "Pulse Laser Mk1 (Doc 49)",
    delivery: "beam",
    cycleMs: 5000,
    burstRounds: 1,
    muzzleSpeedCms: 0,
    heatPerShot: 20,
    bands: [
      { maxRangeM: 1200, dispersionMrad: 2 },
      { maxRangeM: 2400, dispersionMrad: 4 },
    ],
  },
  {
    id: "tacsim.weapon.mg_coax",
    label: "Coaxial MG (Doc 49)",
    delivery: "direct",
    cycleMs: 5000,
    burstRounds: 6,
    muzzleSpeedCms: 85000,
    heatPerShot: 2,
    bands: [
      { maxRangeM: 400, dispersionMrad: 8 },
      { maxRangeM: 800, dispersionMrad: 16 },
    ],
  },
  {
    id: "tacsim.weapon.missile_lr",
    label: "Long-Range Missile (Doc 49)",
    delivery: "direct",
    cycleMs: 30000,
    burstRounds: 1,
    muzzleSpeedCms: 60000,
    heatPerShot: 0,
    bands: [
      { maxRangeM: 600, dispersionMrad: 12 },
      { maxRangeM: 3000, dispersionMrad: 2 },
    ],
  },
];

export interface WeaponCurveSample {
  rangeM: number;
  leftHitPct: number;
  rightHitPct: number;
  leftInRange: boolean;
  rightInRange: boolean;
}

export interface WeaponComparisonReport {
  leftLabel: string;
  rightLabel: string;
  targetWidthM: number;
  maxChartRangeM: number;
  leftMaxRangeM: number;
  rightMaxRangeM: number;
  leftRpm: number;
  rightRpm: number;
  leftHeatPerMin: number;
  rightHeatPerMin: number;
  leftHit500: number;
  rightHit500: number;
  leftHit1000: number;
  rightHit1000: number;
  leftHit1500: number;
  rightHit1500: number;
  leftAvgHitPct: number;
  rightAvgHitPct: number;
  samples: WeaponCurveSample[];
}

function presetToDef(preset: WeaponRolePreset): Record<string, unknown> {
  return {
    label: preset.label,
    delivery: preset.delivery,
    cycle_ms: preset.cycleMs,
    burst_rounds: preset.burstRounds,
    muzzle_speed_cms: preset.muzzleSpeedCms,
    heat_per_shot: preset.heatPerShot,
    bands: preset.bands.map((b) => ({
      max_range_cm: Math.round(b.maxRangeM * 100),
      dispersion_mrad: b.dispersionMrad,
    })),
  };
}

/** Apply a Doc 49 legal role preset to a weapon entry in a rules pack (preserving id/label/ammunition). */
export function applyWeaponRolePreset(
  doc: JsonValue,
  entryId: string,
  presetId: string,
): JsonValue {
  const preset = WEAPON_ROLE_PRESETS.find((p) => p.id === presetId);
  if (!preset || !doc || typeof doc !== "object" || Array.isArray(doc)) return doc;
  const entries = (doc as Record<string, unknown>).entries as Record<string, Record<string, unknown>> | undefined;
  const existing = entries?.[entryId];
  if (!existing || existing.kind !== "weapon" || !existing.def || typeof existing.def !== "object") {
    return doc;
  }
  const prevDef = existing.def as Record<string, unknown>;
  const nextDef: Record<string, unknown> = {
    ...prevDef,
    delivery: preset.delivery,
    cycle_ms: preset.cycleMs,
    burst_rounds: preset.burstRounds,
    muzzle_speed_cms: preset.muzzleSpeedCms,
    heat_per_shot: preset.heatPerShot,
    bands: preset.bands.map((b) => ({
      max_range_cm: Math.round(b.maxRangeM * 100),
      dispersion_mrad: b.dispersionMrad,
    })),
  };
  return updateRulesPackEntryDef(doc, entryId, nextDef as JsonValue);
}

/** Evaluate dispersion hit probability at `rangeM` using a weapon def's band curve (0 if out of range). */
export function evaluateWeaponHitAtRange(
  def: JsonValue,
  rangeM: number,
  targetWidthM = 3.5,
): { inRange: boolean; hitPct: number } {
  const b = computeWeaponBallistics(def);
  if (b.bands.length === 0 || rangeM > b.maxRangeM) {
    return { inRange: false, hitPct: 0 };
  }
  // Select the first band whose maxRangeM >= rangeM (matching engine band lookup)
  let disp = b.bands[b.bands.length - 1]!.dispersionMrad;
  for (const band of b.bands) {
    if (rangeM <= band.maxRangeM) {
      disp = band.dispersionMrad;
      break;
    }
  }
  return {
    inRange: true,
    hitPct: computeEngineHitProbPct(rangeM, disp, targetWidthM),
  };
}

/** Compare an active weapon def against a sibling entry in the same pack or a shipped Doc 49 benchmark. */
export function compareWeaponDefs(
  leftDef: JsonValue,
  leftLabel: string,
  compareTargetId: string,
  packDoc: JsonValue | null = null,
  targetWidthM = 3.5,
): WeaponComparisonReport {
  let rightDef: JsonValue | null = null;
  let rightLabel = compareTargetId;

  if (packDoc && typeof packDoc === "object" && !Array.isArray(packDoc)) {
    const entries = (packDoc as Record<string, unknown>).entries as Record<string, Record<string, unknown>> | undefined;
    const sibling = entries?.[compareTargetId];
    if (sibling && sibling.kind === "weapon" && sibling.def) {
      rightDef = sibling.def as JsonValue;
      rightLabel = String((sibling.def as Record<string, unknown>).label ?? compareTargetId);
    }
  }
  if (!rightDef) {
    const bench =
      SHIPPED_WEAPON_BENCHMARKS.find((b) => b.id === compareTargetId) ??
      SHIPPED_WEAPON_BENCHMARKS[0]!;
    rightDef = presetToDef(bench) as JsonValue;
    rightLabel = bench.label;
  }

  const leftB = computeWeaponBallistics(leftDef);
  const rightB = computeWeaponBallistics(rightDef);
  const maxChartRangeM = Math.max(500, leftB.maxRangeM, rightB.maxRangeM);

  const sampleCount = 8;
  const samples: WeaponCurveSample[] = [];
  let leftSum = 0;
  let leftInCount = 0;
  let rightSum = 0;
  let rightInCount = 0;

  for (let i = 0; i < sampleCount; i++) {
    const rangeM = Math.round(100 + ((maxChartRangeM - 100) * i) / (sampleCount - 1));
    const l = evaluateWeaponHitAtRange(leftDef, rangeM, targetWidthM);
    const r = evaluateWeaponHitAtRange(rightDef, rangeM, targetWidthM);
    if (l.inRange) {
      leftSum += l.hitPct;
      leftInCount++;
    }
    if (r.inRange) {
      rightSum += r.hitPct;
      rightInCount++;
    }
    samples.push({
      rangeM,
      leftHitPct: l.hitPct,
      rightHitPct: r.hitPct,
      leftInRange: l.inRange,
      rightInRange: r.inRange,
    });
  }

  return {
    leftLabel: leftLabel || "Active Weapon",
    rightLabel,
    targetWidthM,
    maxChartRangeM,
    leftMaxRangeM: leftB.maxRangeM,
    rightMaxRangeM: rightB.maxRangeM,
    leftRpm: leftB.roundsPerMinute,
    rightRpm: rightB.roundsPerMinute,
    leftHeatPerMin: leftB.heatPerMinute,
    rightHeatPerMin: rightB.heatPerMinute,
    leftHit500: evaluateWeaponHitAtRange(leftDef, 500, targetWidthM).hitPct,
    rightHit500: evaluateWeaponHitAtRange(rightDef, 500, targetWidthM).hitPct,
    leftHit1000: evaluateWeaponHitAtRange(leftDef, 1000, targetWidthM).hitPct,
    rightHit1000: evaluateWeaponHitAtRange(rightDef, 1000, targetWidthM).hitPct,
    leftHit1500: evaluateWeaponHitAtRange(leftDef, 1500, targetWidthM).hitPct,
    rightHit1500: evaluateWeaponHitAtRange(rightDef, 1500, targetWidthM).hitPct,
    leftAvgHitPct: leftInCount > 0 ? Math.round(leftSum / leftInCount) : 0,
    rightAvgHitPct: rightInCount > 0 ? Math.round(rightSum / rightInCount) : 0,
    samples,
  };
}

export const WEAPON_THERMAL_CEILING_HEAT = 60;
export const WEAPON_THERMAL_DISSIPATION_PER_MIN = 120;
export const WEAPON_THERMAL_CANONICAL_RANGES_M: readonly number[] = [250, 500, 1000, 1500, 2000];

export type WeaponThermalStatus = "sustainable" | "throttled" | "lockout";
export type WeaponThermalGrade = "A" | "B" | "C" | "D" | "F";
export type WeaponThermalTuneMode = "preserve_cadence" | "preserve_heat_per_shot";

export interface WeaponRangeThroughputSample {
  rangeM: number;
  inRange: boolean;
  hitPct: number;
  effectiveHitsPerMin: number;
}

export interface WeaponBenchmarkPeerRow {
  id: string;
  label: string;
  delivery: "direct" | "beam";
  maxRangeM: number;
  sustainedRoundsPerMin: number;
  thermalDutyCyclePct: number;
  compositeEffectiveHitsPerMin: number;
  similarityDistance: number;
}

export interface WeaponThermalEnvelopeReport {
  delivery: "direct" | "beam";
  cycleMs: number;
  burstRounds: number;
  heatPerShot: number;
  heatPerPull: number;
  maxRangeM: number;
  theoreticalPullsPerMin: number;
  theoreticalRoundsPerMin: number;
  sustainedPullsPerMin: number;
  sustainedRoundsPerMin: number;
  thermalDutyCyclePct: number;
  overheatLockoutsPerMin: number;
  peakHeat: number;
  singlePullLockout: boolean;
  thermalStatus: WeaponThermalStatus;
  optimalRangeM: number;
  compositeEffectiveHitsPerMin: number;
  rangeSamples: WeaponRangeThroughputSample[];
  peers: WeaponBenchmarkPeerRow[];
  closestBenchmarkId: string;
  closestBenchmarkLabel: string;
  throughputRatioVsPeerPct: number;
  balanceScore: number;
  balanceGrade: WeaponThermalGrade;
  needsThermalTuning: boolean;
}

export interface WeaponThermalTuneResult {
  doc: JsonValue;
  tuned: boolean;
  mode: WeaponThermalTuneMode;
  previousHeatPerShot: number;
  nextHeatPerShot: number;
  previousCycleMs: number;
  nextCycleMs: number;
  dutyCycleBeforePct: number;
  dutyCycleAfterPct: number;
}

function roundAwayFromZeroWeapon(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function round1Weapon(val: number): number {
  return roundAwayFromZeroWeapon(val * 10) / 10;
}

function round2Weapon(val: number): number {
  return roundAwayFromZeroWeapon(val * 100) / 100;
}

function compareOrdinalWeapon(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

interface CoreThermalSim {
  delivery: "direct" | "beam";
  cycleMs: number;
  burstRounds: number;
  heatPerShot: number;
  heatPerPull: number;
  maxRangeM: number;
  theoreticalPullsPerMin: number;
  theoreticalRoundsPerMin: number;
  sustainedPullsPerMin: number;
  sustainedRoundsPerMin: number;
  thermalDutyCyclePct: number;
  overheatLockoutsPerMin: number;
  peakHeat: number;
  singlePullLockout: boolean;
  thermalStatus: WeaponThermalStatus;
  optimalRangeM: number;
  compositeEffectiveHitsPerMin: number;
  rangeSamples: WeaponRangeThroughputSample[];
}

function simulateCoreThermalEnvelope(def: JsonValue, targetWidthM: number): CoreThermalSim {
  const obj =
    def && typeof def === "object" && !Array.isArray(def)
      ? (def as Record<string, unknown>)
      : {};
  const delivery: "direct" | "beam" =
    typeof obj.delivery === "string" && obj.delivery.trim() === "beam" ? "beam" : "direct";
  const rawCycle = Number(obj.cycle_ms ?? 10000);
  const cycleMs = Number.isFinite(rawCycle) && rawCycle > 0 ? roundAwayFromZeroWeapon(rawCycle) : 10000;
  const rawBurst = Number(obj.burst_rounds ?? 1);
  const burstRounds = Number.isFinite(rawBurst) && rawBurst > 0 ? roundAwayFromZeroWeapon(rawBurst) : 1;
  const rawHeat = Number(obj.heat_per_shot ?? 0);
  const heatPerShot = Number.isFinite(rawHeat) && rawHeat >= 0 ? roundAwayFromZeroWeapon(rawHeat) : 0;
  const heatPerPull = heatPerShot * burstRounds;

  const simCycleMs = Math.max(500, cycleMs);
  const windowMs = 60_000;
  const ceilingM = WEAPON_THERMAL_CEILING_HEAT * 1000;
  const heatPerPullM = heatPerPull * 1000;

  const theoreticalPullsPerMin = Math.floor((windowMs - 1) / simCycleMs) + 1;
  const theoreticalRoundsPerMin = theoreticalPullsPerMin * burstRounds;
  const singlePullLockout = heatPerPullM > ceilingM;

  let pulls = 0;
  let overheatLockouts = 0;
  let peakHeatM = 0;
  if (!singlePullLockout) {
    let tMs = 0;
    let heatM = 0;
    while (tMs < windowMs) {
      if (heatM + heatPerPullM <= ceilingM) {
        pulls += 1;
        heatM += heatPerPullM;
        if (heatM > peakHeatM) peakHeatM = heatM;
        tMs += simCycleMs;
        heatM = Math.max(0, heatM - simCycleMs * 2);
      } else {
        overheatLockouts += 1;
        const excessM = heatM + heatPerPullM - ceilingM;
        const waitMs = Math.floor((excessM + 1) / 2);
        tMs += waitMs;
        heatM = Math.max(0, heatM - waitMs * 2);
      }
    }
  }

  const sustainedPullsPerMin = pulls;
  const sustainedRoundsPerMin = pulls * burstRounds;
  const thermalDutyCyclePct =
    theoreticalPullsPerMin > 0 ? round1Weapon((pulls / theoreticalPullsPerMin) * 100) : 0;
  const peakHeat = round1Weapon(peakHeatM / 1000);
  const thermalStatus: WeaponThermalStatus = singlePullLockout
    ? "lockout"
    : thermalDutyCyclePct < 100
      ? "throttled"
      : "sustainable";

  const bal = computeWeaponBallistics(def);
  const maxRangeM = roundAwayFromZeroWeapon(bal.maxRangeM);

  const rangeSamples: WeaponRangeThroughputSample[] = [];
  let hitsSum = 0;
  let bestRange50 = 0;
  let bestEffRange = 0;
  let bestEffVal = 0;
  for (const rangeM of WEAPON_THERMAL_CANONICAL_RANGES_M) {
    const ev = evaluateWeaponHitAtRange(def, rangeM, targetWidthM);
    const effectiveHitsPerMin = round1Weapon(sustainedRoundsPerMin * (ev.hitPct / 100));
    hitsSum += effectiveHitsPerMin;
    if (ev.inRange && ev.hitPct >= 50) {
      bestRange50 = rangeM;
    }
    if (effectiveHitsPerMin > bestEffVal || (effectiveHitsPerMin === bestEffVal && effectiveHitsPerMin > 0 && rangeM > bestEffRange)) {
      bestEffVal = effectiveHitsPerMin;
      bestEffRange = rangeM;
    }
    rangeSamples.push({
      rangeM,
      inRange: ev.inRange,
      hitPct: ev.hitPct,
      effectiveHitsPerMin,
    });
  }
  const compositeEffectiveHitsPerMin = round1Weapon(hitsSum / WEAPON_THERMAL_CANONICAL_RANGES_M.length);
  const optimalRangeM = bestRange50 > 0 ? bestRange50 : bestEffRange;

  return {
    delivery,
    cycleMs,
    burstRounds,
    heatPerShot,
    heatPerPull,
    maxRangeM,
    theoreticalPullsPerMin,
    theoreticalRoundsPerMin,
    sustainedPullsPerMin,
    sustainedRoundsPerMin,
    thermalDutyCyclePct,
    overheatLockoutsPerMin: overheatLockouts,
    peakHeat,
    singlePullLockout,
    thermalStatus,
    optimalRangeM,
    compositeEffectiveHitsPerMin,
    rangeSamples,
  };
}

/**
 * Simulate 60-second discrete thermal duty cycle, multi-range effective hit throughput,
 * and 5-benchmark Doc 49 role peer comparison for a ground weapon definition.
 */
export function analyzeWeaponThermalEnvelope(
  def: JsonValue,
  targetWidthM = 3.5,
): WeaponThermalEnvelopeReport {
  const sim = simulateCoreThermalEnvelope(def, targetWidthM);
  const peers: WeaponBenchmarkPeerRow[] = [];

  for (const bench of SHIPPED_WEAPON_BENCHMARKS) {
    const bDef = presetToDef(bench) as JsonValue;
    const bSim = simulateCoreThermalEnvelope(bDef, targetWidthM);
    const deliveryPenalty = bSim.delivery === sim.delivery ? 0 : 1.0;
    const rangeDiff = Math.abs(sim.maxRangeM - bSim.maxRangeM) / 1000.0;
    const burstDiff = Math.abs(sim.burstRounds - bSim.burstRounds) / 4.0;
    const cycleDiff = Math.abs(sim.cycleMs - bSim.cycleMs) / 10000.0;
    const similarityDistance = round2Weapon(deliveryPenalty + rangeDiff + burstDiff + cycleDiff);
    peers.push({
      id: bench.id,
      label: bench.label,
      delivery: bSim.delivery,
      maxRangeM: bSim.maxRangeM,
      sustainedRoundsPerMin: bSim.sustainedRoundsPerMin,
      thermalDutyCyclePct: bSim.thermalDutyCyclePct,
      compositeEffectiveHitsPerMin: bSim.compositeEffectiveHitsPerMin,
      similarityDistance,
    });
  }
  peers.sort(
    (a, b) =>
      a.similarityDistance - b.similarityDistance || compareOrdinalWeapon(a.id, b.id),
  );

  const closest = peers[0]!;
  const throughputRatioVsPeerPct =
    closest.compositeEffectiveHitsPerMin > 0
      ? round1Weapon((sim.compositeEffectiveHitsPerMin / closest.compositeEffectiveHitsPerMin) * 100)
      : 100;

  let penalty = 0;
  if (sim.singlePullLockout) {
    penalty += 50;
  } else if (sim.thermalDutyCyclePct < 100) {
    penalty += Math.min(35, roundAwayFromZeroWeapon((100 - sim.thermalDutyCyclePct) * 0.5));
  }
  if (sim.cycleMs < 5000) penalty += 25;
  if (sim.maxRangeM <= 0) penalty += 30;
  if (throughputRatioVsPeerPct > 160 || throughputRatioVsPeerPct < 50) {
    penalty += Math.min(20, roundAwayFromZeroWeapon(Math.abs(throughputRatioVsPeerPct - 100) * 0.2));
  }
  const balanceScore = Math.max(0, Math.min(100, 100 - penalty));
  const balanceGrade: WeaponThermalGrade =
    balanceScore >= 90
      ? "A"
      : balanceScore >= 75
        ? "B"
        : balanceScore >= 60
          ? "C"
          : balanceScore >= 40
            ? "D"
            : "F";
  const needsThermalTuning =
    sim.singlePullLockout || sim.thermalDutyCyclePct < 100 || sim.cycleMs < 5000;

  return {
    ...sim,
    peers,
    closestBenchmarkId: closest.id,
    closestBenchmarkLabel: closest.label,
    throughputRatioVsPeerPct,
    balanceScore,
    balanceGrade,
    needsThermalTuning,
  };
}

/**
 * 1-click thermal & CC.2 cadence auto-tuner: clamps cycle_ms >= 5000ms and tunes
 * heat_per_shot (preserve_cadence) or cycle_ms (preserve_heat_per_shot) so the weapon
 * achieves a 100% thermal duty cycle with zero overheat lockouts on a standard chassis.
 */
export function autoTuneWeaponThermalEnvelope(
  doc: JsonValue,
  entryId: string,
  mode: WeaponThermalTuneMode = "preserve_cadence",
): WeaponThermalTuneResult {
  const noop: WeaponThermalTuneResult = {
    doc,
    tuned: false,
    mode,
    previousHeatPerShot: 0,
    nextHeatPerShot: 0,
    previousCycleMs: 0,
    nextCycleMs: 0,
    dutyCycleBeforePct: 100,
    dutyCycleAfterPct: 100,
  };
  if (!doc || typeof doc !== "object" || Array.isArray(doc) || !entryId) return noop;
  const entries = (doc as Record<string, unknown>).entries as Record<string, Record<string, unknown>> | undefined;
  const existing = entries?.[entryId];
  if (!existing || existing.kind !== "weapon" || !existing.def || typeof existing.def !== "object") {
    return noop;
  }

  const prevDef = existing.def as Record<string, unknown>;
  const before = analyzeWeaponThermalEnvelope(prevDef as JsonValue);
  const prevCycleMs = before.cycleMs;
  const prevHeat = before.heatPerShot;
  const burst = Math.max(1, before.burstRounds);

  let nextCycleMs = prevCycleMs < 5000 ? 5000 : prevCycleMs;
  let nextHeat = prevHeat;

  if (nextHeat * burst > WEAPON_THERMAL_CEILING_HEAT || nextHeat * burst * 500 > nextCycleMs) {
    if (mode === "preserve_cadence") {
      const maxPullHeat = Math.min(WEAPON_THERMAL_CEILING_HEAT, Math.floor(nextCycleMs / 500));
      const candidateHeat = Math.floor(maxPullHeat / burst);
      if (candidateHeat >= 1) {
        nextHeat = candidateHeat;
      } else {
        nextHeat = 1;
        nextCycleMs = Math.max(5000, burst * 500);
      }
    } else {
      if (nextHeat * burst > WEAPON_THERMAL_CEILING_HEAT) {
        nextHeat = Math.max(1, Math.floor(WEAPON_THERMAL_CEILING_HEAT / burst));
      }
      const minNeededMs = nextHeat * burst * 500;
      const quantizedMs = Math.ceil(minNeededMs / 500) * 500;
      nextCycleMs = Math.max(nextCycleMs, Math.max(5000, quantizedMs));
    }
  }

  const rawCycleEqual = Number(prevDef.cycle_ms) === nextCycleMs;
  const rawHeatEqual = Number(prevDef.heat_per_shot) === nextHeat;
  if (rawCycleEqual && rawHeatEqual) {
    return {
      doc,
      tuned: false,
      mode,
      previousHeatPerShot: prevHeat,
      nextHeatPerShot: nextHeat,
      previousCycleMs: prevCycleMs,
      nextCycleMs,
      dutyCycleBeforePct: before.thermalDutyCyclePct,
      dutyCycleAfterPct: before.thermalDutyCyclePct,
    };
  }

  const nextDef: Record<string, unknown> = {
    ...prevDef,
    cycle_ms: nextCycleMs,
    heat_per_shot: nextHeat,
  };
  const updatedDoc = updateRulesPackEntryDef(doc, entryId, nextDef as JsonValue);
  const after = analyzeWeaponThermalEnvelope(nextDef as JsonValue);
  return {
    doc: updatedDoc,
    tuned: true,
    mode,
    previousHeatPerShot: prevHeat,
    nextHeatPerShot: nextHeat,
    previousCycleMs: prevCycleMs,
    nextCycleMs,
    dutyCycleBeforePct: before.thermalDutyCyclePct,
    dutyCycleAfterPct: after.thermalDutyCyclePct,
  };
}
