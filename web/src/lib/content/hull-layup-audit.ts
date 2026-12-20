// Shipyard Hull Layup Bill-of-Materials & Dry-Mass Parity Auditor (doc 39 §4.7–§4.8, doc 48 PL.6).
// Pure DOM-free analyzer + 1-click deterministic repair for `industry/hulls-v2.json` rules packs.
import type { JsonValue } from "$lib/proto";
import type { GoodCatalogEntry, UnitCatalogEntry } from "$lib/content/store";

export const HULL_KIT_PREFIX = "tacsim.hull_kit.";
export const YARD_CAPABILITY = "tacsim.yard";
export const YARD_HEAVY_CAPABILITY = "tacsim.yard.heavy";
export const WORK_UNITS_PER_DAY = 24;
export const YARD_WORK_UNIT_CR = 68.75;
export const YARD_MARGIN_RATE = 0.25;
export const DEFAULT_ALLOYS_PRICE_CR = 450;
export const DEFAULT_FITTINGS_PRICE_CR = 520;

const LIGHT_HULL_IDS = new Set([
  "dray",
  "dray_p",
  "tv_prospector",
  "tv_escort",
  "tv_tender",
  "tv_wrecker",
]);

export type HullLayupFindingCode =
  | "MISSING_HULL_UNIT"
  | "KIT_OUTPUT_ID_MISMATCH"
  | "HULL_OUTPUT_NOT_EACH"
  | "MISSING_YARD_CAPABILITY"
  | "HEAVY_YARD_TIER_MISMATCH"
  | "WORK_UNITS_DRY_MASS_DRIFT"
  | "NON_POSITIVE_WORK_UNITS"
  | "NON_POSITIVE_INPUT_UNITS"
  | "DUPLICATE_INPUT_COMMODITY"
  | "ALLOY_FITTING_RATIO_DRIFT"
  | "BULK_EXCEEDS_DRY_MASS"
  | "MISSING_BULK_LINE";

export interface HullLayupFinding {
  severity: "error" | "warning";
  code: HullLayupFindingCode;
  entryId: string;
  message: string;
}

export interface HullLayupRow {
  entryId: string;
  label: string;
  kitCommodity: string;
  unitId: string;
  matchedUnit: boolean;
  unitClass: string;
  dryMassT: number;
  alloysT: number;
  fittingsT: number;
  totalBulkT: number;
  alloySharePct: number;
  expectedSharePct: number;
  workUnits: number;
  buildDays: number;
  expectedDays: number | null;
  expectedWorkUnits: number | null;
  yardTier: "standard" | "heavy" | "missing";
  expectedYardTier: "standard" | "heavy";
  outputLots: string;
  materialsCr: number;
  laborAndMarginCr: number;
  totalHullBillCr: number;
  costPerDryTonneCr: number;
}

export interface HullLayupAuditReport {
  isHullPack: boolean;
  hullCount: number;
  lightHullCount: number;
  heavyHullCount: number;
  matchedUnitCount: number;
  totalSlipwayHours: number;
  avgCostPerTonneCr: number;
  errorCount: number;
  warningCount: number;
  healthScore: number;
  rows: HullLayupRow[];
  findings: HullLayupFinding[];
}

export function expectedStructureSharePct(unitClass: string): number {
  const c = unitClass.trim().toLowerCase();
  if (c === "walker") return 70;
  if (c === "drone") return 65;
  return 75;
}

export function expectedHullYardTier(entryId: string): "standard" | "heavy" {
  return LIGHT_HULL_IDS.has(entryId) ? "standard" : "heavy";
}

export function expectedHullBuildDays(dryMassT: number): number {
  if (!Number.isFinite(dryMassT) || dryMassT <= 0) return 2;
  return Math.max(2, Math.ceil(dryMassT / 20));
}

