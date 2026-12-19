// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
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

    await fireEvent.click(getByRole("button", { name: "Copy Graph Summary" }));
    expect(getByText(/Copied graph summary|Clipboard unavailable/)).toBeTruthy();
  });
});
