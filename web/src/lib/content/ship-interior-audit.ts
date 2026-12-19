// Pure DOM-free Ship Interior Reachability BFS, Bulkhead Hatch Symmetry Audit,
// Crew Provisions Endurance & Payload Ceiling Analyzer, and Immutable Hatch/Berth
// Mutators for ShipUnitStudio (Content Studio PR 35).
import type { JsonValue } from "../proto";

export interface ShipAsymmetricHatch {
  fromRoomId: string;
  toRoomId: string;
}

export interface ShipInteriorFinding {
  severity: "error" | "warning";
  code: string;
  message: string;
}

export interface ShipInteriorAuditReport {
  hasInterior: boolean;
  airlockRoomId: string;
  storeRoomId: string;
  walkableRoomCount: number;
  reachableWalkableCount: number;
  bayRoomCount: number;
  unreachableRoomIds: string[];
  asymmetricHatches: ShipAsymmetricHatch[];
  berths: number;
  berthsSlotMax: number | null;
  berthsInSync: boolean;
  provisionsMassKg: number;
  crewEnduranceDays: number | null;
  payloadCeilingKg: number;
  totalAllocatedPayloadKg: number;
  payloadMarginKg: number;
  errorCount: number;
  warningCount: number;
  readinessScore: number;
  findings: ShipInteriorFinding[];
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

function locateUnitDef(doc: JsonValue): JsonObject | null {
  const root = asObject(doc);
  const entries = asObject(root?.entries);
  if (!entries) return null;
  for (const raw of Object.values(entries)) {
    const entry = asObject(raw);
    if (entry && asString(entry.kind) === "unit") {
      return asObject(entry.def);
    }
  }
  return null;
}

function bayAcceptsTag(bay: JsonObject | null, tag: string): boolean {
  if (!bay) return false;
  if (typeof bay.accepts === "string") return bay.accepts === tag;
  if (Array.isArray(bay.accepts)) {
    return bay.accepts.some((a) => typeof a === "string" && a === tag);
  }
  return false;
}

function exitDisplayName(raw: string | undefined): string {
  if (!raw) return "";
  return (raw.split(";")[0] ?? "").trim();
}

function exitAliases(raw: string | undefined): string[] {
  if (!raw) return [];
  return raw
    .split(";")
    .slice(1)
    .map((s) => s.trim().toLowerCase())
    .filter((s) => s.length > 0);
}

function canonicalPairKey(a: string, b: string): string {
  return a < b ? `${a}|${b}` : `${b}|${a}`;
}

export function analyzeShipInterior(doc: JsonValue): ShipInteriorAuditReport {
  const def = locateUnitDef(doc);
  const interior = asObject(def?.interior);
  const logistics = asObject(def?.logistics);
  const findings: ShipInteriorFinding[] = [];

  const berths = Math.max(0, Math.round(asNumber(logistics?.berths, 0)));
  const occupantAllowanceKg = Math.max(
    0,
    asNumber(logistics?.occupant_allowance_kg, 100),
  );
  const payloadCeilingKg = Math.max(0, asNumber(logistics?.payload_ceiling_kg, 0));

  const stowage = asObject(logistics?.stowage);
  let provisionsMassKg = 0;
  let provisionsVolumeL = 0;
  let totalStowageMassKg = 0;
  if (stowage) {
    for (const [bayId, rawBay] of Object.entries(stowage)) {
      const bay = asObject(rawBay);
      const limits = asObject(bay?.limits);
      const mass = Math.max(0, asNumber(limits?.["si.mass_kg"], 0));
      const vol = Math.max(0, asNumber(limits?.["si.volume_l"], 0));
      totalStowageMassKg += mass;
      if (bayId === "provisions" || bayAcceptsTag(bay, "stow.provisions")) {
        provisionsMassKg += mass;
        provisionsVolumeL += vol;
      }
    }
  }
  const totalAllocatedPayloadKg = Math.round(
    totalStowageMassKg + berths * occupantAllowanceKg,
  );
  const payloadMarginKg =
    payloadCeilingKg > 0 ? payloadCeilingKg - totalAllocatedPayloadKg : 0;

  if (payloadCeilingKg > 0 && payloadMarginKg < 0) {
    findings.push({
      severity: "error",
      code: "PAYLOAD_OVER_CEILING",
      message: `Allocated stowage + crew mass (${totalAllocatedPayloadKg.toLocaleString()} kg) exceeds payload_ceiling_kg (${payloadCeilingKg.toLocaleString()} kg).`,
    });
  }

  // Shipped `market/goods.json` provisions ration: 4 kg and 10 L per crew-day.
  const massEnduranceDays =
    berths > 0 && provisionsMassKg > 0 ? provisionsMassKg / (berths * 4) : null;
  const volEnduranceDays =
    berths > 0 && provisionsVolumeL > 0 ? provisionsVolumeL / (berths * 10) : null;
  const crewEnduranceDays =
    massEnduranceDays !== null
      ? Number(
          (volEnduranceDays !== null
            ? Math.min(massEnduranceDays, volEnduranceDays)
            : massEnduranceDays
          ).toFixed(1),
        )
      : null;

  if (!interior) {
    const errorCount = findings.filter((f) => f.severity === "error").length;
    const warningCount = findings.filter((f) => f.severity === "warning").length;
    return {
      hasInterior: false,
      airlockRoomId: "",
      storeRoomId: "",
      walkableRoomCount: 0,
      reachableWalkableCount: 0,
      bayRoomCount: 0,
      unreachableRoomIds: [],
      asymmetricHatches: [],
      berths,
      berthsSlotMax: null,
      berthsInSync: true,
      provisionsMassKg,
      crewEnduranceDays,
      payloadCeilingKg,
      totalAllocatedPayloadKg,
      payloadMarginKg,
      errorCount,
      warningCount,
      readinessScore: findings.length === 0 ? 100 : 75,
      findings,
    };
  }

  const airlockRoomId = asString(interior.space);
  const storeRoomId = asString(interior.store);
  const berthsSlot = asObject(interior.berths_slot);
  const berthsSlotId = asString(berthsSlot?.id, "berths");
  const berthsSlotMax =
    berthsSlot && typeof berthsSlot.maximum_items === "number"
      ? Math.round(berthsSlot.maximum_items)
      : null;
  const berthsInSync = berthsSlotMax === null || berthsSlotMax === berths;

  if (!berthsInSync) {
    findings.push({
      severity: "warning",
      code: "BERTH_SLOT_MISMATCH",
      message: `logistics.berths (${berths}) differs from interior.berths_slot.maximum_items (${berthsSlotMax}).`,
    });
  }

  const rooms = asArray(interior.rooms)
    .map((r) => asObject(r))
    .filter((r): r is JsonObject => r !== null);
  const roomById = new Map<string, { id: string; kind: string }>();
  const walkableIds: string[] = [];
  const bayRoomIds: string[] = [];

  for (const r of rooms) {
    const id = asString(r.id);
    if (!id) continue;
    const kind = asString(r.kind, "walkable");
    roomById.set(id, { id, kind });
    if (kind === "walkable") walkableIds.push(id);
    else if (kind === "bay") bayRoomIds.push(id);
  }

  if (airlockRoomId && !roomById.has(airlockRoomId)) {
    findings.push({
      severity: "error",
      code: "MISSING_AIRLOCK",
      message: `Boarding airlock '${airlockRoomId}' does not match any interior room.`,
    });
  } else if (airlockRoomId && roomById.get(airlockRoomId)?.kind !== "walkable") {
    findings.push({
      severity: "error",
      code: "MISSING_AIRLOCK",
      message: `Boarding airlock '${airlockRoomId}' is not a walkable room.`,
    });
  }
  if (storeRoomId && !roomById.has(storeRoomId)) {
    findings.push({
      severity: "warning",
      code: "MISSING_STORE_ROOM",
      message: `Stowage room '${storeRoomId}' does not match any interior room.`,
    });
  } else if (storeRoomId && roomById.get(storeRoomId)?.kind !== "store") {
    findings.push({
      severity: "error",
      code: "INVALID_STORE_ROOM",
      message: `Stowage room '${storeRoomId}' must have kind 'store'.`,
    });
  }

  const adj = new Map<string, Set<string>>();
  const directedPairs = new Set<string>();
  const unorderedPairs = new Set<string>();
  const leavingAliases = new Map<string, Set<string>>();
  const edges: Array<{ from: string; to: string; bidirectional: boolean }> = [];

  const addEdge = (src: string, dst: string) => {
    directedPairs.add(`${src}->${dst}`);
    const set = adj.get(src) ?? new Set<string>();
    set.add(dst);
    adj.set(src, set);
  };

  for (const rawEx of asArray(interior.exits)) {
    const ex = asObject(rawEx);
    if (!ex) continue;
    const from = asString(ex.from);
    const to = asString(ex.to);
    if (!from || !to) continue;

    if (from === to) {
      findings.push({
        severity: "error",
        code: "EXIT_SELF_LOOP",
        message: `Exit '${from}' -> '${to}' joins a room to itself.`,
      });
      continue;
    }

    const fromRoom = roomById.get(from);
    const toRoom = roomById.get(to);
    if (!fromRoom || fromRoom.kind !== "walkable" || !toRoom || toRoom.kind !== "walkable") {
      findings.push({
        severity: "error",
        code: "EXIT_TOUCHES_NON_WALKABLE",
        message: `Exit '${from}' -> '${to}' must connect two walkable rooms (stores and vehicle bays cannot have exits).`,
      });
    }

    const pairKey = canonicalPairKey(from, to);
    if (unorderedPairs.has(pairKey)) {
      findings.push({
        severity: "error",
        code: "DUPLICATE_EXIT_PAIR",
        message: `Multiple exits join '${from}' and '${to}'; canonical interiors encode both ways in one exit with two names.`,
      });
    } else {
      unorderedPairs.add(pairKey);
    }

    const names = asArray(ex.names).filter((n): n is string => typeof n === "string");
    const fwdDisplay = exitDisplayName(names[0]);
    const revDisplay = exitDisplayName(names[1]);
    const hasTwoValidNames = names.length === 2 && fwdDisplay.length > 0 && revDisplay.length > 0;

    if (names.length > 2 || (names.length > 0 && fwdDisplay.length === 0)) {
      findings.push({
        severity: "error",
        code: "EXIT_INVALID_NAMES",
        message: `Exit '${from}' -> '${to}' must carry two non-empty exit names (found ${names.length}).`,
      });
    }

    // Canonical Rust InteriorExitDef: names[0] leaves `from` for `to`, names[1] leaves `to` for `from`.
    addEdge(from, to);
    if (hasTwoValidNames) {
      addEdge(to, from);
    }
    edges.push({ from, to, bidirectional: hasTwoValidNames });

    const aliasChecks: Array<[string, string | undefined]> = [
      [from, names[0]],
      [to, names[1]],
    ];
    for (const [roomId, rawName] of aliasChecks) {
      if (!rawName) continue;
      const seen = leavingAliases.get(roomId) ?? new Set<string>();
      for (const alias of exitAliases(rawName)) {
        if (seen.has(alias)) {
          findings.push({
            severity: "error",
            code: "DUPLICATE_EXIT_ALIAS",
            message: `Exit alias '${alias}' leaves '${roomId}' more than once.`,
          });
        } else {
          seen.add(alias);
        }
      }
      leavingAliases.set(roomId, seen);
    }
  }

  // BFS from boarding airlock (or first walkable room)
  const startId =
    airlockRoomId && roomById.get(airlockRoomId)?.kind === "walkable"
      ? airlockRoomId
      : (walkableIds[0] ?? "");
  const visited = new Set<string>();
  if (startId) {
    const q: string[] = [startId];
    visited.add(startId);
    while (q.length > 0) {
      const cur = q.shift();
      if (!cur) continue;
      for (const nxt of adj.get(cur) ?? []) {
        if (!visited.has(nxt)) {
          visited.add(nxt);
          q.push(nxt);
        }
      }
    }
  }

  const unreachableRoomIds = walkableIds.filter((id) => !visited.has(id));
  if (unreachableRoomIds.length > 0) {
    findings.push({
      severity: "error",
      code: "UNREACHABLE_COMPARTMENT",
      message: `Walkable compartment(s) unreachable from '${startId}': ${unreachableRoomIds.join(", ")}.`,
    });
  }

  const asymmetricHatches: ShipAsymmetricHatch[] = [];
  for (const e of edges) {
    if (!e.bidirectional && e.from !== e.to && !directedPairs.has(`${e.to}->${e.from}`)) {
      asymmetricHatches.push({ fromRoomId: e.from, toRoomId: e.to });
      findings.push({
        severity: "warning",
        code: "ONE_WAY_HATCH",
        message: `One-way bulkhead hatch ${e.from} -> ${e.to} lacks a return exit name.`,
      });
    }
  }

  // Audit interior.gauges against logistics.stowage and walkable rooms (Rust InteriorDef::check)
  const gauges = asObject(interior.gauges);
  if (gauges) {
    for (const [gaugeKey, rawRooms] of Object.entries(gauges)) {
      if (!stowage || !(gaugeKey in stowage)) {
        findings.push({
          severity: "error",
          code: "GAUGE_UNKNOWN_STOWAGE",
          message: `Interior gauge '${gaugeKey}' references no logistics.stowage compartment.`,
        });
      }
      for (const rawRoomId of asArray(rawRooms)) {
        const roomId = asString(rawRoomId);
        const rm = roomById.get(roomId);
        if (!rm || rm.kind !== "walkable") {
          findings.push({
            severity: "error",
            code: "GAUGE_NON_WALKABLE_ROOM",
            message: `Interior gauge '${gaugeKey}' is mounted in '${roomId || "(empty)"}', which is not a walkable room.`,
          });
        }
      }
    }
  }

  // Audit interior.bays against canonical Rust InteriorDef::check_bays
  const bays = asArray(interior.bays)
    .map((b) => asObject(b))
    .filter((b): b is JsonObject => b !== null);
  if (bays.length > 2) {
    findings.push({
      severity: "error",
      code: "BAY_INVALID_CONFIG",
      message: `Interior declares ${bays.length} vehicle bays (maximum 2).`,
    });
  }
  const namedBayRooms = new Set<string>();
  for (const bay of bays) {
    const bayRoomId = asString(bay.room);
    const bayRoom = roomById.get(bayRoomId);
    if (!bayRoom || bayRoom.kind !== "bay") {
      findings.push({
        severity: "error",
        code: "BAY_INVALID_CONFIG",
        message: `Vehicle bay '${bayRoomId || "(empty)"}' does not match any room with kind 'bay'.`,
      });
    } else if (namedBayRooms.has(bayRoomId)) {
      findings.push({
        severity: "error",
        code: "BAY_INVALID_CONFIG",
        message: `Vehicle bay room '${bayRoomId}' is declared more than once.`,
      });
    } else {
      namedBayRooms.add(bayRoomId);
    }

    const slot = asObject(bay.slot);
    const maxItems = Math.round(asNumber(slot?.maximum_items, 0));
    const slotId = asString(slot?.id);
    if (maxItems < 1 || maxItems > 4) {
      findings.push({
        severity: "error",
        code: "BAY_INVALID_CONFIG",
        message: `Vehicle bay '${bayRoomId}' slot.maximum_items (${maxItems}) must be in 1..4.`,
      });
    }
    if (slotId && slotId === berthsSlotId) {
      findings.push({
        severity: "error",
        code: "BAY_INVALID_CONFIG",
        message: `Vehicle bay '${bayRoomId}' slot id '${slotId}' collides with berths_slot.id.`,
      });
    }

    const egress = asObject(bay.egress);
    const xCm = asNumber(egress?.x_cm, 0);
    const yCm = asNumber(egress?.y_cm, 0);
    const heading = asNumber(egress?.heading_mdeg, 0);
    if (Math.abs(xCm) > 10_000 || Math.abs(yCm) > 10_000 || heading < 0 || heading >= 360_000) {
      findings.push({
        severity: "error",
        code: "BAY_INVALID_CONFIG",
        message: `Vehicle bay '${bayRoomId}' egress pose (${xCm}, ${yCm}, ${heading} mdeg) exceeds hull bounds.`,
      });
    }
  }
  for (const bayRoomId of bayRoomIds) {
    if (!namedBayRooms.has(bayRoomId)) {
      findings.push({
        severity: "error",
        code: "BAY_INVALID_CONFIG",
        message: `Vehicle bay room '${bayRoomId}' has no matching entry in interior.bays.`,
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const readinessScore = Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 8));

  return {
    hasInterior: true,
    airlockRoomId,
    storeRoomId,
    walkableRoomCount: walkableIds.length,
    reachableWalkableCount: walkableIds.length - unreachableRoomIds.length,
    bayRoomCount: bayRoomIds.length,
    unreachableRoomIds,
    asymmetricHatches,
    berths,
    berthsSlotMax,
    berthsInSync,
    provisionsMassKg,
    crewEnduranceDays,
    payloadCeilingKg,
    totalAllocatedPayloadKg,
    payloadMarginKg,
    errorCount,
    warningCount,
    readinessScore,
    findings,
  };
}

function upsertCanonicalBidirectionalExit(
  exits: JsonValue[],
  fromRoomId: string,
  toRoomId: string,
): boolean {
  for (const raw of exits) {
    const o = asObject(raw);
    if (!o) continue;
    const f = asString(o.from);
    const t = asString(o.to);
    if ((f === fromRoomId && t === toRoomId) || (f === toRoomId && t === fromRoomId)) {
      const names = asArray(o.names).filter((n): n is string => typeof n === "string");
      const fwd = exitDisplayName(names[0]).length > 0 ? names[0]! : t;
      const rev = exitDisplayName(names[1]).length > 0 ? names[1]! : f;
      if (names.length === 2 && names[0] === fwd && names[1] === rev) {
        return false;
      }
      o.names = [fwd, rev];
      return true;
    }
  }
  exits.push({
    from: fromRoomId,
    to: toRoomId,
    names: [toRoomId, fromRoomId],
  });
  return true;
}

export function repairShipReturnHatch(
  doc: JsonValue,
  fromRoomId: string,
  toRoomId: string,
): JsonValue {
  const next = cloneJson(doc);
  const def = locateUnitDef(next);
  const interior = asObject(def?.interior);
  if (!interior || !fromRoomId || !toRoomId || fromRoomId === toRoomId) return next;

  const exits = asArray(interior.exits);
  upsertCanonicalBidirectionalExit(exits, fromRoomId, toRoomId);
  interior.exits = exits;
  return next;
}

export function connectShipCompartments(
  doc: JsonValue,
  roomA: string,
  roomB: string,
): JsonValue {
  if (!roomA || !roomB || roomA === roomB) return doc;
  const next = cloneJson(doc);
  const def = locateUnitDef(next);
  const interior = asObject(def?.interior);
  if (!interior) return next;

  const exits = asArray(interior.exits);
  upsertCanonicalBidirectionalExit(exits, roomA, roomB);
  interior.exits = exits;
  return next;
}

export function syncShipBerthSlotCapacity(doc: JsonValue): JsonValue {
  const next = cloneJson(doc);
  const def = locateUnitDef(next);
  const logistics = asObject(def?.logistics);
  const interior = asObject(def?.interior);
  if (!logistics || !interior) return next;

  const berths = Math.max(1, Math.round(asNumber(logistics.berths, 1)));
  const slot = asObject(interior.berths_slot) ?? { id: "berths" };
  slot.maximum_items = berths;
  interior.berths_slot = slot;
  return next;
}

/**
 * 1-click canonical healer for ship interiors:
 * syncs berths_slot, strips self-loops/non-walkable exits, merges duplicate opposite exit pairs,
 * completes 1-way hatches to canonical 2-name bidirectional pairs, links unreachable walkable
 * rooms to the boarding airlock, and prunes invalid gauge references.
 */
export function healShipInterior(
  doc: JsonValue,
): { doc: JsonValue; fixedCount: number } {
  const next = cloneJson(doc);
  const def = locateUnitDef(next);
  const interior = asObject(def?.interior);
  const logistics = asObject(def?.logistics);
  if (!interior) return { doc, fixedCount: 0 };

  let fixedCount = 0;

  if (logistics) {
    const berths = Math.max(1, Math.round(asNumber(logistics.berths, 1)));
    const slot = asObject(interior.berths_slot);
    if (slot && Math.round(asNumber(slot.maximum_items, -1)) !== berths) {
      slot.maximum_items = berths;
      fixedCount++;
    }
  }

  const walkableSet = new Set<string>();
  const walkableList: string[] = [];
  for (const rawRoom of asArray(interior.rooms)) {
    const r = asObject(rawRoom);
    if (!r) continue;
    const id = asString(r.id);
    if (id && asString(r.kind, "walkable") === "walkable") {
      walkableSet.add(id);
      walkableList.push(id);
    }
  }

  const airlock = asString(interior.space);
  const anchor = walkableSet.has(airlock) ? airlock : (walkableList[0] ?? "");
  if (anchor && (!airlock || !walkableSet.has(airlock))) {
    interior.space = anchor;
    fixedCount++;
  }

  // Normalize exits: strip invalid/self-loop, merge duplicate pairs preserving reverse name, ensure 2 valid names
  const mergedByPair = new Map<string, { from: string; to: string; fwd: string; rev: string }>();
  const normalizedExits: JsonValue[] = [];
  const rawExits = asArray(interior.exits);
  let exitsChanged = false;
  for (const rawEx of rawExits) {
    const ex = asObject(rawEx);
    if (!ex) {
      fixedCount++;
      exitsChanged = true;
      continue;
    }
    const from = asString(ex.from);
    const to = asString(ex.to);
    if (!from || !to || from === to || !walkableSet.has(from) || !walkableSet.has(to)) {
      fixedCount++;
      exitsChanged = true;
      continue;
    }
    const names = asArray(ex.names).filter((n): n is string => typeof n === "string");
    const fwdRaw = exitDisplayName(names[0]).length > 0 ? names[0]! : "";
    const revRaw = exitDisplayName(names[1]).length > 0 ? names[1]! : "";
    const key = canonicalPairKey(from, to);
    const existing = mergedByPair.get(key);
    if (existing) {
      fixedCount++;
      exitsChanged = true;
      if (existing.from === to && existing.to === from && !existing.rev && fwdRaw) {
        existing.rev = fwdRaw;
      } else if (existing.from === from && existing.to === to && !existing.rev && revRaw) {
        existing.rev = revRaw;
      }
      continue;
    }
    const entry = {
      from,
      to,
      fwd: fwdRaw,
      rev: revRaw,
    };
    if (names.length !== 2 || !fwdRaw || !revRaw) {
      fixedCount++;
      exitsChanged = true;
    }
    mergedByPair.set(key, entry);
  }
  for (const item of mergedByPair.values()) {
    normalizedExits.push({
      from: item.from,
      to: item.to,
      names: [item.fwd || item.to, item.rev || item.from],
    });
  }

  // BFS reachability from anchor and link each unreachable walkable component with a single hatch
  if (anchor) {
    const adj = new Map<string, Set<string>>();
    const linkUndirected = (u: string, v: string) => {
      const a = adj.get(u) ?? new Set<string>();
      a.add(v);
      adj.set(u, a);
      const b = adj.get(v) ?? new Set<string>();
      b.add(u);
      adj.set(v, b);
    };
    for (const item of mergedByPair.values()) {
      linkUndirected(item.from, item.to);
    }
    const visited = new Set<string>();
    const exploreFrom = (start: string) => {
      visited.add(start);
      const q: string[] = [start];
      while (q.length > 0) {
        const cur = q.shift()!;
        for (const nxt of adj.get(cur) ?? []) {
          if (!visited.has(nxt)) {
            visited.add(nxt);
            q.push(nxt);
          }
        }
      }
    };
    exploreFrom(anchor);
    for (const roomId of walkableList) {
      if (!visited.has(roomId)) {
        normalizedExits.push({
          from: anchor,
          to: roomId,
          names: [roomId, anchor],
        });
        linkUndirected(anchor, roomId);
        exploreFrom(roomId);
        fixedCount++;
        exitsChanged = true;
      }
    }
  }
  if (exitsChanged) {
    interior.exits = normalizedExits;
  }

  // Prune invalid gauges
  const gauges = asObject(interior.gauges);
  const stowage = asObject(logistics?.stowage);
  if (gauges) {
    for (const [gaugeKey, rawRooms] of Object.entries(gauges)) {
      if (!stowage || !(gaugeKey in stowage)) {
        delete gauges[gaugeKey];
        fixedCount++;
        continue;
      }
      const list = asArray(rawRooms).filter((r): r is string => typeof r === "string");
      const validRooms = list.filter((r) => walkableSet.has(r));
      if (validRooms.length !== list.length) {
        gauges[gaugeKey] = validRooms;
        fixedCount++;
      }
    }
  }

  return { doc: fixedCount > 0 ? next : doc, fixedCount };
}
