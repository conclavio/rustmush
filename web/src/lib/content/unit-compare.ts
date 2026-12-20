// Pure DOM-free Side-by-Side Unit & Ship Comparison Workbench model
// (1:1 twin of Unity TacSimUnitCompareModel.cs).
import type { JsonValue } from "../proto";
import {
  CATALOG_DUEL_TARGET_PREFIX,
  DUEL_TARGET_PRESETS,
  buildDuelTargetFromCatalogEntry,
  simulateUnitDuel,
  type DuelSimulationResult,
} from "./combat-duel-sim";
import type { UnitCatalogEntry } from "./store";
import {
  computeShipPerformance,
  extractUnitShipModel,
  scaleUnitArmor,
  updateSectionInternals,
  updateUnitIdentity,
  type UnitShipModel,
} from "./unit-ship-editor";

export type ComparisonWinner = "left" | "right" | "tie";
export type ComparisonVerdict =
  | "left_advantage"
  | "right_advantage"
  | "even"
  | "mutual_stalemate";

export interface UnitComparisonMetricRow {
  key: string;
  label: string;
  unit: string;
  leftValue: number | null;
  rightValue: number | null;
  delta: number | null;
  deltaPct: number | null;
  higherIsBetter: boolean;
  winner: ComparisonWinner;
}

export interface UnitComparisonReport {
  leftUnitId: string;
  rightUnitId: string;
  leftLabel: string;
  rightLabel: string;
  leftClass: string;
  rightClass: string;
  rightIsExact: boolean;
  rangeM: number;
  facet: "front" | "side" | "rear";
  verdict: ComparisonVerdict;
  verdictSummary: string;
  leftDuel: DuelSimulationResult;
  rightDuel: DuelSimulationResult;
  metrics: UnitComparisonMetricRow[];
  leftWeapons: string[];
  rightWeapons: string[];
  leftSensors: string[];
  rightSensors: string[];
}

function round1(n: number): number {
  return Math.round(n * 10) / 10;
}

function round2(n: number): number {
  return Math.round(n * 100) / 100;
}

function defaultWeaponsForClass(unitClass: string, isShip: boolean): string[] {
  if (isShip || unitClass === "capital") {
    return ["tacsim.weapon.laser_mk1", "tacsim.weapon.autocannon_30"];
  }
  if (unitClass === "hauler") return ["tacsim.weapon.laser_mk1"];
  if (unitClass === "drone" || unitClass === "vehicle") return ["tacsim.weapon.autocannon_30"];
  if (unitClass === "walker") return ["tacsim.weapon.autocannon_30", "tacsim.weapon.laser_mk1"];
  return ["tacsim.weapon.cannon_105", "tacsim.weapon.mg_coax"];
}

