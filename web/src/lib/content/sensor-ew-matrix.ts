// Pure DOM-free Doc 16 §9 Sensor Sight, Jamming Pod & Burn-Through Filter
// Counter-Detection Matrix Analyzer (Content Studio PR 53).
import type { JsonValue } from "../proto";

export type SensorEwRole = "sight" | "jammer" | "filter";

export const MAX_SENSOR_RANGE_CELLS = 1_024;
export const MAX_SENSOR_ATTENUATION = 100;
export const MAX_SENSOR_CLASSIFY_MS = 600_000;
export const MAX_SENSOR_SHARE_CELLS = 256;
export const MAX_SENSOR_SIGNATURE_PERMILLE = 1_000;
export const MAX_JAM_RADIUS_CELLS = 256;

export type SensorEwFindingCode =
  | "STOPPED_EXCEEDS_MOVING"
  | "SHARE_EXCEEDS_RANGE"
  | "ZERO_ATTENUATION_SIGHT"
  | "JAMMER_SIG_TOO_WEAK"
  | "JAMMER_RADIUS_ZERO"
  | "OVER_RECOVERY_FILTER"
  | "NON_POSITIVE_RECOVERY"
  | "RANGE_OUT_OF_BOUNDS"
  | "ATTENUATION_OUT_OF_BOUNDS"
  | "CLASSIFY_OUT_OF_BOUNDS"
  | "SHARE_OUT_OF_BOUNDS"
  | "DUPLICATE_SIGNATURE_CLASS"
  | "SIGNATURE_OVER_1000"
  | "JAMMER_OUT_OF_BOUNDS"
  | "FILTER_OUT_OF_BOUNDS";

export interface SensorEwFinding {
  code: SensorEwFindingCode;
  severity: "error" | "warn";
  message: string;
}

export interface CounterDetectionScenario {
  id: string;
  label: string;
  rangeM: number;
  lightWoodsPierced: boolean;
}

export interface SensorEwMatrixReport {
  label: string;
  role: SensorEwRole;
  clearRangeM: number;
  jammedOnePodRangeM: number;
  burnThroughOnePodRangeM: number;
  burnThroughTwoPodsRangeM: number;
  piercesLightWoodsClear: boolean;
  piercesHeavyWoodsClear: boolean;
  restoresLightWoodsUnderJamming: boolean;
  scenarios: CounterDetectionScenario[];
  findings: SensorEwFinding[];
  errorCount: number;
  warnCount: number;
}

const REF_SIGHT_CLEAR_GROUND_M = 540; // Mk1 visual sight 600 m * 0.90 ground
const REF_SIGHT_ATTENUATION = 40;
const REF_JAM_ATTENUATION = 25;
const REF_JAM_SIG_PERMILLE = 150;
const REF_FILTER_ATTENUATION = 25;
const REF_FILTER_SIG_PERMILLE = 75;
const LIGHT_WOODS_OPACITY = 25;
const HEAVY_WOODS_OPACITY = 60;

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

/** Exact attenuation budget after jamming & ECCM recovery (`crates/tacsim/src/arena/perception.rs:541-558`). */
function jammedAttenuationBudget(
  sightAtten: number,
  totalJamCost: number,
  filterAttenRec: number,
): number {
  const effectiveCost = Math.max(0, totalJamCost - Math.max(0, filterAttenRec));
  return Math.max(0, sightAtten - effectiveCost);
}

/**
 * Analyze a `sensor` entry definition (`def`) using Doc 16 §9 attenuation and
 * jamming / burn-through arithmetic.
 */
