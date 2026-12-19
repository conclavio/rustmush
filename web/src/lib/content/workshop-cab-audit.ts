// Pure DOM-free Workshop Tariff Fleet Shock Simulator & Cab Template Fleet
// Coverage Auditor (Content Studio PR 47).
import type { JsonValue } from "../proto";
import type { UnitCatalogEntry } from "./store";

export const BAY_MAX_FEE_MINOR = 100_000; // 1,000 cr bay fee ceiling

export type WorkshopAuditFindingCode =
  | "EXCEEDS_BAY_CEILING"
  | "INVALID_MULTIPLIER_BAND"
  | "NON_POSITIVE_RATE";

export interface WorkshopAuditFinding {
  code: WorkshopAuditFindingCode;
  severity: "error" | "warn";
  message: string;
}

export interface FleetTurnaroundEstimate {
  archetypeId: string;
  label: string;
  damageSummary: string;
  baseBillCr: number;
  minBillCr: number;
  maxBillCr: number;
  baseDurationHours: number;
}

export interface WorkshopTariffAuditReport {
  refitBaseCr: number;
  refitMaxCr: number;
  bayCeilingCr: number;
  exceedsBayCeiling: boolean;
  minMultPermille: number;
  maxMultPermille: number;
  estimates: FleetTurnaroundEstimate[];
  findings: WorkshopAuditFinding[];
  errorCount: number;
  warnCount: number;
}

export type CabAuditFindingCode =
  | "DUPLICATE_UNIT_ASSIGNMENT"
  | "PAYLOAD_UNDER_OCCUPANT"
  | "MISSING_INTERIOR_ANCHORS"
  | "EMPTY_TEMPLATE_APPLIES"
  | "UNCOVERED_GROUND_UNIT";

export interface CabAuditFinding {
  code: CabAuditFindingCode;
  severity: "error" | "warn";
  templateKey: string;
  message: string;
}

export interface CabTemplateCoverageRow {
  templateKey: string;
  unitCount: number;
  berths: number;
  occupantAllowanceKg: number;
  payloadCeilingKg: number;
  cargoMarginKg: number;
  roomCount: number;
}

export interface CabTemplatesAuditReport {
  templateCount: number;
  coveredUnitCount: number;
  uncoveredGroundUnits: string[];
  duplicateUnits: string[];
  rows: CabTemplateCoverageRow[];
  findings: CabAuditFinding[];
  errorCount: number;
  warnCount: number;
}

function asRecord(val: unknown): Record<string, unknown> {
  return val && typeof val === "object" && !Array.isArray(val)
    ? (val as Record<string, unknown>)
    : {};
}

const EXEMPT_CAB_UNIT_PATTERNS = [
  "drone",
  "carrier",
  "target",
  "relay",
  "dray",
  "corvette",
  "halcyon",
  "tv_",
  "tycho_",
];

function isGroundCabEligibleUnit(unitId: string): boolean {
  const lower = unitId.toLowerCase();
  for (const pat of EXEMPT_CAB_UNIT_PATTERNS) {
    if (lower.includes(pat)) return false;
  }
  return true;
}

/**
 * Audit `market/workshop_tariff.json` against the 1,000 cr bay fee ceiling and
 * simulate full battle-damage turnaround bills across fleet archetypes.
 */
