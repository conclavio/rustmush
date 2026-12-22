// Pure data models, ballistics dispersion cone & hit-probability curves,
// sensor/ECM detection profiles, space mount/fit telemetry, industry recipe
// BOM & margin calculator, workshop tariff & cab template editors, mining tool
// calculators, and Dray / Dray-P stowage density calculator for the
// Content Studio Components & Industry Workbench.
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";

export type ComponentDocShape =
  | "rules_pack"
  | "goods_table"
  | "resource_table"
  | "tool_def"
  | "workshop_tariff"
  | "cab_templates"
  | "mind_script"
  | "mind_manifest"
  | "mind_envelope"
  | "raiders_table"
  | "proving_scenarios"
  | "picket_cast"
  | "relay_service"
  | "proving_conduct"
  | "unknown";

export interface WeaponBandPreview {
  bandIndex: number;
  maxRangeM: number;
  dispersionMrad: number;
  dispersionRadiusM: number;
  flightTimeS: number;
  hitProbTankPct?: number;
}

export interface WeaponBallisticsSummary {
  maxRangeM: number;
  roundsPerMinute: number;
  heatPerMinute: number;
  bands: WeaponBandPreview[];
}

export interface DispersionConeGeometry {
  upperPath: string;
  lowerPath: string;
  conePolygon: string;
  maxDispersionM: number;
  ticks: Array<{
    bandIndex: number;
    x: number;
    upperY: number;
    lowerY: number;
    maxRangeM: number;
    dispersionRadiusM: number;
    hitProbPct: number;
  }>;
}

export interface SensorTerrainPoint {
  terrain: string;
  movingRangeM: number;
  stoppedRangeM: number;
  movingPermille: number;
  stoppedPermille: number;
}

export interface SensorProfileSummary {
  isJammer: boolean;
  maxRangeM: number;
  shareRangeM: number;
  maxAttenuation: number;
  classifyAfterS: number;
  seesWrecks: boolean;
  jammingRadiusM: number;
  jammingAttenuation: number;
  jammingSignaturePct: number;
  terrainPoints: SensorTerrainPoint[];
}

export type SpaceMountFamilyKind =
  | "tubes"
  | "laser"
  | "spinal"
  | "point_defence"
  | "unknown";

export interface SpaceMountSummary {
  familyKind: SpaceMountFamilyKind;
  params: Record<string, unknown>;
  headline: string;
  secondary: string;
}

export interface RecipeLineCost {
  commodity: string;
  units: number;
  unitPriceCr: number;
  lineTotalCr: number;
  known: boolean;
}

export interface RecipeEconomicsSummary {
  inputs: RecipeLineCost[];
  outputs: RecipeLineCost[];
  inputCostCr: number;
  outputValueCr: number;
  grossMarginCr: number;
  marginPct: number;
  workUnits: number;
  valuePerWorkUnitCr: number;
  unknownCommodities: string[];
}

export interface WorkshopTariffPreview {
  repairPointCr: number;
  repairPointSec: number;
  reconstructSectionCr: number;
  reconstructSectionHours: number;
  repairComponentCr: number;
  repairComponentHours: number;
  replaceComponentCr: number;
  replaceComponentHours: number;
  ammoRoundCr: number;
  rearmHours: number;
  minMult: number;
  maxMult: number;
  refitMinCr: number;
  refitMaxCr: number;
  exceedsBayCeiling: boolean;
}

export interface ToolRoleSummary {
  roleKind: "drill" | "battery" | "scanner" | "unknown";
  params: Record<string, unknown>;
  highlights: string[];
}

export interface HoldStowageSummary {
  drayMaxUnits: number;
  drayLimitingFactor:
    | "mass (weighs out)"
    | "volume (cubes out)"
    | "incompatible hold"
    | "tank/locker";
  drayPMaxUnits: number;
  drayPLimitingFactor: "mass (weighs out)" | "volume (cubes out)" | "tank/locker";
}

export const DRAY_HOLD = {
  massKg: 100_000,
  volumeL: 120_000,
} as const;

export const DRAY_P_HOLD = {
  massKg: 86_000,
  volumeL: 103_200,
} as const;

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function finiteNum(val: unknown, fallback: number): number {
  if (typeof val === "number" && Number.isFinite(val)) return val;
  return fallback;
}

function hasObjectEntry(doc: JsonValue, entryId: string): boolean {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const entry = entries[entryId];
  return Boolean(entry && typeof entry === "object" && !Array.isArray(entry));
}

function cloneObj(doc: JsonValue): Record<string, unknown> {
  return JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
}

export function detectComponentDocShape(doc: JsonValue | null): ComponentDocShape {
  const root = asRecord(doc);
  if (root.manifest && root.entries) return "rules_pack";
  if (Array.isArray(root.goods) && Array.isArray(root.measures)) return "goods_table";
  if (Array.isArray(root.resources)) return "resource_table";
  if (typeof root.id === "string" && root.role) return "tool_def";
  if (root.tariff && typeof root.tariff === "object" && !Array.isArray(root.tariff)) {
    return "workshop_tariff";
  }
  if (root.templates && typeof root.templates === "object" && !Array.isArray(root.templates)) {
    return "cab_templates";
  }
  if (root.kind === "mind_script" && typeof root.source === "string") {
    return "mind_script";
  }
  if (
    root.schema &&
    typeof root.schema === "object" &&
    !Array.isArray(root.schema) &&
    Array.isArray((root.schema as Record<string, unknown>).sections)
  ) {
    return "mind_envelope";
  }
  if (
    typeof root.name === "string" &&
    (typeof root.ops_ceiling === "number" ||
      (typeof root.source_sha256 === "string" && Array.isArray(root.functions)))
  ) {
    return "mind_manifest";
  }
  if (Array.isArray(root.raiders)) {
    return "raiders_table";
  }
  if (
    Array.isArray(root.scenarios) &&
    ((root.chassis && typeof root.chassis === "object") ||
      typeof root.ground === "string" ||
      typeof root.format === "number")
  ) {
    return "proving_scenarios";
  }
  if (
    root.corvette &&
    root.raider &&
    typeof root.corvette === "object" &&
    typeof root.raider === "object"
  ) {
    return "picket_cast";
  }
  if (
    root.policy &&
    root.retail &&
    root.billing &&
    typeof root.policy === "object" &&
    typeof root.retail === "object" &&
    typeof root.billing === "object"
  ) {
    return "relay_service";
  }
  if (
    Array.isArray(root.cases) &&
    Array.isArray(root.escort_cases) &&
    Array.isArray(root.transit_cases)
  ) {
    return "proving_conduct";
  }
  return "unknown";
}

