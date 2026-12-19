// Pure DOM-free Station Walkability, Reachability Heatmap, Shortest-Path Finder,
// Asymmetric Exit Detector, and Same-Deck Spatial Overlap Analyzer (Content Studio PR 17).
import type { JsonValue } from "../proto";
import { autoArrangeStationDeck } from "./station-autolayout";
import {
  addStationExit,
  extractStationBlueprint,
  type StationBlueprint,
  type StationRoomNode,
} from "./station-layout-editor";

export interface AsymmetricExitFinding {
  exitId: string;
  fromRoomId: string;
  toRoomId: string;
  suggestedReturnName: string;
}

export interface RoomOverlapPair {
  roomAId: string;
  roomBId: string;
  floorIndex: number;
  overlapAreaSqM: number;
}

export interface StationWalkabilityReport {
  startRoomId: string;
  totalRooms: number;
  reachableCount: number;
  hopDistance: Record<string, number>;
  unreachableRoomIds: string[];
  oneWayTrapRoomIds: string[];
  asymmetricExits: AsymmetricExitFinding[];
  overlappingPairs: RoomOverlapPair[];
  walkabilityScore: number;
}

export const STATION_WALK_SPEED_MPS = 1.4;
export const STATION_VERTICAL_CLIMB_SPEED_MPS = 0.55;
export const STATION_DOOR_TRAVERSAL_S = 1.5;

export interface ShortestPathStep {
  fromRoomId: string;
  toRoomId: string;
  exitId: string;
  exitName: string;
  crossDeck: boolean;
  portalMode: string;
  distanceM: number;
  stepSeconds: number;
}

export interface ShortestPathResult {
  found: boolean;
  fromRoomId: string;
  toRoomId: string;
  roomIds: string[];
  steps: ShortestPathStep[];
  totalDistanceM: number;
  estimatedWalkSeconds: number;
  deckTransitions: number;
}

export interface MultiDeckStackRoom {
  roomId: string;
  name: string;
  deckIndex: number;
  nx0: number;
  ny0: number;
  nx1: number;
  ny1: number;
  ncx: number;
  ncy: number;
  isDock: boolean;
  isRestricted: boolean;
}

export interface MultiDeckStackLayer {
  deckIndex: number;
  name: string;
  zOffsetM: number;
  rooms: MultiDeckStackRoom[];
}

export interface MultiDeckShaftLink {
  exitId: string;
  fromRoomId: string;
  toRoomId: string;
  fromDeck: number;
  toDeck: number;
  portalMode: string;
  dzM: number;
  fromNx: number;
  fromNy: number;
  toNx: number;
  toNy: number;
}

export interface MultiDeckStackSummary {
  layers: MultiDeckStackLayer[];
  shafts: MultiDeckShaftLink[];
}

function normalizeRoomRef(raw: string, roomSet: Set<string>, packId: string): string | null {
  if (!raw) return null;
  if (roomSet.has(raw)) return raw;
  const prefix = `${packId}.`;
  if (packId && raw.startsWith(prefix)) {
    const stripped = raw.slice(prefix.length);
    if (roomSet.has(stripped)) return stripped;
  }
  const idx = raw.lastIndexOf(".room.");
  if (idx >= 0) {
    const candidate = raw.slice(idx + 1);
    if (roomSet.has(candidate)) return candidate;
  }
  return null;
}

/** Pick the natural arrival / berth starting room for reachability analysis. */
export function resolveDefaultStartRoom(blueprint: StationBlueprint): string {
  if (blueprint.rooms.length === 0) return "";
  const dock = blueprint.rooms.find((r) => r.markers.includes("port.dock"));
  if (dock) return dock.id;
  const named = blueprint.rooms.find((r) =>
    /berth|dock|pad|airlock|arrival/i.test(`${r.id} ${r.name}`),
  );
  if (named) return named.id;
  return blueprint.rooms[0]!.id;
}

function oppositeDirectionName(names: string[]): string {
  const raw = (names[0] ?? "").split(";")[0] ?? "";
  const first = raw.replace(/<[^>]*>/g, "").trim().toLowerCase();
  const opposites: Record<string, string> = {
    north: "south",
    n: "south",
    south: "north",
    s: "north",
    east: "west",
    e: "west",
    west: "east",
    w: "east",
    up: "down",
    u: "down",
    down: "up",
    d: "up",
    in: "out",
    out: "in",
    fore: "aft",
    forward: "aft",
    aft: "fore",
    port: "starboard",
    starboard: "port",
  };
  return opposites[first] ?? "back";
}

