// Governed Hardware Economics (Class I/II/III core pricing, monthly die caps,
// per-class die-chain materials, and hardware recipe scaling) + Entanglement
// Relay Network Topology & Link-Budget Analyzer (Content Studio PR 21).
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";

export interface DieChainLine {
  good: string;
  units: number;
  unitPriceCr: number;
  lineTotalCr: number;
  known: boolean;
}

export interface HardwareClassTierSummary {
  classIndex: number;
  classLabel: string;
  coreMinor: number;
  corePriceCr: number;
  corePctOfTank: number;
  integrationFeeCr: number;
  monthlyDies: number;
  monthlyCapValueCr: number;
  materialCostCr: number;
  grossMarginCr: number;
  marginPct: number;
  dieChain: DieChainLine[];
}

export interface GovernedHardwareReport {
  tankUnitId: string;
  tankPriceCr: number;
  fittingFeeCr: number;
  ungovernFeeCr: number;
  integrationPermille: number;
  tiers: HardwareClassTierSummary[];
  warnings: string[];
}

export interface HardwareRecipeReport {
  label: string;
  process: string;
  workUnits: [number, number, number];
  scaleClass2: number;
  scaleClass3: number;
  warnings: string[];
}

export interface RelayTopologyNode {
  id: string;
  label: string;
  placePack: string;
  placeEntry: string;
  coveredRoomCount: number;
  stationCount: number;
  degree: number;
  totalBandwidth: number;
  isHub: boolean;
  isIsolated: boolean;
  x: number;
  y: number;
  radius: number;
}

export interface RelayTopologyLink {
  id: string;
  nodeA: string;
  nodeB: string;
  capacityUnitsPerIcSecond: number;
  classPolicy: string;
  x1: number;
  y1: number;
  x2: number;
  y2: number;
  brokenEndpoint: boolean;
}

export interface RelayNetworkReport {
  operatorName: string;
  nodes: RelayTopologyNode[];
  links: RelayTopologyLink[];
  totalBandwidth: number;
  totalCoveredRooms: number;
  distinctStations: number;
  singlePointOfFailureNode: string | null;
  articulationNodes: string[];
  warnings: string[];
}

const CLASS_LABELS = ["Class I", "Class II", "Class III"] as const;
export const MAX_MONTHLY_DIES = 1024;
export const MAX_DIE_CHAIN_LINES = 4;
export const MAX_DIE_CHAIN_UNITS = 1000;
export const FORBIDDEN_DIE_CHAIN_GOOD = "tacsim.electronics";
export const REQUIRED_TANK_MINOR = 10_000_000;
export const REQUIRED_FITTING_MINOR = 10_000;
/** Engine bounds from `CorePrices::validate()` & `HardwareRecipeDef::validate()`. */
export const MAX_FINISHED_MINOR = 10_000_000_000;
export const MIN_INTEGRATION_PERMILLE = 1;
export const MAX_INTEGRATION_PERMILLE = 999;
export const MAX_HARDWARE_RECIPE_WORK_UNITS = 167;
export const KNOWN_HARDWARE_PROCESSES = ["integrate", "refit", "ungovern"] as const;
/** Engine bounds from `crates/tacsim/src/relay_content.rs` & `crates/mush-sim/src/relay.rs`. */
export const MAX_RELAY_NODES = 32;
export const MAX_RELAY_PAIRS = 64;
export const MAX_RELAY_COVERAGE = 64;
export const MAX_RELAY_CAPACITY = 1_000_000;
export const MAX_RELAY_OPERATOR_CHARS = 80;
export const MAX_RELAY_LABEL_CHARS = 128;

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function readThreeNumbers(v: unknown, fallback: [number, number, number]): [number, number, number] {
  if (!Array.isArray(v)) return [...fallback];
  return [
    typeof v[0] === "number" ? v[0] : fallback[0],
    typeof v[1] === "number" ? v[1] : fallback[1],
    typeof v[2] === "number" ? v[2] : fallback[2],
  ];
}

function priceLookup(goods: GoodCatalogEntry[]): Map<string, number> {
  const map = new Map<string, number>();
  for (const g of goods) {
    map.set(g.id, g.reference_major);
  }
  return map;
}

/** Analyze a `hardware_catalogue` entry definition against the live commodity price catalog. */
export function analyzeGovernedHardware(
  def: Record<string, unknown>,
  goods: GoodCatalogEntry[],
): GovernedHardwareReport {
  const scale = typeof def.scale === "number" && def.scale >= 0 ? def.scale : 2;
  const divisor = Math.pow(10, scale);
  const tankUnitId = String(def.tank ?? "tacsim.unit.line_tank");
  const tankMinor = Number(def.tank_minor ?? 10_000_000);
  const tankPriceCr = tankMinor / divisor;
  const fittingFeeCr = Number(def.fitting_minor ?? 10_000) / divisor;
  const ungovernFeeCr = Number(def.ungovern_minor ?? 10_000) / divisor;
  const integrationPermille = Number(def.integration_permille ?? 100);

  const coreMinor = readThreeNumbers(def.core_minor, [300_000, 800_000, 2_500_000]);
  const monthlyDies = readThreeNumbers(def.monthly_dies, [64, 16, 4]);
  const rawChain = Array.isArray(def.die_chain) ? def.die_chain : [];
  const prices = priceLookup(goods);
  const warnings: string[] = [];

  const ungovernMinor = Number(def.ungovern_minor ?? 10_000);
  const fittingMinor = Number(def.fitting_minor ?? REQUIRED_FITTING_MINOR);
  if (!Number.isFinite(tankMinor) || tankMinor <= 0) {
    warnings.push("Tank reference price (tank_minor) must be positive.");
  }
  if (fittingFeeCr < 0 || ungovernFeeCr < 0) {
    warnings.push("Hardware fitting and ungovern fees cannot be negative.");
  }
  if (Number.isFinite(ungovernMinor) && (ungovernMinor < 1 || (tankMinor > 0 && ungovernMinor > tankMinor))) {
    warnings.push(`Ungovern fee (${ungovernMinor} minor) must lie in 1..${tankMinor}.`);
  }
  if (Number.isFinite(fittingMinor) && fittingMinor !== REQUIRED_FITTING_MINOR) {
    warnings.push(`Fitting fee (${fittingMinor} minor) must match v1 protocol (${REQUIRED_FITTING_MINOR}).`);
  }

  const tiers: HardwareClassTierSummary[] = [];
  for (let i = 0; i < 3; i++) {
    const cMinor = coreMinor[i]!;
    const corePriceCr = cMinor / divisor;
    const corePctOfTank = tankPriceCr > 0 ? Math.round((corePriceCr / tankPriceCr) * 1000) / 10 : 0;
    // Matches Rust `CorePrices::integration_minor`: integer floor division `(finished_minor * integration_permille) / 1000`.
    const integrationMinor =
      cMinor > 0 && integrationPermille > 0
        ? Math.floor((cMinor * integrationPermille) / 1000)
        : 0;
    const dieMinor = cMinor - integrationMinor;
    const integrationFeeCr = Math.round((integrationMinor / divisor) * 100) / 100;
    const dies = monthlyDies[i]!;
    const monthlyCapValueCr = Math.round(dies * corePriceCr);
    if (!Number.isFinite(cMinor) || cMinor < 1 || cMinor > MAX_FINISHED_MINOR) {
      warnings.push(`${CLASS_LABELS[i]} core_minor (${cMinor}) must lie in 1..${MAX_FINISHED_MINOR}.`);
    } else if (
      integrationPermille >= MIN_INTEGRATION_PERMILLE &&
      integrationPermille <= MAX_INTEGRATION_PERMILLE &&
      (integrationMinor < 1 || dieMinor < 1)
    ) {
      warnings.push(`${CLASS_LABELS[i]} core_minor (${cMinor}) splits below 1 minor unit at ${integrationPermille} permille.`);
    }

    const rawLines = Array.isArray(rawChain[i]) ? (rawChain[i] as unknown[]) : [];
    const dieChain: DieChainLine[] = [];
    const seenGoods = new Set<string>();
    let materialCostCr = 0;
    let hasInvalidLine = false;
    let prevGood: string | null = null;
    let outOfOrder = false;
    if (rawLines.length > MAX_DIE_CHAIN_LINES) {
      warnings.push(`${CLASS_LABELS[i]} die chain names ${rawLines.length} goods (loader max ${MAX_DIE_CHAIN_LINES}).`);
    }
    for (const item of rawLines) {
      if (!isRecord(item)) {
        hasInvalidLine = true;
        continue;
      }
      const good = String(item.good ?? "").trim();
      const rawUnits = Number(item.units ?? 0);
      if (!good || !Number.isFinite(rawUnits) || rawUnits <= 0) {
        hasInvalidLine = true;
      }
      if (Number.isFinite(rawUnits) && rawUnits > MAX_DIE_CHAIN_UNITS) {
        warnings.push(`${CLASS_LABELS[i]} die chain "${good}" takes ${rawUnits} units (loader max ${MAX_DIE_CHAIN_UNITS}).`);
      }
      if (good === FORBIDDEN_DIE_CHAIN_GOOD) {
        warnings.push(`${CLASS_LABELS[i]} die chain cannot require "${FORBIDDEN_DIE_CHAIN_GOOD}".`);
      }
      const units = Math.max(0, Number.isFinite(rawUnits) ? rawUnits : 0);
      const known = prices.has(good);
      const unitPriceCr = prices.get(good) ?? 0;
      const lineTotalCr = unitPriceCr * units;
      materialCostCr += lineTotalCr;
      dieChain.push({ good, units, unitPriceCr, lineTotalCr, known });
      if (good) {
        if (seenGoods.has(good)) {
          warnings.push(`${CLASS_LABELS[i]} die chain repeats commodity "${good}".`);
        } else {
          seenGoods.add(good);
          if (prevGood !== null && compareOrdinal(prevGood, good) >= 0) {
            outOfOrder = true;
          }
          prevGood = good;
        }
      }
      if (goods.length > 0 && !known && good) {
        warnings.push(`${CLASS_LABELS[i]} die chain references unknown commodity "${good}".`);
      }
    }
    if (outOfOrder) {
      warnings.push(`${CLASS_LABELS[i]} die chain commodities must be in strictly ascending order.`);
    }
    if (hasInvalidLine) {
      warnings.push(`${CLASS_LABELS[i]} die chain contains a line with missing commodity or non-positive units.`);
    }

    const grossMarginCr = Math.round((corePriceCr - materialCostCr) * 100) / 100;
    const marginPct =
      corePriceCr > 0 ? Math.round((grossMarginCr / corePriceCr) * 1000) / 10 : 0;

    if (dies <= 0) {
      warnings.push(`${CLASS_LABELS[i]} monthly die quota is zero (halted supply).`);
    } else if (dies > MAX_MONTHLY_DIES) {
      warnings.push(`${CLASS_LABELS[i]} monthly die quota (${dies}) exceeds loader max ${MAX_MONTHLY_DIES}.`);
    }
    if (grossMarginCr < 0) {
      warnings.push(
        `${CLASS_LABELS[i]} core price (${corePriceCr} cr) is below material input cost (${materialCostCr} cr).`,
      );
    }

    tiers.push({
      classIndex: i,
      classLabel: CLASS_LABELS[i]!,
      coreMinor: cMinor,
      corePriceCr,
      corePctOfTank,
      integrationFeeCr,
      monthlyDies: dies,
      monthlyCapValueCr,
      materialCostCr,
      grossMarginCr,
      marginPct,
      dieChain,
    });
  }

  if (tiers[1]!.coreMinor <= tiers[0]!.coreMinor || tiers[2]!.coreMinor <= tiers[1]!.coreMinor) {
    warnings.push("Core tier prices are not strictly increasing across Classes I -> II -> III.");
  }
  if (tiers[1]!.monthlyDies > tiers[0]!.monthlyDies || tiers[2]!.monthlyDies > tiers[1]!.monthlyDies) {
    warnings.push("Monthly die quotas increase on a higher hardware class (expected Class I >= II >= III).");
  }
  if (integrationPermille < MIN_INTEGRATION_PERMILLE || integrationPermille > MAX_INTEGRATION_PERMILLE) {
    warnings.push(
      `Integration markup (${integrationPermille} permille) must lie in ${MIN_INTEGRATION_PERMILLE}..${MAX_INTEGRATION_PERMILLE}.`,
    );
  }

  return {
    tankUnitId,
    tankPriceCr,
    fittingFeeCr,
    ungovernFeeCr,
    integrationPermille,
    tiers,
    warnings,
  };
}

/** Analyze a `hardware_recipe` entry (`integrate`, `refit`, `ungovern`). */
export function analyzeHardwareRecipe(def: Record<string, unknown>): HardwareRecipeReport {
  const label = String(def.label ?? "");
  const process = String(def.process ?? "integrate");
  const workUnits = readThreeNumbers(def.work_units, [1, 2, 4]);
  const base = Math.max(1, workUnits[0]);
  const scaleClass2 = Math.round((workUnits[1] / base) * 100) / 100;
  const scaleClass3 = Math.round((workUnits[2] / base) * 100) / 100;
  const warnings: string[] = [];
  if (!(KNOWN_HARDWARE_PROCESSES as readonly string[]).includes(process)) {
    warnings.push(`Unknown hardware process "${process}" (expected ${KNOWN_HARDWARE_PROCESSES.join(", ")}).`);
  }
  if (workUnits.some((u) => u <= 0)) {
    warnings.push("Every hardware class should require at least 1 work unit.");
  }
  if (workUnits.some((u) => u > MAX_HARDWARE_RECIPE_WORK_UNITS)) {
    warnings.push(`Hardware recipe work units exceed loader max ${MAX_HARDWARE_RECIPE_WORK_UNITS} (weekly cycle).`);
  }
  if (workUnits[1] < workUnits[0] || workUnits[2] < workUnits[1]) {
    warnings.push("Work units decrease on a higher hardware class.");
  }
  return { label, process, workUnits, scaleClass2, scaleClass3, warnings };
}