export function auditWorkshopTariff(
  doc: JsonValue | null,
): WorkshopTariffAuditReport {
  const root = asRecord(doc);
  const t = asRecord(root.tariff);

  const costPt = Number(t.cost_per_structural_point_repair ?? 100);
  const durPt = Number(t.duration_ic_per_structural_point_repair ?? 36);
  const costSec = Number(t.base_cost_reconstruct_section ?? 80000);
  const durSec = Number(t.base_duration_ic_reconstruct_section ?? 28800);
  const costRep = Number(t.cost_repair_component ?? 20000);
  const durRep = Number(t.duration_ic_repair_component ?? 7200);
  const costRepl = Number(t.labor_cost_replace_component ?? 40000);
  const durRepl = Number(t.duration_ic_replace_component ?? 14400);
  const costAmmo = Number(t.cost_per_ammo_round ?? 25);
  const durRearm = Number(t.duration_ic_rearm_component ?? 1800);
  const minMult = Number(t.min_multiplier_permille ?? 500);
  const maxMult = Number(t.max_multiplier_permille ?? 2000);

  const findings: WorkshopAuditFinding[] = [];
  const rateFields: Array<[string, number]> = [
    ["cost_per_structural_point_repair", costPt],
    ["duration_ic_per_structural_point_repair", durPt],
    ["base_cost_reconstruct_section", costSec],
    ["base_duration_ic_reconstruct_section", durSec],
    ["cost_repair_component", costRep],
    ["duration_ic_repair_component", durRep],
    ["labor_cost_replace_component", costRepl],
    ["duration_ic_replace_component", durRepl],
    ["cost_per_ammo_round", costAmmo],
    ["duration_ic_rearm_component", durRearm],
  ];
  for (const [key, val] of rateFields) {
    if (!Number.isFinite(val) || val <= 0) {
      findings.push({
        code: "NON_POSITIVE_RATE",
        severity: "error",
        message: `Tariff field "${key}" must be positive (currently ${val}).`,
      });
    }
  }

  if (
    !Number.isFinite(minMult) ||
    !Number.isFinite(maxMult) ||
    minMult <= 0 ||
    minMult > 1000 ||
    maxMult < 1000 ||
    minMult > maxMult
  ) {
    findings.push({
      code: "INVALID_MULTIPLIER_BAND",
      severity: "error",
      message: `Operator multiplier band (${minMult}..${maxMult} permille) must bracket 1000 permille.`,
    });
  }

  const refitMaxMinor = Math.round((costRepl * maxMult) / 1000);
  const exceedsBayCeiling = refitMaxMinor > BAY_MAX_FEE_MINOR;
  if (exceedsBayCeiling) {
    findings.push({
      code: "EXCEEDS_BAY_CEILING",
      severity: "error",
      message: `Max refit labor (${(refitMaxMinor / 100).toFixed(0)} cr at ${(maxMult / 1000).toFixed(2)}x) exceeds the 1,000 cr bay fee ceiling.`,
    });
  }

  const archetypes = [
    {
      id: "line_tank",
      label: "Line Tank (Combat Turnaround)",
      damageSummary: "120 structural pts + 1 section rebuild + 1 repair + 40 rds",
      pts: 120,
      rebuilds: 1,
      repairs: 1,
      replaces: 0,
      ammo: 40,
      rearmOps: 1,
    },
    {
      id: "biped_walker",
      label: "Biped Walker (Heavy Refit)",
      damageSummary: "90 structural pts + 2 repairs + 1 refit + 60 rds",
      pts: 90,
      rebuilds: 0,
      repairs: 2,
      replaces: 1,
      ammo: 60,
      rearmOps: 2,
    },
    {
      id: "dray_freighter",
      label: "Dray Freighter (Yard Overhaul)",
      damageSummary: "200 structural pts + 1 component refit + 24 rds",
      pts: 200,
      rebuilds: 0,
      repairs: 0,
      replaces: 1,
      ammo: 24,
      rearmOps: 1,
    },
  ];

  const estimates: FleetTurnaroundEstimate[] = archetypes.map((a) => {
    const baseMinor =
      a.pts * Math.max(0, costPt) +
      a.rebuilds * Math.max(0, costSec) +
      a.repairs * Math.max(0, costRep) +
      a.replaces * Math.max(0, costRepl) +
      a.ammo * Math.max(0, costAmmo);
    const totalSec =
      a.pts * Math.max(0, durPt) +
      a.rebuilds * Math.max(0, durSec) +
      a.repairs * Math.max(0, durRep) +
      a.replaces * Math.max(0, durRepl) +
      a.rearmOps * Math.max(0, durRearm);
    const baseCr = Math.round(baseMinor / 100);
    const minCr = Math.round((baseMinor * Math.max(0, minMult)) / 100_000);
    const maxCr = Math.round((baseMinor * Math.max(0, maxMult)) / 100_000);
    return {
      archetypeId: a.id,
      label: a.label,
      damageSummary: a.damageSummary,
      baseBillCr: baseCr,
      minBillCr: minCr,
      maxBillCr: maxCr,
      baseDurationHours: Number((totalSec / 3600).toFixed(1)),
    };
  });

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;

  return {
    refitBaseCr: Number((costRepl / 100).toFixed(2)),
    refitMaxCr: Number((refitMaxMinor / 100).toFixed(2)),
    bayCeilingCr: BAY_MAX_FEE_MINOR / 100,
    exceedsBayCeiling,
    minMultPermille: minMult,
    maxMultPermille: maxMult,
    estimates,
    findings,
    errorCount,
    warnCount,
  };
}

