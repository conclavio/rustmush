// Pure ground-combat fire-control, thermal projection, range-band fit, and
// locked-target dossier calculations for the web cockpit screen.
//
// Strictly honors the arena observer rule (doc 16 §1): reads ONLY the
// decoded `CockpitFrame` payload (`arena.cockpit`) and never joins against
// any other store.

import {
  pickNextHostileDesignator,
  scanChips,
  type ArenaMap,
  type CockpitArming,
  type CockpitCatchup,
  type CockpitContact,
  type CockpitFrame,
  type CockpitHeat,
  type CockpitMind,
  type CockpitMotor,
  type CockpitNotice,
  type CockpitOrder,
  type CockpitSection,
  type CockpitShipSim,
  type CockpitWeapon,
  type ScanChip,
} from "$lib/cockpit";
import type { Detachment } from "$lib/detachment";

export type WeaponRangeFit =
  | "close"
  | "effective"
  | "far"
  | "out_of_range"
  | "no_lock"
  | "unknown";

export interface WeaponBallisticSummary {
  id: string;
  rangeFit: WeaponRangeFit;
  rangeLabel: string;
  maxRangeM: number | null;
  ammoPct: number;
  lowAmmo: boolean;
  outOfAmmo: boolean;
  heatPerShot: number;
  isColdGun: boolean;
  projectedHeatPct: number | null;
  wouldOverheat: boolean;
}

export type ThermalTone = "nominal" | "warm" | "critical" | "overheat";

export interface ThermalTelemetry {
  current: number;
  max: number;
  pct: number;
  headroom: number;
  overheated: boolean;
  readyVolleyHeat: number;
  volleyProjectedPct: number;
  volleyWouldOverheat: boolean;
  tone: ThermalTone;
}

export type AspectTone = "advantage" | "caution" | "neutral";

export interface LockedTargetDossier {
  designator: string;
  className: string;
  relation: CockpitContact["relation"];
  party: string | null;
  rangeM: number;
  bearingDeg: number;
  relativeDeg: number;
  band: string;
  aspect: string;
  aspectLabel: string;
  aspectTone: AspectTone;
  moving: boolean;
  readsDead: boolean;
  ageS: number;
  stalePlot?: boolean;
  hitPercent: number | null;
  bestWeaponId: string | null;
  bestWeaponPercent: number | null;
  bestWeaponRangeLabel: string | null;
  bestWeaponReady?: boolean | null;
  bestWeaponReadyInMs?: number;
  bestWeaponWouldOverheat?: boolean;
  rangeAdvice?: string | null;
  rangeAdviceTone?: "optimal" | "close" | null;
  fatalSections: string[];
  criticalVitals?: string[];
  scanAgeS?: number | null;
  scanChips: ScanChip[];
  cell: [number, number] | null;
}

export type CombatEventTone = "kill" | "crit" | "hit" | "incoming" | "warn" | "info";

export interface CombatEventBadge {
  tone: CombatEventTone;
  tag: string;
  summary: string;
  designator?: string;
}

export interface SpeedPreset {
  id: string;
  label: string;
  kph: number;
}

export type TerrainCoverTone = "cover" | "rough" | "open" | "hazard";

export interface TerrainCellIntel {
  glyph: string;
  name: string;
  coverTone: TerrainCoverTone;
}

export interface TerrainTacticsSummary {
  selfTerrain: TerrainCellIntel | null;
  targetDesignator: string | null;
  targetTerrain: TerrainCellIntel | null;
}

export interface SimChassisDossier {
  id: string;
  title: string;
  armorSummary: string;
  weaponsSummary: string;
  opticsSummary: string;
  roleSummary: string;
}

export const SIM_CHASSIS_DOSSIERS: Readonly<Record<string, SimChassisDossier>> = {
  line_tank: {
    id: "line_tank",
    title: "Line Tank",
    armorSummary: "Front 400 / Turret 350",
    weaponsSummary: "105mm Cannon + Coax MG",
    opticsSummary: "Visual Mk1",
    roleSummary: "Balanced armored line brawler.",
  },
  line_tank_laser: {
    id: "line_tank_laser",
    title: "Laser Tank",
    armorSummary: "Front 400 / Turret 350",
    weaponsSummary: "105mm Cannon + Mk1 Laser + Coax MG",
    opticsSummary: "Visual Mk1",
    roleSummary: "Thermal-managed energy/ballistic hunter.",
  },
  heavy_mk1: {
    id: "heavy_mk1",
    title: "Heavy Mk1",
    armorSummary: "Front 700 / Turret 550",
    weaponsSummary: "105mm Cannon + Long-Range Missiles + Coax MG",
    opticsSummary: "Visual Mk1",
    roleSummary: "Heavy breakthrough juggernaut.",
  },
  biped_mk1: {
    id: "biped_mk1",
    title: "Biped Mk1",
    armorSummary: "Torso 450 / Legs 260",
    weaponsSummary: "Arm 105mm Cannon + Coax MG",
    opticsSummary: "Visual Mk1",
    roleSummary: "Agile all-terrain combat walker.",
  },
  biped_mk2: {
    id: "biped_mk2",
    title: "Biped Mk2",
    armorSummary: "Torso 520 / Legs 300",
    weaponsSummary: "105mm Cannon + Mk1 Laser + Coax MG",
    opticsSummary: "Thermal Mk1",
    roleSummary: "Heavy thermal-optics assault mech.",
  },
  scout_mk1: {
    id: "scout_mk1",
    title: "Scout Mk1",
    armorSummary: "Front 200 / Turret 150",
    weaponsSummary: "30mm Autocannon + Coax MG",
    opticsSummary: "Visual Mk1",
    roleSummary: "High-speed flanker & recon car.",
  },
};

export function resolveSimChassisDossier(unitId: string | null | undefined): SimChassisDossier {
  const key = (unitId ?? "line_tank").trim().toLowerCase().replace(/^tacsim\.unit\./, "");
  return SIM_CHASSIS_DOSSIERS[key] ?? SIM_CHASSIS_DOSSIERS.line_tank!;
}

export const SIM_AI_CLASS_TIERS: ReadonlyArray<{ tier: "0" | "I" | "II" | "III"; label: string }> = [
  { tier: "0", label: "Class 0" },
  { tier: "I", label: "Class I" },
  { tier: "II", label: "Class II" },
  { tier: "III", label: "Class III" },
];

export const SIM_QUICK_PRESETS: ReadonlyArray<{
  id: string;
  label: string;
  aiCount: number;
  mode: "skirmish" | "hold";
}> = [
  { id: "duel", label: "1v1 Duel", aiCount: 1, mode: "skirmish" },
  { id: "skirmish4", label: "4v4 Skirmish", aiCount: 4, mode: "skirmish" },
  { id: "hold6", label: "6v6 Hold", aiCount: 6, mode: "hold" },
];

export function buildSimAiClassCommand(tier: string): string {
  const norm = tier.trim().toUpperCase();
  if (norm === "0" || norm === "I" || norm === "II" || norm === "III") {
    return `sim ai class ${norm}`;
  }
  return "sim ai class I";
}

/** The two lines of a preset in the order to send them: the server refuses an AI fill while the center is a
 * range, and the mode is what ends the range (B-318). */
export function buildSimQuickPresetCommands(
  aiCount: number,
  mode: "skirmish" | "hold",
  maxAi = 6,
): [string, string] {
  const cap = Math.max(1, Math.min(6, Math.round(maxAi)));
  const clamped = Math.max(1, Math.min(cap, Math.round(aiCount)));
  return [`sim mode ${mode}`, `sim ai ${clamped}`];
}

export function computeSimAiFillOptions(maxAi = 6): number[] {
  const cap = Math.max(1, Math.min(6, Math.round(maxAi)));
  const base = [1, 2, 4, 6].filter((n) => n <= cap);
  if (!base.includes(cap)) {
    base.push(cap);
    base.sort((a, b) => a - b);
  }
  return base;
}

export interface SimHistoryReplayEntry {
  matchId: number;
  badge: "HOLD" | "RED" | "BLUE" | "MATCH";
}

/**
 * Parses authoritative `SIM HISTORY` lines (`#42  red wins [hold]  3m12s  4 v 4 ...`)
 * into clickable `sim replay <id>` entries mirroring Unity's `IngestSimHistoryOutput`.
 */
export function parseSimHistoryMatchLines(text: string): SimHistoryReplayEntry[] {
  if (!text || !text.includes("#")) return [];
  const lines = text.split(/\r?\n/);
  const parsed: SimHistoryReplayEntry[] = [];
  const seen = new Set<number>();
  for (const raw of lines) {
    const trimmed = raw.trim();
    const m = /^#(\d+)\s+(.+)$/.exec(trimmed);
    if (!m) continue;
    const idStr = m[1]!;
    if (idStr.length > 15) continue;
    const matchId = Number(idStr);
    if (!Number.isSafeInteger(matchId) || matchId <= 0 || seen.has(matchId)) continue;
    const rest = m[2]!.trim();
    const low = rest.toLowerCase();
    const looksLikeHistory =
      low.includes(" v ") ||
      low.includes("wins") ||
      low.includes("draw") ||
      low.includes("aborted") ||
      low.includes("void");
    if (!looksLikeHistory) continue;
    // The winner leads the row; the reason in brackets names the other side too.
    const winner = low.split(/\s+/, 1)[0];
    const badge: SimHistoryReplayEntry["badge"] = low.includes("[hold]")
      ? "HOLD"
      : winner === "red"
        ? "RED"
        : winner === "blue"
          ? "BLUE"
          : "MATCH";
    seen.add(matchId);
    parsed.push({ matchId, badge });
  }
  return parsed;
}

/** Merges parsed `SIM HISTORY` replay entries newest-first (descending `matchId`), capped at `maxCount`. */
export function mergeSimHistoryReplays(
  existing: readonly SimHistoryReplayEntry[],
  incoming: readonly SimHistoryReplayEntry[],
  maxCount = 4,
): SimHistoryReplayEntry[] {
  const byId = new Map<number, SimHistoryReplayEntry>();
  for (const item of existing) byId.set(item.matchId, item);
  for (const item of incoming) byId.set(item.matchId, item);
  return [...byId.values()]
    .sort((a, b) => b.matchId - a.matchId)
    .slice(0, Math.max(1, maxCount));
}

export const SIM_DOCTRINE_PROFILES = [
  "Line",
  "Hunter",
  "Sniper",
  "Skirmisher",
  "Sentry",
  "Rearguard",
] as const;

export type SimDoctrineProfile = (typeof SIM_DOCTRINE_PROFILES)[number];

/**
 * Builds a `sim mind` or `sim ai mind` command choosing a canonical Standard Doctrine
 * profile (or `none` to reset back to the default).
 */
export function buildSimMindProfileCommand(
  profile: string | null | undefined,
  forAiFill = false,
): string {
  const prefix = forAiFill ? "sim ai mind" : "sim mind";
  const raw = (profile ?? "").trim().toLowerCase();
  if (!raw || raw === "none") {
    return `${prefix} none`;
  }
  const matched = SIM_DOCTRINE_PROFILES.find((p) => p.toLowerCase() === raw) ?? "Line";
  return `${prefix} Standard profile ${matched}`;
}

export type ContactFilterMode = "all" | "hostile" | "friendly";
export type ContactSortMode = "default" | "range" | "odds";

export interface BestHostileTarget {
  designator: string;
  bestOdds: number;
  rangeM: number;
}

function peakContactOdds(contact: CockpitContact): number {
  let best = -1;
  for (const o of contact.odds) {
    if (o.percent > best) best = o.percent;
  }
  return best;
}

export function isFriendlyGroundContact(
  contact: Pick<CockpitContact, "friendly" | "relation"> | null | undefined,
): boolean {
  if (!contact) return false;
  const rel = (contact.relation ?? "").trim().toLowerCase();
  return (
    contact.friendly === true ||
    rel === "friend" ||
    rel === "friendly" ||
    rel === "own" ||
    rel === "ally"
  );
}

export function isNeutralGroundContact(
  contact: Pick<CockpitContact, "relation"> | null | undefined,
): boolean {
  if (!contact) return false;
  const rel = (contact.relation ?? "").trim().toLowerCase();
  return (
    rel === "neutral" ||
    rel === "civilian" ||
    rel === "noncombatant" ||
    rel === "non_combatant" ||
    rel === "unaligned"
  );
}

/**
 * Selects the highest-priority live hostile contact (highest peak weapon hit odds,
 * tie-breaking on closest range), mirroring Unity's `LockBestArenaTarget`.
 */
export function pickBestHostileContact(
  contacts: readonly CockpitContact[],
): BestHostileTarget | null {
  let best: BestHostileTarget | null = null;
  for (const c of contacts) {
    if (!c.designator || c.reads_dead === true) continue;
    if (isFriendlyGroundContact(c) || isNeutralGroundContact(c)) continue;
    const odds = peakContactOdds(c);
    if (
      best === null ||
      odds > best.bestOdds ||
      (odds === best.bestOdds && c.range_m < best.rangeM)
    ) {
      best = {
        designator: c.designator,
        bestOdds: odds,
        rangeM: c.range_m,
      };
    }
  }
  return best;
}

/**
 * Filters and sorts contact rows purely from `arena.cockpit` contacts.
 * Returns original frame order untouched when `filter === "all"` and `sortMode === "default"`.
 */
export function filterAndSortContactRows<T extends { designator: string }>(
  rows: readonly T[],
  contacts: readonly CockpitContact[],
  filter: ContactFilterMode,
  sortMode: ContactSortMode,
): T[] {
  if (filter === "all" && sortMode === "default") {
    return [...rows];
  }
  const byDesig = new Map<string, CockpitContact>();
  for (const c of contacts) {
    byDesig.set(c.designator, c);
  }
  const filtered = rows.filter((r) => {
    const c = byDesig.get(r.designator);
    if (!c) return filter === "all";
    const isAlly = isFriendlyGroundContact(c);
    if (filter === "hostile") return !isAlly && !isNeutralGroundContact(c);
    if (filter === "friendly") return isAlly;
    return true;
  });
  if (sortMode === "default") return filtered;
  return [...filtered].sort((a, b) => {
    const ca = byDesig.get(a.designator);
    const cb = byDesig.get(b.designator);
    if (!ca || !cb) return 0;
    if (sortMode === "range") {
      return ca.range_m - cb.range_m;
    }
    const oa = peakContactOdds(ca);
    const ob = peakContactOdds(cb);
    if (oa !== ob) return ob - oa;
    return ca.range_m - cb.range_m;
  });
}

