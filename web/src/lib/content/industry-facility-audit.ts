// Industry Recipe Facility Load, Margin, Canonical Schema & Credit-Per-Hour Balance Auditor
// + 1-Click Pack-Wide Industry Healer for `industry/recipes-v2.json` and `relays/manufacture-v1.json`.
import type { JsonValue } from "../proto";
import { computeRecipeEconomics } from "./catalog-editor";
import type { GoodCatalogEntry } from "./store";
import {
  buildSupplyChainGraph,
  expandSupplyChainBom,
  rebalanceUnderwaterRecipes,
  type SupplyChainGraph,
} from "./supply-chain-graph";

export const KNOWN_OUTPUT_LOTS = ["pooled", "each"] as const;
/** Engine bounds from `crates/tacsim/src/pack.rs` (`MAX_RECIPE_LINES`, `MAX_RECIPE_UNITS`). */
export const MAX_RECIPE_LINES = 16;
export const MAX_RECIPE_UNITS = 1_000_000_000;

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
  errorCount: number;
  warningCount: number;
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

function findDuplicateCommodities(lines: unknown): string[] {
  if (!Array.isArray(lines)) return [];
  const seen = new Set<string>();
  const dups = new Set<string>();
  for (const raw of lines) {
    const rec = asRecord(raw);
    const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
    if (!comm) continue;
    if (seen.has(comm)) dups.add(comm);
    else seen.add(comm);
  }
  return [...dups];
}

function findNonPositiveUnitCommodities(lines: unknown): string[] {
  if (!Array.isArray(lines)) return [];
  const bad: string[] = [];
  for (const raw of lines) {
    const rec = asRecord(raw);
    const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
    const units = typeof rec.units === "number" && Number.isFinite(rec.units) ? rec.units : 0;
    if (comm && units <= 0 && !bad.includes(comm)) {
      bad.push(comm);
    }
  }
  return bad;
}

function findOverMaxUnitCommodities(lines: unknown): string[] {
  if (!Array.isArray(lines)) return [];
  const bad: string[] = [];
  for (const raw of lines) {
    const rec = asRecord(raw);
    const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
    const units = typeof rec.units === "number" && Number.isFinite(rec.units) ? rec.units : 0;
    if (comm && units > MAX_RECIPE_UNITS && !bad.includes(comm)) {
      bad.push(comm);
    }
  }
  return bad;
}

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isKitCommodity(id: string, goodById: Map<string, GoodCatalogEntry>): boolean {
  if (id.startsWith("tacsim.hull_kit.")) return true;
  return goodById.get(id)?.class === "kit";
}

function findSelfCycleCommodities(inputs: unknown, outputs: unknown): string[] {
  if (!Array.isArray(inputs) || !Array.isArray(outputs)) return [];
  const inSet = new Set<string>();
  for (const raw of inputs) {
    const comm = typeof asRecord(raw).commodity === "string" ? String(asRecord(raw).commodity).trim() : "";
    if (comm) inSet.add(comm);
  }
  const overlap: string[] = [];
  for (const raw of outputs) {
    const comm = typeof asRecord(raw).commodity === "string" ? String(asRecord(raw).commodity).trim() : "";
    if (comm && inSet.has(comm) && !overlap.includes(comm)) overlap.push(comm);
  }
  return overlap;
}

/**
 * Audit every `recipe` entry in an industry pack across facility capabilities,
 * canonical schema invariants, gross margins, commodity references, and credit-per-work-unit outliers.
 */
