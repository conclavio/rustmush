// Station Theme Prose Linter (TacSim 2350 banned clichés, second-person POV,
// stub/length checks) + Region Biome, Surface Relief & Theme Rules Studio
// (Content Studio PR 26).
import type { JsonValue } from "../proto";
import {
  MAX_ATLAS_SHORT_DESC_BYTES,
  MAX_ATLAS_TEXT_BYTES,
  type StationBlueprint,
} from "./station-layout-editor";

export const DEFAULT_THEME_BANNED_TERMS: readonly string[] = [
  "warp",
  "hyperspace",
  "FTL",
  "teleport",
  "alien",
  "android",
  "gravity plating",
  "you see",
];

export interface ProseLintFinding {
  severity: "error" | "warning";
  roomId: string;
  roomName: string;
  deckIndex: number;
  field: "desc" | "short_desc" | "detail";
  matchedTerm: string;
  message: string;
}

export interface StationProseLintReport {
  roomsChecked: number;
  detailsChecked: number;
  proseScore: number;
  findings: ProseLintFinding[];
}

export interface RegionBiomeSummary {
  name: string;
  kind: string;
  body: string;
  extent: [[number, number], [number, number]];
  widthM: number;
  heightM: number;
  datumM: number;
  groundResolutionCm: number;
  surface: string;
  reliefCm: number;
  reliefPeriodCm: number;
  seed: number;
  themeName: string;
  bannedTerms: string[];
  descLength: string;
  povRules: string;
}

function isRecord(v: unknown): v is Record<string, unknown> {
  return Boolean(v) && typeof v === "object" && !Array.isArray(v);
}

/** Lint a single prose string against a theme's banned-term list (case-insensitive whole-phrase check). */
export function findBannedTermsInText(
  text: string,
  bannedTerms: readonly string[] = DEFAULT_THEME_BANNED_TERMS,
): string[] {
  if (!text.trim()) return [];
  const lower = text.toLowerCase();
  const hits: string[] = [];
  for (const term of bannedTerms) {
    const clean = term.trim().toLowerCase();
    if (!clean) continue;
    // Match whole word/phrase boundaries so "warp" doesn't match "warped" accidentally only when alphanumeric
    const escaped = clean.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    const re = new RegExp(`(^|[^a-z0-9_])${escaped}([^a-z0-9_]|$)`, "i");
    if (re.test(lower)) {
      hits.push(term);
    }
  }
  return hits;
}

/** Lint every room description, short_desc, and observation detail across a StationBlueprint. */
export function lintStationProse(
  blueprint: StationBlueprint | null,
  bannedTerms: readonly string[] = DEFAULT_THEME_BANNED_TERMS,
): StationProseLintReport {
  if (!blueprint) {
    return { roomsChecked: 0, detailsChecked: 0, proseScore: 100, findings: [] };
  }
  const findings: ProseLintFinding[] = [];
  let detailsChecked = 0;

  for (const rm of blueprint.rooms) {
    const desc = (rm.desc ?? "").trim();
    const shortDesc = (rm.shortDesc ?? "").trim();

    const descBytes = new TextEncoder().encode(desc).length;
    const shortBytes = new TextEncoder().encode(shortDesc).length;
    if (desc.length === 0) {
      findings.push({
        severity: "error",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "desc",
        matchedTerm: "",
        message: `Room "${rm.name}" has an empty prose description.`,
      });
    } else if (descBytes > MAX_ATLAS_TEXT_BYTES) {
      findings.push({
        severity: "error",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "desc",
        matchedTerm: "",
        message: `Room "${rm.name}" description exceeds mush-atlas limit (${descBytes}/${MAX_ATLAS_TEXT_BYTES} bytes).`,
      });
    } else if (desc.length < 24) {
      findings.push({
        severity: "warning",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "desc",
        matchedTerm: "",
        message: `Room "${rm.name}" description is very short (${desc.length} chars).`,
      });
    } else if (desc.length > 1200) {
      findings.push({
        severity: "warning",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "desc",
        matchedTerm: "",
        message: `Room "${rm.name}" description is long (${desc.length} chars; keep concise).`,
      });
    }
    if (shortBytes > MAX_ATLAS_SHORT_DESC_BYTES) {
      findings.push({
        severity: "error",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "short_desc",
        matchedTerm: "",
        message: `Room "${rm.name}" short_desc exceeds mush-atlas limit (${shortBytes}/${MAX_ATLAS_SHORT_DESC_BYTES} bytes).`,
      });
    }

    for (const hit of findBannedTermsInText(desc, bannedTerms)) {
      findings.push({
        severity: "error",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "desc",
        matchedTerm: hit,
        message: `Room "${rm.name}" desc uses banned theme term "${hit}".`,
      });
    }

    for (const hit of findBannedTermsInText(shortDesc, bannedTerms)) {
      findings.push({
        severity: "error",
        roomId: rm.id,
        roomName: rm.name,
        deckIndex: rm.floorIndex,
        field: "short_desc",
        matchedTerm: hit,
        message: `Room "${rm.name}" short_desc uses banned theme term "${hit}".`,
      });
    }

    for (const [kw, prose] of Object.entries(rm.details ?? {})) {
      detailsChecked++;
      for (const hit of findBannedTermsInText(prose, bannedTerms)) {
        findings.push({
          severity: "error",
          roomId: rm.id,
          roomName: rm.name,
          deckIndex: rm.floorIndex,
          field: "detail",
          matchedTerm: hit,
          message: `Room "${rm.name}" detail "${kw}" uses banned theme term "${hit}".`,
        });
      }
    }
  }

  let penalty = 0;
  for (const f of findings) {
    penalty += f.severity === "error" ? 14 : 6;
  }
  const proseScore = Math.max(0, Math.min(100, 100 - penalty));
  return {
    roomsChecked: blueprint.rooms.length,
    detailsChecked,
    proseScore,
    findings,
  };
}

