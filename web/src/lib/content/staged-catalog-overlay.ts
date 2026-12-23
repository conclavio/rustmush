// Live Staged-Catalog Overlay & Cross-Pack Staged Reference Consistency Auditor
// + 1-Click Auto-Sync (Content Studio PR 223 — Engine #105).
// Projects all staged multi-pack edits (stations, cast/charters, goods, units,
// corridor ports) onto the live server catalog so cross-file links are audited
// against in-flight changes rather than stale baseline snapshots.
import type { JsonValue } from "../proto";
import {
  emptyCatalog,
  type CatalogData,
  type GoodCatalogEntry,
  type LorePoolCatalogEntry,
  type NpcCatalogEntry,
  type PortCatalogEntry,
  type RoomCatalogEntry,
  type StationCatalogEntry,
  type UnitCatalogEntry,
} from "./store";
import { unitCatalogRow } from "./unit-ship-editor";
import type { StagedWorkspaceFile } from "./workspace-pr";
import {
  detectWorkspacePackDomain,
  type WorkspaceQualityGrade,
} from "./workspace-quality-rollup";

export type CrossPackOverlayFileInput = Pick<
  StagedWorkspaceFile,
  "id" | "repoPath" | "baselineDoc" | "currentDoc"
>;

export interface StagedCatalogOverlaySummary {
  overlaidStationCount: number;
  overlaidRoomCount: number;
  overlaidNpcCount: number;
  overlaidLorePoolCount: number;
  overlaidGoodCount: number;
  overlaidUnitCount: number;
  overlaidPortCount: number;
  removedRoomRefs: string[];
  renamedRoomMap: Record<string, string>;
  removedGoodIds: string[];
  renamedGoodMap: Record<string, string>;
  removedNpcRefs: string[];
  renamedNpcMap: Record<string, string>;
}

export interface EffectiveWorkspaceCatalogResult {
  catalog: CatalogData;
  summary: StagedCatalogOverlaySummary;
}

export type WorkspaceCrossPackFindingCode =
  | "CAST_NPC_BROKEN_STATION"
  | "CAST_NPC_BROKEN_ROOM"
  | "QUEST_GIVER_MISSING_NPC"
  | "QUEST_CHECKPOINT_BROKEN_STATION"
  | "QUEST_CHECKPOINT_BROKEN_ROOM"
  | "RELAY_PLACE_BROKEN_ROOM"
  | "RELAY_COVERAGE_BROKEN_ROOM"
  | "INDUSTRY_UNKNOWN_GOOD"
  | "SPACE_FIT_UNKNOWN_UNIT"
  | "HULL_LAYUP_UNKNOWN_UNIT";

export interface WorkspaceCrossPackFinding {
  code: WorkspaceCrossPackFindingCode;
  severity: "error" | "warning";
  sourceFileId: string;
  sourceEntryId: string;
  targetRef: string;
  causedByStagedEdit: boolean;
  /** True only when the staged edits tell where the target went: then the sync may rewire it. */
  autoSyncable: boolean;
  suggestedTarget: string;
  /** Targets that the author can choose from when no rename is known. */
  candidates: string[];
  message: string;
}

/** What the author chose for findings with candidates, by `crossPackFindingKey`. */
export type CrossPackChoices = Readonly<Record<string, string>>;

export function crossPackFindingKey(
  f: Pick<WorkspaceCrossPackFinding, "sourceFileId" | "sourceEntryId" | "targetRef">,
): string {
  return `${f.sourceFileId}|${f.sourceEntryId}|${f.targetRef}`;
}

export interface WorkspaceCrossPackAuditReport {
  overlaySummary: StagedCatalogOverlaySummary;
  totalLinksChecked: number;
  brokenLinksCount: number;
  causedByStagedEditCount: number;
  autoSyncableCount: number;
  consistencyScore: number;
  grade: WorkspaceQualityGrade;
  clean: boolean;
  findings: WorkspaceCrossPackFinding[];
  summary: string;
}

