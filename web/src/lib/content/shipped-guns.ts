// The guns, ammunition, space mounts and units that the studio's gun tools read. The base is the
// shipped content packs; a caller lays the server's and the staged packs over it, so that an edited
// or new entry is judged by its own figures (1:1 twin of Unity TacSimGunCatalogModel.cs).
import type { JsonValue } from "../proto";
import type { ContentStudioRpc } from "./rpc";
import type { CatalogData, PackSummary, ServerGunPacks } from "./store";

type Def = Record<string, unknown>;

export interface CatalogEntry {
  packId: string;
  packVersion: number;
  def: Def;
}

export interface GunCatalog {
  guns: ReadonlyMap<string, CatalogEntry>;
  ammunition: ReadonlyMap<string, CatalogEntry>;
  units: ReadonlyMap<string, CatalogEntry>;
  mounts: ReadonlyMap<string, CatalogEntry>;
  /** The ids of the packs that are known to exist. */
  packs: ReadonlySet<string>;
  /** Set while some of the server's packs are not read. */
  unread: boolean;
}

/** What the loader needs to know of a `space_mount` row to judge a slot that names it. */
export interface SpaceMountRow {
  family: "laser" | "tubes" | "spinal" | "point_defence";
  /** The modes a laser row works in. */
  laserModes: ReadonlyArray<string>;
  /** The rounds a rotary or spinal mount fires at once, and the time to its next burst. 0 for the others. */
  burstRounds: number;
  cycleMs: number;
}

/** What one gun does with the ammunition it names. */
export interface GunFigures {
  id: string;
  label: string;
  delivery: "direct" | "beam";
  cycleMs: number;
  burstRounds: number;
  damagePerHit: number;
  heatPerShot: number;
  countPerLoad: number;
  bands: ReadonlyArray<{ maxRangeM: number; dispersionMrad: number }>;
}

/** The heat ceiling and cooling a gun is judged against, and the unit they come from. */
export interface GunHeatBudget {
  unitId: string;
  heatMax: number;
  dissipationPerS: number;
}

function asRecord(value: unknown): Def | null {
  return value && typeof value === "object" && !Array.isArray(value) ? (value as Def) : null;
}

function num(value: unknown): number {
  return typeof value === "number" && Number.isFinite(value) ? value : 0;
}

/** What a multi-pack panel's counts cover. A reference is looked up in the whole catalog. */
export const SUITE_SCOPE_NOTE = "Counts the open and the staged files only";

/** Lay packs over a catalog. A later pack wins, so give them in the order server, then staged. */
export function layGunCatalog(
  docs: Iterable<JsonValue | null | undefined>,
  base: GunCatalog = SHIPPED_GUNS,
): GunCatalog {
  const guns = new Map(base.guns);
  const ammunition = new Map(base.ammunition);
  const units = new Map(base.units);
  const mounts = new Map(base.mounts);
  const packs = new Set(base.packs);
  for (const doc of docs) {
    const root = asRecord(doc);
    const manifest = asRecord(root?.manifest);
    const packId = typeof manifest?.id === "string" ? manifest.id : "";
    const packVersion = num(manifest?.version) || 1;
    if (packId) packs.add(packId);
    for (const [id, raw] of Object.entries(asRecord(root?.entries) ?? {})) {
      const entry = asRecord(raw);
      const def = asRecord(entry?.def);
      if (!entry || !def) continue;
      const row = { packId, packVersion, def };
      if (entry.kind === "weapon") guns.set(id, row);
      else if (entry.kind === "ammunition") ammunition.set(id, row);
      else if (entry.kind === "unit") units.set(id, row);
      else if (entry.kind === "space_mount") mounts.set(id, row);
    }
  }
  return { guns, ammunition, units, mounts, packs, unread: base.unread };
}

/** The catalog a studio page judges by: the shipped packs, then the server's, then `docs`, which are
 * the staged packs and the open document. */
export function studioGunCatalog(
  catalog: Pick<CatalogData, "packs" | "server_packs"> | null,
  docs: Iterable<JsonValue | null | undefined>,
): GunCatalog {
  const laid = layGunCatalog([...(catalog?.server_packs?.docs ?? []), ...docs]);
  return {
    ...laid,
    packs: new Set([...laid.packs, ...(catalog?.packs ?? []).map((p) => p.id)]),
    unread: catalog?.server_packs?.unread ?? false,
  };
}

/** Read the server's gun, ammunition and space mount packs. A request that fails ends the read, and
 * `unread` says so; `ContentStudioRpc.request` answers a failure and never rejects. */
export async function readServerGunPacks(
  rpc: Pick<ContentStudioRpc, "request">,
  packs: ReadonlyArray<Pick<PackSummary, "id" | "repo_path">>,
): Promise<ServerGunPacks> {
  const docs: JsonValue[] = [];
  for (const pack of packs) {
    if (!/^(weapons\/|ammunition\/|space\/mounts\.json$)/.test(pack.repo_path)) continue;
    const res = await rpc.request({ op: "read", id: pack.id });
    if (res.status !== "document") return { docs, unread: true };
    docs.push(res.content);
  }
  return { docs, unread: false };
}

/** True when a reference that the catalog lacks may still be good: a server pack is unread, or
 * `doc` requires a pack that nobody here has seen, such as one published live and never merged. */
