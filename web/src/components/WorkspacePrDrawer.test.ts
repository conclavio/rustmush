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

  it("includes historical -vN snapshots in preflight payload and imports snapshot JSON files", async () => {
    const preflightSpy = vi.fn().mockResolvedValue({
      ok: true,
      data: {
        ok: true,
        base_branch: "main",
        base_sha: "abcd1234",
        has_conflicts: false,
        has_errors: false,
        files: [],
        studio_branches: [],
      },
    });
    const onImportSnapshot = vi.fn();
    const { getByText, getByLabelText, findByText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "neighborhood.ceres_freeport",
            repoPath: "atlas/neighborhood.ceres_freeport.json",
            baselineDoc: { manifest: { version: 4 } },
            currentDoc: { manifest: { version: 5 } },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: 4,
            preserveHistorical: true,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
        onImportSnapshot,
        preflightFn: preflightSpy,
      },
    });

    await fireEvent.click(getByText("Preflight Drift Check"));
    expect(preflightSpy).toHaveBeenCalledTimes(1);
    const payload = preflightSpy.mock.calls[0]![1];
    expect(payload.files).toHaveLength(2);
    expect(payload.files[0].path).toBe("crates/tacsim/content/atlas/neighborhood.ceres_freeport.json");
    expect(payload.files[1].path).toBe("crates/tacsim/content/atlas/neighborhood.ceres_freeport-v4.json");

    const fileInput = getByLabelText("Import workspace snapshot file") as HTMLInputElement;
    const snapJson = JSON.stringify({ schema: 1, files: [] });
    const mockFile = {
      name: "unity-workspace.snapshot.json",
      text: async () => snapJson,
    };
    Object.defineProperty(fileInput, "files", { value: [mockFile], configurable: true });
    await fireEvent.change(fileInput);
    expect(await findByText(/Loaded workspace snapshot file unity-workspace\.snapshot\.json/)).toBeTruthy();
    expect(onImportSnapshot).toHaveBeenCalledWith(snapJson);
  });
});
