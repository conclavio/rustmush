// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";

describe("WorkspacePrDrawer PR Readiness Gate & Structured Notes", () => {
  it("flags high-risk code-bound modification and composes structured readiness markdown", async () => {
    const { getByRole, getByText, getByLabelText } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "tacsim.cast.ceres_freeport",
            repoPath: "cast/ceres_freeport.json",
            baselineDoc: {
              manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [] },
              entries: { "npc.qureshi": { def: { room: "room.c05" } } },
            },
            currentDoc: {
              manifest: { id: "tacsim.cast.ceres_freeport", version: 2, requires: [] },
              entries: { "npc.qureshi": { def: { room: "room.c09" } } },
            },
            checked: true,
            digest: "abcdef0123456789",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        codeBoundIds: ["npc.qureshi"],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile: vi.fn(),
        onToggleHistorical: vi.fn(),
      },
    });

    expect(getByText(/Readiness Gate:/i)).toBeTruthy();
    expect(getByText(/Risk: high/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Suggest Title & Branch/i }));
    const titleInput = getByLabelText("PR Title") as HTMLInputElement;
    const branchInput = getByLabelText(/Branch Slug/i) as HTMLInputElement;
    expect(titleInput.value).toBe("feat(cast): update ceres_freeport");
    expect(branchInput.value).toBe("cast-ceres-freeport-update");

    await fireEvent.click(getByRole("button", { name: /Compose Readiness Notes/i }));
    const desc = getByLabelText("PR Description") as HTMLTextAreaElement;
    expect(desc.value).toContain("## Content Studio Change Summary");
    expect(desc.value).toContain("Automated Readiness Checklist");
  });

  it("displays Release Prep bar and cascades latched version bump, snapshots, pin sync, and prune on click", async () => {
    const onRevertFile = vi.fn();
    const onToggleHistorical = vi.fn();
    const onApplyBatchEdits = vi.fn();
    const onStatus = vi.fn();

    const { getByTestId } = render(WorkspacePrDrawer, {
      props: {
        stagedFiles: [
          {
            id: "neighborhood.ceres_freeport",
            repoPath: "world/neighborhood.ceres_freeport.json",
            baselineDoc: {
              manifest: { id: "neighborhood.ceres_freeport", version: 4, requires: [] },
              entries: { "room.c01": { def: { name: "Old" } } },
            },
            currentDoc: {
              manifest: { id: "neighborhood.ceres_freeport", version: 4, requires: [] },
              entries: { "room.c01": { def: { name: "New" } } },
            },
            checked: true,
            digest: "d1",
            refusals: [],
            cascade: false,
            latchedVersion: 4,
            preserveHistorical: false,
          },
          {
            id: "tacsim.cast.ceres_freeport",
            repoPath: "cast/ceres_freeport.json",
            baselineDoc: {
              manifest: {
                id: "tacsim.cast.ceres_freeport",
                version: 1,
                requires: [{ id: "neighborhood.ceres_freeport", version: 4 }],
              },
              entries: { "npc.a": { def: { name: "A" } } },
            },
            currentDoc: {
              manifest: {
                id: "tacsim.cast.ceres_freeport",
                version: 1,
                requires: [{ id: "neighborhood.ceres_freeport", version: 4 }],
              },
              entries: { "npc.a": { def: { name: "A2" } } },
            },
            checked: true,
            digest: "d2",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
          {
            id: "tacsim.pack.noop",
            repoPath: "units/noop.json",
            baselineDoc: { manifest: { id: "tacsim.pack.noop", version: 1 }, entries: {} },
            currentDoc: { manifest: { id: "tacsim.pack.noop", version: 1 }, entries: {} },
            checked: true,
            digest: "d3",
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onCheckAll: vi.fn().mockResolvedValue(undefined),
        onSelectFile: vi.fn(),
        onRevertFile,
        onToggleHistorical,
        onApplyBatchEdits,
        onStatus,
      },
    });

    const bar = getByTestId("pr-release-prep-bar");
    expect(bar.textContent).toContain("Bump Needed: 2");
    expect(bar.textContent).toContain("Pin Drift: 1");

    await fireEvent.click(getByTestId("pr-auto-prep-btn"));
    expect(onRevertFile).toHaveBeenCalledWith("tacsim.pack.noop");
    expect(onToggleHistorical).toHaveBeenCalledWith("neighborhood.ceres_freeport", true);
    expect(onApplyBatchEdits).toHaveBeenCalledTimes(1);
    const updates = onApplyBatchEdits.mock.calls[0]?.[0] as Array<{
      id: string;
      nextDoc: { manifest: { version: number; requires?: Array<{ id: string; version: number }> } };
    }>;
    expect(updates.find((u) => u.id === "neighborhood.ceres_freeport")?.nextDoc.manifest.version).toBe(5);
    expect(updates.find((u) => u.id === "tacsim.cast.ceres_freeport")?.nextDoc.manifest).toMatchObject({
      version: 2,
      requires: [{ version: 5 }],
    });
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Prepared PR workspace"));
  });
});
