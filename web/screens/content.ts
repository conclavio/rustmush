// The game's own content files, as the server would send them: the packs that a client draws the station from, and the
// documents that the Content Studio opens. The studio's catalog holds a few of each tab, with no more than the lists show.
import type { Frame } from "../src/lib/fixtures/recordedAnswers";

const FILES = import.meta.glob<Frame>(
  [
    "../../crates/tacsim/content/atlas/neighborhood.{ceres_freeport,stickney_yards}.json",
    "../../crates/tacsim/content/cast/{ceres_freeport,stickney_yards}.json",
    "../../crates/tacsim/content/crew/ceres.json",
    "../../crates/tacsim/content/lane/*.json",
    "../../crates/tacsim/content/market/goods.json",
    "../../crates/tacsim/content/quests/{first_steps,guided_onboarding}.json",
    "../../crates/tacsim/content/units/{dray,corvette,line_tank,tv_prospector}.json",
    "../../crates/mush-pixel/looks/{biped,tracked_tank}.json",
  ],
  { eager: true, import: "default" },
);

interface Document {
  id: string;
  path: string;
  folder: string;
  doc: Frame;
}

const DOCUMENTS: Document[] = Object.entries(FILES).map(([file, doc]) => {
  const path = file.replace("../../crates/tacsim/content/", "").replace("../../", "");
  const folder = path.startsWith("crates/mush-pixel") ? "looks" : path.split("/")[0]!;
  const manifest = doc["manifest"] as { id: string } | undefined;
  const id = manifest?.id ?? (folder === "looks" ? `look.${path.split("/").at(-1)!.replace(".json", "")}` : "goods");
  return { id, path, folder, doc };
});

/** The answer of `tacsim.content` to `{ op: "manifest" }` and to `{ op: "pack", id }`. */
export function contentPack(params: Frame): Frame {
  const category: Record<string, string> = { atlas: "neighborhood", cast: "cast", units: "unit", market: "market" };
  const sent = DOCUMENTS.filter(({ folder }) => folder in category);
  if (params["op"] !== "pack") {
    return { op: "manifest", packs: sent.map(({ id, folder }) => ({ id, category: category[folder], sha256: id })) };
  }
  const asked = sent.find(({ id }) => id === params["id"]);
  if (!asked) return { op: "pack", found: false, id: params["id"] };
  return { op: "pack", found: true, id: asked.id, requested_id: asked.id, sha256: asked.id, json: JSON.stringify(asked.doc) };
}

const FAMILY: Record<string, string> = {
  atlas: "station",
  cast: "npc",
  crew: "npc",
  quests: "quest",
  units: "unit",
  looks: "look",
  market: "component",
  lane: "corridor",
};
const version = (doc: Frame): number => Number((doc["manifest"] as Frame | undefined)?.["version"] ?? doc["version"] ?? 1);
const entriesOf = (doc: Frame, kind: string): [string, Frame][] =>
  Object.entries((doc["entries"] ?? {}) as Record<string, { kind: string; def: Frame }>)
    .filter(([, entry]) => entry.kind === kind)
    .map(([id, entry]) => [id, entry.def]);
const inFolder = (folder: string): Document[] => DOCUMENTS.filter((one) => one.folder === folder);

function catalog(): Frame {
  return {
    packs: DOCUMENTS.map(({ id, path, folder, doc }) => ({
      id,
      repo_path: path,
      family: FAMILY[folder],
      kind: (doc["manifest"] as Frame | undefined)?.["kind"] ?? folder,
      version: version(doc),
      entry_count: Object.keys((doc["entries"] ?? {}) as Frame).length,
      latched_version: version(doc),
      retired: false,
    })),
    stations: inFolder("atlas").map(({ id, path, doc }) => ({
      pack_id: id,
      repo_path: path,
      category: "station",
      version: version(doc),
      latched_version: version(doc),
      rooms: entriesOf(doc, "room").map(([room, def]) => ({ tags: [], ...def, id: room, details: [] })),
    })),
    npcs: [...inFolder("cast"), ...inFolder("crew")].flatMap(({ id, doc }) =>
      entriesOf(doc, "npc").map(([entry, def]) => ({
        pack_id: id,
        entry_id: entry,
        name: def["name"],
        room_pack: def["room_pack"],
        room: def["room"],
        tier: def["tier"],
        role: id.startsWith("tacsim.crew") ? "crew" : "station",
        interfaces: def["interfaces"] ?? ["quest", "help"],
        command_refs: [],
        tags: [],
        quest_count: 0,
        code_bound: false,
        code_bindings: [],
        latched: true,
      })),
    ),
    units: inFolder("units").flatMap(({ id, path, doc }) =>
      entriesOf(doc, "unit").map(([unit, def]) => ({
        pack_id: id,
        repo_path: path,
        unit_id: unit,
        label: def["label"],
        class: def["class"] ?? "vehicle",
        is_ship: "interior" in def,
        total_armor: 0,
        total_internals: 0,
        section_count: 0,
        weapon_count: 0,
        interior_room_count: 0,
        dry_mass_t: 0,
      })),
    ),
    looks: inFolder("looks").map(({ id, path, doc }) => ({
      id,
      repo_path: path,
      label: doc["label"] ?? id,
      short: doc["short"] ?? "",
      model: null,
      size_cm: [300, 300],
      units: [],
      has_doll: true,
      doll_view: null,
      doll_size: [0, 0],
      has_sprites: false,
    })),
    audit: { checked_packs: DOCUMENTS.length, error_count: 0, warning_count: 0, drift_count: 0, findings: [], drift: [] },
  };
}

/** The answer of the `content_studio` service. */
export function studioAnswer(request: Frame): Frame {
  if (request["op"] === "catalog") return { status: "catalog", catalog: catalog() };
  const found = DOCUMENTS.find(({ id }) => id === request["id"]);
  if (request["op"] !== "read" || !found) {
    return { status: "error", code: "not_found", message: "The recorded server has no such document." };
  }
  const { id, path, doc } = found;
  return { status: "document", id, repo_path: path, latched_version: version(doc), retired: false, content: doc };
}
