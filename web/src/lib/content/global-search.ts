// Global Cross-Pack Omnibox Search, Reverse-Reference Impact Analyzer, and
// Safe Cross-Pack Find-and-Replace Refactoring Workbench (Content Studio PR 16 & PR 228).
import type { JsonValue } from "../proto";
import type { CatalogData, StudioSubTab } from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";
import {
  analyzeWorkspaceQualityRollup,
  type WorkspaceQualityGrade,
} from "./workspace-quality-rollup";
import { ATLAS_ENTRY_KINDS } from "./station-atlas-rules";
import {
  auditWorkspaceCrossPackRefs,
  buildEffectiveWorkspaceCatalog,
  type CrossPackOverlayFileInput,
} from "./staged-catalog-overlay";

export type SearchEntityKind =
  | "all"
  | "station"
  | "room"
  | "item"
  | "npc"
  | "lore"
  | "unit"
  | "look"
  | "model"
  | "port"
  | "good"
  | "cluster"
  | "pack";

export interface GlobalSearchHit {
  kind: Exclude<SearchEntityKind, "all">;
  entityId: string;
  title: string;
  subtitle: string;
  packId: string;
  tab: StudioSubTab;
  badge: string;
  score: number;
}

export interface EntityReferenceHit {
  sourceKind: string;
  sourcePackId: string;
  sourceTab: StudioSubTab;
  sourceLabel: string;
  relation: string;
}

export interface EntityReferenceReport {
  entityId: string;
  references: EntityReferenceHit[];
  codeBoundWarnings: string[];
  traced: boolean;
  untracedReason: string | null;
  safeToRename: boolean;
}

function matchScore(queryLower: string, primary: string, secondary: string): number {
  if (!queryLower) return 10;
  const p = primary.toLowerCase();
  const s = secondary.toLowerCase();
  if (p === queryLower) return 100;
  if (p.startsWith(queryLower)) return 80;
  if (p.includes(queryLower)) return 60;
  if (s.includes(queryLower)) return 35;
  // Tokenized match for multi-word queries
  const tokens = queryLower.split(/\s+/).filter(Boolean);
  if (tokens.length > 1) {
    const combined = `${p} ${s}`;
    if (tokens.every((t) => combined.includes(t))) return 45;
  }
  return 0;
}

/** The pack that holds the ports. The family of a pack does not tell: every atlas pack has "corridor". */
export function resolveLanePackId(catalog: CatalogData): string {
  const lanePack = catalog.packs.find(
    (pk) =>
      pk.repo_path.startsWith("lane/") ||
      pk.repo_path.includes("/lane/") ||
      pk.id.startsWith("tacsim.lane."),
  );
  return lanePack?.id ?? "tacsim.lane.ceres_phobos";
}

function resolveGoodsPackId(catalog: CatalogData): string {
  const goodsPack = catalog.packs.find(
    (pk) =>
      pk.repo_path === "market/goods.json" ||
      pk.repo_path.endsWith("/market/goods.json") ||
      pk.id.includes("goods"),
  );
  return goodsPack?.id ?? "market/goods.json";
}

function resolveClustersPackId(catalog: CatalogData): string {
  const clusterPack = catalog.packs.find(
    (pk) =>
      pk.repo_path.includes("clusters") ||
      pk.id.includes("clusters") ||
      pk.kind === "space_clusters",
  );
  return clusterPack?.id ?? "space/clusters.json";
}

function tabForPackFamily(family: string, id: string, repoPath: string): StudioSubTab {
  if (
    id.startsWith("neighborhood.") ||
    repoPath.startsWith("atlas/neighborhood.") ||
    repoPath.includes("/atlas/neighborhood.")
  ) {
    return "stations";
  }
  if (
    id.startsWith("region.") ||
    repoPath.startsWith("atlas/region.") ||
    repoPath.includes("/atlas/region.")
  ) {
    return "corridor";
  }
  if (family === "npc") return "npcs";
  if (family === "quest") return "quests";
  if (family === "unit" || repoPath.startsWith("units/") || repoPath.includes("/units/")) {
    return "units";
  }
  if (family === "look" || repoPath.startsWith("crates/mush-pixel/looks/")) return "looks";
  if (family === "corridor") return "corridor";
  return "components";
}

