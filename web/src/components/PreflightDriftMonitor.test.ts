// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("WorkspacePrDrawer Preflight Drift & Branch Monitor", () => {
  it("runs preflight drift check, surfaces upstream_drift badges, and renders open studio branches", async () => {
    const staged: StagedWorkspaceFile[] = [
      {
        id: "units.dray",
        repoPath: "units/dray.json",
        baselineDoc: { label: "Old Dray" },
        currentDoc: { label: "New Dray" },
        checked: true,
        digest: "abc123456789",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];

    render(WorkspacePrDrawer, {
      props: {
        stagedFiles: staged,
        onCheckAll: async () => {},
        onSelectFile: () => {},
        onRevertFile: () => {},
        onToggleHistorical: () => {},
        preflightFn: async () => ({
          ok: true,
          data: {
            ok: false,
            base_branch: "main",
            base_sha: "deadbeef1234",
            has_conflicts: true,
            has_errors: false,
            files: [
              {
                path: "crates/tacsim/content/units/dray.json",
                status: "upstream_drift",
                upstream_exists: true,
                detail: "Base branch file changed since baseline was loaded.",
              },
            ],
            studio_branches: [
              {
                branch: "content-studio/station-pass",
                short_sha: "cafe123",
                subject: "feat(content): expand Ceres concourse",
                ahead_of_base: 2,
              },
            ],
          },
        }),
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Preflight Drift Check" }));
    expect(await screen.findByText(/Upstream drift detected against main @ deadbeef1234/i)).toBeTruthy();
    expect(screen.getByText(/upstream_drift/)).toBeTruthy();
    expect(screen.getByLabelText("Open studio branches")).toBeTruthy();
    expect(screen.getByText(/content-studio\/station-pass/)).toBeTruthy();
  });
});
