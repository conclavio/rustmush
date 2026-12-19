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