export function auditIndustryPack(
  doc: JsonValue | null,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
): IndustryPackAuditReport {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const goodById = new Map<string, GoodCatalogEntry>();
  for (const g of goodsCatalog) goodById.set(g.id, g);

  interface RecipeEval {
    id: string;
    label: string;
    requires: string[];
    rawWorkUnits: number;
    workUnits: number;
    outputLots: string | null;
    dupInputs: string[];
    dupOutputs: string[];
    nonPositiveUnitComms: string[];
    overMaxUnitComms: string[];
    selfCycleComms: string[];
    outputsKit: boolean;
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
      ? Array.from(
          new Set(
            def.requires
              .filter((r): r is string => typeof r === "string" && r.trim().length > 0)
              .map((r) => r.trim()),
          ),
        )
      : [];
    const rawWorkUnits = typeof def.work_units === "number" && Number.isFinite(def.work_units)
      ? def.work_units
      : 0;
    const outputLots = typeof def.output_lots === "string" ? def.output_lots : null;
    const outputsKit = econ.outputs.some((o) => isKitCommodity(o.commodity, goodById));
    evals.push({
      id,
      label,
      requires: reqs,
      rawWorkUnits,
      workUnits: econ.workUnits,
      outputLots,
      dupInputs: findDuplicateCommodities(def.inputs),
      dupOutputs: findDuplicateCommodities(def.outputs),
      nonPositiveUnitComms: Array.from(
        new Set([
          ...findNonPositiveUnitCommodities(def.inputs),
          ...findNonPositiveUnitCommodities(def.outputs),
        ]),
      ),
      overMaxUnitComms: Array.from(
        new Set([
          ...findOverMaxUnitCommodities(def.inputs),
          ...findOverMaxUnitCommodities(def.outputs),
        ]),
      ),
      selfCycleComms: findSelfCycleCommodities(def.inputs, def.outputs),
      outputsKit,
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
      errorCount: 0,
      warningCount: 0,
      medianCrPerHour: 0,
      facilities: [],
      findings: [],
      balanceScore: 100,
    };
  }

  const positiveRates = evals
    .filter((e) => !e.outputsKit && e.unknownCommodities.length === 0 && e.crPerHour > 0)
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
    if (ev.inputCount > MAX_RECIPE_LINES || ev.outputCount > MAX_RECIPE_LINES) {
      findings.push({
        severity: "error",
        code: "TOO_MANY_RECIPE_LINES",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} exceeds loader limit of ${MAX_RECIPE_LINES} lines per side (${ev.inputCount} in / ${ev.outputCount} out).`,
      });
    }
    if (ev.rawWorkUnits <= 0) {
      findings.push({
        severity: "error",
        code: "NON_POSITIVE_WORK_UNITS",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} has non-positive work_units (${ev.rawWorkUnits}).`,
      });
    } else if (ev.rawWorkUnits > MAX_RECIPE_UNITS) {
      findings.push({
        severity: "error",
        code: "WORK_UNITS_EXCEEDS_MAX",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} work_units (${ev.rawWorkUnits}) exceeds loader max ${MAX_RECIPE_UNITS}.`,
      });
    }
    if (ev.dupInputs.length > 0 || ev.dupOutputs.length > 0) {
      const merged = [...ev.dupInputs, ...ev.dupOutputs];
      findings.push({
        severity: "warning",
        code: "DUPLICATE_RECIPE_IO",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} repeats commodity line(s): ${merged.join(", ")}.`,
      });
    }
    if (ev.nonPositiveUnitComms.length > 0) {
      findings.push({
        severity: "error",
        code: "NON_POSITIVE_IO_UNITS",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} has non-positive units on: ${ev.nonPositiveUnitComms.join(", ")}.`,
      });
    }
    if (ev.overMaxUnitComms.length > 0) {
      findings.push({
        severity: "error",
        code: "IO_UNITS_EXCEEDS_MAX",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} exceeds loader max ${MAX_RECIPE_UNITS} units on: ${ev.overMaxUnitComms.join(", ")}.`,
      });
    }
    if (ev.selfCycleComms.length > 0) {
      findings.push({
        severity: "warning",
        code: "SELF_CYCLE_RECIPE",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} lists ${ev.selfCycleComms.join(", ")} in both inputs and outputs.`,
      });
    }
    if (ev.outputLots !== null && ev.outputLots !== "pooled" && ev.outputLots !== "each") {
      findings.push({
        severity: "error",
        code: "INVALID_OUTPUT_LOTS",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} has invalid output_lots "${ev.outputLots}" (expected pooled or each).`,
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
      !ev.outputsKit &&
      goodsCatalog.length > 0 &&
      ev.unknownCommodities.length === 0 &&
      ev.grossMarginCr < 0
    ) {
      underwaterCount += 1;
      findings.push({
        severity: "warning",
        code: "UNDERWATER_RECIPE",
        recipeId: ev.id,
        label: ev.label,
        message: `${ev.label} runs underwater at global reference prices (${ev.grossMarginCr} cr / ${ev.marginPct}% margin).`,
      });
    } else if (
      !ev.outputsKit &&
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
    .sort(([a], [b]) => compareOrdinal(a, b))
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
    errorCount: errCount,
    warningCount: warnCount,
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

function mergeRecipeIoLines(lines: unknown): {
  merged: Array<{ commodity: string; units: number }>;
  changed: boolean;
} {
  if (!Array.isArray(lines)) return { merged: [], changed: false };
  const byComm = new Map<string, number>();
  let changed = false;
  for (const raw of lines) {
    const rec = asRecord(raw);
    const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
    const rawUnits = typeof rec.units === "number" && Number.isFinite(rec.units) ? rec.units : 0;
    const units = Math.max(1, Math.min(MAX_RECIPE_UNITS, Math.round(rawUnits)));
    if (!comm) {
      changed = true;
      continue;
    }
    if (rec.units !== units) changed = true;
    if (byComm.has(comm)) changed = true;
    byComm.set(comm, Math.min(MAX_RECIPE_UNITS, (byComm.get(comm) ?? 0) + units));
  }
  const merged = [...byComm.entries()].map(([commodity, units]) => ({ commodity, units }));
  return { merged, changed };
}

/**
 * 1-click pack-wide industry recipe healer: merges duplicate I/O lines, fixes
 * non-positive work_units, normalizes output_lots, seeds `tacsim.works` on
 * unassigned recipes, and rebalances cr/hr outliers.
 */
export function repairIndustryPack(
  doc: JsonValue,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
  targetCrPerHour = 120,
): { doc: JsonValue; fixedCount: number } {
  const beforeAudit = auditIndustryPack(doc, goodsCatalog);
  const outlierIds = new Set(
    beforeAudit.findings
      .filter((f) => f.code === "CR_PER_HOUR_OUTLIER")
      .map((f) => f.recipeId),
  );

  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  let fixedCount = 0;

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    if (entry.kind !== "recipe") continue;
    const def = asRecord(entry.def);

    const inRes = mergeRecipeIoLines(def.inputs);
    if (inRes.changed && inRes.merged.length > 0) {
      def.inputs = inRes.merged;
      fixedCount++;
    }
    const outRes = mergeRecipeIoLines(def.outputs);
    if (outRes.changed && outRes.merged.length > 0) {
      def.outputs = outRes.merged;
      fixedCount++;
    }

    if (typeof def.output_lots === "string" && def.output_lots !== "pooled" && def.output_lots !== "each") {
      const hasSerialOut = outRes.merged.some(
        (l) => l.commodity.startsWith("tacsim.part.") || l.commodity.startsWith("tacsim.hull_kit."),
      );
      def.output_lots = hasSerialOut ? "each" : "pooled";
      fixedCount++;
    }

    const reqs = Array.isArray(def.requires)
      ? Array.from(
          new Set(
            def.requires
              .filter((r): r is string => typeof r === "string" && r.trim().length > 0)
              .map((r) => r.trim()),
          ),
        )
      : [];
    if (reqs.length === 0) {
      const isHull = outRes.merged.some((l) => l.commodity.startsWith("tacsim.hull_kit."));
      def.requires = [isHull ? "tacsim.yard" : "tacsim.works"];
      fixedCount++;
    }

    const rawWu = typeof def.work_units === "number" && Number.isFinite(def.work_units) ? def.work_units : 0;
    if (rawWu <= 0 || rawWu > MAX_RECIPE_UNITS || outlierIds.has(id)) {
      const econ = computeRecipeEconomics(def as JsonValue, [...goodsCatalog]);
      const baseValue = econ.grossMarginCr > 0 ? econ.grossMarginCr : econ.outputValueCr;
      const nextWu =
        rawWu > MAX_RECIPE_UNITS && !outlierIds.has(id)
          ? MAX_RECIPE_UNITS
          : baseValue > 0
            ? Math.max(1, Math.min(MAX_RECIPE_UNITS, Math.round(baseValue / Math.max(10, targetCrPerHour))))
            : 1;
      if (nextWu !== rawWu) {
        def.work_units = nextWu;
        fixedCount++;
      }
    }
  }

  return { doc: fixedCount > 0 ? (next as JsonValue) : doc, fixedCount };
}

// =========================================================================
// Industry Recipe Archetype Presets & Supply-Chain Bottleneck Balancer (PR 151)
// =========================================================================

export type IndustryRecipePresetId =
  | "ore_milling"
  | "alloy_smelting"
  | "munitions_run"
  | "cannon_assembly";

export interface IndustryRecipePresetMeta {
  id: IndustryRecipePresetId;
  shortLabel: string;
  label: string;
  facility: string;
  outputLots: "pooled" | "each";
  workUnits: number;
  inputs: ReadonlyArray<{ commodity: string; units: number }>;
  outputs: ReadonlyArray<{ commodity: string; units: number }>;
}

export const INDUSTRY_RECIPE_PRESETS: ReadonlyArray<IndustryRecipePresetMeta> = [
  {
    id: "ore_milling",
    shortLabel: "+ Ore Milling",
    label: "Metal Ore Milling",
    facility: "tacsim.works",
    outputLots: "pooled",
    workUnits: 2,
    inputs: [{ commodity: "metal_ore", units: 10 }],
    outputs: [{ commodity: "metals", units: 4 }],
  },
  {
    id: "alloy_smelting",
    shortLabel: "+ Alloy Smelting",
    label: "Structural Alloy Smelting",
    facility: "tacsim.works",
    outputLots: "pooled",
    workUnits: 4,
    inputs: [
      { commodity: "metals", units: 5 },
      { commodity: "carbon_ore", units: 2 },
    ],
    outputs: [{ commodity: "structural_alloys", units: 4 }],
  },
  {
    id: "munitions_run",
    shortLabel: "+ 105mm Ammo",
    label: "105 mm HE Munitions Run",
    facility: "tacsim.works",
    outputLots: "pooled",
    workUnits: 45,
    inputs: [
      { commodity: "structural_alloys", units: 1 },
      { commodity: "carbon_ore", units: 1 },
      { commodity: "volatiles", units: 1 },
    ],
    outputs: [{ commodity: "ammo_he_105", units: 40 }],
  },
  {
    id: "cannon_assembly",
    shortLabel: "+ Cannon Assembly",
    label: "105 mm Cannon Mount Assembly",
    facility: "tacsim.yard",
    outputLots: "each",
    workUnits: 120,
    inputs: [
      { commodity: "structural_alloys", units: 20 },
      { commodity: "industrial_parts", units: 15 },
    ],
    outputs: [{ commodity: "tacsim.part.weapon.cannon_105", units: 1 }],
  },
];

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function round2(val: number): number {
  return roundAwayFromZero(val * 100) / 100;
}

/**
 * Stamps a canonical zero-warning industry facility recipe preset into a rules
 * pack with a collision-free entry ID (`<id>`, `<id>_2`, ...).
 */
export function stampIndustryRecipePreset(
  doc: JsonValue,
  presetId: IndustryRecipePresetId,
): { doc: JsonValue; createdRecipeId: string } {
  const meta =
    INDUSTRY_RECIPE_PRESETS.find((p) => p.id === presetId) ??
    INDUSTRY_RECIPE_PRESETS[0]!;
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);

  let createdRecipeId: string = meta.id;
  if (Object.prototype.hasOwnProperty.call(entries, createdRecipeId)) {
    let suffix = 2;
    while (Object.prototype.hasOwnProperty.call(entries, `${meta.id}_${suffix}`)) {
      suffix += 1;
    }
    createdRecipeId = `${meta.id}_${suffix}`;
  }

  entries[createdRecipeId] = {
    kind: "recipe",
    def: {
      label: meta.label,
      requires: [meta.facility],
      work_units: meta.workUnits,
      output_lots: meta.outputLots,
      inputs: meta.inputs.map((l) => ({ commodity: l.commodity, units: l.units })),
      outputs: meta.outputs.map((l) => ({ commodity: l.commodity, units: l.units })),
    },
  };
  next.entries = entries;
  return { doc: next as JsonValue, createdRecipeId };
}

