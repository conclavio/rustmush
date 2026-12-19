// One-Click Pack & Document Cloner: deep-clones any existing station, region biome,
// unit/ship, look, weapon/sensor/space-mount/ammo/arena/recipe, cast, quest, or mind
// script under a fresh slug with remapped manifest IDs, collision-free entry keys,
// deep internal reference rewriting, and reset version/digest (Content Studio PR 15 & PR 67).
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet, type StudioSubTab } from "./store";
import { sanitizeSlug, type WizardResult } from "./studio-wizards";

const ZERO_DIGEST = "0".repeat(64);

export interface CloneTargetPreview {
  slug: string;
  newId: string;
  newRepoPath: string;
  tab: StudioSubTab;
}

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function replaceStringPrefixDeep(val: unknown, oldPrefix: string, newPrefix: string): unknown {
  if (!oldPrefix || oldPrefix === newPrefix) return val;
  if (typeof val === "string") {
    return val.includes(oldPrefix) ? val.split(oldPrefix).join(newPrefix) : val;
  }
  if (Array.isArray(val)) {
    return val.map((item) => replaceStringPrefixDeep(item, oldPrefix, newPrefix));
  }
  if (isRecord(val)) {
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(val)) {
      const nextKey = k.includes(oldPrefix) ? k.split(oldPrefix).join(newPrefix) : k;
      out[nextKey] = replaceStringPrefixDeep(v, oldPrefix, newPrefix);
    }
    return out;
  }
  return val;
}

function inferTabForPath(repoPath: string): StudioSubTab {
  if (repoPath.startsWith("atlas/neighborhood.")) return "stations";
  if (repoPath.startsWith("atlas/region.")) return "corridor";
  if (repoPath.startsWith("units/")) return "units";
  if (repoPath.startsWith("crates/mush-pixel/looks/")) return "looks";
  if (
    repoPath.startsWith("cast/") ||
    repoPath.startsWith("crew/") ||
    repoPath.startsWith("passengers/")
  ) {
    return "npcs";
  }
  if (repoPath.startsWith("quests/")) return "quests";
  if (repoPath.startsWith("lane/") || repoPath.startsWith("relays/") || repoPath.startsWith("sky/")) {
    return "corridor";
  }
  return "components";
}

function normalizeContentRepoPath(raw: string): string {
  const trimmed = raw.trim().replace(/\\/g, "/");
  if (trimmed.startsWith("crates/tacsim/content/")) {
    return trimmed.slice("crates/tacsim/content/".length);
  }
  return trimmed;
}

function deriveNewRepoPath(originalRepoPath: string, slug: string): string {
  const clean = normalizeContentRepoPath(originalRepoPath);
  const low = clean.toLowerCase();
  if (clean.startsWith("atlas/neighborhood.")) {
    return `atlas/neighborhood.${slug}.json`;
  }
  if (clean.startsWith("atlas/region.")) {
    return `atlas/region.${slug}.json`;
  }
  if (clean.startsWith("crates/mush-pixel/looks/")) {
    return `crates/mush-pixel/looks/${slug}.json`;
  }
  if (low.endsWith(".rhai")) {
    const dir = clean.includes("/") ? clean.slice(0, clean.lastIndexOf("/") + 1) : "minds/";
    return `${dir}${slug}.rhai`;
  }
  if (low.endsWith(".envelope.json")) {
    const dir = clean.includes("/") ? clean.slice(0, clean.lastIndexOf("/") + 1) : "minds/";
    return `${dir}${slug}.envelope.json`;
  }
  if (low.endsWith(".manifest.json")) {
    const dir = clean.includes("/") ? clean.slice(0, clean.lastIndexOf("/") + 1) : "minds/";
    return `${dir}${slug}.manifest.json`;
  }
  if (clean.includes("/")) {
    const dir = clean.slice(0, clean.lastIndexOf("/") + 1);
    return `${dir}${slug}.json`;
  }
  return `${slug}.json`;
}