/** Search across every indexed entity family in the live Content Studio catalog. */
export function searchCatalog(
  catalog: CatalogData,
  query: string,
  kindFilter: SearchEntityKind = "all",
  limit = 40,
): GlobalSearchHit[] {
  const q = query.trim().toLowerCase();
  const hits: GlobalSearchHit[] = [];

  const allow = (k: Exclude<SearchEntityKind, "all">): boolean =>
    kindFilter === "all" || kindFilter === k;

  if (allow("station") || allow("room") || allow("item")) {
    for (const st of catalog.stations) {
      if (allow("station")) {
        const displayTitle = st.name?.trim() || st.pack_id;
        const catBadge =
          st.category === "relay_compound"
            ? "Relay Compound"
            : st.category === "surface_site"
              ? "Surface Site"
              : "Station";
        const sc = matchScore(
          q,
          displayTitle,
          `${st.pack_id} ${st.category ?? ""} ${st.repo_path ?? ""} ${st.rooms.length} rooms`,
        );
        if (sc > 0) {
          hits.push({
            kind: "station",
            entityId: st.pack_id,
            title: displayTitle,
            subtitle: `${st.pack_id} · ${st.rooms.length} rooms · ${st.floors?.length ?? 1} deck(s) · v${st.version}`,
            packId: st.pack_id,
            tab: "stations",
            badge: catBadge,
            score: sc + 2,
          });
        }
      }
      if (allow("room")) {
        for (const r of st.rooms) {
          const sec = `${r.id} ${st.pack_id} ${r.zone} ${r.tags.join(" ")} ${r.details.join(" ")}`;
          const sc = matchScore(q, r.name, sec);
          if (sc > 0) {
            hits.push({
              kind: "room",
              entityId: r.id,
              title: r.name,
              subtitle: `${r.id} @ ${st.pack_id} (${r.zone})`,
              packId: st.pack_id,
              tab: "stations",
              badge: `Deck ${r.floor ?? 0}`,
              score: sc,
            });
          }
        }
      }
      if (allow("item")) {
        for (const item of st.items ?? []) {
          const sec = `${item.id} ${item.room} ${st.pack_id}`;
          const sc = matchScore(q, item.name || item.id, sec);
          if (sc > 0) {
            hits.push({
              kind: "item",
              entityId: item.id,
              title: item.name || item.id,
              subtitle: `${item.id} @ ${item.room} (${st.pack_id})`,
              packId: st.pack_id,
              tab: "stations",
              badge: "Item",
              score: sc - 1,
            });
          }
        }
      }
    }
  }

  if (allow("npc")) {
    for (const npc of catalog.npcs) {
      const sec = `${npc.entry_id} ${npc.room_pack} ${npc.room} ${npc.role} ${npc.interfaces.join(" ")} ${npc.tags.join(" ")}`;
      const sc = matchScore(q, npc.name, sec);
      if (sc > 0) {
        hits.push({
          kind: "npc",
          entityId: npc.entry_id,
          title: npc.name,
          subtitle: `${npc.entry_id} @ ${npc.room_pack} :: ${npc.room}`,
          packId: npc.pack_id,
          tab: "npcs",
          badge: npc.code_bound ? "Code-Bound" : npc.role,
          score: sc + (npc.code_bound ? 3 : 0),
        });
      }
    }
  }

  if (allow("lore")) {
    for (const lp of catalog.lore_pools) {
      const sec = `${lp.entry_id} ${lp.tag} ${lp.pack_id} ${lp.entry_count} lore`;
      const sc = matchScore(q, lp.entry_id, sec);
      if (sc > 0) {
        hits.push({
          kind: "lore",
          entityId: lp.entry_id,
          title: `${lp.entry_id} (#${lp.tag})`,
          subtitle: `${lp.pack_id} · ${lp.entry_count} lore line(s)`,
          packId: lp.pack_id,
          tab: "npcs",
          badge: "Lore",
          score: sc - 1,
        });
      }
    }
  }

  if (allow("unit")) {
    for (const u of catalog.units) {
      const sec = `${u.unit_id} ${u.pack_id} ${u.class} ${u.is_ship ? "ship spacecraft" : "ground vehicle"} ${(u.sections ?? []).join(" ")} ${(u.weapon_slots ?? []).join(" ")}`;
      const sc = matchScore(q, u.label, sec);
      if (sc > 0) {
        hits.push({
          kind: "unit",
          entityId: u.unit_id,
          title: u.label,
          subtitle: `${u.unit_id} · ${u.class} · armor ${u.total_armor}`,
          packId: u.pack_id,
          tab: "units",
          badge: u.is_ship ? "Ship" : "Unit",
          score: sc + 1,
        });
      }
    }
  }

  if (allow("look")) {
    for (const lk of catalog.looks) {
      const sec = `${lk.id} ${lk.model ?? ""} ${lk.units.join(" ")}`;
      const sc = matchScore(q, lk.label, sec);
      if (sc > 0) {
        hits.push({
          kind: "look",
          entityId: lk.id,
          title: `${lk.label} [${lk.short}]`,
          subtitle: `${lk.repo_path} · model ${lk.model ?? "none"} · ${lk.units.length} unit(s)`,
          packId: lk.id,
          tab: "looks",
          badge: "Look",
          score: sc,
        });
      }
    }
  }

  if (allow("model")) {
    for (const m of catalog.models) {
      const wCm = m.size_cm?.[0] ?? 0;
      const hCm = m.size_cm?.[1] ?? 0;
      const sc = matchScore(q, m.id, `${m.asset_pack} ${wCm}x${hCm}`);
      if (sc > 0) {
        const ownerLook = catalog.looks.find((l) => l.model === m.id);
        hits.push({
          kind: "model",
          entityId: m.id,
          title: m.id,
          subtitle: `${wCm}x${hCm} cm · ${m.asset_pack}`,
          packId: ownerLook?.id ?? catalog.looks[0]?.id ?? "",
          tab: "looks",
          badge: ownerLook ? "In Use" : "Baked",
          score: sc - 2,
        });
      }
    }
  }

  if (allow("port")) {
    const lanePackId = resolveLanePackId(catalog);
    for (const p of catalog.ports) {
      const sec = `${p.id} ${p.location} ${p.area} ${p.orgs.join(" ")} ${p.vendors.join(" ")}`;
      const sc = matchScore(q, p.venue || p.id, sec);
      if (sc > 0) {
        hits.push({
          kind: "port",
          entityId: p.id,
          title: `${p.venue || p.id} (${p.id})`,
          subtitle: `${p.area} · ${p.orgs.length} org(s) · ${p.vendors.length} vendor(s)`,
          packId: lanePackId,
          tab: "corridor",
          badge: "Port",
          score: sc,
        });
      }
    }
  }

  if (allow("good")) {
    const goodsPackId = resolveGoodsPackId(catalog);
    for (const g of catalog.goods) {
      const sec = `${g.id} ${g.family ?? ""} ${g.class} ${g.stowage} ${g.reference_major}cr`;
      const sc = matchScore(q, g.label, sec);
      if (sc > 0) {
        hits.push({
          kind: "good",
          entityId: g.id,
          title: g.label,
          subtitle: `${g.id} · ${g.reference_major} cr/${g.quote_unit} · ${g.stowage}`,
          packId: goodsPackId,
          tab: "components",
          badge: "Good",
          score: sc,
        });
      }
    }
  }

  if (allow("cluster")) {
    const clusterPackId = resolveClustersPackId(catalog);
    for (const cl of catalog.space_clusters) {
      const sec = `${cl.id} ${cl.jurisdiction} ${cl.rock_count} rocks asteroid claim`;
      const sc = matchScore(q, cl.title || cl.id, sec);
      if (sc > 0) {
        hits.push({
          kind: "cluster",
          entityId: cl.id,
          title: cl.title || cl.id,
          subtitle: `${cl.id} · ${cl.jurisdiction} · ${cl.rock_count} rock(s)`,
          packId: clusterPackId,
          tab: "corridor",
          badge: "Cluster",
          score: sc,
        });
      }
    }
  }

  if (allow("pack")) {
    for (const pk of catalog.packs) {
      const sc = matchScore(q, pk.repo_path, `${pk.id} ${pk.family} ${pk.kind}`);
      if (sc > 0) {
        hits.push({
          kind: "pack",
          entityId: pk.id,
          title: pk.repo_path,
          subtitle: `${pk.id} · ${pk.family} · v${pk.version}`,
          packId: pk.id,
          tab: tabForPackFamily(pk.family, pk.id, pk.repo_path),
          badge: pk.family,
          score: sc - 4,
        });
      }
    }
  }

  hits.sort((a, b) => b.score - a.score || a.title.localeCompare(b.title));
  const safeLimit = Number.isFinite(limit) ? Math.max(1, Math.trunc(limit)) : 40;
  return hits.slice(0, safeLimit);
}