export interface SupplyBottleneckRow {
  commodity: string;
  producedPerHour: number;
  consumedPerHour: number;
  netPerHour: number;
  coveragePct: number;
  bottlenecked: boolean;
  producerCount: number;
  consumerCount: number;
}

export interface SupplyChainBottleneckReport {
  intermediates: SupplyBottleneckRow[];
  bottleneckCount: number;
  worstBottleneckCommodity: string | null;
  balancedChainScore: number;
}

/**
 * Computes hourly production vs consumption across every intermediate commodity
 * (both produced and consumed by recipes in the pack) to spot throughput bottlenecks.
 */
export function analyzeSupplyChainBottlenecks(
  doc: JsonValue | null,
): SupplyChainBottleneckReport {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);

  const flow = new Map<
    string,
    { prod: number; cons: number; prodCount: number; consCount: number }
  >();
  const ensure = (comm: string) => {
    let cur = flow.get(comm);
    if (!cur) {
      cur = { prod: 0, cons: 0, prodCount: 0, consCount: 0 };
      flow.set(comm, cur);
    }
    return cur;
  };

  for (const raw of Object.values(entries)) {
    const entry = asRecord(raw);
    if (entry.kind !== "recipe") continue;
    const def = asRecord(entry.def);
    const wu = Math.max(
      1,
      typeof def.work_units === "number" && Number.isFinite(def.work_units)
        ? def.work_units
        : 1,
    );

    if (Array.isArray(def.inputs)) {
      const seenIn = new Set<string>();
      for (const rawIn of def.inputs) {
        const rec = asRecord(rawIn);
        const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
        const units =
          typeof rec.units === "number" && Number.isFinite(rec.units)
            ? Math.max(0, rec.units)
            : 0;
        if (!comm || units <= 0) continue;
        const f = ensure(comm);
        f.cons += units / wu;
        if (!seenIn.has(comm)) {
          seenIn.add(comm);
          f.consCount += 1;
        }
      }
    }

    if (Array.isArray(def.outputs)) {
      const seenOut = new Set<string>();
      for (const rawOut of def.outputs) {
        const rec = asRecord(rawOut);
        const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
        const units =
          typeof rec.units === "number" && Number.isFinite(rec.units)
            ? Math.max(0, rec.units)
            : 0;
        if (!comm || units <= 0) continue;
        const f = ensure(comm);
        f.prod += units / wu;
        if (!seenOut.has(comm)) {
          seenOut.add(comm);
          f.prodCount += 1;
        }
      }
    }
  }

  const intermediates: SupplyBottleneckRow[] = [];
  for (const [commodity, f] of [...flow.entries()].sort(([a], [b]) =>
    compareOrdinal(a, b),
  )) {
    if (f.prodCount <= 0 || f.consCount <= 0) continue;
    const producedPerHour = round2(f.prod);
    const consumedPerHour = round2(f.cons);
    const netPerHour = round2(f.prod - f.cons);
    const coveragePct =
      f.cons > 0 ? Math.min(999, roundAwayFromZero((f.prod / f.cons) * 100)) : 100;
    const bottlenecked = f.prod + 1e-9 < f.cons;
    intermediates.push({
      commodity,
      producedPerHour,
      consumedPerHour,
      netPerHour,
      coveragePct,
      bottlenecked,
      producerCount: f.prodCount,
      consumerCount: f.consCount,
    });
  }

  let bottleneckCount = 0;
  let worstBottleneckCommodity: string | null = null;
  let worstPct = Infinity;
  for (const row of intermediates) {
    if (row.bottlenecked) {
      bottleneckCount += 1;
      if (row.coveragePct < worstPct) {
        worstPct = row.coveragePct;
        worstBottleneckCommodity = row.commodity;
      }
    }
  }

  const balancedChainScore =
    intermediates.length === 0
      ? 100
      : Math.max(0, 100 - bottleneckCount * 20);

  return {
    intermediates,
    bottleneckCount,
    worstBottleneckCommodity,
    balancedChainScore,
  };
}