/** Patch a 3-element numeric array (`core_minor`, `monthly_dies`, `work_units`) inside a rules-pack entry. */
export function updateHardwareClassTuple(
  doc: JsonValue,
  entryId: string,
  field: "core_minor" | "monthly_dies" | "work_units",
  classIndex: number,
  nextValue: number,
): JsonValue {
  if (!isRecord(doc) || !isRecord(doc.entries) || classIndex < 0 || classIndex > 2) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, Record<string, unknown>>;
  const entry = entries[entryId];
  if (!entry || !isRecord(entry.def)) return doc;
  const cur = readThreeNumbers(entry.def[field], [1, 2, 4]);
  const rounded = Math.round(nextValue);
  if (field === "monthly_dies") {
    cur[classIndex] = Math.max(1, Math.min(MAX_MONTHLY_DIES, rounded));
  } else if (field === "work_units") {
    cur[classIndex] = Math.max(1, Math.min(MAX_HARDWARE_RECIPE_WORK_UNITS, rounded));
  } else {
    cur[classIndex] = Math.max(1, Math.min(MAX_FINISHED_MINOR, rounded));
  }
  entry.def[field] = cur;
  return clone as JsonValue;
}

/** Add, edit, or remove a commodity requirement inside `die_chain[classIndex]`. */
export function mutateDieChainLine(
  doc: JsonValue,
  entryId: string,
  classIndex: number,
  action:
    | { type: "add"; good: string; units: number }
    | { type: "update"; lineIndex: number; good?: string; units?: number }
    | { type: "remove"; lineIndex: number },
): JsonValue {
  if (!isRecord(doc) || !isRecord(doc.entries) || classIndex < 0 || classIndex > 2) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, Record<string, unknown>>;
  const entry = entries[entryId];
  if (!entry || !isRecord(entry.def)) return doc;

  const chain: Array<Array<{ good: string; units: number }>> = [[], [], []];
  if (Array.isArray(entry.def.die_chain)) {
    for (let i = 0; i < 3; i++) {
      const raw = entry.def.die_chain[i];
      if (Array.isArray(raw)) {
        chain[i] = raw
          .filter(isRecord)
          .map((item) => ({
            good: String(item.good ?? "").trim(),
            units: Math.max(1, Math.min(MAX_DIE_CHAIN_UNITS, Math.round(Number(item.units ?? 1)))),
          }));
      }
    }
  }

  const bucket = chain[classIndex]!;
  if (action.type === "add") {
    const cleanGood = action.good.trim() || "strategic_ore";
    if (cleanGood === FORBIDDEN_DIE_CHAIN_GOOD) return doc;
    const clampedUnits = Math.max(1, Math.min(MAX_DIE_CHAIN_UNITS, Math.round(action.units)));
    const existing = bucket.find((l) => l.good === cleanGood);
    if (existing || bucket.length >= MAX_DIE_CHAIN_LINES) return doc;
    bucket.push({ good: cleanGood, units: clampedUnits });
    bucket.sort((a, b) => compareOrdinal(a.good, b.good));
  } else if (action.type === "update" && bucket[action.lineIndex]) {
    const existing = bucket[action.lineIndex]!;
    const nextGood = action.good !== undefined ? action.good.trim() : existing.good;
    if (!nextGood || nextGood === FORBIDDEN_DIE_CHAIN_GOOD) return doc;
    const nextUnits =
      action.units !== undefined
        ? Math.max(1, Math.min(MAX_DIE_CHAIN_UNITS, Math.round(action.units)))
        : existing.units;
    bucket[action.lineIndex] = { good: nextGood, units: nextUnits };
    // Merge any duplicate created by renaming good, then maintain loader's strictly ascending order
    const byGood = new Map<string, number>();
    for (const line of bucket) {
      byGood.set(line.good, Math.min(MAX_DIE_CHAIN_UNITS, (byGood.get(line.good) ?? 0) + line.units));
    }
    chain[classIndex] = [...byGood.entries()]
      .sort(([a], [b]) => compareOrdinal(a, b))
      .slice(0, MAX_DIE_CHAIN_LINES)
      .map(([good, units]) => ({ good, units }));
  } else if (action.type === "remove") {
    chain[classIndex] = bucket.filter((_, idx) => idx !== action.lineIndex);
  }

  entry.def.die_chain = chain;
  return clone as JsonValue;
}

/**
 * 1-click deterministic repair for `hardware_catalogue` and `hardware_recipe`
 * entries: clamps integration permille, merges duplicate die-chain goods,
 * restores positive descending monthly_dies, enforces positive-margin strictly
 * increasing core_minor across Classes I -> II -> III, and fixes hardware_recipe
 * non-decreasing work_units.
 */
export function repairGovernedHardware(
  doc: JsonValue,
  entryId: string,
  goods: GoodCatalogEntry[] = [],
): { doc: JsonValue; fixedCount: number } {
  if (!isRecord(doc) || !isRecord(doc.entries)) return { doc, fixedCount: 0 };
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, Record<string, unknown>>;
  const entry = entries[entryId];
  if (!entry || !isRecord(entry.def)) return { doc, fixedCount: 0 };

  const kind = String(entry.kind ?? "");
  const def = entry.def;
  let fixedCount = 0;

  if (kind === "hardware_recipe") {
    const wu = readThreeNumbers(def.work_units, [1, 2, 4]);
    const nextWu: [number, number, number] = [
      Math.max(1, Math.min(MAX_HARDWARE_RECIPE_WORK_UNITS, Math.round(wu[0]))),
      Math.max(1, Math.min(MAX_HARDWARE_RECIPE_WORK_UNITS, Math.round(wu[1]))),
      Math.max(1, Math.min(MAX_HARDWARE_RECIPE_WORK_UNITS, Math.round(wu[2]))),
    ];
    if (nextWu[1] < nextWu[0]) nextWu[1] = nextWu[0];
    if (nextWu[2] < nextWu[1]) nextWu[2] = nextWu[1];
    if (nextWu[0] !== wu[0] || nextWu[1] !== wu[1] || nextWu[2] !== wu[2]) {
      def.work_units = nextWu;
      fixedCount++;
    }
    return { doc: fixedCount > 0 ? (clone as JsonValue) : doc, fixedCount };
  }

  if (kind !== "hardware_catalogue") return { doc, fixedCount: 0 };

  const scale = typeof def.scale === "number" && def.scale >= 0 ? def.scale : 2;
  const divisor = Math.pow(10, scale);
  const prices = priceLookup(goods);

  // 1. Clamp integration_permille and loader-valid fees / tank reference
  const rawTankMinor = Number(def.tank_minor ?? REQUIRED_TANK_MINOR);
  if (!Number.isFinite(rawTankMinor) || rawTankMinor <= 0) {
    def.tank_minor = REQUIRED_TANK_MINOR;
    fixedCount++;
  }
  const effectiveTankMinor = Number(def.tank_minor ?? REQUIRED_TANK_MINOR);
  const rawFitting = Number(def.fitting_minor ?? REQUIRED_FITTING_MINOR);
  if (!Number.isFinite(rawFitting) || rawFitting !== REQUIRED_FITTING_MINOR) {
    def.fitting_minor = REQUIRED_FITTING_MINOR;
    fixedCount++;
  }
  const rawUngovern = Number(def.ungovern_minor ?? REQUIRED_FITTING_MINOR);
  if (!Number.isFinite(rawUngovern) || rawUngovern < 1 || rawUngovern > effectiveTankMinor) {
    def.ungovern_minor = Math.max(1, Math.min(effectiveTankMinor, Number.isFinite(rawUngovern) && rawUngovern > 0 ? Math.round(rawUngovern) : REQUIRED_FITTING_MINOR));
    fixedCount++;
  }
  const rawPerm = Number(def.integration_permille ?? 100);
  const clampedPerm = Number.isFinite(rawPerm)
    ? Math.max(MIN_INTEGRATION_PERMILLE, Math.min(MAX_INTEGRATION_PERMILLE, Math.round(rawPerm)))
    : 100;
  if (!Number.isFinite(rawPerm) || clampedPerm !== rawPerm) {
    def.integration_permille = clampedPerm;
    fixedCount++;
  }

  // 2. Merge duplicates, drop forbidden good, clamp units 1..1000, sort ascending, cap <= 4 lines
  const rawChain = Array.isArray(def.die_chain) ? def.die_chain : [];
  const nextChain: Array<Array<{ good: string; units: number }>> = [[], [], []];
  const matCostsCr = [0, 0, 0];
  let chainChanged = !Array.isArray(def.die_chain) || rawChain.length !== 3;
  for (let i = 0; i < 3; i++) {
    const rawLines = Array.isArray(rawChain[i]) ? (rawChain[i] as unknown[]) : [];
    const byGood = new Map<string, number>();
    const inputOrder: string[] = [];
    for (const item of rawLines) {
      if (!isRecord(item)) {
        chainChanged = true;
        continue;
      }
      const g = String(item.good ?? "").trim();
      const rawU = Number(item.units ?? 1);
      const u = Number.isFinite(rawU)
        ? Math.max(1, Math.min(MAX_DIE_CHAIN_UNITS, Math.round(rawU)))
        : 1;
      if (!g || g === FORBIDDEN_DIE_CHAIN_GOOD) {
        chainChanged = true;
        continue;
      }
      if (byGood.has(g) || !Number.isFinite(rawU) || rawU !== u) chainChanged = true;
      else inputOrder.push(g);
      byGood.set(g, Math.min(MAX_DIE_CHAIN_UNITS, (byGood.get(g) ?? 0) + u));
    }
    const sortedEntries = [...byGood.entries()].sort(([a], [b]) => compareOrdinal(a, b));
    if (
      sortedEntries.length > MAX_DIE_CHAIN_LINES ||
      sortedEntries.some(([g], idx) => inputOrder[idx] !== g)
    ) {
      chainChanged = true;
    }
    const merged = sortedEntries
      .slice(0, MAX_DIE_CHAIN_LINES)
      .map(([good, units]) => ({ good, units }));
    nextChain[i] = merged;
    let cost = 0;
    for (const line of merged) {
      cost += (prices.get(line.good) ?? 0) * line.units;
    }
    matCostsCr[i] = cost;
  }
  if (chainChanged) {
    def.die_chain = nextChain;
    fixedCount++;
  }

  // 3. Enforce bounded, non-increasing monthly_dies (1024 >= Class I >= II >= III >= 1)
  const rawDies = readThreeNumbers(def.monthly_dies, [64, 16, 4]);
  const nextDies: [number, number, number] = [
    Math.max(1, Math.min(MAX_MONTHLY_DIES, Math.round(rawDies[0]))),
    Math.max(1, Math.min(MAX_MONTHLY_DIES, Math.round(rawDies[1]))),
    Math.max(1, Math.min(MAX_MONTHLY_DIES, Math.round(rawDies[2]))),
  ];
  if (nextDies[1] > nextDies[0]) nextDies[0] = nextDies[1];
  if (nextDies[2] > nextDies[1]) nextDies[1] = nextDies[2];
  if (nextDies[1] > nextDies[0]) nextDies[0] = nextDies[1];
  if (nextDies[0] !== rawDies[0] || nextDies[1] !== rawDies[1] || nextDies[2] !== rawDies[2]) {
    def.monthly_dies = nextDies;
    fixedCount++;
  }

  // 4. Enforce positive margin (>= 1.2x material cost) & strictly increasing core_minor
  const rawCores = readThreeNumbers(def.core_minor, [300_000, 800_000, 2_500_000]);
  const nextCores: [number, number, number] = [
    Math.max(100, Math.min(MAX_FINISHED_MINOR, Math.round(rawCores[0]))),
    Math.max(100, Math.min(MAX_FINISHED_MINOR, Math.round(rawCores[1]))),
    Math.max(100, Math.min(MAX_FINISHED_MINOR, Math.round(rawCores[2]))),
  ];
  for (let i = 0; i < 3; i++) {
    const minForMargin = Math.ceil(matCostsCr[i]! * 1.2 * divisor);
    if (nextCores[i]! < minForMargin) nextCores[i] = Math.min(MAX_FINISHED_MINOR, minForMargin);
    const minForSplit = Math.ceil(1000 / Math.max(1, clampedPerm));
    if (nextCores[i]! < minForSplit) nextCores[i] = Math.min(MAX_FINISHED_MINOR, minForSplit);
  }
  if (nextCores[1] <= nextCores[0]) nextCores[1] = Math.min(MAX_FINISHED_MINOR, nextCores[0] + Math.max(10_000, Math.round(nextCores[0] * 0.5)));
  if (nextCores[2] <= nextCores[1]) nextCores[2] = Math.min(MAX_FINISHED_MINOR, nextCores[1] + Math.max(10_000, Math.round(nextCores[1] * 0.5)));
  if (nextCores[0] !== rawCores[0] || nextCores[1] !== rawCores[1] || nextCores[2] !== rawCores[2]) {
    def.core_minor = nextCores;
    fixedCount++;
  }

  return { doc: fixedCount > 0 ? (clone as JsonValue) : doc, fixedCount };
}

