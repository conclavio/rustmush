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
});