export interface AutoBalancePackResult {
  doc: JsonValue;
  adjustedCount: number;
  previousMedianCrPerHour: number;
  nextMedianCrPerHour: number;
}

/**
 * Rebalances `work_units` across every priced, positive-margin, non-kit recipe
 * in an industry pack to target a steady `targetCrPerHour` economy band.
 */
export function autoBalanceAllRecipeWorkUnits(
  doc: JsonValue,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
  targetCrPerHour = 120,
): AutoBalancePackResult {
  const before = auditIndustryPack(doc, goodsCatalog);
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);
  const goodById = new Map<string, GoodCatalogEntry>();
  for (const g of goodsCatalog) goodById.set(g.id, g);
  const safeTarget = Math.max(10, targetCrPerHour);
  let adjustedCount = 0;

  for (const [, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    if (entry.kind !== "recipe") continue;
    const def = asRecord(entry.def);
    const econ = computeRecipeEconomics(def as JsonValue, [...goodsCatalog]);
    const outputsKit = econ.outputs.some((o) => isKitCommodity(o.commodity, goodById));
    if (outputsKit || econ.unknownCommodities.length > 0 || econ.grossMarginCr <= 0) {
      continue;
    }
    const nextWu = Math.max(
      1,
      Math.min(MAX_RECIPE_UNITS, roundAwayFromZero(econ.grossMarginCr / safeTarget)),
    );
    const curWu =
      typeof def.work_units === "number" && Number.isFinite(def.work_units)
        ? def.work_units
        : 0;
    if (nextWu !== curWu) {
      def.work_units = nextWu;
      adjustedCount += 1;
    }
  }

  const outDoc = adjustedCount > 0 ? (next as JsonValue) : doc;
  const after = auditIndustryPack(outDoc, goodsCatalog);
  return {
    doc: outDoc,
    adjustedCount,
    previousMedianCrPerHour: before.medianCrPerHour,
    nextMedianCrPerHour: after.medianCrPerHour,
  };
}