/** Synthesize a comparable UnitShipModel from a built-in duel archetype preset. */
export function buildBenchmarkComparisonUnit(presetId: string): UnitShipModel {
  const preset =
    DUEL_TARGET_PRESETS.find((p) => p.id === presetId) ?? DUEL_TARGET_PRESETS[0]!;
  const isShip = preset.id === "dray" || preset.id === "corvette";
  const unitClass =
    preset.id === "dray"
      ? "hauler"
      : preset.id === "corvette"
        ? "capital"
        : preset.id === "biped_mk1"
          ? "walker"
          : preset.id === "scout_mk1"
            ? "vehicle"
            : "armour";
  const weapons = defaultWeaponsForClass(unitClass, isShip);
  const totalArmor = preset.armorFront + preset.armorSide * 2 + preset.armorRear;
  const frontW = Math.round((preset.frontWidthM ?? preset.targetRadiusM * 2) * 100);
  const sideW = Math.round((preset.sideWidthM ?? preset.targetRadiusM * 2) * 100);
  return {
    packId: `preset.${preset.id}`,
    unitId: `preset.${preset.id}`,
    label: preset.label,
    unitClass,
    isShip,
    sensorHeightCm: isShip ? 600 : 210,
    heatMax: isShip ? 220 : 120,
    heatDissipationPerS: isShip ? 28 : 16,
    note: "Built-in comparison archetype.",
    sections: [
      {
        id: "hull",
        internals: preset.internals,
        facets: [
          { id: "front", armor: preset.armorFront },
          { id: "left", armor: preset.armorSide },
          { id: "right", armor: preset.armorSide },
          { id: "rear", armor: preset.armorRear },
        ],
        consequences: [],
        struckThrough: null,
        totalArmor,
      },
    ],
    components: weapons.map((refId, index) => ({
      index,
      id: `mount_${index + 1}`,
      section: "hull",
      roleKind: "weapon",
      refId,
      coaxial: false,
    })),
    facetBands: [],
    silhouettes: [
      { band: "front", widthCm: frontW, heightCm: Math.max(120, Math.round(frontW * 0.65)) },
      { band: "left", widthCm: sideW, heightCm: Math.max(120, Math.round(frontW * 0.65)) },
      { band: "right", widthCm: sideW, heightCm: Math.max(120, Math.round(frontW * 0.65)) },
      { band: "rear", widthCm: frontW, heightCm: Math.max(120, Math.round(frontW * 0.65)) },
    ],
    mobilityKind: isShip ? "none" : unitClass === "walker" ? "legged" : "tracked",
    maxSpeedCms: isShip ? 0 : preset.id === "scout_mk1" ? 1900 : preset.id === "heavy_mk1" ? 950 : 1300,
    accelCms2: isShip ? 0 : 280,
    brakeCms2: isShip ? 0 : 420,
    turnRateMdegS: isShip ? 0 : 35000,
    reverseFactorPct: 50,
    hasLogistics: isShip,
    dryMassT: preset.id === "corvette" ? 1800 : preset.id === "dray" ? 420 : 0,
    berths: isShip ? 6 : 0,
    occupantAllowanceKg: 100,
    payloadCeilingKg: preset.id === "dray" ? 280000 : preset.id === "corvette" ? 90000 : 0,
    hasDrive: isShip,
    driveClass: isShip ? "fusion_torch" : "",
    accelMg: preset.id === "corvette" ? 350 : preset.id === "dray" ? 120 : 0,
    exhaustKms: isShip ? 120 : 0,
    landingAccelMg: isShip ? 250 : 0,
    stowage: [],
    hasInterior: false,
    interiorSpace: "",
    interiorRooms: [],
    interiorExits: [],
    totalArmor,
    totalInternals: preset.internals,
    maxSectionArmor: totalArmor,
  };
}

/** Build an estimated UnitShipModel from a catalog summary before full RPC load completes. */
export function buildComparisonUnitFromCatalog(entry: UnitCatalogEntry): UnitShipModel {
  const base = buildDuelTargetFromCatalogEntry(entry);
  const unitClass = entry.class || (entry.is_ship ? "ship" : "armour");
  const weapons = defaultWeaponsForClass(unitClass, entry.is_ship);
  return {
    ...base,
    unitClass,
    sensorHeightCm: entry.is_ship ? 600 : 210,
    heatMax: entry.is_ship ? 220 : 120,
    heatDissipationPerS: entry.is_ship ? 28 : 16,
    note: "Estimated from catalog summary.",
    components: weapons.map((refId, index) => ({
      index,
      id: `est_mount_${index + 1}`,
      section: "hull",
      roleKind: "weapon",
      refId,
      coaxial: false,
    })),
    mobilityKind: entry.is_ship ? "none" : "tracked",
    maxSpeedCms: entry.is_ship ? 0 : 1200,
    accelCms2: entry.is_ship ? 0 : 260,
    brakeCms2: entry.is_ship ? 0 : 400,
    turnRateMdegS: entry.is_ship ? 0 : 32000,
    dryMassT: entry.is_ship ? (entry.dry_mass_t || 600) : 0,
    berths: entry.is_ship ? 4 : 0,
    payloadCeilingKg: entry.is_ship ? 120000 : 0,
    driveClass: entry.is_ship ? "torch" : "",
    accelMg: entry.is_ship ? 180 : 0,
    exhaustKms: entry.is_ship ? 110 : 0,
    landingAccelMg: entry.is_ship ? 200 : 0,
    totalArmor: entry.total_armor || base.totalArmor,
    totalInternals: entry.total_internals || base.totalInternals,
    maxSectionArmor: entry.total_armor || base.totalArmor,
  };
}