/**
 * Computes tactical speed presets from the frame's forward & reverse ceilings.
 */
export function computeSpeedPresets(maxKph: number, reverseKph: number): SpeedPreset[] {
  const safeMax = Math.max(0, Math.round(maxKph));
  const safeRev = Math.abs(Math.round(reverseKph));
  const out: SpeedPreset[] = [];
  if (safeRev > 0) {
    out.push({ id: "rev", label: `Rev -${safeRev}`, kph: -safeRev });
  }
  if (safeMax >= 10) {
    out.push({ id: "half", label: "50%", kph: Math.max(5, Math.round(safeMax * 0.5)) });
    out.push({ id: "cruise", label: "75%", kph: Math.max(5, Math.round(safeMax * 0.75)) });
  }
  if (safeMax > 0) {
    out.push({ id: "max", label: `Max ${safeMax}`, kph: safeMax });
  }
  return out;
}

/**
 * Resolves the target map spot letter for `ORDER <squad|ALL> ADVANCE <spot>`,
 * preferring the match's active objective letter before falling back to the
 * first authored map spot.
 */
export function resolveSquadAdvanceSpot(
  objectiveLetter: string | null | undefined,
  spots?: readonly { letter: string }[] | null,
): string | null {
  const obj = typeof objectiveLetter === "string" ? objectiveLetter.trim() : "";
  if (obj.length > 0) {
    if (spots && spots.length > 0) {
      const matched = spots.find((s) => s.letter.trim().toLowerCase() === obj.toLowerCase());
      if (matched && matched.letter.trim().length > 0) {
        return matched.letter.trim();
      }
    }
    return obj;
  }
  if (spots && spots.length > 0) {
    for (const s of spots) {
      const trimmed = typeof s.letter === "string" ? s.letter.trim() : "";
      if (trimmed.length > 0) return trimmed;
    }
  }
  return null;
}

/**
 * Formats an authoritative `ORDER` command using detachment prefill when present,
 * falling back to `ORDER ALL `.
 */
export function formatSquadOrderCommand(
  allOrderPrefill: string | null | undefined,
  objective: "ENGAGE" | "ADVANCE" | "HOLD" | "WITHDRAW" | "SCREEN" | "SUPPORT" | "RELEASE",
  arg?: string | number | null,
): string {
  const prefix =
    typeof allOrderPrefill === "string" && allOrderPrefill.trim().length > 0
      ? allOrderPrefill.endsWith(" ")
        ? allOrderPrefill
        : `${allOrderPrefill} `
      : "ORDER ALL ";
  const suffix =
    arg !== undefined && arg !== null && String(arg).trim().length > 0
      ? ` ${String(arg).trim()}`
      : "";
  return `${prefix}${objective}${suffix}`;
}

function classifyTerrainTone(glyph: string, name: string): TerrainCoverTone {
  const low = name.toLowerCase();
  if (
    low.includes("water") ||
    low.includes("lava") ||
    low.includes("hazard") ||
    low.includes("chasm") ||
    low.includes("void") ||
    glyph === "~"
  ) {
    return "hazard";
  }
  if (
    low.includes("wood") ||
    low.includes("forest") ||
    low.includes("wall") ||
    low.includes("building") ||
    low.includes("cover") ||
    low.includes("fort") ||
    low.includes("trench") ||
    low.includes("bunker") ||
    glyph === "#" ||
    glyph === "T" ||
    glyph === "%"
  ) {
    return "cover";
  }
  if (
    low.includes("rubble") ||
    low.includes("rough") ||
    low.includes("rock") ||
    low.includes("crater") ||
    low.includes("ridge") ||
    low.includes("hill") ||
    low.includes("sand") ||
    glyph === "^" ||
    glyph === ":" ||
    glyph === "x"
  ) {
    return "rough";
  }
  return "open";
}

/**
 * RLE-decodes a single cell from `arena.map` (row 0 = south edge) and maps its
 * glyph via `map.legend`. Strictly observer-rule pure.
 */
export function sampleArenaTerrainAt(
  map: ArenaMap | null,
  cell: [number, number] | null,
): TerrainCellIntel | null {
  if (map === null || cell === null) return null;
  const localX = cell[0] - map.origin_cell[0];
  const localY = cell[1] - map.origin_cell[1];
  if (localX < 0 || localY < 0 || localY >= map.rows.length || localX >= map.width) {
    return null;
  }
  const row = map.rows[localY];
  if (!row) return null;
  let col = 0;
  let glyph: string | null = null;
  for (const [g, count] of row) {
    if (localX < col + count) {
      glyph = g;
      break;
    }
    col += count;
  }
  if (glyph === null) return null;
  const legendEntry = map.legend.find(([g]) => g === glyph);
  const name = legendEntry?.[1]?.trim() || (glyph === "." ? "Open ground" : `Terrain (${glyph})`);
  return {
    glyph,
    name,
    coverTone: classifyTerrainTone(glyph, name),
  };
}

/**
 * Evaluates terrain cover at the pilot's cell and the currently locked contact's
 * plotted cell (when known) purely from `arena.map` + `arena.cockpit`.
 */
export function evaluateTerrainTactics(
  map: ArenaMap | null,
  frame: CockpitFrame | null,
): TerrainTacticsSummary {
  if (map === null || frame === null) {
    return { selfTerrain: null, targetDesignator: null, targetTerrain: null };
  }
  const selfTerrain = sampleArenaTerrainAt(map, frame.cell);
  const locked = frame.lock_designator
    ? frame.contacts.find((c) => c.designator === frame.lock_designator) ?? null
    : null;
  const targetTerrain = locked ? sampleArenaTerrainAt(map, locked.cell) : null;
  return {
    selfTerrain,
    targetDesignator: locked?.designator ?? null,
    targetTerrain,
  };
}

/**
 * Evaluates a single weapon's range-band fit against `lockRangeM`, ammo state,
 * and thermal overhead/overheat risk.
 */
export function evaluateWeaponFit(
  weapon: CockpitWeapon,
  lockRangeM: number | null,
  heat: CockpitHeat | null,
): WeaponBallisticSummary {
  const positiveBands = weapon.bands_cm.filter((cm) => cm > 0);
  const maxBandCm = positiveBands.length > 0 ? positiveBands[positiveBands.length - 1]! : 0;
  const maxRangeM = maxBandCm > 0 ? Math.round(maxBandCm / 100) : null;

  let rangeFit: WeaponRangeFit = "unknown";
  let rangeLabel = "No data";

  if (lockRangeM === null || lockRangeM < 0) {
    rangeFit = "no_lock";
    rangeLabel = maxRangeM !== null ? `Max ${maxRangeM}m` : "No lock";
  } else if (positiveBands.length > 0) {
    const rangeCm = lockRangeM * 100;
    if (rangeCm > maxBandCm) {
      rangeFit = "out_of_range";
      rangeLabel = "Out of range";
    } else if (positiveBands.length === 1) {
      rangeFit = "effective";
      rangeLabel = "Effective";
    } else if (positiveBands.length === 2) {
      if (rangeCm <= positiveBands[0]!) {
        rangeFit = "close";
        rangeLabel = "Close";
      } else {
        rangeFit = "far";
        rangeLabel = "Far";
      }
    } else {
      const closeEdge = positiveBands[0]!;
      const effectiveEdge = positiveBands[Math.floor((positiveBands.length - 1) / 2)]!;
      if (rangeCm <= closeEdge) {
        rangeFit = "close";
        rangeLabel = "Close";
      } else if (rangeCm <= effectiveEdge) {
        rangeFit = "effective";
        rangeLabel = "Effective";
      } else {
        rangeFit = "far";
        rangeLabel = "Far";
      }
    }
  }

  const hasFiniteAmmo = weapon.rounds_max > 0;
  const ammoPct = hasFiniteAmmo
    ? Math.max(0, Math.min(100, Math.round((weapon.rounds / weapon.rounds_max) * 100)))
    : 100;
  const outOfAmmo = hasFiniteAmmo && weapon.rounds <= 0;
  const lowAmmo = hasFiniteAmmo && !outOfAmmo && ammoPct <= 20;

  const isColdGun = weapon.heat_per_shot <= 0;
  let projectedHeatPct: number | null = null;
  let wouldOverheat = false;
  if (heat !== null && heat.max > 0) {
    const nextHeat = heat.heat + weapon.heat_per_shot;
    projectedHeatPct = Math.max(0, Math.min(150, Math.round((nextHeat / heat.max) * 100)));
    // Review B-40: Server refuses heat strictly above ceiling (`now + per_shot > max`, `tacsim/src/arena/heat.rs:143`).
    wouldOverheat = !isColdGun && (heat.overheated || nextHeat > heat.max);
  }

  return {
    id: weapon.id,
    rangeFit,
    rangeLabel,
    maxRangeM,
    ammoPct,
    lowAmmo,
    outOfAmmo,
    heatPerShot: weapon.heat_per_shot,
    isColdGun,
    projectedHeatPct,
    wouldOverheat,
  };
}

/**
 * Evaluates current platform heat load and the thermal projection of firing
 * every ready weapon with ammunition in a full volley.
 */
export function evaluateThermalTelemetry(
  heat: CockpitHeat | null,
  weapons: readonly CockpitWeapon[],
): ThermalTelemetry | null {
  if (heat === null || heat.max <= 0) {
    return null;
  }
  const pct = Math.max(0, Math.min(100, Math.round((heat.heat / heat.max) * 100)));
  let readyVolleyHeat = 0;
  for (const w of weapons) {
    const hasAmmo = w.rounds_max <= 0 || w.rounds > 0;
    if (w.ready && hasAmmo && w.heat_per_shot > 0) {
      readyVolleyHeat += w.heat_per_shot;
    }
  }
  const volleyProjectedPct = Math.max(
    pct,
    Math.min(100, Math.round(((heat.heat + readyVolleyHeat) / heat.max) * 100)),
  );
  const volleyWouldOverheat =
    readyVolleyHeat > 0 && (heat.overheated || heat.heat + readyVolleyHeat > heat.max);

  let tone: ThermalTone = "nominal";
  if (heat.overheated || pct >= 100) {
    tone = "overheat";
  } else if (pct >= 80 || volleyWouldOverheat) {
    tone = "critical";
  } else if (pct >= 55) {
    tone = "warm";
  }

  return {
    current: heat.heat,
    max: heat.max,
    pct,
    headroom: Math.max(0, heat.max - heat.heat),
    overheated: heat.overheated,
    readyVolleyHeat,
    volleyProjectedPct,
    volleyWouldOverheat,
    tone,
  };
}

/**
 * Produces a structured tactical dossier for the currently locked contact
 * purely from `frame`. Returns `null` when no lock matches a held contact.
 */
export function evaluateLockedTargetDossier(frame: CockpitFrame | null): LockedTargetDossier | null {
  if (frame === null || !frame.lock_designator) {
    return null;
  }
  const contact = frame.contacts.find((c) => c.designator === frame.lock_designator);
  if (!contact) {
    return null;
  }

  const aspectLow = (contact.aspect || "front").toLowerCase();
  let aspectLabel = "Front";
  let aspectTone: AspectTone = "neutral";
  if (aspectLow === "rear") {
    aspectLabel = "Rear exposed";
    aspectTone = "advantage";
  } else if (aspectLow === "left" || aspectLow === "right") {
    aspectLabel = aspectLow === "left" ? "Left flank" : "Right flank";
    aspectTone = "caution";
  }

  const rangeM = frame.lock_range_m ?? contact.range_m;

  const isWreck = contact.reads_dead === true;
  const isFriendly = isFriendlyGroundContact(contact);
  const isNeutral = !isFriendly && isNeutralGroundContact(contact);
  const suppressOffensive = isWreck || isFriendly || isNeutral;
  let bestWeaponId: string | null = null;
  let bestWeaponPercent: number | null = null;
  let bestWeaponRangeLabel: string | null = null;
  let bestWeaponReady: boolean | null = null;
  let bestWeaponReadyInMs = 0;
  let bestWeaponWouldOverheat = false;
  const knownWeaponIds = new Set<string>();

  if (!suppressOffensive) {
    for (const w of frame.weapons) {
      knownWeaponIds.add(w.id);
      const outOfAmmo = w.rounds_max > 0 && w.rounds <= 0;
      if (outOfAmmo) continue;
      const oddsEntry = contact.odds.find((o) => o.weapon === w.id);
      const pct = w.percent ?? oddsEntry?.percent ?? null;
      if (pct === null) continue;
      const fit = evaluateWeaponFit(w, rangeM, frame.heat);
      if (fit.rangeFit === "out_of_range") continue;
      const isReady = w.ready;
      const readyMs = Math.max(0, w.ready_in_ms);
      let better = bestWeaponId === null;
      if (!better) {
        if (isReady !== bestWeaponReady) {
          better = isReady;
        } else if (bestWeaponPercent === null || pct !== bestWeaponPercent) {
          better = bestWeaponPercent === null || pct > bestWeaponPercent;
        } else if (!isReady && readyMs < bestWeaponReadyInMs) {
          better = true;
        }
      }
      if (better) {
        bestWeaponId = w.id;
        bestWeaponPercent = pct;
        bestWeaponRangeLabel = fit.rangeLabel;
        bestWeaponReady = isReady;
        bestWeaponReadyInMs = readyMs;
        bestWeaponWouldOverheat = fit.wouldOverheat;
      }
    }

    if (bestWeaponId === null && contact.odds.length > 0) {
      const unknownOdds = contact.odds.filter((o) => !knownWeaponIds.has(o.weapon));
      if (unknownOdds.length > 0) {
        const sorted = [...unknownOdds].sort((a, b) => b.percent - a.percent);
        bestWeaponId = sorted[0]!.weapon;
        bestWeaponPercent = sorted[0]!.percent;
      }
    }
  }

  const chips = scanChips(contact, frame.scan_tables);
  const advice = suppressOffensive ? null : evaluateRangeAdvice(frame.weapons, rangeM);
  const fatalSet = new Set((contact.fatal ?? []).map((f) => f.trim().toLowerCase()));
  const criticalVitals = suppressOffensive
    ? []
    : chips
        .filter(
          (c) =>
            (c.band === "red" || c.band === "destroyed") &&
            fatalSet.has((c.word ?? "").trim().toLowerCase()),
        )
        .map((c) => c.word);

  return {
    designator: contact.designator,
    className: contact.class,
    relation: contact.relation,
    party: contact.party,
    rangeM,
    bearingDeg: ((Math.round(contact.bearing_deg) % 360) + 360) % 360,
    relativeDeg: contact.relative_deg,
    band: contact.band,
    aspect: aspectLow,
    aspectLabel,
    aspectTone,
    moving: contact.moving,
    readsDead: isWreck,
    ageS: Math.max(contact.age_s, Math.floor(contact.age_ms / 1000)),
    stalePlot: !isWreck && Math.max(contact.age_s, Math.floor(contact.age_ms / 1000)) >= 8,
    hitPercent: suppressOffensive ? null : (frame.lock_percent ?? bestWeaponPercent),
    bestWeaponId,
    bestWeaponPercent,
    bestWeaponRangeLabel,
    bestWeaponReady,
    bestWeaponReadyInMs,
    bestWeaponWouldOverheat,
    rangeAdvice: advice?.label ?? null,
    rangeAdviceTone: advice?.tone ?? null,
    fatalSections: contact.fatal ?? [],
    criticalVitals,
    scanAgeS: contact.condition ? Math.max(0, Math.floor(contact.condition.age_ms / 1000)) : null,
    scanChips: chips,
    cell: contact.cell,
  };
}

