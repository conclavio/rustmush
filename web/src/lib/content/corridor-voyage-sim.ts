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
  isSamePortLoop: boolean;
  isDominantOutlier: boolean;
  stowageIncompatible: boolean;
  usedReverseFallback: boolean;
  unreachableRoute: boolean;
  thinMarket: boolean;
}

export interface CorridorVoyageSimReport {
  hull: FreighterHullPreset;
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
): CorridorVoyageSimReport {
  const hull =
    FREIGHTER_HULL_PRESETS.find((h) => h.id === hullId) ??
    FREIGHTER_HULL_PRESETS[0]!;
  const root = asObj(corridorDoc ?? undefined);
  const entries = asObj(root?.entries);

  if (!entries) {
    return {
      hull,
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
    const thinMarket = sellBidIntake > 0 && sellBidIntake < holdCapacityUnits;
    // B-132: cap saleable load by destination bid intake when intake is declared.
    const unitsLoaded =
      sellBidIntake > 0 ? Math.min(holdCapacityUnits, sellBidIntake) : holdCapacityUnits;
    const grossProfitCr = Math.round(unitsLoaded * unitMargin);
    const operatingCostCr = Math.round(effectiveDays * hull.dailyOperatingCostCr);
    const netProfitCr = grossProfitCr - operatingCostCr;
    const netProfitPerDayCr = Math.round(netProfitCr / Math.max(0.5, effectiveDays));
    const riskAdjustedPerDayCr = Math.round(
      netProfitPerDayCr /
        (1 + cumulativeHazard * 0.15 + cumulativeInterdiction * 0.1),
    );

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
    legs,
    medianNetPerDayCr,
    bestLeg: legs[0] ?? null,
    outlierCount,
    incompatibleLegCount,
    unreachableLegCount,
    warnings,
  };
}