/** Canonical direct-fire hit curve from `crates/tacsim/content/resolution.json`. */
export const ENGINE_HIT_CURVE: ReadonlyArray<readonly [number, number]> = [
  [0, 0],
  [250, 50],
  [500, 150],
  [1000, 350],
  [2000, 600],
  [4000, 820],
  [8000, 940],
  [16000, 980],
];
export const ENGINE_HIT_P_MIN_PERMILLE = 10;
export const ENGINE_HIT_P_MAX_PERMILLE = 950;

/**
 * Interpolate `crates/tacsim/content/resolution.json` `hit_curve` at
 * `x_permille = floor(angular_urad * 1000 / error_urad)`, clamped to `[10, 950]` permille.
 */
export function evaluateEngineHitPermille(xPermille: number): number {
  if (!Number.isFinite(xPermille) || xPermille <= 0) return ENGINE_HIT_P_MIN_PERMILLE;
  const x = Math.floor(xPermille);
  for (let i = 1; i < ENGINE_HIT_CURVE.length; i++) {
    const [x0, y0] = ENGINE_HIT_CURVE[i - 1]!;
    const [x1, y1] = ENGINE_HIT_CURVE[i]!;
    if (x <= x1) {
      const span = Math.max(1, x1 - x0);
      const raw = y0 + Math.floor(((y1 - y0) * (x - x0)) / span);
      return Math.max(ENGINE_HIT_P_MIN_PERMILLE, Math.min(ENGINE_HIT_P_MAX_PERMILLE, raw));
    }
  }
  return ENGINE_HIT_P_MAX_PERMILLE;
}

/**
 * Exact direct-fire hit probability (%) matching `crates/tacsim/src/arena/resolution.rs`:
 * `angular_urad = floor(target_width_cm * 1_000_000 / range_cm)`,
 * `error_urad = dispersion_mrad * 1000 + gunnery_mrad * 1000`,
 * `x_permille = floor(angular_urad * 1000 / error_urad)`.
 */
export function computeEngineHitProbPct(
  rangeM: number,
  dispersionMrad: number,
  targetWidthM = 3.5,
  gunneryMrad = 1,
): number {
  if (!Number.isFinite(rangeM) || rangeM <= 0) return Math.round(ENGINE_HIT_P_MAX_PERMILLE / 10);
  const safeWidthCm = Math.max(1, Math.round((Number.isFinite(targetWidthM) && targetWidthM > 0 ? targetWidthM : 3.5) * 100));
  const safeRangeCm = Math.max(1, Math.round(rangeM * 100));
  const angularUrad = Math.floor((safeWidthCm * 1_000_000) / safeRangeCm);
  const safeDisp = Number.isFinite(dispersionMrad) && dispersionMrad > 0 ? dispersionMrad : 0;
  const safeGun = Number.isFinite(gunneryMrad) && gunneryMrad > 0 ? gunneryMrad : 0;
  const errorUrad = Math.max(1, Math.round((safeDisp + safeGun) * 1000));
  const xPermille = Math.floor((angularUrad * 1000) / errorUrad);
  return Math.round(evaluateEngineHitPermille(xPermille) / 10);
}

/**
 * Direct-fire hit probability (%) from dispersion radius vs target radius,
 * backed by the canonical `resolution.json` `hit_curve` (`x = angular / error`).
 */
export function computeCircularHitProbPct(
  dispersionRadiusM: number,
  targetRadiusM = 2.5,
): number {
  if (!Number.isFinite(dispersionRadiusM) || dispersionRadiusM <= 0.01) {
    return Math.round(ENGINE_HIT_P_MAX_PERMILLE / 10);
  }
  const safeTargetWidthM =
    (Number.isFinite(targetRadiusM) && targetRadiusM > 0 ? targetRadiusM : 2.5) * 2;
  const xPermille = Math.floor((safeTargetWidthM * 1000) / dispersionRadiusM);
  return Math.round(evaluateEngineHitPermille(xPermille) / 10);
}

/** Compute weapon range bands, 1σ dispersion radius, flight time, RPM, and heat/min. */
export function computeWeaponBallistics(weaponDef: JsonValue): WeaponBallisticsSummary {
  const def = asRecord(weaponDef);
  const cycleMs = Math.max(1000, finiteNum(def.cycle_ms, 6000));
  const burst = Math.max(1, finiteNum(def.burst_rounds, 1));
  const heatPerShot = Math.max(0, finiteNum(def.heat_per_shot, 0));
  const rawSpeed = finiteNum(def.muzzle_speed_cms, 0);
  const speedCms = rawSpeed > 0 ? rawSpeed : 0;
  const rawBands = Array.isArray(def.bands) ? def.bands : [];

  const bands: WeaponBandPreview[] = rawBands.map((b, idx) => {
    const bo = asRecord(b);
    const maxRangeCm = finiteNum(bo.max_range_cm, 0);
    const dispersionMrad = finiteNum(bo.dispersion_mrad, 0);
    const maxRangeM = maxRangeCm / 100;
    const dispersionRadiusM = (maxRangeM * dispersionMrad) / 1000;
    const flightTimeS = speedCms > 0 ? maxRangeCm / speedCms : 0;
    return {
      bandIndex: idx + 1,
      maxRangeM,
      dispersionMrad,
      dispersionRadiusM: Number(dispersionRadiusM.toFixed(2)),
      flightTimeS: Number(flightTimeS.toFixed(2)),
    };
  });

  const maxRangeM = bands.length > 0 ? (bands[bands.length - 1]?.maxRangeM ?? 0) : 0;
  const cyclesPerMinute = 60_000 / cycleMs;
  const roundsPerMinute = Number((cyclesPerMinute * burst).toFixed(1));
  const heatPerMinute = Number((cyclesPerMinute * heatPerShot).toFixed(1));
  return { maxRangeM, roundsPerMinute, heatPerMinute, bands };
}