/**
 * 1-click repair: clamp `max_multiplier_permille` (and `labor_cost_replace_component`
 * if alone above ceiling) and normalize the operator multiplier band so max refit
 * stays within the 1,000 cr bay fee ceiling.
 */
export function clampTariffToBayCeiling(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const tariff = asRecord(clone.tariff);
  let fixedCount = 0;

  const defaultRates: Array<[string, number]> = [
    ["cost_per_structural_point_repair", 100],
    ["duration_ic_per_structural_point_repair", 36],
    ["base_cost_reconstruct_section", 80000],
    ["base_duration_ic_reconstruct_section", 28800],
    ["cost_repair_component", 20000],
    ["duration_ic_repair_component", 7200],
    ["duration_ic_replace_component", 14400],
    ["cost_per_ammo_round", 25],
    ["duration_ic_rearm_component", 1800],
  ];
  for (const [key, fallback] of defaultRates) {
    const raw = tariff[key];
    if (raw !== undefined) {
      const num = Number(raw);
      if (!Number.isFinite(num) || num <= 0) {
        tariff[key] = fallback;
        fixedCount++;
      }
    }
  }

  let minMult = Number(tariff.min_multiplier_permille ?? 500);
  let maxMult = Number(tariff.max_multiplier_permille ?? 2000);
  let replCost = Number(tariff.labor_cost_replace_component ?? 40000);

  if (!Number.isFinite(minMult) || minMult <= 0 || minMult > 1000) {
    minMult = 500;
    tariff.min_multiplier_permille = minMult;
    fixedCount++;
  }
  if (!Number.isFinite(replCost) || replCost <= 0) {
    replCost = 40000;
    tariff.labor_cost_replace_component = replCost;
    fixedCount++;
  }
  if (replCost > BAY_MAX_FEE_MINOR) {
    replCost = BAY_MAX_FEE_MINOR;
    tariff.labor_cost_replace_component = replCost;
    fixedCount++;
  }
  const legalMaxMult = Math.max(
    1000,
    Math.floor((BAY_MAX_FEE_MINOR * 1000) / replCost),
  );
  if (!Number.isFinite(maxMult) || maxMult < 1000 || maxMult > legalMaxMult) {
    maxMult = legalMaxMult;
    tariff.max_multiplier_permille = maxMult;
    fixedCount++;
  }

  clone.tariff = tariff;
  return { doc: clone as unknown as JsonValue, fixedCount };
}

/**
 * Audit `industry/cab_templates.json` for duplicate unit template assignments,
 * payload ceiling vs occupant weight violations, interior anchor mismatches,
 * and uncovered ground combat units.
 */
