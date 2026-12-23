import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import type { GoodCatalogEntry } from "./store";
import {
  analyzeIndustryPackReadiness,
  auditIndustryPack,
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
  it("groups facilities, flags underwater and cr/hr outlier recipes", () => {
    const rep = auditIndustryPack(SAMPLE_INDUSTRY_PACK, GOODS);
    expect(rep.recipeCount).toBe(3);
    expect(rep.underwaterCount).toBe(1);
    expect(rep.outlierCount).toBe(1);
    expect(rep.facilities.map((f) => f.facility)).toEqual(["tacsim.works", "tacsim.yard"]);
    expect(rep.findings.some((f) => f.code === "UNDERWATER_RECIPE")).toBe(true);
    expect(rep.findings.some((f) => f.code === "CR_PER_HOUR_OUTLIER")).toBe(true);
  });

  it("flags duplicate I/O lines, zero work_units, and invalid output_lots", () => {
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
  });

  it("flags non-positive I/O line units and self-cycle recipes", () => {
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

    // Counts a facility once when a recipe names it twice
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
  });

  it("scores broken, over-16-line, empty, and multi-hop cyclic industry packs", () => {
    const richGoods: GoodCatalogEntry[] = [
      { id: "metal_ore", label: "Metal Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 70 },
      { id: "metals", label: "Metals", family: "metals", class: "refined", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 200 },
      { id: "carbon_ore", label: "Carbon Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: {}, reference_major: 50 },
      { id: "structural_alloys", label: "Structural Alloys", family: "metals", class: "refined", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
      { id: "industrial_parts", label: "Industrial Parts", family: "manufactured", class: "finished", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: {}, reference_major: 400 },
    ];

    // 1) Empty industry pack
    const emptyDoc: JsonValue = {
      manifest: { id: "tacsim.industry.empty", version: 1, kind: "rules_definition" },
      entries: {},
    };
    const emptyBefore = analyzeIndustryPackReadiness(emptyDoc, richGoods);
    expect(emptyBefore.recipeCount).toBe(0);
    expect(emptyBefore.findings.some((f) => f.code === "EMPTY_INDUSTRY_PACK")).toBe(true);
    expect(emptyBefore.readyForRelease).toBe(false);

    // 2) Broken pack with empty I/O, self-cycle, duplicate/zero units, an underwater recipe, and >16 lines
    const manyInputs = Array.from({ length: 18 }, (_, i) => ({
      commodity: `extra_mat_${i}`,
      units: 1,
    }));
    const brokenPack: JsonValue = {
      manifest: { id: "tacsim.industry.broken", version: 1, kind: "rules_definition" },
      entries: {
        empty_io_job: {
          kind: "recipe",
          def: { label: "Empty Job", output_lots: "bogus", requires: [], work_units: 0, inputs: [], outputs: [] },
        },
        self_loop_job: {
          kind: "recipe",
          def: {
            label: "Self Loop",
            requires: ["tacsim.works"],
            work_units: 4,
            inputs: [
              { commodity: "carbon_ore", units: 0 },
              { commodity: "carbon_ore", units: 2 },
            ],
            outputs: [
              { commodity: "carbon_ore", units: 1 },
              { commodity: "structural_alloys", units: 3 },
            ],
          },
        },
        underwater_job: {
          kind: "recipe",
          def: {
            label: "Underwater Fittings",
            requires: ["tacsim.works"],
            work_units: 1,
            inputs: [
              { commodity: "structural_alloys", units: 8 },
              { commodity: "carbon_ore", units: 1 },
            ],
            outputs: [{ commodity: "industrial_parts", units: 5 }],
          },
        },
        wide_job: {
          kind: "recipe",
          def: {
            label: "Wide Recipe",
            requires: ["tacsim.works"],
            work_units: 4,
            inputs: manyInputs,
            outputs: [{ commodity: "metals", units: 2 }],
          },
        },
      },
    };
    const brokenBefore = analyzeIndustryPackReadiness(brokenPack, richGoods);
    expect(brokenBefore.findings.some((f) => f.code === "EMPTY_RECIPE_IO")).toBe(true);
    expect(brokenBefore.findings.some((f) => f.code === "TOO_MANY_RECIPE_LINES")).toBe(true);
    expect(brokenBefore.findings.some((f) => f.code === "SELF_CYCLE_RECIPE")).toBe(true);
    expect(brokenBefore.findings.some((f) => f.code === "UNDERWATER_RECIPE")).toBe(true);

    // 3) Multi-hop BOM cycle detected as an error
    const multiCycleDoc: JsonValue = {
      manifest: { id: "tacsim.industry.cycle", version: 1, kind: "rules_definition" },
      entries: {
        step_a: {
          kind: "recipe",
          def: {
            label: "Step A",
            requires: ["tacsim.works"],
            work_units: 4,
            inputs: [{ commodity: "metals", units: 1 }],
            outputs: [{ commodity: "structural_alloys", units: 1 }],
          },
        },
        step_b: {
          kind: "recipe",
          def: {
            label: "Step B",
            requires: ["tacsim.works"],
            work_units: 4,
            inputs: [{ commodity: "structural_alloys", units: 1 }],
            outputs: [{ commodity: "metals", units: 2 }],
          },
        },
      },
    };
    const cycleRep = analyzeIndustryPackReadiness(multiCycleDoc, richGoods);
    expect(cycleRep.bomCycleCommodities).toEqual(["metals", "structural_alloys"]);
    expect(cycleRep.findings.some((f) => f.code === "MULTI_HOP_BOM_CYCLE")).toBe(true);
    expect(cycleRep.readyForRelease).toBe(false);
  });

  it("audits shipped industry packs", () => {
    const repoRoot = path.resolve(__dirname, "../../../..");
    const goodsRaw = JSON.parse(
      fs.readFileSync(path.join(repoRoot, "crates/tacsim/content/market/goods.json"), "utf8"),
    ) as { goods: GoodCatalogEntry[] };
    const shippedGoods = goodsRaw.goods;

    // 1) hulls-v2.json
    const hullsDoc = JSON.parse(
      fs.readFileSync(path.join(repoRoot, "crates/tacsim/content/industry/hulls-v2.json"), "utf8"),
    ) as JsonValue;
    const hullsReady = analyzeIndustryPackReadiness(hullsDoc, shippedGoods);
    expect(hullsReady.recipeCount).toBe(17);
    expect(hullsReady.readinessScore).toBe(100);
    expect(hullsReady.grade).toBe("A");
    expect(hullsReady.readyForRelease).toBe(true);

    // 2) relays/manufacture-v1.json (one unpriced relay_pair warning)
    const relayMfgDoc = JSON.parse(
      fs.readFileSync(path.join(repoRoot, "crates/tacsim/content/relays/manufacture-v1.json"), "utf8"),
    ) as JsonValue;
    const relayReady = analyzeIndustryPackReadiness(relayMfgDoc, shippedGoods);
    expect(relayReady.recipeCount).toBe(2);
    expect(relayReady.maxChainDepth).toBe(2);
    expect(relayReady.totalErrors).toBe(0);
    expect(relayReady.grade).toBe("A");
    expect(relayReady.readyForRelease).toBe(true);

    // 3) recipes-v2.json shows underwater, outliers and bottleneck as advice
    const recipesDoc = JSON.parse(
      fs.readFileSync(path.join(repoRoot, "crates/tacsim/content/industry/recipes-v2.json"), "utf8"),
    ) as JsonValue;
    const recipesBefore = analyzeIndustryPackReadiness(recipesDoc, shippedGoods);
    expect(recipesBefore.recipeCount).toBe(28);
    expect(recipesBefore.totalErrors).toBe(0);
    expect(recipesBefore.underwaterCount).toBe(1);
    expect(recipesBefore.outlierCount).toBe(5);
    expect(recipesBefore.bottleneckCount).toBe(1);
  });
});