function deriveNewPackId(originalId: string, originalRepoPath: string, slug: string): string {
  const cleanRepo = normalizeContentRepoPath(originalRepoPath);
  const lowRepo = cleanRepo.toLowerCase();
  if (cleanRepo.startsWith("crates/mush-pixel/looks/")) {
    return `crates/mush-pixel/looks/${slug}.json`;
  }
  if (lowRepo.endsWith(".rhai")) {
    return `minds/${slug}.rhai`;
  }
  if (lowRepo.endsWith(".envelope.json")) {
    return `minds/${slug}.envelope.json`;
  }
  if (lowRepo.endsWith(".manifest.json")) {
    return `minds/${slug}.manifest.json`;
  }
  if (cleanRepo.startsWith("minds/")) {
    return `minds/${slug}.json`;
  }
  if (cleanRepo.startsWith("tools/")) {
    return `tacsim.tool.${slug}`;
  }
  if (originalId.startsWith("neighborhood.") || cleanRepo.startsWith("atlas/neighborhood.")) {
    return `neighborhood.${slug}`;
  }
  if (originalId.startsWith("region.") || cleanRepo.startsWith("atlas/region.")) {
    return `region.${slug}`;
  }
  if (originalId.startsWith("tacsim.cast.")) return `tacsim.cast.${slug}`;
  if (originalId.startsWith("tacsim.crew.")) return `tacsim.crew.${slug}`;
  if (originalId.startsWith("tacsim.passengers.")) return `tacsim.passengers.${slug}`;
  if (originalId.startsWith("tacsim.quests.")) return `tacsim.quests.${slug}`;
  if (originalId.startsWith("tacsim.pack.")) return `tacsim.pack.${slug}`;
  return `tacsim.pack.${slug}`;
}

/** Preview the derived slug, pack ID, repo path, and target tab before staging a clone. */
export function previewCloneTarget(
  originalId: string,
  originalRepoPath: string,
  rawNewSlug: string,
): CloneTargetPreview {
  const slug = sanitizeSlug(rawNewSlug, "cloned_pack");
  const newRepoPath = deriveNewRepoPath(originalRepoPath, slug);
  const newId = deriveNewPackId(originalId, originalRepoPath, slug);
  const tab = inferTabForPath(newRepoPath);
  return { slug, newId, newRepoPath, tab };
}

function remapSingleMatchingEntry(
  cloned: unknown,
  prefix: string,
  nextKey: string,
  label: string,
): { doc: unknown; remapped: string | null } {
  if (!isRecord(cloned) || !isRecord(cloned.entries)) return { doc: cloned, remapped: null };
  const matching = Object.keys(cloned.entries).filter((k) => k.startsWith(prefix));
  if (matching.length !== 1) return { doc: cloned, remapped: null };
  const oldKey = matching[0]!;
  let nextDoc: unknown = cloned;
  if (oldKey !== nextKey) {
    nextDoc = replaceStringPrefixDeep(cloned, oldKey, nextKey);
  }
  if (label && isRecord(nextDoc) && isRecord(nextDoc.entries)) {
    const targetEntry = nextDoc.entries[nextKey];
    if (isRecord(targetEntry) && isRecord(targetEntry.def)) {
      if (typeof targetEntry.def.label === "string" || !("name" in targetEntry.def)) {
        targetEntry.def.label = label;
      } else if (typeof targetEntry.def.name === "string") {
        targetEntry.def.name = label;
      }
    }
  }
  return { doc: nextDoc, remapped: oldKey !== nextKey ? `${oldKey} -> ${nextKey}` : null };
}

/**
 * Deep-clone an active Content Studio document under a new slug & optional display label,
 * remapping `manifest.id`, resetting `version: 1` & `digest`, rewriting collision-prone
 * entry IDs & internal references across all pack families, and returning a ready-to-stage `WizardResult`.
 */