export interface WorkspaceCrossPackSyncResult {
  synced: boolean;
  syncedFilesCount: number;
  linksRepaired: number;
  npcRoomsSynced: number;
  questRefsSynced: number;
  relayRefsSynced: number;
  goodRefsSynced: number;
  updatedDocs: Array<{ id: string; nextDoc: JsonValue }>;
  reportBefore: WorkspaceCrossPackAuditReport;
  reportAfter: WorkspaceCrossPackAuditReport;
  summary: string;
}

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isObj(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function gradeForScore(score: number): WorkspaceQualityGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function readManifestId(doc: unknown, fallbackId: string): string {
  if (!isObj(doc)) return fallbackId;
  const manifest = doc.manifest;
  if (isObj(manifest) && typeof manifest.id === "string" && manifest.id.trim()) {
    return manifest.id.trim();
  }
  return fallbackId;
}

function readManifestVersion(doc: unknown): number {
  if (!isObj(doc)) return 1;
  const manifest = doc.manifest;
  if (
    isObj(manifest) &&
    typeof manifest.version === "number" &&
    Number.isInteger(manifest.version) &&
    manifest.version >= 1
  ) {
    return manifest.version;
  }
  return 1;
}

function extractRoomsFromStationDoc(doc: unknown): RoomCatalogEntry[] {
  if (!isObj(doc) || !isObj(doc.entries)) return [];
  const entries = doc.entries;
  const rooms: RoomCatalogEntry[] = [];
  for (const key of Object.keys(entries).sort(cmpOrdinal)) {
    const entry = entries[key];
    if (!isObj(entry) || entry.kind !== "room" || !isObj(entry.def)) continue;
    const def = entry.def;
    const name = typeof def.name === "string" && def.name.trim() ? def.name.trim() : key;
    const zone = typeof def.zone === "string" && def.zone.trim() ? def.zone.trim() : "public";
    const access = typeof def.access === "string" ? def.access.trim() : "";
    const tags = Array.isArray(def.tags)
      ? def.tags.filter((t): t is string => typeof t === "string" && t.trim().length > 0)
      : [];
    const details = isObj(def.details) ? Object.keys(def.details).sort(cmpOrdinal) : [];
    rooms.push({ id: key, name, zone, access, tags, details });
  }
  return rooms;
}

function extractRoomPrefix(roomId: string): string {
  const match = /^room\.([a-z]+\d+)_/i.exec(roomId.trim());
  return match ? match[1]!.toLowerCase() : "";
}

function onlyOne<T>(items: readonly T[]): T | undefined {
  return items.length === 1 ? items[0] : undefined;
}

/** Entry id and name of every NPC in a cast text. */
function extractNpcNames(doc: unknown): Map<string, string> {
  const names = new Map<string, string>();
  if (!isObj(doc) || !isObj(doc.entries)) return names;
  for (const key of Object.keys(doc.entries).sort(cmpOrdinal)) {
    const raw = doc.entries[key];
    if (!isObj(raw) || raw.kind !== "npc" || !isObj(raw.def)) continue;
    names.set(key, typeof raw.def.name === "string" ? raw.def.name.trim().toLowerCase() : "");
  }
  return names;
}

/**
 * Where broken room and NPC references may go. A rename that the staged edits show is the only
 * target taken without a question: any other room or NPC is the author's choice.
 */
function crossPackTargets(catalog: CatalogData, overlay: StagedCatalogOverlaySummary) {
  const roomsByPack = new Map<string, Set<string>>();
  for (const st of catalog.stations) {
    if (st.pack_id) roomsByPack.set(st.pack_id, new Set(st.rooms.map((r) => r.id)));
  }
  const npcIds = new Set<string>(catalog.npcs.map((n) => n.entry_id));
  return {
    roomsByPack,
    npcIds,
    renamedRoom(packId: string, roomId: string): string {
      const renamed = overlay.renamedRoomMap[`${packId}::${roomId}`];
      return renamed && roomsByPack.get(packId)?.has(renamed) ? `${packId}::${renamed}` : "";
    },
    /** The rooms of the station. An unknown station has none: its own name must be mended first. */
    roomCandidates(packId: string): string[] {
      return [...(roomsByPack.get(packId) ?? [])].sort(cmpOrdinal).map((r) => `${packId}::${r}`);
    },
    renamedNpc(npcId: string): string {
      const renamed = overlay.renamedNpcMap[npcId];
      return renamed && npcIds.has(renamed) ? renamed : "";
    },
    npcCandidates(npcPack: string): string[] {
      return catalog.npcs
        .filter((n) => n.room_pack === npcPack || n.pack_id === npcPack)
        .map((n) => n.entry_id)
        .sort(cmpOrdinal);
    },
  };
}

function splitRoomTarget(target: string): { pack: string; room: string } {
  const at = target.indexOf("::");
  return { pack: target.slice(0, at), room: target.slice(at + 2) };
}

function cloneCatalogBase(base: CatalogData | null): CatalogData {
  if (!base) return emptyCatalog();
  return {
    ports: base.ports.map((p) => ({
      ...p,
      rooms: { ...p.rooms },
      orgs: [...p.orgs],
      vendors: [...p.vendors],
    })),
    stations: base.stations.map((s) => ({
      ...s,
      rooms: s.rooms.map((r) => ({ ...r, tags: [...r.tags], details: [...r.details] })),
    })),
    goods: base.goods.map((g) => ({ ...g, measures: { ...g.measures } })),
    units: base.units.map((u) => ({ ...u })),
    npcs: (base.npcs ?? []).map((n) => ({
      ...n,
      interfaces: [...(n.interfaces ?? [])],
      command_refs: [...(n.command_refs ?? [])],
      tags: [...(n.tags ?? [])],
      code_bindings: [...(n.code_bindings ?? [])],
    })),
    lore_pools: base.lore_pools.map((lp) => ({ ...lp })),
    packs: base.packs.map((pk) => ({ ...pk })),
    interfaces: [...base.interfaces],
    command_refs: [...base.command_refs],
    space_clusters: base.space_clusters.map((sc) => ({ ...sc })),
    looks: base.looks ? base.looks.map((l) => ({ ...l, units: [...l.units] })) : [],
    models: base.models ? base.models.map((m) => ({ ...m })) : [],
    outer_bodies: base.outer_bodies ? [...base.outer_bodies] : [],
    audit: base.audit,
  };
}

/**
 * The units that a hull recipe may name: the server's, with the staged packs laid over them. Empty while
 * the server's units are not known, because then nobody can say that a hull has no unit.
 */
export function hullUnitsCatalog(
  stagedFiles: ReadonlyArray<CrossPackOverlayFileInput>,
  catalog: CatalogData | null,
): UnitCatalogEntry[] {
  if (!catalog || catalog.units.length === 0) return [];
  return buildEffectiveWorkspaceCatalog(stagedFiles, catalog).catalog.units;
}

/**
 * Project all staged workspace files onto the base catalog so cross-pack audits
 * reflect newly added, edited, renamed, and deleted rooms, NPCs, lore pools,
 * goods, units, and corridor ports in the current PR workspace.
 */
export function buildEffectiveWorkspaceCatalog(
  stagedFiles: ReadonlyArray<CrossPackOverlayFileInput>,
  baseCatalog: CatalogData | null = null,
): EffectiveWorkspaceCatalogResult {
  const catalog = cloneCatalogBase(baseCatalog);
  const sorted = [...stagedFiles].sort((a, b) => cmpOrdinal(a.id, b.id));

  let overlaidStationCount = 0;
  let overlaidRoomCount = 0;
  let overlaidNpcCount = 0;
  let overlaidLorePoolCount = 0;
  let overlaidGoodCount = 0;
  let overlaidUnitCount = 0;
  let overlaidPortCount = 0;

  const removedRoomSet = new Set<string>();
  const renamedRoomMap: Record<string, string> = {};
  const removedGoodSet = new Set<string>();
  const renamedGoodMap: Record<string, string> = {};
  const removedNpcSet = new Set<string>();
  const renamedNpcMap: Record<string, string> = {};

  for (const f of sorted) {
    const domain = detectWorkspacePackDomain(f.currentDoc, f.repoPath);
    const packId = readManifestId(f.currentDoc, f.id);

    if (domain === "station") {
      const curRooms = extractRoomsFromStationDoc(f.currentDoc);
      const entry: StationCatalogEntry = {
        pack_id: packId,
        repo_path: f.repoPath,
        version: readManifestVersion(f.currentDoc),
        latched_version: null,
        rooms: curRooms,
      };
      const idx = catalog.stations.findIndex((s) => s.pack_id === packId);
      if (idx >= 0) catalog.stations[idx] = entry;
      else catalog.stations.push(entry);
      overlaidStationCount += 1;
      overlaidRoomCount += curRooms.length;

      if (f.baselineDoc) {
        const baseRooms = extractRoomsFromStationDoc(f.baselineDoc);
        const curIds = new Set(curRooms.map((r) => r.id));
        const baseIds = new Set(baseRooms.map((r) => r.id));
        const addedRooms = curRooms.filter((r) => !baseIds.has(r.id));

        for (const br of baseRooms) {
          if (curIds.has(br.id)) continue;
          const refKey = `${packId}::${br.id}`;
          removedRoomSet.add(refKey);
          const baseNameLower = br.name.trim().toLowerCase();
          const basePrefix = extractRoomPrefix(br.id);
          // Two rooms that fit alike tell nothing.
          const byName = onlyOne(
            addedRooms.filter((ar) => ar.name.trim().toLowerCase() === baseNameLower),
          );
          const byPrefix =
            !byName && basePrefix
              ? onlyOne(addedRooms.filter((ar) => extractRoomPrefix(ar.id) === basePrefix))
              : undefined;
          const matched = byName ?? byPrefix;
          if (matched) {
            renamedRoomMap[refKey] = matched.id;
          }
        }
      }
    } else if (domain === "cast" || domain === "charter") {
      if (isObj(f.currentDoc) && isObj(f.currentDoc.entries)) {
        catalog.npcs = catalog.npcs.filter((n) => n.pack_id !== packId);
        catalog.lore_pools = catalog.lore_pools.filter((lp) => lp.pack_id !== packId);

        const curNpcs = extractNpcNames(f.currentDoc);
        const baseNpcs = extractNpcNames(f.baselineDoc);
        for (const [baseId, baseName] of baseNpcs) {
          if (curNpcs.has(baseId)) continue;
          removedNpcSet.add(baseId);
          const matched = onlyOne(
            [...curNpcs].filter(([id, name]) => name && name === baseName && !baseNpcs.has(id)),
          );
          if (matched) renamedNpcMap[baseId] = matched[0];
        }

        const entries = f.currentDoc.entries;
        const defaultRoomPack = packId.startsWith("tacsim.cast.")
          ? `neighborhood.${packId.slice("tacsim.cast.".length)}`
          : packId;

        for (const key of Object.keys(entries).sort(cmpOrdinal)) {
          const raw = entries[key];
          if (!isObj(raw) || !isObj(raw.def)) continue;
          if (raw.kind === "npc") {
            const def = raw.def;
            const profile = isObj(def.profile) ? def.profile : {};
            const npcEntry: NpcCatalogEntry = {
              pack_id: packId,
              entry_id: key,
              name: typeof def.name === "string" && def.name.trim() ? def.name.trim() : key,
              room_pack:
                typeof def.room_pack === "string" && def.room_pack.trim()
                  ? def.room_pack.trim()
                  : defaultRoomPack,
              room: typeof def.room === "string" ? def.room.trim() : "",
              tier: typeof def.tier === "string" ? def.tier : "minor",
              role: domain === "charter" ? "crew" : "station",
              interfaces: Array.isArray(profile.interfaces)
                ? profile.interfaces.filter((x): x is string => typeof x === "string")
                : [],
              command_refs: Array.isArray(profile.command_refs)
                ? profile.command_refs.filter((x): x is string => typeof x === "string")
                : [],
              tags: Array.isArray(def.tags)
                ? def.tags.filter((x): x is string => typeof x === "string")
                : [],
              quest_count: 0,
              code_bound: false,
              code_bindings: [],
              latched: false,
            };
            catalog.npcs.push(npcEntry);
            overlaidNpcCount += 1;
          } else if (raw.kind === "lore") {
            const def = raw.def;
            const tag =
              typeof def.tag === "string" && def.tag.trim()
                ? def.tag.trim()
                : key.startsWith("lore.")
                  ? key.slice(5)
                  : key;
            const lpEntry: LorePoolCatalogEntry = {
              pack_id: packId,
              entry_id: key,
              tag,
              entry_count: Array.isArray(def.entries) ? def.entries.length : 0,
            };
            catalog.lore_pools.push(lpEntry);
            overlaidLorePoolCount += 1;
          }
        }
      }
    } else if (domain === "goods") {
      if (isObj(f.currentDoc) && Array.isArray(f.currentDoc.goods)) {
        const curGoodsMap = new Map<string, GoodCatalogEntry>();
        for (const raw of f.currentDoc.goods) {
          if (!isObj(raw) || typeof raw.id !== "string" || !raw.id.trim()) continue;
          const gid = raw.id.trim();
          const entry: GoodCatalogEntry = {
            id: gid,
            label: typeof raw.label === "string" && raw.label.trim() ? raw.label.trim() : gid,
            family: typeof raw.family === "string" ? raw.family : null,
            class: typeof raw.class === "string" ? raw.class : "raw",
            ledger_unit: typeof raw.ledger_unit === "string" ? raw.ledger_unit : "t",
            quote_unit: typeof raw.quote_unit === "string" ? raw.quote_unit : "t",
            stowage: typeof raw.stowage === "string" ? raw.stowage : "stow.bulk",
            measures: {},
            reference_major: typeof raw.reference_major === "number" ? raw.reference_major : 100,
          };
          curGoodsMap.set(gid, entry);
        }

        const baseGoodLabels = new Map<string, string>();
        if (isObj(f.baselineDoc) && Array.isArray(f.baselineDoc.goods)) {
          for (const raw of f.baselineDoc.goods) {
            if (!isObj(raw) || typeof raw.id !== "string" || !raw.id.trim()) continue;
            const gid = raw.id.trim();
            baseGoodLabels.set(
              gid,
              typeof raw.label === "string" && raw.label.trim() ? raw.label.trim() : gid,
            );
          }
        }

        const addedGoods: GoodCatalogEntry[] = [];
        for (const [gid, entry] of curGoodsMap.entries()) {
          if (baseGoodLabels.size > 0 && !baseGoodLabels.has(gid)) {
            addedGoods.push(entry);
          }
        }
        addedGoods.sort((a, b) => cmpOrdinal(a.id, b.id));

        for (const [baseId, baseLabel] of Array.from(baseGoodLabels.entries()).sort((a, b) =>
          cmpOrdinal(a[0], b[0]),
        )) {
          if (curGoodsMap.has(baseId)) continue;
          removedGoodSet.add(baseId);
          catalog.goods = catalog.goods.filter((g) => g.id !== baseId);
          const labelLower = baseLabel.toLowerCase();
          const matched = addedGoods.find((ag) => ag.label.toLowerCase() === labelLower);
          if (matched) {
            renamedGoodMap[baseId] = matched.id;
          }
        }

        for (const gid of Array.from(curGoodsMap.keys()).sort(cmpOrdinal)) {
          const entry = curGoodsMap.get(gid)!;
          const idx = catalog.goods.findIndex((g) => g.id === gid);
          if (idx >= 0) catalog.goods[idx] = entry;
          else catalog.goods.push(entry);
          overlaidGoodCount += 1;
        }
      }
    } else if (domain === "unit") {
      if (isObj(f.currentDoc) && isObj(f.currentDoc.entries)) {
        const curUnitIds = new Set<string>();
        const entries = f.currentDoc.entries;
        for (const key of Object.keys(entries).sort(cmpOrdinal)) {
          const raw = entries[key];
          if (!isObj(raw) || raw.kind !== "unit" || !isObj(raw.def)) continue;
          curUnitIds.add(key);
          const entry = unitCatalogRow(packId, f.repoPath, key, raw.def as JsonValue);
          if (!entry) continue;
          const idx = catalog.units.findIndex((u) => u.unit_id === key);
          if (idx >= 0) catalog.units[idx] = entry;
          else catalog.units.push(entry);
          overlaidUnitCount += 1;
        }
        if (isObj(f.baselineDoc) && isObj(f.baselineDoc.entries)) {
          for (const key of Object.keys(f.baselineDoc.entries)) {
            const raw = f.baselineDoc.entries[key];
            if (isObj(raw) && raw.kind === "unit" && !curUnitIds.has(key)) {
              catalog.units = catalog.units.filter((u) => u.unit_id !== key);
            }
          }
        }
      }
    } else if (domain === "corridor") {
      if (isObj(f.currentDoc) && isObj(f.currentDoc.entries)) {
        const curPortIds = new Set<string>();
        const entries = f.currentDoc.entries;
        for (const key of Object.keys(entries).sort(cmpOrdinal)) {
          const raw = entries[key];
          if (!isObj(raw) || raw.kind !== "port" || !isObj(raw.def)) continue;
          curPortIds.add(key);
          const def = raw.def;
          const rooms: Record<string, string> = {};
          if (isObj(def.rooms)) {
            for (const [rk, rv] of Object.entries(def.rooms)) {
              if (typeof rv === "string") rooms[rk] = rv;
            }
          }
          const entry: PortCatalogEntry = {
            id: key,
            venue: typeof def.venue === "string" ? def.venue : key,
            location: typeof def.location === "string" ? def.location : key,
            area: typeof def.area === "string" ? def.area : "",
            rooms,
            orgs: [],
            vendors: [],
          };
          const idx = catalog.ports.findIndex((p) => p.id === key);
          if (idx >= 0) catalog.ports[idx] = entry;
          else catalog.ports.push(entry);
          overlaidPortCount += 1;
        }
        if (isObj(f.baselineDoc) && isObj(f.baselineDoc.entries)) {
          for (const key of Object.keys(f.baselineDoc.entries)) {
            const raw = f.baselineDoc.entries[key];
            if (isObj(raw) && raw.kind === "port" && !curPortIds.has(key)) {
              catalog.ports = catalog.ports.filter((p) => p.id !== key);
            }
          }
        }
      }
    }
  }

  return {
    catalog,
    summary: {
      overlaidStationCount,
      overlaidRoomCount,
      overlaidNpcCount,
      overlaidLorePoolCount,
      overlaidGoodCount,
      overlaidUnitCount,
      overlaidPortCount,
      removedRoomRefs: Array.from(removedRoomSet).sort(cmpOrdinal),
      renamedRoomMap,
      removedGoodIds: Array.from(removedGoodSet).sort(cmpOrdinal),
      renamedGoodMap,
      removedNpcRefs: Array.from(removedNpcSet).sort(cmpOrdinal),
      renamedNpcMap,
    },
  };
}

/**
 * Audit all staged workspace packs for cross-file reference consistency against
 * the live overlaid catalog (catching both broken links caused by room/good
 * renames/deletions in this PR and validating links to newly staged packs).
 */
export function auditWorkspaceCrossPackRefs(
  stagedFiles: ReadonlyArray<CrossPackOverlayFileInput>,
  baseCatalog: CatalogData | null = null,
): WorkspaceCrossPackAuditReport {
  const { catalog, summary: overlaySummary } = buildEffectiveWorkspaceCatalog(
    stagedFiles,
    baseCatalog,
  );
  const removedRoomSet = new Set(overlaySummary.removedRoomRefs);
  const removedGoodSet = new Set(overlaySummary.removedGoodIds);
  const removedNpcSet = new Set(overlaySummary.removedNpcRefs);

  const targets = crossPackTargets(catalog, overlaySummary);
  const stationRoomSetByPack = targets.roomsByPack;
  const allNpcIds = targets.npcIds;
  const knownGoodIds = new Set<string>(catalog.goods.map((g) => g.id));
  const knownUnitIds = new Set<string>(catalog.units.map((u) => u.unit_id));

  const roomOutcome = (packId: string, brokenRoomId: string) => {
    const renamed = targets.renamedRoom(packId, brokenRoomId);
    return {
      autoSyncable: renamed !== "",
      suggestedTarget: renamed,
      candidates: renamed ? [] : targets.roomCandidates(packId),
    };
  };

  let totalLinksChecked = 0;
  const findings: WorkspaceCrossPackFinding[] = [];
  const sorted = [...stagedFiles].sort((a, b) => cmpOrdinal(a.id, b.id));

  for (const f of sorted) {
    if (!isObj(f.currentDoc) || !isObj(f.currentDoc.entries)) continue;
    const domain = detectWorkspacePackDomain(f.currentDoc, f.repoPath);
    const entries = f.currentDoc.entries;
    const packId = readManifestId(f.currentDoc, f.id);

    if (domain === "cast" || domain === "charter") {
      if (stationRoomSetByPack.size === 0) continue;
      const defaultRoomPack = packId.startsWith("tacsim.cast.")
        ? `neighborhood.${packId.slice("tacsim.cast.".length)}`
        : "neighborhood.ceres_freeport";

      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "npc" || !isObj(raw.def)) continue;
        const def = raw.def;
        const roomPack =
          typeof def.room_pack === "string" && def.room_pack.trim()
            ? def.room_pack.trim()
            : defaultRoomPack;
        const room = typeof def.room === "string" ? def.room.trim() : "";
        const roomNorm =
          roomPack && room.startsWith(`${roomPack}.`) ? room.slice(roomPack.length + 1) : room;
        totalLinksChecked += 1;

        const validSet = stationRoomSetByPack.get(roomPack);
        if (!validSet) {
          findings.push({
            code: "CAST_NPC_BROKEN_STATION",
            severity: "error",
            sourceFileId: f.id,
            sourceEntryId: key,
            targetRef: `${roomPack}::${room}`,
            causedByStagedEdit: false,
            autoSyncable: false,
            suggestedTarget: "",
            candidates: [],
            message: `${key} references unknown station '${roomPack}'.`,
          });
        } else if (!validSet.has(room) && !validSet.has(roomNorm)) {
          const caused =
            removedRoomSet.has(`${roomPack}::${room}`) ||
            removedRoomSet.has(`${roomPack}::${roomNorm}`);
          findings.push({
            code: "CAST_NPC_BROKEN_ROOM",
            severity: "error",
            sourceFileId: f.id,
            sourceEntryId: key,
            targetRef: `${roomPack}::${room}`,
            causedByStagedEdit: caused,
            ...roomOutcome(roomPack, roomNorm),
            message: caused
              ? `${key} points to room '${room}' removed or renamed in staged ${roomPack}.`
              : `${key} points to missing room '${room}' in ${roomPack}.`,
          });
        }
      }
    } else if (domain === "quest") {
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "quest" || !isObj(raw.def)) continue;
        const def = raw.def;

        if (allNpcIds.size > 0 && typeof def.npc === "string" && def.npc.trim()) {
          const npcId = def.npc.trim();
          const npcPack = typeof def.npc_pack === "string" ? def.npc_pack.trim() : "";
          totalLinksChecked += 1;
          if (!allNpcIds.has(npcId)) {
            const renamed = targets.renamedNpc(npcId);
            const caused = removedNpcSet.has(npcId);
            findings.push({
              code: "QUEST_GIVER_MISSING_NPC",
              severity: "error",
              sourceFileId: f.id,
              sourceEntryId: key,
              targetRef: npcId,
              causedByStagedEdit: caused,
              autoSyncable: renamed !== "",
              suggestedTarget: renamed,
              candidates: renamed ? [] : targets.npcCandidates(npcPack),
              message: caused
                ? `${key} references giver '${npcId}' removed or renamed in a staged cast.`
                : `${key} references missing giver '${npcId}'.`,
            });
          }
        }

        if (stationRoomSetByPack.size > 0 && Array.isArray(def.checkpoints)) {
          for (let ci = 0; ci < def.checkpoints.length; ci++) {
            const cp = def.checkpoints[ci];
            if (!isObj(cp)) continue;
            const cpPack = typeof cp.room_pack === "string" ? cp.room_pack.trim() : "";
            const cpRoom =
              typeof cp.room_entry === "string" && cp.room_entry.trim()
                ? cp.room_entry.trim()
                : typeof cp.room === "string"
                  ? cp.room.trim()
                  : "";
            if (!cpPack || !cpRoom) continue;
            totalLinksChecked += 1;
            const cpId = typeof cp.id === "string" && cp.id.trim() ? cp.id.trim() : `cp_${ci}`;
            const validSet = stationRoomSetByPack.get(cpPack);
            if (!validSet) {
              findings.push({
                code: "QUEST_CHECKPOINT_BROKEN_STATION",
                severity: "error",
                sourceFileId: f.id,
                sourceEntryId: `${key}/${cpId}`,
                targetRef: `${cpPack}::${cpRoom}`,
                causedByStagedEdit: false,
                autoSyncable: false,
                suggestedTarget: "",
                candidates: [],
                message: `${key}/${cpId} references unknown station '${cpPack}'.`,
              });
            } else if (!validSet.has(cpRoom)) {
              const caused = removedRoomSet.has(`${cpPack}::${cpRoom}`);
              findings.push({
                code: "QUEST_CHECKPOINT_BROKEN_ROOM",
                severity: "error",
                sourceFileId: f.id,
                sourceEntryId: `${key}/${cpId}`,
                targetRef: `${cpPack}::${cpRoom}`,
                causedByStagedEdit: caused,
                ...roomOutcome(cpPack, cpRoom),
                message: caused
                  ? `${key}/${cpId} points to room '${cpRoom}' removed or renamed in staged ${cpPack}.`
                  : `${key}/${cpId} points to missing room '${cpRoom}' in ${cpPack}.`,
              });
            }
          }
        }
      }
    } else if (domain === "relay_network") {
      if (stationRoomSetByPack.size === 0) continue;
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "relay_network" || !isObj(raw.def)) continue;
        const nodes = isObj(raw.def.nodes) ? raw.def.nodes : null;
        if (!nodes) continue;
        for (const nodeId of Object.keys(nodes).sort(cmpOrdinal)) {
          const node = nodes[nodeId];
          if (!isObj(node)) continue;
          const place = isObj(node.place) ? node.place : null;
          if (place) {
            const pPack = typeof place.pack === "string" ? place.pack.trim() : "";
            const pEntry = typeof place.entry === "string" ? place.entry.trim() : "";
            if (pPack && pEntry) {
              totalLinksChecked += 1;
              const validSet = stationRoomSetByPack.get(pPack);
              if (validSet && !validSet.has(pEntry)) {
                const caused = removedRoomSet.has(`${pPack}::${pEntry}`);
                findings.push({
                  code: "RELAY_PLACE_BROKEN_ROOM",
                  severity: "error",
                  sourceFileId: f.id,
                  sourceEntryId: `${nodeId}.place`,
                  targetRef: `${pPack}::${pEntry}`,
                  causedByStagedEdit: caused,
                  ...roomOutcome(pPack, pEntry),
                  message: caused
                    ? `Relay node '${nodeId}' host anchor '${pEntry}' was removed or renamed in staged ${pPack}.`
                    : `Relay node '${nodeId}' host anchor '${pEntry}' is missing from ${pPack}.`,
                });
              }
            }
          }
          if (Array.isArray(node.coverage)) {
            for (const covItem of node.coverage) {
              if (!isObj(covItem)) continue;
              const cPack = typeof covItem.pack === "string" ? covItem.pack.trim() : "";
              const cEntry = typeof covItem.entry === "string" ? covItem.entry.trim() : "";
              if (!cPack || !cEntry) continue;
              totalLinksChecked += 1;
              const validSet = stationRoomSetByPack.get(cPack);
              if (validSet && !validSet.has(cEntry)) {
                const caused = removedRoomSet.has(`${cPack}::${cEntry}`);
                findings.push({
                  code: "RELAY_COVERAGE_BROKEN_ROOM",
                  severity: "warning",
                  sourceFileId: f.id,
                  sourceEntryId: `${nodeId}.coverage`,
                  targetRef: `${cPack}::${cEntry}`,
                  causedByStagedEdit: caused,
                  ...roomOutcome(cPack, cEntry),
                  message: caused
                    ? `Relay node '${nodeId}' coverage room '${cEntry}' was removed or renamed in staged ${cPack}.`
                    : `Relay node '${nodeId}' coverage room '${cEntry}' is missing from ${cPack}.`,
                });
              }
            }
          }
        }
      }
    } else if (domain === "industry") {
      if (knownGoodIds.size === 0) continue;
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "recipe" || !isObj(raw.def)) continue;
        const lists = [
          ...(Array.isArray(raw.def.inputs) ? raw.def.inputs : []),
          // The relay foundry's own product is no market good (`OUTPUT`, crates/tacsim/src/relay_foundry.rs).
          ...(Array.isArray(raw.def.outputs) ? raw.def.outputs : []).filter(
            (o) =>
              !(packId === "tacsim.relay.manufacture" && isObj(o) && o.commodity === "relay_pair"),
          ),
        ];
        for (const item of lists) {
          if (!isObj(item) || typeof item.commodity !== "string" || !item.commodity.trim()) continue;
          const comm = item.commodity.trim();
          totalLinksChecked += 1;
          if (!knownGoodIds.has(comm)) {
            const caused = removedGoodSet.has(comm);
            const renamed = overlaySummary.renamedGoodMap[comm] ?? "";
            findings.push({
              code: "INDUSTRY_UNKNOWN_GOOD",
              severity: "error",
              sourceFileId: f.id,
              sourceEntryId: key,
              targetRef: comm,
              causedByStagedEdit: caused,
              autoSyncable: Boolean(renamed && knownGoodIds.has(renamed)),
              suggestedTarget: renamed && knownGoodIds.has(renamed) ? renamed : "",
              candidates: [],
              message: caused
                ? `Recipe '${key}' uses commodity '${comm}' removed or renamed in staged goods catalog.`
                : `Recipe '${key}' references unknown commodity '${comm}'.`,
            });
          }
        }
      }
    } else if (domain === "space_fit" || domain === "hull_layup") {
      if (knownUnitIds.size === 0) continue;
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || !isObj(raw.def)) continue;
        if (domain === "space_fit" && raw.kind === "space_fit") {
          const hull =
            typeof raw.def.hull === "string"
              ? raw.def.hull.trim()
              : typeof raw.def.unit === "string"
                ? raw.def.unit.trim()
                : "";
          if (!hull) continue;
          totalLinksChecked += 1;
          if (!knownUnitIds.has(hull)) {
            findings.push({
              code: "SPACE_FIT_UNKNOWN_UNIT",
              severity: "error",
              sourceFileId: f.id,
              sourceEntryId: key,
              targetRef: hull,
              causedByStagedEdit: false,
              autoSyncable: false,
              suggestedTarget: "",
              candidates: [],
              message: `Space fit '${key}' targets unknown unit '${hull}'.`,
            });
          }
        } else if (domain === "hull_layup" && raw.kind === "hull_layup") {
          const unitId = typeof raw.def.unit === "string" ? raw.def.unit.trim() : "";
          if (!unitId) continue;
          totalLinksChecked += 1;
          if (!knownUnitIds.has(unitId)) {
            findings.push({
              code: "HULL_LAYUP_UNKNOWN_UNIT",
              severity: "error",
              sourceFileId: f.id,
              sourceEntryId: key,
              targetRef: unitId,
              causedByStagedEdit: false,
              autoSyncable: false,
              suggestedTarget: "",
              candidates: [],
              message: `Hull layup '${key}' targets unknown unit '${unitId}'.`,
            });
          }
        }
      }
    }
  }

  findings.sort(
    (a, b) =>
      (a.causedByStagedEdit === b.causedByStagedEdit ? 0 : a.causedByStagedEdit ? -1 : 1) ||
      cmpOrdinal(a.code, b.code) ||
      cmpOrdinal(a.sourceFileId, b.sourceFileId) ||
      cmpOrdinal(a.sourceEntryId, b.sourceEntryId) ||
      cmpOrdinal(a.targetRef, b.targetRef),
  );

  const brokenLinksCount = findings.length;
  const causedByStagedEditCount = findings.filter((x) => x.causedByStagedEdit).length;
  const autoSyncableCount = findings.filter((x) => x.autoSyncable).length;
  const consistencyScore = Math.max(0, 100 - Math.min(100, brokenLinksCount * 15));
  const grade = gradeForScore(consistencyScore);
  const clean = brokenLinksCount === 0;
  const summary = clean
    ? `All ${totalLinksChecked} cross-pack link(s) consistent across staged overlay.`
    : `${brokenLinksCount} broken cross-pack link(s) (${causedByStagedEditCount} from staged edits, ${autoSyncableCount} auto-syncable).`;

  return {
    overlaySummary,
    totalLinksChecked,
    brokenLinksCount,
    causedByStagedEditCount,
    autoSyncableCount,
    consistencyScore,
    grade,
    clean,
    findings,
    summary,
  };
}