function asRecord(value: unknown): Record<string, unknown> | null {
  return value && typeof value === "object" && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function isHullRecipeEntry(def: Record<string, unknown>): boolean {
  const outputs = Array.isArray(def.outputs) ? def.outputs : [];
  for (const line of outputs) {
    const rec = asRecord(line);
    if (rec && String(rec.commodity ?? "").startsWith(HULL_KIT_PREFIX)) {
      return true;
    }
  }
  const requires = Array.isArray(def.requires) ? def.requires : [];
  return requires.some((r) => String(r) === YARD_CAPABILITY);
}

export function auditHullLayupPack(
  doc: JsonValue | null,
  unitsCatalog: ReadonlyArray<UnitCatalogEntry> = [],
  goodsCatalog: ReadonlyArray<GoodCatalogEntry> = [],
): HullLayupAuditReport {
  const root = asRecord(doc);
  const entries = asRecord(root?.entries);
  if (!entries) {
    return {
      isHullPack: false,
      hullCount: 0,
      lightHullCount: 0,
      heavyHullCount: 0,
      matchedUnitCount: 0,
      totalSlipwayHours: 0,
      avgCostPerTonneCr: 0,
      errorCount: 0,
      warningCount: 0,
      healthScore: 100,
      rows: [],
      findings: [],
    };
  }

  const unitById = new Map<string, UnitCatalogEntry>();
  for (const u of unitsCatalog) {
    unitById.set(u.unit_id, u);
  }
  const goodPrice = new Map<string, number>();
  for (const g of goodsCatalog) {
    if (Number.isFinite(g.reference_major) && g.reference_major > 0) {
      goodPrice.set(g.id, g.reference_major);
    }
  }
  const alloysPrice = goodPrice.get("structural_alloys") ?? DEFAULT_ALLOYS_PRICE_CR;
  const fittingsPrice = goodPrice.get("industrial_parts") ?? DEFAULT_FITTINGS_PRICE_CR;

  const rows: HullLayupRow[] = [];
  const findings: HullLayupFinding[] = [];

  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    if (!entry || String(entry.kind ?? "") !== "recipe") continue;
    const def = asRecord(entry.def);
    if (!def || !isHullRecipeEntry(def)) continue;

    const label = String(def.label ?? entryId);
    const outputs = Array.isArray(def.outputs) ? def.outputs : [];
    const firstOut = asRecord(outputs[0]);
    const kitCommodity = String(firstOut?.commodity ?? "");
    const rawOutUnits = Number(firstOut?.units ?? 0);
    const outUnits = Number.isFinite(rawOutUnits) ? rawOutUnits : 0;
    const expectedKit = `${HULL_KIT_PREFIX}${entryId}`;

    const inputs = Array.isArray(def.inputs) ? def.inputs : [];
    let alloysT = 0;
    let fittingsT = 0;
    let hasBadInputLine = false;
    const seenInputComms = new Set<string>();
    const dupInputComms = new Set<string>();
    for (const rawLine of inputs) {
      const line = asRecord(rawLine);
      if (!line) {
        hasBadInputLine = true;
        continue;
      }
      const comm = String(line.commodity ?? "").trim();
      const rawQty = Number(line.units ?? 0);
      if (!comm || !Number.isFinite(rawQty) || rawQty <= 0) {
        hasBadInputLine = true;
      }
      const qty = Math.max(0, Number.isFinite(rawQty) ? rawQty : 0);
      if (comm) {
        if (seenInputComms.has(comm)) dupInputComms.add(comm);
        else seenInputComms.add(comm);
      }
      if (comm === "structural_alloys") alloysT += qty;
      else if (comm === "industrial_parts") fittingsT += qty;
    }

    const totalBulkT = alloysT + fittingsT;
    const unitId = `tacsim.unit.${entryId}`;
    const unit = unitById.get(unitId) ?? null;
    const rawUnitClass = unit?.class?.trim() ?? "";
    const unitClass =
      entryId.startsWith("biped_") && (!rawUnitClass || rawUnitClass === "armour" || rawUnitClass === "armor")
        ? "walker"
        : rawUnitClass || (entryId.startsWith("biped_") ? "walker" : "vehicle");
    const dryMassT = unit?.dry_mass_t ?? 0;
    const expectedSharePct = expectedStructureSharePct(unitClass);
    const alloySharePct = totalBulkT > 0 ? Math.round((alloysT / totalBulkT) * 100) : 0;

    const rawWorkUnits = Number(def.work_units ?? 0);
    const workUnits = Number.isFinite(rawWorkUnits) ? Math.max(0, rawWorkUnits) : 0;
    const buildDays = Math.round((workUnits / WORK_UNITS_PER_DAY) * 10) / 10;
    const expectedDays = dryMassT > 0 ? expectedHullBuildDays(dryMassT) : null;
    const expectedWorkUnits = expectedDays !== null ? expectedDays * WORK_UNITS_PER_DAY : null;

    const reqList = Array.isArray(def.requires) ? def.requires.map((r) => String(r)) : [];
    const hasYard = reqList.includes(YARD_CAPABILITY);
    const hasHeavy = reqList.includes(YARD_HEAVY_CAPABILITY);
    const yardTier: "standard" | "heavy" | "missing" = !hasYard
      ? "missing"
      : hasHeavy
        ? "heavy"
        : "standard";
    const expectedYardTier = expectedHullYardTier(entryId);
    const outputLots = String(def.output_lots ?? "pooled");

    const materialsCr = Math.round(alloysT * alloysPrice + fittingsT * fittingsPrice);
    const laborAndMarginCr = Math.round(
      workUnits * YARD_WORK_UNIT_CR * (1 + YARD_MARGIN_RATE),
    );
    const totalHullBillCr = materialsCr + laborAndMarginCr;
    const costPerDryTonneCr = dryMassT > 0 ? Math.round(totalHullBillCr / dryMassT) : 0;

    rows.push({
      entryId,
      label,
      kitCommodity,
      unitId,
      matchedUnit: unit !== null,
      unitClass,
      dryMassT,
      alloysT,
      fittingsT,
      totalBulkT,
      alloySharePct,
      expectedSharePct,
      workUnits,
      buildDays,
      expectedDays,
      expectedWorkUnits,
      yardTier,
      expectedYardTier,
      outputLots,
      materialsCr,
      laborAndMarginCr,
      totalHullBillCr,
      costPerDryTonneCr,
    });

    if (unitsCatalog.length > 0 && !unit) {
      findings.push({
        severity: "error",
        code: "MISSING_HULL_UNIT",
        entryId,
        message: `${entryId}: unit design "${unitId}" was not found in the active catalog.`,
      });
    }
    if (outputs.length !== 1 || kitCommodity !== expectedKit || outUnits !== 1) {
      findings.push({
        severity: "error",
        code: "KIT_OUTPUT_ID_MISMATCH",
        entryId,
        message: `${entryId}: hull recipe output should produce 1 x "${expectedKit}" (found ${outputs.length} line(s), first: ${outUnits} x "${kitCommodity || "none"}").`,
      });
    }
    if (outputLots !== "each") {
      findings.push({
        severity: "error",
        code: "HULL_OUTPUT_NOT_EACH",
        entryId,
        message: `${entryId}: hull kit output_lots is "${outputLots}" (must be "each" for serial lots).`,
      });
    }
    if (!hasYard) {
      findings.push({
        severity: "error",
        code: "MISSING_YARD_CAPABILITY",
        entryId,
        message: `${entryId}: missing required "${YARD_CAPABILITY}" facility capability.`,
      });
    } else if (yardTier !== expectedYardTier) {
      findings.push({
        severity: "warning",
        code: "HEAVY_YARD_TIER_MISMATCH",
        entryId,
        message: `${entryId}: requires ${yardTier} yard but Doc 48 PL.6 classifies it as ${expectedYardTier} yard.`,
      });
    }
    if (alloysT <= 0 || fittingsT <= 0) {
      findings.push({
        severity: "error",
        code: "MISSING_BULK_LINE",
        entryId,
        message: `${entryId}: hull layup requires positive structural_alloys and industrial_parts lines.`,
      });
    } else if (Math.abs(alloySharePct - expectedSharePct) > 8) {
      findings.push({
        severity: "warning",
        code: "ALLOY_FITTING_RATIO_DRIFT",
        entryId,
        message: `${entryId}: alloy share is ${alloySharePct}% vs ${expectedSharePct}% expected for ${unitClass} hulls.`,
      });
    }
    if (hasBadInputLine) {
      findings.push({
        severity: "error",
        code: "NON_POSITIVE_INPUT_UNITS",
        entryId,
        message: `${entryId}: hull recipe contains an input line with a missing commodity id or non-positive units.`,
      });
    }
    if (dupInputComms.size > 0) {
      findings.push({
        severity: "warning",
        code: "DUPLICATE_INPUT_COMMODITY",
        entryId,
        message: `${entryId}: duplicate input commodity line(s): ${[...dupInputComms].join(", ")}.`,
      });
    }
    if (workUnits <= 0) {
      findings.push({
        severity: "error",
        code: "NON_POSITIVE_WORK_UNITS",
        entryId,
        message: `${entryId}: work_units (${workUnits}h) must be positive.`,
      });
    } else if (expectedWorkUnits !== null && workUnits !== expectedWorkUnits) {
      findings.push({
        severity: "error",
        code: "WORK_UNITS_DRY_MASS_DRIFT",
        entryId,
        message: `${entryId}: work_units ${workUnits}h (${buildDays}d) drifts from ${expectedWorkUnits}h (${expectedDays}d) for ${dryMassT}t dry mass.`,
      });
    }
    if (dryMassT > 0 && totalBulkT > Math.ceil(dryMassT * 1.05) + 2) {
      findings.push({
        severity: "warning",
        code: "BULK_EXCEEDS_DRY_MASS",
        entryId,
        message: `${entryId}: bulk inputs (${totalBulkT}t) exceed dry mass (${dryMassT}t) plus 3% assembly loss.`,
      });
    }
  }

  const lightHullCount = rows.filter((r) => r.yardTier === "standard").length;
  const heavyHullCount = rows.filter((r) => r.yardTier === "heavy").length;
  const matchedUnitCount = rows.filter((r) => r.matchedUnit).length;
  const totalSlipwayHours = rows.reduce((sum, r) => sum + r.workUnits, 0);
  const pricedRows = rows.filter((r) => r.costPerDryTonneCr > 0);
  const avgCostPerTonneCr =
    pricedRows.length > 0
      ? Math.round(
          pricedRows.reduce((sum, r) => sum + r.costPerDryTonneCr, 0) / pricedRows.length,
        )
      : 0;
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const healthScore = Math.max(0, 100 - errorCount * 15 - warningCount * 6);

  return {
    isHullPack: rows.length > 0,
    hullCount: rows.length,
    lightHullCount,
    heavyHullCount,
    matchedUnitCount,
    totalSlipwayHours,
    avgCostPerTonneCr,
    errorCount,
    warningCount,
    healthScore,
    rows,
    findings,
  };
}