/** Compute full walkability, reachability, one-way traps, asymmetric exits, and same-deck overlaps. */
export function analyzeStationWalkability(
  blueprint: StationBlueprint,
  preferredStartRoomId?: string,
): StationWalkabilityReport {
  const roomMap = new Map<string, StationRoomNode>();
  const roomSet = new Set<string>();
  for (const r of blueprint.rooms) {
    roomMap.set(r.id, r);
    roomSet.add(r.id);
  }

  const startRoomId =
    preferredStartRoomId && roomSet.has(preferredStartRoomId)
      ? preferredStartRoomId
      : resolveDefaultStartRoom(blueprint);

  const forward = new Map<string, Array<{ to: string; exitId: string; names: string[] }>>();
  const reverse = new Map<string, string[]>();
  const edgePairs = new Set<string>();

  for (const r of blueprint.rooms) {
    forward.set(r.id, []);
    reverse.set(r.id, []);
  }

  const normalizedExits: Array<{ id: string; from: string; to: string; names: string[]; bidirectional: boolean; locked: boolean }> = [];
  for (const ex of blueprint.exits) {
    const from = normalizeRoomRef(ex.from, roomSet, blueprint.packId);
    const to = normalizeRoomRef(ex.to, roomSet, blueprint.packId);
    if (!from || !to || from === to) continue;
    const bidirectional = ex.names.length >= 2;
    const locked = Boolean(ex.lock && ex.lock.trim().length > 0);
    // Locked exits are not public ways (mush-atlas/src/validate.rs: `let public = def.lock.is_none();`).
    if (!locked) {
      forward.get(from)!.push({ to, exitId: ex.id, names: ex.names });
      reverse.get(to)!.push(from);
      if (bidirectional) {
        // Canonical mush-atlas 2-name exit (`names.length >= 2`) defines both directions on one entry.
        forward.get(to)!.push({ to: from, exitId: ex.id, names: [ex.names[1]!] });
        reverse.get(from)!.push(to);
      }
    }
    edgePairs.add(`${from}->${to}`);
    if (bidirectional) {
      edgePairs.add(`${to}->${from}`);
    }
    normalizedExits.push({ id: ex.id, from, to, names: ex.names, bidirectional, locked });
  }

  // Forward BFS from start room
  const hopDistance: Record<string, number> = {};
  if (startRoomId) {
    const queue: string[] = [startRoomId];
    hopDistance[startRoomId] = 0;
    let head = 0;
    while (head < queue.length) {
      const cur = queue[head++]!;
      const dist = hopDistance[cur]!;
      for (const edge of forward.get(cur) ?? []) {
        if (hopDistance[edge.to] === undefined) {
          hopDistance[edge.to] = dist + 1;
          queue.push(edge.to);
        }
      }
    }
  }

  // Reverse BFS: rooms that can reach start room
  const canReturn = new Set<string>();
  if (startRoomId) {
    const rQueue: string[] = [startRoomId];
    canReturn.add(startRoomId);
    let head = 0;
    while (head < rQueue.length) {
      const cur = rQueue[head++]!;
      for (const prev of reverse.get(cur) ?? []) {
        if (!canReturn.has(prev)) {
          canReturn.add(prev);
          rQueue.push(prev);
        }
      }
    }
  }

  const unreachableRoomIds: string[] = [];
  const oneWayTrapRoomIds: string[] = [];
  for (const r of blueprint.rooms) {
    // Restricted rooms are staff-only and exempt from public reachability (mush-atlas `own_public`).
    if (r.access === "restricted") continue;
    if (hopDistance[r.id] === undefined) {
      unreachableRoomIds.push(r.id);
    } else if (!canReturn.has(r.id)) {
      oneWayTrapRoomIds.push(r.id);
    }
  }

  // Asymmetric one-way exits
  const asymmetricExits: AsymmetricExitFinding[] = [];
  const seenAsym = new Set<string>();
  for (const ex of normalizedExits) {
    const key = `${ex.from}->${ex.to}`;
    if (!edgePairs.has(`${ex.to}->${ex.from}`) && !seenAsym.has(key)) {
      seenAsym.add(key);
      asymmetricExits.push({
        exitId: ex.id,
        fromRoomId: ex.from,
        toRoomId: ex.to,
        suggestedReturnName: oppositeDirectionName(ex.names),
      });
    }
  }

  // Same-deck 2D bounding-rect overlaps
  const overlappingPairs: RoomOverlapPair[] = [];
  const rectRooms = blueprint.rooms.filter((r) => r.hasRect);
  for (let i = 0; i < rectRooms.length; i++) {
    const a = rectRooms[i]!;
    for (let j = i + 1; j < rectRooms.length; j++) {
      const b = rectRooms[j]!;
      if (a.floorIndex !== b.floorIndex) continue;
      const ix = Math.min(a.rect[2], b.rect[2]) - Math.max(a.rect[0], b.rect[0]);
      const iy = Math.min(a.rect[3], b.rect[3]) - Math.max(a.rect[1], b.rect[1]);
      if (ix > 0.1 && iy > 0.1) {
        overlappingPairs.push({
          roomAId: a.id,
          roomBId: b.id,
          floorIndex: a.floorIndex,
          overlapAreaSqM: Math.round(ix * iy * 10) / 10,
        });
      }
    }
  }

  const totalRooms = blueprint.rooms.length;
  const reachableCount = Object.keys(hopDistance).length;
  const penalty =
    unreachableRoomIds.length * 18 +
    oneWayTrapRoomIds.length * 12 +
    overlappingPairs.length * 10 +
    Math.min(20, asymmetricExits.length * 4);
  const walkabilityScore = totalRooms === 0 ? 100 : Math.max(0, Math.min(100, 100 - penalty));

  return {
    startRoomId,
    totalRooms,
    reachableCount,
    hopDistance,
    unreachableRoomIds,
    oneWayTrapRoomIds,
    asymmetricExits,
    overlappingPairs,
    walkabilityScore,
  };
}