export interface RangeAdvice {
  label: string;
  tone: "optimal" | "close";
  closeMeters: number;
}

/**
 * Evaluates whether any loaded weapon is already within its optimal (close or effective)
 * range band against `rangeM`, or computes the shortest distance to close to bring the
 * longest-reaching loaded weapon into its optimal engagement envelope.
 */
export function evaluateRangeAdvice(
  weapons: readonly CockpitWeapon[],
  rangeM: number | null,
): RangeAdvice | null {
  if (rangeM === null || !Number.isFinite(rangeM) || rangeM < 0) {
    return null;
  }
  const rangeCm = rangeM * 100;
  let bestOptimalEdgeCm = 0;

  for (const w of weapons) {
    const outOfAmmo = w.rounds_max > 0 && w.rounds <= 0;
    if (outOfAmmo) continue;
    const positiveBands = w.bands_cm.filter((cm) => cm > 0);
    if (positiveBands.length === 0) continue;
    const optimalEdgeCm =
      positiveBands.length <= 2
        ? positiveBands[0]!
        : positiveBands[Math.floor((positiveBands.length - 1) / 2)]!;
    if (rangeCm <= optimalEdgeCm) {
      return { label: "Range Optimal", tone: "optimal", closeMeters: 0 };
    }
    if (optimalEdgeCm > bestOptimalEdgeCm) {
      bestOptimalEdgeCm = optimalEdgeCm;
    }
  }

  if (bestOptimalEdgeCm <= 0) {
    return null;
  }
  const closeMeters = Math.max(1, Math.ceil((rangeCm - bestOptimalEdgeCm) / 100));
  return {
    label: `Close ${closeMeters}m`,
    tone: "close",
    closeMeters,
  };
}

/**
 * Extracts high-signal combat feedback badges from the current frame's
 * structured notices (hits, kills, section crits, incoming fire, refusals).
 */
export function summarizeCombatEvents(
  notices: readonly CockpitNotice[],
  limit = 4,
): CombatEventBadge[] {
  const out: CombatEventBadge[] = [];
  for (let i = notices.length - 1; i >= 0 && out.length < limit; i -= 1) {
    const n = notices[i]!;
    const tgt = n.designator ?? "target";
    const sec = n.section ? ` (${n.section})` : "";
    switch (n.kind) {
      case "kill":
        out.push({ tone: "kill", tag: "Kill", summary: `${tgt} destroyed` });
        break;
      case "target_section_lost":
        out.push({
          tone: "crit",
          tag: "Crit",
          summary: `${tgt}${sec} lost`,
          ...(n.designator ? { designator: n.designator } : {}),
        });
        break;
      case "hit":
        out.push({
          tone: "hit",
          tag: "Hit",
          summary: `${tgt}${sec}${n.spent ? " (spent)" : ""}`,
          ...(n.designator ? { designator: n.designator } : {}),
        });
        break;
      case "miss":
        out.push({
          tone: "info",
          tag: "Miss",
          summary: `Wide on ${tgt}`,
          ...(n.designator ? { designator: n.designator } : {}),
        });
        break;
      case "struck":
        out.push({ tone: "incoming", tag: "Incoming", summary: `Struck${sec}` });
        break;
      case "struck_spent":
        out.push({ tone: "incoming", tag: "Incoming", summary: `Hit on a dead section${sec}` });
        break;
      case "section_lost":
        out.push({ tone: "incoming", tag: "Damage", summary: `Section lost${sec}` });
        break;
      case "destroyed":
        out.push({ tone: "incoming", tag: "Wreck", summary: "Hull destroyed" });
        break;
      case "slot_fired":
        out.push({
          tone: "info",
          tag: `S${n.slot?.slot ?? "?"}`,
          summary: `${n.weapon ?? "gun"} fired${n.slot?.percent != null ? ` (${n.slot.percent}%)` : ""}`,
          ...(n.designator ? { designator: n.designator } : {}),
        });
        break;
      case "refused":
        out.push({
          tone: "warn",
          tag: "Refused",
          summary: `${n.order ?? "order"}: ${n.refusal ?? "blocked"}`,
        });
        break;
      default:
        break;
    }
  }
  return out;
}

export type GroundAlertSeverity = "danger" | "warn";

export interface GroundCombatAlert {
  id: string;
  severity: GroundAlertSeverity;
  label: string;
  detail: string;
  actionLabel?: string;
  actionCommands?: string[];
}

/**
 * Evaluates urgent cockpit status alerts (reactor cold, overheat/thermal critical,
 * mobility loss, breached/critical armor sections, and dry/low weapon magazines)
 * strictly from the active `CockpitFrame`.
 */
export function evaluateGroundCombatAlerts(
  frame: CockpitFrame | null | undefined,
): GroundCombatAlert[] {
  if (!frame || frame.wreck) return [];
  const alerts: GroundCombatAlert[] = [];

  const pwrLow = (frame.power ?? "").trim().toLowerCase();
  const powerCold = pwrLow === "off" || pwrLow === "offline";
  const powerStarting = pwrLow === "starting";
  const powerNotOnline = powerCold || powerStarting;
  if (powerCold) {
    alerts.push({
      id: "power_off",
      severity: "warn",
      label: "Reactor Cold",
      detail: "Power offline",
      actionLabel: "Power Up",
      actionCommands: ["STARTUP"],
    });
  } else if (powerStarting) {
    alerts.push({
      id: "power_starting",
      severity: "warn",
      label: "Reactor Starting",
      detail: "Warming up",
    });
  }

  if (frame.heat && frame.heat.max > 0) {
    const heatPct = Math.max(0, Math.min(100, Math.round((frame.heat.heat * 100) / frame.heat.max)));
    const unarmedHull = frame.armed === false;
    const ventCommands: string[] = [];
    if (!unarmedHull) ventCommands.push("FIRE HOLD");
    if (!frame.immobile && !powerNotOnline) ventCommands.push("SPEED 0 QUIET");
    const ventAction =
      ventCommands.length > 0
        ? {
            actionLabel: unarmedHull ? "Vent (Stop)" : "Vent (Hold + Stop)",
            actionCommands: ventCommands,
          }
        : {};
    if (frame.heat.overheated) {
      alerts.push({
        id: "overheat",
        severity: "danger",
        label: "Overheated",
        detail: `${frame.heat.heat}/${frame.heat.max} (${heatPct}%)`,
        ...ventAction,
      });
    } else if (heatPct >= 85) {
      alerts.push({
        id: "heat_critical",
        severity: "warn",
        label: "Heat Critical",
        detail: `${frame.heat.heat}/${frame.heat.max} (${heatPct}%)`,
        ...ventAction,
      });
    }
  }

  if (frame.immobile) {
    alerts.push({
      id: "immobile",
      severity: "danger",
      label: "Immobilized",
      detail: "Drive disabled",
    });
  } else if (!powerNotOnline && frame.blocked) {
    alerts.push({
      id: "movement_blocked",
      severity: "warn",
      label: "Path Blocked",
      detail: "Obstacle ahead",
      actionLabel: "Full Stop",
      actionCommands: ["SPEED 0 QUIET"],
    });
  }

  if (frame.receiver && frame.receiver.reach_percent < 100) {
    alerts.push({
      id: "sensors_jammed",
      severity: frame.receiver.reach_percent < 50 ? "danger" : "warn",
      label: "Sensors Jammed",
      detail: `${frame.receiver.reach_percent}% reach`,
    });
  }

  const lockedContact = frame.lock_designator
    ? frame.contacts.find(
        (c) => c.designator.toLowerCase() === frame.lock_designator!.toLowerCase(),
      ) ?? null
    : null;
  const lockedIsWreck = lockedContact?.reads_dead === true;
  const lockedIsFriendly = isFriendlyGroundContact(lockedContact);
  const lockedIsNeutral = !lockedIsFriendly && isNeutralGroundContact(lockedContact);
  const allWeaponsDry =
    frame.weapons.length > 0 &&
    frame.weapons.every((w) => w.rounds_max > 0 && w.rounds <= 0);

  if (
    !powerNotOnline &&
    frame.armed !== false &&
    frame.weapons_free === false &&
    frame.lock_designator &&
    !lockedIsWreck &&
    !lockedIsFriendly &&
    !lockedIsNeutral &&
    !allWeaponsDry &&
    !frame.heat?.overheated &&
    (frame.weapons.length > 0 || frame.rules.length > 0)
  ) {
    alerts.push({
      id: "weapons_hold_lock",
      severity: "warn",
      label: "Hold Fire Active",
      detail: frame.rules.length > 0 ? `${frame.rules.length} rules gated` : "Auto-fire gated",
      actionLabel: "Set Weapons Free",
      actionCommands: ["FIRE FREE"],
    });
  }

  if (lockedIsWreck && lockedContact) {
    const nextLive = pickNextHostileDesignator(frame.contacts, frame.lock_designator, 1);
    alerts.push({
      id: "locked_wreck",
      severity: "warn",
      label: "Target Wrecked",
      detail: `${lockedContact.designator} destroyed`,
      ...(nextLive && nextLive.designator.toLowerCase() !== lockedContact.designator.toLowerCase()
        ? {
            actionLabel: `Next Hostile (${nextLive.designator})`,
            actionCommands: [`LOCK ${nextLive.designator}`],
          }
        : {}),
    });
  } else if (lockedIsFriendly && lockedContact) {
    const nextLive = pickNextHostileDesignator(frame.contacts, frame.lock_designator, 1);
    alerts.push({
      id: "locked_friendly",
      severity: "warn",
      label: "Friendly Locked",
      detail: `${lockedContact.designator} is allied`,
      ...(nextLive && nextLive.designator.toLowerCase() !== lockedContact.designator.toLowerCase()
        ? {
            actionLabel: `Next Hostile (${nextLive.designator})`,
            actionCommands: [`LOCK ${nextLive.designator}`],
          }
        : {}),
    });
  } else if (lockedIsNeutral && lockedContact) {
    const nextLive = pickNextHostileDesignator(frame.contacts, frame.lock_designator, 1);
    alerts.push({
      id: "locked_neutral",
      severity: "warn",
      label: "Neutral Locked",
      detail: `${lockedContact.designator} is neutral`,
      ...(nextLive && nextLive.designator.toLowerCase() !== lockedContact.designator.toLowerCase()
        ? {
            actionLabel: `Next Hostile (${nextLive.designator})`,
            actionCommands: [`LOCK ${nextLive.designator}`],
          }
        : {}),
    });
  } else if (lockedContact && !lockedIsFriendly && !lockedIsNeutral) {
    const ageS = Math.max(lockedContact.age_s, Math.floor(lockedContact.age_ms / 1000));
    if (ageS >= 10) {
      alerts.push({
        id: "stale_lock",
        severity: "warn",
        label: "Stale Target Plot",
        detail: `${lockedContact.designator} (${ageS}s old): close the range for a fresh look`,
      });
    }
  }

  const critSections: string[] = [];
  for (const sec of frame.sections) {
    const cond = sec.condition.toLowerCase();
    const internalDamaged = sec.internals_max > 0 && sec.internals < sec.internals_max;
    const facetLow = sec.facets.some((f) => f.armor_max > 0 && f.armor / f.armor_max <= 0.25);
    if (cond === "destroyed" || cond === "crippled" || internalDamaged || facetLow) {
      critSections.push(sec.id.replace(/_/g, " "));
    }
  }
  if (critSections.length > 0) {
    alerts.push({
      id: "hull_critical",
      severity: "danger",
      label: "Hull Critical",
      detail: critSections.slice(0, 2).join(", "),
    });
  }

  const dryWeapons: string[] = [];
  const lowWeapons: string[] = [];
  for (const w of frame.weapons) {
    if (w.rounds_max === null || w.rounds_max <= 0) continue;
    if (w.rounds <= 0) {
      dryWeapons.push(w.id);
    } else if (w.rounds / w.rounds_max <= 0.2) {
      lowWeapons.push(w.id);
    }
  }
  if (dryWeapons.length > 0) {
    alerts.push({
      id: "ammo_empty",
      severity: "danger",
      label: "Ammo Dry",
      detail: dryWeapons.slice(0, 2).join(", "),
    });
  } else if (lowWeapons.length > 0) {
    alerts.push({
      id: "ammo_low",
      severity: "warn",
      label: "Low Ammo",
      detail: lowWeapons.slice(0, 2).join(", "),
    });
  }

  return alerts;
}

export interface GroundWeaponsReadiness {
  total: number;
  ready: number;
  cooling: number;
  dry: number;
  totalRounds: number | null;
  lowAmmo: boolean;
  nextReadyMs?: number;
  summary: string;
}

