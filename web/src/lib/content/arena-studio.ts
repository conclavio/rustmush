// Pure DOM-free Tactical Arena Map, Waypoint Road Graph, Canonical ArenaDef::check
// Validation, Objective Fairness Analyzer, and Immutable Arena Mutators for Content Studio.
import type { JsonValue } from "../proto";

// Canonical bounds from crates/tacsim/src/definitions/arena.rs
export const MAX_ARENA_SIDE = 512;
export const MAX_KEY_SPOTS = 22;
export const MAX_SPOT_NAME_BYTES = 40;
export const MAX_WAYPOINT_NODES = 256;
export const MAX_WAYPOINT_EDGES = 1024;
export const MAX_ARENA_UNITS = 24;
export const MAX_HOLD_RADIUS_CELLS = 32;
export const MIN_HOLD_MS = 10_000;
export const MAX_HOLD_MS = 3_600_000;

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
  overlapsEntryZone: boolean;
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

/** The kinds of the entries in a pack. Empty for a document that is no pack. */
export function packKinds(doc: JsonValue | null): Set<string> {
  const entries = asObject(asObject(doc ?? undefined)?.entries) ?? {};
  return new Set(Object.values(entries).map((entry) => asString(asObject(entry)?.kind)));
}

/** The first arena of a pack: the one that the studio edits. */
export function locateArenaEntry(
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

export function holdSquareOverlapsEntryZone(
  spotX: number,
  spotY: number,
  radiusCells: number,
  cols: number,
  rows: number,
  zones: readonly ArenaEntryZone[],
): ArenaEntryZone | null {
  const r = Math.max(0, Math.round(radiusCells));
  const x0 = Math.max(0, spotX - r);
  const x1 = Math.min(Math.max(0, cols - 1), spotX + r);
  const y0 = Math.max(0, spotY - r);
  const y1 = Math.min(Math.max(0, rows - 1), spotY + r);
  for (const z of zones) {
    const zx0 = Math.min(z.x0, z.x1);
    const zx1 = Math.max(z.x0, z.x1);
    const zy0 = Math.min(z.y0, z.y1);
    const zy1 = Math.max(z.y0, z.y1);
    if (x0 <= zx1 && zx0 <= x1 && y0 <= zy1 && zy0 <= y1) {
      return z;
    }
  }
  return null;
}

export function pickFreeCellInBounds(
  prefX: number,
  prefY: number,
  minX: number,
  maxX: number,
  minY: number,
  maxY: number,
  occupied: ReadonlySet<string>,
): { x: number; y: number } {
  const startX = Math.max(minX, Math.min(maxX, Math.round(prefX)));
  const startY = Math.max(minY, Math.min(maxY, Math.round(prefY)));
  if (!occupied.has(`${startX},${startY}`)) {
    return { x: startX, y: startY };
  }
  const maxSpan = Math.max(maxX - minX, maxY - minY, 1);
  for (let r = 1; r <= maxSpan; r++) {
    for (let dy = -r; dy <= r; dy++) {
      for (let dx = -r; dx <= r; dx++) {
        if (Math.max(Math.abs(dx), Math.abs(dy)) !== r) continue;
        const cx = startX + dx;
        const cy = startY + dy;
        if (cx < minX || cx > maxX || cy < minY || cy > maxY) continue;
        if (!occupied.has(`${cx},${cy}`)) {
          return { x: cx, y: cy };
        }
      }
    }
  }
  return { x: startX, y: startY };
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
      radiusCells: Math.round(asNumber(o.radius_cells, 0)),
      holdMs: Math.round(asNumber(o.hold_ms, 0)),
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

const UTF8 = new TextEncoder();

function utf8ByteLength(text: string): number {
  return UTF8.encode(text).length;
}

function inBounds(x: number, y: number, cols: number, rows: number): boolean {
  return x >= 0 && x < cols && y >= 0 && y < rows;
}

export function analyzeArenaPack(doc: JsonValue): ArenaAnalysisReport | null {
  const arena = parseArenaPack(doc);
  if (!arena) return null;

  const diagnostics: ArenaDiagnostic[] = [];
  const cellM = arena.cellCm / 100;

  if (arena.cols > MAX_ARENA_SIDE || arena.rows > MAX_ARENA_SIDE) {
    diagnostics.push({
      severity: "error",
      code: "ARENA_WINDOW_TOO_LARGE",
      message: `Arena window ${arena.cols}x${arena.rows} exceeds engine max ${MAX_ARENA_SIDE}x${MAX_ARENA_SIDE}.`,
    });
  }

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

  if (arena.keySpots.length > MAX_KEY_SPOTS) {
    diagnostics.push({
      severity: "error",
      code: "TOO_MANY_KEY_SPOTS",
      message: `Arena declares ${arena.keySpots.length} key spots (engine max ${MAX_KEY_SPOTS}).`,
    });
  }

  const spotByName = new Map<string, ArenaKeySpot>();
  for (const sp of arena.keySpots) {
    // A twin is reported below; every other reason is read here.
    const problem = arenaSpotNameProblem(sp.name, []);
    if (problem) {
      diagnostics.push({
        severity: "error",
        code: "SPOT_NAME_INVALID",
        message: `Key spot '${sp.name}': ${problem}.`,
      });
    }
    if ([...spotByName.keys()].some((n) => n.toLowerCase() === sp.name.toLowerCase())) {
      diagnostics.push({
        severity: "error",
        code: "DUPLICATE_SPOT_NAME",
        message: `Key spot '${sp.name}' is declared twice.`,
      });
    }
    spotByName.set(sp.name, sp);
    if (!inBounds(sp.x, sp.y, arena.cols, arena.rows)) {
      diagnostics.push({
        severity: "error",
        code: "SPOT_OUT_OF_BOUNDS",
        message: `Key spot '${sp.name}' (${sp.x}, ${sp.y}) is outside grid.`,
      });
    }
  }

  if (arena.waypointNodes.length > MAX_WAYPOINT_NODES || arena.waypointEdges.length > MAX_WAYPOINT_EDGES) {
    diagnostics.push({
      severity: "error",
      code: "TOO_MANY_WAYPOINTS",
      message: `Waypoint graph (${arena.waypointNodes.length} nodes, ${arena.waypointEdges.length} edges) exceeds engine cap (${MAX_WAYPOINT_NODES}/${MAX_WAYPOINT_EDGES}).`,
    });
  }

  const nodeById = new Map<string, ArenaWaypointNode>();
  const adj = new Map<string, string[]>();
  for (const node of arena.waypointNodes) {
    if (nodeById.has(node.id)) {
      diagnostics.push({
        severity: "error",
        code: "DUPLICATE_WAYPOINT_ID",
        message: `Waypoint '${node.id}' is declared twice.`,
      });
    }
    nodeById.set(node.id, node);
    if (!adj.has(node.id)) adj.set(node.id, []);
    if (!inBounds(node.x, node.y, arena.cols, arena.rows)) {
      diagnostics.push({
        severity: "error",
        code: "WAYPOINT_OUT_OF_BOUNDS",
        message: `Waypoint '${node.id}' (${node.x}, ${node.y}) is outside grid.`,
      });
    }
  }

  const danglingEdges: Array<[string, string]> = [];
  const seenUndirectedEdges = new Set<string>();
  let roadMeters = 0;
  for (const [a, b] of arena.waypointEdges) {
    if (a === b) {
      diagnostics.push({
        severity: "error",
        code: "SELF_LOOP_WAYPOINT_EDGE",
        message: `Waypoint '${a}' has a self-loop edge.`,
      });
      continue;
    }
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
    const edgeKey = a < b ? `${a}::${b}` : `${b}::${a}`;
    if (seenUndirectedEdges.has(edgeKey)) {
      diagnostics.push({
        severity: "warning",
        code: "DUPLICATE_WAYPOINT_EDGE",
        message: `Waypoint edge [${a}, ${b}] is declared more than once.`,
      });
      continue;
    }
    seenUndirectedEdges.add(edgeKey);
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

  // Team spawn balance, collisions, canonical unit caps & centroids
  if (arena.tanks.length > MAX_ARENA_UNITS) {
    diagnostics.push({
      severity: "error",
      code: "TOO_MANY_TANKS",
      message: `Arena places ${arena.tanks.length} units (engine max ${MAX_ARENA_UNITS}).`,
    });
  }

  const redTanks = arena.tanks.filter((t) => t.team === "red");
  const blueTanks = arena.tanks.filter((t) => t.team === "blue");
  if (redTanks.length !== blueTanks.length) {
    diagnostics.push({
      severity: "warning",
      code: "UNBALANCED_TEAM_SPAWNS",
      message: `Spawn counts differ: Red (${redTanks.length}) vs Blue (${blueTanks.length}).`,
    });
  }

  const seenTankIds = new Set<string>();
  const seenTankCells = new Map<string, string>();
  for (const tank of arena.tanks) {
    if (seenTankIds.has(tank.id)) {
      diagnostics.push({
        severity: "error",
        code: "DUPLICATE_TANK_ID",
        message: `Tank slot '${tank.id}' is declared twice.`,
      });
    }
    seenTankIds.add(tank.id);

    const cellKey = `${tank.x},${tank.y}`;
    const existingTankId = seenTankCells.get(cellKey);
    if (existingTankId) {
      diagnostics.push({
        severity: "error",
        code: "DUPLICATE_TANK_CELL",
        message: `Tank '${tank.id}' shares spawn cell (${tank.x}, ${tank.y}) with '${existingTankId}'.`,
      });
    } else {
      seenTankCells.set(cellKey, tank.id);
    }

    if (tank.headingMdeg < 0 || tank.headingMdeg >= 360_000) {
      diagnostics.push({
        severity: "error",
        code: "INVALID_TANK_HEADING",
        message: `Tank '${tank.id}' heading_mdeg (${tank.headingMdeg}) must be 0..359999.`,
      });
    }

    if (!inBounds(tank.x, tank.y, arena.cols, arena.rows)) {
      diagnostics.push({
        severity: "error",
        code: "TANK_OUT_OF_BOUNDS",
        message: `Tank '${tank.id}' (${tank.x}, ${tank.y}) is outside grid.`,
      });
    }
    const zone = arena.entryZones.find((z) => z.team === tank.team);
    if (!zone) {
      diagnostics.push({
        severity: "error",
        code: "NO_TEAM_ENTRY_ZONE",
        message: `Tank '${tank.id}' has no entry zone for team '${tank.team}'.`,
      });
    } else if (
      tank.x < Math.min(zone.x0, zone.x1) ||
      tank.x > Math.max(zone.x0, zone.x1) ||
      tank.y < Math.min(zone.y0, zone.y1) ||
      tank.y > Math.max(zone.y0, zone.y1)
    ) {
      diagnostics.push({
        severity: "error",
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

  const seenModeWords = new Set<string>();
  const objectiveFairness: ArenaObjectiveFairness[] = arena.modes.map((m) => {
    if (seenModeWords.has(m.mode)) {
      diagnostics.push({
        severity: "error",
        code: "DUPLICATE_MODE_WORD",
        message: `Mode '${m.mode}' is declared twice.`,
      });
    }
    seenModeWords.add(m.mode);

    if (m.radiusCells < 1 || m.radiusCells > MAX_HOLD_RADIUS_CELLS) {
      diagnostics.push({
        severity: "error",
        code: "HOLD_RADIUS_OUT_OF_BOUNDS",
        message: `Mode '${m.mode}' radius_cells (${m.radiusCells}) must be 1..${MAX_HOLD_RADIUS_CELLS}.`,
      });
    }
    if (m.holdMs < MIN_HOLD_MS || m.holdMs > MAX_HOLD_MS || m.holdMs % 1000 !== 0) {
      diagnostics.push({
        severity: "error",
        code: "HOLD_DURATION_INVALID",
        message: `Mode '${m.mode}' hold_ms (${m.holdMs}) must be whole seconds in ${MIN_HOLD_MS}..${MAX_HOLD_MS}.`,
      });
    }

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
        radiusM: Math.round(Math.max(0, m.radiusCells) * cellM),
        holdSeconds: Math.round(Math.max(0, m.holdMs) / 1000),
        redDistM: 0,
        blueDistM: 0,
        deltaM: 0,
        balanced: false,
        overlapsEntryZone: false,
      };
    }

    const hitZone = holdSquareOverlapsEntryZone(
      sp.x,
      sp.y,
      m.radiusCells,
      arena.cols,
      arena.rows,
      arena.entryZones,
    );
    if (hitZone) {
      diagnostics.push({
        severity: "error",
        code: "HOLD_OVERLAPS_ENTRY_ZONE",
        message: `Mode '${m.mode}' at '${m.spot}' (r=${m.radiusCells}) reaches the ${hitZone.team} entry zone.`,
      });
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
      radiusM: Math.round(Math.max(0, m.radiusCells) * cellM),
      holdSeconds: Math.round(Math.max(0, m.holdMs) / 1000),
      redDistM,
      blueDistM,
      deltaM,
      balanced: deltaM <= 150,
      overlapsEntryZone: hitZone !== null,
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

export function updateArenaHoldMode(
  doc: JsonValue,
  modeIndex: number,
  patch: { spot?: string; radiusCells?: number; holdMs?: number },
): JsonValue {
  const next = cloneJson(doc);
  const located = locateArenaEntry(next);
  if (!located) return next;
  const modes = asArray(located.def.modes);
  const target = asObject(modes[modeIndex]);
  if (!target) return next;

  if (patch.spot !== undefined && patch.spot.trim()) {
    target.spot = patch.spot.trim();
  }
  if (patch.radiusCells !== undefined && Number.isFinite(patch.radiusCells)) {
    target.radius_cells = Math.max(
      1,
      Math.min(MAX_HOLD_RADIUS_CELLS, Math.round(patch.radiusCells)),
    );
  }
  if (patch.holdMs !== undefined && Number.isFinite(patch.holdMs)) {
    const snapped = Math.round(patch.holdMs / 1000) * 1000;
    target.hold_ms = Math.max(MIN_HOLD_MS, Math.min(MAX_HOLD_MS, snapped));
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
  const hasNode = nodes.some((n) => asString(asObject(n)?.id) === cleanId);
  if (!hasNode) {
    if (nodes.length >= MAX_WAYPOINT_NODES) return doc;
    nodes.push({ id: cleanId, x: cx, y: cy });
  }
  wp.nodes = nodes;

  if (connectToId && connectToId.trim() && connectToId.trim() !== cleanId) {
    const peer = connectToId.trim();
    const peerExists = nodes.some((n) => asString(asObject(n)?.id) === peer);
    const edges = asArray(wp.edges);
    if (peerExists && edges.length < MAX_WAYPOINT_EDGES) {
      const alreadyConnected = edges.some((rawEdge) => {
        const pair = asArray(rawEdge);
        if (pair.length < 2) return false;
        const ea = asString(pair[0]);
        const eb = asString(pair[1]);
        return (ea === peer && eb === cleanId) || (ea === cleanId && eb === peer);
      });
      if (!alreadyConnected) {
        edges.push([peer, cleanId]);
      }
      wp.edges = edges;
    }
  }
  return next;
}

export function mirrorRedToBlueSpawns(doc: JsonValue): JsonValue {
  const next = cloneJson(doc);
  const located = locateArenaEntry(next);
  if (!located) return next;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(located.def.rows, 256)));
  const rawTanks = asArray(located.def.tanks)
    .map((t) => asObject(t))
    .filter((t): t is JsonObject => t !== null);

  const blueZoneObj = asArray(located.def.entry_zones)
    .map((z) => asObject(z))
    .find((z) => z !== null && asString(z.team) === "blue");
  const blueMinX = blueZoneObj
    ? Math.max(0, Math.min(Math.round(asNumber(blueZoneObj.x0, 0)), Math.round(asNumber(blueZoneObj.x1, cols - 1))))
    : 0;
  const blueMaxX = blueZoneObj
    ? Math.min(cols - 1, Math.max(Math.round(asNumber(blueZoneObj.x0, 0)), Math.round(asNumber(blueZoneObj.x1, cols - 1))))
    : cols - 1;
  const blueMinY = blueZoneObj
    ? Math.max(0, Math.min(Math.round(asNumber(blueZoneObj.y0, 0)), Math.round(asNumber(blueZoneObj.y1, rows - 1))))
    : 0;
  const blueMaxY = blueZoneObj
    ? Math.min(rows - 1, Math.max(Math.round(asNumber(blueZoneObj.y0, 0)), Math.round(asNumber(blueZoneObj.y1, rows - 1))))
    : rows - 1;

  const reds = rawTanks.filter((t) => asString(t.team) === "red");
  const occupied = new Set<string>();
  for (const r of reds) {
    occupied.add(`${Math.round(asNumber(r.x, 6))},${Math.round(asNumber(r.y, 97))}`);
  }

  const mirroredBlues: JsonObject[] = reds.map((r, idx) => {
    const rx = Math.round(asNumber(r.x, 6));
    const ry = Math.round(asNumber(r.y, 97));
    const hdg = Math.round(asNumber(r.heading_mdeg, 90000));
    // Horizontal reflection across X axis (0° N -> 0° N, 90° E -> 270° W, 45° NE -> 315° NW)
    const mirroredHdg = ((360000 - ((hdg % 360000) + 360000) % 360000) % 360000);
    const redId = asString(r.id, `red_${idx + 1}`);
    const blueId = redId.startsWith("red_")
      ? `blue_${redId.slice(4)}`
      : `blue_${idx + 1}`;
    const redName = asString(r.name, `Red Tank ${idx + 1}`);
    const blueName = redName.replace(/^Red\b/i, "Blue");
    const prefX = Math.max(0, Math.min(cols - 1, cols - 1 - rx));
    const cell = pickFreeCellInBounds(
      prefX,
      ry,
      blueMinX,
      blueMaxX,
      blueMinY,
      blueMaxY,
      occupied,
    );
    occupied.add(`${cell.x},${cell.y}`);
    return {
      id: blueId,
      name: blueName,
      team: "blue",
      x: cell.x,
      y: cell.y,
      heading_mdeg: mirroredHdg,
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
    const team = asString(t.team, "red");
    const zoneObj = asArray(located.def.entry_zones)
      .map((z) => asObject(z))
      .find((z) => z !== null && asString(z.team) === team);
    const minX = zoneObj
      ? Math.max(0, Math.min(Math.round(asNumber(zoneObj.x0, 0)), Math.round(asNumber(zoneObj.x1, cols - 1))))
      : 0;
    const maxX = zoneObj
      ? Math.min(cols - 1, Math.max(Math.round(asNumber(zoneObj.x0, 0)), Math.round(asNumber(zoneObj.x1, cols - 1))))
      : cols - 1;
    const minY = zoneObj
      ? Math.max(0, Math.min(Math.round(asNumber(zoneObj.y0, 0)), Math.round(asNumber(zoneObj.y1, rows - 1))))
      : 0;
    const maxY = zoneObj
      ? Math.min(rows - 1, Math.max(Math.round(asNumber(zoneObj.y0, 0)), Math.round(asNumber(zoneObj.y1, rows - 1))))
      : rows - 1;
    if (patch.x !== undefined) {
      t.x = Math.max(minX, Math.min(maxX, Math.round(patch.x)));
    }
    if (patch.y !== undefined) {
      t.y = Math.max(minY, Math.min(maxY, Math.round(patch.y)));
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

/**
 * Why the server refuses a key spot's name beside the earlier ones, or null (`check_spot_name` and
 * `is_designator_shaped`, crates/tacsim/src/definitions/arena.rs). R and B are the teams' letters.
 */
export function arenaSpotNameProblem(name: string, earlier: readonly string[]): string | null {
  const bytes = utf8ByteLength(name);
  if (bytes < 2 || bytes > MAX_SPOT_NAME_BYTES) return `a spot's name is 2 to ${MAX_SPOT_NAME_BYTES} bytes`;
  if (!/^[ -~]*$/.test(name)) return "a spot's name is printable ASCII";
  if (name.trim() !== name || !name.trim()) return "a spot's name neither starts nor ends with a space";
  const twin = earlier.find((other) => other.toLowerCase() === name.toLowerCase());
  if (twin !== undefined) return `a spot's name is its own whatever the case; ${twin} is taken`;
  if (/^([rb][a-z]+|x[0-9]+)$/i.test(name)) return "a spot's name may not read as a contact's designator";
  return null;
}

export function addArenaKeySpot(
  doc: JsonValue,
  name: string,
  x: number,
  y: number,
): JsonValue {
  const cleanName = name.trim();
  const probe = locateArenaEntry(doc);
  if (!probe) return doc;
  const rawSpots = asArray(probe.def.key_spots);
  if (rawSpots.length >= MAX_KEY_SPOTS) return doc;
  if (arenaSpotNameProblem(cleanName, rawSpots.map((s) => asString(asObject(s)?.name)))) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(located.def.rows, 256)));
  const cx = Math.max(0, Math.min(cols - 1, Math.round(x)));
  const cy = Math.max(0, Math.min(rows - 1, Math.round(y)));
  const spots = asArray(located.def.key_spots);
  spots.push({ name: cleanName, x: cx, y: cy });
  located.def.key_spots = spots;
  return next;
}

/** Rename a key spot, and the spot of a mode that is held there with it. */
export function renameArenaKeySpot(doc: JsonValue, spotName: string, nextName: string): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe || spotName === nextName) return doc;
  const names = asArray(probe.def.key_spots).map((s) => asString(asObject(s)?.name));
  if (!names.includes(spotName) || arenaSpotNameProblem(nextName, names.filter((n) => n !== spotName))) return doc;

  const next = cloneJson(doc);
  const { def } = locateArenaEntry(next)!;
  for (const spot of asArray(def.key_spots).map((s) => asObject(s))) {
    if (spot && asString(spot.name) === spotName) spot.name = nextName;
  }
  for (const mode of asArray(def.modes).map((m) => asObject(m))) {
    if (mode && asString(mode.spot) === spotName) mode.spot = nextName;
  }
  return next;
}

/** Why an arena's figures are what they are. */
export function arenaNoteOf(doc: JsonValue): string {
  return asString(locateArenaEntry(doc)?.def.note);
}

/** Set the note. The server writes no empty one. */
export function setArenaNote(doc: JsonValue, note: string): JsonValue {
  const next = cloneJson(doc);
  const def = locateArenaEntry(next)?.def;
  if (!def) return doc;
  if (note) def.note = note;
  else delete def.note;
  return next;
}

export function removeArenaKeySpot(
  doc: JsonValue,
  spotName: string,
): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe || !spotName) return doc;
  const rawSpots = asArray(probe.def.key_spots);
  if (rawSpots.length <= 1) return doc;
  if (!rawSpots.some((s) => asString(asObject(s)?.name) === spotName)) return doc;
  const referencedByMode = asArray(probe.def.modes).some(
    (m) => asString(asObject(m)?.spot) === spotName,
  );
  if (referencedByMode) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  located.def.key_spots = asArray(located.def.key_spots).filter(
    (s) => asString(asObject(s)?.name) !== spotName,
  );
  return next;
}

export function removeArenaWaypointNode(
  doc: JsonValue,
  nodeId: string,
): JsonValue {
  const cleanId = nodeId.trim();
  if (!cleanId || cleanId === "muster_red" || cleanId === "muster_blue") return doc;
  const probe = locateArenaEntry(doc);
  const probeWp = asObject(probe?.def.waypoints);
  if (!probe || !probeWp) return doc;
  const rawNodes = asArray(probeWp.nodes);
  if (!rawNodes.some((n) => asString(asObject(n)?.id) === cleanId)) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const wp = asObject(located.def.waypoints)!;
  wp.nodes = asArray(wp.nodes).filter(
    (n) => asString(asObject(n)?.id) !== cleanId,
  );
  wp.edges = asArray(wp.edges).filter((rawEdge) => {
    const pair = asArray(rawEdge);
    if (pair.length < 2) return false;
    return asString(pair[0]) !== cleanId && asString(pair[1]) !== cleanId;
  });
  return next;
}

export function toggleArenaWaypointEdge(
  doc: JsonValue,
  nodeA: string,
  nodeB: string,
): JsonValue {
  const a = nodeA.trim();
  const b = nodeB.trim();
  if (!a || !b || a === b) return doc;
  const probe = locateArenaEntry(doc);
  const probeWp = asObject(probe?.def.waypoints);
  if (!probe || !probeWp) return doc;
  const nodeIds = new Set(asArray(probeWp.nodes).map((n) => asString(asObject(n)?.id)));
  if (!nodeIds.has(a) || !nodeIds.has(b)) return doc;

  const rawEdges = asArray(probeWp.edges);
  const matchIdx = rawEdges.findIndex((rawEdge) => {
    const pair = asArray(rawEdge);
    if (pair.length < 2) return false;
    const ea = asString(pair[0]);
    const eb = asString(pair[1]);
    return (ea === a && eb === b) || (ea === b && eb === a);
  });
  if (matchIdx < 0 && rawEdges.length >= MAX_WAYPOINT_EDGES) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const wp = asObject(located.def.waypoints)!;
  const edges = asArray(wp.edges);
  if (matchIdx >= 0) {
    edges.splice(matchIdx, 1);
  } else {
    edges.push([a, b]);
  }
  wp.edges = edges;
  return next;
}

export function addArenaHoldMode(
  doc: JsonValue,
  spot?: string,
  radiusCells = 6,
  holdMs = 120_000,
): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe) return doc;
  const spots = asArray(probe.def.key_spots)
    .map((s) => asString(asObject(s)?.name))
    .filter(Boolean);
  const targetSpot = (spot?.trim() || spots[0] || "").trim();
  // The server refuses a mode word declared twice.
  if (!targetSpot || asArray(probe.def.modes).some((m) => asString(asObject(m)?.mode) === "hold")) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const modes = asArray(located.def.modes);
  const safeRadius = Math.max(1, Math.min(MAX_HOLD_RADIUS_CELLS, Math.round(radiusCells)));
  const snappedMs = Math.max(
    MIN_HOLD_MS,
    Math.min(MAX_HOLD_MS, Math.round(holdMs / 1000) * 1000),
  );
  modes.push({
    mode: "hold",
    spot: targetSpot,
    radius_cells: safeRadius,
    hold_ms: snappedMs,
  });
  located.def.modes = modes;
  return next;
}

/** Remove a mode. A ground without one is fought to elimination, and its file then has no `modes`. */
export function removeArenaHoldMode(
  doc: JsonValue,
  modeIndex: number,
): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe) return doc;
  const rawModes = asArray(probe.def.modes);
  if (modeIndex < 0 || modeIndex >= rawModes.length) return doc;
  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const modes = asArray(located.def.modes);
  modes.splice(modeIndex, 1);
  if (modes.length > 0) located.def.modes = modes;
  else delete located.def.modes;
  return next;
}

export function addArenaTankSpawn(
  doc: JsonValue,
  team: "red" | "blue",
  unit = "tacsim.unit.line_tank",
): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe) return doc;
  const rawTanks = asArray(probe.def.tanks);
  if (rawTanks.length >= MAX_ARENA_UNITS) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const cols = Math.max(1, Math.round(asNumber(located.def.cols, 256)));
  const rows = Math.max(1, Math.round(asNumber(located.def.rows, 256)));
  const tanks = asArray(located.def.tanks);

  const existingIds = new Set(tanks.map((t) => asString(asObject(t)?.id)));
  const occupied = new Set(
    tanks
      .map((t) => asObject(t))
      .filter((t): t is JsonObject => t !== null)
      .map((t) => `${Math.round(asNumber(t.x, 0))},${Math.round(asNumber(t.y, 0))}`),
  );

  let n = 1;
  while (existingIds.has(`${team}_${n}`)) n += 1;
  const tankId = `${team}_${n}`;
  const labelPrefix = team === "red" ? "Red" : "Blue";

  const zoneObj = asArray(located.def.entry_zones)
    .map((z) => asObject(z))
    .find((z) => z !== null && asString(z.team) === team);
  const minX = zoneObj
    ? Math.max(0, Math.min(Math.round(asNumber(zoneObj.x0, 0)), Math.round(asNumber(zoneObj.x1, cols - 1))))
    : team === "red"
      ? 0
      : Math.max(0, cols - 16);
  const maxX = zoneObj
    ? Math.min(cols - 1, Math.max(Math.round(asNumber(zoneObj.x0, 0)), Math.round(asNumber(zoneObj.x1, cols - 1))))
    : team === "red"
      ? Math.min(cols - 1, 15)
      : cols - 1;
  const minY = zoneObj
    ? Math.max(0, Math.min(Math.round(asNumber(zoneObj.y0, 0)), Math.round(asNumber(zoneObj.y1, rows - 1))))
    : 0;
  const maxY = zoneObj
    ? Math.min(rows - 1, Math.max(Math.round(asNumber(zoneObj.y0, 0)), Math.round(asNumber(zoneObj.y1, rows - 1))))
    : rows - 1;

  const prefX = Math.round((minX + maxX) / 2);
  const prefY = Math.round((minY + maxY) / 2);
  const cell = pickFreeCellInBounds(prefX, prefY, minX, maxX, minY, maxY, occupied);
  const cleanUnit = unit.trim() || "tacsim.unit.line_tank";

  tanks.push({
    id: tankId,
    name: `${labelPrefix} Tank ${n}`,
    team,
    x: cell.x,
    y: cell.y,
    heading_mdeg: team === "red" ? 90000 : 270000,
    unit: cleanUnit,
  });
  located.def.tanks = tanks;
  return next;
}

export function removeArenaTankSpawn(
  doc: JsonValue,
  tankId: string,
): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe || !tankId) return doc;
  const rawTanks = asArray(probe.def.tanks)
    .map((t) => asObject(t))
    .filter((t): t is JsonObject => t !== null);
  const target = rawTanks.find((t) => asString(t.id) === tankId);
  if (!target) return doc;
  const team = asString(target.team);
  const teamCount = rawTanks.filter((t) => asString(t.team) === team).length;
  if (teamCount <= 1) return doc;

  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  located.def.tanks = asArray(located.def.tanks).filter(
    (t) => asString(asObject(t)?.id) !== tankId,
  );
  return next;
}

