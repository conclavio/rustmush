// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import IntegrityAuditPanel from "./IntegrityAuditPanel.svelte";
import { emptyCatalog } from "$lib/content/store";

describe("IntegrityAuditPanel.svelte", () => {
  it("renders findings, live drift rows, filters, and invokes onOpenPack", async () => {
    const onOpenPack = vi.fn();
    const catalog = emptyCatalog();
    catalog.audit = {
      checked_packs: 60,
      error_count: 1,
      warning_count: 0,
      drift_count: 1,
      findings: [
        {
          severity: "error",
          category: "station",
          pack_id: "tacsim.lane.ceres_phobos",
          entry_id: "ceres_port",
          message: "Port ceres_port points to missing room.",
          suggestion: "Update port.rooms.",
        },
      ],
      drift: [
        {
          pack_id: "market/workshop_tariff.json",
          repo_path: "market/workshop_tariff.json",
          status: "table_override",
          shipped_version: 1,
          live_version: null,
          detail: "Live override active.",
        },
      ],
    };

    render(IntegrityAuditPanel, { catalog, stagedFiles: [], onOpenPack });
    expect(screen.getByLabelText("Project integrity and live drift auditor")).toBeTruthy();
    expect(screen.getByText(/Port ceres_port points to missing room/i)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Open Pack" }));
    expect(onOpenPack).toHaveBeenCalledWith("tacsim.lane.ceres_phobos");

    await fireEvent.click(screen.getByRole("button", { name: /Live Drift \(1\)/i }));
    expect(screen.getByText(/Live override active/i)).toBeTruthy();
  });

  it("B-118: displays Catalog Not Loaded instead of Ready when catalog is empty", () => {
    render(IntegrityAuditPanel, {
      catalog: emptyCatalog(),
      stagedFiles: [],
      onOpenPack: vi.fn(),
    });
    expect(screen.getByText("Catalog Not Loaded")).toBeTruthy();
    expect(screen.queryByText(/· Ready/)).toBeNull();
  });

  it("renders live drift sync planner and reconciles staged version collision in 1 click", async () => {
    const onApplyWorkspaceFixes = vi.fn();
    const catalog = emptyCatalog();
    catalog.packs = [
      {
        id: "tacsim.pack.line_tank",
        repo_path: "units/line_tank.json",
        family: "units",
        kind: "rules_definition",
        version: 2,
        entry_count: 1,
        latched_version: 4,
        retired: false,
      },
    ];
    const stagedFiles = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        baselineDoc: null,
        currentDoc: { manifest: { id: "tacsim.pack.line_tank", version: 3 }, entries: {} },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: 4,
        preserveHistorical: false,
      },
    ];

    render(IntegrityAuditPanel, {
      catalog,
      stagedFiles,
      onOpenPack: vi.fn(),
      onApplyWorkspaceFixes,
    });

    const planner = screen.getByTestId("live-drift-sync-planner");
    expect(planner.textContent).toContain("staged_version_collision");

    await fireEvent.click(screen.getByTestId("reconcile-drift-btn"));
    expect(onApplyWorkspaceFixes).toHaveBeenCalledTimes(1);
    const updates = onApplyWorkspaceFixes.mock.calls[0]![0] as Array<{
      id: string;
      nextDoc: { manifest: { version: number } };
    }>;
    expect(updates).toHaveLength(1);
    expect(updates[0]!.nextDoc.manifest.version).toBe(5);
  });

  it("renders 12-Domain Catalog Coverage Matrix and launches recommended next creation wizard in 1 click (PR 262)", async () => {
    const onLaunchWizard = vi.fn();
    render(IntegrityAuditPanel, {
      catalog: emptyCatalog(),
      stagedFiles: [],
      onOpenPack: vi.fn(),
      onLaunchWizard,
    });

    const box = screen.getByTestId("catalog-12domain-coverage");
    expect(box.textContent).toContain("12-Domain Coverage: advice score 0%");
    expect(box.textContent).toContain("Next: station wizard");

    await fireEvent.click(screen.getByTestId("launch-next-domain-wizard-btn"));
    expect(onLaunchWizard).toHaveBeenCalledWith("station");

    // B-019: the corridor row shows its gap and opens no wizard.
    expect(screen.getByTestId("domain-gap-corridor")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Open corridor Wizard" })).toBeNull();
    expect(screen.getByRole("button", { name: "Open cast Wizard" })).toBeTruthy();
  });
});
