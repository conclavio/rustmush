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
  let totalStowageMassKg = 0;
  if (stowage) {
    for (const [bayId, rawBay] of Object.entries(stowage)) {
      const bay = asObject(rawBay);
      const limits = asObject(bay?.limits);
      const mass = Math.max(0, asNumber(limits?.["si.mass_kg"], 0));
      totalStowageMassKg += mass;
      if (bayId === "provisions") provisionsMassKg = mass;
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

  // Standard life-support & dry rations burn: 2 kg per crew berth per day.
  const crewEnduranceDays =
    berths > 0 && provisionsMassKg > 0
      ? Number((provisionsMassKg / (berths * 2)).toFixed(1))
      : null;

  if (!interior) {
    return {
      hasInterior: false,
      airlockRoomId: "",
      storeRoomId: "",
      walkableRoomCount: 0,
      reachableWalkableCount: 0,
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
      readinessScore: findings.length === 0 ? 100 : 75,
      findings,
    };
  }

  const airlockRoomId = asString(interior.space);
  const storeRoomId = asString(interior.store);
  const berthsSlot = asObject(interior.berths_slot);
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

  for (const r of rooms) {
    const id = asString(r.id);
    if (!id) continue;
    const kind = asString(r.kind, "walkable");
    roomById.set(id, { id, kind });
    if (kind === "walkable") walkableIds.push(id);
  }

  if (airlockRoomId && !roomById.has(airlockRoomId)) {
    findings.push({
      severity: "error",
      code: "MISSING_AIRLOCK",
      message: `Boarding airlock '${airlockRoomId}' does not match any interior room.`,
    });
  }
  if (storeRoomId && !roomById.has(storeRoomId)) {
    findings.push({
      severity: "warning",
      code: "MISSING_STORE_ROOM",
      message: `Stowage room '${storeRoomId}' does not match any interior room.`,
    });
  }

  const adj = new Map<string, Set<string>>();
  const directedPairs = new Set<string>();
  const edges: Array<{ from: string; to: string }> = [];

  for (const rawEx of asArray(interior.exits)) {
    const ex = asObject(rawEx);
    if (!ex) continue;
    const from = asString(ex.from);
    const to = asString(ex.to);
    if (!from || !to) continue;
    edges.push({ from, to });
    directedPairs.add(`${from}->${to}`);
    const set = adj.get(from) ?? new Set<string>();
    set.add(to);
    adj.set(from, set);
  }

  // BFS from boarding airlock (or first walkable room)
  const startId =
    airlockRoomId && roomById.has(airlockRoomId)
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
    if (e.from !== e.to && !directedPairs.has(`${e.to}->${e.from}`)) {
      asymmetricHatches.push({ fromRoomId: e.from, toRoomId: e.to });
      findings.push({
        severity: "warning",
        code: "ONE_WAY_HATCH",
        message: `One-way bulkhead hatch ${e.from} -> ${e.to} has no return hatch.`,
      });
    }
  }

  const errPen = findings.filter((f) => f.severity === "error").length * 18;
  const warnPen = findings.filter((f) => f.severity === "warning").length * 8;
  const readinessScore = Math.max(0, Math.min(100, 100 - errPen - warnPen));

  return {
    hasInterior: true,
    airlockRoomId,
    storeRoomId,
    walkableRoomCount: walkableIds.length,
    reachableWalkableCount: walkableIds.length - unreachableRoomIds.length,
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
    readinessScore,
    findings,
  };
}

export function repairShipReturnHatch(
  doc: JsonValue,
  fromRoomId: string,
  toRoomId: string,
): JsonValue {
  const next = cloneJson(doc);
  const def = locateUnitDef(next);
  const interior = asObject(def?.interior);
  if (!interior || !fromRoomId || !toRoomId) return next;

  const exits = asArray(interior.exits);
  const exists = exits.some((e) => {
    const o = asObject(e);
    return asString(o?.from) === toRoomId && asString(o?.to) === fromRoomId;
  });
  if (!exists) {
    exits.push({
      from: toRoomId,
      to: fromRoomId,
      names: [fromRoomId],
    });
    interior.exits = exits;
  }
  return next;
}

export function connectShipCompartments(
  doc: JsonValue,
  roomA: string,
  roomB: string,
): JsonValue {
  if (!roomA || !roomB || roomA === roomB) return doc;
  const withAB = repairShipReturnHatch(doc, roomB, roomA);
  return repairShipReturnHatch(withAB, roomA, roomB);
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
