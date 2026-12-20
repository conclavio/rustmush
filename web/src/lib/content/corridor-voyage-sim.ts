// Pure DOM-free Corridor Voyage Profit, Dijkstra Route Pathing, Propellant
// Operating Cost, Hazard Risk & Economy Outlier Simulator (Content Studio PR 36).
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";

export interface FreighterHullPreset {
  id: string;
  label: string;
  holdMassKg: number;
  holdVolumeL: number;
  dailyOperatingCostCr: number;
  transitTimeFactor: number;
  acceptsStowage: readonly string[];
}

export const FREIGHTER_HULL_PRESETS: readonly FreighterHullPreset[] = [
  {
    id: "dray",
    label: "Dray Freighter (100t)",
    holdMassKg: 100_000,
    holdVolumeL: 120_000,
    dailyOperatingCostCr: 800,
    transitTimeFactor: 1.0,
    acceptsStowage: ["stow.bulk"],
  },
  {
    id: "dray_p",
    label: "Dray-P Fast Trader (86t)",
    holdMassKg: 86_000,
    holdVolumeL: 103_200,
    dailyOperatingCostCr: 1250,
    transitTimeFactor: 0.65,
    acceptsStowage: ["stow.bulk", "stow.ore"],
  },
  {
    id: "corvette",
    label: "Corvette Armed Runner (100t)",
    holdMassKg: 100_000,
    holdVolumeL: 120_000,
    dailyOperatingCostCr: 2400,
    transitTimeFactor: 0.45,
    acceptsStowage: ["stow.bulk"],
  },
] as const;

export interface VoyageLegSummary {
  goodId: string;
  goodLabel: string;
  stowage: string;
  buyPortId: string;
  buyVenue: string;
  sellPortId: string;
  sellVenue: string;
  askCr: number;
  bidCr: number;
  buyStockQty: number;
  sellBidIntake: number;
  unitsLoaded: number;
  hopCount: number;
  effectiveDays: number;
  cumulativeHazard: number;
  cumulativeInterdiction: number;
  grossProfitCr: number;
  operatingCostCr: number;
  netProfitCr: number;
  netProfitPerDayCr: number;
  riskAdjustedPerDayCr: number;
  capitalRequiredCr: number;
  roiPct: number;
  breakEvenFillPct: number | null;
  isSamePortLoop: boolean;
  isDominantOutlier: boolean;
  stowageIncompatible: boolean;
  usedReverseFallback: boolean;
  unreachableRoute: boolean;
  thinMarket: boolean;
}

export interface VoyageSensitivityOptions {
  holdFillPct?: number;
  fuelCostMultiplier?: number;
}

export interface CorridorVoyageSimReport {
  hull: FreighterHullPreset;
  holdFillPct: number;
  fuelCostMultiplier: number;
  profitableLegCount: number;
  legs: VoyageLegSummary[];
  medianNetPerDayCr: number;
  bestLeg: VoyageLegSummary | null;
  outlierCount: number;
  incompatibleLegCount: number;
  unreachableLegCount: number;
  warnings: string[];
}

type JsonObject = { [key: string]: JsonValue };

function asObj(v: JsonValue | undefined): JsonObject | null {
  return v && typeof v === "object" && !Array.isArray(v)
    ? (v as JsonObject)
    : null;
}

function asArr(v: JsonValue | undefined): JsonValue[] {
  return Array.isArray(v) ? v : [];
}

function asStr(v: JsonValue | undefined, fallback = ""): string {
  return typeof v === "string" ? v : fallback;
}

function asNum(v: JsonValue | undefined, fallback = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fallback;
}

interface RouteEdge {
  to: string;
  days: number;
  hazard: number;
  interdiction: number;
}

function shortestRoute(
  adj: Map<string, RouteEdge[]>,
  startLoc: string,
  endLoc: string,
): { days: number; hazard: number; interdiction: number; hops: number } | null {
  if (!startLoc || !endLoc) return null;
  if (startLoc === endLoc) return { days: 0, hazard: 0, interdiction: 0, hops: 0 };

  const best = new Map<
    string,
    { days: number; hazard: number; interdiction: number; hops: number }
  >();
  const visited = new Set<string>();
  best.set(startLoc, { days: 0, hazard: 0, interdiction: 0, hops: 0 });

  while (true) {
    let cur: string | null = null;
    let curDays = Infinity;
    for (const [node, st] of best.entries()) {
      if (!visited.has(node) && st.days < curDays) {
        cur = node;
        curDays = st.days;
      }
    }
    if (!cur) break;
    if (cur === endLoc) return best.get(cur) ?? null;
    visited.add(cur);
    const curState = best.get(cur)!;
    for (const edge of adj.get(cur) ?? []) {
      const nextDays = curState.days + edge.days;
      const existing = best.get(edge.to);
      if (!existing || nextDays < existing.days) {
        best.set(edge.to, {
          days: nextDays,
          hazard: curState.hazard + edge.hazard,
          interdiction: curState.interdiction + edge.interdiction,
          hops: curState.hops + 1,
        });
      }
    }
  }
  return null;
}

