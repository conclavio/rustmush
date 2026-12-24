// Pure DOM-free model, geometry/reachability validator, and companion cast/lane
// mutations for the visual Station Layout & Storefront Editor (Content Studio PR 3).
import type { JsonValue } from "../proto";
import {
  type StationAtlasFacts,
  localEntryRef,
  rectRing,
  ringInside,
  ringsOverlap,
  stationAtlasFacts,
  stationHullRings,
} from "./station-atlas-rules";
import type { CatalogData, NpcCatalogEntry, StationCategory } from "./store";

export type Rect2D = [number, number, number, number]; // [x0, y0, x1, y1]

export interface StationDeck {
  structureId: string;
  index: number;
  name: string;
  zOffsetM: number;
  heightM: number;
}

export interface StationRoomNode {
  id: string;
  name: string;
  shortDesc: string;
  desc: string;
  kind: string;
  access: string;
  site: string;
  structureId: string;
  floorIndex: number;
  hasSurface?: boolean;
  rect: Rect2D;
  hasRect: boolean;
  markers: string[];
  tags: string[];
  details: Record<string, string>;
}

export interface StationExitEdge {
  id: string;
  from: string;
  to: string;
  names: string[];
  lock: string;
  portalMode: string;
  dzM: number | null;
  hasPortalAt?: boolean;
  distanceM?: number | null;
  visibility: string;
}

export interface StationFeatureShape {
  id: string;
  featureKind: string;
  room: string;
  structureId: string;
  floorIndex: number;
  polyline: Array<[number, number]>;
  blocksMovement: boolean;
  blocksSight: boolean;
  zRange: [number, number];
}

export interface StationStorefrontItem {
  id: string;
  name: string;
  desc: string;
  room: string;
}

export interface StationBlueprint {
  packId: string;
  name: string;
  region: string;
  setting: string;
  siteKind: string;
  category: StationCategory;
  primaryStructureId: string;
  primarySiteId: string;
  decks: StationDeck[];
  rooms: StationRoomNode[];
  exits: StationExitEdge[];
  crossPackExits: StationExitEdge[];
  features: StationFeatureShape[];
  items: StationStorefrontItem[];
  /** What the atlas validator would refuse, and the limits the deck tools keep to. */
  atlas?: StationAtlasFacts;
  bounds: { minX: number; minY: number; maxX: number; maxY: number };
}

/** True when an exit endpoint references a room in another neighborhood pack (e.g. `neighborhood.stickney_yards.room.p12_observation`). */
export function isCrossPackRoomRef(ref: string, currentPackId: string): boolean {
  const trimmed = ref.trim();
  if (!trimmed.startsWith("neighborhood.")) return false;
  if (currentPackId && trimmed.startsWith(`${currentPackId}.`)) return false;
  return trimmed.includes(".room.");
}

/** True when an exit endpoint is a place that has no room in this pack: Limbo, or a room of another pack. */
export function isOutsideRoomRef(ref: string, currentPackId: string): boolean {
  return ref.trim() === "limbo" || isCrossPackRoomRef(ref, currentPackId);
}

export interface StationValidationIssue {
  severity: "error" | "warning";
  code: string;
  message: string;
  focusId?: string;
}

export interface StationNpcOverlay {
  packId: string;
  entryId: string;
  name: string;
  room: string;
  tier: string;
  role: string;
  persona: string;
  background: string;
  speechStyle: string;
  interfaces: string[];
  commandRefs: string[];
  codeBound: boolean;
  signatoryOf: string[];
}

export interface VendorQuoteLine {
  good: string;
  priceMajor: number;
  intake?: number;
  boards: string[];
}

export interface VendorStockLine {
  good: string;
  qty: number;
  grade: number;
  issue: number;
}

export interface StationVendorOverlay {
  portId: string;
  index: number;
  org: string;
  storefront: string;
  signatory: string;
  agent: string;
  resolvedRoomId: string;
  resolvedItemId: string;
  stock: VendorStockLine[];
  asks: VendorQuoteLine[];
  bids: VendorQuoteLine[];
}

export interface StationOverlays {
  castPackId: string;
  portId: string | null;
  portRooms: Record<string, string>;
  portOrgs: Array<{ id: string; name: string; faction: string; capitalMajor: number }>;
  npcs: StationNpcOverlay[];
  vendors: StationVendorOverlay[];
  roomRoles: Record<string, string[]>;
}

function asObj(val: unknown): Record<string, unknown> | null {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : null;
}

function asStr(val: unknown, fallback = ""): string {
  return typeof val === "string" ? val : fallback;
}

function asNum(val: unknown, fallback = 0): number {
  return typeof val === "number" && Number.isFinite(val) ? val : fallback;
}

function asStrArray(val: unknown): string[] {
  return Array.isArray(val) ? val.filter((x): x is string => typeof x === "string") : [];
}

function cloneDoc(doc: JsonValue): Record<string, unknown> {
  return JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
}

export function snapToGrid(value: number, gridSize: number): number {
  if (!Number.isFinite(value)) return 0;
  if (!Number.isFinite(gridSize) || gridSize <= 0) return Math.round(value * 10) / 10;
  return Math.round(value / gridSize) * gridSize;
}

export function slugifyStationToken(raw: string, fallback = "entry"): string {
  const cleaned = raw
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned.length > 0 ? cleaned : fallback;
}

export function castPackIdForStation(stationPackId: string): string {
  const slug = stationPackId.startsWith("neighborhood.")
    ? stationPackId.slice("neighborhood.".length)
    : stationPackId;
  return `tacsim.cast.${slug}`;
}

/** Where a station's own cast pack lives, for a station that has none yet. */
export function castRepoPathForStation(stationPackId: string): string {
  return `cast/${castPackIdForStation(stationPackId).slice("tacsim.cast.".length)}.json`;
}

