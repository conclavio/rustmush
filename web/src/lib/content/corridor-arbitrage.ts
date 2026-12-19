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
