// The atlas validator's refusals for a neighborhood pack, checked in the client.
//
// The judge is `crates/mush-atlas/src/validate.rs` (`schema`, `geometry`, `topology`
// and `budgets`) with the shapes of `crates/mush-atlas/src/def.rs` and the integer
// geometry of `crates/mush-atlas/src/geom.rs`. This file copies the rules one pack
// can answer for alone. Rules that need the live world (rooms, titled ground and
// access points of other packs) stay with the server.
// The Unity twin is TacSimStationAtlasRules.cs.
import type { JsonValue } from "../proto";
import type { StationValidationIssue } from "./station-layout-editor";

/** A closed ring of whole-centimeter points. */
export type AtlasRing = Array<[number, number]>;

/** What the layout tools need to know about the ground a room may stand on. */
export interface StationAtlasFacts {
  issues: StationValidationIssue[];
  /** `resolution_cm` of the neighborhood: two rooms overlap when they share a cell of it. */
  resolutionCm: number;
  /** `room_budget.maximum`, or null when the pack states none. */
  maxRooms: number | null;
  /** The footprint of every room that has a good one. */
  roomRings: Map<string, AtlasRing>;
}

type Obj = Record<string, unknown>;
type Check = (v: unknown) => boolean;

/** `record.rs` `PortalMode`. */
export const ATLAS_PORTAL_MODES: readonly string[] = [
  "door", "gate", "stair", "ramp", "ladder", "hatch", "open",
];
/** `record.rs` `FeatureKind`. */
const FEATURE_KINDS = [
  "wall", "door", "window", "gate", "counter", "tree", "rail", "crater", "platform", "other",
];
/** `apply.rs` `ROOM_FLAGS` and `ITEM_FLAGS`. */
const ROOM_FLAGS = ["outdoors", "sheltered", "dark", "safe", "jump_ok"];
const ITEM_FLAGS = ["enter_ok", "opaque", "sticky", "safe"];

/** The kinds that an applier owns: `apply.rs` `KINDS`, and `mush-npc/src/content.rs`. */
export const ATLAS_ENTRY_KINDS: readonly string[] = [
  "region", "heightfield", "locality", "checkpoint", "connection", "neighborhood", "site",
  "structure", "room", "feature", "item", "exit", "hook", "secret", "npc", "lore",
];
/** The kinds of the game's own appliers, `tacsim/src/content.rs` `register_appliers`. */
const GAME_ENTRY_KINDS = [
  "location", "route", "arena", "port", "regions", "relay_network", "passenger", "crew_offer",
  "quest", "commodity", "recipe", "hardware_recipe", "hardware_catalogue", "deposit", "facility",
  "formation", "body", "unit", "weapon", "ammunition", "sensor", "core", "plant", "resolution",
];

const MAX_COORD_M = 1_000_000; // geom.rs
const MAX_POLYGON_POINTS = 64; // geom.rs
const MAX_FLOORS = 64; // record.rs
const MAX_FEATURES_PER_ROOM = 64; // validate.rs
const MAX_NPCS_PER_PACK = 32; // validate.rs
const MAX_LORE_BYTES = 16 * 1024; // validate.rs
const MAX_TEXT_BYTES = 8 * 1024; // record.rs
const MAX_SECRET_BYTES = 4 * 1024; // record.rs
const MAX_AMBIENCE_LINES = 24; // def.rs
const MAX_AMBIENCE_LINE_BYTES = 512; // def.rs

function asObj(v: unknown): Obj | null {
  return v && typeof v === "object" && !Array.isArray(v) ? (v as Obj) : null;
}

const bytes = (s: string): number => new TextEncoder().encode(s).length;

// ---- def.rs: the shape of each entry ----------------------------------------

const any: Check = () => true;
const str: Check = (v) => typeof v === "string";
const num: Check = (v) => typeof v === "number" && Number.isFinite(v);
const bool: Check = (v) => typeof v === "boolean";
const int = (min: number, max: number): Check => (v) =>
  Number.isInteger(v) && (v as number) >= min && (v as number) <= max;
const oneOf = (words: readonly string[]): Check => (v) =>
  typeof v === "string" && words.includes(v);