export function extractStationBlueprint(doc: JsonValue | null): StationBlueprint | null {
  const root = asObj(doc);
  if (!root) return null;
  const manifest = asObj(root.manifest);
  const entries = asObj(root.entries);
  if (!entries) return null;

  const packId = asStr(manifest?.id, "neighborhood.custom");
  const nbDef = asObj(asObj(entries.neighborhood)?.def);
  const name = asStr(nbDef?.name, packId);
  const region = asStr(nbDef?.region, "");
  const setting = asStr(nbDef?.setting, "station");

  const decks: StationDeck[] = [];
  const rooms: StationRoomNode[] = [];
  const exits: StationExitEdge[] = [];
  const features: StationFeatureShape[] = [];
  const items: StationStorefrontItem[] = [];

  let primaryStructureId = "";
  let primarySiteId = "";
  let siteKind = "";

  for (const [entryId, rawEntry] of Object.entries(entries)) {
    const entry = asObj(rawEntry);
    if (!entry) continue;
    const kind = asStr(entry.kind);
    const def = asObj(entry.def);
    if (!def) continue;

    if (kind === "site") {
      if (!primarySiteId) primarySiteId = entryId;
      const sk = asStr(def.site_kind);
      if (sk && (!siteKind || sk === "relay_compound")) {
        siteKind = sk;
      }
    } else if (kind === "structure") {
      if (!primaryStructureId) primaryStructureId = entryId;
      const floors = Array.isArray(def.floors) ? def.floors : [];
      for (const rawFl of floors) {
        const fl = asObj(rawFl);
        if (!fl) continue;
        decks.push({
          structureId: entryId,
          index: Math.round(asNum(fl.index, 0)),
          name: asStr(fl.name, `Deck ${Math.round(asNum(fl.index, 0))}`),
          zOffsetM: asNum(fl.z_offset_m, 0),
          heightM: asNum(fl.height_m, 4.5),
        });
      }
    } else if (kind === "room") {
      const surface = asObj(def.surface);
      const floorArr = Array.isArray(surface?.floor) ? surface.floor : null;
      const structureId = floorArr && typeof floorArr[0] === "string" ? floorArr[0] : "";
      const floorIndex = floorArr ? Math.round(asNum(floorArr[1], 0)) : 0;
      const hasSurface =
        def.surface === "ground" || Boolean(floorArr && floorArr.length >= 2 && typeof floorArr[0] === "string");

      const fp = asObj(def.footprint);
      const rectRaw = Array.isArray(fp?.rect) ? fp.rect : null;
      let hasRect = false;
      let rect: Rect2D = [100, 100, 130, 125];
      if (
        rectRaw &&
        rectRaw.length === 2 &&
        Array.isArray(rectRaw[0]) &&
        Array.isArray(rectRaw[1])
      ) {
        rect = [
          asNum(rectRaw[0][0], 0),
          asNum(rectRaw[0][1], 0),
          asNum(rectRaw[1][0], 20),
          asNum(rectRaw[1][1], 20),
        ];
        hasRect = true;
      }

      const detailsObj = asObj(def.details);
      const details: Record<string, string> = {};
      if (detailsObj) {
        for (const [k, v] of Object.entries(detailsObj)) {
          if (typeof v === "string") details[k] = v;
        }
      }

      rooms.push({
        id: entryId,
        name: asStr(def.name, entryId),
        shortDesc: asStr(def.short_desc),
        desc: asStr(def.desc),
        kind: asStr(def.kind, def.surface === "ground" ? "outdoor" : "indoor"),
        access: asStr(def.access),
        site: asStr(def.site),
        structureId,
        floorIndex,
        hasSurface,
        rect,
        hasRect,
        markers: asStrArray(def.markers),
        tags: asStrArray(def.tags),
        details,
      });
    } else if (kind === "exit") {
      const portal = asObj(def.portal);
      exits.push({
        id: entryId,
        from: asStr(def.from),
        to: asStr(def.to),
        names: asStrArray(def.names),
        lock: asStr(def.lock),
        portalMode: asStr(portal?.mode, "door"),
        dzM: typeof portal?.dz_m === "number" && Number.isFinite(portal.dz_m) ? portal.dz_m : null,
        hasPortalAt: portal?.at !== undefined && portal?.at !== null,
        distanceM:
          typeof portal?.distance_m === "number" && Number.isFinite(portal.distance_m)
            ? portal.distance_m
            : null,
        visibility: asStr(portal?.visibility),
      });
    } else if (kind === "feature") {
      const surface = asObj(def.surface);
      const floorArr = Array.isArray(surface?.floor) ? surface.floor : null;
      const structureId = floorArr && typeof floorArr[0] === "string" ? floorArr[0] : "";
      const floorIndex = floorArr ? Math.round(asNum(floorArr[1], 0)) : 0;
      const polyRaw = Array.isArray(def.polyline) ? def.polyline : [];
      const polyline: Array<[number, number]> = [];
      for (const pt of polyRaw) {
        if (Array.isArray(pt) && pt.length >= 2) {
          polyline.push([asNum(pt[0], 0), asNum(pt[1], 0)]);
        }
      }
      const blocks = asObj(def.blocks);
      const zr = Array.isArray(def.z_range) ? def.z_range : [0, 2];
      features.push({
        id: entryId,
        featureKind: asStr(def.feature_kind, "wall"),
        room: asStr(def.room),
        structureId,
        floorIndex,
        polyline,
        blocksMovement: blocks?.movement === true,
        blocksSight: blocks?.sight === true,
        zRange: [asNum(zr[0], 0), asNum(zr[1], 2)],
      });
    } else if (kind === "item") {
      items.push({
        id: entryId,
        name: asStr(def.name, entryId),
        desc: asStr(def.desc),
        room: asStr(def.room),
      });
    }
  }

  decks.sort((a, b) => a.index - b.index);
  rooms.sort((a, b) => a.id.localeCompare(b.id));
  exits.sort((a, b) => a.id.localeCompare(b.id));
  features.sort((a, b) => a.id.localeCompare(b.id));
  items.sort((a, b) => a.id.localeCompare(b.id));

  // Ensure rooms without explicit rects still get deterministic non-overlapping fallback positions
  let fallbackIndex = 0;
  for (const r of rooms) {
    if (!r.hasRect) {
      const col = fallbackIndex % 3;
      const row = Math.floor(fallbackIndex / 3);
      r.rect = [100 + col * 35, 100 + row * 30, 130 + col * 35, 125 + row * 30];
      fallbackIndex++;
    }
  }

  // Synthesize deck 0 if station has rooms but no structure entry (e.g., surface mining pad)
  if (decks.length === 0) {
    const floorSet = new Set<number>(rooms.map((r) => r.floorIndex));
    if (floorSet.size === 0) floorSet.add(0);
    for (const idx of Array.from(floorSet).sort((a, b) => a - b)) {
      decks.push({
        structureId: primaryStructureId,
        index: idx,
        name: idx === 0 ? "Surface / Deck 0" : `Deck ${idx}`,
        zOffsetM: idx * 5,
        heightM: 4.5,
      });
    }
  }

  let minX = Number.POSITIVE_INFINITY;
  let minY = Number.POSITIVE_INFINITY;
  let maxX = Number.NEGATIVE_INFINITY;
  let maxY = Number.NEGATIVE_INFINITY;
  for (const r of rooms) {
    minX = Math.min(minX, r.rect[0], r.rect[2]);
    minY = Math.min(minY, r.rect[1], r.rect[3]);
    maxX = Math.max(maxX, r.rect[0], r.rect[2]);
    maxY = Math.max(maxY, r.rect[1], r.rect[3]);
  }
  for (const f of features) {
    for (const [px, py] of f.polyline) {
      minX = Math.min(minX, px);
      minY = Math.min(minY, py);
      maxX = Math.max(maxX, px);
      maxY = Math.max(maxY, py);
    }
  }
  if (!Number.isFinite(minX)) {
    minX = 90;
    minY = 90;
    maxX = 220;
    maxY = 200;
  }

  const category: StationCategory =
    siteKind === "relay_compound"
      ? "relay_compound"
      : setting === "surface"
        ? "surface_site"
        : "station";
  const crossPackExits = exits.filter(
    (ex) => isCrossPackRoomRef(ex.from, packId) || isCrossPackRoomRef(ex.to, packId),
  );

  return {
    packId,
    name,
    region,
    setting,
    siteKind,
    category,
    primaryStructureId,
    primarySiteId,
    decks,
    rooms,
    exits,
    crossPackExits,
    features,
    items,
    atlas: stationAtlasFacts(doc),
    bounds: { minX: minX - 15, minY: minY - 15, maxX: maxX + 15, maxY: maxY + 15 },
  };
}

function stripStationPrefix(ref: string, stationPackId: string): string {
  const prefix = `${stationPackId}.`;
  return ref.startsWith(prefix) ? ref.slice(prefix.length) : ref;
}

export function buildStationOverlays(
  blueprint: StationBlueprint,
  catalog: CatalogData | null,
  castDoc: JsonValue | null,
  laneDoc: JsonValue | null,
): StationOverlays {
  const castPackId = castPackIdForStation(blueprint.packId);
  const itemRoomById = new Map<string, string>();
  for (const it of blueprint.items) {
    itemRoomById.set(it.id, it.room);
  }
  const roomIdSet = new Set<string>(blueprint.rooms.map((r) => r.id));

  let portId: string | null = null;
  const portRooms: Record<string, string> = {};
  const portOrgs: Array<{ id: string; name: string; faction: string; capitalMajor: number }> = [];
  const vendors: StationVendorOverlay[] = [];
  const roomRoles: Record<string, string[]> = {};
  const signatoryByNpcId = new Map<string, string[]>();

  // Extract live port details from laneDoc if loaded; fallback to catalog.ports
  const laneEntries = asObj(asObj(laneDoc)?.entries);
  if (laneEntries) {
    for (const [entryId, rawEntry] of Object.entries(laneEntries)) {
      const entry = asObj(rawEntry);
      if (asStr(entry?.kind) !== "port") continue;
      const def = asObj(entry?.def);
      if (!def || asStr(def.area) !== blueprint.packId) continue;

      portId = entryId;
      const roomsMap = asObj(def.rooms);
      if (roomsMap) {
        for (const [role, fullRef] of Object.entries(roomsMap)) {
          if (typeof fullRef !== "string") continue;
          const localRoom = stripStationPrefix(fullRef, blueprint.packId);
          portRooms[role] = localRoom;
          if (!roomRoles[localRoom]) roomRoles[localRoom] = [];
          roomRoles[localRoom].push(role);
        }
      }
      const gallery = asStr(def.gallery);
      if (gallery) {
        const localGallery = stripStationPrefix(gallery, blueprint.packId);
        if (!roomRoles[localGallery]) roomRoles[localGallery] = [];
        if (!roomRoles[localGallery].includes("gallery")) roomRoles[localGallery].push("gallery");
      }

      const orgsArr = Array.isArray(def.orgs) ? def.orgs : [];
      for (const rawOrg of orgsArr) {
        const org = asObj(rawOrg);
        if (!org) continue;
        portOrgs.push({
          id: asStr(org.id),
          name: asStr(org.name, asStr(org.id)),
          faction: asStr(org.faction),
          capitalMajor: asNum(org.capital_major, 0),
        });
      }

      const vendorsArr = Array.isArray(def.vendors) ? def.vendors : [];
      vendorsArr.forEach((rawV, index) => {
        const v = asObj(rawV);
        if (!v) return;
        const org = asStr(v.org);
        const storefront = asStr(v.storefront);
        const signatory = asStr(v.signatory);
        const agent = asStr(v.agent);
        const strippedSf = stripStationPrefix(storefront, blueprint.packId);
        let resolvedItemId = "";
        let resolvedRoomId = "";
        if (itemRoomById.has(strippedSf)) {
          resolvedItemId = strippedSf;
          resolvedRoomId = itemRoomById.get(strippedSf) ?? "";
        } else if (roomIdSet.has(strippedSf)) {
          resolvedRoomId = strippedSf;
        }
        const sigNpcId = stripStationPrefix(signatory, blueprint.packId);
        if (sigNpcId) {
          const list = signatoryByNpcId.get(sigNpcId) ?? [];
          list.push(org);
          signatoryByNpcId.set(sigNpcId, list);
        }

        const stock: VendorStockLine[] = (Array.isArray(v.stock) ? v.stock : [])
          .map((raw) => asObj(raw))
          .filter((x): x is Record<string, unknown> => x !== null)
          .map((s) => ({
            good: asStr(s.good),
            qty: asNum(s.qty, 0),
            grade: asNum(s.grade, 50),
            issue: asNum(s.issue, 1),
          }));
        const asks: VendorQuoteLine[] = (Array.isArray(v.asks) ? v.asks : [])
          .map((raw) => asObj(raw))
          .filter((x): x is Record<string, unknown> => x !== null)
          .map((a) => ({
            good: asStr(a.good),
            priceMajor: asNum(a.price_major, 0),
            boards: asStrArray(a.boards),
          }));
        const bids: VendorQuoteLine[] = (Array.isArray(v.bids) ? v.bids : [])
          .map((raw) => asObj(raw))
          .filter((x): x is Record<string, unknown> => x !== null)
          .map((b) => ({
            good: asStr(b.good),
            priceMajor: asNum(b.price_major, 0),
            intake: typeof b.intake === "number" ? b.intake : undefined,
            boards: asStrArray(b.boards),
          }));

        vendors.push({
          portId: entryId,
          index,
          org,
          storefront,
          signatory,
          agent,
          resolvedRoomId,
          resolvedItemId,
          stock,
          asks,
          bids,
        });
      });
      break;
    }
  } else if (catalog) {
    const port = catalog.ports.find((p) => p.area === blueprint.packId);
    if (port) {
      portId = port.id;
      for (const [role, fullRef] of Object.entries(port.rooms)) {
        const localRoom = stripStationPrefix(fullRef, blueprint.packId);
        portRooms[role] = localRoom;
        if (!roomRoles[localRoom]) roomRoles[localRoom] = [];
        roomRoles[localRoom].push(role);
      }
    }
  }

  // Build NPC list from live castDoc first, then merge any additional crew/passenger/quest NPCs from catalog
  const npcs: StationNpcOverlay[] = [];
  const seenKey = new Set<string>();
  const catalogCodeBound = new Set<string>(
    (catalog?.npcs ?? [])
      .filter((n) => n.code_bound)
      .map((n) => `${n.pack_id}:${n.entry_id}`),
  );

  const castEntries = asObj(asObj(castDoc)?.entries);
  if (castEntries) {
    for (const [entryId, rawEntry] of Object.entries(castEntries)) {
      const entry = asObj(rawEntry);
      if (asStr(entry?.kind) !== "npc") continue;
      const def = asObj(entry?.def);
      if (!def) continue;
      const profile = asObj(def.profile);
      seenKey.add(`${castPackId}:${entryId}`);
      npcs.push({
        packId: castPackId,
        entryId,
        name: asStr(def.name, entryId),
        room: asStr(def.room),
        tier: asStr(def.tier, "minor"),
        role: "station",
        persona: asStr(profile?.persona),
        background: asStr(profile?.background),
        speechStyle: asStr(profile?.speech_style),
        interfaces: asStrArray(profile?.interfaces),
        commandRefs: asStrArray(profile?.command_refs),
        codeBound: catalogCodeBound.has(`${castPackId}:${entryId}`),
        signatoryOf: signatoryByNpcId.get(entryId) ?? [],
      });
    }
  }

  if (catalog) {
    for (const n of catalog.npcs as NpcCatalogEntry[]) {
      if (n.room_pack !== blueprint.packId) continue;
      const key = `${n.pack_id}:${n.entry_id}`;
      if (seenKey.has(key)) continue;
      seenKey.add(key);
      npcs.push({
        packId: n.pack_id,
        entryId: n.entry_id,
        name: n.name,
        room: n.room,
        tier: n.tier,
        role: n.role,
        persona: "",
        background: "",
        speechStyle: "",
        interfaces: [...n.interfaces],
        commandRefs: [...n.command_refs],
        codeBound: n.code_bound,
        signatoryOf: signatoryByNpcId.get(n.entry_id) ?? [],
      });
    }
  }

  npcs.sort((a, b) => a.name.localeCompare(b.name));

  return {
    castPackId,
    portId,
    portRooms,
    portOrgs,
    npcs,
    vendors,
    roomRoles,
  };
}

