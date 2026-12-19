import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";
import {
  auditIndustryPack,
  rebalanceRecipeWorkUnits,
  repairIndustryPack,
} from "./industry-facility-audit";

const GOODS: GoodCatalogEntry[] = [
  {
    id: "carbon_ore",
    label: "Carbon Ore",
    family: "ore",
    class: "raw",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000 },
    reference_major: 50,
  },
  {
    id: "structural_alloys",
    label: "Structural Alloys",
    family: "metals",
    class: "refined",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000 },
    reference_major: 300,
  },
  {
    id: "industrial_parts",
    label: "Industrial Parts",
    family: "manufactured",
    class: "finished",
    ledger_unit: "t",
    quote_unit: "t",
    stowage: "stow.bulk",
    measures: { "si.mass_kg": 1000 },
    reference_major: 1000,
  },
];

const SAMPLE_INDUSTRY_PACK: JsonValue = {
  manifest: { id: "tacsim.industry.recipes", version: 2, kind: "rules_definition", requires: [] },
  entries: {
    good_smelt: {
      kind: "recipe",
      def: {
        label: "Alloy Smelt",
        requires: ["tacsim.works"],
        work_units: 4,
        inputs: [{ commodity: "carbon_ore", units: 4 }],
        outputs: [{ commodity: "structural_alloys", units: 2 }],
      },
    },
    underwater_job: {
      kind: "recipe",
      def: {
        label: "Scrap Regrind",
        requires: ["tacsim.works"],
        work_units: 2,
        inputs: [{ commodity: "industrial_parts", units: 2 }],
        outputs: [{ commodity: "carbon_ore", units: 2 }],
      },
    },
    exploit_print: {
      kind: "recipe",
      def: {
        label: "Instant Parts",
        requires: ["tacsim.yard"],
        work_units: 1,
        inputs: [{ commodity: "carbon_ore", units: 1 }],
        outputs: [{ commodity: "industrial_parts", units: 2 }],
      },
    },
  },
};

describe("industry-facility-audit", () => {
  it("groups facilities, flags underwater and cr/hr outlier recipes, and rebalances work units", () => {
    const rep = auditIndustryPack(SAMPLE_INDUSTRY_PACK, GOODS);
    expect(rep.recipeCount).toBe(3);
    expect(rep.underwaterCount).toBe(1);
    expect(rep.outlierCount).toBe(1);
    expect(rep.facilities.map((f) => f.facility)).toEqual(["tacsim.works", "tacsim.yard"]);
    expect(rep.findings.some((f) => f.code === "UNDERWATER_RECIPE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "CR_PER_HOUR_OUTLIER")).toBe(true);

    const { updated, nextWorkUnits } = rebalanceRecipeWorkUnits(
      SAMPLE_INDUSTRY_PACK,
      "exploit_print",
      GOODS,
      120,
    );
    expect(nextWorkUnits).toBeGreaterThan(10);
    const after = auditIndustryPack(updated, GOODS);
    expect(after.outlierCount).toBe(0);
  });

  it("flags duplicate I/O lines, zero work_units, invalid output_lots, and heals the pack in one click", () => {
    const brokenPack: JsonValue = {
      manifest: { id: "tacsim.industry.recipes", version: 5, kind: "rules_definition" },
      entries: {
        sloppy_smelt: {
          kind: "recipe",
          def: {
            label: "Sloppy Smelt",
            output_lots: "invalid_mode",
            requires: [],
            work_units: 0,
            inputs: [
              { commodity: "carbon_ore", units: 2 },
              { commodity: "carbon_ore", units: 2 },
            ],
            outputs: [{ commodity: "structural_alloys", units: 2 }],
          },
        },
      },
    };
    const before = auditIndustryPack(brokenPack, GOODS);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("NON_POSITIVE_WORK_UNITS")).toBe(true);
    expect(codes.has("DUPLICATE_RECIPE_IO")).toBe(true);
    expect(codes.has("INVALID_OUTPUT_LOTS")).toBe(true);
    expect(codes.has("MISSING_FACILITY_REQ")).toBe(true);

    const { doc: healed, fixedCount } = repairIndustryPack(brokenPack, GOODS, 120);
    expect(fixedCount).toBeGreaterThanOrEqual(4);
    const after = auditIndustryPack(healed, GOODS);
    expect(after.errorCount).toBe(0);
    expect(after.warningCount).toBe(0);
    expect(after.balanceScore).toBe(100);
  });

  it("flags non-positive I/O line units and self-cycle recipes, and heals zero-unit lines in one click", () => {
    const cyclicPack: JsonValue = {
      manifest: { id: "tacsim.industry.edge", version: 1, kind: "rules_definition" },
      entries: {
        bad_loop: {
          kind: "recipe",
          def: {
            label: "Bad Loop",
            requires: ["tacsim.works"],
            work_units: 4,
            inputs: [{ commodity: "carbon_ore", units: 0 }],
            outputs: [
              { commodity: "carbon_ore", units: 1 },
              { commodity: "structural_alloys", units: 1 },
            ],
          },
        },
      },
    };
    const before = auditIndustryPack(cyclicPack, GOODS);
    expect(before.findings.some((f) => f.code === "NON_POSITIVE_IO_UNITS")).toBe(true);
    expect(before.findings.some((f) => f.code === "SELF_CYCLE_RECIPE")).toBe(true);

    const { doc: healed, fixedCount } = repairIndustryPack(cyclicPack, GOODS, 120);
    expect(fixedCount).toBeGreaterThanOrEqual(1);
    const after = auditIndustryPack(healed, GOODS);
    expect(after.findings.some((f) => f.code === "NON_POSITIVE_IO_UNITS")).toBe(false);

    // Deduplicates repeated facility capabilities and safely repairs non-numeric NaN units
    const nanDupPack: JsonValue = {
      manifest: { id: "tacsim.industry.nan", version: 1, kind: "rules_definition" },
      entries: {
        nan_recipe: {
          kind: "recipe",
          def: {
            label: "NaN Test",
            requires: ["tacsim.works", "tacsim.works"],
            work_units: 4,
            inputs: [{ commodity: "carbon_ore", units: "bad_num" as unknown as number }],
            outputs: [{ commodity: "structural_alloys", units: 2 }],
          },
        },
      },
    };
    expect(auditIndustryPack(nanDupPack, GOODS).facilities[0]?.recipeCount).toBe(1);
    const { doc: fixedNan } = repairIndustryPack(nanDupPack, GOODS, 120);
    const fixedInputs = (fixedNan as { entries: { nan_recipe: { def: { inputs: Array<{ units: number }> } } } }).entries.nan_recipe.def.inputs;
    expect(fixedInputs[0]?.units).toBe(1);
  });
});
