// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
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
  it("flags cr/hr outlier recipe and rebalances work_units in one click", async () => {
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
    const { getByRole, getByText } = render(CatalogStudio, {
      props: {
        documentJson: RECIPE_PACK,
        catalog: cat,
        onChange,
      },
    });

    expect(getByText(/Industry Balance:/i)).toBeTruthy();
    expect(getByText(/CR_PER_HOUR_OUTLIER/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Rebalance Work Units/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const patched = onChange.mock.calls[0]?.[0] as Record<
      string,
      Record<string, Record<string, Record<string, unknown>>>
    >;
    expect(Number(patched.entries?.fast_parts?.def?.work_units ?? 0)).toBeGreaterThan(10);
  });
});