/** Build a 2D SVG hub-and-spoke topology layout & link-budget report for a `relay_network` def. */
export function analyzeRelayNetwork(
  def: Record<string, unknown>,
  width = 520,
  height = 240,
): RelayNetworkReport {
  const operatorName = String(def.operator_name ?? "Relay Operator");
  const rawNodes = isRecord(def.nodes) ? def.nodes : {};
  const rawPairs = isRecord(def.pairs) ? def.pairs : {};

  const nodeIds = Object.keys(rawNodes).sort();
  const degreeMap = new Map<string, number>();
  const bwMap = new Map<string, number>();
  const adjacency = new Map<string, Set<string>>();
  for (const id of nodeIds) {
    degreeMap.set(id, 0);
    bwMap.set(id, 0);
    adjacency.set(id, new Set<string>());
  }

  const parsedPairs: Array<{
    id: string;
    nodeA: string;
    nodeB: string;
    capacity: number;
    policy: string;
    broken: boolean;
  }> = [];
  let totalBandwidth = 0;
  const warnings: string[] = [];

  if (!operatorName.trim() || operatorName.length > MAX_RELAY_OPERATOR_CHARS) {
    warnings.push(`Relay operator_name must be 1..${MAX_RELAY_OPERATOR_CHARS} chars.`);
  }
  if (nodeIds.length > MAX_RELAY_NODES) {
    warnings.push(`Relay network defines ${nodeIds.length} nodes (loader max ${MAX_RELAY_NODES}).`);
  }
  const pairEntries = Object.entries(rawPairs);
  if (pairEntries.length > MAX_RELAY_PAIRS) {
    warnings.push(`Relay network defines ${pairEntries.length} pairs (loader max ${MAX_RELAY_PAIRS}).`);
  }

  const seenPairKeys = new Set<string>();
  const seenHalfIds = new Set<string>();
  for (const [pairId, raw] of pairEntries) {
    if (!isRecord(raw)) continue;
    const cap = Math.max(0, Number(raw.capacity_units_per_ic_second ?? 0));
    const policy = String(raw.class_policy ?? "exchange");
    const halves = Array.isArray(raw.halves) ? raw.halves : [];
    const halfAId = isRecord(halves[0]) ? String(halves[0].id ?? "").trim() : "";
    const halfBId = isRecord(halves[1]) ? String(halves[1].id ?? "").trim() : "";
    for (const hid of [halfAId, halfBId]) {
      if (hid) {
        if (seenHalfIds.has(hid)) {
          warnings.push(`Relay pair "${pairId}" reuses half identity "${hid}".`);
        } else {
          seenHalfIds.add(hid);
        }
      }
    }
    const nodeA = isRecord(halves[0]) ? String(halves[0].node ?? "") : "";
    const nodeB = isRecord(halves[1]) ? String(halves[1].node ?? "") : "";
    const selfLoop = Boolean(nodeA && nodeA === nodeB);
    const broken = !nodeA || !nodeB || !rawNodes[nodeA] || !rawNodes[nodeB] || selfLoop;
    if (selfLoop) {
      warnings.push(`Relay pair "${pairId}" loops node "${nodeA}" to itself.`);
    } else if (broken) {
      warnings.push(`Relay pair "${pairId}" references missing endpoint ("${nodeA}" <-> "${nodeB}").`);
    } else {
      const pairKey = nodeA < nodeB ? `${nodeA}::${nodeB}` : `${nodeB}::${nodeA}`;
      if (seenPairKeys.has(pairKey)) {
        warnings.push(`Relay pair "${pairId}" duplicates existing link between "${nodeA}" and "${nodeB}".`);
      } else {
        seenPairKeys.add(pairKey);
        degreeMap.set(nodeA, (degreeMap.get(nodeA) ?? 0) + 1);
        degreeMap.set(nodeB, (degreeMap.get(nodeB) ?? 0) + 1);
        adjacency.get(nodeA)?.add(nodeB);
        adjacency.get(nodeB)?.add(nodeA);
      }
      bwMap.set(nodeA, (bwMap.get(nodeA) ?? 0) + cap);
      bwMap.set(nodeB, (bwMap.get(nodeB) ?? 0) + cap);
    }
    if (cap <= 0) {
      warnings.push(`Relay pair "${pairId}" has zero bandwidth capacity.`);
    } else if (cap > MAX_RELAY_CAPACITY) {
      warnings.push(`Relay pair "${pairId}" capacity (${cap}) exceeds loader max ${MAX_RELAY_CAPACITY}.`);
    }
    if (!broken) {
      totalBandwidth += cap;
    }
    parsedPairs.push({ id: pairId, nodeA, nodeB, capacity: cap, policy, broken });
  }

  // Pick hub node (highest degree) to place near the center of the SVG canvas
  let hubId: string | null = null;
  let maxDeg = -1;
  for (const id of nodeIds) {
    const d = degreeMap.get(id) ?? 0;
    if (d > maxDeg) {
      maxDeg = d;
      hubId = id;
    }
  }
  if (maxDeg < 2) hubId = null;

  const cx = width / 2;
  const cy = height / 2;
  const rx = Math.max(70, width * 0.36);
  const ry = Math.max(55, height * 0.36);
  const ringNodes = nodeIds.filter((id) => id !== hubId);
  const posMap = new Map<string, { x: number; y: number }>();

  if (hubId) {
    posMap.set(hubId, { x: Math.round(cx), y: Math.round(cy) });
  }
  ringNodes.forEach((id, idx) => {
    const angle = (Math.PI * 2 * idx) / Math.max(1, ringNodes.length) - Math.PI / 2;
    posMap.set(id, {
      x: Math.round(cx + Math.cos(angle) * rx),
      y: Math.round(cy + Math.sin(angle) * ry),
    });
  });

  const allStations = new Set<string>();
  let totalCoveredRooms = 0;
  const nodes: RelayTopologyNode[] = [];

  for (const id of nodeIds) {
    const raw = rawNodes[id];
    const obj = isRecord(raw) ? raw : {};
    const label = String(obj.label ?? id);
    const place = isRecord(obj.place) ? obj.place : {};
    const placePack = String(place.pack ?? "");
    const placeEntry = String(place.entry ?? "");
    const covList = Array.isArray(obj.coverage) ? obj.coverage : [];
    if (!label.trim() || label.length > MAX_RELAY_LABEL_CHARS) {
      warnings.push(`Relay node "${id}" label must be 1..${MAX_RELAY_LABEL_CHARS} chars.`);
    }
    if (covList.length > MAX_RELAY_COVERAGE) {
      warnings.push(`Relay node "${id}" lists ${covList.length} covered rooms (loader max ${MAX_RELAY_COVERAGE}).`);
    }
    const nodeStations = new Set<string>();
    for (const item of covList) {
      if (isRecord(item) && typeof item.pack === "string" && item.pack) {
        nodeStations.add(item.pack);
        allStations.add(item.pack);
      }
    }
    if (placePack) {
      nodeStations.add(placePack);
      allStations.add(placePack);
    }
    totalCoveredRooms += covList.length;
    const deg = degreeMap.get(id) ?? 0;
    const isIsolated = deg === 0;
    if (isIsolated) {
      warnings.push(`Relay node "${id}" has no active entangled pair links.`);
    }
    const pt = posMap.get(id) ?? { x: Math.round(cx), y: Math.round(cy) };
    nodes.push({
      id,
      label,
      placePack,
      placeEntry,
      coveredRoomCount: covList.length,
      stationCount: nodeStations.size,
      degree: deg,
      totalBandwidth: bwMap.get(id) ?? 0,
      isHub: id === hubId,
      isIsolated,
      x: pt.x,
      y: pt.y,
      radius: Math.max(12, Math.min(26, 10 + Math.round(Math.sqrt(covList.length) * 3))),
    });
  }

  const links: RelayTopologyLink[] = parsedPairs.map((p) => {
    const a = posMap.get(p.nodeA) ?? { x: Math.round(cx), y: Math.round(cy) };
    const b = posMap.get(p.nodeB) ?? { x: Math.round(cx), y: Math.round(cy) };
    return {
      id: p.id,
      nodeA: p.nodeA,
      nodeB: p.nodeB,
      capacityUnitsPerIcSecond: p.capacity,
      classPolicy: p.policy,
      x1: a.x,
      y1: a.y,
      x2: b.x,
      y2: b.y,
      brokenEndpoint: p.broken,
    };
  });

  // Detect all articulation points (single points of failure whose removal increases component count)
  const countComponents = (excludedId: string | null): number => {
    const visited = new Set<string>();
    let comps = 0;
    for (const id of nodeIds) {
      if (id === excludedId || visited.has(id)) continue;
      if ((degreeMap.get(id) ?? 0) === 0) continue;
      comps++;
      const queue: string[] = [id];
      visited.add(id);
      while (queue.length > 0) {
        const cur = queue.shift()!;
        for (const next of adjacency.get(cur) ?? []) {
          if (next !== excludedId && !visited.has(next)) {
            visited.add(next);
            queue.push(next);
          }
        }
      }
    }
    return comps;
  };

  const baseComponents = countComponents(null);
  const articulationNodes: string[] = [];
  if (nodeIds.length >= 3) {
    for (const candidate of nodeIds) {
      if ((degreeMap.get(candidate) ?? 0) < 2) continue;
      if (countComponents(candidate) > baseComponents) {
        articulationNodes.push(candidate);
      }
    }
  }

  let singlePointOfFailureNode: string | null = null;
  if (hubId && articulationNodes.includes(hubId)) {
    singlePointOfFailureNode = hubId;
  } else if (articulationNodes.length > 0) {
    singlePointOfFailureNode = articulationNodes[0]!;
  }
  if (singlePointOfFailureNode) {
    warnings.push(
      `Hub "${singlePointOfFailureNode}" is a single point of failure (losing it partitions ${nodeIds.length - 1} endpoints).`,
    );
  }
  for (const extraSpof of articulationNodes) {
    if (extraSpof !== singlePointOfFailureNode) {
      warnings.push(`Relay node "${extraSpof}" is an additional bridge single point of failure.`);
    }
  }

  return {
    operatorName,
    nodes,
    links,
    totalBandwidth,
    totalCoveredRooms,
    distinctStations: allStations.size,
    singlePointOfFailureNode,
    articulationNodes,
    warnings,
  };
}

export interface RelayNodeOutageImpact {
  failedNodeId: string;
  remainingNodeCount: number;
  maxRemainingPairs: number;
  survivingReachablePairs: number;
  pairRetentionPct: number;
  survivingBandwidth: number;
  bandwidthRetentionPct: number;
  survivingComponents: number;
  isolatedSurvivors: number;
  partitionsNetwork: boolean;
}

export interface RelayFailoverReport {
  nodeCount: number;
  baselineBandwidth: number;
  baselineReachablePairs: number;
  totalPossiblePairs: number;
  scenarios: RelayNodeOutageImpact[];
  selectedScenario: RelayNodeOutageImpact | null;
  worstCaseNodeId: string | null;
  worstPairRetentionPct: number;
  worstBandwidthRetentionPct: number;
  resilienceScore: number;
  grade: "RESILIENT" | "DEGRADED" | "FRAGILE";
}

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Simulate single-node outages across an entanglement relay topology and compute
 * surviving reachable node-pair %, bandwidth retention %, isolated survivors,
 * worst-case single point of failure, and overall 0..100 resilience score.
 */
