import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";
import { auditIndustryPack, rebalanceRecipeWorkUnits } from "./industry-facility-audit";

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
});
