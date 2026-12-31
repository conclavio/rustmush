// @vitest-environment jsdom
import { render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CatalogStudio from "./CatalogStudio.svelte";

const RECIPE_PACK: JsonValue = {
  manifest: { id: "tacsim.industry.recipes", version: 2, kind: "rules_definition", requires: [] },
  entries: {
    fast_parts: {
      kind: "recipe",
      def: {
        label: "Instant Parts",
        requires: ["tacsim.works"],
        work_units: 1,
        inputs: [{ commodity: "carbon_ore", units: 1 }],
        outputs: [{ commodity: "industrial_parts", units: 2 }],
      },
    },
  },
};

describe("CatalogStudio Industry Facility & Margin Audit", () => {
  it("flags a cr/hr outlier recipe and offers no button that retunes it", async () => {
    const cat = emptyCatalog();
    cat.goods.push(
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
    );

    const onChange = vi.fn();
    const { getByText, queryByRole } = render(CatalogStudio, {
      props: {
        documentJson: RECIPE_PACK,
        catalog: cat,
        onChange,
      },
    });

    expect(getByText(/Industry Balance:/i)).toBeTruthy();
    expect(getByText(/CR_PER_HOUR_OUTLIER/i)).toBeTruthy();

    expect(queryByRole("button", { name: /Rebalance|Balance All|Heal Industry/i })).toBeNull();
  });

  it("displays end-to-end BOM raw feedstock rollup of an underwater recipe pack", async () => {
    const cat = emptyCatalog();
    cat.goods.push(
      { id: "metal_ore", label: "Metal Ore", family: "ore", class: "raw", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: { "si.mass_kg": 1000 }, reference_major: 100 },
      { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 250 },
      { id: "alloys", label: "Alloys", family: "alloys", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000 }, reference_major: 450 },
    );
    const underwaterPack: JsonValue = {
      manifest: { id: "tacsim.industry.bom", version: 1, kind: "rules_definition", requires: [] },
      entries: {
        "rec.alloy": {
          kind: "recipe",
          def: {
            label: "Forge Alloys",
            requires: ["tacsim.foundry"],
            work_units: 3,
            inputs: [{ commodity: "metals", units: 2 }],
            outputs: [{ commodity: "alloys", units: 1 }],
          },
        },
        "rec.smelt": {
          kind: "recipe",
          def: {
            label: "Smelt Metals",
            requires: ["tacsim.smelter"],
            work_units: 2,
            inputs: [{ commodity: "metal_ore", units: 2 }],
            outputs: [{ commodity: "metals", units: 1 }],
          },
        },
      },
    };
    const onChange = vi.fn();
    const { getByTestId, queryByTestId } = render(CatalogStudio, {
      props: { documentJson: underwaterPack, catalog: cat, onChange },
    });

    const bom = getByTestId("supply-chain-bom");
    expect(bom.textContent).toContain("End-to-End BOM (alloys, depth 2)");
    expect(bom.textContent).toContain("4x metal_ore");

    expect(queryByTestId("fix-underwater-recipes-btn")).toBeNull();
  });
});
