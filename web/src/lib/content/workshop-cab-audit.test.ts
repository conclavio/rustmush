import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeCabTemplatesReadiness,
  analyzeWorkshopTariffReadiness,
  auditCabTemplates,
  auditWorkshopTariff,
  clampTariffToBayCeiling,
  healCabTemplatesFull,
  healWorkshopTariffCompliance,
  repairCabTemplateConflicts,
} from "./workshop-cab-audit";

describe("auditWorkshopTariff & clampTariffToBayCeiling", () => {
  it("flags bay ceiling overshoot and invalid multiplier band, then clamps cleanly", () => {
    const brokenTariff: JsonValue = {
      version: 1,
      tariff: {
        cost_per_structural_point_repair: 100,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 80000,
        base_duration_ic_reconstruct_section: 28800,
        cost_repair_component: 20000,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 50000,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 25,
        duration_ic_rearm_component: 1800,
        min_multiplier_permille: 500,
        max_multiplier_permille: 2500,
      },
    };

    const report = auditWorkshopTariff(brokenTariff);
    expect(report.exceedsBayCeiling).toBe(true);
    expect(report.refitMaxCr).toBe(1250);
    expect(report.estimates).toHaveLength(3);
    expect(report.findings.some((f) => f.code === "EXCEEDS_BAY_CEILING")).toBe(true);

    const { doc: clamped, fixedCount } = clampTariffToBayCeiling(brokenTariff);
    expect(fixedCount).toBe(1);
    const after = auditWorkshopTariff(clamped);
    expect(after.exceedsBayCeiling).toBe(false);
    expect(after.maxMultPermille).toBe(2000);
    expect(after.refitMaxCr).toBe(1000);
  });
});