/** Compute the shortest walkable public path between two rooms (including cross-deck stairs/lifts & transit time). */
export function findShortestRoomPath(
  blueprint: StationBlueprint,
  fromRoomId: string,
  toRoomId: string,
  includeLocked = false,
): ShortestPathResult {
  const empty: ShortestPathResult = {
    found: false,
    fromRoomId,
    toRoomId,
    roomIds: [],
    steps: [],
    totalDistanceM: 0,
    estimatedWalkSeconds: 0,
    deckTransitions: 0,
  };
  const roomMap = new Map<string, StationRoomNode>();
  const roomSet = new Set<string>();
  for (const r of blueprint.rooms) {
    roomMap.set(r.id, r);
    roomSet.add(r.id);
  }
  const deckZByIndex = new Map<number, number>();
  for (const d of blueprint.decks) deckZByIndex.set(d.index, d.zOffsetM);

  if (!roomSet.has(fromRoomId) || !roomSet.has(toRoomId)) return empty;
  if (fromRoomId === toRoomId) {
    return {
      found: true,
      fromRoomId,
      toRoomId,
      roomIds: [fromRoomId],
      steps: [],
      totalDistanceM: 0,
      estimatedWalkSeconds: 0,
      deckTransitions: 0,
    };
  }

  const adj = new Map<
    string,
    Array<{ to: string; exitId: string; exitName: string; portalMode: string; explicitDistanceM: number | null; dzM: number | null }>
  >();
  for (const r of blueprint.rooms) adj.set(r.id, []);
  for (const ex of blueprint.exits) {
    if (!includeLocked && ex.lock && ex.lock.trim().length > 0) continue;
    const f = normalizeRoomRef(ex.from, roomSet, blueprint.packId);
    const t = normalizeRoomRef(ex.to, roomSet, blueprint.packId);
    if (!f || !t || f === t) continue;
    const portalMode = ex.portalMode || "door";
    const explicitDist = typeof ex.distanceM === "number" && Number.isFinite(ex.distanceM) && ex.distanceM > 0 ? ex.distanceM : null;
    adj.get(f)!.push({
      to: t,
      exitId: ex.id,
      exitName: ex.names[0] ?? ex.id,
      portalMode,
      explicitDistanceM: explicitDist,
      dzM: ex.dzM,
    });
    if (ex.names.length >= 2) {
      adj.get(t)!.push({
        to: f,
        exitId: ex.id,
        exitName: ex.names[1] || ex.id,
        portalMode,
        explicitDistanceM: explicitDist,
        dzM: ex.dzM !== null ? -ex.dzM : null,
      });
    }
  }

  const parent = new Map<
    string,
    { prev: string; exitId: string; exitName: string; portalMode: string; explicitDistanceM: number | null; dzM: number | null }
  >();
  const visited = new Set<string>([fromRoomId]);
  const queue: string[] = [fromRoomId];
  let head = 0;

  while (head < queue.length) {
    const cur = queue[head++]!;
    if (cur === toRoomId) break;
    for (const edge of adj.get(cur) ?? []) {
      if (!visited.has(edge.to)) {
        visited.add(edge.to);
        parent.set(edge.to, {
          prev: cur,
          exitId: edge.exitId,
          exitName: edge.exitName,
          portalMode: edge.portalMode,
          explicitDistanceM: edge.explicitDistanceM,
          dzM: edge.dzM,
        });
        queue.push(edge.to);
      }
    }
  }

  if (!visited.has(toRoomId)) return empty;

  const roomIds: string[] = [];
  const steps: ShortestPathStep[] = [];
  let cursor = toRoomId;
  while (cursor !== fromRoomId) {
    roomIds.push(cursor);
    const p = parent.get(cursor)!;
    const rFrom = roomMap.get(p.prev);
    const rTo = roomMap.get(cursor);
    const crossDeck = Boolean(rFrom && rTo && rFrom.floorIndex !== rTo.floorIndex);
    let horizM = 10.0;
    if (p.explicitDistanceM !== null) {
      horizM = p.explicitDistanceM;
    } else if (rFrom && rTo) {
      const fx = (rFrom.rect[0] + rFrom.rect[2]) / 2;
      const fy = (rFrom.rect[1] + rFrom.rect[3]) / 2;
      const tx = (rTo.rect[0] + rTo.rect[2]) / 2;
      const ty = (rTo.rect[1] + rTo.rect[3]) / 2;
      horizM = Math.max(4.0, Math.hypot(tx - fx, ty - fy));
    }
    let vertM = 0.0;
    if (crossDeck) {
      if (p.dzM !== null && Number.isFinite(p.dzM)) {
        vertM = Math.abs(p.dzM);
      } else if (rFrom && rTo) {
        const zf = deckZByIndex.get(rFrom.floorIndex) ?? rFrom.floorIndex * 4.5;
        const zt = deckZByIndex.get(rTo.floorIndex) ?? rTo.floorIndex * 4.5;
        vertM = Math.abs(zt - zf);
      }
    }
    const distanceM = Math.round((horizM + vertM) * 10) / 10;
    const doorOverhead = p.portalMode === "open" ? 0 : STATION_DOOR_TRAVERSAL_S;
    const stepSeconds =
      Math.round((horizM / STATION_WALK_SPEED_MPS + vertM / STATION_VERTICAL_CLIMB_SPEED_MPS + doorOverhead) * 10) / 10;

    steps.push({
      fromRoomId: p.prev,
      toRoomId: cursor,
      exitId: p.exitId,
      exitName: p.exitName,
      crossDeck,
      portalMode: p.portalMode,
      distanceM,
      stepSeconds,
    });
    cursor = p.prev;
  }
  roomIds.push(fromRoomId);
  roomIds.reverse();
  steps.reverse();

  let totalDistanceM = 0;
  let estimatedWalkSeconds = 0;
  let deckTransitions = 0;
  for (const s of steps) {
    totalDistanceM += s.distanceM;
    estimatedWalkSeconds += s.stepSeconds;
    if (s.crossDeck) deckTransitions++;
  }

  return {
    found: true,
    fromRoomId,
    toRoomId,
    roomIds,
    steps,
    totalDistanceM: Math.round(totalDistanceM * 10) / 10,
    estimatedWalkSeconds: Math.round(estimatedWalkSeconds * 10) / 10,
    deckTransitions,
  };
}