const list = (item: Check): Check => (v) => Array.isArray(v) && v.every(item);
const tuple = (n: number): Check => (v) => Array.isArray(v) && v.length === n && v.every(num);
const orNull = (c: Check): Check => (v) => v === null || c(v);
const strMap: Check = (v) => {
  const o = asObj(v);
  return o !== null && Object.values(o).every(str);
};
const u32 = int(0, 4_294_967_295);
const i16 = int(-32_768, 32_767);
const surface: Check = (v) => {
  if (v === "ground") return true;
  const o = asObj(v);
  const floor = o?.floor;
  return (
    o !== null &&
    Object.keys(o).length === 1 &&
    Array.isArray(floor) &&
    floor.length === 2 &&
    str(floor[0]) &&
    i16(floor[1])
  );
};
const ring: Check = (v) => polygonRing(v) !== null;
const portalAt: Check = (v) =>
  tuple(3)(v) || (Array.isArray(v) && v.length === 2 && v.every(tuple(3)));

interface DefShape {
  required: Record<string, Check>;
  optional: Record<string, Check>;
}

const shape = (required: Record<string, Check>, optional: Record<string, Check> = {}): DefShape => ({
  required,
  optional,
});
const nested = (s: DefShape): Check => (v) => {
  const o = asObj(v);
  return o !== null && shapeProblem(o, s) === null;
};

const PORTAL = shape(
  {},
  {
    // The mode has a finding of its own.
    mode: any,
    at: orNull(portalAt),
    dz_m: num,
    distance_m: orNull(u32),
    visibility: oneOf(["public", "hidden"]),
    timed: list(str),
  },
);

// A field checked with `any` has its own finding in `validateStationBlueprint`.
const DEFS: Record<string, DefShape> = {
  neighborhood: shape(
    {
      region: str,
      locality: str,
      name: str,
      setting: str,
      footprint: ring,
      room_budget: nested(shape({ target: u32, maximum: u32 })),
    },
    {
      representation: oneOf(["authored", "implicit"]),
      hydration: nested(shape({}, { enabled: bool, max_player_sites: u32 })),
      resolution_cm: int(0, 65_535),
      theme: orNull((v) => asObj(v) !== null),
      ambience: list(str),
    },
  ),
  site: shape(
    { name: str, site_kind: str, footprint: ring },
    { entrances: list(str), theme: orNull((v) => asObj(v) !== null) },
  ),
  structure: shape({
    site: str,
    footprint: ring,
    floors: list(
      nested(shape({ index: i16 }, { z_offset_m: num, height_m: num, name: orNull(str) })),
    ),
  }),
  room: shape(
    { name: str, footprint: any },
    {
      surface: any,
      desc: str,
      site: orNull(str),
      kind: any,
      access: any,
      details: strMap,
      flags: list(str),
      markers: list(str),
      short_desc: str,
    },
  ),
  exit: shape(
    {},
    { from: str, to: str, names: list(str), portal: nested(PORTAL), lock: orNull(str), desc: orNull(str) },
  ),
  feature: shape(
    { feature_kind: oneOf(FEATURE_KINDS), surface },
    {
      polyline: orNull(list(tuple(2))),
      polygon: orNull(ring),
      point: orNull(tuple(2)),
      z_range: tuple(2),
      blocks: nested(shape({}, { movement: bool, sight: bool })),
      raise_cm: int(-2_147_483_648, 2_147_483_647),
      room: orNull(str),
    },
  ),
  item: shape(
    { name: str },
    { room: str, desc: str, details: strMap, flags: list(str), interior: bool },
  ),
  hook: shape({ name: str, text: str }, { room: orNull(str) }),
  secret: shape({ truth: str }, { reveal: oneOf(["staff", "never"]), about: list(str) }),
};

/** The first way `def` fails to decode (`deny_unknown_fields`), or null. */
function shapeProblem(def: Obj, s: DefShape): string | null {
  for (const [field, check] of Object.entries(s.required)) {
    if (def[field] === undefined) return `has no \`${field}\``;
    if (!check(def[field])) return `has a bad \`${field}\``;
  }
  for (const [field, value] of Object.entries(def)) {
    if (field in s.required) continue;
    const check = s.optional[field];
    if (!check) return `has an unknown field \`${field}\``;
    if (!check(value)) return `has a bad \`${field}\``;
  }
  return null;
}

