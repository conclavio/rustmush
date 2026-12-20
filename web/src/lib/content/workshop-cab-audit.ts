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

// =========================================================================
// Workshop Tariff & Cab Fleet Coverage Readiness + 1-Click Full Compliance
// Healers (Engine #80 / PR 198)
// =========================================================================

export type WorkshopCabReadinessGrade = "A" | "B" | "C" | "D" | "F";

export interface WorkshopTariffReadinessReport {
  audit: WorkshopTariffAuditReport;
  versionValid: boolean;
  missingFieldKeys: string[];
  bayCeilingHeadroomCr: number;
  bayCeilingUtilizationPct: number;
  structuralCrPerHr: number;
  reconstructCrPerHr: number;
  repairCrPerHr: number;
  replaceCrPerHr: number;
  hourlyRateSpreadPct: number;
  maxArchetypeDurationHours: number;
  autoFixableCount: number;
  readinessScore: number;
  grade: WorkshopCabReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface WorkshopTariffComplianceHealResult {
  doc: JsonValue;
  changed: boolean;
  totalFixes: number;
  versionFixed: boolean;
  missingFieldsAdded: number;
  ratesRepaired: number;
  multiplierBandFixed: boolean;
  bayCeilingClamped: boolean;
  beforeScore: number;
  afterScore: number;
  summary: string;
}

export interface CabTemplatesReadinessReport {
  audit: CabTemplatesAuditReport;
  versionValid: boolean;
  unknownTemplateClasses: string[];
  eligibleGroundUnitCount: number;
  fleetCoveragePct: number;
  misclassifiedUnits: string[];
  minCargoMarginKg: number;
  emptyRoomTemplates: string[];
  autoFixableCount: number;
  readinessScore: number;
  grade: WorkshopCabReadinessGrade;
  readyForRelease: boolean;
  nextPriorityAction: string;
}

export interface CabTemplatesFullHealResult {
  doc: JsonValue;
  changed: boolean;
  totalFixes: number;
  versionFixed: boolean;
  unknownClassesRemoved: number;
  migratedFromUnknown: number;
  templatesSynthesized: number;
  duplicatesRemoved: number;
  misclassifiedReassigned: number;
  uncoveredAssigned: number;
  payloadCeilingsRaised: number;
  interiorsSeeded: number;
  anchorsRepaired: number;
  beforeScore: number;
  afterScore: number;
  summary: string;
}

const CANONICAL_TARIFF_FIELDS: ReadonlyArray<{
  key: string;
  fallback: number;
  maxVal: number;
  kind: "cost" | "duration" | "mult";
}> = [
  { key: "cost_per_structural_point_repair", fallback: 100, maxVal: MAX_TARIFF_COST, kind: "cost" },
  { key: "duration_ic_per_structural_point_repair", fallback: 36, maxVal: MAX_TARIFF_DURATION_IC, kind: "duration" },
  { key: "base_cost_reconstruct_section", fallback: 80000, maxVal: MAX_TARIFF_COST, kind: "cost" },
  { key: "base_duration_ic_reconstruct_section", fallback: 28800, maxVal: MAX_TARIFF_DURATION_IC, kind: "duration" },
  { key: "cost_repair_component", fallback: 20000, maxVal: MAX_TARIFF_COST, kind: "cost" },
  { key: "duration_ic_repair_component", fallback: 7200, maxVal: MAX_TARIFF_DURATION_IC, kind: "duration" },
  { key: "labor_cost_replace_component", fallback: 40000, maxVal: MAX_TARIFF_COST, kind: "cost" },
  { key: "duration_ic_replace_component", fallback: 14400, maxVal: MAX_TARIFF_DURATION_IC, kind: "duration" },
  { key: "cost_per_ammo_round", fallback: 25, maxVal: MAX_TARIFF_COST, kind: "cost" },
  { key: "duration_ic_rearm_component", fallback: 1800, maxVal: MAX_TARIFF_DURATION_IC, kind: "duration" },
  { key: "min_multiplier_permille", fallback: 500, maxVal: MAX_TARIFF_MULTIPLIER_PERMILLE, kind: "mult" },
  { key: "max_multiplier_permille", fallback: 2000, maxVal: MAX_TARIFF_MULTIPLIER_PERMILLE, kind: "mult" },
];

function workshopCabGrade(score: number): WorkshopCabReadinessGrade {
  if (score >= 90) return "A";
  if (score >= 80) return "B";
  if (score >= 65) return "C";
  if (score >= 50) return "D";
  return "F";
}

function ordinalCmp(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

function isWalkerCabUnit(unitId: string, unitClassById: ReadonlyMap<string, string>): boolean {
  const cls = unitClassById.get(unitId) ?? "";
  if (cls.toLowerCase() === "walker") return true;
  const low = unitId.toLowerCase();
  return low.includes("biped") || low.includes("walker");
}

function buildCanonicalCabTemplate(templateKey: "armour_cab" | "walker_cab"): Record<string, unknown> {
  const isWalker = templateKey === "walker_cab";
  return {
    applies: [],
    logistics: {
      stowage: {
        locker: {
          accepts: ["stow.provisions"],
          limits: { "si.mass_kg": 120, "si.volume_l": 300 },
        },
      },
      berths: 1,
      occupant_allowance_kg: 100,
      payload_ceiling_kg: 220,
    },
    interior: {
      space: "cab",
      store: "locker",
      berths_slot: { id: "berths", maximum_items: 1 },
      rooms: [
        {
          id: "cab",
          name: "Cab",
          kind: "walkable",
          short_desc: isWalker
            ? "A walker's pilot cab, slung high in the hips, the gait pedals at the feet."
            : "A tank's fighting cab: the drive yokes, the sight and the grips at one seat.",
          desc: isWalker
            ? "The pilot's cab of a yard-built walker, slung high between the hips with harnessed controls and overhead sight."
            : "The fighting cab of a yard-built armored vehicle with drive yokes, hooded sight, and trigger grips.",
        },
        {
          id: "locker",
          name: "Locker",
          kind: "store",
          desc: "A bolted kit locker behind the seat: rations, a first-aid pack and a spare headset.",
        },
      ],
      exits: [],
      gauges: { locker: ["cab"] },
    },
  };
}

/**
 * Compute a Workshop Tariff readiness scorecard across loader version, field completeness,
 * bay ceiling headroom, implied hourly labor consistency, and turnaround pacing (Engine #80).
 */
export function analyzeWorkshopTariffReadiness(
  doc: JsonValue | null,
): WorkshopTariffReadinessReport {
  const audit = auditWorkshopTariff(doc);
  const root = asRecord(doc);
  const t = asRecord(root.tariff);
  const hasTariffObj = Boolean(root.tariff && typeof root.tariff === "object" && !Array.isArray(root.tariff));

  const versionValid = root.version !== undefined && Number(root.version) === 1;
  const missingFieldKeys: string[] = [];
  for (const field of CANONICAL_TARIFF_FIELDS) {
    if (!hasTariffObj || !Object.prototype.hasOwnProperty.call(t, field.key)) {
      missingFieldKeys.push(field.key);
    }
  }

  const costPt = Number(t.cost_per_structural_point_repair ?? 100);
  const durPt = Number(t.duration_ic_per_structural_point_repair ?? 36);
  const costSec = Number(t.base_cost_reconstruct_section ?? 80000);
  const durSec = Number(t.base_duration_ic_reconstruct_section ?? 28800);
  const costRep = Number(t.cost_repair_component ?? 20000);
  const durRep = Number(t.duration_ic_repair_component ?? 7200);
  const costRepl = Number(t.labor_cost_replace_component ?? 40000);
  const durRepl = Number(t.duration_ic_replace_component ?? 14400);

  const hourly = (cost: number, dur: number): number =>
    Number.isFinite(cost) && Number.isFinite(dur) && cost > 0 && dur > 0
      ? roundAwayFromZero((cost * 3600) / (dur * 100))
      : 0;
  const structuralCrPerHr = hourly(costPt, durPt);
  const reconstructCrPerHr = hourly(costSec, durSec);
  const repairCrPerHr = hourly(costRep, durRep);
  const replaceCrPerHr = hourly(costRepl, durRepl);
  const posRates = [structuralCrPerHr, reconstructCrPerHr, repairCrPerHr, replaceCrPerHr].filter(
    (r) => r > 0,
  );
  let hourlyRateSpreadPct = 0;
  if (posRates.length >= 2) {
    const minRate = Math.min(...posRates);
    const maxRate = Math.max(...posRates);
    if (minRate > 0) {
      hourlyRateSpreadPct = roundAwayFromZero(((maxRate - minRate) / minRate) * 100);
    }
  }

  const bayCeilingHeadroomCr = Number((audit.bayCeilingCr - audit.refitMaxCr).toFixed(2));
  const bayCeilingUtilizationPct =
    audit.bayCeilingCr > 0
      ? roundAwayFromZero((audit.refitMaxCr / audit.bayCeilingCr) * 100)
      : 0;
  const maxArchetypeDurationHours = audit.estimates.reduce(
    (acc, est) => Math.max(acc, est.baseDurationHours),
    0,
  );

  const autoFixableCount =
    audit.errorCount + (!versionValid ? 1 : 0) + missingFieldKeys.length;
  const rawScore =
    100 -
    audit.errorCount * 20 -
    (!versionValid ? 15 : 0) -
    missingFieldKeys.length * 5 -
    (hourlyRateSpreadPct > 100 ? 10 : 0) -
    (maxArchetypeDurationHours > 24 ? 10 : 0);
  const readinessScore = Math.max(0, Math.min(100, rawScore));
  const grade = workshopCabGrade(readinessScore);
  const readyForRelease =
    audit.errorCount === 0 &&
    versionValid &&
    missingFieldKeys.length === 0 &&
    readinessScore >= 80;

  let nextPriorityAction = "Workshop tariff compliance checks passed";
  if (autoFixableCount > 0) {
    nextPriorityAction = `Heal ${autoFixableCount} workshop tariff compliance issue(s)`;
  } else if (maxArchetypeDurationHours > 24) {
    nextPriorityAction = "Tune turnaround durations below 24 IC hr";
  } else if (hourlyRateSpreadPct > 100) {
    nextPriorityAction = "Review hourly labor rate skew across repair tiers";
  }

  return {
    audit,
    versionValid,
    missingFieldKeys,
    bayCeilingHeadroomCr,
    bayCeilingUtilizationPct,
    structuralCrPerHr,
    reconstructCrPerHr,
    repairCrPerHr,
    replaceCrPerHr,
    hourlyRateSpreadPct,
    maxArchetypeDurationHours,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent Workshop Tariff compliance healer: normalizes version, fills omitted
 * canonical tariff fields, repairs non-positive/loader-max rates, brackets the operator
 * multiplier band around 1000, and clamps max refit within the 1,000 cr bay ceiling while
 * preserving custom compliant rates (Engine #80).
 */
export function healWorkshopTariffCompliance(
  doc: JsonValue,
): WorkshopTariffComplianceHealResult {
  const before = analyzeWorkshopTariffReadiness(doc);
  const beforeScore = before.readinessScore;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;

  let versionFixed = false;
  let missingFieldsAdded = 0;
  let ratesRepaired = 0;
  let multiplierBandFixed = false;
  let bayCeilingClamped = false;

  if (clone.version === undefined || Number(clone.version) !== 1) {
    clone.version = 1;
    versionFixed = true;
  }

  const tariff: Record<string, unknown> =
    clone.tariff && typeof clone.tariff === "object" && !Array.isArray(clone.tariff)
      ? (clone.tariff as Record<string, unknown>)
      : {};
  clone.tariff = tariff;

  for (const field of CANONICAL_TARIFF_FIELDS) {
    if (!Object.prototype.hasOwnProperty.call(tariff, field.key)) {
      tariff[field.key] = field.fallback;
      missingFieldsAdded++;
    }
  }

  for (const field of CANONICAL_TARIFF_FIELDS) {
    if (
      field.key === "labor_cost_replace_component" ||
      field.key === "min_multiplier_permille" ||
      field.key === "max_multiplier_permille"
    ) {
      continue;
    }
    const num = Number(tariff[field.key]);
    if (!Number.isFinite(num) || num <= 0) {
      tariff[field.key] = field.fallback;
      ratesRepaired++;
    } else if (num > field.maxVal) {
      tariff[field.key] = field.maxVal;
      ratesRepaired++;
    }
  }

  let replCost = Number(tariff.labor_cost_replace_component);
  if (!Number.isFinite(replCost) || replCost <= 0) {
    replCost = 40000;
    tariff.labor_cost_replace_component = replCost;
    ratesRepaired++;
  } else if (replCost > BAY_MAX_FEE_MINOR) {
    replCost = BAY_MAX_FEE_MINOR;
    tariff.labor_cost_replace_component = replCost;
    bayCeilingClamped = true;
  }

  let minMult = Number(tariff.min_multiplier_permille);
  if (!Number.isFinite(minMult) || minMult <= 0 || minMult > 1000) {
    minMult = 500;
    tariff.min_multiplier_permille = minMult;
    multiplierBandFixed = true;
  }

  let maxMult = Number(tariff.max_multiplier_permille);
  const legalMaxMult = Math.min(
    MAX_TARIFF_MULTIPLIER_PERMILLE,
    Math.max(1000, Math.floor((BAY_MAX_FEE_MINOR * 1000) / Math.round(replCost))),
  );
  if (!Number.isFinite(maxMult) || maxMult < 1000) {
    maxMult = legalMaxMult;
    tariff.max_multiplier_permille = maxMult;
    multiplierBandFixed = true;
  } else if (maxMult > MAX_TARIFF_MULTIPLIER_PERMILLE) {
    maxMult = legalMaxMult;
    tariff.max_multiplier_permille = maxMult;
    multiplierBandFixed = true;
    bayCeilingClamped = true;
  } else if (maxMult > legalMaxMult) {
    maxMult = legalMaxMult;
    tariff.max_multiplier_permille = maxMult;
    bayCeilingClamped = true;
  }

  const totalFixes =
    (versionFixed ? 1 : 0) +
    missingFieldsAdded +
    ratesRepaired +
    (multiplierBandFixed ? 1 : 0) +
    (bayCeilingClamped ? 1 : 0);

  if (totalFixes === 0) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      versionFixed: false,
      missingFieldsAdded: 0,
      ratesRepaired: 0,
      multiplierBandFixed: false,
      bayCeilingClamped: false,
      beforeScore,
      afterScore: beforeScore,
      summary: "Workshop tariff is already compliant (0 fixes needed).",
    };
  }

  const nextDoc = clone as unknown as JsonValue;
  const after = analyzeWorkshopTariffReadiness(nextDoc);
  const summaryParts: string[] = [];
  if (versionFixed) summaryParts.push("set version=1");
  if (missingFieldsAdded > 0) summaryParts.push(`filled ${missingFieldsAdded} missing field(s)`);
  if (ratesRepaired > 0) summaryParts.push(`repaired ${ratesRepaired} rate(s)`);
  if (multiplierBandFixed) summaryParts.push("normalized multiplier band");
  if (bayCeilingClamped) summaryParts.push("clamped bay fee ceiling");

  return {
    doc: nextDoc,
    changed: true,
    totalFixes,
    versionFixed,
    missingFieldsAdded,
    ratesRepaired,
    multiplierBandFixed,
    bayCeilingClamped,
    beforeScore,
    afterScore: after.readinessScore,
    summary: `Healed workshop tariff (${summaryParts.join(", ")}): ${beforeScore}% -> ${after.readinessScore}% (Grade ${after.grade}).`,
  };
}

/**
 * Compute a Cab Templates Fleet Coverage Readiness scorecard across loader version,
 * canonical class keys, fleet coverage %, class-misclassified units, cargo margin,
 * and interior room/anchor completeness (Engine #80).
 */
export function analyzeCabTemplatesReadiness(
  doc: JsonValue | null,
  unitsCatalog: readonly UnitCatalogEntry[] = [],
): CabTemplatesReadinessReport {
  const audit = auditCabTemplates(doc, unitsCatalog);
  const root = asRecord(doc);
  const templates = asRecord(root.templates);

  const versionValid = root.version !== undefined && Number(root.version) === CAB_TEMPLATES_VERSION;
  const unknownTemplateClasses = Object.keys(templates)
    .filter((k) => !(KNOWN_CAB_TEMPLATE_KEYS as readonly string[]).includes(k))
    .sort(ordinalCmp);

  const unitClassById = new Map<string, string>();
  let eligibleGroundUnitCount = 0;
  for (const u of unitsCatalog) {
    if (!u.unit_id) continue;
    unitClassById.set(u.unit_id, u.class ?? "");
    if (!u.is_ship && isGroundCabEligibleUnit(u.unit_id)) {
      eligibleGroundUnitCount++;
    }
  }
  const fleetCoveragePct =
    eligibleGroundUnitCount > 0
      ? roundAwayFromZero(
          ((eligibleGroundUnitCount - audit.uncoveredGroundUnits.length) /
            eligibleGroundUnitCount) *
            100,
        )
      : 100;

  const misclassifiedSet = new Set<string>();
  for (const key of KNOWN_CAB_TEMPLATE_KEYS) {
    const tmpl = asRecord(templates[key]);
    if (!Array.isArray(tmpl.applies)) continue;
    for (const rawUid of tmpl.applies) {
      const uid = String(rawUid ?? "").trim();
      if (!uid) continue;
      const walker = isWalkerCabUnit(uid, unitClassById);
      if ((key === "armour_cab" && walker) || (key === "walker_cab" && !walker)) {
        misclassifiedSet.add(uid);
      }
    }
  }
  const misclassifiedUnits = [...misclassifiedSet].sort(ordinalCmp);

  const minCargoMarginKg =
    audit.rows.length > 0
      ? audit.rows.reduce((acc, r) => Math.min(acc, r.cargoMarginKg), audit.rows[0]!.cargoMarginKg)
      : 0;
  const emptyRoomTemplates = audit.rows
    .filter((r) => r.roomCount === 0)
    .map((r) => r.templateKey)
    .sort(ordinalCmp);

  const payloadAndAnchorCount = audit.findings.filter(
    (f) => f.code === "PAYLOAD_UNDER_OCCUPANT" || f.code === "MISSING_INTERIOR_ANCHORS",
  ).length;
  const autoFixableCount =
    (!versionValid ? 1 : 0) +
    unknownTemplateClasses.length +
    audit.duplicateUnits.length +
    misclassifiedUnits.length +
    audit.uncoveredGroundUnits.length +
    payloadAndAnchorCount +
    emptyRoomTemplates.length;

  const rawScore =
    100 -
    audit.errorCount * 20 -
    audit.warnCount * 8 -
    (root.version === undefined ? 10 : 0) -
    misclassifiedUnits.length * 6 -
    emptyRoomTemplates.length * 8;
  const readinessScore = Math.max(0, Math.min(100, rawScore));
  const grade = workshopCabGrade(readinessScore);
  const readyForRelease =
    audit.errorCount === 0 &&
    versionValid &&
    audit.uncoveredGroundUnits.length === 0 &&
    misclassifiedUnits.length === 0 &&
    emptyRoomTemplates.length === 0 &&
    readinessScore >= 80;

  let nextPriorityAction = "Cab template fleet coverage checks passed";
  if (autoFixableCount > 0) {
    nextPriorityAction = `Heal ${autoFixableCount} cab template compliance issue(s) in 1 click`;
  } else if (audit.findings.some((f) => f.code === "EMPTY_TEMPLATE_APPLIES")) {
    nextPriorityAction = "Assign designs to empty cab template(s) or verify fleet catalog";
  }

  return {
    audit,
    versionValid,
    unknownTemplateClasses,
    eligibleGroundUnitCount,
    fleetCoveragePct,
    misclassifiedUnits,
    minCargoMarginKg,
    emptyRoomTemplates,
    autoFixableCount,
    readinessScore,
    grade,
    readyForRelease,
    nextPriorityAction,
  };
}

/**
 * 1-click idempotent Cab Templates full compliance healer: fixes table version, migrates
 * units out of unknown template classes, deduplicates & re-routes misclassified ground units
 * into canonical `armour_cab` / `walker_cab` templates (synthesizing missing canonical
 * templates when needed), assigns all uncovered ground units, lifts under-occupant payload
 * ceilings, and seeds missing cab interior rooms & anchors (Engine #80).
 */
export function healCabTemplatesFull(
  doc: JsonValue,
  unitsCatalog: readonly UnitCatalogEntry[] = [],
): CabTemplatesFullHealResult {
  const before = analyzeCabTemplatesReadiness(doc, unitsCatalog);
  const beforeScore = before.readinessScore;
  const clone = JSON.parse(JSON.stringify(doc)) as Record<string, unknown>;

  let versionFixed = false;
  let unknownClassesRemoved = 0;
  let migratedFromUnknown = 0;
  let templatesSynthesized = 0;
  let duplicatesRemoved = 0;
  let misclassifiedReassigned = 0;
  let uncoveredAssigned = 0;
  let payloadCeilingsRaised = 0;
  let interiorsSeeded = 0;
  let anchorsRepaired = 0;

  // Stage 1: Table version
  if (clone.version === undefined || Number(clone.version) !== CAB_TEMPLATES_VERSION) {
    clone.version = CAB_TEMPLATES_VERSION;
    versionFixed = true;
  }

  const templates: Record<string, unknown> =
    clone.templates && typeof clone.templates === "object" && !Array.isArray(clone.templates)
      ? (clone.templates as Record<string, unknown>)
      : {};
  clone.templates = templates;

  const unitClassById = new Map<string, string>();
  for (const u of unitsCatalog) {
    if (u.unit_id) unitClassById.set(u.unit_id, u.class ?? "");
  }
  const canonicalKeyFor = (uid: string): "armour_cab" | "walker_cab" =>
    isWalkerCabUnit(uid, unitClassById) ? "walker_cab" : "armour_cab";

  // Stage 2: Remove unknown template classes and harvest their units
  const harvestedFromUnknown: string[] = [];
  const unknownKeys = Object.keys(templates)
    .filter((k) => !(KNOWN_CAB_TEMPLATE_KEYS as readonly string[]).includes(k))
    .sort(ordinalCmp);
  for (const uk of unknownKeys) {
    const tmpl = asRecord(templates[uk]);
    if (Array.isArray(tmpl.applies)) {
      for (const rawUid of tmpl.applies) {
        const uid = String(rawUid ?? "").trim();
        if (uid) harvestedFromUnknown.push(uid);
      }
    }
    delete templates[uk];
    unknownClassesRemoved++;
  }

  // Stage 3: Two-pass canonical deduplication, misclassification re-routing, and uncovered assignment
  const claimed = new Set<string>();
  const keptByKey: Record<"armour_cab" | "walker_cab", string[]> = {
    armour_cab: [],
    walker_cab: [],
  };
  const wrongByKey: Record<"armour_cab" | "walker_cab", string[]> = {
    armour_cab: [],
    walker_cab: [],
  };

  // Pass 3a: Keep & claim units already sitting in their canonical template
  for (const key of KNOWN_CAB_TEMPLATE_KEYS) {
    if (!Object.prototype.hasOwnProperty.call(templates, key)) continue;
    const tmpl = asRecord(templates[key]);
    const rawApplies = Array.isArray(tmpl.applies) ? tmpl.applies : [];
    for (const rawUid of rawApplies) {
      const uid = String(rawUid ?? "").trim();
      if (!uid) continue;
      if (canonicalKeyFor(uid) === key) {
        if (claimed.has(uid)) {
          duplicatesRemoved++;
        } else {
          claimed.add(uid);
          keptByKey[key].push(uid);
        }
      } else {
        wrongByKey[key].push(uid);
      }
    }
  }

  // Pass 3b: Resolve units sitting in the wrong canonical template (drop duplicates, re-route pure misclassifications)
  const queuedByKey: Record<"armour_cab" | "walker_cab", string[]> = {
    armour_cab: [],
    walker_cab: [],
  };
  for (const key of KNOWN_CAB_TEMPLATE_KEYS) {
    for (const uid of wrongByKey[key]) {
      if (claimed.has(uid)) {
        duplicatesRemoved++;
      } else {
        claimed.add(uid);
        queuedByKey[canonicalKeyFor(uid)].push(uid);
        misclassifiedReassigned++;
      }
    }
  }

  // Pass 3c: Route units harvested from removed unknown classes
  for (const uid of [...harvestedFromUnknown].sort(ordinalCmp)) {
    if (claimed.has(uid)) {
      duplicatesRemoved++;
    } else {
      claimed.add(uid);
      queuedByKey[canonicalKeyFor(uid)].push(uid);
      migratedFromUnknown++;
    }
  }

  // Pass 3d: Route uncovered ground units from catalog
  const sortedUncovered = [...before.audit.uncoveredGroundUnits].sort(ordinalCmp);
  for (const uid of sortedUncovered) {
    if (claimed.has(uid)) continue;
    claimed.add(uid);
    queuedByKey[canonicalKeyFor(uid)].push(uid);
    uncoveredAssigned++;
  }

  // Pass 3e: Flush queued additions into canonical templates (synthesizing missing canonical templates as needed)
  for (const key of KNOWN_CAB_TEMPLATE_KEYS) {
    const queue = queuedByKey[key].sort(ordinalCmp);
    if (!Object.prototype.hasOwnProperty.call(templates, key)) {
      if (queue.length === 0) continue;
      templates[key] = buildCanonicalCabTemplate(key);
      templatesSynthesized++;
    }
    const tmpl = asRecord(templates[key]);
    const finalApplies = [...keptByKey[key], ...queue];
    const origApplies = Array.isArray(tmpl.applies)
      ? tmpl.applies.map((u) => String(u ?? "").trim()).filter(Boolean)
      : [];
    const changedApplies =
      finalApplies.length !== origApplies.length ||
      finalApplies.some((u, idx) => origApplies[idx] !== u);
    if (changedApplies || !Array.isArray(tmpl.applies)) {
      tmpl.applies = finalApplies;
      templates[key] = tmpl;
    }
  }

  // Stages 4 & 5: Payload ceiling floor & interior rooms/anchors for every remaining template
  for (const key of Object.keys(templates).sort(ordinalCmp)) {
    const tmpl = asRecord(templates[key]);
    const logi = asRecord(tmpl.logistics);
    const berths = Math.max(1, Number(logi.berths ?? 1));
    const occKg = Math.max(50, Number(logi.occupant_allowance_kg ?? 100));
    const ceilKg = Number(logi.payload_ceiling_kg ?? 220);
    const minNeeded = berths * occKg;
    if (ceilKg < minNeeded) {
      logi.payload_ceiling_kg = minNeeded + 120;
      tmpl.logistics = logi;
      payloadCeilingsRaised++;
    }

    const interior = asRecord(tmpl.interior);
    const rooms = Array.isArray(interior.rooms) ? interior.rooms : [];
    let roomIds = rooms
      .map((r) => String(asRecord(r).id ?? "").trim())
      .filter(Boolean);
    let seededNow = false;
    if (roomIds.length === 0) {
      const canonical = buildCanonicalCabTemplate(
        key === "walker_cab" ? "walker_cab" : "armour_cab",
      );
      const canonInterior = asRecord(canonical.interior);
      interior.rooms = canonInterior.rooms;
      if (!interior.exits) interior.exits = [];
      if (!interior.gauges) interior.gauges = { locker: ["cab"] };
      roomIds = ["cab", "locker"];
      interiorsSeeded++;
      seededNow = true;
    }
    const roomSet = new Set(roomIds);
    const firstRoomId = roomIds[0]!;
    const secondRoomId = roomIds.length > 1 ? roomIds[1]! : firstRoomId;
    const spaceId = String(interior.space ?? "").trim();
    const storeId = String(interior.store ?? "").trim();
    if ((spaceId && !roomSet.has(spaceId)) || (seededNow && !spaceId)) {
      interior.space = firstRoomId;
      anchorsRepaired++;
    }
    if ((storeId && !roomSet.has(storeId)) || (seededNow && !storeId)) {
      interior.store = secondRoomId;
      anchorsRepaired++;
    }
    tmpl.interior = interior;
    templates[key] = tmpl;
  }

  const totalFixes =
    (versionFixed ? 1 : 0) +
    unknownClassesRemoved +
    templatesSynthesized +
    duplicatesRemoved +
    misclassifiedReassigned +
    uncoveredAssigned +
    payloadCeilingsRaised +
    interiorsSeeded +
    anchorsRepaired;

  if (totalFixes === 0) {
    return {
      doc,
      changed: false,
      totalFixes: 0,
      versionFixed: false,
      unknownClassesRemoved: 0,
      migratedFromUnknown: 0,
      templatesSynthesized: 0,
      duplicatesRemoved: 0,
      misclassifiedReassigned: 0,
      uncoveredAssigned: 0,
      payloadCeilingsRaised: 0,
      interiorsSeeded: 0,
      anchorsRepaired: 0,
      beforeScore,
      afterScore: beforeScore,
      summary: "Cab templates are already compliant (0 fixes needed).",
    };
  }

  const nextDoc = clone as unknown as JsonValue;
  const after = analyzeCabTemplatesReadiness(nextDoc, unitsCatalog);
  const summaryParts: string[] = [];
  if (versionFixed) summaryParts.push("set version=1");
  if (unknownClassesRemoved > 0) summaryParts.push(`migrated ${unknownClassesRemoved} unknown class(es)`);
  if (templatesSynthesized > 0) summaryParts.push(`synthesized ${templatesSynthesized} template(s)`);
  if (duplicatesRemoved > 0) summaryParts.push(`deduplicated ${duplicatesRemoved} unit(s)`);
  if (misclassifiedReassigned > 0) summaryParts.push(`re-routed ${misclassifiedReassigned} misclassified unit(s)`);
  if (uncoveredAssigned > 0) summaryParts.push(`assigned ${uncoveredAssigned} uncovered unit(s)`);
  if (payloadCeilingsRaised > 0) summaryParts.push(`raised ${payloadCeilingsRaised} payload ceiling(s)`);
  if (interiorsSeeded > 0) summaryParts.push(`seeded ${interiorsSeeded} cab interior(s)`);
  if (anchorsRepaired > 0) summaryParts.push(`repaired ${anchorsRepaired} anchor(s)`);

  return {
    doc: nextDoc,
    changed: true,
    totalFixes,
    versionFixed,
    unknownClassesRemoved,
    migratedFromUnknown,
    templatesSynthesized,
    duplicatesRemoved,
    misclassifiedReassigned,
    uncoveredAssigned,
    payloadCeilingsRaised,
    interiorsSeeded,
    anchorsRepaired,
    beforeScore,
    afterScore: after.readinessScore,
    summary: `Healed cab fleet compliance (${summaryParts.join(", ")}): ${beforeScore}% -> ${after.readinessScore}% (Grade ${after.grade}).`,
  };
}
