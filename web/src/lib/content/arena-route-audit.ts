// Tactical Arena Dijkstra Road-Network Arrival Timing, Route Overlay & Graph Healer (PR 60).
import type { JsonValue } from "../proto";
import { parseArenaPack, type ArenaModel, type ArenaWaypointNode } from "./arena-studio";

export const TRACKED_TANK_SPEED_MPS = 15;
export const WHEELED_SCOUT_SPEED_MPS = 22;
export const BIPED_WALKER_SPEED_MPS = 10;
export const ROAD_FAIRNESS_DELTA_M = 250;
export const MAX_KEY_SPOT_ROAD_GAP_M = 250;

export type ArenaRouteFindingCode =
  | "DANGLING_WAYPOINT_EDGE"
  | "DISCONNECTED_WAYPOINT_COMPONENT"
  | "SPAWN_OUTSIDE_ENTRY_ZONE"
  | "ROAD_ARRIVAL_IMBALANCE"
  | "OFF_ROAD_KEY_SPOT";

export interface ArenaRouteFinding {
  severity: "error" | "warning";
  code: ArenaRouteFindingCode;
  message: string;
}

export interface ArenaObjectiveRoadTiming {
  spotName: string;
  targetNodeId: string;
  spotRoadGapM: number;
  redReachable: boolean;
  blueReachable: boolean;
  redRoadM: number;
  blueRoadM: number;
  roadDeltaM: number;
  redTankS: number;
  blueTankS: number;
  redScoutS: number;
  blueScoutS: number;
  redWalkerS: number;
  blueWalkerS: number;
  balanced: boolean;
  redPathNodeIds: string[];
  bluePathNodeIds: string[];
}

export interface ArenaRouteAuditReport {
  redMusterNodeId: string;
  blueMusterNodeId: string;
  componentCount: number;
  danglingEdgeCount: number;
  outOfZoneSpawnCount: number;
  offRoadKeySpotCount: number;
  objectives: ArenaObjectiveRoadTiming[];
  errorCount: number;
  warningCount: number;
  routeHealthScore: number;
  findings: ArenaRouteFinding[];
}

function distM(a: { x: number; y: number }, b: { x: number; y: number }, cellCm: number): number {
  return (Math.hypot(a.x - b.x, a.y - b.y) * cellCm) / 100;
}

function nearestNode(
  nodes: ReadonlyArray<ArenaWaypointNode>,
  pt: { x: number; y: number },
  cellCm: number,
): { node: ArenaWaypointNode; distanceM: number } | null {
  let best: ArenaWaypointNode | null = null;
  let bestDist = Infinity;
  for (const n of nodes) {
    const d = distM(n, pt, cellCm);
    if (d < bestDist) {
      bestDist = d;
      best = n;
    }
  }
  return best ? { node: best, distanceM: bestDist } : null;
}

function runDijkstra(
  adj: Map<string, Array<{ to: string; weightM: number }>>,
  startId: string,
  goalId: string,
): { found: boolean; distM: number; path: string[] } {
  if (!startId || !goalId || !adj.has(startId) || !adj.has(goalId)) {
    return { found: false, distM: 0, path: [] };
  }
  if (startId === goalId) {
    return { found: true, distM: 0, path: [startId] };
  }
  const dist = new Map<string, number>();
  const prev = new Map<string, string>();
  const unvisited = new Set<string>(adj.keys());
  dist.set(startId, 0);

  while (unvisited.size > 0) {
    let cur: string | null = null;
    let bestD = Infinity;
    for (const id of unvisited) {
      const d = dist.get(id) ?? Infinity;
      if (d < bestD) {
        bestD = d;
        cur = id;
      }
    }
    if (cur === null || !Number.isFinite(bestD)) break;
    if (cur === goalId) break;
    unvisited.delete(cur);

    for (const edge of adj.get(cur) ?? []) {
      if (!unvisited.has(edge.to)) continue;
      const alt = bestD + edge.weightM;
      if (alt < (dist.get(edge.to) ?? Infinity)) {
        dist.set(edge.to, alt);
        prev.set(edge.to, cur);
      }
    }
  }

  const finalD = dist.get(goalId);
  if (finalD === undefined || !Number.isFinite(finalD)) {
    return { found: false, distM: 0, path: [] };
  }
  const path: string[] = [];
  let cursor: string | undefined = goalId;
  while (cursor !== undefined) {
    path.push(cursor);
    cursor = prev.get(cursor);
  }
  path.reverse();
  return { found: true, distM: finalD, path };
}