/** Resolve a comparison opponent id (`catalog:<unit_id>` or benchmark preset id) to a UnitShipModel. */
export function resolveComparisonOpponent(
  targetId: string,
  catalogUnits: ReadonlyArray<UnitCatalogEntry>,
  loadedUnits: Record<string, UnitShipModel>,
): { unit: UnitShipModel; isExact: boolean } {
  if (targetId.startsWith(CATALOG_DUEL_TARGET_PREFIX)) {
    const uid = targetId.slice(CATALOG_DUEL_TARGET_PREFIX.length);
    const loaded = loadedUnits[uid];
    if (loaded) return { unit: loaded, isExact: true };
    const entry = catalogUnits.find((u) => u.unit_id === uid);
    if (entry) return { unit: buildComparisonUnitFromCatalog(entry), isExact: false };
  }
  return { unit: buildBenchmarkComparisonUnit(targetId), isExact: false };
}

function sumFrontArmor(unit: UnitShipModel): number {
  let total = 0;
  for (const sec of unit.sections) {
    for (const f of sec.facets) {
      if (f.id === "front") total += f.armor;
    }
  }
  return total;
}

function makeMetricRow(
  key: string,
  label: string,
  unit: string,
  leftValue: number | null,
  rightValue: number | null,
  higherIsBetter: boolean,
): UnitComparisonMetricRow {
  const l = leftValue !== null && Number.isFinite(leftValue) ? round2(leftValue) : null;
  const r = rightValue !== null && Number.isFinite(rightValue) ? round2(rightValue) : null;
  let delta: number | null = null;
  let deltaPct: number | null = null;
  let winner: ComparisonWinner = "tie";

  if (l !== null && r !== null) {
    delta = round2(l - r);
    if (Math.abs(r) > 0.0001) {
      deltaPct = round1(((l - r) / Math.abs(r)) * 100);
    }
    if (Math.abs(delta) > 0.005) {
      winner = higherIsBetter ? (l > r ? "left" : "right") : l < r ? "left" : "right";
    }
  } else if (l !== null && r === null) {
    winner = "left";
  } else if (l === null && r !== null) {
    winner = "right";
  }

  return {
    key,
    label,
    unit,
    leftValue: l,
    rightValue: r,
    delta,
    deltaPct,
    higherIsBetter,
    winner,
  };
}