/**
 * Summarizes live ground-weapon readiness (`ready / total`), cycling/dry counts, shortest
 * reload countdown when all weapons are cycling, and total remaining ordnance rounds across
 * all mounted weapons in `arena.cockpit`.
 */
export function summarizeGroundWeaponsReadiness(
  weapons: readonly CockpitWeapon[],
): GroundWeaponsReadiness | null {
  if (weapons.length === 0) return null;
  let ready = 0;
  let cooling = 0;
  let dry = 0;
  let roundsSum = 0;
  let hasAmmoTracked = false;
  let lowAmmo = false;
  let minCycleMs: number | null = null;

  for (const w of weapons) {
    const isAmmoWeapon = w.rounds_max > 0;
    if (isAmmoWeapon) {
      hasAmmoTracked = true;
      roundsSum += Math.max(0, w.rounds);
      if (w.rounds <= 0) {
        dry += 1;
      } else if (w.rounds / w.rounds_max <= 0.25) {
        lowAmmo = true;
      }
    }
    if (w.ready && (!isAmmoWeapon || w.rounds > 0)) {
      ready += 1;
    } else if (w.ready_in_ms > 0 && (!isAmmoWeapon || w.rounds > 0)) {
      cooling += 1;
      if (minCycleMs === null || w.ready_in_ms < minCycleMs) {
        minCycleMs = w.ready_in_ms;
      }
    }
  }

  const parts: string[] = [`${ready}/${weapons.length} ready`];
  if (cooling > 0) parts.push(`${cooling} cycling`);
  if (ready === 0 && minCycleMs !== null) {
    parts.push(`next ${(minCycleMs / 1000).toFixed(1)}s`);
  }
  if (dry > 0) parts.push(`${dry} dry`);
  if (hasAmmoTracked) parts.push(`${roundsSum} rds`);

  return {
    total: weapons.length,
    ready,
    cooling,
    dry,
    totalRounds: hasAmmoTracked ? roundsSum : null,
    lowAmmo,
    ...(ready === 0 && minCycleMs !== null ? { nextReadyMs: minCycleMs } : {}),
    summary: parts.join(" · "),
  };
}

export interface GroundObjectiveTelemetry {
  label: string;
  rangeM: number;
  bearingDeg: number;
  onObjective: boolean;
  driveCommand: string;
  summary: string;
}

/**
 * Evaluates live range, compass bearing (`000°..359°`, 0°=North/+Y, 90°=East/+X), and
 * on-objective capture status from `arena.cockpit.objective` and the player's `cell`.
 */
export function evaluateObjectiveTelemetry(
  frame: CockpitFrame | null,
  cellCm = 1000,
): GroundObjectiveTelemetry | null {
  const obj = frame?.objective;
  if (!frame || !obj || !frame.cell) return null;
  const dx = obj.cell[0] - frame.cell[0];
  const dy = obj.cell[1] - frame.cell[1];
  const distCells = Math.hypot(dx, dy);
  const cellMeters = Math.max(1, cellCm / 100);
  const rangeM = Math.round(distCells * cellMeters);
  const bearingDeg =
    distCells > 0.01
      ? ((Math.round((Math.atan2(dx, dy) * 180) / Math.PI) % 360) + 360) % 360
      : Math.round(((frame.heading_deg % 360) + 360) % 360);
  // The server counts the square, not the circle (`HoldObjective::square_contains`, B-122).
  const onObjective = Math.max(Math.abs(dx), Math.abs(dy)) <= obj.radius_cells;
  const label = obj.letter ? `Obj ${obj.letter}` : "Objective";
  const driveCommand = obj.letter ? `DRIVE ${obj.letter}` : `DRIVE ${obj.cell[0]},${obj.cell[1]}`;
  const summary = onObjective
    ? `${label}: On Point`
    : `${label}: ${rangeM}m @ ${String(bearingDeg).padStart(3, "0")}°`;
  return {
    label,
    rangeM,
    bearingDeg,
    onObjective,
    driveCommand,
    summary,
  };
}

export interface SensorForceTally {
  allies: number;
  hostiles: number;
  unknown: number;
  total: number;
  summary: string;
}

/**
 * Counts live (non-wreck) contacts currently held on this platform's own sensors,
 * strictly observing the observer rule (aggregates `frame.contacts` alone).
 */
export function summarizeSensorForces(
  contacts: readonly CockpitContact[],
): SensorForceTally | null {
  let allies = 0;
  let hostiles = 0;
  let unknown = 0;
  for (const c of contacts) {
    if (c.reads_dead === true) continue;
    if (isFriendlyGroundContact(c)) {
      allies += 1;
    } else if (c.relation === "hostile") {
      hostiles += 1;
    } else {
      unknown += 1;
    }
  }
  const total = allies + hostiles + unknown;
  if (total === 0) return null;
  const parts: string[] = [];
  if (allies > 0) parts.push(`${allies} Ally`);
  if (hostiles > 0) parts.push(`${hostiles} Foe`);
  if (unknown > 0) parts.push(`${unknown} Unid`);
  return {
    allies,
    hostiles,
    unknown,
    total,
    summary: `Sensors: ${parts.join(" · ")}`,
  };
}

export type GroundStancePreset = "ambush" | "assault";

/**
 * Returns the ordered authoritative arena cockpit commands for a 1-click ground
 * tactical stance switch (`ambush` silences ECM/fire/drive; `assault` activates ECM + weapons free).
 */
export function buildGroundStancePresetCommands(
  preset: GroundStancePreset,
  opts?: { hasEcm?: boolean; canMove?: boolean },
): string[] {
  const hasEcm = opts?.hasEcm ?? true;
  const canMove = opts?.canMove ?? true;
  if (preset === "ambush") {
    const cmds: string[] = [];
    if (hasEcm) cmds.push("EMCON off");
    cmds.push("FIRE HOLD");
    if (canMove) cmds.push("SPEED 0 QUIET");
    return cmds;
  }
  const cmds: string[] = [];
  if (hasEcm) cmds.push("EMCON on");
  cmds.push("FIRE FREE");
  return cmds;
}

export interface GroundVolleyPlan {
  safeCommands: string[];
  allCommands: string[];
  safeCount: number;
  totalCount: number;
  wouldOverheat: boolean;
  label: string;
}

/**
 * Computes a thermally-safe coordinated volley of ready, loaded, in-range ground weapons
 * against the currently locked live target (`FIRE <weaponId>`), prioritizing highest hit odds
 * and respecting the reactor heat ceiling so a 1-click volley never accidentally overheats.
 */
export function evaluateGroundVolleyPlan(
  frame: CockpitFrame | null | undefined,
): GroundVolleyPlan | null {
  if (!frame || frame.wreck || frame.armed === false || !frame.lock_designator) {
    return null;
  }
  const contact = frame.contacts.find((c) => c.designator === frame.lock_designator) ?? null;
  if (
    contact &&
    (contact.reads_dead === true ||
      isFriendlyGroundContact(contact) ||
      isNeutralGroundContact(contact))
  ) {
    return null;
  }
  const rangeM = frame.lock_range_m ?? contact?.range_m ?? null;

  const eligible: { id: string; hitPct: number; heat: number }[] = [];
  for (const w of frame.weapons) {
    if (!w.ready) continue;
    const outOfAmmo = w.rounds_max > 0 && w.rounds <= 0;
    if (outOfAmmo) continue;
    const fit = evaluateWeaponFit(w, rangeM, frame.heat);
    if (fit.rangeFit === "out_of_range") continue;
    const oddsEntry = contact?.odds.find((o) => o.weapon === w.id);
    const hitPct = w.percent ?? oddsEntry?.percent ?? 0;
    eligible.push({ id: w.id, hitPct, heat: Math.max(0, w.heat_per_shot) });
  }
  if (eligible.length === 0) return null;

  eligible.sort((a, b) => b.hitPct - a.hitPct);
  const allCommands = eligible.map((e) => `FIRE ${e.id}`);

  const safeCommands: string[] = [];
  let runningHeat = frame.heat?.heat ?? 0;
  const maxHeat = frame.heat?.max ?? 0;
  const overheated = frame.heat?.overheated ?? false;
  for (const e of eligible) {
    if (e.heat <= 0 || maxHeat <= 0) {
      safeCommands.push(`FIRE ${e.id}`);
    } else if (!overheated && runningHeat + e.heat <= maxHeat) {
      runningHeat += e.heat;
      safeCommands.push(`FIRE ${e.id}`);
    }
  }
  if (safeCommands.length === 0) return null;

  const wouldOverheat = safeCommands.length < allCommands.length;
  const label = wouldOverheat
    ? `Safe Volley (${safeCommands.length}/${allCommands.length})`
    : `Volley (${safeCommands.length})`;

  return {
    safeCommands,
    allCommands,
    safeCount: safeCommands.length,
    totalCount: allCommands.length,
    wouldOverheat,
    label,
  };
}

export interface GroundStandingOrderBadge {
  label: string;
  holdFire: boolean;
  expiresSec: number;
}

/**
 * Formats an active detachment standing order (`arena.cockpit.order`) into a concise
 * tactical HUD pill (1:1 parity with Unity's StandingOrder display).
 */
export function summarizeStandingOrder(
  order: CockpitOrder | null | undefined,
): GroundStandingOrderBadge | null {
  if (!order || !order.objective) return null;
  const rawObj = order.objective.trim();
  if (!rawObj) return null;
  const objTitle = rawObj.charAt(0).toUpperCase() + rawObj.slice(1).toLowerCase();
  const dest = order.target
    ? ` ${order.target}`
    : order.to
      ? ` (${order.to[0]},${order.to[1]})`
      : "";
  const expiresSec = Math.max(0, Math.round(order.expires_in_ms / 1000));
  const parts: string[] = [`Order: ${objTitle}${dest}`];
  if (order.hold_fire) parts.push("Hold Fire");
  if (expiresSec > 0) parts.push(`${expiresSec}s`);
  return {
    label: parts.join(" · "),
    holdFire: order.hold_fire,
    expiresSec,
  };
}

export interface GroundCatchupSummary {
  awaySec: number;
  summary: string;
  wreck: boolean;
}

/**
 * Formats an authoritative `arena.cockpit.catchup` hull-reclaim digest into a concise
 * single-line banner summary (away duration, contact churn, changed hull sections,
 * and ordnance rounds expended while disconnected).
 */
export function summarizeCatchupReport(
  catchup: CockpitCatchup | null | undefined,
): GroundCatchupSummary | null {
  if (!catchup) return null;
  const awaySec = Math.max(0, Math.trunc(catchup.away_s));
  const parts: string[] = [`Reclaimed after ${awaySec}s away`];
  const newCount = catchup.contacts_new.length + Math.max(0, catchup.contacts_more);
  const lostCount = catchup.contacts_lost.length;
  if (newCount > 0 || lostCount > 0) {
    parts.push(`+${newCount}/-${lostCount} contacts`);
  }
  const secCount = catchup.sections.length + Math.max(0, catchup.sections_more);
  if (secCount > 0) {
    parts.push(`${secCount} section${secCount === 1 ? "" : "s"} changed`);
  }
  const roundsTotal = catchup.rounds_spent.reduce((acc, r) => acc + Math.max(0, r.rounds), 0);
  if (roundsTotal > 0) {
    parts.push(`${roundsTotal} rds spent`);
  }
  if (catchup.wreck) {
    parts.push("Hull wrecked");
  }
  return {
    awaySec,
    summary: parts.join(" · "),
    wreck: catchup.wreck,
  };
}

export interface OwnArmorAdvisory {
  overallPct: number;
  weakestFacet: string;
  weakestPct: number;
  critical: boolean;
  angleOffsetDeg: number | null;
  angleLabel: string | null;
  summary: string;
}

/**
 * Evaluates aggregate armor across hull/turret facets (`front`, `left`, `right`, `rear`, `top`),
 * identifies the weakest exposed facet, and recommends a ±60° armor-angling turn toward
 * the stronger flank when frontal armor is stripped (`<= 30%`) while a flank remains intact (`>= 50%`).
 */
export function evaluateOwnArmorAdvisory(
  sections: readonly CockpitFrame["sections"][number][] | null | undefined,
): OwnArmorAdvisory | null {
  if (!sections || sections.length === 0) return null;
  const totals = new Map<string, { cur: number; max: number }>();
  let allCur = 0;
  let allMax = 0;
  let internalDmg = false;

  for (const sec of sections) {
    if (sec.internals_max > 0 && sec.internals < sec.internals_max) {
      internalDmg = true;
    }
    for (const fac of sec.facets) {
      if (fac.armor_max <= 0) continue;
      const key = fac.id.trim().toLowerCase();
      const prev = totals.get(key) ?? { cur: 0, max: 0 };
      prev.cur += Math.max(0, fac.armor);
      prev.max += fac.armor_max;
      totals.set(key, prev);
      allCur += Math.max(0, fac.armor);
      allMax += fac.armor_max;
    }
  }
  if (allMax <= 0) return null;

  const overallPct = Math.max(0, Math.min(100, Math.round((allCur * 100) / allMax)));
  let weakestFacet = "front";
  let weakestPct = 101;
  const pctByFacet = new Map<string, number>();

  for (const [key, val] of totals.entries()) {
    const pct = Math.max(0, Math.min(100, Math.round((val.cur * 100) / val.max)));
    pctByFacet.set(key, pct);
    if (pct < weakestPct) {
      weakestPct = pct;
      weakestFacet = key;
    }
  }

  const frontPct = pctByFacet.get("front") ?? 100;
  const leftPct = pctByFacet.get("left") ?? 0;
  const rightPct = pctByFacet.get("right") ?? 0;
  let angleOffsetDeg: number | null = null;
  let angleLabel: string | null = null;
  if (frontPct <= 30 && (leftPct >= 50 || rightPct >= 50)) {
    if (leftPct >= rightPct) {
      angleOffsetDeg = 60;
      angleLabel = "Angle Left";
    } else {
      angleOffsetDeg = -60;
      angleLabel = "Angle Right";
    }
  }

  const critical = weakestPct <= 30 || internalDmg;
  const weakTitle = weakestFacet.charAt(0).toUpperCase() + weakestFacet.slice(1);
  const summary =
    weakestPct < 80 ? `Armor ${overallPct}% · Weak ${weakTitle} ${weakestPct}%` : `Armor ${overallPct}%`;

  return {
    overallPct,
    weakestFacet,
    weakestPct,
    critical,
    angleOffsetDeg,
    angleLabel,
    summary,
  };
}

