// Tactical Arena Dijkstra Road-Network Arrival Timing, Route Overlay, Canonical
// Hold/Spawn Collision Audit & Collision-Free Graph/Spawn Healer.
import type { JsonValue } from "../proto";
import {
  MAX_ARENA_UNITS,
  MAX_HOLD_MS,
  MAX_HOLD_RADIUS_CELLS,
  MIN_HOLD_MS,
  holdSquareOverlapsEntryZone,
  mirrorRedToBlueSpawns,
  parseArenaPack,
  pickFreeCellInBounds,
  type ArenaModel,
  type ArenaWaypointNode,
} from "./arena-studio";

export const TRACKED_TANK_SPEED_MPS = 15;
export const WHEELED_SCOUT_SPEED_MPS = 22;
export const BIPED_WALKER_SPEED_MPS = 10;
export const ROAD_FAIRNESS_DELTA_M = 250;
export const MAX_KEY_SPOT_ROAD_GAP_M = 250;

export type ArenaRouteFindingCode =
  | "DANGLING_WAYPOINT_EDGE"
  | "SELF_LOOP_WAYPOINT_EDGE"
  | "DUPLICATE_WAYPOINT_EDGE"
  | "DISCONNECTED_WAYPOINT_COMPONENT"
  | "SPAWN_OUTSIDE_ENTRY_ZONE"
  | "DUPLICATE_TANK_CELL"
  | "INVALID_TANK_HEADING"
  | "HOLD_OVERLAPS_ENTRY_ZONE"
  | "HOLD_MODE_INVALID_BOUNDS"
  | "ROAD_ARRIVAL_IMBALANCE"
  | "OFF_ROAD_KEY_SPOT"
  | "UNEQUAL_TEAM_SPAWNS"
  | "UNCONTESTABLE_HOLD_MODE"
  | "SEVERE_ARRIVAL_SKEW"
  | "ASYMMETRIC_ENTRY_ZONES"
  | "CLUSTERED_KEY_SPOTS"
  | "NO_HOLD_OBJECTIVES";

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
  duplicateSpawnCellCount: number;
  invalidModeCount: number;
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
  const seenUndirectedEdges = new Set<string>();

  for (const [a, b] of arena.waypointEdges) {
    if (a === b) {
      danglingEdgeCount++;
      findings.push({
        severity: "error",
        code: "SELF_LOOP_WAYPOINT_EDGE",
        message: `Waypoint "${a}" has a self-loop edge.`,
      });
      continue;
    }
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
    const edgeKey = a < b ? `${a}::${b}` : `${b}::${a}`;
    if (seenUndirectedEdges.has(edgeKey)) {
      findings.push({
        severity: "warning",
        code: "DUPLICATE_WAYPOINT_EDGE",
        message: `Waypoint edge "${a} <-> ${b}" is declared more than once.`,
      });
      continue;
    }
    seenUndirectedEdges.add(edgeKey);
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
  let duplicateSpawnCellCount = 0;
  const zoneByTeam = new Map(arena.entryZones.map((z) => [z.team, z]));
  const occupiedCells = new Map<string, string>();
  for (const tank of arena.tanks) {
    const cellKey = `${tank.x},${tank.y}`;
    const prior = occupiedCells.get(cellKey);
    if (prior) {
      duplicateSpawnCellCount++;
      findings.push({
        severity: "error",
        code: "DUPLICATE_TANK_CELL",
        message: `Spawn "${tank.id}" shares cell (${tank.x},${tank.y}) with "${prior}".`,
      });
    } else {
      occupiedCells.set(cellKey, tank.id);
    }

    if (tank.headingMdeg < 0 || tank.headingMdeg >= 360_000) {
      findings.push({
        severity: "error",
        code: "INVALID_TANK_HEADING",
        message: `Spawn "${tank.id}" heading_mdeg (${tank.headingMdeg}) is outside 0..359999.`,
      });
    }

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

  let invalidModeCount = 0;
  for (const m of arena.modes) {
    if (
      m.radiusCells < 1 ||
      m.radiusCells > MAX_HOLD_RADIUS_CELLS ||
      m.holdMs < MIN_HOLD_MS ||
      m.holdMs > MAX_HOLD_MS ||
      m.holdMs % 1000 !== 0
    ) {
      invalidModeCount++;
      findings.push({
        severity: "error",
        code: "HOLD_MODE_INVALID_BOUNDS",
        message: `Mode "${m.mode}" on "${m.spot}" violates canonical radius (1..${MAX_HOLD_RADIUS_CELLS}) or hold_ms (${MIN_HOLD_MS}..${MAX_HOLD_MS} whole s).`,
      });
    }
    const spot = arena.keySpots.find((k) => k.name === m.spot);
    if (spot) {
      const hitZone = holdSquareOverlapsEntryZone(
        spot.x,
        spot.y,
        m.radiusCells,
        arena.cols,
        arena.rows,
        arena.entryZones,
      );
      if (hitZone) {
        invalidModeCount++;
        findings.push({
          severity: "error",
          code: "HOLD_OVERLAPS_ENTRY_ZONE",
          message: `Hold square for "${m.spot}" (r=${m.radiusCells}) overlaps ${hitZone.team} entry zone.`,
        });
      }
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
    duplicateSpawnCellCount,
    invalidModeCount,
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

  // 1. Prune dangling, self-loop & duplicate waypoint edges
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

  // 3. Collision-free snap of out-of-zone / colliding spawns + heading normalization
  const zoneByTeam = new Map(arena.entryZones.map((z) => [z.team, z]));
  const rawTanks = Array.isArray(def.tanks) ? (def.tanks as Array<Record<string, unknown>>) : [];
  const occupied = new Set<string>();
  for (const tank of rawTanks) {
    const team = String(tank.team ?? "");
    const zone = zoneByTeam.get(team);
    const minX = zone ? Math.max(0, Math.min(zone.x0, zone.x1)) : 0;
    const maxX = zone ? Math.min(arena.cols - 1, Math.max(zone.x0, zone.x1)) : arena.cols - 1;
    const minY = zone ? Math.max(0, Math.min(zone.y0, zone.y1)) : 0;
    const maxY = zone ? Math.min(arena.rows - 1, Math.max(zone.y0, zone.y1)) : arena.rows - 1;
    const rawX = Number(tank.x ?? 0);
    const rawY = Number(tank.y ?? 0);
    const cx = Number.isFinite(rawX) ? Math.round(rawX) : minX;
    const cy = Number.isFinite(rawY) ? Math.round(rawY) : minY;
    const cell = pickFreeCellInBounds(cx, cy, minX, maxX, minY, maxY, occupied);
    occupied.add(`${cell.x},${cell.y}`);
    if (!Number.isFinite(rawX) || !Number.isFinite(rawY) || cell.x !== cx || cell.y !== cy) {
      tank.x = cell.x;
      tank.y = cell.y;
      fixedCount++;
    }
    const rawHdgNum = Number(tank.heading_mdeg ?? 0);
    const rawHdg = Number.isFinite(rawHdgNum) ? Math.round(rawHdgNum) : -1;
    if (!Number.isFinite(rawHdgNum) || rawHdg < 0 || rawHdg >= 360_000) {
      tank.heading_mdeg = Number.isFinite(rawHdgNum)
        ? ((rawHdg % 360_000) + 360_000) % 360_000
        : 0;
      fixedCount++;
    }
  }

  // 4. Normalize Hold mode canonical radius_cells (including entry-zone clearance) & hold_ms bounds
  const spotByName = new Map(arena.keySpots.map((sp) => [sp.name, sp]));
  const rawModes = Array.isArray(def.modes) ? (def.modes as Array<Record<string, unknown>>) : [];
  for (const m of rawModes) {
    const rawR = Number(m.radius_cells ?? 0);
    const r = Number.isFinite(rawR) ? Math.round(rawR) : 0;
    let nextR = Math.max(1, Math.min(MAX_HOLD_RADIUS_CELLS, r));
    const spotName = String(m.spot ?? "");
    const spot = spotByName.get(spotName);
    if (
      spot &&
      holdSquareOverlapsEntryZone(
        spot.x,
        spot.y,
        nextR,
        arena.cols,
        arena.rows,
        arena.entryZones,
      ) !== null
    ) {
      let candidate = nextR - 1;
      while (
        candidate >= 1 &&
        holdSquareOverlapsEntryZone(
          spot.x,
          spot.y,
          candidate,
          arena.cols,
          arena.rows,
          arena.entryZones,
        ) !== null
      ) {
        candidate--;
      }
      if (candidate >= 1) {
        nextR = candidate;
      }
    }
    if (!Number.isFinite(rawR) || nextR !== r) {
      m.radius_cells = nextR;
      fixedCount++;
    }
    const rawH = Number(m.hold_ms ?? 0);
    const h = Number.isFinite(rawH) ? Math.round(rawH) : 0;
    const snappedH = Math.max(
      MIN_HOLD_MS,
      Math.min(MAX_HOLD_MS, Math.round(h / 1000) * 1000),
    );
    if (!Number.isFinite(rawH) || snappedH !== h) {
      m.hold_ms = snappedH;
      fixedCount++;
    }
  }

  return { doc: fixedCount > 0 ? (cloned as JsonValue) : doc, fixedCount };
}

export interface ArenaHoldContestationWindow {
  modeIndex: number;
  spotName: string;
  holdSeconds: number;
  redTankS: number;
  blueTankS: number;
  firstArrivalTeam: "red" | "blue" | "tie";
  arrivalAdvantageS: number;
  earliestCaptureWindowS: number;
  contestMarginS: number;
  contestedBeforeCapture: boolean;
}

export interface ArenaMatchFairnessReport {
  redSpawnCount: number;
  blueSpawnCount: number;
  spawnDelta: number;
  redEntryAreaCells: number;
  blueEntryAreaCells: number;
  entryAreaDeltaPct: number;
  minSpotSeparationM: number;
  maxArrivalAdvantageS: number;
  uncontestableModeCount: number;
  holdWindows: ArenaHoldContestationWindow[];
  matchFairnessScore: number;
  fairnessGrade: "A" | "B" | "C" | "D";
  findings: ArenaRouteFinding[];
}

function roundIntAwayArena(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/**
 * Evaluate Arena competitive match fairness: team spawn parity, entry-zone area
 * symmetry, objective key-spot separation, and Hold-Mode contestation windows
 * (whether the slower team can physically arrive before the faster team finishes capturing).
 */
export function analyzeArenaMatchFairness(
  doc: JsonValue | null,
): ArenaMatchFairnessReport | null {
  if (!doc) return null;
  const arena = parseArenaPack(doc);
  const routeAudit = auditArenaRoutes(doc);
  if (!arena || !routeAudit) return null;

  let redSpawnCount = 0;
  let blueSpawnCount = 0;
  for (const t of arena.tanks) {
    if (t.team === "red") redSpawnCount++;
    else if (t.team === "blue") blueSpawnCount++;
  }
  const spawnDelta = Math.abs(redSpawnCount - blueSpawnCount);

  let redEntryAreaCells = 0;
  let blueEntryAreaCells = 0;
  for (const z of arena.entryZones) {
    const w = Math.abs(z.x1 - z.x0) + 1;
    const h = Math.abs(z.y1 - z.y0) + 1;
    const area = w * h;
    if (z.team === "red") redEntryAreaCells += area;
    else if (z.team === "blue") blueEntryAreaCells += area;
  }
  const maxEntryArea = Math.max(redEntryAreaCells, blueEntryAreaCells);
  const entryAreaDeltaPct =
    maxEntryArea > 0
      ? roundIntAwayArena((Math.abs(redEntryAreaCells - blueEntryAreaCells) / maxEntryArea) * 100)
      : 0;

  let minSpotSeparationM = 0;
  if (arena.keySpots.length >= 2) {
    let minD = Infinity;
    for (let i = 0; i < arena.keySpots.length; i++) {
      for (let j = i + 1; j < arena.keySpots.length; j++) {
        const d = distM(arena.keySpots[i]!, arena.keySpots[j]!, arena.cellCm);
        if (d < minD) minD = d;
      }
    }
    minSpotSeparationM = Number.isFinite(minD) ? roundIntAwayArena(minD) : 0;
  }

  const timingBySpot = new Map(routeAudit.objectives.map((o) => [o.spotName, o]));
  const holdWindows: ArenaHoldContestationWindow[] = [];
  let maxArrivalAdvantageS = 0;
  let uncontestableModeCount = 0;

  for (let i = 0; i < arena.modes.length; i++) {
    const mode = arena.modes[i]!;
    const timing = timingBySpot.get(mode.spot);
    const redTankS = timing?.redTankS ?? 0;
    const blueTankS = timing?.blueTankS ?? 0;
    const holdSeconds = roundIntAwayArena(mode.holdMs / 1000);
    const arrivalAdvantageS = Math.abs(redTankS - blueTankS);
    const firstArrivalTeam: "red" | "blue" | "tie" =
      arrivalAdvantageS <= 3 ? "tie" : redTankS < blueTankS ? "red" : "blue";
    const earliestCaptureWindowS = Math.min(redTankS, blueTankS) + holdSeconds;
    const contestMarginS = earliestCaptureWindowS - Math.max(redTankS, blueTankS);
    const contestedBeforeCapture = contestMarginS > 0;
    if (arrivalAdvantageS > maxArrivalAdvantageS) maxArrivalAdvantageS = arrivalAdvantageS;
    if (!contestedBeforeCapture) uncontestableModeCount++;

    holdWindows.push({
      modeIndex: i,
      spotName: mode.spot,
      holdSeconds,
      redTankS,
      blueTankS,
      firstArrivalTeam,
      arrivalAdvantageS,
      earliestCaptureWindowS,
      contestMarginS,
      contestedBeforeCapture,
    });
  }

  const findings: ArenaRouteFinding[] = [];
  let score = 100;

  if (spawnDelta > 0) {
    score -= 25;
    findings.push({
      severity: "error",
      code: "UNEQUAL_TEAM_SPAWNS",
      message: `Unequal team force count: Red ${redSpawnCount} vs Blue ${blueSpawnCount}.`,
    });
  }
  if (uncontestableModeCount > 0) {
    score -= Math.min(40, uncontestableModeCount * 20);
    for (const hw of holdWindows) {
      if (!hw.contestedBeforeCapture) {
        findings.push({
          severity: "error",
          code: "UNCONTESTABLE_HOLD_MODE",
          message: `Hold on "${hw.spotName}" (${hw.holdSeconds}s) completes before the slower team can arrive (${hw.arrivalAdvantageS}s skew).`,
        });
      }
    }
  }
  if (maxArrivalAdvantageS > 15) {
    score -= 15;
    findings.push({
      severity: "warning",
      code: "SEVERE_ARRIVAL_SKEW",
      message: `Team tank arrival skew reaches ${maxArrivalAdvantageS}s (recommend <= 15s).`,
    });
  }
  if (redEntryAreaCells > 0 && blueEntryAreaCells > 0 && entryAreaDeltaPct > 25) {
    score -= 10;
    findings.push({
      severity: "warning",
      code: "ASYMMETRIC_ENTRY_ZONES",
      message: `Entry zone footprint differs by ${entryAreaDeltaPct}% (Red ${redEntryAreaCells} vs Blue ${blueEntryAreaCells} cells).`,
    });
  }
  if (arena.keySpots.length >= 2 && minSpotSeparationM < 250) {
    score -= 10;
    findings.push({
      severity: "warning",
      code: "CLUSTERED_KEY_SPOTS",
      message: `Closest key spots are only ${minSpotSeparationM}m apart (recommend >= 250m).`,
    });
  }
  if (holdWindows.length === 0) {
    score -= 10;
    findings.push({
      severity: "warning",
      code: "NO_HOLD_OBJECTIVES",
      message: "Arena defines zero Hold capture objectives.",
    });
  }

  const matchFairnessScore = Math.max(0, score);
  const fairnessGrade: "A" | "B" | "C" | "D" =
    matchFairnessScore >= 90
      ? "A"
      : matchFairnessScore >= 75
        ? "B"
        : matchFairnessScore >= 60
          ? "C"
          : "D";

  return {
    redSpawnCount,
    blueSpawnCount,
    spawnDelta,
    redEntryAreaCells,
    blueEntryAreaCells,
    entryAreaDeltaPct,
    minSpotSeparationM,
    maxArrivalAdvantageS,
    uncontestableModeCount,
    holdWindows,
    matchFairnessScore,
    fairnessGrade,
    findings,
  };
}

/**
 * 1-click Arena fairness auto-balancer: mirrors asymmetric entry zones, mirrors
 * unequal Red->Blue spawns, widens uncontestable hold durations to a 15s contest
 * margin, and seeds a 60s hold objective if none exist.
 */
export function autoBalanceArenaFairness(
  doc: JsonValue,
): { doc: JsonValue; fixesCount: number } {
  const fairness = analyzeArenaMatchFairness(doc);
  const arena = parseArenaPack(doc);
  if (!fairness || !arena) return { doc, fixesCount: 0 };

  let workDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  let fixesCount = 0;

  // 1. Mirror Red entry zone onto Blue if footprint differs > 25%
  if (fairness.redEntryAreaCells > 0 && fairness.entryAreaDeltaPct > 25) {
    const entries = (workDoc as Record<string, unknown>).entries as
      | Record<string, Record<string, unknown>>
      | undefined;
    const def = entries?.[arena.entryId]?.def as Record<string, unknown> | undefined;
    const rawZones = Array.isArray(def?.entry_zones)
      ? (def!.entry_zones as Array<Record<string, unknown>>)
      : [];
    const redZone = rawZones.find((z) => String(z.team ?? "") === "red");
    const blueZone = rawZones.find((z) => String(z.team ?? "") === "blue");
    if (redZone && blueZone) {
      const rx0 = Number(redZone.x0 ?? 0);
      const rx1 = Number(redZone.x1 ?? 0);
      const ry0 = Number(redZone.y0 ?? 0);
      const ry1 = Number(redZone.y1 ?? 0);
      blueZone.x0 = Math.max(0, arena.cols - 1 - Math.max(rx0, rx1));
      blueZone.x1 = Math.min(arena.cols - 1, arena.cols - 1 - Math.min(rx0, rx1));
      blueZone.y0 = ry0;
      blueZone.y1 = ry1;
      fixesCount++;
    }
  }

  // 2. Mirror Red spawns to Blue if spawn counts differ
  if (fairness.spawnDelta > 0 && fairness.redSpawnCount > 0) {
    workDoc = mirrorRedToBlueSpawns(workDoc);
    fixesCount++;
  }

  // 3. Raise uncontestable Hold durations to >= arrivalAdvantageS + 15s (rounded up to 5s step)
  const entries = (workDoc as Record<string, unknown>).entries as
    | Record<string, Record<string, unknown>>
    | undefined;
  const def = entries?.[arena.entryId]?.def as Record<string, unknown> | undefined;
  if (def) {
    const rawModes = Array.isArray(def.modes) ? (def.modes as Array<Record<string, unknown>>) : [];
    for (const hw of fairness.holdWindows) {
      if (!hw.contestedBeforeCapture && rawModes[hw.modeIndex]) {
        const targetSec = Math.ceil((hw.arrivalAdvantageS + 15) / 5) * 5;
        const nextMs = Math.max(MIN_HOLD_MS, Math.min(MAX_HOLD_MS, targetSec * 1000));
        rawModes[hw.modeIndex]!.hold_ms = nextMs;
        fixesCount++;
      }
    }
    if (rawModes.length === 0 && arena.keySpots.length > 0) {
      def.modes = [
        {
          mode: "hold",
          spot: arena.keySpots[0]!.name,
          radius_cells: 6,
          hold_ms: 60_000,
        },
      ];
      fixesCount++;
    }
  }

  return { doc: fixesCount > 0 ? workDoc : doc, fixesCount };
}

// =========================================================================
// Unified Arena Geometry, Route & Match Fairness Readiness Scorecard
// & 1-Click 4-Stage Full Arena Healer (PR 211 / Engine #93)
// =========================================================================

export type ArenaReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface ArenaReadinessFinding {
  severity: "error" | "warning";
  code: string;
  autoFixable: boolean;
  message: string;
}

export interface ArenaReadinessReport {
  isArenaPack: boolean;
  arenaId: string;
  redSpawnCount: number;
  blueSpawnCount: number;
  waypointNodeCount: number;
  waypointEdgeCount: number;
  componentCount: number;
  keySpotCount: number;
  holdModeCount: number;
  routeHealthScore: number;
  matchFairnessScore: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  manualActionCount: number;
  readinessScore: number;
  grade: ArenaReadinessGrade;
  readyForRelease: boolean;
  findings: ArenaReadinessFinding[];
}

export interface ArenaFullHealResult {
  doc: JsonValue;
  changed: boolean;
  synthesizedAnchors: number;
  connectedOffRoadSpots: number;
  healedGraphAndSpawns: number;
  balancedFairnessFixes: number;
  totalActions: number;
  beforeReadiness: ArenaReadinessReport;
  afterReadiness: ArenaReadinessReport;
}

function arenaReadinessGrade(score: number): ArenaReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function slugifySpurId(name: string): string {
  const cleaned = name
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned ? `spur_${cleaned}` : "spur_spot";
}

/**
 * Unified release-readiness scorecard spanning Arena structural completeness,
 * Dijkstra road-network route health, and competitive Hold-Mode match fairness.
 */
export function analyzeArenaReadiness(doc: JsonValue | null): ArenaReadinessReport {
  const arena = doc ? parseArenaPack(doc) : null;
  if (!arena) {
    return {
      isArenaPack: false,
      arenaId: "",
      redSpawnCount: 0,
      blueSpawnCount: 0,
      waypointNodeCount: 0,
      waypointEdgeCount: 0,
      componentCount: 0,
      keySpotCount: 0,
      holdModeCount: 0,
      routeHealthScore: 0,
      matchFairnessScore: 0,
      totalErrors: 0,
      totalWarnings: 0,
      autoFixableCount: 0,
      manualActionCount: 0,
      readinessScore: 0,
      grade: "F",
      readyForRelease: false,
      findings: [],
    };
  }

  const routeAudit = auditArenaRoutes(doc);
  const fairness = analyzeArenaMatchFairness(doc);
  const findings: ArenaReadinessFinding[] = [];
  let penalty = 0;

  const pushFinding = (
    severity: "error" | "warning",
    code: string,
    autoFixable: boolean,
    message: string,
    pts: number,
  ) => {
    findings.push({ severity, code, autoFixable, message });
    penalty += pts;
  };

  const hasRedZone = arena.entryZones.some((z) => z.team === "red");
  const hasBlueZone = arena.entryZones.some((z) => z.team === "blue");
  if (!hasRedZone) {
    pushFinding("error", "MISSING_RED_ENTRY_ZONE", true, "Arena is missing a red team entry zone.", 20);
  }
  if (!hasBlueZone) {
    pushFinding("error", "MISSING_BLUE_ENTRY_ZONE", true, "Arena is missing a blue team entry zone.", 20);
  }
  if (arena.keySpots.length === 0) {
    pushFinding("error", "NO_KEY_SPOTS", true, "Arena defines zero tactical key spots.", 20);
  }
  if (arena.waypointNodes.length === 0) {
    pushFinding("error", "NO_WAYPOINT_NODES", true, "Arena defines zero waypoint road nodes.", 20);
  }
  if (arena.tanks.length === 0) {
    pushFinding("error", "NO_ARENA_SPAWNS", true, "Arena defines zero team tank spawns.", 20);
  }
  if (arena.tanks.length > MAX_ARENA_UNITS) {
    pushFinding(
      "error",
      "TOO_MANY_ARENA_SPAWNS",
      true,
      `Arena defines ${arena.tanks.length} spawns, exceeding canonical cap (${MAX_ARENA_UNITS}).`,
      16,
    );
  }
  const spotNames = new Set(arena.keySpots.map((k) => k.name));
  for (const m of arena.modes) {
    if (!spotNames.has(m.spot)) {
      pushFinding(
        "error",
        "MODE_UNKNOWN_SPOT",
        true,
        `Mode "${m.mode}" references unknown key spot "${m.spot}".`,
        16,
      );
    }
  }

  if (routeAudit) {
    for (const rf of routeAudit.findings) {
      const autoFixable = rf.code !== "ROAD_ARRIVAL_IMBALANCE";
      pushFinding(rf.severity, rf.code, autoFixable, rf.message, rf.severity === "error" ? 16 : 6);
    }
  }
  if (fairness) {
    for (const ff of fairness.findings) {
      const autoFixable =
        ff.code === "UNEQUAL_TEAM_SPAWNS" ||
        ff.code === "UNCONTESTABLE_HOLD_MODE" ||
        ff.code === "ASYMMETRIC_ENTRY_ZONES" ||
        ff.code === "NO_HOLD_OBJECTIVES";
      pushFinding(ff.severity, ff.code, autoFixable, ff.message, ff.severity === "error" ? 16 : 6);
    }
  }

  const totalErrors = findings.filter((f) => f.severity === "error").length;
  const totalWarnings = findings.length - totalErrors;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;
  const manualActionCount = findings.length - autoFixableCount;
  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const grade = arenaReadinessGrade(readinessScore);
  const readyForRelease = totalErrors === 0 && readinessScore >= 85;

  return {
    isArenaPack: true,
    arenaId: arena.entryId,
    redSpawnCount: fairness?.redSpawnCount ?? 0,
    blueSpawnCount: fairness?.blueSpawnCount ?? 0,
    waypointNodeCount: arena.waypointNodes.length,
    waypointEdgeCount: arena.waypointEdges.length,
    componentCount: routeAudit?.componentCount ?? 0,
    keySpotCount: arena.keySpots.length,
    holdModeCount: arena.modes.length,
    routeHealthScore: routeAudit?.routeHealthScore ?? 100,
    matchFairnessScore: fairness?.matchFairnessScore ?? 100,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    manualActionCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
  };
}

/**
 * 1-Click 4-Stage Full Arena Healer:
 * 1) Synthesizes missing structural anchors (entry zones, key spots, waypoint spine, spawns, dangling mode spots)
 * 2) Connects off-road key spots (> 250m from nearest waypoint) via new spur nodes & road edges
 * 3) Repairs waypoint graph edges/components, spawn zones/collisions/headings, and Hold bounds
 * 4) Auto-balances entry zone footprints, mirrored Red->Blue spawns, and contestable Hold windows
 */
export function healArenaFull(doc: JsonValue): ArenaFullHealResult {
  const beforeReadiness = analyzeArenaReadiness(doc);
  if (!beforeReadiness.isArenaPack || beforeReadiness.autoFixableCount === 0) {
    return {
      doc: JSON.parse(JSON.stringify(doc)) as JsonValue,
      changed: false,
      synthesizedAnchors: 0,
      connectedOffRoadSpots: 0,
      healedGraphAndSpawns: 0,
      balancedFairnessFixes: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
    };
  }

  let workingDoc: JsonValue = JSON.parse(JSON.stringify(doc)) as JsonValue;
  let synthesizedAnchors = 0;
  let connectedOffRoadSpots = 0;
  let healedGraphAndSpawns = 0;
  let balancedFairnessFixes = 0;

  const getArenaDef = (d: JsonValue): { arena: ArenaModel; def: Record<string, unknown> } | null => {
    const a = parseArenaPack(d);
    if (!a) return null;
    const entries = (d as Record<string, unknown>).entries as
      | Record<string, Record<string, unknown>>
      | undefined;
    const def = entries?.[a.entryId]?.def as Record<string, unknown> | undefined;
    if (!def) return null;
    return { arena: a, def };
  };

  // Stage 1: Structural anchors
  {
    const ctx = getArenaDef(workingDoc);
    if (ctx) {
      const { arena, def } = ctx;
      const depth = Math.min(15, Math.max(4, Math.floor(arena.cols / 16)));
      if (!Array.isArray(def.entry_zones)) def.entry_zones = [];
      const zones = def.entry_zones as Array<Record<string, unknown>>;
      if (!zones.some((z) => String(z.team ?? "") === "red")) {
        zones.push({ team: "red", x0: 0, y0: 0, x1: depth, y1: arena.rows - 1 });
        synthesizedAnchors++;
      }
      if (!zones.some((z) => String(z.team ?? "") === "blue")) {
        zones.push({
          team: "blue",
          x0: Math.max(0, arena.cols - 1 - depth),
          y0: 0,
          x1: arena.cols - 1,
          y1: arena.rows - 1,
        });
        synthesizedAnchors++;
      }

      if (!Array.isArray(def.key_spots)) def.key_spots = [];
      const spots = def.key_spots as Array<Record<string, unknown>>;
      if (spots.length === 0) {
        spots.push({
          name: "The Crossroads",
          x: Math.floor(arena.cols / 2),
          y: Math.floor(arena.rows / 2),
        });
        synthesizedAnchors++;
      }

      if (!def.waypoints || typeof def.waypoints !== "object" || Array.isArray(def.waypoints)) {
        def.waypoints = { nodes: [], edges: [] };
      }
      const wp = def.waypoints as Record<string, unknown>;
      if (!Array.isArray(wp.nodes)) wp.nodes = [];
      if (!Array.isArray(wp.edges)) wp.edges = [];
      const wpNodes = wp.nodes as Array<Record<string, unknown>>;
      const wpEdges = wp.edges as Array<[string, string]>;
      if (wpNodes.length === 0) {
        const midX = Math.floor(arena.cols / 2);
        const midY = Math.floor(arena.rows / 2);
        const redX = Math.min(arena.cols - 1, Math.max(1, Math.floor(depth / 2)));
        const blueX = Math.max(0, arena.cols - 1 - redX);
        wpNodes.push(
          { id: "muster_red", x: redX, y: midY },
          { id: "xroads", x: midX, y: midY },
          { id: "muster_blue", x: blueX, y: midY },
        );
        wpEdges.push(["muster_red", "xroads"], ["xroads", "muster_blue"]);
        synthesizedAnchors++;
      }

      const validSpotNames = new Set(spots.map((s) => String(s.name ?? "")));
      const firstSpotName = String(spots[0]?.name ?? "The Crossroads");
      if (Array.isArray(def.modes)) {
        for (const mRaw of def.modes) {
          if (!mRaw || typeof mRaw !== "object" || Array.isArray(mRaw)) continue;
          const m = mRaw as Record<string, unknown>;
          if (!validSpotNames.has(String(m.spot ?? ""))) {
            m.spot = firstSpotName;
            synthesizedAnchors++;
          }
        }
      }

      if (!Array.isArray(def.tanks)) def.tanks = [];
      const tanks = def.tanks as Array<Record<string, unknown>>;
      if (tanks.length > MAX_ARENA_UNITS) {
        const half = Math.floor(MAX_ARENA_UNITS / 2);
        const reds = tanks.filter((t) => String(t.team ?? "") === "red").slice(0, half);
        const blues = tanks.filter((t) => String(t.team ?? "") === "blue").slice(0, MAX_ARENA_UNITS - reds.length);
        def.tanks = [...reds, ...blues];
        synthesizedAnchors++;
      } else if (tanks.length === 0) {
        const redZ = zones.find((z) => String(z.team ?? "") === "red");
        const rx = redZ
          ? Math.floor((Number(redZ.x0 ?? 0) + Number(redZ.x1 ?? depth)) / 2)
          : Math.floor(depth / 2);
        const midY = Math.floor(arena.rows / 2);
        const bx = Math.max(0, arena.cols - 1 - rx);
        tanks.push(
          { id: "red_1", name: "Red Tank 1", team: "red", x: rx, y: midY, heading_mdeg: 90_000, unit: "tacsim.unit.line_tank" },
          { id: "red_2", name: "Red Tank 2", team: "red", x: rx, y: Math.max(0, midY - 2), heading_mdeg: 90_000, unit: "tacsim.unit.line_tank" },
          { id: "blue_1", name: "Blue Tank 1", team: "blue", x: bx, y: midY, heading_mdeg: 270_000, unit: "tacsim.unit.line_tank" },
          { id: "blue_2", name: "Blue Tank 2", team: "blue", x: bx, y: Math.max(0, midY - 2), heading_mdeg: 270_000, unit: "tacsim.unit.line_tank" },
        );
        synthesizedAnchors++;
      } else {
        const reds = tanks.filter((t) => String(t.team ?? "") === "red");
        const blues = tanks.filter((t) => String(t.team ?? "") === "blue");
        if (reds.length === 0 && blues.length > 0) {
          for (let i = 0; i < blues.length; i++) {
            const b = blues[i]!;
            const bx = Number(b.x ?? 0);
            const by = Number(b.y ?? 0);
            const bHdg = Number(b.heading_mdeg ?? 270_000);
            tanks.push({
              id: `red_${i + 1}`,
              name: `Red Tank ${i + 1}`,
              team: "red",
              x: Math.max(0, Math.min(arena.cols - 1, arena.cols - 1 - bx)),
              y: by,
              heading_mdeg: (360_000 - (bHdg % 360_000)) % 360_000,
              unit: String(b.unit ?? "tacsim.unit.line_tank"),
            });
          }
          synthesizedAnchors++;
        }
      }
    }
  }

  // Stage 2: Connect off-road key spots (> 250m from nearest road waypoint) via spur waypoints
  {
    const ctx = getArenaDef(workingDoc);
    if (ctx) {
      const { arena, def } = ctx;
      const wp = (def.waypoints ?? { nodes: [], edges: [] }) as Record<string, unknown>;
      const rawNodes = Array.isArray(wp.nodes) ? (wp.nodes as Array<Record<string, unknown>>) : [];
      const rawEdges = Array.isArray(wp.edges) ? (wp.edges as Array<[string, string]>) : [];
      const liveNodes: ArenaWaypointNode[] = arena.waypointNodes.map((n) => ({ ...n }));
      const usedIds = new Set(liveNodes.map((n) => n.id));

      for (const spot of arena.keySpots) {
        const hit = nearestNode(liveNodes, spot, arena.cellCm);
        if (hit && hit.distanceM > MAX_KEY_SPOT_ROAD_GAP_M) {
          const baseId = slugifySpurId(spot.name);
          let spurId = baseId;
          let suffix = 2;
          while (usedIds.has(spurId)) {
            spurId = `${baseId}_${suffix}`;
            suffix++;
          }
          usedIds.add(spurId);
          const newNode: ArenaWaypointNode = { id: spurId, x: spot.x, y: spot.y };
          liveNodes.push(newNode);
          rawNodes.push({ id: spurId, x: spot.x, y: spot.y });
          rawEdges.push([hit.node.id, spurId]);
          connectedOffRoadSpots++;
        }
      }
      if (connectedOffRoadSpots > 0) {
        wp.nodes = rawNodes;
        wp.edges = rawEdges;
        def.waypoints = wp;
      }
    }
  }

  // Stage 3: Heal waypoint graph, spawns, headings & Hold mode bounds
  const graphHeal = healArenaGraphAndSpawns(workingDoc);
  if (graphHeal.fixedCount > 0) {
    workingDoc = graphHeal.doc;
    healedGraphAndSpawns += graphHeal.fixedCount;
  }

  // Stage 4: Auto-balance match fairness & re-snap any newly mirrored/seeded items
  const fairHeal = autoBalanceArenaFairness(workingDoc);
  if (fairHeal.fixesCount > 0) {
    workingDoc = fairHeal.doc;
    balancedFairnessFixes += fairHeal.fixesCount;
    const postGraphHeal = healArenaGraphAndSpawns(workingDoc);
    if (postGraphHeal.fixedCount > 0) {
      workingDoc = postGraphHeal.doc;
      healedGraphAndSpawns += postGraphHeal.fixedCount;
    }
  }

  const afterReadiness = analyzeArenaReadiness(workingDoc);
  const totalActions =
    synthesizedAnchors + connectedOffRoadSpots + healedGraphAndSpawns + balancedFairnessFixes;

  return {
    doc: workingDoc,
    changed: totalActions > 0,
    synthesizedAnchors,
    connectedOffRoadSpots,
    healedGraphAndSpawns,
    balancedFairnessFixes,
    totalActions,
    beforeReadiness,
    afterReadiness,
  };
}

// =========================================================================
// Multi-Pack Arena Map Suite Diversity, Scale & Competitive Balance Benchmark
// (PR 263 / Engine #145)
// =========================================================================

export type ArenaScaleTier = "compact" | "medium" | "large";
export type ArenaPacingTier = "none" | "rapid" | "standard" | "endurance";

export type ArenaSuiteFindingCode =
  | "EMPTY_ARENA_SUITE"
  | "ARENA_NOT_READY"
  | "DUPLICATE_ARENA_ID"
  | "DUPLICATE_ARENA_LABEL"
  | "DUPLICATE_ARENA_REGION"
  | "NARROW_SCALE_VARIETY"
  | "NARROW_PACING_VARIETY"
  | "NARROW_UNIT_ROSTER";

export interface ArenaSuitePackInput {
  packId: string;
  doc: JsonValue;
}

export interface ArenaSuiteFinding {
  severity: "error" | "warning";
  code: ArenaSuiteFindingCode;
  arenaId: string;
  message: string;
}

export interface ArenaSuiteMapEntry {
  packId: string;
  entryId: string;
  label: string;
  region: string;
  widthM: number;
  heightM: number;
  scaleTier: ArenaScaleTier;
  pacingTier: ArenaPacingTier;
  primaryHoldSeconds: number;
  redSpawns: number;
  blueSpawns: number;
  totalSpawns: number;
  holdModeCount: number;
  keySpotCount: number;
  distinctUnitHulls: string[];
  routeHealthScore: number;
  matchFairnessScore: number;
  readinessScore: number;
  grade: ArenaReadinessGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
}

export interface ArenaSuiteBenchmarkReport {
  totalMaps: number;
  readyMapCount: number;
  blockedMapCount: number;
  totalSpawns: number;
  averageReadinessScore: number;
  averageFairnessScore: number;
  averageRouteScore: number;
  scaleCounts: Record<ArenaScaleTier, number>;
  pacingCounts: Record<ArenaPacingTier, number>;
  coveredScaleTiers: ArenaScaleTier[];
  missingScaleTiers: ArenaScaleTier[];
  coveredPacingTiers: Exclude<ArenaPacingTier, "none">[];
  missingPacingTiers: Exclude<ArenaPacingTier, "none">[];
  distinctUnitHulls: string[];
  distinctRegions: string[];
  errorCount: number;
  warningCount: number;
  playlistScore: number;
  grade: ArenaReadinessGrade;
  maps: ArenaSuiteMapEntry[];
  findings: ArenaSuiteFinding[];
  summary: string;
  markdownReport: string;
}

const ALL_SCALE_TIERS: readonly ArenaScaleTier[] = ["compact", "medium", "large"];
const ALL_PACING_TIERS: readonly Exclude<ArenaPacingTier, "none">[] = [
  "rapid",
  "standard",
  "endurance",
];

function cmpOrdinalArena(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function classifyArenaScaleTier(widthM: number, heightM: number): ArenaScaleTier {
  const spanM = Math.max(widthM, heightM);
  if (spanM < 2000) return "compact";
  if (spanM < 4000) return "medium";
  return "large";
}

function classifyArenaPacingTier(
  holdModeCount: number,
  primaryHoldSeconds: number,
): ArenaPacingTier {
  if (holdModeCount <= 0) return "none";
  if (primaryHoldSeconds <= 90) return "rapid";
  if (primaryHoldSeconds <= 150) return "standard";
  return "endurance";
}

/**
 * Benchmarks a suite of tactical arena packs across scale tiers, Hold-mode
 * pacing diversity, unit hull roster variety, duplicate ID/label/region
 * collisions, and per-map release readiness.
 */
export function benchmarkArenaSuite(
  packs: readonly ArenaSuitePackInput[],
): ArenaSuiteBenchmarkReport {
  const maps: ArenaSuiteMapEntry[] = [];
  const scaleCounts: Record<ArenaScaleTier, number> = {
    compact: 0,
    medium: 0,
    large: 0,
  };
  const pacingCounts: Record<ArenaPacingTier, number> = {
    none: 0,
    rapid: 0,
    standard: 0,
    endurance: 0,
  };
  const allHulls = new Set<string>();
  const allRegions = new Set<string>();

  const idOwners = new Map<string, string[]>();
  const labelOwners = new Map<string, { display: string; ids: string[] }>();
  const regionOwners = new Map<string, { display: string; ids: string[] }>();

  for (let i = 0; i < packs.length; i++) {
    const input = packs[i];
    if (!input || !input.doc) continue;
    const arena = parseArenaPack(input.doc);
    if (!arena) continue;

    const readiness = analyzeArenaReadiness(input.doc);
    const widthM = roundIntAwayArena((arena.cols * arena.cellCm) / 100);
    const heightM = roundIntAwayArena((arena.rows * arena.cellCm) / 100);
    const scaleTier = classifyArenaScaleTier(widthM, heightM);
    const primaryHoldSeconds =
      arena.modes.length > 0 ? roundIntAwayArena(arena.modes[0]!.holdMs / 1000) : 0;
    const pacingTier = classifyArenaPacingTier(arena.modes.length, primaryHoldSeconds);

    const hullSet = new Set<string>();
    let redSpawns = 0;
    let blueSpawns = 0;
    for (const tank of arena.tanks) {
      if (tank.team === "red") redSpawns++;
      else if (tank.team === "blue") blueSpawns++;
      const unitId = tank.unit.trim();
      if (unitId) {
        hullSet.add(unitId);
        allHulls.add(unitId);
      }
    }

    const distinctUnitHulls = Array.from(hullSet).sort(cmpOrdinalArena);
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || arena.entryId || `arena_${i + 1}`;
    const trimmedRegion = arena.region.trim();
    const trimmedLabel = arena.label.trim() || arena.entryId;

    if (trimmedRegion) {
      allRegions.add(trimmedRegion);
    }

    scaleCounts[scaleTier]++;
    pacingCounts[pacingTier]++;

    const ownerPacks = idOwners.get(arena.entryId) ?? [];
    ownerPacks.push(packId);
    idOwners.set(arena.entryId, ownerPacks);

    const lowerLabel = trimmedLabel.toLowerCase();
    const labelBucket = labelOwners.get(lowerLabel) ?? { display: trimmedLabel, ids: [] };
    labelBucket.ids.push(arena.entryId);
    labelOwners.set(lowerLabel, labelBucket);

    if (trimmedRegion) {
      const lowerRegion = trimmedRegion.toLowerCase();
      const regionBucket = regionOwners.get(lowerRegion) ?? { display: trimmedRegion, ids: [] };
      regionBucket.ids.push(arena.entryId);
      regionOwners.set(lowerRegion, regionBucket);
    }

    maps.push({
      packId,
      entryId: arena.entryId,
      label: trimmedLabel,
      region: trimmedRegion,
      widthM,
      heightM,
      scaleTier,
      pacingTier,
      primaryHoldSeconds,
      redSpawns,
      blueSpawns,
      totalSpawns: arena.tanks.length,
      holdModeCount: arena.modes.length,
      keySpotCount: arena.keySpots.length,
      distinctUnitHulls,
      routeHealthScore: readiness.routeHealthScore,
      matchFairnessScore: readiness.matchFairnessScore,
      readinessScore: readiness.readinessScore,
      grade: readiness.grade,
      readyForRelease: readiness.readyForRelease,
      errorCount: readiness.totalErrors,
      warningCount: readiness.totalWarnings,
    });
  }

  // Sort weakest-first deterministically
  maps.sort(
    (a, b) =>
      a.readinessScore - b.readinessScore ||
      a.matchFairnessScore - b.matchFairnessScore ||
      cmpOrdinalArena(a.entryId, b.entryId) ||
      cmpOrdinalArena(a.packId, b.packId),
  );

  const coveredScaleTiers = ALL_SCALE_TIERS.filter((t) => scaleCounts[t] > 0);
  const missingScaleTiers = ALL_SCALE_TIERS.filter((t) => scaleCounts[t] === 0);
  const coveredPacingTiers = ALL_PACING_TIERS.filter((t) => pacingCounts[t] > 0);
  const missingPacingTiers = ALL_PACING_TIERS.filter((t) => pacingCounts[t] === 0);
  const distinctUnitHulls = Array.from(allHulls).sort(cmpOrdinalArena);
  const distinctRegions = Array.from(allRegions).sort(cmpOrdinalArena);

  const findings: ArenaSuiteFinding[] = [];

  if (maps.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_ARENA_SUITE",
      arenaId: "suite",
      message: "No valid tactical arena packs were supplied to benchmark.",
    });
  } else {
    // Weakest-first non-ready maps
    for (const m of maps) {
      if (!m.readyForRelease) {
        findings.push({
          severity: "error",
          code: "ARENA_NOT_READY",
          arenaId: m.entryId,
          message: `Arena '${m.label}' (${m.entryId}) is not release-ready (Grade ${m.grade} ${m.readinessScore}%, ${m.errorCount}e/${m.warningCount}w).`,
        });
      }
    }

    // Cross-pack duplicate entry IDs
    const sortedIds = Array.from(idOwners.keys()).sort(cmpOrdinalArena);
    for (const id of sortedIds) {
      const owners = idOwners.get(id)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalArena);
        findings.push({
          severity: "error",
          code: "DUPLICATE_ARENA_ID",
          arenaId: id,
          message: `Duplicate arena entry '${id}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    // Duplicate labels
    const sortedLabels = Array.from(labelOwners.keys()).sort(cmpOrdinalArena);
    for (const lk of sortedLabels) {
      const bucket = labelOwners.get(lk)!;
      if (bucket.ids.length > 1) {
        const sortedMapIds = [...bucket.ids].sort(cmpOrdinalArena);
        findings.push({
          severity: "warning",
          code: "DUPLICATE_ARENA_LABEL",
          arenaId: sortedMapIds[0] ?? lk,
          message: `Duplicate arena label '${bucket.display}' shared by: ${sortedMapIds.join(", ")}.`,
        });
      }
    }

    // Duplicate regions
    const sortedRegions = Array.from(regionOwners.keys()).sort(cmpOrdinalArena);
    for (const rk of sortedRegions) {
      const bucket = regionOwners.get(rk)!;
      if (bucket.ids.length > 1) {
        const sortedMapIds = [...bucket.ids].sort(cmpOrdinalArena);
        findings.push({
          severity: "warning",
          code: "DUPLICATE_ARENA_REGION",
          arenaId: sortedMapIds[0] ?? rk,
          message: `Multiple arenas reuse region '${bucket.display}': ${sortedMapIds.join(", ")}.`,
        });
      }
    }

    // Playlist diversity checks
    if (maps.length >= 2 && coveredScaleTiers.length < 2) {
      findings.push({
        severity: "warning",
        code: "NARROW_SCALE_VARIETY",
        arenaId: "suite",
        message: `Playlist maps all share the '${coveredScaleTiers[0]}' scale tier; consider adding ${missingScaleTiers.join(" or ")} arenas.`,
      });
    }
    if (maps.length >= 2 && coveredPacingTiers.length < 2) {
      const covTxt = coveredPacingTiers.length > 0 ? coveredPacingTiers.join(", ") : "none";
      findings.push({
        severity: "warning",
        code: "NARROW_PACING_VARIETY",
        arenaId: "suite",
        message: `Playlist maps lack hold-pacing variety (covered: ${covTxt}; missing: ${missingPacingTiers.join(", ")}).`,
      });
    }
    if (distinctUnitHulls.length < 2) {
      findings.push({
        severity: "warning",
        code: "NARROW_UNIT_ROSTER",
        arenaId: "suite",
        message: `Playlist spawns only ${distinctUnitHulls.length} distinct unit hull(s); mix scouts, walkers, or heavy armor for combined-arms variety.`,
      });
    }
  }

  let readyMapCount = 0;
  let totalSpawns = 0;
  let sumReadiness = 0;
  let sumFairness = 0;
  let sumRoute = 0;
  for (const m of maps) {
    if (m.readyForRelease) readyMapCount++;
    totalSpawns += m.totalSpawns;
    sumReadiness += m.readinessScore;
    sumFairness += m.matchFairnessScore;
    sumRoute += m.routeHealthScore;
  }

  const totalMaps = maps.length;
  const blockedMapCount = totalMaps - readyMapCount;
  const averageReadinessScore =
    totalMaps === 0 ? 0 : roundIntAwayArena(sumReadiness / totalMaps);
  const averageFairnessScore =
    totalMaps === 0 ? 0 : roundIntAwayArena(sumFairness / totalMaps);
  const averageRouteScore =
    totalMaps === 0 ? 0 : roundIntAwayArena(sumRoute / totalMaps);

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const playlistScore =
    totalMaps === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const grade = arenaReadinessGrade(playlistScore);

  const summary = `Arena Suite Grade ${grade} (${playlistScore}%) · ${totalMaps} map(s) · ${readyMapCount}/${totalMaps} ready · ${coveredScaleTiers.length}/3 scales · ${coveredPacingTiers.length}/3 pacings · ${distinctUnitHulls.length} hull(s) · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Arena Map Suite Diversity & Balance Benchmark",
    "",
    `- **Score:** Grade ${grade} (${playlistScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Playlist:** ${totalMaps} arena(s) · ${readyMapCount}/${totalMaps} release-ready · ${totalSpawns} spawn(s) · avg readiness ${averageReadinessScore}% · avg fairness ${averageFairnessScore}% · avg route ${averageRouteScore}%`,
    `- **Scale Coverage:** ${coveredScaleTiers.length}/3 (${coveredScaleTiers.length > 0 ? coveredScaleTiers.join(", ") : "none"})`,
    `- **Hold Pacing:** ${coveredPacingTiers.length}/3 (${coveredPacingTiers.length > 0 ? coveredPacingTiers.join(", ") : "none"})`,
    `- **Unit Hull Roster:** ${distinctUnitHulls.length} distinct hull(s)${distinctUnitHulls.length > 0 ? ` (${distinctUnitHulls.join(", ")})` : ""}`,
  ];

  if (maps.length > 0) {
    mdLines.push(
      "",
      "### Arena Map Matrix (Weakest First)",
      "",
      "| Arena | Scale | Pacing | Spawns | Hulls | Route | Fairness | Readiness |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const m of maps) {
      const pacingCell =
        m.primaryHoldSeconds > 0 ? `${m.pacingTier} (${m.primaryHoldSeconds}s)` : m.pacingTier;
      mdLines.push(
        `| \`${m.entryId}\` (${m.label}) | ${m.scaleTier} (${m.widthM}x${m.heightM}m) | ${pacingCell} | ${m.redSpawns}v${m.blueSpawns} | ${m.distinctUnitHulls.length} | ${m.routeHealthScore}% | ${m.matchFairnessScore}% | ${m.grade} (${m.readinessScore}%) |`,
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
    totalMaps,
    readyMapCount,
    blockedMapCount,
    totalSpawns,
    averageReadinessScore,
    averageFairnessScore,
    averageRouteScore,
    scaleCounts,
    pacingCounts,
    coveredScaleTiers,
    missingScaleTiers,
    coveredPacingTiers,
    missingPacingTiers,
    distinctUnitHulls,
    distinctRegions,
    errorCount,
    warningCount,
    playlistScore,
    grade,
    maps,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
