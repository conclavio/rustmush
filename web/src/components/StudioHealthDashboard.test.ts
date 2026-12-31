// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import type { JsonValue } from "$lib/proto";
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

  it("filters findings by executive pillar and search query, and formats audit Markdown report", async () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      audit: {
        checked_packs: 12,
        error_count: 1,
        warning_count: 1,
        drift_count: 1,
        findings: [
          {
            severity: "error",
            category: "station",
            pack_id: "neighborhood.ceres_freeport",
            entry_id: "room.missing",
            message: "Port dock points to missing room.",
            suggestion: "Add room.missing.",
          },
          {
            severity: "warning",
            category: "industry",
            pack_id: "tacsim.industry.recipes",
            entry_id: "fittings",
            message: "Underwater alloy margin.",
            suggestion: "Adjust recipe outputs.",
          },
        ],
        drift: [
          {
            pack_id: "lane/ceres_phobos.json",
            repo_path: "lane/ceres_phobos.json",
            status: "version_drift",
            shipped_version: 4,
            live_version: 3,
            detail: "Live v3 differs from shipped v4.",
          },
        ],
      },
    };
    const { getByRole, getByLabelText, queryByText, getByText } = render(IntegrityAuditPanel, {
      props: { catalog: cat, stagedFiles: [], onOpenPack: vi.fn() },
    });

    // Both findings initially visible
    expect(getByText("Port dock points to missing room.")).toBeTruthy();
    expect(getByText("Underwater alloy margin.")).toBeTruthy();

    // Filter to Stations & Decks pillar -> hides industry finding
    await fireEvent.click(getByRole("button", { name: "Filter Stations & Decks" }));
    expect(getByText("Port dock points to missing room.")).toBeTruthy();
    expect(queryByText("Underwater alloy margin.")).toBeNull();

    // Reset filters, then search by query "alloy"
    await fireEvent.click(getByRole("button", { name: "Reset Filters" }));
    await fireEvent.input(getByLabelText("Search audit findings"), { target: { value: "alloy" } });
    expect(queryByText("Port dock points to missing room.")).toBeNull();
    expect(getByText("Underwater alloy margin.")).toBeTruthy();

    // Copy Audit Markdown button renders feedback status
    await fireEvent.click(getByRole("button", { name: "Copy Audit Markdown" }));
    expect(getByRole("status")).toBeTruthy();
  });

  it("renders ranked release triage hotspots, jumps to top blocker pack, and copies triage scorecard", async () => {
    const cat: CatalogData = {
      ...emptyCatalog(),
      stations: [
        {
          pack_id: "neighborhood.ceres_freeport",
          version: 4,
          latched_version: 4,
          rooms: [{ id: "c01", name: "Dock", zone: "dock", tags: [], details: [] }],
        },
      ],
      audit: {
        checked_packs: 6,
        error_count: 1,
        warning_count: 1,
        drift_count: 1,
        findings: [
          {
            severity: "error",
            category: "station",
            pack_id: "neighborhood.ceres_freeport",
            entry_id: "room.missing",
            message: "Dock points to missing room.",
            suggestion: "Add room.missing.",
          },
          {
            severity: "warning",
            category: "industry",
            pack_id: "tacsim.industry.recipes",
            entry_id: "fittings",
            message: "Negative alloy margin.",
            suggestion: "Adjust recipe outputs.",
          },
        ],
        drift: [
          {
            pack_id: "tacsim.lane.ceres_phobos",
            repo_path: "lane/ceres_phobos.json",
            status: "version_drift",
            shipped_version: 4,
            live_version: 3,
            detail: "Live v3 differs from shipped v4.",
          },
        ],
      },
    };
    const onOpenPack = vi.fn();
    const { getByTestId, getAllByRole, getByRole } = render(IntegrityAuditPanel, {
      props: { catalog: cat, stagedFiles: [], onOpenPack },
    });

    const queue = getByTestId("studio-triage-queue");
    expect(queue.textContent).toContain("Release Triage Hotspots (3 packs");
    expect(queue.textContent).toContain("Blocked");
    expect(queue.textContent).toContain("neighborhood.ceres_freeport");

    const triageButtons = getAllByRole("button", { name: "Triage Pack" });
    expect(triageButtons.length).toBe(3);
    await fireEvent.click(triageButtons[0]!);
    expect(onOpenPack).toHaveBeenCalledWith("neighborhood.ceres_freeport");

    await fireEvent.click(getByRole("button", { name: "Copy Triage Scorecard" }));
    expect(getByRole("status").textContent).toContain("Triage Scorecard");
  });

  it("renders Live Workspace Command Center and shows its fixes before it applies them (PR 226)", async () => {
    const quest = (prerequisite: JsonValue): JsonValue => ({
      kind: "quest",
      def: { npc: "npc.a", title: "A", introduction: "B", completion: "C", destination: "ceres", prerequisite, checkpoints: [] },
    });
    const brokenQuests = {
      manifest: { id: "tacsim.quests.pair", version: 1, kind: "campaign_seed", requires: [] },
      entries: {
        "quest.one": quest("open"),
        "quest.two": quest({ completed: { quest: "quest.one" } }),
      },
    };
    const staged = [
      {
        id: "tacsim.quests.pair",
        repoPath: "quests/pair.json",
        baselineDoc: null,
        currentDoc: brokenQuests,
        checked: true,
        digest: "r1",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];
    const onOpenPack = vi.fn();
    const onApplyWorkspaceFixes = vi.fn();
    const { getByTestId } = render(IntegrityAuditPanel, {
      props: {
        catalog: emptyCatalog(),
        stagedFiles: staged,
        onOpenPack,
        onApplyWorkspaceFixes,
      },
    });

    const banner = getByTestId("studio-live-command-center");
    expect(banner.textContent).toContain("Live Workspace Command Center");
    expect(banner.textContent).toContain("1/1 audited");

    const fixBtn = getByTestId("command-center-fix-btn");
    await fireEvent.click(fixBtn);
    expect(onApplyWorkspaceFixes).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onApplyWorkspaceFixes).toHaveBeenCalledTimes(1);
    const [updates, summary] = onApplyWorkspaceFixes.mock.calls[0]!;
    expect(updates).toHaveLength(1);
    expect(updates[0].id).toBe("tacsim.quests.pair");
    expect(summary).toContain("Command Center fixed 1 file(s)");
  });

  it("renders Executive Studio Authoring Backlog and routes wizard launches directly into Content Studio wizards (PR 246)", async () => {
    const onLaunchWizard = vi.fn();
    const { getByTestId, getAllByTestId } = render(IntegrityAuditPanel, {
      props: {
        catalog: emptyCatalog(),
        stagedFiles: [],
        onOpenPack: vi.fn(),
        onLaunchWizard,
      },
    });

    const backlog = getByTestId("studio-authoring-backlog");
    expect(backlog.textContent).toContain("Scaffold starter station hub");
    const wizardButtons = getAllByTestId("backlog-wizard-btn");
    expect(wizardButtons.length).toBeGreaterThan(0);
    await fireEvent.click(wizardButtons[0]!);
    expect(onLaunchWizard).toHaveBeenCalledWith("station");
  });
});