/** Compare two UnitShipModels head-to-head across armor, internals, firepower, TTK, thermals, and mobility/drive. */
export function compareUnits(
  left: UnitShipModel,
  right: UnitShipModel,
  options: {
    rangeM?: number;
    facet?: "front" | "side" | "rear";
    rightIsExact?: boolean;
  } = {},
): UnitComparisonReport {
  const rangeM = Math.max(50, Math.min(4000, Math.round(options.rangeM ?? 1000)));
  const facet = options.facet ?? "front";
  const rightIsExact = options.rightIsExact ?? true;

  const leftDuel = simulateUnitDuel(left, {
    targetPresetId: right.unitId,
    rangeM,
    targetFacet: facet,
    targetUnit: right,
  });
  const rightDuel = simulateUnitDuel(right, {
    targetPresetId: left.unitId,
    rangeM,
    targetFacet: facet,
    targetUnit: left,
  });

  const leftWeapons = left.components.filter((c) => c.roleKind === "weapon").map((c) => c.refId);
  const rightWeapons = right.components.filter((c) => c.roleKind === "weapon").map((c) => c.refId);
  const leftSensors = left.components
    .filter((c) => c.roleKind === "sensor" || c.roleKind === "ecm" || c.roleKind === "eccm")
    .map((c) => c.refId);
  const rightSensors = right.components
    .filter((c) => c.roleKind === "sensor" || c.roleKind === "ecm" || c.roleKind === "eccm")
    .map((c) => c.refId);

  const metrics: UnitComparisonMetricRow[] = [
    makeMetricRow("total_armor", "Total Armor", "pts", left.totalArmor, right.totalArmor, true),
    makeMetricRow("front_armor", "Front Armor", "pts", sumFrontArmor(left), sumFrontArmor(right), true),
    makeMetricRow("total_internals", "Total Internals", "pts", left.totalInternals, right.totalInternals, true),
    makeMetricRow("weapon_count", "Weapon Mounts", "", leftWeapons.length, rightWeapons.length, true),
    makeMetricRow(
      "breach_dps",
      "Armor Breach DPS",
      "dps",
      leftDuel.totalArmorEffectiveDps,
      rightDuel.totalArmorEffectiveDps,
      true,
    ),
    makeMetricRow(
      "effective_dps",
      "Hull Effective DPS",
      "dps",
      leftDuel.totalEffectiveDps,
      rightDuel.totalEffectiveDps,
      true,
    ),
    makeMetricRow("ttk_s", "Head-to-Head TTK", "s", leftDuel.timeToKillS, rightDuel.timeToKillS, false),
    makeMetricRow("heat_max", "Thermal Capacity", "heat", left.heatMax ?? 0, right.heatMax ?? 0, true),
    makeMetricRow(
      "heat_dissipation",
      "Heat Dissipation",
      "/s",
      left.heatDissipationPerS ?? 0,
      right.heatDissipationPerS ?? 0,
      true,
    ),
  ];

  if (left.maxSpeedCms > 0 || right.maxSpeedCms > 0) {
    metrics.push(
      makeMetricRow(
        "top_speed_kmh",
        "Top Speed",
        "km/h",
        round1(left.maxSpeedCms * 0.036),
        round1(right.maxSpeedCms * 0.036),
        true,
      ),
    );
  }

  if (left.hasDrive || right.hasDrive || left.hasLogistics || right.hasLogistics) {
    const leftPerf = computeShipPerformance(left);
    const rightPerf = computeShipPerformance(right);
    metrics.push(
      makeMetricRow("delta_v_kms", "Loaded Delta-V", "km/s", leftPerf.loadedDeltaVKms, rightPerf.loadedDeltaVKms, true),
      makeMetricRow("effective_accel_g", "Loaded Accel", "g", leftPerf.effectiveAccelG, rightPerf.effectiveAccelG, true),
      makeMetricRow(
        "payload_t",
        "Payload Ceiling",
        "t",
        round1(left.payloadCeilingKg / 1000),
        round1(right.payloadCeilingKg / 1000),
        true,
      ),
    );
  }

  const lTtk = leftDuel.timeToKillS;
  const rTtk = rightDuel.timeToKillS;
  let verdict: ComparisonVerdict;
  let verdictSummary: string;
  if (lTtk === null && rTtk === null) {
    verdict = "mutual_stalemate";
    verdictSummary = `Mutual stalemate at ${rangeM} m (${facet}) — neither hull kills within range.`;
  } else if (lTtk !== null && rTtk === null) {
    verdict = "left_advantage";
    verdictSummary = `${left.label} wins duel at ${rangeM} m (${lTtk.toFixed(1)}s vs no kill).`;
  } else if (lTtk === null && rTtk !== null) {
    verdict = "right_advantage";
    verdictSummary = `${right.label} wins duel at ${rangeM} m (${rTtk.toFixed(1)}s vs no kill).`;
  } else {
    const margin = Math.max(0.5, Math.min(lTtk!, rTtk!) * 0.05);
    if (Math.abs(lTtk! - rTtk!) <= margin) {
      verdict = "even";
      verdictSummary = `Even duel at ${rangeM} m (${lTtk!.toFixed(1)}s vs ${rTtk!.toFixed(1)}s).`;
    } else if (lTtk! < rTtk!) {
      verdict = "left_advantage";
      verdictSummary = `${left.label} wins duel at ${rangeM} m (${lTtk!.toFixed(1)}s vs ${rTtk!.toFixed(1)}s).`;
    } else {
      verdict = "right_advantage";
      verdictSummary = `${right.label} wins duel at ${rangeM} m (${rTtk!.toFixed(1)}s vs ${lTtk!.toFixed(1)}s).`;
    }
  }

  return {
    leftUnitId: left.unitId,
    rightUnitId: right.unitId,
    leftLabel: left.label,
    rightLabel: right.label,
    leftClass: left.unitClass,
    rightClass: right.unitClass,
    rightIsExact,
    rangeM,
    facet,
    verdict,
    verdictSummary,
    leftDuel,
    rightDuel,
    metrics,
    leftWeapons,
    rightWeapons,
    leftSensors,
    rightSensors,
  };
}