function findConnectedComponents(
  nodeIds: string[],
  adj: Map<string, Array<{ to: string; weightM: number }>>,
): string[][] {
  const visited = new Set<string>();
  const comps: string[][] = [];
  for (const id of nodeIds) {
    if (visited.has(id)) continue;
    const comp: string[] = [];
    const queue = [id];
    visited.add(id);
    while (queue.length > 0) {
      const cur = queue.shift()!;
      comp.push(cur);
      for (const e of adj.get(cur) ?? []) {
        if (!visited.has(e.to)) {
          visited.add(e.to);
          queue.push(e.to);
        }
      }
    }
    comps.push(comp);
  }
  return comps;
}

function resolveTeamMuster(arena: ArenaModel, team: "red" | "blue"): string {
  const exactId = team === "red" ? "muster_red" : "muster_blue";
  if (arena.waypointNodes.some((n) => n.id === exactId)) return exactId;
  const zone = arena.entryZones.find((z) => z.team === team);
  if (zone) {
    const center = { x: (zone.x0 + zone.x1) / 2, y: (zone.y0 + zone.y1) / 2 };
    const hit = nearestNode(arena.waypointNodes, center, arena.cellCm);
    if (hit) return hit.node.id;
  }
  return arena.waypointNodes[0]?.id ?? "";
}

