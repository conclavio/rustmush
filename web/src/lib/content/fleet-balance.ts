// Fleet & Combat Unit Balance Comparison Matrix, Class Percentile Analytics,
// Anomaly Detector, and SVG Scatter Plot Geometry (Content Studio PR 18).
import type { JsonValue } from "../proto";
import type { UnitCatalogEntry } from "./store";
import type { UnitShipModel } from "./unit-ship-editor";

export type BalanceAxisPreset = "armor_vs_internals" | "armor_vs_mass" | "weapons_vs_armor";

export interface FleetBalanceRow {
  unitId: string;
  label: string;
  unitClass: string;
  isShip: boolean;
  totalArmor: number;
  totalInternals: number;
  totalEhp: number;
  weaponCount: number;
  sectionCount: number;
  interiorRoomCount: number;
  dryMassT: number;
  armorInternalsRatio: number;
  isActiveDraft: boolean;
  anomalies: string[];
  plotX: number;
  plotY: number;
}

export interface FleetBalanceReport {
  rows: FleetBalanceRow[];
  activeRow: FleetBalanceRow | null;
  classMedianArmor: number;
  activeArmorPercentile: number;
  activeVsClassMedianPct: number;
  xLabel: string;
  yLabel: string;
  maxX: number;
  maxY: number;
  anomalyCount: number;
}

function median(values: number[]): number {
  if (values.length === 0) return 0;
  const sorted = [...values].sort((a, b) => a - b);
  const mid = Math.floor(sorted.length / 2);
  if (sorted.length % 2 === 1) return sorted[mid]!;
  return (sorted[mid - 1]! + sorted[mid]!) / 2;
}

/**
 * Build a live cross-fleet balance comparison merging `catalog.units` with
 * the currently edited `UnitShipModel` draft (so unsaved edits move live on
 * the scatter plot and update class percentiles immediately).
 */
