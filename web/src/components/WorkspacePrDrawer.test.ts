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

  it("renders server dry-run diff, new-pack registration snippets, staged queue filters, and Revert All", async () => {
    const submitPrSpy = vi.fn().mockResolvedValue({
      ok: true,
      data: {
        ok: true,
        dry_run: true,
        branch: "content-studio/vesta",
        base_branch: "main",
        base_sha: "abcd1234",
        commit_sha: null,
        files_changed: ["crates/tacsim/content/atlas/neighborhood.vesta_outpost.json"],
        diff: "--- a/crates/tacsim/content/atlas/neighborhood.vesta_outpost.json\n+++ b/crates/tacsim/content/atlas/neighborhood.vesta_outpost.json\n@@ -1,0 +1,2 @@\n+{\"manifest\":{\"id\":\"neighborhood.vesta_outpost\"}}",
        diff_truncated: false,
        pushed: false,
        pr_url: null,
        next_command: "git status",
      },
    });
    const onRevertAll = vi.fn();
    const { getByLabelText, getByRole, findByLabelText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "neighborhood.vesta_outpost",
            repoPath: "atlas/neighborhood.vesta_outpost.json",
            baselineDoc: null,
            currentDoc: { manifest: { id: "neighborhood.vesta_outpost", version: 1 } },
            checked: false,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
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
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onRevertAll,
        onToggleHistorical: vi.fn(),
        submitPrFn: submitPrSpy,
      },
    });

    // New pack registration snippets box appears for brand-new content pack only
    const regBox = getByLabelText("New pack source-tree registration snippets");
    expect(regBox.textContent).toContain("neighborhood.vesta_outpost");
    expect(regBox.textContent).not.toContain("units/dray.json");

    // Filter staged files by New (1)
    await fireEvent.click(getByRole("button", { name: "New (1)" }));
    expect(getByRole("heading", { name: "Staged Changes (1/2)" })).toBeTruthy();

    // Preview Server Diff (Dry Run) renders syntax-colored server diff
    await fireEvent.click(getByRole("button", { name: "Preview Server Diff (Dry Run)" }));
    expect(submitPrSpy).toHaveBeenCalledTimes(1);
    const prResult = await findByLabelText("Pull request submission result");
    expect(prResult.textContent).toContain("Server Dry-Run Diff");
    expect(prResult.textContent).toContain("neighborhood.vesta_outpost");

    // Revert All invokes callback
    await fireEvent.click(getByRole("button", { name: "Revert All" }));
    expect(onRevertAll).toHaveBeenCalledTimes(1);
  });
});