/** Compute SVG geometry for a 1-sigma weapon dispersion cone across range bands. */
export function computeDispersionConeGeometry(
  summary: WeaponBallisticsSummary,
  width = 460,
  height = 140,
): DispersionConeGeometry {
  const padL = 34;
  const padR = 24;
  const padY = 18;
  const plotW = Math.max(40, width - padL - padR);
  const midY = height / 2;
  const halfH = Math.max(12, height / 2 - padY);
  const maxRange = Math.max(100, summary.maxRangeM);
  const maxDisp = Math.max(
    1,
    ...summary.bands.map((b) => b.dispersionRadiusM),
  );

  const upperPts: Array<[number, number]> = [[padL, midY]];
  const lowerPts: Array<[number, number]> = [[padL, midY]];
  const ticks: DispersionConeGeometry["ticks"] = [];

  for (const b of summary.bands) {
    const x = padL + (b.maxRangeM / maxRange) * plotW;
    const dy = (b.dispersionRadiusM / maxDisp) * halfH;
    const upperY = Number((midY - dy).toFixed(1));
    const lowerY = Number((midY + dy).toFixed(1));
    const xFixed = Number(x.toFixed(1));
    upperPts.push([xFixed, upperY]);
    lowerPts.push([xFixed, lowerY]);
    ticks.push({
      bandIndex: b.bandIndex,
      x: xFixed,
      upperY,
      lowerY,
      maxRangeM: b.maxRangeM,
      dispersionRadiusM: b.dispersionRadiusM,
      hitProbPct: computeCircularHitProbPct(b.dispersionRadiusM),
    });
  }

  const fmt = (pts: Array<[number, number]>) =>
    pts.map(([x, y]) => `${x},${y}`).join(" ");
  const polygonPts = [...upperPts, ...lowerPts.slice().reverse()];

  return {
    upperPath: fmt(upperPts),
    lowerPath: fmt(lowerPts),
    conePolygon: fmt(polygonPts),
    maxDispersionM: Number(maxDisp.toFixed(2)),
    ticks,
  };
}

/** Compute sensor sight detection profile across terrain classes or ECM jamming bubble stats. */
export function computeSensorProfile(sensorDef: JsonValue): SensorProfileSummary {
  const def = asRecord(sensorDef);
  const maxRangeCells = typeof def.max_range_cells === "number" ? def.max_range_cells : 0;
  const shareRangeCells = typeof def.share_range_cells === "number" ? def.share_range_cells : 0;
  const maxAttenuation = typeof def.max_attenuation === "number" ? def.max_attenuation : 0;
  const classifyAfterMs = typeof def.classify_after_ms === "number" ? def.classify_after_ms : 0;
  const jamming = asRecord(def.jamming);
  const hasJamming =
    typeof jamming.radius_cells === "number" && jamming.radius_cells > 0;
  const maxRangeM = maxRangeCells * 10;
  const shareRangeM = shareRangeCells * 10;
  const jammingRadiusM = hasJamming ? Number(jamming.radius_cells) * 10 : 0;
  const jammingAttenuation = hasJamming ? Number(jamming.attenuation_cost ?? 0) : 0;
  const jammingSignaturePct = hasJamming
    ? Math.round((Number(jamming.signature_permille ?? 1000) / 1000) * 100)
    : 100;

  const rawSig = Array.isArray(def.signature) ? def.signature : [];
  const terrainPoints: SensorTerrainPoint[] = rawSig.map((row) => {
    const r = asRecord(row);
    const movingPermille = Number(r.moving_permille ?? 1000);
    const stoppedPermille = Number(r.stopped_permille ?? 1000);
    return {
      terrain: String(r.class ?? "ground"),
      movingPermille,
      stoppedPermille,
      movingRangeM: Math.round((maxRangeM * movingPermille) / 1000),
      stoppedRangeM: Math.round((maxRangeM * stoppedPermille) / 1000),
    };
  });

  return {
    isJammer: hasJamming && terrainPoints.length === 0,
    maxRangeM,
    shareRangeM,
    maxAttenuation,
    classifyAfterS: Number((classifyAfterMs / 1000).toFixed(1)),
    seesWrecks: Boolean(def.sees_wrecks),
    jammingRadiusM,
    jammingAttenuation,
    jammingSignaturePct,
    terrainPoints,
  };
}

/** Extract family metadata and tactical headline from a `space_mount` entry def. */
export function parseSpaceMountSummary(mountDef: JsonValue): SpaceMountSummary {
  const def = asRecord(mountDef);
  const family = asRecord(def.family);
  if (family.tubes && typeof family.tubes === "object") {
    const p = asRecord(family.tubes);
    const salvo = Number(p.salvo ?? 1);
    const dmg = Number(p.warhead_damage ?? 0);
    const reloadS = (Number(p.reload_ms ?? 8000) / 1000).toFixed(1);
    const dvKms = (Number(p.dv_mps ?? 0) / 1000).toFixed(1);
    const accelG = (Number(p.accel_mps2 ?? 0) / 9.81).toFixed(1);
    return {
      familyKind: "tubes",
      params: p,
      headline: `Salvo ${salvo} × ${dmg} dmg (${salvo * dmg} alpha) · Reload ${reloadS} s`,
      secondary: `Torpedo envelope: ${dvKms} km/s delta-V @ ${accelG} g`,
    };
  }
  if (family.laser && typeof family.laser === "object") {
    const p = asRecord(family.laser);
    const baseDmg = Number(p.base_damage ?? 0);
    const halfKm = (Number(p.falloff_half_m ?? 25000) / 1000).toFixed(0);
    const maxKm = (Number(p.max_range_m ?? 100000) / 1000).toFixed(0);
    const defKm = (Number(p.defence_range_m ?? 45000) / 1000).toFixed(0);
    return {
      familyKind: "laser",
      params: p,
      headline: `${baseDmg} close dmg · 50% falloff @ ${halfKm} km · Max ${maxKm} km`,
      secondary: `Missile defense envelope ${defKm} km · Heat ${Number(p.heat_per_shot_permille ?? 0)} permille/shot`,
    };
  }
  if (family.spinal && typeof family.spinal === "object") {
    const p = asRecord(family.spinal);
    const muzzleKms = (Number(p.muzzle_mps ?? 12000) / 1000).toFixed(1);
    const maxM = Number(p.max_range_m ?? 250000);
    const muzzleMps = Math.max(1, Number(p.muzzle_mps ?? 12000));
    const maxFlightS = (maxM / muzzleMps).toFixed(1);
    const cycleS = (Number(p.cycle_ms ?? 6000) / 1000).toFixed(1);
    return {
      familyKind: "spinal",
      params: p,
      headline: `${Number(p.round_damage ?? 0)} dmg @ ${muzzleKms} km/s · Cycle ${cycleS} s`,
      secondary: `Max range ${(maxM / 1000).toFixed(0)} km (flight ${maxFlightS} s) · Heat ${Number(p.heat_per_shot_permille ?? 0)} permille`,
    };
  }
  if (family.point_defence && typeof family.point_defence === "object") {
    const p = asRecord(family.point_defence);
    const cycleMs = Math.max(100, Number(p.cycle_ms ?? 500));
    const dmgBurst = Number(p.damage_per_burst ?? 50);
    const dps = Math.round((1000 / cycleMs) * dmgBurst);
    const envKm = (Number(p.envelope_m ?? 4000) / 1000).toFixed(1);
    return {
      familyKind: "point_defence",
      params: p,
      headline: `${dmgBurst} dmg / ${cycleMs} ms burst (${dps} DPS) · Envelope ${envKm} km`,
      secondary: `${Number(p.burst_rounds ?? 50)} rounds/burst · Stops 100-integrity torpedo in ${Math.ceil(100 / Math.max(1, dmgBurst))} bursts`,
    };
  }
  return {
    familyKind: "unknown",
    params: {},
    headline: "Custom mount family",
    secondary: "",
  };
}