export function buildFleetBalanceReport(
  catalogUnits: UnitCatalogEntry[],
  activeModel: UnitShipModel | null,
  axisPreset: BalanceAxisPreset = "armor_vs_internals",
): FleetBalanceReport {
  const byId = new Map<string, Omit<FleetBalanceRow, "anomalies" | "plotX" | "plotY">>();

  for (const u of catalogUnits) {
    const ratio = u.total_internals > 0 ? Math.round((u.total_armor / u.total_internals) * 100) / 100 : 0;
    byId.set(u.unit_id, {
      unitId: u.unit_id,
      label: u.label,
      unitClass: u.class,
      isShip: u.is_ship,
      totalArmor: u.total_armor,
      totalInternals: u.total_internals,
      totalEhp: u.total_armor + u.total_internals,
      weaponCount: u.weapon_count,
      sectionCount: u.section_count,
      interiorRoomCount: u.interior_room_count,
      dryMassT: u.dry_mass_t,
      armorInternalsRatio: ratio,
      isActiveDraft: false,
    });
  }

  if (activeModel) {
    const weaponCount = activeModel.components.filter((c) => c.roleKind === "weapon").length;
    const ratio =
      activeModel.totalInternals > 0
        ? Math.round((activeModel.totalArmor / activeModel.totalInternals) * 100) / 100
        : 0;
    byId.set(activeModel.unitId, {
      unitId: activeModel.unitId,
      label: activeModel.label,
      unitClass: activeModel.unitClass,
      isShip: activeModel.isShip,
      totalArmor: activeModel.totalArmor,
      totalInternals: activeModel.totalInternals,
      totalEhp: activeModel.totalArmor + activeModel.totalInternals,
      weaponCount,
      sectionCount: activeModel.sections.length,
      interiorRoomCount: activeModel.interiorRooms.length,
      dryMassT: activeModel.dryMassT,
      armorInternalsRatio: ratio,
      isActiveDraft: true,
    });
  }

  const rawRows = [...byId.values()];

  // Compute per-class armor medians for outlier detection
  const classArmors = new Map<string, number[]>();
  for (const r of rawRows) {
    const arr = classArmors.get(r.unitClass) ?? [];
    arr.push(r.totalArmor);
    classArmors.set(r.unitClass, arr);
  }
  const classMedians = new Map<string, number>();
  for (const [cls, vals] of classArmors.entries()) {
    classMedians.set(cls, median(vals));
  }

  const xLabel =
    axisPreset === "armor_vs_mass"
      ? "Dry Mass (t)"
      : axisPreset === "weapons_vs_armor"
        ? "Weapon Hardpoints"
        : "Internals";
  const yLabel = "Total Armor";

  const xVal = (r: Omit<FleetBalanceRow, "anomalies" | "plotX" | "plotY">): number => {
    if (axisPreset === "armor_vs_mass") return r.dryMassT;
    if (axisPreset === "weapons_vs_armor") return r.weaponCount;
    return r.totalInternals;
  };
  const yVal = (r: Omit<FleetBalanceRow, "anomalies" | "plotX" | "plotY">): number => r.totalArmor;

  const maxX = Math.max(1, ...rawRows.map(xVal));
  const maxY = Math.max(1, ...rawRows.map(yVal));

  // Plot viewport: X in [36, 304], Y in [156 (bottom), 16 (top)]
  const rows: FleetBalanceRow[] = rawRows.map((r) => {
    const anomalies: string[] = [];
    const med = classMedians.get(r.unitClass) ?? 0;
    if (med > 0 && r.totalArmor > med * 2.2) {
      anomalies.push(`Armor ${(r.totalArmor / med).toFixed(1)}x class median`);
    }
    if (!r.isShip && r.weaponCount === 0 && !isUnarmedByDesign(r)) {
      anomalies.push("Combat unit has 0 mounted weapons");
    }
    if (r.isShip && r.interiorRoomCount === 0 && !/relay/i.test(r.unitId)) {
      anomalies.push("Spacecraft has no authored interior rooms");
    }
    const px = 36 + (xVal(r) / maxX) * 268;
    const py = 156 - (yVal(r) / maxY) * 140;
    return {
      ...r,
      anomalies,
      plotX: Math.round(px * 10) / 10,
      plotY: Math.round(py * 10) / 10,
    };
  });

  rows.sort(
    (a, b) =>
      b.totalEhp - a.totalEhp ||
      a.label.localeCompare(b.label) ||
      a.unitId.localeCompare(b.unitId),
  );

  const activeRow = rows.find((r) => r.isActiveDraft) ?? null;
  let classMedianArmor = 0;
  let activeArmorPercentile = 0;
  let activeVsClassMedianPct = 0;

  if (activeRow) {
    const peers = rows.filter((r) => r.unitClass === activeRow.unitClass);
    classMedianArmor = Math.round(median(peers.map((p) => p.totalArmor)));
    const belowOrEq = peers.filter((p) => p.totalArmor <= activeRow.totalArmor).length;
    activeArmorPercentile = peers.length > 0 ? Math.round((belowOrEq / peers.length) * 100) : 100;
    activeVsClassMedianPct =
      classMedianArmor > 0
        ? Math.round(((activeRow.totalArmor - classMedianArmor) / classMedianArmor) * 100)
        : 0;
  }

  const anomalyCount = rows.reduce((sum, r) => sum + r.anomalies.length, 0);

  return {
    rows,
    activeRow,
    classMedianArmor,
    activeArmorPercentile,
    activeVsClassMedianPct,
    xLabel,
    yLabel,
    maxX,
    maxY,
    anomalyCount,
  };
}

function escapeMarkdownCell(text: string): string {
  return text
    .replace(/\\/g, "\\\\")
    .replace(/\|/g, "\\|")
    .replace(/\r?\n/g, " ")
    .trim();
}

/** Export the fleet balance comparison matrix as a clean Markdown table. */
export function exportFleetBalanceMarkdown(report: FleetBalanceReport): string {
  const lines: string[] = [
    "| Unit | Class | Role | Armor | Internals | EHP | Weapons | Dry Mass (t) | Notes |",
    "| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | --- |",
  ];
  for (const r of report.rows) {
    const marker = r.isActiveDraft ? " (Draft)" : "";
    const role = r.isShip ? "Ship" : "Unit";
    const safeLabel = escapeMarkdownCell(r.label);
    const safeClass = escapeMarkdownCell(r.unitClass);
    const notes = escapeMarkdownCell(r.anomalies.length > 0 ? r.anomalies.join("; ") : "OK");
    lines.push(
      `| ${safeLabel}${marker} | ${safeClass} | ${role} | ${r.totalArmor} | ${r.totalInternals} | ${r.totalEhp} | ${r.weaponCount} | ${r.dryMassT} | ${notes} |`,
    );
  }
  return lines.join("\n");
}

