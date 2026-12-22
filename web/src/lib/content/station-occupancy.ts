// Pure DOM-free Station Room Crowd Density, Storefront Staffing, and
// Occupancy Heatmap Analyzer for StationLayoutStudio (Content Studio PR 34).
import type { JsonValue } from "../proto";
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

export type OccupancyMoveReason =
  | "staff_storefront_from_orphan"
  | "staff_storefront_from_crowded"
  | "staff_storefront_from_surplus"
  | "rescue_orphan"
  | "relieve_crowding"
  | "populate_empty_deck";

export interface OccupancyRelocationMove {
  npcEntryId: string;
  npcName: string;
  npcTier: string;
  fromRoomId: string;
  toRoomId: string;
  reason: OccupancyMoveReason;
}

export interface StationOccupancyRebalancePlan {
  beforeLivelinessScore: number;
  afterLivelinessScore: number;
  livelinessGain: number;
  beforeCrowdedCount: number;
  afterCrowdedCount: number;
  beforeUnstaffedCount: number;
  afterUnstaffedCount: number;
  beforeOrphanCount: number;
  afterOrphanCount: number;
  pinnedCodeBoundCount: number;
  unresolvedCrowdedRooms: number;
  moves: OccupancyRelocationMove[];
}

function round1AwayOcc(v: number): number {
  return Math.floor(v * 10 + 0.5) / 10;
}

function roundIntAwayOcc(v: number): number {
  return Math.floor(v + 0.5);
}

function isCrowdedState(count: number, areaM2: number): boolean {
  const density = round1AwayOcc((count / Math.max(1, areaM2)) * 100);
  return count >= 5 || density > 10.0;
}

/**
 * Plan deterministic non-code-bound NPC relocations to rescue orphaned NPCs,
 * staff unstaffed storefronts, relieve overcrowded rooms, and populate empty decks.
 * Only NPCs of the station's own cast pack move, and never into or out of a restricted room.
 */