export interface ClosestThreatAdvisory {
  designator: string;
  rangeM: number;
  bearingDeg: number;
  relativeDeg: number;
  rearOrFlank: boolean;
  dangerClose: boolean;
  label: string;
}

/**
 * Finds the closest live hostile contact on sensors and flags danger-close (`<= 150m`)
 * or rear/flank (`|relative_deg| >= 120°`) ambush threats for immediate 1-click lock.
 */
export function evaluateClosestThreatAdvisory(
  contacts: readonly CockpitContact[],
): ClosestThreatAdvisory | null {
  let nearest: CockpitContact | null = null;
  for (const c of contacts) {
    if (!c.designator || c.reads_dead === true) continue;
    if (isFriendlyGroundContact(c) || isNeutralGroundContact(c)) continue;
    if (nearest === null || c.range_m < nearest.range_m) {
      nearest = c;
    }
  }
  if (!nearest) return null;
  const bearingDeg = ((Math.round(nearest.bearing_deg) % 360) + 360) % 360;
  const relAbs = Math.abs(nearest.relative_deg);
  const rearOrFlank = relAbs >= 120;
  const dangerClose = nearest.range_m <= 150;
  const brgStr = String(bearingDeg).padStart(3, "0");
  const suffix = rearOrFlank ? " (Rear!)" : dangerClose ? " (Close!)" : "";
  const prefix = rearOrFlank || dangerClose ? "Threat" : "Nearest Foe";
  return {
    designator: nearest.designator,
    rangeM: nearest.range_m,
    bearingDeg,
    relativeDeg: nearest.relative_deg,
    rearOrFlank,
    dangerClose,
    label: `${prefix}: ${nearest.designator} ${nearest.range_m}m @ ${brgStr}°${suffix}`,
  };
}

export interface ExposedRearOpportunity {
  designator: string;
  rangeM: number;
  bestOdds: number;
  label: string;
}

/**
 * Identifies the best live hostile contact currently exposing its vulnerable rear armor
 * (`aspect === "rear"`), skipping the already-locked designator when provided so pilots
 * can immediately pivot onto an unengaged rear-shot opportunity.
 */
export function evaluateExposedRearOpportunity(
  contacts: readonly CockpitContact[],
  currentLockDesignator?: string | null,
): ExposedRearOpportunity | null {
  const curLock = (currentLockDesignator ?? "").trim().toUpperCase();
  let best: ExposedRearOpportunity | null = null;

  for (const c of contacts) {
    if (!c.designator || c.reads_dead === true) continue;
    if (isFriendlyGroundContact(c) || isNeutralGroundContact(c)) continue;
    if ((c.aspect || "").trim().toLowerCase() !== "rear") continue;
    if (curLock && c.designator.toUpperCase() === curLock) continue;
    const odds = peakContactOdds(c);
    if (
      best === null ||
      odds > best.bestOdds ||
      (odds === best.bestOdds && c.range_m < best.rangeM)
    ) {
      best = {
        designator: c.designator,
        rangeM: c.range_m,
        bestOdds: odds,
        label:
          odds > 0
            ? `Rear Exposed: ${c.designator} (${c.range_m}m · ${odds}%)`
            : `Rear Exposed: ${c.designator} (${c.range_m}m)`,
      };
    }
  }
  return best;
}

export interface PendingDetachmentOrder {
  from: string;
  objective: string;
  wilcoCommand: string | null;
  negativeCommand: string | null;
  label: string;
}

/**
 * Surfaces an unacknowledged detachment leader order (`my_order.response === null`)
 * with its server-projected WILCO / NEGATIVE reply commands for immediate top-of-cockpit ack.
 */
export function evaluatePendingDetachmentOrder(
  detachment: Detachment | null | undefined,
): PendingDetachmentOrder | null {
  if (!detachment?.my_order || detachment.my_order.response !== null) {
    return null;
  }
  const wilcoCommand = detachment.wilco_command ?? null;
  const negativeCommand = detachment.negative_command ?? null;
  if (!wilcoCommand && !negativeCommand) return null;
  const from = detachment.my_order.from.trim();
  const objective = detachment.my_order.objective.trim();
  return {
    from,
    objective,
    wilcoCommand,
    negativeCommand,
    label: `Pending Order (${from}): ${objective}`,
  };
}

/**
 * Formats a cycling weapon's remaining reload/recharge countdown (e.g. `"Cycling 2.4s"`),
 * or `null` when ready or no timer is active.
 */
export function formatWeaponCycleCountdown(
  weapon: Pick<CockpitWeapon, "ready" | "ready_in_ms"> | null | undefined,
): string | null {
  if (!weapon || weapon.ready || weapon.ready_in_ms <= 0) {
    return null;
  }
  return `Cycling ${(weapon.ready_in_ms / 1000).toFixed(1)}s`;
}

/**
 * Formats the match's Compact odds floor (`odds_floor_permille`, e.g. `350` -> `"Floor 35%"`)
 * so pilots can see the minimum lawful firing odds next to their weapons-free threshold.
 */
export function formatOddsFloorBadge(
  oddsFloorPermille: number | null | undefined,
): string | null {
  if (typeof oddsFloorPermille !== "number" || !Number.isFinite(oddsFloorPermille) || oddsFloorPermille <= 0) {
    return null;
  }
  const pct = Math.max(1, Math.min(100, Math.round(oddsFloorPermille / 10)));
  return `Floor ${pct}%`;
}

export interface UnscannedContactAdvisory {
  designator: string;
  rangeM: number;
  unclassified: boolean;
  label: string;
}

/**
 * Picks the highest-priority contact to close with for a look, prioritizing
 * unclassified contacts (`relation === "unknown"` or unknown class) first, then the
 * nearest live hostile without a held damage scan (`condition === null`). It is advice and not a
 * `SCAN`, which prints the reading already held and takes no new look (B-121).
 */
export function evaluateUnscannedContactAdvisory(
  contacts: readonly CockpitContact[],
): UnscannedContactAdvisory | null {
  let bestUnid: CockpitContact | null = null;
  let bestUnscanned: CockpitContact | null = null;

  for (const c of contacts) {
    if (!c.designator || c.reads_dead === true) continue;
    if (isFriendlyGroundContact(c) || isNeutralGroundContact(c)) continue;
    const cls = (c.class || "").trim().toLowerCase();
    const isUnid =
      c.relation === "unknown" || cls === "" || cls === "unknown" || cls === "unidentified";
    if (isUnid) {
      if (bestUnid === null || c.range_m < bestUnid.range_m) {
        bestUnid = c;
      }
    } else if (c.condition === null) {
      if (bestUnscanned === null || c.range_m < bestUnscanned.range_m) {
        bestUnscanned = c;
      }
    }
  }

  const pick = bestUnid ?? bestUnscanned;
  if (!pick) return null;
  const unclassified = bestUnid !== null;
  return {
    designator: pick.designator,
    rangeM: pick.range_m,
    unclassified,
    label: unclassified
      ? `Unid ${pick.designator} (${pick.range_m}m): close to identify`
      : `No reading on ${pick.designator} (${pick.range_m}m): close for a look`,
  };
}

export interface CrippledFinishOpportunity {
  designator: string;
  rangeM: number;
  criticalSections: number;
  bestOdds: number;
  label: string;
}

/**
 * Highlights the best wounded live hostile with red/destroyed scanned sections (`r` / `d` in
 * `condition.bands`), skipping the currently locked contact so pilots can pivot to finish off
 * crippled enemies and remove incoming firepower.
 */
export function evaluateCrippledFinishOpportunity(
  contacts: readonly CockpitContact[],
  currentLockDesignator?: string | null,
): CrippledFinishOpportunity | null {
  const curLock = (currentLockDesignator ?? "").trim().toUpperCase();
  let best: CrippledFinishOpportunity | null = null;

  for (const c of contacts) {
    if (!c.designator || c.reads_dead === true) continue;
    if (isFriendlyGroundContact(c) || isNeutralGroundContact(c)) continue;
    if (curLock && c.designator.toUpperCase() === curLock) continue;
    const bands = (c.condition?.bands ?? "").toLowerCase();
    if (!bands) continue;
    let critCount = 0;
    for (let i = 0; i < bands.length; i++) {
      const ch = bands[i];
      if (ch === "r" || ch === "d") critCount += 1;
    }
    if (critCount === 0) continue;
    const odds = peakContactOdds(c);
    if (
      best === null ||
      critCount > best.criticalSections ||
      (critCount === best.criticalSections && odds > best.bestOdds) ||
      (critCount === best.criticalSections && odds === best.bestOdds && c.range_m < best.rangeM)
    ) {
      best = {
        designator: c.designator,
        rangeM: c.range_m,
        criticalSections: critCount,
        bestOdds: odds,
        label:
          odds > 0
            ? `Finish Crippled: ${c.designator} (${c.range_m}m · ${odds}%)`
            : `Finish Crippled: ${c.designator} (${c.range_m}m)`,
      };
    }
  }
  return best;
}

export interface GroundScopeStatus {
  scope: "clear" | "unidentified" | "hostile";
  tone: "clear" | "warn" | "hostile";
  ecmActive: boolean;
  label: string;
}

/**
 * Classifies the platform's own sensor alert scope (`clear` | `unidentified` | `hostile`)
 * together with active ECM jammer state (`on` | `off` | `null`) into a compact status pill.
 */
export function evaluateGroundScopeStatus(
  scope: string | null | undefined,
  ecm: "on" | "off" | null | undefined,
  wreck = false,
  power?: string | null,
): GroundScopeStatus {
  const low = (scope ?? "clear").trim().toLowerCase();
  const normScope: GroundScopeStatus["scope"] =
    low === "hostile" ? "hostile" : low === "unidentified" ? "unidentified" : "clear";
  const tone: GroundScopeStatus["tone"] =
    normScope === "hostile" ? "hostile" : normScope === "unidentified" ? "warn" : "clear";
  const scopeLabel =
    normScope === "hostile"
      ? "Scope: Hostile"
      : normScope === "unidentified"
        ? "Scope: Unid"
        : "Scope: Clear";
  const ecmOffline = wreck || isGroundPowerNotOnline(power);
  const ecmActive = !ecmOffline && ecm === "on";
  const ecmSuffix = ecmOffline
    ? ""
    : ecm === "on"
      ? " · ECM Jamming"
      : ecm === "off"
        ? " · ECM Silent"
        : "";
  return {
    scope: normScope,
    tone,
    ecmActive,
    label: `${scopeLabel}${ecmSuffix}`,
  };
}

/**
 * Formats a contact's relative bearing (`-180..+180°` from own hull nose) into an immediate
 * tactical turret arc callout (`Ahead`, `Astern`, `Stbd 45°`, `Port 60°`).
 */
export function formatRelativeArcBadge(relativeDeg: number): string {
  if (!Number.isFinite(relativeDeg)) return "Ahead";
  const norm = ((((Math.round(relativeDeg) + 180) % 360) + 360) % 360) - 180;
  const abs = Math.abs(norm);
  if (abs <= 15) return "Ahead";
  if (abs >= 165) return "Astern";
  return norm > 0 ? `Stbd ${abs}°` : `Port ${abs}°`;
}

/** Formats the match's public mode (`skirmish` | `hold` | `range`) into a concise status pill. */
export function formatMatchModeBadge(mode: string | null | undefined): string | null {
  const clean = (mode ?? "").trim().toLowerCase();
  if (!clean) return null;
  if (clean === "range") return "Mode: Range";
  if (clean === "hold") return "Mode: Hold";
  if (clean === "skirmish") return "Mode: Skirmish";
  return `Mode: ${clean.charAt(0).toUpperCase()}${clean.slice(1)}`;
}

export interface ContactRowMeta {
  relationTone: "hostile" | "friendly" | "unknown" | "wreck";
  isRearExposed: boolean;
  isCrippled: boolean;
  isMoving: boolean;
}

/**
 * Classifies a cockpit contact row for visual relation tinting and micro-badges
 * (`Rear`, `Crit`, moving indicator) matching Unity's tactical overview conventions.
 */
export function classifyContactRowMeta(
  contact: CockpitContact | null | undefined,
): ContactRowMeta {
  if (!contact) {
    return { relationTone: "unknown", isRearExposed: false, isCrippled: false, isMoving: false };
  }
  if (contact.reads_dead === true) {
    return { relationTone: "wreck", isRearExposed: false, isCrippled: false, isMoving: false };
  }
  const relationTone: ContactRowMeta["relationTone"] =
    isFriendlyGroundContact(contact)
      ? "friendly"
      : contact.relation === "hostile"
        ? "hostile"
        : "unknown";
  const isRearExposed =
    relationTone === "hostile" && (contact.aspect || "").trim().toLowerCase() === "rear";
  const bands = (contact.condition?.bands ?? "").toLowerCase();
  const isCrippled = relationTone === "hostile" && (bands.includes("r") || bands.includes("d"));
  return {
    relationTone,
    isRearExposed,
    isCrippled,
    isMoving: contact.moving === true,
  };
}

export interface GroundMindStatus {
  romFallback: boolean;
  activeProfile: string | null;
  classWord: string;
  label: string;
}

/**
 * Summarizes the hull's sealed mind profile and class (strictly ignoring `next_switch_ms`
 * per cockpit contract), highlighting when the hull has dropped to ROM fallback (`off` or class `0`).
 */
export function evaluateGroundMindStatus(
  mind: CockpitMind | null | undefined,
): GroundMindStatus | null {
  if (!mind) return null;
  const cls = (mind.class || "0").trim();
  const romFallback = mind.off === true || cls === "0";
  const activeProfile =
    mind.active >= 0 && mind.active < mind.profiles.length
      ? (mind.profiles[mind.active] ?? null)
      : null;
  if (romFallback) {
    return {
      romFallback: true,
      activeProfile,
      classWord: cls,
      label: "Mind: ROM Fallback",
    };
  }
  return {
    romFallback: false,
    activeProfile,
    classWord: cls,
    label: activeProfile ? `Mind: ${activeProfile} (${cls})` : `Mind: Class ${cls}`,
  };
}

