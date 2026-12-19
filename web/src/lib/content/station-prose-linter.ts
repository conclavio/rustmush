// Station Theme Prose Linter (TacSim 2350 banned clichés, second-person POV,
// stub/length checks) + Region Biome, Surface Relief & Theme Rules Studio
// (Content Studio PR 26).
import type { StationBlueprint } from "./station-layout-editor";

export const DEFAULT_THEME_BANNED_TERMS: readonly string[] = [
  "warp",
  "hyperspace",
  "FTL",
  "teleport",
  "alien",
  "android",
  "gravity plating",
  "you see",
  "you feel",
  "you hear",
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
    } else if (desc.length > 700) {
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
