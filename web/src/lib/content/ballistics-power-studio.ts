// Direct-Fire Resolution Curve Plotter, Ammunition Breach Matrix, Compute Core
// Class Capabilities, and Power Plant Mass/Lifecycle Studio (Content Studio PR 25).
import type { JsonValue } from "../proto";
import {
  SHIPPED_GUNS,
  layGunCatalog,
  mayMissReferences,
  type GunCatalog,
} from "./shipped-guns";

export interface ResolutionCurveKnot {
  x: number;
  pPermille: number;
}

export interface ResolutionAnalysis {
  label: string;
  pMin: number;
  pMax: number;
  knots: ResolutionCurveKnot[];
  errorTerms: {
    shooterSpeed: number;
    targetLateralSpeed: number;
    gunnery: number;
    sensorCondition: number;
    beamAttenuation: number;
  };
  warnings: string[];
}

export interface ShotProbeResult {
  angularSizeMrad: number;
  xRatio: number;
  rawPermille: number;
  clampedPermille: number;
  hitChancePct: number;
}

export interface ArmorBreachBenchmark {
  plateLabel: string;
  armorPoints: number;
  roundsToBreach: number;
  loadPctUsed: number;
}

export interface AmmoKillShotRow {
  targetLabel: string;
  armorPoints: number;
  internalsPoints: number;
  roundsToBreach: number;
  roundsToKill: number;
  killLoadPct: number;
  killsPerLoad: number;
  cannotBreach: boolean;
}

export interface AmmunitionAnalysis {
  label: string;
  damage: number;
  penetrationClass: string;
  isBeam: boolean;
  effectiveArmorDamage: number;
  countPerLoad: number;
  totalLoadDamage: number;
  benchmarks: ArmorBreachBenchmark[];
  killMatrix: AmmoKillShotRow[];
  warnings: string[];
}

export interface ComputeCoreSpec {
  coreClass: "I" | "II" | "III";
  thinkIntervalS: number;
  opsPerThink: number;
  contactRows: number;
  oddsRows: number;
  conditionSlots: number;
  memoryKeys: number;
}

export interface ComputeCoreAnalysis {
  label: string;
  governed: boolean;
  spec: ComputeCoreSpec;
}

export interface PowerPlantHullFitRow {
  hullLabel: string;
  hullMassKg: number;
  massPct: number;
  fits: boolean;
}

export interface PowerPlantAnalysis {
  label: string;
  massKg: number;
  massTons: number;
  sizeTier: string;
  states: string[];
  hullFits: PowerPlantHullFitRow[];
  fittingHullCount: number;
  warnings: string[];
}

const CORE_SPECS: Record<"I" | "II" | "III", ComputeCoreSpec> = {
  I: {
    coreClass: "I",
    thinkIntervalS: 1.0,
    opsPerThink: 1500,
    contactRows: 12,
    oddsRows: 2,
    conditionSlots: 2,
    memoryKeys: 32,
  },
  II: {
    coreClass: "II",
    thinkIntervalS: 0.5,
    opsPerThink: 3000,
    contactRows: 16,
    oddsRows: 4,
    conditionSlots: 4,
    memoryKeys: 64,
  },
  III: {
    coreClass: "III",
    thinkIntervalS: 0.25,
    opsPerThink: 4500,
    contactRows: 24,
    oddsRows: 8,
    conditionSlots: 6,
    memoryKeys: 128,
  },
};

const ARMOR_BENCHMARKS: ReadonlyArray<{ label: string; armor: number }> = [
  { label: "Light Plate", armor: 100 },
  { label: "Tank Rear", armor: 150 },
  { label: "Tank Side", armor: 250 },
  { label: "Tank Front", armor: 400 },
  { label: "Heavy Glacis", armor: 600 },
];

/** Canonical TacSim unit hull benchmarks (drone_mk1, line_tank, heavy_mk1). */
export const KILL_SHOT_BENCHMARKS: ReadonlyArray<{
  label: string;
  armor: number;
  internals: number;
}> = [
  { label: "Drone Front", armor: 60, internals: 60 },
  { label: "Tank Rear", armor: 150, internals: 200 },
  { label: "Tank Side", armor: 250, internals: 200 },
  { label: "Tank Front", armor: 400, internals: 200 },
  { label: "Heavy Front", armor: 700, internals: 320 },
];

/** Canonical TacSim hull mass classes for power-plant 25% mass-budget fit checks. */
export const HULL_MASS_BENCHMARKS: ReadonlyArray<{
  label: string;
  hullMassKg: number;
}> = [
  { label: "Recon Drone", hullMassKg: 1500 },
  { label: "Scout Buggy", hullMassKg: 6000 },
  { label: "Biped Walker", hullMassKg: 18000 },
  { label: "Line Tank", hullMassKg: 28000 },
  { label: "Dray Hauler", hullMassKg: 160000 },
  { label: "Corvette Hull", hullMassKg: 420000 },
];

/** Doc 49 unit CC.3 kernel beam armor spend fraction (200 permille = 1/5th). */
export const BEAM_ARMOR_PERMILLE = 200;

/** The heaviest error weight the loader takes: `MAX_ERROR_WEIGHT` in
 * `crates/tacsim/src/definitions/resolution.rs`. */
export const MAX_ERROR_WEIGHT = 10_000;

/** `error_terms` keys with the figure each editor shows when a table does not name one. */
const ERROR_TERM_DEFAULTS: Readonly<Record<string, number>> = {
  shooter_speed: 1000,
  target_lateral_speed: 800,
  gunnery: 1000,
  sensor_condition: 500,
};

/** Lay `patch` over a table's own `error_terms`, so that a weight the patch does not name (such
 * as `beam_attenuation`) stays as the author wrote it. */