export function auditCabTemplates(
  doc: JsonValue | null,
  unitsCatalog: readonly UnitCatalogEntry[] = [],
): CabTemplatesAuditReport {
  const root = asRecord(doc);
  const templates = asRecord(root.templates);

  const findings: CabAuditFinding[] = [];
  const rows: CabTemplateCoverageRow[] = [];
  const ownerByUnit = new Map<string, string>();
  const duplicateSet = new Set<string>();

  for (const [key, rawTmpl] of Object.entries(templates)) {
    const tmpl = asRecord(rawTmpl);
    const applies = Array.isArray(tmpl.applies)
      ? tmpl.applies.map((u) => String(u ?? "").trim()).filter(Boolean)
      : [];
    const logi = asRecord(tmpl.logistics);
    const berths = Number(logi.berths ?? 1);
    const occKg = Number(logi.occupant_allowance_kg ?? 100);
    const ceilKg = Number(logi.payload_ceiling_kg ?? 220);
    const cargoMarginKg = Math.round(ceilKg - berths * occKg);

    const interior = asRecord(tmpl.interior);
    const rooms = Array.isArray(interior.rooms) ? interior.rooms : [];
    const roomIds = new Set(
      rooms.map((r) => String(asRecord(r).id ?? "").trim()).filter(Boolean),
    );
    const spaceId = String(interior.space ?? "").trim();
    const storeId = String(interior.store ?? "").trim();

    rows.push({
      templateKey: key,
      unitCount: applies.length,
      berths,
      occupantAllowanceKg: occKg,
      payloadCeilingKg: ceilKg,
      cargoMarginKg,
      roomCount: rooms.length,
    });

    if (applies.length === 0) {
      findings.push({
        code: "EMPTY_TEMPLATE_APPLIES",
        severity: "warn",
        templateKey: key,
        message: `Template "${key}" applies to zero unit designs.`,
      });
    }

    if (cargoMarginKg < 0) {
      findings.push({
        code: "PAYLOAD_UNDER_OCCUPANT",
        severity: "error",
        templateKey: key,
        message: `Template "${key}" payload ceiling (${ceilKg} kg) is below crew allowance (${berths * occKg} kg).`,
      });
    }

    if ((spaceId && !roomIds.has(spaceId)) || (storeId && !roomIds.has(storeId))) {
      findings.push({
        code: "MISSING_INTERIOR_ANCHORS",
        severity: "warn",
        templateKey: key,
        message: `Template "${key}" interior space/store anchor does not match authored rooms.`,
      });
    }

    for (const uid of applies) {
      const existingOwner = ownerByUnit.get(uid);
      if (existingOwner) {
        duplicateSet.add(uid);
        findings.push({
          code: "DUPLICATE_UNIT_ASSIGNMENT",
          severity: "error",
          templateKey: key,
          message: `Unit "${uid}" is assigned in both "${existingOwner}" and "${key}".`,
        });
      } else {
        ownerByUnit.set(uid, key);
      }
    }
  }

  const uncoveredGroundUnits: string[] = [];
  for (const unit of unitsCatalog) {
    const uid = unit.unit_id;
    if (!uid || unit.is_ship || !isGroundCabEligibleUnit(uid)) continue;
    if (!ownerByUnit.has(uid)) {
      uncoveredGroundUnits.push(uid);
      findings.push({
        code: "UNCOVERED_GROUND_UNIT",
        severity: "warn",
        templateKey: "(unassigned)",
        message: `Ground design "${uid}" has no cab template assignment.`,
      });
    }
  }

  const errorCount = findings.filter((f) => f.severity === "error").length;
  const warnCount = findings.filter((f) => f.severity === "warn").length;

  return {
    templateCount: rows.length,
    coveredUnitCount: ownerByUnit.size,
    uncoveredGroundUnits,
    duplicateUnits: [...duplicateSet],
    rows,
    findings,
    errorCount,
    warnCount,
  };
}

/**
 * 1-click repair: deduplicate overlapping unit assignments across cab templates
 * and lift any payload ceiling below `berths * occupant_allowance_kg + 120`.
 */
export function repairCabTemplateConflicts(doc: JsonValue): {
  doc: JsonValue;
  fixedCount: number;
} {
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const templates = asRecord(clone.templates);
  const claimed = new Set<string>();
  let fixedCount = 0;

  for (const rawTmpl of Object.values(templates)) {
    const tmpl = asRecord(rawTmpl);
    if (Array.isArray(tmpl.applies)) {
      const nextApplies: string[] = [];
      for (const rawUid of tmpl.applies) {
        const uid = String(rawUid ?? "").trim();
        if (!uid) continue;
        if (claimed.has(uid)) {
          fixedCount++;
          continue;
        }
        claimed.add(uid);
        nextApplies.push(uid);
      }
      tmpl.applies = nextApplies;
    }

    const logi = asRecord(tmpl.logistics);
    const berths = Math.max(1, Number(logi.berths ?? 1));
    const occKg = Math.max(50, Number(logi.occupant_allowance_kg ?? 100));
    const ceilKg = Number(logi.payload_ceiling_kg ?? 0);
    const minNeeded = berths * occKg;
    if (ceilKg < minNeeded) {
      logi.payload_ceiling_kg = minNeeded + 120;
      tmpl.logistics = logi;
      fixedCount++;
    }

    const interior = asRecord(tmpl.interior);
    const rooms = Array.isArray(interior.rooms) ? interior.rooms : [];
    const roomIds = rooms
      .map((r) => String(asRecord(r).id ?? "").trim())
      .filter(Boolean);
    if (roomIds.length > 0) {
      const roomSet = new Set(roomIds);
      const firstRoomId = roomIds[0]!;
      const spaceId = String(interior.space ?? "").trim();
      const storeId = String(interior.store ?? "").trim();
      let interiorChanged = false;
      if (spaceId && !roomSet.has(spaceId)) {
        interior.space = firstRoomId;
        interiorChanged = true;
        fixedCount++;
      }
      if (storeId && !roomSet.has(storeId)) {
        interior.store = firstRoomId;
        interiorChanged = true;
        fixedCount++;
      }
      if (interiorChanged) {
        tmpl.interior = interior;
      }
    }
  }

  clone.templates = templates;
  return { doc: clone as unknown as JsonValue, fixedCount };
}