export type FleetClassBalanceGrade = "A" | "B" | "C" | "D";
export type ActiveDraftTierVerdict = "within_band" | "overtuned" | "undertuned" | "unique_in_class";

export interface FleetClassTierSummary {
  unitClass: string;
  unitCount: number;
  medianArmor: number;
  medianInternals: number;
  medianEhp: number;
  minEhp: number;
  maxEhp: number;
  spreadRatio: number;
  overtunedIds: string[];
  undertunedIds: string[];
  balanceGrade: FleetClassBalanceGrade;
}

export interface FleetClassTierAuditReport {
  classes: FleetClassTierSummary[];
  activeClass: string | null;
  activeEhp: number;
  peerMedianArmor: number;
  peerMedianInternals: number;
  peerMedianEhp: number;
  activeEhpDeltaPct: number;
  activeVerdict: ActiveDraftTierVerdict;
  recommendedArmorScalePct: number;
  recommendedInternalsScalePct: number;
  totalOvertuned: number;
  totalUndertuned: number;
  fleetBalanceScore: number;
}

function roundIntAwayFleet(v: number): number {
  return v >= 0 ? Math.floor(v + 0.5) : -Math.floor(-v + 0.5);
}

function round2AwayFleet(v: number): number {
  return Math.floor(v * 100 + 0.5) / 100;
}

/**
 * Audit per-class EHP/armor/internals tier spread, detect overtuned/undertuned
 * power-creep outliers, and compute peer-median normalization targets for the active draft.
 */
export function auditFleetClassTiers(report: FleetBalanceReport): FleetClassTierAuditReport {
  const byClass = new Map<string, FleetBalanceRow[]>();
  for (const r of report.rows) {
    const arr = byClass.get(r.unitClass) ?? [];
    arr.push(r);
    byClass.set(r.unitClass, arr);
  }

  const classNames = [...byClass.keys()].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  const classes: FleetClassTierSummary[] = [];
  let totalOvertuned = 0;
  let totalUndertuned = 0;

  for (const cls of classNames) {
    const members = byClass.get(cls)!;
    const medianArmor = roundIntAwayFleet(median(members.map((m) => m.totalArmor)));
    const medianInternals = roundIntAwayFleet(median(members.map((m) => m.totalInternals)));
    const medianEhp = roundIntAwayFleet(median(members.map((m) => m.totalEhp)));
    const ehps = members.map((m) => m.totalEhp);
    const minEhp = Math.min(...ehps);
    const maxEhp = Math.max(...ehps);
    const spreadRatio = minEhp > 0 ? round2AwayFleet(maxEhp / minEhp) : 0;

    const overThreshold = roundIntAwayFleet(medianEhp * 1.4);
    const underThreshold = roundIntAwayFleet(medianEhp * 0.65);
    const overtunedIds = members
      .filter((m) => m.totalEhp > overThreshold)
      .map((m) => m.unitId)
      .sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
    const undertunedIds = members
      .filter((m) => m.totalEhp < underThreshold)
      .map((m) => m.unitId)
      .sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));

    totalOvertuned += overtunedIds.length;
    totalUndertuned += undertunedIds.length;

    const outliers = overtunedIds.length + undertunedIds.length;
    const balanceGrade: FleetClassBalanceGrade =
      members.length <= 1
        ? "A"
        : outliers === 0 && spreadRatio <= 1.8
          ? "A"
          : outliers <= 1 && spreadRatio <= 2.4
            ? "B"
            : spreadRatio <= 3.2
              ? "C"
              : "D";

    classes.push({
      unitClass: cls,
      unitCount: members.length,
      medianArmor,
      medianInternals,
      medianEhp,
      minEhp,
      maxEhp,
      spreadRatio,
      overtunedIds,
      undertunedIds,
      balanceGrade,
    });
  }

  const active = report.activeRow;
  let activeClass: string | null = null;
  let activeEhp = 0;
  let peerMedianArmor = 0;
  let peerMedianInternals = 0;
  let peerMedianEhp = 0;
  let activeEhpDeltaPct = 0;
  let activeVerdict: ActiveDraftTierVerdict = "unique_in_class";
  let recommendedArmorScalePct = 0;
  let recommendedInternalsScalePct = 0;

  if (active) {
    activeClass = active.unitClass;
    activeEhp = active.totalEhp;
    const peersWithoutActive = report.rows.filter(
      (r) => r.unitClass === active.unitClass && !r.isActiveDraft,
    );
    if (peersWithoutActive.length === 0) {
      peerMedianArmor = active.totalArmor;
      peerMedianInternals = active.totalInternals;
      peerMedianEhp = active.totalEhp;
      activeVerdict = "unique_in_class";
    } else {
      peerMedianArmor = roundIntAwayFleet(median(peersWithoutActive.map((p) => p.totalArmor)));
      peerMedianInternals = roundIntAwayFleet(
        median(peersWithoutActive.map((p) => p.totalInternals)),
      );
      peerMedianEhp = peerMedianArmor + peerMedianInternals;
      activeEhpDeltaPct =
        peerMedianEhp > 0
          ? roundIntAwayFleet(((activeEhp - peerMedianEhp) / peerMedianEhp) * 100)
          : 0;
      activeVerdict =
        activeEhpDeltaPct > 40
          ? "overtuned"
          : activeEhpDeltaPct < -35
            ? "undertuned"
            : "within_band";
      recommendedArmorScalePct =
        active.totalArmor > 0 && peerMedianArmor > 0
          ? roundIntAwayFleet(((peerMedianArmor - active.totalArmor) / active.totalArmor) * 100)
          : 0;
      recommendedInternalsScalePct =
        active.totalInternals > 0 && peerMedianInternals > 0
          ? roundIntAwayFleet(
              ((peerMedianInternals - active.totalInternals) / active.totalInternals) * 100,
            )
          : 0;
    }
  }

  const fleetBalanceScore = Math.max(
    0,
    Math.min(100, 100 - totalOvertuned * 14 - totalUndertuned * 10 - report.anomalyCount * 6),
  );

  return {
    classes,
    activeClass,
    activeEhp,
    peerMedianArmor,
    peerMedianInternals,
    peerMedianEhp,
    activeEhpDeltaPct,
    activeVerdict,
    recommendedArmorScalePct,
    recommendedInternalsScalePct,
    totalOvertuned,
    totalUndertuned,
    fleetBalanceScore,
  };
}