function extractRouteMetrics(def: JsonObject): {
  from: string;
  to: string;
  days: number;
  hazard: number;
  interdiction: number;
} {
  const from = asStr(def.from) || asStr(def.origin);
  const to = asStr(def.to) || asStr(def.destination);

  let days =
    asNum(def.duration_days, 0) ||
    asNum(def.base_days, 0) ||
    asNum(def.days, 0);
  if (days <= 0) {
    const durS = asNum(def.duration_seconds, 0);
    if (durS > 0) days = durS / 86400;
  }

  let legSeconds = 0;
  let legHazard = 0;
  let legInterdiction = 0;
  for (const rawLeg of asArr(def.legs)) {
    const leg = asObj(rawLeg);
    if (!leg) continue;
    legSeconds += Math.max(0, asNum(leg.base_s, 0));
    legHazard += Math.max(0, asNum(leg.hazard, 0));
    legInterdiction += Math.max(0, asNum(leg.interdiction, 0));
  }
  if (days <= 0 && legSeconds > 0) {
    days = legSeconds / 86400;
  }
  if (days <= 0) days = 2;

  const topHazard = Math.max(
    asNum(def.hazard, 0),
    asNum(def.max_hazard, 0),
    asNum(def.risk, 0),
  );
  const topInterdiction = Math.max(
    asNum(def.interdiction, 0),
    asNum(def.max_interdiction, 0),
  );

  return {
    from,
    to,
    days,
    hazard: Math.max(topHazard, legHazard),
    interdiction: Math.max(topInterdiction, legInterdiction),
  };
}