export function cloneDocumentWithNewSlug(
  sourceDoc: JsonValue,
  originalId: string,
  originalRepoPath: string,
  rawNewSlug: string,
  rawNewLabel?: string,
): WizardResult {
  const { slug, newRepoPath, newId, tab } = previewCloneTarget(
    originalId,
    originalRepoPath,
    rawNewSlug,
  );
  const cleanRepo = normalizeContentRepoPath(originalRepoPath);
  const label = rawNewLabel?.trim() || "";
  const remappedNotes: string[] = [];

  let cloned: unknown = JSON.parse(JSON.stringify(sourceDoc));

  // 1. Station neighborhood pack: remap `neighborhood.<old>` references & optional station display name
  if (
    (originalId.startsWith("neighborhood.") || cleanRepo.startsWith("atlas/neighborhood.")) &&
    newId.startsWith("neighborhood.")
  ) {
    if (originalId && originalId !== newId) {
      cloned = replaceStringPrefixDeep(cloned, originalId, newId);
      remappedNotes.push(`${originalId} -> ${newId}`);
    }
    if (label && isRecord(cloned) && isRecord(cloned.entries)) {
      const nb = cloned.entries.neighborhood;
      const oldName =
        isRecord(nb) && isRecord(nb.def) && typeof nb.def.name === "string" ? nb.def.name : "";
      if (isRecord(nb) && isRecord(nb.def)) {
        nb.def.name = label;
      }
      if (oldName) {
        for (const entry of Object.values(cloned.entries)) {
          if (!isRecord(entry) || !isRecord(entry.def)) continue;
          const kind = entry.kind;
          if (
            (kind === "site" || kind === "locality" || kind === "structure") &&
            entry.def.name === oldName
          ) {
            entry.def.name = label;
          }
        }
      }
    }
  }

  // 2. Region biome pack (`atlas/region.<slug>.json`): remap `region.<old>` & `locality.<old>`
  if (
    (originalId.startsWith("region.") || cleanRepo.startsWith("atlas/region.")) &&
    newId.startsWith("region.") &&
    isRecord(cloned) &&
    isRecord(cloned.entries)
  ) {
    const oldRegionKey = Object.keys(cloned.entries).find((k) => k.startsWith("region."));
    if (oldRegionKey && oldRegionKey !== newId) {
      cloned = replaceStringPrefixDeep(cloned, oldRegionKey, newId);
      remappedNotes.push(`${oldRegionKey} -> ${newId}`);
      const oldStem = oldRegionKey.slice("region.".length);
      const oldLocalityKey = `locality.${oldStem}`;
      const newLocalityKey = `locality.${slug}`;
      if (
        oldStem &&
        isRecord(cloned) &&
        isRecord(cloned.entries) &&
        oldLocalityKey in cloned.entries &&
        oldLocalityKey !== newLocalityKey
      ) {
        cloned = replaceStringPrefixDeep(cloned, oldLocalityKey, newLocalityKey);
        remappedNotes.push(`${oldLocalityKey} -> ${newLocalityKey}`);
      }
    }
    if (label && isRecord(cloned) && isRecord(cloned.entries)) {
      const regEntry = cloned.entries[newId];
      if (isRecord(regEntry) && isRecord(regEntry.def)) regEntry.def.name = label;
      const locEntry = cloned.entries[`locality.${slug}`];
      if (isRecord(locEntry) && isRecord(locEntry.def)) locEntry.def.name = label;
    }
  }

  // 3. Single-entry rules/seed packs: remap family entry ID to avoid load-time duplicate ID collisions
  const familyEntryPrefixes: Array<[string, string]> = [
    ["units/", "tacsim.unit."],
    ["weapons/", "tacsim.weapon."],
    ["sensors/", "tacsim.sensor."],
    ["ammunition/", "tacsim.ammunition."],
    ["plants/", "tacsim.plant."],
    ["space/", "tacsim.space_mount."],
    ["arenas/", "tacsim.arena."],
  ];
  let remappedSingleFamily = false;
  for (const [folderPrefix, entryPrefix] of familyEntryPrefixes) {
    if (cleanRepo.startsWith(folderPrefix)) {
      const r = remapSingleMatchingEntry(cloned, entryPrefix, `${entryPrefix}${slug}`, label);
      cloned = r.doc;
      if (r.remapped) {
        remappedNotes.push(r.remapped);
        remappedSingleFamily = true;
      }
      break;
    }
  }

  // 3b. Single-entry quest or recipe pack
  if (!remappedSingleFamily && cleanRepo.startsWith("quests/") && isRecord(cloned) && isRecord(cloned.entries)) {
    const questKeys = Object.keys(cloned.entries).filter(
      (k) => k.startsWith("quest.") || k.startsWith("tacsim.quest."),
    );
    if (questKeys.length === 1) {
      const oldKey = questKeys[0]!;
      const prefix = oldKey.startsWith("tacsim.quest.") ? "tacsim.quest." : "quest.";
      const r = remapSingleMatchingEntry(cloned, prefix, `${prefix}${slug}`, label);
      cloned = r.doc;
      if (r.remapped) {
        remappedNotes.push(r.remapped);
        remappedSingleFamily = true;
      }
    }
  } else if (
    !remappedSingleFamily &&
    cleanRepo.startsWith("industry/") &&
    isRecord(cloned) &&
    isRecord(cloned.entries)
  ) {
    const keys = Object.keys(cloned.entries);
    if (keys.length === 1) {
      const oldKey = keys[0]!;
      const entry = cloned.entries[oldKey];
      if (isRecord(entry) && entry.kind === "recipe" && oldKey !== slug) {
        const nextEntry = replaceStringPrefixDeep(
          entry,
          `tacsim.hull_kit.${oldKey}`,
          `tacsim.hull_kit.${slug}`,
        );
        cloned.entries = { [slug]: nextEntry };
        remappedNotes.push(`${oldKey} -> ${slug}`);
        remappedSingleFamily = true;
      }
    }
  }

  // 3c. Cast/crew/passenger pack: when all NPC IDs share `npc.<oldStem>_`, remap prefix to `npc.<slug>_`
  if (
    (cleanRepo.startsWith("cast/") ||
      cleanRepo.startsWith("crew/") ||
      cleanRepo.startsWith("passengers/")) &&
    isRecord(cloned) &&
    isRecord(cloned.entries)
  ) {
    const fileStem = cleanRepo
      .slice(cleanRepo.lastIndexOf("/") + 1)
      .replace(/\.json$/i, "");
    const oldNpcPrefix = fileStem ? `npc.${fileStem}_` : "";
    const newNpcPrefix = `npc.${slug}_`;
    const npcKeys = Object.keys(cloned.entries).filter((k) => k.startsWith("npc."));
    if (
      oldNpcPrefix &&
      oldNpcPrefix !== newNpcPrefix &&
      npcKeys.length > 0 &&
      npcKeys.every((k) => k.startsWith(oldNpcPrefix))
    ) {
      cloned = replaceStringPrefixDeep(cloned, oldNpcPrefix, newNpcPrefix);
      remappedNotes.push(`${oldNpcPrefix}* -> ${newNpcPrefix}*`);
    }
  }

  // 4. Look JSON: update label and bind matching unit slug
  if (cleanRepo.startsWith("crates/mush-pixel/looks/") && isRecord(cloned)) {
    if (label) cloned.label = label;
    cloned.units = [`tacsim.unit.${slug}`];
  }

  // 5. Mind script wrapper, mind envelope/manifest JSON, or flat tool JSON
  if (cleanRepo.toLowerCase().endsWith(".rhai") && isRecord(cloned)) {
    cloned.repo_path = newRepoPath;
    cloned.sha256 = ZERO_DIGEST;
  } else if (cleanRepo.startsWith("minds/") && isRecord(cloned)) {
    if (label && typeof cloned.name === "string") cloned.name = label;
    else if (label && typeof cloned.label === "string") cloned.label = label;
    if (typeof cloned.id === "string" && cloned.id.trim()) {
      const oldMindId = cloned.id;
      if (oldMindId !== slug) {
        cloned.id = slug;
        remappedNotes.push(`${oldMindId} -> ${slug}`);
      }
    }
  } else if (cleanRepo.startsWith("tools/") && isRecord(cloned) && !isRecord(cloned.entries)) {
    const oldToolId = typeof cloned.id === "string" ? cloned.id : "";
    const nextToolId = `tacsim.tool.${slug}`;
    cloned.id = nextToolId;
    if (oldToolId && oldToolId !== nextToolId) {
      remappedNotes.push(`${oldToolId} -> ${nextToolId}`);
    }
    if (label) cloned.label = label;
  }

  // 6. Standard signed pack manifest reset (`id`, `version: 1`, `digest`)
  if (isRecord(cloned) && isRecord(cloned.manifest)) {
    cloned.manifest.id = newId;
    cloned.manifest.version = 1;
    cloned.manifest.digest = ZERO_DIGEST;

    // If single entry has a `def.label` or `def.name`, apply custom label when given
    if (label && isRecord(cloned.entries)) {
      const keys = Object.keys(cloned.entries);
      if (keys.length === 1) {
        const first = cloned.entries[keys[0]!];
        if (isRecord(first) && isRecord(first.def)) {
          if (typeof first.def.label === "string") first.def.label = label;
          else if (typeof first.def.name === "string") first.def.name = label;
        }
      }
    }
  }

  const remapSuffix =
    remappedNotes.length > 0 ? ` [remapped: ${remappedNotes.join(", ")}]` : "";

  return {
    primary: {
      id: newId,
      repoPath: newRepoPath,
      tab,
      doc: cloned as JsonValue,
      registrationSnippet: newPackRegistrationSnippet(newId, newRepoPath),
    },
    companions: [],
    summary: `Cloned ${cleanRepo} -> ${newRepoPath} (${newId})${remapSuffix} and staged into Workspace.`,
  };
}