export function analyzeSensorEwMatrix(
  def: JsonValue | null,
): SensorEwMatrixReport {
  const d = asRecord(def);
  const label = String(d.label ?? "Sensor");
  const hasJamming = Boolean(d.jamming && typeof d.jamming === "object");
  const hasEmission = Boolean(d.emission && typeof d.emission === "object");
  const role: SensorEwRole = hasJamming
    ? "jammer"
    : hasEmission
      ? "filter"
      : "sight";

  const findings: SensorEwFinding[] = [];
  const scenarios: CounterDetectionScenario[] = [];

  let clearRangeM = 0;
  let jammedOnePodRangeM = 0;
  let burnThroughOnePodRangeM = 0;
  let burnThroughTwoPodsRangeM = 0;
  let piercesLightWoodsClear = false;
  let piercesHeavyWoodsClear = false;
  let restoresLightWoodsUnderJamming = false;

  if (role === "jammer") {
    const jam = asRecord(d.jamming);
    const radiusCells = Number(jam.radius_cells ?? 0);
    const attenCost = Number(jam.attenuation_cost ?? 25);
    const sigPm = Number(jam.signature_permille ?? 150);

    if (radiusCells <= 0) {
      findings.push({
        code: "JAMMER_RADIUS_ZERO",
        severity: "error",
        message: "Jamming bubble radius_cells must be positive.",
      });
    } else if (radiusCells > MAX_JAM_RADIUS_CELLS) {
      findings.push({
        code: "JAMMER_OUT_OF_BOUNDS",
        severity: "error",
        message: `Jamming bubble radius_cells (${radiusCells}) exceeds canonical ceiling (${MAX_JAM_RADIUS_CELLS}).`,
      });
    }
    if (attenCost < 0 || attenCost > MAX_SENSOR_ATTENUATION) {
      findings.push({
        code: "JAMMER_OUT_OF_BOUNDS",
        severity: "error",
        message: `Jamming attenuation_cost (${attenCost}) must be within 0..${MAX_SENSOR_ATTENUATION}.`,
      });
    }
    if (sigPm < 0 || sigPm > MAX_SENSOR_SIGNATURE_PERMILLE) {
      findings.push({
        code: "JAMMER_OUT_OF_BOUNDS",
        severity: "error",
        message: `Jamming signature_permille (${sigPm}) must be within 0..${MAX_SENSOR_SIGNATURE_PERMILLE}.`,
      });
    } else if (sigPm > 750) {
      findings.push({
        code: "JAMMER_SIG_TOO_WEAK",
        severity: "warn",
        message: `Jamming signature factor (${sigPm} permille) barely reduces hostile sight reach.`,
      });
    }
    const clampedAttenCost = Math.max(0, Math.min(MAX_SENSOR_ATTENUATION, attenCost));
    const clampedSigPm = Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, sigPm));

    clearRangeM = REF_SIGHT_CLEAR_GROUND_M;
    jammedOnePodRangeM = Math.floor((clearRangeM * clampedSigPm) / 1000);
    burnThroughOnePodRangeM = Math.floor(
      (clearRangeM * Math.min(1000, clampedSigPm + REF_FILTER_SIG_PERMILLE)) / 1000,
    );
    const twoPodPm = Math.floor((clampedSigPm * clampedSigPm) / 1000);
    burnThroughTwoPodsRangeM = Math.floor(
      (clearRangeM * Math.min(1000, twoPodPm + REF_FILTER_SIG_PERMILLE)) / 1000,
    );
    const jam1Budget = jammedAttenuationBudget(REF_SIGHT_ATTENUATION, clampedAttenCost, 0);
    const jam1FilterBudget = jammedAttenuationBudget(REF_SIGHT_ATTENUATION, clampedAttenCost, REF_FILTER_ATTENUATION);
    const jam2FilterBudget = jammedAttenuationBudget(REF_SIGHT_ATTENUATION, clampedAttenCost * 2, REF_FILTER_ATTENUATION);
    piercesLightWoodsClear = true;
    piercesHeavyWoodsClear = false;
    restoresLightWoodsUnderJamming = jam1FilterBudget >= LIGHT_WOODS_OPACITY;

    scenarios.push(
      {
        id: "clear",
        label: "Baseline Mk1 Sight",
        rangeM: clearRangeM,
        lightWoodsPierced: true,
      },
      {
        id: "jam1",
        label: "Inside 1x Jamming Bubble",
        rangeM: jammedOnePodRangeM,
        lightWoodsPierced: jam1Budget >= LIGHT_WOODS_OPACITY,
      },
      {
        id: "jam1_filter",
        label: "1x Bubble vs Mk1 Filter",
        rangeM: burnThroughOnePodRangeM,
        lightWoodsPierced: restoresLightWoodsUnderJamming,
      },
      {
        id: "jam2_filter",
        label: "2x Stacked Bubbles vs Filter",
        rangeM: burnThroughTwoPodsRangeM,
        lightWoodsPierced: jam2FilterBudget >= LIGHT_WOODS_OPACITY,
      },
    );
  } else if (role === "filter") {
    const em = asRecord(d.emission);
    const attenRec = Number(em.attenuation_recovery ?? 0);
    const sigRecPm = Number(em.signature_recovery_permille ?? 0);

    if (attenRec <= 0 && sigRecPm <= 0) {
      findings.push({
        code: "NON_POSITIVE_RECOVERY",
        severity: "error",
        message: "Counter-filter must recover positive attenuation or signature permille.",
      });
    }
    if (attenRec < 0 || attenRec > MAX_SENSOR_ATTENUATION) {
      findings.push({
        code: "FILTER_OUT_OF_BOUNDS",
        severity: "error",
        message: `Counter-filter attenuation_recovery (${attenRec}) must be within 0..${MAX_SENSOR_ATTENUATION}.`,
      });
    }
    if (sigRecPm < 0 || sigRecPm > MAX_SENSOR_SIGNATURE_PERMILLE) {
      findings.push({
        code: "FILTER_OUT_OF_BOUNDS",
        severity: "error",
        message: `Counter-filter signature_recovery_permille (${sigRecPm}) must be within 0..${MAX_SENSOR_SIGNATURE_PERMILLE}.`,
      });
    } else if (sigRecPm >= 850) {
      findings.push({
        code: "OVER_RECOVERY_FILTER",
        severity: "warn",
        message: `Signature recovery (${sigRecPm} permille) completely negates a standard jamming pod; Doc 16 requires partial recovery.`,
      });
    }

    clearRangeM = REF_SIGHT_CLEAR_GROUND_M;
    jammedOnePodRangeM = Math.floor((clearRangeM * REF_JAM_SIG_PERMILLE) / 1000);
    burnThroughOnePodRangeM = Math.floor(
      (clearRangeM * Math.min(1000, REF_JAM_SIG_PERMILLE + Math.max(0, sigRecPm))) /
        1000,
    );
    const twoPodPm = Math.floor((REF_JAM_SIG_PERMILLE * REF_JAM_SIG_PERMILLE) / 1000);
    burnThroughTwoPodsRangeM = Math.floor(
      (clearRangeM * Math.min(1000, twoPodPm + Math.max(0, sigRecPm))) / 1000,
    );
    const jam1RecBudget = jammedAttenuationBudget(REF_SIGHT_ATTENUATION, REF_JAM_ATTENUATION, attenRec);
    const jam2RecBudget = jammedAttenuationBudget(REF_SIGHT_ATTENUATION, REF_JAM_ATTENUATION * 2, attenRec);
    piercesLightWoodsClear = true;
    piercesHeavyWoodsClear = false;
    restoresLightWoodsUnderJamming = jam1RecBudget >= LIGHT_WOODS_OPACITY;

    scenarios.push(
      {
        id: "jam1_raw",
        label: "Unfiltered in 1x Bubble",
        rangeM: jammedOnePodRangeM,
        lightWoodsPierced: false,
      },
      {
        id: "jam1_rec",
        label: "Burn-Through 1x Bubble",
        rangeM: burnThroughOnePodRangeM,
        lightWoodsPierced: restoresLightWoodsUnderJamming,
      },
      {
        id: "jam2_rec",
        label: "Burn-Through 2x Bubbles",
        rangeM: burnThroughTwoPodsRangeM,
        lightWoodsPierced: jam2RecBudget >= LIGHT_WOODS_OPACITY,
      },
    );
  } else {
    const rawMaxCells = Number(d.max_range_cells ?? 60);
    const maxCells = Math.max(1, rawMaxCells);
    const maxAtten = Number(d.max_attenuation ?? 0);
    const classifyMs = Number(d.classify_after_ms ?? 0);
    const shareCells = Number(d.share_range_cells ?? 0);
    const sigRows = Array.isArray(d.signature) ? d.signature : [];

    if (rawMaxCells < 1 || rawMaxCells > MAX_SENSOR_RANGE_CELLS) {
      findings.push({
        code: "RANGE_OUT_OF_BOUNDS",
        severity: "error",
        message: `max_range_cells (${rawMaxCells}) must be within 1..${MAX_SENSOR_RANGE_CELLS}.`,
      });
    }
    if (maxAtten < 0 || maxAtten > MAX_SENSOR_ATTENUATION) {
      findings.push({
        code: "ATTENUATION_OUT_OF_BOUNDS",
        severity: "error",
        message: `max_attenuation (${maxAtten}) must be within 0..${MAX_SENSOR_ATTENUATION}.`,
      });
    } else if (maxAtten === 0) {
      findings.push({
        code: "ZERO_ATTENUATION_SIGHT",
        severity: "warn",
        message: "Sight max_attenuation is 0; any light cover immediately blocks detection.",
      });
    }
    if (classifyMs < 0 || classifyMs > MAX_SENSOR_CLASSIFY_MS) {
      findings.push({
        code: "CLASSIFY_OUT_OF_BOUNDS",
        severity: "error",
        message: `classify_after_ms (${classifyMs}) must be within 0..${MAX_SENSOR_CLASSIFY_MS}.`,
      });
    }
    if (shareCells < 0 || shareCells > MAX_SENSOR_SHARE_CELLS) {
      findings.push({
        code: "SHARE_OUT_OF_BOUNDS",
        severity: "error",
        message: `share_range_cells (${shareCells}) must be within 0..${MAX_SENSOR_SHARE_CELLS}.`,
      });
    } else if (shareCells > maxCells) {
      findings.push({
        code: "SHARE_EXCEEDS_RANGE",
        severity: "warn",
        message: `Contact share radius (${shareCells} cells) exceeds sensor max range (${maxCells} cells).`,
      });
    }

    let groundStoppedPm = 900;
    const seenClasses = new Set<string>();
    for (const rawRow of sigRows) {
      const row = asRecord(rawRow);
      const cls = String(row.class ?? "");
      const mov = Number(row.moving_permille ?? 1000);
      const stp = Number(row.stopped_permille ?? 1000);
      if (cls) {
        if (seenClasses.has(cls)) {
          findings.push({
            code: "DUPLICATE_SIGNATURE_CLASS",
            severity: "error",
            message: `Signature table names terrain class "${cls}" more than once.`,
          });
        } else {
          seenClasses.add(cls);
        }
      }
      if (mov < 0 || mov > MAX_SENSOR_SIGNATURE_PERMILLE || stp < 0 || stp > MAX_SENSOR_SIGNATURE_PERMILLE) {
        findings.push({
          code: "SIGNATURE_OVER_1000",
          severity: "error",
          message: `Terrain "${cls}" signature factors (${mov}/${stp}) must stay within 0..${MAX_SENSOR_SIGNATURE_PERMILLE}.`,
        });
      }
      if (cls === "ground") groundStoppedPm = Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Math.max(0, stp));
      if (stp > mov) {
        findings.push({
          code: "STOPPED_EXCEEDS_MOVING",
          severity: "warn",
          message: `Terrain "${cls}" stopped signature (${stp}) exceeds moving signature (${mov}).`,
        });
      }
    }

    const maxRangeM = maxCells * 10;
    clearRangeM = Math.floor((maxRangeM * groundStoppedPm) / 1000);
    jammedOnePodRangeM = Math.floor((clearRangeM * REF_JAM_SIG_PERMILLE) / 1000);
    burnThroughOnePodRangeM = Math.floor(
      (clearRangeM * Math.min(1000, REF_JAM_SIG_PERMILLE + REF_FILTER_SIG_PERMILLE)) /
        1000,
    );
    const twoPodPm = Math.floor((REF_JAM_SIG_PERMILLE * REF_JAM_SIG_PERMILLE) / 1000);
    burnThroughTwoPodsRangeM = Math.floor(
      (clearRangeM * Math.min(1000, twoPodPm + REF_FILTER_SIG_PERMILLE)) / 1000,
    );

    const sightJam1Budget = jammedAttenuationBudget(maxAtten, REF_JAM_ATTENUATION, 0);
    const sightJam1FilterBudget = jammedAttenuationBudget(maxAtten, REF_JAM_ATTENUATION, REF_FILTER_ATTENUATION);
    const sightJam2FilterBudget = jammedAttenuationBudget(maxAtten, REF_JAM_ATTENUATION * 2, REF_FILTER_ATTENUATION);
    piercesLightWoodsClear = maxAtten >= LIGHT_WOODS_OPACITY;
    piercesHeavyWoodsClear = maxAtten >= HEAVY_WOODS_OPACITY;
    restoresLightWoodsUnderJamming = sightJam1FilterBudget >= LIGHT_WOODS_OPACITY;

    scenarios.push(
      {
        id: "clear",
        label: "Open Ground (Stopped)",
        rangeM: clearRangeM,
        lightWoodsPierced: piercesLightWoodsClear,
      },
      {
        id: "jam1",
        label: "Inside 1x Jamming Bubble",
        rangeM: jammedOnePodRangeM,
        lightWoodsPierced: sightJam1Budget >= LIGHT_WOODS_OPACITY,
      },
      {
        id: "jam1_filter",
        label: "1x Bubble + Mk1 Filter",
        rangeM: burnThroughOnePodRangeM,
        lightWoodsPierced: restoresLightWoodsUnderJamming,
      },
      {
        id: "jam2_filter",
        label: "2x Bubbles + Mk1 Filter",
        rangeM: burnThroughTwoPodsRangeM,
        lightWoodsPierced: sightJam2FilterBudget >= LIGHT_WOODS_OPACITY,
      },
    );
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;

  return {
    label,
    role,
    clearRangeM,
    jammedOnePodRangeM,
    burnThroughOnePodRangeM,
    burnThroughTwoPodsRangeM,
    piercesLightWoodsClear,
    piercesHeavyWoodsClear,
    restoresLightWoodsUnderJamming,
    scenarios,
    findings,
    errorCount,
    warnCount,
  };
}