export const VALID_ATLAS_ROOM_MARKERS: readonly string[] = ["port.dock"];
export const VALID_ATLAS_ROOM_KINDS: readonly string[] = ["indoor", "outdoor", "circulation"];
export const VALID_ATLAS_ROOM_ACCESS: readonly string[] = ["public", "restricted"];
export const MAX_ATLAS_NAME_BYTES = 128;
export const MAX_ATLAS_SHORT_DESC_BYTES = 256;
export const MAX_ATLAS_TEXT_BYTES = 8192;
/** One examine detail of a room: `MAX_DETAIL_BYTES` in `crates/mush-atlas/src/apply.rs`. */
export const MAX_ATLAS_DETAIL_BYTES = 2048;

/** True when two axis-aligned room footprints share a wall segment of positive length (mush-atlas `shared_threshold`). */
export function rectsShareEdge(a: Rect2D, b: Rect2D): boolean {
  const eps = 0.01;
  const verticalTouch =
    (Math.abs(a[2] - b[0]) <= eps || Math.abs(b[2] - a[0]) <= eps) &&
    Math.min(a[3], b[3]) - Math.max(a[1], b[1]) > eps;
  const horizontalTouch =
    (Math.abs(a[3] - b[1]) <= eps || Math.abs(b[3] - a[1]) <= eps) &&
    Math.min(a[2], b[2]) - Math.max(a[0], b[0]) > eps;
  return verticalTouch || horizontalTouch;
}

/** Shortest Euclidean distance between two axis-aligned room rectangles in metres (0 when touching/overlapping). */
export function rectEdgeDistanceM(a: Rect2D, b: Rect2D): number {
  const dx = Math.max(0, Math.max(a[0] - b[2], b[0] - a[2]));
  const dy = Math.max(0, Math.max(a[1] - b[3], b[1] - a[3]));
  return Math.hypot(dx, dy);
}

function sameSurface(a: StationRoomNode, b: StationRoomNode): boolean {
  return a.structureId === b.structureId && a.floorIndex === b.floorIndex;
}

function round1(v: number): number {
  return Math.round(v * 10) / 10;
}

function round2(v: number): number {
  return Math.round(v * 100) / 100;
}

function utf8ByteLength(s: string): number {
  return new TextEncoder().encode(s).length;
}