/**
 * Compute Bill-of-Materials input cost, output market value, gross margin, and
 * value added per work unit for an industry `recipe` entry using `catalog.goods`.
 */
export function computeRecipeEconomics(
  recipeDef: JsonValue,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
): RecipeEconomicsSummary {
  const def = asRecord(recipeDef);
  const priceMap = new Map<string, number>();
  for (const g of goodsCatalog) {
    priceMap.set(g.id, finiteNum(g.reference_major, 0));
  }

  const unknownCommodities: string[] = [];
  const mapLines = (raw: unknown): RecipeLineCost[] => {
    const arr = Array.isArray(raw) ? raw : [];
    return arr.map((item) => {
      const o = asRecord(item);
      const commodity = typeof o.commodity === "string" ? o.commodity : "";
      const units = finiteNum(o.units, 0);
      const known = priceMap.has(commodity);
      if (!known && commodity && !unknownCommodities.includes(commodity)) {
        unknownCommodities.push(commodity);
      }
      const unitPriceCr = known ? (priceMap.get(commodity) ?? 0) : 0;
      return {
        commodity,
        units,
        unitPriceCr,
        lineTotalCr: Number((units * unitPriceCr).toFixed(2)),
        known,
      };
    });
  };

  const inputs = mapLines(def.inputs);
  const outputs = mapLines(def.outputs);
  const inputCostCr = Number(
    inputs.reduce((sum, l) => sum + l.lineTotalCr, 0).toFixed(2),
  );
  const outputValueCr = Number(
    outputs.reduce((sum, l) => sum + l.lineTotalCr, 0).toFixed(2),
  );
  const grossMarginCr = Number((outputValueCr - inputCostCr).toFixed(2));
  const marginPct =
    inputCostCr > 0
      ? Number(((grossMarginCr / inputCostCr) * 100).toFixed(1))
      : outputValueCr > 0
        ? 100
        : 0;
  const workUnits = Math.max(1, finiteNum(def.work_units, 1));
  const valuePerWorkUnitCr = Number((grossMarginCr / workUnits).toFixed(1));

  return {
    inputs,
    outputs,
    inputCostCr,
    outputValueCr,
    grossMarginCr,
    marginPct,
    workUnits,
    valuePerWorkUnitCr,
    unknownCommodities,
  };
}

/** Compute human-readable credit and IC-hour schedule from `market/workshop_tariff.json`. */
export function computeWorkshopTariffPreview(doc: JsonValue): WorkshopTariffPreview {
  const root = asRecord(doc);
  const t = asRecord(root.tariff);
  const repairPointCr = Number(t.cost_per_structural_point_repair ?? 100) / 100;
  const repairPointSec = Number(t.duration_ic_per_structural_point_repair ?? 36);
  const reconstructSectionCr = Number(t.base_cost_reconstruct_section ?? 80000) / 100;
  const reconstructSectionHours = Number(
    (Number(t.base_duration_ic_reconstruct_section ?? 28800) / 3600).toFixed(2),
  );
  const repairComponentCr = Number(t.cost_repair_component ?? 20000) / 100;
  const repairComponentHours = Number(
    (Number(t.duration_ic_repair_component ?? 7200) / 3600).toFixed(2),
  );
  const replaceComponentCr = Number(t.labor_cost_replace_component ?? 40000) / 100;
  const replaceComponentHours = Number(
    (Number(t.duration_ic_replace_component ?? 14400) / 3600).toFixed(2),
  );
  const ammoRoundCr = Number(t.cost_per_ammo_round ?? 25) / 100;
  const rearmHours = Number(
    (Number(t.duration_ic_rearm_component ?? 1800) / 3600).toFixed(2),
  );
  const minMult = Number(t.min_multiplier_permille ?? 500) / 1000;
  const maxMult = Number(t.max_multiplier_permille ?? 2000) / 1000;
  const refitMinCr = Number((replaceComponentCr * minMult).toFixed(2));
  const refitMaxCr = Number((replaceComponentCr * maxMult).toFixed(2));

  return {
    repairPointCr,
    repairPointSec,
    reconstructSectionCr,
    reconstructSectionHours,
    repairComponentCr,
    repairComponentHours,
    replaceComponentCr,
    replaceComponentHours,
    ammoRoundCr,
    rearmHours,
    minMult,
    maxMult,
    refitMinCr,
    refitMaxCr,
    exceedsBayCeiling: refitMaxCr > 1000,
  };
}

