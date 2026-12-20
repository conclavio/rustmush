// Pure DOM-free in-world context resolver for Content Studio quick-jump
// shortcuts (matching the player's current room, occupants/NPCs, and units
// against the live Content Studio catalog).
import type { RoomView } from "../proto";
import type { CatalogData, StudioSubTab } from "./store";

export interface StudioJumpTarget {
  tab: StudioSubTab;
  packId: string;
  entryId: string;
  label: string;
  subtitle: string;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

/**
 * Resolve the player's current live `RoomView` to its station neighborhood pack
 * and room entry in `catalog.stations`. Prefers canonical `ambient.atlas` keys
 * and falls back to case-insensitive room display name matching.
 */
export function resolveRoomShortcut(
  room: RoomView | null | undefined,
  catalog: CatalogData | null | undefined,
): StudioJumpTarget | null {
  if (!room || !catalog || catalog.stations.length === 0) return null;

  const ambient = asRecord(room.ambient);
  const atlas = asRecord(ambient.atlas);
  const atlasPack =
    String(atlas.pack ?? atlas.neighborhood_pack ?? "").trim();
  const atlasEntry =
    String(atlas.entry ?? atlas.neighborhood_entry ?? "").trim();

  if (atlasPack) {
    const station = catalog.stations.find((s) => s.pack_id === atlasPack);
    if (station) {
      const matchedRoom =
        (atlasEntry && station.rooms.find((r) => r.id === atlasEntry)) ||
        station.rooms.find(
          (r) => r.name.trim().toLowerCase() === room.name.trim().toLowerCase(),
        ) ||
        station.rooms[0];
      return {
        tab: "stations",
        packId: station.pack_id,
        entryId: matchedRoom?.id ?? atlasEntry,
        label: matchedRoom?.name ?? room.name,
        subtitle: `${station.pack_id} :: ${matchedRoom?.id ?? atlasEntry}`,
      };
    }
  }

  const targetName = room.name.trim().toLowerCase();
  if (!targetName) return null;

  for (const st of catalog.stations) {
    for (const rm of st.rooms) {
      if (
        rm.id.trim().toLowerCase() === targetName ||
        rm.name.trim().toLowerCase() === targetName
      ) {
        return {
          tab: "stations",
          packId: st.pack_id,
          entryId: rm.id,
          label: rm.name,
          subtitle: `${st.pack_id} :: ${rm.id}`,
        };
      }
    }
  }

  return null;
}

/**
 * Resolve catalog NPCs currently visible in `room.contents` or stationed in
 * the resolved current room for 1-click jump to NPC Studio.
 */
export function resolveNearbyNpcShortcuts(
  room: RoomView | null | undefined,
  catalog: CatalogData | null | undefined,
  maxCount = 6,
): StudioJumpTarget[] {
  const cap = Number.isFinite(maxCount) ? Math.max(0, Math.trunc(maxCount)) : 6;
  if (!room || !catalog || catalog.npcs.length === 0 || cap === 0) return [];

  const occupantNames = new Set(
    (room.contents ?? [])
      .map((obj) => (obj.name ?? "").trim().toLowerCase())
      .filter(Boolean),
  );
  const roomTarget = resolveRoomShortcut(room, catalog);

  const results: StudioJumpTarget[] = [];
  const seen = new Set<string>();

  const pushNpc = (n: CatalogData["npcs"][number]) => {
    if (seen.has(n.entry_id) || results.length >= cap) return;
    seen.add(n.entry_id);
    results.push({
      tab: "npcs",
      packId: n.pack_id,
      entryId: n.entry_id,
      label: n.name || n.entry_id,
      subtitle: `${n.role} · ${n.entry_id}`,
    });
  };

  // First: NPCs whose display name matches an occupant in the live room
  for (const n of catalog.npcs) {
    if (occupantNames.has(n.name.trim().toLowerCase())) {
      pushNpc(n);
    }
  }

  // Second: NPCs whose catalog room assignment matches the player's current room
  if (roomTarget) {
    for (const n of catalog.npcs) {
      if (n.room_pack === roomTarget.packId && n.room === roomTarget.entryId) {
        pushNpc(n);
      }
    }
  }

  return results;
}

/** Resolve a ship or combat unit query (unit id or label) to its pack in `catalog.units`. */
export function resolveUnitShortcut(
  query: string,
  catalog: CatalogData | null | undefined,
): StudioJumpTarget | null {
  const q = query.trim().toLowerCase();
  if (!q || !catalog || catalog.units.length === 0) return null;

  const exact = catalog.units.find(
    (u) =>
      u.unit_id.toLowerCase() === q ||
      u.label.toLowerCase() === q ||
      u.pack_id.toLowerCase() === q,
  );
  const match =
    exact ??
    catalog.units.find(
      (u) =>
        u.unit_id.toLowerCase().includes(q) ||
        u.label.toLowerCase().includes(q),
    );
  if (!match) return null;
  return {
    tab: "units",
    packId: match.pack_id,
    entryId: match.unit_id,
    label: match.label,
    subtitle: `${match.class} · ${match.repo_path}`,
  };
}

export type InworldEntityKind = "room" | "port" | "npc" | "quest_pack" | "unit" | "look";
export type InworldQuickCreateDomain = "storefront" | "quest" | "look";

export interface InworldContextJump {
  entityKind: InworldEntityKind;
  tab: StudioSubTab;
  packId: string;
  entryId: string;
  label: string;
  subtitle: string;
  stagedDirty: boolean;
}

export interface InworldQuickCreateAction {
  domain: InworldQuickCreateDomain;
  label: string;
  reason: string;
  stationPackId: string;
  stationSlug: string;
  roomId: string;
  portId: string;
  unitId: string;
}

export interface InworldEditContext {
  stationSlug: string;
  roomTarget: InworldContextJump | null;
  portTarget: InworldContextJump | null;
  npcTargets: InworldContextJump[];
  questPackTargets: InworldContextJump[];
  unitTarget: InworldContextJump | null;
  lookTarget: InworldContextJump | null;
  quickCreateActions: InworldQuickCreateAction[];
  stagedTouchCount: number;
  totalJumpCount: number;
  summary: string;
}

export interface ResolveInworldContextOptions {
  activeUnitQuery?: string;
  stagedPackIds?: ReadonlyArray<string>;
  maxNpcs?: number;
}

function cmpOrdinalInworld(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * Resolve a unified Cross-Entity In-World Edit Context from the player's current
 * room, nearby NPCs, docked station port, related quest packs, active ship/unit,
 * bound unit look, live workspace staged-dirty badges, and contextual quick-create
 * authoring suggestions.
 */
export function resolveInworldEditContext(
  room: RoomView | null | undefined,
  catalog: CatalogData | null | undefined,
  options?: ResolveInworldContextOptions,
): InworldEditContext {
  const stagedSet = new Set<string>(
    (options?.stagedPackIds ?? []).map((id) => id.trim()).filter(Boolean),
  );
  const isStaged = (packId: string): boolean => stagedSet.has(packId);
  const maxNpcs =
    options?.maxNpcs !== undefined && Number.isFinite(options.maxNpcs)
      ? Math.max(0, Math.trunc(options.maxNpcs))
      : 6;

  // 1. Current room target
  const rawRoom = resolveRoomShortcut(room, catalog);
  const stationSlug = rawRoom
    ? rawRoom.packId.startsWith("neighborhood.")
      ? rawRoom.packId.slice("neighborhood.".length)
      : rawRoom.packId
    : "";
  const roomTarget: InworldContextJump | null = rawRoom
    ? {
        entityKind: "room",
        tab: "stations",
        packId: rawRoom.packId,
        entryId: rawRoom.entryId,
        label: rawRoom.label,
        subtitle: rawRoom.subtitle,
        stagedDirty: isStaged(rawRoom.packId),
      }
    : null;

  // 2. Docked port / corridor target
  let portTarget: InworldContextJump | null = null;
  if (roomTarget && catalog && catalog.ports.length > 0) {
    const slugLower = stationSlug.toLowerCase();
    const matchedPort = catalog.ports.find(
      (p) =>
        p.area === roomTarget.packId ||
        p.venue.trim().toLowerCase() === slugLower ||
        p.location.trim().toLowerCase() === slugLower,
    );
    if (matchedPort) {
      const corridorPacks = catalog.packs
        .filter(
          (p) =>
            !p.retired &&
            (p.family === "corridor" ||
              p.repo_path.startsWith("lane/") ||
              p.id.startsWith("tacsim.lane.")),
        )
        .sort((a, b) => cmpOrdinalInworld(a.id, b.id));
      const corridorPackId = corridorPacks[0]?.id ?? "tacsim.lane.ceres_phobos";
      portTarget = {
        entityKind: "port",
        tab: "corridor",
        packId: corridorPackId,
        entryId: matchedPort.id,
        label: matchedPort.venue || matchedPort.id,
        subtitle: `${matchedPort.id} · ${matchedPort.orgs.length} orgs, ${matchedPort.vendors.length} vendors`,
        stagedDirty: isStaged(corridorPackId),
      };
    }
  }

  // 3. Nearby NPCs (occupants + catalog room stationed)
  const rawNpcs = resolveNearbyNpcShortcuts(room, catalog, maxNpcs);
  const npcByEntry = new Map((catalog?.npcs ?? []).map((n) => [n.entry_id, n]));
  let nearbyHasQuestGiver = false;
  const npcTargets: InworldContextJump[] = rawNpcs.map((t) => {
    const catNpc = npcByEntry.get(t.entryId);
    if (catNpc && (catNpc.quest_count > 0 || catNpc.interfaces.includes("quest"))) {
      nearbyHasQuestGiver = true;
    }
    return {
      entityKind: "npc",
      tab: "npcs",
      packId: t.packId,
      entryId: t.entryId,
      label: t.label,
      subtitle: catNpc ? `${catNpc.role} · ${catNpc.entry_id}` : t.subtitle,
      stagedDirty: isStaged(t.packId),
    };
  });

  // 4. Related quest packs (active quest givers nearby OR matching station slug)
  const questPackTargets: InworldContextJump[] = [];
  if (catalog && catalog.packs.length > 0 && (nearbyHasQuestGiver || stationSlug)) {
    const slugLower = stationSlug.toLowerCase();
    const questPacks = catalog.packs
      .filter((p) => !p.retired && (p.family === "quests" || p.repo_path.startsWith("quests/")))
      .sort((a, b) => cmpOrdinalInworld(a.id, b.id));
    for (const qp of questPacks) {
      if (questPackTargets.length >= 3) break;
      const slugMatch =
        slugLower.length > 0 &&
        (qp.id.toLowerCase().includes(slugLower) ||
          qp.repo_path.toLowerCase().includes(slugLower));
      if (!nearbyHasQuestGiver && !slugMatch) continue;
      questPackTargets.push({
        entityKind: "quest_pack",
        tab: "quests",
        packId: qp.id,
        entryId: qp.id,
        label: qp.id.replace(/^tacsim\.quests\./, ""),
        subtitle: `${qp.repo_path} · ${qp.entry_count} entries`,
        stagedDirty: isStaged(qp.id),
      });
    }
  }

  // 5. Active unit target (explicit query OR exact live room occupant match)
  let unitTarget: InworldContextJump | null = null;
  if (catalog && catalog.units.length > 0) {
    const explicitQuery = (options?.activeUnitQuery ?? "").trim();
    let matchedUnit: CatalogData["units"][number] | undefined;
    if (explicitQuery) {
      const resolved = resolveUnitShortcut(explicitQuery, catalog);
      if (resolved) {
        matchedUnit = catalog.units.find((u) => u.unit_id === resolved.entryId);
      }
    } else if (room?.contents && room.contents.length > 0) {
      for (const obj of room.contents) {
        const nm = (obj.name ?? "").trim().toLowerCase();
        if (!nm) continue;
        const exact = catalog.units.find(
          (u) =>
            u.unit_id.toLowerCase() === nm ||
            u.label.toLowerCase() === nm ||
            u.pack_id.toLowerCase() === nm,
        );
        if (exact) {
          matchedUnit = exact;
          break;
        }
      }
    }
    if (matchedUnit) {
      unitTarget = {
        entityKind: "unit",
        tab: "units",
        packId: matchedUnit.pack_id,
        entryId: matchedUnit.unit_id,
        label: matchedUnit.label,
        subtitle: `${matchedUnit.class} · ${matchedUnit.repo_path}`,
        stagedDirty: isStaged(matchedUnit.pack_id),
      };
    }
  }

  // 6. Bound Unit Look target
  let lookTarget: InworldContextJump | null = null;
  if (unitTarget && catalog && catalog.looks.length > 0) {
    const targetUnitLower = unitTarget.entryId.toLowerCase();
    const sortedLooks = [...catalog.looks].sort((a, b) => cmpOrdinalInworld(a.id, b.id));
    const matchedLook = sortedLooks.find((lk) =>
      lk.units.some((uid) => uid.trim().toLowerCase() === targetUnitLower),
    );
    if (matchedLook) {
      const lookPackId = matchedLook.repo_path || matchedLook.id;
      lookTarget = {
        entityKind: "look",
        tab: "looks",
        packId: lookPackId,
        entryId: matchedLook.id,
        label: matchedLook.label || matchedLook.id,
        subtitle: `${matchedLook.short || "LOOK"} · ${matchedLook.has_sprites ? "sprites" : "doll only"}`,
        stagedDirty: isStaged(lookPackId) || isStaged(matchedLook.id),
      };
    }
  }

  // 7. Contextual quick-create authoring suggestions
  const quickCreateActions: InworldQuickCreateAction[] = [];
  if (roomTarget && portTarget && npcTargets.length === 0) {
    quickCreateActions.push({
      domain: "storefront",
      label: `Add Storefront in ${roomTarget.label}`,
      reason: "Room has a linked port but no stationed vendor NPCs yet.",
      stationPackId: roomTarget.packId,
      stationSlug,
      roomId: roomTarget.entryId,
      portId: portTarget.entryId,
      unitId: "",
    });
  }
  if (roomTarget && !nearbyHasQuestGiver) {
    quickCreateActions.push({
      domain: "quest",
      label: `Author Quest Pack at ${roomTarget.label}`,
      reason: "No quest giver is stationed in this room yet.",
      stationPackId: roomTarget.packId,
      stationSlug,
      roomId: roomTarget.entryId,
      portId: portTarget?.entryId ?? "",
      unitId: "",
    });
  }
  if (unitTarget && !lookTarget) {
    quickCreateActions.push({
      domain: "look",
      label: `Create Unit Look for ${unitTarget.label}`,
      reason: "Active unit has no bound pixel look or sprite sheet yet.",
      stationPackId: roomTarget?.packId ?? "",
      stationSlug,
      roomId: roomTarget?.entryId ?? "",
      portId: portTarget?.entryId ?? "",
      unitId: unitTarget.entryId,
    });
  }

  const allJumps: InworldContextJump[] = [];
  if (roomTarget) allJumps.push(roomTarget);
  if (portTarget) allJumps.push(portTarget);
  allJumps.push(...npcTargets, ...questPackTargets);
  if (unitTarget) allJumps.push(unitTarget);
  if (lookTarget) allJumps.push(lookTarget);

  const totalJumpCount = allJumps.length;
  const stagedTouchCount = allJumps.filter((j) => j.stagedDirty).length;

  const parts: string[] = [];
  if (roomTarget) parts.push("room");
  if (portTarget) parts.push("port");
  if (npcTargets.length > 0) parts.push(`${npcTargets.length} ${npcTargets.length === 1 ? "NPC" : "NPCs"}`);
  if (questPackTargets.length > 0) {
    parts.push(`${questPackTargets.length} ${questPackTargets.length === 1 ? "quest" : "quests"}`);
  }
  if (unitTarget) parts.push("unit");
  if (lookTarget) parts.push("look");

  const summary =
    totalJumpCount === 0
      ? "Live context: no matching catalog entities"
      : `Live context: ${totalJumpCount} ${totalJumpCount === 1 ? "jump" : "jumps"} (${parts.join(" + ")}) · ${stagedTouchCount} staged · ${quickCreateActions.length} quick-create`;

  return {
    stationSlug,
    roomTarget,
    portTarget,
    npcTargets,
    questPackTargets,
    unitTarget,
    lookTarget,
    quickCreateActions,
    stagedTouchCount,
    totalJumpCount,
    summary,
  };
}