/**
 * 1-click repair: normalize monotonic stopped<=moving signature rows, share
 * radius <= max range, jammer bubble bounds, and counter-filter recovery cap.
 */
export function normalizeSensorCounterBounds(
  doc: JsonValue,
  entryId: string,
): { doc: JsonValue; fixedCount: number } {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  if (entry.kind !== "sensor") return { doc, fixedCount: 0 };
  const def = asRecord(entry.def);
  let fixedCount = 0;

  if (def.jamming && typeof def.jamming === "object") {
    const jam = asRecord(def.jamming);
    const rad = Number(jam.radius_cells ?? 0);
    if (rad <= 0) {
      jam.radius_cells = 6;
      fixedCount++;
    } else if (rad > MAX_JAM_RADIUS_CELLS) {
      jam.radius_cells = MAX_JAM_RADIUS_CELLS;
      fixedCount++;
    }
    const att = Number(jam.attenuation_cost ?? 25);
    if (att < 0 || att > MAX_SENSOR_ATTENUATION) {
      jam.attenuation_cost = Math.max(0, Math.min(MAX_SENSOR_ATTENUATION, Math.round(att)));
      fixedCount++;
    }
    const sig = Number(jam.signature_permille ?? 150);
    if (sig < 0 || sig > 750) {
      jam.signature_permille = Math.max(0, Math.min(750, Math.round(sig)));
      fixedCount++;
    }
    def.jamming = jam;
  } else if (def.emission && typeof def.emission === "object") {
    const em = asRecord(def.emission);
    let attRec = Number(em.attenuation_recovery ?? 0);
    let sigRec = Number(em.signature_recovery_permille ?? 0);
    if (attRec < 0 || attRec > MAX_SENSOR_ATTENUATION) {
      attRec = Math.max(0, Math.min(MAX_SENSOR_ATTENUATION, Math.round(attRec)));
      em.attenuation_recovery = attRec;
      fixedCount++;
    }
    if (sigRec < 0 || sigRec >= 850) {
      sigRec = sigRec < 0 ? 0 : 500;
      em.signature_recovery_permille = sigRec;
      fixedCount++;
    }
    if (attRec <= 0 && sigRec <= 0) {
      em.attenuation_recovery = 25;
      em.signature_recovery_permille = 75;
      fixedCount++;
    }
    def.emission = em;
  } else {
    const rawMaxCells = Number(def.max_range_cells ?? 60);
    if (rawMaxCells < 1 || rawMaxCells > MAX_SENSOR_RANGE_CELLS) {
      def.max_range_cells = Math.max(1, Math.min(MAX_SENSOR_RANGE_CELLS, Math.round(rawMaxCells || 60)));
      fixedCount++;
    }
    const maxCells = Number(def.max_range_cells ?? 60);
    const rawShare = Number(def.share_range_cells ?? 0);
    const shareLimit = Math.min(MAX_SENSOR_SHARE_CELLS, maxCells);
    if (rawShare < 0 || rawShare > shareLimit) {
      def.share_range_cells = Math.max(0, Math.min(shareLimit, Math.round(rawShare)));
      fixedCount++;
    }
    const rawAtten = Number(def.max_attenuation ?? 0);
    if (rawAtten <= 0) {
      def.max_attenuation = 25;
      fixedCount++;
    } else if (rawAtten > MAX_SENSOR_ATTENUATION) {
      def.max_attenuation = MAX_SENSOR_ATTENUATION;
      fixedCount++;
    }
    if (def.classify_after_ms !== undefined) {
      const clsMs = Number(def.classify_after_ms ?? 0);
      if (clsMs < 0 || clsMs > MAX_SENSOR_CLASSIFY_MS) {
        def.classify_after_ms = Math.max(0, Math.min(MAX_SENSOR_CLASSIFY_MS, Math.round(clsMs)));
        fixedCount++;
      }
    }
    if (Array.isArray(def.signature)) {
      const seenClasses = new Set<string>();
      const deduped: unknown[] = [];
      for (const rawRow of def.signature) {
        const row = asRecord(rawRow);
        const cls = String(row.class ?? "");
        if (cls && seenClasses.has(cls)) {
          fixedCount++;
          continue;
        }
        if (cls) seenClasses.add(cls);
        let mov = Number(row.moving_permille ?? 1000);
        let stp = Number(row.stopped_permille ?? 1000);
        if (mov < 0 || mov > MAX_SENSOR_SIGNATURE_PERMILLE) {
          mov = Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Math.round(mov)));
          row.moving_permille = mov;
          fixedCount++;
        }
        if (stp < 0 || stp > MAX_SENSOR_SIGNATURE_PERMILLE) {
          stp = Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Math.round(stp)));
          row.stopped_permille = stp;
          fixedCount++;
        }
        if (stp > mov) {
          row.stopped_permille = mov;
          fixedCount++;
        }
        deduped.push(row);
      }
      def.signature = deduped;
    }
  }

  entry.def = def;
  entries[entryId] = entry;
  clone.entries = entries;
  return { doc: clone as unknown as JsonValue, fixedCount };
}

// =========================================================================
// Sensor / EW Archetype Presets & Terrain Jamming Envelope Simulator (PR 153)
// =========================================================================

export type SensorEwPresetId =
  | "visual_mk1"
  | "thermal_mk1"
  | "ecm_mk1"
  | "eccm_mk1";

export interface SensorEwPresetMeta {
  id: SensorEwPresetId;
  shortLabel: string;
  label: string;
  role: SensorEwRole;
}

export const SENSOR_EW_PRESETS: ReadonlyArray<SensorEwPresetMeta> = [
  { id: "visual_mk1", shortLabel: "Mk1 Visual", label: "Mk1 visual sight", role: "sight" },
  { id: "thermal_mk1", shortLabel: "Mk1 Thermal", label: "Mk1 thermal sight", role: "sight" },
  { id: "ecm_mk1", shortLabel: "Mk1 Jammer", label: "Mk1 jamming pod", role: "jammer" },
  { id: "eccm_mk1", shortLabel: "Mk1 Filter", label: "Mk1 counter-filter", role: "filter" },
];

const VISUAL_SIGNATURE_ROWS = [
  { class: "road", moving_permille: 1000, stopped_permille: 1000 },
  { class: "ground", moving_permille: 1000, stopped_permille: 900 },
  { class: "grass", moving_permille: 1000, stopped_permille: 800 },
  { class: "rubble", moving_permille: 950, stopped_permille: 700 },
  { class: "woods_light", moving_permille: 900, stopped_permille: 650 },
  { class: "woods_heavy", moving_permille: 800, stopped_permille: 500 },
];

const THERMAL_SIGNATURE_ROWS = [
  { class: "road", moving_permille: 1000, stopped_permille: 1000 },
  { class: "ground", moving_permille: 1000, stopped_permille: 980 },
  { class: "grass", moving_permille: 1000, stopped_permille: 960 },
  { class: "rubble", moving_permille: 1000, stopped_permille: 950 },
  { class: "woods_light", moving_permille: 960, stopped_permille: 920 },
  { class: "woods_heavy", moving_permille: 920, stopped_permille: 880 },
];