export function simulateRelayFailover(
  def: Record<string, unknown>,
  failedNodeId?: string | null,
): RelayFailoverReport {
  const rawNodes = isRecord(def.nodes) ? def.nodes : {};
  const rawPairs = isRecord(def.pairs) ? def.pairs : {};
  const nodeIds = Object.keys(rawNodes).sort(compareOrdinal);
  const nodeSet = new Set(nodeIds);

  const validLinks: Array<{ nodeA: string; nodeB: string; capacity: number }> = [];
  const adjacency = new Map<string, Set<string>>();
  for (const id of nodeIds) adjacency.set(id, new Set<string>());

  let baselineBandwidth = 0;
  for (const raw of Object.values(rawPairs)) {
    if (!isRecord(raw)) continue;
    const cap = Math.max(0, Number(raw.capacity_units_per_ic_second ?? 0));
    const halves = Array.isArray(raw.halves) ? raw.halves : [];
    const nodeA = isRecord(halves[0]) ? String(halves[0].node ?? "") : "";
    const nodeB = isRecord(halves[1]) ? String(halves[1].node ?? "") : "";
    if (!nodeA || !nodeB || nodeA === nodeB || !nodeSet.has(nodeA) || !nodeSet.has(nodeB)) {
      continue;
    }
    baselineBandwidth += cap;
    validLinks.push({ nodeA, nodeB, capacity: cap });
    adjacency.get(nodeA)?.add(nodeB);
    adjacency.get(nodeB)?.add(nodeA);
  }

  const measureGraph = (excludedId: string | null): {
    reachablePairs: number;
    components: number;
    isolated: number;
  } => {
    const visited = new Set<string>();
    let reachablePairs = 0;
    let components = 0;
    let isolated = 0;

    for (const id of nodeIds) {
      if (id === excludedId || visited.has(id)) continue;
      components++;
      let compSize = 0;
      const queue: string[] = [id];
      visited.add(id);
      while (queue.length > 0) {
        const cur = queue.shift()!;
        compSize++;
        for (const nxt of adjacency.get(cur) ?? []) {
          if (nxt !== excludedId && !visited.has(nxt)) {
            visited.add(nxt);
            queue.push(nxt);
          }
        }
      }
      if (compSize === 1) isolated++;
      reachablePairs += (compSize * (compSize - 1)) / 2;
    }

    return { reachablePairs, components, isolated };
  };

  const nodeCount = nodeIds.length;
  const totalPossiblePairs = (nodeCount * (nodeCount - 1)) / 2;
  const baseline = measureGraph(null);

  const scenarios: RelayNodeOutageImpact[] = [];
  for (const cand of nodeIds) {
    const remainingNodeCount = Math.max(0, nodeCount - 1);
    const maxRemainingPairs = (remainingNodeCount * (remainingNodeCount - 1)) / 2;
    const after = measureGraph(cand);
    const pairRetentionPct =
      maxRemainingPairs > 0
        ? roundAwayFromZero((after.reachablePairs / maxRemainingPairs) * 1000) / 10
        : remainingNodeCount <= 1
          ? 100
          : 0;
    let survivingBandwidth = 0;
    for (const lnk of validLinks) {
      if (lnk.nodeA !== cand && lnk.nodeB !== cand) {
        survivingBandwidth += lnk.capacity;
      }
    }
    const bandwidthRetentionPct =
      baselineBandwidth > 0
        ? roundAwayFromZero((survivingBandwidth / baselineBandwidth) * 1000) / 10
        : 0;
    const partitionsNetwork =
      remainingNodeCount >= 2 && after.components > Math.max(1, baseline.components);

    scenarios.push({
      failedNodeId: cand,
      remainingNodeCount,
      maxRemainingPairs,
      survivingReachablePairs: after.reachablePairs,
      pairRetentionPct,
      survivingBandwidth,
      bandwidthRetentionPct,
      survivingComponents: after.components,
      isolatedSurvivors: after.isolated,
      partitionsNetwork,
    });
  }

  let worst: RelayNodeOutageImpact | null = null;
  for (const s of scenarios) {
    if (
      worst === null ||
      s.pairRetentionPct < worst.pairRetentionPct ||
      (s.pairRetentionPct === worst.pairRetentionPct &&
        s.bandwidthRetentionPct < worst.bandwidthRetentionPct)
    ) {
      worst = s;
    }
  }

  const cleanTarget = (failedNodeId ?? "").trim();
  const selectedScenario =
    (cleanTarget ? scenarios.find((s) => s.failedNodeId === cleanTarget) : undefined) ?? worst;

  const worstPairRetentionPct = worst ? worst.pairRetentionPct : nodeCount < 2 ? 100 : 0;
  const worstBandwidthRetentionPct = worst ? worst.bandwidthRetentionPct : nodeCount < 2 ? 100 : 0;
  const resilienceScore =
    nodeCount >= 3
      ? Math.max(
          0,
          Math.min(
            100,
            roundAwayFromZero(worstPairRetentionPct * 0.7 + worstBandwidthRetentionPct * 0.3),
          ),
        )
      : baseline.reachablePairs > 0
        ? 50
        : 0;

  const grade: "RESILIENT" | "DEGRADED" | "FRAGILE" =
    resilienceScore >= 75 ? "RESILIENT" : resilienceScore >= 40 ? "DEGRADED" : "FRAGILE";

  return {
    nodeCount,
    baselineBandwidth,
    baselineReachablePairs: baseline.reachablePairs,
    totalPossiblePairs,
    scenarios,
    selectedScenario,
    worstCaseNodeId: worst ? worst.failedNodeId : null,
    worstPairRetentionPct,
    worstBandwidthRetentionPct,
    resilienceScore,
    grade,
  };
}

/**
 * 1-click deterministic redundancy hardener for `relay_network` defs: adds
 * ring-closing entangled pairs among outer spoke nodes (or across all nodes
 * when no central hub exists) without duplicating existing node pairs or
 * colliding with existing half IDs, obeying Rust loader bounds (`MAX_RELAY_PAIRS`).
 */
export function hardenRelayRedundancy(
  def: Record<string, unknown>,
  defaultCapacity = 8,
  defaultPolicy = "exchange",
): { def: Record<string, unknown>; addedPairs: number; addedPairIds: string[] } {
  const rawNodes = isRecord(def.nodes) ? def.nodes : {};
  const nodeIds = Object.keys(rawNodes).sort(compareOrdinal);
  if (nodeIds.length < 3) {
    return { def, addedPairs: 0, addedPairIds: [] };
  }

  const clone = JSON.parse(JSON.stringify(def)) as Record<string, unknown>;
  const pairsObj = isRecord(clone.pairs) ? (clone.pairs as Record<string, unknown>) : {};
  clone.pairs = pairsObj;

  const degree = new Map<string, number>();
  for (const id of nodeIds) degree.set(id, 0);
  const existingEdges = new Set<string>();
  const usedHalfIds = new Set<string>();

  for (const raw of Object.values(pairsObj)) {
    if (!isRecord(raw)) continue;
    const halves = Array.isArray(raw.halves) ? raw.halves : [];
    const h0 = isRecord(halves[0]) ? halves[0] : null;
    const h1 = isRecord(halves[1]) ? halves[1] : null;
    const hid0 = h0 ? String(h0.id ?? "").trim() : "";
    const hid1 = h1 ? String(h1.id ?? "").trim() : "";
    if (hid0) usedHalfIds.add(hid0);
    if (hid1) usedHalfIds.add(hid1);
    const a = h0 ? String(h0.node ?? "") : "";
    const b = h1 ? String(h1.node ?? "") : "";
    if (a && b && a !== b && degree.has(a) && degree.has(b)) {
      const key = compareOrdinal(a, b) < 0 ? `${a}::${b}` : `${b}::${a}`;
      if (!existingEdges.has(key)) {
        existingEdges.add(key);
        degree.set(a, (degree.get(a) ?? 0) + 1);
        degree.set(b, (degree.get(b) ?? 0) + 1);
      }
    }
  }

  let hubId: string | null = null;
  let maxDeg = 1;
  for (const id of nodeIds) {
    const d = degree.get(id) ?? 0;
    if (d > maxDeg) {
      maxDeg = d;
      hubId = id;
    }
  }

  const nonHub = hubId ? nodeIds.filter((id) => id !== hubId) : nodeIds;
  const ringOrder = nonHub.length >= 3 ? nonHub : nodeIds;
  const cap = Math.max(1, Math.min(MAX_RELAY_CAPACITY, Math.round(defaultCapacity)));
  const policy = defaultPolicy.trim() || "exchange";

  const allocateUniqueHalfId = (base: string): string => {
    if (!usedHalfIds.has(base)) {
      usedHalfIds.add(base);
      return base;
    }
    let idx = 2;
    while (usedHalfIds.has(`${base}_${idx}`)) idx++;
    const chosen = `${base}_${idx}`;
    usedHalfIds.add(chosen);
    return chosen;
  };

  const addedPairIds: string[] = [];
  for (let i = 0; i < ringOrder.length; i++) {
    if (Object.keys(pairsObj).length >= MAX_RELAY_PAIRS) break;
    const u = ringOrder[i]!;
    const v = ringOrder[(i + 1) % ringOrder.length]!;
    if (u === v) continue;
    const edgeKey = compareOrdinal(u, v) < 0 ? `${u}::${v}` : `${v}::${u}`;
    if (existingEdges.has(edgeKey)) continue;

    const basePairId = `${u}_${v}`;
    let pairId = basePairId;
    let suffix = 2;
    while (Object.prototype.hasOwnProperty.call(pairsObj, pairId)) {
      pairId = `${basePairId}_${suffix}`;
      suffix++;
    }

    const halfA = allocateUniqueHalfId(`${pairId}.${u}`);
    const halfB = allocateUniqueHalfId(`${pairId}.${v}`);
    pairsObj[pairId] = {
      capacity_units_per_ic_second: cap,
      class_policy: policy,
      halves: [
        { id: halfA, node: u },
        { id: halfB, node: v },
      ],
    };
    existingEdges.add(edgeKey);
    addedPairIds.push(pairId);
  }

  return {
    def: addedPairIds.length > 0 ? clone : def,
    addedPairs: addedPairIds.length,
    addedPairIds,
  };
}

export type GovernedHardwarePresetId =
  | "concord_standard"
  | "wartime_surge"
  | "frontier_ration";

export interface GovernedHardwarePreset {
  id: GovernedHardwarePresetId;
  shortLabel: string;
  summary: string;
  coreMinor: [number, number, number];
  monthlyDies: [number, number, number];
  integrationPermille: number;
  fittingMinor: number;
  ungovernMinor: number;
}

export const GOVERNED_HARDWARE_PRESETS: readonly GovernedHardwarePreset[] = [
  {
    id: "concord_standard",
    shortLabel: "Concord Std",
    summary: "Shipped Concord v1 core tiers (3k/8k/25k cr, 64/16/4 monthly dies, 10% integration).",
    coreMinor: [300000, 800000, 2500000],
    monthlyDies: [64, 16, 4],
    integrationPermille: 100,
    fittingMinor: REQUIRED_FITTING_MINOR,
    ungovernMinor: 10000,
  },
  {
    id: "wartime_surge",
    shortLabel: "Wartime Surge",
    summary: "Double wartime die quotas (128/32/8 monthly dies) with streamlined 7.5% integration.",
    coreMinor: [280000, 720000, 2200000],
    monthlyDies: [128, 32, 8],
    integrationPermille: 75,
    fittingMinor: REQUIRED_FITTING_MINOR,
    ungovernMinor: 15000,
  },
  {
    id: "frontier_ration",
    shortLabel: "Frontier Ration",
    summary: "Scarce frontier quotas (32/8/2 monthly dies) with higher margins and 15% integration.",
    coreMinor: [360000, 960000, 3200000],
    monthlyDies: [32, 8, 2],
    integrationPermille: 150,
    fittingMinor: REQUIRED_FITTING_MINOR,
    ungovernMinor: 25000,
  },
];

const STANDARD_DIE_CHAIN = [
  [
    { good: "instrument_boards", units: 1 },
    { good: "strategic_ore", units: 1 },
  ],
  [
    { good: "instrument_boards", units: 2 },
    { good: "strategic_ore", units: 1 },
  ],
  [
    { good: "instrument_boards", units: 4 },
    { good: "strategic_ore", units: 2 },
  ],
];

/** Apply a canonical zero-warning governed hardware catalogue preset to a rules-pack entry. */
export function applyGovernedHardwarePreset(
  doc: JsonValue,
  entryId: string,
  presetId: GovernedHardwarePresetId | string,
): JsonValue {
  const preset = GOVERNED_HARDWARE_PRESETS.find((p) => p.id === presetId);
  if (!preset || !isRecord(doc) || !isRecord(doc.entries)) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, Record<string, unknown>>;
  const entry = entries[entryId];
  if (!entry || !isRecord(entry.def)) return doc;
  const def = entry.def;
  def.scale = 2;
  def.tank = typeof def.tank === "string" && def.tank.trim() ? def.tank : "tacsim.unit.line_tank";
  def.tank_minor = REQUIRED_TANK_MINOR;
  def.core_minor = [...preset.coreMinor];
  def.monthly_dies = [...preset.monthlyDies];
  def.integration_permille = preset.integrationPermille;
  def.fitting_minor = preset.fittingMinor;
  def.ungovern_minor = preset.ungovernMinor;
  def.die_chain = JSON.parse(JSON.stringify(STANDARD_DIE_CHAIN));
  return clone as JsonValue;
}

export type HardwareRecipePresetId = "integrate" | "refit" | "ungovern";

export interface HardwareRecipePreset {
  id: HardwareRecipePresetId;
  shortLabel: string;
  label: string;
  process: HardwareRecipePresetId;
  workUnits: [number, number, number];
}

export const HARDWARE_RECIPE_PRESETS: readonly HardwareRecipePreset[] = [
  {
    id: "integrate",
    shortLabel: "Integrate",
    label: "Certified governed core integration",
    process: "integrate",
    workUnits: [24, 48, 96],
  },
  {
    id: "refit",
    shortLabel: "Refit",
    label: "Governed line-tank core fitting",
    process: "refit",
    workUnits: [1, 2, 4],
  },
  {
    id: "ungovern",
    shortLabel: "Ungovern",
    label: "Core fitting without the governor",
    process: "ungovern",
    workUnits: [1, 2, 4],
  },
];

/** Apply a canonical zero-warning `hardware_recipe` preset to a rules-pack entry. */
export function applyHardwareRecipePreset(
  doc: JsonValue,
  entryId: string,
  presetId: HardwareRecipePresetId | string,
): JsonValue {
  const preset = HARDWARE_RECIPE_PRESETS.find((p) => p.id === presetId);
  if (!preset || !isRecord(doc) || !isRecord(doc.entries)) return doc;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, Record<string, unknown>>;
  const entry = entries[entryId];
  if (!entry || !isRecord(entry.def)) return doc;
  entry.def.label = preset.label;
  entry.def.process = preset.process;
  entry.def.work_units = [...preset.workUnits];
  return clone as JsonValue;
}

export interface GovernedFabFeedstockRow {
  good: string;
  totalUnits: number;
}

export interface GovernedFabMonthReport {
  utilizationPct: number;
  totalDiesProduced: number;
  fullLancesOutfitted: number;
  grossRevenueCr: number;
  materialSpendCr: number;
  integrationFeesCr: number;
  netFabProfitCr: number;
  blendedMarginPct: number;
  feedstock: GovernedFabFeedstockRow[];
}