// =========================================================================
// Unified Industry Facility & Supply-Chain Readiness Scorecard &
// 1-Click 4-Stage Full Industry Healer (PR 213, Engine #95)
// =========================================================================

export type IndustryReadinessGrade = "A" | "B" | "C" | "D" | "F";

export type IndustryReadinessFindingCode =
  | "EMPTY_INDUSTRY_PACK"
  | "EMPTY_RECIPE_IO"
  | "TOO_MANY_RECIPE_LINES"
  | "NON_POSITIVE_WORK_UNITS"
  | "WORK_UNITS_EXCEEDS_MAX"
  | "DUPLICATE_RECIPE_IO"
  | "NON_POSITIVE_IO_UNITS"
  | "IO_UNITS_EXCEEDS_MAX"
  | "SELF_CYCLE_RECIPE"
  | "INVALID_OUTPUT_LOTS"
  | "MISSING_FACILITY_REQ"
  | "UNPRICED_COMMODITY"
  | "UNDERWATER_RECIPE"
  | "CR_PER_HOUR_OUTLIER"
  | "SUPPLY_CHAIN_BOTTLENECK"
  | "MULTI_HOP_BOM_CYCLE";

export interface IndustryReadinessFinding {
  severity: "error" | "warning";
  code: IndustryReadinessFindingCode;
  recipeId: string;
  label: string;
  message: string;
  autoFixable: boolean;
}

export interface IndustryPackReadinessReport {
  audit: IndustryPackAuditReport;
  supply: SupplyChainGraph;
  bottlenecks: SupplyChainBottleneckReport;
  recipeCount: number;
  facilityCount: number;
  commodityCount: number;
  edgeCount: number;
  intermediateCount: number;
  bottleneckCount: number;
  underwaterCount: number;
  outlierCount: number;
  unpricedCommodityCount: number;
  maxChainDepth: number;
  bomCycleCommodities: string[];
  averageMarginPct: number;
  medianCrPerHour: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: IndustryReadinessGrade;
  readyForRelease: boolean;
  findings: IndustryReadinessFinding[];
  nextPriorityAction: string;
}

export interface IndustryPackFullHealResult {
  doc: JsonValue;
  changed: boolean;
  stampedStarterChain: boolean;
  seededRecipesCount: number;
  structuralFixCount: number;
  schemaFixCount: number;
  underwaterFixedCount: number;
  convergenceFixCount: number;
  totalFixes: number;
  beforeScore: number;
  afterScore: number;
  beforeGrade: IndustryReadinessGrade;
  afterGrade: IndustryReadinessGrade;
}

const ALWAYS_AUTOFIX_CODES = new Set<string>([
  "EMPTY_INDUSTRY_PACK",
  "EMPTY_RECIPE_IO",
  "TOO_MANY_RECIPE_LINES",
  "NON_POSITIVE_WORK_UNITS",
  "WORK_UNITS_EXCEEDS_MAX",
  "DUPLICATE_RECIPE_IO",
  "NON_POSITIVE_IO_UNITS",
  "IO_UNITS_EXCEEDS_MAX",
  "SELF_CYCLE_RECIPE",
  "INVALID_OUTPUT_LOTS",
  "MISSING_FACILITY_REQ",
  "CR_PER_HOUR_OUTLIER",
]);

