// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import CatalogStudio from "./CatalogStudio.svelte";
import StudioWizardModal from "./StudioWizardModal.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { WizardResult } from "$lib/content/studio-wizards";

describe("Supply-Chain DAG & Storefront Bundle UI", () => {
  it("renders Commodity Supply-Chain SVG inside CatalogStudio for recipe packs", () => {
    const catalog = emptyCatalog();
    catalog.goods = [
      {
        id: "structural_alloys",
        label: "Structural alloys",
        family: null,
        class: "alloy",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.bulk",
        measures: {},
        reference_major: 700,
      },
      {
        id: "industrial_parts",
        label: "Industrial parts",
        family: null,
        class: "part",
        ledger_unit: "t",
        quote_unit: "t",
        stowage: "stow.container",
        measures: {},
        reference_major: 950,
      },
    ];
    const recipeDoc = {
      manifest: { id: "tacsim.industry.recipes", version: 2, kind: "rules_definition", digest: "0".repeat(64) },
      entries: {
        fittings: {
          kind: "recipe",
          def: {
            label: "Fittings batch",
            work_units: 6,
            inputs: [{ commodity: "structural_alloys", units: 5 }],
            outputs: [{ commodity: "industrial_parts", units: 5 }],
          },
        },
      },
    };
    const { getByLabelText, getByText } = render(CatalogStudio, {
      documentJson: recipeDoc,
      catalog,
      onChange: vi.fn(),
    });
    expect(getByLabelText("Commodity supply-chain flow diagram")).toBeTruthy();
    expect(getByText(/Commodity Supply-Chain Flow \(1 recipes/)).toBeTruthy();
  });

  it("generates a 3-file Storefront Bundle from StudioWizardModal", async () => {
    const onGenerate = vi.fn();
    const { getByRole } = render(StudioWizardModal, {
      onGenerate,
      onClose: vi.fn(),
    });

    await fireEvent.click(getByRole("button", { name: "Storefront Bundle (3 Files)" }));
    await fireEvent.click(getByRole("button", { name: "Generate & Stage into Workspace" }));

    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0] as WizardResult;
    expect(res.primary.repoPath).toBe("atlas/neighborhood.ceres_freeport.json");
    expect(res.companions.length).toBe(2);
    expect(res.companions[1]?.repoPath).toBe("lane/ceres_phobos.json");
  });
});