describe("auditCabTemplates & repairCabTemplateConflicts", () => {
  it("detects duplicate assignments, under-occupant payload ceiling, and uncovered ground units, then repairs", () => {
    const cabDoc: JsonValue = {
      version: 1,
      templates: {
        armour_cab: {
          applies: ["tacsim.unit.line_tank", "tacsim.unit.biped_mk1"],
          logistics: { berths: 2, occupant_allowance_kg: 100, payload_ceiling_kg: 150 },
          interior: {
            space: "cab",
            store: "locker",
            rooms: [{ id: "cab" }, { id: "locker" }],
          },
        },
        walker_cab: {
          applies: ["tacsim.unit.biped_mk1"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
          interior: {
            space: "cab",
            store: "locker",
            rooms: [{ id: "cab" }, { id: "locker" }],
          },
        },
      },
    };

    const report = auditCabTemplates(cabDoc, [
      { pack_id: "tacsim.unit.line_tank", repo_path: "units/line_tank.json", unit_id: "tacsim.unit.line_tank", label: "Line Tank", class: "vehicle", is_ship: false, total_armor: 400, total_internals: 200, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 45 },
      { pack_id: "tacsim.unit.biped_mk1", repo_path: "units/biped_mk1.json", unit_id: "tacsim.unit.biped_mk1", label: "Biped Mk1", class: "walker", is_ship: false, total_armor: 320, total_internals: 180, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 38 },
      { pack_id: "tacsim.unit.heavy_mk1", repo_path: "units/heavy_mk1.json", unit_id: "tacsim.unit.heavy_mk1", label: "Heavy Tank", class: "vehicle", is_ship: false, total_armor: 600, total_internals: 280, section_count: 4, weapon_count: 3, interior_room_count: 2, dry_mass_t: 65 },
      { pack_id: "tacsim.unit.dray", repo_path: "units/dray.json", unit_id: "tacsim.unit.dray", label: "Dray", class: "ship", is_ship: true, total_armor: 100, total_internals: 200, section_count: 3, weapon_count: 1, interior_room_count: 4, dry_mass_t: 320 },
    ]);

    expect(report.duplicateUnits).toEqual(["tacsim.unit.biped_mk1"]);
    expect(report.uncoveredGroundUnits).toEqual(["tacsim.unit.heavy_mk1"]);
    expect(report.findings.some((f) => f.code === "DUPLICATE_UNIT_ASSIGNMENT")).toBe(true);
    expect(report.findings.some((f) => f.code === "PAYLOAD_UNDER_OCCUPANT")).toBe(true);
    expect(report.findings.some((f) => f.code === "UNCOVERED_GROUND_UNIT")).toBe(true);

    const { doc: fixed, fixedCount } = repairCabTemplateConflicts(cabDoc);
    expect(fixedCount).toBe(2);
    const after = auditCabTemplates(fixed);
    expect(after.errorCount).toBe(0);
    expect(after.duplicateUnits).toHaveLength(0);
  });

  it("repairs non-positive workshop tariff rates and broken cab interior room anchors", () => {
    const zeroRateTariff: JsonValue = {
      version: 1,
      tariff: {
        cost_per_structural_point_repair: 0,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 80000,
        base_duration_ic_reconstruct_section: 28800,
        cost_repair_component: -5,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 40000,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 0,
        duration_ic_rearm_component: 1800,
        min_multiplier_permille: 500,
        max_multiplier_permille: 2000,
      },
    };
    const { doc: fixedTariff, fixedCount: tFixes } = clampTariffToBayCeiling(zeroRateTariff);
    expect(tFixes).toBe(3);
    expect(auditWorkshopTariff(fixedTariff).errorCount).toBe(0);

    const badAnchorCab: JsonValue = {
      version: 1,
      templates: {
        armour_cab: {
          applies: ["tacsim.unit.scout_mk1"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
          interior: {
            space: "missing_cab",
            store: "missing_locker",
            rooms: [{ id: "cockpit" }],
          },
        },
      },
    };
    expect(auditCabTemplates(badAnchorCab).findings.some((f) => f.code === "MISSING_INTERIOR_ANCHORS")).toBe(true);
    const { doc: fixedCab, fixedCount: cFixes } = repairCabTemplateConflicts(badAnchorCab);
    expect(cFixes).toBe(2);
    expect(auditCabTemplates(fixedCab).findings).toHaveLength(0);
  });

  it("enforces WorkshopFacilityTariff div_ceil ceiling, loader upper bounds, and canonical cab template classes", () => {
    // 99,010 * 1,010 = 100,000,100 -> Rust div_ceil(1000) = 100,001 > 100,000 BAY_MAX_FEE_MINOR
    const divCeilTariff: JsonValue = {
      version: 1,
      tariff: {
        cost_per_structural_point_repair: 100,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 2_000_000_000,
        base_duration_ic_reconstruct_section: 3_000_000,
        cost_repair_component: 20000,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 99010,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 25,
        duration_ic_rearm_component: 1800,
        min_multiplier_permille: 500,
        max_multiplier_permille: 1010,
      },
    };
    const rep = auditWorkshopTariff(divCeilTariff);
    expect(rep.exceedsBayCeiling).toBe(true);
    expect(rep.refitMaxCr).toBe(1000.01);
    expect(rep.findings.filter((f) => f.code === "RATE_EXCEEDS_LOADER_MAX")).toHaveLength(2);

    const { doc: clamped } = clampTariffToBayCeiling(divCeilTariff);
    const after = auditWorkshopTariff(clamped);
    expect(after.errorCount).toBe(0);

    // Unknown cab template class & wrong table version
    const badVersionCab: JsonValue = {
      version: 2,
      templates: {
        custom_cab: {
          applies: ["tacsim.unit.line_tank"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
          interior: { space: "cab", store: "locker", rooms: [{ id: "cab" }, { id: "locker" }] },
        },
      },
    };
    const cabRep = auditCabTemplates(badVersionCab);
    expect(cabRep.findings.some((f) => f.code === "INVALID_TEMPLATE_VERSION")).toBe(true);
    expect(cabRep.findings.some((f) => f.code === "UNKNOWN_TEMPLATE_CLASS")).toBe(true);
  });

  it("synthesizes missing canonical walker_cab template and heals workshop tariff compliance idempotently", () => {
    const partialTariff: JsonValue = {
      version: 2,
      tariff: {
        cost_per_structural_point_repair: 100,
        duration_ic_per_structural_point_repair: 36,
        base_cost_reconstruct_section: 80000,
        base_duration_ic_reconstruct_section: 28800,
        cost_repair_component: 0,
        duration_ic_repair_component: 7200,
        labor_cost_replace_component: 50000,
        duration_ic_replace_component: 14400,
        cost_per_ammo_round: 25,
        min_multiplier_permille: 1200,
        max_multiplier_permille: 2500,
      },
    };
    const tBefore = analyzeWorkshopTariffReadiness(partialTariff);
    expect(tBefore.grade).toBe("F");
    expect(tBefore.missingFieldKeys).toEqual(["duration_ic_rearm_component"]);
    const tHeal = healWorkshopTariffCompliance(partialTariff);
    expect(tHeal.changed).toBe(true);
    expect(tHeal.versionFixed).toBe(true);
    expect(tHeal.missingFieldsAdded).toBe(1);
    expect(tHeal.bayCeilingClamped).toBe(true);
    const tAfter = analyzeWorkshopTariffReadiness(tHeal.doc);
    expect(tAfter.readinessScore).toBe(100);
    expect(tAfter.readyForRelease).toBe(true);
    expect(healWorkshopTariffCompliance(tHeal.doc).changed).toBe(false);

    // Cab table missing walker_cab completely with an uncovered walker unit
    const armorOnlyCab: JsonValue = {
      version: 2,
      templates: {
        armour_cab: {
          applies: ["tacsim.unit.line_tank"],
          logistics: { berths: 1, occupant_allowance_kg: 100, payload_ceiling_kg: 220 },
          interior: { space: "cab", store: "locker", rooms: [{ id: "cab" }, { id: "locker" }] },
        },
      },
    };
    const catalogUnits = [
      { pack_id: "tacsim.unit.line_tank", repo_path: "units/line_tank.json", unit_id: "tacsim.unit.line_tank", label: "Line Tank", class: "vehicle", is_ship: false, total_armor: 400, total_internals: 200, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 45 },
      { pack_id: "tacsim.unit.biped_mk1", repo_path: "units/biped_mk1.json", unit_id: "tacsim.unit.biped_mk1", label: "Biped Mk1", class: "walker", is_ship: false, total_armor: 320, total_internals: 180, section_count: 4, weapon_count: 2, interior_room_count: 2, dry_mass_t: 38 },
    ];
    const cBefore = analyzeCabTemplatesReadiness(armorOnlyCab, catalogUnits);
    expect(cBefore.fleetCoveragePct).toBe(50);
    const cHeal = healCabTemplatesFull(armorOnlyCab, catalogUnits);
    expect(cHeal.changed).toBe(true);
    expect(cHeal.templatesSynthesized).toBe(1);
    expect(cHeal.uncoveredAssigned).toBe(1);
    const cAfter = analyzeCabTemplatesReadiness(cHeal.doc, catalogUnits);
    expect(cAfter.fleetCoveragePct).toBe(100);
    expect(cAfter.readinessScore).toBe(100);
    expect(cAfter.readyForRelease).toBe(true);
    expect(healCabTemplatesFull(cHeal.doc, catalogUnits).changed).toBe(false);
  });
});