/** Validate station layout geometry, exit connectivity, mush-atlas schema bounds, items, and port/storefront cross-refs. */
export function validateStationBlueprint(
  blueprint: StationBlueprint,
  overlays?: StationOverlays | null,
): StationValidationIssue[] {
  const issues: StationValidationIssue[] = [...(blueprint.atlas?.issues ?? [])];
  const roomById = new Map<string, StationRoomNode>();
  for (const r of blueprint.rooms) {
    roomById.set(r.id, r);
    const [x0, y0, x1, y1] = r.rect;
    if (x1 <= x0 || y1 <= y0) {
      issues.push({
        severity: "error",
        code: "degenerate_rect",
        message: `Room ${r.id} has non-positive dimensions (${x0},${y0} to ${x1},${y1}).`,
        focusId: r.id,
      });
    }
    if (!VALID_ATLAS_ROOM_KINDS.includes(r.kind)) {
      issues.push({
        severity: "error",
        code: "invalid_room_kind",
        message: `Room ${r.id} has invalid kind "${r.kind}" (allowed: ${VALID_ATLAS_ROOM_KINDS.join(", ")}).`,
        focusId: r.id,
      });
    }
    if (r.access && !VALID_ATLAS_ROOM_ACCESS.includes(r.access)) {
      issues.push({
        severity: "error",
        code: "invalid_room_access",
        message: `Room ${r.id} has invalid access "${r.access}" (allowed: ${VALID_ATLAS_ROOM_ACCESS.join(", ")}).`,
        focusId: r.id,
      });
    }
    if (r.hasSurface === false) {
      issues.push({
        severity: "error",
        code: "missing_room_surface",
        message: `Room ${r.id} is missing required surface ("ground" or {"floor":[structure,index]}).`,
        focusId: r.id,
      });
    }
    if (utf8ByteLength(r.name) > MAX_ATLAS_NAME_BYTES) {
      issues.push({
        severity: "error",
        code: "room_name_too_long",
        message: `Room ${r.id} name exceeds mush-atlas limit (${MAX_ATLAS_NAME_BYTES} bytes).`,
        focusId: r.id,
      });
    }
    if (utf8ByteLength(r.shortDesc) > MAX_ATLAS_SHORT_DESC_BYTES) {
      issues.push({
        severity: "error",
        code: "short_desc_too_long",
        message: `Room ${r.id} short_desc exceeds mush-atlas limit (${MAX_ATLAS_SHORT_DESC_BYTES} bytes).`,
        focusId: r.id,
      });
    }
    if (utf8ByteLength(r.desc) > MAX_ATLAS_TEXT_BYTES) {
      issues.push({
        severity: "error",
        code: "desc_too_long",
        message: `Room ${r.id} desc exceeds mush-atlas limit (${MAX_ATLAS_TEXT_BYTES} bytes).`,
        focusId: r.id,
      });
    }
    // Canonical mush-atlas D-18-19 closed room marker registry check
    const seenMarkers = new Set<string>();
    for (const marker of r.markers) {
      if (!VALID_ATLAS_ROOM_MARKERS.includes(marker)) {
        issues.push({
          severity: "error",
          code: "invalid_room_marker",
          message: `Room ${r.id} declares unknown marker "${marker}" (allowed: ${VALID_ATLAS_ROOM_MARKERS.join(", ")}).`,
          focusId: r.id,
        });
      } else if (seenMarkers.has(marker)) {
        issues.push({
          severity: "error",
          code: "duplicate_room_marker",
          message: `Room ${r.id} lists marker "${marker}" more than once.`,
          focusId: r.id,
        });
      } else {
        seenMarkers.add(marker);
      }
    }
  }

  // Same-deck strict interior overlap check (touching edges are valid shared walls)
  for (let i = 0; i < blueprint.rooms.length; i++) {
    const a = blueprint.rooms[i]!;
    if (!a.hasRect) continue;
    for (let j = i + 1; j < blueprint.rooms.length; j++) {
      const b = blueprint.rooms[j]!;
      if (!b.hasRect || !sameSurface(a, b)) continue;
      const overlapX = Math.min(a.rect[2], b.rect[2]) - Math.max(a.rect[0], b.rect[0]);
      const overlapY = Math.min(a.rect[3], b.rect[3]) - Math.max(a.rect[1], b.rect[1]);
      if (overlapX > 0.01 && overlapY > 0.01) {
        // The atlas refuses two rooms that share a cell; a thinner lap is a drafting slip.
        const ringA = rectRing(...a.rect);
        const ringB = rectRing(...b.rect);
        const refused =
          ringA !== null &&
          ringB !== null &&
          ringsOverlap(ringA, ringB, blueprint.atlas?.resolutionCm ?? 100);
        issues.push({
          severity: refused ? "error" : "warning",
          code: "room_overlap",
          message: `Deck ${a.floorIndex}: ${a.name} (${a.id}) overlaps ${b.name} (${b.id}) by ${overlapX.toFixed(1)}m x ${overlapY.toFixed(1)}m.`,
          focusId: a.id,
        });
      }
    }
  }

  // Exit endpoint validation + undirected adjacency graph for BFS reachability
  const adj = new Map<string, Set<string>>();
  for (const r of blueprint.rooms) adj.set(r.id, new Set<string>());

  let limboEntry: string | null = null;
  for (const ex of blueprint.exits) {
    if (ex.names.length === 0 || ex.names.length > 2 || ex.names.every((n) => !n.trim())) {
      issues.push({
        severity: "error",
        code: "empty_exit_names",
        message: `Exit ${ex.id} must declare 1 one-way or 2 bidirectional exit names (found ${ex.names.length}).`,
        focusId: ex.id,
      });
    }
    const from = localEntryRef(ex.from, blueprint.packId);
    const to = localEntryRef(ex.to, blueprint.packId);
    if (from === to) {
      issues.push({
        severity: "error",
        code: "self_loop_exit",
        message: `Exit ${ex.id} loops room ${ex.from} back to itself.`,
        focusId: ex.id,
      });
      continue;
    }
    const hasFrom = roomById.has(from);
    const hasTo = roomById.has(to);
    if (hasFrom !== hasTo && isOutsideRoomRef(hasFrom ? to : from, blueprint.packId)) {
      if (from === "limbo" || !limboEntry) limboEntry = hasFrom ? from : to;
      continue;
    }
    if (!hasFrom || !hasTo) {
      const missing = hasFrom || isOutsideRoomRef(from, blueprint.packId) ? ex.to : ex.from;
      issues.push({
        severity: "error",
        code: "dangling_exit",
        message: `Exit ${ex.id} links ${ex.from} -> ${ex.to}, but ${missing} does not exist.`,
        focusId: ex.id,
      });
      continue;
    }
    const fromRoom = roomById.get(from)!;
    const toRoom = roomById.get(to)!;
    if (!ex.hasPortalAt) {
      if (!sameSurface(fromRoom, toRoom)) {
        issues.push({
          severity: "error",
          code: "cross_deck_missing_portal_at",
          message: `Cross-surface exit ${ex.id} (${ex.from} -> ${ex.to}) must specify portal.at coordinates.`,
          focusId: ex.id,
        });
      } else if (
        fromRoom.hasRect &&
        toRoom.hasRect &&
        !rectsShareEdge(fromRoom.rect, toRoom.rect) &&
        (ex.distanceM === null || ex.distanceM === undefined)
      ) {
        issues.push({
          severity: "error",
          code: "non_touching_missing_portal_distance",
          message: `Exit ${ex.id} joins non-touching rooms ${ex.from} and ${ex.to} without portal.distance_m or portal.at.`,
          focusId: ex.id,
        });
      }
    }
    adj.get(from)?.add(to);
    adj.get(to)?.add(from);
  }

  // BFS connectivity from dock room / limbo target / first room
  if (blueprint.rooms.length > 1) {
    const startRoom =
      blueprint.rooms.find((r) => r.markers.includes("port.dock"))?.id ??
      limboEntry ??
      blueprint.rooms[0]!.id;
    const visited = new Set<string>([startRoom]);
    const queue: string[] = [startRoom];
    while (queue.length > 0) {
      const cur = queue.shift()!;
      for (const next of adj.get(cur) ?? []) {
        if (!visited.has(next)) {
          visited.add(next);
          queue.push(next);
        }
      }
    }
    for (const r of blueprint.rooms) {
      if (!visited.has(r.id)) {
        issues.push({
          severity: "warning",
          code: "unreachable_room",
          message: `Room ${r.name} (${r.id}) is not reachable from ${startRoom} via station exits.`,
          focusId: r.id,
        });
      }
    }
  }

  // Storefront manifold item room validation
  const itemIds = new Set<string>(blueprint.items.map((it) => it.id));
  for (const item of blueprint.items) {
    if (!roomById.has(item.room)) {
      issues.push({
        severity: "error",
        code: "dangling_item_room",
        message: `Storefront manifold ${item.id} references unknown room ${item.room}.`,
        focusId: item.id,
      });
    }
  }

  // Cross-pack port rooms / storefront / NPC signatory checks
  if (overlays) {
    for (const [role, localRoom] of Object.entries(overlays.portRooms)) {
      if (!roomById.has(localRoom)) {
        issues.push({
          severity: "error",
          code: "dangling_port_room",
          message: `Port role "${role}" points to missing room ${localRoom}.`,
        });
      }
    }
    const npcIds = new Set<string>(overlays.npcs.map((n) => n.entryId));
    for (const v of overlays.vendors) {
      const sf = stripStationPrefix(v.storefront, blueprint.packId);
      if (sf && sf !== "clerk" && !itemIds.has(sf) && !roomById.has(sf)) {
        issues.push({
          severity: "error",
          code: "dangling_storefront",
          message: `Vendor "${v.org}" storefront "${v.storefront}" does not match any station item or room.`,
        });
      }
      if (v.signatory) {
        const sigNpc = stripStationPrefix(v.signatory, blueprint.packId);
        if (overlays.npcs.length > 0 && !npcIds.has(sigNpc)) {
          issues.push({
            severity: "warning",
            code: "missing_signatory",
            message: `Vendor "${v.org}" signatory "${sigNpc}" was not found in station cast.`,
          });
        }
      }
    }
  }

  return issues;
}

// ---------------------------------------------------------------------------
// Immutable Neighborhood Mutations
// ---------------------------------------------------------------------------

export function addStationDeck(
  doc: JsonValue,
  params: { name: string; heightM?: number },
): JsonValue {
  const next = cloneDoc(doc);
  const entries = (asObj(next.entries) ?? {}) as Record<string, unknown>;
  next.entries = entries;

  let structEntry: Record<string, unknown> | null = null;
  for (const val of Object.values(entries)) {
    const obj = asObj(val);
    if (asStr(obj?.kind) === "structure") {
      structEntry = obj;
      break;
    }
  }

  if (!structEntry) {
    const slug = slugifyStationToken(asStr(asObj(next.manifest)?.id, "station"), "station");
    const structId = `structure.${slug}`;
    const bp = extractStationBlueprint(doc);
    const nbDef = asObj(asObj(entries.neighborhood)?.def);
    const nbPoly = Array.isArray(nbDef?.footprint) ? nbDef.footprint : null;
    const defaultFootprint =
      nbPoly && nbPoly.length >= 3
        ? JSON.parse(JSON.stringify(nbPoly))
        : [
            [100, 100],
            [210, 100],
            [210, 190],
            [100, 190],
          ];
    let siteId = bp?.primarySiteId || "";
    let siteFootprint = defaultFootprint;
    if (siteId) {
      const existingSiteFp = asObj(asObj(entries[siteId])?.def)?.footprint;
      if (Array.isArray(existingSiteFp) && existingSiteFp.length >= 3) {
        siteFootprint = JSON.parse(JSON.stringify(existingSiteFp));
      }
    } else {
      siteId = `site.${slug}`;
      entries[siteId] = {
        kind: "site",
        def: {
          name: bp?.name || slug,
          site_kind: "site.transit",
          footprint: JSON.parse(JSON.stringify(siteFootprint)),
        },
      };
    }
    structEntry = {
      kind: "structure",
      def: {
        site: siteId,
        floors: [{ index: 0, name: "Deck 0", height_m: 4.5, z_offset_m: 0 }],
        footprint: siteFootprint,
      },
    };
    entries[structId] = structEntry;
  }

  const def = (asObj(structEntry.def) ?? {}) as Record<string, unknown>;
  structEntry.def = def;
  const floors = Array.isArray(def.floors) ? (def.floors as Array<Record<string, unknown>>) : [];
  let maxIndex = -1;
  let topZ = 0;
  for (const fl of floors) {
    const idx = Math.round(asNum(fl.index, 0));
    if (idx > maxIndex) maxIndex = idx;
    const zTop = asNum(fl.z_offset_m, 0) + asNum(fl.height_m, 4.5);
    if (zTop > topZ) topZ = zTop;
  }
  const heightM =
    typeof params.heightM === "number" && Number.isFinite(params.heightM) && params.heightM > 0
      ? params.heightM
      : 4.5;
  floors.push({
    index: maxIndex + 1,
    name: params.name.trim() || `Deck ${maxIndex + 1}`,
    height_m: heightM,
    z_offset_m: Math.round(topZ * 10) / 10,
  });
  def.floors = floors;
  return next as JsonValue;
}

export function renameStationDeck(
  doc: JsonValue,
  deckIndex: number,
  newName: string,
): JsonValue {
  const trimmed = newName.trim();
  if (!trimmed) return doc;
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  if (!entries) return doc;
  let changed = false;
  for (const raw of Object.values(entries)) {
    const obj = asObj(raw);
    if (asStr(obj?.kind) !== "structure") continue;
    const def = asObj(obj?.def);
    if (!def || !Array.isArray(def.floors)) continue;
    for (const rawFl of def.floors) {
      const fl = asObj(rawFl);
      if (fl && Math.round(asNum(fl.index, -999)) === deckIndex) {
        fl.name = trimmed;
        changed = true;
      }
    }
    break;
  }
  return changed ? (next as JsonValue) : doc;
}