/** Extract summary metrics for a standalone mining tool JSON (`tools/*.json`). */
export function computeToolRoleSummary(doc: JsonValue): ToolRoleSummary {
  const root = asRecord(doc);
  const role = asRecord(root.role);
  if (role.drill && typeof role.drill === "object") {
    const p = asRecord(role.drill);
    const cycleMin = Number((Number(p.cycle_s ?? 1800) / 60).toFixed(1));
    const yieldObj = asRecord(p.yield_t);
    const richPerHr = Number(
      (((Number(yieldObj.rich ?? 3) * 3600) / Math.max(60, Number(p.cycle_s ?? 1800)))).toFixed(2),
    );
    return {
      roleKind: "drill",
      params: p,
      highlights: [
        `Cycle: ${cycleMin} min · Draw: ${Number(p.energy_cu ?? 0)} cu · Rock factor: ${Number(p.rock_factor ?? 1)}`,
        `Yield (lean/fair/rich): ${Number(yieldObj.lean ?? 0)} / ${Number(yieldObj.fair ?? 0)} / ${Number(yieldObj.rich ?? 0)} t (${richPerHr} t/hr rich)`,
      ],
    };
  }
  if (role.battery && typeof role.battery === "object") {
    const p = asRecord(role.battery);
    const cap = Number(p.capacity_cu ?? 100000);
    const reserve = Math.round((cap * Number(p.reserve_permille ?? 50)) / 1000);
    const usable = Math.max(0, cap - reserve);
    const regolithCostPerKm = Number(p.drive_cu_per_nominal_cell ?? 15) * 1.5 * 100;
    const maxKm = regolithCostPerKm > 0 ? Number((usable / regolithCostPerKm).toFixed(1)) : 0;
    const rechargeHours = Number(
      (cap / Math.max(1, Number(p.bay_recharge_cu_per_ic_hour ?? 50000))).toFixed(2),
    );
    return {
      roleKind: "battery",
      params: p,
      highlights: [
        `Usable charge: ${usable.toLocaleString()} cu (reserve ${reserve.toLocaleString()} cu) · Full bay charge: ${rechargeHours} IC hr`,
        `Regolith range: ~${maxKm} km (${Math.round(regolithCostPerKm)} cu/km) · ~${Math.floor(usable / 2000)} drill cycles`,
      ],
    };
  }
  if (role.scanner && typeof role.scanner === "object") {
    const p = asRecord(role.scanner);
    const scanSide = Number(p.scan_radius_cells ?? 48) * 2 + 1;
    const soundSide = Number(p.sound_radius_cells ?? 16) * 2 + 1;
    return {
      roleKind: "scanner",
      params: p,
      highlights: [
        `Surface scan: ${scanSide}×${scanSide} cells (${Number(p.scan_s ?? 600) / 60} min, ${Number(p.scan_cu ?? 1000)} cu)`,
        `Deep sounding: ${soundSide}×${soundSide} cells (${Number(p.sound_s ?? 1200) / 60} min, ${Number(p.sound_cu ?? 2000)} cu)`,
      ],
    };
  }
  return { roleKind: "unknown", params: {}, highlights: [] };
}

/**
 * Compute how many units of a good fit in the standard Dray (`100 t / 120 m³`, `stow.bulk`)
 * and the Dray-P (`86 t / 103.2 m³`, `stow.bulk` + `stow.ore`) and whether the good
 * weighs out or cubes out first.
 */
export function computeHoldStowage(
  massKg: number,
  volumeL: number,
  stowage: string,
): HoldStowageSummary {
  const safeMass = Number.isFinite(massKg) ? Math.max(1, massKg) : 1;
  const safeVol = Number.isFinite(volumeL) ? Math.max(1, volumeL) : 1;

  if (stowage === "stow.propellant" || stowage === "stow.provisions") {
    return {
      drayMaxUnits: stowage === "stow.propellant" ? 80 : 120,
      drayLimitingFactor: "tank/locker",
      drayPMaxUnits: stowage === "stow.propellant" ? 80 : 120,
      drayPLimitingFactor: "tank/locker",
    };
  }

  const drayByMass = Math.floor(DRAY_HOLD.massKg / safeMass);
  const drayByVol = Math.floor(DRAY_HOLD.volumeL / safeVol);
  const drayCompatible = stowage === "stow.bulk";
  const drayMaxUnits = drayCompatible ? Math.min(drayByMass, drayByVol) : 0;
  const drayLimitingFactor = !drayCompatible
    ? "incompatible hold"
    : drayByMass <= drayByVol
      ? "mass (weighs out)"
      : "volume (cubes out)";

  const drayPByMass = Math.floor(DRAY_P_HOLD.massKg / safeMass);
  const drayPByVol = Math.floor(DRAY_P_HOLD.volumeL / safeVol);
  const drayPMaxUnits = Math.min(drayPByMass, drayPByVol);
  const drayPLimitingFactor =
    drayPByMass <= drayPByVol ? "mass (weighs out)" : "volume (cubes out)";

  return {
    drayMaxUnits,
    drayLimitingFactor,
    drayPMaxUnits,
    drayPLimitingFactor,
  };
}

/** Update a single entry's `def` inside a `rules_definition` pack document. */
export function updateRulesPackEntryDef(
  doc: JsonValue,
  entryId: string,
  nextDef: JsonValue,
): JsonValue {
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const existing = asRecord(entries[entryId]);
  entries[entryId] = {
    ...existing,
    def: nextDef,
  };
  clone.entries = entries;
  return clone as JsonValue;
}

/** Update a single weapon range band (`max_range_cm`, `dispersion_mrad`). */
export function updateWeaponBand(
  doc: JsonValue,
  entryId: string,
  bandIdx: number,
  patch: { max_range_cm?: number; dispersion_mrad?: number },
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawBands = Array.isArray(asRecord(rawDef).bands) ? (asRecord(rawDef).bands as unknown[]) : [];
  if (bandIdx < 0 || bandIdx >= rawBands.length) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const bands = Array.isArray(def.bands) ? [...def.bands] : [];
  const nextBand = { ...asRecord(bands[bandIdx]) };
  if (patch.max_range_cm !== undefined && Number.isFinite(patch.max_range_cm)) {
    nextBand.max_range_cm = Math.max(1, Math.min(10_000_000, Math.round(patch.max_range_cm)));
  }
  if (patch.dispersion_mrad !== undefined && Number.isFinite(patch.dispersion_mrad)) {
    nextBand.dispersion_mrad = Math.max(1, Math.min(10_000, Math.round(patch.dispersion_mrad)));
  }
  bands[bandIdx] = nextBand;
  entries[entryId] = { ...entry, def: { ...def, bands } };
  clone.entries = entries;
  return clone as JsonValue;
}