const CANONICAL_TERRAIN_OPACITY: ReadonlyArray<{ terrain: string; opacity: number }> = [
  { terrain: "road", opacity: 0 },
  { terrain: "ground", opacity: 0 },
  { terrain: "grass", opacity: 0 },
  { terrain: "rubble", opacity: 10 },
  { terrain: "woods_light", opacity: 25 },
  { terrain: "woods_heavy", opacity: 60 },
];

export function buildSensorEwPresetDef(presetId: SensorEwPresetId): Record<string, unknown> {
  if (presetId === "thermal_mk1") {
    return {
      label: "Mk1 thermal sight",
      max_range_cells: 45,
      max_attenuation: 30,
      classify_after_ms: 5000,
      sees_wrecks: false,
      share_range_cells: 30,
      signature: THERMAL_SIGNATURE_ROWS.map((r) => ({ ...r })),
      emission: null,
      jamming: null,
    };
  }
  if (presetId === "ecm_mk1") {
    return {
      label: "Mk1 jamming pod",
      max_range_cells: 1,
      max_attenuation: 0,
      classify_after_ms: 0,
      sees_wrecks: false,
      share_range_cells: 0,
      signature: [],
      emission: null,
      jamming: {
        radius_cells: 6,
        attenuation_cost: 25,
        signature_permille: 150,
      },
    };
  }
  if (presetId === "eccm_mk1") {
    return {
      label: "Mk1 counter-filter",
      max_range_cells: 1,
      max_attenuation: 0,
      classify_after_ms: 0,
      sees_wrecks: false,
      share_range_cells: 0,
      signature: [],
      emission: {
        attenuation_recovery: 25,
        signature_recovery_permille: 75,
      },
      jamming: null,
    };
  }
  return {
    label: "Mk1 visual sight",
    max_range_cells: 60,
    max_attenuation: 40,
    classify_after_ms: 3000,
    sees_wrecks: false,
    share_range_cells: 30,
    signature: VISUAL_SIGNATURE_ROWS.map((r) => ({ ...r })),
    emission: null,
    jamming: null,
  };
}

/** Immutably applies a canonical zero-warning Doc 16 sensor / EW preset to a rules pack entry. */
export function applySensorEwPreset(
  doc: JsonValue,
  entryId: string,
  presetId: SensorEwPresetId,
): JsonValue {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries = asRecord(clone.entries);
  const entry = asRecord(entries[entryId]);
  if (entry.kind !== "sensor") return doc;
  const oldDef = asRecord(entry.def);
  const nextDef = buildSensorEwPresetDef(presetId);
  if (typeof oldDef.note === "string" && oldDef.note.length > 0) {
    nextDef.note = oldDef.note;
  }
  entry.def = nextDef;
  entries[entryId] = entry;
  clone.entries = entries;
  return clone as unknown as JsonValue;
}

export interface SensorTerrainEnvelopeRow {
  terrain: string;
  movingRangeM: number;
  stoppedRangeM: number;
  terrainOpacity: number;
  piercesCover: boolean;
}

export interface SensorDetectionEnvelopeReport {
  role: SensorEwRole;
  jamPodCount: number;
  hasFilter: boolean;
  effectiveSigPermille: number;
  attenuationBudget: number;
  piercedCoverCount: number;
  rows: SensorTerrainEnvelopeRow[];
}

/**
 * Simulates full 6-terrain moving/stopped detection reach and cover-piercing
 * attenuation budget under 0..3 stacked jamming pods with optional counter-filter.
 */
export function simulateSensorDetectionEnvelope(
  def: JsonValue | null,
  jamPodCount = 1,
  hasFilter = false,
): SensorDetectionEnvelopeReport {
  const d = asRecord(def);
  const hasJamming = Boolean(d.jamming && typeof d.jamming === "object");
  const hasEmission = Boolean(d.emission && typeof d.emission === "object");
  const role: SensorEwRole = hasJamming ? "jammer" : hasEmission ? "filter" : "sight";
  const pods = Math.max(0, Math.min(3, Math.round(jamPodCount)));

  let maxRangeM = 600;
  let sightAtten = REF_SIGHT_ATTENUATION;
  let podAttenCost = REF_JAM_ATTENUATION;
  let podSigPm = REF_JAM_SIG_PERMILLE;
  let filterAttenRec = REF_FILTER_ATTENUATION;
  let filterSigRecPm = REF_FILTER_SIG_PERMILLE;

  const sigByTerrain = new Map<string, { mov: number; stp: number }>();
  if (role === "sight") {
    maxRangeM = Math.max(1, Number(d.max_range_cells ?? 60)) * 10;
    sightAtten = Math.max(0, Math.min(MAX_SENSOR_ATTENUATION, Number(d.max_attenuation ?? 0)));
    if (Array.isArray(d.signature)) {
      for (const rawRow of d.signature) {
        const r = asRecord(rawRow);
        const cls = String(r.class ?? "");
        if (!cls) continue;
        sigByTerrain.set(cls, {
          mov: Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Number(r.moving_permille ?? 1000))),
          stp: Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Number(r.stopped_permille ?? 1000))),
        });
      }
    }
  } else {
    for (const r of VISUAL_SIGNATURE_ROWS) {
      sigByTerrain.set(r.class, { mov: r.moving_permille, stp: r.stopped_permille });
    }
    if (role === "jammer") {
      const jam = asRecord(d.jamming);
      podAttenCost = Math.max(0, Math.min(MAX_SENSOR_ATTENUATION, Number(jam.attenuation_cost ?? 25)));
      podSigPm = Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Number(jam.signature_permille ?? 150)));
    } else {
      const em = asRecord(d.emission);
      filterAttenRec = Math.max(0, Math.min(MAX_SENSOR_ATTENUATION, Number(em.attenuation_recovery ?? 0)));
      filterSigRecPm = Math.max(0, Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Number(em.signature_recovery_permille ?? 0)));
    }
  }

  let jamPm = 1000;
  for (let i = 0; i < pods; i++) {
    jamPm = Math.floor((jamPm * podSigPm) / 1000);
  }
  const effectiveSigPermille =
    pods > 0 && hasFilter ? Math.min(1000, jamPm + filterSigRecPm) : jamPm;
  const attenuationBudget = jammedAttenuationBudget(
    sightAtten,
    pods * podAttenCost,
    pods > 0 && hasFilter ? filterAttenRec : 0,
  );

  let piercedCoverCount = 0;
  const rows: SensorTerrainEnvelopeRow[] = CANONICAL_TERRAIN_OPACITY.map((t) => {
    const sig = sigByTerrain.get(t.terrain) ?? { mov: 1000, stp: 1000 };
    const clearMov = Math.floor((maxRangeM * sig.mov) / 1000);
    const clearStp = Math.floor((maxRangeM * sig.stp) / 1000);
    const movingRangeM = Math.floor((clearMov * effectiveSigPermille) / 1000);
    const stoppedRangeM = Math.floor((clearStp * effectiveSigPermille) / 1000);
    const piercesCover = attenuationBudget >= t.opacity;
    if (piercesCover) piercedCoverCount += 1;
    return {
      terrain: t.terrain,
      movingRangeM,
      stoppedRangeM,
      terrainOpacity: t.opacity,
      piercesCover,
    };
  });

  return {
    role,
    jamPodCount: pods,
    hasFilter,
    effectiveSigPermille,
    attenuationBudget,
    piercedCoverCount,
    rows,
  };
}

// =========================================================================
// Sensor & EW Pack Readiness Scorecard & 4-Stage Pack Healer (PR 203)
// =========================================================================