export function removeStationDeck(
  doc: JsonValue,
  deckIndex: number,
): { doc: JsonValue; removed: boolean; error?: string } {
  const bp = extractStationBlueprint(doc);
  if (!bp) return { doc, removed: false, error: "Invalid station document." };
  if (bp.decks.length <= 1) {
    return { doc, removed: false, error: "At least one deck is required on a station." };
  }
  const roomsOnDeck = bp.rooms.filter((r) => r.floorIndex === deckIndex);
  if (roomsOnDeck.length > 0) {
    return {
      doc,
      removed: false,
      error: `Deck ${deckIndex} still contains ${roomsOnDeck.length} room(s); move or remove them first.`,
    };
  }
  const featsOnDeck = bp.features.filter((f) => f.floorIndex === deckIndex);
  if (featsOnDeck.length > 0) {
    return {
      doc,
      removed: false,
      error: `Deck ${deckIndex} still contains ${featsOnDeck.length} feature(s); remove them first.`,
    };
  }
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  if (!entries) return { doc, removed: false, error: "Missing entries table." };
  for (const raw of Object.values(entries)) {
    const obj = asObj(raw);
    if (asStr(obj?.kind) !== "structure") continue;
    const def = asObj(obj?.def);
    if (!def || !Array.isArray(def.floors)) continue;
    const before = def.floors.length;
    def.floors = def.floors.filter((rawFl) => {
      const fl = asObj(rawFl);
      return !fl || Math.round(asNum(fl.index, -999)) !== deckIndex;
    });
    if ((def.floors as unknown[]).length < before) {
      return { doc: next as JsonValue, removed: true };
    }
    break;
  }
  return { doc, removed: false, error: `Deck ${deckIndex} was not found.` };
}

/**
 * The place nearest to `near` where a block of `w` by `h` meters stands on a deck: inside the
 * neighborhood, site and structure, and clear of every other room there. Null when there is none.
 */
export function findStationSpot(
  doc: JsonValue,
  bp: StationBlueprint,
  deck: { structureId: string; floorIndex: number },
  size: { w: number; h: number },
  near: [number, number],
): [number, number] | null {
  const hull = stationHullRings(doc, bp.primarySiteId, deck.structureId);
  const onDeck = bp.rooms.filter(
    (r) => r.structureId === deck.structureId && r.floorIndex === deck.floorIndex,
  );
  const others = onDeck.filter((r) => r.hasRect);
  // Rooms drawn as a polygon or an anchor have a ring but no rectangle.
  const shapes = onDeck.flatMap((r) => {
    const ring = r.hasRect ? undefined : bp.atlas?.roomRings.get(r.id);
    return ring ? [ring] : [];
  });
  const free = (x: number, y: number): boolean => {
    const block = rectRing(x, y, x + size.w, y + size.h);
    return (
      block !== null &&
      hull.every((outer) => ringInside(outer, block)) &&
      !shapes.some((ring) => ringsOverlap(ring, block, bp.atlas?.resolutionCm ?? 100)) &&
      !others.some(
        ({ rect: r }) =>
          Math.min(x + size.w, r[2]) - Math.max(x, r[0]) > 0.01 &&
          Math.min(y + size.h, r[3]) - Math.max(y, r[1]) > 0.01,
      )
    );
  };
  // A nearest place always touches a wall, a neighbor or the 5 m grid.
  const stops = (axis: 0 | 1, len: number): number[] => {
    const out = new Set<number>([near[axis]]);
    for (const r of others) {
      out.add(r.rect[axis] - len).add(r.rect[axis + 2]!);
    }
    const walls = hull.flat().map((p) => p[axis] / 100);
    const lo = walls.length > 0 ? Math.min(...walls) : Math.min(near[axis], bp.bounds[axis ? "minY" : "minX"]);
    const hi = walls.length > 0 ? Math.max(...walls) : Math.max(near[axis], bp.bounds[axis ? "maxY" : "maxX"]) + len;
    for (const wall of walls) out.add(wall).add(wall - len);
    for (let at = Math.ceil(lo / 5) * 5; at <= hi; at += 5) out.add(at);
    return [...out];
  };
  let best: [number, number] | null = null;
  let bestGap = Number.POSITIVE_INFINITY;
  const ys = stops(1, size.h);
  for (const x of stops(0, size.w)) {
    for (const y of ys) {
      const gap = Math.hypot(x - near[0], y - near[1]);
      const nearer =
        gap < bestGap || (gap === bestGap && best !== null && (y < best[1] || (y === best[1] && x < best[0])));
      if (nearer && free(x, y)) {
        best = [x, y];
        bestGap = gap;
      }
    }
  }
  return best;
}

/** Why `added` more rooms break the pack's room budget, or an empty string when they fit. */
export function roomBudgetProblem(bp: StationBlueprint, added: number): string {
  const most = bp.atlas?.maxRooms ?? null;
  return most !== null && bp.rooms.length + added > most
    ? `The station has ${bp.rooms.length} rooms and its budget allows ${most}. Raise room_budget.maximum first.`
    : "";
}

/**
 * Copy a room into the nearest free place on its deck. With no free place, or no room left in the
 * budget, nothing changes and `error` says why.
 */
export function duplicateStationRoom(
  doc: JsonValue,
  sourceRoomId: string,
): { doc: JsonValue; roomId: string; error?: string } {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  const srcEntry = asObj(entries?.[sourceRoomId]);
  const srcDef = asObj(srcEntry?.def);
  if (!entries || !srcEntry || !srcDef || asStr(srcEntry.kind) !== "room") {
    return { doc, roomId: "" };
  }

  const bp = extractStationBlueprint(doc);
  const srcRoom = bp?.rooms.find((r) => r.id === sourceRoomId) ?? null;
  const overBudget = bp ? roomBudgetProblem(bp, 1) : "";
  if (overBudget) return { doc, roomId: "", error: overBudget };

  const baseId = `${sourceRoomId}_copy`;
  let roomId = baseId;
  let suffix = 2;
  while (roomId in entries) {
    roomId = `${baseId}_${suffix}`;
    suffix++;
  }

  const clonedDef = JSON.parse(JSON.stringify(srcDef)) as Record<string, unknown>;
  const origName = asStr(clonedDef.name, sourceRoomId);
  clonedDef.name = `${origName} (Copy)`;
  if (Array.isArray(clonedDef.markers)) {
    const filtered = (clonedDef.markers as unknown[]).filter((m) => m !== "port.dock");
    if (filtered.length > 0) clonedDef.markers = filtered;
    else delete clonedDef.markers;
  }

  if (bp && srcRoom) {
    const [x0, y0, x1, y1] = srcRoom.rect;
    const w = Math.max(5, x1 - x0);
    const h = Math.max(5, y1 - y0);
    const spot = findStationSpot(doc, bp, srcRoom, { w, h }, [x1 + 5, y0]);
    if (!spot) {
      return {
        doc,
        roomId: "",
        error: `Deck ${srcRoom.floorIndex} has no free ${round1(w)} by ${round1(h)} m inside the hull.`,
      };
    }
    clonedDef.footprint = {
      rect: [spot, [round2(spot[0] + w), round2(spot[1] + h)]],
    };
  }

  entries[roomId] = { kind: "room", def: clonedDef };
  return { doc: next as JsonValue, roomId };
}

export function addStationRoom(
  doc: JsonValue,
  params: {
    id?: string;
    name: string;
    shortDesc?: string;
    desc?: string;
    kind?: string;
    access?: string;
    floorIndex: number;
    rect: Rect2D;
    markers?: string[];
    details?: Record<string, string>;
  },
): { doc: JsonValue; roomId: string } {
  const next = cloneDoc(doc);
  const entries = (asObj(next.entries) ?? {}) as Record<string, unknown>;
  next.entries = entries;
  const bp = extractStationBlueprint(doc);

  let baseId = params.id?.trim()
    ? params.id.trim().startsWith("room.")
      ? params.id.trim()
      : `room.${slugifyStationToken(params.id.trim(), "chamber")}`
    : `room.${slugifyStationToken(params.name, "chamber")}`;
  let roomId = baseId;
  let suffix = 2;
  while (roomId in entries) {
    roomId = `${baseId}_${suffix}`;
    suffix++;
  }

  const [x0, y0, x1, y1] = params.rect;
  const rx0 = Math.min(x0, x1);
  const ry0 = Math.min(y0, y1);
  const rx1 = Math.max(rx0 + 2, Math.max(x0, x1));
  const ry1 = Math.max(ry0 + 2, Math.max(y0, y1));

  const rawKind = params.kind?.trim() || (bp?.primaryStructureId ? "indoor" : "outdoor");
  const normalizedKind = VALID_ATLAS_ROOM_KINDS.includes(rawKind)
    ? rawKind
    : bp?.primaryStructureId
      ? "indoor"
      : "outdoor";
  const rawAccess = params.access?.trim() ?? "";
  const normalizedAccess =
    rawAccess === "staff"
      ? "restricted"
      : VALID_ATLAS_ROOM_ACCESS.includes(rawAccess)
        ? rawAccess
        : "";

  const def: Record<string, unknown> = {
    name: params.name.trim() || "New Compartment",
    short_desc:
      params.shortDesc?.trim() || "A newly commissioned station compartment with fresh bulkhead paint.",
    desc:
      params.desc?.trim() ||
      "Clean deck plates run between bolted service panels and bright wayfinding strips. The air smells faintly of fresh sealant and recycled coolant.",
    kind: normalizedKind,
    surface: bp?.primaryStructureId
      ? { floor: [bp.primaryStructureId, params.floorIndex] }
      : "ground",
    footprint: {
      rect: [
        [rx0, ry0],
        [rx1, ry1],
      ],
    },
    details: params.details ? { ...params.details } : {},
  };
  if (normalizedAccess) def.access = normalizedAccess;
  if (params.markers && params.markers.length > 0) def.markers = [...params.markers];
  if (bp?.primarySiteId) def.site = bp.primarySiteId;

  entries[roomId] = { kind: "room", def };
  return { doc: next as JsonValue, roomId };
}