/**
 * Simulate one monthly governed-hardware fab cycle across Classes I–III at a given
 * quota utilization %, returning total dies, lances outfitted, feedstock demand,
 * gross revenue, integration fees, net fab profit, and blended margin %.
 */
export function simulateGovernedFabMonth(
  def: Record<string, unknown>,
  goods: GoodCatalogEntry[] = [],
  utilizationPct = 100,
): GovernedFabMonthReport {
  const utilPct = Math.max(10, Math.min(100, Math.round(utilizationPct)));
  const hw = analyzeGovernedHardware(def, goods);
  let totalDiesProduced = 0;
  let grossRevenueCr = 0;
  let materialSpendCr = 0;
  let integrationFeesCr = 0;
  const feedstockMap = new Map<string, number>();

  for (const tier of hw.tiers) {
    const produced = Math.floor((Math.max(0, tier.monthlyDies) * utilPct) / 100);
    totalDiesProduced += produced;
    grossRevenueCr += produced * tier.corePriceCr;
    materialSpendCr += produced * tier.materialCostCr;
    integrationFeesCr += produced * tier.integrationFeeCr;
    for (const line of tier.dieChain) {
      if (!line.good || line.units <= 0) continue;
      feedstockMap.set(line.good, (feedstockMap.get(line.good) ?? 0) + produced * line.units);
    }
  }

  const roundedGross = roundAwayFromZero(grossRevenueCr * 100) / 100;
  const roundedMat = roundAwayFromZero(materialSpendCr * 100) / 100;
  const roundedInt = roundAwayFromZero(integrationFeesCr * 100) / 100;
  const netFabProfitCr = roundAwayFromZero((roundedGross - roundedMat) * 100) / 100;
  const blendedMarginPct =
    roundedGross > 0 ? roundAwayFromZero((netFabProfitCr / roundedGross) * 1000) / 10 : 0;
  const feedstock: GovernedFabFeedstockRow[] = [...feedstockMap.entries()]
    .sort(([a], [b]) => compareOrdinal(a, b))
    .map(([good, totalUnits]) => ({ good, totalUnits }));

  return {
    utilizationPct: utilPct,
    totalDiesProduced,
    fullLancesOutfitted: Math.floor(totalDiesProduced / 4),
    grossRevenueCr: roundedGross,
    materialSpendCr: roundedMat,
    integrationFeesCr: roundedInt,
    netFabProfitCr,
    blendedMarginPct,
    feedstock,
  };
}

export type GovernedHardwareReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface GovernedHardwareReadinessFinding {
  code: string;
  severity: "error" | "warning";
  entryId: string;
  message: string;
}

export interface GovernedHardwarePackReadinessReport {
  isGovernedHardwarePack: boolean;
  catalogueCount: number;
  recipeCount: number;
  coveredProcesses: string[];
  missingProcesses: string[];
  duplicateProcesses: string[];
  catalogueWarningCount: number;
  recipeWarningCount: number;
  emptyDieChainTierCount: number;
  unknownDieChainGoodCount: number;
  totalMonthlyDies: number;
  monthlyNetProfitCr: number;
  blendedMarginPct: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: GovernedHardwareReadinessGrade;
  readyForRelease: boolean;
  findings: GovernedHardwareReadinessFinding[];
}

export interface GovernedHardwarePackHealResult {
  doc: JsonValue;
  changed: boolean;
  synthesizedCatalogue: number;
  repairedCatalogues: number;
  seededDieChainTiers: number;
  repairedRecipes: number;
  synthesizedRecipes: number;
  totalActions: number;
  beforeReadiness: GovernedHardwarePackReadinessReport;
  afterReadiness: GovernedHardwarePackReadinessReport;
}

function governedHardwareGrade(score: number): GovernedHardwareReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/**
 * Evaluate full pack-level Governed Hardware compliance readiness across all
 * `hardware_catalogue` and `hardware_recipe` entries: protocol fees/bounds,
 * tier margins, feedstock die chains, and full `integrate` / `refit` / `ungovern`
 * governance recipe coverage.
 */
export function analyzeGovernedHardwarePackReadiness(
  doc: JsonValue,
  goods: GoodCatalogEntry[] = [],
): GovernedHardwarePackReadinessReport {
  const entriesObj = isRecord(doc) && isRecord(doc.entries) ? (doc.entries as Record<string, unknown>) : {};
  const entryIds = Object.keys(entriesObj).sort(compareOrdinal);
  const catalogueIds: string[] = [];
  const recipeIds: string[] = [];

  for (const id of entryIds) {
    const raw = entriesObj[id];
    if (!isRecord(raw) || !isRecord(raw.def)) continue;
    const kind = String(raw.kind ?? "");
    if (kind === "hardware_catalogue") catalogueIds.push(id);
    else if (kind === "hardware_recipe") recipeIds.push(id);
  }

  const findings: GovernedHardwareReadinessFinding[] = [];
  let penalty = 0;
  let catalogueWarningCount = 0;
  let recipeWarningCount = 0;
  let emptyDieChainTierCount = 0;
  let unknownDieChainGoodCount = 0;
  let totalMonthlyDies = 0;
  let monthlyNetProfitCr = 0;
  let blendedMarginPct = 0;

  if (catalogueIds.length === 0) {
    findings.push({
      code: "MISSING_HARDWARE_CATALOGUE",
      severity: "error",
      entryId: "(pack)",
      message: "Governed hardware pack has no hardware_catalogue entry.",
    });
    penalty += 40;
  }

  for (let cIdx = 0; cIdx < catalogueIds.length; cIdx++) {
    const id = catalogueIds[cIdx]!;
    const def = (entriesObj[id] as Record<string, unknown>).def as Record<string, unknown>;
    const hw = analyzeGovernedHardware(def, goods);
    if (cIdx === 0) {
      const fab = simulateGovernedFabMonth(def, goods, 100);
      totalMonthlyDies = fab.totalDiesProduced;
      monthlyNetProfitCr = fab.netFabProfitCr;
      blendedMarginPct = fab.blendedMarginPct;
    }

    const rawTank = typeof def.tank === "string" ? def.tank.trim() : "";
    if (!rawTank) {
      findings.push({
        code: "MISSING_TANK_REFERENCE",
        severity: "error",
        entryId: id,
        message: `Hardware catalogue "${id}" has no reference tank unit ID.`,
      });
      penalty += 12;
      catalogueWarningCount++;
    }

    for (const warn of hw.warnings) {
      const isEconWarn =
        warn.includes("below material") || warn.includes("increase on a higher");
      findings.push({
        code: isEconWarn ? "CATALOGUE_ECONOMICS_WARNING" : "CATALOGUE_PROTOCOL_ERROR",
        severity: isEconWarn ? "warning" : "error",
        entryId: id,
        message: warn,
      });
      penalty += isEconWarn ? 8 : 12;
      catalogueWarningCount++;
    }

    for (let t = 0; t < hw.tiers.length; t++) {
      const tier = hw.tiers[t]!;
      if (tier.dieChain.length === 0) {
        emptyDieChainTierCount++;
        findings.push({
          code: "EMPTY_DIE_CHAIN_TIER",
          severity: "warning",
          entryId: id,
          message: `${tier.classLabel} die_chain has no feedstock lines.`,
        });
        penalty += 7;
        catalogueWarningCount++;
      }
      if (goods.length > 0) {
        for (const line of tier.dieChain) {
          if (line.good && !line.known) unknownDieChainGoodCount++;
        }
      }
    }
  }

  const processCounts = new Map<string, number>();
  for (const proc of KNOWN_HARDWARE_PROCESSES) processCounts.set(proc, 0);

  for (const id of recipeIds) {
    const def = (entriesObj[id] as Record<string, unknown>).def as Record<string, unknown>;
    const hr = analyzeHardwareRecipe(def);
    if (!hr.label.trim()) {
      findings.push({
        code: "MISSING_RECIPE_LABEL",
        severity: "warning",
        entryId: id,
        message: `Hardware recipe "${id}" has no display label.`,
      });
      penalty += 5;
      recipeWarningCount++;
    }
    if ((KNOWN_HARDWARE_PROCESSES as readonly string[]).includes(hr.process)) {
      processCounts.set(hr.process, (processCounts.get(hr.process) ?? 0) + 1);
    } else {
      findings.push({
        code: "UNKNOWN_RECIPE_PROCESS",
        severity: "error",
        entryId: id,
        message: `Hardware recipe "${id}" uses unknown process "${hr.process}".`,
      });
      penalty += 14;
      recipeWarningCount++;
    }
    if (hr.workUnits.some((u) => u <= 0 || u > MAX_HARDWARE_RECIPE_WORK_UNITS)) {
      findings.push({
        code: "RECIPE_WORK_UNITS_OUT_OF_BOUNDS",
        severity: "error",
        entryId: id,
        message: `Hardware recipe "${id}" work_units must lie in 1..${MAX_HARDWARE_RECIPE_WORK_UNITS}.`,
      });
      penalty += 12;
      recipeWarningCount++;
    }
    if (hr.workUnits[1] < hr.workUnits[0] || hr.workUnits[2] < hr.workUnits[1]) {
      findings.push({
        code: "RECIPE_WORK_UNITS_DECREASING",
        severity: "warning",
        entryId: id,
        message: `Hardware recipe "${id}" work_units decrease on a higher class.`,
      });
      penalty += 8;
      recipeWarningCount++;
    }
  }

  const coveredProcesses: string[] = [];
  const missingProcesses: string[] = [];
  const duplicateProcesses: string[] = [];
  for (const proc of KNOWN_HARDWARE_PROCESSES) {
    const cnt = processCounts.get(proc) ?? 0;
    if (cnt === 0) {
      missingProcesses.push(proc);
      findings.push({
        code: "MISSING_GOVERNANCE_RECIPE",
        severity: "error",
        entryId: "(pack)",
        message: `Governed hardware pack is missing a "${proc}" hardware_recipe.`,
      });
      penalty += 15;
    } else {
      coveredProcesses.push(proc);
      if (cnt > 1) {
        duplicateProcesses.push(proc);
        findings.push({
          code: "DUPLICATE_GOVERNANCE_RECIPE",
          severity: "warning",
          entryId: "(pack)",
          message: `Governed hardware pack defines ${cnt} "${proc}" hardware_recipe entries.`,
        });
        penalty += 8;
      }
    }
  }

  const totalErrors = findings.filter((f) => f.severity === "error").length;
  const totalWarnings = findings.filter((f) => f.severity === "warning").length;
  const autoFixableCount = totalErrors + totalWarnings;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const grade = governedHardwareGrade(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 85;

  return {
    isGovernedHardwarePack: catalogueIds.length > 0 || recipeIds.length > 0,
    catalogueCount: catalogueIds.length,
    recipeCount: recipeIds.length,
    coveredProcesses,
    missingProcesses,
    duplicateProcesses,
    catalogueWarningCount,
    recipeWarningCount,
    emptyDieChainTierCount,
    unknownDieChainGoodCount,
    totalMonthlyDies,
    monthlyNetProfitCr,
    blendedMarginPct,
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
 * 1-Click 5-Stage Governed Hardware Pack Compliance Healer:
 * 1) Synthesizes a Concord Standard `hardware_catalogue` if missing
 * 2) Repairs tank unit refs, strips unknown commodities, and normalizes fees/quotas/margins
 * 3) Seeds canonical feedstock lines for any empty `die_chain` class tier
 * 4) Repairs invalid/duplicate governance processes, blank labels, and non-monotonic work_units
 * 5) Synthesizes any missing `integrate`, `refit`, or `ungovern` governance recipes
 */