/** Count all matching catalog entities per kind for live filter pill badges. */
export function countCatalogHitsByKind(
  catalog: CatalogData,
  query: string,
): Record<SearchEntityKind, number> {
  const counts: Record<SearchEntityKind, number> = {
    all: 0,
    station: 0,
    room: 0,
    item: 0,
    npc: 0,
    lore: 0,
    unit: 0,
    look: 0,
    model: 0,
    port: 0,
    good: 0,
    cluster: 0,
    pack: 0,
  };
  const allHits = searchCatalog(catalog, query, "all", Number.MAX_SAFE_INTEGER);
  counts.all = allHits.length;
  for (const h of allHits) {
    counts[h.kind] = (counts[h.kind] ?? 0) + 1;
  }
  return counts;
}

/**
 * Compute reverse-reference Impact Analysis for any entity ID (room, station pack,
 * NPC, unit, look, baked model, or port) across the entire catalog.
 */
export function findEntityReferences(
  entityId: string,
  catalog: CatalogData,
  entityKind?: SearchEntityKind,
): EntityReferenceReport {
  const id = entityId.trim();
  const refs: EntityReferenceHit[] = [];
  const codeBoundWarnings: string[] = [];

  if (!id) {
    return {
      entityId: id,
      references: refs,
      codeBoundWarnings,
      traced: true,
      untracedReason: null,
      safeToRename: true,
    };
  }

  let effectiveKind: Exclude<SearchEntityKind, "all"> | null =
    entityKind && entityKind !== "all" ? entityKind : null;
  if (!effectiveKind) {
    if (catalog.goods.some((g) => g.id === id)) effectiveKind = "good";
    else if (catalog.units.some((u) => u.unit_id === id)) effectiveKind = "unit";
    else if (
      catalog.packs.some((p) => p.id === id) &&
      !catalog.stations.some((s) => s.pack_id === id)
    ) {
      effectiveKind = "pack";
    }
  }

  // 1. Check Ports referencing station area, room IDs, or vendors/orgs
  const lanePackId = resolveLanePackId(catalog);
  for (const p of catalog.ports) {
    if (p.area === id) {
      refs.push({
        sourceKind: "Port",
        sourcePackId: lanePackId,
        sourceTab: "corridor",
        sourceLabel: `${p.venue || p.id} (${p.id})`,
        relation: "Port area binds to this station neighborhood pack",
      });
    }
    for (const [role, roomRef] of Object.entries(p.rooms)) {
      if (
        roomRef === id ||
        roomRef.endsWith(`.${id}`) ||
        (p.area && `${p.area}.${roomRef}` === id)
      ) {
        refs.push({
          sourceKind: "Port Room Binding",
          sourcePackId: lanePackId,
          sourceTab: "corridor",
          sourceLabel: `${p.venue || p.id} :: ${role}`,
          relation: `Port role "${role}" points to ${roomRef}`,
        });
      }
    }
    if (p.vendors.includes(id) || p.orgs.includes(id)) {
      refs.push({
        sourceKind: "Port Vendor/Org",
        sourcePackId: lanePackId,
        sourceTab: "corridor",
        sourceLabel: p.id,
        relation: "Listed in port orgs/vendors",
      });
    }
  }

  // 2. Check NPCs stationed in a room or station pack, or code-bound themselves
  for (const npc of catalog.npcs) {
    if (npc.entry_id === id && npc.code_bound) {
      for (const b of npc.code_bindings) {
        codeBoundWarnings.push(`Code-bound in Rust: ${b}`);
      }
    }
    if (npc.room === id || npc.room_pack === id || `${npc.room_pack}.${npc.room}` === id) {
      refs.push({
        sourceKind: "NPC",
        sourcePackId: npc.pack_id,
        sourceTab: "npcs",
        sourceLabel: `${npc.name} (${npc.entry_id})`,
        relation: `Stationed in ${npc.room_pack} :: ${npc.room}`,
      });
      if (npc.code_bound) {
        codeBoundWarnings.push(
          `Character ${npc.name} (${npc.entry_id}) in this room/station is code-bound.`,
        );
      }
    }
  }

  // 3. Check Station storefront items placed inside a room
  for (const st of catalog.stations) {
    for (const item of st.items ?? []) {
      if (item.room === id || `${st.pack_id}.${item.room}` === id) {
        refs.push({
          sourceKind: "Storefront Item",
          sourcePackId: st.pack_id,
          sourceTab: "stations",
          sourceLabel: `${item.name} (${item.id})`,
          relation: `Placed in ${item.room}`,
        });
      }
    }
  }

  // 4. Check Unit Looks referencing a unit ID or baked 3D model ID
  for (const lk of catalog.looks) {
    if (lk.units.includes(id)) {
      refs.push({
        sourceKind: "Unit Look",
        sourcePackId: lk.id,
        sourceTab: "looks",
        sourceLabel: `${lk.label} [${lk.short}]`,
        relation: "Renders this unit's paper-doll & sprite look",
      });
    }
    if (lk.model === id) {
      refs.push({
        sourceKind: "Unit Look Model",
        sourcePackId: lk.id,
        sourceTab: "looks",
        sourceLabel: `${lk.label} (${lk.repo_path})`,
        relation: "Uses this baked 3D model",
      });
    }
  }

  // 5. Check Lore Pools belonging to a pack
  for (const lp of catalog.lore_pools) {
    if (lp.pack_id === id || lp.entry_id === id) {
      refs.push({
        sourceKind: "Lore Pool",
        sourcePackId: lp.pack_id,
        sourceTab: "npcs",
        sourceLabel: `${lp.entry_id} (#${lp.tag})`,
        relation: `${lp.entry_count} lore lines`,
      });
    }
  }

  // 6. Check hosting Station Room when inspecting a storefront item ID
  for (const st of catalog.stations) {
    for (const item of st.items ?? []) {
      if (item.id === id || `${st.pack_id}.${item.id}` === id) {
        refs.push({
          sourceKind: "Station Room",
          sourcePackId: st.pack_id,
          sourceTab: "stations",
          sourceLabel: `${st.name || st.pack_id} :: ${item.room}`,
          relation: `Hosts storefront item ${item.name || item.id}`,
        });
      }
    }
  }

  // 7. Check Asteroid Mining Clusters tied to a jurisdiction or cluster ID
  const clusterPackId = resolveClustersPackId(catalog);
  for (const cl of catalog.space_clusters) {
    if (cl.jurisdiction === id || cl.id === id) {
      refs.push({
        sourceKind: "Mining Cluster",
        sourcePackId: clusterPackId,
        sourceTab: "corridor",
        sourceLabel: `${cl.title || cl.id} (${cl.id})`,
        relation: `Jurisdiction "${cl.jurisdiction}" · ${cl.rock_count} rock(s)`,
      });
    }
  }

  let traced = true;
  let untracedReason: string | null = null;
  if (effectiveKind === "good") {
    traced = false;
    untracedReason =
      "Not traced for goods: markets, hardware chains, recipes, and quests are not scanned client-side.";
  } else if (effectiveKind === "unit") {
    traced = false;
    untracedReason =
      "Partial trace only: unit looks are checked, but arenas, encounters, picket cast, and ship rosters are not scanned client-side.";
  } else if (effectiveKind === "pack") {
    traced = false;
    untracedReason =
      "Partial trace only: pack manifest requires, cross-pack room exits, and quest prerequisites are not scanned client-side.";
  }

  return {
    entityId: id,
    references: refs,
    codeBoundWarnings,
    traced,
    untracedReason,
    safeToRename: traced && refs.length === 0 && codeBoundWarnings.length === 0,
  };
}