// ---- geom.rs: footprints in whole centimeters -------------------------------

function toCm(m: unknown): number | null {
  return num(m) && Math.abs(m as number) <= MAX_COORD_M
    ? Math.sign(m as number) * Math.round(Math.abs(m as number) * 100)
    : null;
}

/** `Polygon2::to_cm`: 3 to 64 points around some area. */
function polygonRing(raw: unknown): AtlasRing | null {
  if (!Array.isArray(raw) || raw.length < 3 || raw.length > MAX_POLYGON_POINTS) return null;
  const out: AtlasRing = [];
  for (const p of raw) {
    if (!tuple(2)(p)) return null;
    const x = toCm((p as number[])[0]);
    const y = toCm((p as number[])[1]);
    if (x === null || y === null) return null;
    out.push([x, y]);
  }
  let twiceArea = 0;
  for (const [a, b] of edges(out)) twiceArea += a[0] * b[1] - b[0] * a[1];
  return twiceArea === 0 ? null : out;
}

/** The ring of a rectangle in meters, corners in any order; null when a side is zero. */
export function rectRing(x0: number, y0: number, x1: number, y1: number): AtlasRing | null {
  const lx = Math.min(x0, x1);
  const ly = Math.min(y0, y1);
  const hx = Math.max(x0, x1);
  const hy = Math.max(y0, y1);
  return polygonRing([[lx, ly], [hx, ly], [hx, hy], [lx, hy]]);
}

/** A room's `footprint` as a ring; an anchor's disc is a 16-gon, as in geom.rs. */
export function footprintRing(raw: unknown): AtlasRing | null {
  const fp = asObj(raw);
  if (!fp || Object.keys(fp).length !== 1) return null;
  if (fp.polygon !== undefined) return polygonRing(fp.polygon);
  if (Array.isArray(fp.rect)) {
    const [a, b] = fp.rect as number[][];
    if (fp.rect.length !== 2 || !tuple(2)(a) || !tuple(2)(b)) return null;
    return rectRing(a![0]!, a![1]!, b![0]!, b![1]!);
  }
  const anchor = asObj(fp.anchor);
  if (!anchor || !tuple(2)(anchor.point)) return null;
  const [x, y] = (anchor.point as number[]).map(toCm);
  const r = toCm(anchor.radius_m);
  if (x == null || y == null || r === null || r <= 0) return null;
  return Array.from({ length: 16 }, (_, i): [number, number] => {
    const angle = (i * 2 * Math.PI) / 16;
    return [x + Math.round(r * Math.cos(angle)), y + Math.round(r * Math.sin(angle))];
  });
}

function edges(r: AtlasRing): Array<[[number, number], [number, number]]> {
  return r.map((a, i) => [a, r[(i + 1) % r.length]!]);
}

const cross = (a: number[], b: number[], c: number[]): number =>
  (b[0]! - a[0]!) * (c[1]! - a[1]!) - (b[1]! - a[1]!) * (c[0]! - a[0]!);

function onSegment(a: number[], b: number[], p: number[]): boolean {
  return (
    cross(a, b, p) === 0 &&
    p[0]! >= Math.min(a[0]!, b[0]!) &&
    p[0]! <= Math.max(a[0]!, b[0]!) &&
    p[1]! >= Math.min(a[1]!, b[1]!) &&
    p[1]! <= Math.max(a[1]!, b[1]!)
  );
}

const onBoundary = (r: AtlasRing, p: number[]): boolean =>
  edges(r).some(([a, b]) => onSegment(a, b, p));

/** Even-odd test; a point on a right-hand or top edge is outside (`PolygonCm::contains`). */
function ringContains(r: AtlasRing, p: number[]): boolean {
  let inside = false;
  for (const [a, b] of edges(r)) {
    if (a[1] > p[1]! === b[1] > p[1]!) continue;
    const side = cross(a, b, p);
    if (b[1] > a[1] ? side > 0 : side < 0) inside = !inside;
  }
  return inside;
}