export function healGovernedHardwarePack(
  doc: JsonValue,
  goods: GoodCatalogEntry[] = [],
): GovernedHardwarePackHealResult {
  const beforeReadiness = analyzeGovernedHardwarePackReadiness(doc, goods);
  if (beforeReadiness.autoFixableCount === 0) {
    return {
      doc: JSON.parse(JSON.stringify(doc)) as JsonValue,
      changed: false,
      synthesizedCatalogue: 0,
      repairedCatalogues: 0,
      seededDieChainTiers: 0,
      repairedRecipes: 0,
      synthesizedRecipes: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
    };
  }

  let workingDoc: JsonValue = isRecord(doc)
    ? (JSON.parse(JSON.stringify(doc)) as JsonValue)
    : ({
        manifest: { id: "tacsim.pack.governed_hardware", version: 1, kind: "rules_definition" },
        entries: {},
      } as JsonValue);
  const root = workingDoc as Record<string, unknown>;
  if (!isRecord(root.entries)) root.entries = {};

  let synthesizedCatalogue = 0;
  let repairedCatalogues = 0;
  let seededDieChainTiers = 0;
  let repairedRecipes = 0;
  let synthesizedRecipes = 0;

  const knownGoods = new Set<string>(goods.map((g) => g.id));
  const sortedValidGoods = goods
    .map((g) => g.id)
    .filter((id) => id && id !== FORBIDDEN_DIE_CHAIN_GOOD)
    .sort(compareOrdinal);
  const canUseStandardChain =
    goods.length === 0 ||
    (knownGoods.has("instrument_boards") && knownGoods.has("strategic_ore"));

  const buildFallbackTierChain = (tierIndex: number): Array<{ good: string; units: number }> => {
    if (canUseStandardChain) {
      return STANDARD_DIE_CHAIN[tierIndex]!.map((l) => ({ good: l.good, units: l.units }));
    }
    const fallbackGood = sortedValidGoods[0] ?? "instrument_boards";
    const units = tierIndex === 0 ? 1 : tierIndex === 1 ? 2 : 4;
    return [{ good: fallbackGood, units }];
  };

  // Stage 1: Synthesize hardware_catalogue if absent
  const initialEntries = root.entries as Record<string, unknown>;
  const hasCatalogue = Object.values(initialEntries).some(
    (e) => isRecord(e) && String(e.kind ?? "") === "hardware_catalogue" && isRecord(e.def),
  );
  if (!hasCatalogue) {
    let catId = "tacsim.hardware.catalogue";
    let suffix = 2;
    while (Object.prototype.hasOwnProperty.call(initialEntries, catId)) {
      catId = `tacsim.hardware.catalogue_${suffix}`;
      suffix++;
    }
    initialEntries[catId] = {
      kind: "hardware_catalogue",
      def: {
        format: 1,
        instrument: "tacsim.credit",
        scale: 2,
        tank: "tacsim.unit.line_tank",
      },
    };
    workingDoc = applyGovernedHardwarePreset(workingDoc, catId, "concord_standard");
    if (!canUseStandardChain) {
      const catDef = (
        (workingDoc as Record<string, unknown>).entries as Record<string, Record<string, unknown>>
      )[catId]!.def as Record<string, unknown>;
      catDef.die_chain = [
        buildFallbackTierChain(0),
        buildFallbackTierChain(1),
        buildFallbackTierChain(2),
      ];
    }
    synthesizedCatalogue = 1;
  }

  // Stages 2 & 3: Repair catalogues & seed empty die-chain tiers
  const catIds = Object.keys((workingDoc as Record<string, unknown>).entries as Record<string, unknown>)
    .filter((id) => {
      const e = ((workingDoc as Record<string, unknown>).entries as Record<string, unknown>)[id];
      return isRecord(e) && String(e.kind ?? "") === "hardware_catalogue" && isRecord(e.def);
    })
    .sort(compareOrdinal);

  for (const id of catIds) {
    const entriesMap = (workingDoc as Record<string, unknown>).entries as Record<
      string,
      Record<string, unknown>
    >;
    const def = entriesMap[id]!.def as Record<string, unknown>;

    if (typeof def.tank !== "string" || !def.tank.trim()) {
      def.tank = "tacsim.unit.line_tank";
      repairedCatalogues++;
    }

    // Sanitize unknown commodities when goods catalog is supplied, and seed empty tiers
    const rawChain = Array.isArray(def.die_chain) ? def.die_chain : [];
    const nextChain: unknown[][] = [[], [], []];
    let removedUnknown = false;
    let tierSeeded = false;
    for (let t = 0; t < 3; t++) {
      const rawLines = Array.isArray(rawChain[t]) ? (rawChain[t] as unknown[]) : [];
      const kept: unknown[] = [];
      let validRemaining = 0;
      for (const item of rawLines) {
        if (!isRecord(item)) {
          kept.push(item);
          continue;
        }
        const g = String(item.good ?? "").trim();
        if (goods.length > 0 && g && g !== FORBIDDEN_DIE_CHAIN_GOOD && !knownGoods.has(g)) {
          removedUnknown = true;
          continue;
        }
        kept.push(item);
        if (g && g !== FORBIDDEN_DIE_CHAIN_GOOD) validRemaining++;
      }
      if (validRemaining === 0) {
        nextChain[t] = buildFallbackTierChain(t);
        seededDieChainTiers++;
        tierSeeded = true;
      } else {
        nextChain[t] = kept;
      }
    }
    if (removedUnknown || tierSeeded) {
      def.die_chain = nextChain;
      if (removedUnknown) repairedCatalogues++;
    }

    const rep = repairGovernedHardware(workingDoc, id, goods);
    if (rep.fixedCount > 0) {
      workingDoc = rep.doc;
      repairedCatalogues += rep.fixedCount;
    }
  }

  // Stage 4: Repair hardware_recipe entries (process validity/dedup, labels, work_units)
  const recipeEntriesMap = (workingDoc as Record<string, unknown>).entries as Record<
    string,
    Record<string, unknown>
  >;
  const recipeIds = Object.keys(recipeEntriesMap)
    .filter((id) => {
      const e = recipeEntriesMap[id];
      return isRecord(e) && String(e.kind ?? "") === "hardware_recipe" && isRecord(e.def);
    })
    .sort(compareOrdinal);

  const seenProcs = new Set<string>();
  const claimedRecipeIds = new Set<string>();
  const presetByProc = new Map<string, HardwareRecipePreset>(
    HARDWARE_RECIPE_PRESETS.map((p) => [p.process, p]),
  );

  // Pass 4a: Claim the first valid canonical recipe per process so existing valid recipes are preserved.
  for (const id of recipeIds) {
    const def = recipeEntriesMap[id]!.def as Record<string, unknown>;
    const proc = String(def.process ?? "").trim();
    if ((KNOWN_HARDWARE_PROCESSES as readonly string[]).includes(proc) && !seenProcs.has(proc)) {
      seenProcs.add(proc);
      claimedRecipeIds.add(id);
    }
  }

  // Pass 4b: Reassign or prune unclaimed (unknown/duplicate) recipes, and repair labels & work_units.
  for (const id of recipeIds) {
    const entriesMap = (workingDoc as Record<string, unknown>).entries as Record<
      string,
      Record<string, unknown>
    >;
    const def = entriesMap[id]!.def as Record<string, unknown>;
    let proc = String(def.process ?? "").trim();

    if (!claimedRecipeIds.has(id)) {
      const nextMissing = KNOWN_HARDWARE_PROCESSES.find((p) => !seenProcs.has(p));
      if (nextMissing) {
        def.process = nextMissing;
        proc = nextMissing;
        seenProcs.add(proc);
        claimedRecipeIds.add(id);
        repairedRecipes++;
      } else {
        // All 3 canonical processes already covered: drop extra duplicate recipe
        delete entriesMap[id];
        repairedRecipes++;
        continue;
      }
    }

    if (typeof def.label !== "string" || !def.label.trim()) {
      def.label = presetByProc.get(proc)?.label ?? `Governed hardware ${proc}`;
      repairedRecipes++;
    }

    const rep = repairGovernedHardware(workingDoc, id, goods);
    if (rep.fixedCount > 0) {
      workingDoc = rep.doc;
      repairedRecipes += rep.fixedCount;
    }
  }

  // Stage 5: Synthesize any missing canonical governance recipes (integrate, refit, ungovern)
  const finalEntries = (workingDoc as Record<string, unknown>).entries as Record<string, unknown>;
  for (const proc of KNOWN_HARDWARE_PROCESSES) {
    if (seenProcs.has(proc)) continue;
    const preset = presetByProc.get(proc)!;
    let recId = `core_${proc}`;
    let suffix = 2;
    while (Object.prototype.hasOwnProperty.call(finalEntries, recId)) {
      recId = `core_${proc}_${suffix}`;
      suffix++;
    }
    finalEntries[recId] = {
      kind: "hardware_recipe",
      def: {
        format: 1,
        label: preset.label,
        process: preset.process,
        work_units: [...preset.workUnits],
      },
    };
    seenProcs.add(proc);
    synthesizedRecipes++;
  }

  const afterReadiness = analyzeGovernedHardwarePackReadiness(workingDoc, goods);
  const totalActions =
    synthesizedCatalogue +
    repairedCatalogues +
    seededDieChainTiers +
    repairedRecipes +
    synthesizedRecipes;

  return {
    doc: workingDoc,
    changed: totalActions > 0,
    synthesizedCatalogue,
    repairedCatalogues,
    seededDieChainTiers,
    repairedRecipes,
    synthesizedRecipes,
    totalActions,
    beforeReadiness,
    afterReadiness,
  };
}

// =========================================================================
// Multi-Pack Relay Infrastructure, Service Tariff & Governed Hardware
// Ecosystem Matrix (PR 275 / Engine #157)
// =========================================================================

export type RelayHardwarePackRole =
  | "relay_network"
  | "relay_service"
  | "relay_manufacture"
  | "governed_hardware";

export type RelayHardwareEcosystemFindingCode =
  | "EMPTY_INFRASTRUCTURE_ECOSYSTEM"
  | "HARDWARE_PACK_NOT_READY"
  | "RELAY_NETWORK_TOPOLOGY_ERROR"
  | "RELAY_SERVICE_POLICY_INVALID"
  | "INVALID_RELAY_PLACE_REF"
  | "UNKNOWN_RELAY_ROOM_REF"
  | "DUPLICATE_RELAY_MANIFEST_VERSION"
  | "RELAY_NETWORK_SPOF"
  | "MISSING_RELAY_SERVICE_CONFIG"
  | "MISSING_RELAY_MANUFACTURE_SUPPLY"
  | "MISSING_RELAY_NETWORK_PACK"
  | "HARDWARE_FEEDSTOCK_UNKNOWN_GOOD"
  | "RELAY_TARIFF_FLAT_PREMIUM";

export interface RelayHardwareEcosystemPackInput {
  packId: string;
  doc: JsonValue;
}

export interface RelayHardwareEcosystemFinding {
  severity: "error" | "warning";
  code: RelayHardwareEcosystemFindingCode;
  targetId: string;
  message: string;
}

export interface RelayHardwarePackSummaryRow {
  packId: string;
  role: RelayHardwarePackRole;
  manifestId: string;
  manifestVersion: number;
  isHistoricalSnapshot: boolean;
  nodeCount: number;
  pairCount: number;
  bandwidthUnitsPerSec: number;
  coveredRoomCount: number;
  failoverResiliencePct: number;
  billingGovernmentCount: number;
  recipeCount: number;
  monthlyDies: number;
  readinessScore: number;
  grade: GovernedHardwareReadinessGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
}

export interface CatalogRelayHardwareEcosystemReport {
  totalEcosystemPacks: number;
  activePackCount: number;
  historicalSnapshotCount: number;
  readyPackCount: number;
  blockedPackCount: number;
  relayNetworkCount: number;
  relayServiceCount: number;
  relayManufactureCount: number;
  governedHardwareCount: number;
  activeRelayNodeCount: number;
  activeRelayPairCount: number;
  activeTotalBandwidth: number;
  activeCoveredRoomCount: number;
  distinctStationsCovered: number;
  verifiedStationRoomRefs: number;
  brokenStationRoomRefs: number;
  billingGovernmentCount: number;
  relayManufactureProducts: string[];
  totalMonthlyHardwareDies: number;
  errorCount: number;
  warningCount: number;
  ecosystemScore: number;
  grade: GovernedHardwareReadinessGrade;
  packs: RelayHardwarePackSummaryRow[];
  findings: RelayHardwareEcosystemFinding[];
  summary: string;
  markdownReport: string;
}

/** Classifies a pack document into its relay/hardware infrastructure role, or null if unrelated. */
export function classifyRelayHardwarePackRole(
  doc: JsonValue | null | undefined,
): RelayHardwarePackRole | null {
  if (!isRecord(doc)) return null;
  if (isRecord(doc.entries)) {
    let hasRelayNetwork = false;
    let hasHardware = false;
    let hasRelayMfg = false;
    for (const val of Object.values(doc.entries)) {
      if (!isRecord(val) || !isRecord(val.def)) continue;
      const k = String(val.kind ?? "");
      if (k === "relay_network") {
        hasRelayNetwork = true;
      } else if (k === "hardware_catalogue" || k === "hardware_recipe") {
        hasHardware = true;
      } else if (k === "recipe") {
        const outputs = Array.isArray(val.def.outputs) ? val.def.outputs : [];
        const reqs = Array.isArray(val.def.requires) ? val.def.requires : [];
        const outputsRelay = outputs.some(
          (o) => isRecord(o) && typeof o.commodity === "string" && o.commodity.startsWith("relay_"),
        );
        const requiresRelay = reqs.some(
          (r) => typeof r === "string" && r.startsWith("relay."),
        );
        if (outputsRelay || requiresRelay) {
          hasRelayMfg = true;
        }
      }
    }
    if (hasRelayNetwork) return "relay_network";
    if (hasHardware) return "governed_hardware";
    if (hasRelayMfg) return "relay_manufacture";
  }
  if (isRecord(doc.policy) && isRecord(doc.retail) && isRecord(doc.billing)) {
    return "relay_service";
  }
  return null;
}

/** Returns true if `doc` belongs to the relay infrastructure or governed hardware ecosystem. */
export function isRelayHardwareEcosystemPackDoc(doc: JsonValue | null | undefined): boolean {
  return classifyRelayHardwarePackRole(doc) !== null;
}

function extractStationRoomsForRelay(doc: JsonValue | null | undefined): {
  stationPackId: string;
  rooms: Set<string>;
} | null {
  if (!isRecord(doc) || !isRecord(doc.entries)) return null;
  const rooms = new Set<string>();
  for (const [eid, val] of Object.entries(doc.entries)) {
    if (isRecord(val) && val.kind === "room" && isRecord(val.def)) {
      rooms.add(eid);
    }
  }
  if (rooms.size === 0) return null;
  const manifest = isRecord(doc.manifest) ? doc.manifest : {};
  const stationPackId = typeof manifest.id === "string" ? manifest.id.trim() : "";
  if (!stationPackId) return null;
  return { stationPackId, rooms };
}

/**
 * Cross-audits multi-pack relay networks (`relays/*.json`), relay service SLA &
 * government billing tariffs (`relays/service-v1.json`), relay manufacturing recipes
 * (`relays/manufacture-v1.json`), governed hardware catalogs (`hardware/governed_hardware.json`),
 * and optional station neighborhood packs (`atlas/neighborhood.*.json`) for room-ref verification.
 */