export function mayMissReferences(doc: JsonValue | null, catalog: GunCatalog): boolean {
  if (catalog.unread) return true;
  const requires = asRecord(asRecord(doc)?.manifest)?.requires;
  return (Array.isArray(requires) ? requires : []).some((raw) => {
    const id = String(asRecord(raw)?.id ?? "").trim();
    return id !== "" && !catalog.packs.has(id);
  });
}

/** The row a fit's slot names, or `null` if no known pack declares it. */
export function spaceMountRow(mountId: string, catalog: GunCatalog = SHIPPED_GUNS): SpaceMountRow | null {
  const block = asRecord(catalog.mounts.get(mountId.trim())?.def.family);
  const family = (["laser", "tubes", "spinal", "point_defence"] as const).find((f) => block?.[f]);
  if (!family) return null;
  const modes = asRecord(asRecord(block?.laser)?.modes);
  const fires = family === "point_defence" || family === "spinal" ? asRecord(block?.[family]) : null;
  return {
    family,
    laserModes: ["offence", "defence"].filter((word) => modes?.[word]),
    burstRounds: family === "spinal" ? 1 : num(fires?.burst_rounds),
    cycleMs: num(fires?.cycle_ms),
  };
}

// The unit and gun packs are the copies the unit designer already bundles.
const SHIPPED_DOCS: Record<string, JsonValue> = {
  ...import.meta.glob<JsonValue>("../designer/content/units/*.json", { eager: true, import: "default" }),
  ...import.meta.glob<JsonValue>("../designer/content/weapons/*.json", { eager: true, import: "default" }),
  ...import.meta.glob<JsonValue>(
    [
      "../../../../crates/tacsim/content/ammunition/*.json",
      "../../../../crates/tacsim/content/space/mounts.json",
    ],
    { eager: true, import: "default" },
  ),
};

/** The guns, ammunition, units and space mounts as shipped in `crates/tacsim/content`. */
export const SHIPPED_GUNS: GunCatalog = layGunCatalog(Object.values(SHIPPED_DOCS), {
  guns: new Map(),
  ammunition: new Map(),
  units: new Map(),
  mounts: new Map(),
  packs: new Set(),
  unread: false,
});

/** A gun's figures, or `null` if the catalog holds no such gun or not the ammunition it names. */
export function gunFigures(gunId: string, catalog: GunCatalog = SHIPPED_GUNS): GunFigures | null {
  const def = catalog.guns.get(gunId)?.def;
  const ammo = catalog.ammunition.get(String(def?.ammunition ?? "").trim())?.def;
  if (!def || !ammo) return null;
  return {
    id: gunId,
    label: typeof def.label === "string" && def.label ? def.label : gunId,
    delivery: def.delivery === "beam" ? "beam" : "direct",
    cycleMs: num(def.cycle_ms),
    burstRounds: num(def.burst_rounds),
    damagePerHit: num(ammo.damage),
    heatPerShot: num(def.heat_per_shot),
    countPerLoad: num(ammo.count_per_load),
    bands: (Array.isArray(def.bands) ? def.bands : []).map((raw) => {
      const band = asRecord(raw);
      return {
        maxRangeM: num(band?.max_range_cm) / 100,
        dispersionMrad: num(band?.dispersion_mrad),
      };
    }),
  };
}

function mountsGun(unit: Def, gunId: string | null): boolean {
  return (Array.isArray(unit.components) ? unit.components : []).some((raw) => {
    const role = asRecord(asRecord(raw)?.role);
    return role?.kind === "weapon" && (gunId === null || role.weapon === gunId);
  });
}

/**
 * The tightest heat budget among the units that mount `gunId`. A gun that no unit with a heat
 * ceiling mounts yet is judged against the tightest gun-carrying unit that has one.
 */
export function gunHeatBudget(gunId: string, catalog: GunCatalog = SHIPPED_GUNS): GunHeatBudget {
  const rows: Array<GunHeatBudget & { mounts: boolean }> = [];
  for (const [unitId, { def }] of catalog.units) {
    const heatMax = num(def.heat_max);
    if (heatMax <= 0 || !mountsGun(def, null)) continue;
    rows.push({
      unitId,
      heatMax,
      dissipationPerS: num(def.heat_dissipation_per_s),
      mounts: mountsGun(def, gunId),
    });
  }
  const mounting = rows.filter((r) => r.mounts);
  const pool = mounting.length > 0 ? mounting : rows;
  pool.sort(
    (a, b) =>
      a.dissipationPerS - b.dissipationPerS ||
      a.heatMax - b.heatMax ||
      (a.unitId < b.unitId ? -1 : a.unitId > b.unitId ? 1 : 0),
  );
  const best = pool[0];
  return best
    ? { unitId: best.unitId, heatMax: best.heatMax, dissipationPerS: best.dissipationPerS }
    : { unitId: "", heatMax: 0, dissipationPerS: 0 };
}

/** Units that mount `gunId` and have no heat ceiling. The loader refuses such a unit once the gun
 * makes heat: `Catalog::build` in `crates/tacsim/src/definitions/mod.rs`. */
export function unitsWithoutHeatCeiling(
  gunId: string,
  catalog: GunCatalog = SHIPPED_GUNS,
): string[] {
  return [...catalog.units]
    .filter(([, { def }]) => num(def.heat_max) <= 0 && mountsGun(def, gunId))
    .map(([unitId]) => unitId)
    .sort();
}
