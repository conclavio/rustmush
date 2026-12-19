// Pure DOM-free Workshop Tariff Fleet Shock Simulator & Cab Template Fleet
// Coverage Auditor (Content Studio PR 47).
import type { JsonValue } from "../proto";
import type { UnitCatalogEntry } from "./store";

export const BAY_MAX_FEE_MINOR = 100_000; // 1,000 cr bay fee ceiling
/** Engine bounds from `crates/mush-tactics/src/field_ops/workshop.rs`. */
export const MAX_TARIFF_COST = 1_000_000_000;
export const MAX_TARIFF_DURATION_IC = 30 * 86_400; // 2,592,000 s (30 IC days)
export const MAX_TARIFF_MULTIPLIER_PERMILLE = 10_000;
/** Engine class templates from `crates/tacsim/src/definitions/templates.rs`. */
export const CAB_TEMPLATES_VERSION = 1;
export const KNOWN_CAB_TEMPLATE_KEYS = ["armour_cab", "walker_cab"] as const;

export type WorkshopAuditFindingCode =
  | "EXCEEDS_BAY_CEILING"
  | "INVALID_MULTIPLIER_BAND"
  | "NON_POSITIVE_RATE"
  | "RATE_EXCEEDS_LOADER_MAX";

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
  | "UNCOVERED_GROUND_UNIT"
  | "INVALID_TEMPLATE_VERSION"
  | "UNKNOWN_TEMPLATE_CLASS";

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
  const costFields: Array<[string, number]> = [
    ["cost_per_structural_point_repair", costPt],
    ["base_cost_reconstruct_section", costSec],
    ["cost_repair_component", costRep],
    ["labor_cost_replace_component", costRepl],
    ["cost_per_ammo_round", costAmmo],
  ];
  const durationFields: Array<[string, number]> = [
    ["duration_ic_per_structural_point_repair", durPt],
    ["base_duration_ic_reconstruct_section", durSec],
    ["duration_ic_repair_component", durRep],
    ["duration_ic_replace_component", durRepl],
    ["duration_ic_rearm_component", durRearm],
  ];
  for (const [key, val] of costFields) {
    if (!Number.isFinite(val) || val <= 0) {
      findings.push({
        code: "NON_POSITIVE_RATE",
        severity: "error",
        message: `Tariff field "${key}" must be positive (currently ${val}).`,
      });
    } else if (val > MAX_TARIFF_COST) {
      findings.push({
        code: "RATE_EXCEEDS_LOADER_MAX",
        severity: "error",
        message: `Tariff cost "${key}" (${val}) exceeds loader max ${MAX_TARIFF_COST}.`,
      });
    }
  }
  for (const [key, val] of durationFields) {
    if (!Number.isFinite(val) || val <= 0) {
      findings.push({
        code: "NON_POSITIVE_RATE",
        severity: "error",
        message: `Tariff field "${key}" must be positive (currently ${val}).`,
      });
    } else if (val > MAX_TARIFF_DURATION_IC) {
      findings.push({
        code: "RATE_EXCEEDS_LOADER_MAX",
        severity: "error",
        message: `Tariff duration "${key}" (${val} s) exceeds loader max ${MAX_TARIFF_DURATION_IC} s.`,
      });
    }
  }

  if (
    !Number.isFinite(minMult) ||
    !Number.isFinite(maxMult) ||
    minMult <= 0 ||
    minMult > 1000 ||
    maxMult < 1000 ||
    maxMult > MAX_TARIFF_MULTIPLIER_PERMILLE ||
    minMult > maxMult
  ) {
    findings.push({
      code: "INVALID_MULTIPLIER_BAND",
      severity: "error",
      message: `Operator multiplier band (${minMult}..${maxMult} permille) must bracket 1000 and not exceed ${MAX_TARIFF_MULTIPLIER_PERMILLE}.`,
    });
  }

  // Matches Rust `WorkshopFacilityTariff::with_multiplier_permille`: `cost.saturating_mul(permille).div_ceil(1_000)`.
  const safeRepl = Number.isFinite(costRepl) ? Math.max(0, Math.round(costRepl)) : 0;
  const safeMax = Number.isFinite(maxMult) ? Math.max(0, Math.round(maxMult)) : 0;
  const refitMaxMinor = Math.floor((safeRepl * safeMax + 999) / 1000);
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
      baseDurationHours: roundAwayFromZero((totalSec / 3600) * 10) / 10,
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

  const defaultRates: Array<[string, number, number]> = [
    ["cost_per_structural_point_repair", 100, MAX_TARIFF_COST],
    ["duration_ic_per_structural_point_repair", 36, MAX_TARIFF_DURATION_IC],
    ["base_cost_reconstruct_section", 80000, MAX_TARIFF_COST],
    ["base_duration_ic_reconstruct_section", 28800, MAX_TARIFF_DURATION_IC],
    ["cost_repair_component", 20000, MAX_TARIFF_COST],
    ["duration_ic_repair_component", 7200, MAX_TARIFF_DURATION_IC],
    ["duration_ic_replace_component", 14400, MAX_TARIFF_DURATION_IC],
    ["cost_per_ammo_round", 25, MAX_TARIFF_COST],
    ["duration_ic_rearm_component", 1800, MAX_TARIFF_DURATION_IC],
  ];
  for (const [key, fallback, maxVal] of defaultRates) {
    const raw = tariff[key];
    if (raw !== undefined) {
      const num = Number(raw);
      if (!Number.isFinite(num) || num <= 0) {
        tariff[key] = fallback;
        fixedCount++;
      } else if (num > maxVal) {
        tariff[key] = maxVal;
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
  const legalMaxMult = Math.min(
    MAX_TARIFF_MULTIPLIER_PERMILLE,
    Math.max(1000, Math.floor((BAY_MAX_FEE_MINOR * 1000) / replCost)),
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

  if (root.version !== undefined && Number(root.version) !== CAB_TEMPLATES_VERSION) {
    findings.push({
      code: "INVALID_TEMPLATE_VERSION",
      severity: "error",
      templateKey: "(table)",
      message: `Cab templates version (${root.version}) must be ${CAB_TEMPLATES_VERSION}.`,
    });
  }

  for (const [key, rawTmpl] of Object.entries(templates)) {
    if (!(KNOWN_CAB_TEMPLATE_KEYS as readonly string[]).includes(key)) {
      findings.push({
        code: "UNKNOWN_TEMPLATE_CLASS",
        severity: "error",
        templateKey: key,
        message: `Template "${key}" is not a recognized engine class template (${KNOWN_CAB_TEMPLATE_KEYS.join(", ")}).`,
      });
    }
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

// =========================================================================
// Workshop Tariff Presets, Fleet Refit Estimator & Cab Auto-Assign (PR 152)
// =========================================================================

export type WorkshopTariffPresetId =
  | "freeport_standard"
  | "coop_subsidized"
  | "frontier_emergency"
  | "rapid_combat_bay";

export interface WorkshopTariffPresetMeta {
  id: WorkshopTariffPresetId;
  shortLabel: string;
  label: string;
  tariff: {
    cost_per_structural_point_repair: number;
    duration_ic_per_structural_point_repair: number;
    base_cost_reconstruct_section: number;
    base_duration_ic_reconstruct_section: number;
    cost_repair_component: number;
    duration_ic_repair_component: number;
    labor_cost_replace_component: number;
    duration_ic_replace_component: number;
    cost_per_ammo_round: number;
    duration_ic_rearm_component: number;
    min_multiplier_permille: number;
    max_multiplier_permille: number;
  };
}

export const WORKSHOP_TARIFF_PRESETS: ReadonlyArray<WorkshopTariffPresetMeta> = [
  {
    id: "freeport_standard",
    shortLabel: "Freeport 100 cr/h",
    label: "Freeport Standard (100 cr/h)",
    tariff: {
      cost_per_structural_point_repair: 100,
      duration_ic_per_structural_point_repair: 36,
      base_cost_reconstruct_section: 80000,
      base_duration_ic_reconstruct_section: 28800,
      cost_repair_component: 20000,
      duration_ic_repair_component: 7200,
      labor_cost_replace_component: 40000,
      duration_ic_replace_component: 14400,
      cost_per_ammo_round: 25,
      duration_ic_rearm_component: 1800,
      min_multiplier_permille: 500,
      max_multiplier_permille: 2000,
    },
  },
  {
    id: "coop_subsidized",
    shortLabel: "Co-op 75 cr/h",
    label: "Co-op Subsidized (75 cr/h)",
    tariff: {
      cost_per_structural_point_repair: 75,
      duration_ic_per_structural_point_repair: 30,
      base_cost_reconstruct_section: 60000,
      base_duration_ic_reconstruct_section: 21600,
      cost_repair_component: 15000,
      duration_ic_repair_component: 5400,
      labor_cost_replace_component: 30000,
      duration_ic_replace_component: 10800,
      cost_per_ammo_round: 20,
      duration_ic_rearm_component: 1200,
      min_multiplier_permille: 500,
      max_multiplier_permille: 1500,
    },
  },
  {
    id: "frontier_emergency",
    shortLabel: "Frontier 150 cr/h",
    label: "Frontier Emergency (150 cr/h)",
    tariff: {
      cost_per_structural_point_repair: 150,
      duration_ic_per_structural_point_repair: 48,
      base_cost_reconstruct_section: 100000,
      base_duration_ic_reconstruct_section: 36000,
      cost_repair_component: 30000,
      duration_ic_repair_component: 10800,
      labor_cost_replace_component: 50000,
      duration_ic_replace_component: 18000,
      cost_per_ammo_round: 40,
      duration_ic_rearm_component: 2400,
      min_multiplier_permille: 800,
      max_multiplier_permille: 2000,
    },
  },
  {
    id: "rapid_combat_bay",
    shortLabel: "Combat Bay 125 cr/h",
    label: "Rapid Combat Bay (125 cr/h, 2x speed)",
    tariff: {
      cost_per_structural_point_repair: 125,
      duration_ic_per_structural_point_repair: 18,
      base_cost_reconstruct_section: 90000,
      base_duration_ic_reconstruct_section: 14400,
      cost_repair_component: 25000,
      duration_ic_repair_component: 3600,
      labor_cost_replace_component: 50000,
      duration_ic_replace_component: 7200,
      cost_per_ammo_round: 30,
      duration_ic_rearm_component: 900,
      min_multiplier_permille: 750,
      max_multiplier_permille: 1800,
    },
  },
];

function roundAwayFromZero(val: number): number {
  return val >= 0 ? Math.floor(val + 0.5) : -Math.floor(-val + 0.5);
}

/** Immutably applies a canonical ceiling-safe workshop tariff schedule preset. */
export function applyWorkshopTariffPreset(
  doc: JsonValue,
  presetId: WorkshopTariffPresetId,
): JsonValue {
  const meta =
    WORKSHOP_TARIFF_PRESETS.find((p) => p.id === presetId) ??
    WORKSHOP_TARIFF_PRESETS[0]!;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  clone.version = Number(clone.version ?? 1);
  clone.tariff = { ...meta.tariff };
  return clone as unknown as JsonValue;
}

export interface FleetRefitRequest {
  structuralPoints: number;
  rebuiltSections: number;
  repairedComponents: number;
  replacedComponents: number;
  ammoRounds: number;
  rearmOps: number;
  operatorMultiplierPermille: number;
  fleetSize: number;
  berthCount: number;
}

export interface FleetRefitBill {
  baseUnitBillCr: number;
  scaledUnitBillCr: number;
  clampedMultiplierPermille: number;
  wasClamped: boolean;
  unitDurationHours: number;
  fleetSize: number;
  berthCount: number;
  fleetTotalBillCr: number;
  fleetWallHours: number;
  withinBayCeiling: boolean;
}

/**
 * Deterministic single-unit and multi-berth lance/fleet refit cost & wall-clock
 * turnaround estimator matching Rust `div_ceil(1_000)` operator multiplier rounding.
 */
export function estimateFleetRefitBill(
  doc: JsonValue | null,
  req: FleetRefitRequest,
): FleetRefitBill {
  const root = asRecord(doc);
  const t = asRecord(root.tariff);

  const costPt = Math.max(0, Number(t.cost_per_structural_point_repair ?? 100));
  const durPt = Math.max(0, Number(t.duration_ic_per_structural_point_repair ?? 36));
  const costSec = Math.max(0, Number(t.base_cost_reconstruct_section ?? 80000));
  const durSec = Math.max(0, Number(t.base_duration_ic_reconstruct_section ?? 28800));
  const costRep = Math.max(0, Number(t.cost_repair_component ?? 20000));
  const durRep = Math.max(0, Number(t.duration_ic_repair_component ?? 7200));
  const costRepl = Math.max(0, Number(t.labor_cost_replace_component ?? 40000));
  const durRepl = Math.max(0, Number(t.duration_ic_replace_component ?? 14400));
  const costAmmo = Math.max(0, Number(t.cost_per_ammo_round ?? 25));
  const durRearm = Math.max(0, Number(t.duration_ic_rearm_component ?? 1800));
  const minMult = Math.max(1, Math.round(Number(t.min_multiplier_permille ?? 500)));
  const maxMult = Math.max(minMult, Math.round(Number(t.max_multiplier_permille ?? 2000)));

  const pts = Math.max(0, Math.floor(req.structuralPoints));
  const rebuilds = Math.max(0, Math.floor(req.rebuiltSections));
  const repairs = Math.max(0, Math.floor(req.repairedComponents));
  const replaces = Math.max(0, Math.floor(req.replacedComponents));
  const ammo = Math.max(0, Math.floor(req.ammoRounds));
  const rearm = Math.max(0, Math.floor(req.rearmOps));
  const fleetSize = Math.max(1, Math.min(20, Math.floor(req.fleetSize)));
  const berthCount = Math.max(1, Math.min(16, Math.floor(req.berthCount)));
  const rawMult = Math.round(req.operatorMultiplierPermille);
  const clampedMult = Math.max(minMult, Math.min(maxMult, rawMult));
  const wasClamped = clampedMult !== rawMult;

  const baseUnitMinor = roundAwayFromZero(
    pts * costPt +
      rebuilds * costSec +
      repairs * costRep +
      replaces * costRepl +
      ammo * costAmmo,
  );
  const scaledUnitMinor = Math.floor((baseUnitMinor * clampedMult + 999) / 1000);
  const baseUnitBillCr = roundAwayFromZero(baseUnitMinor / 100);
  const scaledUnitBillCr = roundAwayFromZero(scaledUnitMinor / 100);

  const unitSec =
    pts * durPt +
    rebuilds * durSec +
    repairs * durRep +
    replaces * durRepl +
    rearm * durRearm;
  const unitDurationHours = roundAwayFromZero((unitSec / 3600) * 10) / 10;
  const batches = Math.ceil(fleetSize / berthCount);
  const fleetWallHours = roundAwayFromZero(((unitSec * batches) / 3600) * 10) / 10;
  const refitSingleMinor = Math.floor((roundAwayFromZero(costRepl) * clampedMult + 999) / 1000);

  return {
    baseUnitBillCr,
    scaledUnitBillCr,
    clampedMultiplierPermille: clampedMult,
    wasClamped,
    unitDurationHours,
    fleetSize,
    berthCount,
    fleetTotalBillCr: scaledUnitBillCr * fleetSize,
    fleetWallHours,
    withinBayCeiling: refitSingleMinor <= BAY_MAX_FEE_MINOR,
  };
}

/**
 * 1-click auto-assignment of all uncovered ground combat units in `unitsCatalog`
 * to their matching canonical cab template (`walker_cab` for biped/walker designs,
 * `armour_cab` for tracked/wheeled armor).
 */
export function autoAssignUncoveredCabUnits(
  doc: JsonValue,
  unitsCatalog: readonly UnitCatalogEntry[] = [],
): { doc: JsonValue; assignedCount: number; assignedByTemplate: Record<string, string[]> } {
  const audit = auditCabTemplates(doc, unitsCatalog);
  if (audit.uncoveredGroundUnits.length === 0) {
    return { doc, assignedCount: 0, assignedByTemplate: {} };
  }
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;
  const templates = asRecord(clone.templates);
  const keys = Object.keys(templates).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  if (keys.length === 0) {
    return { doc, assignedCount: 0, assignedByTemplate: {} };
  }

  const assignedByTemplate: Record<string, string[]> = {};
  let assignedCount = 0;
  const sortedUncovered = [...audit.uncoveredGroundUnits].sort((a, b) =>
    a < b ? -1 : a > b ? 1 : 0,
  );

  for (const uid of sortedUncovered) {
    const lower = uid.toLowerCase();
    const isWalker = lower.includes("biped") || lower.includes("walker");
    let targetKey: string;
    if (isWalker && Object.prototype.hasOwnProperty.call(templates, "walker_cab")) {
      targetKey = "walker_cab";
    } else if (Object.prototype.hasOwnProperty.call(templates, "armour_cab")) {
      targetKey = "armour_cab";
    } else {
      targetKey = keys[0]!;
    }
    const tmpl = asRecord(templates[targetKey]);
    const applies = Array.isArray(tmpl.applies) ? [...(tmpl.applies as unknown[])] : [];
    applies.push(uid);
    tmpl.applies = applies;
    templates[targetKey] = tmpl;
    if (!assignedByTemplate[targetKey]) assignedByTemplate[targetKey] = [];
    assignedByTemplate[targetKey]!.push(uid);
    assignedCount += 1;
  }

  clone.templates = templates;
  return {
    doc: clone as unknown as JsonValue,
    assignedCount,
    assignedByTemplate,
  };
}
