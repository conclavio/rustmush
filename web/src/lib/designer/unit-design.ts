// A unit design: a unit under an id of the designs' own namespace (doc 31 D-31-9). The server keeps a
// published one in the running world's registry, with its look, and fields it after the next restart
// without a new build. The Content Studio edits its two files like those of any other unit.
import type { JsonValue } from "../proto";
import { DESIGN_PACK_PREFIX, newPackRegistrationSnippet } from "../content/store";
import { sanitizeSlug, type WizardGeneratedFile, type WizardResult } from "../content/studio-wizards";
import { unitCatalogRow, unitEntryOf } from "../content/unit-ship-editor";

/** The prefix a design's unit id carries (`DESIGN_UNIT_PREFIX` in crates/tacsim/src/design.rs). */
export const DESIGN_PREFIX = "tacsim.unit.design.";

type Json = Record<string, JsonValue>;

function asObject(value: JsonValue | null | undefined): Json | null {
  return value && typeof value === "object" && !Array.isArray(value) ? (value as Json) : null;
}

function copyOf(value: JsonValue): Json {
  return asObject(JSON.parse(JSON.stringify(value)) as JsonValue) ?? {};
}

/** What the server's registry takes of a design. */
export interface UnitDesign {
  id: string;
  version: number;
  rules: JsonValue;
}

/** The design in a unit pack, or null for a unit that is none and for any other document. */
export function designOf(pack: JsonValue | null): UnitDesign | null {
  const unit = unitEntryOf(pack);
  if (!unit?.unitId.startsWith(DESIGN_PREFIX)) return null;
  const version = asObject(asObject(pack)?.manifest)?.version;
  return { id: unit.unitId, version: typeof version === "number" ? version : 1, rules: unit.def as JsonValue };
}

/** Whether a look draws the unit `unitId`. */
export function drawsUnit(look: JsonValue | null, unitId: string): boolean {
  const units = asObject(look)?.units;
  return Array.isArray(units) && units.includes(unitId);
}

/** The two files of a design. Their names say `design`, as the ids do, so that they are no shipped unit's or look's (B-163). */
function designFiles(slug: string, pack: JsonValue, look: JsonValue, summary: string): WizardResult {
  const file = (id: string, repoPath: string, tab: WizardGeneratedFile["tab"], doc: JsonValue): WizardGeneratedFile => ({
    id,
    repoPath,
    tab,
    doc,
    registrationSnippet: newPackRegistrationSnippet(id, repoPath),
  });
  const lookPath = `crates/mush-pixel/looks/design_${slug}.json`;
  return {
    primary: file(`${DESIGN_PACK_PREFIX}${slug}`, `units/design_${slug}.json`, "units", pack),
    companions: [file(lookPath, lookPath, "looks", look)],
    summary,
  };
}

/**
 * A new design called `name` that starts from the unit in `unitPack` and from `look`, which draws that
 * unit. Without a look it gets a bare one. Of the short names for guns it takes those of this unit: one
 * look can draw many units, and the game refuses a name that no unit of the look carries.
 */
export function newDesignFrom(unitPack: JsonValue, look: JsonValue | null, name: string): WizardResult | null {
  const pack = copyOf(unitPack);
  const unit = unitEntryOf(pack);
  if (!unit) return null;
  const label = name.trim();
  const slug = sanitizeSlug(name, "unnamed");
  const unitId = `${DESIGN_PREFIX}${slug}`;

  unit.def.label = label;
  pack.manifest = {
    ...asObject(pack.manifest),
    id: `${DESIGN_PACK_PREFIX}${slug}`,
    version: 1,
    digest: "0".repeat(64),
  };
  pack.entries = Object.fromEntries(
    Object.entries(asObject(pack.entries) ?? {}).map(([id, entry]) => [id === unit.unitId ? unitId : id, entry]),
  );
  const drawn: Json = look
    ? { ...copyOf(look), units: [unitId], label }
    : { units: [unitId], label, short: "??", size_cm: [500, 250] };
  const names = asObject(drawn.weapons);
  if (names) {
    const guns = unitCatalogRow("", "", unitId, unit.def as JsonValue)?.weapon_slots ?? [];
    const own = Object.entries(names).filter(([gun]) => guns.includes(gun));
    if (own.length > 0) drawn.weapons = Object.fromEntries(own);
    else delete drawn.weapons;
  }
  return designFiles(
    slug,
    pack,
    drawn,
    `Started the design ${label} (${unitId}) from ${unit.unitId}, with ${look ? "a copy of its look" : "a bare look"}. Publish keeps it in the world's registry, and the game fields it after the next restart.`,
  );
}

/** Where the Unit Designer, which this studio replaced, kept its design in this browser. */
export const OLD_DRAFT_KEY = "mush.unitDesigner.draft";

/** The design that the Unit Designer kept, as the two files of a design. Null for any other text. */
export function filesOfOldDraft(text: string): WizardResult | null {
  let draft: Json | null = null;
  try {
    draft = asObject(JSON.parse(text) as JsonValue);
  } catch {
    // not a draft
  }
  const { id, version, rules, look } = draft ?? {};
  if (typeof id !== "string" || !id.startsWith(DESIGN_PREFIX) || typeof version !== "number") return null;
  if (!asObject(rules) || !asObject(look)) return null;
  const slug = id.slice(DESIGN_PREFIX.length);
  return designFiles(
    slug,
    {
      manifest: { id: `${DESIGN_PACK_PREFIX}${slug}`, version, kind: "rules_definition", digest: "0".repeat(64) },
      entries: { [id]: { kind: "unit", def: rules! } },
    },
    look!,
    `Took over the design ${id}@${version} that the Unit Designer kept in this browser. That designer is part of this studio now.`,
  );
}
