// Pure DOM-free Solar Corridor port graph connectivity, route symmetry, and
// market liquidity auditor (Content Studio PR 46).
import type { JsonValue } from "../proto";

export type CorridorNetworkFindingCode =
  | "ISOLATED_PORT"
  | "ONE_WAY_PORT"
  | "DANGLING_ROUTE_ENDPOINT"
  | "SELF_LOOP_ROUTE"
  | "NON_POSITIVE_ROUTE_DURATION"
  | "MISSING_PORT_ROUTE_REF"
  | "ASYMMETRIC_ROUTE_PAIR"
  | "MISSING_ESSENTIAL_SUPPLY"
  | "THIN_PORT_CAPITAL"
  | "UNASSIGNED_VENDOR_ORG";

export interface CorridorNetworkFinding {
  code: CorridorNetworkFindingCode;
  severity: "error" | "warn";
  entryId: string;
  message: string;
}

export interface PortNetworkSummary {
  portId: string;
  locationId: string;
  venue: string;
  isMiningSite: boolean;
  outboundRoutes: number;
  inboundRoutes: number;
  reachableFromAnchor: boolean;
  canReturnToAnchor: boolean;
  orgCount: number;
  totalCapitalCr: number;
  vendorCount: number;
  askCount: number;
  bidCount: number;
  sellsPropellant: boolean;
  sellsProvisions: boolean;
  workshopMultiplierPermille: number | null;
}

export interface AsymmetricRoutePair {
  forwardRouteId: string;
  reverseRouteId: string;
  fromLocation: string;
  toLocation: string;
  forwardSeconds: number;
  reverseSeconds: number;
  deltaPct: number;
  forwardPropellant: number;
  reversePropellant: number;
}

export interface CorridorNetworkAuditReport {
  anchorLocationId: string | null;
  portCount: number;
  hubCount: number;
  siteCount: number;
  routeCount: number;
  reachablePortCount: number;
  stronglyConnected: boolean;
  totalCorridorCapitalCr: number;
  totalVendors: number;
  totalAsks: number;
  totalBids: number;
  ports: PortNetworkSummary[];
  asymmetricPairs: AsymmetricRoutePair[];
  findings: CorridorNetworkFinding[];
  errorCount: number;
  warnCount: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function routeDurationSeconds(def: Record<string, unknown>): number {
  const explicit = Number(def.duration_seconds ?? 0);
  if (Number.isFinite(explicit) && explicit > 0) return explicit;
  const legs = Array.isArray(def.legs) ? def.legs : [];
  let sum = 0;
  for (const leg of legs) {
    const lr = asRecord(leg);
    const s = Number(lr.base_s ?? 0);
    if (Number.isFinite(s) && s > 0) sum += s;
  }
  return sum;
}

function bfsReachable(
  start: string,
  adjacency: Map<string, Set<string>>,
): Set<string> {
  const visited = new Set<string>([start]);
  const queue: string[] = [start];
  while (queue.length > 0) {
    const cur = queue.shift()!;
    const neighbors = adjacency.get(cur);
    if (!neighbors) continue;
    for (const next of neighbors) {
      if (!visited.has(next)) {
        visited.add(next);
        queue.push(next);
      }
    }
  }
  return visited;
}

/**
 * Audit a corridor pack (`lane/ceres_phobos.json` or custom lane pack) for
 * port graph connectivity, dangling route references, asymmetric bidirectional
 * routes, vendor org integrity, essential fueling/provisions coverage, and
 * corridor-wide capital liquidity.
 */
export function auditCorridorNetwork(
  doc: JsonValue | null,
): CorridorNetworkAuditReport {
  const root = asRecord(doc);
  const entries = asRecord(root.entries);

  const locationIds = new Set<string>();
  const bodyByLoc = new Map<string, string>();
  const routeEntryIds = new Set<string>();
  const rawPorts: Array<{ portId: string; def: Record<string, unknown> }> = [];
  const rawRoutes: Array<{
    routeId: string;
    from: string;
    to: string;
    durationSeconds: number;
    propellant: number;
    legCount: number;
  }> = [];

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    const kind = String(entry.kind ?? "");
    const def = asRecord(entry.def);
    if (kind === "location" || kind === "place") {
      locationIds.add(id);
      const body = String(def.body ?? "").trim();
      if (body) bodyByLoc.set(id, body);
    } else if (kind === "port") {
      rawPorts.push({ portId: id, def });
      const loc = String(def.location ?? "").trim();
      if (loc) locationIds.add(loc);
    } else if (kind === "route") {
      routeEntryIds.add(id);
      const from = String(def.from ?? def.origin ?? "").trim();
      const to = String(def.to ?? def.destination ?? "").trim();
      const legs = Array.isArray(def.legs) ? def.legs : [];
      rawRoutes.push({
        routeId: id,
        from,
        to,
        durationSeconds: routeDurationSeconds(def),
        propellant: Number(def.propellant ?? 0) || 0,
        legCount: legs.length,
      });
    }
  }

