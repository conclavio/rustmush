// DOM-free Commodity Supply-Chain Flow DAG analyzer and SVG layout generator
// for `industry/recipes-v2.json` and `industry/hulls-v2.json` (Content Studio PR 14).
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";
import { computeRecipeEconomics } from "./catalog-editor";

export type CommodityTier = "raw" | "intermediate" | "finished";

export interface SupplyCommodityNode {
  id: string;
  label: string;
  tier: CommodityTier;
  referenceCr: number | null;
  producedBy: string[];
  consumedBy: string[];
  x: number;
  y: number;
}

export interface SupplyRecipeNode {
  id: string;
  label: string;
  workUnits: number;
  inputCostCr: number;
  outputValueCr: number;
  grossMarginCr: number;
  marginPct: number;
  underwater: boolean;
  inputs: Array<{ commodity: string; units: number }>;
  outputs: Array<{ commodity: string; units: number }>;
  x: number;
  y: number;
}

export interface SupplyFlowEdge {
  fromId: string;
  toId: string;
  kind: "input" | "output";
  commodity: string;
  units: number;
  path: string;
}

export interface SupplyChainGraph {
  commodities: SupplyCommodityNode[];
  recipes: SupplyRecipeNode[];
  edges: SupplyFlowEdge[];
  width: number;
  height: number;
  underwaterRecipeIds: string[];
  unpricedCommodities: string[];
  bestMarginRecipeId: string | null;
  averageMarginPct: number;
}

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isKitCommodity(id: string, goodById: Map<string, GoodCatalogEntry>): boolean {
  if (id.startsWith("tacsim.hull_kit.")) return true;
  const meta = goodById.get(id);
  return meta?.class === "kit";
}

/** Build a 3-column layered Commodity Supply-Chain DAG for an industry recipe pack. */
export function buildSupplyChainGraph(
  doc: JsonValue | null,
  goodsCatalog: GoodCatalogEntry[] = [],
): SupplyChainGraph {
  const empty: SupplyChainGraph = {
    commodities: [],
    recipes: [],
    edges: [],
    width: 720,
    height: 220,
    underwaterRecipeIds: [],
    unpricedCommodities: [],
    bestMarginRecipeId: null,
    averageMarginPct: 0,
  };
  if (!isRecord(doc) || !isRecord(doc.entries)) return empty;

  const goodById = new Map<string, GoodCatalogEntry>();
  for (const g of goodsCatalog) goodById.set(g.id, g);

  const commodityMap = new Map<string, SupplyCommodityNode>();
  const ensureCommodity = (cid: string): SupplyCommodityNode => {
    let node = commodityMap.get(cid);
    if (!node) {
      const meta = goodById.get(cid);
      node = {
        id: cid,
        label: meta?.label ?? cid,
        tier: "raw",
        referenceCr: meta ? meta.reference_major : null,
        producedBy: [],
        consumedBy: [],
        x: 0,
        y: 0,
      };
      commodityMap.set(cid, node);
    }
    return node;
  };

  const recipes: SupplyRecipeNode[] = [];
  const underwaterRecipeIds: string[] = [];
  const unpricedSet = new Set<string>();

  for (const [id, rawEntry] of Object.entries(doc.entries)) {
    if (!isRecord(rawEntry) || rawEntry.kind !== "recipe" || !isRecord(rawEntry.def)) continue;
    const def = rawEntry.def;
    const econ = computeRecipeEconomics(def as JsonValue, goodsCatalog);
    for (const u of econ.unknownCommodities) {
      if (!isKitCommodity(u, goodById)) unpricedSet.add(u);
    }
    const outputsKit = econ.outputs.some((o) => isKitCommodity(o.commodity, goodById));
    const pricedBoth = !outputsKit && econ.inputCostCr > 0 && econ.outputValueCr > 0;
    const underwater = pricedBoth && econ.grossMarginCr < 0;
    if (underwater) underwaterRecipeIds.push(id);

    const inputs = econ.inputs.map((l) => ({ commodity: l.commodity, units: l.units }));
    const outputs = econ.outputs.map((l) => ({ commodity: l.commodity, units: l.units }));

    for (const inp of inputs) {
      const cn = ensureCommodity(inp.commodity);
      if (!cn.consumedBy.includes(id)) cn.consumedBy.push(id);
    }
    for (const out of outputs) {
      const cn = ensureCommodity(out.commodity);
      if (!cn.producedBy.includes(id)) cn.producedBy.push(id);
    }

    recipes.push({
      id,
      label: typeof def.label === "string" && def.label.trim() ? def.label : id,
      workUnits: econ.workUnits,
      inputCostCr: econ.inputCostCr,
      outputValueCr: econ.outputValueCr,
      grossMarginCr: econ.grossMarginCr,
      marginPct: econ.marginPct,
      underwater,
      inputs,
      outputs,
      x: 0,
      y: 0,
    });
  }

  // Classify commodity tiers: raw (consumed only), intermediate (both), finished (produced only or hull kit)
  const rawNodes: SupplyCommodityNode[] = [];
  const finishedNodes: SupplyCommodityNode[] = [];
  for (const node of commodityMap.values()) {
    const isHull = node.id.startsWith("tacsim.hull_kit.");
    if (node.producedBy.length > 0 && node.consumedBy.length > 0 && !isHull) {
      node.tier = "intermediate";
      rawNodes.push(node);
    } else if (node.producedBy.length > 0 || isHull) {
      node.tier = "finished";
      finishedNodes.push(node);
    } else {
      node.tier = "raw";
      rawNodes.push(node);
    }
  }

  rawNodes.sort((a, b) => compareOrdinal(a.id, b.id));
  recipes.sort((a, b) => compareOrdinal(a.id, b.id));
  finishedNodes.sort((a, b) => compareOrdinal(a.id, b.id));

  const rowGap = 42;
  const topPad = 36;
  const maxRows = Math.max(rawNodes.length, recipes.length, finishedNodes.length, 1);
  const height = Math.max(200, topPad * 2 + (maxRows - 1) * rowGap + 24);
  const width = 760;

  const colLeftX = 95;
  const colMidX = 380;
  const colRightX = 665;

  const placeColumn = <T extends { x: number; y: number }>(items: T[], colX: number): void => {
    const span = items.length > 1 ? (items.length - 1) * rowGap : 0;
    const startY = Math.max(topPad, (height - span) / 2);
    items.forEach((item, idx) => {
      item.x = colX;
      item.y = Math.round(startY + idx * rowGap);
    });
  };

  placeColumn(rawNodes, colLeftX);
  placeColumn(recipes, colMidX);
  placeColumn(finishedNodes, colRightX);

  const edges: SupplyFlowEdge[] = [];
  for (const rec of recipes) {
    for (const inp of rec.inputs) {
      const src = commodityMap.get(inp.commodity);
      if (!src) continue;
      const x1 = src.x + 74;
      const y1 = src.y;
      const x2 = rec.x - 86;
      const y2 = rec.y;
      const cx = Math.round((x1 + x2) / 2);
      edges.push({
        fromId: src.id,
        toId: rec.id,
        kind: "input",
        commodity: inp.commodity,
        units: inp.units,
        path: `M ${x1} ${y1} C ${cx} ${y1}, ${cx} ${y2}, ${x2} ${y2}`,
      });
    }
    for (const out of rec.outputs) {
      const dst = commodityMap.get(out.commodity);
      if (!dst) continue;
      // Intermediate commodities sit in the left column (dst.x < rec.x); connect facing edges cleanly
      const goesLeft = dst.x < rec.x;
      const x1 = goesLeft ? rec.x - 86 : rec.x + 86;
      const y1 = goesLeft ? rec.y + 6 : rec.y;
      const x2 = goesLeft ? dst.x + 74 : dst.x - 74;
      const y2 = goesLeft ? dst.y + 6 : dst.y;
      const cx = Math.round((x1 + x2) / 2);
      edges.push({
        fromId: rec.id,
        toId: dst.id,
        kind: "output",
        commodity: out.commodity,
        units: out.units,
        path: `M ${x1} ${y1} C ${cx} ${y1}, ${cx} ${y2}, ${x2} ${y2}`,
      });
    }
  }

  let bestMarginRecipeId: string | null = null;
  let bestMargin = -Infinity;
  let marginSum = 0;
  let pricedCount = 0;
  for (const rec of recipes) {
    const outputsKit = rec.outputs.some((o) => isKitCommodity(o.commodity, goodById));
    if (!outputsKit && rec.inputCostCr > 0 && rec.outputValueCr > 0) {
      marginSum += rec.marginPct;
      pricedCount++;
      if (rec.marginPct > bestMargin) {
        bestMargin = rec.marginPct;
        bestMarginRecipeId = rec.id;
      }
    }
  }

  underwaterRecipeIds.sort(compareOrdinal);

  return {
    commodities: [...rawNodes, ...finishedNodes],
    recipes,
    edges,
    width,
    height,
    underwaterRecipeIds,
    unpricedCommodities: [...unpricedSet].sort(compareOrdinal),
    bestMarginRecipeId,
    averageMarginPct: pricedCount > 0 ? Math.round((marginSum / pricedCount) * 10) / 10 : 0,
  };
}