/** Build a normalized multi-deck stack & vertical shaft summary for isometric deck visualization. */
export function extractMultiDeckStack(blueprint: StationBlueprint | null): MultiDeckStackSummary {
  if (!blueprint) return { layers: [], shafts: [] };
  const spanX = Math.max(10, blueprint.bounds.maxX - blueprint.bounds.minX);
  const spanY = Math.max(10, blueprint.bounds.maxY - blueprint.bounds.minY);
  const clamp01 = (v: number): number => Math.max(0, Math.min(1, Math.round(v * 1000) / 1000));

  const roomNormById = new Map<string, MultiDeckStackRoom>();
  const sortedDecks = [...blueprint.decks].sort((a, b) => a.index - b.index);
  const layers: MultiDeckStackLayer[] = sortedDecks.map((d) => {
    const rooms: MultiDeckStackRoom[] = blueprint.rooms
      .filter((r) => r.floorIndex === d.index)
      .map((r) => {
        const nx0 = clamp01((r.rect[0] - blueprint.bounds.minX) / spanX);
        const nx1 = clamp01((r.rect[2] - blueprint.bounds.minX) / spanX);
        const ny0 = clamp01((r.rect[1] - blueprint.bounds.minY) / spanY);
        const ny1 = clamp01((r.rect[3] - blueprint.bounds.minY) / spanY);
        const item: MultiDeckStackRoom = {
          roomId: r.id,
          name: r.name,
          deckIndex: r.floorIndex,
          nx0,
          ny0,
          nx1,
          ny1,
          ncx: Math.round(((nx0 + nx1) / 2) * 1000) / 1000,
          ncy: Math.round(((ny0 + ny1) / 2) * 1000) / 1000,
          isDock: r.markers.includes("port.dock"),
          isRestricted: r.access === "staff" || r.access === "restricted",
        };
        roomNormById.set(r.id, item);
        return item;
      });
    return {
      deckIndex: d.index,
      name: d.name,
      zOffsetM: d.zOffsetM,
      rooms,
    };
  });

  const roomSet = new Set<string>(blueprint.rooms.map((r) => r.id));
  const deckZ = new Map<number, number>(blueprint.decks.map((d) => [d.index, d.zOffsetM]));
  const shafts: MultiDeckShaftLink[] = [];
  const seenPairs = new Set<string>();
  for (const ex of blueprint.exits) {
    const f = normalizeRoomRef(ex.from, roomSet, blueprint.packId);
    const t = normalizeRoomRef(ex.to, roomSet, blueprint.packId);
    if (!f || !t || f === t) continue;
    const rf = roomNormById.get(f);
    const rt = roomNormById.get(t);
    if (!rf || !rt || rf.deckIndex === rt.deckIndex) continue;
    const pairKey = f < t ? `${f}|${t}` : `${t}|${f}`;
    if (seenPairs.has(pairKey)) continue;
    seenPairs.add(pairKey);
    const dz =
      ex.dzM !== null && Number.isFinite(ex.dzM)
        ? ex.dzM
        : Math.round(((deckZ.get(rt.deckIndex) ?? rt.deckIndex * 4.5) - (deckZ.get(rf.deckIndex) ?? rf.deckIndex * 4.5)) * 10) / 10;
    shafts.push({
      exitId: ex.id,
      fromRoomId: f,
      toRoomId: t,
      fromDeck: rf.deckIndex,
      toDeck: rt.deckIndex,
      portalMode: ex.portalMode || "stair",
      dzM: dz,
      fromNx: rf.ncx,
      fromNy: rf.ncy,
      toNx: rt.ncx,
      toNy: rt.ncy,
    });
  }

  return { layers, shafts };
}

/**
 * One-click repair making a 1-way exit bidirectional in-place (upgrading `names` to a canonical
 * mush-atlas 2-name pair without creating duplicate exit entries). Does nothing if the pair
 * already has a bidirectional or reverse exit.
 */