/** Append a new range band to a weapon entry (up to loader cap of 8 bands). */
export function addWeaponBand(doc: JsonValue, entryId: string): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawBands = Array.isArray(asRecord(rawDef).bands) ? (asRecord(rawDef).bands as unknown[]) : [];
  if (rawBands.length >= 8) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const bands = Array.isArray(def.bands) ? [...def.bands] : [];
  const prev = bands.length > 0 ? asRecord(bands[bands.length - 1]) : null;
  const prevRange = prev ? finiteNum(prev.max_range_cm, 100000) : 0;
  if (prevRange >= 10_000_000) return doc;
  const nextRangeCm = Math.min(10_000_000, prev ? prevRange + 100000 : 100000);
  const nextDisp = Math.max(1, Math.min(10_000, Math.round(prev ? finiteNum(prev.dispersion_mrad, 3) + 3 : 3)));
  bands.push({ max_range_cm: nextRangeCm, dispersion_mrad: nextDisp });
  entries[entryId] = { ...entry, def: { ...def, bands } };
  clone.entries = entries;
  return clone as JsonValue;
}

/** Remove a range band from a weapon entry (keeps at least 1 band). */
export function removeWeaponBand(
  doc: JsonValue,
  entryId: string,
  bandIdx: number,
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawBands = Array.isArray(asRecord(rawDef).bands) ? (asRecord(rawDef).bands as unknown[]) : [];
  if (rawBands.length <= 1 || bandIdx < 0 || bandIdx >= rawBands.length) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const bands = Array.isArray(def.bands) ? [...def.bands] : [];
  bands.splice(bandIdx, 1);
  entries[entryId] = { ...entry, def: { ...def, bands } };
  clone.entries = entries;
  return clone as JsonValue;
}

/** Patch a `space_mount` family block (`tubes`, `laser`, `spinal`, `point_defence`). */
export function updateSpaceMountFamily(
  doc: JsonValue,
  entryId: string,
  familyKind: SpaceMountFamilyKind,
  patch: Record<string, unknown>,
): JsonValue {
  if (familyKind === "unknown" || !hasObjectEntry(doc, entryId)) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const family = asRecord(def.family);
  const current = asRecord(family[familyKind]);
  entries[entryId] = {
    ...entry,
    def: {
      ...def,
      family: {
        ...family,
        [familyKind]: { ...current, ...patch },
      },
    },
  };
  clone.entries = entries;
  return clone as JsonValue;
}

/** True when a `space_mount` row ID refers to a laser mount (which uses `modes`/`mode`, never `magazine`). */
export function isLaserSpaceMountId(mountId: string): boolean {
  return mountId.toLowerCase().includes("laser");
}

/** Loader magazine cap for a `space_mount` row ID (`null` for lasers). */
export function spaceMountMagazineCap(mountId: string): number | null {
  if (isLaserSpaceMountId(mountId)) return null;
  const lower = mountId.toLowerCase();
  if (lower.includes("pd") || lower.includes("rotary") || lower.includes("point_defence")) {
    return 1_000_000;
  }
  return 60_000;
}

/** Sensible default magazine size when switching a space fit mount to a non-laser family. */
export function defaultSpaceMountMagazine(mountId: string): number {
  const lower = mountId.toLowerCase();
  if (lower.includes("pd") || lower.includes("rotary") || lower.includes("point_defence")) return 2000;
  if (lower.includes("tube")) return 12;
  return 40;
}

/** Bring one slot within `SpaceFitDef::check_against` (`crates/tacsim/src/definitions/space_mount.rs`). */
export function sanitizeSpaceFitMount(
  mountObj: Record<string, unknown>,
  otherIds: ReadonlySet<string>,
): Record<string, unknown> {
  const out: Record<string, unknown> = { ...mountObj };
  const rawId = typeof out.id === "string" ? out.id.trim() : "";
  if (!rawId || otherIds.has(rawId)) {
    out.id = nextUniqueMountId(otherIds, rawId || "mount");
  } else {
    out.id = rawId;
  }
  const mountId = typeof out.mount === "string" ? out.mount.trim() : "tacsim.space_mount.rotary_pd";
  out.mount = mountId;

  if (isLaserSpaceMountId(mountId)) {
    delete out.magazine;
    const rawModes = Array.isArray(out.modes)
      ? out.modes.filter((m): m is string => m === "offence" || m === "defence")
      : [];
    const uniqueModes = [...new Set(rawModes)];
    const modes = uniqueModes.length > 0 ? uniqueModes : ["offence", "defence"];
    out.modes = modes;
    const curMode = typeof out.mode === "string" ? out.mode : "";
    out.mode = modes.includes(curMode) ? curMode : modes[0]!;
  } else {
    delete out.modes;
    delete out.mode;
    const cap = spaceMountMagazineCap(mountId) ?? 60_000;
    const rawMag = typeof out.magazine === "number" && Number.isFinite(out.magazine)
      ? out.magazine
      : defaultSpaceMountMagazine(mountId);
    out.magazine = Math.max(0, Math.min(cap, Math.round(rawMag)));
  }
  return out;
}

/** Add, patch, or remove a mount slot inside a `space_fit` entry. */
export function addSpaceFitMount(
  doc: JsonValue,
  entryId: string,
  mountSpec: { id: string; mount: string; magazine?: number; modes?: string[]; mode?: string },
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawMounts = Array.isArray(asRecord(rawDef).mounts) ? (asRecord(rawDef).mounts as unknown[]) : [];
  if (rawMounts.length >= 16) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const mounts = Array.isArray(def.mounts) ? [...def.mounts] : [];
  const otherIds = new Set(mounts.map((m) => String(asRecord(m).id ?? "")));
  mounts.push(sanitizeSpaceFitMount({ ...mountSpec }, otherIds));
  entries[entryId] = { ...entry, def: { ...def, mounts } };
  clone.entries = entries;
  return clone as JsonValue;
}

export function updateSpaceFitMount(
  doc: JsonValue,
  entryId: string,
  mountIndex: number,
  patch: Record<string, unknown>,
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawMounts = Array.isArray(asRecord(rawDef).mounts) ? (asRecord(rawDef).mounts as unknown[]) : [];
  if (mountIndex < 0 || mountIndex >= rawMounts.length) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const mounts = Array.isArray(def.mounts) ? [...def.mounts] : [];
  const otherIds = new Set(
    mounts
      .filter((_, idx) => idx !== mountIndex)
      .map((m) => String(asRecord(m).id ?? "")),
  );
  const merged = { ...asRecord(mounts[mountIndex]), ...patch };
  mounts[mountIndex] = sanitizeSpaceFitMount(merged, otherIds);
  entries[entryId] = { ...entry, def: { ...def, mounts } };
  clone.entries = entries;
  return clone as JsonValue;
}

