// Goods Catalog Mass Density, Stowage Distribution & Full-Hold Economy Auditor
// for `market/goods.json` (Content Studio PR 45).
import type { JsonValue } from "../proto";
import { computeHoldStowage } from "./catalog-editor";

export interface GoodEconomyRow {
  id: string;
  label: string;
  stowage: string;
  goodClass: string;
  massKg: number;
  volumeL: number;
  referenceMajor: number;
  bulkDensityKgPerL: number;
  crPerTonne: number;
  drayMaxUnits: number;
  drayHoldValueCr: number;
  limitingFactor: string;
}

export interface StowageBucketSummary {
  stowage: string;
  count: number;
  avgCrPerTonne: number;
}

export interface GoodsAuditFinding {
  severity: "error" | "warning";
  code: string;
  goodId: string;
  message: string;
}

export interface GoodsCatalogAuditReport {
  totalGoods: number;
  stowageBuckets: StowageBucketSummary[];
  topHoldValueGoods: GoodEconomyRow[];
  findings: GoodsAuditFinding[];
  errorCount: number;
  warningCount: number;
  economyScore: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

/**
 * Audit every row of `market/goods.json` for pricing integrity, physical mass/volume
 * density bounds, stowage distribution, and full Dray hold credit valuation.
 */
export function auditGoodsCatalog(doc: JsonValue | null): GoodsCatalogAuditReport {
  const root = asRecord(doc);
  const rawGoods = Array.isArray(root.goods) ? root.goods : [];
  if (rawGoods.length === 0) {
    return {
      totalGoods: 0,
      stowageBuckets: [],
      topHoldValueGoods: [],
      findings: [],
      errorCount: 0,
      warningCount: 0,
      economyScore: 100,
    };
  }

  const rows: GoodEconomyRow[] = [];
  const findings: GoodsAuditFinding[] = [];
  const seenIds = new Set<string>();
  const bucketAcc = new Map<string, { count: number; crPerTSum: number }>();

  for (const raw of rawGoods) {
    const g = asRecord(raw);
    const id = typeof g.id === "string" ? g.id.trim() : "";
    const label = typeof g.label === "string" && g.label.trim() ? g.label : id;
    const rawStowage = typeof g.stowage === "string" ? g.stowage.trim() : "";
    const stowage = rawStowage || "stow.bulk";
    const goodClass = typeof g.class === "string" ? g.class : "trade";
    const isHullKit = goodClass === "kit" || stowage === "stow.kit";
    const measures = asRecord(g.measures);
    const massKg = typeof measures["si.mass_kg"] === "number" ? measures["si.mass_kg"] : 0;
    const volumeL = typeof measures["si.volume_l"] === "number" ? measures["si.volume_l"] : 0;
    const referenceMajor =
      typeof g.reference_major === "number" ? g.reference_major : 0;

    if (!id) {
      findings.push({
        severity: "error",
        code: "EMPTY_GOOD_ID",
        goodId: "(empty)",
        message: `Good entry '${label || "(unnamed)"}' requires a non-empty id.`,
      });
    } else if (seenIds.has(id)) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_GOOD_ID",
        goodId: id,
        message: `Duplicate good id '${id}' in goods table.`,
      });
    } else {
      seenIds.add(id);
    }

    if (rawStowage && !rawStowage.startsWith("stow.")) {
      findings.push({
        severity: "warning",
        code: "UNKNOWN_STOWAGE_CLASS",
        goodId: id,
        message: `${label || id} uses non-canonical stowage '${rawStowage}' (expected 'stow.*').`,
      });
    }

    if (referenceMajor <= 0) {
      findings.push({
        severity: "error",
        code: "INVALID_PRICE",
        goodId: id,
        message: `${label} has non-positive reference_major (${referenceMajor}).`,
      });
    }
    if (!isHullKit && (massKg <= 0 || volumeL <= 0)) {
      findings.push({
        severity: "error",
        code: "INVALID_MEASURES",
        goodId: id,
        message: `${label} requires positive si.mass_kg (${massKg}) and si.volume_l (${volumeL}).`,
      });
    }

    const safeMass = Math.max(0.01, massKg);
    const safeVol = Math.max(0.01, volumeL);
    const rawDensity = isHullKit ? 0 : safeMass / safeVol;
    const bulkDensityKgPerL = isHullKit ? 0 : Number(rawDensity.toFixed(2));
    const crPerTonne = isHullKit
      ? 0
      : Number(((Math.max(0, referenceMajor) / safeMass) * 1000).toFixed(1));

    if (!isHullKit && massKg > 0 && volumeL > 0 && (rawDensity > 25 || rawDensity < 0.01)) {
      findings.push({
        severity: "warning",
        code: "EXTREME_BULK_DENSITY",
        goodId: id,
        message: `${label} bulk density (${bulkDensityKgPerL} kg/L) falls outside realistic 0.01-25 kg/L range.`,
      });
    }

    const stow = isHullKit
      ? { drayMaxUnits: 0, drayLimitingFactor: "kit" }
      : computeHoldStowage(safeMass, safeVol, stowage);
    const drayHoldValueCr = isHullKit
      ? 0
      : Math.round(stow.drayMaxUnits * Math.max(0, referenceMajor));
    if (
      !isHullKit &&
      (stowage === "stow.bulk" || stowage === "stow.ore") &&
      goodClass === "trade" &&
      drayHoldValueCr > 250_000
    ) {
      findings.push({
        severity: "warning",
        code: "HIGH_HOLD_VALUE_OUTLIER",
        goodId: id,
        message: `${label} fills a Dray hold to ${drayHoldValueCr.toLocaleString()} cr (> 250,000 cr trade outlier).`,
      });
    }

    const acc = bucketAcc.get(stowage) ?? { count: 0, crPerTSum: 0 };
    acc.count += 1;
    acc.crPerTSum += crPerTonne;
    bucketAcc.set(stowage, acc);

    rows.push({
      id,
      label,
      stowage,
      goodClass,
      massKg,
      volumeL,
      referenceMajor,
      bulkDensityKgPerL,
      crPerTonne,
      drayMaxUnits: stow.drayMaxUnits,
      drayHoldValueCr,
      limitingFactor: stow.drayLimitingFactor,
    });
  }

  const stowageBuckets: StowageBucketSummary[] = Array.from(bucketAcc.entries())
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([stowage, acc]) => ({
      stowage,
      count: acc.count,
      avgCrPerTonne: Math.round(acc.crPerTSum / acc.count),
    }));

  const topHoldValueGoods = [...rows]
    .filter((r) => r.drayHoldValueCr > 0)
    .sort((a, b) => b.drayHoldValueCr - a.drayHoldValueCr || a.id.localeCompare(b.id))
    .slice(0, 6);

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const economyScore = Math.max(0, 100 - errorCount * 15 - warningCount * 6);

  return {
    totalGoods: rows.length,
    stowageBuckets,
    topHoldValueGoods,
    findings,
    errorCount,
    warningCount,
    economyScore,
  };
}

