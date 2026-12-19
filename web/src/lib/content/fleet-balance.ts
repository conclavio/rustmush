// Fleet & Combat Unit Balance Comparison Matrix, Class Percentile Analytics,
// Anomaly Detector, and SVG Scatter Plot Geometry (Content Studio PR 18).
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
    if (!r.isShip && r.weaponCount === 0 && !/target|tender|prospector|wrecker|crawler/i.test(r.unitId)) {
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