/** `validate.rs` `point_in_or_on`. */
function pointInOrOn(r: AtlasRing, p: number[]): boolean {
  return onBoundary(r, p) || ringContains(r, p);
}

/** `validate.rs` `inside`: whether `inner` lies wholly in or on `outer`, notches included. */
export function ringInside(outer: AtlasRing, inner: AtlasRing): boolean {
  if (!inner.every((p) => pointInOrOn(outer, p))) return false;
  for (const [a, b] of edges(inner)) {
    for (const [c, d] of edges(outer)) {
      if (
        cross(a, b, c) * cross(a, b, d) < 0 &&
        cross(c, d, a) * cross(c, d, b) < 0
      ) {
        return false;
      }
    }
    const along = (p: number[]): number => Math.abs(p[0]! - a[0]) + Math.abs(p[1]! - a[1]);
    const splits = [a, b, ...outer.filter((v) => onSegment(a, b, v))].sort(
      (p, q) => along(p) - along(q),
    );
    for (let i = 1; i < splits.length; i++) {
      const p = splits[i - 1]!;
      const q = splits[i]!;
      if (!pointInOrOn(outer, [(p[0] + q[0]) / 2, (p[1] + q[1]) / 2])) return false;
    }
  }
  return !outer.some((v) => ringContains(inner, v) && !onBoundary(inner, v));
}

function ringBox(r: AtlasRing): [number, number, number, number] {
  const xs = r.map((p) => p[0]);
  const ys = r.map((p) => p[1]);
  return [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)];
}

/** `raster.rs` `overlap`: whether the center of one cell lies in both shapes. */
export function ringsOverlap(a: AtlasRing, b: AtlasRing, resolutionCm: number): boolean {
  const A = ringBox(a);
  const B = ringBox(b);
  const res = Math.max(1, resolutionCm);
  const originX = Math.min(A[0], B[0]);
  const originY = Math.min(A[1], B[1]);
  const first = (lo: number, origin: number): number =>
    origin + (Math.max(0, Math.floor((lo - origin) / res)) + 0.5) * res;
  const hiX = Math.min(A[2], B[2]);
  const hiY = Math.min(A[3], B[3]);
  for (let y = first(Math.max(A[1], B[1]), originY); y <= hiY; y += res) {
    for (let x = first(Math.max(A[0], B[0]), originX); x <= hiX; x += res) {
      if (ringContains(a, [x, y]) && ringContains(b, [x, y])) return true;
    }
  }
  return false;
}

/** `PolygonCm::shared_edge`: whether two footprints share a stretch of wall. */
function ringsShareEdge(a: AtlasRing, b: AtlasRing): boolean {
  return edges(a).some(([p, q]) =>
    edges(b).some(([c, d]) => {
      if (cross(p, q, c) !== 0 || cross(p, q, d) !== 0) return false;
      const axis = Math.abs(q[0] - p[0]) >= Math.abs(q[1] - p[1]) ? 0 : 1;
      return (
        Math.max(Math.min(p[axis], q[axis]), Math.min(c[axis], d[axis])) <
        Math.min(Math.max(p[axis], q[axis]), Math.max(c[axis], d[axis]))
      );
    }),
  );
}

// ---- validate.rs: the pack --------------------------------------------------

/**
 * The entry of this pack that `ref` names, as `Run::resolve` finds it: the bare id,
 * or the id behind this pack's own prefix. Anything else comes back unchanged.
 */
export function localEntryRef(ref: string, packId: string): string {
  const r = ref.trim();
  return packId && r.startsWith(`${packId}.`) ? r.slice(packId.length + 1) : r;
}

/** The rings a room on this ground must stay inside: neighborhood, site and structure. */
export function stationHullRings(doc: JsonValue, siteId: string, structureId: string): AtlasRing[] {
  const entries = Object.entries(asObj(asObj(doc)?.entries) ?? {});
  return entries.flatMap(([id, raw]) => {
    const entry = asObj(raw);
    if (entry?.kind !== "neighborhood" && id !== siteId && id !== structureId) return [];
    const r = polygonRing(asObj(entry?.def)?.footprint);
    return r ? [r] : [];
  });
}

