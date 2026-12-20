// Pure DOM-free Solar Corridor orbital map projection, cross-port trade
// arbitrage spread matrix, and 4x4 mining site claim block heatmap calculators.
import type { JsonValue } from "../proto";
import { computeHoldStowage } from "./catalog-editor";
import {
  extractPortVendors,
  type SiteBlockDraft,
} from "./corridor-editor";
import type { GoodCatalogEntry } from "./store";

export interface CorridorMapNode {
  id: string;
  portId: string | null;
  label: string;
  body: string;
  orbitAu: number;
  isMiningSite: boolean;
  isHub: boolean;
  vendorCount: number;
  x: number;
  y: number;
}

export interface CorridorMapEdge {
  id: string;
  routeId: string;
  fromId: string;
  toId: string;
  durationDays: number;
  maxHazard: number;
  maxInterdiction: number;
  path: string;
  midX: number;
  midY: number;
}

export interface CorridorOrbitRing {
  label: string;
  au: number;
  radiusPx: number;
}

export interface CorridorMapLayout {
  nodes: CorridorMapNode[];
  edges: CorridorMapEdge[];
  rings: CorridorOrbitRing[];
  centerX: number;
  centerY: number;
  width: number;
  height: number;
}

export interface ArbitrageSpreadRow {
  goodId: string;
  goodLabel: string;
  buyPortId: string;
  buyVenue: string;
  askPriceCr: number;
  sellPortId: string;
  sellVenue: string;
  bidPriceCr: number;
  bidIntake: number;
  unitMarginCr: number;
  marginPct: number;
  holdCapacityUnits: number;
  holdShipLabel: "Dray" | "Dray-P";
  fullHoldProfitCr: number;
  routeDays: number | null;
  profitPerDayCr: number | null;
  isSamePortLoop: boolean;
}

