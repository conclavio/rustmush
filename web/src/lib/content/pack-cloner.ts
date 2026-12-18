// One-Click Pack & Document Cloner: deep-clones any existing station, unit/ship,
// look, weapon/component, cast, quest, or mind script under a fresh slug with
// remapped manifest IDs, internal references, and reset version/digest
// (Content Studio PR 15).
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet, type StudioSubTab } from "./store";
import { sanitizeSlug, type WizardResult } from "./studio-wizards";

const ZERO_DIGEST = "0".repeat(64);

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
  if (repoPath.startsWith("units/")) return "units";
  if (repoPath.startsWith("crates/mush-pixel/looks/")) return "looks";
  if (repoPath.startsWith("cast/") || repoPath.startsWith("crew/") || repoPath.startsWith("passengers/")) {
    return "npcs";
  }
  if (repoPath.startsWith("quests/")) return "quests";
  if (repoPath.startsWith("lane/") || repoPath.startsWith("relays/") || repoPath.startsWith("sky/")) {
    return "corridor";
  }
  return "components";
}

function deriveNewRepoPath(originalRepoPath: string, slug: string): string {
  const clean = originalRepoPath.trim();
  if (clean.startsWith("atlas/neighborhood.")) {
    return `atlas/neighborhood.${slug}.json`;
  }
  if (clean.startsWith("crates/mush-pixel/looks/")) {
    return `crates/mush-pixel/looks/${slug}.json`;
  }
  if (clean.endsWith(".rhai")) {
    const dir = clean.includes("/") ? clean.slice(0, clean.lastIndexOf("/") + 1) : "minds/";
    return `${dir}${slug}.rhai`;
  }
  if (clean.includes("/")) {
    const dir = clean.slice(0, clean.lastIndexOf("/") + 1);
    return `${dir}${slug}.json`;
  }
  return `${slug}.json`;
}

function deriveNewPackId(originalId: string, originalRepoPath: string, slug: string): string {
  if (originalRepoPath.startsWith("crates/mush-pixel/looks/")) {
    return `crates/mush-pixel/looks/${slug}.json`;
  }
  if (originalRepoPath.endsWith(".rhai")) {
    return `minds/${slug}.rhai`;
  }
  if (originalId.startsWith("neighborhood.")) return `neighborhood.${slug}`;
  if (originalId.startsWith("tacsim.cast.")) return `tacsim.cast.${slug}`;
  if (originalId.startsWith("tacsim.crew.")) return `tacsim.crew.${slug}`;
  if (originalId.startsWith("tacsim.passengers.")) return `tacsim.passengers.${slug}`;
  if (originalId.startsWith("tacsim.quests.")) return `tacsim.quests.${slug}`;
  if (originalId.startsWith("tacsim.pack.")) return `tacsim.pack.${slug}`;
  return `tacsim.pack.${slug}`;
}

/**
 * Deep-clone an active Content Studio document under a new slug & optional display label,
 * remapping `manifest.id`, resetting `version: 1` & `digest`, rewriting internal ID
 * references, and returning a ready-to-stage `WizardResult`.
 */
export function cloneDocumentWithNewSlug(
  sourceDoc: JsonValue,
  originalId: string,
  originalRepoPath: string,
  rawNewSlug: string,
  rawNewLabel?: string,
): WizardResult {
  const slug = sanitizeSlug(rawNewSlug, "cloned_pack");
  const newRepoPath = deriveNewRepoPath(originalRepoPath, slug);
  const newId = deriveNewPackId(originalId, originalRepoPath, slug);
  const tab = inferTabForPath(newRepoPath);
  const label = rawNewLabel?.trim() || "";

  let cloned: unknown = JSON.parse(JSON.stringify(sourceDoc));

  // 1. Station neighborhood pack: remap `neighborhood.<old>` references across the whole tree
  if (originalId.startsWith("neighborhood.") && newId.startsWith("neighborhood.")) {
    cloned = replaceStringPrefixDeep(cloned, originalId, newId);
  }

  // 2. Unit pack: remap `tacsim.unit.<oldSlug>` -> `tacsim.unit.<slug>`
  if (originalRepoPath.startsWith("units/") && isRecord(cloned) && isRecord(cloned.entries)) {
    const unitKey = Object.keys(cloned.entries).find((k) => k.startsWith("tacsim.unit."));
    const nextUnitKey = `tacsim.unit.${slug}`;
    if (unitKey && unitKey !== nextUnitKey) {
      cloned = replaceStringPrefixDeep(cloned, unitKey, nextUnitKey);
    }
    if (label && isRecord(cloned) && isRecord(cloned.entries)) {
      const targetEntry = cloned.entries[nextUnitKey];
      if (isRecord(targetEntry) && isRecord(targetEntry.def)) {
        targetEntry.def.label = label;
      }
    }
  }

  // 3. Look JSON: update label and optionally bind matching unit slug
  if (originalRepoPath.startsWith("crates/mush-pixel/looks/") && isRecord(cloned)) {
    if (label) cloned.label = label;
    cloned.units = [`tacsim.unit.${slug}`];
  }

  // 4. Mind script wrapper
  if (originalRepoPath.endsWith(".rhai") && isRecord(cloned)) {
    cloned.repo_path = newRepoPath;
    cloned.sha256 = ZERO_DIGEST;
  }

  // 5. Standard signed pack manifest reset (`id`, `version: 1`, `digest`)
  if (isRecord(cloned) && isRecord(cloned.manifest)) {
    cloned.manifest.id = newId;
    cloned.manifest.version = 1;
    cloned.manifest.digest = ZERO_DIGEST;

    // If single non-unit entry has a `def.label`, apply custom label when given
    if (label && !originalRepoPath.startsWith("units/") && isRecord(cloned.entries)) {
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

  return {
    primary: {
      id: newId,
      repoPath: newRepoPath,
      tab,
      doc: cloned as JsonValue,
      registrationSnippet: newPackRegistrationSnippet(newId, newRepoPath),
    },
    companions: [],
    summary: `Cloned ${originalRepoPath} -> ${newRepoPath} (${newId}) and staged into Workspace.`,
  };
}
