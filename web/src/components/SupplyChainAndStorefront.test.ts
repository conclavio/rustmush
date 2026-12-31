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

  it("renders Multi-Pack Economy Network bar across active recipes + staged hulls & goods and copies Markdown (PR 271)", async () => {
    const recipeDoc = {
      manifest: { id: "tacsim.industry.recipes", version: 2, kind: "rules_definition" },
      entries: {
        fittings: {
          kind: "recipe",
          def: {
            label: "Fittings batch",
            work_units: 6,
            requires: ["tacsim.works"],
            inputs: [{ commodity: "structural_alloys", units: 1 }],
            outputs: [{ commodity: "industrial_parts", units: 1 }],
          },
        },
      },
    };
    const hullDoc = {
      manifest: { id: "tacsim.industry.hulls", version: 3, kind: "rules_definition" },
      entries: {
        dray: {
          kind: "recipe",
          def: {
            label: "Dray Hull",
            work_units: 120,
            requires: ["tacsim.yard"],
            inputs: [{ commodity: "industrial_parts", units: 2 }],
            outputs: [{ commodity: "tacsim.hull_kit.dray", units: 1 }],
          },
        },
      },
    };
    const goodsDoc = {
      goods: [
        { id: "structural_alloys", label: "Structural Alloys", class: "trade", reference_major: 200 },
        { id: "industrial_parts", label: "Industrial Parts", class: "trade", reference_major: 450 },
      ],
    };

    const stagedFiles = [
      {
        id: "tacsim.industry.hulls",
        repoPath: "industry/hulls-v2.json",
        baselineDoc: hullDoc,
        currentDoc: hullDoc,
        checked: true,
        digest: "h1",
        refusals: [],
        cascade: false,
        latchedVersion: 3,
        preserveHistorical: false,
      },
      {
        id: "market.goods",
        repoPath: "market/goods.json",
        baselineDoc: goodsDoc,
        currentDoc: goodsDoc,
        checked: true,
        digest: "g1",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(CatalogStudio, {
      props: {
        documentJson: recipeDoc,
        catalog: emptyCatalog(),
        stagedFiles,
        onChange: vi.fn(),
      },
    });

    const bar = getByTestId("catalog-economy-network-bar");
    expect(bar.textContent).toContain("Multi-pack economy network: advice score 100%");
    expect(bar.textContent).toContain("2 goods × 2 recipes (1 mfg / 1 hull)");

    await fireEvent.click(getByTestId("copy-economy-network-md-btn"));
    expect(getByTestId("economy-network-copy-note").textContent).toMatch(/Economy Network \(\.md\)/);
  });
});
