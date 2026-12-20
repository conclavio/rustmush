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
});