export function simulateCorridorVoyages(
  corridorDoc: JsonValue | null,
  goods: ReadonlyArray<
    Pick<GoodCatalogEntry, "id" | "label" | "measures"> & { stowage?: string }
  > = [],
  hullId = "dray",
  sensitivity: VoyageSensitivityOptions = {},
): CorridorVoyageSimReport {
  const hull =
    FREIGHTER_HULL_PRESETS.find((h) => h.id === hullId) ??
    FREIGHTER_HULL_PRESETS[0]!;
  const holdFillPct = Math.max(
    10,
    Math.min(100, Math.round(Number.isFinite(sensitivity.holdFillPct) ? sensitivity.holdFillPct! : 100)),
  );
  const fuelCostMultiplier =
    Math.round(
      Math.max(
        0.25,
        Math.min(4.0, Number.isFinite(sensitivity.fuelCostMultiplier) ? sensitivity.fuelCostMultiplier! : 1.0),
      ) * 100,
    ) / 100;
  const root = asObj(corridorDoc ?? undefined);
  const entries = asObj(root?.entries);

  if (!entries) {
    return {
      hull,
      holdFillPct,
      fuelCostMultiplier,
      profitableLegCount: 0,
      legs: [],
      medianNetPerDayCr: 0,
      bestLeg: null,
      outlierCount: 0,
      incompatibleLegCount: 0,
      unreachableLegCount: 0,
      warnings: [],
    };
  }

  const goodMeta = new Map<
    string,
    { label: string; massKg: number; volL: number; stowage: string }
  >();
  for (const g of goods) {
    goodMeta.set(g.id, {
      label: g.label || g.id,
      massKg: Math.max(1, g.measures?.["si.mass_kg"] ?? 1000),
      volL: Math.max(1, g.measures?.["si.volume_l"] ?? 1000),
      stowage: typeof g.stowage === "string" ? g.stowage.trim() : "",
    });
  }

  // Build directed and undirected route adjacencies (by location id)
  const directedAdj = new Map<string, RouteEdge[]>();
  const undirectedAdj = new Map<string, RouteEdge[]>();
  const addEdge = (
    map: Map<string, RouteEdge[]>,
    a: string,
    b: string,
    days: number,
    hazard: number,
    interdiction: number,
  ) => {
    if (!a || !b) return;
    const list = map.get(a) ?? [];
    list.push({
      to: b,
      days: Math.max(0.25, days),
      hazard: Math.max(0, hazard),
      interdiction: Math.max(0, interdiction),
    });
    map.set(a, list);
  };

  interface PortMarket {
    portId: string;
    venue: string;
    location: string;
    asks: Map<string, number>;
    bids: Map<string, { price: number; intake: number }>;
    stock: Map<string, number>;
  }
  const ports: PortMarket[] = [];

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObj(raw);
    if (!entry) continue;
    const kind = asStr(entry.kind);
    const def = asObj(entry.def);
    if (!def) continue;

    if (kind === "route") {
      const rm = extractRouteMetrics(def);
      addEdge(directedAdj, rm.from, rm.to, rm.days, rm.hazard, rm.interdiction);
      addEdge(undirectedAdj, rm.from, rm.to, rm.days, rm.hazard, rm.interdiction);
      addEdge(undirectedAdj, rm.to, rm.from, rm.days, rm.hazard, rm.interdiction);
    } else if (kind === "port") {
      const asks = new Map<string, number>();
      const bids = new Map<string, { price: number; intake: number }>();
      const stock = new Map<string, number>();
      for (const rawV of asArr(def.vendors)) {
        const v = asObj(rawV);
        if (!v) continue;
        for (const rawSt of asArr(v.stock)) {
          const st = asObj(rawSt);
          const g = asStr(st?.good);
          const qty = Math.max(0, asNum(st?.qty, 0));
          if (g && qty > 0) {
            stock.set(g, (stock.get(g) ?? 0) + qty);
          }
        }
        for (const rawA of asArr(v.asks)) {
          const a = asObj(rawA);
          const g = asStr(a?.good);
          const p = asNum(a?.price_major, 0);
          if (g && p > 0) {
            const prev = asks.get(g);
            if (prev === undefined || p < prev) asks.set(g, p);
          }
        }
        for (const rawB of asArr(v.bids)) {
          const b = asObj(rawB);
          const g = asStr(b?.good);
          const p = asNum(b?.price_major, 0);
          const intake = Math.max(0, Math.round(asNum(b?.intake, 0)));
          if (g && p > 0) {
            const prev = bids.get(g);
            if (prev === undefined || p > prev.price) {
              bids.set(g, { price: p, intake });
            } else if (p === prev.price) {
              bids.set(g, { price: p, intake: prev.intake + intake });
            }
          }
        }
      }
      ports.push({
        portId: id,
        venue: asStr(def.venue, id),
        location: asStr(def.location, id),
        asks,
        bids,
        stock,
      });
    }
  }

  ports.sort((a, b) => a.portId.localeCompare(b.portId));

  const allGoods = new Set<string>();
  for (const p of ports) {
    for (const g of p.asks.keys()) allGoods.add(g);
    for (const g of p.bids.keys()) allGoods.add(g);
  }

  const legs: VoyageLegSummary[] = [];
  for (const goodId of allGoods) {
    const meta = goodMeta.get(goodId) ?? {
      label: goodId,
      massKg: 1000,
      volL: 1000,
      stowage: "",
    };
    const holdCapacityUnits = Math.max(
      1,
      Math.min(
        Math.floor(hull.holdMassKg / meta.massKg),
        Math.floor(hull.holdVolumeL / meta.volL),
      ),
    );
    const stowageIncompatible = Boolean(
      meta.stowage && !hull.acceptsStowage.includes(meta.stowage),
    );

    let bestBuy: { port: PortMarket; price: number } | null = null;
    let bestSell: { port: PortMarket; price: number; intake: number } | null = null;
    for (const p of ports) {
      const ask = p.asks.get(goodId);
      if (ask !== undefined && (!bestBuy || ask < bestBuy.price)) {
        bestBuy = { port: p, price: ask };
      }
      const bid = p.bids.get(goodId);
      if (bid !== undefined && (!bestSell || bid.price > bestSell.price)) {
        bestSell = { port: p, price: bid.price, intake: bid.intake };
      }
    }
    if (!bestBuy || !bestSell) continue;

    const unitMargin = bestSell.price - bestBuy.price;
    if (unitMargin <= 0) continue;

    const isSamePortLoop = bestBuy.port.portId === bestSell.port.portId;
    let path = shortestRoute(
      directedAdj,
      bestBuy.port.location,
      bestSell.port.location,
    );
    let usedReverseFallback = false;
    if (!path && !isSamePortLoop) {
      path = shortestRoute(
        undirectedAdj,
        bestBuy.port.location,
        bestSell.port.location,
      );
      if (path) usedReverseFallback = true;
    }
    const unreachableRoute = !path && !isSamePortLoop;

    const rawDays = isSamePortLoop ? 0.5 : (path?.days ?? 4);
    const effectiveDays = Number(
      Math.max(0.5, rawDays * hull.transitTimeFactor).toFixed(2),
    );
    const cumulativeHazard = Number((path?.hazard ?? 0).toFixed(1));
    const cumulativeInterdiction = Number((path?.interdiction ?? 0).toFixed(1));
    const hopCount = path?.hops ?? (isSamePortLoop ? 0 : 1);

    const buyStockQty = Math.round(bestBuy.port.stock.get(goodId) ?? 0);
    const sellBidIntake = bestSell.intake;
    const effectiveHoldCapacity = Math.max(
      1,
      Math.floor((holdCapacityUnits * holdFillPct) / 100),
    );
    const thinMarket = sellBidIntake > 0 && sellBidIntake < effectiveHoldCapacity;
    // B-132: cap saleable load by destination bid intake when intake is declared.
    const unitsLoaded =
      sellBidIntake > 0
        ? Math.min(effectiveHoldCapacity, sellBidIntake)
        : effectiveHoldCapacity;
    const grossProfitCr = Math.round(unitsLoaded * unitMargin);
    const operatingCostCr = Math.round(
      effectiveDays * hull.dailyOperatingCostCr * fuelCostMultiplier,
    );
    const netProfitCr = grossProfitCr - operatingCostCr;
    const netProfitPerDayCr = Math.round(netProfitCr / Math.max(0.5, effectiveDays));
    const riskAdjustedPerDayCr = Math.round(
      netProfitPerDayCr /
        (1 + cumulativeHazard * 0.15 + cumulativeInterdiction * 0.1),
    );
    const capitalRequiredCr = Math.round(unitsLoaded * bestBuy.price);
    const roiPct =
      capitalRequiredCr > 0
        ? Math.round((netProfitCr * 1000) / capitalRequiredCr) / 10
        : 0;
    const breakEvenUnits =
      unitMargin > 0 ? Math.ceil(operatingCostCr / unitMargin) : Number.POSITIVE_INFINITY;
    const breakEvenFillPct =
      breakEvenUnits <= holdCapacityUnits
        ? Math.min(100, Math.ceil((breakEvenUnits * 100) / holdCapacityUnits))
        : null;

    legs.push({
      goodId,
      goodLabel: meta.label,
      stowage: meta.stowage,
      buyPortId: bestBuy.port.portId,
      buyVenue: bestBuy.port.venue,
      sellPortId: bestSell.port.portId,
      sellVenue: bestSell.port.venue,
      askCr: bestBuy.price,
      bidCr: bestSell.price,
      buyStockQty,
      sellBidIntake,
      unitsLoaded,
      hopCount,
      effectiveDays,
      cumulativeHazard,
      cumulativeInterdiction,
      grossProfitCr,
      operatingCostCr,
      netProfitCr,
      netProfitPerDayCr,
      riskAdjustedPerDayCr,
      capitalRequiredCr,
      roiPct,
      breakEvenFillPct,
      isSamePortLoop,
      isDominantOutlier: false,
      stowageIncompatible,
      usedReverseFallback,
      unreachableRoute,
      thinMarket,
    });
  }

  legs.sort((a, b) => b.netProfitPerDayCr - a.netProfitPerDayCr || a.goodId.localeCompare(b.goodId));

  const positiveRates = legs
    .map((l) => l.netProfitPerDayCr)
    .filter((v) => v > 0)
    .sort((a, b) => a - b);
  const medianNetPerDayCr =
    positiveRates.length > 0
      ? (positiveRates[Math.floor(positiveRates.length / 2)] ?? 0)
      : 0;

  const warnings: string[] = [];
  let outlierCount = 0;
  let incompatibleLegCount = 0;
  let unreachableLegCount = 0;
  for (const leg of legs) {
    if (leg.isSamePortLoop) {
      leg.isDominantOutlier = true;
      outlierCount += 1;
      warnings.push(
        `Same-port arbitrage loop on '${leg.goodLabel}' at ${leg.buyVenue} (ask ${leg.askCr} < bid ${leg.bidCr}).`,
      );
    } else if (
      positiveRates.length >= 3 &&
      medianNetPerDayCr > 0 &&
      leg.netProfitPerDayCr > medianNetPerDayCr * 3
    ) {
      leg.isDominantOutlier = true;
      outlierCount += 1;
      warnings.push(
        `Dominant trade outlier: ${leg.goodLabel} (${leg.buyVenue} -> ${leg.sellVenue}) yields ${leg.netProfitPerDayCr.toLocaleString()} cr/day (>3x corridor median ${medianNetPerDayCr.toLocaleString()} cr/day).`,
      );
    }
    if (leg.stowageIncompatible) {
      incompatibleLegCount += 1;
      warnings.push(
        `Hold mismatch: '${leg.goodLabel}' (${leg.stowage}) is not accepted by ${hull.label}.`,
      );
    }
    if (leg.usedReverseFallback) {
      warnings.push(
        `No directed route from ${leg.buyVenue} to ${leg.sellVenue} for '${leg.goodLabel}'; transit estimated via reverse leg.`,
      );
    } else if (leg.unreachableRoute) {
      unreachableLegCount += 1;
      warnings.push(
        `No corridor route connects ${leg.buyVenue} to ${leg.sellVenue} for '${leg.goodLabel}'.`,
      );
    }
  }

  return {
    hull,
    holdFillPct,
    fuelCostMultiplier,
    profitableLegCount: legs.filter((l) => l.netProfitCr > 0).length,
    legs,
    medianNetPerDayCr,
    bestLeg: legs[0] ?? null,
    outlierCount,
    incompatibleLegCount,
    unreachableLegCount,
    warnings,
  };
}