/**
 * Formats the onboard ship-sim drill leaderboard leader (`Leader: Kestrel (940 · 01:12)`),
 * or `null` when no leader record is present.
 */
export function formatShipSimLeaderBadge(
  shipSim: CockpitShipSim | null | undefined,
): string | null {
  const pilot = shipSim?.leader_pilot?.trim() ?? "";
  const score = shipSim?.leader_score ?? null;
  if (!pilot || score === null || !Number.isFinite(score) || score <= 0) return null;
  const elapsed = shipSim?.leader_elapsed_s ?? null;
  if (typeof elapsed === "number" && Number.isFinite(elapsed) && elapsed > 0) {
    const s = Math.floor(elapsed);
    const clock = `${String(Math.floor(s / 60)).padStart(2, "0")}:${String(s % 60).padStart(2, "0")}`;
    return `Leader: ${pilot} (${score} · ${clock})`;
  }
  return `Leader: ${pilot} (${score})`;
}

export interface SectionHealthSummary {
  intact: number;
  scarred: number;
  critical: number;
  destroyed: number;
  total: number;
  label: string;
}

/** Counts vehicle sections by structural integrity tier (`intact`, `scarred`, `critical`, `destroyed`). */
export function summarizeSectionHealthCounts(
  sections: readonly CockpitSection[] | null | undefined,
): SectionHealthSummary | null {
  if (!sections || sections.length === 0) return null;
  let intact = 0;
  let scarred = 0;
  let critical = 0;
  let destroyed = 0;

  for (const sec of sections) {
    const cond = (sec.condition || "").trim().toLowerCase();
    const pct = sec.internals_max > 0 ? Math.round((sec.internals * 100) / sec.internals_max) : 100;
    if (pct <= 0 || cond === "destroyed") {
      destroyed += 1;
    } else if (pct < 45 || cond === "crippled") {
      critical += 1;
    } else if (pct < 80 || cond === "scarred") {
      scarred += 1;
    } else {
      intact += 1;
    }
  }

  const parts = [`${intact}/${sections.length} Intact`];
  if (scarred > 0) parts.push(`${scarred} Scarred`);
  if (critical > 0) parts.push(`${critical} Crit`);
  if (destroyed > 0) parts.push(`${destroyed} Lost`);
  return {
    intact,
    scarred,
    critical,
    destroyed,
    total: sections.length,
    label: `Sections: ${parts.join(" · ")}`,
  };
}

export interface GroundMotorStatus {
  motorState: "active" | "arrived" | "no_route" | "settled" | null;
  motorGoal: string | null;
  motorLabel: string | null;
  canHold: boolean;
  canRelease: boolean;
  posture: "return" | "guard" | "hold" | null;
  postureLabel: string | null;
}

/**
 * Evaluates active ground autopilot drive status (`frame.motor`) and hull autonomous
 * posture (`frame.posture`) for cockpit HUD telemetry and 1-click hold/release controls.
 */
export function evaluateGroundMotorStatus(
  motor: CockpitMotor | null | undefined,
  posture: string | null | undefined,
): GroundMotorStatus | null {
  const goal = motor?.goal?.trim() ?? "";
  const rawOutcome = motor?.outcome?.trim().toLowerCase() ?? "";
  let motorState: GroundMotorStatus["motorState"] = null;
  let motorLabel: string | null = null;
  let canHold = false;
  let canRelease = false;

  if (goal.length > 0) {
    if (!rawOutcome) {
      motorState = "active";
      motorLabel = `Auto-Drive: ${goal}`;
      canHold = true;
      canRelease = true;
    } else if (rawOutcome === "arrived") {
      motorState = "arrived";
      motorLabel = `Arrived: ${goal}`;
    } else if (rawOutcome === "no_route") {
      motorState = "no_route";
      motorLabel = `No Route: ${goal}`;
      canRelease = true;
    } else {
      motorState = "settled";
      motorLabel = `Drive ${goal}: ${rawOutcome.replace(/_/g, " ")}`;
    }
  }

  const rawPosture = (posture ?? "").trim().toLowerCase();
  const normPosture: GroundMotorStatus["posture"] =
    rawPosture === "return" || rawPosture === "guard" || rawPosture === "hold"
      ? rawPosture
      : null;
  const postureLabel =
    normPosture === "return"
      ? "Posture: Return"
      : normPosture === "guard"
        ? "Posture: Guard"
        : normPosture === "hold"
          ? "Posture: Hold"
          : null;

  if (motorLabel === null && postureLabel === null) return null;
  return {
    motorState,
    motorGoal: goal.length > 0 ? goal : null,
    motorLabel,
    canHold,
    canRelease,
    posture: normPosture,
    postureLabel,
  };
}

/**
 * Builds the 2-step ground combat Evade Break macro: turn 180° opposite the locked
 * target bearing AND kick throttle to max forward speed so a stopped or slow hull
 * actually breaks contact instead of turning in place.
 */
export function buildGroundEvadeBreakCommands(
  targetBearingDeg: number,
  maxSpeedKph: number | null | undefined,
): [string, string] {
  const opp = (((Math.round(targetBearingDeg) + 180) % 360) + 360) % 360;
  const spd =
    typeof maxSpeedKph === "number" && Number.isFinite(maxSpeedKph) && maxSpeedKph > 0
      ? Math.round(maxSpeedKph)
      : 60;
  return [`HEADING ${opp} QUIET`, `SPEED ${spd} QUIET`];
}

export interface IncomingHullImpact {
  kind: "breach" | "disabled" | "hit";
  section: string | null;
  label: string;
}

/**
 * Extracts the highest-severity incoming own-hull impact notice from the latest
 * `arena.cockpit` frame (`section_lost` > `disabled` > `struck` / `struck_spent`)
 * so the Damage pane can flash immediate tactile hit/breach feedback.
 */
export function extractIncomingHullImpact(
  notices: readonly CockpitNotice[] | null | undefined,
): IncomingHullImpact | null {
  if (!notices || notices.length === 0) return null;
  let best: IncomingHullImpact | null = null;
  let bestRank = 0;

  const fmtSection = (raw: string | null | undefined): string | null => {
    const clean = (raw ?? "").trim().replace(/_/g, " ");
    if (!clean) return null;
    return clean
      .split(/\s+/)
      .map((w) => (w.length > 0 ? w.charAt(0).toUpperCase() + w.slice(1).toLowerCase() : ""))
      .join(" ");
  };

  for (const n of notices) {
    if (n.kind === "section_lost") {
      const sec = fmtSection(n.section);
      best = {
        kind: "breach",
        section: sec,
        label: sec ? `Breach: ${sec} Lost!` : "Section Breached!",
      };
      bestRank = 3;
    } else if (n.kind === "disabled" && bestRank < 2) {
      best = {
        kind: "disabled",
        section: null,
        label: "Drive Disabled!",
      };
      bestRank = 2;
    } else if ((n.kind === "struck" || n.kind === "struck_spent") && bestRank < 1) {
      const sec = fmtSection(n.section);
      best = {
        kind: "hit",
        section: sec,
        label: sec ? `Impact: ${sec} Struck` : "Hull Impact!",
      };
      bestRank = 1;
    }
  }
  return best;
}

export interface GroundForceBalance {
  ownSide: number;
  hostileSide: number;
  tone: "advantage" | "even" | "danger";
  label: string;
}

/**
 * Evaluates live visible combat force balance (`own + alive friends` vs `alive hostiles`)
 * strictly from the active `arena.cockpit` frame so pilots see immediately whether they
 * hold local numerical superiority or are outnumbered.
 */
export function evaluateGroundForceBalance(
  contacts: readonly CockpitContact[] | null | undefined,
  ownIsWreck: boolean,
): GroundForceBalance | null {
  if (!contacts || contacts.length === 0) return null;
  let allies = 0;
  let hostiles = 0;
  for (const c of contacts) {
    if (c.reads_dead === true) continue;
    const rel = (c.relation ?? "").toLowerCase();
    if (isFriendlyGroundContact(c)) {
      allies += 1;
    } else if (rel === "hostile" || (!c.friendly && !isNeutralGroundContact(c) && rel !== "unknown")) {
      hostiles += 1;
    }
  }
  if (hostiles === 0) return null;
  const ownSide = (ownIsWreck ? 0 : 1) + allies;
  if (ownSide > hostiles) {
    return { ownSide, hostileSide: hostiles, tone: "advantage", label: `Odds ${ownSide}v${hostiles} (Adv)` };
  }
  if (ownSide < hostiles) {
    return { ownSide, hostileSide: hostiles, tone: "danger", label: `Outnumbered ${ownSide}v${hostiles}` };
  }
  return { ownSide, hostileSide: hostiles, tone: "even", label: `Odds ${ownSide}v${hostiles}` };
}

/**
 * Formats a weapon's armed fire-control condition slot (`weapon.armed`) into a compact
 * pilot-facing badge (`Auto #1 >=60% · rear · keep 2 · <=350m`) matching Unity's fire readout.
 */
export function formatWeaponArmedSpec(
  armed: CockpitArming | null | undefined,
): string | null {
  if (!armed || armed.slot <= 0) return null;
  const head = armed.percent > 0 ? `Auto #${armed.slot} >=${armed.percent}%` : `Auto #${armed.slot}`;
  const parts: string[] = [head];
  const aspects = (armed.aspects ?? [])
    .map((a) => a.trim().toLowerCase())
    .filter((a) => a.length > 0);
  if (aspects.length > 0 && aspects.length < 4) {
    parts.push(aspects.join("/"));
  }
  if (armed.keeps > 0) {
    parts.push(`keep ${armed.keeps}`);
  }
  if (armed.min_range_m !== null && armed.max_range_m !== null) {
    parts.push(`${armed.min_range_m}-${armed.max_range_m}m`);
  } else if (armed.max_range_m !== null) {
    parts.push(`<=${armed.max_range_m}m`);
  } else if (armed.min_range_m !== null) {
    parts.push(`>=${armed.min_range_m}m`);
  }
  return parts.join(" · ");
}

/**
 * Formats a concise squad roster composition pill (`Squad 3 (1P/2AI) · Leader R1`)
 * strictly from the server-projected `frame.detachment` table.
 */
export function summarizeDetachmentRoster(
  detachment: CockpitFrame["detachment"],
): string | null {
  if (!detachment || detachment.slots.length === 0) return null;
  let players = 0;
  let npcs = 0;
  let bots = 0;
  let leaderCallsign: string | null = null;
  for (const s of detachment.slots) {
    if (s.controller === "player") players += 1;
    else if (s.controller === "npc") npcs += 1;
    else bots += 1;
    if (detachment.leader_slot !== null && s.slot === detachment.leader_slot) {
      leaderCallsign = s.callsign;
    }
  }
  const mix: string[] = [];
  if (players > 0) mix.push(`${players}P`);
  if (npcs > 0) mix.push(`${npcs}NPC`);
  if (bots > 0) mix.push(`${bots}AI`);
  const mixPart = mix.length > 0 ? ` (${mix.join("/")})` : "";
  const leaderPart = leaderCallsign ? ` · Leader ${leaderCallsign}` : "";
  return `Squad ${detachment.slots.length}${mixPart}${leaderPart}`;
}

export interface GroundCompassTick {
  label: string;
  deg: number;
  leftPct: number;
  cardinal: boolean;
}

export interface GroundCompassMarker {
  bearingDeg: number;
  deltaDeg: number;
  leftPct: number;
  clamped: boolean;
}

export interface GroundCompassTape {
  headingDeg: number;
  headingWord: string;
  ticks: GroundCompassTick[];
  lockedMarker: GroundCompassMarker | null;
  objectiveMarker: GroundCompassMarker | null;
}

const COMPASS_POINTS: ReadonlyArray<readonly [string, number, boolean]> = [
  ["N", 0, true],
  ["NE", 45, false],
  ["E", 90, true],
  ["SE", 135, false],
  ["S", 180, true],
  ["SW", 225, false],
  ["W", 270, true],
  ["NW", 315, false],
];

function shortestSignedDeg(targetDeg: number, headingDeg: number): number {
  return ((((targetDeg - headingDeg + 540) % 360) + 360) % 360) - 180;
}

/**
 * Projects a ±90° live tactical heading compass strip (`0..100%`) with 8 compass points
 * plus clamped bearing markers for the locked target and active capture objective.
 */
export function computeGroundCompassTape(
  headingDeg: number,
  lockedBearingDeg: number | null = null,
  objectiveBearingDeg: number | null = null,
): GroundCompassTape {
  const hdg = Number.isFinite(headingDeg) ? (((Math.round(headingDeg) % 360) + 360) % 360) : 0;
  const wordIdx = Math.round(hdg / 45) % 8;
  const headingWord = COMPASS_POINTS[wordIdx]?.[0] ?? "N";

  const ticks: GroundCompassTick[] = [];
  for (const [label, deg, cardinal] of COMPASS_POINTS) {
    const delta = shortestSignedDeg(deg, hdg);
    if (Math.abs(delta) <= 88) {
      ticks.push({
        label,
        deg,
        leftPct: Number((50 + (delta / 90) * 48).toFixed(1)),
        cardinal,
      });
    }
  }

  const projectMarker = (bearing: number | null): GroundCompassMarker | null => {
    if (bearing === null || !Number.isFinite(bearing)) return null;
    const normB = ((Math.round(bearing) % 360) + 360) % 360;
    const delta = Math.round(shortestSignedDeg(normB, hdg));
    const clamped = Math.abs(delta) > 85;
    const clampedDelta = Math.max(-85, Math.min(85, delta));
    return {
      bearingDeg: normB,
      deltaDeg: delta,
      leftPct: Number((50 + (clampedDelta / 90) * 48).toFixed(1)),
      clamped,
    };
  };

  return {
    headingDeg: hdg,
    headingWord,
    ticks,
    lockedMarker: projectMarker(lockedBearingDeg),
    objectiveMarker: projectMarker(objectiveBearingDeg),
  };
}