export function auditCatalogRelayHardwareEcosystem(
  inputs: readonly RelayHardwareEcosystemPackInput[],
  goods: GoodCatalogEntry[] = [],
): CatalogRelayHardwareEcosystemReport {
  const stationRoomsByPack = new Map<string, Set<string>>();
  const knownGoods = new Set<string>(goods.map((g) => g.id).filter(Boolean));

  interface StagedEcoPack {
    packId: string;
    role: RelayHardwarePackRole;
    manifestId: string;
    manifestVersion: number;
    doc: JsonValue;
  }
  const ecoPacks: StagedEcoPack[] = [];
  const maxRelayVersionByManifest = new Map<string, number>();
  const relayManifestVersionOwners = new Map<string, string[]>();

  for (let i = 0; i < inputs.length; i++) {
    const inp = inputs[i];
    if (!inp || !inp.doc) continue;

    const st = extractStationRoomsForRelay(inp.doc);
    if (st) {
      const existing = stationRoomsByPack.get(st.stationPackId) ?? new Set<string>();
      for (const r of st.rooms) existing.add(r);
      stationRoomsByPack.set(st.stationPackId, existing);
    }

    const role = classifyRelayHardwarePackRole(inp.doc);
    if (!role) continue;

    const root = inp.doc as Record<string, unknown>;
    const manifest = isRecord(root.manifest) ? root.manifest : {};
    const manifestId = typeof manifest.id === "string" ? manifest.id.trim() : "";
    let manifestVersion = 0;
    if (typeof manifest.version === "number" && Number.isFinite(manifest.version) && manifest.version > 0) {
      manifestVersion = Math.floor(manifest.version);
    } else if (role === "relay_service" && isRecord(root.policy)) {
      const pv = Number(root.policy.version ?? 0);
      if (Number.isFinite(pv) && pv > 0) manifestVersion = Math.floor(pv);
    }
    const trimmedPackId = (inp.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `infra_${i + 1}`;

    ecoPacks.push({ packId, role, manifestId, manifestVersion, doc: inp.doc });

    if (role === "relay_network" && manifestId) {
      if (manifestVersion > 0) {
        const curMax = maxRelayVersionByManifest.get(manifestId) ?? 0;
        if (manifestVersion > curMax) maxRelayVersionByManifest.set(manifestId, manifestVersion);
      }
      const verKey = `${manifestId}@v${manifestVersion}`;
      const owners = relayManifestVersionOwners.get(verKey) ?? [];
      owners.push(packId);
      relayManifestVersionOwners.set(verKey, owners);
    }
  }

  const findings: RelayHardwareEcosystemFinding[] = [];
  const packRows: RelayHardwarePackSummaryRow[] = [];

  let relayNetworkCount = 0;
  let relayServiceCount = 0;
  let relayManufactureCount = 0;
  let governedHardwareCount = 0;
  let historicalSnapshotCount = 0;

  let activeRelayNodeCount = 0;
  let activeRelayPairCount = 0;
  let activeTotalBandwidth = 0;
  let activeCoveredRoomCount = 0;
  const distinctStationsSet = new Set<string>();
  let verifiedStationRoomRefs = 0;
  let brokenStationRoomRefs = 0;
  let billingGovernmentCount = 0;
  const relayManufactureProductsSet = new Set<string>();
  let totalMonthlyHardwareDies = 0;

  for (const [verKey, owners] of [...relayManifestVersionOwners.entries()].sort(([a], [b]) =>
    compareOrdinal(a, b),
  )) {
    if (owners.length > 1) {
      const sortedOwners = [...owners].sort(compareOrdinal);
      findings.push({
        severity: "error",
        code: "DUPLICATE_RELAY_MANIFEST_VERSION",
        targetId: verKey,
        message: `Duplicate relay network manifest '${verKey}' declared across packs: ${sortedOwners.join(", ")}.`,
      });
    }
  }

  for (const ep of ecoPacks) {
    const root = ep.doc as Record<string, unknown>;
    let isHistoricalSnapshot = false;
    if (ep.role === "relay_network" && ep.manifestId && ep.manifestVersion > 0) {
      const maxVer = maxRelayVersionByManifest.get(ep.manifestId) ?? ep.manifestVersion;
      if (ep.manifestVersion < maxVer) {
        isHistoricalSnapshot = true;
        historicalSnapshotCount += 1;
      }
    }

    if (ep.role === "relay_network") {
      relayNetworkCount += 1;
      const entriesObj = isRecord(root.entries) ? (root.entries as Record<string, unknown>) : {};
      const relayEntryId = Object.keys(entriesObj)
        .sort(compareOrdinal)
        .find((eid) => {
          const v = entriesObj[eid];
          return isRecord(v) && v.kind === "relay_network" && isRecord(v.def);
        });
      const relayDef =
        relayEntryId && isRecord(entriesObj[relayEntryId])
          ? ((entriesObj[relayEntryId] as Record<string, unknown>).def as Record<string, unknown>)
          : {};

      const net = analyzeRelayNetwork(relayDef, 520, 220);
      const failover = simulateRelayFailover(relayDef, null);
      const bwInt = roundAwayFromZero(net.totalBandwidth);

      let packErrs = 0;
      let packWarns = 0;

      for (const w of net.warnings) {
        if (w.includes("single point of failure")) continue;
        packErrs += 1;
        findings.push({
          severity: "error",
          code: "RELAY_NETWORK_TOPOLOGY_ERROR",
          targetId: ep.packId,
          message: `Relay pack '${ep.packId}': ${w}`,
        });
      }

      const rawNodes = isRecord(relayDef.nodes) ? relayDef.nodes : {};
      const nodeIds = Object.keys(rawNodes).sort(compareOrdinal);
      for (const nid of nodeIds) {
        const ndObj = isRecord(rawNodes[nid]) ? (rawNodes[nid] as Record<string, unknown>) : {};
        const place = isRecord(ndObj.place) ? ndObj.place : {};
        const placePack = typeof place.pack === "string" ? place.pack.trim() : "";
        const placeEntry = typeof place.entry === "string" ? place.entry.trim() : "";
        if (!placePack || !placeEntry) {
          packErrs += 1;
          findings.push({
            severity: "error",
            code: "INVALID_RELAY_PLACE_REF",
            targetId: `${ep.packId}:${nid}`,
            message: `Relay node '${nid}' (${ep.packId}) is missing a station pack or room entry in 'place'.`,
          });
        } else {
          if (!isHistoricalSnapshot) distinctStationsSet.add(placePack);
          const knownRooms = stationRoomsByPack.get(placePack);
          if (knownRooms) {
            if (knownRooms.has(placeEntry)) {
              if (!isHistoricalSnapshot) verifiedStationRoomRefs += 1;
            } else {
              if (!isHistoricalSnapshot) brokenStationRoomRefs += 1;
              packErrs += 1;
              findings.push({
                severity: "error",
                code: "UNKNOWN_RELAY_ROOM_REF",
                targetId: `${placePack}:${placeEntry}`,
                message: `Relay node '${nid}' (${ep.packId}) place references missing room '${placeEntry}' in station '${placePack}'.`,
              });
            }
          }
        }

        const covList = Array.isArray(ndObj.coverage) ? ndObj.coverage : [];
        for (const item of covList) {
          if (!isRecord(item)) continue;
          const covPack = typeof item.pack === "string" ? item.pack.trim() : "";
          const covEntry = typeof item.entry === "string" ? item.entry.trim() : "";
          if (!isHistoricalSnapshot && covPack) distinctStationsSet.add(covPack);
          if (covPack && covEntry) {
            const knownRooms = stationRoomsByPack.get(covPack);
            if (knownRooms) {
              if (knownRooms.has(covEntry)) {
                if (!isHistoricalSnapshot) verifiedStationRoomRefs += 1;
              } else {
                if (!isHistoricalSnapshot) brokenStationRoomRefs += 1;
                packErrs += 1;
                findings.push({
                  severity: "error",
                  code: "UNKNOWN_RELAY_ROOM_REF",
                  targetId: `${covPack}:${covEntry}`,
                  message: `Relay node '${nid}' (${ep.packId}) coverage references missing room '${covEntry}' in station '${covPack}'.`,
                });
              }
            }
          }
        }
      }

      const hasSpof =
        net.singlePointOfFailureNode !== null ||
        (failover.nodeCount >= 3 && failover.grade === "FRAGILE");
      if (!isHistoricalSnapshot && hasSpof) {
        packWarns += 1;
        const spofTarget = net.singlePointOfFailureNode ?? ep.packId;
        findings.push({
          severity: "warning",
          code: "RELAY_NETWORK_SPOF",
          targetId: spofTarget,
          message: `Relay pack '${ep.packId}' has single-point-of-failure hub '${net.singlePointOfFailureNode ?? "mesh"}' (failover resilience ${failover.resilienceScore}%).`,
        });
      }

      if (!isHistoricalSnapshot) {
        activeRelayNodeCount += net.nodes.length;
        activeRelayPairCount += net.links.length;
        activeTotalBandwidth += bwInt;
        activeCoveredRoomCount += net.totalCoveredRooms;
      }

      const readinessScore = Math.max(0, Math.min(100, 100 - packErrs * 20 - packWarns * 10));
      const readyForRelease = packErrs === 0 && readinessScore >= 85;
      packRows.push({
        packId: ep.packId,
        role: ep.role,
        manifestId: ep.manifestId,
        manifestVersion: ep.manifestVersion,
        isHistoricalSnapshot,
        nodeCount: net.nodes.length,
        pairCount: net.links.length,
        bandwidthUnitsPerSec: bwInt,
        coveredRoomCount: net.totalCoveredRooms,
        failoverResiliencePct: failover.resilienceScore,
        billingGovernmentCount: 0,
        recipeCount: 0,
        monthlyDies: 0,
        readinessScore,
        grade: governedHardwareGrade(readinessScore),
        readyForRelease,
        errorCount: packErrs,
        warningCount: packWarns,
      });
    } else if (ep.role === "relay_service") {
      relayServiceCount += 1;
      const policy = isRecord(root.policy) ? root.policy : {};
      const retail = isRecord(root.retail) ? root.retail : {};
      const billing = isRecord(root.billing) ? root.billing : {};
      const tariff = isRecord(billing.tariff) ? billing.tariff : null;

      let packErrs = 0;
      let packWarns = 0;
      const addSvcErr = (detail: string): void => {
        packErrs += 1;
        findings.push({
          severity: "error",
          code: "RELAY_SERVICE_POLICY_INVALID",
          targetId: ep.packId,
          message: `Relay service '${ep.packId}': ${detail}`,
        });
      };

      const bytesPerUnit = Number(policy.bytes_per_unit ?? 0);
      const shortMsg = Number(policy.short_message_bytes ?? 0);
      const burstUnits = Number(policy.burst_units ?? 0);
      const stdDelay = Number(policy.standard_delay_s ?? -1);
      const defMin = Number(policy.deferred_min_s ?? 0);
      const winPeriod = Number(policy.window_period_s ?? 0);
      const winDur = Number(policy.window_duration_s ?? 0);
      const aging = Number(policy.aging_s ?? 0);

      if (!Number.isFinite(bytesPerUnit) || bytesPerUnit <= 0) addSvcErr("policy.bytes_per_unit must be positive.");
      if (!Number.isFinite(shortMsg) || shortMsg <= 0 || shortMsg < bytesPerUnit) {
        addSvcErr("policy.short_message_bytes must be >= policy.bytes_per_unit.");
      }
      if (!Number.isFinite(burstUnits) || burstUnits <= 0) addSvcErr("policy.burst_units must be positive.");
      if (!Number.isFinite(stdDelay) || stdDelay < 0) addSvcErr("policy.standard_delay_s cannot be negative.");
      if (!Number.isFinite(defMin) || defMin <= stdDelay) {
        addSvcErr("policy.deferred_min_s must exceed policy.standard_delay_s.");
      }
      if (!Number.isFinite(winPeriod) || winPeriod <= 0) addSvcErr("policy.window_period_s must be positive.");
      if (!Number.isFinite(winDur) || winDur <= 0 || (winPeriod > 0 && winDur > winPeriod)) {
        addSvcErr("policy.window_duration_s must lie in 1..window_period_s.");
      }
      if (!Number.isFinite(aging) || aging <= 0) addSvcErr("policy.aging_s must be positive.");

      const rStd = Number(retail.standard_minor ?? 0);
      const rPri = Number(retail.priority_minor ?? 0);
      const rQuote = Number(retail.quote_secs ?? 0);
      const rRes = Number(retail.reservation_secs ?? 0);

      if (!Number.isFinite(rStd) || rStd <= 0) addSvcErr("retail.standard_minor must be positive.");
      if (!Number.isFinite(rPri) || rPri <= rStd) addSvcErr("retail.priority_minor must exceed retail.standard_minor.");
      if (!Number.isFinite(rQuote) || rQuote <= 0) addSvcErr("retail.quote_secs must be positive.");
      if (!Number.isFinite(rRes) || rRes <= 0 || rRes < rQuote) {
        addSvcErr("retail.reservation_secs must be >= retail.quote_secs.");
      }

      let tPri = 0;
      let tSov = 0;
      if (!tariff) {
        addSvcErr("billing.tariff object is missing.");
      } else {
        const tPeriod = Number(tariff.period_secs ?? 0);
        const tStd = Number(tariff.standard_minor ?? 0);
        tPri = Number(tariff.priority_minor ?? 0);
        tSov = Number(tariff.sovereign_minor ?? 0);
        const tQuote = Number(tariff.quote_secs ?? 0);
        if (!Number.isFinite(tPeriod) || tPeriod <= 0) addSvcErr("billing.tariff.period_secs must be positive.");
        if (!Number.isFinite(tStd) || tStd <= 0) addSvcErr("billing.tariff.standard_minor must be positive.");
        if (!Number.isFinite(tPri) || tPri <= tStd) {
          addSvcErr("billing.tariff.priority_minor must exceed billing.tariff.standard_minor.");
        }
        if (!Number.isFinite(tSov) || tSov <= tPri) {
          addSvcErr("billing.tariff.sovereign_minor must exceed billing.tariff.priority_minor.");
        }
        if (!Number.isFinite(tQuote) || tQuote <= 0) addSvcErr("billing.tariff.quote_secs must be positive.");
      }

      const rawGovs = Array.isArray(billing.governments) ? billing.governments : [];
      let validGovCount = 0;
      for (const g of rawGovs) {
        if (!isRecord(g)) continue;
        const port = typeof g.port === "string" ? g.port.trim() : "";
        const inst = typeof g.institution === "string" ? g.institution.trim() : "";
        const gov = typeof g.government === "string" ? g.government.trim() : "";
        if (port && inst && gov) validGovCount += 1;
      }
      if (validGovCount === 0) {
        addSvcErr("billing.governments must register at least one government port.");
      }
      billingGovernmentCount += validGovCount;

      if (rStd > 0 && rPri > rStd && rPri < rStd * 2) {
        packWarns += 1;
        findings.push({
          severity: "warning",
          code: "RELAY_TARIFF_FLAT_PREMIUM",
          targetId: ep.packId,
          message: `Relay service '${ep.packId}' retail priority (${rPri}) is less than 2x standard (${rStd}).`,
        });
      }
      if (tPri > 0 && tSov > tPri && tSov < tPri * 2) {
        packWarns += 1;
        findings.push({
          severity: "warning",
          code: "RELAY_TARIFF_FLAT_PREMIUM",
          targetId: ep.packId,
          message: `Relay service '${ep.packId}' sovereign tariff (${tSov}) is less than 2x priority (${tPri}).`,
        });
      }

      const readinessScore = Math.max(0, Math.min(100, 100 - packErrs * 20 - packWarns * 10));
      const readyForRelease = packErrs === 0 && readinessScore >= 85;
      packRows.push({
        packId: ep.packId,
        role: ep.role,
        manifestId: ep.manifestId,
        manifestVersion: ep.manifestVersion,
        isHistoricalSnapshot: false,
        nodeCount: 0,
        pairCount: 0,
        bandwidthUnitsPerSec: 0,
        coveredRoomCount: 0,
        failoverResiliencePct: 0,
        billingGovernmentCount: validGovCount,
        recipeCount: 0,
        monthlyDies: 0,
        readinessScore,
        grade: governedHardwareGrade(readinessScore),
        readyForRelease,
        errorCount: packErrs,
        warningCount: packWarns,
      });
    } else if (ep.role === "relay_manufacture") {
      relayManufactureCount += 1;
      const entriesObj = isRecord(root.entries) ? (root.entries as Record<string, unknown>) : {};
      const rIds = Object.keys(entriesObj).sort(compareOrdinal);
      let recipeCount = 0;
      let packErrs = 0;
      let packWarns = 0;

      for (const rid of rIds) {
        const raw = entriesObj[rid];
        if (!isRecord(raw) || raw.kind !== "recipe" || !isRecord(raw.def)) continue;
        recipeCount += 1;
        const def = raw.def;
        const wu = Number(def.work_units ?? 0);
        const ins = Array.isArray(def.inputs) ? def.inputs : [];
        const outs = Array.isArray(def.outputs) ? def.outputs : [];
        if (!Number.isFinite(wu) || wu <= 0 || ins.length === 0 || outs.length === 0) {
          packErrs += 1;
          findings.push({
            severity: "error",
            code: "HARDWARE_PACK_NOT_READY",
            targetId: `${ep.packId}:${rid}`,
            message: `Relay manufacture recipe '${rid}' (${ep.packId}) has invalid work_units or empty inputs/outputs.`,
          });
        }
        for (const o of outs) {
          if (isRecord(o) && typeof o.commodity === "string" && o.commodity.trim()) {
            relayManufactureProductsSet.add(o.commodity.trim());
          }
        }
        if (knownGoods.size > 0) {
          for (const inpLine of ins) {
            if (!isRecord(inpLine) || typeof inpLine.commodity !== "string") continue;
            const c = inpLine.commodity.trim();
            if (c && !knownGoods.has(c)) {
              packWarns += 1;
              findings.push({
                severity: "warning",
                code: "HARDWARE_FEEDSTOCK_UNKNOWN_GOOD",
                targetId: `${ep.packId}:${c}`,
                message: `Relay manufacture recipe '${rid}' (${ep.packId}) references unknown feedstock commodity '${c}'.`,
              });
            }
          }
        }
      }

      const readinessScore = Math.max(0, Math.min(100, 100 - packErrs * 20 - packWarns * 10));
      const readyForRelease = packErrs === 0 && readinessScore >= 85;
      packRows.push({
        packId: ep.packId,
        role: ep.role,
        manifestId: ep.manifestId,
        manifestVersion: ep.manifestVersion,
        isHistoricalSnapshot: false,
        nodeCount: 0,
        pairCount: 0,
        bandwidthUnitsPerSec: 0,
        coveredRoomCount: 0,
        failoverResiliencePct: 0,
        billingGovernmentCount: 0,
        recipeCount,
        monthlyDies: 0,
        readinessScore,
        grade: governedHardwareGrade(readinessScore),
        readyForRelease,
        errorCount: packErrs,
        warningCount: packWarns,
      });
    } else if (ep.role === "governed_hardware") {
      governedHardwareCount += 1;
      const ready = analyzeGovernedHardwarePackReadiness(ep.doc, goods);
      totalMonthlyHardwareDies += ready.totalMonthlyDies;

      if (!ready.readyForRelease) {
        findings.push({
          severity: "error",
          code: "HARDWARE_PACK_NOT_READY",
          targetId: ep.packId,
          message: `Governed hardware pack '${ep.packId}' is not release-ready (Grade ${ready.grade} ${ready.readinessScore}%, ${ready.totalErrors}e/${ready.totalWarnings}w).`,
        });
      }
      if (goods.length > 0 && ready.unknownDieChainGoodCount > 0) {
        findings.push({
          severity: "warning",
          code: "HARDWARE_FEEDSTOCK_UNKNOWN_GOOD",
          targetId: ep.packId,
          message: `Governed hardware pack '${ep.packId}' references ${ready.unknownDieChainGoodCount} unknown die-chain feedstock good(s).`,
        });
      }

      packRows.push({
        packId: ep.packId,
        role: ep.role,
        manifestId: ep.manifestId,
        manifestVersion: ep.manifestVersion,
        isHistoricalSnapshot: false,
        nodeCount: 0,
        pairCount: 0,
        bandwidthUnitsPerSec: 0,
        coveredRoomCount: 0,
        failoverResiliencePct: 0,
        billingGovernmentCount: 0,
        recipeCount: ready.recipeCount,
        monthlyDies: ready.totalMonthlyDies,
        readinessScore: ready.readinessScore,
        grade: ready.grade,
        readyForRelease: ready.readyForRelease,
        errorCount: ready.totalErrors,
        warningCount: ready.totalWarnings,
      });
    }
  }

  const totalEcosystemPacks = packRows.length;
  const activePackCount = totalEcosystemPacks - historicalSnapshotCount;
  const readyPackCount = packRows.filter((p) => p.readyForRelease).length;
  const blockedPackCount = totalEcosystemPacks - readyPackCount;
  const relayManufactureProducts = [...relayManufactureProductsSet].sort(compareOrdinal);

  if (totalEcosystemPacks === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_INFRASTRUCTURE_ECOSYSTEM",
      targetId: "ecosystem",
      message: "No valid relay network, relay service, relay manufacture, or governed hardware packs were supplied to audit.",
    });
  } else {
    if (relayNetworkCount > 0 && relayServiceCount === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_RELAY_SERVICE_CONFIG",
        targetId: "relay_service",
        message: "Relay ecosystem defines network topologies without a relay service policy & tariff pack.",
      });
    }
    if (relayNetworkCount > 0 && !relayManufactureProductsSet.has("relay_pair")) {
      findings.push({
        severity: "warning",
        code: "MISSING_RELAY_MANUFACTURE_SUPPLY",
        targetId: "relay_manufacture",
        message: "Relay ecosystem has no manufacturing recipe producing 'relay_pair' replacement hardware.",
      });
    }
    if (relayNetworkCount === 0 && (relayServiceCount > 0 || relayManufactureCount > 0)) {
      findings.push({
        severity: "warning",
        code: "MISSING_RELAY_NETWORK_PACK",
        targetId: "relay_network",
        message: "Relay service or manufacture packs are staged without an active relay_network topology pack.",
      });
    }
  }

  packRows.sort(
    (a, b) =>
      (a.isHistoricalSnapshot ? 1 : 0) - (b.isHistoricalSnapshot ? 1 : 0) ||
      (a.readyForRelease ? 1 : 0) - (b.readyForRelease ? 1 : 0) ||
      a.readinessScore - b.readinessScore ||
      b.errorCount - a.errorCount ||
      compareOrdinal(a.packId, b.packId),
  );

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      compareOrdinal(a.code, b.code) ||
      compareOrdinal(a.targetId, b.targetId) ||
      compareOrdinal(a.message, b.message),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const ecosystemScore =
    totalEcosystemPacks === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 16 - warningCount * 5));
  const grade = governedHardwareGrade(ecosystemScore);
  const distinctStationsCovered = distinctStationsSet.size;

  const summary = `Relay & Hardware Matrix Grade ${grade} (${ecosystemScore}%) · ${readyPackCount}/${totalEcosystemPacks} packs (${historicalSnapshotCount} hist) · ${activeRelayNodeCount} nodes / ${activeRelayPairCount} pairs (${activeTotalBandwidth} u/s) · ${billingGovernmentCount} govs · ${totalMonthlyHardwareDies} dies/mo · ${errorCount}e/${warningCount}w`;

  const productsStr = relayManufactureProducts.length > 0 ? relayManufactureProducts.join(", ") : "none";
  const mdLines: string[] = [
    "## Multi-Pack Relay Infrastructure & Governed Hardware Ecosystem Matrix",
    "",
    `- **Score:** Grade ${grade} (${ecosystemScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Packs:** ${totalEcosystemPacks} pack(s) (${activePackCount} active, ${historicalSnapshotCount} historical, ${readyPackCount}/${totalEcosystemPacks} release-ready) · ${relayNetworkCount} network / ${relayServiceCount} service / ${relayManufactureCount} mfg / ${governedHardwareCount} hardware`,
    `- **Active Relay Mesh:** ${activeRelayNodeCount} node(s), ${activeRelayPairCount} pair(s), ${activeTotalBandwidth} u/s, ${activeCoveredRoomCount} covered rooms across ${distinctStationsCovered} station(s) (${verifiedStationRoomRefs} verified / ${brokenStationRoomRefs} broken refs)`,
    `- **Governance & Supply:** ${billingGovernmentCount} billing government(s) · ${totalMonthlyHardwareDies} monthly core dies · Relay products: ${productsStr}`,
  ];

  if (packRows.length > 0) {
    mdLines.push(
      "",
      "### Ecosystem Packs (Weakest First)",
      "",
      "| Pack | Role | Version | Readiness | Key Metric | Status |",
      "| :--- | :--- | :---: | :---: | :--- | :---: |",
    );
    for (const pr of packRows) {
      const verStr = pr.manifestVersion > 0 ? `v${pr.manifestVersion}` : "-";
      let metric = "";
      if (pr.role === "relay_network") {
        metric = `${pr.nodeCount}n/${pr.pairCount}p · ${pr.bandwidthUnitsPerSec} u/s · ${pr.failoverResiliencePct}% res`;
      } else if (pr.role === "relay_service") {
        metric = `${pr.billingGovernmentCount} govs`;
      } else if (pr.role === "relay_manufacture") {
        metric = `${pr.recipeCount} recipes`;
      } else {
        metric = `${pr.monthlyDies} dies/mo · ${pr.recipeCount} recipes`;
      }
      const status = pr.isHistoricalSnapshot ? "historical" : pr.readyForRelease ? "ready" : "blocked";
      mdLines.push(
        `| \`${pr.packId}\` | ${pr.role} | ${verStr} | ${pr.grade} (${pr.readinessScore}%) | ${metric} | ${status} |`,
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
    totalEcosystemPacks,
    activePackCount,
    historicalSnapshotCount,
    readyPackCount,
    blockedPackCount,
    relayNetworkCount,
    relayServiceCount,
    relayManufactureCount,
    governedHardwareCount,
    activeRelayNodeCount,
    activeRelayPairCount,
    activeTotalBandwidth,
    activeCoveredRoomCount,
    distinctStationsCovered,
    verifiedStationRoomRefs,
    brokenStationRoomRefs,
    billingGovernmentCount,
    relayManufactureProducts,
    totalMonthlyHardwareDies,
    errorCount,
    warningCount,
    ecosystemScore,
    grade,
    packs: packRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
