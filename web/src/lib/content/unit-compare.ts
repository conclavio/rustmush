// Pure DOM-free Side-by-Side Unit & Ship Comparison Workbench model
// (1:1 twin of Unity TacSimUnitCompareModel.cs).
import {
  CATALOG_DUEL_TARGET_PREFIX,
  DUEL_TARGET_PRESETS,
  buildDuelTargetFromCatalogEntry,
  simulateUnitDuel,
  type DuelSimulationResult,
} from "./combat-duel-sim";
import type { UnitCatalogEntry } from "./store";
import { computeShipPerformance, type UnitShipModel } from "./unit-ship-editor";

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
