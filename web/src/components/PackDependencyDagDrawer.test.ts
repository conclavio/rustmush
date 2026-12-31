// @vitest-environment jsdom
import { fireEvent, render, waitFor } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";

function makeStagedFile(
  id: string,
  repoPath: string,
  version: number,
  requires: Array<{ id: string; version: number }>,
): StagedWorkspaceFile {
  const doc = {
    manifest: { id, version, kind: "rules_definition", requires },
    entries: {},
  };
  return {
    id,
    repoPath,
    baselineDoc: doc,
    currentDoc: doc,
    digest: null,
    checked: false,
    refusals: [],
    cascade: false,
    latchedVersion: null,
    preserveHistorical: false,
  };
}

describe("WorkspacePrDrawer Dependency Graph panel", () => {
  it("displays topological publish order, detects requires version drift, and syncs drifted pins", async () => {
    const onApplyBatchEdits = vi.fn();
    const stagedFiles: StagedWorkspaceFile[] = [
      makeStagedFile("tacsim.pack.line_tank", "units/line_tank.json", 5, [
        { id: "tacsim.pack.cannon_105", version: 1 },
      ]),
      makeStagedFile("tacsim.pack.cannon_105", "weapons/cannon_105.json", 2, []),
    ];

    const { getByRole, getByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits,
      },
    });

    await fireEvent.click(getByRole("button", { name: /^Dependency Graph$/i }));
    expect(getByText(/Safe Publish Order:/i)).toBeTruthy();
    expect(getByText(/1 version drift/i)).toBeTruthy();

    await fireEvent.click(
      getByRole("button", { name: /Sync Drifted Requires Pins/i }),
    );
    expect(onApplyBatchEdits).not.toHaveBeenCalled();
    expect(getByRole("group", { name: "Changes this heal would make" }).textContent).toContain("requires");
    await fireEvent.click(getByRole("button", { name: "Cancel" }));
    expect(onApplyBatchEdits).not.toHaveBeenCalled();
    await fireEvent.click(getByRole("button", { name: /Sync Drifted Requires Pins/i }));
    await fireEvent.click(getByRole("button", { name: "Accept these changes" }));
    expect(onApplyBatchEdits).toHaveBeenCalledTimes(1);
    const [updates] = onApplyBatchEdits.mock.calls[0]!;
    expect(updates).toHaveLength(1);
    expect(updates[0].id).toBe("tacsim.pack.line_tank");
  });

  it("opens interactive pack impact inspector on node click, jumps to editor, and copies graph summary", async () => {
    const onSelectFile = vi.fn();
    const stagedFiles: StagedWorkspaceFile[] = [
      makeStagedFile("tacsim.pack.line_tank", "units/line_tank.json", 5, [
        { id: "tacsim.pack.cannon_105", version: 1 },
      ]),
      makeStagedFile("tacsim.pack.cannon_105", "weapons/cannon_105.json", 2, []),
    ];

    const { getByRole, getByText, queryByRole } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile,
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /^Dependency Graph$/i }));
    await fireEvent.click(getByRole("button", { name: "Inspect pack tacsim.pack.cannon_105" }));

    expect(getByRole("region", { name: "Pack impact inspector" })).toBeTruthy();
    expect(getByText(/Downstream Blast Radius \(1 pack\(s\)\)/)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: "Open in Editor" }));
    expect(onSelectFile).toHaveBeenCalledWith("tacsim.pack.cannon_105");

    await fireEvent.click(getByRole("button", { name: "Clear Focus" }));
    expect(queryByRole("region", { name: "Pack impact inspector" })).toBeNull();

    Object.defineProperty(navigator, "clipboard", { value: { writeText: async () => {} }, configurable: true });
    await fireEvent.click(getByRole("button", { name: "Copy Graph Summary" }));
    await waitFor(() => expect(getByText(/Copied graph summary/)).toBeTruthy());
  });

  it("displays release-wave readiness bar, and leaves a cycle to the author", async () => {
    const onApplyBatchEdits = vi.fn();
    const stagedFiles: StagedWorkspaceFile[] = [
      makeStagedFile("pack.alpha", "packs/alpha.json", 2, []),
      makeStagedFile("pack.beta", "packs/beta.json", 1, [
        { id: "pack.gamma", version: 1 },
        { id: "pack.alpha", version: 1 },
      ]),
      makeStagedFile("pack.gamma", "packs/gamma.json", 1, [
        { id: "pack.beta", version: 1 },
        { id: "pack.alpha", version: 2 },
      ]),
    ];

    const { getByRole, getByTestId, getByText, queryByRole } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits,
      },
    });

    await fireEvent.click(getByRole("button", { name: /^Dependency Graph$/i }));
    expect(getByTestId("pack-release-wave-bar")).toBeTruthy();
    expect(getByText(/1 diamond conflict\(s\)/i)).toBeTruthy();
    expect(getByText(/1 cycle back-edge\(s\)/i)).toBeTruthy();

    expect(queryByRole("button", { name: /Heal Release Graph/i })).toBeNull();
  });

  it("displays Blast-Radius Risk bar and focuses top-risk upstream pack in 1 click (PR 247)", async () => {
    const stagedFiles: StagedWorkspaceFile[] = [
      { ...makeStagedFile("tacsim.pack.cannon_105", "weapons/cannon_105.json", 2, []), latchedVersion: 1 },
      makeStagedFile("tacsim.pack.line_tank", "units/line_tank.json", 5, [
        { id: "tacsim.pack.cannon_105", version: 1 },
      ]),
    ];

    const { getByRole, getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles,
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onApplyBatchEdits: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /^Dependency Graph$/i }));
    const bar = getByTestId("pack-blast-radius-bar");
    expect(bar.textContent).toContain("Blast Risk:");
    expect(bar.textContent).toContain("Max Depth: 1");

    await fireEvent.click(getByTestId("blast-focus-top-btn"));
    expect(getByRole("region", { name: "Pack impact inspector" })).toBeTruthy();
  });
});
