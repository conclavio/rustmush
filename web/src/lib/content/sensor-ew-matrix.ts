// Pure DOM-free Doc 16 §9 Sensor Sight, Jamming Pod & Burn-Through Filter
// Counter-Detection Matrix Analyzer (Content Studio PR 53).
import type { JsonValue } from "../proto";

export type SensorEwRole = "sight" | "jammer" | "filter";

export type SensorEwFindingCode =
  | "STOPPED_EXCEEDS_MOVING"
  | "SHARE_EXCEEDS_RANGE"
  | "ZERO_ATTENUATION_SIGHT"
  | "JAMMER_SIG_TOO_WEAK"
  | "JAMMER_RADIUS_ZERO"
  | "OVER_RECOVERY_FILTER"
  | "NON_POSITIVE_RECOVERY";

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
    const attenCost = Math.max(0, Number(jam.attenuation_cost ?? 25));
    const sigPm = Math.max(0, Number(jam.signature_permille ?? 150));

    if (radiusCells <= 0) {
      findings.push({
        code: "JAMMER_RADIUS_ZERO",
        severity: "error",
        message: "Jamming bubble radius_cells must be positive.",
      });
    }
    if (sigPm > 750) {
      findings.push({
        code: "JAMMER_SIG_TOO_WEAK",
        severity: "warn",
        message: `Jamming signature factor (${sigPm} permille) barely reduces hostile sight reach.`,
      });
    }

    clearRangeM = REF_SIGHT_CLEAR_GROUND_M;
    jammedOnePodRangeM = Math.floor((clearRangeM * sigPm) / 1000);
    burnThroughOnePodRangeM = Math.floor(
      (clearRangeM * Math.min(1000, sigPm + REF_FILTER_SIG_PERMILLE)) / 1000,
    );
    const twoPodPm = Math.round((sigPm * sigPm) / 1000);
    burnThroughTwoPodsRangeM = Math.floor(
      (clearRangeM * Math.min(1000, twoPodPm + REF_FILTER_SIG_PERMILLE)) / 1000,
    );
    const remAtten = Math.max(0, REF_SIGHT_ATTENUATION - attenCost);
    piercesLightWoodsClear = true;
    piercesHeavyWoodsClear = false;
    restoresLightWoodsUnderJamming =
      remAtten + REF_FILTER_ATTENUATION >= LIGHT_WOODS_OPACITY;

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
        lightWoodsPierced: remAtten >= LIGHT_WOODS_OPACITY,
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
        lightWoodsPierced:
          Math.max(0, REF_SIGHT_ATTENUATION - attenCost * 2) +
            REF_FILTER_ATTENUATION >=
          LIGHT_WOODS_OPACITY,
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
    if (sigRecPm >= 850) {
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
    const twoPodPm = Math.round((REF_JAM_SIG_PERMILLE * REF_JAM_SIG_PERMILLE) / 1000);
    burnThroughTwoPodsRangeM = Math.floor(
      (clearRangeM * Math.min(1000, twoPodPm + Math.max(0, sigRecPm))) / 1000,
    );
    piercesLightWoodsClear = true;
    piercesHeavyWoodsClear = false;
    restoresLightWoodsUnderJamming =
      REF_SIGHT_ATTENUATION - REF_JAM_ATTENUATION + Math.max(0, attenRec) >=
      LIGHT_WOODS_OPACITY;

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
        lightWoodsPierced:
          Math.max(0, REF_SIGHT_ATTENUATION - REF_JAM_ATTENUATION * 2) +
            Math.max(0, attenRec) >=
          LIGHT_WOODS_OPACITY,
      },
    );
  } else {
    const maxCells = Math.max(1, Number(d.max_range_cells ?? 60));
    const maxAtten = Number(d.max_attenuation ?? 0);
    const shareCells = Number(d.share_range_cells ?? 0);
    const sigRows = Array.isArray(d.signature) ? d.signature : [];

    if (shareCells > maxCells) {
      findings.push({
        code: "SHARE_EXCEEDS_RANGE",
        severity: "warn",
        message: `Contact share radius (${shareCells} cells) exceeds sensor max range (${maxCells} cells).`,
      });
    }
    if (maxAtten <= 0) {
      findings.push({
        code: "ZERO_ATTENUATION_SIGHT",
        severity: "warn",
        message: "Sight max_attenuation is 0; any light cover immediately blocks detection.",
      });
    }

    let groundStoppedPm = 900;
    for (const rawRow of sigRows) {
      const row = asRecord(rawRow);
      const cls = String(row.class ?? "");
      const mov = Number(row.moving_permille ?? 1000);
      const stp = Number(row.stopped_permille ?? 1000);
      if (cls === "ground") groundStoppedPm = stp;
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
    const twoPodPm = Math.round((REF_JAM_SIG_PERMILLE * REF_JAM_SIG_PERMILLE) / 1000);
    burnThroughTwoPodsRangeM = Math.floor(
      (clearRangeM * Math.min(1000, twoPodPm + REF_FILTER_SIG_PERMILLE)) / 1000,
    );

    piercesLightWoodsClear = maxAtten >= LIGHT_WOODS_OPACITY;
    piercesHeavyWoodsClear = maxAtten >= HEAVY_WOODS_OPACITY;
    restoresLightWoodsUnderJamming =
      maxAtten - REF_JAM_ATTENUATION + REF_FILTER_ATTENUATION >= LIGHT_WOODS_OPACITY;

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
        lightWoodsPierced: maxAtten - REF_JAM_ATTENUATION >= LIGHT_WOODS_OPACITY,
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
        lightWoodsPierced:
          maxAtten - REF_JAM_ATTENUATION * 2 + REF_FILTER_ATTENUATION >=
          LIGHT_WOODS_OPACITY,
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
    if (Number(jam.radius_cells ?? 0) <= 0) {
      jam.radius_cells = 6;
      fixedCount++;
    }
    if (Number(jam.signature_permille ?? 150) > 750) {
      jam.signature_permille = 750;
      fixedCount++;
    }
    def.jamming = jam;
  } else if (def.emission && typeof def.emission === "object") {
    const em = asRecord(def.emission);
    if (Number(em.attenuation_recovery ?? 0) <= 0) {
      em.attenuation_recovery = 25;
      fixedCount++;
    }
    const sigRec = Number(em.signature_recovery_permille ?? 75);
    if (sigRec <= 0 || sigRec >= 850) {
      em.signature_recovery_permille = Math.max(25, Math.min(500, sigRec || 75));
      fixedCount++;
    }
    def.emission = em;
  } else {
    const maxCells = Math.max(1, Number(def.max_range_cells ?? 60));
    if (Number(def.share_range_cells ?? 0) > maxCells) {
      def.share_range_cells = maxCells;
      fixedCount++;
    }
    if (Number(def.max_attenuation ?? 0) <= 0) {
      def.max_attenuation = 25;
      fixedCount++;
    }
    if (Array.isArray(def.signature)) {
      for (const rawRow of def.signature) {
        const row = asRecord(rawRow);
        const mov = Number(row.moving_permille ?? 1000);
        const stp = Number(row.stopped_permille ?? 1000);
        if (stp > mov) {
          row.stopped_permille = mov;
          fixedCount++;
        }
      }
    }
  }

  entry.def = def;
  entries[entryId] = entry;
  clone.entries = entries;
  return { doc: clone as unknown as JsonValue, fixedCount };
}