function gradeFromIndustryScore(score: number): IndustryReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function extractValidCommodities(lines: unknown): string[] {
  if (!Array.isArray(lines)) return [];
  const out: string[] = [];
  for (const raw of lines) {
    const rec = asRecord(raw);
    const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
    if (comm) out.push(comm);
  }
  return out;
}

/**
 * Unified release readiness scorecard combining facility/schema/margin audit,
 * commodity supply-chain DAG, multi-hop BOM cycle check, and intermediate
 * throughput bottleneck analysis.
 */
export function analyzeIndustryPackReadiness(
  doc: JsonValue,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
): IndustryPackReadinessReport {
  const audit = auditIndustryPack(doc, goodsCatalog);
  const supply = buildSupplyChainGraph(doc, [...goodsCatalog]);
  const bottlenecks = analyzeSupplyChainBottlenecks(doc);

  const goodById = new Map<string, GoodCatalogEntry>();
  for (const g of goodsCatalog) goodById.set(g.id, g);

  const root = asRecord(doc);
  const entries = asRecord(root.entries);

  // Identify self-cycle commodities across all recipes so we don't double-flag
  // a single-recipe self-cycle as a multi-hop BOM cycle.
  const selfCycleCommsAll = new Set<string>();
  const underwaterFixableIds = new Set<string>();
  const underwaterSet = new Set(supply.underwaterRecipeIds);

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    if (entry.kind !== "recipe") continue;
    const def = asRecord(entry.def);
    const inComms = new Set(extractValidCommodities(def.inputs));
    const outComms = extractValidCommodities(def.outputs);
    for (const c of outComms) {
      if (inComms.has(c)) selfCycleCommsAll.add(c);
    }
    if (underwaterSet.has(id)) {
      const hasPricedOutput = outComms.some(
        (c) => (goodById.get(c)?.reference_major ?? 0) > 0,
      );
      if (hasPricedOutput) underwaterFixableIds.add(id);
    }
  }

  // Evaluate BOM depth & true multi-hop cycles across every produced commodity.
  // Exclude same-recipe self-loop edges (already flagged as auto-fixable SELF_CYCLE_RECIPE)
  // so downstream commodities of a self-looping recipe are not falsely marked as unfixable multi-hop cycles.
  const supplyNoSelfLoop: SupplyChainGraph =
    selfCycleCommsAll.size === 0
      ? supply
      : {
          ...supply,
          recipes: supply.recipes.map((rec) => {
            const outSet = new Set(rec.outputs.map((o) => o.commodity));
            return {
              ...rec,
              inputs: rec.inputs.filter((i) => !outSet.has(i.commodity)),
            };
          }),
        };

  const producedSet = new Set<string>();
  for (const rec of supply.recipes) {
    for (const ol of rec.outputs) {
      if (ol.commodity && ol.units > 0) producedSet.add(ol.commodity);
    }
  }
  const producedSorted = [...producedSet].sort(compareOrdinal);
  let maxChainDepth = 0;
  const bomCycleCommodities: string[] = [];
  for (const comm of producedSorted) {
    const bom = expandSupplyChainBom(supplyNoSelfLoop, comm, 1);
    if (bom.chainDepth > maxChainDepth) maxChainDepth = bom.chainDepth;
    if (bom.hasCycle) {
      bomCycleCommodities.push(comm);
    }
  }

  const findings: IndustryReadinessFinding[] = [];
  for (const f of audit.findings) {
    const code = f.code as IndustryReadinessFindingCode;
    const autoFixable =
      ALWAYS_AUTOFIX_CODES.has(code) ||
      (code === "UNDERWATER_RECIPE" && underwaterFixableIds.has(f.recipeId));
    findings.push({
      severity: f.severity,
      code,
      recipeId: f.recipeId,
      label: f.label,
      message: f.message,
      autoFixable,
    });
  }

  if (audit.recipeCount === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_INDUSTRY_PACK",
      recipeId: "",
      label: "Industry Pack",
      message: "Industry pack contains no recipes; stamp starter smelting/alloy chain.",
      autoFixable: true,
    });
  }

  for (const row of bottlenecks.intermediates) {
    if (!row.bottlenecked) continue;
    findings.push({
      severity: "warning",
      code: "SUPPLY_CHAIN_BOTTLENECK",
      recipeId: "",
      label: row.commodity,
      message: `${row.commodity} supply bottleneck (${row.producedPerHour}/hr produced vs ${row.consumedPerHour}/hr consumed, ${row.coveragePct}% coverage).`,
      autoFixable: false,
    });
  }

  for (const comm of bomCycleCommodities) {
    findings.push({
      severity: "error",
      code: "MULTI_HOP_BOM_CYCLE",
      recipeId: "",
      label: comm,
      message: `Multi-hop cyclic BOM detected for ${comm}; break circular recipe dependency.`,
      autoFixable: false,
    });
  }

  let totalErrors = 0;
  let totalWarnings = 0;
  let autoFixableCount = 0;
  for (const f of findings) {
    if (f.severity === "error") totalErrors += 1;
    else totalWarnings += 1;
    if (f.autoFixable) autoFixableCount += 1;
  }

  const readinessScore = Math.max(0, 100 - totalErrors * 15 - totalWarnings * 6);
  const grade = gradeFromIndustryScore(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 80;

  let nextPriorityAction: string;
  if (totalErrors === 0 && totalWarnings === 0) {
    nextPriorityAction =
      "Industry pack is release-ready with balanced margins and clean supply flow.";
  } else if (audit.recipeCount === 0) {
    nextPriorityAction =
      "Run Heal Industry Pack to stamp the starter ore-milling and alloy-smelting chain.";
  } else if (autoFixableCount > 0) {
    nextPriorityAction = `Run Heal Industry Pack to auto-repair ${autoFixableCount} structural, margin, and outlier issue(s).`;
  } else if (bomCycleCommodities.length > 0) {
    nextPriorityAction = `Break circular multi-hop BOM dependency on ${bomCycleCommodities[0]}.`;
  } else if (bottlenecks.bottleneckCount > 0) {
    nextPriorityAction = `Expand producer capacity or tune work_units for bottlenecked intermediate ${bottlenecks.worstBottleneckCommodity}.`;
  } else if (supply.unpricedCommodities.length > 0) {
    nextPriorityAction = `Register reference prices in market/goods.json for ${supply.unpricedCommodities.length} unpriced commodity(s).`;
  } else {
    nextPriorityAction = `Review remaining ${findings.length} industry audit finding(s) before release.`;
  }

  return {
    audit,
    supply,
    bottlenecks,
    recipeCount: audit.recipeCount,
    facilityCount: audit.facilities.length,
    commodityCount: supply.commodities.length,
    edgeCount: supply.edges.length,
    intermediateCount: bottlenecks.intermediates.length,
    bottleneckCount: bottlenecks.bottleneckCount,
    underwaterCount: audit.underwaterCount,
    outlierCount: audit.outlierCount,
    unpricedCommodityCount: supply.unpricedCommodities.length,
    maxChainDepth,
    bomCycleCommodities,
    averageMarginPct: supply.averageMarginPct,
    medianCrPerHour: audit.medianCrPerHour,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
    nextPriorityAction,
  };
}