/** Every refusal of the atlas validator that this pack shows on its own. */
export function stationAtlasFacts(doc: JsonValue | null): StationAtlasFacts {
  const root = asObj(doc);
  const manifest = asObj(root?.manifest);
  const entries = asObj(root?.entries) ?? {};
  const packId = str(manifest?.id) ? (manifest!.id as string) : "";
  const requires = (Array.isArray(manifest?.requires) ? manifest.requires : [])
    .map((r) => asObj(r)?.id)
    .filter((id): id is string => typeof id === "string");

  const issues: StationValidationIssue[] = [];
  const refuse = (code: string, message: string, focusId?: string): void => {
    issues.push({ severity: "error", code, message, focusId });
  };

  const byKind = new Map<string, Array<[string, Obj]>>();
  const kindOf = new Map<string, string>();
  for (const [id, raw] of Object.entries(entries)) {
    const entry = asObj(raw);
    const kind = str(entry?.kind) ? (entry!.kind as string) : "";
    const def = asObj(entry?.def) ?? {};
    kindOf.set(id, kind);
    if (!byKind.has(kind)) byKind.set(kind, []);
    byKind.get(kind)!.push([id, def]);
  }
  const all = (kind: string): Array<[string, Obj]> => byKind.get(kind) ?? [];
  const defs = (kind: string): Map<string, Obj> => new Map(all(kind));

  // schema.kind
  for (const [id, kind] of kindOf) {
    if (!ATLAS_ENTRY_KINDS.includes(kind) && !GAME_ENTRY_KINDS.includes(kind)) {
      refuse("unknown_kind", `Entry ${id} has kind "${kind}", which nothing on the server owns.`, id);
    }
  }

  // schema.decode
  for (const [kind, s] of Object.entries(DEFS)) {
    for (const [id, def] of all(kind)) {
      const problem = shapeProblem(def, s);
      if (problem) refuse("schema_decode", `${kind} ${id} ${problem}.`, id);
    }
  }
  const neighborhoods = all("neighborhood");
  if (neighborhoods.length !== 1) {
    refuse(
      "neighborhood_count",
      `A neighborhood pack has exactly one neighborhood entry; this one has ${neighborhoods.length}.`,
    );
  }

  // schema.reference. A reference into a required pack is the server's to check.
  const foreign = (ref: string): boolean => requires.some((r) => ref.startsWith(`${r}.`));
  const require = (id: string, field: string, raw: unknown, kind: string): string | null => {
    if (typeof raw !== "string") return null;
    const ref = localEntryRef(raw, packId);
    if (kindOf.get(ref) === kind) return ref;
    if (kind === "room" && ref === "limbo") return ref;
    if (!kindOf.has(ref) && foreign(ref)) return null;
    // Region and locality live in a required pack, and a bare id may name one there.
    if ((kind === "region" || kind === "locality") && !kindOf.has(ref) && requires.length > 0) {
      return null;
    }
    const code = field === "room" ? "dangling_feature_room" : "dangling_reference";
    refuse(code, `${id} names ${kind} "${raw}", which is not in this pack or one it requires.`, id);
    return null;
  };
  const siteDefs = defs("site");
  const structDefs = defs("structure");
  const roomDefs = defs("room");
  for (const [id, def] of neighborhoods) {
    require(id, "region", def.region, "region");
    require(id, "locality", def.locality, "locality");
  }
  for (const [id, def] of all("locality")) require(id, "region", def.region, "region");
  for (const [id, def] of all("structure")) require(id, "site", def.site, "site");
  for (const [id, def] of all("site")) {
    for (const e of Array.isArray(def.entrances) ? def.entrances : []) {
      if (typeof e === "string" && kindOf.get(e) !== "exit") {
        refuse("dangling_entrance", `Site ${id} names entrance "${e}", which is not an exit of this pack.`, id);
      }
    }
  }
  const structureOf = new Map<string, string>();
  for (const [id, def] of all("room")) {
    require(id, "site", def.site, "site");
    const floor = asObj(def.surface)?.floor;
    if (!Array.isArray(floor)) continue;
    const structure = require(id, "surface", floor[0], "structure");
    if (!structure) continue;
    structureOf.set(id, structure);
    const floors = structDefs.get(structure)?.floors;
    if (!Array.isArray(floors) || !floors.some((f) => asObj(f)?.index === floor[1])) {
      refuse("missing_floor", `Room ${id} stands on floor ${String(floor[1])}, which ${structure} does not declare.`, id);
    }
  }
  for (const kind of ["feature", "hook"]) {
    for (const [id, def] of all(kind)) require(id, "room", def.room, "room");
  }
  for (const [id, def] of all("npc")) {
    if (typeof def.room !== "string") refuse("schema_decode", `Person ${id} stands in no room.`, id);
    else if (def.room_pack == null) require(id, "npc room", def.room, "room");
  }
  // An exit into another pack needs that pack in `requires`.
  for (const [id, def] of all("exit")) {
    for (const raw of [def.from, def.to]) {
      if (typeof raw !== "string") continue;
      const ref = localEntryRef(raw, packId);
      if (ref.startsWith("neighborhood.") && !foreign(ref)) {
        refuse("undeclared_requirement", `Exit ${id} leads to "${raw}", whose pack is not in this pack's requirements.`, id);
      }
    }
  }
  // schema.flag
  for (const [kind, allowed] of [["room", ROOM_FLAGS], ["item", ITEM_FLAGS]] as const) {
    for (const [id, def] of all(kind)) {
      for (const f of Array.isArray(def.flags) ? def.flags : []) {
        if (typeof f === "string" && !allowed.includes(f.trim().toLowerCase())) {
          refuse("invalid_flag", `${kind} ${id} sets flag "${f}" (allowed: ${allowed.join(", ")}).`, id);
        }
      }
    }
  }
  for (const [id, def] of all("exit")) {
    const mode = asObj(def.portal)?.mode;
    if (mode !== undefined && !oneOf(ATLAS_PORTAL_MODES)(mode)) {
      refuse(
        "invalid_exit_mode",
        `Exit ${id} has mode "${String(mode)}" (allowed: ${ATLAS_PORTAL_MODES.join(", ")}).`,
        id,
      );
    }
  }

  // geometry
  const nb = neighborhoods[0]?.[1];
  const nbRing = polygonRing(nb?.footprint);
  const resolutionCm = int(1, 65_535)(nb?.resolution_cm) ? (nb!.resolution_cm as number) : 100;
  const outside = (id: string, what: string): void =>
    refuse("outside_hull", `${id} leaves ${what}.`, id);
  const siteRings = all("site").flatMap(([id, def]): Array<[string, AtlasRing]> => {
    const r = polygonRing(def.footprint);
    return r ? [[id, r]] : [];
  });
  siteRings.forEach(([id, r], n) => {
    if (nbRing && !ringInside(nbRing, r)) outside(id, "the neighborhood footprint");
    for (const [otherId, other] of siteRings.slice(n + 1)) {
      if (ringsOverlap(r, other, resolutionCm)) {
        refuse("site_overlap", `Site ${otherId} overlaps site ${id}.`, otherId);
      }
    }
  });
  const ringOfSite = new Map(siteRings);
  for (const [id, def] of all("structure")) {
    const r = polygonRing(def.footprint);
    const site = typeof def.site === "string" ? ringOfSite.get(localEntryRef(def.site, packId)) : undefined;
    if (r && site && !ringInside(site, r)) outside(id, `site ${String(def.site)}`);
    const floors = (Array.isArray(def.floors) ? def.floors : []).map(asObj);
    let bad = floors.length === 0 || floors.length > MAX_FLOORS;
    let last: [number, number] | null = null;
    for (const f of floors) {
      const index = Number(f?.index ?? 0);
      const z = Number(f?.z_offset_m ?? 0);
      if (Number(f?.height_m ?? 3) <= 0) bad = true;
      if (last && (index <= last[0] || z <= last[1])) bad = true;
      last = [index, z];
    }
    if (bad) {
      refuse(
        "invalid_floors",
        `Structure ${id} needs 1 to ${MAX_FLOORS} floors in rising index order, each higher than the last and with a positive height.`,
        id,
      );
    }
  }
  const roomRings = new Map<string, AtlasRing>();
  for (const [id, def] of all("room")) {
    const r = footprintRing(def.footprint);
    if (!r) {
      // A rectangle with no area has its own finding.
      if (def.footprint !== undefined && !Array.isArray(asObj(def.footprint)?.rect)) {
        refuse("schema_decode", `room ${id} has a bad \`footprint\`.`, id);
      }
      continue;
    }
    roomRings.set(id, r);
    if (nbRing && !ringInside(nbRing, r)) {
      outside(id, "the neighborhood footprint");
      continue;
    }
    const site = typeof def.site === "string" ? ringOfSite.get(localEntryRef(def.site, packId)) : undefined;
    const structure = structureOf.get(id);
    const slab = structure ? polygonRing(structDefs.get(structure)?.footprint) : null;
    if (site && !ringInside(site, r)) outside(id, `site ${String(def.site)}`);
    else if (slab && !ringInside(slab, r)) outside(id, `structure ${structure}`);
  }
  // Two rectangles are compared in `validateStationBlueprint`, which also names the lap.
  const isRect = (id: string): boolean => asObj(roomDefs.get(id)?.footprint)?.rect !== undefined;
  const surfaceKey = (id: string): string => {
    const floor = asObj(roomDefs.get(id)?.surface)?.floor;
    return Array.isArray(floor) ? `${structureOf.get(id) ?? ""}/${String(floor[1])}` : "ground";
  };
  const drawn = [...roomRings];
  drawn.forEach(([id, r], n) => {
    for (const [otherId, other] of drawn.slice(n + 1)) {
      if (isRect(id) && isRect(otherId)) continue;
      if (surfaceKey(id) === surfaceKey(otherId) && ringsOverlap(r, other, resolutionCm)) {
        refuse("room_overlap", `Room ${otherId} overlaps room ${id}.`, otherId);
      }
    }
  });
  for (const [id, def] of all("exit")) {
    const portal = asObj(def.portal);
    const [a, b] = [def.from, def.to].map((r) => (typeof r === "string" ? localEntryRef(r, packId) : ""));
    const ringA = roomRings.get(a!);
    const ringB = roomRings.get(b!);
    if (!ringA || !ringB || (isRect(a!) && isRect(b!)) || portal?.at != null || a === b) continue;
    if (surfaceKey(a!) === surfaceKey(b!) && portal?.distance_m == null && !ringsShareEdge(ringA, ringB)) {
      refuse("non_touching_missing_portal_distance", `Exit ${id} joins rooms that do not touch; it needs portal.distance_m or portal.at.`, id);
    }
  }
  for (const [id, def] of all("feature")) {
    const given = [def.point, def.polyline, def.polygon].filter((g) => g != null);
    if (given.length !== 1) {
      refuse("feature_geometry", `Feature ${id} needs exactly one of point, polyline and polygon.`, id);
      continue;
    }
    const points = (def.point != null ? [def.point] : given[0]) as unknown[];
    if (
      nbRing &&
      Array.isArray(points) &&
      points.every(tuple(2)) &&
      points.some((p) => !pointInOrOn(nbRing, (p as number[]).map((c) => toCm(c) ?? Infinity)))
    ) {
      outside(id, "the neighborhood footprint");
    }
  }

  // topology
  const restricted = (id: string): boolean => roomDefs.get(id)?.access === "restricted";
  const ways: Array<{ exit: string; from: string; to: string; open: boolean }> = [];
  const touched = new Set<string>();
  const seeds = ["limbo"];
  const node = (raw: unknown): string | null => {
    if (typeof raw !== "string") return null;
    const ref = localEntryRef(raw, packId);
    return ref === "limbo" || roomDefs.has(ref) || (!kindOf.has(ref) && foreign(ref)) ? ref : null;
  };
  for (const [id, def] of all("exit")) {
    const a = node(def.from);
    const b = node(def.to);
    if (!a || !b) continue;
    const open = def.lock == null;
    ways.push({ exit: id, from: a, to: b, open });
    if (Array.isArray(def.names) && def.names.length === 2) ways.push({ exit: id, from: b, to: a, open });
    for (const n of [a, b]) {
      touched.add(n);
      if (!roomDefs.has(n)) seeds.push(n);
    }
  }
  for (const [id, def] of roomDefs) {
    if (Array.isArray(def.markers) && def.markers.includes("port.dock")) seeds.push(id);
  }
  const seen = new Set(seeds);
  const queue = [...seen];
  while (queue.length > 0) {
    const at = queue.pop()!;
    for (const w of ways) {
      if (w.from === at && w.open && !seen.has(w.to)) {
        seen.add(w.to);
        queue.push(w.to);
      }
    }
  }
  // No ship docks at a relay compound, so its way in is an access point, which only the server
  // sees. The shipped compounds are such packs, so this is a warning there.
  const compound = all("site").some(([, def]) => def.site_kind === "relay_compound");
  for (const [id, def] of roomDefs) {
    if (restricted(id) || seen.has(id)) continue;
    if (!touched.has(id) && asObj(def.footprint)?.anchor !== undefined) continue;
    issues.push({
      severity: compound && touched.has(id) ? "warning" : "error",
      code: "no_public_way",
      message: `Public room ${id} has no unlocked way from a dock, Limbo or another pack.`,
      focusId: id,
    });
  }
  for (const w of ways) {
    if (w.open && restricted(w.to) && !restricted(w.from)) {
      refuse("unlocked_restricted_room", `Exit ${w.exit} is an unlocked way into restricted room ${w.to}.`, w.exit);
    }
  }

  // budgets
  const maximum = asObj(nb?.room_budget)?.maximum;
  const maxRooms = u32(maximum) ? (maximum as number) : null;
  if (maxRooms !== null && roomDefs.size > maxRooms) {
    refuse("room_budget", `The station holds ${roomDefs.size} rooms; its budget allows ${maxRooms}.`, neighborhoods[0]![0]);
  }
  const featuresIn = new Map<string, number>();
  for (const [, def] of all("feature")) {
    if (typeof def.room === "string") featuresIn.set(def.room, (featuresIn.get(def.room) ?? 0) + 1);
  }
  for (const [room, count] of featuresIn) {
    if (count > MAX_FEATURES_PER_ROOM) {
      refuse("feature_budget", `Room ${room} carries ${count} features; at most ${MAX_FEATURES_PER_ROOM}.`, room);
    }
  }
  if (all("npc").length > MAX_NPCS_PER_PACK) {
    refuse("npc_budget", `The pack has ${all("npc").length} NPCs; at most ${MAX_NPCS_PER_PACK}.`);
  }
  for (const [id, def] of all("lore")) {
    const size = bytes(JSON.stringify(def));
    if (size > MAX_LORE_BYTES) {
      refuse("lore_budget", `Lore ${id} has ${size} bytes; at most ${MAX_LORE_BYTES}.`, id);
    }
  }
  for (const [kind, field, most] of [
    ["item", "desc", MAX_TEXT_BYTES],
    ["hook", "text", MAX_TEXT_BYTES],
    ["secret", "truth", MAX_SECRET_BYTES],
  ] as const) {
    for (const [id, def] of all(kind)) {
      const text = def[field];
      if (typeof text === "string" && bytes(text) > most) {
        refuse("text_too_long", `${kind} ${id} has ${bytes(text)} bytes of ${field}; at most ${most}.`, id);
      }
    }
  }
  const ambience = Array.isArray(nb?.ambience) ? nb.ambience : [];
  if (
    ambience.length > MAX_AMBIENCE_LINES ||
    ambience.some((l) => typeof l === "string" && (!l.trim() || bytes(l) > MAX_AMBIENCE_LINE_BYTES))
  ) {
    refuse(
      "invalid_ambience",
      `Ambience takes at most ${MAX_AMBIENCE_LINES} lines of 1 to ${MAX_AMBIENCE_LINE_BYTES} bytes.`,
      neighborhoods[0]![0],
    );
  }

  return { issues, resolutionCm, maxRooms, roomRings };
}