export function repairMissingReturnExit(
  doc: JsonValue,
  fromRoomId: string,
  toRoomId: string,
  returnName = "back",
): JsonValue {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return doc;
  const bp = extractStationBlueprint(doc);
  const roomSet = new Set<string>(bp?.rooms.map((r) => r.id) ?? []);
  const packId = bp?.packId ?? "";
  const root = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries =
    root.entries && typeof root.entries === "object" && !Array.isArray(root.entries)
      ? (root.entries as Record<string, unknown>)
      : null;

  if (entries) {
    let targetDef: Record<string, unknown> | null = null;
    for (const raw of Object.values(entries)) {
      if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
      const entry = raw as Record<string, unknown>;
      if (entry.kind !== "exit" || !entry.def || typeof entry.def !== "object" || Array.isArray(entry.def)) {
        continue;
      }
      const def = entry.def as Record<string, unknown>;
      const rawFrom = typeof def.from === "string" ? def.from : "";
      const rawTo = typeof def.to === "string" ? def.to : "";
      const normFrom = normalizeRoomRef(rawFrom, roomSet, packId) ?? rawFrom;
      const normTo = normalizeRoomRef(rawTo, roomSet, packId) ?? rawTo;
      const names = Array.isArray(def.names)
        ? def.names.filter((n): n is string => typeof n === "string" && n.trim().length > 0)
        : [];
      // Already bidirectional or reverse exit already exists -> do not write a duplicate
      if ((normFrom === fromRoomId && normTo === toRoomId) || (normFrom === toRoomId && normTo === fromRoomId)) {
        if (names.length >= 2) return doc;
        if (normFrom === toRoomId && normTo === fromRoomId) return doc;
        if (normFrom === fromRoomId && normTo === toRoomId && !targetDef) {
          targetDef = def;
        }
      }
    }
    if (targetDef) {
      const existing = Array.isArray(targetDef.names)
        ? targetDef.names.filter((n): n is string => typeof n === "string" && n.trim().length > 0)
        : [];
      const fwd = existing[0] ?? toRoomId;
      const rev = returnName.trim() || "back";
      targetDef.names = [fwd, rev];
      return root as JsonValue;
    }
  }

  const res = addStationExit(doc, {
    from: fromRoomId,
    to: toRoomId,
    reverseName: returnName,
  });
  return res.doc;
}

/**
 * One-click whole-station walkability healer:
 * 1. Adds missing return exits for every asymmetric 1-way portal (preserving opposite direction names).
 * 2. Connects every unreachable isolated room to the nearest reachable room on its deck (or start room).
 * 3. Runs `autoArrangeStationDeck` on every deck that has overlapping room footprints.
 */
export function repairAllWalkabilityIssues(
  doc: JsonValue,
  preferredStartRoomId?: string,
): { doc: JsonValue; fixedCount: number } {
  let curDoc = doc;
  let fixedCount = 0;

  let bp = extractStationBlueprint(curDoc);
  if (!bp) return { doc: curDoc, fixedCount: 0 };
  let report = analyzeStationWalkability(bp, preferredStartRoomId);

  // 1. Repair all asymmetric one-way exits
  for (const asym of report.asymmetricExits) {
    curDoc = repairMissingReturnExit(
      curDoc,
      asym.fromRoomId,
      asym.toRoomId,
      asym.suggestedReturnName,
    );
    fixedCount++;
  }

  // 2. Connect unreachable isolated rooms/islands back to the reachable network (1 bridge per component)
  bp = extractStationBlueprint(curDoc);
  if (bp) {
    report = analyzeStationWalkability(bp, preferredStartRoomId);
    const roomSet = new Set(bp.rooms.map((r) => r.id));
    const adj = new Map<string, string[]>();
    for (const r of bp.rooms) adj.set(r.id, []);
    for (const ex of bp.exits) {
      if (ex.lock && ex.lock.trim().length > 0) continue;
      const f = normalizeRoomRef(ex.from, roomSet, bp.packId);
      const t = normalizeRoomRef(ex.to, roomSet, bp.packId);
      if (!f || !t || f === t) continue;
      adj.get(f)!.push(t);
      if (ex.names.length >= 2) adj.get(t)!.push(f);
    }
    const reachableIds = new Set(Object.keys(report.hopDistance));
    const markReachableBfs = (seedId: string) => {
      const q = [seedId];
      reachableIds.add(seedId);
      let head = 0;
      while (head < q.length) {
        const cur = q[head++]!;
        for (const nxt of adj.get(cur) ?? []) {
          if (!reachableIds.has(nxt)) {
            reachableIds.add(nxt);
            q.push(nxt);
          }
        }
      }
    };
    for (const orphanId of report.unreachableRoomIds) {
      if (reachableIds.has(orphanId)) continue;
      const orphan = bp.rooms.find((r) => r.id === orphanId);
      if (!orphan) continue;
      // Pick closest reachable room on the same deck, falling back to startRoomId
      let anchor: StationRoomNode | null = null;
      let bestDist = Number.POSITIVE_INFINITY;
      const ox = (orphan.rect[0] + orphan.rect[2]) / 2;
      const oy = (orphan.rect[1] + orphan.rect[3]) / 2;
      for (const cand of bp.rooms) {
        if (!reachableIds.has(cand.id) || cand.floorIndex !== orphan.floorIndex) continue;
        const cx = (cand.rect[0] + cand.rect[2]) / 2;
        const cy = (cand.rect[1] + cand.rect[3]) / 2;
        const dist = Math.hypot(cx - ox, cy - oy);
        if (dist < bestDist) {
          bestDist = dist;
          anchor = cand;
        }
      }
      const targetId = anchor?.id ?? report.startRoomId;
      if (!targetId || targetId === orphanId) continue;
      const crossDeck = anchor ? false : true;
      const fwd = crossDeck ? "up" : "passage";
      const rev = crossDeck ? "down" : "back";
      // Emit one canonical 2-name bidirectional mush-atlas exit instead of duplicate opposing entries
      curDoc = addStationExit(curDoc, {
        from: targetId,
        to: orphanId,
        forwardName: fwd,
        reverseName: rev,
      }).doc;
      adj.get(targetId)?.push(orphanId);
      adj.get(orphanId)?.push(targetId);
      markReachableBfs(orphanId);
      fixedCount += 1;
    }
  }

  // 3. Eliminate same-deck spatial overlaps
  bp = extractStationBlueprint(curDoc);
  if (bp) {
    report = analyzeStationWalkability(bp, preferredStartRoomId);
    const overlappingDecks = new Set(report.overlappingPairs.map((p) => p.floorIndex));
    for (const deckIdx of overlappingDecks) {
      const arranged = autoArrangeStationDeck(curDoc, deckIdx, 0, 5);
      if (arranged.movedCount > 0) {
        curDoc = arranged.doc;
        fixedCount += arranged.movedCount;
      }
    }
  }

  return { doc: curDoc, fixedCount };
}

