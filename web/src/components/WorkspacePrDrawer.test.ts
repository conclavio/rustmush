// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";

describe("WorkspacePrDrawer component", () => {
  it("displays staged files, unified JSON diff, and triggers batch Check & Sign All", async () => {
    const onCheckAll = vi.fn().mockResolvedValue(undefined);
    const onRevertFile = vi.fn();
    const { getByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.pack.dray",
            repoPath: "units/dray.json",
            baselineDoc: { label: "Dray" },
            currentDoc: { label: "Dray Mk2" },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll,
        onSelectFile: vi.fn(),
        onRevertFile,
        onToggleHistorical: vi.fn(),
      },
    });

    expect(getByText("crates/tacsim/content/units/dray.json")).toBeTruthy();
    expect(getByText("All Signed")).toBeTruthy();
    await fireEvent.click(getByText("Check & Sign All"));
    expect(onCheckAll).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByText("Revert"));
    expect(onRevertFile).toHaveBeenCalledWith("tacsim.pack.dray");
  });
});