export interface UpsertTradeLegParams {
  buyPortId: string;
  sellPortId: string;
  goodId: string;
  askCr: number;
  bidCr: number;
  stockQty?: number;
  bidIntake?: number;
}

/**
 * Author or rebalance a cross-port commodity trade leg by upserting an ask + stock
 * on the buy port's primary vendor and a bid + intake on the sell port's primary vendor.
 */
export function upsertCorridorTradeLeg(
  corridorDoc: JsonValue,
  params: UpsertTradeLegParams,
): { doc: JsonValue; applied: boolean; reason?: string } {
  const buyPortId = params.buyPortId.trim();
  const sellPortId = params.sellPortId.trim();
  const goodId = params.goodId.trim();
  if (!buyPortId || !sellPortId || !goodId) {
    return { doc: corridorDoc, applied: false, reason: "Buy port, sell port, and commodity are required." };
  }
  if (buyPortId === sellPortId) {
    return { doc: corridorDoc, applied: false, reason: "Buy and sell ports must differ to avoid same-port loops." };
  }
  if (!(params.askCr > 0) || !(params.bidCr > 0)) {
    return { doc: corridorDoc, applied: false, reason: "Ask and bid prices must be positive." };
  }

  const clone = JSON.parse(JSON.stringify(corridorDoc)) as Record<string, unknown>;
  const entries = asObj(clone.entries as JsonValue);
  if (!entries) {
    return { doc: corridorDoc, applied: false, reason: "Corridor entries missing." };
  }
  const buyEntry = asObj(entries[buyPortId]);
  const sellEntry = asObj(entries[sellPortId]);
  if (!buyEntry || buyEntry.kind !== "port" || !sellEntry || sellEntry.kind !== "port") {
    return { doc: corridorDoc, applied: false, reason: "Target buy or sell port entry not found." };
  }
  const buyDef = asObj(buyEntry.def);
  const sellDef = asObj(sellEntry.def);
  const buyVendors = Array.isArray(buyDef?.vendors) ? (buyDef!.vendors as JsonObject[]) : [];
  const sellVendors = Array.isArray(sellDef?.vendors) ? (sellDef!.vendors as JsonObject[]) : [];
  if (buyVendors.length === 0 || sellVendors.length === 0) {
    return { doc: corridorDoc, applied: false, reason: "Both ports need at least one vendor storefront." };
  }

  const stockQty = Math.max(1, Math.round(params.stockQty ?? 100));
  const bidIntake = Math.max(1, Math.round(params.bidIntake ?? 80));
  const askPrice = Math.round(params.askCr * 100) / 100;
  const bidPrice = Math.round(params.bidCr * 100) / 100;

  // Buy vendor: upsert ask and ensure stock
  const bv = buyVendors[0]!;
  const asks = Array.isArray(bv.asks) ? [...(bv.asks as JsonObject[])] : [];
  const askIdx = asks.findIndex((a) => asStr(a?.good) === goodId);
  if (askIdx >= 0) {
    asks[askIdx] = { ...asks[askIdx], good: goodId, price_major: askPrice };
  } else {
    asks.push({ good: goodId, price_major: askPrice });
  }
  bv.asks = asks;

  const stock = Array.isArray(bv.stock) ? [...(bv.stock as JsonObject[])] : [];
  const stIdx = stock.findIndex((s) => asStr(s?.good) === goodId);
  if (stIdx >= 0) {
    const curQty = Math.max(0, asNum(stock[stIdx]?.qty, 0));
    stock[stIdx] = { ...stock[stIdx], good: goodId, qty: Math.max(curQty, stockQty) };
  } else {
    stock.push({ good: goodId, qty: stockQty });
  }
  bv.stock = stock;

  // Sell vendor: upsert bid
  const sv = sellVendors[0]!;
  const bids = Array.isArray(sv.bids) ? [...(sv.bids as JsonObject[])] : [];
  const bidIdx = bids.findIndex((b) => asStr(b?.good) === goodId);
  if (bidIdx >= 0) {
    bids[bidIdx] = { ...bids[bidIdx], good: goodId, price_major: bidPrice, intake: bidIntake };
  } else {
    bids.push({ good: goodId, price_major: bidPrice, intake: bidIntake });
  }
  sv.bids = bids;

  return { doc: clone as JsonValue, applied: true };
}