/** Repair non-positive prices, mass/volume measures, blank/duplicate IDs, and non-canonical stowage across `market/goods.json` in one click. */
export function repairInvalidGoodMeasures(doc: JsonValue): {
  updated: JsonValue;
  fixedCount: number;
} {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const rawGoods = Array.isArray(next.goods) ? next.goods : [];
  const seenIds = new Set<string>();
  let fixedCount = 0;

  for (let i = 0; i < rawGoods.length; i++) {
    const g = asRecord(rawGoods[i]);
    const rawId = typeof g.id === "string" ? g.id : "";
    const baseId = rawId.trim() || `good_${i + 1}`;
    let uniqueId = baseId;
    let suffix = 2;
    while (seenIds.has(uniqueId)) {
      uniqueId = `${baseId}_${suffix++}`;
    }
    if (uniqueId !== rawId) {
      g.id = uniqueId;
      fixedCount += 1;
    }
    seenIds.add(uniqueId);

    if (typeof g.stowage === "string" && g.stowage.trim() && !g.stowage.trim().startsWith("stow.")) {
      g.stowage = "stow.bulk";
      fixedCount += 1;
    }

    if (typeof g.reference_major !== "number" || !Number.isFinite(g.reference_major) || g.reference_major <= 0) {
      g.reference_major = 10;
      fixedCount += 1;
    }
    const isHullKit =
      g.class === "kit" ||
      (typeof g.stowage === "string" && g.stowage.trim() === "stow.kit");
    if (!isHullKit) {
      const measures = { ...asRecord(g.measures) };
      if (typeof measures["si.mass_kg"] !== "number" || !Number.isFinite(measures["si.mass_kg"]) || measures["si.mass_kg"] <= 0) {
        measures["si.mass_kg"] = 1000;
        fixedCount += 1;
      }
      if (typeof measures["si.volume_l"] !== "number" || !Number.isFinite(measures["si.volume_l"]) || measures["si.volume_l"] <= 0) {
        measures["si.volume_l"] = 1000;
        fixedCount += 1;
      }
      g.measures = measures;
    }
    rawGoods[i] = g;
  }

  next.goods = rawGoods;
  return {
    updated: fixedCount > 0 ? (next as JsonValue) : doc,
    fixedCount,
  };
}

export type GoodArchetypePresetId =
  | "dense_bulk_trade"
  | "bulky_crated_trade"
  | "raw_hopper_ore"
  | "munitions_crate";

export interface GoodArchetypePreset {
  id: GoodArchetypePresetId;
  buttonLabel: string;
  baseId: string;
  label: string;
  family: string;
  goodClass: string;
  ledgerUnit: string;
  quoteUnit: string;
  massKg: number;
  volumeL: number;
  stowage: string;
  referenceMajor: number;
  note: string;
}

export const GOOD_ARCHETYPE_PRESETS: readonly GoodArchetypePreset[] = [
  {
    id: "dense_bulk_trade",
    buttonLabel: "+ Dense Bulk",
    baseId: "alloy_ingot",
    label: "refined alloy bars",
    family: "structural_alloys",
    goodClass: "trade",
    ledgerUnit: "t",
    quoteUnit: "t",
    massKg: 1000,
    volumeL: 350,
    stowage: "stow.bulk",
    referenceMajor: 350,
    note: "Dense trade cargo (350 L/t) that weighs out a Dray hold before cubing out.",
  },
  {
    id: "bulky_crated_trade",
    buttonLabel: "+ Bulky Crated",
    baseId: "crated_machinery",
    label: "crated yard assemblies",
    family: "industrial_parts",
    goodClass: "trade",
    ledgerUnit: "t",
    quoteUnit: "t",
    massKg: 1000,
    volumeL: 2400,
    stowage: "stow.bulk",
    referenceMajor: 480,
    note: "Low-density crated fittings (2,400 L/t) that cube out a Dray hold before weighing out.",
  },
  {
    id: "raw_hopper_ore",
    buttonLabel: "+ Raw Ore",
    baseId: "cobalt_ore",
    label: "run-of-mine ore",
    family: "metals",
    goodClass: "trade",
    ledgerUnit: "t",
    quoteUnit: "t",
    massKg: 1000,
    volumeL: 600,
    stowage: "stow.ore",
    referenceMajor: 80,
    note: "Run-of-mine ore requiring a Dray-P ore-rated hopper (stow.ore, 600 L/t).",
  },
  {
    id: "munitions_crate",
    buttonLabel: "+ Munitions",
    baseId: "ammo_crate",
    label: "canistered cannon rounds",
    family: "munitions",
    goodClass: "trade",
    ledgerUnit: "round",
    quoteUnit: "round",
    massKg: 25,
    volumeL: 35,
    stowage: "stow.bulk",
    referenceMajor: 60,
    note: "Canistered munitions lot (25 kg / 35 L per round, within Dray value bounds).",
  },
];

/** Stamp a canonical zero-warning commodity archetype into `market/goods.json` with a collision-free ID. */
export function stampGoodPreset(
  doc: JsonValue,
  presetId: GoodArchetypePresetId | string,
): { doc: JsonValue; createdId: string } {
  const preset = GOOD_ARCHETYPE_PRESETS.find((p) => p.id === presetId);
  if (!preset) return { doc, createdId: "" };
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const goods = Array.isArray(next.goods) ? [...next.goods] : [];
  const usedIds = new Set<string>();
  for (const item of goods) {
    const id = String(asRecord(item).id ?? "").trim();
    if (id) usedIds.add(id);
  }
  let createdId = preset.baseId;
  let suffix = 2;
  while (usedIds.has(createdId)) {
    createdId = `${preset.baseId}_${suffix++}`;
  }
  goods.push({
    id: createdId,
    label: preset.label,
    family: preset.family,
    class: preset.goodClass,
    ledger_unit: preset.ledgerUnit,
    quote_unit: preset.quoteUnit,
    measures: {
      "si.mass_kg": preset.massKg,
      "si.volume_l": preset.volumeL,
    },
    stowage: preset.stowage,
    consumable: null,
    reference_major: preset.referenceMajor,
    note: preset.note,
  });
  next.goods = goods;
  return { doc: next as JsonValue, createdId };
}

export type CargoPlannerHullId = "dray" | "dray_p";

export interface SingleGoodHoldLoad {
  goodId: string;
  label: string;
  units: number;
  holdValueCr: number;
  massFillPct: number;
  volumeFillPct: number;
  limitingFactor: "weigh_out" | "cube_out" | "balanced";
}

export interface MixedCoLoadPlan {
  denseGoodId: string;
  denseLabel: string;
  denseUnits: number;
  bulkyGoodId: string;
  bulkyLabel: string;
  bulkyUnits: number;
  totalValueCr: number;
  massFillPct: number;
  volumeFillPct: number;
  valueLiftCr: number;
  valueLiftPct: number;
}

