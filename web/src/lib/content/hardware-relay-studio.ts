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
    let materialCostCr = 0;
    for (const item of rawLines) {
      if (!isRecord(item)) continue;
      const good = String(item.good ?? "");
      const units = Math.max(0, Number(item.units ?? 0));
      const known = prices.has(good);
      const unitPriceCr = prices.get(good) ?? 0;
      const lineTotalCr = unitPriceCr * units;
      materialCostCr += lineTotalCr;
      dieChain.push({ good, units, unitPriceCr, lineTotalCr, known });
      if (goods.length > 0 && !known && good) {
        warnings.push(`${CLASS_LABELS[i]} die chain references unknown commodity "${good}".`);
      }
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

  for (const [pairId, raw] of Object.entries(rawPairs)) {
    if (!isRecord(raw)) continue;
    const cap = Math.max(0, Number(raw.capacity_units_per_ic_second ?? 0));
    const policy = String(raw.class_policy ?? "exchange");
    const halves = Array.isArray(raw.halves) ? raw.halves : [];
    const nodeA = isRecord(halves[0]) ? String(halves[0].node ?? "") : "";
    const nodeB = isRecord(halves[1]) ? String(halves[1].node ?? "") : "";
    const broken = !nodeA || !nodeB || !rawNodes[nodeA] || !rawNodes[nodeB];
    if (broken) {
      warnings.push(`Relay pair "${pairId}" references missing endpoint ("${nodeA}" <-> "${nodeB}").`);
    } else {
      degreeMap.set(nodeA, (degreeMap.get(nodeA) ?? 0) + 1);
      degreeMap.set(nodeB, (degreeMap.get(nodeB) ?? 0) + 1);
      bwMap.set(nodeA, (bwMap.get(nodeA) ?? 0) + cap);
      bwMap.set(nodeB, (bwMap.get(nodeB) ?? 0) + cap);
      adjacency.get(nodeA)?.add(nodeB);
      adjacency.get(nodeB)?.add(nodeA);
    }
    if (cap <= 0) {
      warnings.push(`Relay pair "${pairId}" has zero bandwidth capacity.`);
    }
    totalBandwidth += cap;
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

  // Detect single point of failure (if hub node is sole bridge for >= 2 spoke nodes)
  let singlePointOfFailureNode: string | null = null;
  if (hubId && nodeIds.length >= 3) {
    const remaining = nodeIds.filter((id) => id !== hubId);
    const visited = new Set<string>();
    const queue: string[] = remaining.length > 0 ? [remaining[0]!] : [];
    while (queue.length > 0) {
      const cur = queue.shift()!;
      if (visited.has(cur)) continue;
      visited.add(cur);
      for (const next of adjacency.get(cur) ?? []) {
        if (next !== hubId && !visited.has(next)) queue.push(next);
      }
    }
    if (visited.size < remaining.length) {
      singlePointOfFailureNode = hubId;
      warnings.push(
        `Hub "${hubId}" is a single point of failure (losing it partitions ${remaining.length} endpoints).`,
      );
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
    warnings,
  };
}