export interface ClaimBlockHeat {
  id: string;
  tenure: string;
  workedPct: number;
  fillColor: string;
  borderColor: string;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

const DEFAULT_ORBIT_AU: Record<string, { au: number; deg: number }> = {
  mercury: { au: 0.39, deg: 210 },
  venus: { au: 0.72, deg: 145 },
  earth: { au: 1.0, deg: 40 },
  luna: { au: 1.02, deg: 52 },
  mars: { au: 1.52, deg: 115 },
  phobos: { au: 1.54, deg: 108 },
  deimos: { au: 1.56, deg: 124 },
  vesta: { au: 2.36, deg: 265 },
  ceres: { au: 2.77, deg: 325 },
  jupiter: { au: 5.2, deg: 200 },
  saturn: { au: 9.54, deg: 15 },
  titan: { au: 9.6, deg: 22 },
};

function logRadiusPx(au: number, maxRadius: number): number {
  const clamped = Math.max(0.25, Math.min(12, au));
  const norm = Math.log10(clamped / 0.25) / Math.log10(12 / 0.25);
  return Math.round(28 + norm * (maxRadius - 32));
}

/**
 * Project corridor locations, ports, and routes from `lane/ceres_phobos.json`
 * onto a heliocentric log-AU SVG orbital map.
 */
export function buildCorridorMapLayout(
  doc: JsonValue | null,
  width = 580,
  height = 280,
): CorridorMapLayout {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const centerX = Math.round(width / 2);
  const centerY = Math.round(height / 2);
  const maxR = Math.min(centerX, centerY) - 26;

  // Read heliocentric AU & phase from ephemeris body entries where present
  const bodyOrbits = new Map<string, { au: number; deg: number }>();
  for (const [k, v] of Object.entries(DEFAULT_ORBIT_AU)) {
    bodyOrbits.set(k, v);
  }
  for (const [id, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "body") continue;
    const def = asRecord(e.def);
    const au = Number(def.orbit_au ?? 0);
    const deg = Number(def.phase_deg_at_epoch ?? 0);
    if (au > 0) bodyOrbits.set(id, { au, deg });
  }

  // Map location -> body and port metadata
  const locMeta = new Map<string, { label: string; body: string; role: string }>();
  for (const [id, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "location") continue;
    const def = asRecord(e.def);
    locMeta.set(id, {
      label: String(def.label ?? id),
      body: String(def.body ?? def.parent ?? "ceres"),
      role: String(def.role ?? "place"),
    });
  }

  const portByLocation = new Map<
    string,
    { portId: string; venue: string; vendorCount: number; isSite: boolean }
  >();
  for (const [id, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "port") continue;
    const def = asRecord(e.def);
    const loc = String(def.location ?? id);
    const vendors = Array.isArray(def.vendors) ? def.vendors.length : 0;
    portByLocation.set(loc, {
      portId: id,
      venue: String(def.venue ?? id),
      vendorCount: vendors,
      isSite: Boolean(def.site),
    });
  }

  // Collect all unique locations referenced by ports or routes
  const locIds: string[] = [];
  for (const loc of portByLocation.keys()) {
    if (!locIds.includes(loc)) locIds.push(loc);
  }
  for (const [, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "route") continue;
    const def = asRecord(e.def);
    const from = String(def.from ?? def.origin ?? "");
    const to = String(def.to ?? def.destination ?? "");
    if (from && !locIds.includes(from)) locIds.push(from);
    if (to && !locIds.includes(to)) locIds.push(to);
  }

  // Group locations sharing the same parent body to fan them cleanly without overlap
  const siblingCountByBody = new Map<string, number>();
  const nodes: CorridorMapNode[] = [];
  const nodeByLoc = new Map<string, CorridorMapNode>();

  for (const locId of locIds) {
    const lm = locMeta.get(locId);
    const pm = portByLocation.get(locId);
    const body = lm?.body ?? (locId.includes("ceres") || pm?.isSite ? "ceres" : locId.includes("stickney") ? "phobos" : "mars");
    const orbit = bodyOrbits.get(body) ?? { au: 2.77, deg: 325 };
    const sibIdx = siblingCountByBody.get(body) ?? 0;
    siblingCountByBody.set(body, sibIdx + 1);

    const spreadDeg = sibIdx === 0 ? 0 : (sibIdx % 2 === 1 ? 1 : -1) * Math.ceil(sibIdx / 2) * 14;
    const rad = ((orbit.deg + spreadDeg) * Math.PI) / 180;
    const baseR = logRadiusPx(orbit.au, maxR);
    const r = pm?.isSite ? Math.min(maxR + 10, baseR + 14 + (sibIdx % 2) * 10) : baseR;
    const x = Math.round(centerX + Math.cos(rad) * r * 1.48);
    const y = Math.round(centerY + Math.sin(rad) * r * 0.88);

    const node: CorridorMapNode = {
      id: locId,
      portId: pm?.portId ?? null,
      label: pm?.venue ?? lm?.label ?? locId,
      body,
      orbitAu: Number(orbit.au.toFixed(2)),
      isMiningSite: Boolean(pm?.isSite),
      isHub: Boolean(pm && !pm.isSite),
      vendorCount: pm?.vendorCount ?? 0,
      x: Math.max(24, Math.min(width - 24, x)),
      y: Math.max(20, Math.min(height - 20, y)),
    };
    nodes.push(node);
    nodeByLoc.set(locId, node);
  }

  const edges: CorridorMapEdge[] = [];
  const seenPairs = new Set<string>();
  let idx = 0;
  for (const [routeId, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "route") continue;
    const def = asRecord(e.def);
    const fromId = String(def.from ?? def.origin ?? "");
    const toId = String(def.to ?? def.destination ?? "");
    const fromNode = nodeByLoc.get(fromId);
    const toNode = nodeByLoc.get(toId);
    if (!fromNode || !toNode) continue;

    const legs = Array.isArray(def.legs) ? def.legs : [];
    let durS = Number(def.duration_seconds ?? 0);
    let maxHazard = 0;
    let maxInterdiction = 0;
    if (legs.length > 0) {
      let sumS = 0;
      for (const l of legs) {
        const lr = asRecord(l);
        sumS += Number(lr.base_s ?? 0);
        maxHazard = Math.max(maxHazard, Number(lr.hazard ?? 0));
        maxInterdiction = Math.max(maxInterdiction, Number(lr.interdiction ?? 0));
      }
      if (durS <= 0) durS = sumS;
    }

    const pairKey = [fromId, toId].sort().join("|");
    const bendSign = seenPairs.has(pairKey) ? -1 : 1;
    seenPairs.add(pairKey);

    const mx = (fromNode.x + toNode.x) / 2;
    const my = (fromNode.y + toNode.y) / 2;
    const dx = toNode.x - fromNode.x;
    const dy = toNode.y - fromNode.y;
    const dist = Math.max(1, Math.hypot(dx, dy));
    const offset = Math.min(26, dist * 0.16) * bendSign;
    const cx = Math.round(mx - (dy / dist) * offset);
    const cy = Math.round(my + (dx / dist) * offset);

    edges.push({
      id: `route_${idx++}`,
      routeId,
      fromId,
      toId,
      durationDays: Number((durS / 86400).toFixed(1)),
      maxHazard,
      maxInterdiction,
      path: `M ${fromNode.x} ${fromNode.y} Q ${cx} ${cy} ${toNode.x} ${toNode.y}`,
      midX: cx,
      midY: cy,
    });
  }

  const rings: CorridorOrbitRing[] = [
    { label: "1.0 AU (Luna)", au: 1.0, radiusPx: logRadiusPx(1.0, maxR) },
    { label: "1.5 AU (Mars)", au: 1.52, radiusPx: logRadiusPx(1.52, maxR) },
    { label: "2.8 AU (Ceres)", au: 2.77, radiusPx: logRadiusPx(2.77, maxR) },
    { label: "9.5 AU (Titan)", au: 9.54, radiusPx: logRadiusPx(9.54, maxR) },
  ];

  return { nodes, edges, rings, centerX, centerY, width, height };
}

/**
 * Scan all ports and vendors in `lane/ceres_phobos.json` to compute the live
 * cross-port trade arbitrage spread matrix, full Dray / Dray-P hold profit,
 * profit per IC day, and same-port arbitrage loop warnings.
 */
export function computeCorridorArbitrage(
  doc: JsonValue | null,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
): ArbitrageSpreadRow[] {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const goodsById = new Map<string, GoodCatalogEntry>();
  for (const g of goodsCatalog) goodsById.set(g.id, g);

  // Build place->body & body ephemeris lookup so inter-body routes compute real sky flip-burn days
  // (matching `crates/tacsim/src/port/passage.rs:824-835`: `base_s` is used only for same-body hops).
  const bodyByLoc = new Map<string, string>();
  const bodyOrbits = new Map<string, { orbitAu: number; phaseDeg: number; parent: string }>();
  for (const [id, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    const def = asRecord(e.def);
    if (e.kind === "place" || e.kind === "location") {
      const b = String(def.body ?? "").trim();
      if (b) bodyByLoc.set(id, b);
    } else if (e.kind === "body") {
      const orbitUau = Number(def.orbit_uau ?? 0);
      const orbitAu = orbitUau > 0 ? orbitUau / 1_000_000 : Number(def.orbit_au ?? 0);
      const phaseMdeg = Number(def.phase_mdeg ?? Number.NaN);
      const phaseDeg = Number.isFinite(phaseMdeg) ? phaseMdeg / 1000 : Number(def.phase_deg_at_epoch ?? 0);
      const parent = String(def.parent ?? "").trim();
      if (orbitAu > 0) bodyOrbits.set(id, { orbitAu, phaseDeg, parent });
    }
  }
  const bodyPosAu = (bodyId: string): [number, number] | null => {
    const b = bodyOrbits.get(bodyId);
    if (!b) return null;
    const rad = (b.phaseDeg * Math.PI) / 180;
    let x = b.orbitAu * Math.cos(rad);
    let y = b.orbitAu * Math.sin(rad);
    if (b.parent && bodyOrbits.has(b.parent)) {
      const p = bodyOrbits.get(b.parent)!;
      const pRad = (p.phaseDeg * Math.PI) / 180;
      x += p.orbitAu * Math.cos(pRad);
      y += p.orbitAu * Math.sin(pRad);
    }
    return [x, y];
  };
  const skyFlipDays = (fromBody: string, toBody: string): number | null => {
    const p1 = bodyPosAu(fromBody);
    const p2 = bodyPosAu(toBody);
    if (!p1 || !p2) return null;
    const distM = Math.max(1e6, Math.hypot(p2[0] - p1[0], p2[1] - p1[1]) * 149_597_870_700);
    // Dray flip-burn at 1000 mg (1.0 g = 9.80665 m/s^2): t = 2 * sqrt(d / a)
    return (2 * Math.sqrt(distM / 9.80665)) / 86400;
  };

  // Build route travel-day lookup by location pair
  const routeDaysByLocPair = new Map<string, number>();
  const locByPortId = new Map<string, string>();

  for (const [id, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    const def = asRecord(e.def);
    if (e.kind === "port") {
      locByPortId.set(id, String(def.location ?? id));
    } else if (e.kind === "route") {
      const from = String(def.from ?? def.origin ?? "");
      const to = String(def.to ?? def.destination ?? "");
      const legs = Array.isArray(def.legs) ? def.legs : [];
      let totalDays = 0;
      if (legs.length > 0) {
        let curLoc = from;
        for (const rawLeg of legs) {
          const leg = asRecord(rawLeg);
          const nextLoc = String(leg.to ?? "");
          const b1 = bodyByLoc.get(curLoc) ?? "";
          const b2 = bodyByLoc.get(nextLoc) ?? "";
          if (b1 && b2 && b1 !== b2) {
            const skyD = skyFlipDays(b1, b2);
            totalDays += skyD !== null ? skyD : Number(leg.base_s ?? 0) / 86400;
          } else {
            totalDays += Number(leg.base_s ?? 0) / 86400;
          }
          if (nextLoc) curLoc = nextLoc;
        }
      } else {
        const durS = Number(def.duration_seconds ?? 0);
        const b1 = bodyByLoc.get(from) ?? "";
        const b2 = bodyByLoc.get(to) ?? "";
        if (b1 && b2 && b1 !== b2) {
          const skyD = skyFlipDays(b1, b2);
          totalDays = skyD !== null ? skyD : durS / 86400;
        } else {
          totalDays = durS / 86400;
        }
      }
      if (from && to && totalDays > 0) {
        const key = `${from}->${to}`;
        const prev = routeDaysByLocPair.get(key);
        if (prev === undefined || totalDays < prev) routeDaysByLocPair.set(key, totalDays);
      }
    }
  }

  interface Quote {
    portId: string;
    venue: string;
    priceCr: number;
    intake: number;
  }

  const asksByGood = new Map<string, Quote[]>();
  const bidsByGood = new Map<string, Quote[]>();

  for (const [portId, raw] of Object.entries(entries)) {
    const e = asRecord(raw);
    if (e.kind !== "port") continue;
    const def = asRecord(e.def);
    const venue = String(def.venue ?? portId);
    const vendors = extractPortVendors(def);
    for (const v of vendors) {
      for (const a of v.asks) {
        if (!a.good || a.price_major <= 0) continue;
        const list = asksByGood.get(a.good) ?? [];
        list.push({ portId, venue, priceCr: a.price_major, intake: 0 });
        asksByGood.set(a.good, list);
      }
      for (const b of v.bids) {
        if (!b.good || b.price_major <= 0) continue;
        const list = bidsByGood.get(b.good) ?? [];
        list.push({ portId, venue, priceCr: b.price_major, intake: b.intake });
        bidsByGood.set(b.good, list);
      }
    }
  }

  const rows: ArbitrageSpreadRow[] = [];
  for (const [goodId, asks] of asksByGood.entries()) {
    const bids = bidsByGood.get(goodId);
    if (!bids || bids.length === 0) continue;

    // Lowest ask (best buy) and highest bid (best sell, preferring higher intake on ties)
    const bestBuy = asks.reduce((a, b) =>
      b.priceCr < a.priceCr || (b.priceCr === a.priceCr && b.portId.localeCompare(a.portId) < 0)
        ? b
        : a,
    );
    const bestSell = bids.reduce((a, b) =>
      b.priceCr > a.priceCr ||
      (b.priceCr === a.priceCr &&
        (b.intake > a.intake || (b.intake === a.intake && b.portId.localeCompare(a.portId) < 0)))
        ? b
        : a,
    );
    const unitMarginCr = Number((bestSell.priceCr - bestBuy.priceCr).toFixed(2));
    const marginPct =
      bestBuy.priceCr > 0
        ? Number(((unitMarginCr / bestBuy.priceCr) * 100).toFixed(1))
        : 0;

    const gMeta = goodsById.get(goodId);
    const massKg = gMeta?.measures?.["si.mass_kg"] ?? 1000;
    const volL = gMeta?.measures?.["si.volume_l"] ?? 1000;
    const stow = gMeta?.stowage ?? "stow.bulk";
    const hold = computeHoldStowage(massKg, volL, stow);
    const useDrayP = hold.drayMaxUnits === 0 && hold.drayPMaxUnits > 0;
    const capUnits = useDrayP ? hold.drayPMaxUnits : Math.max(1, hold.drayMaxUnits);
    // B-133: cap saleable load by destination bid intake when intake is declared.
    const tradeableUnits = bestSell.intake > 0 ? Math.min(capUnits, bestSell.intake) : capUnits;
    const fullHoldProfitCr = Math.round(unitMarginCr * tradeableUnits);

    const buyLoc = locByPortId.get(bestBuy.portId) ?? bestBuy.portId;
    const sellLoc = locByPortId.get(bestSell.portId) ?? bestSell.portId;
    const rawDays =
      routeDaysByLocPair.get(`${buyLoc}->${sellLoc}`) ??
      routeDaysByLocPair.get(`${sellLoc}->${buyLoc}`) ??
      null;
    const routeDays = rawDays !== null ? Number(rawDays.toFixed(1)) : null;
    const profitPerDayCr =
      routeDays !== null && routeDays > 0
        ? Math.round(fullHoldProfitCr / routeDays)
        : null;

    rows.push({
      goodId,
      goodLabel: gMeta?.label ?? goodId,
      buyPortId: bestBuy.portId,
      buyVenue: bestBuy.venue,
      askPriceCr: bestBuy.priceCr,
      sellPortId: bestSell.portId,
      sellVenue: bestSell.venue,
      bidPriceCr: bestSell.priceCr,
      bidIntake: bestSell.intake,
      unitMarginCr,
      marginPct,
      holdCapacityUnits: capUnits,
      holdShipLabel: useDrayP ? "Dray-P" : "Dray",
      fullHoldProfitCr,
      routeDays,
      profitPerDayCr,
      isSamePortLoop: bestBuy.portId === bestSell.portId && unitMarginCr > 0,
    });
  }

  return rows.sort(
    (a, b) => b.fullHoldProfitCr - a.fullHoldProfitCr || a.goodId.localeCompare(b.goodId),
  );
}

/** Map a mining site claim block (A–P) to heatmap display colors and depletion %. */
export function computeClaimBlockHeat(block: SiteBlockDraft): ClaimBlockHeat {
  const workedPct = Math.max(0, Math.min(100, Math.round(block.worked_permille / 10)));
  if (block.tenure === "held") {
    return {
      id: block.id,
      tenure: block.tenure,
      workedPct,
      fillColor: "rgba(210, 153, 34, 0.22)",
      borderColor: "#d29922",
    };
  }
  if (block.tenure === "commons") {
    return {
      id: block.id,
      tenure: block.tenure,
      workedPct,
      fillColor: "rgba(56, 139, 253, 0.20)",
      borderColor: "#58a6ff",
    };
  }
  return {
    id: block.id,
    tenure: block.tenure || "open",
    workedPct,
    fillColor: "rgba(63, 185, 80, 0.16)",
    borderColor: "#3fb950",
  };
}

export type CorridorArbitrageFindingCode =
  | "INTRA_PORT_ARBITRAGE_LOOP"
  | "NON_POSITIVE_PRICE"
  | "RUNAWAY_MARGIN_SPREAD"
  | "ZERO_INTAKE_BID"
  | "INVERTED_CORRIDOR_SPREAD"
  | "NO_PROFITABLE_TRADE_LANES"
  | "LOCKED_MINING_SITE"
  | "DEPLETED_MINING_SITE";

export interface CorridorArbitrageStabilityOptions {
  maxMarginPct?: number;
  minSpreadReservePct?: number;
  maxDepletionPermille?: number;
  defaultBidIntake?: number;
}

export interface CorridorArbitrageStabilityFinding {
  code: CorridorArbitrageFindingCode;
  severity: "error" | "warn";
  autoFixable: boolean;
  portId: string;
  goodId: string;
  message: string;
}

export interface CorridorArbitrageStabilityReport {
  portCount: number;
  commercialPortCount: number;
  miningSiteCount: number;
  pricedCommodityCount: number;
  profitableCommodityCount: number;
  intraPortLoopCount: number;
  runawaySpreadCount: number;
  invertedSpreadCount: number;
  zeroIntakeBidCount: number;
  nonPositivePriceCount: number;
  lockedMiningSiteCount: number;
  depletedMiningSiteCount: number;
  maxMarginPctObserved: number;
  totalPositiveHoldProfitCr: number;
  topGoodId: string | null;
  topProfitSharePct: number;
  errorCount: number;
  warnCount: number;
  autoFixableCount: number;
  score: number;
  grade: "A" | "B" | "C" | "D" | "F";
  ready: boolean;
  findings: CorridorArbitrageStabilityFinding[];
  summary: string;
}

export interface CorridorArbitrageStabilizeResult {
  doc: JsonValue;
  changed: boolean;
  fixesApplied: number;
  adjustedPrices: number;
  seededIntakes: number;
  repairedMiningBlocks: number;
  actions: string[];
  beforeReport: CorridorArbitrageStabilityReport;
  afterReport: CorridorArbitrageStabilityReport;
}

const CLAIM_BLOCK_LETTERS = [
  "A", "B", "C", "D", "E", "F", "G", "H",
  "I", "J", "K", "L", "M", "N", "O", "P",
] as const;

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function resolveStabilityOptions(
  options?: CorridorArbitrageStabilityOptions,
): Required<CorridorArbitrageStabilityOptions> {
  const maxMarginPct =
    options?.maxMarginPct !== undefined && Number.isFinite(options.maxMarginPct)
      ? Math.max(10, Math.min(1000, Math.round(options.maxMarginPct)))
      : 250;
  const minSpreadReservePct =
    options?.minSpreadReservePct !== undefined && Number.isFinite(options.minSpreadReservePct)
      ? Math.max(1, Math.min(50, Math.round(options.minSpreadReservePct)))
      : 5;
  const maxDepletionPermille =
    options?.maxDepletionPermille !== undefined && Number.isFinite(options.maxDepletionPermille)
      ? Math.max(100, Math.min(1000, Math.round(options.maxDepletionPermille)))
      : 800;
  const defaultBidIntake =
    options?.defaultBidIntake !== undefined && Number.isFinite(options.defaultBidIntake)
      ? Math.max(1, Math.round(options.defaultBidIntake))
      : 100;
  return { maxMarginPct, minSpreadReservePct, maxDepletionPermille, defaultBidIntake };
}

function gradeFromScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

/**
 * Audit a Solar Corridor pack for market arbitrage exploits (including hidden
 * same-port vendor loops), runaway cross-port spreads, inverted trade margins,
 * non-positive quotes, zero-intake dead bids, and locked/depleted mining sites.
 */
export function auditCorridorArbitrageStability(
  doc: JsonValue | null,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
  options?: CorridorArbitrageStabilityOptions,
): CorridorArbitrageStabilityReport {
  const opts = resolveStabilityOptions(options);
  const root = asRecord(doc);
  const entries = asRecord(root.entries);
  const portIds = Object.keys(entries)
    .filter((id) => asRecord(entries[id]).kind === "port")
    .sort(cmpOrdinal);

  let portCount = 0;
  let commercialPortCount = 0;
  let miningSiteCount = 0;
  let intraPortLoopCount = 0;
  let zeroIntakeBidCount = 0;
  let nonPositivePriceCount = 0;
  let lockedMiningSiteCount = 0;
  let depletedMiningSiteCount = 0;
  const findings: CorridorArbitrageStabilityFinding[] = [];

  for (const portId of portIds) {
    const entry = asRecord(entries[portId]);
    const def = asRecord(entry.def);
    portCount++;

    const rawSite = def.site;
    const isSite = Boolean(rawSite && typeof rawSite === "object" && !Array.isArray(rawSite));
    if (isSite) {
      miningSiteCount++;
      const site = asRecord(rawSite);
      const tenureObj = asRecord(site.tenure);
      const defTenure = String(tenureObj.default ?? "open") || "open";
      const blocksObj = asRecord(site.blocks);
      let openOrCommons = 0;
      let sumWorked = 0;
      for (const letter of CLAIM_BLOCK_LETTERS) {
        const blk = asRecord(blocksObj[letter]);
        const tenure = String(blk.tenure ?? defTenure) || defTenure;
        if (tenure !== "held") openOrCommons++;
        const rawW = Number(blk.worked_permille ?? 0);
        const w = Number.isFinite(rawW) ? Math.max(0, Math.min(1000, Math.round(rawW))) : 0;
        sumWorked += w;
      }
      const avgWorked = Math.round(sumWorked / CLAIM_BLOCK_LETTERS.length);
      if (openOrCommons === 0) {
        lockedMiningSiteCount++;
        findings.push({
          code: "LOCKED_MINING_SITE",
          severity: "error",
          autoFixable: true,
          portId,
          goodId: "",
          message: `Mining site '${portId}' has all 16 claim blocks held and zero open or commons blocks.`,
        });
      }
      if (avgWorked >= opts.maxDepletionPermille) {
        depletedMiningSiteCount++;
        findings.push({
          code: "DEPLETED_MINING_SITE",
          severity: "warn",
          autoFixable: true,
          portId,
          goodId: "",
          message: `Mining site '${portId}' average depletion is ${avgWorked} permille (ceiling ${opts.maxDepletionPermille}).`,
        });
      }
    }

    const vendors = Array.isArray(def.vendors) ? def.vendors : [];
    if (!isSite && vendors.length > 0) commercialPortCount++;

    const localMinAsk = new Map<string, number>();
    const localMaxBid = new Map<string, number>();

    for (const rawVendor of vendors) {
      const vendor = asRecord(rawVendor);
      const asks = Array.isArray(vendor.asks) ? vendor.asks : [];
      for (const rawAsk of asks) {
        const ask = asRecord(rawAsk);
        const good = String(ask.good ?? "").trim();
        if (!good) continue;
        const price = Number(ask.price_major ?? 0);
        if (!Number.isFinite(price) || price <= 0) {
          nonPositivePriceCount++;
          findings.push({
            code: "NON_POSITIVE_PRICE",
            severity: "error",
            autoFixable: true,
            portId,
            goodId: good,
            message: `Vendor ask for '${good}' at '${portId}' has non-positive price (${Number.isFinite(price) ? price : 0} cr).`,
          });
        } else {
          const prev = localMinAsk.get(good);
          if (prev === undefined || price < prev) localMinAsk.set(good, price);
        }
      }

      const bids = Array.isArray(vendor.bids) ? vendor.bids : [];
      for (const rawBid of bids) {
        const bid = asRecord(rawBid);
        const good = String(bid.good ?? "").trim();
        if (!good) continue;
        const price = Number(bid.price_major ?? 0);
        const intake = Number(bid.intake ?? 0);
        if (!Number.isFinite(price) || price <= 0) {
          nonPositivePriceCount++;
          findings.push({
            code: "NON_POSITIVE_PRICE",
            severity: "error",
            autoFixable: true,
            portId,
            goodId: good,
            message: `Vendor bid for '${good}' at '${portId}' has non-positive price (${Number.isFinite(price) ? price : 0} cr).`,
          });
        } else {
          const prev = localMaxBid.get(good);
          if (prev === undefined || price > prev) localMaxBid.set(good, price);
        }
        if (!Number.isFinite(intake) || intake <= 0) {
          zeroIntakeBidCount++;
          findings.push({
            code: "ZERO_INTAKE_BID",
            severity: "warn",
            autoFixable: true,
            portId,
            goodId: good,
            message: `Vendor bid for '${good}' at '${portId}' has non-positive intake (${Number.isFinite(intake) ? intake : 0}).`,
          });
        }
      }
    }

    const localGoods = [...localMinAsk.keys()].sort(cmpOrdinal);
    for (const good of localGoods) {
      const minAsk = localMinAsk.get(good)!;
      const maxBid = localMaxBid.get(good);
      if (maxBid !== undefined && maxBid > minAsk) {
        intraPortLoopCount++;
        findings.push({
          code: "INTRA_PORT_ARBITRAGE_LOOP",
          severity: "error",
          autoFixable: true,
          portId,
          goodId: good,
          message: `Same-port arbitrage loop at '${portId}' for '${good}': local ask ${minAsk} cr < local bid ${maxBid} cr.`,
        });
      }
    }
  }

  const rows = computeCorridorArbitrage(doc, goodsCatalog);
  const pricedCommodityCount = rows.length;
  let profitableCommodityCount = 0;
  let runawaySpreadCount = 0;
  let invertedSpreadCount = 0;
  let maxMarginPctObserved = 0;
  let totalPositiveHoldProfitCr = 0;
  let topGoodId: string | null = null;
  let topGoodProfit = -1;

  for (const row of rows) {
    if (row.marginPct > maxMarginPctObserved) maxMarginPctObserved = row.marginPct;
    if (row.unitMarginCr > 0 && !row.isSamePortLoop) {
      profitableCommodityCount++;
      const posProfit = Math.max(0, row.fullHoldProfitCr);
      totalPositiveHoldProfitCr += posProfit;
      if (
        posProfit > topGoodProfit ||
        (posProfit === topGoodProfit &&
          topGoodId !== null &&
          cmpOrdinal(row.goodId, topGoodId) < 0)
      ) {
        topGoodProfit = posProfit;
        topGoodId = row.goodId;
      }
    }
    if (row.marginPct > opts.maxMarginPct) {
      runawaySpreadCount++;
      findings.push({
        code: "RUNAWAY_MARGIN_SPREAD",
        severity: "warn",
        autoFixable: true,
        portId: row.sellPortId,
        goodId: row.goodId,
        message: `Runaway margin on '${row.goodId}' (${row.buyPortId} ${row.askPriceCr} cr -> ${row.sellPortId} ${row.bidPriceCr} cr, ${row.marginPct}% > ${opts.maxMarginPct}% cap).`,
      });
    }
    if (row.unitMarginCr <= 0) {
      invertedSpreadCount++;
      findings.push({
        code: "INVERTED_CORRIDOR_SPREAD",
        severity: "warn",
        autoFixable: false,
        portId: row.sellPortId,
        goodId: row.goodId,
        message: `Non-profitable corridor spread on '${row.goodId}' (${row.buyPortId} ${row.askPriceCr} cr -> ${row.sellPortId} ${row.bidPriceCr} cr, ${row.marginPct}%).`,
      });
    }
  }

  if (commercialPortCount >= 2 && profitableCommodityCount === 0) {
    findings.push({
      code: "NO_PROFITABLE_TRADE_LANES",
      severity: "error",
      autoFixable: false,
      portId: "",
      goodId: "",
      message: `Corridor has ${commercialPortCount} commercial ports but zero profitable cross-port commodities.`,
    });
  }

  findings.sort((a, b) => {
    const sa = a.severity === "error" ? 0 : 1;
    const sb = b.severity === "error" ? 0 : 1;
    if (sa !== sb) return sa - sb;
    const cc = cmpOrdinal(a.code, b.code);
    if (cc !== 0) return cc;
    const pc = cmpOrdinal(a.portId, b.portId);
    if (pc !== 0) return pc;
    return cmpOrdinal(a.goodId, b.goodId);
  });

  let errorCount = 0;
  let warnCount = 0;
  let autoFixableCount = 0;
  let penalty = 0;
  for (const f of findings) {
    if (f.severity === "error") errorCount++;
    else warnCount++;
    if (f.autoFixable) autoFixableCount++;
    if (f.code === "INTRA_PORT_ARBITRAGE_LOOP") penalty += 22;
    else if (f.code === "NON_POSITIVE_PRICE") penalty += 18;
    else if (f.code === "NO_PROFITABLE_TRADE_LANES") penalty += 30;
    else if (f.code === "LOCKED_MINING_SITE") penalty += 15;
    else if (f.code === "RUNAWAY_MARGIN_SPREAD") penalty += 8;
    else if (f.code === "ZERO_INTAKE_BID") penalty += 6;
    else if (f.code === "DEPLETED_MINING_SITE") penalty += 7;
    else if (f.code === "INVERTED_CORRIDOR_SPREAD") penalty += 3;
  }

  const score = Math.max(0, 100 - Math.min(100, penalty));
  const grade = gradeFromScore(score);
  const ready = errorCount === 0;
  const topProfitSharePct =
    totalPositiveHoldProfitCr > 0 && topGoodProfit > 0
      ? Math.round((topGoodProfit / totalPositiveHoldProfitCr) * 1000) / 10
      : 0;
  const summary = `Grade ${grade} (${score}%): ${profitableCommodityCount}/${pricedCommodityCount} profitable goods, ${intraPortLoopCount} same-port loops, ${runawaySpreadCount} runaway spreads (${errorCount} errors, ${warnCount} warnings)`;

  return {
    portCount,
    commercialPortCount,
    miningSiteCount,
    pricedCommodityCount,
    profitableCommodityCount,
    intraPortLoopCount,
    runawaySpreadCount,
    invertedSpreadCount,
    zeroIntakeBidCount,
    nonPositivePriceCount,
    lockedMiningSiteCount,
    depletedMiningSiteCount,
    maxMarginPctObserved,
    totalPositiveHoldProfitCr,
    topGoodId,
    topProfitSharePct,
    errorCount,
    warnCount,
    autoFixableCount,
    score,
    grade,
    ready,
    findings,
    summary,
  };
}

/**
 * 1-click strictly idempotent Solar Corridor market stabilizer: repairs
 * non-positive quotes, seeds missing bid intakes, closes intra-port arbitrage
 * loops, clamps runaway cross-port spreads to `maxMarginPct`, and reopens or
 * rejuvenates locked/depleted mining sites.
 */
export function stabilizeCorridorArbitrage(
  doc: JsonValue,
  goodsCatalog: readonly GoodCatalogEntry[] = [],
  options?: CorridorArbitrageStabilityOptions,
): CorridorArbitrageStabilizeResult {
  const opts = resolveStabilityOptions(options);
  const beforeReport = auditCorridorArbitrageStability(doc, goodsCatalog, opts);
  const cloned = JSON.parse(JSON.stringify(doc)) as JsonValue;
  const root = asRecord(cloned);
  const entries = asRecord(root.entries);
  const portIds = Object.keys(entries)
    .filter((id) => asRecord(entries[id]).kind === "port")
    .sort(cmpOrdinal);

  let adjustedPrices = 0;
  let seededIntakes = 0;
  let repairedMiningBlocks = 0;
  const actions: string[] = [];

  // Pass 1 & Pass 2: Repair non-positive prices (ask -> 10, bid -> 9) and zero-intake bids
  for (const portId of portIds) {
    const def = asRecord(asRecord(entries[portId]).def);
    const vendors = Array.isArray(def.vendors) ? def.vendors : [];
    for (const rawVendor of vendors) {
      const vendor = asRecord(rawVendor);
      const asks = Array.isArray(vendor.asks) ? vendor.asks : [];
      for (const rawAsk of asks) {
        const ask = asRecord(rawAsk);
        const good = String(ask.good ?? "").trim();
        if (!good) continue;
        const price = Number(ask.price_major ?? 0);
        if (!Number.isFinite(price) || price <= 0) {
          ask.price_major = 10;
          adjustedPrices++;
          actions.push(`Raised non-positive ask for '${good}' at '${portId}' to 10 cr.`);
        }
      }
      const bids = Array.isArray(vendor.bids) ? vendor.bids : [];
      for (const rawBid of bids) {
        const bid = asRecord(rawBid);
        const good = String(bid.good ?? "").trim();
        if (!good) continue;
        const price = Number(bid.price_major ?? 0);
        if (!Number.isFinite(price) || price <= 0) {
          bid.price_major = 9;
          adjustedPrices++;
          actions.push(`Raised non-positive bid for '${good}' at '${portId}' to 9 cr.`);
        }
        const intake = Number(bid.intake ?? 0);
        if (!Number.isFinite(intake) || intake <= 0) {
          bid.intake = opts.defaultBidIntake;
          seededIntakes++;
          actions.push(`Seeded bid intake for '${good}' at '${portId}' to ${opts.defaultBidIntake}.`);
        }
      }
    }
  }

  // Pass 3: Close intra-port arbitrage loops (bid > local min ask)
  for (const portId of portIds) {
    const def = asRecord(asRecord(entries[portId]).def);
    const vendors = Array.isArray(def.vendors) ? def.vendors : [];
    const localMinAsk = new Map<string, number>();
    for (const rawVendor of vendors) {
      const asks = Array.isArray(asRecord(rawVendor).asks) ? (asRecord(rawVendor).asks as unknown[]) : [];
      for (const rawAsk of asks) {
        const ask = asRecord(rawAsk);
        const good = String(ask.good ?? "").trim();
        const price = Number(ask.price_major ?? 0);
        if (!good || !Number.isFinite(price) || price <= 0) continue;
        const prev = localMinAsk.get(good);
        if (prev === undefined || price < prev) localMinAsk.set(good, price);
      }
    }

    const sortedGoods = [...localMinAsk.keys()].sort(cmpOrdinal);
    for (const good of sortedGoods) {
      let minAsk = localMinAsk.get(good)!;
      let hasLoop = false;
      for (const rawVendor of vendors) {
        const bids = Array.isArray(asRecord(rawVendor).bids) ? (asRecord(rawVendor).bids as unknown[]) : [];
        for (const rawBid of bids) {
          const bid = asRecord(rawBid);
          if (String(bid.good ?? "").trim() === good && Number(bid.price_major ?? 0) > minAsk) {
            hasLoop = true;
            break;
          }
        }
        if (hasLoop) break;
      }
      if (!hasLoop) continue;

      let safeBid: number;
      if (minAsk <= 1) {
        for (const rawVendor of vendors) {
          const asks = Array.isArray(asRecord(rawVendor).asks) ? (asRecord(rawVendor).asks as unknown[]) : [];
          for (const rawAsk of asks) {
            const ask = asRecord(rawAsk);
            if (String(ask.good ?? "").trim() === good && Number(ask.price_major ?? 0) <= 1) {
              ask.price_major = 2;
              adjustedPrices++;
            }
          }
        }
        minAsk = 2;
        safeBid = 1;
      } else {
        safeBid = Math.max(
          1,
          Math.floor((minAsk * (100 - opts.minSpreadReservePct) + 1e-9) / 100),
        );
        if (safeBid >= minAsk) safeBid = Math.max(1, Math.floor(minAsk) - 1);
      }

      for (const rawVendor of vendors) {
        const bids = Array.isArray(asRecord(rawVendor).bids) ? (asRecord(rawVendor).bids as unknown[]) : [];
        for (const rawBid of bids) {
          const bid = asRecord(rawBid);
          if (String(bid.good ?? "").trim() === good && Number(bid.price_major ?? 0) > safeBid) {
            bid.price_major = safeBid;
            adjustedPrices++;
            actions.push(
              `Closed intra-port loop on '${good}' at '${portId}': capped local bid to ${safeBid} cr (ask ${minAsk} cr).`,
            );
          }
        }
      }
    }
  }

  // Pass 4: Clamp runaway cross-port spreads to maxMarginPct over lowest global ask
  const globalMinAsk = new Map<string, number>();
  for (const portId of portIds) {
    const def = asRecord(asRecord(entries[portId]).def);
    const vendors = Array.isArray(def.vendors) ? def.vendors : [];
    for (const rawVendor of vendors) {
      const asks = Array.isArray(asRecord(rawVendor).asks) ? (asRecord(rawVendor).asks as unknown[]) : [];
      for (const rawAsk of asks) {
        const ask = asRecord(rawAsk);
        const good = String(ask.good ?? "").trim();
        const price = Number(ask.price_major ?? 0);
        if (!good || !Number.isFinite(price) || price <= 0) continue;
        const prev = globalMinAsk.get(good);
        if (prev === undefined || price < prev) globalMinAsk.set(good, price);
      }
    }
  }

  const allAskGoods = [...globalMinAsk.keys()].sort(cmpOrdinal);
  for (const good of allAskGoods) {
    const minAsk = globalMinAsk.get(good)!;
    const capBid = Math.max(
      1,
      Math.floor((minAsk * (100 + opts.maxMarginPct) + 1e-9) / 100),
    );
    for (const portId of portIds) {
      const def = asRecord(asRecord(entries[portId]).def);
      const vendors = Array.isArray(def.vendors) ? def.vendors : [];
      for (const rawVendor of vendors) {
        const bids = Array.isArray(asRecord(rawVendor).bids) ? (asRecord(rawVendor).bids as unknown[]) : [];
        for (const rawBid of bids) {
          const bid = asRecord(rawBid);
          if (String(bid.good ?? "").trim() === good && Number(bid.price_major ?? 0) > capBid) {
            bid.price_major = capBid;
            adjustedPrices++;
            actions.push(
              `Clamped runaway spread on '${good}' at '${portId}': capped bid to ${capBid} cr (${opts.maxMarginPct}% ceiling over ${minAsk} cr ask).`,
            );
          }
        }
      }
    }
  }

  // Pass 5: Reopen locked mining sites & rejuvenate over-depleted sites
  for (const portId of portIds) {
    const def = asRecord(asRecord(entries[portId]).def);
    const rawSite = def.site;
    if (!rawSite || typeof rawSite !== "object" || Array.isArray(rawSite)) continue;
    const site = asRecord(rawSite);
    const tenureObj = asRecord(site.tenure);
    const defTenure = String(tenureObj.default ?? "open") || "open";
    const blocksObj =
      site.blocks && typeof site.blocks === "object" && !Array.isArray(site.blocks)
        ? (site.blocks as Record<string, unknown>)
        : {};

    let openOrCommons = 0;
    let sumWorked = 0;
    for (const letter of CLAIM_BLOCK_LETTERS) {
      const blk = asRecord(blocksObj[letter]);
      const tenure = String(blk.tenure ?? defTenure) || defTenure;
      if (tenure !== "held") openOrCommons++;
      const rawW = Number(blk.worked_permille ?? 0);
      sumWorked += Number.isFinite(rawW) ? Math.max(0, Math.min(1000, Math.round(rawW))) : 0;
    }
    const avgWorked = Math.round(sumWorked / CLAIM_BLOCK_LETTERS.length);

    if (openOrCommons === 0) {
      site.blocks = blocksObj;
      for (const letter of ["A", "B", "C", "D"] as const) {
        const blk =
          blocksObj[letter] && typeof blocksObj[letter] === "object" && !Array.isArray(blocksObj[letter])
            ? (blocksObj[letter] as Record<string, unknown>)
            : {};
        blk.tenure = "open";
        delete blk.holder;
        blocksObj[letter] = blk;
        repairedMiningBlocks++;
      }
      actions.push(`Reopened claim blocks A-D at locked mining site '${portId}'.`);
    }

    if (avgWorked >= opts.maxDepletionPermille) {
      site.blocks = blocksObj;
      const targetWorked = Math.max(0, Math.min(400, opts.maxDepletionPermille - 200));
      let touched = 0;
      for (const letter of CLAIM_BLOCK_LETTERS) {
        const rawBlk = blocksObj[letter];
        if (!rawBlk || typeof rawBlk !== "object" || Array.isArray(rawBlk)) continue;
        const blk = rawBlk as Record<string, unknown>;
        const curW = Number(blk.worked_permille ?? 0);
        if (Number.isFinite(curW) && curW > targetWorked) {
          blk.worked_permille = targetWorked;
          repairedMiningBlocks++;
          touched++;
        }
      }
      if (touched > 0) {
        actions.push(
          `Rejuvenated ${touched} depleted claim blocks at '${portId}' to ${targetWorked} permille.`,
        );
      }
    }
  }

  const fixesApplied = adjustedPrices + seededIntakes + repairedMiningBlocks;
  const changed = fixesApplied > 0;
  const finalDoc = changed ? cloned : doc;
  const afterReport = auditCorridorArbitrageStability(finalDoc, goodsCatalog, opts);

  return {
    doc: finalDoc,
    changed,
    fixesApplied,
    adjustedPrices,
    seededIntakes,
    repairedMiningBlocks,
    actions,
    beforeReport,
    afterReport,
  };
}