export type CatalogOrphanCategory =
  | "unused_model"
  | "unassigned_look"
  | "empty_station_room"
  | "orphan_npc"
  | "unlinked_port_area";

export interface CatalogOrphanItem {
  category: CatalogOrphanCategory;
  severity: "error" | "warning";
  entityId: string;
  title: string;
  packId: string;
  tab: StudioSubTab;
  detail: string;
  bytesWasted: number;
}

export interface CatalogOrphanReport {
  items: CatalogOrphanItem[];
  unusedModelCount: number;
  unassignedLookCount: number;
  emptyRoomCount: number;
  orphanNpcCount: number;
  unlinkedPortCount: number;
  totalOrphans: number;
  errorCount: number;
  warningCount: number;
  totalModelBytesWasted: number;
  cleanlinessScore: number;
}

function normalizeRoomForPack(packId: string, rawRoom: string): string {
  if (!rawRoom) return "";
  const prefix = `${packId}.`;
  return rawRoom.startsWith(prefix) ? rawRoom.slice(prefix.length) : rawRoom;
}

/**
 * Scan the studio catalog for unused baked 3D models, unassigned or broken looks,
 * unadorned & unreferenced station rooms, NPCs bound to missing rooms, and ports
 * referencing missing station neighborhood packs.
 */
