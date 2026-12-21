// Region Biome & Locality Pack Readiness Gate + 1-Click 5-Stage Healer
// (Content Studio PR 225 — Engine #107, Domain #31).
// Audits `atlas/region.*.json` packs for `mush-atlas` region/locality schema
// compliance, extent/footprint geometry, background relief, and TacSim 2350
// theme prose guardrails.
import type { JsonValue } from "../proto";

export type RegionBiomeGrade = "A" | "B" | "C" | "D" | "F";

export const VALID_REGION_KINDS = ["surface", "orbital", "station", "system"] as const;
export const VALID_LOCALITY_KINDS = [
  "port",
  "extraction",
  "facility",
  "outpost",
  "settlement",
  "depot",
  "relay",
] as const;

export const CANONICAL_2350_BANNED_TERMS: readonly string[] = [
  "warp",
  "hyperspace",
  "FTL",
  "teleport",
  "alien",
  "android",
  "gravity plating",
  "you see",
];

export const CANONICAL_2350_POV_RULES =
  'Present tense, no second person, no "you see"; no named NPCs in a room desc.';

export const MIN_GROUND_RESOLUTION_CM = 50;
export const MAX_GROUND_RESOLUTION_CM = 10000;

export type RegionBiomeFindingCode =
  | "MISSING_REGION_ENTRY"
  | "BLANK_REGION_NAME"
  | "INVALID_REGION_KIND"
  | "INVALID_REGION_EXTENT"
  | "INVALID_GROUND_RESOLUTION"
  | "MISSING_OR_INVALID_BACKGROUND"
  | "MISSING_2350_THEME_GUARDRAILS"
  | "LOCALITY_BLANK_NAME"
  | "LOCALITY_INVALID_KIND"
  | "LOCALITY_ORPHAN_REGION_REF"
  | "LOCALITY_INVALID_FOOTPRINT";

export interface RegionBiomeFinding {
  severity: "error" | "warning";
  code: RegionBiomeFindingCode;
  entryId: string;
  autoFixable: boolean;
  message: string;
}

export interface RegionBiomeReadinessReport {
  regionCount: number;
  localityCount: number;
  totalAreaKm2: number;
  bannedTermCount: number;
  has2350ThemeGuardrails: boolean;
  errorCount: number;
  warningCount: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: RegionBiomeGrade;
  readyForRelease: boolean;
  findings: RegionBiomeFinding[];
  nextPriorityAction: string;
}

export interface RegionBiomeHealResult {
  doc: JsonValue;
  changed: boolean;
  synthesizedRegions: number;
  repairedRegions: number;
  repairedThemes: number;
  repairedLocalities: number;
  totalActions: number;
  beforeReadiness: RegionBiomeReadinessReport;
  afterReadiness: RegionBiomeReadinessReport;
  summary: string;
}

function cmpOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isObj(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

function roundAwayFromZero(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function round3(v: number): number {
  return roundAwayFromZero(v * 1000) / 1000;
}

function gradeForScore(score: number): RegionBiomeGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

function humanizeSlug(rawId: string, prefix: string): string {
  const stripped = rawId.startsWith(prefix) ? rawId.slice(prefix.length) : rawId;
  const parts = stripped
    .split(/[_\-.]+/)
    .map((p) => p.trim())
    .filter((p) => p.length > 0);
  if (parts.length === 0) return "Frontier Region";
  return parts.map((p) => p[0]!.toUpperCase() + p.slice(1)).join(" ");
}

function parseExtent(raw: unknown): [number, number, number, number] | null {
  if (!Array.isArray(raw) || raw.length !== 2) return null;
  const p0 = raw[0];
  const p1 = raw[1];
  if (!Array.isArray(p0) || p0.length !== 2 || !Array.isArray(p1) || p1.length !== 2) return null;
  const x0 = Number(p0[0]);
  const y0 = Number(p0[1]);
  const x1 = Number(p1[0]);
  const y1 = Number(p1[1]);
  if (!Number.isFinite(x0) || !Number.isFinite(y0) || !Number.isFinite(x1) || !Number.isFinite(y1)) {
    return null;
  }
  if (x1 <= x0 || y1 <= y0) return null;
  return [x0, y0, x1, y1];
}

function isValidFootprint(
  raw: unknown,
  extent: [number, number, number, number] | null,
): boolean {
  if (!Array.isArray(raw) || raw.length < 3) return false;
  let minX = Number.POSITIVE_INFINITY;
  let maxX = Number.NEGATIVE_INFINITY;
  let minY = Number.POSITIVE_INFINITY;
  let maxY = Number.NEGATIVE_INFINITY;
  for (const pt of raw) {
    if (!Array.isArray(pt) || pt.length !== 2) return false;
    const x = Number(pt[0]);
    const y = Number(pt[1]);
    if (!Number.isFinite(x) || !Number.isFinite(y)) return false;
    if (extent && (x < extent[0] || x > extent[2] || y < extent[1] || y > extent[3])) {
      return false;
    }
    if (x < minX) minX = x;
    if (x > maxX) maxX = x;
    if (y < minY) minY = y;
    if (y > maxY) maxY = y;
  }
  return maxX > minX && maxY > minY;
}

function countCanonicalBannedMatches(theme: Record<string, unknown> | null): {
  totalTerms: number;
  canonicalHits: number;
  hasGuardrails: boolean;
} {
  if (!theme) return { totalTerms: 0, canonicalHits: 0, hasGuardrails: false };
  const name = typeof theme.name === "string" ? theme.name.trim() : "";
  const pov = typeof theme.pov_rules === "string" ? theme.pov_rules.trim() : "";
  const rawBanned = Array.isArray(theme.banned) ? theme.banned : [];
  const lowerSet = new Set<string>();
  for (const item of rawBanned) {
    if (typeof item === "string" && item.trim()) lowerSet.add(item.trim().toLowerCase());
  }
  let canonicalHits = 0;
  for (const term of CANONICAL_2350_BANNED_TERMS) {
    if (lowerSet.has(term.toLowerCase())) canonicalHits += 1;
  }
  const hasGuardrails = name.length > 0 && pov.length > 0 && canonicalHits >= 4;
  return { totalTerms: lowerSet.size, canonicalHits, hasGuardrails };
}

/**
 * Evaluate a Region Biome & Locality pack (`atlas/region.*.json`) across
 * schema compliance, extent/footprint geometry, background relief, and 2350 theme guardrails.
 */
export function analyzeRegionBiomeReadiness(
  doc: JsonValue | null,
): RegionBiomeReadinessReport {
  const entries = isObj(doc) && isObj(doc.entries) ? doc.entries : {};
  const keys = Object.keys(entries).sort(cmpOrdinal);

  const regionIds: string[] = [];
  const localityIds: string[] = [];
  const extentByRegion = new Map<string, [number, number, number, number]>();
  const findings: RegionBiomeFinding[] = [];

  let totalAreaM2 = 0;
  let bannedTermCount = 0;
  let allThemesValid = true;

  for (const key of keys) {
    const raw = entries[key];
    if (!isObj(raw) || !isObj(raw.def)) continue;
    if (raw.kind === "region") regionIds.push(key);
    else if (raw.kind === "locality") localityIds.push(key);
  }

  if (regionIds.length === 0) {
    allThemesValid = false;
    findings.push({
      severity: "error",
      code: "MISSING_REGION_ENTRY",
      entryId: "pack",
      autoFixable: true,
      message: "Region pack contains no region entry.",
    });
  }

  for (const key of regionIds) {
    const def = (entries[key] as Record<string, unknown>).def as Record<string, unknown>;
    const name = typeof def.name === "string" ? def.name.trim() : "";
    if (!name) {
      findings.push({
        severity: "error",
        code: "BLANK_REGION_NAME",
        entryId: key,
        autoFixable: true,
        message: `Region '${key}' has a blank display name.`,
      });
    }

    const rKind = typeof def.kind === "string" ? def.kind.trim() : "";
    if (!(VALID_REGION_KINDS as readonly string[]).includes(rKind)) {
      findings.push({
        severity: "error",
        code: "INVALID_REGION_KIND",
        entryId: key,
        autoFixable: true,
        message: `Region '${key}' has invalid kind '${rKind}'.`,
      });
    }

    const ext = parseExtent(def.extent);
    if (!ext) {
      findings.push({
        severity: "error",
        code: "INVALID_REGION_EXTENT",
        entryId: key,
        autoFixable: true,
        message: `Region '${key}' has missing or degenerate extent bounds.`,
      });
    } else {
      extentByRegion.set(key, ext);
      totalAreaM2 += (ext[2] - ext[0]) * (ext[3] - ext[1]);
    }

    const resCm = def.ground_resolution_cm;
    if (
      typeof resCm !== "number" ||
      !Number.isInteger(resCm) ||
      resCm < MIN_GROUND_RESOLUTION_CM ||
      resCm > MAX_GROUND_RESOLUTION_CM
    ) {
      findings.push({
        severity: "error",
        code: "INVALID_GROUND_RESOLUTION",
        entryId: key,
        autoFixable: true,
        message: `Region '${key}' ground_resolution_cm must be an integer between ${MIN_GROUND_RESOLUTION_CM} and ${MAX_GROUND_RESOLUTION_CM}.`,
      });
    }

    const bg = isObj(def.background) ? def.background : null;
    const bgSurf = bg && typeof bg.surface === "string" ? bg.surface.trim() : "";
    const bgPeriod = bg && typeof bg.relief_period_cm === "number" ? bg.relief_period_cm : 0;
    const bgSeed = bg && typeof bg.seed === "number" ? bg.seed : 0;
    if (!bg || !bgSurf || bgPeriod <= 0 || bgSeed <= 0) {
      findings.push({
        severity: "warning",
        code: "MISSING_OR_INVALID_BACKGROUND",
        entryId: key,
        autoFixable: true,
        message: `Region '${key}' is missing valid surface background relief/seed metadata.`,
      });
    }

    const theme = isObj(def.theme) ? def.theme : null;
    const themeCheck = countCanonicalBannedMatches(theme);
    bannedTermCount += themeCheck.totalTerms;
    if (!themeCheck.hasGuardrails) {
      allThemesValid = false;
      findings.push({
        severity: "warning",
        code: "MISSING_2350_THEME_GUARDRAILS",
        entryId: key,
        autoFixable: true,
        message: `Region '${key}' is missing canonical TacSim 2350 theme prose guardrails.`,
      });
    }
  }

  const regionIdSet = new Set(regionIds);
  for (const key of localityIds) {
    const def = (entries[key] as Record<string, unknown>).def as Record<string, unknown>;
    const name = typeof def.name === "string" ? def.name.trim() : "";
    if (!name) {
      findings.push({
        severity: "error",
        code: "LOCALITY_BLANK_NAME",
        entryId: key,
        autoFixable: true,
        message: `Locality '${key}' has a blank display name.`,
      });
    }

    const lKind = typeof def.kind === "string" ? def.kind.trim() : "";
    if (!(VALID_LOCALITY_KINDS as readonly string[]).includes(lKind)) {
      findings.push({
        severity: "warning",
        code: "LOCALITY_INVALID_KIND",
        entryId: key,
        autoFixable: true,
        message: `Locality '${key}' has unrecognized kind '${lKind}'.`,
      });
    }

    const regRef = typeof def.region === "string" ? def.region.trim() : "";
    if (!regRef || !regionIdSet.has(regRef)) {
      findings.push({
        severity: "error",
        code: "LOCALITY_ORPHAN_REGION_REF",
        entryId: key,
        autoFixable: true,
        message: `Locality '${key}' references missing region '${regRef}'.`,
      });
    }

    const boundExtent = extentByRegion.get(regRef) ?? null;
    if (!isValidFootprint(def.footprint, boundExtent)) {
      findings.push({
        severity: "error",
        code: "LOCALITY_INVALID_FOOTPRINT",
        entryId: key,
        autoFixable: true,
        message: `Locality '${key}' has degenerate or out-of-extent footprint polygon.`,
      });
    }
  }

  findings.sort(
    (a, b) =>
      (a.severity === "error" ? 0 : 1) - (b.severity === "error" ? 0 : 1) ||
      cmpOrdinal(a.code, b.code) ||
      cmpOrdinal(a.entryId, b.entryId),
  );

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity === "warning").length;
  const autoFixableCount = findings.filter((f) => f.autoFixable).length;

  const rawScore = Math.max(0, 100 - errorCount * 20 - warningCount * 8);
  const readinessScore = errorCount > 0 ? Math.min(rawScore, 74) : rawScore;
  const grade = gradeForScore(readinessScore);
  const readyForRelease = errorCount === 0 && readinessScore >= 80;
  const nextPriorityAction =
    findings.length > 0
      ? findings[0]!.message
      : "Region biome and locality pack passes all schema and 2350 theme checks.";

  return {
    regionCount: regionIds.length,
    localityCount: localityIds.length,
    totalAreaKm2: round3(totalAreaM2 / 1_000_000),
    bannedTermCount,
    has2350ThemeGuardrails: regionIds.length > 0 && allThemesValid,
    errorCount,
    warningCount,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    findings,
    nextPriorityAction,
  };
}

/**
 * 1-Click 5-Stage Strictly Idempotent Region Biome & Locality Healer.
 */
export function healRegionBiomePack(doc: JsonValue): RegionBiomeHealResult {
  const beforeReadiness = analyzeRegionBiomeReadiness(doc);
  const cloned = JSON.parse(JSON.stringify(doc)) as JsonValue;
  if (beforeReadiness.autoFixableCount === 0 || !isObj(cloned)) {
    return {
      doc: cloned,
      changed: false,
      synthesizedRegions: 0,
      repairedRegions: 0,
      repairedThemes: 0,
      repairedLocalities: 0,
      totalActions: 0,
      beforeReadiness,
      afterReadiness: beforeReadiness,
      summary: "Region biome pack already satisfies all schema and 2350 theme checks.",
    };
  }

  const root = cloned as Record<string, unknown>;
  if (!isObj(root.entries)) root.entries = {};
  const entries = root.entries as Record<string, Record<string, unknown>>;

  let synthesizedRegions = 0;
  let repairedRegions = 0;
  let repairedThemes = 0;
  let repairedLocalities = 0;

  // Stage 1: Synthesize missing region entry
  const existingRegionIds = Object.keys(entries)
    .filter((k) => isObj(entries[k]) && entries[k]!.kind === "region" && isObj(entries[k]!.def))
    .sort(cmpOrdinal);
  if (existingRegionIds.length === 0) {
    const manifestId =
      isObj(root.manifest) && typeof root.manifest.id === "string" && root.manifest.id.trim()
        ? root.manifest.id.trim()
        : "region.custom_frontier";
    const regKey = manifestId.startsWith("region.") ? manifestId : `region.${manifestId}`;
    entries[regKey] = {
      kind: "region",
      def: {
        name: humanizeSlug(regKey, "region."),
        kind: "surface",
        body: regKey.replace(/^region\./, ""),
        extent: [
          [0, 0],
          [400, 400],
        ],
        datum_m: 0,
        background: {
          surface: "regolith",
          mix: [],
          relief_cm: 0,
          relief_period_cm: 1000,
          seed: 2350,
        },
        ground_resolution_cm: 1000,
        theme: {
          name: "TacSim 2350",
          banned: [...CANONICAL_2350_BANNED_TERMS],
          desc_length: "medium",
          pov_rules: CANONICAL_2350_POV_RULES,
        },
      },
    };
    existingRegionIds.push(regKey);
    synthesizedRegions += 1;
  }

  // Stages 2 & 3: Repair region schema, bounds, background, and 2350 theme
  const extentByRegion = new Map<string, [number, number, number, number]>();
  for (const key of existingRegionIds) {
    const def = entries[key]!.def as Record<string, unknown>;
    if (typeof def.name !== "string" || !def.name.trim()) {
      def.name = humanizeSlug(key, "region.");
      repairedRegions += 1;
    }
    const rKind = typeof def.kind === "string" ? def.kind.trim() : "";
    if (!(VALID_REGION_KINDS as readonly string[]).includes(rKind)) {
      def.kind = "surface";
      repairedRegions += 1;
    }
    let ext = parseExtent(def.extent);
    if (!ext) {
      ext = [0, 0, 400, 400];
      def.extent = [
        [0, 0],
        [400, 400],
      ];
      repairedRegions += 1;
    }
    extentByRegion.set(key, ext);

    const resCm = def.ground_resolution_cm;
    if (
      typeof resCm !== "number" ||
      !Number.isInteger(resCm) ||
      resCm < MIN_GROUND_RESOLUTION_CM ||
      resCm > MAX_GROUND_RESOLUTION_CM
    ) {
      def.ground_resolution_cm = 1000;
      repairedRegions += 1;
    }

    const bg = isObj(def.background) ? def.background : null;
    const bgSurf = bg && typeof bg.surface === "string" ? bg.surface.trim() : "";
    const bgPeriod = bg && typeof bg.relief_period_cm === "number" ? bg.relief_period_cm : 0;
    const bgSeed = bg && typeof bg.seed === "number" ? bg.seed : 0;
    if (!bg || !bgSurf || bgPeriod <= 0 || bgSeed <= 0) {
      def.background = {
        surface: bgSurf || "regolith",
        mix: bg && Array.isArray(bg.mix) ? bg.mix : [],
        relief_cm: bg && typeof bg.relief_cm === "number" ? bg.relief_cm : 0,
        relief_period_cm: bgPeriod > 0 ? bgPeriod : 1000,
        seed: bgSeed > 0 ? bgSeed : 2350,
      };
      repairedRegions += 1;
    }

    const theme = isObj(def.theme) ? def.theme : null;
    const themeCheck = countCanonicalBannedMatches(theme);
    if (!themeCheck.hasGuardrails) {
      const mergedBanned: string[] = [];
      const lowerSeen = new Set<string>();
      if (theme && Array.isArray(theme.banned)) {
        for (const x of theme.banned) {
          if (typeof x !== "string") continue;
          const s = x.trim();
          if (!s) continue;
          const low = s.toLowerCase();
          if (!lowerSeen.has(low)) {
            mergedBanned.push(s);
            lowerSeen.add(low);
          }
        }
      }
      for (const term of CANONICAL_2350_BANNED_TERMS) {
        if (!lowerSeen.has(term.toLowerCase())) {
          mergedBanned.push(term);
          lowerSeen.add(term.toLowerCase());
        }
      }
      def.theme = {
        name:
          theme && typeof theme.name === "string" && theme.name.trim()
            ? theme.name.trim()
            : "TacSim 2350",
        banned: mergedBanned,
        desc_length:
          theme && typeof theme.desc_length === "string" && theme.desc_length.trim()
            ? theme.desc_length.trim()
            : "medium",
        pov_rules:
          theme && typeof theme.pov_rules === "string" && theme.pov_rules.trim()
            ? theme.pov_rules.trim()
            : CANONICAL_2350_POV_RULES,
      };
      repairedThemes += 1;
    }
  }

  // Stage 4: Repair localities (name, kind, region ref, footprint)
  const primaryRegionId = existingRegionIds[0]!;
  const regionIdSet = new Set(existingRegionIds);
  const localityIds = Object.keys(entries)
    .filter((k) => isObj(entries[k]) && entries[k]!.kind === "locality" && isObj(entries[k]!.def))
    .sort(cmpOrdinal);

  for (const key of localityIds) {
    const def = entries[key]!.def as Record<string, unknown>;
    if (typeof def.name !== "string" || !def.name.trim()) {
      def.name = humanizeSlug(key, "locality.");
      repairedLocalities += 1;
    }
    const lKind = typeof def.kind === "string" ? def.kind.trim() : "";
    if (!(VALID_LOCALITY_KINDS as readonly string[]).includes(lKind)) {
      def.kind = "port";
      repairedLocalities += 1;
    }
    let regRef = typeof def.region === "string" ? def.region.trim() : "";
    if (!regRef || !regionIdSet.has(regRef)) {
      def.region = primaryRegionId;
      regRef = primaryRegionId;
      repairedLocalities += 1;
    }
    const boundExtent = extentByRegion.get(regRef) ?? [0, 0, 400, 400];
    if (!isValidFootprint(def.footprint, boundExtent)) {
      const [x0, y0, x1, y1] = boundExtent;
      def.footprint = [
        [x0, y0],
        [x1, y0],
        [x1, y1],
        [x0, y1],
      ];
      repairedLocalities += 1;
    }
  }

  const totalActions = synthesizedRegions + repairedRegions + repairedThemes + repairedLocalities;
  const changed = totalActions > 0;
  const afterReadiness = changed ? analyzeRegionBiomeReadiness(cloned) : beforeReadiness;

  return {
    doc: cloned,
    changed,
    synthesizedRegions,
    repairedRegions,
    repairedThemes,
    repairedLocalities,
    totalActions,
    beforeReadiness,
    afterReadiness,
    summary: changed
      ? `Healed region biome pack (${totalActions} action(s): Grade ${beforeReadiness.grade} ${beforeReadiness.readinessScore}% -> Grade ${afterReadiness.grade} ${afterReadiness.readinessScore}%).`
      : "Region biome pack already satisfies all schema and 2350 theme checks.",
  };
}

// =========================================================================
// Multi-Pack Region Biome Atlas & Celestial Body Coverage Matrix
// (PR 264 / Engine #146)
// =========================================================================

export type RegionAtlasFindingCode =
  | "EMPTY_REGION_ATLAS"
  | "REGION_PACK_NOT_READY"
  | "DUPLICATE_REGION_ID"
  | "DUPLICATE_LOCALITY_ID"
  | "THEME_GUARDRAIL_GAP"
  | "UNSET_CELESTIAL_BODY"
  | "PACK_WITHOUT_LOCALITY"
  | "NARROW_SURFACE_BIOME_VARIETY"
  | "NARROW_BODY_COVERAGE";

export interface RegionAtlasPackInput {
  packId: string;
  doc: JsonValue;
}

export interface RegionAtlasFinding {
  severity: "error" | "warning";
  code: RegionAtlasFindingCode;
  targetId: string;
  message: string;
}

export interface RegionAtlasPackEntry {
  packId: string;
  primaryRegionId: string;
  primaryName: string;
  body: string;
  regionKind: string;
  surface: string;
  groundResolutionCm: number;
  regionCount: number;
  localityCount: number;
  totalAreaKm2: number;
  has2350ThemeGuardrails: boolean;
  readinessScore: number;
  grade: RegionBiomeGrade;
  readyForRelease: boolean;
  errorCount: number;
  warningCount: number;
}

export interface RegionAtlasBodySummary {
  body: string;
  packCount: number;
  regionCount: number;
  localityCount: number;
  totalAreaKm2: number;
  surfaces: string[];
  readyPackCount: number;
}

export interface CatalogRegionAtlasReport {
  totalPacks: number;
  readyPackCount: number;
  blockedPackCount: number;
  totalRegions: number;
  totalLocalities: number;
  packsWithoutLocalityCount: number;
  totalAreaKm2: number;
  themeCompliantPackCount: number;
  averageReadinessScore: number;
  distinctBodies: string[];
  distinctSurfaces: string[];
  distinctRegionKinds: string[];
  bodySummaries: RegionAtlasBodySummary[];
  packs: RegionAtlasPackEntry[];
  errorCount: number;
  warningCount: number;
  atlasScore: number;
  grade: RegionBiomeGrade;
  findings: RegionAtlasFinding[];
  summary: string;
  markdownReport: string;
}

/**
 * Returns true if `doc` is a standalone region biome pack (contains at least
 * one `region` entry and no corridor `port`/`route` entries).
 */
export function isRegionBiomePackDoc(doc: JsonValue | null | undefined): boolean {
  if (!isObj(doc)) return false;
  const entries = doc.entries;
  if (!isObj(entries)) return false;
  let hasRegion = false;
  for (const val of Object.values(entries)) {
    if (!isObj(val)) continue;
    const kind = typeof val.kind === "string" ? val.kind : "";
    if (kind === "port" || kind === "route") return false;
    if (kind === "region" && isObj(val.def)) hasRegion = true;
  }
  return hasRegion;
}

/**
 * Audits a multi-pack catalog of `atlas/region.*.json` biome packs across
 * celestial bodies, total authored area, surface biome diversity, locality
 * coverage, 2350 prose guardrails, and cross-pack ID collisions.
 */
export function auditCatalogRegionAtlas(
  inputs: readonly RegionAtlasPackInput[],
): CatalogRegionAtlasReport {
  const packs: RegionAtlasPackEntry[] = [];
  const allBodies = new Set<string>();
  const allSurfaces = new Set<string>();
  const allRegionKinds = new Set<string>();

  const regionIdOwners = new Map<string, string[]>();
  const localityIdOwners = new Map<string, string[]>();
  const bodyAgg = new Map<
    string,
    {
      packCount: number;
      regionCount: number;
      localityCount: number;
      totalAreaKm2: number;
      surfaces: Set<string>;
      readyPackCount: number;
    }
  >();

  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !isRegionBiomePackDoc(input.doc)) continue;

    const root = input.doc as Record<string, unknown>;
    const entries = root.entries as Record<string, Record<string, unknown>>;
    const manifest = isObj(root.manifest) ? root.manifest : null;
    const manifestId = manifest && typeof manifest.id === "string" ? manifest.id.trim() : "";

    const regionKeys = Object.keys(entries)
      .filter((k) => isObj(entries[k]) && entries[k]!.kind === "region" && isObj(entries[k]!.def))
      .sort(cmpOrdinal);
    const localityKeys = Object.keys(entries)
      .filter((k) => isObj(entries[k]) && entries[k]!.kind === "locality" && isObj(entries[k]!.def))
      .sort(cmpOrdinal);

    if (regionKeys.length === 0) continue;

    const primaryRegionId = regionKeys[0]!;
    const primaryDef = entries[primaryRegionId]!.def as Record<string, unknown>;
    const trimmedInputPackId = (input.packId ?? "").trim();
    const packId = trimmedInputPackId || manifestId || primaryRegionId || `region_${i + 1}`;
    const rawPrimaryName = typeof primaryDef.name === "string" ? primaryDef.name.trim() : "";
    const primaryName = rawPrimaryName || primaryRegionId;
    const rawBody = typeof primaryDef.body === "string" ? primaryDef.body.trim().toLowerCase() : "";
    const body = rawBody || "unset";
    const rawRegionKind = typeof primaryDef.kind === "string" ? primaryDef.kind.trim() : "";
    const regionKind = rawRegionKind || "unknown";
    const primaryBg = isObj(primaryDef.background) ? primaryDef.background : null;
    const rawSurface =
      primaryBg && typeof primaryBg.surface === "string"
        ? primaryBg.surface.trim().toLowerCase()
        : "";
    const surface = rawSurface || "unset";
    const groundResolutionCm =
      typeof primaryDef.ground_resolution_cm === "number" &&
      Number.isFinite(primaryDef.ground_resolution_cm)
        ? roundAwayFromZero(primaryDef.ground_resolution_cm)
        : 0;

    const packSurfaces = new Set<string>();
    for (const rk of regionKeys) {
      const owners = regionIdOwners.get(rk) ?? [];
      owners.push(packId);
      regionIdOwners.set(rk, owners);

      const rDef = entries[rk]!.def as Record<string, unknown>;
      const rBody = typeof rDef.body === "string" ? rDef.body.trim().toLowerCase() : "";
      if (rBody) allBodies.add(rBody);
      const rKind = typeof rDef.kind === "string" ? rDef.kind.trim() : "";
      if (rKind) allRegionKinds.add(rKind);
      const rBg = isObj(rDef.background) ? rDef.background : null;
      const rSurf =
        rBg && typeof rBg.surface === "string" ? rBg.surface.trim().toLowerCase() : "";
      if (rSurf) {
        allSurfaces.add(rSurf);
        packSurfaces.add(rSurf);
      }
    }

    for (const lk of localityKeys) {
      const owners = localityIdOwners.get(lk) ?? [];
      owners.push(packId);
      localityIdOwners.set(lk, owners);
    }

    const readiness = analyzeRegionBiomeReadiness(input.doc);

    const agg = bodyAgg.get(body) ?? {
      packCount: 0,
      regionCount: 0,
      localityCount: 0,
      totalAreaKm2: 0,
      surfaces: new Set<string>(),
      readyPackCount: 0,
    };
    agg.packCount += 1;
    agg.regionCount += readiness.regionCount;
    agg.localityCount += readiness.localityCount;
    agg.totalAreaKm2 += readiness.totalAreaKm2;
    for (const s of packSurfaces) agg.surfaces.add(s);
    if (readiness.readyForRelease) agg.readyPackCount += 1;
    bodyAgg.set(body, agg);

    packs.push({
      packId,
      primaryRegionId,
      primaryName,
      body,
      regionKind,
      surface,
      groundResolutionCm,
      regionCount: readiness.regionCount,
      localityCount: readiness.localityCount,
      totalAreaKm2: readiness.totalAreaKm2,
      has2350ThemeGuardrails: readiness.has2350ThemeGuardrails,
      readinessScore: readiness.readinessScore,
      grade: readiness.grade,
      readyForRelease: readiness.readyForRelease,
      errorCount: readiness.errorCount,
      warningCount: readiness.warningCount,
    });
  }

  // Sort weakest-first deterministically
  packs.sort(
    (a, b) =>
      a.readinessScore - b.readinessScore ||
      a.localityCount - b.localityCount ||
      cmpOrdinal(a.primaryRegionId, b.primaryRegionId) ||
      cmpOrdinal(a.packId, b.packId),
  );

  const distinctBodies = Array.from(allBodies).sort(cmpOrdinal);
  const distinctSurfaces = Array.from(allSurfaces).sort(cmpOrdinal);
  const distinctRegionKinds = Array.from(allRegionKinds).sort(cmpOrdinal);

  const bodySummaries: RegionAtlasBodySummary[] = Array.from(bodyAgg.entries())
    .map(([bName, agg]) => ({
      body: bName,
      packCount: agg.packCount,
      regionCount: agg.regionCount,
      localityCount: agg.localityCount,
      totalAreaKm2: round3(agg.totalAreaKm2),
      surfaces: Array.from(agg.surfaces).sort(cmpOrdinal),
      readyPackCount: agg.readyPackCount,
    }))
    .sort((a, b) => b.packCount - a.packCount || cmpOrdinal(a.body, b.body));

  const findings: RegionAtlasFinding[] = [];
  if (packs.length === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_REGION_ATLAS",
      targetId: "atlas",
      message: "No valid region biome packs were supplied to audit.",
    });
  } else {
    for (const p of packs) {
      if (!p.readyForRelease) {
        findings.push({
          severity: "error",
          code: "REGION_PACK_NOT_READY",
          targetId: p.packId,
          message: `Region pack '${p.packId}' (${p.primaryName}) is not release-ready (Grade ${p.grade} ${p.readinessScore}%, ${p.errorCount}e/${p.warningCount}w).`,
        });
      }
    }

    const sortedRegIds = Array.from(regionIdOwners.keys()).sort(cmpOrdinal);
    for (const rid of sortedRegIds) {
      const owners = regionIdOwners.get(rid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinal);
        findings.push({
          severity: "error",
          code: "DUPLICATE_REGION_ID",
          targetId: rid,
          message: `Duplicate region entry '${rid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedLocIds = Array.from(localityIdOwners.keys()).sort(cmpOrdinal);
    for (const lid of sortedLocIds) {
      const owners = localityIdOwners.get(lid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinal);
        findings.push({
          severity: "error",
          code: "DUPLICATE_LOCALITY_ID",
          targetId: lid,
          message: `Duplicate locality entry '${lid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    for (const p of packs) {
      if (!p.has2350ThemeGuardrails) {
        findings.push({
          severity: "warning",
          code: "THEME_GUARDRAIL_GAP",
          targetId: p.packId,
          message: `Region pack '${p.packId}' is missing canonical TacSim 2350 theme guardrails.`,
        });
      }
    }

    for (const p of packs) {
      if (p.body === "unset") {
        findings.push({
          severity: "warning",
          code: "UNSET_CELESTIAL_BODY",
          targetId: p.packId,
          message: `Region pack '${p.packId}' does not declare a celestial body.`,
        });
      }
    }

    for (const p of packs) {
      if (p.localityCount === 0) {
        findings.push({
          severity: "warning",
          code: "PACK_WITHOUT_LOCALITY",
          targetId: p.packId,
          message: `Region pack '${p.packId}' defines zero localities; add a port, depot, relay, or outpost footprint.`,
        });
      }
    }

    if (packs.length >= 2 && distinctSurfaces.length < 2) {
      const surfTxt = distinctSurfaces.length > 0 ? distinctSurfaces.join(", ") : "none";
      findings.push({
        severity: "warning",
        code: "NARROW_SURFACE_BIOME_VARIETY",
        targetId: "atlas",
        message: `Atlas packs share only ${distinctSurfaces.length} surface biome (${surfTxt}); diversify with rock, ice, or sand terrains.`,
      });
    }

    if (packs.length >= 2 && distinctBodies.length < 2) {
      const bodyTxt = distinctBodies.length > 0 ? distinctBodies.join(", ") : "none";
      findings.push({
        severity: "warning",
        code: "NARROW_BODY_COVERAGE",
        targetId: "atlas",
        message: `Atlas covers only ${distinctBodies.length} celestial body (${bodyTxt}); expand across Belt, Mars, or outer bodies.`,
      });
    }
  }

  let readyPackCount = 0;
  let totalRegions = 0;
  let totalLocalities = 0;
  let packsWithoutLocalityCount = 0;
  let areaSum = 0;
  let themeCompliantPackCount = 0;
  let sumReadiness = 0;
  for (const p of packs) {
    if (p.readyForRelease) readyPackCount += 1;
    totalRegions += p.regionCount;
    totalLocalities += p.localityCount;
    if (p.localityCount === 0) packsWithoutLocalityCount += 1;
    areaSum += p.totalAreaKm2;
    if (p.has2350ThemeGuardrails) themeCompliantPackCount += 1;
    sumReadiness += p.readinessScore;
  }

  const totalPacks = packs.length;
  const blockedPackCount = totalPacks - readyPackCount;
  const totalAreaKm2 = round3(areaSum);
  const averageReadinessScore =
    totalPacks === 0 ? 0 : roundAwayFromZero(sumReadiness / totalPacks);
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const atlasScore =
    totalPacks === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const grade = gradeForScore(atlasScore);

  const summary = `Region Atlas Grade ${grade} (${atlasScore}%) · ${totalPacks} pack(s) · ${readyPackCount}/${totalPacks} ready · ${distinctBodies.length} body(ies) · ${distinctSurfaces.length} surface(s) · ${totalLocalities} locality(ies) · ${totalAreaKm2} km² · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Region Biome Atlas & Celestial Body Coverage Matrix",
    "",
    `- **Score:** Grade ${grade} (${atlasScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Atlas Footprint:** ${totalPacks} pack(s) (${readyPackCount}/${totalPacks} release-ready) · ${totalRegions} region(s) · ${totalLocalities} locality(ies) · ${totalAreaKm2} km² · avg readiness ${averageReadinessScore}%`,
    `- **Celestial Bodies:** ${distinctBodies.length} (${distinctBodies.length > 0 ? distinctBodies.join(", ") : "none"})`,
    `- **Surface Biomes:** ${distinctSurfaces.length} (${distinctSurfaces.length > 0 ? distinctSurfaces.join(", ") : "none"})`,
    `- **2350 Guardrails:** ${themeCompliantPackCount}/${totalPacks} compliant`,
  ];

  if (bodySummaries.length > 0) {
    mdLines.push(
      "",
      "### Celestial Body Coverage",
      "",
      "| Body | Packs | Regions | Localities | Area (km²) | Surfaces | Ready |",
      "| :--- | :---: | :---: | :---: | :---: | :--- | :---: |",
    );
    for (const b of bodySummaries) {
      const surfCol = b.surfaces.length > 0 ? b.surfaces.join(", ") : "unset";
      mdLines.push(
        `| \`${b.body}\` | ${b.packCount} | ${b.regionCount} | ${b.localityCount} | ${b.totalAreaKm2} | ${surfCol} | ${b.readyPackCount}/${b.packCount} |`,
      );
    }
  }

  if (packs.length > 0) {
    mdLines.push(
      "",
      "### Region Packs (Weakest First)",
      "",
      "| Pack | Body | Kind | Surface | Localities | Area (km²) | 2350 | Readiness |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const p of packs) {
      mdLines.push(
        `| \`${p.packId}\` (${p.primaryName}) | ${p.body} | ${p.regionKind} | ${p.surface} | ${p.localityCount} | ${p.totalAreaKm2} | ${p.has2350ThemeGuardrails ? "OK" : "Gap"} | ${p.grade} (${p.readinessScore}%) |`,
      );
    }
  }

  if (findings.length > 0) {
    mdLines.push("", "### Findings", "");
    for (const f of findings) {
      mdLines.push(`- **[${f.severity.toUpperCase()} / ${f.code}]** ${f.message}`);
    }
  }

  return {
    totalPacks,
    readyPackCount,
    blockedPackCount,
    totalRegions,
    totalLocalities,
    packsWithoutLocalityCount,
    totalAreaKm2,
    themeCompliantPackCount,
    averageReadinessScore,
    distinctBodies,
    distinctSurfaces,
    distinctRegionKinds,
    bodySummaries,
    packs,
    errorCount,
    warningCount,
    atlasScore,
    grade,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