/** Format a UnitComparisonReport as a Markdown table suitable for PR release notes. */
export function formatUnitComparisonMarkdown(report: UnitComparisonReport): string {
  const lines: string[] = [
    `### Unit Comparison: ${report.leftLabel} vs ${report.rightLabel} (${report.rangeM} m, ${report.facet})`,
    "",
    `**Verdict:** ${report.verdictSummary}${report.rightIsExact ? "" : " *(opponent estimated)*"}`,
    "",
    `| Metric | ${report.leftLabel} | ${report.rightLabel} | Delta |`,
    "| --- | ---: | ---: | ---: |",
  ];
  for (const row of report.metrics) {
    const suffix = row.unit ? ` ${row.unit}` : "";
    const lv = row.leftValue !== null ? `${row.leftValue}${suffix}` : "n/a";
    const rv = row.rightValue !== null ? `${row.rightValue}${suffix}` : "n/a";
    const dv =
      row.delta !== null
        ? `${row.delta > 0 ? "+" : ""}${row.delta}${suffix}${row.deltaPct !== null ? ` (${row.deltaPct > 0 ? "+" : ""}${row.deltaPct}%)` : ""}`
        : "n/a";
    lines.push(`| ${row.label} | ${lv} | ${rv} | ${dv} |`);
  }
  return lines.join("\n");
}

export type UnitMatchupGoalMode = "parity" | "counter" | "survivor";

export type UnitMatchupFindingCode =
  | "UNARMED_OR_OUTRANGED"
  | "SEVERE_TTK_DEFICIT"
  | "SEVERE_TTK_OVERTUNE"
  | "THERMAL_OVERHEAT_BEFORE_KILL"
  | "AMMO_DRY_BEFORE_KILL"
  | "MUTUAL_STALEMATE";

export interface UnitMatchupFinding {
  code: UnitMatchupFindingCode;
  severity: "error" | "warn";
  autoFixable: boolean;
  message: string;
}

export interface UnitMatchupRangeBandRow {
  rangeM: number;
  bandLabel: string;
  verdict: ComparisonVerdict;
  leftTtkS: number | null;
  rightTtkS: number | null;
  ttkRatio: number | null;
}

export interface UnitMatchupParityOptions {
  rangeM?: number;
  facet?: "front" | "side" | "rear";
  goalMode?: UnitMatchupGoalMode;
  targetSurvivalS?: number;
  rightIsExact?: boolean;
}

export interface UnitMatchupParityReport {
  leftUnitId: string;
  rightUnitId: string;
  leftLabel: string;
  rightLabel: string;
  rangeM: number;
  facet: "front" | "side" | "rear";
  goalMode: UnitMatchupGoalMode;
  targetSurvivalS: number;
  verdict: ComparisonVerdict;
  leftTtkS: number | null;
  rightTtkS: number | null;
  ttkRatio: number | null;
  rangeBands: UnitMatchupRangeBandRow[];
  rangeBandsWon: number;
  rangeBandsEven: number;
  rangeBandsLost: number;
  errorCount: number;
  warnCount: number;
  autoFixableCount: number;
  matchupScore: number;
  grade: "A" | "B" | "C" | "D" | "F";
  meetsGoal: boolean;
  findings: UnitMatchupFinding[];
  summary: string;
}

export interface UnitMatchupAutoTuneResult {
  doc: JsonValue;
  changed: boolean;
  fixesApplied: number;
  tunedThermal: boolean;
  tunedHullScale: boolean;
  hullScaleFactor: number;
  heatDissipationBefore: number | null;
  heatDissipationAfter: number | null;
  actions: string[];
  beforeReport: UnitMatchupParityReport;
  afterReport: UnitMatchupParityReport;
}

