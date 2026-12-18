// Pure DOM-free Tactical Arena Map, Waypoint Road Graph, Objective Fairness
// Analyzer, and Immutable Arena Mutators for Content Studio (PR 29).
import type { JsonValue } from "../proto";

export interface ArenaEntryZone {
  team: string;
  x0: number;
  y0: number;
  x1: number;
  y1: number;
}

export interface ArenaKeySpot {
  name: string;
  x: number;
  y: number;
}

export interface ArenaWaypointNode {
  id: string;
  x: number;
  y: number;
}

export interface ArenaMode {
  mode: string;
  spot: string;
  radiusCells: number;
  holdMs: number;
}

export interface ArenaTankSpawn {
  id: string;
  name: string;
  team: string;
  x: number;
  y: number;
  headingMdeg: number;
  unit: string;
}

export interface ArenaModel {
  entryId: string;
  label: string;
  pack: string;
  region: string;
  cols: number;
  rows: number;
  cellCm: number;
  widthM: number;
  heightM: number;
  entryZones: ArenaEntryZone[];
  keySpots: ArenaKeySpot[];
  waypointNodes: ArenaWaypointNode[];
  waypointEdges: Array<[string, string]>;
  modes: ArenaMode[];
  tanks: ArenaTankSpawn[];
}

export interface ArenaObjectiveFairness {
  spot: string;
  mode: string;
  radiusM: number;
  holdSeconds: number;
  redDistM: number;
  blueDistM: number;
  deltaM: number;
  balanced: boolean;
}

export interface ArenaDiagnostic {
  severity: "error" | "warning";
  code: string;
  message: string;
}

export interface ArenaAnalysisReport {
  arena: ArenaModel;
  redCount: number;
  blueCount: number;
  connectedComponents: number;
  isolatedNodeIds: string[];
  danglingEdges: Array<[string, string]>;
  roadNetworkKm: number;
  mustersConnected: boolean;
  objectiveFairness: ArenaObjectiveFairness[];
  diagnostics: ArenaDiagnostic[];
}

type JsonObject = { [key: string]: JsonValue };

function asObject(val: JsonValue | undefined): JsonObject | null {
  if (val && typeof val === "object" && !Array.isArray(val)) {
    return val as JsonObject;
  }
  return null;
}

function asArray(val: JsonValue | undefined): JsonValue[] {
  return Array.isArray(val) ? val : [];
}

function asString(val: JsonValue | undefined, fallback = ""): string {
  return typeof val === "string" ? val : fallback;
}

function asNumber(val: JsonValue | undefined, fallback = 0): number {
  return typeof val === "number" && Number.isFinite(val) ? val : fallback;
}

function cloneJson<T extends JsonValue>(doc: T): T {
  return JSON.parse(JSON.stringify(doc)) as T;
}

function locateArenaEntry(
  doc: JsonValue,
): { entryId: string; def: JsonObject } | null {
  const root = asObject(doc);
  const entries = asObject(root?.entries);
  if (!entries) return null;
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObject(raw);
    if (entry && asString(entry.kind) === "arena") {
      const def = asObject(entry.def);
      if (def) return { entryId: id, def };
    }
  }
  return null;
}