function allocateProportionally(weights: number[], targetTotal: number): number[] {
  const n = weights.length;
  if (n === 0) return [];
  const safeTarget = Math.max(n, Math.round(targetTotal));
  const sumW = weights.reduce((s, w) => s + Math.max(1, w), 0);
  const raw = weights.map((w, idx) => {
    const exact = (Math.max(1, w) * safeTarget) / sumW;
    const base = Math.max(1, Math.floor(exact));
    return { idx, base, rem: exact - Math.floor(exact) };
  });
  let sumBase = raw.reduce((s, r) => s + r.base, 0);
  if (sumBase < safeTarget) {
    const order = [...raw].sort((a, b) => b.rem - a.rem || a.idx - b.idx);
    let diff = safeTarget - sumBase;
    for (let i = 0; i < diff; i++) {
      order[i % order.length]!.base += 1;
    }
  } else if (sumBase > safeTarget) {
    const order = [...raw].sort((a, b) => a.rem - b.rem || b.idx - a.idx);
    let diff = sumBase - safeTarget;
    for (let i = 0; i < order.length && diff > 0; i++) {
      const canDrop = Math.min(diff, order[i]!.base - 1);
      if (canDrop > 0) {
        order[i]!.base -= canDrop;
        diff -= canDrop;
      }
    }
  }
  return raw.map((r) => r.base);
}

/**
 * Proportionally normalize a unit's section internals and facet armor to exact
 * peer class median totals using deterministic largest-remainder rounding.
 */
