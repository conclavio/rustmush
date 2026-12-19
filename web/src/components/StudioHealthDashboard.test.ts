// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import IntegrityAuditPanel from "./IntegrityAuditPanel.svelte";
import { emptyCatalog, type CatalogData } from "$lib/content/store";

describe("IntegrityAuditPanel Executive Health Dashboard (PR 50)", () => {
  it("renders all 6 domain health pillars and jumps directly to top priority pack", async () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 1,
          latched_version: 1,
          rooms: [{ id: "c01", name: "Dock", zone: "dock", tags: [], details: [] }],
        },
      ],
      goods: [
        {
          id: "zero_price",
          label: "Zero",
          family: "metals",
          class: "trade",
          ledger_unit: "t",
          quote_unit: "t",
          stowage: "stow.bulk",
          measures: { "si.mass_kg": 1000, "si.volume_l": 400 },
          reference_major: 0,
        },
      ],
    };
    const onOpenPack = vi.fn();
    const { getByRole, getByTestId } = render(IntegrityAuditPanel, {
      props: { catalog: cat, stagedFiles: [], onOpenPack },
    });

    const dash = getByTestId("studio-executive-dashboard");
    expect(dash.textContent).toContain("Stations & Decks");
    expect(dash.textContent).toContain("Cast & Quests");
    expect(dash.textContent).toContain("Fleet Units & Looks");
    expect(dash.textContent).toContain("Components & Economy");
    expect(dash.textContent).toContain("Solar Corridor");
    expect(dash.textContent).toContain("Workspace & Drift");

    await fireEvent.click(getByRole("button", { name: /Jump to Top Priority/i }));
    expect(onOpenPack).toHaveBeenCalledWith("market/goods.json");
  });
});
