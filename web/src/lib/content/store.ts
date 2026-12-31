// DOM-free state engine, undo/redo history, and repository export helpers for
// the staff Content Studio (doc 34 cut CS.0a, D-34-1, D-34-2, D-34-5, D-34-6).
import type { JsonValue } from "../proto";

export type StudioSubTab =
  | "stations"
  | "npcs"
  | "quests"
  | "units"
  | "looks"
  | "components"
  | "corridor"
  | "workspace";

export interface PortCatalogEntry {
  id: string;
  venue: string;
  location: string;
  area: string;
  gallery?: string;
  rooms: Record<string, string>;
  orgs: string[];
  vendors: string[];
}

export interface RoomCatalogEntry {
  id: string;
  name: string;
  zone: string;
  kind?: string;
  access?: string;
  floor?: number;
  rect?: [number, number, number, number];
  tags: string[];
  markers?: string[];
  details: string[];
}

export interface StationFloorCatalogEntry {
  structure: string;
  index: number;
  name: string;
  z_offset_m: number;
  height_m: number;
}

export interface StationItemCatalogEntry {
  id: string;
  name: string;
  room: string;
}

export type StationCategory = "station" | "relay_compound" | "surface_site";

export interface StationCatalogEntry {
  pack_id: string;
  name?: string;
  category?: StationCategory | string;
  repo_path?: string;
  version: number;
  latched_version: number | null;
  floors?: StationFloorCatalogEntry[];
  items?: StationItemCatalogEntry[];
  exit_count?: number;
  feature_count?: number;
  rooms: RoomCatalogEntry[];
}

export interface UnitCatalogEntry {
  pack_id: string;
  repo_path: string;
  unit_id: string;
  label: string;
  class: string;
  is_ship: boolean;
  total_armor: number;
  total_internals: number;
  section_count: number;
  sections?: string[];
  section_facets?: Record<string, string[]>;
  weapon_count: number;
  weapon_slots?: string[];
  interior_room_count: number;
  dry_mass_t: number;
}

export interface NpcCatalogEntry {
  pack_id: string;
  entry_id: string;
  name: string;
  room_pack: string;
  room: string;
  tier: string;
  role: "station" | "crew" | "passenger";
  interfaces: string[];
  command_refs: string[];
  tags: string[];
  quest_count: number;
  code_bound: boolean;
  code_bindings: string[];
  latched: boolean;
  /** A traveler's authored route, when the server sends it. */
  origin?: string;
  destination?: string;
}

export interface LorePoolCatalogEntry {
  pack_id: string;
  entry_id: string;
  tag: string;
  entry_count: number;
}

export interface GoodCatalogEntry {
  id: string;
  label: string;
  family: string | null;
  class: string;
  ledger_unit: string;
  quote_unit: string;
  stowage: string;
  measures: Record<string, number>;
  reference_major: number;
}

export interface PackSummary {
  id: string;
  repo_path: string;
  family: StudioSubTab | string;
  kind: string;
  version: number;
  entry_count: number;
  latched_version: number | null;
  retired: boolean;
  /** Only this world has the pack: the repository that the server was built from does not. */
  live_only?: boolean;
}

export interface SpaceClusterCatalogEntry {
  id: string;
  title: string;
  jurisdiction: string;
  rock_count: number;
}

export interface AuditFindingEntry {
  severity: "error" | "warning" | string;
  category: string;
  pack_id: string;
  entry_id: string;
  message: string;
  suggestion: string;
}

export interface AuditDriftEntry {
  pack_id: string;
  repo_path: string;
  status: string;
  shipped_version: number;
  live_version: number | null;
  detail: string;
}

export interface ProjectAuditSummary {
  checked_packs: number;
  error_count: number;
  warning_count: number;
  drift_count: number;
  findings: AuditFindingEntry[];
  drift: AuditDriftEntry[];
}