export function auditCatalogOrphans(catalog: CatalogData | null): CatalogOrphanReport {
  if (!catalog) {
    return {
      items: [],
      unusedModelCount: 0,
      unassignedLookCount: 0,
      emptyRoomCount: 0,
      orphanNpcCount: 0,
      unlinkedPortCount: 0,
      totalOrphans: 0,
      errorCount: 0,
      warningCount: 0,
      totalModelBytesWasted: 0,
      cleanlinessScore: 100,
    };
  }

  const usedModels = new Set<string>();
  for (const lk of catalog.looks) {
    if (lk.model) usedModels.add(lk.model);
  }

  const unitIds = new Set<string>();
  for (const u of catalog.units) {
    if (u.unit_id) unitIds.add(u.unit_id);
  }

  const stationPackIds = new Set<string>();
  const stationRoomSets = new Map<string, Set<string>>();
  const referencedRooms = new Set<string>();

  for (const st of catalog.stations) {
    stationPackIds.add(st.pack_id);
    const rset = new Set<string>();
    for (const r of st.rooms) {
      rset.add(r.id);
    }
    stationRoomSets.set(st.pack_id, rset);
    for (const it of st.items ?? []) {
      const norm = normalizeRoomForPack(st.pack_id, it.room);
      if (rset.has(it.room)) referencedRooms.add(`${st.pack_id}::${it.room}`);
      else if (rset.has(norm)) referencedRooms.add(`${st.pack_id}::${norm}`);
    }
  }

  for (const npc of catalog.npcs) {
    if (!npc.room_pack || !npc.room) continue;
    const rset = stationRoomSets.get(npc.room_pack);
    if (!rset) continue;
    const norm = normalizeRoomForPack(npc.room_pack, npc.room);
    if (rset.has(npc.room)) referencedRooms.add(`${npc.room_pack}::${npc.room}`);
    else if (rset.has(norm)) referencedRooms.add(`${npc.room_pack}::${norm}`);
  }

  for (const p of catalog.ports) {
    const rset = stationRoomSets.get(p.area);
    if (!rset) continue;
    for (const rawRef of Object.values(p.rooms ?? {})) {
      const norm = normalizeRoomForPack(p.area, rawRef);
      if (rset.has(rawRef)) referencedRooms.add(`${p.area}::${rawRef}`);
      else if (rset.has(norm)) referencedRooms.add(`${p.area}::${norm}`);
    }
  }

  const items: CatalogOrphanItem[] = [];
  let unusedModelCount = 0;
  let unassignedLookCount = 0;
  let emptyRoomCount = 0;
  let orphanNpcCount = 0;
  let unlinkedPortCount = 0;
  let totalModelBytesWasted = 0;

  // 1. Unused baked 3D models
  const defaultLookPack = catalog.looks[0]?.id ?? "";
  for (const m of catalog.models) {
    if (!usedModels.has(m.id)) {
      const wasted = Math.max(0, Math.round(m.bytes ?? 0));
      unusedModelCount++;
      totalModelBytesWasted += wasted;
      items.push({
        category: "unused_model",
        severity: "warning",
        entityId: m.id,
        title: m.id,
        packId: defaultLookPack,
        tab: "looks",
        detail: `Baked 3D model '${m.id}' (${m.asset_pack || "unpacked"}) is not bound to any look.`,
        bytesWasted: wasted,
      });
    }
  }

  // 2. Unassigned or broken unit looks
  for (const lk of catalog.looks) {
    if (lk.units.length === 0) {
      unassignedLookCount++;
      items.push({
        category: "unassigned_look",
        severity: "warning",
        entityId: lk.id,
        title: lk.label || lk.id,
        packId: lk.id,
        tab: "looks",
        detail: `Look '${lk.id}' has no bound units.`,
        bytesWasted: 0,
      });
    } else if (unitIds.size > 0 && lk.units.every((uid) => !unitIds.has(uid))) {
      unassignedLookCount++;
      items.push({
        category: "unassigned_look",
        severity: "error",
        entityId: lk.id,
        title: lk.label || lk.id,
        packId: lk.id,
        tab: "looks",
        detail: `Look '${lk.id}' binds only unknown unit(s): ${lk.units.join(", ")}.`,
        bytesWasted: 0,
      });
    }
  }

  // 3. Empty & unadorned station rooms
  for (const st of catalog.stations) {
    for (const rm of st.rooms) {
      const hasDetails = (rm.details?.length ?? 0) > 0;
      const isReferenced = referencedRooms.has(`${st.pack_id}::${rm.id}`);
      if (!hasDetails && !isReferenced) {
        emptyRoomCount++;
        items.push({
          category: "empty_station_room",
          severity: "warning",
          entityId: `${st.pack_id}::${rm.id}`,
          title: `${rm.name || rm.id} (${st.pack_id})`,
          packId: st.pack_id,
          tab: "stations",
          detail: `Room '${rm.id}' has no NPCs, port roles, storefront items, or examine details.`,
          bytesWasted: 0,
        });
      }
    }
  }

  // 4. Orphan NPC room bindings (when station catalog is loaded)
  if (stationPackIds.size > 0) {
    for (const npc of catalog.npcs) {
      if (!npc.room_pack || !npc.room) continue;
      const rset = stationRoomSets.get(npc.room_pack);
      const norm = normalizeRoomForPack(npc.room_pack, npc.room);
      if (!rset || (!rset.has(npc.room) && !rset.has(norm))) {
        orphanNpcCount++;
        items.push({
          category: "orphan_npc",
          severity: "error",
          entityId: `${npc.pack_id}/${npc.entry_id}`,
          title: npc.name || npc.entry_id,
          packId: npc.pack_id,
          tab: "npcs",
          detail: `Character '${npc.entry_id}' points to missing room '${npc.room_pack}::${npc.room}'.`,
          bytesWasted: 0,
        });
      }
    }

    // 5. Unlinked port neighborhood areas
    const lanePackId = resolveLanePackId(catalog);
    for (const p of catalog.ports) {
      if (p.area && !stationPackIds.has(p.area)) {
        unlinkedPortCount++;
        items.push({
          category: "unlinked_port_area",
          severity: "error",
          entityId: p.id,
          title: `${p.venue || p.id} (${p.id})`,
          packId: lanePackId,
          tab: "corridor",
          detail: `Port '${p.id}' targets missing station neighborhood '${p.area}'.`,
          bytesWasted: 0,
        });
      }
    }
  }

  items.sort((a, b) => {
    const sevA = a.severity === "error" ? 0 : 1;
    const sevB = b.severity === "error" ? 0 : 1;
    if (sevA !== sevB) return sevA - sevB;
    if (a.category !== b.category) return a.category < b.category ? -1 : 1;
    return a.entityId < b.entityId ? -1 : a.entityId > b.entityId ? 1 : 0;
  });

  const errorCount = items.filter((it) => it.severity === "error").length;
  const warningCount = items.length - errorCount;
  const cleanlinessScore = Math.max(0, Math.min(100, 100 - errorCount * 15 - warningCount * 4));

  return {
    items,
    unusedModelCount,
    unassignedLookCount,
    emptyRoomCount,
    orphanNpcCount,
    unlinkedPortCount,
    totalOrphans: items.length,
    errorCount,
    warningCount,
    totalModelBytesWasted,
    cleanlinessScore,
  };
}

export interface WorkspaceRefactorSpec {
  findText: string;
  replaceText: string;
  includeKeys?: boolean;
  exactStringOnly?: boolean;
  matchCase?: boolean;
  fileFilter?: string;
}

export interface WorkspaceRefactorFilePreview {
  id: string;
  repoPath: string;
  matchCount: number;
  keyRenamesCount: number;
  valueReplacementsCount: number;
  samplePaths: string[];
  nextDoc: JsonValue;
}