export interface BomFeedstockLine {
  commodity: string;
  units: number;
  unitPriceCr: number;
  totalCostCr: number;
}

export interface BomRecipeStep {
  recipeId: string;
  batches: number;
  workUnits: number;
}

export interface SupplyChainBomReport {
  targetCommodity: string;
  targetUnits: number;
  chainDepth: number;
  hasCycle: boolean;
  rawFeedstock: BomFeedstockLine[];
  recipeSteps: BomRecipeStep[];
  totalRawCostCr: number;
  targetValueCr: number;
  endToEndMarginCr: number;
  endToEndMarginPct: number;
  totalChainWorkUnits: number;
  endToEndCrPerHour: number;
}

function round1AwayBom(v: number): number {
  return v >= 0 ? Math.floor(v * 10 + 0.5) / 10 : -Math.floor(-v * 10 + 0.5) / 10;
}

function round2AwayBom(v: number): number {
  return v >= 0 ? Math.floor(v * 100 + 0.5) / 100 : -Math.floor(-v * 100 + 0.5) / 100;
}

/**
 * Recursively expand a finished or intermediate commodity through the supply-chain
 * recipe graph down to leaf raw feedstocks, computing cumulative labor work_units
 * and end-to-end value-added profit.
 */
export function expandSupplyChainBom(
  graph: SupplyChainGraph,
  targetCommodity: string,
  targetUnits = 1,
): SupplyChainBomReport {
  const safeUnits = Math.max(0.01, targetUnits);
  const priceByComm = new Map<string, number>();
  for (const c of graph.commodities) {
    if (c.referenceCr !== null && Number.isFinite(c.referenceCr)) {
      priceByComm.set(c.id, c.referenceCr);
    }
  }

  // Pick best producer recipe per commodity (highest marginPct, tie-break recipe id ASC)
  const bestProducer = new Map<string, { recipe: SupplyRecipeNode; outUnits: number }>();
  const sortedRecipes = [...graph.recipes].sort(
    (a, b) => b.marginPct - a.marginPct || compareOrdinal(a.id, b.id),
  );
  for (const rec of sortedRecipes) {
    for (const out of rec.outputs) {
      if (out.units <= 0) continue;
      if (!bestProducer.has(out.commodity)) {
        bestProducer.set(out.commodity, { recipe: rec, outUnits: out.units });
      }
    }
  }

  const rawUnits = new Map<string, number>();
  const stepAccum = new Map<string, { batches: number; workUnits: number }>();
  let maxDepth = 0;
  let hasCycle = false;

  const expand = (comm: string, qty: number, depth: number, stack: Set<string>): void => {
    const prod = bestProducer.get(comm);
    if (!prod || stack.has(comm)) {
      if (prod && stack.has(comm)) hasCycle = true;
      rawUnits.set(comm, (rawUnits.get(comm) ?? 0) + qty);
      return;
    }
    const nextDepth = depth + 1;
    if (nextDepth > maxDepth) maxDepth = nextDepth;
    const batches = qty / prod.outUnits;
    const work = batches * Math.max(0, prod.recipe.workUnits);
    const prev = stepAccum.get(prod.recipe.id) ?? { batches: 0, workUnits: 0 };
    stepAccum.set(prod.recipe.id, {
      batches: prev.batches + batches,
      workUnits: prev.workUnits + work,
    });

    const nextStack = new Set(stack);
    nextStack.add(comm);
    for (const inp of prod.recipe.inputs) {
      if (inp.units <= 0) continue;
      expand(inp.commodity, batches * inp.units, nextDepth, nextStack);
    }
  };

  expand(targetCommodity, safeUnits, 0, new Set<string>());

  const rawFeedstock: BomFeedstockLine[] = [];
  let totalRawCost = 0;
  for (const [comm, qty] of [...rawUnits.entries()].sort(([a], [b]) => compareOrdinal(a, b))) {
    const unitPrice = priceByComm.get(comm) ?? 0;
    const lineCost = qty * unitPrice;
    totalRawCost += lineCost;
    rawFeedstock.push({
      commodity: comm,
      units: round2AwayBom(qty),
      unitPriceCr: unitPrice,
      totalCostCr: round1AwayBom(lineCost),
    });
  }

  const recipeSteps: BomRecipeStep[] = [];
  let totalWork = 0;
  for (const [rid, acc] of [...stepAccum.entries()].sort(([a], [b]) => compareOrdinal(a, b))) {
    totalWork += acc.workUnits;
    recipeSteps.push({
      recipeId: rid,
      batches: round2AwayBom(acc.batches),
      workUnits: round1AwayBom(acc.workUnits),
    });
  }

  const targetPrice = priceByComm.get(targetCommodity) ?? 0;
  const targetValue = safeUnits * targetPrice;
  const marginCr = targetValue - totalRawCost;
  const marginPct = totalRawCost > 0 ? (marginCr / totalRawCost) * 100 : 0;
  const crPerHr = totalWork > 0 ? marginCr / totalWork : 0;

  return {
    targetCommodity,
    targetUnits: safeUnits,
    chainDepth: maxDepth,
    hasCycle,
    rawFeedstock,
    recipeSteps,
    totalRawCostCr: round1AwayBom(totalRawCost),
    targetValueCr: round1AwayBom(targetValue),
    endToEndMarginCr: round1AwayBom(marginCr),
    endToEndMarginPct: round1AwayBom(marginPct),
    totalChainWorkUnits: round1AwayBom(totalWork),
    endToEndCrPerHour: round1AwayBom(crPerHr),
  };
}

