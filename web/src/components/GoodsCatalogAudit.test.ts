// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import CatalogStudio from "./CatalogStudio.svelte";

const GOODS_DOC_WITH_BROKEN: JsonValue = {
  version: 10,
  measures: [
    { id: "si.mass_kg", unit: "kg", word: "mass" },
    { id: "si.volume_l", unit: "L", word: "volume" },
  ],
  goods: [
    {
      id: "metals",
      label: "Metal Concentrate",
      class: "trade",
      ledger_unit: "t",
      quote_unit: "t",
      stowage: "stow.bulk",
      measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
      reference_major: 200,
    },
    {
      id: "broken_ore",
      label: "Zero Mass Ore",
      class: "trade",
      ledger_unit: "t",
      quote_unit: "t",
      stowage: "stow.ore",
      measures: { "si.mass_kg": 0, "si.volume_l": 0 },
      reference_major: 0,
    },
  ],
};

describe("CatalogStudio Goods Catalog Density & Economy Audit", () => {
  it("flags invalid good measures/prices and repairs them in one click", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(CatalogStudio, {
      props: {
        documentJson: GOODS_DOC_WITH_BROKEN,
        catalog: null,
        onChange,
      },
    });

    expect(getByText(/Catalog Economy Score:/i)).toBeTruthy();
    expect(getByText(/INVALID_MEASURES/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Repair Invalid Measures/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const patched = onChange.mock.calls[0]?.[0] as {
      goods?: Array<{ id: string; reference_major: number; measures: Record<string, number> }>;
    };
    const repaired = patched.goods?.find((g) => g.id === "broken_ore");
    expect(repaired?.reference_major).toBe(10);
    expect(repaired?.measures["si.mass_kg"]).toBe(1000);
  });

  it("flags inverted ore-to-refined value-chain tiers and normalizes them in one click", async () => {
    const doc: JsonValue = {
      version: 10,
      measures: [
        { id: "si.mass_kg", unit: "kg", word: "mass" },
        { id: "si.volume_l", unit: "L", word: "volume" },
      ],
      goods: [
        { id: "metal_ore", label: "Metal Ore", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", measures: { "si.mass_kg": 1000, "si.volume_l": 500 }, reference_major: 70 },
        { id: "metals", label: "Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", measures: { "si.mass_kg": 1000, "si.volume_l": 400 }, reference_major: 60 },
      ],
    };
    const onChange = vi.fn();
    const { getByTestId, queryByTestId, rerender } = render(CatalogStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });

    const panel = getByTestId("goods-value-chain-panel");
    expect(panel.textContent).toContain("Grade B (75%)");
    expect(panel.textContent).toContain("1 inverted");

    await fireEvent.click(getByTestId("goods-normalize-tiers-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const fixed = onChange.mock.calls[0]?.[0] as JsonValue;
    await rerender({ documentJson: fixed, catalog: null, onChange });
    expect(getByTestId("goods-value-chain-panel").textContent).toContain("Grade A (100%)");
    expect(queryByTestId("goods-normalize-tiers-btn")).toBeNull();
  });

  it("renders unified Goods Catalog Readiness bar and heals missing consumables, broken measures, and value chain in one click", async () => {
    let goodsDoc: JsonValue = GOODS_DOC_WITH_BROKEN;
    const { getByTestId, queryByTestId, rerender } = render(CatalogStudio, {
      props: {
        documentJson: goodsDoc,
        catalog: null,
        onChange: (next: JsonValue) => {
          goodsDoc = next;
        },
      },
    });

    const barBefore = getByTestId("goods-catalog-readiness-bar");
    expect(barBefore.textContent).toContain("Goods Catalog Readiness:");
    expect(barBefore.textContent).not.toContain("Grade A (100%)");

    await fireEvent.click(getByTestId("goods-heal-full-btn"));
    await rerender({
      documentJson: goodsDoc,
      catalog: null,
      onChange: (next: JsonValue) => {
        goodsDoc = next;
      },
    });

    const barAfter = getByTestId("goods-catalog-readiness-bar");
    expect(barAfter.textContent).toContain("Grade A (100%)");
    expect(barAfter.textContent).toContain("4 goods");
    expect(queryByTestId("goods-heal-full-btn")).toBeNull();
  });
});