/**
 * Bring the exits of a room that moved up to date: where the way between two decks stands and how
 * far it climbs, and how far apart two rooms of one deck are. An exit whose rooms touched before
 * and still touch keeps what its author wrote.
 */
function refreshMovedExits(
  next: Record<string, unknown>,
  before: StationBlueprint,
  roomId: string,
): void {
  const after = extractStationBlueprint(next as JsonValue);
  const oldRoom = before.rooms.find((r) => r.id === roomId);
  const newRoom = after?.rooms.find((r) => r.id === roomId);
  const entries = asObj(next.entries);
  if (!after || !oldRoom || !newRoom || !entries) return;
  const deckZ = (bp: StationBlueprint, r: StationRoomNode): number =>
    bp.decks.find((d) => d.structureId === r.structureId && d.index === r.floorIndex)?.zOffsetM ?? 0;

  for (const ex of before.exits) {
    const from = localEntryRef(ex.from, before.packId);
    const to = localEntryRef(ex.to, before.packId);
    if (from !== roomId && to !== roomId) continue;
    const def = asObj(asObj(entries[ex.id])?.def);
    if (!def) continue;
    const portal = asObj(def.portal) ?? {};
    const otherId = from === roomId ? to : from;
    const other = after.rooms.find((r) => r.id === otherId);
    if (!other) {
      // The far end is in another pack: carry this room's end of the way along with the room.
      if (!Array.isArray(portal.at)) continue;
      const by = [
        newRoom.rect[0] - oldRoom.rect[0],
        newRoom.rect[1] - oldRoom.rect[1],
        deckZ(after, newRoom) - deckZ(before, oldRoom),
      ];
      const carry = (p: unknown): unknown =>
        Array.isArray(p) ? p.map((v, i) => round2(asNum(v, 0) + (by[i] ?? 0))) : p;
      if (Array.isArray(portal.at[0])) portal.at[from === roomId ? 0 : 1] = carry(portal.at[from === roomId ? 0 : 1]);
      else portal.at = carry(portal.at);
      continue;
    }
    const wasSame = sameSurface(oldRoom, other);
    if (!sameSurface(newRoom, other)) {
      const [a, b] = from === roomId ? [newRoom, other] : [other, newRoom];
      Object.assign(portal, crossDeckPortal(after, a, b));
      if (wasSame) {
        delete portal.distance_m;
        portal.mode = climbMode(portal.dz_m as number);
      }
    } else {
      if (!oldRoom.hasRect || !newRoom.hasRect || !other.hasRect) continue;
      if (!wasSame) {
        delete portal.dz_m;
        portal.mode = "door";
      }
      delete portal.at;
      if (!rectsShareEdge(newRoom.rect, other.rect)) {
        portal.distance_m = Math.max(1, Math.round(rectEdgeDistanceM(newRoom.rect, other.rect)));
      } else if (!wasSame || !rectsShareEdge(oldRoom.rect, other.rect)) {
        delete portal.distance_m;
      }
    }
    def.portal = portal;
  }
}

/** A stair for a climb of 4 m or more, a ladder for less. */
function climbMode(dzM: number): string {
  return Math.abs(dzM) >= 4 ? "stair" : "ladder";
}

/** `at` and `dz_m` of a way between two decks: over the ground the two rooms share, if any. */
function crossDeckPortal(
  bp: StationBlueprint,
  from: StationRoomNode,
  to: StationRoomNode,
): { dz_m: number; at: number[][] } {
  const z = (r: StationRoomNode): number =>
    (bp.decks.find((d) => d.structureId === r.structureId && d.index === r.floorIndex) ??
      bp.decks.find((d) => d.index === r.floorIndex))?.zOffsetM ?? 0;
  const mid = (axis: 0 | 1): number => {
    const lo = Math.max(from.rect[axis], to.rect[axis]);
    const hi = Math.min(from.rect[axis + 2]!, to.rect[axis + 2]!);
    return round1(
      hi > lo
        ? (lo + hi) / 2
        : (from.rect[axis] + from.rect[axis + 2]! + to.rect[axis] + to.rect[axis + 2]!) / 4,
    );
  };
  return {
    dz_m: round1(z(to) - z(from)),
    at: [
      [mid(0), mid(1), round1(z(from))],
      [mid(0), mid(1), round1(z(to))],
    ],
  };
}

/**
 * Move or resize a room. The features that name it move with it, and its exits are brought up to
 * date.
 */
export function updateStationRoomRect(
  doc: JsonValue,
  roomId: string,
  rect: Rect2D,
  floorIndex?: number,
): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  const entry = asObj(entries?.[roomId]);
  const def = asObj(entry?.def);
  if (!def) return doc;

  const rx0 = Math.min(rect[0], rect[2]);
  const ry0 = Math.min(rect[1], rect[3]);
  const rx1 = Math.max(rx0 + 2, Math.max(rect[0], rect[2]));
  const ry1 = Math.max(ry0 + 2, Math.max(rect[1], rect[3]));
  const before = extractStationBlueprint(doc);

  def.footprint = {
    rect: [
      [rx0, ry0],
      [rx1, ry1],
    ],
  };

  if (typeof floorIndex === "number") {
    const surface = asObj(def.surface) ?? {};
    const existingFloor = Array.isArray(surface.floor) ? surface.floor : null;
    const structureId =
      existingFloor && typeof existingFloor[0] === "string"
        ? existingFloor[0]
        : before?.primaryStructureId ?? "";
    if (structureId) {
      surface.floor = [structureId, floorIndex];
      def.surface = surface;
    }
  }

  const old = before?.rooms.find((r) => r.id === roomId);
  if (!before || !old) return next as JsonValue;
  // A drag of one wall is a resize: what stands in the room stays where it is.
  const by = [rx0 - old.rect[0], ry0 - old.rect[1]];
  const moved = old.hasRect && round2(rx1 - old.rect[2]) === round2(by[0]!) && round2(ry1 - old.rect[3]) === round2(by[1]!);
  const shift = (p: unknown): unknown =>
    moved && Array.isArray(p) ? p.map((v, i) => round2(asNum(v, 0) + (by[i] ?? 0))) : p;
  for (const f of before.features) {
    if (localEntryRef(f.room, before.packId) !== roomId) continue;
    const fd = asObj(asObj(entries?.[f.id])?.def);
    if (!fd) continue;
    fd.surface = JSON.parse(JSON.stringify(def.surface ?? "ground"));
    if (fd.point != null) fd.point = shift(fd.point);
    for (const key of ["polyline", "polygon"]) {
      if (Array.isArray(fd[key])) fd[key] = (fd[key] as unknown[]).map(shift);
    }
  }
  refreshMovedExits(next, before, roomId);
  return next as JsonValue;
}

export function updateStationRoomMeta(
  doc: JsonValue,
  roomId: string,
  patch: {
    name?: string;
    shortDesc?: string;
    desc?: string;
    kind?: string;
    access?: string;
    markers?: string[];
    details?: Record<string, string>;
  },
): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  const entry = asObj(entries?.[roomId]);
  const def = asObj(entry?.def);
  if (!def) return doc;

  if (patch.name !== undefined) def.name = patch.name;
  if (patch.shortDesc !== undefined) def.short_desc = patch.shortDesc;
  if (patch.desc !== undefined) def.desc = patch.desc;
  if (patch.kind !== undefined && VALID_ATLAS_ROOM_KINDS.includes(patch.kind.trim())) {
    def.kind = patch.kind.trim();
  }
  if (patch.access !== undefined) {
    const cleanAccess = patch.access.trim() === "staff" ? "restricted" : patch.access.trim();
    if (cleanAccess && VALID_ATLAS_ROOM_ACCESS.includes(cleanAccess)) def.access = cleanAccess;
    else delete def.access;
  }
  if (patch.markers !== undefined) {
    if (patch.markers.length > 0) def.markers = [...patch.markers];
    else delete def.markers;
  }
  if (patch.details !== undefined) {
    def.details = { ...patch.details };
  }
  return next as JsonValue;
}

/** Take exits out of the pack, and out of the entrances that sites list. */
function dropExits(entries: Record<string, unknown>, gone: ReadonlySet<string>): void {
  for (const id of gone) delete entries[id];
  for (const raw of Object.values(entries)) {
    const def = asObj(asObj(raw)?.def);
    if (asStr(asObj(raw)?.kind) !== "site" || !Array.isArray(def?.entrances)) continue;
    def.entrances = def.entrances.filter((e) => !gone.has(e as string));
  }
}

/** Remove a room with all that names it in this pack: its exits, features, items and hooks. */
export function removeStationRoom(doc: JsonValue, roomId: string): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  if (!entries || !(roomId in entries)) return doc;
  delete entries[roomId];
  const packId = asStr(asObj(next.manifest)?.id);
  const isRoom = (ref: unknown): boolean =>
    typeof ref === "string" && localEntryRef(ref, packId) === roomId;
  const exits = new Set<string>();
  for (const [key, raw] of Object.entries(entries)) {
    const kind = asStr(asObj(raw)?.kind);
    const def = asObj(asObj(raw)?.def);
    if (kind === "exit" && (isRoom(def?.from) || isRoom(def?.to))) exits.add(key);
    else if (["feature", "item", "hook"].includes(kind) && isRoom(def?.room)) delete entries[key];
  }
  dropExits(entries, exits);
  return next as JsonValue;
}

/**
 * What goes when a room is removed, and what stays behind pointing at it: people, port roles and
 * storefronts live in other packs, so the author has to move them. Empty when nothing is bound.
 */
