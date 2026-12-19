// Pure DOM-free Station Room Crowd Density, Storefront Staffing, and
// Occupancy Heatmap Analyzer for StationLayoutStudio (Content Studio PR 34).
import type { StationBlueprint, StationOverlays } from "./station-layout-editor";

export type OccupancyHeatTier = "empty" | "quiet" | "lively" | "crowded";

export interface RoomOccupancyMetrics {
  roomId: string;
  roomName: string;
  deckIndex: number;
  areaM2: number;
  npcCount: number;
  vendorCount: number;
  itemCount: number;
  npcsPer100M2: number;
  heatTier: OccupancyHeatTier;
}

export interface DeckOccupancySummary {
  deckIndex: number;
  deckName: string;
  roomCount: number;
  populatedRoomCount: number;
  npcCount: number;
  storefrontCount: number;
}

export interface OccupancyFinding {
  severity: "error" | "warning";
  code: string;
  deckIndex: number;
  roomId: string;
  message: string;
}

export interface StationOccupancyReport {
  totalRooms: number;
  populatedRooms: number;
  totalNpcs: number;
  totalStorefronts: number;
  livelinessScore: number;
  rooms: RoomOccupancyMetrics[];
  decks: DeckOccupancySummary[];
  findings: OccupancyFinding[];
}

export function analyzeStationOccupancy(
  blueprint: StationBlueprint | null,
  overlays: StationOverlays | null,
): StationOccupancyReport {
  if (!blueprint) {
    return {
      totalRooms: 0,
      populatedRooms: 0,
      totalNpcs: 0,
      totalStorefronts: 0,
      livelinessScore: 100,
      rooms: [],
      decks: [],
      findings: [],
    };
  }

  const roomIds = new Set(blueprint.rooms.map((r) => r.id));
  const prefix = blueprint.packId ? `${blueprint.packId}.` : "";
  const normalizeRoom = (raw: string): string => {
    if (!raw) return "";
    if (roomIds.has(raw)) return raw;
    if (prefix && raw.startsWith(prefix)) {
      const stripped = raw.slice(prefix.length);
      if (roomIds.has(stripped)) return stripped;
    }
    const idx = raw.lastIndexOf(".room.");
    if (idx >= 0) {
      const candidate = raw.slice(idx + 1);
      if (roomIds.has(candidate)) return candidate;
    }
    return raw;
  };
  const npcCountByRoom = new Map<string, number>();
  const vendorCountByRoom = new Map<string, number>();
  const itemCountByRoom = new Map<string, number>();
  const findings: OccupancyFinding[] = [];

  for (const npc of overlays?.npcs ?? []) {
    const rmId = normalizeRoom(npc.room);
    if (!roomIds.has(rmId)) {
      findings.push({
        severity: "error",
        code: "ORPHAN_NPC_ROOM",
        deckIndex: blueprint.decks[0]?.index ?? 0,
        roomId: npc.room,
        message: `Cast member '${npc.name}' is placed in missing room '${npc.room}'.`,
      });
      continue;
    }
    npcCountByRoom.set(rmId, (npcCountByRoom.get(rmId) ?? 0) + 1);
  }

  for (const v of overlays?.vendors ?? []) {
    const rmId = normalizeRoom(v.resolvedRoomId ?? "");
    if (rmId && roomIds.has(rmId)) {
      vendorCountByRoom.set(rmId, (vendorCountByRoom.get(rmId) ?? 0) + 1);
    }
  }

  for (const it of blueprint.items) {
    const rmId = normalizeRoom(it.room);
    if (roomIds.has(rmId)) {
      itemCountByRoom.set(rmId, (itemCountByRoom.get(rmId) ?? 0) + 1);
    }
  }

  const rooms: RoomOccupancyMetrics[] = [];
  let populatedRooms = 0;
  let totalNpcs = 0;
  let totalStorefronts = 0;

  for (const rm of blueprint.rooms) {
    const rw = Math.max(1, rm.rect[2] - rm.rect[0]);
    const rh = Math.max(1, rm.rect[3] - rm.rect[1]);
    const areaM2 = Math.round(rw * rh);
    const npcCount = npcCountByRoom.get(rm.id) ?? 0;
    const vendorCount = vendorCountByRoom.get(rm.id) ?? 0;
    const itemCount = itemCountByRoom.get(rm.id) ?? 0;
    const storefrontCount = vendorCount + itemCount;
    const npcsPer100M2 = Number(((npcCount / areaM2) * 100).toFixed(1));

    let heatTier: OccupancyHeatTier = "empty";
    if (npcCount >= 5 || npcsPer100M2 > 10) {
      heatTier = "crowded";
    } else if (npcCount >= 2 || (npcCount >= 1 && storefrontCount > 0)) {
      heatTier = "lively";
    } else if (npcCount > 0 || storefrontCount > 0) {
      heatTier = "quiet";
    }

    if (npcCount > 0 || storefrontCount > 0) populatedRooms += 1;
    totalNpcs += npcCount;
    totalStorefronts += storefrontCount;

    if (storefrontCount > 0 && npcCount === 0) {
      findings.push({
        severity: "warning",
        code: "UNSTAFFED_STOREFRONT",
        deckIndex: rm.floorIndex,
        roomId: rm.id,
        message: `Storefront room '${rm.name}' has ${storefrontCount} storefront/manifold(s) but 0 NPCs.`,
      });
    }
    if (heatTier === "crowded") {
      findings.push({
        severity: "warning",
        code: "OVERCROWDED_ROOM",
        deckIndex: rm.floorIndex,
        roomId: rm.id,
        message: `Room '${rm.name}' is crowded (${npcCount} NPCs, ${npcsPer100M2}/100m²).`,
      });
    }

    rooms.push({
      roomId: rm.id,
      roomName: rm.name,
      deckIndex: rm.floorIndex,
      areaM2,
      npcCount,
      vendorCount,
      itemCount,
      npcsPer100M2,
      heatTier,
    });
  }

  const decks: DeckOccupancySummary[] = blueprint.decks.map((d) => {
    const dRooms = rooms.filter((r) => r.deckIndex === d.index);
    const dPop = dRooms.filter((r) => r.npcCount > 0 || r.vendorCount + r.itemCount > 0).length;
    const dNpcs = dRooms.reduce((a, r) => a + r.npcCount, 0);
    const dStores = dRooms.reduce((a, r) => a + r.vendorCount + r.itemCount, 0);
    if (dRooms.length >= 2 && dNpcs === 0) {
      findings.push({
        severity: "warning",
        code: "UNPOPULATED_DECK",
        deckIndex: d.index,
        roomId: dRooms[0]?.roomId ?? "",
        message: `Deck ${d.index} (${d.name}) has ${dRooms.length} rooms with 0 assigned NPCs.`,
      });
    }
    return {
      deckIndex: d.index,
      deckName: d.name,
      roomCount: dRooms.length,
      populatedRoomCount: dPop,
      npcCount: dNpcs,
      storefrontCount: dStores,
    };
  });

  const errorPenalty = findings.filter((f) => f.severity === "error").length * 15;
  const warnPenalty = findings.filter((f) => f.severity === "warning").length * 6;
  const coverageBonus =
    blueprint.rooms.length > 0
      ? Math.round((populatedRooms / blueprint.rooms.length) * 20)
      : 20;
  const livelinessScore = Math.max(
    0,
    Math.min(100, 80 + coverageBonus - errorPenalty - warnPenalty),
  );

  return {
    totalRooms: blueprint.rooms.length,
    populatedRooms,
    totalNpcs,
    totalStorefronts,
    livelinessScore,
    rooms,
    decks,
    findings,
  };
}