export function mergeErrorTerms(
  current: unknown,
  patch: Readonly<Record<string, number>>,
): Record<string, unknown> {
  return { ...ERROR_TERM_DEFAULTS, ...(isRecord(current) ? current : {}), ...patch };
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

/** Parse and audit a `resolution` rules-pack entry (`resolution.json`). */
export function analyzeResolution(def: Record<string, unknown>): ResolutionAnalysis {
  const label = String(def.label ?? "Direct-fire resolution");
  const rawPMin = Number(def.p_min ?? 10);
  const rawPMax = Number(def.p_max ?? 950);
  const pMin = Math.max(0, Math.min(1000, Number.isFinite(rawPMin) ? rawPMin : 10));
  const pMax = Math.max(0, Math.min(1000, Number.isFinite(rawPMax) ? rawPMax : 950));
  const rawCurve = Array.isArray(def.hit_curve) ? def.hit_curve : [];
  const knots: ResolutionCurveKnot[] = rawCurve
    .filter((pt): pt is [number, number] => Array.isArray(pt) && pt.length >= 2)
    .map(([x, p]) => ({ x: Number(x) || 0, pPermille: Number(p) || 0 }));

  const et = isRecord(def.error_terms) ? def.error_terms : {};
  const errorTerms = {
    shooterSpeed: Number(et.shooter_speed ?? 1000),
    targetLateralSpeed: Number(et.target_lateral_speed ?? 800),
    gunnery: Number(et.gunnery ?? 1000),
    sensorCondition: Number(et.sensor_condition ?? 500),
    beamAttenuation: Number(et.beam_attenuation ?? 1000),
  };

  const warnings: string[] = [];
  if (!Number.isFinite(rawPMin) || rawPMin < 0 || rawPMin > 1000) {
    warnings.push(`p_min (${rawPMin}) must be within 0..1000.`);
  }
  if (!Number.isFinite(rawPMax) || rawPMax < 0 || rawPMax > 1000) {
    warnings.push(`p_max (${rawPMax}) must be within 0..1000.`);
  }
  if (pMin > pMax) warnings.push(`p_min (${pMin}) must not be above p_max (${pMax}).`);
  if (knots.length < 2) warnings.push("hit_curve needs at least two (x, permille) knots.");
  for (let i = 0; i < knots.length; i++) {
    if (knots[i]!.x < 0 || knots[i]!.pPermille < 0 || knots[i]!.pPermille > 1000) {
      warnings.push(`hit_curve knot #${i} (${knots[i]!.x}, ${knots[i]!.pPermille}) is out of valid range (x >= 0, p in 0..1000).`);
      break;
    }
  }
  for (let i = 1; i < knots.length; i++) {
    if (knots[i]!.x <= knots[i - 1]!.x) {
      warnings.push(`hit_curve x-values must strictly increase (knot #${i}: ${knots[i]!.x} <= ${knots[i - 1]!.x}).`);
      break;
    }
    if (knots[i]!.pPermille < knots[i - 1]!.pPermille) {
      warnings.push(`hit_curve probability drops at knot #${i} (${knots[i]!.pPermille} < ${knots[i - 1]!.pPermille}).`);
      break;
    }
  }
  for (const [k, v] of Object.entries(errorTerms)) {
    if (!Number.isFinite(v) || v < 0 || v > MAX_ERROR_WEIGHT) {
      warnings.push(`error_terms.${k} (${v}) must be within 0..${MAX_ERROR_WEIGHT}.`);
    }
  }
  return { label, pMin, pMax, knots, errorTerms, warnings };
}

/** Evaluate piecewise-linear hit probability for a given target width (cm), range (m), and error cone (mrad). */
export function evaluateResolutionShot(
  analysis: ResolutionAnalysis,
  targetWidthCm: number,
  rangeM: number,
  errorConeMrad: number,
): ShotProbeResult {
  const safeRangeM = Math.max(1, rangeM);
  const safeErr = Math.max(0.05, errorConeMrad);
  // 1 cm at 1 m = 10 mrad -> width_cm / (range_m * 100) * 1000 = width_cm * 10 / range_m
  const angularSizeMrad = (Math.max(1, targetWidthCm) * 10) / safeRangeM;
  const xRatio = (angularSizeMrad * 1000) / safeErr;

  let rawPermille = analysis.pMin;
  const knots = analysis.knots;
  if (knots.length > 0) {
    if (xRatio <= knots[0]!.x) {
      rawPermille = knots[0]!.pPermille;
    } else if (xRatio >= knots[knots.length - 1]!.x) {
      rawPermille = knots[knots.length - 1]!.pPermille;
    } else {
      for (let i = 1; i < knots.length; i++) {
        const a = knots[i - 1]!;
        const b = knots[i]!;
        if (xRatio <= b.x) {
          const span = Math.max(1e-6, b.x - a.x);
          const t = (xRatio - a.x) / span;
          rawPermille = a.pPermille + (b.pPermille - a.pPermille) * t;
          break;
        }
      }
    }
  }

  const clampedPermille = Math.max(analysis.pMin, Math.min(analysis.pMax, rawPermille));
  return {
    angularSizeMrad: Math.round(angularSizeMrad * 100) / 100,
    xRatio: Math.round(xRatio),
    rawPermille: Math.round(rawPermille),
    clampedPermille: Math.round(clampedPermille),
    hitChancePct: Math.round(clampedPermille) / 10,
  };
}

/**
 * Simulate kernel-exact TacSim hit-by-hit armor breach and internals kill counts
 * (`crates/tacsim/src/arena/damage.rs::plan_hit`, Doc 49 unit CC.3 beam 1/5th armor rule).
 */
export function evaluateAmmoKillShotMatrix(
  damage: number,
  penetrationClass: string,
  countPerLoad: number,
): AmmoKillShotRow[] {
  const safeDamage = Math.max(0, Math.floor(damage));
  const safeLoad = Math.max(0, Math.floor(countPerLoad));
  const isBeam = penetrationClass === "beam";
  const maxShots = 1000;

  return KILL_SHOT_BENCHMARKS.map((target) => {
    let armor = target.armor;
    let internals = target.internals;
    let roundsToBreach = 0;
    let roundsToKill = 0;
    let cannotBreach = safeDamage <= 0;

    if (!cannotBreach && isBeam) {
      const against = Math.floor((safeDamage * BEAM_ARMOR_PERMILLE) / 1000);
      if (against <= 0 && armor > 0) {
        cannotBreach = true;
      }
    }

    if (!cannotBreach) {
      for (let shot = 1; shot <= maxShots; shot++) {
        let spent = 0;
        let overflow = 0;
        if (isBeam) {
          const against = Math.floor((safeDamage * BEAM_ARMOR_PERMILLE) / 1000);
          if (against < armor) {
            spent = against;
            overflow = 0;
          } else {
            const used = Math.floor(
              (armor * 1000 + BEAM_ARMOR_PERMILLE - 1) / BEAM_ARMOR_PERMILLE,
            );
            spent = armor;
            overflow = Math.max(0, safeDamage - used);
          }
        } else {
          spent = Math.min(safeDamage, armor);
          overflow = Math.max(0, safeDamage - spent);
        }

        armor = Math.max(0, armor - spent);
        internals = Math.max(0, internals - Math.min(overflow, internals));

        if (armor <= 0 && roundsToBreach === 0) {
          roundsToBreach = shot;
        }
        if (internals <= 0) {
          roundsToKill = shot;
          break;
        }
      }
      if (roundsToKill === 0) {
        cannotBreach = true;
      }
    }

    const killLoadPct =
      !cannotBreach && safeLoad > 0 && roundsToKill > 0
        ? Math.min(999, roundAwayFromZero((roundsToKill / safeLoad) * 100))
        : 0;
    const killsPerLoad =
      !cannotBreach && safeLoad > 0 && roundsToKill > 0
        ? Math.floor(safeLoad / roundsToKill)
        : 0;

    return {
      targetLabel: target.label,
      armorPoints: target.armor,
      internalsPoints: target.internals,
      roundsToBreach: cannotBreach ? 0 : roundsToBreach,
      roundsToKill: cannotBreach ? 0 : roundsToKill,
      killLoadPct,
      killsPerLoad,
      cannotBreach,
    };
  });
}

/** Analyze an `ammunition` rules-pack entry against standard armor facet plates & kill-shot targets. */
export function analyzeAmmunition(def: Record<string, unknown>): AmmunitionAnalysis {
  const label = String(def.label ?? "Ammunition");
  const damage = Math.max(0, Number(def.damage ?? 0));
  const penetrationClass = String(def.penetration_class ?? "he");
  const isBeam = penetrationClass === "beam";
  const effectiveArmorDamage = isBeam
    ? Math.floor((Math.floor(damage) * BEAM_ARMOR_PERMILLE) / 1000)
    : Math.floor(damage);
  const countPerLoad = Math.max(0, Number(def.count_per_load ?? 0));
  const totalLoadDamage = damage * countPerLoad;
  const warnings: string[] = [];
  if (damage <= 0) warnings.push("Ammunition damage is zero.");
  if (countPerLoad <= 0) warnings.push("count_per_load is zero.");
  if (isBeam && damage > 0 && effectiveArmorDamage <= 0) {
    warnings.push("Beam damage under 5 deals 0 armor damage under the 1/5th beam armor rule.");
  }

  const benchmarks: ArmorBreachBenchmark[] = ARMOR_BENCHMARKS.map((b) => {
    const rounds = effectiveArmorDamage > 0 ? Math.ceil(b.armor / effectiveArmorDamage) : 0;
    const loadPct =
      countPerLoad > 0 && rounds > 0 ? Math.min(100, roundAwayFromZero((rounds / countPerLoad) * 100)) : 0;
    return {
      plateLabel: b.label,
      armorPoints: b.armor,
      roundsToBreach: rounds,
      loadPctUsed: loadPct,
    };
  });

  const killMatrix = evaluateAmmoKillShotMatrix(damage, penetrationClass, countPerLoad);

  return {
    label,
    damage,
    penetrationClass,
    isBeam,
    effectiveArmorDamage,
    countPerLoad,
    totalLoadDamage,
    benchmarks,
    killMatrix,
    warnings,
  };
}

/** Analyze a `core` rules-pack entry (`cores/cores.json`) into its doc 17 §9 capability table. */
export function analyzeComputeCore(def: Record<string, unknown>): ComputeCoreAnalysis {
  const label = String(def.label ?? "Compute Core");
  const rawCls = String(def.class ?? "I");
  const cls: "I" | "II" | "III" = rawCls === "III" ? "III" : rawCls === "II" ? "II" : "I";
  const governed = def.governed !== false;
  return {
    label,
    governed,
    spec: CORE_SPECS[cls],
  };
}

/** Evaluate power plant mass fraction across standard TacSim hull mass tiers (<= 25% budget). */
export function evaluatePowerPlantHullFit(massKg: number): PowerPlantHullFitRow[] {
  const safeMass = Math.max(0, Number.isFinite(massKg) ? massKg : 0);
  return HULL_MASS_BENCHMARKS.map((h) => {
    const massPct = roundAwayFromZero((safeMass / h.hullMassKg) * 1000) / 10;
    return {
      hullLabel: h.label,
      hullMassKg: h.hullMassKg,
      massPct,
      fits: safeMass > 0 && massPct <= 25.0,
    };
  });
}

/** Analyze a `plant` rules-pack entry (`plants/plants.json`) mass tier, hull fit, & lifecycle states. */
export function analyzePowerPlant(def: Record<string, unknown>): PowerPlantAnalysis {
  const label = String(def.label ?? "Power Plant");
  const massKg = Math.max(0, Number(def.mass_kg ?? 0));
  const massTons = roundAwayFromZero((massKg / 1000) * 100) / 100;
  const states = Array.isArray(def.states)
    ? def.states.filter((s): s is string => typeof s === "string")
    : [];
  const warnings: string[] = [];
  if (massKg <= 0) warnings.push("Power plant mass_kg must be positive.");
  if (new Set(states).size !== states.length) {
    warnings.push("Power plant states list contains duplicate entries.");
  }
  for (const req of ["off", "starting", "online"]) {
    if (!states.includes(req)) warnings.push(`Missing standard lifecycle state "${req}".`);
  }
  const sizeTier =
    massKg <= 500
      ? "Light / Drone"
      : massKg <= 2200
        ? "Armored Vehicle"
        : massKg <= 4000
          ? "Biped / Walker"
          : massKg <= 15000
            ? "Station / Aux"
            : massKg <= 40000
              ? "Orbital Hauler"
              : "Capital Ship";
  const hullFits = evaluatePowerPlantHullFit(massKg);
  const fittingHullCount = hullFits.filter((h) => h.fits).length;
  return { label, massKg, massTons, sizeTier, states, hullFits, fittingHullCount, warnings };
}

export interface ReferenceEngagementRow {
  label: string;
  targetWidthCm: number;
  rangeM: number;
  errorConeMrad: number;
  angularSizeMrad: number;
  xRatio: number;
  hitChancePct: number;
}

/** The widths are the front silhouettes of the unit packs `line_tank`, `scout_mk1`, `biped_mk1` and
 * `drone_mk1`; `dispersionMrad` is the gun's own band. */
export const REFERENCE_ENGAGEMENTS: ReadonlyArray<{
  label: string;
  targetWidthCm: number;
  rangeM: number;
  dispersionMrad: number;
}> = [
  { label: "Line Tank Front @ 500m", targetWidthCm: 350, rangeM: 500, dispersionMrad: 3.0 },
  { label: "Line Tank Front @ 1.0km", targetWidthCm: 350, rangeM: 1000, dispersionMrad: 3.0 },
  { label: "Line Tank Front @ 2.0km", targetWidthCm: 350, rangeM: 2000, dispersionMrad: 6.0 },
  { label: "Scout Buggy @ 1.0km", targetWidthCm: 260, rangeM: 1000, dispersionMrad: 3.0 },
  { label: "Heavy Walker @ 1.5km", targetWidthCm: 520, rangeM: 1500, dispersionMrad: 4.0 },
  { label: "Recon Drone @ 500m", targetWidthCm: 150, rangeM: 500, dispersionMrad: 3.0 },
];

/** Evaluate hit probability across the 6 canonical Doc 16 direct-fire reference engagements, for a
 * sound shooter and target at rest: the game adds the table's gunnery term to every cone then
 * (`cone_urad`, crates/tacsim/src/arena/resolution.rs). */
export function evaluateReferenceEngagements(
  analysis: ResolutionAnalysis,
): ReferenceEngagementRow[] {
  return REFERENCE_ENGAGEMENTS.map((ref) => {
    const errorConeMrad = ref.dispersionMrad + analysis.errorTerms.gunnery / 1000;
    const res = evaluateResolutionShot(
      analysis,
      ref.targetWidthCm,
      ref.rangeM,
      errorConeMrad,
    );
    return {
      label: ref.label,
      targetWidthCm: ref.targetWidthCm,
      rangeM: ref.rangeM,
      errorConeMrad,
      angularSizeMrad: res.angularSizeMrad,
      xRatio: res.xRatio,
      hitChancePct: res.hitChancePct,
    };
  });
}

/** Put each number of a hit curve in range. `null` when the curve is still too short or out of order:
 * nothing says which of its points is wrong, so that mend is the author's. */
function mendHitCurve(raw: unknown): Array<[number, number]> | null {
  if (!Array.isArray(raw) || raw.length < 2) return null;
  const points: Array<[number, number]> = [];
  for (const pt of raw) {
    if (!Array.isArray(pt) || pt.length !== 2) return null;
    const x = Math.max(0, Math.round(Number(pt[0]) || 0));
    const p = Math.max(0, Math.min(1000, Math.round(Number(pt[1]) || 0)));
    const prev = points[points.length - 1];
    if (prev && (x <= prev[0] || p < prev[1])) return null;
    points.push([x, p]);
  }
  return points;
}

/** Bring a resolution table within `ResolutionDef::check`: p_min/p_max, the numbers of hit_curve and
 * error_terms. A curve that is too short or out of order stays as written. */
export function normalizeResolutionCurve(
  def: Record<string, unknown>,
): { patch: Record<string, unknown>; fixedCount: number } {
  let fixedCount = 0;

  let pMin = Math.round(Number(def.p_min ?? 10));
  let pMax = Math.round(Number(def.p_max ?? 950));
  const origPMin = pMin;
  const origPMax = pMax;
  const inRange = (v: number): boolean => v >= 0 && v <= 1000;
  if (!inRange(pMin)) pMin = inRange(pMax) ? Math.min(10, pMax) : 10;
  if (!inRange(pMax) || pMax < pMin) pMax = Math.min(1000, Math.max(pMin + 10, pMax || 950));
  if (pMin !== origPMin) fixedCount++;
  if (pMax !== origPMax) fixedCount++;

  const curve = mendHitCurve(def.hit_curve);
  if (curve && JSON.stringify(curve) !== JSON.stringify(def.hit_curve)) fixedCount++;

  const rawEt = isRecord(def.error_terms) ? def.error_terms : {};
  const fixedEt: Record<string, number> = {};
  for (const k of [...Object.keys(ERROR_TERM_DEFAULTS), "beam_attenuation"]) {
    const fallback = ERROR_TERM_DEFAULTS[k];
    if (rawEt[k] === undefined && fallback === undefined) continue;
    const rawVal = Number(rawEt[k] ?? fallback);
    const clamped = Number.isFinite(rawVal)
      ? Math.max(0, Math.min(MAX_ERROR_WEIGHT, Math.round(rawVal)))
      : (fallback ?? 1000);
    if (rawEt[k] === clamped) continue;
    fixedEt[k] = clamped;
    fixedCount++;
  }

  return {
    patch: {
      p_min: pMin,
      p_max: pMax,
      ...(curve ? { hit_curve: curve } : {}),
      error_terms: mergeErrorTerms(rawEt, fixedEt),
    },
    fixedCount,
  };
}

/** Bring a power plant within `PlantDef::check` in `crates/tacsim/src/definitions/plant.rs`: a mass
 * of 1 to 1,000,000 kg, and at least one state, none named twice. */
export function normalizePowerPlant(
  def: Record<string, unknown>,
): { patch: Record<string, unknown>; fixedCount: number } {
  let fixedCount = 0;
  const origMass = Number(def.mass_kg ?? 0);
  const massKg = Number.isFinite(origMass) && origMass >= 1 ? Math.min(1_000_000, Math.round(origMass)) : 300;
  if (massKg !== origMass) fixedCount++;

  const rawStates = Array.isArray(def.states)
    ? def.states.filter((s): s is string => typeof s === "string" && s.trim().length > 0).map((s) => s.trim())
    : [];
  const nextStates = Array.from(new Set(rawStates));
  if (nextStates.length !== rawStates.length) fixedCount++;
  if (nextStates.length === 0) {
    nextStates.push("off", "starting", "online");
    fixedCount++;
  }

  return {
    patch: {
      mass_kg: massKg,
      states: nextStates,
    },
    fixedCount,
  };
}

// =========================================================================
// Ammunition, Compute Core, & Power Plant Archetype Presets (PR 150)
// =========================================================================

export type AmmunitionPresetId =
  | "ball_762"
  | "ap_30"
  | "he_105"
  | "laser_charge"
  | "missile_round";

export interface AmmunitionPresetMeta {
  id: AmmunitionPresetId;
  shortLabel: string;
  label: string;
  damage: number;
  penetrationClass: string;
  countPerLoad: number;
}

export const AMMUNITION_PRESETS: ReadonlyArray<AmmunitionPresetMeta> = [
  { id: "ball_762", shortLabel: "7.62 Ball", label: "7.62 mm ball", damage: 3, penetrationClass: "ball", countPerLoad: 600 },
  { id: "ap_30", shortLabel: "30mm AP", label: "30 mm AP", damage: 20, penetrationClass: "ap", countPerLoad: 120 },
  { id: "he_105", shortLabel: "105mm HE", label: "105 mm HE", damage: 120, penetrationClass: "he", countPerLoad: 24 },
  { id: "laser_charge", shortLabel: "Laser Beam", label: "laser charge", damage: 120, penetrationClass: "beam", countPerLoad: 500 },
  { id: "missile_round", shortLabel: "ATGM", label: "anti-armor missile", damage: 350, penetrationClass: "shaped", countPerLoad: 4 },
];

export function buildAmmunitionPresetPatch(presetId: AmmunitionPresetId): Record<string, unknown> {
  const p = AMMUNITION_PRESETS.find((x) => x.id === presetId) ?? AMMUNITION_PRESETS[0]!;
  return {
    label: p.label,
    damage: p.damage,
    penetration_class: p.penetrationClass,
    count_per_load: p.countPerLoad,
  };
}

export type ComputeCorePresetId = "doctrine" | "line" | "command" | "command_ungoverned";

export interface ComputeCorePresetMeta {
  id: ComputeCorePresetId;
  shortLabel: string;
  label: string;
  coreClass: "I" | "II" | "III";
  governed: boolean;
}

export const COMPUTE_CORE_PRESETS: ReadonlyArray<ComputeCorePresetMeta> = [
  { id: "doctrine", shortLabel: "Class I", label: "doctrine core", coreClass: "I", governed: true },
  { id: "line", shortLabel: "Class II", label: "line core", coreClass: "II", governed: true },
  { id: "command", shortLabel: "Class III", label: "command core", coreClass: "III", governed: true },
  { id: "command_ungoverned", shortLabel: "Ungoverned III", label: "command core", coreClass: "III", governed: false },
];

export function buildComputeCorePresetPatch(presetId: ComputeCorePresetId): Record<string, unknown> {
  const p = COMPUTE_CORE_PRESETS.find((x) => x.id === presetId) ?? COMPUTE_CORE_PRESETS[0]!;
  return {
    label: p.label,
    class: p.coreClass,
    governed: p.governed,
  };
}

export type PowerPlantPresetId =
  | "light_mk1"
  | "vehicle_mk1"
  | "walker_mk1"
  | "station_mk1"
  | "hauler_mk1"
  | "capital_mk1";

export interface PowerPlantPresetMeta {
  id: PowerPlantPresetId;
  shortLabel: string;
  label: string;
  massKg: number;
}

export const POWER_PLANT_PRESETS: ReadonlyArray<PowerPlantPresetMeta> = [
  { id: "light_mk1", shortLabel: "Light 0.3t", label: "light power plant", massKg: 300 },
  { id: "vehicle_mk1", shortLabel: "Vehicle 1.8t", label: "vehicle power plant", massKg: 1800 },
  { id: "walker_mk1", shortLabel: "Walker 2.5t", label: "walker power plant", massKg: 2500 },
  { id: "station_mk1", shortLabel: "Station 8t", label: "station power plant", massKg: 8000 },
  { id: "hauler_mk1", shortLabel: "Hauler 30t", label: "hauler power plant", massKg: 30000 },
  { id: "capital_mk1", shortLabel: "Capital 60t", label: "capital power plant", massKg: 60000 },
];

export function buildPowerPlantPresetPatch(presetId: PowerPlantPresetId): Record<string, unknown> {
  const p = POWER_PLANT_PRESETS.find((x) => x.id === presetId) ?? POWER_PLANT_PRESETS[0]!;
  return {
    label: p.label,
    mass_kg: p.massKg,
    states: ["off", "starting", "online"],
  };
}

export type ResolutionCurvePresetId =
  | "stock_direct_fire"
  | "precision_optics"
  | "suppression_heavy";

export interface ResolutionCurvePresetMeta {
  id: ResolutionCurvePresetId;
  shortLabel: string;
  label: string;
  pMin: number;
  pMax: number;
  hitCurve: ReadonlyArray<readonly [number, number]>;
  errorTerms: {
    shooter_speed: number;
    target_lateral_speed: number;
    gunnery: number;
    sensor_condition: number;
  };
}

export const RESOLUTION_CURVE_PRESETS: ReadonlyArray<ResolutionCurvePresetMeta> = [
  {
    id: "stock_direct_fire",
    shortLabel: "Stock Curve",
    label: "Stock direct-fire resolution",
    pMin: 10,
    pMax: 950,
    hitCurve: [
      [0, 0],
      [250, 50],
      [500, 150],
      [1000, 350],
      [2000, 600],
      [4000, 820],
      [8000, 940],
      [16000, 980],
    ],
    errorTerms: {
      shooter_speed: 1000,
      target_lateral_speed: 800,
      gunnery: 1000,
      sensor_condition: 500,
    },
  },
  {
    id: "precision_optics",
    shortLabel: "Precision",
    label: "Stabilized precision optics resolution",
    pMin: 15,
    pMax: 970,
    hitCurve: [
      [0, 0],
      [250, 80],
      [500, 220],
      [1000, 480],
      [2000, 740],
      [4000, 900],
      [8000, 960],
      [16000, 985],
    ],
    errorTerms: {
      shooter_speed: 600,
      target_lateral_speed: 650,
      gunnery: 1200,
      sensor_condition: 750,
    },
  },
  {
    id: "suppression_heavy",
    shortLabel: "Suppression",
    label: "Unstabilized suppression-cone resolution",
    pMin: 5,
    pMax: 900,
    hitCurve: [
      [0, 0],
      [250, 30],
      [500, 90],
      [1000, 240],
      [2000, 480],
      [4000, 720],
      [8000, 860],
      [16000, 920],
    ],
    errorTerms: {
      shooter_speed: 1400,
      target_lateral_speed: 1100,
      gunnery: 850,
      sensor_condition: 400,
    },
  },
];

export function buildResolutionPresetPatch(
  presetId: ResolutionCurvePresetId | string,
  currentErrorTerms?: unknown,
): Record<string, unknown> {
  const p =
    RESOLUTION_CURVE_PRESETS.find((x) => x.id === presetId) ??
    RESOLUTION_CURVE_PRESETS[0]!;
  return {
    label: p.label,
    p_min: p.pMin,
    p_max: p.pMax,
    hit_curve: p.hitCurve.map(([x, pm]) => [x, pm]),
    error_terms: mergeErrorTerms(currentErrorTerms, p.errorTerms),
  };
}

// =========================================================================
// Unified Ballistics, Ammunition, Compute Core & Power Plant Pack Readiness
// Scorecard & Pack Healer (PR 208 / Engine #90)
// =========================================================================

export const KNOWN_PENETRATION_CLASSES = [
  "ball",
  "ap",
  "he",
  "shaped",
  "beam",
  "ke",
  "missile",
] as const;

export const CANONICAL_CORE_CLASSES = ["I", "II", "III"] as const;

export const CANONICAL_PLANT_TIERS = [
  "Light / Drone",
  "Armored Vehicle",
  "Biped / Walker",
  "Station / Aux",
  "Orbital Hauler",
  "Capital Ship",
] as const;

export type BallisticsPowerReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface BallisticsPowerReadinessFinding {
  code: string;
  severity: "error" | "warning";
  kind: string;
  entryId: string;
  message: string;
}

/** Findings on what the loader refuses, which are the only ones a healer may mend (Q-53-21). */
const HEALABLE_FINDINGS: ReadonlySet<string> = new Set([
  "RESOLUTION_MISSING_LABEL",
  "RESOLUTION_BOUNDS_INVALID",
  "RESOLUTION_CURVE_OUT_OF_RANGE",
  "RESOLUTION_ERROR_TERM_INVALID",
  "AMMO_MISSING_LABEL",
  "AMMO_MISSING_PENETRATION_CLASS",
  "AMMO_NON_POSITIVE_DAMAGE",
  "AMMO_NON_POSITIVE_LOAD",
  "CORE_MISSING_LABEL",
  "CORE_INVALID_GOVERNED_FLAG",
  "PLANT_MISSING_LABEL",
  "PLANT_NON_POSITIVE_MASS",
  "PLANT_NO_STATES",
  "PLANT_DUPLICATE_STATES",
]);

export interface BallisticsPowerPackReadinessReport {
  isBallisticsPowerPack: boolean;
  resolutionCount: number;
  ammunitionCount: number;
  coreCount: number;
  plantCount: number;
  totalEntries: number;
  coveredCoreClasses: string[];
  missingCoreClasses: string[];
  hasGovernedCore: boolean;
  hasUngovernedCore: boolean;
  coveredPlantTiers: string[];
  missingPlantTiers: string[];
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: BallisticsPowerReadinessGrade;
  readyForRelease: boolean;
  findings: BallisticsPowerReadinessFinding[];
}

export interface BallisticsPowerPackHealResult {
  doc: JsonValue;
  changed: boolean;
  repairedResolutions: number;
  repairedAmmunition: number;
  repairedCores: number;
  repairedPlants: number;
  totalActions: number;
  beforeReadiness: BallisticsPowerPackReadinessReport;
  afterReadiness: BallisticsPowerPackReadinessReport;
}

function compareOrdinalBp(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function bpReadinessGrade(score: number): BallisticsPowerReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function resolutionHasErrorTermIssue(def: Record<string, unknown>): boolean {
  if (!isRecord(def.error_terms)) return true;
  const et = def.error_terms;
  const keys = Object.keys(ERROR_TERM_DEFAULTS);
  if (et.beam_attenuation !== undefined) keys.push("beam_attenuation");
  for (const k of keys) {
    const val = et[k];
    if (typeof val !== "number" || !(val >= 0 && val <= MAX_ERROR_WEIGHT)) {
      return true;
    }
  }
  return false;
}

function resolutionHasCurveIssue(analysis: ResolutionAnalysis): boolean {
  if (analysis.knots.length < 2) return true;
  for (let i = 0; i < analysis.knots.length; i++) {
    const k = analysis.knots[i]!;
    if (k.x < 0 || k.pPermille < 0 || k.pPermille > 1000) return true;
    if (i > 0) {
      const prev = analysis.knots[i - 1]!;
      if (k.x <= prev.x || k.pPermille < prev.pPermille) return true;
    }
  }
  return false;
}

/**
 * Audit a rules-definition pack containing any combination of `resolution`,
 * `ammunition`, `core`, and `plant` entries for schema validity, Doc 16/17/39/49
 * invariants. The core classes and plant tiers it holds are shown and not scored, because one
 * pack cannot see what other packs hold: `auditCatalogBallisticsPowerSuite` judges coverage.
 */
export function analyzeBallisticsPowerPackReadiness(
  doc: JsonValue,
): BallisticsPowerPackReadinessReport {
  const entriesObj = isRecord(doc) && isRecord(doc.entries) ? (doc.entries as Record<string, unknown>) : {};
  const entryIds = Object.keys(entriesObj).sort(compareOrdinalBp);

  let resolutionCount = 0;
  let ammunitionCount = 0;
  let coreCount = 0;
  let plantCount = 0;
  const coreClassSeen = new Set<string>();
  let hasGovernedCore = false;
  let hasUngovernedCore = false;
  const plantTierSeen = new Set<string>();
  const knownPen = new Set<string>(KNOWN_PENETRATION_CLASSES);
  const knownCore = new Set<string>(CANONICAL_CORE_CLASSES);

  const findings: BallisticsPowerReadinessFinding[] = [];
  let penalty = 0;

  for (const id of entryIds) {
    const raw = entriesObj[id];
    if (!isRecord(raw) || !isRecord(raw.def)) continue;
    const kind = String(raw.kind ?? "");
    const def = raw.def;

    if (kind === "resolution") {
      resolutionCount++;
      if (typeof def.label !== "string" || !def.label.trim()) {
        findings.push({
          code: "RESOLUTION_MISSING_LABEL",
          severity: "warning",
          kind,
          entryId: id,
          message: `Resolution "${id}" has no display label.`,
        });
        penalty += 5;
      }
      const res = analyzeResolution(def);
      const rawPMin = Number(def.p_min ?? 10);
      const rawPMax = Number(def.p_max ?? 950);
      if (
        !Number.isFinite(rawPMin) ||
        rawPMin < 0 ||
        rawPMin > 1000 ||
        !Number.isFinite(rawPMax) ||
        rawPMax < 0 ||
        rawPMax > 1000 ||
        res.pMin > res.pMax
      ) {
        findings.push({
          code: "RESOLUTION_BOUNDS_INVALID",
          severity: "error",
          kind,
          entryId: id,
          message: `Resolution "${id}" p_min/p_max bounds are invalid or inverted.`,
        });
        penalty += 15;
      }
      if (resolutionHasCurveIssue(res)) {
        const mends = mendHitCurve(def.hit_curve) !== null;
        findings.push({
          code: mends ? "RESOLUTION_CURVE_OUT_OF_RANGE" : "RESOLUTION_CURVE_INVALID",
          severity: "error",
          kind,
          entryId: id,
          message: mends
            ? `Resolution "${id}" hit_curve has a number out of range (x >= 0, chance 0..1000).`
            : `Resolution "${id}" hit_curve must have >= 2 strictly increasing monotonic knots.`,
        });
        penalty += 16;
      }
      if (resolutionHasErrorTermIssue(def)) {
        findings.push({
          code: "RESOLUTION_ERROR_TERM_INVALID",
          severity: "error",
          kind,
          entryId: id,
          message: `Resolution "${id}" error_terms must define its weights in 0..${MAX_ERROR_WEIGHT}.`,
        });
        penalty += 12;
      }
    } else if (kind === "ammunition") {
      ammunitionCount++;
      if (typeof def.label !== "string" || !def.label.trim()) {
        findings.push({
          code: "AMMO_MISSING_LABEL",
          severity: "warning",
          kind,
          entryId: id,
          message: `Ammunition "${id}" has no display label.`,
        });
        penalty += 5;
      }
      const pen = typeof def.penetration_class === "string" ? def.penetration_class.trim() : "";
      if (!pen) {
        findings.push({
          code: "AMMO_MISSING_PENETRATION_CLASS",
          severity: "error",
          kind,
          entryId: id,
          message: `Ammunition "${id}" has no penetration_class.`,
        });
        penalty += 14;
      } else if (!knownPen.has(pen)) {
        // The loader carries any class: `AmmunitionDef` in `definitions/ammunition.rs`.
        findings.push({
          code: "AMMO_UNKNOWN_PENETRATION_CLASS",
          severity: "warning",
          kind,
          entryId: id,
          message: `Ammunition "${id}" uses a penetration_class no shipped round has: "${pen}".`,
        });
        penalty += 5;
      }
      const rawDmg = Number(def.damage ?? 0);
      if (!Number.isFinite(rawDmg) || rawDmg <= 0) {
        findings.push({
          code: "AMMO_NON_POSITIVE_DAMAGE",
          severity: "error",
          kind,
          entryId: id,
          message: `Ammunition "${id}" damage must be positive.`,
        });
        penalty += 16;
      } else if (pen === "beam" && Math.floor((Math.floor(rawDmg) * BEAM_ARMOR_PERMILLE) / 1000) <= 0) {
        findings.push({
          code: "AMMO_BEAM_ZERO_ARMOR_DAMAGE",
          severity: "warning",
          kind,
          entryId: id,
          message: `Beam ammunition "${id}" damage (${rawDmg}) deals 0 armor damage under the 1/5th rule (needs >= 5).`,
        });
        penalty += 14;
      }
      const rawLoad = Number(def.count_per_load ?? 0);
      if (!Number.isFinite(rawLoad) || rawLoad <= 0) {
        findings.push({
          code: "AMMO_NON_POSITIVE_LOAD",
          severity: "error",
          kind,
          entryId: id,
          message: `Ammunition "${id}" count_per_load must be positive.`,
        });
        penalty += 14;
      }
    } else if (kind === "core") {
      coreCount++;
      if (typeof def.label !== "string" || !def.label.trim()) {
        findings.push({
          code: "CORE_MISSING_LABEL",
          severity: "warning",
          kind,
          entryId: id,
          message: `Compute core "${id}" has no display label.`,
        });
        penalty += 5;
      }
      const rawCls = typeof def.class === "string" ? def.class.trim() : "";
      if (!knownCore.has(rawCls)) {
        findings.push({
          code: "CORE_INVALID_CLASS",
          severity: "error",
          kind,
          entryId: id,
          message: `Compute core "${id}" has invalid class "${rawCls || "(missing)"}" (expected I, II, or III).`,
        });
        penalty += 14;
      } else {
        coreClassSeen.add(rawCls);
      }
      // An absent flag means governed: `CoreDef` in `definitions/core.rs`.
      const governed = def.governed ?? true;
      if (typeof governed !== "boolean") {
        findings.push({
          code: "CORE_INVALID_GOVERNED_FLAG",
          severity: "error",
          kind,
          entryId: id,
          message: `Compute core "${id}" governed flag must be true or false.`,
        });
        penalty += 14;
      } else if (governed) {
        hasGovernedCore = true;
      } else {
        hasUngovernedCore = true;
      }
    } else if (kind === "plant") {
      plantCount++;
      if (typeof def.label !== "string" || !def.label.trim()) {
        findings.push({
          code: "PLANT_MISSING_LABEL",
          severity: "warning",
          kind,
          entryId: id,
          message: `Power plant "${id}" has no display label.`,
        });
        penalty += 5;
      }
      const pl = analyzePowerPlant(def);
      if (pl.massKg <= 0) {
        findings.push({
          code: "PLANT_NON_POSITIVE_MASS",
          severity: "error",
          kind,
          entryId: id,
          message: `Power plant "${id}" mass_kg must be positive.`,
        });
        penalty += 15;
      } else {
        plantTierSeen.add(pl.sizeTier);
      }
      if (new Set(pl.states).size !== pl.states.length) {
        findings.push({
          code: "PLANT_DUPLICATE_STATES",
          severity: "error",
          kind,
          entryId: id,
          message: `Power plant "${id}" states list contains duplicate entries.`,
        });
        penalty += 6;
      }
      if (pl.states.length === 0) {
        findings.push({
          code: "PLANT_NO_STATES",
          severity: "error",
          kind,
          entryId: id,
          message: `Power plant "${id}" names no states.`,
        });
        penalty += 12;
        continue;
      }
      for (const req of ["off", "starting", "online"]) {
        if (!pl.states.includes(req)) {
          findings.push({
            code: "PLANT_MISSING_LIFECYCLE_STATE",
            severity: "warning",
            kind,
            entryId: id,
            message: `Power plant "${id}" is missing lifecycle state "${req}".`,
          });
          penalty += 5;
        }
      }
    }
  }

  const totalEntries = resolutionCount + ammunitionCount + coreCount + plantCount;
  const coveredCoreClasses = CANONICAL_CORE_CLASSES.filter((c) => coreClassSeen.has(c));
  const missingCoreClasses =
    coreCount > 0 ? CANONICAL_CORE_CLASSES.filter((c) => !coreClassSeen.has(c)) : [];
  const coveredPlantTiers = CANONICAL_PLANT_TIERS.filter((t) => plantTierSeen.has(t));
  const missingPlantTiers =
    plantCount > 0 ? CANONICAL_PLANT_TIERS.filter((t) => !plantTierSeen.has(t)) : [];

  if (totalEntries === 0) {
    findings.push({
      code: "EMPTY_BALLISTICS_POWER_PACK",
      severity: "error",
      kind: "pack",
      entryId: "(pack)",
      message: "Pack has no resolution, ammunition, compute core, or power plant entries.",
    });
    penalty += 50;
  }

  const totalErrors = findings.filter((f) => f.severity === "error").length;
  const totalWarnings = findings.filter((f) => f.severity === "warning").length;
  const autoFixableCount = findings.filter((f) => HEALABLE_FINDINGS.has(f.code)).length;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const grade = bpReadinessGrade(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 85;

  return {
    isBallisticsPowerPack: totalEntries > 0,
    resolutionCount,
    ammunitionCount,
    coreCount,
    plantCount,
    totalEntries,
    coveredCoreClasses,
    missingCoreClasses,
    hasGovernedCore,
    hasUngovernedCore,
    coveredPlantTiers,
    missingPlantTiers,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
  };
}

/**
 * Mend what the loader refuses in a pack of resolution, ammunition, core and plant entries, and
 * nothing else (Q-53-21). A core class that is not I, II or III stays as written. It adds no entry: a stock id belongs to the shipped pack that declares
 * it, and the server refuses one id in two packs.
 */
export function healBallisticsPowerPack(doc: JsonValue): BallisticsPowerPackHealResult {
  const beforeReadiness = analyzeBallisticsPowerPackReadiness(doc);
  if (beforeReadiness.autoFixableCount === 0) {
    return {
      doc: JSON.parse(JSON.stringify(doc)) as JsonValue,
      changed: false,
      repairedResolutions: 0,
      repairedAmmunition: 0,
      repairedCores: 0,
      repairedPlants: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
    };
  }

  const workingDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = workingDoc.entries as Record<string, Record<string, unknown>>;

  let repairedResolutions = 0;
  let repairedAmmunition = 0;
  let repairedCores = 0;
  let repairedPlants = 0;

  const entryIds = Object.keys(entries).sort(compareOrdinalBp);

  for (const id of entryIds) {
    const raw = entries[id];
    if (!isRecord(raw) || !isRecord(raw.def)) continue;
    const kind = String(raw.kind ?? "");
    const def = raw.def;

    if (kind === "resolution") {
      if (typeof def.label !== "string" || !def.label.trim()) {
        def.label = "Direct-fire resolution";
        repairedResolutions++;
      }
      const res = analyzeResolution(def);
      const needsNorm =
        res.warnings.length > 0 || resolutionHasErrorTermIssue(def) || resolutionHasCurveIssue(res);
      if (needsNorm) {
        const norm = normalizeResolutionCurve(def);
        if (norm.fixedCount > 0) {
          Object.assign(def, norm.patch);
          repairedResolutions += norm.fixedCount;
        }
      }
    } else if (kind === "ammunition") {
      if (typeof def.label !== "string" || !def.label.trim()) {
        def.label = "Standard ordnance";
        repairedAmmunition++;
      }
      let pen = typeof def.penetration_class === "string" ? def.penetration_class.trim() : "";
      if (!pen) {
        def.penetration_class = "he";
        pen = "he";
        repairedAmmunition++;
      }
      const rawDmg = Number(def.damage ?? 0);
      if (!Number.isFinite(rawDmg) || rawDmg <= 0) {
        def.damage = pen === "beam" ? 25 : 20;
        repairedAmmunition++;
      }
      const rawLoad = Number(def.count_per_load ?? 0);
      if (!Number.isFinite(rawLoad) || rawLoad <= 0) {
        def.count_per_load = pen === "beam" ? 100 : 24;
        repairedAmmunition++;
      }
    } else if (kind === "core") {
      const cls = typeof def.class === "string" ? def.class.trim() : "";
      if (def.governed !== undefined && typeof def.governed !== "boolean") {
        def.governed = true;
        repairedCores++;
      }
      if (typeof def.label !== "string" || !def.label.trim()) {
        def.label = cls === "III" ? "command core" : cls === "II" ? "line core" : "doctrine core";
        repairedCores++;
      }
    } else if (kind === "plant") {
      if (typeof def.label !== "string" || !def.label.trim()) {
        def.label = "power plant";
        repairedPlants++;
      }
      const pl = analyzePowerPlant(def);
      if (pl.warnings.length > 0) {
        const norm = normalizePowerPlant(def);
        if (norm.fixedCount > 0) {
          def.mass_kg = norm.patch.mass_kg;
          def.states = norm.patch.states;
          repairedPlants += norm.fixedCount;
        }
      }
    }
  }

  const nextDoc = workingDoc as JsonValue;
  const afterReadiness = analyzeBallisticsPowerPackReadiness(nextDoc);
  const totalActions =
    repairedResolutions + repairedAmmunition + repairedCores + repairedPlants;

  return {
    doc: nextDoc,
    changed: totalActions > 0,
    repairedResolutions,
    repairedAmmunition,
    repairedCores,
    repairedPlants,
    totalActions,
    beforeReadiness,
    afterReadiness,
  };
}

// =========================================================================
// Multi-Pack Ground Ballistics, Ammunition, Compute Core & Power Plant
// Support Suite Matrix (PR 274 / Engine #156)
// =========================================================================

export type BallisticsPowerGrade = "A" | "B" | "C" | "D" | "F";

export type BallisticsPowerSuiteFindingCode =
  | "EMPTY_SUPPORT_SUITE"
  | "SUPPORT_PACK_NOT_READY"
  | "DUPLICATE_SUPPORT_ENTRY_ID"
  | "UNKNOWN_WEAPON_AMMO_REF"
  | "WEAPON_AMMO_DELIVERY_MISMATCH"
  | "MISSING_PENETRATION_CLASS"
  | "MISSING_CORE_CLASS"
  | "MISSING_CORE_GOVERNANCE_PAIR"
  | "MISSING_PLANT_TIER"
  | "UNUSED_AMMUNITION_ENTRY";

export interface BallisticsPowerCatalogPackInput {
  packId: string;
  doc: JsonValue;
}

export interface BallisticsPowerSuiteFinding {
  severity: "error" | "warning";
  code: BallisticsPowerSuiteFindingCode;
  targetId: string;
  message: string;
}

export interface SupportPackSummaryRow {
  packId: string;
  resolutionCount: number;
  ammunitionCount: number;
  coreCount: number;
  plantCount: number;
  entryCount: number;
  readinessScore: number;
  grade: BallisticsPowerGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
}

export interface CatalogBallisticsPowerSuiteReport {
  totalSupportPacks: number;
  readyPackCount: number;
  blockedPackCount: number;
  resolutionCount: number;
  ammunitionCount: number;
  coreCount: number;
  plantCount: number;
  totalSupportEntries: number;
  coveredPenetrationClasses: string[];
  missingPenetrationClasses: string[];
  coveredCoreClasses: string[];
  missingCoreClasses: string[];
  hasGovernedCore: boolean;
  hasUngovernedCore: boolean;
  coveredPlantTiers: string[];
  missingPlantTiers: string[];
  totalWeaponsChecked: number;
  linkedWeaponAmmoCount: number;
  unresolvedWeaponAmmoCount: number;
  unusedAmmoIds: string[];
  errorCount: number;
  warningCount: number;
  suiteScore: number;
  grade: BallisticsPowerGrade;
  packs: SupportPackSummaryRow[];
  findings: BallisticsPowerSuiteFinding[];
  summary: string;
  markdownReport: string;
}

const CANONICAL_AMMO_PEN_CLASSES: readonly string[] = [
  "ap",
  "ball",
  "beam",
  "he",
  "shaped",
];

const CANONICAL_PLANT_TIER_LABELS: readonly string[] = [
  "Light / Drone",
  "Armored Vehicle",
  "Biped / Walker",
  "Station / Aux",
  "Orbital Hauler",
  "Capital Ship",
];

function supportSuiteGradeForScore(score: number): BallisticsPowerGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/** Returns true if `doc` contains at least one `resolution`, `ammunition`, `core`, or `plant` entry. */
export function isBallisticsPowerPackDoc(doc: JsonValue | null | undefined): boolean {
  if (!isRecord(doc) || !isRecord(doc.entries)) return false;
  for (const val of Object.values(doc.entries)) {
    if (!isRecord(val) || !isRecord(val.def)) continue;
    const k = val.kind;
    if (k === "resolution" || k === "ammunition" || k === "core" || k === "plant") {
      return true;
    }
  }
  return false;
}

function hasWeaponEntriesBp(doc: JsonValue | null | undefined): boolean {
  if (!isRecord(doc) || !isRecord(doc.entries)) return false;
  for (const val of Object.values(doc.entries)) {
    if (isRecord(val) && val.kind === "weapon" && isRecord(val.def)) {
      return true;
    }
  }
  return false;
}

/**
 * Cross-audits multi-pack ground combat support catalogs (`ammunition/*.json`,
 * `cores/cores.json`, `plants/plants.json`, `resolution` packs, plus optional
 * `weapons/*.json` packs for cross-pack ammunition & delivery verification).
 * A gun's ammunition is looked up in the supplied packs, then in `guns`.
 */
export function auditCatalogBallisticsPowerSuite(
  inputs: readonly BallisticsPowerCatalogPackInput[],
  guns: GunCatalog = SHIPPED_GUNS,
): CatalogBallisticsPowerSuiteReport {
  const packRows: SupportPackSummaryRow[] = [];
  const entryIdOwners = new Map<string, string[]>();
  const suppliedAmmoIds = new Set<string>();
  const penSeen = new Set<string>();
  const coreSeen = new Set<string>();
  const plantTierSeen = new Set<string>();

  let resolutionCount = 0;
  let ammunitionCount = 0;
  let coreCount = 0;
  let plantCount = 0;
  let hasGovernedCore = false;
  let hasUngovernedCore = false;

  interface WeaponInputPack {
    packId: string;
    doc: JsonValue;
  }
  const weaponPacks: WeaponInputPack[] = [];

  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !input.doc) continue;
    const isSupport = isBallisticsPowerPackDoc(input.doc);
    const isWeapon = hasWeaponEntriesBp(input.doc);
    if (!isSupport && !isWeapon) continue;

    const root = isRecord(input.doc) ? input.doc : {};
    const manifest = isRecord(root.manifest) ? root.manifest : {};
    const manifestId = typeof manifest.id === "string" ? manifest.id.trim() : "";
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `support_${i + 1}`;

    if (isWeapon) {
      weaponPacks.push({ packId, doc: input.doc });
    }
    if (!isSupport) continue;

    const ready = analyzeBallisticsPowerPackReadiness(input.doc);
    const entriesObj = (root.entries ?? {}) as Record<string, unknown>;
    const eIds = Object.keys(entriesObj).sort(compareOrdinalBp);

    for (const eid of eIds) {
      const raw = entriesObj[eid];
      if (!isRecord(raw) || !isRecord(raw.def)) continue;
      const k = String(raw.kind ?? "");
      if (k !== "resolution" && k !== "ammunition" && k !== "core" && k !== "plant") continue;

      const owners = entryIdOwners.get(eid) ?? [];
      owners.push(packId);
      entryIdOwners.set(eid, owners);

      const def = raw.def;
      if (k === "resolution") {
        resolutionCount += 1;
      } else if (k === "ammunition") {
        ammunitionCount += 1;
        const pen = typeof def.penetration_class === "string" ? def.penetration_class.trim() : "";
        if (pen) penSeen.add(pen);
        suppliedAmmoIds.add(eid);
      } else if (k === "core") {
        coreCount += 1;
        const cls = typeof def.class === "string" ? def.class.trim() : "";
        if (cls) coreSeen.add(cls);
        if (def.governed === false) hasUngovernedCore = true;
        else hasGovernedCore = true;
      } else if (k === "plant") {
        plantCount += 1;
        const pa = analyzePowerPlant(def);
        if (pa.sizeTier) plantTierSeen.add(pa.sizeTier);
      }
    }

    packRows.push({
      packId,
      resolutionCount: ready.resolutionCount,
      ammunitionCount: ready.ammunitionCount,
      coreCount: ready.coreCount,
      plantCount: ready.plantCount,
      entryCount: ready.totalEntries,
      readinessScore: ready.readinessScore,
      grade: ready.grade,
      readyForRelease: ready.readyForRelease,
      errorCount: ready.totalErrors,
      warningCount: ready.totalWarnings,
    });
  }

  // Sort weakest-first deterministically
  packRows.sort(
    (a, b) =>
      (a.readyForRelease ? 1 : 0) - (b.readyForRelease ? 1 : 0) ||
      a.readinessScore - b.readinessScore ||
      b.errorCount - a.errorCount ||
      compareOrdinalBp(a.packId, b.packId),
  );

  // Cross-pack weapon -> ammunition linkage
  const suiteGuns = layGunCatalog(inputs.map((input) => input?.doc), guns);
  let totalWeaponsChecked = 0;
  let linkedWeaponAmmoCount = 0;
  let unresolvedWeaponAmmoCount = 0;
  const weaponCrossFindings: BallisticsPowerSuiteFinding[] = [];

  for (const wp of weaponPacks) {
    const mayMiss = mayMissReferences(wp.doc, suiteGuns);
    const entriesObj = ((wp.doc as Record<string, unknown>).entries ?? {}) as Record<string, unknown>;
    const wIds = Object.keys(entriesObj)
      .filter((k) => {
        const raw = entriesObj[k];
        return isRecord(raw) && raw.kind === "weapon" && isRecord(raw.def);
      })
      .sort(compareOrdinalBp);

    for (const wid of wIds) {
      const def = (entriesObj[wid] as Record<string, unknown>).def as Record<string, unknown>;
      totalWeaponsChecked += 1;
      const delivery = typeof def.delivery === "string" && def.delivery.trim() ? def.delivery.trim() : "direct";
      const ammoRef = typeof def.ammunition === "string" ? def.ammunition.trim() : "";
      if (!ammoRef || ammoRef === "none") continue;

      const ammoDef = suiteGuns.ammunition.get(ammoRef)?.def;
      if (!ammoDef) {
        // A pack that nobody here has read may hold it, so it is not checked.
        if (mayMiss) continue;
        unresolvedWeaponAmmoCount += 1;
        weaponCrossFindings.push({
          severity: "error",
          code: "UNKNOWN_WEAPON_AMMO_REF",
          targetId: wid,
          message: `Weapon '${wid}' (${wp.packId}) references unknown ammunition '${ammoRef}'.`,
        });
      } else {
        linkedWeaponAmmoCount += 1;
        const penetrationClass = String(ammoDef.penetration_class ?? "").trim();
        const weaponIsBeam = delivery === "beam";
        const ammoIsBeam = penetrationClass === "beam";
        if (weaponIsBeam !== ammoIsBeam) {
          weaponCrossFindings.push({
            severity: "error",
            code: "WEAPON_AMMO_DELIVERY_MISMATCH",
            targetId: wid,
            message: `Weapon '${wid}' (${delivery} delivery) is paired with incompatible '${penetrationClass}' ammunition '${ammoRef}'.`,
          });
        }
      }
    }
  }

  const coveredPenetrationClasses = CANONICAL_AMMO_PEN_CLASSES.filter((p) => penSeen.has(p));
  const missingPenetrationClasses = CANONICAL_AMMO_PEN_CLASSES.filter((p) => !penSeen.has(p));
  const coveredCoreClasses = CANONICAL_CORE_CLASSES.filter((c) => coreSeen.has(c));
  const missingCoreClasses = CANONICAL_CORE_CLASSES.filter((c) => !coreSeen.has(c));
  const coveredPlantTiers = CANONICAL_PLANT_TIER_LABELS.filter((t) => plantTierSeen.has(t));
  const missingPlantTiers = CANONICAL_PLANT_TIER_LABELS.filter((t) => !plantTierSeen.has(t));

  const unusedAmmoIds: string[] = [];
  if (ammunitionCount > 0 && totalWeaponsChecked > 0) {
    const usedAmmoIds = new Set(
      [...suiteGuns.guns.values()].map((gun) => String(gun.def.ammunition ?? "").trim()),
    );
    unusedAmmoIds.push(
      ...Array.from(suppliedAmmoIds).sort(compareOrdinalBp).filter((aid) => !usedAmmoIds.has(aid)),
    );
  }

  const totalSupportPacks = packRows.length;
  const readyPackCount = packRows.filter((p) => p.readyForRelease).length;
  const blockedPackCount = totalSupportPacks - readyPackCount;
  const totalSupportEntries = resolutionCount + ammunitionCount + coreCount + plantCount;

  const findings: BallisticsPowerSuiteFinding[] = [];
  if (totalSupportPacks === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_SUPPORT_SUITE",
      targetId: "suite",
      message: "No valid resolution, ammunition, compute core, or power plant packs were supplied to audit.",
    });
  } else {
    for (const pr of packRows) {
      if (!pr.readyForRelease) {
        findings.push({
          severity: "error",
          code: "SUPPORT_PACK_NOT_READY",
          targetId: pr.packId,
          message: `Support pack '${pr.packId}' is not release-ready (Grade ${pr.grade} ${pr.readinessScore}%, ${pr.errorCount}e/${pr.warningCount}w).`,
        });
      }
    }

    const sortedEntryIds = Array.from(entryIdOwners.keys()).sort(compareOrdinalBp);
    for (const eid of sortedEntryIds) {
      const owners = entryIdOwners.get(eid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(compareOrdinalBp);
        findings.push({
          severity: "error",
          code: "DUPLICATE_SUPPORT_ENTRY_ID",
          targetId: eid,
          message: `Duplicate support entry '${eid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    weaponCrossFindings.sort(
      (a, b) =>
        compareOrdinalBp(a.code, b.code) ||
        compareOrdinalBp(a.targetId, b.targetId) ||
        compareOrdinalBp(a.message, b.message),
    );
    findings.push(...weaponCrossFindings);

    if (ammunitionCount > 0) {
      for (const mp of missingPenetrationClasses) {
        findings.push({
          severity: "warning",
          code: "MISSING_PENETRATION_CLASS",
          targetId: mp,
          message: `Ammunition suite has zero '${mp}' penetration-class entries across the 5 canonical classes.`,
        });
      }
    }

    if (coreCount > 0) {
      for (const mc of missingCoreClasses) {
        findings.push({
          severity: "warning",
          code: "MISSING_CORE_CLASS",
          targetId: mc,
          message: `Compute core suite is missing Class ${mc} hardware.`,
        });
      }
      if (!hasGovernedCore) {
        findings.push({
          severity: "warning",
          code: "MISSING_CORE_GOVERNANCE_PAIR",
          targetId: "governed",
          message: "Compute core suite has zero governed core variants.",
        });
      }
      if (!hasUngovernedCore) {
        findings.push({
          severity: "warning",
          code: "MISSING_CORE_GOVERNANCE_PAIR",
          targetId: "ungoverned",
          message: "Compute core suite has zero ungoverned core variants.",
        });
      }
    }

    if (plantCount > 0) {
      for (const mt of missingPlantTiers) {
        findings.push({
          severity: "warning",
          code: "MISSING_PLANT_TIER",
          targetId: mt,
          message: `Power plant suite has zero '${mt}' mass-tier plants.`,
        });
      }
    }

    for (const uaid of unusedAmmoIds) {
      findings.push({
        severity: "warning",
        code: "UNUSED_AMMUNITION_ENTRY",
        targetId: uaid,
        message: `Ammunition '${uaid}' is not named by any known weapon.`,
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const suiteScore =
    totalSupportPacks === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 16 - warningCount * 5));
  const grade = supportSuiteGradeForScore(suiteScore);

  const summary = `Ground Support Matrix Grade ${grade} (${suiteScore}%) · ${readyPackCount}/${totalSupportPacks} packs · ${ammunitionCount} ammo (${coveredPenetrationClasses.length}/5 pen) · ${coreCount} core (${coveredCoreClasses.length}/3 cls) · ${plantCount} plant (${coveredPlantTiers.length}/6 tier) · ${linkedWeaponAmmoCount}/${totalWeaponsChecked} weapons linked · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Multi-Pack Ground Ballistics, Ammunition, Core & Plant Support Matrix",
    "",
    `- **Score:** Grade ${grade} (${suiteScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Packs:** ${totalSupportPacks} support pack(s) (${readyPackCount}/${totalSupportPacks} release-ready) · ${totalSupportEntries} total entries (${resolutionCount} resolution / ${ammunitionCount} ammo / ${coreCount} core / ${plantCount} plant)`,
    `- **Coverage:** Penetration ${coveredPenetrationClasses.length}/5 (${coveredPenetrationClasses.length > 0 ? coveredPenetrationClasses.join(", ") : "none"}) · Cores ${coveredCoreClasses.length}/3 (governed=${hasGovernedCore ? "yes" : "no"}, ungoverned=${hasUngovernedCore ? "yes" : "no"}) · Plants ${coveredPlantTiers.length}/6`,
    `- **Weapon Cross-Links:** ${linkedWeaponAmmoCount}/${totalWeaponsChecked} weapon(s) matched (${unresolvedWeaponAmmoCount} unresolved, ${unusedAmmoIds.length} unused ammo)`,
  ];

  if (packRows.length > 0) {
    mdLines.push(
      "",
      "### Support Packs (Weakest First)",
      "",
      "| Pack | Res | Ammo | Core | Plant | Readiness | Status |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const pr of packRows) {
      mdLines.push(
        `| \`${pr.packId}\` | ${pr.resolutionCount} | ${pr.ammunitionCount} | ${pr.coreCount} | ${pr.plantCount} | ${pr.grade} (${pr.readinessScore}%) | ${pr.readyForRelease ? "ready" : "blocked"} |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    totalSupportPacks,
    readyPackCount,
    blockedPackCount,
    resolutionCount,
    ammunitionCount,
    coreCount,
    plantCount,
    totalSupportEntries,
    coveredPenetrationClasses,
    missingPenetrationClasses,
    coveredCoreClasses,
    missingCoreClasses,
    hasGovernedCore,
    hasUngovernedCore,
    coveredPlantTiers,
    missingPlantTiers,
    totalWeaponsChecked,
    linkedWeaponAmmoCount,
    unresolvedWeaponAmmoCount,
    unusedAmmoIds,
    errorCount,
    warningCount,
    suiteScore,
    grade,
    packs: packRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