  const findings: CorridorNetworkFinding[] = [];
  const forwardAdj = new Map<string, Set<string>>();
  const reverseAdj = new Map<string, Set<string>>();
  const outboundCount = new Map<string, number>();
  const inboundCount = new Map<string, number>();

  // Index routes & check endpoints
  const routesByPair = new Map<
    string,
    Array<(typeof rawRoutes)[number]>
  >();

  for (const r of rawRoutes) {
    if (!r.from || !locationIds.has(r.from)) {
      findings.push({
        code: "DANGLING_ROUTE_ENDPOINT",
        severity: "error",
        entryId: r.routeId,
        message: `Route "${r.routeId}" origin "${r.from || "(empty)"}" does not match any location or port.`,
      });
    }
    if (!r.to || !locationIds.has(r.to)) {
      findings.push({
        code: "DANGLING_ROUTE_ENDPOINT",
        severity: "error",
        entryId: r.routeId,
        message: `Route "${r.routeId}" destination "${r.to || "(empty)"}" does not match any location or port.`,
      });
    }
    if (r.from && r.to && r.from === r.to) {
      findings.push({
        code: "SELF_LOOP_ROUTE",
        severity: "error",
        entryId: r.routeId,
        message: `Route "${r.routeId}" starts and ends at the same location "${r.from}".`,
      });
    }
    if (r.durationSeconds <= 0) {
      findings.push({
        code: "NON_POSITIVE_ROUTE_DURATION",
        severity: "error",
        entryId: r.routeId,
        message: `Route "${r.routeId}" has non-positive total duration (${r.durationSeconds}s).`,
      });
    }
    if (r.from && r.to) {
      if (!forwardAdj.has(r.from)) forwardAdj.set(r.from, new Set());
      forwardAdj.get(r.from)!.add(r.to);
      if (!reverseAdj.has(r.to)) reverseAdj.set(r.to, new Set());
      reverseAdj.get(r.to)!.add(r.from);

      outboundCount.set(r.from, (outboundCount.get(r.from) ?? 0) + 1);
      inboundCount.set(r.to, (inboundCount.get(r.to) ?? 0) + 1);

      const dirKey = `${r.from}->${r.to}`;
      const list = routesByPair.get(dirKey) ?? [];
      list.push(r);
      routesByPair.set(dirKey, list);
    }
  }

  // Pick anchor hub: prefer ceres_freeport, else first non-site port, else first port
  let anchorLocationId: string | null = null;
  for (const p of rawPorts) {
    const loc = String(p.def.location ?? p.portId);
    if (loc === "ceres_freeport") {
      anchorLocationId = loc;
      break;
    }
  }
  if (!anchorLocationId) {
    const firstHub = rawPorts.find((p) => !p.def.site);
    if (firstHub) {
      anchorLocationId = String(firstHub.def.location ?? firstHub.portId);
    } else if (rawPorts[0]) {
      anchorLocationId = String(rawPorts[0].def.location ?? rawPorts[0].portId);
    }
  }

  const reachableFromAnchorSet = anchorLocationId
    ? bfsReachable(anchorLocationId, forwardAdj)
    : new Set<string>();
  const canReturnToAnchorSet = anchorLocationId
    ? bfsReachable(anchorLocationId, reverseAdj)
    : new Set<string>();

  // Detect asymmetric direct route pairs (compare fastest direct leg each way)
  const asymmetricPairs: AsymmetricRoutePair[] = [];
  const checkedUndirected = new Set<string>();