/**
 * 1-click 4-stage full industry pack healer:
 * 1) Bootstrap empty packs with starter smelting/alloy chain + backfill empty I/O & break self-cycles
 * 2) Canonical schema/bounds/facility/outlier repair + post-merge 16-line cap trim
 * 3) Rebalance underwater priced non-kit recipes to positive target margin
 * 4) Post-rebalance outlier convergence loop (up to 3 passes) for guaranteed idempotency
 */
export function healIndustryPackFull(
  doc: JsonValue,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
  targetCrPerHour = 120,
  targetMarginPct = 25,
): IndustryPackFullHealResult {
  const before = analyzeIndustryPackReadiness(doc, goodsCatalog);
  if (typeof doc !== "object" || doc === null || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      stampedStarterChain: false,
      seededRecipesCount: 0,
      structuralFixCount: 0,
      schemaFixCount: 0,
      underwaterFixedCount: 0,
      convergenceFixCount: 0,
      totalFixes: 0,
      beforeScore: before.readinessScore,
      afterScore: before.readinessScore,
      beforeGrade: before.grade,
      afterGrade: before.grade,
    };
  }

  let workDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  const workRoot = workDoc as Record<string, unknown>;
  if (
    typeof workRoot.entries !== "object" ||
    workRoot.entries === null ||
    Array.isArray(workRoot.entries)
  ) {
    workRoot.entries = {};
  }

  let stampedStarterChain = false;
  let seededRecipesCount = 0;
  let structuralFixCount = 0;

  // Stage 1a: Empty pack bootstrap
  const initialEntries = workRoot.entries as Record<string, unknown>;
  let recipeCount = 0;
  for (const raw of Object.values(initialEntries)) {
    if (asRecord(raw).kind === "recipe") recipeCount += 1;
  }
  if (recipeCount === 0) {
    workDoc = stampIndustryRecipePreset(workDoc, "ore_milling").doc;
    workDoc = stampIndustryRecipePreset(workDoc, "alloy_smelting").doc;
    stampedStarterChain = true;
    seededRecipesCount = 2;
  }

  // Stage 1b: Structural I/O backfill & self-cycle break
  const s1Entries = (workDoc as Record<string, unknown>).entries as Record<string, unknown>;
  const s1Keys = Object.keys(s1Entries).sort(compareOrdinal);
  for (const id of s1Keys) {
    const raw = s1Entries[id];
    const entry = asRecord(raw);
    if (entry.kind !== "recipe") continue;
    if (typeof entry.def !== "object" || entry.def === null || Array.isArray(entry.def)) {
      entry.def = {
        label: id,
        requires: ["tacsim.works"],
        work_units: 1,
        output_lots: "pooled",
        inputs: [{ commodity: "carbon_ore", units: 2 }],
        outputs: [{ commodity: "structural_alloys", units: 1 }],
      };
      structuralFixCount += 1;
      continue;
    }
    const def = entry.def as Record<string, unknown>;
    let inComms = extractValidCommodities(def.inputs);
    let outComms = extractValidCommodities(def.outputs);

    if (inComms.length === 0) {
      const outSet = new Set(outComms);
      const fallbackIn =
        ["carbon_ore", "metal_ore", "metals"].find((c) => !outSet.has(c)) ?? "carbon_ore";
      def.inputs = [{ commodity: fallbackIn, units: 2 }];
      inComms = [fallbackIn];
      structuralFixCount += 1;
    }

    if (outComms.length === 0) {
      const inSet = new Set(inComms);
      const fallbackOut =
        ["structural_alloys", "industrial_parts", "metals"].find((c) => !inSet.has(c)) ??
        "structural_alloys";
      def.outputs = [{ commodity: fallbackOut, units: 1 }];
      outComms = [fallbackOut];
      structuralFixCount += 1;
    }

    const inSet = new Set(inComms);
    const outSet = new Set(outComms);
    const overlapSet = new Set<string>();
    for (const c of outSet) {
      if (inSet.has(c)) overlapSet.add(c);
    }
    if (overlapSet.size > 0) {
      const hasNonOverlapIn = inComms.some((c) => !overlapSet.has(c));
      const hasNonOverlapOut = outComms.some((c) => !overlapSet.has(c));
      if (hasNonOverlapIn && Array.isArray(def.inputs)) {
        def.inputs = def.inputs.filter((item) => {
          const rec = asRecord(item);
          const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
          return comm.length > 0 && !overlapSet.has(comm);
        });
        structuralFixCount += 1;
      } else if (hasNonOverlapOut && Array.isArray(def.outputs)) {
        def.outputs = def.outputs.filter((item) => {
          const rec = asRecord(item);
          const comm = typeof rec.commodity === "string" ? rec.commodity.trim() : "";
          return comm.length > 0 && !overlapSet.has(comm);
        });
        structuralFixCount += 1;
      } else {
        const replacementOut = inSet.has("structural_alloys")
          ? "industrial_parts"
          : "structural_alloys";
        def.outputs = [{ commodity: replacementOut, units: 1 }];
        structuralFixCount += 1;
      }
    }
  }

  // Stage 2a: Canonical schema, duplicate merge, unit bounds, facility & outlier repair
  const s2 = repairIndustryPack(workDoc, goodsCatalog, targetCrPerHour);
  workDoc = s2.doc;
  const schemaFixCount = s2.fixedCount;

  // Stage 2b: Post-merge 16-line cap trim
  const s2Clone = JSON.parse(JSON.stringify(workDoc)) as Record<string, unknown>;
  const s2Entries = asRecord(s2Clone.entries);
  let trimmedAny = false;
  for (const id of Object.keys(s2Entries).sort(compareOrdinal)) {
    const entry = asRecord(s2Entries[id]);
    if (entry.kind !== "recipe") continue;
    const def = asRecord(entry.def);
    if (Array.isArray(def.inputs) && def.inputs.length > MAX_RECIPE_LINES) {
      def.inputs = def.inputs.slice(0, MAX_RECIPE_LINES);
      structuralFixCount += 1;
      trimmedAny = true;
    }
    if (Array.isArray(def.outputs) && def.outputs.length > MAX_RECIPE_LINES) {
      def.outputs = def.outputs.slice(0, MAX_RECIPE_LINES);
      structuralFixCount += 1;
      trimmedAny = true;
    }
  }
  if (trimmedAny) workDoc = s2Clone as JsonValue;

  // Stage 3: Underwater margin rebalance
  const s3 = rebalanceUnderwaterRecipes(workDoc, goodsCatalog, targetMarginPct);
  workDoc = s3.doc;
  const underwaterFixedCount = s3.fixedRecipeCount;

  // Stage 4: Post-rebalance outlier & bounds convergence (up to 3 passes)
  let convergenceFixCount = 0;
  for (let pass = 0; pass < 3; pass += 1) {
    const conv = repairIndustryPack(workDoc, goodsCatalog, targetCrPerHour);
    if (conv.fixedCount === 0) break;
    workDoc = conv.doc;
    convergenceFixCount += conv.fixedCount;
  }

  const totalFixes =
    seededRecipesCount +
    structuralFixCount +
    schemaFixCount +
    underwaterFixedCount +
    convergenceFixCount;
  const changed = totalFixes > 0;
  const finalDoc = changed ? workDoc : doc;
  const after = analyzeIndustryPackReadiness(finalDoc, goodsCatalog);

  return {
    doc: finalDoc,
    changed,
    stampedStarterChain,
    seededRecipesCount,
    structuralFixCount,
    schemaFixCount,
    underwaterFixedCount,
    convergenceFixCount,
    totalFixes,
    beforeScore: before.readinessScore,
    afterScore: after.readinessScore,
    beforeGrade: before.grade,
    afterGrade: after.grade,
  };
}
