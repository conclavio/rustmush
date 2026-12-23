// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import WorkspacePrDrawer from "./WorkspacePrDrawer.svelte";
import { evaluatePrReadiness } from "$lib/content/pr-readiness";
import type { PreflightContentPrResponse, StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("WorkspacePrDrawer Preflight Drift & Branch Monitor", () => {
  it("says that the base may be old when the server could not fetch it (B-434)", async () => {
    const stale = "The server could not fetch `main` from origin, so its commit may be old: no route";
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
    const answer: PreflightContentPrResponse = {
      ok: true,
      base_branch: "main",
      base_sha: "deadbeef1234",
      base_stale: stale,
      has_conflicts: false,
      has_errors: false,
      files: [],
      studio_branches: [],
    };
    let data = answer;
    render(WorkspacePrDrawer, {
      props: {
        stagedFiles: staged,
        onCheckAll: async () => {},
        onSelectFile: () => {},
        onRevertFile: () => {},
        onToggleHistorical: () => {},
        preflightFn: async () => ({ ok: true as const, data }),
      },
    });
    const button = screen.getByRole("button", { name: "Preflight Drift Check" });
    await fireEvent.click(button);
    expect((await screen.findByText(/^Preflight clean against main/)).textContent).toContain(stale);
    data = { ...answer, ok: false, has_conflicts: true };
    await fireEvent.click(button);
    expect((await screen.findByText(/^Upstream drift detected/)).textContent).toContain(stale);

    const gate = (preflight: PreflightContentPrResponse) =>
      evaluatePrReadiness(staged, [], [], preflight).gates.find((g) => g.id === "preflight");
    expect(gate(answer)).toMatchObject({ status: "warn", detail: expect.stringContaining(stale) });
    expect(gate({ ...answer, base_stale: null })?.status).toBe("pass");
  });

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