  for (const r of rawRoutes) {
    if (!r.from || !r.to || r.from === r.to) continue;
    const undirected =
      r.from < r.to ? `${r.from}|${r.to}` : `${r.to}|${r.from}`;
    if (checkedUndirected.has(undirected)) continue;
    checkedUndirected.add(undirected);

    const fwdList = routesByPair.get(`${r.from}->${r.to}`) ?? [];
    const revList = routesByPair.get(`${r.to}->${r.from}`) ?? [];
    if (fwdList.length === 0 || revList.length === 0) continue;

    // Compare fastest positive-duration direct routes in each direction (falling back only if all are <= 0)
    const pickFastest = (list: typeof fwdList) => {
      const positive = list.filter((x) => x.durationSeconds > 0);
      const pool = positive.length > 0 ? positive : list;
      return [...pool].sort(
        (a, b) => a.durationSeconds - b.durationSeconds || a.routeId.localeCompare(b.routeId),
      )[0];
    };
    const bestFwd = pickFastest(fwdList);
    const bestRev = pickFastest(revList);
    if (!bestFwd || !bestRev) continue;

    const maxDur = Math.max(bestFwd.durationSeconds, bestRev.durationSeconds);
    const durDiff = Math.abs(bestFwd.durationSeconds - bestRev.durationSeconds);
    const deltaPct = maxDur > 0 ? Math.round((durDiff / maxDur) * 100) : 0;
    const propMismatch = bestFwd.propellant !== bestRev.propellant;
    // Engine computes inter-body passages dynamically from sky positions (`passage.rs:824-835`)
    // and ignores `leg.base_s` across different bodies, so only flag duration asymmetry on
    // same-body routes (or unattached test routes without body tags).
    const fromBody = bodyByLoc.get(r.from) ?? "";
    const toBody = bodyByLoc.get(r.to) ?? "";
    const isInterBody = Boolean(fromBody && toBody && fromBody !== toBody);

    if ((!isInterBody && deltaPct > 15 && durDiff >= 60) || propMismatch) {
      asymmetricPairs.push({
        forwardRouteId: bestFwd.routeId,
        reverseRouteId: bestRev.routeId,
        fromLocation: r.from,
        toLocation: r.to,
        forwardSeconds: bestFwd.durationSeconds,
        reverseSeconds: bestRev.durationSeconds,
        deltaPct,
        forwardPropellant: bestFwd.propellant,
        reversePropellant: bestRev.propellant,
      });
      findings.push({
        code: "ASYMMETRIC_ROUTE_PAIR",
        severity: "warn",
        entryId: bestFwd.routeId,
        message: `Routes "${bestFwd.routeId}" (${Math.round(bestFwd.durationSeconds)}s, fuel ${bestFwd.propellant}) and "${bestRev.routeId}" (${Math.round(bestRev.durationSeconds)}s, fuel ${bestRev.propellant}) differ by ${deltaPct}%.`,
      });
    }
  }

  // Audit every port
  const ports: PortNetworkSummary[] = [];
  let hubCount = 0;
  let siteCount = 0;
  let reachablePortCount = 0;
  let allStronglyConnected = rawPorts.length > 0;
  let totalCorridorCapitalCr = 0;
  let totalVendors = 0;
  let totalAsks = 0;
  let totalBids = 0;

