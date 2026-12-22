// One-Click Pack & Document Cloner: deep-clones any existing station, region biome,
// unit/ship, look, weapon/sensor/space-mount/ammo/arena/recipe, cast, quest, or mind
// script under a fresh slug with remapped manifest IDs, collision-free entry keys,
// deep internal reference rewriting, and reset version/digest (Content Studio PR 15 & PR 67).
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet, type CatalogData, type StudioSubTab } from "./store";
import { sanitizeSlug, type WizardGeneratedFile, type WizardResult } from "./studio-wizards";
import type { StagedWorkspaceFile } from "./workspace-pr";
import {
  analyzeWorkspaceQualityRollup,
  type WorkspaceQualityDomain,
  type WorkspaceQualityRollupReport,
} from "./workspace-quality-rollup";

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

/** Fields that name another entry of the same pack by an id without a dot (the lane and sky packs). */
const ENTRY_REFERENCE_FIELDS = new Set([
  "anchor_body",
  "body",
  "from",
  "home",
  "location",
  "parent",
  "places",
  "to",
]);

/**
 * Rename entry keys and the references to them. A reference is a whole value: a dotted entry id,
 * a plain id in a field that is known to hold one, or the pack's own id, alone or before an entry id.
 * Prose and the ids of other packs stay as they are.
 */