/** Computes aggregate own-hull internal structural integrity percentage (`0..100`) across all sections. */
export function computeOwnHullIntegrityPct(
  sections: readonly CockpitSection[] | null | undefined,
): number | null {
  if (!sections || sections.length === 0) return null;
  let cur = 0;
  let max = 0;
  for (const s of sections) {
    if (s.internals_max > 0) {
      cur += Math.max(0, s.internals);
      max += s.internals_max;
    }
  }
  if (max <= 0) return null;
  return Math.max(0, Math.min(100, Math.round((cur * 100) / max)));
}

export interface GroundWreckDebriefInput {
  matchId: number | null;
  mode?: string | null;
  kills: number;
  hits: number;
  misses: number;
  elapsedSec: number | null;
  heat?: { heat: number; max: number } | null;
}

/** Formats a shareable plain-text post-combat ground debrief line for 1-click clipboard copy. */
export function formatGroundWreckDebriefSummary(input: GroundWreckDebriefInput): string {
  const matchTag = input.matchId !== null && input.matchId > 0 ? `Match ${input.matchId}` : "Arena";
  const modeTag = input.mode && input.mode.trim() ? ` (${input.mode.trim()})` : "";
  const shots = Math.max(0, input.hits) + Math.max(0, input.misses);
  const accPart =
    shots > 0 ? `${input.hits}/${shots} (${Math.round((input.hits * 100) / shots)}%)` : "0/0";
  const parts = [`${matchTag} Debrief${modeTag}`, `Kills ${input.kills}`, `Hits ${accPart}`];
  if (input.elapsedSec !== null && Number.isFinite(input.elapsedSec) && input.elapsedSec >= 0) {
    const s = Math.floor(input.elapsedSec);
    const m = Math.floor(s / 60);
    const rem = s % 60;
    parts.push(`Time ${String(m).padStart(2, "0")}:${String(rem).padStart(2, "0")}`);
  }
  if (input.heat && input.heat.max > 0) {
    parts.push(`Heat ${input.heat.heat}/${input.heat.max}`);
  }
  return parts.join(" · ");
}

export interface GroundThrottleGauge {
  pct: number;
  gear: "immobile" | "stop" | "rev" | "cruise" | "flank";
  label: string;
}

/** Evaluates live vehicle throttle percentage and gear state for the ground cockpit speed gauge. */
export function evaluateGroundThrottleGauge(
  speedKph: number,
  maxSpeedKph: number,
  reverseKph: number,
  immobile: boolean,
  wreck = false,
  power?: string | null,
): GroundThrottleGauge {
  if (wreck) return { pct: 0, gear: "immobile", label: "Wrecked" };
  const pwrLow = (power ?? "").trim().toLowerCase();
  if (pwrLow === "starting") return { pct: 0, gear: "immobile", label: "Reactor Starting" };
  if (pwrLow === "off" || pwrLow === "offline") return { pct: 0, gear: "immobile", label: "Reactor Offline" };
  if (immobile) return { pct: 0, gear: "immobile", label: "Immobile" };
  const spd = Number.isFinite(speedKph) ? speedKph : 0;
  if (Math.abs(spd) < 0.5) return { pct: 0, gear: "stop", label: "Stopped" };
  if (spd < 0) {
    const revCap = Math.max(1, Math.abs(Number.isFinite(reverseKph) ? reverseKph : 18));
    const pct = Math.min(100, Math.max(1, Math.round((Math.abs(spd) * 100) / revCap)));
    return { pct, gear: "rev", label: `Reverse ${pct}%` };
  }
  const fwdCap = Math.max(1, Number.isFinite(maxSpeedKph) ? maxSpeedKph : 54);
  const pct = Math.min(100, Math.max(1, Math.round((spd * 100) / fwdCap)));
  if (pct >= 85) return { pct, gear: "flank", label: `Flank ${pct}%` };
  return { pct, gear: "cruise", label: `Cruise ${pct}%` };
}

export interface GroundVisorRangefinder {
  tone: "ready" | "warn" | "danger" | "standby";
  weaponLabel: string;
  rangefinderLabel: string;
}

/**
 * Evaluates compact live gunner visor weapon readiness & laser rangefinder telemetry
 * for the Web first-person cockpit picture (mirroring Unity's `ArenaGunnerOpticsReticle`).
 */
export function evaluateGroundVisorRangefinder(
  frame: CockpitFrame | null,
): GroundVisorRangefinder | null {
  if (!frame) return null;
  let weaponLabel: string;
  let tone: GroundVisorRangefinder["tone"] = "standby";

  const pwrLow = (frame.power ?? "").trim().toLowerCase();
  const powerCold = pwrLow === "off" || pwrLow === "offline";
  const powerStarting = pwrLow === "starting";
  const unarmedHull = frame.armed === false;
  const allWeaponsDry =
    frame.weapons.length > 0 &&
    frame.weapons.every((w) => w.rounds_max > 0 && w.rounds <= 0);
  const weaponsUnavailable = powerCold || powerStarting || unarmedHull || allWeaponsDry;
  if (frame.wreck) {
    return {
      tone: "danger",
      weaponLabel: "Hull Wrecked",
      rangefinderLabel: "Hull Wrecked · Optics Offline",
    };
  } else if (powerCold) {
    weaponLabel = "Reactor Cold";
    tone = "warn";
  } else if (powerStarting) {
    weaponLabel = "Reactor Starting";
    tone = "warn";
  } else if (unarmedHull) {
    weaponLabel = "Unarmed Hull";
    tone = "standby";
  } else if (frame.heat?.overheated) {
    weaponLabel = `Overheat ${frame.heat.heat}/${frame.heat.max}`;
    tone = "danger";
  } else if (allWeaponsDry) {
    const fallback = frame.weapons[0]!;
    const batteryPart = frame.weapons.length > 1 ? ` [0/${frame.weapons.length}]` : "";
    const ammoPart = fallback.rounds_max > 0 ? ` (${fallback.rounds}/${fallback.rounds_max})` : "";
    weaponLabel = `Empty · ${fallback.id}${ammoPart}${batteryPart}`;
    tone = "danger";
  } else if (frame.weapons_free === false) {
    weaponLabel = "Hold Fire";
    tone = "warn";
  } else if (frame.weapons.length > 0) {
    const fmtAmmo = (w: CockpitWeapon): string => {
      if (w.rounds_max <= 0) return "";
      const low = w.rounds > 0 && w.rounds <= Math.max(1, Math.floor(w.rounds_max / 5));
      return ` (${w.rounds}/${w.rounds_max}${low ? "!" : ""})`;
    };
    const readyList = frame.weapons.filter(
      (w) => w.ready && (w.rounds_max <= 0 || w.rounds > 0),
    );
    const readyCount = readyList.length;
    const batteryPart = frame.weapons.length > 1 ? ` [${readyCount}/${frame.weapons.length}]` : "";
    let readyWpn: CockpitWeapon | undefined;
    for (const w of readyList) {
      if (
        !readyWpn ||
        (w.percent !== null && (readyWpn.percent === null || w.percent > readyWpn.percent))
      ) {
        readyWpn = w;
      }
    }
    if (readyWpn) {
      weaponLabel = `Ready · ${readyWpn.id}${fmtAmmo(readyWpn)}${batteryPart}`;
      tone =
        readyWpn.rounds_max > 0 && readyWpn.rounds <= Math.max(1, Math.floor(readyWpn.rounds_max / 5))
          ? "warn"
          : "ready";
    } else {
      let soonestLoaded: CockpitWeapon | null = null;
      for (const w of frame.weapons) {
        const isDry = w.rounds_max > 0 && w.rounds <= 0;
        if (isDry || w.ready_in_ms <= 0) continue;
        if (soonestLoaded === null || w.ready_in_ms < soonestLoaded.ready_in_ms) {
          soonestLoaded = w;
        }
      }
      if (soonestLoaded !== null) {
        weaponLabel = `Cycle ${(soonestLoaded.ready_in_ms / 1000).toFixed(1)}s · ${soonestLoaded.id}${fmtAmmo(soonestLoaded)}${batteryPart}`;
        tone = "warn";
      } else {
        const fallback = frame.weapons[0]!;
        weaponLabel = `Empty · ${fallback.id}${fmtAmmo(fallback)}${batteryPart}`;
        tone = "danger";
      }
    }
  } else {
    weaponLabel = "Weapons Ready";
    tone = "ready";
  }

  let rangefinderLabel: string;
  if (frame.lock_designator) {
    const locked = frame.contacts.find((c) => c.designator === frame.lock_designator) ?? null;
    const rng = frame.lock_range_m ?? locked?.range_m ?? null;
    const parts = [`Lock ${frame.lock_designator}`];
    if (rng !== null && Number.isFinite(rng)) parts.push(`${Math.round(rng)}m`);
    if (locked?.reads_dead === true) {
      parts.push("Wreck · Tab Next");
      if (tone === "ready") tone = "warn";
    } else if (isFriendlyGroundContact(locked)) {
      parts.push("Friendly · Tab Next");
      if (tone === "ready") tone = "warn";
    } else if (isNeutralGroundContact(locked)) {
      parts.push("Neutral · Tab Next");
      if (tone === "ready") tone = "warn";
    } else {
      if (powerCold) {
        parts.push("Reactor Cold");
      } else if (powerStarting) {
        parts.push("Reactor Starting");
      } else if (unarmedHull) {
        parts.push("Unarmed");
      } else if (allWeaponsDry) {
        parts.push("No Ammo");
      } else {
        const dryIds = new Set(
          frame.weapons
            .filter((w) => w.rounds_max > 0 && w.rounds <= 0)
            .map((w) => w.id),
        );
        let bestOdds: number | null = null;
        if (locked?.odds && locked.odds.length > 0) {
          for (const o of locked.odds) {
            if (dryIds.has(o.weapon)) continue;
            if (bestOdds === null || o.percent > bestOdds) bestOdds = o.percent;
          }
        }
        if (bestOdds === null) {
          for (const w of frame.weapons) {
            if (w.rounds_max > 0 && w.rounds <= 0) continue;
            if (w.percent !== null && (bestOdds === null || w.percent > bestOdds)) bestOdds = w.percent;
          }
        }
        if (bestOdds !== null) parts.push(`Hit ${bestOdds}%`);
      }
      if (locked?.aspect) parts.push(locked.aspect);
      if (locked?.condition) {
        const chips = scanChips(locked, frame.scan_tables);
        const fatalSet = new Set((locked.fatal ?? []).map((f) => f.trim().toLowerCase()));
        const hasCriticalVital = chips.some(
          (c) => (c.band === "red" || c.band === "destroyed") && fatalSet.has((c.word ?? "").trim().toLowerCase()),
        );
        const bands = (locked.condition.bands ?? "").toLowerCase();
        if (!weaponsUnavailable && hasCriticalVital) {
          parts.push("Vital!");
        } else if (bands.includes("r") || bands.includes("d")) {
          parts.push("Crippled");
        } else if (bands.includes("y")) {
          parts.push("Scarred");
        }
      }
      if (locked?.moving) {
        parts.push("Moving");
      }
      const lockedAgeS = locked
        ? Math.max(
            Number.isFinite(locked.age_s) ? locked.age_s : 0,
            Number.isFinite(locked.age_ms) ? Math.floor(locked.age_ms / 1000) : 0,
          )
        : 0;
      if (locked && lockedAgeS >= 10) {
        parts.push(`Stale ${Math.round(lockedAgeS)}s`);
        if (tone === "ready") tone = "warn";
      }
      if (locked?.condition && Number.isFinite(locked.condition.age_ms) && locked.condition.age_ms >= 15_000) {
        parts.push(`Scan ${Math.floor(locked.condition.age_ms / 1000)}s!`);
        if (tone === "ready") tone = "warn";
      }
    }
    rangefinderLabel = parts.join(" · ");
  } else {
    const liveHostiles = frame.contacts.filter(
      (c) => !c.reads_dead && !isFriendlyGroundContact(c) && !isNeutralGroundContact(c),
    );
    if (liveHostiles.length > 0) {
      let nearest = liveHostiles[0]!;
      for (const h of liveHostiles) {
        if (h.range_m < nearest.range_m) nearest = h;
      }
      const clock = formatClockPosition(nearest.bearing_deg, frame.heading_deg);
      rangefinderLabel = `No Lock · ${liveHostiles.length} ${liveHostiles.length === 1 ? "Hostile" : "Hostiles"} · Near ${nearest.designator} ${Math.round(nearest.range_m)}m (${clock}) · Tab`;
    } else {
      rangefinderLabel = "No Lock · Tab to Acquire";
    }
  }

  return { tone, weaponLabel, rangefinderLabel };
}

export interface GroundVisorCombatFeedback {
  hitmarker: "none" | "hit" | "crit" | "kill" | "miss";
  incomingFlash: "none" | "struck" | "breach";
}

/**
 * Classifies the current frame's combat notices into screen-center hitmarker & perimeter
 * incoming-damage flash states for the Web first-person cockpit picture.
 */
export function extractGroundVisorCombatFeedback(
  notices: readonly Pick<CockpitNotice, "kind">[] | null | undefined,
): GroundVisorCombatFeedback {
  let hitmarker: GroundVisorCombatFeedback["hitmarker"] = "none";
  let incomingFlash: GroundVisorCombatFeedback["incomingFlash"] = "none";
  if (!notices || notices.length === 0) return { hitmarker, incomingFlash };

  for (const n of notices) {
    if (n.kind === "kill") {
      hitmarker = "kill";
    } else if (n.kind === "target_section_lost" && hitmarker !== "kill") {
      hitmarker = "crit";
    } else if (n.kind === "hit" && hitmarker !== "kill" && hitmarker !== "crit") {
      hitmarker = "hit";
    } else if (n.kind === "miss" && hitmarker === "none") {
      hitmarker = "miss";
    }

    if (n.kind === "destroyed" || n.kind === "section_lost") {
      incomingFlash = "breach";
    } else if ((n.kind === "struck" || n.kind === "struck_spent") && incomingFlash === "none") {
      incomingFlash = "struck";
    }
  }

  return { hitmarker, incomingFlash };
}

export interface LockedWeaponOddsItem {
  id: string;
  percent: number;
  ready: boolean;
  tone: "high" | "mid" | "low";
  outOfAmmo?: boolean;
  cooldownLabel?: string;
}