export interface LookCatalogEntry {
  id: string;
  repo_path: string;
  label: string;
  short: string;
  model: string | null;
  size_cm: [number, number];
  units: string[];
  has_doll: boolean;
  doll_view: string | null;
  doll_size: [number, number];
  has_sprites: boolean;
}

export interface ModelCatalogEntry {
  id: string;
  size_cm: [number, number];
  asset_pack: string;
  bytes: number;
  has_sheet: boolean;
}

/** The server's gun, ammunition and space mount packs. The catalog lists packs without their text,
 * so the studio reads these beside it. */
export interface ServerGunPacks {
  docs: JsonValue[];
  /** Set until every one of them is read. */
  unread: boolean;
}

export interface CatalogData {
  ports: PortCatalogEntry[];
  stations: StationCatalogEntry[];
  npcs: NpcCatalogEntry[];
  lore_pools: LorePoolCatalogEntry[];
  goods: GoodCatalogEntry[];
  units: UnitCatalogEntry[];
  looks: LookCatalogEntry[];
  models: ModelCatalogEntry[];
  interfaces: string[];
  command_refs: string[];
  space_clusters: SpaceClusterCatalogEntry[];
  outer_bodies: string[];
  packs: PackSummary[];
  audit?: ProjectAuditSummary;
  server_packs?: ServerGunPacks;
}

export function emptyCatalog(): CatalogData {
  return {
    ports: [],
    stations: [],
    npcs: [],
    lore_pools: [],
    goods: [],
    units: [],
    looks: [],
    models: [],
    interfaces: ["hire", "passenger", "quest", "help"],
    command_refs: ["+sortie", "+passage", "+ship", "+quest", "+market", "+coop"],
    space_clusters: [],
    outer_bodies: [],
    packs: [],
  };
}

export function parseCatalog(raw: JsonValue): CatalogData {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) {
    return emptyCatalog();
  }
  const obj = raw as Record<string, unknown>;
  return {
    ports: Array.isArray(obj.ports) ? (obj.ports as PortCatalogEntry[]) : [],
    stations: Array.isArray(obj.stations) ? (obj.stations as StationCatalogEntry[]) : [],
    npcs: Array.isArray(obj.npcs) ? (obj.npcs as NpcCatalogEntry[]) : [],
    lore_pools: Array.isArray(obj.lore_pools) ? (obj.lore_pools as LorePoolCatalogEntry[]) : [],
    goods: Array.isArray(obj.goods) ? (obj.goods as GoodCatalogEntry[]) : [],
    units: Array.isArray(obj.units) ? (obj.units as UnitCatalogEntry[]) : [],
    looks: Array.isArray(obj.looks) ? (obj.looks as LookCatalogEntry[]) : [],
    models: Array.isArray(obj.models) ? (obj.models as ModelCatalogEntry[]) : [],
    interfaces: Array.isArray(obj.interfaces) ? (obj.interfaces as string[]) : [],
    command_refs: Array.isArray(obj.command_refs) ? (obj.command_refs as string[]) : [],
    space_clusters: Array.isArray(obj.space_clusters)
      ? (obj.space_clusters as SpaceClusterCatalogEntry[])
      : [],
    outer_bodies: Array.isArray(obj.outer_bodies) ? (obj.outer_bodies as string[]) : [],
    packs: Array.isArray(obj.packs) ? (obj.packs as PackSummary[]) : [],
    audit:
      obj.audit && typeof obj.audit === "object" && !Array.isArray(obj.audit)
        ? (obj.audit as ProjectAuditSummary)
        : undefined,
  };
}

export function filterPacksForTab(packs: PackSummary[], tab: StudioSubTab): PackSummary[] {
  return packs.filter((p) => {
    if (tab === "stations") {
      return p.id.startsWith("neighborhood.") || p.repo_path.startsWith("atlas/neighborhood.");
    }
    if (tab === "npcs") return p.family === "npc";
    if (tab === "quests") return p.family === "quest";
    if (tab === "units") return p.family === "unit" || p.repo_path.startsWith("units/");
    if (tab === "looks") return p.family === "look" || p.repo_path.startsWith("crates/mush-pixel/looks/");
    if (tab === "components") return p.family === "component";
    if (tab === "corridor") return p.family === "corridor";
    return true;
  });
}

