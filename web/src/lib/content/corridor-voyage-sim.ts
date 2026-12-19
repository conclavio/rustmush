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
}

export const FREIGHTER_HULL_PRESETS: readonly FreighterHullPreset[] = [
  {
    id: "dray",
    label: "Dray Freighter (100t)",
    holdMassKg: 100_000,
    holdVolumeL: 120_000,
    dailyOperatingCostCr: 800,
    transitTimeFactor: 1.0,
  },
  {
    id: "dray_p",
    label: "Dray-P Fast Trader (86t)",
    holdMassKg: 86_000,
    holdVolumeL: 103_200,
    dailyOperatingCostCr: 1250,
    transitTimeFactor: 0.65,
  },
  {
    id: "corvette",
    label: "Corvette Armed Runner (100t)",
    holdMassKg: 100_000,
    holdVolumeL: 120_000,
    dailyOperatingCostCr: 2400,
    transitTimeFactor: 0.45,
  },
] as const;

export interface VoyageLegSummary {
  goodId: string;
  goodLabel: string;
  buyPortId: string;
  buyVenue: string;
  sellPortId: string;
  sellVenue: string;
  askCr: number;
  bidCr: number;
  unitsLoaded: number;
  hopCount: number;
  effectiveDays: number;
  cumulativeHazard: number;
  grossProfitCr: number;
  operatingCostCr: number;
  netProfitCr: number;
  netProfitPerDayCr: number;
  riskAdjustedPerDayCr: number;
  isSamePortLoop: boolean;
  isDominantOutlier: boolean;
}

export interface CorridorVoyageSimReport {
  hull: FreighterHullPreset;
  legs: VoyageLegSummary[];
  medianNetPerDayCr: number;
  bestLeg: VoyageLegSummary | null;
  outlierCount: number;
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
}

function shortestRoute(
  adj: Map<string, RouteEdge[]>,
  startLoc: string,
  endLoc: string,
): { days: number; hazard: number; hops: number } | null {
  if (!startLoc || !endLoc) return null;
  if (startLoc === endLoc) return { days: 0, hazard: 0, hops: 0 };

  const best = new Map<string, { days: number; hazard: number; hops: number }>();
  const visited = new Set<string>();
  best.set(startLoc, { days: 0, hazard: 0, hops: 0 });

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
          hops: curState.hops + 1,
        });
      }
    }
  }
  return null;
}

export function simulateCorridorVoyages(
  corridorDoc: JsonValue | null,
  goods: ReadonlyArray<Pick<GoodCatalogEntry, "id" | "label" | "measures">> = [],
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
      warnings: [],
    };
  }

  const goodMeta = new Map<
    string,
    { label: string; massKg: number; volL: number }
  >();
  for (const g of goods) {
    goodMeta.set(g.id, {
      label: g.label || g.id,
      massKg: Math.max(1, g.measures?.["si.mass_kg"] ?? 1000),
      volL: Math.max(1, g.measures?.["si.volume_l"] ?? 1000),
    });
  }

  // Build route adjacency (by location id)
  const adj = new Map<string, RouteEdge[]>();
  const addEdge = (a: string, b: string, days: number, hazard: number) => {
    if (!a || !b) return;
    const list = adj.get(a) ?? [];
    list.push({ to: b, days: Math.max(0.25, days), hazard: Math.max(0, hazard) });
    adj.set(a, list);
  };

  interface PortMarket {
    portId: string;
    venue: string;
    location: string;
    asks: Map<string, number>;
    bids: Map<string, number>;
  }
  const ports: PortMarket[] = [];

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObj(raw);
    if (!entry) continue;
    const kind = asStr(entry.kind);
    const def = asObj(entry.def);
    if (!def) continue;

    if (kind === "route") {
      const from = asStr(def.from);
      const to = asStr(def.to);
      const days =
        asNum(def.duration_days, 0) ||
        asNum(def.base_days, 0) ||
        asNum(def.days, 0) ||
        2;
      const hazard = Math.max(
        asNum(def.hazard, 0),
        asNum(def.max_hazard, 0),
        asNum(def.risk, 0),
      );
      addEdge(from, to, days, hazard);
      addEdge(to, from, days, hazard);
    } else if (kind === "port") {
      const asks = new Map<string, number>();
      const bids = new Map<string, number>();
      for (const rawV of asArr(def.vendors)) {
        const v = asObj(rawV);
        if (!v) continue;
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
          if (g && p > 0) {
            const prev = bids.get(g);
            if (prev === undefined || p > prev) bids.set(g, p);
          }
        }
      }
      ports.push({
        portId: id,
        venue: asStr(def.venue, id),
        location: asStr(def.location, id),
        asks,
        bids,
      });
    }
  }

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
    };
    const unitsLoaded = Math.max(
      1,
      Math.min(
        Math.floor(hull.holdMassKg / meta.massKg),
        Math.floor(hull.holdVolumeL / meta.volL),
      ),
    );

    let bestBuy: { port: PortMarket; price: number } | null = null;
    let bestSell: { port: PortMarket; price: number } | null = null;
    for (const p of ports) {
      const ask = p.asks.get(goodId);
      if (ask !== undefined && (!bestBuy || ask < bestBuy.price)) {
        bestBuy = { port: p, price: ask };
      }
      const bid = p.bids.get(goodId);
      if (bid !== undefined && (!bestSell || bid > bestSell.price)) {
        bestSell = { port: p, price: bid };
      }
    }
    if (!bestBuy || !bestSell) continue;

    const unitMargin = bestSell.price - bestBuy.price;
    if (unitMargin <= 0) continue;

    const isSamePortLoop = bestBuy.port.portId === bestSell.port.portId;
    const path = shortestRoute(adj, bestBuy.port.location, bestSell.port.location);
    const rawDays = isSamePortLoop ? 0.5 : (path?.days ?? 4);
    const effectiveDays = Number(
      Math.max(0.5, rawDays * hull.transitTimeFactor).toFixed(2),
    );
    const cumulativeHazard = Number((path?.hazard ?? 0).toFixed(1));
    const hopCount = path?.hops ?? (isSamePortLoop ? 0 : 1);

    const grossProfitCr = Math.round(unitsLoaded * unitMargin);
    const operatingCostCr = Math.round(effectiveDays * hull.dailyOperatingCostCr);
    const netProfitCr = grossProfitCr - operatingCostCr;
    const netProfitPerDayCr = Math.round(netProfitCr / Math.max(0.5, effectiveDays));
    const riskAdjustedPerDayCr = Math.round(
      netProfitPerDayCr / (1 + cumulativeHazard * 0.15),
    );

    legs.push({
      goodId,
      goodLabel: meta.label,
      buyPortId: bestBuy.port.portId,
      buyVenue: bestBuy.port.venue,
      sellPortId: bestSell.port.portId,
      sellVenue: bestSell.port.venue,
      askCr: bestBuy.price,
      bidCr: bestSell.price,
      unitsLoaded,
      hopCount,
      effectiveDays,
      cumulativeHazard,
      grossProfitCr,
      operatingCostCr,
      netProfitCr,
      netProfitPerDayCr,
      riskAdjustedPerDayCr,
      isSamePortLoop,
      isDominantOutlier: false,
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
  }

  return {
    hull,
    legs,
    medianNetPerDayCr,
    bestLeg: legs[0] ?? null,
    outlierCount,
    warnings,
  };
}
