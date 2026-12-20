// Station Room Detail (`atlas:detail:<kw>`) Coverage Auditor & 1-Click Starter
// Detail Seeder (Content Studio PR 42) + Multi-Station Catalog Atmosphere Benchmark (PR 251).
import type { JsonValue } from "../proto";
import type { CatalogData } from "./store";
import {
  extractStationBlueprint,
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

export type StationDetailGrade = "A" | "B" | "C" | "D" | "F";

export interface StationDetailReadinessReport {
  audit: StationDetailAuditReport;
  richRoomCount: number;
  standardRoomCount: number;
  sparseRoomCount: number;
  emptyRoomCount: number;
  missingRoomProseCount: number;
  emptyKeywordCount: number;
  overflowDetailCount: number;
  shortProseCount: number;
  intraRoomDuplicateCount: number;
  storefrontDetailGapCount: number;
  crossRoomDuplicateCount: number;
  crossRoomDuplicateRoomIds: string[];
  uniqueDetailProseCount: number;
  uniquenessPct: number;
  readinessScore: number;
  readinessGrade: StationDetailGrade;
  needsHealing: boolean;
}

export interface StationDetailHealResult {
  doc: JsonValue;
  healed: boolean;
  roomsTouched: number;
  roomProseFilled: number;
  blankKeywordsDropped: number;
  shortDetailsExpanded: number;
  longDetailsClamped: number;
  duplicatesDifferentiated: number;
  emptyRoomsSeeded: number;
  detailsAdded: number;
  totalFixes: number;
  scoreBefore: number;
  scoreAfter: number;
  summary: string;
}

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function round1(val: number): number {
  return Math.round(val * 10) / 10;
}

function utf8Bytes(text: string): number {
  return new TextEncoder().encode(text).length;
}

function clampUtf8WithEllipsis(text: string, maxBytes: number): string {
  if (utf8Bytes(text) <= maxBytes) return text;
  const target = Math.max(0, maxBytes - 3);
  const chars = Array.from(text);
  let bytes = 0;
  let end = 0;
  for (let i = 0; i < chars.length; i++) {
    const cb = utf8Bytes(chars[i]!);
    if (bytes + cb > target) break;
    bytes += cb;
    end = i + 1;
  }
  return `${chars.slice(0, end).join("").trimEnd()}...`;
}

function gradeForScore(score: number): StationDetailGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

export function analyzeStationDetailReadiness(
  blueprint: StationBlueprint | null,
): StationDetailReadinessReport {
  const audit = auditStationDetails(blueprint);
  if (!blueprint || blueprint.rooms.length === 0) {
    return {
      audit,
      richRoomCount: 0,
      standardRoomCount: 0,
      sparseRoomCount: 0,
      emptyRoomCount: 0,
      missingRoomProseCount: 0,
      emptyKeywordCount: 0,
      overflowDetailCount: 0,
      shortProseCount: 0,
      intraRoomDuplicateCount: 0,
      storefrontDetailGapCount: 0,
      crossRoomDuplicateCount: 0,
      crossRoomDuplicateRoomIds: [],
      uniqueDetailProseCount: 0,
      uniquenessPct: 100,
      readinessScore: 100,
      readinessGrade: "A",
      needsHealing: false,
    };
  }

  let richRoomCount = 0;
  let standardRoomCount = 0;
  let sparseRoomCount = 0;
  let emptyRoomCount = 0;
  for (const r of audit.rooms) {
    if (r.tier === "rich") richRoomCount++;
    else if (r.tier === "standard") standardRoomCount++;
    else if (r.tier === "sparse") sparseRoomCount++;
    else emptyRoomCount++;
  }

  let missingRoomProseCount = 0;
  let emptyKeywordCount = 0;
  let overflowDetailCount = 0;
  let shortProseCount = 0;
  let intraRoomDuplicateCount = 0;
  let storefrontDetailGapCount = 0;
  for (const f of audit.findings) {
    if (f.code === "MISSING_ROOM_PROSE") missingRoomProseCount++;
    else if (f.code === "EMPTY_DETAIL_KEYWORD") emptyKeywordCount++;
    else if (f.code === "DETAIL_TOO_LONG") overflowDetailCount++;
    else if (f.code === "SHORT_DETAIL_PROSE") shortProseCount++;
    else if (f.code === "DUPLICATE_DETAIL_PROSE") intraRoomDuplicateCount++;
    else if (f.code === "STOREFRONT_MISSING_DETAIL") storefrontDetailGapCount++;
  }

  const roomsSorted = [...blueprint.rooms].sort((a, b) => cmpOrdinal(a.id, b.id));
  const firstSeenByProse = new Map<string, string>();
  const distinctProse = new Set<string>();
  const crossDupRoomSet = new Set<string>();
  let crossRoomDuplicateCount = 0;

  for (const room of roomsSorted) {
    const keys = Object.keys(room.details ?? {}).sort(cmpOrdinal);
    for (const kw of keys) {
      const trimmed = String(room.details?.[kw] ?? "").trim();
      const norm = trimmed.toLowerCase();
      if (norm.length > 0) distinctProse.add(norm);
      if (norm.length >= 12) {
        const firstRoom = firstSeenByProse.get(norm);
        if (firstRoom === undefined) {
          firstSeenByProse.set(norm, room.id);
        } else if (firstRoom !== room.id) {
          crossRoomDuplicateCount++;
          crossDupRoomSet.add(room.id);
        }
      }
    }
  }

  const crossRoomDuplicateRoomIds = Array.from(crossDupRoomSet).sort(cmpOrdinal);
  const uniqueDetailProseCount = distinctProse.size;
  const uniquenessPct =
    audit.totalDetails > 0
      ? round1((uniqueDetailProseCount / audit.totalDetails) * 100)
      : 100;

  let penalty = 0;
  penalty += Math.min(30, missingRoomProseCount * 15);
  penalty += Math.min(20, emptyKeywordCount * 10);
  penalty += Math.min(20, overflowDetailCount * 10);
  penalty += Math.min(18, emptyRoomCount * 6);
  penalty += Math.min(12, storefrontDetailGapCount * 6);
  penalty += Math.min(12, shortProseCount * 4);
  penalty += Math.min(12, intraRoomDuplicateCount * 6);
  penalty += Math.min(12, crossRoomDuplicateCount * 4);

  const readinessScore = Math.max(0, Math.min(100, 100 - penalty));
  const readinessGrade = gradeForScore(readinessScore);
  const needsHealing = audit.findings.length > 0 || crossRoomDuplicateCount > 0;

  return {
    audit,
    richRoomCount,
    standardRoomCount,
    sparseRoomCount,
    emptyRoomCount,
    missingRoomProseCount,
    emptyKeywordCount,
    overflowDetailCount,
    shortProseCount,
    intraRoomDuplicateCount,
    storefrontDetailGapCount,
    crossRoomDuplicateCount,
    crossRoomDuplicateRoomIds,
    uniqueDetailProseCount,
    uniquenessPct,
    readinessScore,
    readinessGrade,
    needsHealing,
  };
}

export function healStationDetails(
  doc: JsonValue,
  blueprint: StationBlueprint,
): StationDetailHealResult {
  const before = analyzeStationDetailReadiness(blueprint);
  const noop = (summary: string): StationDetailHealResult => ({
    doc,
    healed: false,
    roomsTouched: 0,
    roomProseFilled: 0,
    blankKeywordsDropped: 0,
    shortDetailsExpanded: 0,
    longDetailsClamped: 0,
    duplicatesDifferentiated: 0,
    emptyRoomsSeeded: 0,
    detailsAdded: 0,
    totalFixes: 0,
    scoreBefore: before.readinessScore,
    scoreAfter: before.readinessScore,
    summary,
  });

  if (!before.needsHealing || !doc || typeof doc !== "object" || Array.isArray(doc)) {
    return noop("Station room prose and examine details are already polished.");
  }

  const next = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(next.entries);

  const prefix = blueprint.packId ? `${blueprint.packId}.` : "";
  const storefrontsByRoom = new Map<string, string[]>();
  for (const item of blueprint.items) {
    const rmId =
      prefix && item.room.startsWith(prefix) ? item.room.slice(prefix.length) : item.room;
    const list = storefrontsByRoom.get(rmId) ?? [];
    list.push(item.name);
    storefrontsByRoom.set(rmId, list);
  }

  const roomsSorted = [...blueprint.rooms].sort((a, b) => cmpOrdinal(a.id, b.id));
  const globalSeenProse = new Set<string>();

  let roomsTouched = 0;
  let roomProseFilled = 0;
  let blankKeywordsDropped = 0;
  let shortDetailsExpanded = 0;
  let longDetailsClamped = 0;
  let duplicatesDifferentiated = 0;
  let emptyRoomsSeeded = 0;
  let detailsAdded = 0;

  for (const room of roomsSorted) {
    const rawEntry = asRecord(entries[room.id]);
    const def = asRecord(rawEntry.def);
    if (!rawEntry.kind) continue;

    let roomChanged = false;
    const kindLabel = room.kind.trim() || "station";

    // Step A: fill missing room short_desc / desc prose.
    if (!String(def.short_desc ?? "").trim()) {
      def.short_desc = `${room.name} (${kindLabel} deck ${room.floorIndex})`;
      roomProseFilled++;
      roomChanged = true;
    }
    if (!String(def.desc ?? "").trim()) {
      def.desc = `${room.name} forms a pressurized ${kindLabel} compartment on deck ${room.floorIndex}, fitted with service conduits and bulkhead signage.`;
      roomProseFilled++;
      roomChanged = true;
    }

    // Step B: clean blank keys, clamp overlong text, expand short stubs, differentiate duplicate prose.
    const rawDetails = asRecord(def.details);
    const rawKeys = Object.keys(rawDetails).sort(cmpOrdinal);
    const nextDetails: Record<string, string> = {};
    const localSeenProse = new Set<string>();

    for (const rawKw of rawKeys) {
      const kw = rawKw.trim();
      if (!kw) {
        blankKeywordsDropped++;
        roomChanged = true;
        continue;
      }
      if (Object.prototype.hasOwnProperty.call(nextDetails, kw)) {
        blankKeywordsDropped++;
        roomChanged = true;
        continue;
      }
      if (kw !== rawKw) roomChanged = true;

      let text = String(rawDetails[rawKw] ?? "").trim();
      if (utf8Bytes(text) > MAX_ATLAS_TEXT_BYTES) {
        text = clampUtf8WithEllipsis(text, MAX_ATLAS_TEXT_BYTES);
        longDetailsClamped++;
        roomChanged = true;
      } else if (text.length < 20) {
        if (text.length === 0) {
          text = `Weathered ${kw} mounted along the ${room.name} bulkhead with station inspection markings.`;
        } else {
          const base = text.endsWith(".") ? text.slice(0, -1) : text;
          text = `${base} — bolted along the ${room.name} bulkhead with stamped station inspection markings.`;
        }
        shortDetailsExpanded++;
        roomChanged = true;
      }

      let norm = text.toLowerCase();
      if (norm.length >= 12 && (localSeenProse.has(norm) || globalSeenProse.has(norm))) {
        const suffix = ` (Noted on the ${kw} in ${room.name}.)`;
        if (utf8Bytes(text + suffix) > MAX_ATLAS_TEXT_BYTES) {
          const maxBase = Math.max(20, MAX_ATLAS_TEXT_BYTES - utf8Bytes(suffix));
          text = `${clampUtf8WithEllipsis(text, maxBase)}${suffix}`;
        } else {
          text = `${text}${suffix}`;
        }
        duplicatesDifferentiated++;
        roomChanged = true;
        norm = text.toLowerCase();
      }

      nextDetails[kw] = text;
      if (norm.length >= 12) {
        localSeenProse.add(norm);
        globalSeenProse.add(norm);
      }
    }

    // Step C: seed starter detail (and storefront counter detail) for rooms with zero details.
    if (Object.keys(nextDetails).length === 0) {
      const starter = defaultDetailForRoom(room);
      let starterProse = starter.prose;
      if (globalSeenProse.has(starterProse.toLowerCase())) {
        starterProse = `${starterProse} [${room.id}]`;
      }
      nextDetails[starter.keyword] = starterProse;
      globalSeenProse.add(starterProse.toLowerCase());
      detailsAdded++;

      const shops = storefrontsByRoom.get(room.id) ?? [];
      if (shops.length > 0) {
        let shopProse = `Brass-edged ledger counter in ${room.name} serving ${shops.join(", ")} with posted berth tariffs and stock chits.`;
        if (globalSeenProse.has(shopProse.toLowerCase())) {
          shopProse = `${shopProse} [${room.id}]`;
        }
        nextDetails["storefront counter"] = shopProse;
        globalSeenProse.add(shopProse.toLowerCase());
        detailsAdded++;
      }

      emptyRoomsSeeded++;
      roomChanged = true;
    }

    if (roomChanged) {
      def.details = nextDetails;
      rawEntry.def = def;
      entries[room.id] = rawEntry;
      roomsTouched++;
    }
  }

  const totalFixes =
    roomProseFilled +
    blankKeywordsDropped +
    shortDetailsExpanded +
    longDetailsClamped +
    duplicatesDifferentiated +
    detailsAdded;

  if (totalFixes === 0) {
    return noop("No automated station detail repairs were applicable.");
  }

  next.entries = entries;
  const afterBp = extractStationBlueprint(next as JsonValue);
  const after = analyzeStationDetailReadiness(afterBp);

  const parts: string[] = [];
  if (roomProseFilled > 0) parts.push(`${roomProseFilled} room prose field(s) filled`);
  if (blankKeywordsDropped > 0) parts.push(`${blankKeywordsDropped} blank keyword(s) dropped`);
  if (shortDetailsExpanded > 0) parts.push(`${shortDetailsExpanded} stub(s) expanded`);
  if (longDetailsClamped > 0) parts.push(`${longDetailsClamped} overlong detail(s) clamped`);
  if (duplicatesDifferentiated > 0) parts.push(`${duplicatesDifferentiated} duplicate(s) differentiated`);
  if (detailsAdded > 0) parts.push(`${detailsAdded} detail(s) seeded`);

  return {
    doc: next as JsonValue,
    healed: true,
    roomsTouched,
    roomProseFilled,
    blankKeywordsDropped,
    shortDetailsExpanded,
    longDetailsClamped,
    duplicatesDifferentiated,
    emptyRoomsSeeded,
    detailsAdded,
    totalFixes,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    summary: `Polished station details (${totalFixes} fix(es) across ${roomsTouched} room(s): ${parts.join(", ")}) — detail readiness ${before.readinessScore}% -> ${after.readinessScore}%.`,
  };
}

export type StationAtmosphereTier = "flagship" | "solid" | "sparse" | "hollow";

export interface StationAtmosphereRow {
  packId: string;
  stationName: string;
  category: string;
  roomCount: number;
  roomsWithDetails: number;
  emptyRoomCount: number;
  richRoomCount: number;
  totalDetailKeywords: number;
  avgDetailsPerRoom: number;
  detailCoveragePct: number;
  npcCount: number;
  storefrontCount: number;
  hasDockMarker: boolean;
  atmosphereScore: number;
  grade: StationDetailGrade;
  tier: StationAtmosphereTier;
  priorityAction: string;
}

export interface CatalogStationAtmosphereBenchmark {
  totalStations: number;
  totalRooms: number;
  totalDetailKeywords: number;
  totalEmptyRooms: number;
  flagshipCount: number;
  solidCount: number;
  sparseCount: number;
  hollowCount: number;
  meanAtmosphereScore: number;
  overallGrade: StationDetailGrade;
  overallDetailCoveragePct: number;
  topStationPackId: string;
  weakestStationPackId: string;
  stations: StationAtmosphereRow[];
  summary: string;
  markdown: string;
}

function isDockArrivalMarker(marker: string): boolean {
  const norm = marker.trim().toLowerCase();
  return (
    norm === "port.dock" ||
    norm === "dock" ||
    norm === "docking" ||
    norm === "berth" ||
    norm === "airlock" ||
    norm.endsWith(".dock") ||
    norm.endsWith(".berth") ||
    norm.endsWith(".airlock")
  );
}

function atmosphereTierForScore(score: number): StationAtmosphereTier {
  if (score >= 85) return "flagship";
  if (score >= 65) return "solid";
  if (score >= 40) return "sparse";
  return "hollow";
}

/**
 * Benchmark atmospheric examine-detail density, rich-room ratio, docking markers,
 * storefront presence, and station cast liveliness across every station in the catalog.
 */
export function auditCatalogStationAtmosphere(
  catalog: CatalogData | null | undefined,
): CatalogStationAtmosphereBenchmark {
  const catalogStations = catalog?.stations ?? [];
  const catalogNpcs = catalog?.npcs ?? [];

  const npcCountByPack = new Map<string, number>();
  for (const npc of catalogNpcs) {
    const pk = (npc.room_pack ?? "").trim();
    if (!pk) continue;
    npcCountByPack.set(pk, (npcCountByPack.get(pk) ?? 0) + 1);
  }

  const rows: StationAtmosphereRow[] = [];
  let totalRooms = 0;
  let totalRoomsWithDetails = 0;
  let totalDetailKeywords = 0;
  let totalEmptyRooms = 0;
  let flagshipCount = 0;
  let solidCount = 0;
  let sparseCount = 0;
  let hollowCount = 0;
  let scoreSum = 0;

  for (const st of catalogStations) {
    const packId = (st.pack_id ?? "").trim();
    const stationName = (st.name ?? "").trim() || packId;
    const category = (st.category ?? "").trim() || "station";
    const rooms = st.rooms ?? [];
    const roomCount = rooms.length;
    let roomsWithDetails = 0;
    let richRoomCount = 0;
    let stDetailKeywords = 0;
    let hasDockMarker = false;

    for (const rm of rooms) {
      const detCount = (rm.details ?? []).length;
      stDetailKeywords += detCount;
      if (detCount > 0) roomsWithDetails++;
      if (detCount >= 3) richRoomCount++;
      if (!hasDockMarker && rm.markers) {
        for (const m of rm.markers) {
          if (isDockArrivalMarker(m)) {
            hasDockMarker = true;
            break;
          }
        }
      }
    }

    const emptyRoomCount = roomCount - roomsWithDetails;
    const npcCount = npcCountByPack.get(packId) ?? 0;
    const storefrontCount = (st.items ?? []).length;

    let detailCoveragePct = 0;
    let avgDetailsPerRoom = 0;
    let atmosphereScore = 0;

    if (roomCount > 0) {
      detailCoveragePct = Math.round((roomsWithDetails * 100) / roomCount);
      avgDetailsPerRoom = round1(stDetailKeywords / roomCount);
      const coveragePts = Math.round((roomsWithDetails * 55) / roomCount);
      const depthRatio = Math.min(2.5, stDetailKeywords / roomCount);
      const depthPts = Math.min(25, Math.round(depthRatio * 10));
      const livingPts =
        (npcCount > 0 ? 10 : 0) +
        (hasDockMarker ? 5 : 0) +
        (richRoomCount > 0 ? 5 : 0);
      atmosphereScore = Math.max(0, Math.min(100, coveragePts + depthPts + livingPts));
    }

    const grade = gradeForScore(atmosphereScore);
    const tier = atmosphereTierForScore(atmosphereScore);
    if (tier === "flagship") flagshipCount++;
    else if (tier === "solid") solidCount++;
    else if (tier === "sparse") sparseCount++;
    else hollowCount++;

    let priorityAction: string;
    if (roomCount === 0) {
      priorityAction = "Add rooms and floorplan layout";
    } else if (emptyRoomCount > 0) {
      priorityAction = `Seed examine details in ${emptyRoomCount} empty room(s)`;
    } else if (npcCount === 0) {
      priorityAction = "Assign station cast NPCs";
    } else if (!hasDockMarker) {
      priorityAction = "Mark a docking or airlock arrival room";
    } else if (richRoomCount === 0) {
      priorityAction = "Enrich a hub room to 3+ examine details";
    } else {
      priorityAction = "Atmosphere benchmark met";
    }

    totalRooms += roomCount;
    totalRoomsWithDetails += roomsWithDetails;
    totalDetailKeywords += stDetailKeywords;
    totalEmptyRooms += emptyRoomCount;
    scoreSum += atmosphereScore;

    rows.push({
      packId,
      stationName,
      category,
      roomCount,
      roomsWithDetails,
      emptyRoomCount,
      richRoomCount,
      totalDetailKeywords: stDetailKeywords,
      avgDetailsPerRoom,
      detailCoveragePct,
      npcCount,
      storefrontCount,
      hasDockMarker,
      atmosphereScore,
      grade,
      tier,
      priorityAction,
    });
  }

  // Sort weakest first so authors see highest-priority stations at the top.
  rows.sort((a, b) => {
    if (a.atmosphereScore !== b.atmosphereScore) {
      return a.atmosphereScore - b.atmosphereScore;
    }
    if (a.emptyRoomCount !== b.emptyRoomCount) {
      return b.emptyRoomCount - a.emptyRoomCount;
    }
    return cmpOrdinal(a.packId, b.packId);
  });

  const totalStations = rows.length;
  const meanAtmosphereScore =
    totalStations > 0 ? Math.round(scoreSum / totalStations) : 100;
  const overallGrade = gradeForScore(meanAtmosphereScore);
  const overallDetailCoveragePct =
    totalRooms > 0 ? Math.round((totalRoomsWithDetails * 100) / totalRooms) : 100;

  let topStationPackId = "";
  let topRow: StationAtmosphereRow | null = null;
  for (const row of rows) {
    if (
      !topRow ||
      row.atmosphereScore > topRow.atmosphereScore ||
      (row.atmosphereScore === topRow.atmosphereScore &&
        row.totalDetailKeywords > topRow.totalDetailKeywords) ||
      (row.atmosphereScore === topRow.atmosphereScore &&
        row.totalDetailKeywords === topRow.totalDetailKeywords &&
        cmpOrdinal(row.packId, topRow.packId) < 0)
    ) {
      topRow = row;
    }
  }
  if (topRow) topStationPackId = topRow.packId;
  const weakestStationPackId = rows[0]?.packId ?? "";

  const summary =
    totalStations === 0
      ? "No stations in catalog to benchmark."
      : `Catalog Station Atmosphere ${overallGrade} (${meanAtmosphereScore}%): ${totalStations} station(s) (${flagshipCount} flagship / ${solidCount} solid / ${sparseCount} sparse / ${hollowCount} hollow) · ${totalDetailKeywords} examine kw across ${totalRooms} room(s) (${totalEmptyRooms} empty).`;

  const mdLines: string[] = [
    "### Catalog Station Atmosphere Benchmark",
    "",
    summary,
  ];
  if (rows.length > 0) {
    mdLines.push(
      "",
      "| Station | Category | Score | Tier | Rooms (Empty) | Details (Avg) | Cast | Next Action |",
      "| --- | --- | ---: | --- | ---: | ---: | ---: | --- |",
    );
    for (const row of rows) {
      mdLines.push(
        `| ${row.packId} | ${row.category} | ${row.atmosphereScore}% (${row.grade}) | ${row.tier} | ${row.roomCount} (${row.emptyRoomCount}) | ${row.totalDetailKeywords} (${row.avgDetailsPerRoom.toFixed(1)}) | ${row.npcCount} | ${row.priorityAction} |`,
      );
    }
  }

  return {
    totalStations,
    totalRooms,
    totalDetailKeywords,
    totalEmptyRooms,
    flagshipCount,
    solidCount,
    sparseCount,
    hollowCount,
    meanAtmosphereScore,
    overallGrade,
    overallDetailCoveragePct,
    topStationPackId,
    weakestStationPackId,
    stations: rows,
    summary,
    markdown: mdLines.join("\n"),
  };
}
