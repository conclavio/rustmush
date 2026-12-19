// Station Room Detail (`atlas:detail:<kw>`) Coverage Auditor & 1-Click Starter
// Detail Seeder (Content Studio PR 42).
import type { JsonValue } from "../proto";
import {
  MAX_ATLAS_TEXT_BYTES,
  type StationBlueprint,
  type StationRoomNode,
} from "./station-layout-editor";

export interface StationDetailFinding {
  severity: "error" | "warning";
  code: string;
  roomId: string;
  roomName: string;
  deckIndex: number;
  message: string;
}

export interface StationRoomDetailMetric {
  roomId: string;
  roomName: string;
  deckIndex: number;
  detailCount: number;
  proseWordCount: number;
  storefrontCount: number;
  tier: "rich" | "standard" | "sparse" | "empty";
}

export interface StationDetailAuditReport {
  totalRooms: number;
  roomsWithDetails: number;
  emptyRoomCount: number;
  totalDetails: number;
  avgDetailsPerRoom: number;
  coveragePct: number;
  detailScore: number;
  rooms: StationRoomDetailMetric[];
  findings: StationDetailFinding[];
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

function wordCount(text: string): number {
  const trimmed = text.trim();
  if (!trimmed) return 0;
  return trimmed.split(/\s+/).length;
}

function defaultDetailForRoom(
  room: StationRoomNode,
): { keyword: string; prose: string } {
  const hay = `${room.kind} ${room.name}`.toLowerCase();
  if (hay.includes("dock") || hay.includes("berth") || hay.includes("airlock")) {
    return {
      keyword: "berth manifest",
      prose: `Stamped cargo chits and arrival timestamps pinned beside the ${room.name} pressure seal.`,
    };
  }
  if (hay.includes("yard") || hay.includes("workshop") || hay.includes("repair") || hay.includes("engineering")) {
    return {
      keyword: "work bench",
      prose: `Heavy torque drivers, weld spools, and hull inspection tags racked along the ${room.name} bulkhead.`,
    };
  }
  if (hay.includes("market") || hay.includes("exchange") || hay.includes("trade") || hay.includes("concourse")) {
    return {
      keyword: "trade board",
      prose: `Chalked commodity bids and freight schedules mounted across the ${room.name} gallery wall.`,
    };
  }
  if (hay.includes("bay")) {
    return {
      keyword: "berth manifest",
      prose: `Stamped cargo chits and arrival timestamps pinned beside the ${room.name} pressure seal.`,
    };
  }
  return {
    keyword: "bulkhead plaque",
    prose: `Bolted station deck plate listing pressure ratings, emergency seals, and wayfinding arrows for ${room.name}.`,
  };
}

/**
 * Audit examine-keyword (`atlas:detail:<kw>`) coverage, room prose completeness,
 * duplicate detail text, and storefront signage coverage across a station blueprint.
 */
export function auditStationDetails(
  blueprint: StationBlueprint | null,
): StationDetailAuditReport {
  if (!blueprint || blueprint.rooms.length === 0) {
    return {
      totalRooms: 0,
      roomsWithDetails: 0,
      emptyRoomCount: 0,
      totalDetails: 0,
      avgDetailsPerRoom: 0,
      coveragePct: 100,
      detailScore: 100,
      rooms: [],
      findings: [],
    };
  }

  const prefix = blueprint.packId ? `${blueprint.packId}.` : "";
  const storefrontsByRoom = new Map<string, string[]>();
  for (const item of blueprint.items) {
    const rmId = prefix && item.room.startsWith(prefix) ? item.room.slice(prefix.length) : item.room;
    const list = storefrontsByRoom.get(rmId) ?? [];
    list.push(item.name);
    storefrontsByRoom.set(rmId, list);
  }

  const rooms: StationRoomDetailMetric[] = [];
  const findings: StationDetailFinding[] = [];
  let roomsWithDetails = 0;
  let totalDetails = 0;

  for (const room of blueprint.rooms) {
    const detailEntries = Object.entries(room.details ?? {});
    const detailCount = detailEntries.length;
    const storefronts = storefrontsByRoom.get(room.id) ?? [];
    const words = wordCount(room.desc);

    totalDetails += detailCount;
    if (detailCount > 0) roomsWithDetails += 1;

    if (!room.desc.trim() || !room.shortDesc.trim()) {
      findings.push({
        severity: "error",
        code: "MISSING_ROOM_PROSE",
        roomId: room.id,
        roomName: room.name,
        deckIndex: room.floorIndex,
        message: `${room.name} is missing room description or short_desc prose.`,
      });
    }

    if (detailCount === 0) {
      findings.push({
        severity: "warning",
        code: "EMPTY_ROOM_DETAILS",
        roomId: room.id,
        roomName: room.name,
        deckIndex: room.floorIndex,
        message: `${room.name} has zero examine details (atlas:detail keywords).`,
      });
      if (storefronts.length > 0) {
        findings.push({
          severity: "warning",
          code: "STOREFRONT_MISSING_DETAIL",
          roomId: room.id,
          roomName: room.name,
          deckIndex: room.floorIndex,
          message: `${room.name} hosts storefront(s) (${storefronts.join(", ")}) with no examine counter detail.`,
        });
      }
    } else {
      const seenProse = new Map<string, string>();
      for (const [kw, text] of detailEntries) {
        if (!kw.trim()) {
          findings.push({
            severity: "error",
            code: "EMPTY_DETAIL_KEYWORD",
            roomId: room.id,
            roomName: room.name,
            deckIndex: room.floorIndex,
            message: `${room.name} contains a blank examine detail keyword.`,
          });
        }
        const trimmed = text.trim();
        const byteLen = new TextEncoder().encode(trimmed).length;
        if (byteLen > MAX_ATLAS_TEXT_BYTES) {
          findings.push({
            severity: "error",
            code: "DETAIL_TOO_LONG",
            roomId: room.id,
            roomName: room.name,
            deckIndex: room.floorIndex,
            message: `${room.name} detail '${kw}' exceeds mush-atlas limit (${byteLen}/${MAX_ATLAS_TEXT_BYTES} bytes).`,
          });
        } else if (trimmed.length < 20) {
          findings.push({
            severity: "warning",
            code: "SHORT_DETAIL_PROSE",
            roomId: room.id,
            roomName: room.name,
            deckIndex: room.floorIndex,
            message: `${room.name} detail '${kw}' is only ${trimmed.length} chars (stub prose).`,
          });
        }
        const norm = trimmed.toLowerCase();
        if (norm.length >= 12) {
          const prior = seenProse.get(norm);
          if (prior) {
            findings.push({
              severity: "warning",
              code: "DUPLICATE_DETAIL_PROSE",
              roomId: room.id,
              roomName: room.name,
              deckIndex: room.floorIndex,
              message: `${room.name} details '${kw}' and '${prior}' share identical prose.`,
            });
          } else {
            seenProse.set(norm, kw);
          }
        }
      }
    }

    const tier: StationRoomDetailMetric["tier"] =
      detailCount >= 3
        ? "rich"
        : detailCount === 2
          ? "standard"
          : detailCount === 1
            ? "sparse"
            : "empty";

    rooms.push({
      roomId: room.id,
      roomName: room.name,
      deckIndex: room.floorIndex,
      detailCount,
      proseWordCount: words,
      storefrontCount: storefronts.length,
      tier,
    });
  }

  const totalRooms = blueprint.rooms.length;
  const emptyRoomCount = totalRooms - roomsWithDetails;
  const coveragePct = Math.round((roomsWithDetails / totalRooms) * 100);
  const avgDetailsPerRoom = Number((totalDetails / totalRooms).toFixed(1));
  const errCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warning").length;
  const detailScore = Math.max(0, 100 - errCount * 15 - warnCount * 6);

  return {
    totalRooms,
    roomsWithDetails,
    emptyRoomCount,
    totalDetails,
    avgDetailsPerRoom,
    coveragePct,
    detailScore,
    rooms,
    findings,
  };
}

/**
 * Seed starter atmospheric examine details on every room with 0 details
 * (and storefront counter details where storefronts are present) without overwriting existing entries.
 */
export function seedMissingStationDetails(
  doc: JsonValue,
  blueprint: StationBlueprint,
): {
  updated: JsonValue;
  seededRoomCount: number;
  addedDetailCount: number;
} {
  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);