export function planOccupancyRebalance(
  blueprint: StationBlueprint | null,
  overlays: StationOverlays | null,
): StationOccupancyRebalancePlan {
  const before = analyzeStationOccupancy(blueprint, overlays);
  const beforeCrowdedCount = before.findings.filter((f) => f.code === "OVERCROWDED_ROOM").length;
  const beforeUnstaffedCount = before.findings.filter((f) => f.code === "UNSTAFFED_STOREFRONT").length;
  const beforeOrphanCount = before.findings.filter((f) => f.code === "ORPHAN_NPC_ROOM").length;

  if (!blueprint || blueprint.rooms.length === 0) {
    return {
      beforeLivelinessScore: before.livelinessScore,
      afterLivelinessScore: before.livelinessScore,
      livelinessGain: 0,
      beforeCrowdedCount,
      afterCrowdedCount: beforeCrowdedCount,
      beforeUnstaffedCount,
      afterUnstaffedCount: beforeUnstaffedCount,
      beforeOrphanCount,
      afterOrphanCount: beforeOrphanCount,
      pinnedCodeBoundCount: 0,
      unresolvedCrowdedRooms: beforeCrowdedCount,
      moves: [],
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

  const restricted = new Set(
    blueprint.rooms.filter((r) => r.access === "restricted").map((r) => r.id),
  );

  interface SimRoom {
    roomId: string;
    deckIndex: number;
    areaM2: number;
    storefrontCount: number;
    npcCount: number;
  }
  const simRooms = new Map<string, SimRoom>();
  const deckRoomCounts = new Map<number, number>();
  const deckNpcCounts = new Map<number, number>();
  for (const r of before.rooms) {
    simRooms.set(r.roomId, {
      roomId: r.roomId,
      deckIndex: r.deckIndex,
      areaM2: r.areaM2,
      storefrontCount: r.vendorCount + r.itemCount,
      npcCount: r.npcCount,
    });
    deckRoomCounts.set(r.deckIndex, (deckRoomCounts.get(r.deckIndex) ?? 0) + 1);
    deckNpcCounts.set(r.deckIndex, (deckNpcCounts.get(r.deckIndex) ?? 0) + r.npcCount);
  }

  interface SimNpc {
    entryId: string;
    name: string;
    tier: string;
    owned: boolean;
    roomId: string;
    isOrphan: boolean;
    codeBound: boolean;
    moved: boolean;
  }
  const simNpcs: SimNpc[] = (overlays?.npcs ?? [])
    .map((n) => {
      const norm = normalizeRoom(n.room);
      return {
        entryId: n.entryId,
        name: n.name || n.entryId,
        tier: n.tier,
        owned: n.packId === overlays?.castPackId,
        roomId: norm,
        isOrphan: !roomIds.has(norm),
        codeBound: Boolean(n.codeBound),
        moved: false,
      };
    })
    .sort((a, b) => (a.entryId < b.entryId ? -1 : a.entryId > b.entryId ? 1 : 0));

  let pinnedCodeBoundCount = 0;
  for (const n of simNpcs) {
    if (!n.codeBound) continue;
    const rm = simRooms.get(n.roomId);
    if (n.isOrphan || (rm && isCrowdedState(rm.npcCount, rm.areaM2))) {
      pinnedCodeBoundCount++;
    }
  }

  const moves: OccupancyRelocationMove[] = [];
  const executeMove = (npc: SimNpc, toRoomId: string, reason: OccupancyMoveReason): void => {
    const dst = simRooms.get(toRoomId);
    if (!dst) return;
    const fromRoomId = npc.roomId;
    if (!npc.isOrphan) {
      const src = simRooms.get(fromRoomId);
      if (src) {
        src.npcCount = Math.max(0, src.npcCount - 1);
        deckNpcCounts.set(src.deckIndex, Math.max(0, (deckNpcCounts.get(src.deckIndex) ?? 0) - 1));
      }
    }
    dst.npcCount += 1;
    deckNpcCounts.set(dst.deckIndex, (deckNpcCounts.get(dst.deckIndex) ?? 0) + 1);
    npc.roomId = toRoomId;
    npc.isOrphan = false;
    npc.moved = true;
    moves.push({
      npcEntryId: npc.entryId,
      npcName: npc.name,
      npcTier: npc.tier,
      fromRoomId,
      toRoomId,
      reason,
    });
  };

  const mayMove = (n: SimNpc): boolean => !n.moved && !n.codeBound && n.owned;
  const pickMovableInRoom = (roomId: string): SimNpc | null => {
    if (restricted.has(roomId)) return null;
    return simNpcs.find((n) => mayMove(n) && !n.isOrphan && n.roomId === roomId) ?? null;
  };

  const pickBestReceiver = (srcRoomId: string | null, preferredDeck: number | null): SimRoom | null => {
    const candidates = [...simRooms.values()].filter(
      (r) =>
        r.roomId !== srcRoomId && !restricted.has(r.roomId) && !isCrowdedState(r.npcCount + 1, r.areaM2),
    );
    if (candidates.length === 0) return null;
    candidates.sort((a, b) => {
      const aEmptyDeck =
        (deckRoomCounts.get(a.deckIndex) ?? 0) >= 2 && (deckNpcCounts.get(a.deckIndex) ?? 0) === 0
          ? 0
          : 1;
      const bEmptyDeck =
        (deckRoomCounts.get(b.deckIndex) ?? 0) >= 2 && (deckNpcCounts.get(b.deckIndex) ?? 0) === 0
          ? 0
          : 1;
      if (aEmptyDeck !== bEmptyDeck) return aEmptyDeck - bEmptyDeck;
      if (a.npcCount !== b.npcCount) return a.npcCount - b.npcCount;
      if (preferredDeck !== null) {
        const aSame = a.deckIndex === preferredDeck ? 0 : 1;
        const bSame = b.deckIndex === preferredDeck ? 0 : 1;
        if (aSame !== bSame) return aSame - bSame;
      }
      if (b.areaM2 !== a.areaM2) return b.areaM2 - a.areaM2;
      return a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0;
    });
    return candidates[0] ?? null;
  };

  // Pass A: Staff unstaffed storefronts (orphan -> crowded -> lively surplus)
  const unstaffedTargets = [...simRooms.values()]
    .filter(
      (r) =>
        r.storefrontCount > 0 &&
        r.npcCount === 0 &&
        !restricted.has(r.roomId) &&
        !isCrowdedState(1, r.areaM2),
    )
    .sort(
      (a, b) =>
        b.storefrontCount - a.storefrontCount ||
        b.areaM2 - a.areaM2 ||
        (a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0),
    );

  for (const target of unstaffedTargets) {
    const orphan = simNpcs.find((n) => mayMove(n) && n.isOrphan);
    if (orphan) {
      executeMove(orphan, target.roomId, "staff_storefront_from_orphan");
      continue;
    }
    const crowdedDonorRooms = [...simRooms.values()]
      .filter((r) => r.roomId !== target.roomId && isCrowdedState(r.npcCount, r.areaM2))
      .sort(
        (a, b) =>
          b.npcCount - a.npcCount ||
          (a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0),
      );
    let movedOne = false;
    for (const cr of crowdedDonorRooms) {
      const donor = pickMovableInRoom(cr.roomId);
      if (donor) {
        executeMove(donor, target.roomId, "staff_storefront_from_crowded");
        movedOne = true;
        break;
      }
    }
    if (movedOne) continue;

    const surplusRooms = [...simRooms.values()]
      .filter((r) => r.roomId !== target.roomId && r.npcCount >= 2)
      .sort(
        (a, b) =>
          b.npcCount - a.npcCount ||
          (a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0),
      );
    for (const sr of surplusRooms) {
      const donor = pickMovableInRoom(sr.roomId);
      if (donor) {
        executeMove(donor, target.roomId, "staff_storefront_from_surplus");
        break;
      }
    }
  }

  // Pass B1: Rescue any remaining movable orphan NPCs
  for (const orphan of simNpcs) {
    if (!mayMove(orphan) || !orphan.isOrphan) continue;
    const dst = pickBestReceiver(null, null);
    if (dst) executeMove(orphan, dst.roomId, "rescue_orphan");
  }

  // Pass B2: Relieve overcrowded rooms
  const crowdedQueue = [...simRooms.values()]
    .filter((r) => isCrowdedState(r.npcCount, r.areaM2))
    .sort(
      (a, b) =>
        b.npcCount - a.npcCount ||
        (a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0),
    );
  for (const src of crowdedQueue) {
    while (isCrowdedState(src.npcCount, src.areaM2)) {
      const donor = pickMovableInRoom(src.roomId);
      if (!donor) break;
      const dst = pickBestReceiver(src.roomId, src.deckIndex);
      if (!dst) break;
      executeMove(donor, dst.roomId, "relieve_crowding");
    }
  }

  // Pass C: Populate remaining unpopulated multi-room decks from lively surplus (>= 2 NPCs)
  const sortedDecks = [...blueprint.decks].sort((a, b) => a.index - b.index);
  for (const deck of sortedDecks) {
    const dRoomCnt = deckRoomCounts.get(deck.index) ?? 0;
    const dNpcCnt = deckNpcCounts.get(deck.index) ?? 0;
    if (dRoomCnt < 2 || dNpcCnt > 0) continue;
    const deckTargets = [...simRooms.values()]
      .filter(
        (r) =>
          r.deckIndex === deck.index &&
          !restricted.has(r.roomId) &&
          !isCrowdedState(r.npcCount + 1, r.areaM2),
      )
      .sort(
        (a, b) =>
          b.areaM2 - a.areaM2 || (a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0),
      );
    const dst = deckTargets[0];
    if (!dst) continue;
    const surplusRooms = [...simRooms.values()]
      .filter((r) => r.deckIndex !== deck.index && r.npcCount >= 2)
      .sort(
        (a, b) =>
          b.npcCount - a.npcCount ||
          (a.roomId < b.roomId ? -1 : a.roomId > b.roomId ? 1 : 0),
      );
    for (const sr of surplusRooms) {
      const donor = pickMovableInRoom(sr.roomId);
      if (donor) {
        executeMove(donor, dst.roomId, "populate_empty_deck");
        break;
      }
    }
  }

  // Compute post-rebalance metrics identically to analyzeStationOccupancy
  const afterOrphanCount = simNpcs.filter((n) => n.isOrphan).length;
  let afterCrowdedCount = 0;
  let afterUnstaffedCount = 0;
  let afterPopulatedRooms = 0;
  for (const r of simRooms.values()) {
    if (r.npcCount > 0 || r.storefrontCount > 0) afterPopulatedRooms++;
    if (r.storefrontCount > 0 && r.npcCount === 0) afterUnstaffedCount++;
    if (isCrowdedState(r.npcCount, r.areaM2)) afterCrowdedCount++;
  }
  let afterUnpopDecks = 0;
  for (const deck of blueprint.decks) {
    if ((deckRoomCounts.get(deck.index) ?? 0) >= 2 && (deckNpcCounts.get(deck.index) ?? 0) === 0) {
      afterUnpopDecks++;
    }
  }
  const afterErrPen = afterOrphanCount * 15;
  const afterWarnPen = (afterCrowdedCount + afterUnstaffedCount + afterUnpopDecks) * 6;
  const afterBonus =
    blueprint.rooms.length > 0
      ? roundIntAwayOcc((afterPopulatedRooms / blueprint.rooms.length) * 20)
      : 20;
  const afterLivelinessScore = Math.max(
    0,
    Math.min(100, 80 + afterBonus - afterErrPen - afterWarnPen),
  );

  return {
    beforeLivelinessScore: before.livelinessScore,
    afterLivelinessScore,
    livelinessGain: afterLivelinessScore - before.livelinessScore,
    beforeCrowdedCount,
    afterCrowdedCount,
    beforeUnstaffedCount,
    afterUnstaffedCount,
    beforeOrphanCount,
    afterOrphanCount,
    pinnedCodeBoundCount,
    unresolvedCrowdedRooms: afterCrowdedCount,
    moves,
  };
}

/**
 * Immutably apply every planned NPC room relocation to a station's companion cast document.
 */
export function applyOccupancyRebalanceToCastDoc(
  castDoc: JsonValue,
  plan: StationOccupancyRebalancePlan,
): { doc: JsonValue; appliedCount: number } {
  if (!castDoc || typeof castDoc !== "object" || Array.isArray(castDoc) || plan.moves.length === 0) {
    return { doc: castDoc, appliedCount: 0 };
  }
  const clone = JSON.parse(JSON.stringify(castDoc)) as Record<string, unknown>;
  const entries =
    clone.entries && typeof clone.entries === "object" && !Array.isArray(clone.entries)
      ? (clone.entries as Record<string, unknown>)
      : null;
  if (!entries) return { doc: castDoc, appliedCount: 0 };

  let appliedCount = 0;
  for (const mv of plan.moves) {
    const raw = entries[mv.npcEntryId];
    if (!raw || typeof raw !== "object" || Array.isArray(raw)) continue;
    const entry = raw as Record<string, unknown>;
    const def =
      entry.def && typeof entry.def === "object" && !Array.isArray(entry.def)
        ? (entry.def as Record<string, unknown>)
        : null;
    if (!def) continue;
    if (def.room !== mv.toRoomId) {
      def.room = mv.toRoomId;
      appliedCount++;
    }
  }
  return { doc: appliedCount > 0 ? (clone as JsonValue) : castDoc, appliedCount };
}
