// Industry Recipe Facility Load, Margin & Credit-Per-Hour Balance Auditor
// for `industry/recipes-v2.json` and `industry/hulls-v2.json` (Content Studio PR 43).
import type { JsonValue } from "../proto";
import { computeRecipeEconomics } from "./catalog-editor";
import type { GoodCatalogEntry } from "./store";

export interface IndustryFacilitySummary {
  facility: string;
  recipeCount: number;
  totalWorkUnits: number;
  avgMarginPct: number;
  avgCrPerHour: number;
}

export interface IndustryAuditFinding {
  severity: "error" | "warning";
  code: string;
  recipeId: string;
  label: string;
  message: string;
}

export interface IndustryPackAuditReport {
  recipeCount: number;
  underwaterCount: number;
  outlierCount: number;
  medianCrPerHour: number;
  facilities: IndustryFacilitySummary[];
  findings: IndustryAuditFinding[];
  balanceScore: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function median(values: number[]): number {
  if (values.length === 0) return 0;
  const sorted = [...values].sort((a, b) => a - b);
  const mid = Math.floor(sorted.length / 2);
  if (sorted.length % 2 === 1) return sorted[mid] ?? 0;
  return ((sorted[mid - 1] ?? 0) + (sorted[mid] ?? 0)) / 2;
}

/**
 * Audit every `recipe` entry in an industry pack across facility capabilities,
 * gross margins, commodity references, and credit-per-work-unit outliers.
 */
export function auditIndustryPack(
  doc: JsonValue | null,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
): IndustryPackAuditReport {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);

  interface RecipeEval {
    id: string;
    label: string;
    requires: string[];
    workUnits: number;
    grossMarginCr: number;
    marginPct: number;
    crPerHour: number;
    inputCount: number;
    outputCount: number;
    unknownCommodities: string[];
  }

  const evals: RecipeEval[] = [];
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    if (entry.kind !== "recipe") continue;
    const def = asRecord(entry.def);
    const econ = computeRecipeEconomics(def as JsonValue, [...goodsCatalog]);
    const label = typeof def.label === "string" && def.label ? def.label : id;
    const reqs = Array.isArray(def.requires)
      ? def.requires.filter((r): r is string => typeof r === "string" && r.trim().length > 0)
      : [];
    evals.push({
      id,
      label,
      requires: reqs,
      workUnits: econ.workUnits,
      grossMarginCr: econ.grossMarginCr,
      marginPct: econ.marginPct,
      crPerHour: econ.valuePerWorkUnitCr,
      inputCount: econ.inputs.length,
      outputCount: econ.outputs.length,
      unknownCommodities: econ.unknownCommodities,
    });
  }

  if (evals.length === 0) {
    return {
      recipeCount: 0,
      underwaterCount: 0,
      outlierCount: 0,
      medianCrPerHour: 0,
      facilities: [],
      findings: [],
      balanceScore: 100,
    };
  }

  const positiveRates = evals
    .filter((e) => e.unknownCommodities.length === 0 && e.crPerHour > 0)
    .map((e) => e.crPerHour);
  const medianCrPerHour = Number(median(positiveRates).toFixed(1));
  const outlierThreshold =
    positiveRates.length >= 3 ? Math.max(500, medianCrPerHour * 3) : 500;

  const facMap = new Map<
    string,
    { count: number; workUnits: number; marginSum: number; rateSum: number }
  >();
  const findings: IndustryAuditFinding[] = [];
  let underwaterCount = 0;
  let outlierCount = 0;

  for (const ev of evals) {
    const buckets = ev.requires.length > 0 ? ev.requires : ["unassigned"];
    for (const fac of buckets) {
      const acc = facMap.get(fac) ?? {
        count: 0,
        workUnits: 0,
        marginSum: 0,
        rateSum: 0,
      };
      acc.count += 1;
      acc.workUnits += ev.workUnits;
      acc.marginSum += ev.marginPct;
      acc.rateSum += ev.crPerHour;
      facMap.set(fac, acc);
    }

    if (ev.inputCount === 0 || ev.outputCount === 0) {
      findings.push({
        severity: "error",
        code: "EMPTY_RECIPE_IO",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} must declare both inputs and outputs.`,
      });
    }
    if (ev.requires.length === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_FACILITY_REQ",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} declares no required facility capability (e.g. tacsim.works).`,
      });
    }
    if (goodsCatalog.length > 0 && ev.unknownCommodities.length > 0) {
      findings.push({
        severity: "warning",
        code: "UNPRICED_COMMODITY",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} references unpriced/unknown commodity: ${ev.unknownCommodities.join(", ")}.`,
      });
    }
    if (
      goodsCatalog.length > 0 &&
      ev.unknownCommodities.length === 0 &&
      ev.grossMarginCr < 0
    ) {
      underwaterCount += 1;
      findings.push({
        severity: "error",
        code: "UNDERWATER_RECIPE",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} runs underwater (${ev.grossMarginCr} cr / ${ev.marginPct}% margin).`,
      });
    } else if (
      goodsCatalog.length > 0 &&
      ev.unknownCommodities.length === 0 &&
      ev.crPerHour > outlierThreshold
    ) {
      outlierCount += 1;
      findings.push({
        severity: "warning",
        code: "CR_PER_HOUR_OUTLIER",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} yields ${ev.crPerHour} cr/hr (> ${Math.round(outlierThreshold)} cr/hr ceiling).`,
      });
    }
  }

  const facilities: IndustryFacilitySummary[] = Array.from(facMap.entries())
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([facility, acc]) => ({
      facility,
      recipeCount: acc.count,
      totalWorkUnits: acc.workUnits,
      avgMarginPct: Number((acc.marginSum / acc.count).toFixed(1)),
      avgCrPerHour: Number((acc.rateSum / acc.count).toFixed(1)),
    }));

  const errCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warning").length;
  const balanceScore = Math.max(0, 100 - errCount * 15 - warnCount * 6);

  return {
    recipeCount: evals.length,
    underwaterCount,
    outlierCount,
    medianCrPerHour,
    facilities,
    findings,
    balanceScore,
  };
}

/** Rebalance a recipe's `work_units` to target a steady cr/IC-hour economy band. */
export function rebalanceRecipeWorkUnits(
  doc: JsonValue,
  recipeId: string,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
  targetCrPerHour = 120,
): { updated: JsonValue; nextWorkUnits: number } {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  const entry = asRecord(entries[recipeId]);
  const def = asRecord(entry.def);
  if (entry.kind !== "recipe") {
    return { updated: doc, nextWorkUnits: 1 };
  }
  const econ = computeRecipeEconomics(def as JsonValue, [...goodsCatalog]);
  const baseValue = econ.grossMarginCr > 0 ? econ.grossMarginCr : econ.outputValueCr;
  const nextWorkUnits = Math.max(
    1,
    Math.round(baseValue / Math.max(10, targetCrPerHour)),
  );
  def.work_units = nextWorkUnits;
  entry.def = def;
  entries[recipeId] = entry;
  next.entries = entries;
  return {
    updated: next as JsonValue,
    nextWorkUnits,
  };
}