export interface HoldCargoPlanReport {
  hullId: CargoPlannerHullId;
  hullLabel: string;
  maxMassKg: number;
  maxVolumeL: number;
  eligibleCount: number;
  weighOutCount: number;
  cubeOutCount: number;
  balancedCount: number;
  bestSingle: SingleGoodHoldLoad | null;
  bestCoLoad: MixedCoLoadPlan | null;
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * Analyze cube-out vs weigh-out cargo distribution across `market/goods.json` and
 * solve the exact 2-commodity dense+bulky co-loading manifest that maximizes
 * Dray (`100 t / 120 m³`) or Dray-P (`86 t / 103.2 m³`) hold value.
 */
export function planMixedHoldCargo(
  doc: JsonValue | null,
  hullId: CargoPlannerHullId | string = "dray",
): HoldCargoPlanReport {
  const isDrayP = hullId === "dray_p";
  const resolvedHullId: CargoPlannerHullId = isDrayP ? "dray_p" : "dray";
  const hullLabel = isDrayP ? "Dray-P (86 t / 103.2 m³)" : "Dray (100 t / 120 m³)";
  const maxMassKg = isDrayP ? 86_000 : 100_000;
  const maxVolumeL = isDrayP ? 103_200 : 120_000;
  const acceptedStowage = isDrayP
    ? new Set(["stow.bulk", "stow.ore"])
    : new Set(["stow.bulk"]);

  const root = asRecord(doc);
  const rawGoods = Array.isArray(root.goods) ? root.goods : [];

  interface EligibleGood {
    id: string;
    label: string;
    massKg: number;
    volumeL: number;
    priceCr: number;
    density: number;
  }

  const eligible: EligibleGood[] = [];
  for (const raw of rawGoods) {
    const g = asRecord(raw);
    const id = typeof g.id === "string" ? g.id.trim() : "";
    const label = typeof g.label === "string" && g.label.trim() ? g.label.trim() : id;
    const stowage = typeof g.stowage === "string" && g.stowage.trim() ? g.stowage.trim() : "stow.bulk";
    const goodClass = typeof g.class === "string" ? g.class : "trade";
    if (!id || goodClass === "kit" || stowage === "stow.kit" || !acceptedStowage.has(stowage)) {
      continue;
    }
    const measures = asRecord(g.measures);
    const massKg = typeof measures["si.mass_kg"] === "number" ? measures["si.mass_kg"] : 0;
    const volumeL = typeof measures["si.volume_l"] === "number" ? measures["si.volume_l"] : 0;
    const priceCr = typeof g.reference_major === "number" ? g.reference_major : 0;
    if (!Number.isFinite(massKg) || !Number.isFinite(volumeL) || !Number.isFinite(priceCr) || massKg <= 0 || volumeL <= 0 || priceCr <= 0) {
      continue;
    }
    eligible.push({ id, label, massKg, volumeL, priceCr, density: massKg / volumeL });
  }

  eligible.sort((a, b) => compareOrdinal(a.id, b.id));

  let weighOutCount = 0;
  let cubeOutCount = 0;
  let balancedCount = 0;
  let bestSingle: SingleGoodHoldLoad | null = null;

  for (const g of eligible) {
    const byMass = Math.floor(maxMassKg / g.massKg);
    const byVol = Math.floor(maxVolumeL / g.volumeL);
    const units = Math.min(byMass, byVol);
    const limitingFactor: "weigh_out" | "cube_out" | "balanced" =
      byMass < byVol ? "weigh_out" : byVol < byMass ? "cube_out" : "balanced";
    if (limitingFactor === "weigh_out") weighOutCount++;
    else if (limitingFactor === "cube_out") cubeOutCount++;
    else balancedCount++;

    const holdValueCr = roundAwayFromZero(units * g.priceCr);
    const massFillPct = roundAwayFromZero(((units * g.massKg) / maxMassKg) * 1000) / 10;
    const volumeFillPct = roundAwayFromZero(((units * g.volumeL) / maxVolumeL) * 1000) / 10;
    if (
      bestSingle === null ||
      holdValueCr > bestSingle.holdValueCr ||
      (holdValueCr === bestSingle.holdValueCr && compareOrdinal(g.id, bestSingle.goodId) < 0)
    ) {
      bestSingle = {
        goodId: g.id,
        label: g.label,
        units,
        holdValueCr,
        massFillPct,
        volumeFillPct,
        limitingFactor,
      };
    }
  }

  const hullDensity = maxMassKg / maxVolumeL;
  const denseGoods = eligible.filter((g) => g.density > hullDensity);
  const bulkyGoods = eligible.filter((g) => g.density < hullDensity);

  let bestCoLoad: MixedCoLoadPlan | null = null;
  for (const d of denseGoods) {
    for (const b of bulkyGoods) {
      const det = d.massKg * b.volumeL - d.volumeL * b.massKg;
      if (det <= 0) continue;
      let qD = Math.max(0, Math.floor((maxMassKg * b.volumeL - maxVolumeL * b.massKg) / det));
      let qB = Math.max(0, Math.floor((d.massKg * maxVolumeL - d.volumeL * maxMassKg) / det));

      // Top off residual mass/volume greedily with the higher-unit-price good first
      const topOff = (isDenseFirst: boolean): void => {
        const remM = maxMassKg - (qD * d.massKg + qB * b.massKg);
        const remV = maxVolumeL - (qD * d.volumeL + qB * b.volumeL);
        if (isDenseFirst) {
          const addD = Math.max(0, Math.min(Math.floor(remM / d.massKg), Math.floor(remV / d.volumeL)));
          qD += addD;
        } else {
          const addB = Math.max(0, Math.min(Math.floor(remM / b.massKg), Math.floor(remV / b.volumeL)));
          qB += addB;
        }
      };
      if (b.priceCr >= d.priceCr) {
        topOff(false);
        topOff(true);
      } else {
        topOff(true);
        topOff(false);
      }

      if (qD <= 0 || qB <= 0) continue;
      const usedMass = qD * d.massKg + qB * b.massKg;
      const usedVol = qD * d.volumeL + qB * b.volumeL;
      const totalValueCr = roundAwayFromZero(qD * d.priceCr + qB * b.priceCr);
      const massFillPct = roundAwayFromZero((usedMass / maxMassKg) * 1000) / 10;
      const volumeFillPct = roundAwayFromZero((usedVol / maxVolumeL) * 1000) / 10;
      const valueLiftCr = bestSingle ? totalValueCr - bestSingle.holdValueCr : totalValueCr;
      const valueLiftPct =
        bestSingle && bestSingle.holdValueCr > 0
          ? roundAwayFromZero((valueLiftCr / bestSingle.holdValueCr) * 1000) / 10
          : 0;

      const better =
        bestCoLoad === null ||
        totalValueCr > bestCoLoad.totalValueCr ||
        (totalValueCr === bestCoLoad.totalValueCr &&
          massFillPct + volumeFillPct > bestCoLoad.massFillPct + bestCoLoad.volumeFillPct);

      if (better) {
        bestCoLoad = {
          denseGoodId: d.id,
          denseLabel: d.label,
          denseUnits: qD,
          bulkyGoodId: b.id,
          bulkyLabel: b.label,
          bulkyUnits: qB,
          totalValueCr,
          massFillPct,
          volumeFillPct,
          valueLiftCr,
          valueLiftPct,
        };
      }
    }
  }

  return {
    hullId: resolvedHullId,
    hullLabel,
    maxMassKg,
    maxVolumeL,
    eligibleCount: eligible.length,
    weighOutCount,
    cubeOutCount,
    balancedCount,
    bestSingle,
    bestCoLoad,
  };
}

export const ORE_TO_REFINED_MILL_RATIO = 2.5;
export const TARGET_REFINED_MARGIN_MULT = 2.85;
export const DRAY_HOLD_VALUE_CEILING_CR = 250_000;

export type GoodsValueChainStatus = "healthy" | "under_break_even" | "inverted";
export type GoodsValueChainGrade = "A" | "B" | "C" | "D" | "F";

export interface GoodsValueChainLink {
  family: string;
  oreId: string;
  refinedId: string;
  oreCrPerTonne: number;
  refinedCrPerTonne: number;
  millRatio: number;
  breakEvenCrPerTonne: number;
  recommendedRefMajor: number;
  status: GoodsValueChainStatus;
}

export interface GoodsHoldOutlierRow {
  goodId: string;
  label: string;
  stowage: string;
  referenceMajor: number;
  drayMaxUnits: number;
  drayHoldValueCr: number;
  maxSafeRefMajor: number;
}

export interface GoodsValueChainReport {
  totalAnalyzedGoods: number;
  oreCount: number;
  refinedCount: number;
  oreAvgCrPerTonne: number;
  refinedAvgCrPerTonne: number;
  overallRefinedToOreRatio: number;
  links: GoodsValueChainLink[];
  holdOutliers: GoodsHoldOutlierRow[];
  healthyLinkCount: number;
  underBreakEvenCount: number;
  invertedLinkCount: number;
  holdOutlierCount: number;
  valueChainScore: number;
  valueChainGrade: GoodsValueChainGrade;
  needsNormalization: boolean;
}

export interface GoodsPriceNormalizeResult {
  doc: JsonValue;
  adjustedCount: number;
  adjustedGoodIds: string[];
  scoreBefore: number;
  scoreAfter: number;
}

function round1Goods(val: number): number {
  return roundAwayFromZero(val * 10) / 10;
}

function round2Goods(val: number): number {
  return roundAwayFromZero(val * 100) / 100;
}

function ceilTick5(val: number): number {
  if (val <= 5) return Math.max(1, Math.ceil(val - 1e-9));
  return Math.ceil((val - 1e-9) / 5) * 5;
}

function floorTick5(val: number): number {
  if (val < 5) return Math.max(1, Math.floor(val + 1e-9));
  return Math.max(5, Math.floor((val + 1e-9) / 5) * 5);
}

/**
 * Audit ore-to-refined 5:2 value-chain price tiers and Dray hold-value outliers across `market/goods.json`.
 */
export function analyzeGoodsValueChain(doc: JsonValue | null): GoodsValueChainReport {
  const empty: GoodsValueChainReport = {
    totalAnalyzedGoods: 0,
    oreCount: 0,
    refinedCount: 0,
    oreAvgCrPerTonne: 0,
    refinedAvgCrPerTonne: 0,
    overallRefinedToOreRatio: 0,
    links: [],
    holdOutliers: [],
    healthyLinkCount: 0,
    underBreakEvenCount: 0,
    invertedLinkCount: 0,
    holdOutlierCount: 0,
    valueChainScore: 100,
    valueChainGrade: "A",
    needsNormalization: false,
  };
  const root = asRecord(doc);
  const rawGoods = Array.isArray(root.goods) ? root.goods : [];
  if (rawGoods.length === 0) return empty;

  interface ParsedGood {
    id: string;
    label: string;
    family: string;
    goodClass: string;
    stowage: string;
    massKg: number;
    volumeL: number;
    referenceMajor: number;
    crPerTonne: number;
    drayMaxUnits: number;
    drayHoldValueCr: number;
  }

  const parsed: ParsedGood[] = [];
  for (const raw of rawGoods) {
    const g = asRecord(raw);
    const id = typeof g.id === "string" ? g.id.trim() : "";
    if (!id) continue;
    const label = typeof g.label === "string" && g.label.trim() ? g.label : id;
    const family = typeof g.family === "string" ? g.family.trim() : "";
    const goodClass = typeof g.class === "string" ? g.class.trim() : "trade";
    const rawStow = typeof g.stowage === "string" ? g.stowage.trim() : "";
    const stowage = rawStow || "stow.bulk";
    if (goodClass === "kit" || stowage === "stow.kit") continue;
    const isMunitions =
      family === "munitions" || (g.munitions !== undefined && g.munitions !== null);
    if (isMunitions) continue;

    const measures = asRecord(g.measures);
    const massKg = typeof measures["si.mass_kg"] === "number" ? measures["si.mass_kg"] : 0;
    const volumeL = typeof measures["si.volume_l"] === "number" ? measures["si.volume_l"] : 0;
    const referenceMajor = typeof g.reference_major === "number" ? g.reference_major : 0;
    if (massKg <= 0 || volumeL <= 0 || referenceMajor <= 0) continue;

    const crPerTonne = round1Goods((referenceMajor / massKg) * 1000);
    const stow = computeHoldStowage(massKg, volumeL, stowage);
    const drayHoldValueCr = roundAwayFromZero(stow.drayMaxUnits * referenceMajor);
    parsed.push({
      id,
      label,
      family,
      goodClass,
      stowage,
      massKg,
      volumeL,
      referenceMajor,
      crPerTonne,
      drayMaxUnits: stow.drayMaxUnits,
      drayHoldValueCr,
    });
  }

  const byFamily = new Map<string, ParsedGood[]>();
  let oreSum = 0;
  let oreCount = 0;
  let refSum = 0;
  let refCount = 0;
  const holdOutliers: GoodsHoldOutlierRow[] = [];

  for (const p of parsed) {
    if (p.stowage === "stow.ore") {
      oreCount++;
      oreSum += p.crPerTonne;
    } else if (p.stowage === "stow.bulk" && p.goodClass === "trade") {
      refCount++;
      refSum += p.crPerTonne;
    }
    if (p.family) {
      const bucket = byFamily.get(p.family) ?? [];
      bucket.push(p);
      byFamily.set(p.family, bucket);
    }
    if (
      (p.stowage === "stow.bulk" || p.stowage === "stow.ore") &&
      p.goodClass === "trade" &&
      p.drayHoldValueCr > DRAY_HOLD_VALUE_CEILING_CR
    ) {
      const maxSafe = p.drayMaxUnits > 0 ? floorTick5(DRAY_HOLD_VALUE_CEILING_CR / p.drayMaxUnits) : p.referenceMajor;
      holdOutliers.push({
        goodId: p.id,
        label: p.label,
        stowage: p.stowage,
        referenceMajor: p.referenceMajor,
        drayMaxUnits: p.drayMaxUnits,
        drayHoldValueCr: p.drayHoldValueCr,
        maxSafeRefMajor: maxSafe,
      });
    }
  }

  holdOutliers.sort(
    (a, b) => b.drayHoldValueCr - a.drayHoldValueCr || compareOrdinal(a.goodId, b.goodId),
  );

  const links: GoodsValueChainLink[] = [];
  const familyKeys = [...byFamily.keys()].sort(compareOrdinal);
  for (const fam of familyKeys) {
    const members = byFamily.get(fam)!;
    const ores = members
      .filter((m) => m.stowage === "stow.ore")
      .sort((a, b) => compareOrdinal(a.id, b.id));
    const refineds = members
      .filter((m) => m.stowage === "stow.bulk" && m.goodClass === "trade")
      .sort((a, b) => compareOrdinal(a.id, b.id));
    for (const ore of ores) {
      for (const ref of refineds) {
        const millRatio = ore.crPerTonne > 0 ? round2Goods(ref.crPerTonne / ore.crPerTonne) : 0;
        const breakEvenCrPerTonne = Math.ceil(ore.crPerTonne * ORE_TO_REFINED_MILL_RATIO - 1e-9);
        const recommendedRefMajor = ceilTick5(
          (ore.crPerTonne * TARGET_REFINED_MARGIN_MULT * ref.massKg) / 1000,
        );
        const status: GoodsValueChainStatus =
          ref.crPerTonne <= ore.crPerTonne + 1e-6
            ? "inverted"
            : ref.crPerTonne < ore.crPerTonne * ORE_TO_REFINED_MILL_RATIO - 1e-6
              ? "under_break_even"
              : "healthy";
        links.push({
          family: fam,
          oreId: ore.id,
          refinedId: ref.id,
          oreCrPerTonne: ore.crPerTonne,
          refinedCrPerTonne: ref.crPerTonne,
          millRatio,
          breakEvenCrPerTonne,
          recommendedRefMajor,
          status,
        });
      }
    }
  }

  const healthyLinkCount = links.filter((l) => l.status === "healthy").length;
  const underBreakEvenCount = links.filter((l) => l.status === "under_break_even").length;
  const invertedLinkCount = links.filter((l) => l.status === "inverted").length;
  const holdOutlierCount = holdOutliers.length;

  const oreAvgCrPerTonne = oreCount > 0 ? roundAwayFromZero(oreSum / oreCount) : 0;
  const refinedAvgCrPerTonne = refCount > 0 ? roundAwayFromZero(refSum / refCount) : 0;
  const overallRefinedToOreRatio =
    oreAvgCrPerTonne > 0 ? round2Goods(refinedAvgCrPerTonne / oreAvgCrPerTonne) : 0;

  const penalty =
    invertedLinkCount * 25 + underBreakEvenCount * 15 + holdOutlierCount * 12;
  const valueChainScore = Math.max(0, Math.min(100, 100 - penalty));
  const valueChainGrade: GoodsValueChainGrade =
    valueChainScore >= 90
      ? "A"
      : valueChainScore >= 75
        ? "B"
        : valueChainScore >= 60
          ? "C"
          : valueChainScore >= 40
            ? "D"
            : "F";
  const needsNormalization =
    invertedLinkCount > 0 || underBreakEvenCount > 0 || holdOutlierCount > 0;

  return {
    totalAnalyzedGoods: parsed.length,
    oreCount,
    refinedCount: refCount,
    oreAvgCrPerTonne,
    refinedAvgCrPerTonne,
    overallRefinedToOreRatio,
    links,
    holdOutliers,
    healthyLinkCount,
    underBreakEvenCount,
    invertedLinkCount,
    holdOutlierCount,
    valueChainScore,
    valueChainGrade,
    needsNormalization,
  };
}

/**
 * 1-click reference price tier normalizer: fixes inverted or sub-break-even ore->refined
 * milling spreads to a healthy 2.85x (5:2 mill + ~14% margin) and clamps Dray hold-value
 * outliers within the 250,000 cr trade ceiling without re-inverting upstream ore tiers.
 */
export function normalizeGoodsPriceTiers(doc: JsonValue): GoodsPriceNormalizeResult {
  const before = analyzeGoodsValueChain(doc);
  if (!before.needsNormalization) {
    return {
      doc,
      adjustedCount: 0,
      adjustedGoodIds: [],
      scoreBefore: before.valueChainScore,
      scoreAfter: before.valueChainScore,
    };
  }

  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const rawGoods = Array.isArray(next.goods) ? next.goods : [];
  const goodById = new Map<string, Record<string, unknown>>();
  for (const item of rawGoods) {
    const g = asRecord(item);
    const id = typeof g.id === "string" ? g.id.trim() : "";
    if (id && !goodById.has(id)) goodById.set(id, g);
  }

  const adjustedSet = new Set<string>();

  // Phase 1: Raise inverted / sub-break-even refined goods to recommended 2.85x tier
  const targetRefFloor = new Map<string, number>();
  for (const link of before.links) {
    if (link.status === "healthy") continue;
    const prev = targetRefFloor.get(link.refinedId) ?? 0;
    if (link.recommendedRefMajor > prev) {
      targetRefFloor.set(link.refinedId, link.recommendedRefMajor);
    }
  }
  for (const [refId, floorCr] of targetRefFloor.entries()) {
    const g = goodById.get(refId);
    if (!g) continue;
    const cur = typeof g.reference_major === "number" ? g.reference_major : 0;
    if (cur < floorCr) {
      g.reference_major = floorCr;
      adjustedSet.add(refId);
    }
  }

  // Phase 2: Clamp any Dray hold-value outlier <= 250,000 cr
  const afterP1 = analyzeGoodsValueChain(next as JsonValue);
  for (const outlier of afterP1.holdOutliers) {
    const g = goodById.get(outlier.goodId);
    if (!g) continue;
    if (Number(g.reference_major) > outlier.maxSafeRefMajor) {
      g.reference_major = outlier.maxSafeRefMajor;
      adjustedSet.add(outlier.goodId);
    }
  }

  // Phase 3: If clamping a refined outlier re-compressed its family ore spread, step ore down cleanly
  const afterP2 = analyzeGoodsValueChain(next as JsonValue);
  for (const link of afterP2.links) {
    if (link.status === "healthy") continue;
    const ore = goodById.get(link.oreId);
    if (!ore) continue;
    const oreMeasures = asRecord(ore.measures);
    const oreMassKg = typeof oreMeasures["si.mass_kg"] === "number" ? oreMeasures["si.mass_kg"] : 1000;
    const maxOreCr = floorTick5((link.refinedCrPerTonne / TARGET_REFINED_MARGIN_MULT) * (oreMassKg / 1000));
    if (Number(ore.reference_major) > maxOreCr) {
      ore.reference_major = maxOreCr;
      adjustedSet.add(link.oreId);
    }
  }

  const adjustedGoodIds = [...adjustedSet].sort(compareOrdinal);
  const nextDoc = adjustedGoodIds.length > 0 ? (next as JsonValue) : doc;
  const after = analyzeGoodsValueChain(nextDoc);
  return {
    doc: nextDoc,
    adjustedCount: adjustedGoodIds.length,
    adjustedGoodIds,
    scoreBefore: before.valueChainScore,
    scoreAfter: after.valueChainScore,
  };
}

// =========================================================================
// Unified Goods Catalog Economy, Measures & Value-Chain Readiness Scorecard
// & 1-Click 4-Stage Full Catalog Healer (PR 212 / Engine #94)
// =========================================================================

export type GoodsCatalogReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface GoodsCatalogReadinessFinding {
  severity: "error" | "warning";
  code: string;
  goodId: string;
  autoFixable: boolean;
  message: string;
}

export interface GoodsCatalogReadinessReport {
  isGoodsTable: boolean;
  totalGoods: number;
  eligibleDrayGoods: number;
  weighOutCount: number;
  cubeOutCount: number;
  oreCount: number;
  refinedCount: number;
  hasRequiredMeasures: boolean;
  hasPropellant: boolean;
  hasProvisions: boolean;
  economyScore: number;
  valueChainScore: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  manualActionCount: number;
  readinessScore: number;
  grade: GoodsCatalogReadinessGrade;
  readyForRelease: boolean;
  findings: GoodsCatalogReadinessFinding[];
}

export interface GoodsCatalogFullHealResult {
  doc: JsonValue;
  changed: boolean;
  synthesizedMeasuresAndConsumables: number;
  repairedMeasuresAndIds: number;
  clampedExtremeDensities: number;
  normalizedPriceTiers: number;
  totalActions: number;
  beforeReadiness: GoodsCatalogReadinessReport;
  afterReadiness: GoodsCatalogReadinessReport;
}

function goodsReadinessGrade(score: number): GoodsCatalogReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/**
 * Unified release-readiness scorecard spanning `market/goods.json` measure schema,
 * essential voyage consumables, physical density & stowage bounds, and 5:2 ore->refined value chains.
 */
export function analyzeGoodsCatalogReadiness(doc: JsonValue | null): GoodsCatalogReadinessReport {
  const root = asRecord(doc);
  const isGoodsTable = Array.isArray(root.goods);
  if (!isGoodsTable) {
    return {
      isGoodsTable: false,
      totalGoods: 0,
      eligibleDrayGoods: 0,
      weighOutCount: 0,
      cubeOutCount: 0,
      oreCount: 0,
      refinedCount: 0,
      hasRequiredMeasures: false,
      hasPropellant: false,
      hasProvisions: false,
      economyScore: 0,
      valueChainScore: 0,
      totalErrors: 0,
      totalWarnings: 0,
      autoFixableCount: 0,
      manualActionCount: 0,
      readinessScore: 0,
      grade: "F",
      readyForRelease: false,
      findings: [],
    };
  }

  const rawGoods = root.goods as unknown[];
  const rawMeasures = Array.isArray(root.measures) ? root.measures : [];
  const measureIds = new Set<string>();
  for (const m of rawMeasures) {
    const id = String(asRecord(m).id ?? "").trim();
    if (id) measureIds.add(id);
  }
  const hasMassMeasure = measureIds.has("si.mass_kg");
  const hasVolumeMeasure = measureIds.has("si.volume_l");
  const hasRequiredMeasures = hasMassMeasure && hasVolumeMeasure;

  let hasPropellant = false;
  let hasProvisions = false;
  for (const raw of rawGoods) {
    const g = asRecord(raw);
    const cons = typeof g.consumable === "string" ? g.consumable.trim() : "";
    if (cons === "propellant") hasPropellant = true;
    if (cons === "provisions") hasProvisions = true;
  }

  const audit = auditGoodsCatalog(doc);
  const holdPlan = planMixedHoldCargo(doc, "dray");
  const valueChain = analyzeGoodsValueChain(doc);

  const findings: GoodsCatalogReadinessFinding[] = [];
  let penalty = 0;

  const pushFinding = (
    severity: "error" | "warning",
    code: string,
    goodId: string,
    autoFixable: boolean,
    message: string,
    pts: number,
  ) => {
    findings.push({ severity, code, goodId, autoFixable, message });
    penalty += pts;
  };

  if (!hasMassMeasure) {
    pushFinding("error", "MISSING_REQUIRED_MEASURE", "si.mass_kg", true, "Goods catalog is missing required measure 'si.mass_kg'.", 18);
  }
  if (!hasVolumeMeasure) {
    pushFinding("error", "MISSING_REQUIRED_MEASURE", "si.volume_l", true, "Goods catalog is missing required measure 'si.volume_l'.", 18);
  }
  if (rawGoods.length === 0) {
    pushFinding("error", "EMPTY_GOODS_CATALOG", "goods", true, "Goods catalog defines zero commodities.", 30);
  }
  if (!hasPropellant) {
    pushFinding("error", "MISSING_PROPELLANT_CONSUMABLE", "propellant", true, "Goods catalog has no 'propellant' voyage consumable.", 18);
  }
  if (!hasProvisions) {
    pushFinding("error", "MISSING_PROVISIONS_CONSUMABLE", "provisions", true, "Goods catalog has no 'provisions' voyage consumable.", 18);
  }

  for (const f of audit.findings) {
    if (f.code === "HIGH_HOLD_VALUE_OUTLIER") continue; // Owned by valueChain with munitions exclusion
    pushFinding(f.severity, f.code, f.goodId, true, f.message, f.severity === "error" ? 15 : 6);
  }

  for (const link of valueChain.links) {
    if (link.status === "inverted") {
      pushFinding(
        "error",
        "INVERTED_VALUE_CHAIN",
        link.refinedId,
        true,
        `${link.family}: refined '${link.refinedId}' (${link.refinedCrPerTonne} cr/t) is priced at or below raw ore '${link.oreId}' (${link.oreCrPerTonne} cr/t).`,
        18,
      );
    } else if (link.status === "under_break_even") {
      pushFinding(
        "warning",
        "UNDER_BREAK_EVEN_VALUE_CHAIN",
        link.refinedId,
        true,
        `${link.family}: '${link.oreId}' -> '${link.refinedId}' spread (${link.millRatio}x) is below 2.5x milling break-even.`,
        10,
      );
    }
  }
  for (const outlier of valueChain.holdOutliers) {
    pushFinding(
      "warning",
      "HOLD_VALUE_OUTLIER",
      outlier.goodId,
      true,
      `${outlier.label} fills a Dray hold to ${outlier.drayHoldValueCr} cr (> 250,000 cr trade ceiling).`,
      10,
    );
  }

  const totalErrors = findings.filter((f) => f.severity === "error").length;
  const totalWarnings = findings.length - totalErrors;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;
  const manualActionCount = findings.length - autoFixableCount;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const grade = goodsReadinessGrade(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 85;

  return {
    isGoodsTable: true,
    totalGoods: rawGoods.length,
    eligibleDrayGoods: holdPlan.eligibleCount,
    weighOutCount: holdPlan.weighOutCount,
    cubeOutCount: holdPlan.cubeOutCount,
    oreCount: valueChain.oreCount,
    refinedCount: valueChain.refinedCount,
    hasRequiredMeasures,
    hasPropellant,
    hasProvisions,
    economyScore: audit.economyScore,
    valueChainScore: valueChain.valueChainScore,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    manualActionCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
  };
}

/**
 * 1-Click 4-Stage Full Goods Catalog Healer:
 * 1) Synthesizes missing required measures (`si.mass_kg`, `si.volume_l`), starter goods when empty, and voyage consumables (`propellant`, `provisions`)
 * 2) Repairs blank/duplicate IDs, non-canonical stowage, and non-positive prices & mass/volume measures
 * 3) Clamps extreme bulk densities (< 0.01 or > 25 kg/L) into realistic physical packing bounds
 * 4) Normalizes ore->refined 5:2 value-chain spreads and Dray hold-value outliers
 */
export function healGoodsCatalogFull(doc: JsonValue): GoodsCatalogFullHealResult {
  const beforeReadiness = analyzeGoodsCatalogReadiness(doc);
  if (!beforeReadiness.isGoodsTable || beforeReadiness.autoFixableCount === 0) {
    return {
      doc: JSON.parse(JSON.stringify(doc)) as JsonValue,
      changed: false,
      synthesizedMeasuresAndConsumables: 0,
      repairedMeasuresAndIds: 0,
      clampedExtremeDensities: 0,
      normalizedPriceTiers: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
    };
  }

  let workingDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  let synthesizedMeasuresAndConsumables = 0;
  let repairedMeasuresAndIds = 0;
  let clampedExtremeDensities = 0;
  let normalizedPriceTiers = 0;

  // Stage 1: Required measures, empty catalog starter set, and voyage consumables
  {
    const root = workingDoc as Record<string, unknown>;
    if (!Array.isArray(root.measures)) root.measures = [];
    const measures = root.measures as Array<Record<string, unknown>>;
    const mIds = new Set(measures.map((m) => String(asRecord(m).id ?? "").trim()));
    if (!mIds.has("si.mass_kg")) {
      measures.push({ id: "si.mass_kg", unit: "kg", word: "mass" });
      synthesizedMeasuresAndConsumables++;
    }
    if (!mIds.has("si.volume_l")) {
      measures.push({ id: "si.volume_l", unit: "L", word: "packed volume" });
      synthesizedMeasuresAndConsumables++;
    }

    if (!Array.isArray(root.goods)) root.goods = [];
    if ((root.goods as unknown[]).length === 0) {
      workingDoc = stampGoodPreset(workingDoc, "dense_bulk_trade").doc;
      workingDoc = stampGoodPreset(workingDoc, "bulky_crated_trade").doc;
      workingDoc = stampGoodPreset(workingDoc, "raw_hopper_ore").doc;
      synthesizedMeasuresAndConsumables += 3;
    }

    const r2 = workingDoc as Record<string, unknown>;
    const goods = r2.goods as Array<Record<string, unknown>>;
    const hasProp = goods.some((g) => String(asRecord(g).consumable ?? "").trim() === "propellant");
    const hasProv = goods.some((g) => String(asRecord(g).consumable ?? "").trim() === "provisions");
    const usedIds = new Set(goods.map((g) => String(asRecord(g).id ?? "").trim()).filter(Boolean));
    const pickUniqueId = (base: string): string => {
      let cand = base;
      let n = 2;
      while (usedIds.has(cand)) cand = `${base}_${n++}`;
      usedIds.add(cand);
      return cand;
    };

    if (!hasProp) {
      goods.push({
        id: pickUniqueId("propellant"),
        label: "reaction mass",
        family: "propellant",
        class: "trade",
        ledger_unit: "t",
        quote_unit: "t",
        measures: { "si.mass_kg": 1000, "si.volume_l": 1000 },
        stowage: "stow.propellant",
        consumable: "propellant",
        reference_major: 40,
        note: "Reaction mass burned at departure.",
      });
      synthesizedMeasuresAndConsumables++;
    }
    if (!hasProv) {
      goods.push({
        id: pickUniqueId("provisions"),
        label: "voyage provisions",
        family: null,
        class: "ship_supply",
        ledger_unit: "crew_day",
        quote_unit: "crew_day",
        measures: { "si.mass_kg": 4, "si.volume_l": 10 },
        stowage: "stow.provisions",
        consumable: "provisions",
        reference_major: 10,
        note: "One crew-day of voyage provisions.",
      });
      synthesizedMeasuresAndConsumables++;
    }
  }

  // Stage 2: Repair blank/dup IDs, non-canonical stowage, non-positive prices & measures
  const repRes = repairInvalidGoodMeasures(workingDoc);
  if (repRes.fixedCount > 0) {
    workingDoc = repRes.updated;
    repairedMeasuresAndIds += repRes.fixedCount;
  }

  // Stage 3: Clamp extreme bulk densities (< 0.01 or > 25 kg/L) into physical bounds
  {
    const root = workingDoc as Record<string, unknown>;
    const goods = Array.isArray(root.goods) ? (root.goods as Array<Record<string, unknown>>) : [];
    for (const raw of goods) {
      if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
      const stow = typeof raw.stowage === "string" ? raw.stowage.trim() : "stow.bulk";
      const cls = typeof raw.class === "string" ? raw.class : "trade";
      if (cls === "kit" || stow === "stow.kit") continue;
      const m = asRecord(raw.measures);
      const massKg = typeof m["si.mass_kg"] === "number" ? m["si.mass_kg"] : 0;
      const volL = typeof m["si.volume_l"] === "number" ? m["si.volume_l"] : 0;
      if (massKg <= 0 || volL <= 0) continue;
      const density = massKg / volL;
      if (density > 25) {
        m["si.volume_l"] = Math.max(1, Math.ceil(massKg / 20));
        raw.measures = m;
        clampedExtremeDensities++;
      } else if (density < 0.01) {
        m["si.volume_l"] = Math.max(1, Math.floor(massKg / 0.05));
        raw.measures = m;
        clampedExtremeDensities++;
      }
    }
  }

  // Stage 4: Normalize value-chain price tiers and Dray hold-value outliers
  const normRes = normalizeGoodsPriceTiers(workingDoc);
  if (normRes.adjustedCount > 0) {
    workingDoc = normRes.doc;
    normalizedPriceTiers += normRes.adjustedCount;
  }

  const afterReadiness = analyzeGoodsCatalogReadiness(workingDoc);
  const totalActions =
    synthesizedMeasuresAndConsumables +
    repairedMeasuresAndIds +
    clampedExtremeDensities +
    normalizedPriceTiers;

  return {
    doc: workingDoc,
    changed: totalActions > 0,
    synthesizedMeasuresAndConsumables,
    repairedMeasuresAndIds,
    clampedExtremeDensities,
    normalizedPriceTiers,
    totalActions,
    beforeReadiness,
    afterReadiness,
  };
}

export type GoodsPriceTier = "staple" | "industrial" | "specialty" | "luxury_high";
export type GoodsLimitingAxis = "mass" | "volume" | "balanced";

export interface GoodsDensityEntryMetric {
  id: string;
  label: string;
  family: string;
  stowage: string;
  goodClass: string;
  densityKgPerL: number;
  crPerTonne: number;
  crPerM3: number;
  priceTier: GoodsPriceTier;
  limitingAxis: GoodsLimitingAxis;
}

export interface GoodsStowageBenchmarkRow {
  stowage: string;
  count: number;
  medianCrPerTonne: number;
  medianCrPerM3: number;
  meanDensityKgPerL: number;
  highestValueGoodId: string;
  lowestValueGoodId: string;
}

export interface GoodsEconomyDensityBenchmark {
  totalBenchmarkedGoods: number;
  stapleCount: number;
  industrialCount: number;
  specialtyCount: number;
  luxuryHighCount: number;
  tiersCoveredCount: number;
  massLimitedCount: number;
  volumeLimitedCount: number;
  balancedAxisCount: number;
  topCrPerTonneGoodId: string;
  topCrPerTonne: number;
  topCrPerM3GoodId: string;
  topCrPerM3: number;
  minCrPerTonne: number;
  medianCrPerTonne: number;
  priceSpreadRatio: number;
  diversityScore: number;
  diversityGrade: GoodsCatalogReadinessGrade;
  stowageRows: GoodsStowageBenchmarkRow[];
  entries: GoodsDensityEntryMetric[];
  summary: string;
  markdown: string;
}

function medianIntGoods(sortedAsc: readonly number[]): number {
  const n = sortedAsc.length;
  if (n === 0) return 0;
  const mid = Math.floor(n / 2);
  if (n % 2 === 1) return sortedAsc[mid]!;
  return roundAwayFromZero((sortedAsc[mid - 1]! + sortedAsc[mid]!) / 2);
}

/**
 * Benchmark commodity price tiers (staple/industrial/specialty/luxury_high),
 * mass-vs-volume hold limiting balance, per-stowage value densities (cr/t & cr/m3),
 * and overall economy diversity across a Goods Table document.
 */
export function benchmarkGoodsEconomyDensity(
  doc: JsonValue | null | undefined,
): GoodsEconomyDensityBenchmark {
  const root = asRecord(doc);
  const rawGoods = Array.isArray(root.goods) ? root.goods : [];

  const entries: GoodsDensityEntryMetric[] = [];
  for (const item of rawGoods) {
    const g = asRecord(item);
    const id = typeof g.id === "string" ? g.id.trim() : "";
    if (!id) continue;
    const label = typeof g.label === "string" && g.label.trim() ? g.label.trim() : id;
    const family = typeof g.family === "string" ? g.family.trim() : "";
    const stowage =
      typeof g.stowage === "string" && g.stowage.trim() ? g.stowage.trim() : "stow.bulk";
    const goodClass =
      typeof g.class === "string" && g.class.trim() ? g.class.trim() : "trade";
    const measures = asRecord(g.measures);
    const massKg =
      typeof measures["si.mass_kg"] === "number" && Number.isFinite(measures["si.mass_kg"])
        ? measures["si.mass_kg"]
        : 0;
    const volL =
      typeof measures["si.volume_l"] === "number" && Number.isFinite(measures["si.volume_l"])
        ? measures["si.volume_l"]
        : 0;
    const refMajor =
      typeof g.reference_major === "number" && Number.isFinite(g.reference_major)
        ? g.reference_major
        : 0;
    if (massKg <= 0 || volL <= 0 || refMajor <= 0) continue;

    const densityKgPerL = round2Goods(massKg / volL);
    const crPerTonne = roundAwayFromZero((refMajor * 1000) / massKg);
    const crPerM3 = roundAwayFromZero((refMajor * 1000) / volL);
    const priceTier: GoodsPriceTier =
      crPerTonne < 100
        ? "staple"
        : crPerTonne < 500
          ? "industrial"
          : crPerTonne < 2000
            ? "specialty"
            : "luxury_high";

    // Dray hold weigh-out vs cube-out threshold: 100,000 kg / 120,000 L = 5/6 kg/L
    const massProd = massKg * 120000;
    const volProd = volL * 100000;
    const limitingAxis: GoodsLimitingAxis =
      Math.abs(massProd - volProd) < 1e-6
        ? "balanced"
        : massProd > volProd
          ? "mass"
          : "volume";

    entries.push({
      id,
      label,
      family,
      stowage,
      goodClass,
      densityKgPerL,
      crPerTonne,
      crPerM3,
      priceTier,
      limitingAxis,
    });
  }

  entries.sort((a, b) => b.crPerTonne - a.crPerTonne || compareOrdinal(a.id, b.id));

  let stapleCount = 0;
  let industrialCount = 0;
  let specialtyCount = 0;
  let luxuryHighCount = 0;
  let massLimitedCount = 0;
  let volumeLimitedCount = 0;
  let balancedAxisCount = 0;

  let topCrPerTonneGoodId = "";
  let topCrPerTonne = 0;
  let topCrPerM3GoodId = "";
  let topCrPerM3 = 0;
  let minCrPerTonne = 0;

  const byStowage = new Map<string, GoodsDensityEntryMetric[]>();

  for (const e of entries) {
    if (e.priceTier === "staple") stapleCount++;
    else if (e.priceTier === "industrial") industrialCount++;
    else if (e.priceTier === "specialty") specialtyCount++;
    else luxuryHighCount++;

    if (e.limitingAxis === "mass") massLimitedCount++;
    else if (e.limitingAxis === "volume") volumeLimitedCount++;
    else balancedAxisCount++;

    if (
      !topCrPerTonneGoodId ||
      e.crPerTonne > topCrPerTonne ||
      (e.crPerTonne === topCrPerTonne && compareOrdinal(e.id, topCrPerTonneGoodId) < 0)
    ) {
      topCrPerTonne = e.crPerTonne;
      topCrPerTonneGoodId = e.id;
    }
    if (
      !topCrPerM3GoodId ||
      e.crPerM3 > topCrPerM3 ||
      (e.crPerM3 === topCrPerM3 && compareOrdinal(e.id, topCrPerM3GoodId) < 0)
    ) {
      topCrPerM3 = e.crPerM3;
      topCrPerM3GoodId = e.id;
    }

    const bucket = byStowage.get(e.stowage) ?? [];
    bucket.push(e);
    byStowage.set(e.stowage, bucket);
  }

  const allCrAsc = entries.map((e) => e.crPerTonne).sort((a, b) => a - b);
  if (allCrAsc.length > 0) minCrPerTonne = allCrAsc[0]!;
  const medianCrPerTonne = medianIntGoods(allCrAsc);
  const priceSpreadRatio =
    minCrPerTonne > 0 ? round2Goods(topCrPerTonne / minCrPerTonne) : 0;

  const stowageRows: GoodsStowageBenchmarkRow[] = [];
  const stowKeys = [...byStowage.keys()].sort(compareOrdinal);
  for (const stow of stowKeys) {
    const bucket = byStowage.get(stow)!;
    const crT = bucket.map((b) => b.crPerTonne).sort((a, b) => a - b);
    const crM = bucket.map((b) => b.crPerM3).sort((a, b) => a - b);
    let densSum = 0;
    let hi: GoodsDensityEntryMetric | null = null;
    let lo: GoodsDensityEntryMetric | null = null;
    for (const b of bucket) {
      densSum += b.densityKgPerL;
      if (
        !hi ||
        b.crPerTonne > hi.crPerTonne ||
        (b.crPerTonne === hi.crPerTonne && compareOrdinal(b.id, hi.id) < 0)
      ) {
        hi = b;
      }
      if (
        !lo ||
        b.crPerTonne < lo.crPerTonne ||
        (b.crPerTonne === lo.crPerTonne && compareOrdinal(b.id, lo.id) < 0)
      ) {
        lo = b;
      }
    }
    stowageRows.push({
      stowage: stow,
      count: bucket.length,
      medianCrPerTonne: medianIntGoods(crT),
      medianCrPerM3: medianIntGoods(crM),
      meanDensityKgPerL: round2Goods(densSum / bucket.length),
      highestValueGoodId: hi?.id ?? "",
      lowestValueGoodId: lo?.id ?? "",
    });
  }

  const tiersCoveredCount =
    (stapleCount > 0 ? 1 : 0) +
    (industrialCount > 0 ? 1 : 0) +
    (specialtyCount > 0 ? 1 : 0) +
    (luxuryHighCount > 0 ? 1 : 0);

  const totalBenchmarkedGoods = entries.length;
  let diversityScore = 0;
  if (totalBenchmarkedGoods > 0) {
    const tierPts = tiersCoveredCount * 15;
    const axisPts = (massLimitedCount > 0 ? 10 : 0) + (volumeLimitedCount > 0 ? 10 : 0);
    const stowPts = Math.min(20, stowageRows.length * 5);
    diversityScore = Math.max(0, Math.min(100, tierPts + axisPts + stowPts));
  }
  const diversityGrade: GoodsCatalogReadinessGrade =
    diversityScore >= 90
      ? "A"
      : diversityScore >= 75
        ? "B"
        : diversityScore >= 60
          ? "C"
          : diversityScore >= 40
            ? "D"
            : "F";

  const summary =
    totalBenchmarkedGoods === 0
      ? "No valid priced commodities to benchmark."
      : `Economy Density ${diversityGrade} (${diversityScore}%): ${totalBenchmarkedGoods} goods · Tiers ${tiersCoveredCount}/4 (${stapleCount} staple / ${industrialCount} ind / ${specialtyCount} spec / ${luxuryHighCount} high) · Axis ${massLimitedCount}M/${volumeLimitedCount}V · Spread ${priceSpreadRatio.toFixed(2)}x`;

  const mdLines: string[] = [
    "### Goods Economy Value-Density & Stowage Benchmark",
    "",
    summary,
  ];
  if (stowageRows.length > 0) {
    mdLines.push(
      "",
      "| Stowage | Goods | Med cr/t | Med cr/m3 | Avg kg/L | Top Good |",
      "| --- | ---: | ---: | ---: | ---: | --- |",
    );
    for (const r of stowageRows) {
      mdLines.push(
        `| ${r.stowage} | ${r.count} | ${r.medianCrPerTonne} | ${r.medianCrPerM3} | ${r.meanDensityKgPerL.toFixed(2)} | ${r.highestValueGoodId} |`,
      );
    }
  }

  return {
    totalBenchmarkedGoods,
    stapleCount,
    industrialCount,
    specialtyCount,
    luxuryHighCount,
    tiersCoveredCount,
    massLimitedCount,
    volumeLimitedCount,
    balancedAxisCount,
    topCrPerTonneGoodId,
    topCrPerTonne,
    topCrPerM3GoodId,
    topCrPerM3,
    minCrPerTonne,
    medianCrPerTonne,
    priceSpreadRatio,
    diversityScore,
    diversityGrade,
    stowageRows,
    entries,
    summary,
    markdown: mdLines.join("\n"),
  };
}