export interface StationEvacuationRoomRow {
  roomId: string;
  name: string;
  floorIndex: number;
  isEgress: boolean;
  trapped: boolean;
  evacuationSeconds: number | null;
  hopsToEgress: number;
  nearestEgressId: string;
  transitTrafficCount: number;
}

export type StationEvacuationGrade = "A" | "B" | "C" | "D" | "F";

export interface StationEvacuationReport {
  egressRoomIds: string[];
  publicRoomCount: number;
  evacuableCount: number;
  trappedRoomIds: string[];
  maxEvacuationS: number;
  averageEvacuationS: number;
  worstEvacuableRoomId: string;
  priorityFixRoomId: string;
  bottleneckRoomId: string;
  bottleneckTrafficCount: number;
  bottleneckSharePct: number;
  safetyScore: number;
  safetyGrade: StationEvacuationGrade;
  rooms: StationEvacuationRoomRow[];
}

function roundAwayFromZeroWalk(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function compareOrdinalWalk(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isEgressRoom(r: StationRoomNode): boolean {
  if (
    r.markers.includes("port.dock") ||
    r.markers.includes("airlock") ||
    r.markers.includes("egress")
  ) {
    return true;
  }
  return /airlock|dock|berth|pad|hangar|landing/i.test(`${r.id} ${r.name}`);
}

/**
 * Multi-source emergency evacuation & choke-point bottleneck simulator across all
 * decks of a station blueprint using exact walk-speed, climb-speed, and door-overhead kinematics.
 */
export function analyzeStationEvacuation(
  blueprint: StationBlueprint | null,
): StationEvacuationReport {
  const empty: StationEvacuationReport = {
    egressRoomIds: [],
    publicRoomCount: 0,
    evacuableCount: 0,
    trappedRoomIds: [],
    maxEvacuationS: 0,
    averageEvacuationS: 0,
    worstEvacuableRoomId: "",
    priorityFixRoomId: "",
    bottleneckRoomId: "",
    bottleneckTrafficCount: 0,
    bottleneckSharePct: 0,
    safetyScore: 100,
    safetyGrade: "A",
    rooms: [],
  };
  if (!blueprint || blueprint.rooms.length === 0) return empty;

  const roomMap = new Map<string, StationRoomNode>();
  const roomSet = new Set<string>();
  for (const r of blueprint.rooms) {
    roomMap.set(r.id, r);
    roomSet.add(r.id);
  }
  const deckZByIndex = new Map<number, number>();
  for (const d of blueprint.decks) deckZByIndex.set(d.index, d.zOffsetM);

  const egressRoomIds = blueprint.rooms
    .filter((r) => r.access !== "restricted" && isEgressRoom(r))
    .map((r) => r.id)
    .sort(compareOrdinalWalk);
  if (egressRoomIds.length === 0) {
    const defStart = resolveDefaultStartRoom(blueprint);
    if (defStart) egressRoomIds.push(defStart);
  }
  const egressSet = new Set(egressRoomIds);

  // Reverse directed graph: edge `to -> from` with stepSeconds of moving `from -> to`
  const revAdj = new Map<string, Map<string, number>>();
  for (const r of blueprint.rooms) revAdj.set(r.id, new Map<string, number>());

  const calcStepSeconds = (
    fromId: string,
    toId: string,
    portalMode: string,
    explicitDistM: number | null,
    dzM: number | null,
  ): number => {
    const rFrom = roomMap.get(fromId);
    const rTo = roomMap.get(toId);
    const crossDeck = Boolean(rFrom && rTo && rFrom.floorIndex !== rTo.floorIndex);
    let horizM = 10.0;
    if (explicitDistM !== null && Number.isFinite(explicitDistM) && explicitDistM > 0) {
      horizM = explicitDistM;
    } else if (rFrom && rTo) {
      const fx = (rFrom.rect[0] + rFrom.rect[2]) / 2;
      const fy = (rFrom.rect[1] + rFrom.rect[3]) / 2;
      const tx = (rTo.rect[0] + rTo.rect[2]) / 2;
      const ty = (rTo.rect[1] + rTo.rect[3]) / 2;
      horizM = Math.max(4.0, Math.hypot(tx - fx, ty - fy));
    }
    let vertM = 0.0;
    if (crossDeck) {
      if (dzM !== null && Number.isFinite(dzM)) {
        vertM = Math.abs(dzM);
      } else if (rFrom && rTo) {
        const zf = deckZByIndex.get(rFrom.floorIndex) ?? rFrom.floorIndex * 4.5;
        const zt = deckZByIndex.get(rTo.floorIndex) ?? rTo.floorIndex * 4.5;
        vertM = Math.abs(zt - zf);
      }
    }
    const doorOverhead = portalMode === "open" ? 0 : STATION_DOOR_TRAVERSAL_S;
    return (
      roundAwayFromZeroWalk(
        (horizM / STATION_WALK_SPEED_MPS + vertM / STATION_VERTICAL_CLIMB_SPEED_MPS + doorOverhead) * 10,
      ) / 10
    );
  };

  const addRevEdge = (fromId: string, toId: string, sec: number) => {
    const bucket = revAdj.get(toId);
    if (!bucket) return;
    const prev = bucket.get(fromId);
    if (prev === undefined || sec < prev) bucket.set(fromId, sec);
  };

  for (const ex of blueprint.exits) {
    if (ex.lock && ex.lock.trim().length > 0) continue;
    const f = normalizeRoomRef(ex.from, roomSet, blueprint.packId);
    const t = normalizeRoomRef(ex.to, roomSet, blueprint.packId);
    if (!f || !t || f === t) continue;
    const portalMode = ex.portalMode || "door";
    const explicitDist =
      typeof ex.distanceM === "number" && Number.isFinite(ex.distanceM) && ex.distanceM > 0
        ? ex.distanceM
        : null;
    const fwdSec = calcStepSeconds(f, t, portalMode, explicitDist, ex.dzM);
    addRevEdge(f, t, fwdSec);
    if (ex.names.length >= 2) {
      const revSec = calcStepSeconds(
        t,
        f,
        portalMode,
        explicitDist,
        ex.dzM !== null ? -ex.dzM : null,
      );
      addRevEdge(t, f, revSec);
    }
  }

  // Deterministic multi-source Dijkstra on reverse graph
  const dist = new Map<string, number>();
  const hops = new Map<string, number>();
  const nextHop = new Map<string, string>();
  const nearestEgress = new Map<string, string>();
  const settled = new Set<string>();
  const allIds = blueprint.rooms.map((r) => r.id).sort(compareOrdinalWalk);

  for (const eid of egressRoomIds) {
    dist.set(eid, 0);
    hops.set(eid, 0);
    nearestEgress.set(eid, eid);
  }

  for (let iter = 0; iter < allIds.length; iter++) {
    let cur = "";
    let bestD = Number.POSITIVE_INFINITY;
    let bestH = Number.POSITIVE_INFINITY;
    for (const id of allIds) {
      if (settled.has(id)) continue;
      const d = dist.get(id);
      if (d === undefined) continue;
      const h = hops.get(id) ?? 0;
      if (
        d < bestD - 1e-6 ||
        (Math.abs(d - bestD) <= 1e-6 && (h < bestH || (h === bestH && compareOrdinalWalk(id, cur) < 0)))
      ) {
        bestD = d;
        bestH = h;
        cur = id;
      }
    }
    if (!cur) break;
    settled.add(cur);
    const incoming = revAdj.get(cur);
    if (!incoming) continue;
    const curEgress = nearestEgress.get(cur) ?? cur;
    for (const [prevId, stepSec] of incoming.entries()) {
      if (settled.has(prevId)) continue;
      const nd = roundAwayFromZeroWalk((bestD + stepSec) * 10) / 10;
      const nh = bestH + 1;
      const oldD = dist.get(prevId);
      const oldH = hops.get(prevId) ?? Number.POSITIVE_INFINITY;
      const oldNext = nextHop.get(prevId) ?? "";
      if (
        oldD === undefined ||
        nd < oldD - 1e-6 ||
        (Math.abs(nd - oldD) <= 1e-6 &&
          (nh < oldH || (nh === oldH && compareOrdinalWalk(cur, oldNext) < 0)))
      ) {
        dist.set(prevId, nd);
        hops.set(prevId, nh);
        nextHop.set(prevId, cur);
        nearestEgress.set(prevId, curEgress);
      }
    }
  }

  const publicRooms = blueprint.rooms
    .filter((r) => r.access !== "restricted")
    .sort((a, b) => compareOrdinalWalk(a.id, b.id));

  const traffic = new Map<string, number>();
  const trappedRoomIds: string[] = [];
  let evacuablesSum = 0;
  let evacuablesCount = 0;
  let nonEgressEvacuableCount = 0;
  let maxEvacuationS = 0;
  let worstEvacuableRoomId = "";

  for (const r of publicRooms) {
    const d = dist.get(r.id);
    if (d === undefined) {
      trappedRoomIds.push(r.id);
      continue;
    }
    evacuablesCount++;
    evacuablesSum += d;
    if (!egressSet.has(r.id)) {
      nonEgressEvacuableCount++;
      if (d > maxEvacuationS + 1e-6 || (Math.abs(d - maxEvacuationS) <= 1e-6 && (!worstEvacuableRoomId || compareOrdinalWalk(r.id, worstEvacuableRoomId) < 0))) {
        maxEvacuationS = d;
        worstEvacuableRoomId = r.id;
      }
      // Trace intermediate transit nodes along evacuation route
      let cursor = r.id;
      let guard = 0;
      while (nextHop.has(cursor) && guard++ < allIds.length) {
        const nxt = nextHop.get(cursor)!;
        if (!egressSet.has(nxt)) {
          traffic.set(nxt, (traffic.get(nxt) ?? 0) + 1);
        }
        cursor = nxt;
      }
    }
  }

  let bottleneckRoomId = "";
  let bottleneckTrafficCount = 0;
  for (const id of publicRooms.map((r) => r.id)) {
    const t = traffic.get(id) ?? 0;
    if (t > bottleneckTrafficCount) {
      bottleneckTrafficCount = t;
      bottleneckRoomId = id;
    }
  }
  const bottleneckSharePct =
    nonEgressEvacuableCount > 0 && bottleneckTrafficCount > 0
      ? roundAwayFromZeroWalk((bottleneckTrafficCount / nonEgressEvacuableCount) * 1000) / 10
      : 0;

  const averageEvacuationS =
    evacuablesCount > 0 ? roundAwayFromZeroWalk((evacuablesSum / evacuablesCount) * 10) / 10 : 0;
  const priorityFixRoomId = trappedRoomIds[0] ?? worstEvacuableRoomId;

  let penalty = trappedRoomIds.length * 25;
  if (maxEvacuationS > 90) penalty += 20;
  else if (maxEvacuationS > 60) penalty += 10;
  if (bottleneckSharePct >= 75 && bottleneckTrafficCount >= 3) penalty += 10;
  const safetyScore = Math.max(0, Math.min(100, 100 - penalty));
  const safetyGrade: StationEvacuationGrade =
    safetyScore >= 90 ? "A" : safetyScore >= 75 ? "B" : safetyScore >= 60 ? "C" : safetyScore >= 40 ? "D" : "F";

  const rooms: StationEvacuationRoomRow[] = publicRooms.map((r) => {
    const d = dist.get(r.id);
    return {
      roomId: r.id,
      name: r.name,
      floorIndex: r.floorIndex,
      isEgress: egressSet.has(r.id),
      trapped: d === undefined,
      evacuationSeconds: d !== undefined ? d : null,
      hopsToEgress: hops.get(r.id) ?? 0,
      nearestEgressId: nearestEgress.get(r.id) ?? "",
      transitTrafficCount: traffic.get(r.id) ?? 0,
    };
  });

  return {
    egressRoomIds,
    publicRoomCount: publicRooms.length,
    evacuableCount: evacuablesCount,
    trappedRoomIds,
    maxEvacuationS,
    averageEvacuationS,
    worstEvacuableRoomId,
    priorityFixRoomId,
    bottleneckRoomId,
    bottleneckTrafficCount,
    bottleneckSharePct,
    safetyScore,
    safetyGrade,
    rooms,
  };
}

/**
 * 1-click safety fix: wire a bidirectional emergency bulkhead escape hatch (`mode: "hatch"`)
 * from a trapped or slowest-evacuation room straight to the nearest egress / airlock room.
 */
export function addEmergencyBulkheadEscape(
  doc: JsonValue,
  fromRoomId?: string,
): { doc: JsonValue; exitId: string; fromRoomId: string; toEgressId: string } {
  const bp = extractStationBlueprint(doc);
  if (!bp) return { doc, exitId: "", fromRoomId: "", toEgressId: "" };
  const evac = analyzeStationEvacuation(bp);
  const srcId = fromRoomId && bp.rooms.some((r) => r.id === fromRoomId) ? fromRoomId : evac.priorityFixRoomId;
  if (!srcId || evac.egressRoomIds.length === 0 || evac.egressRoomIds.includes(srcId)) {
    return { doc, exitId: "", fromRoomId: srcId || "", toEgressId: "" };
  }
  const srcRoom = bp.rooms.find((r) => r.id === srcId);
  if (!srcRoom) return { doc, exitId: "", fromRoomId: "", toEgressId: "" };

  const sx = (srcRoom.rect[0] + srcRoom.rect[2]) / 2;
  const sy = (srcRoom.rect[1] + srcRoom.rect[3]) / 2;
  let bestEgressId = evac.egressRoomIds[0]!;
  let bestSameDeck = false;
  let bestDist = Number.POSITIVE_INFINITY;
  for (const eid of evac.egressRoomIds) {
    const er = bp.rooms.find((r) => r.id === eid);
    if (!er) continue;
    const sameDeck = er.floorIndex === srcRoom.floorIndex;
    const ex = (er.rect[0] + er.rect[2]) / 2;
    const ey = (er.rect[1] + er.rect[3]) / 2;
    const d = Math.hypot(ex - sx, ey - sy);
    if ((sameDeck && !bestSameDeck) || (sameDeck === bestSameDeck && d < bestDist)) {
      bestSameDeck = sameDeck;
      bestDist = d;
      bestEgressId = eid;
    }
  }

  const res = addStationExit(doc, {
    from: srcId,
    to: bestEgressId,
    forwardName: "emergency hatch;hatch;evac",
    reverseName: "emergency hatch;hatch;back",
    mode: "hatch",
  });
  return {
    doc: res.doc,
    exitId: res.exitId,
    fromRoomId: srcId,
    toEgressId: bestEgressId,
  };
}