/**
 * 1-click deterministic, strictly idempotent cross-pack reference synchronizer:
 * rewires NPC room refs, quest giver/checkpoint refs, relay node place/coverage refs and
 * recipe commodities whose target was renamed in the staged overlay. Any other broken
 * reference stays open, unless `choices` holds the author's choice for it.
 */
export function syncWorkspaceCrossPackRefs(
  stagedFiles: ReadonlyArray<CrossPackOverlayFileInput>,
  baseCatalog: CatalogData | null = null,
  choices: CrossPackChoices = {},
): WorkspaceCrossPackSyncResult {
  const reportBefore = auditWorkspaceCrossPackRefs(stagedFiles, baseCatalog);
  if (reportBefore.autoSyncableCount === 0 && Object.keys(choices).length === 0) {
    return {
      synced: false,
      syncedFilesCount: 0,
      linksRepaired: 0,
      npcRoomsSynced: 0,
      questRefsSynced: 0,
      relayRefsSynced: 0,
      goodRefsSynced: 0,
      updatedDocs: [],
      reportBefore,
      reportAfter: reportBefore,
      summary: "No auto-syncable cross-pack reference repairs needed.",
    };
  }

  const { catalog, summary: overlaySummary } = buildEffectiveWorkspaceCatalog(
    stagedFiles,
    baseCatalog,
  );
  const targets = crossPackTargets(catalog, overlaySummary);
  const stationRoomSetByPack = targets.roomsByPack;
  const allNpcIds = targets.npcIds;
  const knownGoodIds = new Set<string>(catalog.goods.map((g) => g.id));

  /** The author's choice, if it is one of the candidates that the finding offered. */
  const chosen = (sourceFileId: string, sourceEntryId: string, targetRef: string): string => {
    const key = crossPackFindingKey({ sourceFileId, sourceEntryId, targetRef });
    const choice = choices[key];
    if (!choice) return "";
    const finding = reportBefore.findings.find((x) => crossPackFindingKey(x) === key);
    return finding?.candidates.includes(choice) ? choice : "";
  };
  const resolveRoomTarget = (
    sourceFileId: string,
    sourceEntryId: string,
    packId: string,
    roomId: string,
    writtenRoomId: string = roomId,
  ): { pack: string; room: string } | null => {
    const target =
      targets.renamedRoom(packId, roomId) ||
      chosen(sourceFileId, sourceEntryId, `${packId}::${writtenRoomId}`);
    return target ? splitRoomTarget(target) : null;
  };

  const sorted = [...stagedFiles].sort((a, b) => cmpOrdinal(a.id, b.id));
  const nextInputs: CrossPackOverlayFileInput[] = [];
  const updatedDocs: Array<{ id: string; nextDoc: JsonValue }> = [];

  let npcRoomsSynced = 0;
  let questRefsSynced = 0;
  let relayRefsSynced = 0;
  let goodRefsSynced = 0;

  for (const f of sorted) {
    const domain = detectWorkspacePackDomain(f.currentDoc, f.repoPath);
    if (!isObj(f.currentDoc) || !isObj(f.currentDoc.entries)) {
      nextInputs.push(f);
      continue;
    }

    const cloned = JSON.parse(JSON.stringify(f.currentDoc)) as Record<string, unknown>;
    const entries = cloned.entries as Record<string, Record<string, unknown>>;
    const packId = readManifestId(cloned, f.id);
    let fileChanged = false;

    if ((domain === "cast" || domain === "charter") && stationRoomSetByPack.size > 0) {
      const defaultRoomPack = packId.startsWith("tacsim.cast.")
        ? `neighborhood.${packId.slice("tacsim.cast.".length)}`
        : "neighborhood.ceres_freeport";
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "npc" || !isObj(raw.def)) continue;
        const def = raw.def;
        const roomPack =
          typeof def.room_pack === "string" && def.room_pack.trim()
            ? def.room_pack.trim()
            : defaultRoomPack;
        const room = typeof def.room === "string" ? def.room.trim() : "";
        const roomNorm =
          roomPack && room.startsWith(`${roomPack}.`) ? room.slice(roomPack.length + 1) : room;
        const validSet = stationRoomSetByPack.get(roomPack);
        if (!validSet || (!validSet.has(room) && !validSet.has(roomNorm))) {
          const target = resolveRoomTarget(f.id, key, roomPack, roomNorm, room);
          if (target) {
            def.room_pack = target.pack;
            def.room = target.room;
            npcRoomsSynced += 1;
            fileChanged = true;
          }
        }
      }
    } else if (domain === "quest") {
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "quest" || !isObj(raw.def)) continue;
        const def = raw.def;
        if (allNpcIds.size > 0 && typeof def.npc === "string" && def.npc.trim()) {
          const npcId = def.npc.trim();
          if (!allNpcIds.has(npcId)) {
            const target = targets.renamedNpc(npcId) || chosen(f.id, key, npcId);
            if (target) {
              def.npc = target;
              questRefsSynced += 1;
              fileChanged = true;
            }
          }
        }
        if (stationRoomSetByPack.size > 0 && Array.isArray(def.checkpoints)) {
          for (const [ci, cp] of def.checkpoints.entries()) {
            if (!isObj(cp)) continue;
            const cpId = typeof cp.id === "string" && cp.id.trim() ? cp.id.trim() : `cp_${ci}`;
            const cpPack = typeof cp.room_pack === "string" ? cp.room_pack.trim() : "";
            const hasRoomEntry = typeof cp.room_entry === "string" && cp.room_entry.trim().length > 0;
            const cpRoom = hasRoomEntry
              ? (cp.room_entry as string).trim()
              : typeof cp.room === "string"
                ? cp.room.trim()
                : "";
            if (!cpPack || !cpRoom) continue;
            const validSet = stationRoomSetByPack.get(cpPack);
            if (!validSet || !validSet.has(cpRoom)) {
              const target = resolveRoomTarget(f.id, `${key}/${cpId}`, cpPack, cpRoom);
              if (target) {
                cp.room_pack = target.pack;
                if (hasRoomEntry || "room_entry" in cp) cp.room_entry = target.room;
                else cp.room = target.room;
                questRefsSynced += 1;
                fileChanged = true;
              }
            }
          }
        }
      }
    } else if (domain === "relay_network" && stationRoomSetByPack.size > 0) {
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "relay_network" || !isObj(raw.def)) continue;
        const nodes = isObj(raw.def.nodes) ? raw.def.nodes : null;
        if (!nodes) continue;
        for (const nodeId of Object.keys(nodes).sort(cmpOrdinal)) {
          const node = nodes[nodeId];
          if (!isObj(node)) continue;
          const place = isObj(node.place) ? node.place : null;
          if (place) {
            const pPack = typeof place.pack === "string" ? place.pack.trim() : "";
            const pEntry = typeof place.entry === "string" ? place.entry.trim() : "";
            const validSet = pPack ? stationRoomSetByPack.get(pPack) : undefined;
            if (pPack && pEntry && validSet && !validSet.has(pEntry)) {
              const target = resolveRoomTarget(f.id, `${nodeId}.place`, pPack, pEntry);
              if (target) {
                place.pack = target.pack;
                place.entry = target.room;
                relayRefsSynced += 1;
                fileChanged = true;
              }
            }
          }
          if (Array.isArray(node.coverage)) {
            const seen = new Set<string>();
            const nextCov: unknown[] = [];
            let covChanged = false;
            for (const covItem of node.coverage) {
              if (!isObj(covItem)) {
                nextCov.push(covItem);
                continue;
              }
              const cPack = typeof covItem.pack === "string" ? covItem.pack.trim() : "";
              const cEntry = typeof covItem.entry === "string" ? covItem.entry.trim() : "";
              const validSet = cPack ? stationRoomSetByPack.get(cPack) : undefined;
              const target =
                cPack && cEntry && validSet && !validSet.has(cEntry)
                  ? resolveRoomTarget(f.id, `${nodeId}.coverage`, cPack, cEntry)
                  : null;
              if (target) {
                const dedupKey = `${target.pack}::${target.room}`;
                if (!seen.has(dedupKey)) {
                  seen.add(dedupKey);
                  nextCov.push({ ...covItem, pack: target.pack, entry: target.room });
                }
                relayRefsSynced += 1;
                covChanged = true;
              } else {
                const dedupKey = `${cPack}::${cEntry}`;
                if (!seen.has(dedupKey)) {
                  seen.add(dedupKey);
                  nextCov.push(covItem);
                }
              }
            }
            if (covChanged) {
              node.coverage = nextCov;
              fileChanged = true;
            }
          }
        }
      }
    } else if (domain === "industry" && knownGoodIds.size > 0) {
      for (const key of Object.keys(entries).sort(cmpOrdinal)) {
        const raw = entries[key];
        if (!isObj(raw) || raw.kind !== "recipe" || !isObj(raw.def)) continue;
        for (const listKey of ["inputs", "outputs"] as const) {
          const arr = raw.def[listKey];
          if (!Array.isArray(arr)) continue;
          for (const item of arr) {
            if (!isObj(item) || typeof item.commodity !== "string") continue;
            const comm = item.commodity.trim();
            if (comm && !knownGoodIds.has(comm)) {
              const renamed = overlaySummary.renamedGoodMap[comm] ?? "";
              if (renamed && knownGoodIds.has(renamed)) {
                item.commodity = renamed;
                goodRefsSynced += 1;
                fileChanged = true;
              }
            }
          }
        }
      }
    }

    if (fileChanged) {
      const nextDoc = cloned as JsonValue;
      updatedDocs.push({ id: f.id, nextDoc });
      nextInputs.push({ ...f, currentDoc: nextDoc });
    } else {
      nextInputs.push(f);
    }
  }

  const linksRepaired = npcRoomsSynced + questRefsSynced + relayRefsSynced + goodRefsSynced;
  const synced = linksRepaired > 0;
  const reportAfter = synced
    ? auditWorkspaceCrossPackRefs(nextInputs, baseCatalog)
    : reportBefore;

  return {
    synced,
    syncedFilesCount: updatedDocs.length,
    linksRepaired,
    npcRoomsSynced,
    questRefsSynced,
    relayRefsSynced,
    goodRefsSynced,
    updatedDocs,
    reportBefore,
    reportAfter,
    summary: synced
      ? `Synced ${linksRepaired} cross-pack ref(s) across ${updatedDocs.length} file(s) — consistency ${reportBefore.consistencyScore}% -> ${reportAfter.consistencyScore}%.`
      : "No auto-syncable cross-pack reference repairs needed.",
  };
}
