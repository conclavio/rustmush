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

  if (!Number.isFinite(tankMinor) || tankMinor <= 0) {
    warnings.push("Tank reference price (tank_minor) must be positive.");
  }
  if (fittingFeeCr < 0 || ungovernFeeCr < 0) {
    warnings.push("Hardware fitting and ungovern fees cannot be negative.");
  }

  const tiers: HardwareClassTierSummary[] = [];
  for (let i = 0; i < 3; i++) {
    const cMinor = coreMinor[i]!;
    const corePriceCr = cMinor / divisor;
    const corePctOfTank = tankPriceCr > 0 ? Math.round((corePriceCr / tankPriceCr) * 1000) / 10 : 0;
    const integrationFeeCr = Math.round(((corePriceCr * integrationPermille) / 1000) * 100) / 100;
    const dies = monthlyDies[i]!;
    const monthlyCapValueCr = Math.round(dies * corePriceCr);

    const rawLines = Array.isArray(rawChain[i]) ? (rawChain[i] as unknown[]) : [];
    const dieChain: DieChainLine[] = [];
    const seenGoods = new Set<string>();
    let materialCostCr = 0;
    let hasInvalidLine = false;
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
        }
      }
      if (goods.length > 0 && !known && good) {
        warnings.push(`${CLASS_LABELS[i]} die chain references unknown commodity "${good}".`);
      }
    }
    if (hasInvalidLine) {
      warnings.push(`${CLASS_LABELS[i]} die chain contains a line with missing commodity or non-positive units.`);
    }

    const grossMarginCr = Math.round((corePriceCr - materialCostCr) * 100) / 100;
    const marginPct =
      corePriceCr > 0 ? Math.round((grossMarginCr / corePriceCr) * 1000) / 10 : 0;

    if (dies <= 0) {
      warnings.push(`${CLASS_LABELS[i]} monthly die quota is zero (halted supply).`);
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
  if (integrationPermille < 0 || integrationPermille > 1000) {
    warnings.push(`Integration markup (${integrationPermille} permille) must lie in 0..1000.`);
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
  if (workUnits.some((u) => u <= 0)) {
    warnings.push("Every hardware class should require at least 1 work unit.");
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
  cur[classIndex] = Math.max(0, Math.round(nextValue));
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
            good: String(item.good ?? ""),
            units: Math.max(1, Number(item.units ?? 1)),
          }));
      }
    }
  }

  const bucket = chain[classIndex]!;
  if (action.type === "add") {
    bucket.push({ good: action.good.trim() || "strategic_ore", units: Math.max(1, Math.round(action.units)) });
  } else if (action.type === "update" && bucket[action.lineIndex]) {
    const existing = bucket[action.lineIndex]!;
    bucket[action.lineIndex] = {
      good: action.good !== undefined ? action.good : existing.good,
      units: action.units !== undefined ? Math.max(1, Math.round(action.units)) : existing.units,
    };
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
      Math.max(1, Math.round(wu[0])),
      Math.max(1, Math.round(wu[1])),
      Math.max(1, Math.round(wu[2])),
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

  // 1. Clamp integration_permille and non-negative fees / positive tank reference
  const rawTankMinor = Number(def.tank_minor ?? 10_000_000);
  if (!Number.isFinite(rawTankMinor) || rawTankMinor <= 0) {
    def.tank_minor = 10_000_000;
    fixedCount++;
  }
  const rawFitting = Number(def.fitting_minor ?? 10_000);
  if (!Number.isFinite(rawFitting) || rawFitting < 0) {
    def.fitting_minor = 0;
    fixedCount++;
  }
  const rawUngovern = Number(def.ungovern_minor ?? 10_000);
  if (!Number.isFinite(rawUngovern) || rawUngovern < 0) {
    def.ungovern_minor = 0;
    fixedCount++;
  }
  const rawPerm = Number(def.integration_permille ?? 100);
  const clampedPerm = Number.isFinite(rawPerm)
    ? Math.max(0, Math.min(1000, Math.round(rawPerm)))
    : 100;
  if (!Number.isFinite(rawPerm) || clampedPerm !== rawPerm) {
    def.integration_permille = clampedPerm;
    fixedCount++;
  }

  // 2. Merge duplicate commodities inside each class die_chain
  const rawChain = Array.isArray(def.die_chain) ? def.die_chain : [];
  const nextChain: Array<Array<{ good: string; units: number }>> = [[], [], []];
  const matCostsCr = [0, 0, 0];
  let chainChanged = !Array.isArray(def.die_chain) || rawChain.length !== 3;
  for (let i = 0; i < 3; i++) {
    const rawLines = Array.isArray(rawChain[i]) ? (rawChain[i] as unknown[]) : [];
    const byGood = new Map<string, number>();
    for (const item of rawLines) {
      if (!isRecord(item)) {
        chainChanged = true;
        continue;
      }
      const g = String(item.good ?? "").trim();
      const rawU = Number(item.units ?? 1);
      const u = Number.isFinite(rawU) ? Math.max(1, Math.round(rawU)) : 1;
      if (!g) {
        chainChanged = true;
        continue;
      }
      if (byGood.has(g) || !Number.isFinite(rawU) || rawU !== u) chainChanged = true;
      byGood.set(g, (byGood.get(g) ?? 0) + u);
    }
    const merged = [...byGood.entries()].map(([good, units]) => ({ good, units }));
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

  // 3. Enforce positive, non-increasing monthly_dies (Class I >= II >= III >= 1)
  const rawDies = readThreeNumbers(def.monthly_dies, [64, 16, 4]);
  const nextDies: [number, number, number] = [
    Math.max(1, Math.round(rawDies[0])),
    Math.max(1, Math.round(rawDies[1])),
    Math.max(1, Math.round(rawDies[2])),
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
    Math.max(100, Math.round(rawCores[0])),
    Math.max(100, Math.round(rawCores[1])),
    Math.max(100, Math.round(rawCores[2])),
  ];
  for (let i = 0; i < 3; i++) {
    const minForMargin = Math.ceil(matCostsCr[i]! * 1.2 * divisor);
    if (nextCores[i]! < minForMargin) nextCores[i] = minForMargin;
  }
  if (nextCores[1] <= nextCores[0]) nextCores[1] = nextCores[0] + Math.max(10_000, Math.round(nextCores[0] * 0.5));
  if (nextCores[2] <= nextCores[1]) nextCores[2] = nextCores[1] + Math.max(10_000, Math.round(nextCores[1] * 0.5));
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

  const seenPairKeys = new Set<string>();
  for (const [pairId, raw] of Object.entries(rawPairs)) {
    if (!isRecord(raw)) continue;
    const cap = Math.max(0, Number(raw.capacity_units_per_ic_second ?? 0));
    const policy = String(raw.class_policy ?? "exchange");
    const halves = Array.isArray(raw.halves) ? raw.halves : [];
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