/** Parse a `region` entry definition (`atlas/region.*.json` or `lane/ceres_phobos.json` `sol`). */
export function analyzeRegionBiome(def: Record<string, unknown>): RegionBiomeSummary {
  const extRaw = Array.isArray(def.extent) ? def.extent : [[-10, -10], [10, 10]];
  const p0 = Array.isArray(extRaw[0]) ? extRaw[0] : [0, 0];
  const p1 = Array.isArray(extRaw[1]) ? extRaw[1] : [400, 400];
  const x0 = Number(p0[0] ?? 0);
  const y0 = Number(p0[1] ?? 0);
  const x1 = Number(p1[0] ?? 400);
  const y1 = Number(p1[1] ?? 400);

  const bg = isRecord(def.background) ? def.background : {};
  const theme = isRecord(def.theme) ? def.theme : {};
  const bannedTerms = Array.isArray(theme.banned)
    ? theme.banned.filter((s): s is string => typeof s === "string")
    : [...DEFAULT_THEME_BANNED_TERMS];

  return {
    name: String(def.name ?? "Region"),
    kind: String(def.kind ?? "surface"),
    body: String(def.body ?? ""),
    extent: [[x0, y0], [x1, y1]],
    widthM: Math.abs(x1 - x0),
    heightM: Math.abs(y1 - y0),
    datumM: Number(def.datum_m ?? 0),
    groundResolutionCm: Number(def.ground_resolution_cm ?? 1000),
    surface: String(bg.surface ?? "regolith"),
    reliefCm: Number(bg.relief_cm ?? 0),
    reliefPeriodCm: Number(bg.relief_period_cm ?? 1000),
    seed: Number(bg.seed ?? 1),
    themeName: String(theme.name ?? "TacSim 2350"),
    bannedTerms,
    descLength: String(theme.desc_length ?? "medium"),
    povRules: String(theme.pov_rules ?? ""),
  };
}

/** Return an updated `region` def with patched `background` fields. */
export function patchRegionBackground(
  def: Record<string, unknown>,
  patch: Partial<{ surface: string; relief_cm: number; relief_period_cm: number; seed: number }>,
): Record<string, unknown> {
  const bg = isRecord(def.background) ? { ...def.background } : {};
  Object.assign(bg, patch);
  return { ...def, background: bg };
}

/** Return an updated `region` def with patched `theme` fields. */
export function patchRegionTheme(
  def: Record<string, unknown>,
  patch: Partial<{ name: string; banned: string[]; desc_length: string; pov_rules: string }>,
): Record<string, unknown> {
  const theme = isRecord(def.theme) ? { ...def.theme } : {};
  Object.assign(theme, patch);
  return { ...def, theme };
}