export function repairHullLayupPack(
  doc: JsonValue,
  unitsCatalog: ReadonlyArray<UnitCatalogEntry> = [],
): { doc: JsonValue; fixedCount: number } {
  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(cloned.entries);
  if (!entries) return { doc, fixedCount: 0 };

  const unitById = new Map<string, UnitCatalogEntry>();
  for (const u of unitsCatalog) {
    unitById.set(u.unit_id, u);
  }

  let fixedCount = 0;

  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asRecord(rawEntry);
    if (!entry || String(entry.kind ?? "") !== "recipe") continue;
    const def = asRecord(entry.def);
    if (!def || !isHullRecipeEntry(def)) continue;

    const unit = unitById.get(`tacsim.unit.${entryId}`) ?? null;
    const dryMassT = unit?.dry_mass_t ?? 0;
    const rawUnitClass = unit?.class?.trim() ?? "";
    const unitClass =
      entryId.startsWith("biped_") && (!rawUnitClass || rawUnitClass === "armour" || rawUnitClass === "armor")
        ? "walker"
        : rawUnitClass || (entryId.startsWith("biped_") ? "walker" : "vehicle");
    const expectedShare = expectedStructureSharePct(unitClass);

    // 1. Output lots must be "each"
    if (String(def.output_lots ?? "pooled") !== "each") {
      def.output_lots = "each";
      fixedCount++;
    }

    // 2. Output kit id & quantity (must be a single kit line)
    const expectedKit = `${HULL_KIT_PREFIX}${entryId}`;
    const outputs = Array.isArray(def.outputs) ? def.outputs : [];
    const firstOut = asRecord(outputs[0]);
    if (
      outputs.length !== 1 ||
      !firstOut ||
      String(firstOut.commodity ?? "") !== expectedKit ||
      Number(firstOut.units ?? 0) !== 1
    ) {
      def.outputs = [{ commodity: expectedKit, units: 1 }];
      fixedCount++;
    }

    // 3. Yard capability tier (Doc 48 PL.6)
    const expectedTier = expectedHullYardTier(entryId);
    const expectedReqs =
      expectedTier === "standard"
        ? [YARD_CAPABILITY]
        : [YARD_CAPABILITY, YARD_HEAVY_CAPABILITY];
    const currentReqs = Array.isArray(def.requires) ? def.requires.map((r) => String(r)) : [];
    if (
      currentReqs.length !== expectedReqs.length ||
      expectedReqs.some((r, idx) => currentReqs[idx] !== r)
    ) {
      def.requires = expectedReqs;
      fixedCount++;
    }

    // 4. Work units vs dry_mass_t (24h * max(2, ceil(dry_mass_t / 20))) or positive floor
    const rawWu = Number(def.work_units ?? 0);
    if (dryMassT > 0) {
      const expectedWu = expectedHullBuildDays(dryMassT) * WORK_UNITS_PER_DAY;
      if (!Number.isFinite(rawWu) || rawWu !== expectedWu) {
        def.work_units = expectedWu;
        fixedCount++;
      }
    } else if (!Number.isFinite(rawWu) || rawWu <= 0) {
      def.work_units = 2 * WORK_UNITS_PER_DAY;
      fixedCount++;
    }

    // 5. Structural alloys & industrial parts bulk balance + deduplicate input lines
    const inputs = Array.isArray(def.inputs) ? def.inputs : [];
    let alloysT = 0;
    let fittingsT = 0;
    let alloyLines = 0;
    let fittingLines = 0;
    const otherByComm = new Map<string, number>();
    let hadDupOther = false;
    let hadBadInput = false;
    for (const rawLine of inputs) {
      const line = asRecord(rawLine);
      if (!line) {
        hadBadInput = true;
        continue;
      }
      const comm = String(line.commodity ?? "").trim();
      const rawQty = Number(line.units ?? 0);
      if (!comm || !Number.isFinite(rawQty) || rawQty <= 0) {
        hadBadInput = true;
      }
      const qty = Math.max(0, Number.isFinite(rawQty) ? rawQty : 0);
      if (comm === "structural_alloys") {
        alloysT += qty;
        alloyLines++;
      } else if (comm === "industrial_parts") {
        fittingsT += qty;
        fittingLines++;
      } else if (comm) {
        if (otherByComm.has(comm)) hadDupOther = true;
        otherByComm.set(comm, (otherByComm.get(comm) ?? 0) + qty);
      }
    }

    const totalBulkT = alloysT + fittingsT;
    const currentShare = totalBulkT > 0 ? Math.round((alloysT / totalBulkT) * 100) : 0;
    const overMass = dryMassT > 0 && totalBulkT > Math.ceil(dryMassT * 1.05) + 2;
    const hasDupBulk = alloyLines > 1 || fittingLines > 1 || hadDupOther;

    if (
      alloysT <= 0 ||
      fittingsT <= 0 ||
      Math.abs(currentShare - expectedShare) > 8 ||
      overMass ||
      hasDupBulk ||
      hadBadInput
    ) {
      const needsRebalance = alloysT <= 0 || fittingsT <= 0 || Math.abs(currentShare - expectedShare) > 8 || overMass;
      const targetTotal = overMass
        ? Math.max(4, Math.round(dryMassT * 0.92))
        : totalBulkT > 0
          ? totalBulkT
          : dryMassT > 0
            ? Math.max(4, Math.round(dryMassT * 0.92))
            : 4;
      const nextAlloys = needsRebalance
        ? Math.max(1, Math.round((targetTotal * expectedShare) / 100))
        : alloysT;
      const nextFittings = needsRebalance ? Math.max(1, targetTotal - nextAlloys) : fittingsT;
      const mergedOthers = [...otherByComm.entries()].map(([commodity, units]) => ({
        commodity,
        units: Math.max(1, units),
      }));
      def.inputs = [
        { commodity: "structural_alloys", units: nextAlloys },
        { commodity: "industrial_parts", units: nextFittings },
        ...mergedOthers,
      ];
      fixedCount++;
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}

export type HullLayupPresetId =
  | "dray_hauler"
  | "prospector_rig"
  | "line_tank"
  | "biped_walker";

export interface HullLayupPreset {
  id: HullLayupPresetId;
  buttonLabel: string;
  baseEntryId: string;
  label: string;
  alloysT: number;
  fittingsT: number;
  workUnits: number;
}

export const HULL_LAYUP_PRESETS: readonly HullLayupPreset[] = [
  {
    id: "dray_hauler",
    buttonLabel: "+ Dray Hull",
    baseEntryId: "dray",
    label: "Dray hull",
    alloysT: 163,
    fittingsT: 55,
    workUnits: 288,
  },
  {
    id: "prospector_rig",
    buttonLabel: "+ Prospector",
    baseEntryId: "tv_prospector",
    label: "Prospector hull",
    alloysT: 5,
    fittingsT: 2,
    workUnits: 48,
  },
  {
    id: "line_tank",
    buttonLabel: "+ Line Tank",
    baseEntryId: "line_tank",
    label: "Line tank hull",
    alloysT: 20,
    fittingsT: 7,
    workUnits: 48,
  },
  {
    id: "biped_walker",
    buttonLabel: "+ Biped Walker",
    baseEntryId: "biped_mk1",
    label: "Mk1 biped hull",
    alloysT: 34,
    fittingsT: 15,
    workUnits: 72,
  },
];

/** Stamp a canonical zero-warning shipyard hull layup recipe into `industry/hulls-v2.json`. */
export function stampHullLayupPreset(
  doc: JsonValue,
  presetId: HullLayupPresetId | string,
): { doc: JsonValue; createdId: string } {
  const preset = HULL_LAYUP_PRESETS.find((p) => p.id === presetId);
  if (!preset) return { doc, createdId: "" };
  const root = asRecord(doc);
  if (!root) return { doc, createdId: "" };
  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(cloned.entries) ?? {};
  cloned.entries = entries;

  let createdId = preset.baseEntryId;
  let suffix = 2;
  while (Object.prototype.hasOwnProperty.call(entries, createdId)) {
    createdId = `${preset.baseEntryId}_${suffix++}`;
  }

  const tier = expectedHullYardTier(createdId);
  const requires =
    tier === "standard" ? [YARD_CAPABILITY] : [YARD_CAPABILITY, YARD_HEAVY_CAPABILITY];

  entries[createdId] = {
    kind: "recipe",
    def: {
      label: preset.label,
      output_lots: "each",
      inputs: [
        { commodity: "structural_alloys", units: preset.alloysT },
        { commodity: "industrial_parts", units: preset.fittingsT },
      ],
      outputs: [{ commodity: `${HULL_KIT_PREFIX}${createdId}`, units: 1 }],
      requires,
      work_units: preset.workUnits,
    },
  };

  return { doc: cloned as JsonValue, createdId };
}

export interface ShipyardQueueScheduleReport {
  standardSlipways: number;
  heavySlipways: number;
  totalHulls: number;
  standardHulls: number;
  heavyHulls: number;
  standardMakespanHours: number;
  standardMakespanDays: number;
  heavyMakespanHours: number;
  heavyMakespanDays: number;
  fleetMakespanHours: number;
  fleetMakespanDays: number;
  bottleneckTier: "standard" | "heavy" | "balanced";
  totalAlloysT: number;
  totalFittingsT: number;
  totalFleetBillCr: number;
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function lptMakespanHours(rows: readonly HullLayupRow[], slipwayCount: number): number {
  if (rows.length === 0 || slipwayCount <= 0) return 0;
  const sorted = [...rows].sort(
    (a, b) => b.workUnits - a.workUnits || compareOrdinal(a.entryId, b.entryId),
  );
  const loads = new Array<number>(slipwayCount).fill(0);
  for (const r of sorted) {
    let minIdx = 0;
    for (let i = 1; i < loads.length; i++) {
      if (loads[i]! < loads[minIdx]!) minIdx = i;
    }
    loads[minIdx] = loads[minIdx]! + Math.max(0, r.workUnits);
  }
  return Math.max(...loads);
}

/**
 * Schedule a full shipyard hull layup pack across parallel Standard and Heavy
 * slipways using deterministic Longest-Processing-Time-First bin packing.
 */
export function scheduleShipyardQueue(
  doc: JsonValue | null,
  standardSlipways = 2,
  heavySlipways = 1,
  unitsCatalog: ReadonlyArray<UnitCatalogEntry> = [],
  goodsCatalog: ReadonlyArray<GoodCatalogEntry> = [],
): ShipyardQueueScheduleReport {
  const stdCap = Math.max(1, Math.min(8, Math.round(standardSlipways)));
  const hvyCap = Math.max(1, Math.min(8, Math.round(heavySlipways)));
  const audit = auditHullLayupPack(doc, unitsCatalog, goodsCatalog);

  const stdRows = audit.rows.filter((r) => r.yardTier === "standard");
  const heavyRows = audit.rows.filter((r) => r.yardTier !== "standard");
  const standardMakespanHours = lptMakespanHours(stdRows, stdCap);
  const heavyMakespanHours = lptMakespanHours(heavyRows, hvyCap);
  const fleetMakespanHours = Math.max(standardMakespanHours, heavyMakespanHours);

  const standardMakespanDays = roundAwayFromZero((standardMakespanHours / WORK_UNITS_PER_DAY) * 10) / 10;
  const heavyMakespanDays = roundAwayFromZero((heavyMakespanHours / WORK_UNITS_PER_DAY) * 10) / 10;
  const fleetMakespanDays = roundAwayFromZero((fleetMakespanHours / WORK_UNITS_PER_DAY) * 10) / 10;
  const bottleneckTier: "standard" | "heavy" | "balanced" =
    standardMakespanHours > heavyMakespanHours
      ? "standard"
      : heavyMakespanHours > standardMakespanHours
        ? "heavy"
        : "balanced";

  let totalAlloysT = 0;
  let totalFittingsT = 0;
  let totalFleetBillCr = 0;
  for (const r of audit.rows) {
    totalAlloysT += r.alloysT;
    totalFittingsT += r.fittingsT;
    totalFleetBillCr += r.totalHullBillCr;
  }

  return {
    standardSlipways: stdCap,
    heavySlipways: hvyCap,
    totalHulls: audit.rows.length,
    standardHulls: stdRows.length,
    heavyHulls: heavyRows.length,
    standardMakespanHours,
    standardMakespanDays,
    heavyMakespanHours,
    heavyMakespanDays,
    fleetMakespanHours,
    fleetMakespanDays,
    bottleneckTier,
    totalAlloysT,
    totalFittingsT,
    totalFleetBillCr,
  };
}

// =========================================================================
// Shipyard Hull Layup Fleet Coverage & Slipway Readiness + 1-Click Full
// Fleet Hull Sync & BOM Healer (Engine #81 / PR 199)
// =========================================================================

export type HullLayupReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface HullLayupReadinessReport {
  audit: HullLayupAuditReport;
  queue: ShipyardQueueScheduleReport;
  eligibleFleetUnitIds: string[];
  uncoveredUnitIds: string[];
  orphanHullEntryIds: string[];
  fleetCoveragePct: number;
  stdSlipwayUtilizationPct: number;
  heavySlipwayUtilizationPct: number;
  bomFindingsCount: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: HullLayupReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface HullLayupFleetHealResult {
  doc: JsonValue;
  changed: boolean;
  totalFixes: number;
  bomFixes: number;
  prunedOrphanIds: string[];
  synthesizedEntryIds: string[];
  beforeScore: number;
  afterScore: number;
  summary: string;
}

const EXEMPT_SHIPYARD_UNIT_PATTERNS = [
  "drone",
  "carrier",
  "target",
  "relay",
  "corvette",
  "halcyon",
  "raider",
  "station",
];

const EXEMPT_SHIPYARD_CLASSES = new Set(["capital", "station", "drone"]);

/** Returns true when a catalog unit design should have a shipyard hull layup recipe. */
export function isShipyardBuildableUnit(unit: UnitCatalogEntry | null | undefined): boolean {
  if (!unit || !unit.unit_id || !unit.unit_id.startsWith("tacsim.unit.")) return false;
  const cls = (unit.class ?? "").trim().toLowerCase();
  if (EXEMPT_SHIPYARD_CLASSES.has(cls)) return false;
  const low = unit.unit_id.toLowerCase();
  for (const pat of EXEMPT_SHIPYARD_UNIT_PATTERNS) {
    if (low.includes(pat)) return false;
  }
  return true;
}

function hullReadinessGrade(score: number): HullLayupReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 65) return "C";
  if (score >= 50) return "D";
  return "F";
}

function resolveHullUnitClass(entryId: string, rawClass: string): string {
  const c = rawClass.trim();
  if (entryId.startsWith("biped_") && (!c || c === "armour" || c === "armor")) {
    return "walker";
  }
  return c || (entryId.startsWith("biped_") ? "walker" : "vehicle");
}

function buildSynthesizedHullRecipe(entryId: string, unit: UnitCatalogEntry): Record<string, unknown> {
  const unitClass = resolveHullUnitClass(entryId, unit.class ?? "");
  const dryMassT = Number.isFinite(unit.dry_mass_t) && unit.dry_mass_t > 0 ? unit.dry_mass_t : 40;
  const expectedShare = expectedStructureSharePct(unitClass);
  const targetTotal = Math.max(4, roundAwayFromZero(dryMassT * 0.92));
  const alloysT = Math.max(1, roundAwayFromZero((targetTotal * expectedShare) / 100));
  const fittingsT = Math.max(1, targetTotal - alloysT);
  const workUnits = expectedHullBuildDays(dryMassT) * WORK_UNITS_PER_DAY;
  const tier = expectedHullYardTier(entryId);
  const requires =
    tier === "standard" ? [YARD_CAPABILITY] : [YARD_CAPABILITY, YARD_HEAVY_CAPABILITY];
  const rawLabel = (unit.label ?? "").trim();
  const label =
    rawLabel.length > 0
      ? rawLabel.toLowerCase().endsWith("hull")
        ? rawLabel
        : `${rawLabel} hull`
      : `${entryId} hull`;

  return {
    kind: "recipe",
    def: {
      label,
      output_lots: "each",
      inputs: [
        { commodity: "structural_alloys", units: alloysT },
        { commodity: "industrial_parts", units: fittingsT },
      ],
      outputs: [{ commodity: `${HULL_KIT_PREFIX}${entryId}`, units: 1 }],
      requires,
      work_units: workUnits,
    },
  };
}

/**
 * Compute a Shipyard Hull Layup Fleet Coverage & Slipway Readiness scorecard across
 * BOM invariants, fleet buildability coverage, orphan hull recipes, and slipway tier
 * utilization balance (Engine #81).
 */
export function analyzeHullLayupReadiness(
  doc: JsonValue | null,
  unitsCatalog: ReadonlyArray<UnitCatalogEntry> = [],
  goodsCatalog: ReadonlyArray<GoodCatalogEntry> = [],
  standardSlipways = 2,
  heavySlipways = 1,
): HullLayupReadinessReport {
  const audit = auditHullLayupPack(doc, unitsCatalog, goodsCatalog);
  const queue = scheduleShipyardQueue(
    doc,
    standardSlipways,
    heavySlipways,
    unitsCatalog,
    goodsCatalog,
  );

  const authoredEntryIds = new Set(audit.rows.map((r) => r.entryId));
  const eligibleFleetUnitIds = unitsCatalog
    .filter((u) => isShipyardBuildableUnit(u))
    .map((u) => u.unit_id)
    .sort(compareOrdinal);
  const uncoveredUnitIds = eligibleFleetUnitIds.filter((uid) => {
    const entryId = uid.slice("tacsim.unit.".length);
    return !authoredEntryIds.has(entryId);
  });
  const orphanHullEntryIds =
    unitsCatalog.length > 0
      ? audit.rows
          .filter((r) => !r.matchedUnit)
          .map((r) => r.entryId)
          .sort(compareOrdinal)
      : [];

  const fleetCoveragePct =
    eligibleFleetUnitIds.length > 0
      ? roundAwayFromZero(
          ((eligibleFleetUnitIds.length - uncoveredUnitIds.length) /
            eligibleFleetUnitIds.length) *
            100,
        )
      : 100;

  const stdSlipwayUtilizationPct =
    queue.fleetMakespanHours > 0
      ? roundAwayFromZero((queue.standardMakespanHours / queue.fleetMakespanHours) * 100)
      : 100;
  const heavySlipwayUtilizationPct =
    queue.fleetMakespanHours > 0
      ? roundAwayFromZero((queue.heavyMakespanHours / queue.fleetMakespanHours) * 100)
      : 100;

  const bomFindingsCount = audit.findings.filter((f) => f.code !== "MISSING_HULL_UNIT").length;
  const autoFixableCount =
    bomFindingsCount + uncoveredUnitIds.length + orphanHullEntryIds.length;

  const readinessScore = Math.max(
    0,
    Math.min(100, audit.healthScore - uncoveredUnitIds.length * 10),
  );
  const grade = hullReadinessGrade(readinessScore);
  const readyForRelease =
    audit.isHullPack &&
    audit.errorCount === 0 &&
    uncoveredUnitIds.length === 0 &&
    readinessScore >= 80;

  let nextPriorityAction = "Shipyard hull layup fleet checks passed";
  if (autoFixableCount > 0) {
    nextPriorityAction = `Heal ${autoFixableCount} shipyard hull layup issue(s) in 1 click`;
  } else if (!audit.isHullPack) {
    nextPriorityAction = "Stamp a shipyard hull layup recipe to initialize this pack";
  }

  return {
    audit,
    queue,
    eligibleFleetUnitIds,
    uncoveredUnitIds,
    orphanHullEntryIds,
    fleetCoveragePct,
    stdSlipwayUtilizationPct,
    heavySlipwayUtilizationPct,
    bomFindingsCount,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent Shipyard Hull Layup Fleet Pack Healer: repairs existing hull BOM,
 * work-unit, output-lot, and yard-tier defects, prunes orphan hull recipes absent from the
 * active unit catalog, and synthesizes canonical Doc 39/48 hull layup recipes for every
 * uncovered buildable unit design (Engine #81).
 */
export function healHullLayupFleetPack(
  doc: JsonValue,
  unitsCatalog: ReadonlyArray<UnitCatalogEntry> = [],
  goodsCatalog: ReadonlyArray<GoodCatalogEntry> = [],
): HullLayupFleetHealResult {
  const before = analyzeHullLayupReadiness(doc, unitsCatalog, goodsCatalog);
  const beforeScore = before.readinessScore;

  // Stage 1: Repair existing hull BOM/tier/work_units/output invariants
  const baseRepaired = repairHullLayupPack(doc, unitsCatalog);
  const bomFixes = baseRepaired.fixedCount;

  const workingDoc =
    bomFixes > 0
      ? (baseRepaired.doc as Record<string, unknown>)
      : (JSON.parse(JSON.stringify(doc)) as Record<string, unknown>);
  const entries = asRecord(workingDoc.entries) ?? {};
  workingDoc.entries = entries;

  // Stage 2: Prune orphan hull recipes whose unit no longer exists in catalog
  const prunedOrphanIds: string[] = [];
  for (const orphanId of before.orphanHullEntryIds) {
    if (Object.prototype.hasOwnProperty.call(entries, orphanId)) {
      delete entries[orphanId];
      prunedOrphanIds.push(orphanId);
    }
  }

  // Stage 3: Synthesize missing hull layup recipes for uncovered buildable fleet units
  const unitById = new Map<string, UnitCatalogEntry>();
  for (const u of unitsCatalog) unitById.set(u.unit_id, u);
  const synthesizedEntryIds: string[] = [];
  for (const uid of before.uncoveredUnitIds) {
    const entryId = uid.slice("tacsim.unit.".length);
    const unit = unitById.get(uid);
    if (!entryId || !unit || Object.prototype.hasOwnProperty.call(entries, entryId)) continue;
    entries[entryId] = buildSynthesizedHullRecipe(entryId, unit);
    synthesizedEntryIds.push(entryId);
  }

  const totalFixes = bomFixes + prunedOrphanIds.length + synthesizedEntryIds.length;
  if (totalFixes === 0) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      bomFixes: 0,
      prunedOrphanIds: [],
      synthesizedEntryIds: [],
      beforeScore,
      afterScore: beforeScore,
      summary: "Shipyard hull layup fleet pack is already clean (0 fixes needed).",
    };
  }

  const nextDoc = workingDoc as unknown as JsonValue;
  const after = analyzeHullLayupReadiness(nextDoc, unitsCatalog, goodsCatalog);
  const summaryParts: string[] = [];
  if (bomFixes > 0) summaryParts.push(`repaired ${bomFixes} BOM/tier invariant(s)`);
  if (prunedOrphanIds.length > 0) summaryParts.push(`pruned ${prunedOrphanIds.length} orphan hull(s)`);
  if (synthesizedEntryIds.length > 0) summaryParts.push(`synthesized ${synthesizedEntryIds.length} missing hull(s)`);

  return {
    doc: nextDoc,
    changed: true,
    totalFixes,
    bomFixes,
    prunedOrphanIds,
    synthesizedEntryIds,
    beforeScore,
    afterScore: after.readinessScore,
    summary: `Healed shipyard hull pack (${summaryParts.join(", ")}): ${beforeScore}% -> ${after.readinessScore}% (Grade ${after.grade}).`,
  };
}
