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