export type SensorEwReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface SensorEwPackReadinessReport {
  isSensorPack: boolean;
  sensorCount: number;
  sightCount: number;
  jammerCount: number;
  filterCount: number;
  hasFullEwTriad: boolean;
  dualRoleConflictIds: string[];
  ewFloorDriftIds: string[];
  overCancellingFilterIds: string[];
  triadClearRangeM: number;
  triadJammedRangeM: number;
  triadBurnThroughRangeM: number;
  totalErrors: number;
  totalWarnings: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: SensorEwReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface SensorEwPackHealResult {
  doc: JsonValue;
  changed: boolean;
  resolvedDualRoleConflicts: number;
  repairedEwFloorFields: number;
  normalizedSensorFields: number;
  cappedOverCancellingFilters: number;
  totalActions: number;
  scoreBefore: number;
  scoreAfter: number;
  gradeBefore: SensorEwReadinessGrade;
  gradeAfter: SensorEwReadinessGrade;
  summary: string;
}

function ordinalCompare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function sensorGradeFromScore(score: number): SensorEwReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

function hasEwFloorDrift(def: Record<string, unknown>): boolean {
  if (def.max_range_cells !== undefined && def.max_range_cells !== null) {
    const r = Number(def.max_range_cells);
    if (!Number.isFinite(r) || r < 1 || r > MAX_SENSOR_RANGE_CELLS) return true;
  }
  if (def.max_attenuation !== undefined && def.max_attenuation !== null) {
    const a = Number(def.max_attenuation);
    if (!Number.isFinite(a) || a < 0 || a > MAX_SENSOR_ATTENUATION) return true;
  }
  if (def.classify_after_ms !== undefined && def.classify_after_ms !== null) {
    const c = Number(def.classify_after_ms);
    if (!Number.isFinite(c) || c < 0 || c > MAX_SENSOR_CLASSIFY_MS) return true;
  }
  if (def.share_range_cells !== undefined && def.share_range_cells !== null) {
    const s = Number(def.share_range_cells);
    if (!Number.isFinite(s) || s < 0 || s > MAX_SENSOR_SHARE_CELLS) return true;
  }
  return false;
}

/**
 * Evaluates pack-wide Doc 16 §9 Sensor & EW readiness across all `kind: "sensor"`
 * entries: single-entry compliance, dual-role conflicts, jammer/filter schema floor
 * integrity, and cross-entry jammer vs counter-filter burn-through balance.
 */
export function analyzeSensorEwPackReadiness(
  doc: JsonValue | null,
): SensorEwPackReadinessReport {
  const obj = asRecord(doc);
  const entries = asRecord(obj.entries);
  const manifest = asRecord(obj.manifest);
  const manifestId = typeof manifest.id === "string" ? manifest.id.toLowerCase() : "";

  const sensorIds = Object.keys(entries)
    .filter((k) => asRecord(entries[k]).kind === "sensor")
    .sort(ordinalCompare);

  let sightCount = 0;
  let jammerCount = 0;
  let filterCount = 0;
  const dualRoleConflictIds: string[] = [];
  const ewFloorDriftIds: string[] = [];
  const overCancellingFilterIds: string[] = [];
  const filterSigByEntry: Array<{ id: string; sigRec: number }> = [];

  let maxSightClearRangeM = 0;
  let minJamSigPm = MAX_SENSOR_SIGNATURE_PERMILLE;
  let maxJamSigPm = 0;
  let maxFilterSigRecPm = 0;
  let totalErrors = 0;
  let totalWarnings = 0;

  for (const id of sensorIds) {
    const def = asRecord(entries[id]).def;
    const defObj = asRecord(def);
    const hasJam = Boolean(defObj.jamming && typeof defObj.jamming === "object");
    const hasEm = Boolean(defObj.emission && typeof defObj.emission === "object");
    const rep = analyzeSensorEwMatrix(def as JsonValue | null);

    totalErrors += rep.errorCount;
    totalWarnings += rep.warnCount;

    if (hasJam && hasEm) {
      dualRoleConflictIds.push(id);
      totalErrors++;
    }

    if (rep.role === "jammer") {
      jammerCount++;
      if (hasEwFloorDrift(defObj)) {
        ewFloorDriftIds.push(id);
        totalErrors++;
      }
      const jam = asRecord(defObj.jamming);
      const sig = Math.max(
        0,
        Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Number(jam.signature_permille ?? REF_JAM_SIG_PERMILLE)),
      );
      if (sig < minJamSigPm) minJamSigPm = sig;
      if (sig > maxJamSigPm) maxJamSigPm = sig;
    } else if (rep.role === "filter") {
      filterCount++;
      if (hasEwFloorDrift(defObj)) {
        ewFloorDriftIds.push(id);
        totalErrors++;
      }
      const em = asRecord(defObj.emission);
      const sigRec = Math.max(
        0,
        Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, Number(em.signature_recovery_permille ?? 0)),
      );
      filterSigByEntry.push({ id, sigRec });
      if (sigRec > maxFilterSigRecPm) maxFilterSigRecPm = sigRec;
    } else {
      sightCount++;
      if (rep.clearRangeM > maxSightClearRangeM) maxSightClearRangeM = rep.clearRangeM;
    }
  }

  if (jammerCount > 0 && filterCount > 0) {
    for (const f of filterSigByEntry) {
      if (maxJamSigPm + f.sigRec >= MAX_SENSOR_SIGNATURE_PERMILLE) {
        overCancellingFilterIds.push(f.id);
        totalWarnings++;
      }
    }
  }

  const triadClearRangeM = sightCount > 0 ? maxSightClearRangeM : REF_SIGHT_CLEAR_GROUND_M;
  const activeJamSigPm = jammerCount > 0 ? minJamSigPm : REF_JAM_SIG_PERMILLE;
  const activeFilterSigRecPm = filterCount > 0 ? maxFilterSigRecPm : REF_FILTER_SIG_PERMILLE;
  const triadJammedRangeM = Math.floor((triadClearRangeM * activeJamSigPm) / 1000);
  const triadBurnThroughRangeM = Math.floor(
    (triadClearRangeM * Math.min(1000, activeJamSigPm + activeFilterSigRecPm)) / 1000,
  );

  const sensorCount = sensorIds.length;
  const isSensorPack =
    sensorCount > 0 ||
    manifestId.includes("sensor") ||
    manifestId.includes("visual") ||
    manifestId.includes("thermal") ||
    manifestId.includes("ecm") ||
    manifestId.includes("eccm");
  const hasFullEwTriad = sightCount > 0 && jammerCount > 0 && filterCount > 0;
  const readinessScore =
    sensorCount === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - totalErrors * 15 - totalWarnings * 6));
  const grade = sensorGradeFromScore(readinessScore);
  const readyForRelease =
    sensorCount > 0 && totalErrors === 0 && totalWarnings === 0 && readinessScore >= 90;
  const autoFixableCount = sensorCount > 0 ? totalErrors + totalWarnings : 0;

  let nextPriorityAction: string;
  if (sensorCount === 0) {
    nextPriorityAction = "Add a sensor sight, jamming pod, or counter-filter entry.";
  } else if (dualRoleConflictIds.length > 0) {
    nextPriorityAction = `Resolve ${dualRoleConflictIds.length} dual-role sensor(s) declaring both jamming and emission blocks.`;
  } else if (ewFloorDriftIds.length > 0) {
    nextPriorityAction = `Restore Doc 16 schema floor bounds on ${ewFloorDriftIds.length} jammer/filter entry(s).`;
  } else if (totalErrors > 0) {
    nextPriorityAction = `Fix ${totalErrors} Doc 16 sensor/EW loader-bound error(s).`;
  } else if (overCancellingFilterIds.length > 0) {
    nextPriorityAction = `Cap ${overCancellingFilterIds.length} counter-filter(s) that completely cancel pack jamming (partial burn-through required).`;
  } else if (totalWarnings > 0) {
    nextPriorityAction = `Resolve ${totalWarnings} sensor/EW balance warning(s) (signature order, share radius, or attenuation).`;
  } else {
    nextPriorityAction = `All ${sensorCount} sensor/EW entry(s) pass Doc 16 attenuation, signature, and counter-detection checks.`;
  }

  return {
    isSensorPack,
    sensorCount,
    sightCount,
    jammerCount,
    filterCount,
    hasFullEwTriad,
    dualRoleConflictIds,
    ewFloorDriftIds,
    overCancellingFilterIds,
    triadClearRangeM,
    triadJammedRangeM,
    triadBurnThroughRangeM,
    totalErrors,
    totalWarnings,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent 4-stage Doc 16 Sensor & EW pack healer:
 * 1. Resolves dual-role conflicts (entries declaring both jamming and emission blocks).
 * 2. Restores Doc 16 schema floor bounds on jammer/filter entries.
 * 3. Runs `normalizeSensorCounterBounds` across every `sensor` entry.
 * 4. Caps counter-filters whose recovery would completely cancel pack jamming (`>= 1,000`).
 */
export function healSensorEwPack(doc: JsonValue): SensorEwPackHealResult {
  const before = analyzeSensorEwPackReadiness(doc);
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return {
      doc,
      changed: false,
      resolvedDualRoleConflicts: 0,
      repairedEwFloorFields: 0,
      normalizedSensorFields: 0,
      cappedOverCancellingFilters: 0,
      totalActions: 0,
      scoreBefore: before.readinessScore,
      scoreAfter: before.readinessScore,
      gradeBefore: before.grade,
      gradeAfter: before.grade,
      summary: "No sensor/EW document available to heal.",
    };
  }

  let workingDoc = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entriesObj = asRecord(workingDoc.entries);
  workingDoc.entries = entriesObj;

  const sensorIds = Object.keys(entriesObj)
    .filter((k) => asRecord(entriesObj[k]).kind === "sensor")
    .sort(ordinalCompare);

  let resolvedDualRoleConflicts = 0;
  let repairedEwFloorFields = 0;
  let normalizedSensorFields = 0;
  let cappedOverCancellingFilters = 0;

  // Stage 1: Resolve dual-role conflicts
  for (const id of sensorIds) {
    const entry = asRecord(entriesObj[id]);
    const def = asRecord(entry.def);
    const hasJam = Boolean(def.jamming && typeof def.jamming === "object");
    const hasEm = Boolean(def.emission && typeof def.emission === "object");
    if (hasJam && hasEm) {
      const hay = `${id} ${String(def.label ?? "")}`.toLowerCase();
      if (hay.includes("eccm") || hay.includes("filter")) {
        def.jamming = null;
      } else {
        def.emission = null;
      }
      entry.def = def;
      entriesObj[id] = entry;
      resolvedDualRoleConflicts++;
    }
  }

  // Stage 2: Restore Doc 16 schema floor bounds on jammer/filter entries
  for (const id of sensorIds) {
    const entry = asRecord(entriesObj[id]);
    const def = asRecord(entry.def);
    const isEwPod =
      Boolean(def.jamming && typeof def.jamming === "object") ||
      Boolean(def.emission && typeof def.emission === "object");
    if (!isEwPod) continue;

    let changedEntry = false;
    if (def.max_range_cells !== undefined && def.max_range_cells !== null) {
      const r = Number(def.max_range_cells);
      if (!Number.isFinite(r) || r < 1 || r > MAX_SENSOR_RANGE_CELLS) {
        def.max_range_cells = 1;
        repairedEwFloorFields++;
        changedEntry = true;
      }
    }
    if (def.max_attenuation !== undefined && def.max_attenuation !== null) {
      const a = Number(def.max_attenuation);
      if (!Number.isFinite(a) || a < 0 || a > MAX_SENSOR_ATTENUATION) {
        def.max_attenuation = 0;
        repairedEwFloorFields++;
        changedEntry = true;
      }
    }
    if (def.classify_after_ms !== undefined && def.classify_after_ms !== null) {
      const c = Number(def.classify_after_ms);
      if (!Number.isFinite(c) || c < 0 || c > MAX_SENSOR_CLASSIFY_MS) {
        def.classify_after_ms = 0;
        repairedEwFloorFields++;
        changedEntry = true;
      }
    }
    if (def.share_range_cells !== undefined && def.share_range_cells !== null) {
      const s = Number(def.share_range_cells);
      if (!Number.isFinite(s) || s < 0 || s > MAX_SENSOR_SHARE_CELLS) {
        def.share_range_cells = 0;
        repairedEwFloorFields++;
        changedEntry = true;
      }
    }
    if (changedEntry) {
      entry.def = def;
      entriesObj[id] = entry;
    }
  }

  // Stage 3: Run normalizeSensorCounterBounds on every sensor entry
  for (const id of sensorIds) {
    const res = normalizeSensorCounterBounds(workingDoc as unknown as JsonValue, id);
    if (res.fixedCount > 0) {
      workingDoc = res.doc as unknown as Record<string, unknown>;
      normalizedSensorFields += res.fixedCount;
    }
  }

  // Stage 4: Cap counter-filters that completely cancel pack jamming
  const entriesAfterNorm = asRecord(workingDoc.entries);
  let hasJammer = false;
  let maxJamSigPm = 0;
  for (const id of sensorIds) {
    const def = asRecord(asRecord(entriesAfterNorm[id]).def);
    if (def.jamming && typeof def.jamming === "object") {
      hasJammer = true;
      const sig = Math.max(
        0,
        Math.min(
          MAX_SENSOR_SIGNATURE_PERMILLE,
          Number(asRecord(def.jamming).signature_permille ?? REF_JAM_SIG_PERMILLE),
        ),
      );
      if (sig > maxJamSigPm) maxJamSigPm = sig;
    }
  }
  if (hasJammer) {
    const maxAllowedFilterSigRec = Math.min(849, Math.max(0, 999 - maxJamSigPm));
    for (const id of sensorIds) {
      const entry = asRecord(entriesAfterNorm[id]);
      const def = asRecord(entry.def);
      if (def.jamming && typeof def.jamming === "object") continue;
      if (!def.emission || typeof def.emission !== "object") continue;
      const em = asRecord(def.emission);
      const curRec = Number(em.signature_recovery_permille ?? 0);
      if (maxJamSigPm + curRec >= MAX_SENSOR_SIGNATURE_PERMILLE) {
        em.signature_recovery_permille = maxAllowedFilterSigRec;
        def.emission = em;
        entry.def = def;
        entriesAfterNorm[id] = entry;
        cappedOverCancellingFilters++;
      }
    }
  }
  workingDoc.entries = entriesAfterNorm;

  const totalActions =
    resolvedDualRoleConflicts +
    repairedEwFloorFields +
    normalizedSensorFields +
    cappedOverCancellingFilters;
  const changed = totalActions > 0;
  const outDoc = changed ? (workingDoc as unknown as JsonValue) : doc;
  const after = analyzeSensorEwPackReadiness(outDoc);
  const summary = changed
    ? `Healed sensor/EW pack (${totalActions} action(s): ${resolvedDualRoleConflicts} dual-role fix(es), ${repairedEwFloorFields} floor repair(s), ${normalizedSensorFields} bound fix(es), ${cappedOverCancellingFilters} filter cap(s); ${before.readinessScore}% ${before.grade} -> ${after.readinessScore}% ${after.grade}).`
    : `Sensor/EW pack already clean (${after.readinessScore}% Grade ${after.grade}).`;

  return {
    doc: outDoc,
    changed,
    resolvedDualRoleConflicts,
    repairedEwFloorFields,
    normalizedSensorFields,
    cappedOverCancellingFilters,
    totalActions,
    scoreBefore: before.readinessScore,
    scoreAfter: after.readinessScore,
    gradeBefore: before.grade,
    gradeAfter: after.grade,
    summary,
  };
}