export function normalizeUnitToClassBudget(
  doc: JsonValue,
  targetTotalArmor: number,
  targetTotalInternals: number,
): { doc: JsonValue; changedFields: number; newTotalArmor: number; newTotalInternals: number } {
  if (!doc || typeof doc !== "object" || Array.isArray(doc)) {
    return { doc, changedFields: 0, newTotalArmor: 0, newTotalInternals: 0 };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const entries =
    clone.entries && typeof clone.entries === "object" && !Array.isArray(clone.entries)
      ? (clone.entries as Record<string, unknown>)
      : null;
  if (!entries) return { doc, changedFields: 0, newTotalArmor: 0, newTotalInternals: 0 };

  let unitDef: Record<string, unknown> | null = null;
  for (const rawEntry of Object.values(entries)) {
    if (!rawEntry || typeof rawEntry !== "object" || Array.isArray(rawEntry)) continue;
    const entry = rawEntry as Record<string, unknown>;
    if (entry.kind === "unit" && entry.def && typeof entry.def === "object" && !Array.isArray(entry.def)) {
      unitDef = entry.def as Record<string, unknown>;
      break;
    }
  }
  if (!unitDef || !Array.isArray(unitDef.sections)) {
    return { doc, changedFields: 0, newTotalArmor: 0, newTotalInternals: 0 };
  }

  const sections = unitDef.sections.filter(
    (s): s is Record<string, unknown> => Boolean(s && typeof s === "object" && !Array.isArray(s)),
  );
  if (sections.length === 0) {
    return { doc, changedFields: 0, newTotalArmor: 0, newTotalInternals: 0 };
  }

  let changedFields = 0;
  let newTotalInternals = 0;
  let newTotalArmor = 0;

  if (targetTotalInternals > 0) {
    const intWeights = sections.map((s) =>
      typeof s.internals === "number" && Number.isFinite(s.internals) ? Math.max(1, s.internals) : 1,
    );
    const allocatedInts = allocateProportionally(intWeights, targetTotalInternals);
    for (let i = 0; i < sections.length; i++) {
      const sec = sections[i]!;
      const nextInt = allocatedInts[i]!;
      newTotalInternals += nextInt;
      if (sec.internals !== nextInt) {
        sec.internals = nextInt;
        changedFields++;
      }
    }
  }

  const allFacets: Record<string, unknown>[] = [];
  const facetWeights: number[] = [];
  for (const sec of sections) {
    if (!Array.isArray(sec.facets)) continue;
    for (const f of sec.facets) {
      if (!f || typeof f !== "object" || Array.isArray(f)) continue;
      const fac = f as Record<string, unknown>;
      const w =
        typeof fac.armor === "number" && Number.isFinite(fac.armor)
          ? Math.max(1, fac.armor)
          : typeof fac.armor_max === "number" && Number.isFinite(fac.armor_max)
            ? Math.max(1, fac.armor_max)
            : 1;
      allFacets.push(fac);
      facetWeights.push(w);
    }
  }

  if (allFacets.length > 0 && targetTotalArmor > 0) {
    const allocatedArmor = allocateProportionally(facetWeights, targetTotalArmor);
    for (let i = 0; i < allFacets.length; i++) {
      const fac = allFacets[i]!;
      const nextArm = allocatedArmor[i]!;
      newTotalArmor += nextArm;
      const prevArm = typeof fac.armor === "number" ? fac.armor : fac.armor_max;
      if (prevArm !== nextArm) {
        if (typeof fac.armor === "number" || typeof fac.armor_max !== "number") {
          fac.armor = nextArm;
        }
        if (typeof fac.armor_max === "number") {
          fac.armor_max = nextArm;
        }
        changedFields++;
      }
    }
  }

  return {
    doc: changedFields > 0 ? (clone as JsonValue) : doc,
    changedFields,
    newTotalArmor,
    newTotalInternals,
  };
}

export type FleetRoleId =
  | "bulk_freight"
  | "orbital_escort"
  | "heavy_armour"
  | "light_recon"
  | "assault_walker"
  | "autonomous_drone";

export type FleetCoverageFindingCode =
  | "MISSING_FLEET_ROLE"
  | "ZERO_MASS_UNIT"
  | "UNARMED_COMBAT_UNIT"
  | "SHIP_MISSING_INTERIOR"
  | "EXTREME_ARMOR_RATIO";

export interface FleetRoleCoverageRow {
  roleId: FleetRoleId;
  label: string;
  recommendedWizardArchetype: string;
  covered: boolean;
  unitCount: number;
  unitIds: string[];
  avgEhp: number;
  avgMassT: number;
}

export interface FleetRosterCoverageFinding {
  code: FleetCoverageFindingCode;
  severity: "error" | "warn";
  unitId: string;
  roleId: string;
  recommendedArchetype: string;
  message: string;
}

export interface FleetRosterCoverageReport {
  totalUnitCount: number;
  shipCount: number;
  groundUnitCount: number;
  totalFleetEhp: number;
  avgShipDryMassT: number;
  avgGroundEhp: number;
  coveredRoleCount: number;
  totalRoleCount: number;
  roleCoveragePct: number;
  missingWizardArchetypes: string[];
  roles: FleetRoleCoverageRow[];
  findings: FleetRosterCoverageFinding[];
  errorCount: number;
  warnCount: number;
  score: number;
  grade: "A" | "B" | "C" | "D" | "F";
  readyForCampaign: boolean;
  summary: string;
}

function cmpOrdinalFleet(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function round1AwayFleet(v: number): number {
  return v >= 0 ? Math.floor(v * 10 + 0.5) / 10 : -Math.floor(-v * 10 + 0.5) / 10;
}

function gradeFromFleetScore(score: number): "A" | "B" | "C" | "D" | "F" {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 70) return "C";
  if (score >= 60) return "D";
  return "F";
}

interface FleetRoleDef {
  roleId: FleetRoleId;
  label: string;
  wizardArchetype: string;
  matches: (r: FleetBalanceRow) => boolean;
}

const CANONICAL_FLEET_ROLES: ReadonlyArray<FleetRoleDef> = [
  {
    roleId: "bulk_freight",
    label: "Bulk Freighter",
    wizardArchetype: "bulk_hauler",
    matches: (r) => r.isShip && r.unitClass.toLowerCase() === "hauler",
  },
  {
    roleId: "orbital_escort",
    label: "Orbital Escort",
    wizardArchetype: "corvette",
    matches: (r) =>
      r.isShip &&
      (r.unitClass.toLowerCase() === "capital" ||
        (r.unitClass.toLowerCase() !== "hauler" && r.weaponCount >= 2)),
  },
  {
    roleId: "heavy_armour",
    label: "Heavy Armour",
    wizardArchetype: "line_tank",
    matches: (r) => !r.isShip && r.unitClass.toLowerCase() === "armour" && r.totalArmor >= 200,
  },
  {
    roleId: "light_recon",
    label: "Light Recon",
    wizardArchetype: "scout_recon",
    matches: (r) =>
      !r.isShip &&
      (r.unitClass.toLowerCase() === "armour" || r.unitClass.toLowerCase() === "vehicle") &&
      r.totalArmor < 200 &&
      r.weaponCount >= 1,
  },
  {
    roleId: "assault_walker",
    label: "Assault Walker",
    wizardArchetype: "assault_biped",
    matches: (r) => !r.isShip && r.unitClass.toLowerCase() === "walker",
  },
  {
    roleId: "autonomous_drone",
    label: "Autonomous Drone",
    wizardArchetype: "drone",
    matches: (r) => !r.isShip && r.unitClass.toLowerCase() === "drone",
  },
];

const UTILITY_GROUND_UNIT_RE = /(target|tender|prospector|wrecker|crawler|conduct)/i;
const RELAY_SHIP_RE = /relay/i;

/** Stations, drones and the utility and proving rigs carry no guns. */
function isUnarmedByDesign(row: { unitId: string; unitClass: string }): boolean {
  const unitClass = row.unitClass.toLowerCase();
  return unitClass === "station" || unitClass === "drone" || UTILITY_GROUND_UNIT_RE.test(row.unitId);
}

/**
 * Audit campaign fleet roster coverage across the 6 canonical spacecraft and ground
 * combat roles, flag missing wizard archetypes and structural hull/weapon anomalies,
 * and score overall campaign fleet readiness.
 */
export function auditFleetRosterCoverage(
  report: FleetBalanceReport,
): FleetRosterCoverageReport {
  const rows = [...report.rows].sort((a, b) => cmpOrdinalFleet(a.unitId, b.unitId));
  const roles: FleetRoleCoverageRow[] = [];
  const findings: FleetRosterCoverageFinding[] = [];
  const missingWizardArchetypes: string[] = [];

  for (const roleDef of CANONICAL_FLEET_ROLES) {
    const matched = rows.filter(roleDef.matches);
    const unitIds = matched.map((m) => m.unitId).sort(cmpOrdinalFleet);
    const avgEhp =
      matched.length > 0
        ? roundIntAwayFleet(matched.reduce((s, m) => s + m.totalEhp, 0) / matched.length)
        : 0;
    const avgMassT =
      matched.length > 0
        ? round1AwayFleet(matched.reduce((s, m) => s + m.dryMassT, 0) / matched.length)
        : 0;
    const covered = matched.length > 0;
    roles.push({
      roleId: roleDef.roleId,
      label: roleDef.label,
      recommendedWizardArchetype: roleDef.wizardArchetype,
      covered,
      unitCount: matched.length,
      unitIds,
      avgEhp,
      avgMassT,
    });
    if (!covered) {
      missingWizardArchetypes.push(roleDef.wizardArchetype);
      findings.push({
        code: "MISSING_FLEET_ROLE",
        severity: "warn",
        unitId: "",
        roleId: roleDef.roleId,
        recommendedArchetype: roleDef.wizardArchetype,
        message: `Fleet roster lacks a ${roleDef.label} design (scaffold via '${roleDef.wizardArchetype}' wizard preset).`,
      });
    }
  }

  let shipCount = 0;
  let shipMassSum = 0;
  let groundUnitCount = 0;
  let groundEhpSum = 0;
  let totalFleetEhp = 0;

  for (const r of rows) {
    totalFleetEhp += r.totalEhp;
    if (r.isShip) {
      shipCount += 1;
      shipMassSum += r.dryMassT;
    } else {
      groundUnitCount += 1;
      groundEhpSum += r.totalEhp;
    }

    const isUtilityGround = UTILITY_GROUND_UNIT_RE.test(r.unitId);
    const isRelayShip = RELAY_SHIP_RE.test(r.unitId);

    // The mass is part of the logistics block, which only ships and vehicles must have
    // (`UnitSpec::check` in crates/tacsim/src/definitions/unit.rs). The server sends 0 for the rest.
    if (r.dryMassT <= 0 && (r.isShip || r.unitClass.toLowerCase() === "vehicle")) {
      findings.push({
        code: "ZERO_MASS_UNIT",
        severity: "error",
        unitId: r.unitId,
        roleId: "",
        recommendedArchetype: "",
        message: `Unit '${r.unitId}' has non-positive dry mass (${r.dryMassT} t).`,
      });
    }
    if (!r.isShip && r.weaponCount === 0 && !isUnarmedByDesign(r)) {
      findings.push({
        code: "UNARMED_COMBAT_UNIT",
        severity: "error",
        unitId: r.unitId,
        roleId: "",
        recommendedArchetype: "",
        message: `Combat unit '${r.unitId}' has 0 mounted weapons.`,
      });
    }
    if (r.isShip && r.interiorRoomCount === 0 && !isRelayShip) {
      findings.push({
        code: "SHIP_MISSING_INTERIOR",
        severity: "error",
        unitId: r.unitId,
        roleId: "",
        recommendedArchetype: "",
        message: `Spacecraft '${r.unitId}' has 0 authored interior rooms.`,
      });
    }
    if (
      !isUtilityGround &&
      r.totalInternals > 0 &&
      (r.armorInternalsRatio > 4.0 || r.armorInternalsRatio < 0.15)
    ) {
      findings.push({
        code: "EXTREME_ARMOR_RATIO",
        severity: "warn",
        unitId: r.unitId,
        roleId: "",
        recommendedArchetype: "",
        message: `Unit '${r.unitId}' has extreme armor-to-internals ratio (${r.armorInternalsRatio.toFixed(2)}).`,
      });
    }
  }

  const coveredRoleCount = roles.filter((r) => r.covered).length;
  const totalRoleCount = roles.length;
  const roleCoveragePct = roundIntAwayFleet((coveredRoleCount / totalRoleCount) * 100);
  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;
  const score = Math.max(0, Math.min(100, 100 - errorCount * 15 - warnCount * 8));
  const grade = gradeFromFleetScore(score);
  const readyForCampaign = errorCount === 0 && coveredRoleCount === totalRoleCount;
  const avgShipDryMassT = shipCount > 0 ? round1AwayFleet(shipMassSum / shipCount) : 0;
  const avgGroundEhp = groundUnitCount > 0 ? roundIntAwayFleet(groundEhpSum / groundUnitCount) : 0;
  const summary = `Fleet Coverage ${grade} (${score}%) · ${coveredRoleCount}/${totalRoleCount} roles (${roleCoveragePct}%) · ${shipCount} ships / ${groundUnitCount} ground · ${errorCount}e/${warnCount}w`;

  return {
    totalUnitCount: rows.length,
    shipCount,
    groundUnitCount,
    totalFleetEhp,
    avgShipDryMassT,
    avgGroundEhp,
    coveredRoleCount,
    totalRoleCount,
    roleCoveragePct,
    missingWizardArchetypes,
    roles,
    findings,
    errorCount,
    warnCount,
    score,
    grade,
    readyForCampaign,
    summary,
  };
}