/**
 * Infer the owning Content Studio sub-tab for a document (whether loaded from the
 * live catalog or newly staged via a wizard/cloner) so jumping from Workspace or
 * Integrity Audit always lands on the matching visual editor.
 */
export function inferStudioTabForPack(
  packId: string,
  repoPath = "",
  family = "",
  catalogPacks: ReadonlyArray<Pick<PackSummary, "id" | "repo_path" | "family">> = [],
): StudioSubTab {
  const id = packId.trim();
  let path = repoPath.trim().replace(/\\/g, "/").replace(/^\/+/, "");
  let fam = family.trim().toLowerCase();
  if ((!path || !fam) && id) {
    const match = catalogPacks.find((p) => p.id === id);
    if (match) {
      if (!path) path = match.repo_path.trim().replace(/\\/g, "/").replace(/^\/+/, "");
      if (!fam) fam = String(match.family ?? "").trim().toLowerCase();
    }
  }
  const rel = path.startsWith("crates/tacsim/content/")
    ? path.slice("crates/tacsim/content/".length)
    : path;
  const relLower = rel.toLowerCase();
  const pathLower = path.toLowerCase();

  if (id.startsWith("neighborhood.") || relLower.startsWith("atlas/neighborhood.")) {
    return "stations";
  }
  if (fam === "look" || pathLower.startsWith("crates/mush-pixel/looks/") || id.startsWith("look.")) {
    return "looks";
  }
  if (fam === "unit" || relLower.startsWith("units/") || id.startsWith("tacsim.unit.")) {
    return "units";
  }
  if (fam === "quest" || relLower.startsWith("quests/") || id.startsWith("tacsim.quests.")) {
    return "quests";
  }
  if (
    fam === "npc" ||
    relLower.startsWith("cast/") ||
    relLower.startsWith("crew/") ||
    relLower.startsWith("passengers/") ||
    relLower.startsWith("lore/")
  ) {
    return "npcs";
  }
  if (
    fam === "corridor" ||
    relLower.startsWith("atlas/") ||
    relLower.startsWith("corridor/") ||
    relLower.startsWith("ports/") ||
    relLower.startsWith("relays/") ||
    relLower.startsWith("lane/") ||
    relLower.startsWith("lanes/") ||
    relLower.startsWith("ephemeris/") ||
    relLower.startsWith("outer_bodies/")
  ) {
    return "corridor";
  }
  if (fam === "component") {
    return "components";
  }
  return "components";
}

export interface StudioPickerDocument {
  id: string;
  repo_path: string;
  version: number | null;
  staged: boolean;
  isNew: boolean;
}

/**
 * Merge live catalog packs for the active tab with newly staged workspace drafts
 * that belong to the same tab so wizard-created or cloned files stay visible and
 * selectable in the Document picker.
 */
export function buildTabDocumentPickerList(
  packs: PackSummary[],
  stagedFiles: ReadonlyArray<{ id: string; repoPath: string }>,
  tab: StudioSubTab,
): StudioPickerDocument[] {
  const stagedIds = new Set(stagedFiles.map((f) => f.id));
  const out: StudioPickerDocument[] = filterPacksForTab(packs, tab).map((p) => ({
    id: p.id,
    repo_path: p.repo_path,
    version: p.version,
    staged: stagedIds.has(p.id),
    isNew: false,
  }));
  const seen = new Set(out.map((p) => p.id));
  for (const sf of stagedFiles) {
    if (seen.has(sf.id)) continue;
    if (tab === "workspace" || inferStudioTabForPack(sf.id, sf.repoPath, "", packs) === tab) {
      out.unshift({
        id: sf.id,
        repo_path: sf.repoPath,
        version: null,
        staged: true,
        isNew: true,
      });
      seen.add(sf.id);
    }
  }
  return out;
}