export function stationRoomRemovalWarnings(
  bp: StationBlueprint,
  overlays: StationOverlays | null,
  roomId: string,
): string[] {
  const here = (ref: string): boolean => localEntryRef(ref, bp.packId) === roomId;
  const items = bp.items.filter((it) => here(it.room));
  const features = bp.features.filter((f) => here(f.room)).length;
  const out: string[] = [];
  if (features > 0) out.push(`${features} feature(s) go with it`);
  if (items.length > 0) out.push(`items that go with it: ${items.map((it) => it.name).join(", ")}`);
  const npcs = (overlays?.npcs ?? []).filter((n) => here(n.room));
  if (npcs.length > 0) out.push(`people left without a room: ${npcs.map((n) => n.name).join(", ")}`);
  const roles = overlays?.roomRoles[roomId] ?? [];
  if (roles.length > 0) out.push(`port roles left without a room: ${roles.join(", ")}`);
  const vendors = (overlays?.vendors ?? []).filter(
    (v) => v.resolvedRoomId === roomId || items.some((it) => it.id === v.resolvedItemId),
  );
  if (vendors.length > 0) out.push(`storefronts left without a place: ${vendors.map((v) => v.org).join(", ")}`);
  return out;
}

export function addStationExit(
  doc: JsonValue,
  params: {
    from: string;
    to: string;
    forwardName?: string;
    reverseName?: string;
    mode?: string;
    lock?: string;
    visibility?: string;
    oneWay?: boolean;
  },
): { doc: JsonValue; exitId: string } {
  const next = cloneDoc(doc);
  const entries = (asObj(next.entries) ?? {}) as Record<string, unknown>;
  next.entries = entries;
  const bp = extractStationBlueprint(doc);

  const fromRoom = bp?.rooms.find((r) => r.id === params.from);
  const toRoom = bp?.rooms.find((r) => r.id === params.to);

  const fromSlug = slugifyStationToken(params.from.replace(/^room\./, ""), "a");
  const toSlug = slugifyStationToken(params.to.replace(/^room\./, ""), "b");
  let baseId = `exit.${fromSlug}_${toSlug}`;
  let exitId = baseId;
  let suffix = 2;
  while (exitId in entries) {
    exitId = `${baseId}_${suffix}`;
    suffix++;
  }

  const climb =
    bp && fromRoom && toRoom && !sameSurface(fromRoom, toRoom)
      ? crossDeckPortal(bp, fromRoom, toRoom)
      : null;
  const mode = params.mode || (climb ? climbMode(climb.dz_m) : "door");
  const fwdLabel =
    params.forwardName?.trim() ||
    `${toRoom?.name ?? params.to} <${toSlug.slice(0, 1).toUpperCase()}>;${toSlug}`;
  const revLabel =
    params.reverseName?.trim() ||
    `${fromRoom?.name ?? params.from} <${fromSlug.slice(0, 1).toUpperCase()}>;${fromSlug}`;

  const portal: Record<string, unknown> = { mode, ...climb };
  if (
    !climb &&
    fromRoom &&
    toRoom &&
    fromRoom.hasRect &&
    toRoom.hasRect &&
    !rectsShareEdge(fromRoom.rect, toRoom.rect)
  ) {
    portal.distance_m = Math.max(1, Math.round(rectEdgeDistanceM(fromRoom.rect, toRoom.rect)));
  }
  if (params.visibility?.trim()) portal.visibility = params.visibility.trim();

  const def: Record<string, unknown> = {
    from: params.from,
    to: params.to,
    names: params.oneWay ? [fwdLabel] : [fwdLabel, revLabel],
    portal,
  };
  // The atlas refuses an open way from public ground into a restricted room.
  const intoRestricted =
    fromRoom?.access !== toRoom?.access &&
    (toRoom?.access === "restricted" || (fromRoom?.access === "restricted" && !params.oneWay));
  const lock = params.lock?.trim() || (intoRestricted ? "staff" : "");
  if (lock) def.lock = lock;

  entries[exitId] = { kind: "exit", def };
  return { doc: next as JsonValue, exitId };
}

export function updateStationExit(
  doc: JsonValue,
  exitId: string,
  patch: {
    mode?: string;
    lock?: string;
    visibility?: string;
    names?: string[];
  },
): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  const entry = asObj(entries?.[exitId]);
  const def = asObj(entry?.def);
  if (!def) return doc;
  const portal = asObj(def.portal) ?? {};
  if (patch.mode !== undefined) portal.mode = patch.mode;
  if (patch.visibility !== undefined) {
    if (patch.visibility.trim()) portal.visibility = patch.visibility.trim();
    else delete portal.visibility;
  }
  def.portal = portal;
  if (patch.lock !== undefined) {
    if (patch.lock.trim()) def.lock = patch.lock.trim();
    else delete def.lock;
  }
  if (patch.names !== undefined) {
    def.names = patch.names.filter((s) => s.trim().length > 0);
  }
  return next as JsonValue;
}

export function removeStationExit(doc: JsonValue, exitId: string): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  if (!entries || !(exitId in entries)) return doc;
  dropExits(entries, new Set([exitId]));
  return next as JsonValue;
}

export function addStationFeature(
  doc: JsonValue,
  params: {
    featureKind: "wall" | "counter" | string;
    room?: string;
    floorIndex: number;
    polyline: Array<[number, number]>;
    blocksMovement?: boolean;
    blocksSight?: boolean;
  },
): { doc: JsonValue; featureId: string } {
  const next = cloneDoc(doc);
  const entries = (asObj(next.entries) ?? {}) as Record<string, unknown>;
  next.entries = entries;
  const bp = extractStationBlueprint(doc);

  const kindSlug = slugifyStationToken(params.featureKind, "feature");
  const roomSlug = params.room ? slugifyStationToken(params.room.replace(/^room\./, ""), "r") : "deck";
  let baseId = `feature.${kindSlug}_${roomSlug}`;
  let featureId = baseId;
  let suffix = 2;
  while (featureId in entries) {
    featureId = `${baseId}_${suffix}`;
    suffix++;
  }

  const isWall = params.featureKind === "wall";
  const def: Record<string, unknown> = {
    feature_kind: params.featureKind,
    polyline: params.polyline.map(([x, y]) => [x, y]),
    blocks: {
      movement: params.blocksMovement ?? isWall,
      sight: params.blocksSight ?? isWall,
    },
    z_range: isWall ? [0, 4.5] : [0, 1.1],
  };
  if (params.room) def.room = params.room;
  def.surface = bp?.primaryStructureId
    ? { floor: [bp.primaryStructureId, params.floorIndex] }
    : "ground";
  entries[featureId] = { kind: "feature", def };
  return { doc: next as JsonValue, featureId };
}

export function removeStationFeature(doc: JsonValue, featureId: string): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  if (!entries || !(featureId in entries)) return doc;
  delete entries[featureId];
  return next as JsonValue;
}

export function addStationStorefrontItem(
  doc: JsonValue,
  params: { id?: string; name: string; desc: string; room: string },
): { doc: JsonValue; itemId: string } {
  const next = cloneDoc(doc);
  const entries = (asObj(next.entries) ?? {}) as Record<string, unknown>;
  next.entries = entries;

  const baseId = params.id?.trim()
    ? params.id.trim().startsWith("item.")
      ? params.id.trim()
      : `item.${slugifyStationToken(params.id.trim(), "storefront")}`
    : `item.${slugifyStationToken(params.name, "storefront")}`;
  let itemId = baseId;
  let suffix = 2;
  while (itemId in entries) {
    itemId = `${baseId}_${suffix}`;
    suffix++;
  }

  entries[itemId] = {
    kind: "item",
    def: {
      name: params.name.trim() || "Storefront Manifold",
      desc: params.desc.trim() || "Tagged cargo manifold feeding the public board.",
      room: params.room,
    },
  };
  return { doc: next as JsonValue, itemId };
}

export function updateStationStorefrontItem(
  doc: JsonValue,
  itemId: string,
  patch: { name?: string; desc?: string; room?: string },
): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  const entry = asObj(entries?.[itemId]);
  const def = asObj(entry?.def);
  if (!entry || !def || asStr(entry.kind) !== "item") return doc;
  if (patch.name !== undefined) def.name = patch.name;
  if (patch.desc !== undefined) def.desc = patch.desc;
  if (patch.room !== undefined && patch.room.trim()) def.room = patch.room.trim();
  return next as JsonValue;
}

export function removeStationStorefrontItem(doc: JsonValue, itemId: string): JsonValue {
  const next = cloneDoc(doc);
  const entries = asObj(next.entries);
  if (!entries || !(itemId in entries)) return doc;
  delete entries[itemId];
  return next as JsonValue;
}

// ---------------------------------------------------------------------------
// Companion Cast (`cast/<station>.json`) & Lane (`lane/ceres_phobos.json`) Edits
// ---------------------------------------------------------------------------