// =========================================================================
// Multi-Pack Sensor & Electronic Warfare Suite Coverage & Countermeasure
// Parity Matrix (PR 268 / Milestone Engine #150)
// =========================================================================

export type SensorEwSuiteFindingCode =
  | "EMPTY_SENSOR_EW_SUITE"
  | "SENSOR_PACK_NOT_READY"
  | "DUPLICATE_SENSOR_ID"
  | "DUPLICATE_SENSOR_LABEL"
  | "MISSING_EW_ROLE"
  | "FULL_CANCEL_FILTER_SUITE"
  | "WEAK_JAMMER_SUPPRESSION_SUITE";

export interface SensorEwCatalogPackInput {
  packId: string;
  doc: JsonValue;
}

export interface SensorEwSuiteFinding {
  severity: "error" | "warning";
  code: SensorEwSuiteFindingCode;
  targetId: string;
  message: string;
}

export interface SensorEwCatalogRow {
  packId: string;
  entryId: string;
  label: string;
  role: SensorEwRole;
  clearRangeM: number;
  jammedOnePodRangeM: number;
  burnThroughOnePodRangeM: number;
  attenuationMetric: number;
  signaturePermille: number;
  errorCount: number;
  warnCount: number;
  packReadinessScore: number;
  packReady: boolean;
}

export interface CatalogSensorEwSuiteReport {
  totalPacks: number;
  readyPackCount: number;
  blockedPackCount: number;
  totalEntries: number;
  sightCount: number;
  jammerCount: number;
  filterCount: number;
  coveredRoles: SensorEwRole[];
  missingRoles: SensorEwRole[];
  hasFullEwTriad: boolean;
  leadSightId: string;
  leadJammerId: string;
  leadFilterId: string;
  triadClearRangeM: number;
  triadJammedOnePodRangeM: number;
  triadBurnThroughOnePodRangeM: number;
  triadBurnThroughTwoPodsRangeM: number;
  triadRestoresLightWoods: boolean;
  filterNetRecoveryPct: number;
  countermeasureBalanced: boolean;
  errorCount: number;
  warningCount: number;
  suiteScore: number;
  grade: SensorEwReadinessGrade;
  entries: SensorEwCatalogRow[];
  findings: SensorEwSuiteFinding[];
  summary: string;
  markdownReport: string;
}

const ALL_EW_ROLES: readonly SensorEwRole[] = ["sight", "jammer", "filter"];