export function auditArenaRoutes(doc: JsonValue | null): ArenaRouteAuditReport | null {
  if (!doc) return null;
  const arena = parseArenaPack(doc);
  if (!arena) return null;

  const nodeById = new Map(arena.waypointNodes.map((n) => [n.id, n]));
  const adj = new Map<string, Array<{ to: string; weightM: number }>>();
  for (const n of arena.waypointNodes) adj.set(n.id, []);

  const findings: ArenaRouteFinding[] = [];
  let danglingEdgeCount = 0;

  for (const [a, b] of arena.waypointEdges) {
    const na = nodeById.get(a);
    const nb = nodeById.get(b);
    if (!na || !nb) {
      danglingEdgeCount++;
      findings.push({
        severity: "error",
        code: "DANGLING_WAYPOINT_EDGE",
        message: `Waypoint edge "${a} -> ${b}" references a missing node.`,
      });
      continue;
    }
    const w = distM(na, nb, arena.cellCm);
    adj.get(a)?.push({ to: b, weightM: w });
    adj.get(b)?.push({ to: a, weightM: w });
  }

  const comps = findConnectedComponents(
    arena.waypointNodes.map((n) => n.id),
    adj,
  );
  if (comps.length > 1) {
    findings.push({
      severity: "error",
      code: "DISCONNECTED_WAYPOINT_COMPONENT",
      message: `Waypoint road graph is split into ${comps.length} disconnected components.`,
    });
  }

  let outOfZoneSpawnCount = 0;
  const zoneByTeam = new Map(arena.entryZones.map((z) => [z.team, z]));
  for (const tank of arena.tanks) {
    const zone = zoneByTeam.get(tank.team);
    if (!zone) continue;
    const minX = Math.min(zone.x0, zone.x1);
    const maxX = Math.max(zone.x0, zone.x1);
    const minY = Math.min(zone.y0, zone.y1);
    const maxY = Math.max(zone.y0, zone.y1);
    if (tank.x < minX || tank.x > maxX || tank.y < minY || tank.y > maxY) {
      outOfZoneSpawnCount++;
      findings.push({
        severity: "warning",
        code: "SPAWN_OUTSIDE_ENTRY_ZONE",
        message: `Spawn "${tank.id}" (${tank.x},${tank.y}) is outside ${tank.team} entry zone [${minX}..${maxX}, ${minY}..${maxY}].`,
      });
    }
  }

  let offRoadKeySpotCount = 0;
  for (const spot of arena.keySpots) {
    const hit = nearestNode(arena.waypointNodes, spot, arena.cellCm);
    if (hit && hit.distanceM > MAX_KEY_SPOT_ROAD_GAP_M) {
      offRoadKeySpotCount++;
      findings.push({
        severity: "warning",
        code: "OFF_ROAD_KEY_SPOT",
        message: `Key spot "${spot.name}" is ${Math.round(hit.distanceM)}m from nearest road waypoint "${hit.node.id}".`,
      });
    }
  }

  const redMusterNodeId = resolveTeamMuster(arena, "red");
  const blueMusterNodeId = resolveTeamMuster(arena, "blue");

  const objectiveSpots =
    arena.modes.length > 0
      ? arena.modes
          .map((m) => arena.keySpots.find((k) => k.name === m.spot))
          .filter((k): k is NonNullable<typeof k> => k !== undefined)
      : arena.keySpots.slice(0, 1);

  const objectives: ArenaObjectiveRoadTiming[] = [];
  for (const spot of objectiveSpots) {
    const near = nearestNode(arena.waypointNodes, spot, arena.cellCm);
    if (!near) continue;
    const redRes = runDijkstra(adj, redMusterNodeId, near.node.id);
    const blueRes = runDijkstra(adj, blueMusterNodeId, near.node.id);
    const redRoadM = Math.round(redRes.distM + near.distanceM);
    const blueRoadM = Math.round(blueRes.distM + near.distanceM);
    const roadDeltaM = Math.abs(redRoadM - blueRoadM);
    const balanced = redRes.found && blueRes.found && roadDeltaM <= ROAD_FAIRNESS_DELTA_M;

    if (redRes.found && blueRes.found && !balanced) {
      findings.push({
        severity: "warning",
        code: "ROAD_ARRIVAL_IMBALANCE",
        message: `Road distance to "${spot.name}" is unbalanced: Red ${redRoadM}m vs Blue ${blueRoadM}m (delta ${roadDeltaM}m).`,
      });
    }

    objectives.push({
      spotName: spot.name,
      targetNodeId: near.node.id,
      spotRoadGapM: Math.round(near.distanceM),
      redReachable: redRes.found,
      blueReachable: blueRes.found,
      redRoadM: redRes.found ? redRoadM : 0,
      blueRoadM: blueRes.found ? blueRoadM : 0,
      roadDeltaM: redRes.found && blueRes.found ? roadDeltaM : 0,
      redTankS: redRes.found ? Math.round(redRoadM / TRACKED_TANK_SPEED_MPS) : 0,
      blueTankS: blueRes.found ? Math.round(blueRoadM / TRACKED_TANK_SPEED_MPS) : 0,
      redScoutS: redRes.found ? Math.round(redRoadM / WHEELED_SCOUT_SPEED_MPS) : 0,
      blueScoutS: blueRes.found ? Math.round(blueRoadM / WHEELED_SCOUT_SPEED_MPS) : 0,
      redWalkerS: redRes.found ? Math.round(redRoadM / BIPED_WALKER_SPEED_MPS) : 0,
      blueWalkerS: blueRes.found ? Math.round(blueRoadM / BIPED_WALKER_SPEED_MPS) : 0,
      balanced,
      redPathNodeIds: redRes.path,
      bluePathNodeIds: blueRes.path,
    });
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const routeHealthScore = Math.max(0, 100 - errorCount * 20 - warningCount * 8);

  return {
    redMusterNodeId,
    blueMusterNodeId,
    componentCount: comps.length,
    danglingEdgeCount,
    outOfZoneSpawnCount,
    offRoadKeySpotCount,
    objectives,
    errorCount,
    warningCount,
    routeHealthScore,
    findings,
  };
}

export function healArenaGraphAndSpawns(
  doc: JsonValue,
): { doc: JsonValue; fixedCount: number } {
  const arena = parseArenaPack(doc);
  if (!arena) return { doc, fixedCount: 0 };

  const cloned = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = cloned.entries as Record<string, Record<string, unknown>> | undefined;
  const def = entries?.[arena.entryId]?.def as Record<string, unknown> | undefined;
  if (!def) return { doc, fixedCount: 0 };

  let fixedCount = 0;

  // 1. Prune dangling & duplicate waypoint edges
  const nodeById = new Map(arena.waypointNodes.map((n) => [n.id, n]));
  const waypoints = (def.waypoints ?? {}) as Record<string, unknown>;
  const rawEdges = Array.isArray(waypoints.edges) ? waypoints.edges : [];
  const validEdges: Array<[string, string]> = [];
  const seenEdge = new Set<string>();
  const adj = new Map<string, Array<{ to: string; weightM: number }>>();
  for (const n of arena.waypointNodes) adj.set(n.id, []);

  for (const raw of rawEdges) {
    if (!Array.isArray(raw) || raw.length < 2) {
      fixedCount++;
      continue;
    }
    const a = String(raw[0] ?? "");
    const b = String(raw[1] ?? "");
    const na = nodeById.get(a);
    const nb = nodeById.get(b);
    if (!na || !nb || a === b) {
      fixedCount++;
      continue;
    }
    const key = a < b ? `${a}::${b}` : `${b}::${a}`;
    if (seenEdge.has(key)) {
      fixedCount++;
      continue;
    }
    seenEdge.add(key);
    validEdges.push([a, b]);
    const w = distM(na, nb, arena.cellCm);
    adj.get(a)?.push({ to: b, weightM: w });
    adj.get(b)?.push({ to: a, weightM: w });
  }

  // 2. Bridge disconnected waypoint components via minimum-distance pairs
  let comps = findConnectedComponents(
    arena.waypointNodes.map((n) => n.id),
    adj,
  );
  while (comps.length > 1) {
    const mainComp = comps[0]!;
    let bestPair: [string, string] | null = null;
    let bestD = Infinity;
    for (let c = 1; c < comps.length; c++) {
      for (const aId of mainComp) {
        const na = nodeById.get(aId)!;
        for (const bId of comps[c]!) {
          const nb = nodeById.get(bId)!;
          const d = distM(na, nb, arena.cellCm);
          if (d < bestD) {
            bestD = d;
            bestPair = [aId, bId];
          }
        }
      }
    }
    if (!bestPair) break;
    validEdges.push(bestPair);
    adj.get(bestPair[0])?.push({ to: bestPair[1], weightM: bestD });
    adj.get(bestPair[1])?.push({ to: bestPair[0], weightM: bestD });
    fixedCount++;
    comps = findConnectedComponents(
      arena.waypointNodes.map((n) => n.id),
      adj,
    );
  }

  if (fixedCount > 0) {
    waypoints.edges = validEdges;
    def.waypoints = waypoints;
  }

  // 3. Snap out-of-zone spawns into their team's entry_zone
  const zoneByTeam = new Map(arena.entryZones.map((z) => [z.team, z]));
  const rawTanks = Array.isArray(def.tanks) ? (def.tanks as Array<Record<string, unknown>>) : [];
  for (const tank of rawTanks) {
    const team = String(tank.team ?? "");
    const zone = zoneByTeam.get(team);
    if (!zone) continue;
    const minX = Math.min(zone.x0, zone.x1);
    const maxX = Math.max(zone.x0, zone.x1);
    const minY = Math.min(zone.y0, zone.y1);
    const maxY = Math.max(zone.y0, zone.y1);
    const cx = Math.round(Number(tank.x ?? 0));
    const cy = Math.round(Number(tank.y ?? 0));
    const clampedX = Math.min(maxX, Math.max(minX, cx));
    const clampedY = Math.min(maxY, Math.max(minY, cy));
    if (clampedX !== cx || clampedY !== cy) {
      tank.x = clampedX;
      tank.y = clampedY;
      fixedCount++;
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}