export function upsertStationNpcInCastDoc(
  castDoc: JsonValue,
  stationPackId: string,
  params: {
    entryId?: string;
    name: string;
    room: string;
    tier: string;
    persona: string;
    background?: string;
    speechStyle?: string;
    interfaces?: string[];
    commandRefs?: string[];
  },
): { doc: JsonValue; entryId: string } {
  const next = cloneDoc(castDoc);
  const entries = (asObj(next.entries) ?? {}) as Record<string, unknown>;
  next.entries = entries;

  let entryId = params.entryId?.trim() ?? "";
  if (!entryId) {
    const base = `npc.${slugifyStationToken(params.name, "clerk")}`;
    entryId = base;
    let suffix = 2;
    while (entryId in entries) {
      entryId = `${base}_${suffix}`;
      suffix++;
    }
  } else if (!entryId.startsWith("npc.")) {
    entryId = `npc.${slugifyStationToken(entryId, "clerk")}`;
  }

  const existing = asObj(asObj(entries[entryId])?.def);
  const existingProfile = asObj(existing?.profile) ?? {};

  const nextBackground =
    params.background !== undefined && params.background.trim().length > 0
      ? params.background.trim()
      : asStr(existingProfile.background) ||
        "Assigned to the station desk and familiar with port traffic.";
  const nextSpeechStyle =
    params.speechStyle !== undefined && params.speechStyle.trim().length > 0
      ? params.speechStyle.trim()
      : asStr(existingProfile.speech_style) || "Concise, direct dockside register.";

  const profile: Record<string, unknown> = {
    ...existingProfile,
    persona:
      params.persona.trim() ||
      asStr(existingProfile.persona) ||
      "Practical station specialist who keeps the ledger moving.",
    background: nextBackground,
    speech_style: nextSpeechStyle,
    knows: Array.isArray(existingProfile.knows)
      ? existingProfile.knows
      : ["Station berth procedures and local desk postings."],
    does_not_know: Array.isArray(existingProfile.does_not_know)
      ? existingProfile.does_not_know
      : ["Unpublished council deliberations."],
    fallback: Array.isArray(existingProfile.fallback)
      ? existingProfile.fallback
      : ["Check the public board for current figures."],
  };
  if (params.interfaces !== undefined) {
    if (params.interfaces.length > 0) profile.interfaces = [...params.interfaces];
    else delete profile.interfaces;
  }
  if (params.commandRefs !== undefined) {
    if (params.commandRefs.length > 0) profile.command_refs = [...params.commandRefs];
    else delete profile.command_refs;
  }

  const normalizedTier =
    params.tier === "major" || params.tier === "minor" || params.tier === "extra"
      ? params.tier
      : existing?.tier === "major" || existing?.tier === "minor" || existing?.tier === "extra"
        ? (existing.tier as string)
        : "minor";

  const def: Record<string, unknown> = {
    ...(existing ?? {}),
    name: params.name.trim() || "Station Clerk",
    room_pack: stationPackId,
    room: params.room,
    tier: normalizedTier,
    profile,
  };
  if (!Array.isArray(def.tags)) def.tags = ["corridor_trade"];

  entries[entryId] = { kind: "npc", def };
  return { doc: next as JsonValue, entryId };
}

/**
 * One stock, ask or bid row with the edited fields written over the authored row. The overlay reads
 * only the fields it shows, so a row built from it alone would drop the rest (a bid's daily
 * `refresh` and its `as` name). A field the authored row left out stays out while it still holds
 * the value the overlay assumed for it.
 */
function patchVendorRow(
  authored: Record<string, unknown> | undefined,
  fields: ReadonlyArray<{ key: string; value: number | string | undefined; assumed?: number }>,
  boards?: readonly string[],
): Record<string, unknown> {
  const row: Record<string, unknown> = { ...(authored ?? {}) };
  for (const { key, value, assumed } of fields) {
    if (value === undefined) continue;
    if (authored && !(key in authored) && value === assumed) continue;
    row[key] = value;
  }
  if (boards) {
    if (boards.length > 0) row.boards = [...boards];
    else if (asStrArray(authored?.boards).length > 0) delete row.boards;
  }
  return row;
}

/**
 * Pair each edited line with the authored row it came from: the row at the same place when it
 * names the same good, else the first unclaimed row for that good. A line with no pair is new.
 */
function pairVendorRows<T extends { good: string }>(
  lines: readonly T[],
  rawRows: unknown,
): Array<{ line: T; authored: Record<string, unknown> | undefined }> {
  const rows = (Array.isArray(rawRows) ? rawRows : [])
    .map((raw) => asObj(raw))
    .filter((row): row is Record<string, unknown> => row !== null);
  const claimed = new Set<number>();
  const paired = lines.map((line, i) => {
    const same = rows[i] !== undefined && asStr(rows[i].good) === line.good;
    if (same) claimed.add(i);
    return { line, authored: same ? rows[i] : undefined };
  });
  return paired.map((pair) => {
    if (pair.authored) return pair;
    const idx = rows.findIndex((row, i) => !claimed.has(i) && asStr(row.good) === pair.line.good);
    if (idx < 0) return pair;
    claimed.add(idx);
    return { line: pair.line, authored: rows[idx] };
  });
}

export function upsertStationStorefrontInLaneDoc(
  laneDoc: JsonValue,
  portId: string,
  vendorIndex: number | null,
  params: {
    org: string;
    storefront: string;
    signatory: string;
    agent?: string;
    stock: VendorStockLine[];
    asks: VendorQuoteLine[];
    bids: VendorQuoteLine[];
  },
): JsonValue {
  const next = cloneDoc(laneDoc);
  const entries = asObj(next.entries);
  const portEntry = asObj(entries?.[portId]);
  const def = asObj(portEntry?.def);
  if (!def) return laneDoc;

  const vendors = Array.isArray(def.vendors) ? [...(def.vendors as Array<Record<string, unknown>>)] : [];
  const isAuthored = vendorIndex !== null && vendorIndex >= 0 && vendorIndex < vendors.length;
  const existing = isAuthored ? (asObj(vendors[vendorIndex]) ?? {}) : {};

  const updated: Record<string, unknown> = {
    ...existing,
    org: params.org.trim(),
    storefront: params.storefront.trim(),
    agent: params.agent?.trim() || asStr(existing.agent, `${portId}.clerk`),
    signatory: params.signatory.trim(),
    stock: pairVendorRows(params.stock, existing.stock).map(({ line, authored }) =>
      patchVendorRow(authored, [
        { key: "good", value: line.good },
        { key: "qty", value: line.qty, assumed: 0 },
        { key: "grade", value: line.grade, assumed: 50 },
        { key: "issue", value: line.issue, assumed: 1 },
      ]),
    ),
    asks: pairVendorRows(params.asks, existing.asks).map(({ line, authored }) =>
      patchVendorRow(
        authored,
        [
          { key: "good", value: line.good },
          { key: "price_major", value: line.priceMajor, assumed: 0 },
        ],
        line.boards,
      ),
    ),
    bids: pairVendorRows(params.bids, existing.bids).map(({ line, authored }) =>
      patchVendorRow(
        authored,
        [
          { key: "good", value: line.good },
          { key: "price_major", value: line.priceMajor, assumed: 0 },
          { key: "intake", value: line.intake ?? (authored ? undefined : 100) },
        ],
        line.boards,
      ),
    ),
  };
  // A list that the authored vendor left out stays out while it is empty.
  for (const key of ["stock", "asks", "bids"]) {
    if (isAuthored && !(key in existing) && (updated[key] as unknown[]).length === 0) {
      delete updated[key];
    }
  }

  if (isAuthored) {
    vendors[vendorIndex] = updated;
  } else {
    vendors.push(updated);
  }
  def.vendors = vendors;
  return next as JsonValue;
}

export function reassignStationNpcRoom(
  castDoc: JsonValue,
  entryId: string,
  targetRoomId: string,
): JsonValue {
  const cleanId = entryId.trim();
  const cleanRoom = targetRoomId.trim();
  if (!cleanId || !cleanRoom) return castDoc;
  const next = cloneDoc(castDoc);
  const entries = asObj(next.entries);
  const entry = asObj(entries?.[cleanId]);
  const def = asObj(entry?.def);
  if (!entry || !def || asStr(entry.kind) !== "npc") return castDoc;
  def.room = cleanRoom;
  return next as JsonValue;
}

export function removeStationNpcInCastDoc(
  castDoc: JsonValue,
  entryId: string,
): JsonValue {
  const cleanId = entryId.trim();
  if (!cleanId) return castDoc;
  const next = cloneDoc(castDoc);
  const entries = asObj(next.entries);
  if (!entries || !(cleanId in entries)) return castDoc;
  delete entries[cleanId];
  return next as JsonValue;
}

export function resolveStorefrontRefForRoom(
  blueprint: StationBlueprint,
  roomId: string,
): string {
  const roomItem = blueprint.items.find((it) => it.room === roomId);
  return `${blueprint.packId}.${roomItem ? roomItem.id : roomId}`;
}

export function reassignStationVendorStorefront(
  laneDoc: JsonValue,
  portId: string,
  vendorIndex: number,
  patch: { storefront?: string; signatory?: string },
): JsonValue {
  const next = cloneDoc(laneDoc);
  const entries = asObj(next.entries);
  const portEntry = asObj(entries?.[portId]);
  const def = asObj(portEntry?.def);
  if (!def || !Array.isArray(def.vendors)) return laneDoc;
  if (vendorIndex < 0 || vendorIndex >= def.vendors.length) return laneDoc;
  const vendor = asObj(def.vendors[vendorIndex]);
  if (!vendor) return laneDoc;
  if (patch.storefront !== undefined && patch.storefront.trim()) {
    vendor.storefront = patch.storefront.trim();
  }
  if (patch.signatory !== undefined) {
    vendor.signatory = patch.signatory.trim();
  }
  return next as JsonValue;
}

export function removeStationStorefrontInLaneDoc(
  laneDoc: JsonValue,
  portId: string,
  vendorIndex: number,
): JsonValue {
  const next = cloneDoc(laneDoc);
  const entries = asObj(next.entries);
  const portEntry = asObj(entries?.[portId]);
  const def = asObj(portEntry?.def);
  if (!def || !Array.isArray(def.vendors)) return laneDoc;
  if (vendorIndex < 0 || vendorIndex >= def.vendors.length) return laneDoc;
  def.vendors.splice(vendorIndex, 1);
  return next as JsonValue;
}