export interface UnderwaterRebalanceResult {
  doc: JsonValue;
  fixedRecipeCount: number;
  fixedRecipeIds: string[];
}

/**
 * 1-click repair for underwater (negative-margin) priced non-kit recipes: raises
 * primary output units to the minimum integer achieving `targetMarginPct` (default +25%).
 */
export function rebalanceUnderwaterRecipes(
  doc: JsonValue,
  goodsCatalog: ReadonlyArray<GoodCatalogEntry>,
  targetMarginPct = 25,
): UnderwaterRebalanceResult {
  if (!isRecord(doc) || !isRecord(doc.entries)) {
    return { doc, fixedRecipeCount: 0, fixedRecipeIds: [] };
  }
  const goodById = new Map<string, GoodCatalogEntry>();
  for (const g of goodsCatalog) goodById.set(g.id, g);
  const safeMargin = Math.max(1, targetMarginPct);
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, unknown>;
  const fixedRecipeIds: string[] = [];

  for (const id of Object.keys(entries).sort(compareOrdinal)) {
    const raw = entries[id];
    if (!isRecord(raw) || raw.kind !== "recipe" || !isRecord(raw.def)) continue;
    const def = raw.def;
    const econ = computeRecipeEconomics(def as JsonValue, [...goodsCatalog]);
    const outputsKit = econ.outputs.some((o) => isKitCommodity(o.commodity, goodById));
    if (outputsKit || econ.inputCostCr <= 0 || econ.outputValueCr <= 0 || econ.grossMarginCr >= 0) {
      continue;
    }
    const rawOutputs = Array.isArray(def.outputs) ? def.outputs : [];
    if (rawOutputs.length === 0) continue;

    // Find first output line with a positive catalog reference price
    let primaryIdx = -1;
    let primaryPrice = 0;
    let otherOutValue = 0;
    for (let i = 0; i < rawOutputs.length; i++) {
      const line = rawOutputs[i];
      if (!isRecord(line)) continue;
      const comm = String(line.commodity ?? "");
      const price = goodById.get(comm)?.reference_major ?? 0;
      const units = typeof line.units === "number" && Number.isFinite(line.units) ? line.units : 0;
      if (primaryIdx < 0 && price > 0) {
        primaryIdx = i;
        primaryPrice = price;
      } else if (price > 0) {
        otherOutValue += units * price;
      }
    }
    if (primaryIdx < 0 || primaryPrice <= 0) continue;

    const targetOutCr = econ.inputCostCr * (1 + safeMargin / 100);
    const neededPrimaryCr = Math.max(0, targetOutCr - otherOutValue);
    const nextUnits = Math.max(1, Math.ceil(neededPrimaryCr / primaryPrice));
    const primaryLine = rawOutputs[primaryIdx] as Record<string, unknown>;
    if (primaryLine.units !== nextUnits) {
      primaryLine.units = nextUnits;
      fixedRecipeIds.push(id);
    }
  }

  return {
    doc: fixedRecipeIds.length > 0 ? (clone as JsonValue) : doc,
    fixedRecipeCount: fixedRecipeIds.length,
    fixedRecipeIds,
  };
}