  for (const { portId, def } of rawPorts) {
    const locationId = String(def.location ?? portId);
    const venue = String(def.venue ?? portId);
    const isMiningSite = Boolean(def.site);
    if (isMiningSite) siteCount++;
    else hubCount++;

    const outCount = outboundCount.get(locationId) ?? 0;
    const inCount = inboundCount.get(locationId) ?? 0;
    const reachableFromAnchor =
      !anchorLocationId || reachableFromAnchorSet.has(locationId);
    const canReturnToAnchor =
      !anchorLocationId || canReturnToAnchorSet.has(locationId);

    if (reachableFromAnchor) reachablePortCount++;
    if (!reachableFromAnchor || !canReturnToAnchor) {
      allStronglyConnected = false;
    }

    if (!reachableFromAnchor) {
      findings.push({
        code: "ISOLATED_PORT",
        severity: "error",
        entryId: portId,
        message: `Port "${venue}" (${locationId}) is unreachable from anchor "${anchorLocationId}".`,
      });
    } else if (!canReturnToAnchor) {
      findings.push({
        code: "ONE_WAY_PORT",
        severity: "error",
        entryId: portId,
        message: `Port "${venue}" (${locationId}) has no return route back to anchor "${anchorLocationId}".`,
      });
    }

    // Check port.routes map references
    const portRoutes = asRecord(def.routes);
    for (const [slug, val] of Object.entries(portRoutes)) {
      const refs = Array.isArray(val) ? val : [];
      for (const ref of refs) {
        const refId = String(ref ?? "");
        if (refId && !routeEntryIds.has(refId)) {
          findings.push({
            code: "MISSING_PORT_ROUTE_REF",
            severity: "error",
            entryId: portId,
            message: `Port "${venue}" route slot "${slug}" references missing route "${refId}".`,
          });
        }
      }
    }

    // Organizations & capital liquidity
    const orgs = Array.isArray(def.orgs) ? def.orgs : [];
    const orgIds = new Set<string>();
    let portCapital = 0;
    for (const rawOrg of orgs) {
      const org = asRecord(rawOrg);
      const oid = String(org.id ?? "").trim();
      if (oid) orgIds.add(oid);
      const cap = Number(org.capital_major ?? 0);
      if (Number.isFinite(cap) && cap > 0) portCapital += cap;
    }
    totalCorridorCapitalCr += portCapital;

    // Vendors, asks, bids, essential supplies
    const vendors = Array.isArray(def.vendors) ? def.vendors : [];
    let portAsks = 0;
    let portBids = 0;
    let sellsPropellant = false;
    let sellsProvisions = false;

    for (const rawVendor of vendors) {
      const v = asRecord(rawVendor);
      const vorg = String(v.org ?? "").trim();
      if (vorg && !orgIds.has(vorg)) {
        findings.push({
          code: "UNASSIGNED_VENDOR_ORG",
          severity: "error",
          entryId: portId,
          message: `Port "${venue}" vendor org "${vorg}" is not declared in port orgs.`,
        });
      }
      const asks = Array.isArray(v.asks) ? v.asks : [];
      const bids = Array.isArray(v.bids) ? v.bids : [];
      portAsks += asks.length;
      portBids += bids.length;
      for (const a of asks) {
        const good = String(asRecord(a).good ?? "");
        if (good === "propellant") sellsPropellant = true;
        if (good === "provisions") sellsProvisions = true;
      }
    }

    totalVendors += vendors.length;
    totalAsks += portAsks;
    totalBids += portBids;

    if (!isMiningSite) {
      if (!sellsPropellant || !sellsProvisions) {
        const missing: string[] = [];
        if (!sellsPropellant) missing.push("propellant");
        if (!sellsProvisions) missing.push("provisions");
        findings.push({
          code: "MISSING_ESSENTIAL_SUPPLY",
          severity: "warn",
          entryId: portId,
          message: `Hub "${venue}" has no standing vendor ask for ${missing.join(" or ")}.`,
        });
      }
      if (portCapital < 100_000) {
        findings.push({
          code: "THIN_PORT_CAPITAL",
          severity: "warn",
          entryId: portId,
          message: `Hub "${venue}" total org capital is ${portCapital.toLocaleString()} cr (below 100,000 cr trade clearing floor).`,
        });
      }
    }

    const workshop = asRecord(def.workshop);
    const workshopMult =
      workshop.multiplier_permille !== undefined
        ? Number(workshop.multiplier_permille)
        : null;

    ports.push({
      portId,
      locationId,
      venue,
      isMiningSite,
      outboundRoutes: outCount,
      inboundRoutes: inCount,
      reachableFromAnchor,
      canReturnToAnchor,
      orgCount: orgs.length,
      totalCapitalCr: portCapital,
      vendorCount: vendors.length,
      askCount: portAsks,
      bidCount: portBids,
      sellsPropellant,
      sellsProvisions,
      workshopMultiplierPermille:
        workshopMult !== null && Number.isFinite(workshopMult)
          ? workshopMult
          : null,
    });
  }

  ports.sort((a, b) => {
    if (a.isMiningSite !== b.isMiningSite) return a.isMiningSite ? 1 : -1;
    return b.totalCapitalCr - a.totalCapitalCr || a.venue.localeCompare(b.venue);
  });

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;

  return {
    anchorLocationId,
    portCount: ports.length,
    hubCount,
    siteCount,
    routeCount: rawRoutes.length,
    reachablePortCount,
    stronglyConnected: allStronglyConnected,
    totalCorridorCapitalCr,
    totalVendors,
    totalAsks,
    totalBids,
    ports,
    asymmetricPairs,
    findings,
    errorCount,
    warnCount,
  };
}

/**
 * 1-click repair: align every asymmetric bidirectional route pair to the
 * averaged transit duration and propellant burn on both opposing entries.
 */