export function removeSpaceFitMount(
  doc: JsonValue,
  entryId: string,
  mountIndex: number,
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawMounts = Array.isArray(asRecord(rawDef).mounts) ? (asRecord(rawDef).mounts as unknown[]) : [];
  if (mountIndex < 0 || mountIndex >= rawMounts.length) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const mounts = Array.isArray(def.mounts) ? [...def.mounts] : [];
  mounts.splice(mountIndex, 1);
  entries[entryId] = { ...entry, def: { ...def, mounts } };
  clone.entries = entries;
  return clone as JsonValue;
}

/** Update an input or output line in an industry `recipe` entry. */
export function updateRecipeLine(
  doc: JsonValue,
  entryId: string,
  side: "inputs" | "outputs",
  lineIndex: number,
  patch: { commodity?: string; units?: number },
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawLines = Array.isArray(asRecord(rawDef)[side]) ? (asRecord(rawDef)[side] as unknown[]) : [];
  if (lineIndex < 0 || lineIndex >= rawLines.length) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const lines = Array.isArray(def[side]) ? [...(def[side] as unknown[])] : [];
  lines[lineIndex] = { ...asRecord(lines[lineIndex]), ...patch };
  entries[entryId] = { ...entry, def: { ...def, [side]: lines } };
  clone.entries = entries;
  return clone as JsonValue;
}

export function addRecipeLine(
  doc: JsonValue,
  entryId: string,
  side: "inputs" | "outputs",
  commodity: string,
  units = 1,
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const lines = Array.isArray(def[side]) ? [...(def[side] as unknown[])] : [];
  lines.push({ commodity, units: Math.max(1, finiteNum(units, 1)) });
  entries[entryId] = { ...entry, def: { ...def, [side]: lines } };
  clone.entries = entries;
  return clone as JsonValue;
}

export function removeRecipeLine(
  doc: JsonValue,
  entryId: string,
  side: "inputs" | "outputs",
  lineIndex: number,
): JsonValue {
  if (!hasObjectEntry(doc, entryId)) return doc;
  const rawDef = asRecord(asRecord(asRecord(doc).entries)[entryId]).def;
  const rawLines = Array.isArray(asRecord(rawDef)[side]) ? (asRecord(rawDef)[side] as unknown[]) : [];
  if (lineIndex < 0 || lineIndex >= rawLines.length) return doc;
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  const def = asRecord(entry.def);
  const lines = Array.isArray(def[side]) ? [...(def[side] as unknown[])] : [];
  lines.splice(lineIndex, 1);
  entries[entryId] = { ...entry, def: { ...def, [side]: lines } };
  clone.entries = entries;
  return clone as JsonValue;
}

/** Patch a field in `market/workshop_tariff.json`. */
export function updateWorkshopTariff(
  doc: JsonValue,
  patch: Record<string, number>,
): JsonValue {
  const clone = cloneObj(doc);
  const tariff = asRecord(clone.tariff);
  clone.tariff = { ...tariff, ...patch };
  return clone as JsonValue;
}

/** Patch logistics fields on a cab template inside `industry/cab_templates.json`. */
export function updateCabTemplateLogistics(
  doc: JsonValue,
  templateKey: string,
  patch: { berths?: number; occupant_allowance_kg?: number; payload_ceiling_kg?: number },
): JsonValue {
  const rawTemplates = asRecord(asRecord(doc).templates);
  const rawTmpl = rawTemplates[templateKey];
  if (!rawTmpl || typeof rawTmpl !== "object" || Array.isArray(rawTmpl)) return doc;
  const clone = cloneObj(doc);
  const templates = asRecord(clone.templates);
  const tmpl = asRecord(templates[templateKey]);
  const logi = asRecord(tmpl.logistics);
  templates[templateKey] = {
    ...tmpl,
    logistics: { ...logi, ...patch },
  };
  clone.templates = templates;
  return clone as JsonValue;
}

/** Toggle a unit ID inside a cab template's `applies[]` list. */
export function toggleCabTemplateUnit(
  doc: JsonValue,
  templateKey: string,
  unitId: string,
): JsonValue {
  const rawTemplates = asRecord(asRecord(doc).templates);
  const rawTmpl = rawTemplates[templateKey];
  if (!rawTmpl || typeof rawTmpl !== "object" || Array.isArray(rawTmpl)) return doc;
  const clone = cloneObj(doc);
  const templates = asRecord(clone.templates);
  const tmpl = asRecord(templates[templateKey]);
  const applies = Array.isArray(tmpl.applies) ? [...(tmpl.applies as string[])] : [];
  const idx = applies.indexOf(unitId);
  if (idx >= 0) applies.splice(idx, 1);
  else applies.push(unitId);
  templates[templateKey] = { ...tmpl, applies };
  clone.templates = templates;
  return clone as JsonValue;
}

/** Patch a numeric parameter inside a mining tool's `role.<roleKey>` object. */
export function updateToolRoleParams(
  doc: JsonValue,
  roleKey: string,
  patch: Record<string, unknown>,
): JsonValue {
  const clone = cloneObj(doc);
  const role = asRecord(clone.role);
  const inner = asRecord(role[roleKey]);
  clone.role = {
    ...role,
    [roleKey]: { ...inner, ...patch },
  };
  return clone as JsonValue;
}

/** Generate a collision-free key/ID derived from `baseKey` and `suffix`. */
export function nextUniqueCatalogKey(
  existingKeys: Iterable<string>,
  baseKey: string,
  suffix = "_copy",
): string {
  const existing = new Set(existingKeys);
  const cleanBase = baseKey.trim() || "entry";
  const first = `${cleanBase}${suffix}`;
  if (!existing.has(first)) return first;
  let n = 2;
  while (existing.has(`${first}_${n}`)) n += 1;
  return `${first}_${n}`;
}

/** Generate a collision-free 1-based mount ID such as `mount_1`, `pdc_2`. */
export function nextUniqueMountId(
  existingIds: Iterable<string>,
  prefix = "mount",
): string {
  const existing = new Set(existingIds);
  const cleanPrefix = prefix.trim() || "mount";
  let n = 1;
  while (existing.has(`${cleanPrefix}_${n}`)) n += 1;
  return `${cleanPrefix}_${n}`;
}

