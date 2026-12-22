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
  healWorkspaceStagedPacks,
  type WorkspaceQualityDomain,
  type WorkspaceQualityGrade,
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
  autoFixable: boolean;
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
  qualityGrade: WorkspaceQualityGrade;
  qualityErrorCount: number;
  qualityWarningCount: number;
  qualityAutoFixableCount: number;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  integrityScore: number;
  grade: WorkspaceQualityGrade;
  readyToStage: boolean;
  findings: CloneVerificationFinding[];
  rollup: WorkspaceQualityRollupReport;
  summary: string;
}

export interface VerifiedCloneResult {
  result: WizardResult;
  beforeVerification: CloneVerificationReport;
  afterVerification: CloneVerificationReport;
  scrubbedSlugLeaks: number;
  remappedCollisions: number;
  domainHealActions: number;
  totalFixes: number;
  summary: string;
}

const SCRUB_DEF_FIELDS = ["area", "body", "location", "region", "station", "venue"] as const;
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

function gradeForCloneScore(score: number): WorkspaceQualityGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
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
 * with the source pack, leaked old-slug identifiers, and all 31 domain quality gates
 * before staging it into the Workspace (Engine #109).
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
    if (isRecord(clonedDoc) && isRecord(clonedDoc.manifest) && Array.isArray(clonedDoc.manifest.requires)) {
      const reqs = clonedDoc.manifest.requires
        .filter((x): x is string => typeof x === "string")
        .sort(cmpOrdinalClone);
      for (const req of reqs) {
        if (req.includes(oldSlug)) leakedSlugPaths.push(`requires:${req}`);
      }
    }
    if (clonedEntries) {
      for (const k of Object.keys(clonedEntries).sort(cmpOrdinalClone)) {
        if (k !== "neighborhood" && k.includes(oldSlug)) {
          leakedSlugPaths.push(`entry:${k}`);
        }
        const raw = clonedEntries[k];
        if (!isRecord(raw) || !isRecord(raw.def)) continue;
        for (const field of SCRUB_DEF_FIELDS) {
          const v = raw.def[field];
          if (typeof v === "string" && v.includes(oldSlug)) {
            leakedSlugPaths.push(`def:${k}.${field}`);
          }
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
    stagedFiles.map((f) => f.currentDoc),
  );
  const row = rollup.rows[0];
  const domain: WorkspaceQualityDomain = row?.domain ?? "unsupported";
  const qualityScore = rollup.overallScore;
  const qualityGrade = rollup.overallGrade;
  const qualityErrorCount = rollup.totalErrors;
  const qualityWarningCount = rollup.totalWarnings;
  const qualityAutoFixableCount = rollup.totalAutoFixable;

  const findings: CloneVerificationFinding[] = [];
  if (packIdCollision) {
    findings.push({
      severity: "error",
      code: "CLONE_PACK_ID_COLLISION",
      target: targetId,
      autoFixable: false,
      message: `Target pack '${targetId}' (${targetRepoPath}) already exists in catalog or workspace.`,
    });
  }
  for (const cid of collidingEntryIds) {
    findings.push({
      severity: "error",
      code: "CLONE_ENTRY_ID_COLLISION",
      target: cid,
      autoFixable: true,
      message: `Cloned entry '${cid}' collides with source pack '${originalId}'.`,
    });
  }
  for (const lp of leakedSlugPaths) {
    findings.push({
      severity: "warning",
      code: "CLONE_OLD_SLUG_LEAK",
      target: lp,
      autoFixable: true,
      message: `Cloned pack still references source slug '${oldSlug}' at ${lp}.`,
    });
  }
  if (qualityErrorCount > 0) {
    findings.push({
      severity: "error",
      code: "CLONE_QUALITY_ERROR",
      target: targetId,
      autoFixable: qualityAutoFixableCount > 0,
      message: row?.nextAction || `Cloned ${domain} pack has ${qualityErrorCount} quality error(s).`,
    });
  } else if (qualityWarningCount > 0) {
    findings.push({
      severity: "warning",
      code: "CLONE_QUALITY_WARNING",
      target: targetId,
      autoFixable: qualityAutoFixableCount > 0,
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
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;

  const rawIntegrity =
    qualityScore -
    (packIdCollision ? 40 : 0) -
    Math.min(30, collidingEntryIds.length * 10) -
    Math.min(20, leakedSlugPaths.length * 5);
  const clamped = Math.max(0, Math.min(100, rawIntegrity));
  const integrityScore = errorCount > 0 ? Math.min(clamped, 74) : clamped;
  const grade = gradeForCloneScore(integrityScore);
  const readyToStage = errorCount === 0;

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
    qualityGrade,
    qualityErrorCount,
    qualityWarningCount,
    qualityAutoFixableCount,
    errorCount,
    warningCount,
    autoFixableCount,
    integrityScore,
    grade,
    readyToStage,
    findings,
    rollup,
    summary: `Clone Grade ${grade} ${integrityScore}% (${domain} · ${errorCount} err · ${warningCount} warn · ${leakedSlugPaths.length} slug leak(s) · ${collidingEntryIds.length} collision(s))`,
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
 * Deep-clone a document under a fresh slug, scrub any leaked old-slug identifiers
 * and colliding source entry keys across internal references, and auto-heal across
 * all 31 Content Studio domains (Engine #109).
 */
export function cloneAndHealDocumentWithNewSlug(
  sourceDoc: JsonValue,
  originalId: string,
  originalRepoPath: string,
  rawNewSlug: string,
  rawNewLabel?: string,
  catalog: CatalogData | null = null,
  stagedFiles: ReadonlyArray<Pick<StagedWorkspaceFile, "id" | "repoPath" | "currentDoc">> = [],
): VerifiedCloneResult {
  const baseClone = cloneDocumentWithNewSlug(
    sourceDoc,
    originalId,
    originalRepoPath,
    rawNewSlug,
    rawNewLabel,
  );
  const beforeVerification = verifyClonedPack(
    sourceDoc,
    originalId,
    originalRepoPath,
    baseClone,
    catalog,
    stagedFiles,
  );

  const oldSlug = beforeVerification.oldSlug;
  const newSlug = beforeVerification.newSlug;
  let workingDoc: unknown = JSON.parse(JSON.stringify(baseClone.primary.doc));
  let scrubbedSlugLeaks = 0;
  let remappedCollisions = 0;

  // Stage 1: Scrub leaked oldSlug occurrences in entry keys and def identifier fields
  if (oldSlug.length >= 3 && oldSlug !== newSlug && isRecord(workingDoc) && isRecord(workingDoc.entries)) {
    const leakKeys = Object.keys(workingDoc.entries)
      .filter((k) => k !== "neighborhood" && k.includes(oldSlug))
      .sort(cmpOrdinalClone);
    for (const oldKey of leakKeys) {
      if (!isRecord(workingDoc) || !isRecord(workingDoc.entries) || !(oldKey in workingDoc.entries)) {
        continue;
      }
      const nextKey = oldKey.split(oldSlug).join(newSlug);
      if (nextKey !== oldKey && !(nextKey in workingDoc.entries)) {
        workingDoc = replaceStringPrefixDeep(workingDoc, oldKey, nextKey);
        scrubbedSlugLeaks += 1;
      }
    }
    if (isRecord(workingDoc) && isRecord(workingDoc.entries)) {
      for (const k of Object.keys(workingDoc.entries).sort(cmpOrdinalClone)) {
        const raw = workingDoc.entries[k];
        if (!isRecord(raw) || !isRecord(raw.def)) continue;
        for (const field of SCRUB_DEF_FIELDS) {
          const v = raw.def[field];
          if (typeof v === "string" && v.includes(oldSlug)) {
            raw.def[field] = v.split(oldSlug).join(newSlug);
            scrubbedSlugLeaks += 1;
          }
        }
      }
    }
  }

  // Stage 2: Remap any entry keys that still collide verbatim with sourceDoc.entries
  const sourceEntries =
    isRecord(sourceDoc) && isRecord(sourceDoc.entries) ? sourceDoc.entries : null;
  if (
    sourceEntries &&
    beforeVerification.targetId !== originalId &&
    isRecord(workingDoc) &&
    isRecord(workingDoc.entries)
  ) {
    const colliding = Object.keys(workingDoc.entries)
      .filter((k) => k !== "neighborhood" && Object.prototype.hasOwnProperty.call(sourceEntries, k))
      .sort(cmpOrdinalClone);
    for (const oldKey of colliding) {
      if (!isRecord(workingDoc) || !isRecord(workingDoc.entries) || !(oldKey in workingDoc.entries)) {
        continue;
      }
      const nextKey = remapCollidingEntryKey(oldKey, newSlug);
      if (nextKey !== oldKey && !(nextKey in workingDoc.entries)) {
        workingDoc = replaceStringPrefixDeep(workingDoc, oldKey, nextKey);
        remappedCollisions += 1;
      }
    }
  }

  // Stage 3: Run 31-domain workspace quality healer on the scrubbed clone
  const healRes = healWorkspaceStagedPacks(
    [
      {
        id: baseClone.primary.id,
        repoPath: baseClone.primary.repoPath,
        currentDoc: workingDoc as JsonValue,
      },
    ],
    catalog,
    stagedFiles.map((f) => f.currentDoc),
  );
  const domainHealActions = healRes.totalActions;
  const finalDoc: JsonValue =
    healRes.healedFiles.length > 0 ? healRes.healedFiles[0]!.nextDoc : (workingDoc as JsonValue);

  const totalFixes = scrubbedSlugLeaks + remappedCollisions + domainHealActions;
  const nextResult: WizardResult = {
    ...baseClone,
    primary: {
      ...baseClone.primary,
      doc: finalDoc,
    },
  };
  const afterVerification = verifyClonedPack(
    sourceDoc,
    originalId,
    originalRepoPath,
    nextResult,
    catalog,
    stagedFiles,
  );

  const summary =
    totalFixes > 0
      ? `Cloned & healed ${normalizeContentRepoPath(originalRepoPath)} -> ${baseClone.primary.repoPath} (${totalFixes} fix(es): ${scrubbedSlugLeaks} slug leak, ${remappedCollisions} collision, ${domainHealActions} domain heal · Grade ${beforeVerification.grade} ${beforeVerification.integrityScore}% -> Grade ${afterVerification.grade} ${afterVerification.integrityScore}%).`
      : `Cloned & verified ${normalizeContentRepoPath(originalRepoPath)} -> ${baseClone.primary.repoPath} (Grade ${afterVerification.grade} ${afterVerification.integrityScore}%, 0 fixes needed).`;
  nextResult.summary = summary;

  return {
    result: nextResult,
    beforeVerification,
    afterVerification,
    scrubbedSlugLeaks,
    remappedCollisions,
    domainHealActions,
    totalFixes,
    summary,
  };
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
  grade: WorkspaceQualityGrade;
  totalFixes: number;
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
  totalFixesApplied: number;
  lowestIntegrityScore: number;
  averageIntegrityScore: number;
  batchGrade: WorkspaceQualityGrade;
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
 * Batch-clone a source Content Studio pack into an entire verified & healed
 * variant family in 1 click, tracking intra-batch ID/path collisions alongside
 * catalog and workspace collisions, and bundling all ready variants into a single
 * `WizardResult` ready to stage (PR 250 / Engine #132).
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
  let totalFixesApplied = 0;
  let scoreSum = 0;
  let lowestIntegrityScore = specs.length > 0 ? 100 : 0;

  for (const spec of specs) {
    const label = (spec.label ?? "").trim();
    const preview = previewCloneTarget(originalId, originalRepoPath, spec.slug);
    const duplicateInBatch = seenBatchTargetIds.has(preview.newId);
    const verified = cloneAndHealDocumentWithNewSlug(
      sourceDoc,
      originalId,
      originalRepoPath,
      spec.slug,
      label,
      catalog,
      cumulativeStaged,
    );
    const after = verified.afterVerification;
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

    totalFixesApplied += verified.totalFixes;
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
      grade: after.grade,
      totalFixes: verified.totalFixes,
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
  const batchGrade: WorkspaceQualityGrade =
    requestedCount === 0 ? "F" : gradeForCloneScore(lowestIntegrityScore);
  const allReadyToStage = requestedCount > 0 && blockedCount === 0;

  const summary =
    requestedCount === 0
      ? "Variant Family Batch: 0 variants requested."
      : `Variant Family Grade ${batchGrade} (${lowestIntegrityScore}% min / ${averageIntegrityScore}% avg) · ${readyCount}/${requestedCount} ready · ${duplicateTargetCount} dup · ${totalFixesApplied} fix(es)`;

  const combinedWizardResult: WizardResult | null =
    readyFiles.length > 0
      ? {
          primary: readyFiles[0]!,
          companions: readyFiles.slice(1),
          summary,
        }
      : null;

  const mdLines: string[] = [
    `### Variant Family Clone Batch (Grade ${batchGrade} · ${readyCount}/${requestedCount} ready)`,
    `- **Source**: \`${originalId}\` (\`${normalizeContentRepoPath(originalRepoPath)}\`)`,
    `- **Integrity**: ${lowestIntegrityScore}% min / ${averageIntegrityScore}% avg · **Total Fixes**: ${totalFixesApplied} · **Duplicates**: ${duplicateTargetCount}`,
  ];
  if (variants.length > 0) {
    mdLines.push(
      "",
      "| Slug | Target Pack | Path | Grade | Score | Fixes | Status |",
      "| :--- | :--- | :--- | :---: | :---: | :---: | :---: |",
    );
    for (const v of variants) {
      mdLines.push(
        `| \`${v.slug}\` | \`${v.targetId}\` | \`${v.targetRepoPath}\` | ${v.grade} | ${v.integrityScore}% | ${v.totalFixes} | ${v.readyToStage ? "ready" : v.duplicateInBatch ? "duplicate" : "blocked"} |`,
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
    totalFixesApplied,
    lowestIntegrityScore,
    averageIntegrityScore,
    batchGrade,
    allReadyToStage,
    variants,
    combinedWizardResult,
    summary,
    markdownSummary: mdLines.join("\n"),
  };
}