function cmpOrdinalCompare(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function normalizeGoalMode(raw?: string): UnitMatchupGoalMode {
  if (raw === "counter" || raw === "survivor") return raw;
  return "parity";
}

function matchupGradeFromScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

const MATCHUP_RANGE_BANDS: ReadonlyArray<{ rangeM: number; label: string }> = [
  { rangeM: 500, label: "Close (500 m)" },
  { rangeM: 1000, label: "Mid (1000 m)" },
  { rangeM: 2000, label: "Long (2000 m)" },
];

/**
 * Evaluate a combat unit's head-to-head matchup against a rival or benchmark across
 * a 3-range tactical envelope (500 m / 1000 m / 2000 m) and audit TTK parity/counter/survivor
 * targets plus thermal & ammunition sustainability.
 */
export function analyzeUnitMatchupParity(
  left: UnitShipModel,
  right: UnitShipModel,
  options: UnitMatchupParityOptions = {},
): UnitMatchupParityReport {
  const rangeM = Math.max(50, Math.min(4000, Math.round(options.rangeM ?? 1000)));
  const facet = options.facet === "side" || options.facet === "rear" ? options.facet : "front";
  const goalMode = normalizeGoalMode(options.goalMode);
  const targetSurvivalS = Math.max(5, Math.min(300, Math.round(options.targetSurvivalS ?? 25)));
  const rightIsExact = options.rightIsExact ?? true;

  const primary = compareUnits(left, right, { rangeM, facet, rightIsExact });
  const leftTtkS = primary.leftDuel.timeToKillS;
  const rightTtkS = primary.rightDuel.timeToKillS;
  const ttkRatio =
    leftTtkS !== null && rightTtkS !== null && rightTtkS > 0
      ? round2(leftTtkS / rightTtkS)
      : null;

  const rangeBands: UnitMatchupRangeBandRow[] = [];
  let rangeBandsWon = 0;
  let rangeBandsEven = 0;
  let rangeBandsLost = 0;
  for (const b of MATCHUP_RANGE_BANDS) {
    const cmp = compareUnits(left, right, { rangeM: b.rangeM, facet, rightIsExact });
    const lT = cmp.leftDuel.timeToKillS;
    const rT = cmp.rightDuel.timeToKillS;
    const ratio = lT !== null && rT !== null && rT > 0 ? round2(lT / rT) : null;
    if (cmp.verdict === "left_advantage") rangeBandsWon++;
    else if (cmp.verdict === "even") rangeBandsEven++;
    else if (cmp.verdict === "right_advantage") rangeBandsLost++;
    rangeBands.push({
      rangeM: b.rangeM,
      bandLabel: b.label,
      verdict: cmp.verdict,
      leftTtkS: lT,
      rightTtkS: rT,
      ttkRatio: ratio,
    });
  }

  const findings: UnitMatchupFinding[] = [];
  if (leftTtkS === null && rightTtkS === null) {
    findings.push({
      code: "MUTUAL_STALEMATE",
      severity: "warn",
      autoFixable: false,
      message: `Neither ${left.label} nor ${right.label} can score a kill at ${rangeM} m (${facet}).`,
    });
  } else if (leftTtkS === null && rightTtkS !== null) {
    findings.push({
      code: "UNARMED_OR_OUTRANGED",
      severity: "error",
      autoFixable: false,
      message: `${left.label} cannot engage ${right.label} at ${rangeM} m while taking lethal fire (${rightTtkS.toFixed(1)}s).`,
    });
  }

  if (goalMode === "parity") {
    if (ttkRatio !== null && ttkRatio > 1.18) {
      findings.push({
        code: "SEVERE_TTK_DEFICIT",
        severity: "error",
        autoFixable: true,
        message: `${left.label} trails parity vs ${right.label} (ratio ${ttkRatio.toFixed(2)} > 1.18: ${leftTtkS!.toFixed(1)}s vs ${rightTtkS!.toFixed(1)}s).`,
      });
    } else if (ttkRatio !== null && ttkRatio < 0.85) {
      findings.push({
        code: "SEVERE_TTK_OVERTUNE",
        severity: "warn",
        autoFixable: true,
        message: `${left.label} outclasses parity target vs ${right.label} (ratio ${ttkRatio.toFixed(2)} < 0.85: ${leftTtkS!.toFixed(1)}s vs ${rightTtkS!.toFixed(1)}s).`,
      });
    }
  } else if (goalMode === "counter") {
    if (ttkRatio !== null && ttkRatio > 0.85) {
      findings.push({
        code: "SEVERE_TTK_DEFICIT",
        severity: "error",
        autoFixable: true,
        message: `${left.label} fails counter goal vs ${right.label} (ratio ${ttkRatio.toFixed(2)} > 0.85: ${leftTtkS!.toFixed(1)}s vs ${rightTtkS!.toFixed(1)}s).`,
      });
    }
  } else if (goalMode === "survivor") {
    if (rightTtkS !== null && rightTtkS < targetSurvivalS) {
      findings.push({
        code: "SEVERE_TTK_DEFICIT",
        severity: "error",
        autoFixable: true,
        message: `${left.label} survives only ${rightTtkS.toFixed(1)}s against ${right.label} (target >= ${targetSurvivalS}s).`,
      });
    }
  }

  const overheatS = primary.leftDuel.overheatTimeS;
  if (overheatS !== null && (leftTtkS === null || overheatS < leftTtkS)) {
    findings.push({
      code: "THERMAL_OVERHEAT_BEFORE_KILL",
      severity: "warn",
      autoFixable: true,
      message: `${left.label} overheats in ${overheatS.toFixed(1)}s before finishing ${right.label} (+${primary.leftDuel.netHeatPerSec.toFixed(1)} heat/s).`,
    });
  }

  if (primary.leftDuel.runsDryBeforeKill) {
    findings.push({
      code: "AMMO_DRY_BEFORE_KILL",
      severity: "warn",
      autoFixable: false,
      message: `${left.label} runs dry of ammunition before defeating ${right.label} at ${rangeM} m.`,
    });
  }

  findings.sort((a, b) => {
    const sa = a.severity === "error" ? 0 : 1;
    const sb = b.severity === "error" ? 0 : 1;
    if (sa !== sb) return sa - sb;
    return cmpOrdinalCompare(a.code, b.code);
  });

  let errorCount = 0;
  let warnCount = 0;
  let autoFixableCount = 0;
  let penalty = 0;
  for (const f of findings) {
    if (f.severity === "error") errorCount++;
    else warnCount++;
    if (f.autoFixable) autoFixableCount++;
    if (f.code === "UNARMED_OR_OUTRANGED") penalty += 40;
    else if (f.code === "SEVERE_TTK_DEFICIT") penalty += 32;
    else if (f.code === "SEVERE_TTK_OVERTUNE") penalty += 15;
    else if (f.code === "THERMAL_OVERHEAT_BEFORE_KILL") penalty += 14;
    else if (f.code === "AMMO_DRY_BEFORE_KILL") penalty += 12;
    else if (f.code === "MUTUAL_STALEMATE") penalty += 20;
  }

  const matchupScore = Math.max(0, 100 - Math.min(100, penalty));
  const grade = matchupGradeFromScore(matchupScore);
  const hasOvertune = findings.some((f) => f.code === "SEVERE_TTK_OVERTUNE");
  const meetsGoal = errorCount === 0 && !hasOvertune;
  const summary = `Grade ${grade} (${matchupScore}%): ${goalMode} vs ${right.label} at ${rangeM} m (${facet}) | Bands ${rangeBandsWon}W/${rangeBandsEven}E/${rangeBandsLost}L`;

  return {
    leftUnitId: left.unitId,
    rightUnitId: right.unitId,
    leftLabel: left.label,
    rightLabel: right.label,
    rangeM,
    facet,
    goalMode,
    targetSurvivalS,
    verdict: primary.verdict,
    leftTtkS,
    rightTtkS,
    ttkRatio,
    rangeBands,
    rangeBandsWon,
    rangeBandsEven,
    rangeBandsLost,
    errorCount,
    warnCount,
    autoFixableCount,
    matchupScore,
    grade,
    meetsGoal,
    findings,
    summary,
  };
}

/**
 * 1-click strictly idempotent Combat Unit matchup counter-tuner: fixes thermal
 * dissipation bottlenecks and scales armor & internals proportionally so the
 * edited unit hits its parity, counter, or survivor TTK target cleanly in 1 pass.
 */
export function autoTuneUnitDocForMatchup(
  doc: JsonValue,
  right: UnitShipModel,
  options: UnitMatchupParityOptions = {},
): UnitMatchupAutoTuneResult {
  const initialLeft = extractUnitShipModel(doc);
  if (!initialLeft) {
    const emptyRep = analyzeUnitMatchupParity(right, right, options);
    return {
      doc,
      changed: false,
      fixesApplied: 0,
      tunedThermal: false,
      tunedHullScale: false,
      hullScaleFactor: 1,
      heatDissipationBefore: null,
      heatDissipationAfter: null,
      actions: [],
      beforeReport: emptyRep,
      afterReport: emptyRep,
    };
  }

  const beforeReport = analyzeUnitMatchupParity(initialLeft, right, options);
  const heatDissipationBefore = initialLeft.heatDissipationPerS;
  if (beforeReport.autoFixableCount === 0) {
    return {
      doc,
      changed: false,
      fixesApplied: 0,
      tunedThermal: false,
      tunedHullScale: false,
      hullScaleFactor: 1,
      heatDissipationBefore,
      heatDissipationAfter: heatDissipationBefore,
      actions: [],
      beforeReport,
      afterReport: beforeReport,
    };
  }

  let curDoc = doc;
  let tunedThermal = false;
  let tunedHullScale = false;
  let hullScaleFactor = 1;
  let heatDissipationAfter = heatDissipationBefore;
  const actions: string[] = [];

  const primaryBefore = compareUnits(initialLeft, right, {
    rangeM: beforeReport.rangeM,
    facet: beforeReport.facet,
    rightIsExact: options.rightIsExact ?? true,
  });

  // Pass 1: Fix thermal overheat before kill
  if (beforeReport.findings.some((f) => f.code === "THERMAL_OVERHEAT_BEFORE_KILL")) {
    const curDiss = initialLeft.heatDissipationPerS ?? 0;
    const nextDiss = Math.max(
      curDiss + 1,
      Math.ceil(curDiss + Math.max(1, primaryBefore.leftDuel.netHeatPerSec) + 1),
    );
    const curHeatMax = initialLeft.heatMax ?? 0;
    const nextHeatMax = Math.max(curHeatMax, Math.max(100, nextDiss * 4));
    curDoc = updateUnitIdentity(curDoc, {
      heatDissipationPerS: nextDiss,
      heatMax: nextHeatMax,
    });
    tunedThermal = true;
    heatDissipationAfter = nextDiss;
    actions.push(
      `Raised thermal dissipation to ${nextDiss}/s (capacity ${nextHeatMax}) to eliminate combat overheat.`,
    );
  }

  // Pass 2: Scale armor & internals proportionally to achieve TTK goal
  const curLeft = extractUnitShipModel(curDoc) ?? initialLeft;
  const midReport = analyzeUnitMatchupParity(curLeft, right, options);
  const needsScale = midReport.findings.some(
    (f) => f.code === "SEVERE_TTK_DEFICIT" || f.code === "SEVERE_TTK_OVERTUNE",
  );
  if (needsScale && midReport.rightTtkS !== null && midReport.rightTtkS > 0) {
    let desiredRightTtkS: number | null = null;
    if (midReport.goalMode === "parity" && midReport.leftTtkS !== null) {
      desiredRightTtkS = midReport.leftTtkS;
    } else if (midReport.goalMode === "counter" && midReport.leftTtkS !== null) {
      desiredRightTtkS = midReport.leftTtkS * 1.25;
    } else if (midReport.goalMode === "survivor") {
      desiredRightTtkS = midReport.targetSurvivalS * 1.05;
    }

    if (desiredRightTtkS !== null && desiredRightTtkS > 0) {
      const rawFactor = desiredRightTtkS / midReport.rightTtkS;
      const clampedFactor = round2(Math.max(0.25, Math.min(4.0, rawFactor)));
      if (Math.abs(clampedFactor - 1.0) >= 0.02) {
        let candidateDoc = scaleUnitArmor(curDoc, clampedFactor);
        for (const sec of curLeft.sections) {
          const nextInt = Math.max(40, Math.round(sec.internals * clampedFactor));
          if (nextInt !== sec.internals) {
            candidateDoc = updateSectionInternals(candidateDoc, sec.id, nextInt);
          }
        }
        const candLeft = extractUnitShipModel(candidateDoc);
        if (candLeft) {
          const candRep = analyzeUnitMatchupParity(candLeft, right, options);
          if (
            candRep.matchupScore > midReport.matchupScore ||
            candRep.meetsGoal !== midReport.meetsGoal
          ) {
            curDoc = candidateDoc;
            tunedHullScale = true;
            hullScaleFactor = clampedFactor;
            actions.push(
              `Scaled armor and section internals by ${clampedFactor.toFixed(2)}x to hit ${midReport.goalMode} target vs ${right.label}.`,
            );
          }
        }
      }
    }
  }

  const finalLeft = extractUnitShipModel(curDoc) ?? initialLeft;
  const afterReport = analyzeUnitMatchupParity(finalLeft, right, options);
  const fixesApplied = (tunedThermal ? 1 : 0) + (tunedHullScale ? 1 : 0);
  const changed = fixesApplied > 0;

  return {
    doc: changed ? curDoc : doc,
    changed,
    fixesApplied,
    tunedThermal,
    tunedHullScale,
    hullScaleFactor,
    heatDissipationBefore,
    heatDissipationAfter,
    actions,
    beforeReport,
    afterReport,
  };
}