export function parseArenaPack(doc: JsonValue): ArenaModel | null {
  const located = locateArenaEntry(doc);
  if (!located) return null;
  const { entryId, def } = located;

  const cols = Math.max(1, Math.round(asNumber(def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(def.rows, 256)));
  const cellCm = Math.max(1, Math.round(asNumber(def.cell_cm, 1000)));
  const widthM = Math.round((cols * cellCm) / 100);
  const heightM = Math.round((rows * cellCm) / 100);

  const entryZones: ArenaEntryZone[] = asArray(def.entry_zones)
    .map((raw) => asObject(raw))
    .filter((o): o is JsonObject => o !== null)
    .map((o) => ({
      team: asString(o.team, "red"),
      x0: Math.round(asNumber(o.x0, 0)),
      y0: Math.round(asNumber(o.y0, 0)),
      x1: Math.round(asNumber(o.x1, 0)),
      y1: Math.round(asNumber(o.y1, 0)),
    }));

  const keySpots: ArenaKeySpot[] = asArray(def.key_spots)
    .map((raw) => asObject(raw))
    .filter((o): o is JsonObject => o !== null)
    .map((o) => ({
      name: asString(o.name, "Spot"),
      x: Math.round(asNumber(o.x, 0)),
      y: Math.round(asNumber(o.y, 0)),
    }));

  const wp = asObject(def.waypoints);
  const waypointNodes: ArenaWaypointNode[] = asArray(wp?.nodes)
    .map((raw) => asObject(raw))
    .filter((o): o is JsonObject => o !== null)
    .map((o) => ({
      id: asString(o.id),
      x: Math.round(asNumber(o.x, 0)),
      y: Math.round(asNumber(o.y, 0)),
    }))
    .filter((n) => n.id.length > 0);

  const waypointEdges: Array<[string, string]> = [];
  for (const rawEdge of asArray(wp?.edges)) {
    const arr = asArray(rawEdge);
    if (arr.length >= 2) {
      const a = asString(arr[0]);
      const b = asString(arr[1]);
      if (a && b) waypointEdges.push([a, b]);
    }
  }

  const modes: ArenaMode[] = asArray(def.modes)
    .map((raw) => asObject(raw))
    .filter((o): o is JsonObject => o !== null)
    .map((o) => ({
      mode: asString(o.mode, "hold"),
      spot: asString(o.spot),
      radiusCells: Math.max(0, Math.round(asNumber(o.radius_cells, 0))),
      holdMs: Math.max(0, Math.round(asNumber(o.hold_ms, 0))),
    }));

  const tanks: ArenaTankSpawn[] = asArray(def.tanks)
    .map((raw) => asObject(raw))
    .filter((o): o is JsonObject => o !== null)
    .map((o) => ({
      id: asString(o.id),
      name: asString(o.name, asString(o.id)),
      team: asString(o.team, "red"),
      x: Math.round(asNumber(o.x, 0)),
      y: Math.round(asNumber(o.y, 0)),
      headingMdeg: Math.round(asNumber(o.heading_mdeg, 0)),
      unit: asString(o.unit, "tacsim.unit.line_tank"),
    }))
    .filter((t) => t.id.length > 0);

  return {
    entryId,
    label: asString(def.label, entryId),
    pack: asString(def.pack),
    region: asString(def.region),
    cols,
    rows,
    cellCm,
    widthM,
    heightM,
    entryZones,
    keySpots,
    waypointNodes,
    waypointEdges,
    modes,
    tanks,
  };
}

function inBounds(x: number, y: number, cols: number, rows: number): boolean {
  return x >= 0 && x < cols && y >= 0 && y < rows;
}

export function analyzeArenaPack(doc: JsonValue): ArenaAnalysisReport | null {
  const arena = parseArenaPack(doc);
  if (!arena) return null;

  const diagnostics: ArenaDiagnostic[] = [];
  const cellM = arena.cellCm / 100;

  for (const ez of arena.entryZones) {
    if (
      ez.x0 > ez.x1 ||
      ez.y0 > ez.y1 ||
      !inBounds(ez.x0, ez.y0, arena.cols, arena.rows) ||
      !inBounds(ez.x1, ez.y1, arena.cols, arena.rows)
    ) {
      diagnostics.push({
        severity: "error",
        code: "ENTRY_ZONE_BOUNDS",
        message: `Entry zone for '${ez.team}' lies outside grid (${arena.cols}x${arena.rows}).`,
      });
    }
  }

  const spotByName = new Map<string, ArenaKeySpot>();
  for (const sp of arena.keySpots) {
    spotByName.set(sp.name, sp);
    if (!inBounds(sp.x, sp.y, arena.cols, arena.rows)) {
      diagnostics.push({
        severity: "error",
        code: "SPOT_OUT_OF_BOUNDS",
        message: `Key spot '${sp.name}' (${sp.x}, ${sp.y}) is outside grid.`,
      });
    }
  }

  const nodeById = new Map<string, ArenaWaypointNode>();
  const adj = new Map<string, string[]>();
  for (const node of arena.waypointNodes) {
    nodeById.set(node.id, node);
    adj.set(node.id, []);
    if (!inBounds(node.x, node.y, arena.cols, arena.rows)) {
      diagnostics.push({
        severity: "error",
        code: "WAYPOINT_OUT_OF_BOUNDS",
        message: `Waypoint '${node.id}' (${node.x}, ${node.y}) is outside grid.`,
      });
    }
  }

  const danglingEdges: Array<[string, string]> = [];
  let roadMeters = 0;
  for (const [a, b] of arena.waypointEdges) {
    const na = nodeById.get(a);
    const nb = nodeById.get(b);
    if (!na || !nb) {
      danglingEdges.push([a, b]);
      diagnostics.push({
        severity: "error",
        code: "DANGLING_WAYPOINT_EDGE",
        message: `Waypoint edge [${a}, ${b}] references an unknown node.`,
      });
      continue;
    }
    adj.get(a)?.push(b);
    adj.get(b)?.push(a);
    roadMeters += Math.hypot(nb.x - na.x, nb.y - na.y) * cellM;
  }

  // BFS components across waypoint graph
  const visited = new Set<string>();
  const compOf = new Map<string, number>();
  let connectedComponents = 0;
  const isolatedNodeIds: string[] = [];

  for (const node of arena.waypointNodes) {
    if ((adj.get(node.id)?.length ?? 0) === 0) {
      isolatedNodeIds.push(node.id);
    }
    if (visited.has(node.id)) continue;
    const compId = connectedComponents++;
    const queue: string[] = [node.id];
    visited.add(node.id);
    compOf.set(node.id, compId);
    while (queue.length > 0) {
      const cur = queue.shift();
      if (!cur) continue;
      for (const nxt of adj.get(cur) ?? []) {
        if (!visited.has(nxt)) {
          visited.add(nxt);
          compOf.set(nxt, compId);
          queue.push(nxt);
        }
      }
    }
  }

  if (connectedComponents > 1) {
    diagnostics.push({
      severity: "warning",
      code: "DISCONNECTED_WAYPOINTS",
      message: `Waypoint graph is split into ${connectedComponents} disconnected components.`,
    });
  }

  const redMusterComp = compOf.get("muster_red");
  const blueMusterComp = compOf.get("muster_blue");
  const mustersConnected =
    redMusterComp !== undefined &&
    blueMusterComp !== undefined &&
    redMusterComp === blueMusterComp;

  // Team spawn balance & centroids
  const redTanks = arena.tanks.filter((t) => t.team === "red");
  const blueTanks = arena.tanks.filter((t) => t.team === "blue");
  if (redTanks.length !== blueTanks.length) {
    diagnostics.push({
      severity: "warning",
      code: "UNBALANCED_TEAM_SPAWNS",
      message: `Spawn counts differ: Red (${redTanks.length}) vs Blue (${blueTanks.length}).`,
    });
  }

  for (const tank of arena.tanks) {
    if (!inBounds(tank.x, tank.y, arena.cols, arena.rows)) {
      diagnostics.push({
        severity: "error",
        code: "TANK_OUT_OF_BOUNDS",
        message: `Tank '${tank.id}' (${tank.x}, ${tank.y}) is outside grid.`,
      });
    }
    const zone = arena.entryZones.find((z) => z.team === tank.team);
    if (
      zone &&
      (tank.x < zone.x0 ||
        tank.x > zone.x1 ||
        tank.y < zone.y0 ||
        tank.y > zone.y1)
    ) {
      diagnostics.push({
        severity: "warning",
        code: "TANK_OUTSIDE_ENTRY_ZONE",
        message: `Tank '${tank.id}' spawns outside ${tank.team} entry zone.`,
      });
    }
  }

  const centroid = (list: ArenaTankSpawn[]): { x: number; y: number } => {
    if (list.length === 0) return { x: 0, y: 0 };
    const sx = list.reduce((a, t) => a + t.x, 0);
    const sy = list.reduce((a, t) => a + t.y, 0);
    return { x: sx / list.length, y: sy / list.length };
  };
  const redCenter = centroid(redTanks);
  const blueCenter = centroid(blueTanks);

  const objectiveFairness: ArenaObjectiveFairness[] = arena.modes.map((m) => {
    const sp = spotByName.get(m.spot);
    if (!sp) {
      diagnostics.push({
        severity: "error",
        code: "UNKNOWN_MODE_SPOT",
        message: `Mode '${m.mode}' targets unknown key spot '${m.spot}'.`,
      });
      return {
        spot: m.spot,
        mode: m.mode,
        radiusM: Math.round(m.radiusCells * cellM),
        holdSeconds: Math.round(m.holdMs / 1000),
        redDistM: 0,
        blueDistM: 0,
        deltaM: 0,
        balanced: false,
      };
    }
    const redDistM = Math.round(
      Math.hypot(sp.x - redCenter.x, sp.y - redCenter.y) * cellM,
    );
    const blueDistM = Math.round(
      Math.hypot(sp.x - blueCenter.x, sp.y - blueCenter.y) * cellM,
    );
    const deltaM = Math.abs(redDistM - blueDistM);
    return {
      spot: m.spot,
      mode: m.mode,
      radiusM: Math.round(m.radiusCells * cellM),
      holdSeconds: Math.round(m.holdMs / 1000),
      redDistM,
      blueDistM,
      deltaM,
      balanced: deltaM <= 150,
    };
  });

  return {
    arena,
    redCount: redTanks.length,
    blueCount: blueTanks.length,
    connectedComponents,
    isolatedNodeIds,
    danglingEdges,
    roadNetworkKm: Number((roadMeters / 1000).toFixed(2)),
    mustersConnected,
    objectiveFairness,
    diagnostics,
  };
}

export function moveArenaKeySpot(
  doc: JsonValue,
  spotName: string,
  x: number,
  y: number,
): JsonValue {
  const next = cloneJson(doc);
  const located = locateArenaEntry(next);
  if (!located) return next;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(located.def.rows, 256)));
  const cx = Math.max(0, Math.min(cols - 1, Math.round(x)));
  const cy = Math.max(0, Math.min(rows - 1, Math.round(y)));

  for (const raw of asArray(located.def.key_spots)) {
    const sp = asObject(raw);
    if (sp && asString(sp.name) === spotName) {
      sp.x = cx;
      sp.y = cy;
      break;
    }
  }
  return next;
}

