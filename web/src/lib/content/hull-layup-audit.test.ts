import { describe, expect, it } from "vitest";
import type { JsonValue } from "$lib/proto";
import type { GoodCatalogEntry, UnitCatalogEntry } from "$lib/content/store";
import {
  analyzeHullLayupReadiness,
  auditHullLayupPack,
  healHullLayupFleetPack,
  repairHullLayupPack,
} from "./hull-layup-audit";

function makeUnit(
  id: string,
  unitClass: string,
  dryMassT: number,
  isShip = false,
): UnitCatalogEntry {
  return {
    pack_id: `tacsim.pack.${id}`,
    repo_path: `units/${id}.json`,
    unit_id: `tacsim.unit.${id}`,
    label: id,
    class: unitClass,
    is_ship: isShip,
    total_armor: 1000,
    total_internals: 400,
    section_count: 3,
    weapon_count: 1,
    interior_room_count: isShip ? 5 : 0,
    dry_mass_t: dryMassT,
  };
}

const sampleUnits: UnitCatalogEntry[] = [
  makeUnit("dray", "hauler", 240, true),
  makeUnit("biped_mk1", "walker", 54, false),
  makeUnit("tv_escort", "vehicle", 8, false),
];

const sampleGoods: GoodCatalogEntry[] = [
  {
    id: "structural_alloys",
    label: "Structural Alloys",
    family: "refined",
    class: "bulk",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000 },
    reference_major: 450,
  },
  {
    id: "industrial_parts",
    label: "Industrial Parts",
    family: "manufactured",
    class: "bulk",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000 },
    reference_major: 520,
  },
];