/** Bounded undo/redo stack for studio document edits. */
export class DocumentHistory<T> {
  #undo: Array<{ text: string; batch: boolean }> = [];
  #redo: string[] = [];
  readonly #limit: number;

  constructor(limit = 50) {
    this.#limit = limit;
  }

  /** `batch` marks the step of an edit that changed other packs too. */
  record(snapshot: T, batch = false): void {
    const text = JSON.stringify(snapshot);
    const last = this.#undo[this.#undo.length - 1];
    if (!batch && last?.batch === false && last.text === text) return;
    this.#undo.push({ text, batch });
    if (this.#undo.length > this.#limit) {
      this.#undo.shift();
    }
    this.#redo = [];
  }

  undo(current: T): T | null {
    const prev = this.#undo.pop();
    if (prev === undefined) return null;
    this.#redo.push(JSON.stringify(current));
    return JSON.parse(prev.text) as T;
  }

  redo(current: T): T | null {
    const next = this.#redo.pop();
    if (next === undefined) return null;
    this.#undo.push({ text: JSON.stringify(current), batch: false });
    return JSON.parse(next) as T;
  }

  /** An undone batch edit cannot be redone for one document alone. */
  dropRedo(): void {
    this.#redo = [];
  }

  /** Whether the step that Undo takes back next is that of a batch edit. */
  get atBatch(): boolean {
    return this.#undo[this.#undo.length - 1]?.batch ?? false;
  }

  get canUndo(): boolean {
    return this.#undo.length > 0;
  }

  get canRedo(): boolean {
    return this.#redo.length > 0;
  }

  clear(): void {
    this.#undo = [];
    this.#redo = [];
  }
}

/**
 * Compute the historical snapshot path when exporting a version-bumped pack for
 * a live world (D-34-6: historical `-vN.json` / `_vN.json` files are preserved
 * for boot-replay tests).
 */
export function historicalSnapshotPath(repoPath: string, oldVersion: number): string {
  const clean = repoPath.trim().replace(/\\/g, "/").replace(/^\/+/, "");
  const rel = clean.startsWith("crates/tacsim/content/")
    ? clean.slice("crates/tacsim/content/".length)
    : clean;
  const base = clean.toLowerCase().endsWith(".json") ? clean.slice(0, -5) : clean;
  const separator = rel.toLowerCase().startsWith("passengers/") ? "_v" : "-v";
  const safeVer = Math.max(1, Math.trunc(Number.isFinite(oldVersion) ? oldVersion : 1));
  return `${base}${separator}${safeVer}.json`;
}

/** The prefix of the pack that a unit design ships in (doc 31 D-31-9). Its file is `units/design_<name>.json`. */
export const DESIGN_PACK_PREFIX = "tacsim.pack.design.";

/** The content folders that hold no signed pack. */
const NO_PACK_FOLDERS = /^(field|ground|market|minds|proving|tools)\//;

/**
 * What the repository needs for a brand-new file (D-34-5, Q-53-25). `content-pr` lists and pins a pack, so
 * nothing is left to write by hand. A look is one row of a list in the picture crate. The other documents
 * that are no packs are read by name.
 */
export function newPackRegistrationSnippet(packId: string, repoPath: string): string {
  const look = /^crates\/mush-pixel\/looks\/(.+\.json)$/.exec(repoPath)?.[1];
  if (look) {
    return [
      "// Add this row to the list of looks in `crates/mush-pixel/src/look.rs`:",
      `("${look}", include_str!("../looks/${look}")),`,
    ].join("\n");
  }
  if (NO_PACK_FOLDERS.test(repoPath)) {
    return `crates/tacsim/content/${repoPath} is no pack, so content-pr does not list it. The game loads it only once a developer names it in the code.`;
  }
  return `content-pr puts ${packId} (crates/tacsim/content/${repoPath}) into crates/tacsim/content/shipped.json. Its notes say whether the next build loads it.`;
}