export type ArenaScenarioPresetId =
  | "crossroads_basin"
  | "twin_ridge_corridor"
  | "citadel_siege"
  | "recon_skirmish";

export interface ArenaScenarioPresetMeta {
  id: ArenaScenarioPresetId;
  label: string;
}

export const ARENA_SCENARIO_PRESETS: readonly ArenaScenarioPresetMeta[] = [
  { id: "crossroads_basin", label: "Crossroads Basin (3v3 Classic Hold)" },
  { id: "twin_ridge_corridor", label: "Twin Ridge Corridor (4v4 Dual-Lane)" },
  { id: "citadel_siege", label: "Central Citadel (5v5 Heavy Armor)" },
  { id: "recon_skirmish", label: "Fast Recon Skirmish (2v2 Light)" },
] as const;

/**
 * Apply one of 4 mathematically symmetric battlefield scenario presets scaled to
 * the arena's grid dimensions, guaranteeing 0m Red-vs-Blue arrival delta, 100%
 * road-graph connectivity, and zero spawn/entry-zone/hold-radius conflicts.
 */
export function applyArenaScenarioPreset(
  doc: JsonValue,
  presetId: ArenaScenarioPresetId | string,
): JsonValue {
  const probe = locateArenaEntry(doc);
  if (!probe) return doc;
  const next = cloneJson(doc);
  const located = locateArenaEntry(next)!;
  const cols = Math.max(64, Math.min(MAX_ARENA_SIDE, Math.round(asNumber(located.def.cols, 256))));
  const rows = Math.max(64, Math.min(MAX_ARENA_SIDE, Math.round(asNumber(located.def.rows, 256))));

  const midX = Math.floor(cols / 2);
  const midY = Math.floor(rows / 2);
  const zoneHalfW = Math.max(6, Math.min(10, Math.floor(cols * 0.035)));
  const redX = Math.max(zoneHalfW + 2, Math.floor(cols * 0.08));
  const blueX = Math.min(cols - 1 - zoneHalfW - 2, 2 * midX - redX);
  const effectiveRedX = 2 * midX - blueX;
  const zoneY0 = Math.max(4, Math.floor(rows * 0.25));
  const zoneY1 = Math.min(rows - 5, Math.floor(rows * 0.75));
  const flankOffsetY = Math.max(16, Math.floor(rows * 0.25));
  const gateOffsetX = Math.max(20, Math.floor((midX - effectiveRedX) * 0.5));

  const redZone = {
    team: "red",
    x0: Math.max(0, effectiveRedX - zoneHalfW),
    y0: zoneY0,
    x1: Math.min(midX - 16, effectiveRedX + zoneHalfW),
    y1: zoneY1,
  };
  const blueZone = {
    team: "blue",
    x0: Math.max(midX + 16, blueX - zoneHalfW),
    y0: zoneY0,
    x1: Math.min(cols - 1, blueX + zoneHalfW),
    y1: zoneY1,
  };

  let nodes: Array<{ id: string; x: number; y: number }>;
  let edges: Array<[string, string]>;
  let spots: Array<{ name: string; x: number; y: number }>;
  let modes: Array<{ mode: string; spot: string; radius_cells: number; hold_ms: number }>;
  let teamUnits: string[];

  if (presetId === "twin_ridge_corridor") {
    const northY = Math.min(rows - 12, midY + flankOffsetY);
    const southY = Math.max(12, midY - flankOffsetY);
    nodes = [
      { id: "muster_red", x: effectiveRedX, y: midY },
      { id: "red_staging", x: effectiveRedX + gateOffsetX, y: midY },
      { id: "north_pass", x: midX, y: northY },
      { id: "south_pass", x: midX, y: southY },
      { id: "blue_staging", x: blueX - gateOffsetX, y: midY },
      { id: "muster_blue", x: blueX, y: midY },
    ];
    edges = [
      ["muster_red", "red_staging"],
      ["red_staging", "north_pass"],
      ["red_staging", "south_pass"],
      ["north_pass", "south_pass"],
      ["north_pass", "blue_staging"],
      ["south_pass", "blue_staging"],
      ["blue_staging", "muster_blue"],
    ];
    spots = [
      { name: "North Pass", x: midX, y: northY },
      { name: "South Pass", x: midX, y: southY },
    ];
    // An arena declares each mode once, so one of the two passes is the one to hold.
    modes = [{ mode: "hold", spot: "North Pass", radius_cells: 5, hold_ms: 90_000 }];
    teamUnits = [
      "tacsim.unit.line_tank",
      "tacsim.unit.line_tank",
      "tacsim.unit.biped_mk2",
      "tacsim.unit.scout_mk1",
    ];
  } else if (presetId === "citadel_siege") {
    const northY = Math.min(rows - 12, midY + flankOffsetY);
    const southY = Math.max(12, midY - flankOffsetY);
    nodes = [
      { id: "muster_red", x: effectiveRedX, y: midY },
      { id: "west_gate", x: effectiveRedX + gateOffsetX, y: midY },
      { id: "north_flank", x: midX, y: northY },
      { id: "citadel", x: midX, y: midY },
      { id: "south_flank", x: midX, y: southY },
      { id: "east_gate", x: blueX - gateOffsetX, y: midY },
      { id: "muster_blue", x: blueX, y: midY },
    ];
    edges = [
      ["muster_red", "west_gate"],
      ["west_gate", "citadel"],
      ["west_gate", "north_flank"],
      ["west_gate", "south_flank"],
      ["north_flank", "citadel"],
      ["south_flank", "citadel"],
      ["citadel", "east_gate"],
      ["north_flank", "east_gate"],
      ["south_flank", "east_gate"],
      ["east_gate", "muster_blue"],
    ];
    spots = [
      { name: "Citadel Plaza", x: midX, y: midY },
      { name: "North Flank", x: midX, y: northY },
      { name: "South Flank", x: midX, y: southY },
    ];
    modes = [{ mode: "hold", spot: "Citadel Plaza", radius_cells: 8, hold_ms: 180_000 }];
    teamUnits = [
      "tacsim.unit.line_tank",
      "tacsim.unit.line_tank",
      "tacsim.unit.line_tank",
      "tacsim.unit.biped_mk2",
      "tacsim.unit.scout_mk1",
    ];
  } else if (presetId === "recon_skirmish") {
    const northY = Math.min(rows - 12, midY + flankOffsetY);
    const southY = Math.max(12, midY - flankOffsetY);
    nodes = [
      { id: "muster_red", x: effectiveRedX, y: midY },
      { id: "relay_alpha", x: midX, y: northY },
      { id: "relay_center", x: midX, y: midY },
      { id: "relay_beta", x: midX, y: southY },
      { id: "muster_blue", x: blueX, y: midY },
    ];
    edges = [
      ["muster_red", "relay_alpha"],
      ["muster_red", "relay_center"],
      ["muster_red", "relay_beta"],
      ["relay_alpha", "muster_blue"],
      ["relay_center", "muster_blue"],
      ["relay_beta", "muster_blue"],
    ];
    spots = [
      { name: "Center Relay", x: midX, y: midY },
      { name: "Alpha Dish", x: midX, y: northY },
      { name: "Beta Dish", x: midX, y: southY },
    ];
    modes = [{ mode: "hold", spot: "Center Relay", radius_cells: 5, hold_ms: 60_000 }];
    teamUnits = ["tacsim.unit.scout_mk1", "tacsim.unit.scout_mk1"];
  } else {
    // crossroads_basin
    const northY = Math.min(rows - 12, midY + flankOffsetY);
    const southY = Math.max(12, midY - flankOffsetY);
    nodes = [
      { id: "muster_red", x: effectiveRedX, y: midY },
      { id: "north_ridge", x: midX, y: northY },
      { id: "xroads", x: midX, y: midY },
      { id: "south_ford", x: midX, y: southY },
      { id: "muster_blue", x: blueX, y: midY },
    ];
    edges = [
      ["muster_red", "north_ridge"],
      ["muster_red", "xroads"],
      ["muster_red", "south_ford"],
      ["north_ridge", "muster_blue"],
      ["xroads", "muster_blue"],
      ["south_ford", "muster_blue"],
    ];
    spots = [
      { name: "Crossroads", x: midX, y: midY },
      { name: "North Ridge", x: midX, y: northY },
      { name: "South Ford", x: midX, y: southY },
    ];
    modes = [{ mode: "hold", spot: "Crossroads", radius_cells: 6, hold_ms: 120_000 }];
    teamUnits = [
      "tacsim.unit.line_tank",
      "tacsim.unit.line_tank",
      "tacsim.unit.scout_mk1",
    ];
  }

  const tanks: Array<{
    id: string;
    name: string;
    team: string;
    x: number;
    y: number;
    heading_mdeg: number;
    unit: string;
  }> = [];
  const count = teamUnits.length;
  const spanY = Math.max(4, zoneY1 - zoneY0 - 4);
  for (let i = 0; i < count; i++) {
    const sy =
      count === 1
        ? midY
        : Math.round(zoneY0 + 2 + (spanY * i) / (count - 1));
    tanks.push({
      id: `red_${i + 1}`,
      name: `Red Unit ${i + 1}`,
      team: "red",
      x: effectiveRedX,
      y: sy,
      heading_mdeg: 90_000,
      unit: teamUnits[i]!,
    });
  }
  for (let i = 0; i < count; i++) {
    const sy =
      count === 1
        ? midY
        : Math.round(zoneY0 + 2 + (spanY * i) / (count - 1));
    tanks.push({
      id: `blue_${i + 1}`,
      name: `Blue Unit ${i + 1}`,
      team: "blue",
      x: blueX,
      y: sy,
      heading_mdeg: 270_000,
      unit: teamUnits[i]!,
    });
  }

  located.def.entry_zones = [redZone, blueZone];
  located.def.key_spots = spots;
  located.def.waypoints = { nodes, edges };
  located.def.modes = modes;
  located.def.tanks = tanks;
  return next;
}
