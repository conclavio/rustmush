// Direct-Fire Resolution Curve Plotter, Ammunition Breach Matrix, Compute Core
// Class Capabilities, and Power Plant Mass/Lifecycle Studio (Content Studio PR 25).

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

export interface AmmunitionAnalysis {
  label: string;
  damage: number;
  penetrationClass: string;
  countPerLoad: number;
  totalLoadDamage: number;
  benchmarks: ArmorBreachBenchmark[];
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

export interface PowerPlantAnalysis {
  label: string;
  massKg: number;
  massTons: number;
  sizeTier: string;
  states: string[];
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
  };

  const warnings: string[] = [];
  if (!Number.isFinite(rawPMin) || rawPMin < 0 || rawPMin > 1000) {
    warnings.push(`p_min (${rawPMin}) must be within 0..1000.`);
  }
  if (!Number.isFinite(rawPMax) || rawPMax < 0 || rawPMax > 1000) {
    warnings.push(`p_max (${rawPMax}) must be within 0..1000.`);
  }
  if (pMin >= pMax) warnings.push(`p_min (${pMin}) must be strictly less than p_max (${pMax}).`);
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
    if (!Number.isFinite(v) || v < 0 || v > 5000) {
      warnings.push(`error_terms.${k} (${v}) must be within 0..5000.`);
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

/** Analyze an `ammunition` rules-pack entry against standard armor facet plates. */
export function analyzeAmmunition(def: Record<string, unknown>): AmmunitionAnalysis {
  const label = String(def.label ?? "Ammunition");
  const damage = Math.max(0, Number(def.damage ?? 0));
  const penetrationClass = String(def.penetration_class ?? "he");
  const countPerLoad = Math.max(0, Number(def.count_per_load ?? 0));
  const totalLoadDamage = damage * countPerLoad;
  const warnings: string[] = [];
  if (damage <= 0) warnings.push("Ammunition damage is zero.");
  if (countPerLoad <= 0) warnings.push("count_per_load is zero.");

  const benchmarks: ArmorBreachBenchmark[] = ARMOR_BENCHMARKS.map((b) => {
    const rounds = damage > 0 ? Math.ceil(b.armor / damage) : 0;
    const loadPct =
      countPerLoad > 0 && rounds > 0 ? Math.min(100, Math.round((rounds / countPerLoad) * 100)) : 0;
    return {
      plateLabel: b.label,
      armorPoints: b.armor,
      roundsToBreach: rounds,
      loadPctUsed: loadPct,
    };
  });

  return { label, damage, penetrationClass, countPerLoad, totalLoadDamage, benchmarks, warnings };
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

/** Analyze a `plant` rules-pack entry (`plants/plants.json`) mass tier & lifecycle states. */
export function analyzePowerPlant(def: Record<string, unknown>): PowerPlantAnalysis {
  const label = String(def.label ?? "Power Plant");
  const massKg = Math.max(0, Number(def.mass_kg ?? 0));
  const massTons = Math.round((massKg / 1000) * 100) / 100;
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
  return { label, massKg, massTons, sizeTier, states, warnings };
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

export const REFERENCE_ENGAGEMENTS: ReadonlyArray<{
  label: string;
  targetWidthCm: number;
  rangeM: number;
  errorConeMrad: number;
}> = [
  { label: "Line Tank Front @ 500m", targetWidthCm: 350, rangeM: 500, errorConeMrad: 3.0 },
  { label: "Line Tank Front @ 1.0km", targetWidthCm: 350, rangeM: 1000, errorConeMrad: 3.0 },
  { label: "Line Tank Front @ 2.0km", targetWidthCm: 350, rangeM: 2000, errorConeMrad: 6.0 },
  { label: "Scout Buggy @ 1.0km", targetWidthCm: 220, rangeM: 1000, errorConeMrad: 3.0 },
  { label: "Heavy Walker @ 1.5km", targetWidthCm: 420, rangeM: 1500, errorConeMrad: 4.0 },
  { label: "Recon Drone @ 500m", targetWidthCm: 100, rangeM: 500, errorConeMrad: 3.0 },
];

/** Evaluate hit probability across the 6 canonical Doc 16 direct-fire reference engagements. */
export function evaluateReferenceEngagements(
  analysis: ResolutionAnalysis,
): ReferenceEngagementRow[] {
  return REFERENCE_ENGAGEMENTS.map((ref) => {
    const res = evaluateResolutionShot(
      analysis,
      ref.targetWidthCm,
      ref.rangeM,
      ref.errorConeMrad,
    );
    return {
      label: ref.label,
      targetWidthCm: ref.targetWidthCm,
      rangeM: ref.rangeM,
      errorConeMrad: ref.errorConeMrad,
      angularSizeMrad: res.angularSizeMrad,
      xRatio: res.xRatio,
      hitChancePct: res.hitChancePct,
    };
  });
}

/** 1-click normalizer repairing inverted p_min/p_max, unsorted/non-monotonic hit_curve knots, and negative error_terms. */
export function normalizeResolutionCurve(
  def: Record<string, unknown>,
): { patch: Record<string, unknown>; fixedCount: number } {
  let fixedCount = 0;

  let pMin = Math.round(Number(def.p_min ?? 10));
  let pMax = Math.round(Number(def.p_max ?? 950));
  const origPMin = pMin;
  const origPMax = pMax;
  if (!Number.isFinite(pMin) || pMin < 0 || pMin > 990) pMin = Math.max(0, Math.min(990, pMin || 10));
  if (!Number.isFinite(pMax) || pMax <= pMin || pMax > 1000) {
    pMax = Math.min(1000, Math.max(pMin + 10, pMax || 950));
    if (pMax <= pMin) {
      pMin = Math.max(0, pMax - 10);
    }
  }
  if (pMin !== origPMin) fixedCount++;
  if (pMax !== origPMax) fixedCount++;

  const rawCurve = Array.isArray(def.hit_curve) ? def.hit_curve : [];
  const parsed: Array<[number, number]> = rawCurve
    .filter((pt): pt is [number, number] => Array.isArray(pt) && pt.length >= 2)
    .map(([x, p]) => [Math.max(0, Math.round(Number(x) || 0)), Math.max(0, Math.min(1000, Math.round(Number(p) || 0)))]);

  let normalized: Array<[number, number]>;
  if (parsed.length < 2) {
    normalized = [
      [0, 0],
      [1000, 350],
      [16000, 980],
    ];
    fixedCount++;
  } else {
    const sorted = [...parsed].sort((a, b) => a[0] - b[0]);
    normalized = [];
    for (let i = 0; i < sorted.length; i++) {
      let [x, p] = sorted[i]!;
      if (i > 0) {
        const prev = normalized[i - 1]!;
        if (x <= prev[0]) x = prev[0] + 1;
        if (p < prev[1]) p = prev[1];
      }
      normalized.push([x, p]);
    }
    const changed =
      normalized.length !== rawCurve.length ||
      normalized.some(([x, p], idx) => {
        const orig = rawCurve[idx];
        return !Array.isArray(orig) || Number(orig[0]) !== x || Number(orig[1]) !== p;
      });
    if (changed) fixedCount++;
  }

  const rawEt = isRecord(def.error_terms) ? def.error_terms : {};
  const etDefaults: Record<string, number> = {
    shooter_speed: 1000,
    target_lateral_speed: 800,
    gunnery: 1000,
    sensor_condition: 500,
  };
  const nextEt: Record<string, number> = {};
  for (const [k, fallback] of Object.entries(etDefaults)) {
    const rawVal = Number(rawEt[k] ?? fallback);
    const clamped = Number.isFinite(rawVal) ? Math.max(0, Math.min(5000, Math.round(rawVal))) : fallback;
    if (rawEt[k] !== clamped) fixedCount++;
    nextEt[k] = clamped;
  }

  return {
    patch: {
      p_min: pMin,
      p_max: pMax,
      hit_curve: normalized,
      error_terms: nextEt,
    },
    fixedCount,
  };
}

/** 1-click normalizer repairing invalid power plant mass_kg and missing lifecycle states (`off`, `starting`, `online`). */
export function normalizePowerPlant(
  def: Record<string, unknown>,
): { patch: Record<string, unknown>; fixedCount: number } {
  let fixedCount = 0;
  const origMass = Number(def.mass_kg ?? 0);
  const massKg = Number.isFinite(origMass) && origMass >= 50 ? Math.round(origMass) : 300;
  if (massKg !== origMass) fixedCount++;

  const rawStates = Array.isArray(def.states)
    ? def.states.filter((s): s is string => typeof s === "string" && s.trim().length > 0).map((s) => s.trim())
    : [];
  const nextStates = Array.from(new Set(rawStates));
  if (nextStates.length !== rawStates.length) fixedCount++;
  for (const req of ["off", "starting", "online"]) {
    if (!nextStates.includes(req)) {
      nextStates.push(req);
      fixedCount++;
    }
  }

  return {
    patch: {
      mass_kg: massKg,
      states: nextStates,
    },
    fixedCount,
  };
}
