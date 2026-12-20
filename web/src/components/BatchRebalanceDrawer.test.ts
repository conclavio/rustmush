// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
import type { JsonValue } from "$lib/proto";

describe("WorkspacePrDrawer Batch Rebalance Macros", () => {
  it("opens Batch Macros workbench, previews scaling changes, and invokes onApplyBatchEdits", async () => {
    const staged: StagedWorkspaceFile[] = [
      {
        id: "market.goods",
        repoPath: "market/goods.json",
        baselineDoc: null,
        currentDoc: {
          goods: [
            { id: "iron_ore", label: "Iron Ore", class: "raw", stowage: "stow.bulk", reference_major: 100 },
          ],
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    let applied: Array<{ id: string; nextDoc: JsonValue }> = [];
    render(WorkspacePrDrawer, {
      props: {
        stagedFiles: staged,
        onCheckAll: async () => {},
        onSelectFile: () => {},
        onRevertFile: () => {},
        onToggleHistorical: () => {},
        onApplyBatchEdits: (updates) => {
          applied = updates;
        },
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Batch Macros" }));
    expect(screen.getByLabelText("Batch rebalance macros")).toBeTruthy();
    expect(screen.getByText(/iron_ore: 100 -> 110 cr/)).toBeTruthy();

    // Quick delta preset button updates live preview to +25%
    await fireEvent.click(screen.getByRole("button", { name: "+25%" }));
    expect(screen.getByText(/iron_ore: 100 -> 125 cr/)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Copy Preview" }));
    expect(screen.getByText(/Copied batch rebalance preview|Clipboard unavailable/)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Apply Batch to Workspace" }));
    expect(applied.length).toBe(1);
    const updatedGoods = (applied[0]!.nextDoc as { goods: Array<{ reference_major: number }> }).goods;
    expect(updatedGoods[0]!.reference_major).toBe(125);
  });

  it("previews coordinated multi-macro bundle presets with guardrails and applies them in one click", async () => {
    const staged: StagedWorkspaceFile[] = [
      {
        id: "market.goods",
        repoPath: "market/goods.json",
        baselineDoc: null,
        currentDoc: {
          goods: [
            { id: "iron_ore", label: "Iron Ore", class: "raw", stowage: "stow.bulk", reference_major: 100 },
          ],
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    let applied: Array<{ id: string; nextDoc: JsonValue }> = [];
    render(WorkspacePrDrawer, {
      props: {
        stagedFiles: staged,
        onCheckAll: async () => {},
        onSelectFile: () => {},
        onRevertFile: () => {},
        onToggleHistorical: () => {},
        onApplyBatchEdits: (updates) => {
          applied = updates;
        },
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Batch Macros" }));
    expect(screen.getByTestId("batch-bundle-presets")).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Economic Boom Pass" }));
    const previewBox = screen.getByTestId("batch-bundle-preview");
    expect(previewBox.textContent).toContain("Economic Boom Pass");
    expect(previewBox.textContent).toContain("ASYMMETRIC_ECONOMY_SHIFT");

    await fireEvent.click(screen.getByRole("button", { name: "Apply Bundle to Workspace" }));
    expect(applied.length).toBe(1);
    const updatedGoods = (applied[0]!.nextDoc as { goods: Array<{ reference_major: number }> }).goods;
    expect(updatedGoods[0]!.reference_major).toBe(115);
  });

  it("renders Safety Guard blocked warning on aggressive ore price surge and applies auto-healed batch in one click", async () => {
    const cleanGoods: JsonValue = {
      version: 10,
      measures: [
        { id: "si.mass_kg", unit: "kg", word: "mass" },
        { id: "si.volume_l", unit: "L", word: "packed volume" },
      ],
      goods: [
        { id: "metal_ore", label: "Metal Ore", family: "metals", class: "ore", ledger_unit: "t", quote_unit: "t", stowage: "stow.ore", consumable: null, reference_major: 70, measures: { "si.mass_kg": 1000, "si.volume_l": 400 } },
        { id: "metals", label: "Refined Metals", family: "metals", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.bulk", consumable: null, reference_major: 200, measures: { "si.mass_kg": 1000, "si.volume_l": 400 } },
        { id: "propellant", label: "reaction mass", family: "propellant", class: "trade", ledger_unit: "t", quote_unit: "t", stowage: "stow.propellant", consumable: "propellant", reference_major: 40, measures: { "si.mass_kg": 1000, "si.volume_l": 1000 } },
        { id: "provisions", label: "voyage provisions", family: null, class: "ship_supply", ledger_unit: "crew_day", quote_unit: "crew_day", stowage: "stow.provisions", consumable: "provisions", reference_major: 10, measures: { "si.mass_kg": 4, "si.volume_l": 10 } },
      ],
    };
    const staged: StagedWorkspaceFile[] = [
      {
        id: "tacsim.market.goods",
        repoPath: "market/goods.json",
        baselineDoc: cleanGoods,
        currentDoc: cleanGoods,
        checked: true,
        digest: "sig",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    let applied: Array<{ id: string; nextDoc: JsonValue }> = [];
    render(WorkspacePrDrawer, {
      props: {
        stagedFiles: staged,
        onCheckAll: async () => {},
        onSelectFile: () => {},
        onRevertFile: () => {},
        onToggleHistorical: () => {},
        onApplyBatchEdits: (updates) => {
          applied = updates;
        },
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Batch Macros" }));
    const deltaInput = screen.getByLabelText("Delta %") as HTMLInputElement;
    const filterInput = screen.getByLabelText("Filter") as HTMLInputElement;
    await fireEvent.input(deltaInput, { target: { value: "300" } });
    await fireEvent.input(filterInput, { target: { value: "metal_ore" } });

    const banner = screen.getByTestId("batch-safety-guard-banner");
    expect(banner.textContent).toContain("Safety Guard [blocked]");
    const healBtn = screen.getByTestId("batch-apply-heal-btn");
    await fireEvent.click(healBtn);

    expect(applied.length).toBe(1);
    const updatedGoods = (applied[0]!.nextDoc as { goods: Array<{ id: string; reference_major: number }> }).goods;
    const ore = updatedGoods.find((g) => g.id === "metal_ore")!;
    const refined = updatedGoods.find((g) => g.id === "metals")!;
    expect(refined.reference_major).toBeGreaterThan(ore.reference_major);
  });
});
