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

export interface ShortestPathStep {
  fromRoomId: string;
  toRoomId: string;
  exitId: string;
  exitName: string;
  crossDeck: boolean;
}

export interface ShortestPathResult {
  found: boolean;
  fromRoomId: string;
  toRoomId: string;
  roomIds: string[];
  steps: ShortestPathStep[];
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

/** Compute the shortest walkable public path between two rooms (including cross-deck stairs/lifts). */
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
  };
  const roomMap = new Map<string, StationRoomNode>();
  const roomSet = new Set<string>();
  for (const r of blueprint.rooms) {
    roomMap.set(r.id, r);
    roomSet.add(r.id);
  }
  if (!roomSet.has(fromRoomId) || !roomSet.has(toRoomId)) return empty;
  if (fromRoomId === toRoomId) {
    return { found: true, fromRoomId, toRoomId, roomIds: [fromRoomId], steps: [] };
  }

  const adj = new Map<string, Array<{ to: string; exitId: string; exitName: string }>>();
  for (const r of blueprint.rooms) adj.set(r.id, []);
  for (const ex of blueprint.exits) {
    if (!includeLocked && ex.lock && ex.lock.trim().length > 0) continue;
    const f = normalizeRoomRef(ex.from, roomSet, blueprint.packId);
    const t = normalizeRoomRef(ex.to, roomSet, blueprint.packId);
    if (!f || !t || f === t) continue;
    adj.get(f)!.push({ to: t, exitId: ex.id, exitName: ex.names[0] ?? ex.id });
    if (ex.names.length >= 2) {
      adj.get(t)!.push({ to: f, exitId: ex.id, exitName: ex.names[1] || ex.id });
    }
  }

  const parent = new Map<string, { prev: string; exitId: string; exitName: string }>();
  const visited = new Set<string>([fromRoomId]);
  const queue: string[] = [fromRoomId];
  let head = 0;

  while (head < queue.length) {
    const cur = queue[head++]!;
    if (cur === toRoomId) break;
    for (const edge of adj.get(cur) ?? []) {
      if (!visited.has(edge.to)) {
        visited.add(edge.to);
        parent.set(edge.to, { prev: cur, exitId: edge.exitId, exitName: edge.exitName });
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
    steps.push({
      fromRoomId: p.prev,
      toRoomId: cursor,
      exitId: p.exitId,
      exitName: p.exitName,
      crossDeck: Boolean(rFrom && rTo && rFrom.floorIndex !== rTo.floorIndex),
    });
    cursor = p.prev;
  }
  roomIds.push(fromRoomId);
  roomIds.reverse();
  steps.reverse();

  return { found: true, fromRoomId, toRoomId, roomIds, steps };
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
