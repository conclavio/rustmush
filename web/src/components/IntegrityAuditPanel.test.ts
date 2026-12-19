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
});