export function symmetrizeAsymmetricRoutes(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const report = auditCorridorNetwork(doc);
  if (report.asymmetricPairs.length === 0) {
    return { doc, fixedCount: 0 };
  }

  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  const bodyByLoc = new Map<string, string>();
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    const kind = String(entry.kind ?? "");
    if (kind === "location" || kind === "place") {
      const body = String(asRecord(entry.def).body ?? "").trim();
      if (body) bodyByLoc.set(id, body);
    }
  }
  let fixedCount = 0;

  for (const pair of report.asymmetricPairs) {
    const fromBody = bodyByLoc.get(pair.fromLocation) ?? "";
    const toBody = bodyByLoc.get(pair.toLocation) ?? "";
    const isInterBody = Boolean(fromBody && toBody && fromBody !== toBody);
    const avgSec = Math.max(
      1,
      Math.round((pair.forwardSeconds + pair.reverseSeconds) / 2),
    );
    const avgProp = Math.max(
      0,
      Math.round((pair.forwardPropellant + pair.reversePropellant) / 2),
    );

    for (const rid of [pair.forwardRouteId, pair.reverseRouteId]) {
      const entry = asRecord(entries[rid]);
      if (entry.kind !== "route") continue;
      const def = asRecord(entry.def);
      if (!isInterBody) {
        const legs = Array.isArray(def.legs) ? def.legs : [];
        const targetTotal = legs.length > 0 ? Math.max(legs.length, avgSec) : avgSec;
        if (legs.length > 0) {
          let prefixSum = 0;
          for (let i = 0; i < legs.length - 1; i++) {
            const s = Number(asRecord(legs[i]).base_s ?? 0);
            if (Number.isFinite(s) && s > 0) prefixSum += s;
          }
          if (targetTotal - prefixSum >= 1) {
            const lastLeg = asRecord(legs[legs.length - 1]);
            lastLeg.base_s = targetTotal - prefixSum;
          } else {
            // Proportionally scale all legs so their exact integer sum equals targetTotal
            const weights = legs.map((l) => {
              const s = Number(asRecord(l).base_s ?? 0);
              return Number.isFinite(s) && s > 0 ? s : 1;
            });
            const weightSum = weights.reduce((acc, w) => acc + w, 0);
            let allocated = 0;
            for (let i = 0; i < legs.length - 1; i++) {
              const remainingLegs = legs.length - 1 - i;
              const maxAllowed = targetTotal - allocated - remainingLegs;
              const share = Math.max(
                1,
                Math.min(maxAllowed, Math.round((weights[i]! / weightSum) * targetTotal)),
              );
              asRecord(legs[i]).base_s = share;
              allocated += share;
            }
            asRecord(legs[legs.length - 1]).base_s = Math.max(1, targetTotal - allocated);
          }
        }
        if (def.duration_seconds !== undefined) {
          def.duration_seconds = targetTotal;
        }
      }
      if (def.propellant !== undefined || avgProp > 0) {
        def.propellant = avgProp;
      }
    }
    fixedCount++;
  }

  return { doc: clone as unknown as JsonValue, fixedCount };
}

export const CORRIDOR_HUB_CAPITAL_FLOOR_CR = 100_000;
export const CORRIDOR_DEFAULT_PROPELLANT_ASK_CR = 45;
export const CORRIDOR_DEFAULT_PROVISIONS_ASK_CR = 12;
export const CORRIDOR_DEFAULT_ESSENTIAL_STOCK_QTY = 500;

export type CorridorReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface CorridorOneWayLeg {
  sourceRouteId: string;
  fromLocation: string;
  toLocation: string;
  durationSeconds: number;
  propellant: number;
}

export interface CorridorServiceReadinessReport {
  hubCount: number;
  siteCount: number;
  routeCount: number;
  uniqueUndirectedPairs: number;
  bidirectionalPairs: number;
  oneWayLegs: CorridorOneWayLeg[];
  hubsMissingPropellant: string[];
  hubsMissingProvisions: string[];
  thinCapitalHubs: string[];
  asymmetricPairCount: number;
  networkErrorCount: number;
  fuelCoveragePct: number;
  provisionsCoveragePct: number;
  routeSymmetryPct: number;
  readinessScore: number;
  readinessGrade: CorridorReadinessGrade;
  needsHealing: boolean;
}

export interface CorridorServiceHealResult {
  doc: JsonValue;
  healed: boolean;
  returnRoutesAdded: number;
  essentialSuppliesAdded: number;
  hubsRecapitalized: number;
  asymmetricFixed: number;
  scoreBefore: number;
  scoreAfter: number;
}

