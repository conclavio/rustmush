// An arena's file on the map of the Terrain & Arena Studio (doc 53, Q-53-24). The map holds the ground and
// the arena on it in one state. The arena alone goes back to its file, and what the map does not know of
// there stays as it is.
import type { JsonValue } from "../proto";
import {
  createEditorMap,
  importGroundDraftJson,
  markStudioEdited,

  type EditorMapState,
  type GroundDraftJson,
} from "../map-editor";
import { locateArenaEntry, MAX_ARENA_SIDE, parseArenaPack } from "./arena-studio";

type Json = Record<string, JsonValue>;

function asObject(value: JsonValue | undefined): Json {
  return value && typeof value === "object" && !Array.isArray(value) ? (value as Json) : {};
}

const FLAT_GROUND = 3;
const ARENA_PREFIX = "tacsim.arena.";
const GROUND_PREFIX = "tacsim.";

/** The name of the ground draft that an arena stands on: `proving_ground` for `tacsim.proving_ground`. */
export function arenaGroundId(doc: JsonValue): string {
  const pack = parseArenaPack(doc)?.pack ?? "";
  return pack.startsWith(GROUND_PREFIX) ? pack.slice(GROUND_PREFIX.length) : pack;
}

/** The arena of `doc` on flat ground of its size, for as long as its own ground is not here. */
export function flatMapOf(doc: JsonValue): EditorMapState | null {
  const arena = parseArenaPack(doc);
  if (!arena) return null;
  // A size that the server refuses must not take the browser's memory.
  const width = Math.min(arena.cols, MAX_ARENA_SIDE);
  const height = Math.min(arena.rows, MAX_ARENA_SIDE);
  const state: EditorMapState = {
    ...createEditorMap(16, 16, "temperate", FLAT_GROUND),
    id: arena.entryId.startsWith(ARENA_PREFIX) ? arena.entryId.slice(ARENA_PREFIX.length) : arena.entryId,
    width,
    height,
    cellCm: arena.cellCm,
    originM: originOf(doc),
    classes: new Uint8Array(width * height).fill(FLAT_GROUND),
    elevCm: new Int16Array(width * height),
  };
  readArena(state, doc);
  return state;
}

function originOf(doc: JsonValue): [number, number] {
  const origin = locateArenaEntry(doc)?.def.origin_m;
  const [east, north] = Array.isArray(origin) ? origin : [];
  return [typeof east === "number" ? east : 0, typeof north === "number" ? north : 0];
}

/** Put the arena of `doc` on the map. The ground under it stays. */
export function readArena(state: EditorMapState, doc: JsonValue): void {
  const arena = parseArenaPack(doc);
  if (!arena) return;
  const side = (team: string): "red" | "blue" => (team === "blue" ? "blue" : "red");
  state.label = arena.label;
  state.entryZones = arena.entryZones.map((z) => ({ ...z, team: side(z.team) }));
  state.keySpots = arena.keySpots;
  state.waypoints = { nodes: arena.waypointNodes, edges: arena.waypointEdges };
  state.modes = arena.modes.map((m) => ({
    mode: "hold",
    spot: m.spot,
    radius_cells: m.radiusCells,
    hold_ms: m.holdMs,
  }));
  state.tanks = arena.tanks.map(({ headingMdeg, ...tank }) => ({
    ...tank,
    team: side(tank.team),
    heading_mdeg: headingMdeg,
  }));
  const { def } = locateArenaEntry(doc)!;
  state.note = typeof def.note === "string" ? def.note : "";
  const version = asObject(asObject(doc).manifest).version;
  if (typeof version === "number") state.arenaVersion = version;
}

/** The parts of the map that an arena's file holds and the map's own tools change. */
export function arenaPartsOf(state: EditorMapState): Json {
  return {
    label: state.label,
    entry_zones: state.entryZones,
    key_spots: state.keySpots,
    waypoints: state.waypoints,
    tanks: state.tanks,
    modes: state.modes,
  } as unknown as Json;
}

/** `doc` with the arena as the map has it. */
export function writeArena(doc: JsonValue, state: EditorMapState): JsonValue {
  const next = JSON.parse(JSON.stringify(doc)) as JsonValue;
  const def = locateArenaEntry(next)?.def;
  if (!def) return next;
  const parts = JSON.parse(JSON.stringify(arenaPartsOf(state))) as Json;
  def.label = parts.label!;
  def.entry_zones = overRows(def.entry_zones, parts.entry_zones, "team");
  def.key_spots = overRows(def.key_spots, parts.key_spots, "name");
  const roads = asObject(parts.waypoints);
  def.waypoints = {
    ...asObject(def.waypoints),
    nodes: overRows(asObject(def.waypoints).nodes, roads.nodes, "id"),
    edges: roads.edges!,
  };
  def.tanks = overRows(def.tanks, parts.tanks, "id");
  // The server writes no empty list of modes.
  if (state.modes.length > 0) def.modes = overRows(def.modes, parts.modes, "mode");
  else delete def.modes;
  return next;
}

/** `rows` laid over the rows of the file that have the same `key`, so that a field only the file has stays. */
function overRows(old: JsonValue | undefined, rows: JsonValue | undefined, key: string): JsonValue {
  const before = Array.isArray(old) ? old.map((row) => asObject(row)) : [];
  return (Array.isArray(rows) ? rows : []).map((row) => ({
    ...before.find((was) => was[key] === asObject(row)[key]),
    ...asObject(row),
  }));
}

/**
 * Lay the ground of a server's draft under the arena on the map. False when the draft has another window
 * than the arena, whose cells would then name other places.
 */
export function layGround(state: EditorMapState, draft: GroundDraftJson): boolean {
  const ground = importGroundDraftJson(draft);
  const same =
    ground.width === state.width &&
    ground.height === state.height &&
    ground.cellCm === state.cellCm &&
    ground.originM[0] === state.originM[0] &&
    ground.originM[1] === state.originM[1];
  if (!same) return false;
  state.biome = ground.biome;
  state.body = ground.body;
  state.classes = ground.classes;
  state.elevCm = ground.elevCm;
  state.rooms = ground.rooms;
  state.provenance = ground.provenance;
  // A new arena on this ground would get ground of its own from a draft, at its first version.
  state.atlasVersion = ground.id === state.id ? ground.atlasVersion : 1;
  return true;
}

/** The arena of a ground draft as the file that the server builds from it (`ground::build`). */
export function arenaFileOf(state: EditorMapState): JsonValue {
  const { waypoints, tanks, modes, ...rest } = arenaPartsOf(state);
  return JSON.parse(
    JSON.stringify({
      manifest: { id: `tacsim.pack.${state.id}`, version: state.arenaVersion, kind: "campaign_seed" },
      entries: {
        [`${ARENA_PREFIX}${state.id}`]: {
          kind: "arena",
          def: {
            pack: `${GROUND_PREFIX}${state.id}`,
            region: `region.${state.id}`,
            origin_m: state.originM,
            cols: state.width,
            rows: state.height,
            cell_cm: state.cellCm,
            ...rest,
            waypoints,
            modes,
            tanks,
            note: state.note,
          },
        },
      },
    }),
  ) as JsonValue;
}

/** Take an edit of `arenaFileOf(state)` back into the draft. */
export function takeArenaEdit(state: EditorMapState, file: JsonValue): void {
  readArena(state, file);
  markStudioEdited(state);
}