/**
 * Extracts per-weapon hit-odds chips against the currently locked target (combining
 * `contact.odds` and `weapon.percent`) for instant weapon selection inside the Target Dossier.
 */
export function summarizeLockedWeaponOdds(
  frame: CockpitFrame | null | undefined,
): LockedWeaponOddsItem[] {
  if (!frame || frame.armed === false || !frame.lock_designator || frame.weapons.length === 0) return [];
  const locked = frame.contacts.find((c) => c.designator === frame.lock_designator) ?? null;
  if (
    locked &&
    (locked.reads_dead === true ||
      isFriendlyGroundContact(locked) ||
      isNeutralGroundContact(locked))
  ) {
    return [];
  }
  const oddsByWpn = new Map<string, number>();
  if (locked?.odds) {
    for (const o of locked.odds) {
      if (Number.isFinite(o.percent)) oddsByWpn.set(o.weapon, o.percent);
    }
  }
  const out: LockedWeaponOddsItem[] = [];
  for (const w of frame.weapons) {
    const pct = oddsByWpn.get(w.id) ?? (w.percent !== null && Number.isFinite(w.percent) ? w.percent : null);
    if (pct === null || pct <= 0) continue;
    const tone: LockedWeaponOddsItem["tone"] = pct >= 65 ? "high" : pct >= 40 ? "mid" : "low";
    const outOfAmmo = w.rounds_max > 0 && w.rounds <= 0;
    const ready = w.ready && !outOfAmmo;
    const cooldownLabel = !outOfAmmo && !w.ready && w.ready_in_ms > 0
      ? `${(w.ready_in_ms / 1000).toFixed(1)}s`
      : undefined;
    out.push({
      id: w.id,
      percent: Math.round(pct),
      ready,
      tone,
      ...(outOfAmmo ? { outOfAmmo: true } : {}),
      ...(cooldownLabel ? { cooldownLabel } : {}),
    });
  }
  return out;
}

/**
 * Formats a contact's bearing relative to own hull heading as an intuitive 12-hour clock callout
 * (`12 o'clock` dead ahead, `3 o'clock` starboard, `6 o'clock` astern, `9 o'clock` port).
 */
export function formatClockPosition(bearingDeg: number, headingDeg: number): string {
  const delta = (((bearingDeg - headingDeg) % 360) + 360) % 360;
  const hour = Math.round(delta / 30) % 12;
  return `${hour === 0 ? 12 : hour} o'clock`;
}

export interface GroundVisorOwnVitals {
  hullPct: number | null;
  hullTone: "ok" | "warn" | "danger";
  weakFacetLabel: string | null;
  heatLabel: string | null;
  heatTone: "ok" | "warn" | "danger";
  ewLabel: string | null;
  ewTone: "ok" | "warn" | "danger";
  holdFire: boolean;
  rulesLabel: string | null;
  immobile?: boolean;
  blocked?: boolean;
  unidLabel?: string;
  orderLabel?: string;
  pendingDetOrder?: boolean;
  mindLabel?: string;
  mindRom?: boolean;
  motorLabel?: string;
  motorTone?: "ok" | "danger";
  postureLabel?: string;
  modeLabel?: string;
  powerLabel?: string;
  throttleLabel: string;
}

/**
 * Evaluates compact own-hull vitals (integrity %, weakest damaged armor facing, thermal load,
 * electronic warfare / receiver jamming state, fire posture / standing mind rules, and throttle gear)
 * for the Web first-person Gunner Visor corner strip so pilots stay heads-up during target tracking.
 */
export function evaluateGroundVisorOwnVitals(
  frame: CockpitFrame | null,
): GroundVisorOwnVitals | null {
  if (!frame) return null;
  if (frame.wreck) {
    const modeLow = (frame.mode ?? "").trim().toLowerCase();
    const modeLabel =
      modeLow === "hold"
        ? "Hold"
        : modeLow === "range"
          ? "Range"
          : undefined;
    return {
      hullPct: frame.sections.length > 0 ? 0 : null,
      hullTone: "danger",
      weakFacetLabel: null,
      heatLabel: null,
      heatTone: "ok",
      ewLabel: null,
      ewTone: "ok",
      holdFire: false,
      rulesLabel: null,
      ...(modeLabel ? { modeLabel } : {}),
      throttleLabel: "Wrecked",
    };
  }
  const hullPct = computeOwnHullIntegrityPct(frame.sections);
  const hullTone: GroundVisorOwnVitals["hullTone"] =
    frame.wreck || (hullPct !== null && hullPct <= 35)
      ? "danger"
      : hullPct !== null && hullPct <= 65
        ? "warn"
        : "ok";
  const armorAdv = evaluateOwnArmorAdvisory(frame.sections);
  const weakFacetLabel =
    armorAdv && armorAdv.weakestPct <= 50 && armorAdv.weakestFacet
      ? `Weak ${armorAdv.weakestFacet} ${armorAdv.weakestPct}%`
      : null;
  let heatLabel: string | null = null;
  let heatTone: GroundVisorOwnVitals["heatTone"] = "ok";
  if (frame.heat && frame.heat.max > 0) {
    heatLabel = `Heat ${frame.heat.heat}/${frame.heat.max}`;
    const frac = frame.heat.heat / frame.heat.max;
    heatTone = frame.heat.overheated || frac >= 0.85 ? "danger" : frac >= 0.6 ? "warn" : "ok";
  }
  const visorPowerNotOnline = isGroundPowerNotOnline(frame.power);
  const visorAllWeaponsDry =
    frame.weapons.length > 0 &&
    frame.weapons.every((w) => w.rounds_max > 0 && w.rounds <= 0);
  let ewLabel: string | null = null;
  let ewTone: GroundVisorOwnVitals["ewTone"] = "ok";
  if (frame.receiver && frame.receiver.reach_percent < 100) {
    ewLabel = `Jammed ${frame.receiver.reach_percent}%`;
    ewTone = frame.receiver.reach_percent < 50 ? "danger" : "warn";
  } else if (!visorPowerNotOnline && frame.ecm === "on") {
    ewLabel = "ECM On";
    ewTone = "ok";
  } else if (!visorPowerNotOnline && frame.ecm === "off") {
    ewLabel = "ECM Off";
    ewTone = "warn";
  }
  const holdFire =
    frame.weapons_free === false &&
    !visorPowerNotOnline &&
    frame.armed !== false &&
    frame.weapons.length > 0 &&
    !visorAllWeaponsDry;
  const ruleCount = Array.isArray(frame.rules) ? frame.rules.length : 0;
  const rulesLabel = ruleCount > 0 ? `${ruleCount} ${ruleCount === 1 ? "Rule" : "Rules"}` : null;
  const throttle = evaluateGroundThrottleGauge(
    frame.speed_kph,
    frame.max_speed_kph ?? 60,
    frame.reverse_kph ?? 20,
    frame.immobile,
    frame.wreck,
    frame.power,
  );
  const immobile = frame.immobile === true && !frame.wreck;
  const blocked = frame.blocked === true && !frame.wreck;
  const unidAdv = evaluateUnscannedContactAdvisory(frame.contacts);
  const unidLabel =
    unidAdv && unidAdv.unclassified
      ? `Unid ${unidAdv.designator} (${Math.round(unidAdv.rangeM)}m)`
      : undefined;
  const orderObj = frame.order?.objective?.trim() ?? "";
  const orderTgt = frame.order?.target?.trim() ?? "";
  const orderLabel =
    orderObj.length > 0 ? `Order: ${orderObj}${orderTgt.length > 0 ? ` ${orderTgt}` : ""}` : undefined;
  const det = frame.detachment;
  const pendingDetOrder =
    det !== null &&
    det !== undefined &&
    det.my_order !== null &&
    det.my_order.response === null &&
    (Boolean(det.wilco_command) || Boolean(det.negative_command));
  const mindStatus = evaluateGroundMindStatus(frame.mind);
  const mindLabel = mindStatus
    ? mindStatus.romFallback
      ? "Mind: ROM"
      : mindStatus.activeProfile
        ? `Mind: ${mindStatus.activeProfile}`
        : undefined
    : undefined;
  const mindRom = mindStatus?.romFallback === true;
  const motorStatus = evaluateGroundMotorStatus(frame.motor, frame.posture);
  const motorLabel =
    motorStatus &&
    (motorStatus.motorState === "no_route" ||
      (motorStatus.motorState === "active" && !frame.immobile && !visorPowerNotOnline))
      ? (motorStatus.motorLabel ?? undefined)
      : undefined;
  const motorTone: "ok" | "danger" | undefined =
    motorLabel !== undefined
      ? motorStatus?.motorState === "no_route"
        ? "danger"
        : "ok"
      : undefined;
  const postureLabel =
    motorStatus && (motorStatus.posture === "hold" || motorStatus.posture === "guard")
      ? (motorStatus.postureLabel ?? undefined)
      : undefined;
  const modeLow = (frame.mode ?? "").trim().toLowerCase();
  const modeLabel =
    modeLow === "hold"
      ? "Hold"
      : modeLow === "range"
        ? "Range"
        : undefined;
  const pwrLow = ((frame.power as string | undefined) ?? "").trim().toLowerCase();
  const powerLabel = !frame.wreck
    ? pwrLow === "off" || pwrLow === "offline"
      ? "Reactor Cold [z]"
      : pwrLow === "starting"
        ? "Reactor Starting"
        : undefined
    : undefined;
  return {
    hullPct,
    hullTone,
    weakFacetLabel,
    heatLabel,
    heatTone,
    ewLabel,
    ewTone,
    holdFire,
    rulesLabel,
    ...(powerLabel ? { powerLabel } : {}),
    ...(immobile ? { immobile: true } : {}),
    ...(blocked ? { blocked: true } : {}),
    ...(unidLabel ? { unidLabel } : {}),
    ...(orderLabel ? { orderLabel } : {}),
    ...(pendingDetOrder ? { pendingDetOrder: true } : {}),
    ...(mindLabel ? { mindLabel } : {}),
    ...(mindRom ? { mindRom: true } : {}),
    ...(motorLabel ? { motorLabel, motorTone } : {}),
    ...(postureLabel ? { postureLabel } : {}),
    ...(modeLabel ? { modeLabel } : {}),
    throttleLabel: throttle.label,
  };
}

export interface GroundVisorObjectiveBadge {
  onObjective: boolean;
  label: string;
}

/**
 * Formats a compact live Hold/Objective range + clock-face bearing badge for the Web
 * first-person Gunner Visor when an active ground objective is present.
 */
export function evaluateGroundVisorObjective(
  frame: CockpitFrame | null,
  cellCm = 1000,
): GroundVisorObjectiveBadge | null {
  const tel = evaluateObjectiveTelemetry(frame, cellCm);
  if (!tel || !frame) return null;
  if (tel.onObjective) {
    return { onObjective: true, label: `${tel.label} · On Point` };
  }
  const clock = formatClockPosition(tel.bearingDeg, frame.heading_deg);
  return { onObjective: false, label: `${tel.label} · ${tel.rangeM}m · ${clock}` };
}

export interface GroundVisorArmorQuad {
  code: "F" | "L" | "R" | "A";
  pct: number;
  tone: "ok" | "warn" | "danger";
}

/**
 * Aggregates own armor facets across all sections into a compact 4-quadrant (`F`/`L`/`R`/`A`)
 * directional armor strip for the Web first-person Gunner Visor (parity with Unity's 4-quadrant HUD).
 */
export function evaluateGroundVisorArmorQuads(
  sections: readonly CockpitSection[],
  wrecked = false,
): GroundVisorArmorQuad[] {
  const buckets: Record<"F" | "L" | "R" | "A", { cur: number; max: number }> = {
    F: { cur: 0, max: 0 },
    L: { cur: 0, max: 0 },
    R: { cur: 0, max: 0 },
    A: { cur: 0, max: 0 },
  };
  for (const sec of sections) {
    const secDestroyed =
      wrecked || (sec.condition ?? "").trim().toLowerCase() === "destroyed";
    for (const f of sec.facets) {
      if (f.armor_max <= 0) continue;
      const id = f.id.toLowerCase();
      let key: "F" | "L" | "R" | "A" | null = null;
      if (id.includes("front") || id.includes("fore") || id.includes("bow")) key = "F";
      else if (id.includes("left") || id.includes("port")) key = "L";
      else if (id.includes("right") || id.includes("stbd") || id.includes("starboard")) key = "R";
      else if (id.includes("rear") || id.includes("back") || id.includes("aft")) key = "A";
      if (!key) continue;
      if (!secDestroyed) {
        buckets[key].cur += Math.max(0, f.armor);
      }
      buckets[key].max += f.armor_max;
    }
  }
  const out: GroundVisorArmorQuad[] = [];
  for (const code of ["F", "L", "R", "A"] as const) {
    const b = buckets[code];
    if (b.max <= 0) continue;
    const pct = Math.max(0, Math.min(100, Math.round((b.cur / b.max) * 100)));
    const tone: GroundVisorArmorQuad["tone"] = pct >= 70 ? "ok" : pct >= 35 ? "warn" : "danger";
    out.push({ code, pct, tone });
  }
  return out;
}

/**
 * Computes the lawful minimum standing auto-fire odds percentage enforced by a match's Compact
 * floor (`odds_floor_permille`, rounded up to the next integer percent). Returns `0` when no
 * floor is active.
 */
export function computeCompactOddsFloorPct(
  oddsFloorPermille: number | null | undefined,
): number {
  if (oddsFloorPermille == null || !Number.isFinite(oddsFloorPermille) || oddsFloorPermille <= 0) {
    return 0;
  }
  return Math.max(0, Math.min(100, Math.ceil(oddsFloorPermille / 10)));
}

/**
 * Returns true when a ground hull's reactor power is explicitly offline or still starting up
 * (`"off"`, `"offline"`, or `"starting"`). Omitted/unknown power strings (`"?"`, `""`) return
 * false so minimal fixtures without power telemetry remain functional.
 */
export function isGroundPowerNotOnline(power: string | null | undefined): boolean {
  const norm = (power ?? "").trim().toLowerCase();
  return norm === "off" || norm === "offline" || norm === "starting";
}