  const prefix = blueprint.packId ? `${blueprint.packId}.` : "";
  const storefrontsByRoom = new Map<string, string[]>();
  for (const item of blueprint.items) {
    const rmId = prefix && item.room.startsWith(prefix) ? item.room.slice(prefix.length) : item.room;
    const list = storefrontsByRoom.get(rmId) ?? [];
    list.push(item.name);
    storefrontsByRoom.set(rmId, list);
  }

  let seededRoomCount = 0;
  let addedDetailCount = 0;

  for (const room of blueprint.rooms) {
    if (Object.keys(room.details ?? {}).length > 0) continue;
    const rawEntry = asRecord(entries[room.id]);
    const def = asRecord(rawEntry.def);
    if (!rawEntry.kind) continue;

    const details = { ...asRecord(def.details) };
    const starter = defaultDetailForRoom(room);
    details[starter.keyword] = starter.prose;
    addedDetailCount += 1;

    const shops = storefrontsByRoom.get(room.id) ?? [];
    if (shops.length > 0) {
      details["storefront counter"] =
        `Brass-edged ledger counter serving ${shops.join(", ")} with posted berth tariffs and stock chits.`;
      addedDetailCount += 1;
    }

    def.details = details;
    rawEntry.def = def;
    entries[room.id] = rawEntry;
    seededRoomCount += 1;
  }

  next.entries = entries;
  return {
    updated: seededRoomCount > 0 ? (next as JsonValue) : doc,
    seededRoomCount,
    addedDetailCount,
  };
}