/** Duplicate an entry inside a `rules_definition` pack with a collision-free ID. */
export function duplicateRulesPackEntry(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; entryId: string } {
  if (!hasObjectEntry(doc, entryId)) return { doc, entryId: "" };
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  const newId = nextUniqueCatalogKey(Object.keys(entries), entryId, "_copy");
  const clonedEntry = JSON.parse(JSON.stringify(entries[entryId])) as Record<string, unknown>;
  const def = clonedEntry.def;
  if (def && typeof def === "object" && !Array.isArray(def)) {
    const defObj = def as Record<string, unknown>;
    if (typeof defObj.label === "string" && defObj.label.trim().length > 0) {
      defObj.label = `${defObj.label.trim()} (Copy)`;
    }
  }
  entries[newId] = clonedEntry;
  clone.entries = entries;
  return { doc: clone as JsonValue, entryId: newId };
}

/** Remove an entry from a `rules_definition` pack (preserves at least 1 entry). */
export function removeRulesPackEntry(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; removed: boolean; nextEntryId: string } {
  if (!hasObjectEntry(doc, entryId)) return { doc, removed: false, nextEntryId: "" };
  const rawEntries = asRecord(asRecord(doc).entries);
  const keys = Object.keys(rawEntries);
  if (keys.length <= 1) return { doc, removed: false, nextEntryId: entryId };
  const idx = keys.indexOf(entryId);
  const clone = cloneObj(doc);
  const entries = asRecord(clone.entries);
  delete entries[entryId];
  clone.entries = entries;
  const remaining = Object.keys(entries);
  const nextEntryId = remaining[Math.min(idx, remaining.length - 1)] ?? "";
  return { doc: clone as JsonValue, removed: true, nextEntryId };
}

/** Duplicate a good row inside `market/goods.json` with a collision-free ID. */
export function duplicateGoodRow(
  doc: JsonValue,
  goodId: string,
): { doc: JsonValue; goodId: string } {
  const root = asRecord(doc);
  const rawGoods = Array.isArray(root.goods) ? root.goods : null;
  if (!rawGoods) return { doc, goodId: "" };
  const idx = rawGoods.findIndex((item) => asRecord(item).id === goodId);
  if (idx < 0) return { doc, goodId: "" };
  const existingIds = rawGoods.map((item) => String(asRecord(item).id ?? ""));
  const newId = nextUniqueCatalogKey(existingIds, goodId, "_copy");
  const clone = cloneObj(doc);
  const goods = Array.isArray(clone.goods) ? [...clone.goods] : [];
  const clonedRow = JSON.parse(JSON.stringify(goods[idx])) as Record<string, unknown>;
  clonedRow.id = newId;
  if (typeof clonedRow.label === "string" && clonedRow.label.trim().length > 0) {
    clonedRow.label = `${clonedRow.label.trim()} (Copy)`;
  }
  goods.splice(idx + 1, 0, clonedRow);
  clone.goods = goods;
  return { doc: clone as JsonValue, goodId: newId };
}

/** Remove a good row from `market/goods.json` (preserves at least 1 good). */
export function removeGoodRow(
  doc: JsonValue,
  goodId: string,
): { doc: JsonValue; removed: boolean; nextGoodId: string } {
  const root = asRecord(doc);
  const rawGoods = Array.isArray(root.goods) ? root.goods : null;
  if (!rawGoods) return { doc, removed: false, nextGoodId: "" };
  const idx = rawGoods.findIndex((item) => asRecord(item).id === goodId);
  if (idx < 0) return { doc, removed: false, nextGoodId: "" };
  if (rawGoods.length <= 1) return { doc, removed: false, nextGoodId: goodId };
  const clone = cloneObj(doc);
  const goods = Array.isArray(clone.goods) ? [...clone.goods] : [];
  goods.splice(idx, 1);
  clone.goods = goods;
  const nextRow = goods[Math.min(idx, goods.length - 1)];
  const nextGoodId = String(asRecord(nextRow).id ?? "");
  return { doc: clone as JsonValue, removed: true, nextGoodId };
}

/** Duplicate a cab template inside `industry/cab_templates.json` (clears `applies` to avoid unit conflicts). */
export function duplicateCabTemplate(
  doc: JsonValue,
  templateKey: string,
): { doc: JsonValue; templateKey: string } {
  const rawTemplates = asRecord(asRecord(doc).templates);
  const rawTmpl = rawTemplates[templateKey];
  if (!rawTmpl || typeof rawTmpl !== "object" || Array.isArray(rawTmpl)) {
    return { doc, templateKey: "" };
  }
  const newKey = nextUniqueCatalogKey(Object.keys(rawTemplates), templateKey, "_copy");
  const clone = cloneObj(doc);
  const templates = asRecord(clone.templates);
  const clonedTmpl = JSON.parse(JSON.stringify(templates[templateKey])) as Record<string, unknown>;
  clonedTmpl.applies = [];
  templates[newKey] = clonedTmpl;
  clone.templates = templates;
  return { doc: clone as JsonValue, templateKey: newKey };
}

/** Remove a cab template from `industry/cab_templates.json` (preserves at least 1 template). */
export function removeCabTemplate(
  doc: JsonValue,
  templateKey: string,
): { doc: JsonValue; removed: boolean; nextTemplateKey: string } {
  const rawTemplates = asRecord(asRecord(doc).templates);
  const rawTmpl = rawTemplates[templateKey];
  if (!rawTmpl || typeof rawTmpl !== "object" || Array.isArray(rawTmpl)) {
    return { doc, removed: false, nextTemplateKey: "" };
  }
  const keys = Object.keys(rawTemplates);
  if (keys.length <= 1) return { doc, removed: false, nextTemplateKey: templateKey };
  const idx = keys.indexOf(templateKey);
  const clone = cloneObj(doc);
  const templates = asRecord(clone.templates);
  delete templates[templateKey];
  clone.templates = templates;
  const remaining = Object.keys(templates);
  const nextTemplateKey = remaining[Math.min(idx, remaining.length - 1)] ?? "";
  return { doc: clone as JsonValue, removed: true, nextTemplateKey };
}

/** Update a single good row inside `market/goods.json`. */
export function updateGoodRow(
  doc: JsonValue,
  goodId: string,
  patch: Record<string, unknown>,
): JsonValue {
  const clone = cloneObj(doc);
  const goods = Array.isArray(clone.goods) ? clone.goods : [];
  clone.goods = goods.map((item) => {
    const g = asRecord(item);
    if (g.id !== goodId) return item;
    return { ...g, ...patch };
  });
  return clone as JsonValue;
}