export type WorkspaceRefactorSafetyVerdict = "safe" | "caution" | "blocked";

export interface WorkspaceRefactorPreview {
  findText: string;
  replaceText: string;
  scannedFilesCount: number;
  affectedFilesCount: number;
  totalReplacements: number;
  totalKeyRenames: number;
  totalValueReplacements: number;
  codeBoundBlocked: boolean;
  codeBoundMatches: string[];
  qualityScoreBefore: number;
  qualityScoreAfter: number;
  qualityGradeBefore: WorkspaceQualityGrade;
  qualityGradeAfter: WorkspaceQualityGrade;
  qualityErrorsDelta: number;
  qualityWarningsDelta: number;
  crossPackScoreBefore: number;
  crossPackScoreAfter: number;
  crossPackBrokenBefore: number;
  crossPackBrokenAfter: number;
  crossPackBrokenDelta: number;
  safetyVerdict: WorkspaceRefactorSafetyVerdict;
  affectedFiles: WorkspaceRefactorFilePreview[];
  updatedDocs: Array<{ id: string; nextDoc: JsonValue }>;
  summary: string;
}

const PROTECTED_REFACTOR_VALUE_KEYS = new Set(["digest", "sha256"]);
/** Fields whose words look like entry names and name none: `SITE_KINDS` in mush-atlas, and NPC interfaces. */
const REFACTOR_WORD_LIST_KEYS = new Set(["site_kind", "interfaces"]);
/** What a pack is, and which packs it needs: the file name and the loader hold the same words. */
const PROTECTED_REFACTOR_MANIFEST_KEYS = new Set(["id", "kind", "requires"]);
const PROTECTED_REFACTOR_STRUCTURAL_KEYS = new Set([
  "manifest",
  "entries",
  "kind",
  "def",
  "version",
  "id",
  "digest",
  "sha256",
  "requires",
  "goods",
  "measures",
]);
const MAX_REFACTOR_SAMPLE_PATHS = 8;