function roundAwayFromZeroCorr(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function round1Corr(val: number): number {
  return roundAwayFromZeroCorr(val * 10) / 10;
}

function compareOrdinalCorr(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * Evaluate corridor network service coverage (fuel/provisions/capital across trade hubs)
 * and direct return-route symmetry across all orbital routes.
 */
export function analyzeCorridorServiceReadiness(
  doc: JsonValue | null,
): CorridorServiceReadinessReport {
  const audit = auditCorridorNetwork(doc);
  const root = asRecord(doc);
  const entries = asRecord(root.entries);

  const routesByDir = new Map<
    string,
    Array<{ routeId: string; from: string; to: string; durationSeconds: number; propellant: number }>
  >();
  const undirectedSet = new Set<string>();

  for (const [id, raw] of Object.entries(entries)) {
    const entry = asRecord(raw);
    if (String(entry.kind ?? "") !== "route") continue;
    const def = asRecord(entry.def);
    const from = String(def.from ?? def.origin ?? "").trim();
    const to = String(def.to ?? def.destination ?? "").trim();
    if (!from || !to || from === to) continue;
    const dirKey = `${from}->${to}`;
    const list = routesByDir.get(dirKey) ?? [];
    list.push({
      routeId: id,
      from,
      to,
      durationSeconds: routeDurationSeconds(def),
      propellant: Number(def.propellant ?? 0) || 0,
    });
    routesByDir.set(dirKey, list);
    const ua = compareOrdinalCorr(from, to) < 0 ? from : to;
    const ub = compareOrdinalCorr(from, to) < 0 ? to : from;
    undirectedSet.add(`${ua}|${ub}`);
  }

  let bidirectionalPairs = 0;
  for (const key of undirectedSet) {
    const sep = key.indexOf("|");
    const a = key.slice(0, sep);
    const b = key.slice(sep + 1);
    if (routesByDir.has(`${a}->${b}`) && routesByDir.has(`${b}->${a}`)) {
      bidirectionalPairs += 1;
    }
  }

  const oneWayLegs: CorridorOneWayLeg[] = [];
  for (const [dirKey, list] of routesByDir.entries()) {
    const arrow = dirKey.indexOf("->");
    const from = dirKey.slice(0, arrow);
    const to = dirKey.slice(arrow + 2);
    if (routesByDir.has(`${to}->${from}`)) continue;
    const positive = list.filter((x) => x.durationSeconds > 0);
    const pool = positive.length > 0 ? positive : list;
    const best = [...pool].sort(
      (a, b) => a.durationSeconds - b.durationSeconds || compareOrdinalCorr(a.routeId, b.routeId),
    )[0]!;
    oneWayLegs.push({
      sourceRouteId: best.routeId,
      fromLocation: from,
      toLocation: to,
      durationSeconds: best.durationSeconds,
      propellant: best.propellant,
    });
  }
  oneWayLegs.sort(
    (a, b) =>
      compareOrdinalCorr(a.fromLocation, b.fromLocation) ||
      compareOrdinalCorr(a.toLocation, b.toLocation),
  );

  const hubs = audit.ports.filter((p) => !p.isMiningSite);
  const hubsMissingPropellant = hubs
    .filter((p) => !p.sellsPropellant)
    .map((p) => p.portId)
    .sort(compareOrdinalCorr);
  const hubsMissingProvisions = hubs
    .filter((p) => !p.sellsProvisions)
    .map((p) => p.portId)
    .sort(compareOrdinalCorr);
  const thinCapitalHubs = hubs
    .filter((p) => p.totalCapitalCr < CORRIDOR_HUB_CAPITAL_FLOOR_CR)
    .map((p) => p.portId)
    .sort(compareOrdinalCorr);

  const hubCount = hubs.length;
  const uniqueUndirectedPairs = undirectedSet.size;
  const fuelCoveragePct =
    hubCount > 0 ? round1Corr(((hubCount - hubsMissingPropellant.length) / hubCount) * 100) : 100;
  const provisionsCoveragePct =
    hubCount > 0 ? round1Corr(((hubCount - hubsMissingProvisions.length) / hubCount) * 100) : 100;
  const routeSymmetryPct =
    uniqueUndirectedPairs > 0 ? round1Corr((bidirectionalPairs / uniqueUndirectedPairs) * 100) : 100;

  const asymmetricPairCount = audit.asymmetricPairs.length;
  const networkErrorCount = audit.errorCount;
  const penalty =
    Math.min(40, networkErrorCount * 20) +
    Math.min(25, oneWayLegs.length * 10) +
    Math.min(24, (hubsMissingPropellant.length + hubsMissingProvisions.length) * 8) +
    Math.min(20, thinCapitalHubs.length * 10) +
    Math.min(15, asymmetricPairCount * 5);
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const readinessGrade: CorridorReadinessGrade =
    readinessScore >= 90
      ? "A"
      : readinessScore >= 75
        ? "B"
        : readinessScore >= 60
          ? "C"
          : readinessScore >= 40
            ? "D"
            : "F";

  const needsHealing =
    oneWayLegs.length > 0 ||
    hubsMissingPropellant.length > 0 ||
    hubsMissingProvisions.length > 0 ||
    thinCapitalHubs.length > 0 ||
    asymmetricPairCount > 0;

  return {
    hubCount,
    siteCount: audit.siteCount,
    routeCount: audit.routeCount,
    uniqueUndirectedPairs,
    bidirectionalPairs,
    oneWayLegs,
    hubsMissingPropellant,
    hubsMissingProvisions,
    thinCapitalHubs,
    asymmetricPairCount,
    networkErrorCount,
    fuelCoveragePct,
    provisionsCoveragePct,
    routeSymmetryPct,
    readinessScore,
    readinessGrade,
    needsHealing,
  };
}

/**
 * 1-click Corridor Service & Topology Healer: symmetrizes asymmetric route pairs,
 * synthesizes missing return legs, seeds standing propellant/provisions asks on hubs,
 * and recapitalizes thin hubs to the 100,000 cr trade clearing floor.
 */
export function healCorridorNetworkServices(doc: JsonValue): CorridorServiceHealResult {
  const before = analyzeCorridorServiceReadiness(doc);
  if (!before.needsHealing) {
    return {
      doc,
      healed: false,
      returnRoutesAdded: 0,
      essentialSuppliesAdded: 0,
      hubsRecapitalized: 0,
      asymmetricFixed: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
    };
  }

  let workingDoc = doc;
  let asymmetricFixed = 0;
  if (before.asymmetricPairCount > 0) {
    const sym = symmetrizeAsymmetricRoutes(workingDoc);
    workingDoc = sym.doc;
    asymmetricFixed = sym.fixedCount;
  }

  const next = JSON.parse(JSON.stringify(workingDoc)) as Record<string, unknown>;
  const entries = (asRecord(next.entries) ?? {}) as Record<string, Record<string, unknown>>;
  next.entries = entries;

  // Step 2: Synthesize missing return routes
  let returnRoutesAdded = 0;
  for (const ow of before.oneWayLegs) {
    const srcEntry = asRecord(entries[ow.sourceRouteId]);
    const srcDef = asRecord(srcEntry.def);
    const revDef = JSON.parse(JSON.stringify(srcDef)) as Record<string, unknown>;
    if (revDef.origin !== undefined || revDef.destination !== undefined) {
      revDef.origin = ow.toLocation;
      revDef.destination = ow.fromLocation;
    }
    if (revDef.from !== undefined || revDef.to !== undefined || revDef.origin === undefined) {
      revDef.from = ow.toLocation;
      revDef.to = ow.fromLocation;
    }
    if (Array.isArray(revDef.legs)) {
      revDef.legs = [...revDef.legs].reverse();
    }

    const baseId = `route.${ow.toLocation}_to_${ow.fromLocation}`;
    let newId = baseId;
    let suffix = 2;
    while (entries[newId] !== undefined) {
      newId = `${baseId}_${suffix++}`;
    }
    entries[newId] = { kind: "route", def: revDef };
    returnRoutesAdded += 1;

    // Register route ID on destination port's explicit `routes` list if it declares one
    for (const [pid, rawPort] of Object.entries(entries)) {
      const pe = asRecord(rawPort);
      if (String(pe.kind ?? "") !== "port") continue;
      const pDef = asRecord(pe.def);
      const loc = String(pDef.location ?? pid).trim();
      if (loc === ow.toLocation && Array.isArray(pDef.routes)) {
        const list = pDef.routes as unknown[];
        if (!list.includes(newId)) list.push(newId);
      }
    }
  }

  // Step 3: Seed missing essential supplies (propellant / provisions) on trade hubs
  let essentialSuppliesAdded = 0;
  const missingPropSet = new Set(before.hubsMissingPropellant);
  const missingProvSet = new Set(before.hubsMissingProvisions);
  const supplyHubIds = [...new Set([...before.hubsMissingPropellant, ...before.hubsMissingProvisions])].sort(
    compareOrdinalCorr,
  );
  for (const portId of supplyHubIds) {
    const pe = asRecord(entries[portId]);
    if (String(pe.kind ?? "") !== "port") continue;
    const pDef = asRecord(pe.def);
    const venue = String(pDef.venue ?? portId).trim() || portId;
    if (!Array.isArray(pDef.orgs)) pDef.orgs = [];
    const orgs = pDef.orgs as Array<Record<string, unknown>>;
    if (orgs.length === 0) {
      orgs.push({
        id: `org.${portId}_port`,
        name: `${venue} Port Authority`,
        faction: portId,
        capital_major: 0,
      });
    }
    const firstOrgId = String(asRecord(orgs[0]).id ?? `org.${portId}_port`).trim() || `org.${portId}_port`;
    if (!Array.isArray(pDef.vendors)) pDef.vendors = [];
    const vendors = pDef.vendors as Array<Record<string, unknown>>;
    if (vendors.length === 0) {
      vendors.push({
        org: firstOrgId,
        storefront: "",
        signatory: "",
        agent: "",
        stock: [],
        asks: [],
        bids: [],
      });
    }
    const vendor = asRecord(vendors[0]);
    if (!Array.isArray(vendor.asks)) vendor.asks = [];
    if (!Array.isArray(vendor.stock)) vendor.stock = [];
    const asks = vendor.asks as Array<Record<string, unknown>>;
    const stock = vendor.stock as Array<Record<string, unknown>>;

    if (missingPropSet.has(portId)) {
      asks.push({ good: "propellant", price_major: CORRIDOR_DEFAULT_PROPELLANT_ASK_CR, boards: [] });
      if (!stock.some((s) => String(asRecord(s).good ?? "") === "propellant")) {
        stock.push({ good: "propellant", qty: CORRIDOR_DEFAULT_ESSENTIAL_STOCK_QTY, grade: 0, issue: 0 });
      }
      essentialSuppliesAdded += 1;
    }
    if (missingProvSet.has(portId)) {
      asks.push({ good: "provisions", price_major: CORRIDOR_DEFAULT_PROVISIONS_ASK_CR, boards: [] });
      if (!stock.some((s) => String(asRecord(s).good ?? "") === "provisions")) {
        stock.push({ good: "provisions", qty: CORRIDOR_DEFAULT_ESSENTIAL_STOCK_QTY, grade: 0, issue: 0 });
      }
      essentialSuppliesAdded += 1;
    }
  }

  // Step 4: Recapitalize thin non-mining hubs to 100,000 cr clearing floor
  let hubsRecapitalized = 0;
  for (const portId of before.thinCapitalHubs) {
    const pe = asRecord(entries[portId]);
    if (String(pe.kind ?? "") !== "port") continue;
    const pDef = asRecord(pe.def);
    const venue = String(pDef.venue ?? portId).trim() || portId;
    if (!Array.isArray(pDef.orgs)) pDef.orgs = [];
    const orgs = pDef.orgs as Array<Record<string, unknown>>;
    let totalCap = 0;
    for (const o of orgs) {
      const cap = Number(asRecord(o).capital_major ?? 0);
      if (Number.isFinite(cap) && cap > 0) totalCap += cap;
    }
    if (totalCap >= CORRIDOR_HUB_CAPITAL_FLOOR_CR) continue;
    const deficit = Math.ceil(CORRIDOR_HUB_CAPITAL_FLOOR_CR - totalCap);
    if (orgs.length === 0) {
      orgs.push({
        id: `org.${portId}_port`,
        name: `${venue} Port Authority`,
        faction: portId,
        capital_major: CORRIDOR_HUB_CAPITAL_FLOOR_CR,
      });
    } else {
      const first = asRecord(orgs[0]);
      const cur = Number(first.capital_major ?? 0);
      first.capital_major = (Number.isFinite(cur) && cur > 0 ? Math.round(cur) : 0) + deficit;
    }
    hubsRecapitalized += 1;
  }

  const nextDoc = next as unknown as JsonValue;
  const after = analyzeCorridorServiceReadiness(nextDoc);
  return {
    doc: nextDoc,
    healed:
      asymmetricFixed > 0 ||
      returnRoutesAdded > 0 ||
      essentialSuppliesAdded > 0 ||
      hubsRecapitalized > 0,
    returnRoutesAdded,
    essentialSuppliesAdded,
    hubsRecapitalized,
    asymmetricFixed,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
  };
}