export function addArenaWaypointNode(
  doc: JsonValue,
  id: string,
  x: number,
  y: number,
  connectToId?: string,
): JsonValue {
  const next = cloneJson(doc);
  const located = locateArenaEntry(next);
  if (!located || !id.trim()) return next;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(located.def.rows, 256)));
  const cx = Math.max(0, Math.min(cols - 1, Math.round(x)));
  const cy = Math.max(0, Math.min(rows - 1, Math.round(y)));

  let wp = asObject(located.def.waypoints);
  if (!wp) {
    wp = { nodes: [], edges: [] };
    located.def.waypoints = wp;
  }
  const nodes = asArray(wp.nodes);
  const cleanId = id.trim();
  if (!nodes.some((n) => asString(asObject(n)?.id) === cleanId)) {
    nodes.push({ id: cleanId, x: cx, y: cy });
  }
  wp.nodes = nodes;

  if (connectToId && connectToId.trim()) {
    const edges = asArray(wp.edges);
    edges.push([connectToId.trim(), cleanId]);
    wp.edges = edges;
  }
  return next;
}

export function mirrorRedToBlueSpawns(doc: JsonValue): JsonValue {
  const next = cloneJson(doc);
  const located = locateArenaEntry(next);
  if (!located) return next;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rawTanks = asArray(located.def.tanks)
    .map((t) => asObject(t))
    .filter((t): t is JsonObject => t !== null);

  const reds = rawTanks.filter((t) => asString(t.team) === "red");
  const mirroredBlues: JsonObject[] = reds.map((r, idx) => {
    const rx = Math.round(asNumber(r.x, 6));
    const ry = Math.round(asNumber(r.y, 97));
    const hdg = Math.round(asNumber(r.heading_mdeg, 90000));
    const flippedHdg = (hdg + 180000) % 360000;
    const redId = asString(r.id, `red_${idx + 1}`);
    const blueId = redId.startsWith("red_")
      ? `blue_${redId.slice(4)}`
      : `blue_${idx + 1}`;
    const redName = asString(r.name, `Red Tank ${idx + 1}`);
    const blueName = redName.replace(/^Red\b/i, "Blue");
    return {
      id: blueId,
      name: blueName,
      team: "blue",
      x: Math.max(0, Math.min(cols - 1, cols - 1 - rx)),
      y: ry,
      heading_mdeg: flippedHdg,
      unit: asString(r.unit, "tacsim.unit.line_tank"),
    };
  });

  located.def.tanks = [...reds, ...mirroredBlues];
  return next;
}

export function updateArenaTankSpawn(
  doc: JsonValue,
  tankId: string,
  patch: { x?: number; y?: number; headingMdeg?: number; unit?: string },
): JsonValue {
  const next = cloneJson(doc);
  const located = locateArenaEntry(next);
  if (!located) return next;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(located.def.rows, 256)));

  for (const raw of asArray(located.def.tanks)) {
    const t = asObject(raw);
    if (!t || asString(t.id) !== tankId) continue;
    if (patch.x !== undefined) {
      t.x = Math.max(0, Math.min(cols - 1, Math.round(patch.x)));
    }
    if (patch.y !== undefined) {
      t.y = Math.max(0, Math.min(rows - 1, Math.round(patch.y)));
    }
    if (patch.headingMdeg !== undefined) {
      t.heading_mdeg = ((Math.round(patch.headingMdeg) % 360000) + 360000) % 360000;
    }
    if (patch.unit !== undefined && patch.unit.trim()) {
      t.unit = patch.unit.trim();
    }
    break;
  }
  return next;
}