function cmpOrdinalSearch(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function replaceStringBySpec(
  input: string,
  findText: string,
  replaceText: string,
  exactStringOnly: boolean,
  matchCase: boolean,
): { next: string; count: number } {
  if (!findText || findText === replaceText) return { next: input, count: 0 };
  if (exactStringOnly) {
    const matched = matchCase
      ? input === findText
      : input.toLowerCase() === findText.toLowerCase();
    return matched ? { next: replaceText, count: 1 } : { next: input, count: 0 };
  }
  if (matchCase) {
    if (!input.includes(findText)) return { next: input, count: 0 };
    const parts = input.split(findText);
    return { next: parts.join(replaceText), count: parts.length - 1 };
  }
  const haystack = input.toLowerCase();
  const needle = findText.toLowerCase();
  let pos = 0;
  let count = 0;
  let out = "";
  while (pos <= input.length) {
    const idx = haystack.indexOf(needle, pos);
    if (idx < 0) {
      out += input.slice(pos);
      break;
    }
    out += input.slice(pos, idx) + replaceText;
    pos = idx + findText.length;
    count += 1;
  }
  return count > 0 ? { next: out, count } : { next: input, count: 0 };
}

function refactorJsonValue(
  node: unknown,
  path: string,
  parentKey: string,
  spec: {
    findText: string;
    replaceText: string;
    includeKeys: boolean;
    exactStringOnly: boolean;
    matchCase: boolean;
  },
  counters: {
    keyRenames: number;
    valueReplacements: number;
    samplePaths: string[];
    changed: Array<[string, string]>;
  },
  depth = 0,
): unknown {
  if (typeof node === "string") {
    if (PROTECTED_REFACTOR_VALUE_KEYS.has(parentKey)) return node;
    const res = replaceStringBySpec(
      node,
      spec.findText,
      spec.replaceText,
      spec.exactStringOnly,
      spec.matchCase,
    );
    if (res.count > 0) {
      counters.valueReplacements += res.count;
      if (!REFACTOR_WORD_LIST_KEYS.has(parentKey)) counters.changed.push([node, res.next]);
      if (counters.samplePaths.length < MAX_REFACTOR_SAMPLE_PATHS) {
        counters.samplePaths.push(path);
      }
    }
    return res.next;
  }
  if (Array.isArray(node)) {
    return node.map((item, idx) =>
      refactorJsonValue(item, `${path}[${idx}]`, parentKey, spec, counters, depth + 1),
    );
  }
  if (node && typeof node === "object") {
    const rec = node as Record<string, unknown>;
    const sortedKeys = Object.keys(rec).sort(cmpOrdinalSearch);
    const existingSet = new Set(sortedKeys);
    const keyMap = new Map<string, string>();
    const usedNewKeys = new Set<string>();
    const canRenameKeysHere =
      spec.includeKeys && (path === "$.entries" || path.startsWith("$.entries."));

    for (const k of sortedKeys) {
      if (canRenameKeysHere && !PROTECTED_REFACTOR_STRUCTURAL_KEYS.has(k)) {
        const kr = replaceStringBySpec(
          k,
          spec.findText,
          spec.replaceText,
          spec.exactStringOnly,
          spec.matchCase,
        );
        if (
          kr.count > 0 &&
          kr.next !== k &&
          !existingSet.has(kr.next) &&
          !usedNewKeys.has(kr.next)
        ) {
          keyMap.set(k, kr.next);
          usedNewKeys.add(kr.next);
          counters.keyRenames += kr.count;
          if (counters.samplePaths.length < MAX_REFACTOR_SAMPLE_PATHS) {
            counters.samplePaths.push(`${path}.${k} -> ${kr.next}`);
          }
          continue;
        }
      }
      keyMap.set(k, k);
      usedNewKeys.add(k);
    }

    const out: Record<string, unknown> = {};
    for (const k of sortedKeys) {
      const nextKey = keyMap.get(k) ?? k;
      const fixed =
        (path === "$.manifest" && PROTECTED_REFACTOR_MANIFEST_KEYS.has(k)) ||
        (depth === 2 && path.startsWith("$.entries.") && k === "kind");
      out[nextKey] = fixed
        ? rec[k]
        : refactorJsonValue(rec[k], `${path}.${nextKey}`, nextKey, spec, counters, depth + 1);
    }
    return out;
  }
  return node;
}

const NAMES_AN_ENTRY = new RegExp(`^(${ATLAS_ENTRY_KINDS.join("|")})\\.\\S+$`);
/** The entries that the catalog lists, or that a pack in it is named after. The rest are known from staged packs only. */
const CATALOG_LISTS_ENTRY = /^(room|item|npc|region|neighborhood)\./;

/**
 * Whether a text names a pack, or an entry of one, that the staged files or the catalog hold:
 * `<pack>`, `<pack>.<entry>` or `<entry>`, as `Run::resolve` in mush-atlas `validate.rs` reads it.
 */
function packReferenceResolver(
  files: ReadonlyArray<CrossPackOverlayFileInput>,
  baseCatalog: CatalogData | null,
): (ref: string) => boolean {
  const { catalog } = buildEffectiveWorkspaceCatalog(files, baseCatalog);
  const entriesOf = new Map<string, Set<string>>();
  const add = (packId: string, ids: string[]): void => {
    const known = entriesOf.get(packId) ?? new Set();
    for (const id of ids) known.add(id);
    entriesOf.set(packId, known);
  };
  for (const p of catalog.packs) {
    // A region pack names its region after itself: `tacsim.mars_canyon` holds `region.mars_canyon`.
    add(p.id, p.kind === "region" ? [`region.${p.id.slice(p.id.indexOf(".") + 1)}`] : []);
  }
  for (const s of catalog.stations) {
    add(s.pack_id, [...s.rooms, ...(s.items ?? [])].map((e) => e.id));
  }
  for (const n of catalog.npcs) {
    add(n.pack_id, [n.entry_id]);
    // A port names its people by the station they stand in.
    if (n.room_pack) add(n.room_pack, [n.entry_id]);
  }
  for (const f of files) {
    const entries = (f.currentDoc as { entries?: JsonValue } | null)?.entries;
    add(f.id, entries && typeof entries === "object" ? Object.keys(entries) : []);
  }
  const all = new Set([...entriesOf.values()].flatMap((ids) => [...ids]));
  return (ref) => {
    if (entriesOf.has(ref) || all.has(ref)) return true;
    for (const [packId, ids] of entriesOf) {
      if (ref.startsWith(`${packId}.`) && ids.has(ref.slice(packId.length + 1))) return true;
    }
    return false;
  };
}

function refactorVerdictLabel(verdict: WorkspaceRefactorSafetyVerdict): string {
  switch (verdict) {
    case "safe":
      return "Safe";
    case "caution":
      return "Caution";
    case "blocked":
      return "Blocked";
  }
}

/** Why a refactor cannot be applied, in plain words. Empty when it can. */
export function refactorBlockedReasons(preview: WorkspaceRefactorPreview): string[] {
  const reasons: string[] = [];
  if (preview.codeBoundBlocked) {
    reasons.push(`matches code-bound Rust IDs (${preview.codeBoundMatches.join(", ")})`);
  }
  if (preview.qualityErrorsDelta > 0) {
    reasons.push(`adds ${preview.qualityErrorsDelta} error(s) to the staged packs`);
  }
  if (preview.crossPackBrokenDelta > 0) {
    reasons.push(`breaks ${preview.crossPackBrokenDelta} reference(s) between packs`);
  }
  return reasons;
}

/**
 * Preview a cross-pack find-and-replace refactor across staged Workspace packs,
 * running Code-Bound protection, the 31-Domain Quality Rollup, and the Cross-Pack
 * Staged Reference Auditor before any mutation is committed (Engine #110).
 */
export function previewWorkspaceFindReplace(
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "baselineDoc" | "currentDoc">>,
  spec: WorkspaceRefactorSpec,
  catalog: CatalogData | null = null,
): WorkspaceRefactorPreview {
  const findText = spec.findText ?? "";
  const replaceText = spec.replaceText ?? "";
  const includeKeys = spec.includeKeys !== false;
  const exactStringOnly = spec.exactStringOnly === true;
  const matchCase = spec.matchCase !== false;
  const filterLow = (spec.fileFilter ?? "").trim().toLowerCase();

  const sortedFiles = [...stagedFiles].sort((a, b) => cmpOrdinalSearch(a.id, b.id));
  const rollupBefore = analyzeWorkspaceQualityRollup(sortedFiles, catalog);
  const crossBefore = auditWorkspaceCrossPackRefs(sortedFiles, catalog);

  if (!findText || findText === replaceText) {
    return {
      findText,
      replaceText,
      scannedFilesCount: sortedFiles.length,
      affectedFilesCount: 0,
      totalReplacements: 0,
      totalKeyRenames: 0,
      totalValueReplacements: 0,
      codeBoundBlocked: false,
      codeBoundMatches: [],
      qualityScoreBefore: rollupBefore.overallScore,
      qualityScoreAfter: rollupBefore.overallScore,
      qualityGradeBefore: rollupBefore.overallGrade,
      qualityGradeAfter: rollupBefore.overallGrade,
      qualityErrorsDelta: 0,
      qualityWarningsDelta: 0,
      crossPackScoreBefore: crossBefore.consistencyScore,
      crossPackScoreAfter: crossBefore.consistencyScore,
      crossPackBrokenBefore: crossBefore.brokenLinksCount,
      crossPackBrokenAfter: crossBefore.brokenLinksCount,
      crossPackBrokenDelta: 0,
      safetyVerdict: "safe",
      affectedFiles: [],
      updatedDocs: [],
      summary: `No matches for '${findText}' across ${sortedFiles.length} staged file(s).`,
    };
  }

  const codeBoundMatches: string[] = [];
  if (catalog?.npcs) {
    for (const npc of catalog.npcs) {
      if (!npc.code_bound) continue;
      const check = replaceStringBySpec(
        npc.entry_id,
        findText,
        replaceText,
        exactStringOnly,
        matchCase,
      );
      if (check.count > 0) codeBoundMatches.push(npc.entry_id);
    }
    codeBoundMatches.sort(cmpOrdinalSearch);
  }

  let scannedFilesCount = 0;
  let totalKeyRenames = 0;
  let totalValueReplacements = 0;
  const affectedFiles: WorkspaceRefactorFilePreview[] = [];
  const changed: Array<[string, string]> = [];
  const nextDocById = new Map<string, JsonValue>();

  for (const f of sortedFiles) {
    if (
      filterLow &&
      !f.id.toLowerCase().includes(filterLow) &&
      !f.repoPath.toLowerCase().includes(filterLow)
    ) {
      continue;
    }
    scannedFilesCount += 1;
    const counters = { keyRenames: 0, valueReplacements: 0, samplePaths: [] as string[], changed };
    const nextDoc = refactorJsonValue(
      f.currentDoc,
      "$",
      "",
      { findText, replaceText, includeKeys, exactStringOnly, matchCase },
      counters,
    ) as JsonValue;
    const matchCount = counters.keyRenames + counters.valueReplacements;
    if (matchCount > 0) {
      totalKeyRenames += counters.keyRenames;
      totalValueReplacements += counters.valueReplacements;
      affectedFiles.push({
        id: f.id,
        repoPath: f.repoPath,
        matchCount,
        keyRenamesCount: counters.keyRenames,
        valueReplacementsCount: counters.valueReplacements,
        samplePaths: counters.samplePaths,
        nextDoc,
      });
      nextDocById.set(f.id, nextDoc);
    }
  }

  const totalReplacements = totalKeyRenames + totalValueReplacements;
  const simulatedStaged = sortedFiles.map((f) => {
    const nd = nextDocById.get(f.id);
    return nd !== undefined ? { ...f, currentDoc: nd } : f;
  });

  const rollupAfter =
    totalReplacements > 0 ? analyzeWorkspaceQualityRollup(simulatedStaged, catalog) : rollupBefore;
  const crossAfter =
    totalReplacements > 0 ? auditWorkspaceCrossPackRefs(simulatedStaged, catalog) : crossBefore;

  const qualityErrorsDelta = rollupAfter.totalErrors - rollupBefore.totalErrors;
  const qualityWarningsDelta = rollupAfter.totalWarnings - rollupBefore.totalWarnings;
  // The audit above reads casts, quests, relays and industry. This reads every changed reference.
  const namedBefore = packReferenceResolver(sortedFiles, catalog);
  const namedAfter = packReferenceResolver(simulatedStaged, catalog);
  const lostRefs = changed.filter(
    ([was, now]) => (NAMES_AN_ENTRY.test(was) || namedBefore(was)) && !namedAfter(now),
  );
  // A name of a kind that the catalog does not list can be in a pack that is not staged, as the old one was.
  const unknownRefs = lostRefs.filter(
    ([was, now]) => !namedBefore(was) && NAMES_AN_ENTRY.test(now) && !CATALOG_LISTS_ENTRY.test(now),
  );
  const crossPackBrokenDelta = Math.max(
    crossAfter.brokenLinksCount - crossBefore.brokenLinksCount,
    lostRefs.length - unknownRefs.length,
  );
  const codeBoundBlocked = codeBoundMatches.length > 0 && totalReplacements > 0;

  const safetyVerdict: WorkspaceRefactorSafetyVerdict =
    codeBoundBlocked || qualityErrorsDelta > 0 || crossPackBrokenDelta > 0
      ? "blocked"
      : rollupAfter.overallScore < rollupBefore.overallScore ||
          qualityWarningsDelta > 0 ||
          unknownRefs.length > 0 ||
          crossAfter.consistencyScore < crossBefore.consistencyScore
        ? "caution"
        : "safe";
  const unknownNote =
    unknownRefs.length > 0
      ? ` Not checked, because no staged pack holds it: ${[...new Set(unknownRefs.map(([, now]) => now))].join(", ")}.`
      : "";

  const updatedDocs = affectedFiles.map((af) => ({ id: af.id, nextDoc: af.nextDoc }));
  const summary =
    totalReplacements === 0
      ? `No matches for '${findText}' across ${scannedFilesCount} staged file(s).`
      : `Refactor '${findText}' -> '${replaceText}': ${totalReplacements} replacement(s) in ${affectedFiles.length} file(s) · Verdict ${refactorVerdictLabel(safetyVerdict)} (Quality ${rollupBefore.overallGrade} ${rollupBefore.overallScore}% -> ${rollupAfter.overallGrade} ${rollupAfter.overallScore}%, Refs ${crossBefore.consistencyScore}% -> ${crossAfter.consistencyScore}%).${unknownNote}`;

  return {
    findText,
    replaceText,
    scannedFilesCount,
    affectedFilesCount: affectedFiles.length,
    totalReplacements,
    totalKeyRenames,
    totalValueReplacements,
    codeBoundBlocked,
    codeBoundMatches,
    qualityScoreBefore: rollupBefore.overallScore,
    qualityScoreAfter: rollupAfter.overallScore,
    qualityGradeBefore: rollupBefore.overallGrade,
    qualityGradeAfter: rollupAfter.overallGrade,
    qualityErrorsDelta,
    qualityWarningsDelta,
    crossPackScoreBefore: crossBefore.consistencyScore,
    crossPackScoreAfter: crossAfter.consistencyScore,
    crossPackBrokenBefore: crossBefore.brokenLinksCount,
    crossPackBrokenAfter: crossBefore.brokenLinksCount + crossPackBrokenDelta,
    crossPackBrokenDelta,
    safetyVerdict,
    affectedFiles,
    updatedDocs,
    summary,
  };
}
