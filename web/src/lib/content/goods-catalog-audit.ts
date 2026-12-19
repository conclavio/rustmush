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