// Canonical mush-atlas `TerrainClass` background surfaces (`crates/mush-atlas/src/terrain.rs`)
export const VALID_REGION_SURFACES = [
  "regolith",
  "rock",
  "ice",
  "sand",
  "ground",
  "rubble",
  "paved",
  "grass",
  "road",
  "floor",
  "platform",
  "water",
  "water_deep",
  "woods_light",
  "woods_heavy",
  "wall",
  "door",
  "void",
] as const;

export type RegionBiomeAuditFindingCode =
  | "INVALID_EXTENT"
  | "INVALID_RESOLUTION"
  | "NON_ALIGNED_GRID"
  | "UNKNOWN_SURFACE"
  | "INVALID_RELIEF_BOUNDS"
  | "STEEP_BACKGROUND_RELIEF"
  | "MISSING_BODY_REF"
  | "MISSING_THEME_GUARDRAILS";

export interface RegionBiomeAuditFinding {
  severity: "error" | "warning";
  code: RegionBiomeAuditFindingCode;
  message: string;
}

export interface RegionBiomeAuditReport {
  gridCols: number;
  gridRows: number;
  reliefGradePct: number;
  errorCount: number;
  warningCount: number;
  biomeScore: number;
  findings: RegionBiomeAuditFinding[];
}

/** Audit a `kind: "region"` biome, extent/grid alignment, relief bounds, and 2350 theme rules. */
export function auditRegionBiome(def: Record<string, unknown>): RegionBiomeAuditReport {
  const findings: RegionBiomeAuditFinding[] = [];
  const extRaw = Array.isArray(def.extent) ? def.extent : null;
  const p0 = extRaw && Array.isArray(extRaw[0]) ? extRaw[0] : null;
  const p1 = extRaw && Array.isArray(extRaw[1]) ? extRaw[1] : null;
  const x0 = Number(p0?.[0] ?? 0);
  const y0 = Number(p0?.[1] ?? 0);
  const x1 = Number(p1?.[0] ?? 0);
  const y1 = Number(p1?.[1] ?? 0);
  const dx = x1 - x0;
  const dy = y1 - y0;
  if (!extRaw || dx <= 0 || dy <= 0) {
    findings.push({
      severity: "error",
      code: "INVALID_EXTENT",
      message: `Region extent [${x0},${y0}] -> [${x1},${y1}] must have positive width and height.`,
    });
  }

  const resCm = Number(def.ground_resolution_cm ?? 0);
  if (!Number.isFinite(resCm) || resCm <= 0) {
    findings.push({
      severity: "error",
      code: "INVALID_RESOLUTION",
      message: `ground_resolution_cm (${resCm}) must be positive (standard: 1000 cm).`,
    });
  }

  const widthM = Math.max(0, dx);
  const heightM = Math.max(0, dy);
  const gridCols = resCm > 0 ? Math.round((widthM * 100) / resCm) : 0;
  const gridRows = resCm > 0 ? Math.round((heightM * 100) / resCm) : 0;
  if (
    resCm > 0 &&
    widthM > 0 &&
    heightM > 0 &&
    ((widthM * 100) % resCm !== 0 || (heightM * 100) % resCm !== 0)
  ) {
    findings.push({
      severity: "warning",
      code: "NON_ALIGNED_GRID",
      message: `Extent ${widthM}×${heightM}m does not divide evenly by ${resCm} cm resolution.`,
    });
  }

  const bg = isRecord(def.background) ? def.background : {};
  const surface = String(bg.surface ?? "").trim();
  if (!VALID_REGION_SURFACES.includes(surface as (typeof VALID_REGION_SURFACES)[number])) {
    findings.push({
      severity: "warning",
      code: "UNKNOWN_SURFACE",
      message: `Surface biome "${surface || "(empty)"}" is not in standard palette (${VALID_REGION_SURFACES.join(", ")}).`,
    });
  }

  const reliefCm = Number(bg.relief_cm ?? 0);
  const periodCm = Number(bg.relief_period_cm ?? 1000);
  if (reliefCm < 0 || periodCm < 100) {
    findings.push({
      severity: "error",
      code: "INVALID_RELIEF_BOUNDS",
      message: `Relief (${reliefCm} cm) must be >= 0 and period (${periodCm} cm) must be >= 100 cm.`,
    });
  }

  const reliefGradePct =
    periodCm > 0 && reliefCm > 0
      ? Math.round((reliefCm / (periodCm * 0.5)) * 1000) / 10
      : 0;
  if (reliefGradePct > 45) {
    findings.push({
      severity: "warning",
      code: "STEEP_BACKGROUND_RELIEF",
      message: `Background relief slope (${reliefGradePct}%) exceeds 45% baseline vehicle climb envelope.`,
    });
  }

  const body = String(def.body ?? "").trim();
  if (!body) {
    findings.push({
      severity: "warning",
      code: "MISSING_BODY_REF",
      message: "Region is missing an orbital body identifier (e.g. ceres, luna, mars).",
    });
  }

  const theme = isRecord(def.theme) ? def.theme : {};
  const banned = Array.isArray(theme.banned)
    ? theme.banned.filter((s): s is string => typeof s === "string")
    : [];
  const hasYouSee = banned.some((b) => b.trim().toLowerCase() === "you see");
  const pov = String(theme.pov_rules ?? "").trim();
  if (!hasYouSee || !pov) {
    findings.push({
      severity: "warning",
      code: "MISSING_THEME_GUARDRAILS",
      message: !hasYouSee
        ? 'Theme banned list should include "you see" to enforce present-tense 2350 narration.'
        : "Theme pov_rules is empty; specify narration guidelines for room builders.",
    });
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.length - errorCount;
  const biomeScore = Math.max(0, 100 - errorCount * 22 - warningCount * 9);
  return {
    gridCols,
    gridRows,
    reliefGradePct,
    errorCount,
    warningCount,
    biomeScore,
    findings,
  };
}

/** 1-click normalizer repairing invalid extent, resolution, surface, relief bounds, and 2350 theme guardrails. */
export function normalizeRegionBiomeBounds(
  def: Record<string, unknown>,
): { def: Record<string, unknown>; fixedCount: number } {
  const next = JSON.parse(JSON.stringify(def)) as Record<string, unknown>;
  let fixedCount = 0;

  // Extent ordering / non-degenerate bounds
  const extRaw = Array.isArray(next.extent) ? next.extent : null;
  const p0 = extRaw && Array.isArray(extRaw[0]) ? extRaw[0] : null;
  const p1 = extRaw && Array.isArray(extRaw[1]) ? extRaw[1] : null;
  let x0 = Number(p0?.[0] ?? 0);
  let y0 = Number(p0?.[1] ?? 0);
  let x1 = Number(p1?.[0] ?? 400);
  let y1 = Number(p1?.[1] ?? 400);
  if (!extRaw || x1 <= x0 || y1 <= y0) {
    const loX = Math.min(x0, x1);
    const hiX = Math.max(x0, x1);
    const loY = Math.min(y0, y1);
    const hiY = Math.max(y0, y1);
    x0 = loX;
    y0 = loY;
    x1 = hiX > loX ? hiX : loX + 400;
    y1 = hiY > loY ? hiY : loY + 400;
    next.extent = [
      [x0, y0],
      [x1, y1],
    ];
    fixedCount++;
  }

  const rawResCm = Number(next.ground_resolution_cm ?? 0);
  const resCm = Number.isFinite(rawResCm) && rawResCm > 0 ? Math.round(rawResCm) : 1000;
  if (!Number.isFinite(rawResCm) || rawResCm <= 0) {
    next.ground_resolution_cm = resCm;
    fixedCount++;
  }

  // Snap non-aligned grid dimensions up to multiples of ground_resolution_cm
  const widthCm = Math.round((x1 - x0) * 100);
  const heightCm = Math.round((y1 - y0) * 100);
  if (resCm > 0 && (widthCm % resCm !== 0 || heightCm % resCm !== 0)) {
    const alignedW = Math.ceil(widthCm / resCm) * (resCm / 100);
    const alignedH = Math.ceil(heightCm / resCm) * (resCm / 100);
    x1 = x0 + alignedW;
    y1 = y0 + alignedH;
    next.extent = [
      [x0, y0],
      [x1, y1],
    ];
    fixedCount++;
  }

  const bg = isRecord(next.background) ? { ...next.background } : {};
  let bgDirty = !isRecord(next.background);
  const surface = String(bg.surface ?? "").trim();
  if (!VALID_REGION_SURFACES.includes(surface as (typeof VALID_REGION_SURFACES)[number])) {
    bg.surface = "regolith";
    bgDirty = true;
    fixedCount++;
  }
  let reliefCm = Number(bg.relief_cm ?? 0);
  let periodCm = Number(bg.relief_period_cm ?? 1000);
  if (!Number.isFinite(periodCm) || periodCm < 100) {
    periodCm = 1000;
    bg.relief_period_cm = periodCm;
    bgDirty = true;
    fixedCount++;
  }
  if (!Number.isFinite(reliefCm) || reliefCm < 0) {
    reliefCm = 0;
    bg.relief_cm = reliefCm;
    bgDirty = true;
    fixedCount++;
  }
  const maxReliefCm = Math.floor(periodCm * 0.5 * 0.45);
  if (reliefCm > maxReliefCm) {
    bg.relief_cm = maxReliefCm;
    bgDirty = true;
    fixedCount++;
  }
  if (bgDirty) next.background = bg;

  const theme = isRecord(next.theme) ? { ...next.theme } : {};
  let themeDirty = !isRecord(next.theme);
  if (!String(theme.name ?? "").trim()) {
    theme.name = "TacSim 2350";
    themeDirty = true;
    fixedCount++;
  }
  const banned = Array.isArray(theme.banned)
    ? theme.banned.filter((s): s is string => typeof s === "string")
    : [];
  if (!banned.some((b) => b.trim().toLowerCase() === "you see")) {
    theme.banned = [...banned, "you see"];
    themeDirty = true;
    fixedCount++;
  }
  if (!String(theme.pov_rules ?? "").trim()) {
    theme.pov_rules = 'Present tense, no second person, no "you see"; no named NPCs in a room desc.';
    themeDirty = true;
    fixedCount++;
  }
  if (themeDirty) next.theme = theme;

  return { def: next, fixedCount };
}

export const THEME_BANNED_REPLACEMENTS: ReadonlyArray<readonly [string, string]> = [
  ["gravity plating", "spin-deck flooring"],
  ["you see", "ahead lies"],
  ["hyperspace", "deep-corridor transit"],
  ["teleport", "shuttle transfer"],
  ["android", "automaton"],
  ["alien", "unfamiliar"],
  ["warp", "brachistochrone burn"],
  ["ftl", "high-delta-v"],
];

export interface StationProseSanitizeResult {
  doc: JsonValue;
  roomsTouched: number;
  termsReplaced: number;
  stubsFilled: number;
  shortExpanded: number;
  truncatedCount: number;
  totalFixes: number;
}

function isWordBoundaryChar(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return (
    (code >= 97 && code <= 122) ||
    (code >= 65 && code <= 90) ||
    (code >= 48 && code <= 57) ||
    code === 95
  );
}

function isUpperAscii(ch: string): boolean {
  const code = ch.charCodeAt(0);
  return code >= 65 && code <= 90;
}

function truncateUtf8Bytes(text: string, maxBytes: number): { text: string; truncated: boolean } {
  const enc = new TextEncoder();
  if (enc.encode(text).length <= maxBytes) return { text, truncated: false };
  let out = "";
  let used = 0;
  for (const ch of text) {
    const b = enc.encode(ch).length;
    if (used + b > maxBytes) break;
    out += ch;
    used += b;
  }
  return { text: out, truncated: true };
}

/**
 * Deterministically replace banned sci-fi cliché terms in a single prose string
 * using whole-phrase word boundaries and matching TacSim 2350 canon replacements.
 */
export function sanitizeProseText(text: string): { text: string; replacements: number } {
  if (!text) return { text: "", replacements: 0 };
  let current = text;
  let total = 0;
  for (const [termKey, baseRep] of THEME_BANNED_REPLACEMENTS) {
    const lower = current.toLowerCase();
    const tLen = termKey.length;
    let cursor = 0;
    let out = "";
    let changedThisTerm = false;
    while (cursor < current.length) {
      const idx = lower.indexOf(termKey, cursor);
      if (idx < 0) {
        out += current.slice(cursor);
        break;
      }
      const leftOk = idx === 0 || !isWordBoundaryChar(current[idx - 1]!);
      const end = idx + tLen;
      const rightOk = end >= current.length || !isWordBoundaryChar(current[end]!);
      if (leftOk && rightOk) {
        out += current.slice(cursor, idx);
        const cap = termKey !== "ftl" && isUpperAscii(current[idx]!);
        out += cap ? baseRep[0]!.toUpperCase() + baseRep.slice(1) : baseRep;
        total++;
        changedThisTerm = true;
        cursor = end;
      } else {
        out += current.slice(cursor, idx + 1);
        cursor = idx + 1;
      }
    }
    if (changedThisTerm) current = out;
  }
  return { text: current, replacements: total };
}

/**
 * Immutably sanitize every room's `desc`, `short_desc`, and `details` prose across
 * a station document: replaces banned clichés, fills empty descriptions, expands
 * under-length stubs, and enforces mush-atlas UTF-8 byte limits.
 */
export function autoSanitizeStationProse(doc: JsonValue): StationProseSanitizeResult {
  if (!isRecord(doc) || !isRecord(doc.entries)) {
    return {
      doc,
      roomsTouched: 0,
      termsReplaced: 0,
      stubsFilled: 0,
      shortExpanded: 0,
      truncatedCount: 0,
      totalFixes: 0,
    };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = clone.entries as Record<string, unknown>;
  const entryIds = Object.keys(entries).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));

  let roomsTouched = 0;
  let termsReplaced = 0;
  let stubsFilled = 0;
  let shortExpanded = 0;
  let truncatedCount = 0;

  for (const id of entryIds) {
    const raw = entries[id];
    if (!isRecord(raw) || raw.kind !== "room" || !isRecord(raw.def)) continue;
    const def = raw.def;
    const roomName = String(def.name ?? id).trim() || id;
    let touched = false;

    // 1. desc
    const rawDesc = typeof def.desc === "string" ? def.desc : "";
    const sanDesc = sanitizeProseText(rawDesc);
    let nextDesc = sanDesc.text;
    if (sanDesc.replacements > 0) {
      termsReplaced += sanDesc.replacements;
      touched = true;
    }
    const trimmedDesc = nextDesc.trim();
    if (trimmedDesc.length === 0) {
      nextDesc = `${roomName} occupies a pressurized bay along the station deck, fitted with deck plates and service conduits.`;
      stubsFilled++;
      touched = true;
    } else if (trimmedDesc.length < 24) {
      nextDesc = `${trimmedDesc} Deck plates and service conduits line the pressurized bay.`;
      shortExpanded++;
      touched = true;
    }
    const truncDesc = truncateUtf8Bytes(nextDesc, MAX_ATLAS_TEXT_BYTES);
    if (truncDesc.truncated) {
      nextDesc = truncDesc.text;
      truncatedCount++;
      touched = true;
    }
    if (touched || def.desc !== nextDesc) {
      if (def.desc !== nextDesc) {
        def.desc = nextDesc;
        touched = true;
      }
    }

    // 2. short_desc
    if (typeof def.short_desc === "string") {
      const sanShort = sanitizeProseText(def.short_desc);
      let nextShort = sanShort.text;
      if (sanShort.replacements > 0) {
        termsReplaced += sanShort.replacements;
        touched = true;
      }
      const truncShort = truncateUtf8Bytes(nextShort, MAX_ATLAS_SHORT_DESC_BYTES);
      if (truncShort.truncated) {
        nextShort = truncShort.text;
        truncatedCount++;
        touched = true;
      }
      if (def.short_desc !== nextShort) {
        def.short_desc = nextShort;
        touched = true;
      }
    }

    // 3. details
    if (isRecord(def.details)) {
      const detKeys = Object.keys(def.details).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
      for (const dk of detKeys) {
        const val = def.details[dk];
        if (typeof val !== "string") continue;
        const sanDet = sanitizeProseText(val);
        if (sanDet.replacements > 0) {
          def.details[dk] = sanDet.text;
          termsReplaced += sanDet.replacements;
          touched = true;
        }
      }
    }

    if (touched) roomsTouched++;
  }

  const totalFixes = termsReplaced + stubsFilled + shortExpanded + truncatedCount;
  return {
    doc: totalFixes > 0 ? (clone as JsonValue) : doc,
    roomsTouched,
    termsReplaced,
    stubsFilled,
    shortExpanded,
    truncatedCount,
    totalFixes,
  };
}
