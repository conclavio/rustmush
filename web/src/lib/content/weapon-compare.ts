// Pure DOM-free Weapon Balance Role Presets & Side-by-Side Hit-Probability Curve
// Comparison engine (1:1 twin of Unity TacSimWeaponCompareModel.cs).
import type { JsonValue } from "../proto";
import {
  computeEngineHitProbPct,
  computeWeaponBallistics,
  updateRulesPackEntryDef,
} from "./catalog-editor";
import { SHIPPED_GUNS, gunHeatBudget, type GunCatalog } from "./shipped-guns";

export interface WeaponRolePreset {
  id: string;
  label: string;
  delivery: "direct" | "beam";
  cycleMs: number;
  burstRounds: number;
  muzzleSpeedCms: number;
  heatPerShot: number;
  /** Taken when the gun's own ammunition is of the other delivery. */
  ammunition: string;
  bands: Array<{ maxRangeM: number; dispersionMrad: number }>;
}

/** A direct-fire preset makes no heat: the loader refuses a unit that mounts a gun with heat and
 * has no `heat_max`, and most units have none. */
export const WEAPON_ROLE_PRESETS: ReadonlyArray<WeaponRolePreset> = [
  {
    id: "tank_cannon",
    label: "Main Tank Cannon",
    delivery: "direct",
    cycleMs: 10000,
    burstRounds: 1,
    muzzleSpeedCms: 140000,
    heatPerShot: 0,
    ammunition: "tacsim.ammunition.he_105",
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
    heatPerShot: 0,
    ammunition: "tacsim.ammunition.ap_30",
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
    ammunition: "tacsim.ammunition.laser_charge",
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
    heatPerShot: 0,
    ammunition: "tacsim.ammunition.he_105",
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
    heatPerShot: 0,
    ammunition: "tacsim.ammunition.ball_762",
    bands: [
      { maxRangeM: 300, dispersionMrad: 6 },
      { maxRangeM: 800, dispersionMrad: 12 },
    ],
  },
];

export interface WeaponBenchmark {
  id: string;
  label: string;
  def: JsonValue;
}

/** The shipped guns, read from their packs. */
export const SHIPPED_WEAPON_BENCHMARKS: ReadonlyArray<WeaponBenchmark> = [...SHIPPED_GUNS.guns].map(
  ([id, { def }]) => ({ id, label: String(def.label ?? id), def: def as JsonValue }),
);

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

/** Whether a gun's ammunition is a beam charge. Of ammunition that no known pack declares, the gun's
 * own delivery tells. */
function takesBeamCharge(def: Record<string, unknown>, guns: GunCatalog): boolean {
  const ammo = guns.ammunition.get(String(def.ammunition ?? "").trim());
  return ammo ? ammo.def.penetration_class === "beam" : def.delivery === "beam";
}

/** Apply a Doc 49 legal role preset to a weapon entry in a rules pack . The id, the label and
 * ammunition that suits the preset's delivery stay. */
export function applyWeaponRolePreset(
  doc: JsonValue,
  entryId: string,
  presetId: string,
  guns: GunCatalog = SHIPPED_GUNS,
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
    ammunition:
      prevDef.ammunition && takesBeamCharge(prevDef, guns) === (preset.delivery === "beam")
        ? prevDef.ammunition
        : preset.ammunition,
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
    rightDef = bench.def;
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

export const WEAPON_THERMAL_CANONICAL_RANGES_M: readonly number[] = [250, 500, 1000, 1500, 2000];

export type WeaponThermalStatus = "sustainable" | "throttled" | "lockout";
export type WeaponThermalGrade = "A" | "B" | "C" | "D" | "F";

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
  /** The ceiling and cooling of the unit the heat is judged against, and that unit's id. */
  heatCeiling: number;
  heatDissipationPerS: number;
  heatBudgetUnitId: string;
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

type CoreThermalSim = Omit<
  WeaponThermalEnvelopeReport,
  | "peers"
  | "closestBenchmarkId"
  | "closestBenchmarkLabel"
  | "throughputRatioVsPeerPct"
  | "balanceScore"
  | "balanceGrade"
>;

function simulateCoreThermalEnvelope(
  def: JsonValue,
  targetWidthM: number,
  gunId: string,
  guns: GunCatalog,
): CoreThermalSim {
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
  // One trigger pull adds `heat_per_shot` once, whatever the burst: `arena/heat.rs`.
  const heatPerPull = heatPerShot;
  const budget = gunHeatBudget(gunId, guns);
  // Heat in thousandths, so a rate per second is a rate per millisecond.
  const coolingPerMs = budget.dissipationPerS;

  const simCycleMs = Math.max(500, cycleMs);
  const windowMs = 60_000;
  const ceilingM = budget.heatMax * 1000;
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
        heatM = Math.max(0, heatM - simCycleMs * coolingPerMs);
      } else {
        overheatLockouts += 1;
        if (coolingPerMs <= 0) break;
        const excessM = heatM + heatPerPullM - ceilingM;
        const waitMs = Math.ceil(excessM / coolingPerMs);
        tMs += waitMs;
        heatM = Math.max(0, heatM - waitMs * coolingPerMs);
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
    heatCeiling: budget.heatMax,
    heatDissipationPerS: budget.dissipationPerS,
    heatBudgetUnitId: budget.unitId,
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
 * Simulate the thermal duty cycle of a cold gun's first 60 seconds, multi-range effective hit throughput,
 * and a comparison with the shipped guns. `gunId` finds the units that mount the gun, for their
 * heat ceiling and cooling. A gun that locks out now and then is not at fault: the shipped laser
 * is meant to.
 */
export function analyzeWeaponThermalEnvelope(
  def: JsonValue,
  targetWidthM = 3.5,
  gunId = "",
  guns: GunCatalog = SHIPPED_GUNS,
): WeaponThermalEnvelopeReport {
  const sim = simulateCoreThermalEnvelope(def, targetWidthM, gunId, guns);
  const peers: WeaponBenchmarkPeerRow[] = [];

  for (const bench of SHIPPED_WEAPON_BENCHMARKS) {
    const bSim = simulateCoreThermalEnvelope(bench.def, targetWidthM, bench.id, SHIPPED_GUNS);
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
  if (sim.singlePullLockout) penalty += 50;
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

  return {
    ...sim,
    peers,
    closestBenchmarkId: closest.id,
    closestBenchmarkLabel: closest.label,
    throughputRatioVsPeerPct,
    balanceScore,
    balanceGrade,
  };
}