export type SupplyChainResilienceFindingCode =
  | "CIRCULAR_CRAFT_CYCLE"
  | "UNDERWATER_RECIPE"
  | "ZERO_WORK_RECIPE"
  | "SINGLE_SOURCE_CHOKEPOINT"
  | "RUNAWAY_CRAFT_MARGIN"
  | "UNPRICED_COMMODITY";

export interface SupplyChainResilienceFinding {
  code: SupplyChainResilienceFindingCode;
  severity: "error" | "warn";
  targetId: string;
  message: string;
}

export interface SupplyChainResilienceOptions {
  maxHealthyMarginPct?: number;
  chokepointFanoutThreshold?: number;
}

export interface SupplyChainResilienceReport {
  recipeCount: number;
  rawCount: number;
  intermediateCount: number;
  finishedCount: number;
  totalEdgeCount: number;
  maxChainDepth: number;
  deepestCommodityId: string;
  cycleCommodityIds: string[];
  chokepointCommodityIds: string[];
  underwaterRecipeIds: string[];
  zeroWorkRecipeIds: string[];
  runawayRecipeIds: string[];
  unpricedCommodities: string[];
  errorCount: number;
  warnCount: number;
  resilienceScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  resilient: boolean;
  findings: SupplyChainResilienceFinding[];
  summary: string;
}

function gradeFromSupplyScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Audit a commodity Supply-Chain Flow DAG for circular craft cycles, single-source
 * intermediate chokepoints, maximum BOM chain depth, underwater/zero-work recipes,
 * runaway craft margins, and unpriced commodities.
 */