export type CorridorTradeLoopKind = "round_trip" | "triangular";

export interface CorridorTradeLoop {
  kind: CorridorTradeLoopKind;
  portIds: string[];
  portVenues: string[];
  legs: VoyageLegSummary[];
  totalDays: number;
  totalNetProfitCr: number;
  loopNetPerDayCr: number;
  peakCapitalRequiredCr: number;
  totalHazard: number;
  riskAdjustedPerDayCr: number;
  loadedLegsCount: number;
}

export interface DeadheadLegCandidate {
  leg: VoyageLegSummary;
  deadheadRoundTripNetCr: number;
  deadheadNetPerDayCr: number;
}

export interface CorridorTradeLoopReport {
  roundTripCount: number;
  triangularLoopCount: number;
  loops: CorridorTradeLoop[];
  bestLoop: CorridorTradeLoop | null;
  deadheadRoutes: DeadheadLegCandidate[];
  twoWayBalanceScore: number;
  warnings: string[];
}

function round1AwayVoyage(val: number): number {
  const scaled = val * 10;
  return (scaled >= 0 ? Math.floor(scaled + 0.5) : -Math.floor(-scaled + 0.5)) / 10;
}

function roundIntAwayVoyage(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Discover optimal 100%-loaded 2-hop round-trip (`A -> B -> A`) and 3-hop
 * triangular (`A -> B -> C -> A`) corridor trade loops, plus one-way deadhead risks.
 */
export function planCorridorTradeLoops(
  voyageReport: CorridorVoyageSimReport,
): CorridorTradeLoopReport {
  // Select the best profitable compatible cross-port leg for each ordered port pair (A -> B)
  const bestPairLeg = new Map<string, VoyageLegSummary>();
  const portSet = new Set<string>();

  for (const leg of voyageReport.legs) {
    if (
      leg.isSamePortLoop ||
      leg.stowageIncompatible ||
      leg.unreachableRoute ||
      leg.netProfitCr <= 0
    ) {
      continue;
    }
    portSet.add(leg.buyPortId);
    portSet.add(leg.sellPortId);
    const key = `${leg.buyPortId}|${leg.sellPortId}`;
    const existing = bestPairLeg.get(key);
    if (
      !existing ||
      leg.netProfitPerDayCr > existing.netProfitPerDayCr ||
      (leg.netProfitPerDayCr === existing.netProfitPerDayCr && leg.netProfitCr > existing.netProfitCr) ||
      (leg.netProfitPerDayCr === existing.netProfitPerDayCr &&
        leg.netProfitCr === existing.netProfitCr &&
        leg.goodId < existing.goodId)
    ) {
      bestPairLeg.set(key, leg);
    }
  }

  const ports = [...portSet].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  const loops: CorridorTradeLoop[] = [];
  const coveredPairKeys = new Set<string>();

  const buildLoop = (kind: CorridorTradeLoopKind, cycleLegs: VoyageLegSummary[]): CorridorTradeLoop => {
    const portIds = cycleLegs.map((l) => l.buyPortId);
    const portVenues = cycleLegs.map((l) => l.buyVenue);
    let totalDaysRaw = 0;
    let totalNetProfitCr = 0;
    let peakCapitalRequiredCr = 0;
    let totalHazardRaw = 0;
    for (const l of cycleLegs) {
      totalDaysRaw += l.effectiveDays;
      totalNetProfitCr += l.netProfitCr;
      if (l.capitalRequiredCr > peakCapitalRequiredCr) peakCapitalRequiredCr = l.capitalRequiredCr;
      totalHazardRaw += l.cumulativeHazard;
    }
    const totalDays = round1AwayVoyage(totalDaysRaw);
    const totalHazard = round1AwayVoyage(totalHazardRaw);
    const loopNetPerDayCr = roundIntAwayVoyage(totalNetProfitCr / Math.max(0.25, totalDays));
    const riskAdjustedPerDayCr = roundIntAwayVoyage(loopNetPerDayCr / (1 + totalHazard * 0.04));
    return {
      kind,
      portIds,
      portVenues,
      legs: cycleLegs,
      totalDays,
      totalNetProfitCr,
      loopNetPerDayCr,
      peakCapitalRequiredCr,
      totalHazard,
      riskAdjustedPerDayCr,
      loadedLegsCount: cycleLegs.length,
    };
  };

  let roundTripCount = 0;
  let triangularLoopCount = 0;

  // Canonical 2-hop round trips (A < B)
  for (let i = 0; i < ports.length; i++) {
    const a = ports[i]!;
    for (let j = i + 1; j < ports.length; j++) {
      const b = ports[j]!;
      const ab = bestPairLeg.get(`${a}|${b}`);
      const ba = bestPairLeg.get(`${b}|${a}`);
      if (ab && ba) {
        loops.push(buildLoop("round_trip", [ab, ba]));
        roundTripCount++;
        coveredPairKeys.add(`${a}|${b}`);
        coveredPairKeys.add(`${b}|${a}`);
      }
    }
  }

  // Canonical 3-hop triangular loops (A < B, A < C, B != C)
  for (let i = 0; i < ports.length; i++) {
    const a = ports[i]!;
    for (let j = i + 1; j < ports.length; j++) {
      const b = ports[j]!;
      const ab = bestPairLeg.get(`${a}|${b}`);
      if (!ab) continue;
      for (let k = i + 1; k < ports.length; k++) {
        if (k === j) continue;
        const c = ports[k]!;
        const bc = bestPairLeg.get(`${b}|${c}`);
        const ca = bestPairLeg.get(`${c}|${a}`);
        if (bc && ca) {
          loops.push(buildLoop("triangular", [ab, bc, ca]));
          triangularLoopCount++;
          coveredPairKeys.add(`${a}|${b}`);
          coveredPairKeys.add(`${b}|${c}`);
          coveredPairKeys.add(`${c}|${a}`);
        }
      }
    }
  }

  loops.sort((x, y) => {
    if (y.loopNetPerDayCr !== x.loopNetPerDayCr) return y.loopNetPerDayCr - x.loopNetPerDayCr;
    if (y.totalNetProfitCr !== x.totalNetProfitCr) return y.totalNetProfitCr - x.totalNetProfitCr;
    const kx = x.portIds.join(">");
    const ky = y.portIds.join(">");
    return kx < ky ? -1 : kx > ky ? 1 : 0;
  });

  const deadheadRoutes: DeadheadLegCandidate[] = [];
  for (const [key, leg] of bestPairLeg.entries()) {
    if (coveredPairKeys.has(key)) continue;
    const deadheadRoundTripNetCr = leg.netProfitCr - leg.operatingCostCr;
    const deadheadNetPerDayCr = roundIntAwayVoyage(
      deadheadRoundTripNetCr / Math.max(0.25, leg.effectiveDays * 2),
    );
    deadheadRoutes.push({ leg, deadheadRoundTripNetCr, deadheadNetPerDayCr });
  }
  deadheadRoutes.sort((x, y) => {
    if (y.leg.netProfitPerDayCr !== x.leg.netProfitPerDayCr) {
      return y.leg.netProfitPerDayCr - x.leg.netProfitPerDayCr;
    }
    if (x.leg.buyPortId !== y.leg.buyPortId) return x.leg.buyPortId < y.leg.buyPortId ? -1 : 1;
    return x.leg.sellPortId < y.leg.sellPortId ? -1 : x.leg.sellPortId > y.leg.sellPortId ? 1 : 0;
  });

  const validPairs = bestPairLeg.size;
  const twoWayBalanceScore =
    validPairs > 0 ? roundIntAwayVoyage((coveredPairKeys.size / validPairs) * 100) : 0;

  const warnings: string[] = [];
  if (deadheadRoutes.length > 0) {
    warnings.push(
      `${deadheadRoutes.length} profitable corridor(s) lack a loaded return or triangular backhaul (deadhead risk).`,
    );
  }

  return {
    roundTripCount,
    triangularLoopCount,
    loops,
    bestLoop: loops[0] ?? null,
    deadheadRoutes,
    twoWayBalanceScore,
    warnings,
  };
}

/**
 * 1-click backhaul seeder: turns a 1-way deadhead route (`buyPort -> sellPort`)
 * into a 100%-loaded round-trip loop by seeding a profitable reverse leg (`sellPort -> buyPort`).
 */
export function seedBackhaulReturnLeg(
  corridorDoc: JsonValue,
  deadhead: DeadheadLegCandidate,
  goodId = "industrial_parts",
  baseAskCr = 180,
  targetMarginPct = 35,
): { doc: JsonValue; applied: boolean; askCr: number; bidCr: number } {
  const safeAsk = Math.max(1, round1AwayVoyage(baseAskCr));
  const safeMargin = Math.max(5, Math.min(200, targetMarginPct));
  const bidCr = Math.max(safeAsk + 1, roundIntAwayVoyage(safeAsk * (1 + safeMargin / 100)));
  const res = upsertCorridorTradeLeg(corridorDoc, {
    buyPortId: deadhead.leg.sellPortId,
    sellPortId: deadhead.leg.buyPortId,
    goodId,
    askCr: safeAsk,
    bidCr,
    stockQty: 120,
    bidIntake: 100,
  });
  return { doc: res.doc, applied: res.applied, askCr: safeAsk, bidCr };
}

export interface FleetHullTradeRow {
  hullId: string;
  hullLabel: string;
  profitableLegCount: number;
  incompatibleLegCount: number;
  medianNetPerDayCr: number;
  bestLegGoodId: string;
  bestLegBuyPortId: string;
  bestLegSellPortId: string;
  bestLegNetPerDayCr: number;
  bestLegRiskAdjPerDayCr: number;
  bestLoopNetPerDayCr: number;
  wonLegCount: number;
  obsolete: boolean;
}

export interface FleetLegHullAssignment {
  goodId: string;
  goodLabel: string;
  buyPortId: string;
  sellPortId: string;
  recommendedHullId: string;
  bestRiskAdjPerDayCr: number;
  bestNetPerDayCr: number;
  runnerUpHullId: string;
  advantagePct: number;
}

export interface FleetTradeAssignmentMatrix {
  holdFillPct: number;
  fuelCostMultiplier: number;
  totalAssignedLegs: number;
  activeHullCount: number;
  obsoleteHullIds: string[];
  dominantHullId: string;
  dominantHullSharePct: number;
  combinedConvoyDailyNetCr: number;
  hullDiversityScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  hullRows: FleetHullTradeRow[];
  assignments: FleetLegHullAssignment[];
  summary: string;
  markdownMatrix: string;
}

function cmpOrdVoyage(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * Evaluate all canonical freighter hull presets (`dray`, `dray_p`, `corvette`)
 * simultaneously across the corridor trade graph, assign each profitable route
 * leg to its highest risk-adjusted cr/day hull, detect obsolete hulls, and
 * compute mixed-convoy daily throughput & hull diversity grade (PR 249 / Engine #131).
 */
export function buildFleetTradeAssignmentMatrix(
  corridorDoc: JsonValue | null,
  goods: ReadonlyArray<
    Pick<GoodCatalogEntry, "id" | "label" | "measures"> & { stowage?: string }
  > = [],
  sensitivity: VoyageSensitivityOptions = {},
): FleetTradeAssignmentMatrix {
  const simByHull = FREIGHTER_HULL_PRESETS.map((preset) => {
    const sim = simulateCorridorVoyages(corridorDoc, goods, preset.id, sensitivity);
    const loops = planCorridorTradeLoops(sim);
    return { preset, sim, loops };
  });

  const holdFillPct = simByHull[0]?.sim.holdFillPct ?? 100;
  const fuelCostMultiplier = simByHull[0]?.sim.fuelCostMultiplier ?? 1.0;

  interface CandidateEntry {
    hullId: string;
    goodId: string;
    goodLabel: string;
    buyPortId: string;
    sellPortId: string;
    riskAdjPerDayCr: number;
    netPerDayCr: number;
  }

  const legsByKey = new Map<string, CandidateEntry[]>();
  for (const { preset, sim } of simByHull) {
    for (const leg of sim.legs) {
      if (
        leg.isSamePortLoop ||
        leg.unreachableRoute ||
        leg.stowageIncompatible ||
        leg.netProfitCr <= 0
      ) {
        continue;
      }
      const key = `${leg.buyPortId}|${leg.sellPortId}|${leg.goodId}`;
      const list = legsByKey.get(key) ?? [];
      list.push({
        hullId: preset.id,
        goodId: leg.goodId,
        goodLabel: leg.goodLabel,
        buyPortId: leg.buyPortId,
        sellPortId: leg.sellPortId,
        riskAdjPerDayCr: leg.riskAdjustedPerDayCr,
        netPerDayCr: leg.netProfitPerDayCr,
      });
      legsByKey.set(key, list);
    }
  }

  const wonCountByHull = new Map<string, number>();
  for (const preset of FREIGHTER_HULL_PRESETS) {
    wonCountByHull.set(preset.id, 0);
  }

  const assignments: FleetLegHullAssignment[] = [];
  for (const candidates of legsByKey.values()) {
    candidates.sort(
      (a, b) =>
        b.riskAdjPerDayCr - a.riskAdjPerDayCr ||
        b.netPerDayCr - a.netPerDayCr ||
        cmpOrdVoyage(a.hullId, b.hullId),
    );
    const winner = candidates[0]!;
    const runnerUp = candidates[1] ?? null;
    wonCountByHull.set(winner.hullId, (wonCountByHull.get(winner.hullId) ?? 0) + 1);
    const advantagePct = runnerUp
      ? roundIntAwayVoyage(
          ((winner.riskAdjPerDayCr - runnerUp.riskAdjPerDayCr) /
            Math.max(1, runnerUp.riskAdjPerDayCr)) *
            100,
        )
      : 100;
    assignments.push({
      goodId: winner.goodId,
      goodLabel: winner.goodLabel,
      buyPortId: winner.buyPortId,
      sellPortId: winner.sellPortId,
      recommendedHullId: winner.hullId,
      bestRiskAdjPerDayCr: winner.riskAdjPerDayCr,
      bestNetPerDayCr: winner.netPerDayCr,
      runnerUpHullId: runnerUp?.hullId ?? "",
      advantagePct,
    });
  }

  assignments.sort(
    (a, b) =>
      b.bestRiskAdjPerDayCr - a.bestRiskAdjPerDayCr ||
      b.bestNetPerDayCr - a.bestNetPerDayCr ||
      cmpOrdVoyage(a.goodId, b.goodId) ||
      cmpOrdVoyage(a.buyPortId, b.buyPortId) ||
      cmpOrdVoyage(a.sellPortId, b.sellPortId),
  );

  const totalAssignedLegs = assignments.length;
  const hullRows: FleetHullTradeRow[] = [];
  const obsoleteHullIds: string[] = [];
  let activeHullCount = 0;
  let combinedConvoyDailyNetCr = 0;

  for (const { preset, sim, loops } of simByHull) {
    const validLegs = sim.legs
      .filter(
        (l) => !l.isSamePortLoop && !l.unreachableRoute && !l.stowageIncompatible && l.netProfitCr > 0,
      )
      .sort(
        (a, b) =>
          b.riskAdjustedPerDayCr - a.riskAdjustedPerDayCr ||
          b.netProfitPerDayCr - a.netProfitPerDayCr ||
          cmpOrdVoyage(a.goodId, b.goodId) ||
          cmpOrdVoyage(a.buyPortId, b.buyPortId) ||
          cmpOrdVoyage(a.sellPortId, b.sellPortId),
      );
    const best = validLegs[0] ?? null;
    const wonLegCount = wonCountByHull.get(preset.id) ?? 0;
    const obsolete = totalAssignedLegs > 0 && wonLegCount === 0;
    if (wonLegCount > 0) activeHullCount += 1;
    if (obsolete) obsoleteHullIds.push(preset.id);
    if (best) combinedConvoyDailyNetCr += best.riskAdjustedPerDayCr;

    hullRows.push({
      hullId: preset.id,
      hullLabel: preset.label,
      profitableLegCount: sim.profitableLegCount,
      incompatibleLegCount: sim.incompatibleLegCount,
      medianNetPerDayCr: sim.medianNetPerDayCr,
      bestLegGoodId: best?.goodId ?? "",
      bestLegBuyPortId: best?.buyPortId ?? "",
      bestLegSellPortId: best?.sellPortId ?? "",
      bestLegNetPerDayCr: best?.netProfitPerDayCr ?? 0,
      bestLegRiskAdjPerDayCr: best?.riskAdjustedPerDayCr ?? 0,
      bestLoopNetPerDayCr: loops.bestLoop?.loopNetPerDayCr ?? 0,
      wonLegCount,
      obsolete,
    });
  }

  obsoleteHullIds.sort(cmpOrdVoyage);

  const rankedForDominant = [...hullRows].sort(
    (a, b) =>
      b.wonLegCount - a.wonLegCount ||
      b.bestLegRiskAdjPerDayCr - a.bestLegRiskAdjPerDayCr ||
      cmpOrdVoyage(a.hullId, b.hullId),
  );
  const topHull = rankedForDominant[0] ?? null;
  const dominantHullId = totalAssignedLegs > 0 && topHull ? topHull.hullId : "";
  const dominantHullSharePct =
    totalAssignedLegs > 0 && topHull
      ? roundIntAwayVoyage((topHull.wonLegCount * 100) / totalAssignedLegs)
      : 0;

  const hullDiversityScore =
    totalAssignedLegs === 0
      ? 0
      : Math.max(
          0,
          Math.min(
            100,
            roundIntAwayVoyage((activeHullCount / FREIGHTER_HULL_PRESETS.length) * 70) +
              (dominantHullSharePct <= 60 ? 30 : dominantHullSharePct <= 80 ? 15 : 0),
          ),
        );
  const grade: "A" | "B" | "C" | "D" | "F" =
    hullDiversityScore >= 90
      ? "A"
      : hullDiversityScore >= 75
        ? "B"
        : hullDiversityScore >= 60
          ? "C"
          : hullDiversityScore >= 40
            ? "D"
            : "F";

  const summary =
    totalAssignedLegs === 0
      ? "Fleet Convoy Matrix: Grade F (0%) · No profitable trade legs."
      : `Fleet Hull Mix Grade ${grade} (${hullDiversityScore}%) · ${activeHullCount}/${FREIGHTER_HULL_PRESETS.length} active hulls · ${totalAssignedLegs} leg(s) · Combined ${combinedConvoyDailyNetCr} cr/d · Top: ${dominantHullId} (${dominantHullSharePct}%)`;

  const mdLines: string[] = [
    `### Multi-Hull Fleet Convoy Profitability Matrix (Grade ${grade} · ${hullDiversityScore}%)`,
    `- **Active Hulls**: ${activeHullCount}/${FREIGHTER_HULL_PRESETS.length} · **Assigned Legs**: ${totalAssignedLegs} · **Combined Convoy**: ${combinedConvoyDailyNetCr} cr/d`,
    `- **Dominant Hull**: ${dominantHullId || "none"} (${dominantHullSharePct}%) · **Obsolete**: ${obsoleteHullIds.length > 0 ? obsoleteHullIds.join(", ") : "none"}`,
    "",
    "| Hull | Won Legs | Profitable | Median cr/d | Best Risk-Adj cr/d | Best Loop cr/d | Status |",
    "| :--- | :---: | :---: | :---: | :---: | :---: | :---: |",
  ];
  for (const h of hullRows) {
    mdLines.push(
      `| \`${h.hullId}\` | ${h.wonLegCount} | ${h.profitableLegCount} | ${h.medianNetPerDayCr} | ${h.bestLegRiskAdjPerDayCr} | ${h.bestLoopNetPerDayCr} | ${h.obsolete ? "obsolete" : "active"} |`,
    );
  }

  return {
    holdFillPct,
    fuelCostMultiplier,
    totalAssignedLegs,
    activeHullCount,
    obsoleteHullIds,
    dominantHullId,
    dominantHullSharePct,
    combinedConvoyDailyNetCr,
    hullDiversityScore,
    grade,
    hullRows,
    assignments,
    summary,
    markdownMatrix: mdLines.join("\n"),
  };
}