function cmpOrdinalSensor(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function roundIntAwaySensor(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

function sensorSuiteGradeForScore(score: number): SensorEwReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 75) return "B";
  if (score >= 60) return "C";
  if (score >= 40) return "D";
  return "F";
}

/** Returns true if `doc` contains at least one `kind: "sensor"` rules entry. */
export function isSensorEwPackDoc(doc: JsonValue | null | undefined): boolean {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) return false;
  const entries = (doc as Record<string, unknown>).entries;
  if (!entries || typeof entries !== "object" || Array.isArray(entries)) return false;
  for (const val of Object.values(entries as Record<string, unknown>)) {
    if (!val || typeof val !== "object" || Array.isArray(val)) continue;
    const rec = val as Record<string, unknown>;
    if (rec.kind === "sensor" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def)) {
      return true;
    }
  }
  return false;
}

/**
 * Audits a multi-pack Sensor & Electronic Warfare catalog across sight, jammer,
 * and burn-through filter pillars, computing live cross-pack Doc 16 §9 duel
 * ranges, attenuation recovery, duplicate IDs/labels, and pack readiness.
 */
export function auditCatalogSensorEwSuite(
  inputs: readonly SensorEwCatalogPackInput[],
): CatalogSensorEwSuiteReport {
  const rows: SensorEwCatalogRow[] = [];
  const sensorIdOwners = new Map<string, string[]>();
  const labelOwners = new Map<string, { display: string; ids: string[] }>();

  interface PackMeta {
    packId: string;
    readinessScore: number;
    grade: SensorEwReadinessGrade;
    ready: boolean;
    errorCount: number;
    warningCount: number;
  }
  const packMetas: PackMeta[] = [];

  for (let i = 0; i < inputs.length; i++) {
    const input = inputs[i];
    if (!input || !isSensorEwPackDoc(input.doc)) continue;

    const root = asRecord(input.doc);
    const entriesObj = asRecord(root.entries);
    const manifest = asRecord(root.manifest);
    const manifestId = typeof manifest.id === "string" ? manifest.id.trim() : "";
    const trimmedPackId = (input.packId ?? "").trim();
    const packId = trimmedPackId || manifestId || `sensors_${i + 1}`;

    const packReadiness = analyzeSensorEwPackReadiness(input.doc);
    packMetas.push({
      packId,
      readinessScore: packReadiness.readinessScore,
      grade: packReadiness.grade,
      ready: packReadiness.readyForRelease,
      errorCount: packReadiness.totalErrors,
      warningCount: packReadiness.totalWarnings,
    });

    const sensorIds = Object.keys(entriesObj)
      .filter((eid) => {
        const rec = asRecord(entriesObj[eid]);
        return rec.kind === "sensor" && rec.def && typeof rec.def === "object" && !Array.isArray(rec.def);
      })
      .sort(cmpOrdinalSensor);

    for (const eid of sensorIds) {
      const def = asRecord(asRecord(entriesObj[eid]).def);
      const ew = analyzeSensorEwMatrix(def as unknown as JsonValue);
      const rawLabel = typeof def.label === "string" ? def.label.trim() : "";
      const label = rawLabel || eid;

      let attenuationMetric = 0;
      let signaturePermille = 1000;
      if (ew.role === "jammer") {
        const jam = asRecord(def.jamming);
        attenuationMetric = Math.max(
          0,
          Math.min(MAX_SENSOR_ATTENUATION, roundIntAwaySensor(Number(jam.attenuation_cost ?? REF_JAM_ATTENUATION))),
        );
        signaturePermille = Math.max(
          0,
          Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, roundIntAwaySensor(Number(jam.signature_permille ?? REF_JAM_SIG_PERMILLE))),
        );
      } else if (ew.role === "filter") {
        const em = asRecord(def.emission);
        attenuationMetric = Math.max(
          0,
          Math.min(MAX_SENSOR_ATTENUATION, roundIntAwaySensor(Number(em.attenuation_recovery ?? 0))),
        );
        signaturePermille = Math.max(
          0,
          Math.min(MAX_SENSOR_SIGNATURE_PERMILLE, roundIntAwaySensor(Number(em.signature_recovery_permille ?? 0))),
        );
      } else {
        attenuationMetric = Math.max(
          0,
          Math.min(MAX_SENSOR_ATTENUATION, roundIntAwaySensor(Number(def.max_attenuation ?? 0))),
        );
        signaturePermille = 1000;
      }

      const idBucket = sensorIdOwners.get(eid) ?? [];
      idBucket.push(packId);
      sensorIdOwners.set(eid, idBucket);

      const lowerLabel = label.toLowerCase();
      const lblBucket = labelOwners.get(lowerLabel) ?? { display: label, ids: [] };
      lblBucket.ids.push(eid);
      labelOwners.set(lowerLabel, lblBucket);

      rows.push({
        packId,
        entryId: eid,
        label,
        role: ew.role,
        clearRangeM: ew.clearRangeM,
        jammedOnePodRangeM: ew.jammedOnePodRangeM,
        burnThroughOnePodRangeM: ew.burnThroughOnePodRangeM,
        attenuationMetric,
        signaturePermille,
        errorCount: ew.errorCount,
        warnCount: ew.warnCount,
        packReadinessScore: packReadiness.readinessScore,
        packReady: packReadiness.readyForRelease,
      });
    }
  }

  // Sort weakest-first deterministically
  rows.sort(
    (a, b) =>
      b.errorCount - a.errorCount ||
      b.warnCount - a.warnCount ||
      a.packReadinessScore - b.packReadinessScore ||
      cmpOrdinalSensor(a.entryId, b.entryId) ||
      cmpOrdinalSensor(a.packId, b.packId),
  );

  packMetas.sort(
    (a, b) => a.readinessScore - b.readinessScore || cmpOrdinalSensor(a.packId, b.packId),
  );

  let sightCount = 0;
  let jammerCount = 0;
  let filterCount = 0;
  let leadSight: SensorEwCatalogRow | null = null;
  let leadJammer: SensorEwCatalogRow | null = null;
  let leadFilter: SensorEwCatalogRow | null = null;

  for (const r of rows) {
    if (r.role === "sight") {
      sightCount += 1;
      if (
        !leadSight ||
        r.clearRangeM > leadSight.clearRangeM ||
        (r.clearRangeM === leadSight.clearRangeM && cmpOrdinalSensor(r.entryId, leadSight.entryId) < 0)
      ) {
        leadSight = r;
      }
    } else if (r.role === "jammer") {
      jammerCount += 1;
      if (
        !leadJammer ||
        r.signaturePermille < leadJammer.signaturePermille ||
        (r.signaturePermille === leadJammer.signaturePermille && r.attenuationMetric > leadJammer.attenuationMetric) ||
        (r.signaturePermille === leadJammer.signaturePermille &&
          r.attenuationMetric === leadJammer.attenuationMetric &&
          cmpOrdinalSensor(r.entryId, leadJammer.entryId) < 0)
      ) {
        leadJammer = r;
      }
    } else {
      filterCount += 1;
      if (
        !leadFilter ||
        r.signaturePermille > leadFilter.signaturePermille ||
        (r.signaturePermille === leadFilter.signaturePermille && r.attenuationMetric > leadFilter.attenuationMetric) ||
        (r.signaturePermille === leadFilter.signaturePermille &&
          r.attenuationMetric === leadFilter.attenuationMetric &&
          cmpOrdinalSensor(r.entryId, leadFilter.entryId) < 0)
      ) {
        leadFilter = r;
      }
    }
  }

  const totalPacks = packMetas.length;
  const readyPackCount = packMetas.filter((p) => p.ready).length;
  const blockedPackCount = totalPacks - readyPackCount;
  const totalEntries = rows.length;

  const roleCounts: Record<SensorEwRole, number> = {
    sight: sightCount,
    jammer: jammerCount,
    filter: filterCount,
  };
  const coveredRoles = ALL_EW_ROLES.filter((r) => roleCounts[r] > 0);
  const missingRoles = ALL_EW_ROLES.filter((r) => roleCounts[r] === 0);
  const hasFullEwTriad = sightCount > 0 && jammerCount > 0 && filterCount > 0;

  const sightClearM = totalEntries === 0 ? 0 : (leadSight ? leadSight.clearRangeM : REF_SIGHT_CLEAR_GROUND_M);
  const sightAtten = leadSight ? leadSight.attenuationMetric : REF_SIGHT_ATTENUATION;
  const jamSigPm = leadJammer ? leadJammer.signaturePermille : REF_JAM_SIG_PERMILLE;
  const jamAtten = leadJammer ? leadJammer.attenuationMetric : REF_JAM_ATTENUATION;
  const filterSigRecPm = leadFilter ? leadFilter.signaturePermille : REF_FILTER_SIG_PERMILLE;
  const filterAtten = leadFilter ? leadFilter.attenuationMetric : REF_FILTER_ATTENUATION;

  const triadClearRangeM = sightClearM;
  const triadJammedOnePodRangeM =
    triadClearRangeM > 0 ? Math.floor((triadClearRangeM * jamSigPm) / 1000) : 0;
  const onePodFilteredPm = Math.min(1000, jamSigPm + filterSigRecPm);
  const triadBurnThroughOnePodRangeM =
    triadClearRangeM > 0 ? Math.floor((triadClearRangeM * onePodFilteredPm) / 1000) : 0;
  const twoPodJamPm = Math.floor((jamSigPm * jamSigPm) / 1000);
  const twoPodFilteredPm = Math.min(1000, twoPodJamPm + filterSigRecPm);
  const triadBurnThroughTwoPodsRangeM =
    triadClearRangeM > 0 ? Math.floor((triadClearRangeM * twoPodFilteredPm) / 1000) : 0;
  const triadRestoresLightWoods =
    totalEntries > 0 && jammedAttenuationBudget(sightAtten, jamAtten, filterAtten) >= LIGHT_WOODS_OPACITY;
  const filterNetRecoveryPct =
    triadClearRangeM > 0
      ? roundIntAwaySensor(((triadBurnThroughOnePodRangeM - triadJammedOnePodRangeM) / triadClearRangeM) * 100)
      : 0;
  const countermeasureBalanced =
    hasFullEwTriad &&
    triadClearRangeM > 0 &&
    triadJammedOnePodRangeM <= Math.floor(triadClearRangeM * 0.7) &&
    triadBurnThroughOnePodRangeM > triadJammedOnePodRangeM &&
    triadBurnThroughOnePodRangeM < triadClearRangeM;

  const findings: SensorEwSuiteFinding[] = [];
  if (totalEntries === 0) {
    findings.push({
      severity: "error",
      code: "EMPTY_SENSOR_EW_SUITE",
      targetId: "suite",
      message: "No valid sensor or electronic-warfare packs were supplied to audit.",
    });
  } else {
    for (const pm of packMetas) {
      if (!pm.ready) {
        findings.push({
          severity: "error",
          code: "SENSOR_PACK_NOT_READY",
          targetId: pm.packId,
          message: `Sensor pack '${pm.packId}' is not release-ready (Grade ${pm.grade} ${pm.readinessScore}%, ${pm.errorCount}e/${pm.warningCount}w).`,
        });
      }
    }

    const sortedIds = Array.from(sensorIdOwners.keys()).sort(cmpOrdinalSensor);
    for (const sid of sortedIds) {
      const owners = sensorIdOwners.get(sid)!;
      if (owners.length > 1) {
        const sortedOwners = [...owners].sort(cmpOrdinalSensor);
        findings.push({
          severity: "error",
          code: "DUPLICATE_SENSOR_ID",
          targetId: sid,
          message: `Duplicate sensor entry '${sid}' declared across packs: ${sortedOwners.join(", ")}.`,
        });
      }
    }

    const sortedLabels = Array.from(labelOwners.keys()).sort(cmpOrdinalSensor);
    for (const lk of sortedLabels) {
      const bucket = labelOwners.get(lk)!;
      if (bucket.ids.length > 1) {
        const sortedIdsForLbl = [...bucket.ids].sort(cmpOrdinalSensor);
        findings.push({
          severity: "warning",
          code: "DUPLICATE_SENSOR_LABEL",
          targetId: sortedIdsForLbl[0] ?? lk,
          message: `Duplicate sensor label '${bucket.display}' shared by: ${sortedIdsForLbl.join(", ")}.`,
        });
      }
    }

    for (const mr of missingRoles) {
      findings.push({
        severity: "warning",
        code: "MISSING_EW_ROLE",
        targetId: mr,
        message: `Sensor suite has zero '${mr}' entries; author sight, jammer, and burn-through filter packs for full Doc 16 coverage.`,
      });
    }

    if (hasFullEwTriad && triadClearRangeM > 0 && triadBurnThroughOnePodRangeM >= triadClearRangeM) {
      findings.push({
        severity: "warning",
        code: "FULL_CANCEL_FILTER_SUITE",
        targetId: leadFilter?.entryId ?? "filter",
        message: `Lead filter '${leadFilter?.entryId ?? "filter"}' fully cancels jamming (${triadBurnThroughOnePodRangeM}m >= ${triadClearRangeM}m clear); Doc 16 requires partial recovery only.`,
      });
    }

    if (
      hasFullEwTriad &&
      triadClearRangeM > 0 &&
      triadJammedOnePodRangeM > Math.floor(triadClearRangeM * 0.7)
    ) {
      findings.push({
        severity: "warning",
        code: "WEAK_JAMMER_SUPPRESSION_SUITE",
        targetId: leadJammer?.entryId ?? "jammer",
        message: `Lead jammer '${leadJammer?.entryId ?? "jammer"}' leaves ${triadJammedOnePodRangeM}m of ${triadClearRangeM}m clear detection (< 30% suppression).`,
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warningCount = findings.filter((f) => f.severity !== "error").length;
  const suiteScore =
    totalEntries === 0
      ? 0
      : Math.max(0, Math.min(100, 100 - errorCount * 18 - warningCount * 6));
  const grade = sensorSuiteGradeForScore(suiteScore);

  const summary = `Sensor EW Suite Grade ${grade} (${suiteScore}%) · ${totalEntries} entry(s) in ${totalPacks} pack(s) · ${sightCount} sight / ${jammerCount} jammer / ${filterCount} filter · Triad ${triadClearRangeM}m -> ${triadJammedOnePodRangeM}m -> ${triadBurnThroughOnePodRangeM}m (+${filterNetRecoveryPct}%) · ${errorCount}e/${warningCount}w`;

  const mdLines: string[] = [
    "## Sensor & Electronic Warfare Suite Coverage & Countermeasure Matrix",
    "",
    `- **Score:** Grade ${grade} (${suiteScore}%) — ${errorCount} error(s), ${warningCount} warning(s)`,
    `- **Suite:** ${totalEntries} entry(s) across ${totalPacks} pack(s) (${readyPackCount}/${totalPacks} release-ready) · ${sightCount} sight / ${jammerCount} jammer / ${filterCount} filter`,
    `- **Role Coverage:** ${coveredRoles.length}/3 (${coveredRoles.length > 0 ? coveredRoles.join(", ") : "none"}) · full triad: ${hasFullEwTriad ? "yes" : "no"}`,
    `- **Cross-Pack Triad Duel:** ${triadClearRangeM} m clear -> ${triadJammedOnePodRangeM} m (1 pod) -> ${triadBurnThroughOnePodRangeM} m (1 pod + filter, +${filterNetRecoveryPct}%) · 2 pods + filter: ${triadBurnThroughTwoPodsRangeM} m · light woods restored: ${triadRestoresLightWoods ? "yes" : "no"} · balanced: ${countermeasureBalanced ? "yes" : "no"}`,
  ];

  if (rows.length > 0) {
    mdLines.push(
      "",
      "### Sensor & Countermeasure Roster (Weakest First)",
      "",
      "| Entry | Role | Clear | 1-Pod Jammed | 1-Pod Filtered | Atten | Sig (pm) | Pack Score |",
      "| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |",
    );
    for (const r of rows) {
      mdLines.push(
        `| \`${r.entryId}\` (${r.label}) | ${r.role} | ${r.clearRangeM} m | ${r.jammedOnePodRangeM} m | ${r.burnThroughOnePodRangeM} m | ${r.attenuationMetric} | ${r.signaturePermille} | ${r.packReadinessScore}% |`,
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
    totalEntries,
    sightCount,
    jammerCount,
    filterCount,
    coveredRoles,
    missingRoles,
    hasFullEwTriad,
    leadSightId: leadSight?.entryId ?? "",
    leadJammerId: leadJammer?.entryId ?? "",
    leadFilterId: leadFilter?.entryId ?? "",
    triadClearRangeM,
    triadJammedOnePodRangeM,
    triadBurnThroughOnePodRangeM,
    triadBurnThroughTwoPodsRangeM,
    triadRestoresLightWoods,
    filterNetRecoveryPct,
    countermeasureBalanced,
    errorCount,
    warningCount,
    suiteScore,
    grade,
    entries: rows,
    findings,
    summary,
    markdownReport: mdLines.join("\n"),
  };
}