export function auditSupplyChainResilience(
  graph: SupplyChainGraph,
  options?: SupplyChainResilienceOptions,
): SupplyChainResilienceReport {
  const maxHealthyMarginPct =
    options?.maxHealthyMarginPct !== undefined && Number.isFinite(options.maxHealthyMarginPct)
      ? Math.max(50, Math.min(1000, Math.round(options.maxHealthyMarginPct)))
      : 300;
  const chokepointFanout =
    options?.chokepointFanoutThreshold !== undefined &&
    Number.isFinite(options.chokepointFanoutThreshold)
      ? Math.max(2, Math.min(10, Math.round(options.chokepointFanoutThreshold)))
      : 2;

  let rawCount = 0;
  let intermediateCount = 0;
  let finishedCount = 0;
  for (const c of graph.commodities) {
    if (c.tier === "raw") rawCount += 1;
    else if (c.tier === "intermediate") intermediateCount += 1;
    else finishedCount += 1;
  }

  // Directed commodity dependency graph: output commodity -> input commodities
  const deps = new Map<string, Set<string>>();
  for (const rec of graph.recipes) {
    for (const out of rec.outputs) {
      if (out.units <= 0 || !out.commodity) continue;
      let set = deps.get(out.commodity);
      if (!set) {
        set = new Set<string>();
        deps.set(out.commodity, set);
      }
      for (const inp of rec.inputs) {
        if (inp.units > 0 && inp.commodity) set.add(inp.commodity);
      }
    }
  }

  // A commodity participates in a directed craft cycle iff it can reach itself via >= 1 edge
  const cycleCommodityIds: string[] = [];
  for (const start of [...deps.keys()].sort(compareOrdinal)) {
    const visited = new Set<string>();
    const queue = [...(deps.get(start) ?? [])];
    let reachesSelf = false;
    while (queue.length > 0) {
      const cur = queue.shift()!;
      if (cur === start) {
        reachesSelf = true;
        break;
      }
      if (visited.has(cur)) continue;
      visited.add(cur);
      const nexts = deps.get(cur);
      if (nexts) {
        for (const nx of nexts) {
          if (!visited.has(nx)) queue.push(nx);
        }
      }
    }
    if (reachesSelf) cycleCommodityIds.push(start);
  }

  const chokepointCommodityIds = graph.commodities
    .filter((c) => c.producedBy.length === 1 && c.consumedBy.length >= chokepointFanout)
    .map((c) => c.id)
    .sort(compareOrdinal);

  let maxChainDepth = 0;
  let deepestCommodityId = "";
  const sortedProducers = [...graph.commodities]
    .filter((c) => c.producedBy.length > 0)
    .sort((a, b) => compareOrdinal(a.id, b.id));
  for (const c of sortedProducers) {
    const bom = expandSupplyChainBom(graph, c.id, 1);
    if (bom.chainDepth > maxChainDepth) {
      maxChainDepth = bom.chainDepth;
      deepestCommodityId = c.id;
    }
  }

  const underwaterRecipeIds = [...graph.underwaterRecipeIds].sort(compareOrdinal);
  const unpricedCommodities = [...graph.unpricedCommodities].sort(compareOrdinal);
  const sortedRecipes = [...graph.recipes].sort((a, b) => compareOrdinal(a.id, b.id));

  const zeroWorkRecipeIds: string[] = [];
  const runawayRecipeIds: string[] = [];
  for (const rec of sortedRecipes) {
    if (rec.workUnits <= 0) {
      zeroWorkRecipeIds.push(rec.id);
    }
    const outputsKit = rec.outputs.some((o) => o.commodity.startsWith("tacsim.hull_kit."));
    if (
      !outputsKit &&
      rec.inputCostCr > 0 &&
      rec.outputValueCr > 0 &&
      rec.marginPct > maxHealthyMarginPct
    ) {
      runawayRecipeIds.push(rec.id);
    }
  }

  const findings: SupplyChainResilienceFinding[] = [];
  for (const cid of cycleCommodityIds) {
    findings.push({
      code: "CIRCULAR_CRAFT_CYCLE",
      severity: "error",
      targetId: cid,
      message: `Commodity '${cid}' participates in a circular crafting dependency cycle.`,
    });
  }
  for (const rid of underwaterRecipeIds) {
    findings.push({
      code: "UNDERWATER_RECIPE",
      severity: "error",
      targetId: rid,
      message: `Recipe '${rid}' produces negative gross margin (input cost exceeds output value).`,
    });
  }
  for (const rid of zeroWorkRecipeIds) {
    findings.push({
      code: "ZERO_WORK_RECIPE",
      severity: "error",
      targetId: rid,
      message: `Recipe '${rid}' has non-positive work units (instant zero-labor exploit risk).`,
    });
  }
  for (const cid of chokepointCommodityIds) {
    const node = graph.commodities.find((c) => c.id === cid);
    const fanout = node?.consumedBy.length ?? chokepointFanout;
    const prod = node?.producedBy[0] ?? "";
    findings.push({
      code: "SINGLE_SOURCE_CHOKEPOINT",
      severity: "warn",
      targetId: cid,
      message: `Intermediate '${cid}' feeds ${fanout} downstream recipes via a single producer ('${prod}').`,
    });
  }
  for (const rid of runawayRecipeIds) {
    const rec = sortedRecipes.find((r) => r.id === rid);
    findings.push({
      code: "RUNAWAY_CRAFT_MARGIN",
      severity: "warn",
      targetId: rid,
      message: `Recipe '${rid}' exceeds ${maxHealthyMarginPct}% margin cap (${rec?.marginPct ?? 0}%).`,
    });
  }
  for (const cid of unpricedCommodities) {
    findings.push({
      code: "UNPRICED_COMMODITY",
      severity: "warn",
      targetId: cid,
      message: `Commodity '${cid}' has no catalog reference price for BOM economics.`,
    });
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;
  const resilienceScore = Math.max(0, Math.min(100, 100 - errorCount * 18 - warnCount * 7));
  const grade = gradeFromSupplyScore(resilienceScore);
  const resilient = errorCount === 0 && cycleCommodityIds.length === 0;
  const recipeCount = graph.recipes.length;
  const totalEdgeCount = graph.edges.length;
  const summary = `Supply Chain ${grade} (${resilienceScore}%) · ${recipeCount} recipes · depth ${maxChainDepth} · ${chokepointCommodityIds.length} chokepoints · ${cycleCommodityIds.length} cycles · ${errorCount}e/${warnCount}w`;

  return {
    recipeCount,
    rawCount,
    intermediateCount,
    finishedCount,
    totalEdgeCount,
    maxChainDepth,
    deepestCommodityId,
    cycleCommodityIds,
    chokepointCommodityIds,
    underwaterRecipeIds,
    zeroWorkRecipeIds,
    runawayRecipeIds,
    unpricedCommodities,
    errorCount,
    warnCount,
    resilienceScore,
    grade,
    resilient,
    findings,
    summary,
  };
}

/** Format a deterministic LF Markdown summary of a Supply-Chain Resilience report. */
export function formatSupplyChainResilienceMarkdown(
  report: SupplyChainResilienceReport,
): string {
  const lines: string[] = [
    "## Supply-Chain Resilience Audit",
    "",
    `- **Score**: Grade ${report.grade} (${report.resilienceScore}%) — ${report.resilient ? "Resilient" : "Action Required"}`,
    `- **Topology**: ${report.recipeCount} recipes, ${report.rawCount} raw / ${report.intermediateCount} intermediate / ${report.finishedCount} finished commodities, max BOM depth ${report.maxChainDepth}${report.deepestCommodityId ? ` (${report.deepestCommodityId})` : ""}`,
    `- **Diagnostics**: ${report.errorCount} error(s), ${report.warnCount} warning(s) (${report.cycleCommodityIds.length} cycles, ${report.chokepointCommodityIds.length} chokepoints)`,
  ];
  if (report.findings.length > 0) {
    lines.push("", "### Findings");
    for (const f of report.findings) {
      lines.push(`- **[${f.severity}] ${f.code}** (\`${f.targetId}\`): ${f.message}`);
    }
  }
  return `${lines.join("\n")}\n`;
}

// =========================================================================
// Cross-Catalog Goods & Multi-Pack Industry Economy Supply Network Matrix
// (PR 271 / Engine #153)
// =========================================================================

export type EconomyNetworkFindingCode =
  | "EMPTY_ECONOMY_NETWORK"
  | "DUPLICATE_GOOD_ID"
  | "DUPLICATE_RECIPE_ID"
  | "CIRCULAR_SUPPLY_CYCLE"
  | "ZERO_WORK_RECIPE"
  | "UNPRICED_RECIPE_COMMODITY"
  | "UNDERWATER_RECIPE"
  | "SINGLE_SOURCE_CHOKEPOINT"
  | "MISSING_GOODS_OR_RECIPES_HALF";

export type EconomyPackKind = "goods" | "recipes" | "hulls";

export type EconomyNetworkGrade = "A" | "B" | "C" | "D" | "F";

export interface EconomyNetworkPackInput {
  packId: string;
  doc: JsonValue;
}

export interface EconomyNetworkFinding {
  severity: "error" | "warning";
  code: EconomyNetworkFindingCode;
  targetId: string;
  message: string;
}

export interface EconomyPackSummaryRow {
  packId: string;
  packKind: EconomyPackKind;
  entryCount: number;
  underwaterCount: number;
  unpricedRefCount: number;
  averageMarginPct: number;
  totalWorkUnits: number;
}

export interface CatalogEconomyNetworkReport {
  totalPacks: number;
  goodsPackCount: number;
  recipePackCount: number;
  hullPackCount: number;
  totalGoods: number;
  activeGoodCount: number;
  unusedGoodCount: number;
  totalRecipes: number;
  standardRecipeCount: number;
  hullKitRecipeCount: number;
  rawCount: number;
  intermediateCount: number;
  finishedCount: number;
  maxChainDepth: number;
  deepestCommodityId: string;
  chokepointCount: number;
  underwaterCount: number;
  cycleCount: number;
  unpricedCount: number;
  facilityTags: string[];
  unusedGoodIds: string[];
  errorCount: number;
  warningCount: number;
  networkScore: number;
  grade: EconomyNetworkGrade;
  packs: EconomyPackSummaryRow[];
  findings: EconomyNetworkFinding[];
  summary: string;
  markdownReport: string;
}

function round1AwayEcon(val: number): number {
  const scaled = val * 10;
  const r = scaled >= 0 ? Math.floor(scaled + 0.5) : -Math.floor(-scaled + 0.5);
  return r / 10;
}

function economyGradeForScore(score: number): EconomyNetworkGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/** Returns true if `doc` is a market goods table containing at least one good row with an ID. */
export function isGoodsTableDoc(doc: JsonValue | null | undefined): boolean {
  if (!isRecord(doc) || !Array.isArray(doc.goods)) return false;
  for (const item of doc.goods) {
    if (isRecord(item) && typeof item.id === "string" && item.id.trim().length > 0) {
      return true;
    }
  }
  return false;
}

/** Returns true if `doc` contains at least one `kind: "recipe"` rules entry. */
export function isRecipePackDoc(doc: JsonValue | null | undefined): boolean {
  if (!isRecord(doc) || !isRecord(doc.entries)) return false;
  for (const val of Object.values(doc.entries)) {
    if (isRecord(val) && val.kind === "recipe" && isRecord(val.def)) {
      return true;
    }
  }
  return false;
}

/**
 * Cross-audits staged `market/goods.json` tables and multi-pack industry/hull
 * recipe packs (`industry/recipes-v2.json`, `industry/hulls-v2.json`) as a
 * single unified supply-chain network: cross-pack pricing integrity, duplicate
 * IDs, cycles, chokepoints, underwater margins, and facility/commodity coverage.
 */
export function auditCatalogEconomyNetwork(
  inputs: readonly EconomyNetworkPackInput[],
  fallbackGoods: readonly GoodCatalogEntry[] = [],
): CatalogEconomyNetworkReport {
  interface ValidEconPack {
    packId: string;
    doc: JsonValue;
    hasGoods: boolean;
    hasRecipes: boolean;
  }

  const validPacks: ValidEconPack[] = [];
  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !input.doc) continue;
    const hasGoods = isGoodsTableDoc(input.doc);
    const hasRecipes = isRecipePackDoc(input.doc);
    if (!hasGoods && !hasRecipes) continue;
    const root = isRecord(input.doc) ? input.doc : {};
    const manifest = isRecord(root.manifest) ? root.manifest : {};
    const manifestId = typeof manifest.id === "string" ? manifest.id.trim() : "";
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || (hasGoods ? `goods_${i + 1}` : `industry_${i + 1}`);
    validPacks.push({ packId, doc: input.doc, hasGoods, hasRecipes });
  }

  const goodIdOwners = new Map<string, string[]>();
  const mergedGoodById = new Map<string, GoodCatalogEntry>();
  const packRows: EconomyPackSummaryRow[] = [];
  let goodsPackCount = 0;

  // Pass 1: collect goods tables
  for (const vp of validPacks) {
    if (!vp.hasGoods) continue;
    goodsPackCount += 1;
    const root = vp.doc as Record<string, unknown>;
    const goodsArr = Array.isArray(root.goods) ? root.goods : [];
    let countInPack = 0;
    let zeroPricedInPack = 0;
    for (const raw of goodsArr) {
      if (!isRecord(raw)) continue;
      const gid = typeof raw.id === "string" ? raw.id.trim() : "";
      if (!gid) continue;
      countInPack += 1;
      const owners = goodIdOwners.get(gid) ?? [];
      owners.push(vp.packId);
      goodIdOwners.set(gid, owners);

      const label = typeof raw.label === "string" && raw.label.trim() ? raw.label.trim() : gid;
      const family = typeof raw.family === "string" ? raw.family.trim() : "";
      const cls = typeof raw.class === "string" ? raw.class.trim() : "";
      const ledgerUnit = typeof raw.ledger_unit === "string" ? raw.ledger_unit.trim() : "";
      const quoteUnit = typeof raw.quote_unit === "string" ? raw.quote_unit.trim() : "";
      const stowage = typeof raw.stowage === "string" ? raw.stowage.trim() : "stow.bulk";
      const refMajor =
        typeof raw.reference_major === "number" && Number.isFinite(raw.reference_major)
          ? raw.reference_major
          : 0;
      if (cls !== "kit" && !gid.startsWith("tacsim.hull_kit.") && refMajor <= 0) {
        zeroPricedInPack += 1;
      }

      if (!mergedGoodById.has(gid)) {
        mergedGoodById.set(gid, {
          id: gid,
          label,
          family,
          class: cls,
          ledger_unit: ledgerUnit,
          quote_unit: quoteUnit,
          stowage,
          measures: {},
          reference_major: refMajor,
        });
      }
    }

    packRows.push({
      packId: vp.packId,
      packKind: "goods",
      entryCount: countInPack,
      underwaterCount: 0,
      unpricedRefCount: zeroPricedInPack,
      averageMarginPct: 0,
      totalWorkUnits: 0,
    });
  }

  for (const fg of fallbackGoods) {
    if (!fg || !fg.id) continue;
    const gid = fg.id.trim();
    if (!gid || mergedGoodById.has(gid)) continue;
    mergedGoodById.set(gid, fg);
  }

  const mergedGoods = Array.from(mergedGoodById.values()).sort((a, b) =>
    compareOrdinal(a.id, b.id),
  );

  // Pass 2: collect recipe/hull packs and merge into unified network
  const recipeIdOwners = new Map<string, string[]>();
  const mergedEntries: Record<string, JsonValue> = {};
  const facilityTagSet = new Set<string>();
  let recipePackCount = 0;
  let hullPackCount = 0;

  for (const vp of validPacks) {
    if (!vp.hasRecipes) continue;
    const entriesObj = (vp.doc as Record<string, unknown>).entries as Record<string, unknown>;
    const rIds = Object.keys(entriesObj)
      .filter((k) => {
        const rec = entriesObj[k];
        return isRecord(rec) && rec.kind === "recipe" && isRecord(rec.def);
      })
      .sort(compareOrdinal);

    for (const rid of rIds) {
      const entry = entriesObj[rid] as Record<string, unknown>;
      const def = entry.def as Record<string, unknown>;
      const owners = recipeIdOwners.get(rid) ?? [];
      owners.push(vp.packId);
      recipeIdOwners.set(rid, owners);

      if (Array.isArray(def.requires)) {
        for (const req of def.requires) {
          if (typeof req === "string" && req.trim()) {
            facilityTagSet.add(req.trim());
          }
        }
      }

      if (!Object.prototype.hasOwnProperty.call(mergedEntries, rid)) {
        mergedEntries[rid] = entry as unknown as JsonValue;
      }
    }

    const subGraph = buildSupplyChainGraph(vp.doc, mergedGoods);
    const allHullKits =
      subGraph.recipes.length > 0 &&
      subGraph.recipes.every(
        (r) => r.outputs.length > 0 && r.outputs.every((o) => o.commodity.startsWith("tacsim.hull_kit.")),
      );
    const kind: EconomyPackKind = allHullKits ? "hulls" : "recipes";
    if (kind === "hulls") hullPackCount += 1;
    else recipePackCount += 1;

    let totalWorkUnits = 0;
    for (const r of subGraph.recipes) totalWorkUnits += r.workUnits;

    packRows.push({
      packId: vp.packId,
      packKind: kind,
      entryCount: subGraph.recipes.length,
      underwaterCount: subGraph.underwaterRecipeIds.length,
      unpricedRefCount: subGraph.unpricedCommodities.length,
      averageMarginPct: round1AwayEcon(subGraph.averageMarginPct),
      totalWorkUnits,
    });
  }

  // Sort pack rows weakest-first deterministically
  packRows.sort(
    (a, b) =>
      b.underwaterCount - a.underwaterCount ||
      b.unpricedRefCount - a.unpricedRefCount ||
      a.averageMarginPct - b.averageMarginPct ||
      compareOrdinal(a.packId, b.packId),
  );

  const mergedDoc: JsonValue = { entries: mergedEntries };
  const mergedGraph = buildSupplyChainGraph(mergedDoc, mergedGoods);
  const resilience = auditSupplyChainResilience(mergedGraph);

  const referencedCommodities = new Set<string>();
  let hullKitRecipeCount = 0;
  for (const r of mergedGraph.recipes) {
    let isHullKit = false;
    for (const inp of r.inputs) referencedCommodities.add(inp.commodity);
    for (const out of r.outputs) {
      referencedCommodities.add(out.commodity);
      if (out.commodity.startsWith("tacsim.hull_kit.")) isHullKit = true;
    }
    if (isHullKit) hullKitRecipeCount += 1;
  }

  const totalGoods = mergedGoods.length;
  const unusedGoodIds: string[] = [];
  let activeGoodCount = 0;
  for (const g of mergedGoods) {
    if (referencedCommodities.has(g.id)) {
      activeGoodCount += 1;
    } else if (g.class !== "kit" && !g.id.startsWith("tacsim.hull_kit.")) {
      unusedGoodIds.push(g.id);
    }
  }
  const unusedGoodCount = unusedGoodIds.length;
  const totalRecipes = mergedGraph.recipes.length;
  const standardRecipeCount = totalRecipes - hullKitRecipeCount;
  const facilityTags = Array.from(facilityTagSet).sort(compareOrdinal);

  const findings: EconomyNetworkFinding[] = [];
  const totalPacks = validPacks.length;
  if (totalPacks === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_ECONOMY_NETWORK",
      targetId: "network",
      message: "No valid market goods tables or industry recipe packs were supplied to audit.",
    });
  } else {
    const sortedGoodIds = Array.from(goodIdOwners.keys()).sort(compareOrdinal);
    for (const gid of sortedGoodIds) {
      const owners = goodIdOwners.get(gid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(compareOrdinal);
        findings.push({
          severity: "error",
          code: "DUPLICATE_GOOD_ID",
          targetId: gid,
          message: `Duplicate commodity '${gid}' declared across goods tables: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedRecipeIds = Array.from(recipeIdOwners.keys()).sort(compareOrdinal);
    for (const rid of sortedRecipeIds) {
      const owners = recipeIdOwners.get(rid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(compareOrdinal);
        findings.push({
          severity: "error",
          code: "DUPLICATE_RECIPE_ID",
          targetId: rid,
          message: `Duplicate recipe '${rid}' declared across industry packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    for (const cid of resilience.cycleCommodityIds) {
      findings.push({
        severity: "error",
        code: "CIRCULAR_SUPPLY_CYCLE",
        targetId: cid,
        message: `Commodity '${cid}' participates in a circular cross-pack crafting cycle.`,
      });
    }

    for (const rid of resilience.zeroWorkRecipeIds) {
      findings.push({
        severity: "error",
        code: "ZERO_WORK_RECIPE",
        targetId: rid,
        message: `Recipe '${rid}' declares non-positive work units (zero-labor exploit risk).`,
      });
    }

    if (totalGoods > 0) {
      for (const cid of resilience.unpricedCommodities) {
        findings.push({
          severity: "error",
          code: "UNPRICED_RECIPE_COMMODITY",
          targetId: cid,
          message: `Recipe references commodity '${cid}' which has no reference price in the goods catalog.`,
        });
      }
    }

    for (const rid of resilience.underwaterRecipeIds) {
      findings.push({
        severity: "warning",
        code: "UNDERWATER_RECIPE",
        targetId: rid,
        message: `Recipe '${rid}' has negative gross margin (input cost exceeds output reference value).`,
      });
    }

    for (const cid of resilience.chokepointCommodityIds) {
      findings.push({
        severity: "warning",
        code: "SINGLE_SOURCE_CHOKEPOINT",
        targetId: cid,
        message: `Intermediate '${cid}' feeds multiple downstream recipes via a single producer.`,
      });
    }

    if (totalGoods > 0 && totalRecipes === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_GOODS_OR_RECIPES_HALF",
        targetId: "recipes",
        message: "Goods catalog supplied without any industry recipe packs; stage recipes-v2.json or hulls-v2.json to audit supply flows.",
      });
    } else if (totalRecipes > 0 && totalGoods === 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_GOODS_OR_RECIPES_HALF",
        targetId: "goods",
        message: "Industry recipe packs supplied without any market goods catalog; stage market/goods.json to evaluate pricing and margins.",
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const networkScore =
    totalPacks === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 5));
  const grade = economyGradeForScore(networkScore);

  const chokepointCount = resilience.chokepointCommodityIds.length;
  const underwaterCount = resilience.underwaterRecipeIds.length;
  const cycleCount = resilience.cycleCommodityIds.length;
  const unpricedCount = resilience.unpricedCommodities.length;

  const summary = `Economy Network Grade ${grade} (${networkScore}%) · ${totalGoods} goods × ${totalRecipes} recipes (${standardRecipeCount} mfg / ${hullKitRecipeCount} hull) · Depth ${resilience.maxChainDepth} · ${chokepointCount} chokepoint(s) · ${underwaterCount} underwater · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Cross-Catalog Goods & Industry Economy Network Matrix",
    "",
    `- **Score:** Grade ${grade} (${networkScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Packs:** ${totalPacks} pack(s) (${goodsPackCount} goods / ${recipePackCount} recipe / ${hullPackCount} hull layup)`,
    `- **Commodities:** ${totalGoods} total (${activeGoodCount} active in crafting / ${unusedGoodCount} trade-only) · ${resilience.rawCount} raw / ${resilience.intermediateCount} intermediate / ${resilience.finishedCount} finished`,
    `- **Supply Topology:** ${totalRecipes} recipe(s) (${standardRecipeCount} manufacturing / ${hullKitRecipeCount} hull kits) · max depth ${resilience.maxChainDepth}${resilience.deepestCommodityId ? ` (${resilience.deepestCommodityId})` : ""} · ${chokepointCount} chokepoint(s) · ${underwaterCount} underwater · ${cycleCount} cycle(s) · facilities: ${facilityTags.length > 0 ? facilityTags.join(", ") : "none"}`,
  ];

  if (packRows.length > 0) {
    mdLines.push(
      "",
      "### Economy Packs (Weakest First)",
      "",
      "| Pack | Kind | Entries | Underwater | Unpriced / Zero | Avg Margin | Work Units |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const pr of packRows) {
      mdLines.push(
        `| \`${pr.packId}\` | ${pr.packKind} | ${pr.entryCount} | ${pr.underwaterCount} | ${pr.unpricedRefCount} | ${pr.averageMarginPct.toFixed(1)}% | ${pr.totalWorkUnits} |`,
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
    totalPacks,
    goodsPackCount,
    recipePackCount,
    hullPackCount,
    totalGoods,
    activeGoodCount,
    unusedGoodCount,
    totalRecipes,
    standardRecipeCount,
    hullKitRecipeCount,
    rawCount: resilience.rawCount,
    intermediateCount: resilience.intermediateCount,
    finishedCount: resilience.finishedCount,
    maxChainDepth: resilience.maxChainDepth,
    deepestCommodityId: resilience.deepestCommodityId,
    chokepointCount,
    underwaterCount,
    cycleCount,
    unpricedCount,
    facilityTags,
    unusedGoodIds,
    errorCount,
    warningCount,
    networkScore,
    grade,
    packs: packRows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