function renameEntries(
  doc: unknown,
  renames: ReadonlyMap<string, string>,
  oldPackId = "",
  newPackId = "",
): unknown {
  const renameValue = (value: string, field: string): string => {
    const next = renames.get(value);
    if (next !== undefined && (value.includes(".") || ENTRY_REFERENCE_FIELDS.has(field))) return next;
    if (!oldPackId || !value.startsWith(oldPackId) || /\s/.test(value)) return value;
    const rest = value.slice(oldPackId.length);
    if (rest === "") return newPackId;
    if (rest[0] !== "." && rest[0] !== "/") return value;
    const entryId = rest.slice(1);
    return `${newPackId}${rest[0]}${renames.get(entryId) ?? entryId}`;
  };
  const walk = (value: unknown, field: string): unknown => {
    if (typeof value === "string") return renameValue(value, field);
    if (Array.isArray(value)) return value.map((item) => walk(item, field));
    if (!isRecord(value)) return value;
    return Object.fromEntries(
      Object.entries(value).map(([key, item]) => [
        field === "entries" ? (renames.get(key) ?? key) : key,
        // A port keeps its routes by destination, so the field name is one level up.
        field === "routes" && Array.isArray(item)
          ? item.map((id) => (typeof id === "string" ? (renames.get(id) ?? id) : id))
          : walk(item, key),
      ]),
    );
  };
  return walk(doc, "");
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
    nextDoc = renameEntries(cloned, new Map([[oldKey, nextKey]]));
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
 * entry IDs & internal references across all pack families, and returning a `WizardResult` to stage.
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
      cloned = renameEntries(cloned, new Map(), originalId, newId);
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
      cloned = renameEntries(cloned, new Map([[oldRegionKey, newId]]));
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
        cloned = renameEntries(cloned, new Map([[oldLocalityKey, newLocalityKey]]));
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
        const nextEntry = renameEntries(
          entry,
          new Map([[`tacsim.hull_kit.${oldKey}`, `tacsim.hull_kit.${slug}`]]),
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
      cloned = renameEntries(
        cloned,
        new Map(npcKeys.map((k) => [k, newNpcPrefix + k.slice(oldNpcPrefix.length)])),
      );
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

export type CloneVerificationFindingCode =
  | "CLONE_PACK_ID_COLLISION"
  | "CLONE_ENTRY_ID_COLLISION"
  | "CLONE_OLD_SLUG_LEAK"
  | "CLONE_QUALITY_ERROR"
  | "CLONE_QUALITY_WARNING";

export interface CloneVerificationFinding {
  severity: "error" | "warning";
  code: CloneVerificationFindingCode;
  target: string;
  message: string;
}

export interface CloneVerificationReport {
  sourceId: string;
  targetId: string;
  targetRepoPath: string;
  oldSlug: string;
  newSlug: string;
  domain: WorkspaceQualityDomain;
  packIdCollision: boolean;
  collidingEntryIds: string[];
  leakedSlugPaths: string[];
  qualityScore: number;
  qualityErrorCount: number;
  qualityWarningCount: number;
  errorCount: number;
  warningCount: number;
  integrityScore: number;
  /** False only when the clone would share an id or a path with a pack that exists. */
  readyToStage: boolean;
  findings: CloneVerificationFinding[];
  rollup: WorkspaceQualityRollupReport;
  summary: string;
}

export interface VerifiedCloneResult {
  result: WizardResult;
  verification: CloneVerificationReport;
  renamedEntryCount: number;
}

const COLLISION_REMAP_PREFIXES = [
  "tacsim.ammunition.",
  "tacsim.space_mount.",
  "tacsim.weapon.",
  "tacsim.sensor.",
  "tacsim.plant.",
  "tacsim.arena.",
  "tacsim.quest.",
  "tacsim.unit.",
  "tacsim.tool.",
  "structure.",
  "locality.",
  "region.",
  "route.",
  "relay.",
  "quest.",
  "room.",
  "site.",
  "lore.",
  "port.",
  "item.",
  "npc.",
] as const;

function cmpOrdinalClone(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function extractOldSlug(originalId: string, originalRepoPath: string): string {
  const cleanRepo = normalizeContentRepoPath(originalRepoPath);
  const slash = cleanRepo.lastIndexOf("/");
  let stem = slash >= 0 ? cleanRepo.slice(slash + 1) : cleanRepo;
  const low = stem.toLowerCase();
  if (low.endsWith(".envelope.json")) stem = stem.slice(0, -".envelope.json".length);
  else if (low.endsWith(".manifest.json")) stem = stem.slice(0, -".manifest.json".length);
  else if (low.endsWith(".draft.json")) stem = stem.slice(0, -".draft.json".length);
  else if (low.endsWith(".json")) stem = stem.slice(0, -".json".length);
  else if (low.endsWith(".rhai")) stem = stem.slice(0, -".rhai".length);
  if (stem.startsWith("neighborhood.")) stem = stem.slice("neighborhood.".length);
  else if (stem.startsWith("region.")) stem = stem.slice("region.".length);
  if (stem.trim()) return stem.trim();

  let id = (originalId ?? "").trim();
  for (const pfx of [
    "neighborhood.",
    "region.",
    "tacsim.passengers.",
    "tacsim.quests.",
    "tacsim.pack.",
    "tacsim.cast.",
    "tacsim.crew.",
    "tacsim.tool.",
  ]) {
    if (id.startsWith(pfx)) {
      id = id.slice(pfx.length);
      break;
    }
  }
  return id;
}

/**
 * Audit a cloned Content Studio pack for pack-ID collisions, entry-ID collisions
 * with the source pack, leaked old-slug identifiers, and the advice of its domain's audit.
 */
export function verifyClonedPack(
  sourceDoc: JsonValue,
  originalId: string,
  originalRepoPath: string,
  cloneResult: WizardResult,
  catalog: CatalogData | null = null,
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">> = [],
): CloneVerificationReport {
  const targetId = cloneResult.primary.id;
  const targetRepoPath = normalizeContentRepoPath(cloneResult.primary.repoPath);
  const oldSlug = extractOldSlug(originalId, originalRepoPath);
  const newSlug = extractOldSlug(targetId, targetRepoPath);

  const existingIds = new Set<string>();
  const existingPaths = new Set<string>();
  for (const p of catalog?.packs ?? []) {
    if (p.id) existingIds.add(p.id);
    if (p.repo_path) existingPaths.add(normalizeContentRepoPath(p.repo_path).toLowerCase());
  }
  for (const f of stagedFiles) {
    if (f.id) existingIds.add(f.id);
    if (f.repoPath) existingPaths.add(normalizeContentRepoPath(f.repoPath).toLowerCase());
  }
  const packIdCollision =
    existingIds.has(targetId) || existingPaths.has(targetRepoPath.toLowerCase());

  const sourceEntries =
    isRecord(sourceDoc) && isRecord(sourceDoc.entries) ? sourceDoc.entries : null;
  const clonedDoc = cloneResult.primary.doc;
  const clonedEntries =
    isRecord(clonedDoc) && isRecord(clonedDoc.entries) ? clonedDoc.entries : null;

  const collidingEntryIds: string[] = [];
  if (sourceEntries && clonedEntries && targetId !== originalId) {
    for (const k of Object.keys(clonedEntries).sort(cmpOrdinalClone)) {
      if (k === "neighborhood") continue;
      if (Object.prototype.hasOwnProperty.call(sourceEntries, k)) {
        collidingEntryIds.push(k);
      }
    }
  }

  const leakedSlugPaths: string[] = [];
  if (oldSlug.length >= 3 && oldSlug !== newSlug) {
    if (clonedEntries) {
      for (const k of Object.keys(clonedEntries).sort(cmpOrdinalClone)) {
        if (k !== "neighborhood" && k.includes(oldSlug)) {
          leakedSlugPaths.push(`entry:${k}`);
        }
      }
    }
  }

  const rollup = analyzeWorkspaceQualityRollup(
    [
      {
        id: targetId,
        repoPath: targetRepoPath,
        currentDoc: clonedDoc,
      },
    ],
    catalog,
    stagedFiles,
  );
  const row = rollup.rows[0];
  const domain: WorkspaceQualityDomain = row?.domain ?? "unsupported";
  const qualityScore = rollup.overallScore;
  const qualityErrorCount = rollup.totalErrors;
  const qualityWarningCount = rollup.totalWarnings;

  const findings: CloneVerificationFinding[] = [];
  if (packIdCollision) {
    findings.push({
      severity: "error",
      code: "CLONE_PACK_ID_COLLISION",
      target: targetId,
      message: `Target pack '${targetId}' (${targetRepoPath}) already exists in catalog or workspace.`,
    });
  }
  for (const cid of collidingEntryIds) {
    findings.push({
      severity: "error",
      code: "CLONE_ENTRY_ID_COLLISION",
      target: cid,
      message: `Cloned entry '${cid}' collides with source pack '${originalId}'.`,
    });
  }
  for (const lp of leakedSlugPaths) {
    findings.push({
      severity: "warning",
      code: "CLONE_OLD_SLUG_LEAK",
      target: lp,
      message: `Cloned pack still references source slug '${oldSlug}' at ${lp}.`,
    });
  }
  if (qualityErrorCount > 0) {
    findings.push({
      severity: "error",
      code: "CLONE_QUALITY_ERROR",
      target: targetId,
      message: row?.nextAction || `Cloned ${domain} pack has ${qualityErrorCount} quality error(s).`,
    });
  } else if (qualityWarningCount > 0) {
    findings.push({
      severity: "warning",
      code: "CLONE_QUALITY_WARNING",
      target: targetId,
      message: row?.nextAction || `Cloned ${domain} pack has ${qualityWarningCount} quality warning(s).`,
    });
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      cmpOrdinalClone(a.code, b.code) ||
      cmpOrdinalClone(a.target, b.target),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;

  const rawIntegrity =
    qualityScore -
    (packIdCollision ? 40 : 0) -
    Math.min(30, collidingEntryIds.length * 10) -
    Math.min(20, leakedSlugPaths.length * 5);
  const clamped = Math.max(0, Math.min(100, rawIntegrity));
  const integrityScore = errorCount > 0 ? Math.min(clamped, 74) : clamped;
  const readyToStage = !packIdCollision && collidingEntryIds.length === 0;

  return {
    sourceId: originalId,
    targetId,
    targetRepoPath,
    oldSlug,
    newSlug,
    domain,
    packIdCollision,
    collidingEntryIds,
    leakedSlugPaths,
    qualityScore,
    qualityErrorCount,
    qualityWarningCount,
    errorCount,
    warningCount,
    integrityScore,
    readyToStage,
    findings,
    rollup,
    summary: `Clone: advice score ${integrityScore}% (${domain} · ${errorCount} err · ${warningCount} warn · ${leakedSlugPaths.length} slug leak(s) · ${collidingEntryIds.length} collision(s))`,
  };
}

function remapCollidingEntryKey(key: string, newSlug: string): string {
  for (const pfx of COLLISION_REMAP_PREFIXES) {
    if (key.startsWith(pfx)) {
      const rest = key.slice(pfx.length);
      if (rest.startsWith(`${newSlug}_`)) return key;
      return `${pfx}${newSlug}_${rest}`;
    }
  }
  return key.startsWith(`${newSlug}_`) ? key : `${newSlug}_${key}`;
}

/**
 * Clone a document under a new slug, and give every entry that would share its id with the
 * source a fresh one. Nothing else in the clone changes.
 */
export function cloneWithFreshEntryIds(
  sourceDoc: JsonValue,
  originalId: string,
  originalRepoPath: string,
  rawNewSlug: string,
  rawNewLabel?: string,
  catalog: CatalogData | null = null,
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">> = [],
): VerifiedCloneResult {
  const verify = (clone: WizardResult) =>
    verifyClonedPack(sourceDoc, originalId, originalRepoPath, clone, catalog, stagedFiles);
  const draft = cloneDocumentWithNewSlug(
    sourceDoc,
    originalId,
    originalRepoPath,
    rawNewSlug,
    rawNewLabel,
  );
  const { collidingEntryIds, oldSlug, newSlug } = verify(draft);

  const cloned = draft.primary.doc;
  const taken = new Set(isRecord(cloned) && isRecord(cloned.entries) ? Object.keys(cloned.entries) : []);
  const renames = new Map<string, string>();
  for (const key of collidingEntryIds) {
    const next =
      oldSlug.length >= 3 && key.includes(oldSlug)
        ? key.split(oldSlug).join(newSlug)
        : remapCollidingEntryKey(key, newSlug);
    if (taken.has(next)) continue;
    taken.add(next);
    renames.set(key, next);
  }

  const result: WizardResult = {
    ...draft,
    primary: {
      ...draft.primary,
      doc: renameEntries(cloned, renames, originalId, draft.primary.id) as JsonValue,
    },
  };
  const verification = verify(result);
  result.summary = `Cloned ${normalizeContentRepoPath(originalRepoPath)} -> ${draft.primary.repoPath} (${renames.size} entry id(s) renamed).`;
  return { result, verification, renamedEntryCount: renames.size };
}

export interface VariantCloneSpec {
  slug: string;
  label?: string;
}

export interface VariantFamilyCloneItem {
  slug: string;
  label: string;
  targetId: string;
  targetRepoPath: string;
  duplicateInBatch: boolean;
  packIdCollision: boolean;
  readyToStage: boolean;
  integrityScore: number;
  renamedEntryCount: number;
  errorCount: number;
  warningCount: number;
  wizardFile: WizardGeneratedFile;
  summary: string;
}

export interface VariantFamilyBatchResult {
  sourceId: string;
  sourceRepoPath: string;
  requestedCount: number;
  readyCount: number;
  blockedCount: number;
  duplicateTargetCount: number;
  lowestIntegrityScore: number;
  averageIntegrityScore: number;
  allReadyToStage: boolean;
  variants: VariantFamilyCloneItem[];
  combinedWizardResult: WizardResult | null;
  summary: string;
  markdownSummary: string;
}

function roundAwayClone(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

/**
 * Parse a comma-separated list of variant specs such as
 * `"line_tank_mk2:Line Tank Mk II, line_tank_mk3:Line Tank Mk III"`
 * or `"line_tank_mk2, line_tank_mk3"` into normalized `VariantCloneSpec[]`.
 */
export function parseVariantFamilySpecs(rawCsv: string): VariantCloneSpec[] {
  const out: VariantCloneSpec[] = [];
  for (const part of rawCsv.split(",")) {
    const trimmed = part.trim();
    if (!trimmed) continue;
    const colonIdx = trimmed.indexOf(":");
    if (colonIdx >= 0) {
      const slug = trimmed.slice(0, colonIdx).trim();
      const label = trimmed.slice(colonIdx + 1).trim();
      if (slug) out.push({ slug, label });
    } else {
      out.push({ slug: trimmed, label: "" });
    }
  }
  return out;
}

/**
 * Batch-clone a source Content Studio pack into an entire
 * variant family, tracking intra-batch ID/path collisions alongside
 * catalog and workspace collisions, and bundling all ready variants into a single
 * `WizardResult`.
 */
export function cloneVariantFamilyBatch(
  sourceDoc: JsonValue,
  originalId: string,
  originalRepoPath: string,
  specs: ReadonlyArray<VariantCloneSpec>,
  catalog: CatalogData | null = null,
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">> = [],
): VariantFamilyBatchResult {
  const cumulativeStaged = [...stagedFiles];
  const seenBatchTargetIds = new Set<string>();
  const variants: VariantFamilyCloneItem[] = [];
  const readyFiles: WizardGeneratedFile[] = [];

  let readyCount = 0;
  let blockedCount = 0;
  let duplicateTargetCount = 0;
  let scoreSum = 0;
  let lowestIntegrityScore = specs.length > 0 ? 100 : 0;

  for (const spec of specs) {
    const label = (spec.label ?? "").trim();
    const preview = previewCloneTarget(originalId, originalRepoPath, spec.slug);
    const duplicateInBatch = seenBatchTargetIds.has(preview.newId);
    const verified = cloneWithFreshEntryIds(
      sourceDoc,
      originalId,
      originalRepoPath,
      spec.slug,
      label,
      catalog,
      cumulativeStaged,
    );
    const after = verified.verification;
    if (duplicateInBatch) duplicateTargetCount += 1;

    const itemReady = after.readyToStage && !duplicateInBatch;
    if (itemReady) {
      readyCount += 1;
      readyFiles.push(verified.result.primary);
    } else {
      blockedCount += 1;
    }

    seenBatchTargetIds.add(after.targetId);
    cumulativeStaged.push({
      id: after.targetId,
      repoPath: after.targetRepoPath,
      currentDoc: verified.result.primary.doc,
    });

    scoreSum += after.integrityScore;
    if (after.integrityScore < lowestIntegrityScore) {
      lowestIntegrityScore = after.integrityScore;
    }

    variants.push({
      slug: after.newSlug,
      label,
      targetId: after.targetId,
      targetRepoPath: after.targetRepoPath,
      duplicateInBatch,
      packIdCollision: after.packIdCollision,
      readyToStage: itemReady,
      integrityScore: after.integrityScore,
      renamedEntryCount: verified.renamedEntryCount,
      errorCount: after.errorCount,
      warningCount: after.warningCount,
      wizardFile: verified.result.primary,
      summary: duplicateInBatch
        ? `Duplicate variant target '${after.targetId}' inside batch.`
        : after.summary,
    });
  }

  const requestedCount = variants.length;
  const averageIntegrityScore =
    requestedCount > 0 ? roundAwayClone(scoreSum / requestedCount) : 0;
  const allReadyToStage = requestedCount > 0 && blockedCount === 0;

  const summary =
    requestedCount === 0
      ? "Variant Family Batch: 0 variants requested."
      : `Variant family: ${readyCount}/${requestedCount} with a free id · ${duplicateTargetCount} duplicate(s) · advice score ${lowestIntegrityScore}% min / ${averageIntegrityScore}% avg`;

  const combinedWizardResult: WizardResult | null =
    readyFiles.length > 0
      ? {
          primary: readyFiles[0]!,
          companions: readyFiles.slice(1),
          summary,
        }
      : null;

  const mdLines: string[] = [
    `### Variant Family Clone Batch (${readyCount}/${requestedCount} with a free id)`,
    `- **Source**: \`${originalId}\` (\`${normalizeContentRepoPath(originalRepoPath)}\`)`,
    `- **Advice score**: ${lowestIntegrityScore}% min / ${averageIntegrityScore}% avg · **Duplicates**: ${duplicateTargetCount}`,
  ];
  if (variants.length > 0) {
    mdLines.push(
      "",
      "| Slug | Target pack | Path | Advice score | Ids renamed | Status |",
      "| :--- | :--- | :--- | :---: | :---: | :---: |",
    );
    for (const v of variants) {
      mdLines.push(
        `| \`${v.slug}\` | \`${v.targetId}\` | \`${v.targetRepoPath}\` | ${v.integrityScore}% | ${v.renamedEntryCount} | ${v.readyToStage ? "free" : v.duplicateInBatch ? "duplicate" : "taken"} |`,
      );
    }
  }

  return {
    sourceId: originalId,
    sourceRepoPath: normalizeContentRepoPath(originalRepoPath),
    requestedCount,
    readyCount,
    blockedCount,
    duplicateTargetCount,
    lowestIntegrityScore,
    averageIntegrityScore,
    allReadyToStage,
    variants,
    combinedWizardResult,
    summary,
    markdownSummary: mdLines.join("\n"),
  };
}