describe("auditHullLayupPack & repairHullLayupPack", () => {
  it("passes healthy shipped hull recipes with zero findings and computes Doc 39 shipyard bill", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.dray", units: 1 }],
            requires: ["tacsim.yard"],
            work_units: 288,
          },
        },
        biped_mk1: {
          kind: "recipe",
          def: {
            label: "Mk1 biped hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 34 },
              { commodity: "industrial_parts", units: 15 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.biped_mk1", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 72,
          },
        },
      },
    };

    const report = auditHullLayupPack(doc, sampleUnits, sampleGoods);
    expect(report.isHullPack).toBe(true);
    expect(report.hullCount).toBe(2);
    expect(report.lightHullCount).toBe(1);
    expect(report.heavyHullCount).toBe(1);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(0);
    expect(report.healthScore).toBe(100);

    const drayRow = report.rows.find((r) => r.entryId === "dray");
    expect(drayRow?.buildDays).toBe(12);
    expect(drayRow?.expectedWorkUnits).toBe(288);
    expect(drayRow?.materialsCr).toBe(163 * 450 + 55 * 520);
    expect(drayRow?.laborAndMarginCr).toBe(Math.round(288 * 68.75 * 1.25));

    const noop = repairHullLayupPack(doc, sampleUnits);
    expect(noop.fixedCount).toBe(0);
  });

  it("flags dry-mass work drift, yard tier mismatch, pooled lots, ratio drift, and repairs them in one click", () => {
    const broken: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "pooled",
            inputs: [
              { commodity: "structural_alloys", units: 300 },
              { commodity: "industrial_parts", units: 10 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.wrong", units: 2 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 48,
          },
        },
        biped_mk1: {
          kind: "recipe",
          def: {
            label: "Mk1 biped hull",
            output_lots: "each",
            inputs: [{ commodity: "structural_alloys", units: 40 }],
            outputs: [{ commodity: "tacsim.hull_kit.biped_mk1", units: 1 }],
            requires: [],
            work_units: 48,
          },
        },
      },
    };

    const before = auditHullLayupPack(broken, sampleUnits, sampleGoods);
    expect(before.errorCount).toBeGreaterThanOrEqual(5);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("HULL_OUTPUT_NOT_EACH")).toBe(true);
    expect(codes.has("KIT_OUTPUT_ID_MISMATCH")).toBe(true);
    expect(codes.has("HEAVY_YARD_TIER_MISMATCH")).toBe(true);
    expect(codes.has("WORK_UNITS_DRY_MASS_DRIFT")).toBe(true);
    expect(codes.has("BULK_EXCEEDS_DRY_MASS")).toBe(true);
    expect(codes.has("MISSING_YARD_CAPABILITY")).toBe(true);
    expect(codes.has("MISSING_BULK_LINE")).toBe(true);

    const { doc: repaired, fixedCount } = repairHullLayupPack(broken, sampleUnits);
    expect(fixedCount).toBeGreaterThanOrEqual(7);

    const after = auditHullLayupPack(repaired, sampleUnits, sampleGoods);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
    expect(after.healthScore).toBe(100);
    expect(after.rows.find((r) => r.entryId === "dray")?.workUnits).toBe(288);
    expect(after.rows.find((r) => r.entryId === "biped_mk1")?.yardTier).toBe("heavy");
  });

  it("treats legacy armour-class biped units as walkers, catches duplicate inputs & zero work_units, and repairs them", () => {
    const legacyBipedUnits: UnitCatalogEntry[] = [
      makeUnit("biped_mk1", "armour", 0, false),
    ];
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        biped_mk1: {
          kind: "recipe",
          def: {
            label: "Mk1 biped hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 20 },
              { commodity: "structural_alloys", units: 14 },
              { commodity: "industrial_parts", units: 15 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.biped_mk1", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 0,
          },
        },
      },
    };
    const before = auditHullLayupPack(doc, legacyBipedUnits, sampleGoods);
    expect(before.rows[0]?.unitClass).toBe("walker");
    expect(before.rows[0]?.expectedSharePct).toBe(70);
    expect(before.findings.some((f) => f.code === "DUPLICATE_INPUT_COMMODITY")).toBe(true);
    expect(before.findings.some((f) => f.code === "NON_POSITIVE_WORK_UNITS")).toBe(true);

    const { doc: fixedDoc, fixedCount } = repairHullLayupPack(doc, legacyBipedUnits);
    expect(fixedCount).toBe(2);
    const after = auditHullLayupPack(fixedDoc, legacyBipedUnits, sampleGoods);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
    expect(after.rows[0]?.workUnits).toBe(48);
    expect(after.rows[0]?.alloysT).toBe(34);
  });

  it("flags extra hull output lines and non-positive extra input lines, then repairs both", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
              { commodity: "wiring_harness", units: 0 },
              { commodity: "", units: 5 },
            ],
            outputs: [
              { commodity: "tacsim.hull_kit.dray", units: 1 },
              { commodity: "scrap_metal", units: 2 },
            ],
            requires: ["tacsim.yard"],
            work_units: 288,
          },
        },
      },
    };

    const before = auditHullLayupPack(doc, sampleUnits, sampleGoods);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("KIT_OUTPUT_ID_MISMATCH")).toBe(true);
    expect(codes.has("NON_POSITIVE_INPUT_UNITS")).toBe(true);

    const { doc: repaired, fixedCount } = repairHullLayupPack(doc, sampleUnits);
    expect(fixedCount).toBe(2);
    const after = auditHullLayupPack(repaired, sampleUnits, sampleGoods);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
  });

  it("flags and repairs non-numeric work_units without NaN corruption", () => {
    const corrupt: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        custom_rig: {
          kind: "recipe",
          def: {
            label: "Custom rig hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 30 },
              { commodity: "industrial_parts", units: 10 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.custom_rig", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: "corrupt",
          },
        },
      },
    };
    const before = auditHullLayupPack(corrupt, [], sampleGoods);
    expect(before.rows[0]?.workUnits).toBe(0);
    expect(Number.isFinite(before.totalSlipwayHours)).toBe(true);
    expect(before.findings.some((f) => f.code === "NON_POSITIVE_WORK_UNITS")).toBe(true);

    const { doc: repaired, fixedCount } = repairHullLayupPack(corrupt, []);
    expect(fixedCount).toBe(1);
    const after = auditHullLayupPack(repaired, [], sampleGoods);
    expect(after.errorCount).toBe(0);
    expect(after.rows[0]?.workUnits).toBe(48);
  });

  it("audits fleet buildability coverage, prunes orphan hull recipes, and synthesizes missing recipes idempotently", () => {
    const fleetUnits: UnitCatalogEntry[] = [
      ...sampleUnits,
      makeUnit("heavy_mk2", "vehicle", 65, false),
      makeUnit("corvette", "capital", 600, true),
      makeUnit("drone_mk1", "drone", 4, false),
    ];
    const partialDoc: JsonValue = {
      manifest: { id: "tacsim.industry.hulls", version: 3 },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 163 },
              { commodity: "industrial_parts", units: 55 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.dray", units: 1 }],
            requires: ["tacsim.yard"],
            work_units: 288,
          },
        },
        obsolete_hull: {
          kind: "recipe",
          def: {
            label: "Obsolete hull",
            output_lots: "each",
            inputs: [
              { commodity: "structural_alloys", units: 20 },
              { commodity: "industrial_parts", units: 7 },
            ],
            outputs: [{ commodity: "tacsim.hull_kit.obsolete_hull", units: 1 }],
            requires: ["tacsim.yard", "tacsim.yard.heavy"],
            work_units: 48,
          },
        },
      },
    };

    const before = analyzeHullLayupReadiness(partialDoc, fleetUnits, sampleGoods, 2, 1);
    expect(before.eligibleFleetUnitIds).toHaveLength(4);
    expect(before.uncoveredUnitIds).toEqual([
      "tacsim.unit.biped_mk1",
      "tacsim.unit.heavy_mk2",
      "tacsim.unit.tv_escort",
    ]);
    expect(before.orphanHullEntryIds).toEqual(["obsolete_hull"]);
    expect(before.fleetCoveragePct).toBe(25);
    expect(before.readyForRelease).toBe(false);

    const healed = healHullLayupFleetPack(partialDoc, fleetUnits, sampleGoods);
    expect(healed.changed).toBe(true);
    expect(healed.prunedOrphanIds).toEqual(["obsolete_hull"]);
    expect(healed.synthesizedEntryIds).toEqual(["biped_mk1", "heavy_mk2", "tv_escort"]);

    const after = analyzeHullLayupReadiness(healed.doc, fleetUnits, sampleGoods, 2, 1);
    expect(after.fleetCoveragePct).toBe(100);
    expect(after.readinessScore).toBe(100);
    expect(after.grade).toBe("A");
    expect(after.readyForRelease).toBe(true);
    expect(healHullLayupFleetPack(healed.doc, fleetUnits, sampleGoods).changed).toBe(false);
  });
});
