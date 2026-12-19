import { describe, expect, it } from "vitest";
import { evaluateProjectAudit } from "./integrity-audit";
import { emptyCatalog } from "./store";
import type { StagedWorkspaceFile } from "./workspace-pr";

describe("integrity-audit", () => {
  it("merges server audit findings and drift with local workspace staging checks", () => {
    const catalog = emptyCatalog();
    catalog.audit = {
      checked_packs: 64,
      error_count: 0,
      warning_count: 1,
      drift_count: 1,
      findings: [
        {
          severity: "warning",
          category: "industry",
          pack_id: "tacsim.industry.recipes",
          entry_id: "fittings",
          message: "Recipe fittings references unpriced commodity.",
          suggestion: "Add a row in market/goods.json.",
        },
      ],
      drift: [
        {
          pack_id: "market/workshop_tariff.json",
          repo_path: "market/workshop_tariff.json",
          status: "table_override",
          shipped_version: 1,
          live_version: null,
          detail: "Standalone table carries a live studio override.",
        },
      ],
    };

    const staged: StagedWorkspaceFile[] = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        baselineDoc: {},
        currentDoc: { v: 2 },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const report = evaluateProjectAudit(catalog, staged);
    expect(report.checkedPacks).toBe(64);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(2);
    expect(report.driftCount).toBe(1);
    expect(report.uncheckedStagedCount).toBe(1);
    expect(report.releaseReady).toBe(false);
    expect(report.readinessScore).toBeLessThan(100);
  });

  it("runs fallback client-side cross-pack audit when server audit is absent", () => {
    const catalog = emptyCatalog();
    catalog.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [{ id: "room.c04_concourse", name: "Concourse", zone: "hub", tags: [], details: [] }],
      },
    ];
    catalog.ports = [
      {
        id: "ceres_port",
        venue: "ceres",
        location: "ceres_freeport",
        area: "neighborhood.ceres_freeport",
        rooms: { exchange: "room.missing_exchange" },
        orgs: [],
        vendors: [],
      },
    ];
    catalog.packs = [
      {
        id: "tacsim.lane.ceres_phobos",
        repo_path: "lane/ceres_phobos.json",
        family: "corridor",
        kind: "campaign_seed",
        version: 55,
        entry_count: 40,
        latched_version: 54,
        retired: false,
      },
    ];

    const report = evaluateProjectAudit(catalog, []);
    expect(report.errorCount).toBe(1);
    expect(report.driftCount).toBe(1);
    expect(report.releaseReady).toBe(false);

    // Pack-prefixed NPC room reference is accepted cleanly in fallback audit
    catalog.npcs = [
      {
        pack_id: "tacsim.cast.ceres_freeport",
        entry_id: "npc.prefixed",
        name: "Prefixed",
        room_pack: "neighborhood.ceres_freeport",
        room: "neighborhood.ceres_freeport.room.c04_concourse",
        tier: "minor",
        role: "station",
        interfaces: [],
        command_refs: [],
        tags: [],
        quest_count: 0,
        code_bound: false,
        code_bindings: [],
        latched: true,
      },
    ];
    const withPrefixedNpc = evaluateProjectAudit(catalog, []);
    expect(withPrefixedNpc.findings.some((f) => f.entry_id === "npc.prefixed")).toBe(false);
  });

  it("B-118: reports Not Loaded (score 0, releaseReady false) on an empty or null catalog", () => {
    const emptyReport = evaluateProjectAudit(emptyCatalog(), []);
    expect(emptyReport.catalogLoaded).toBe(false);
    expect(emptyReport.readinessScore).toBe(0);
    expect(emptyReport.releaseReady).toBe(false);

    const nullReport = evaluateProjectAudit(null, []);
    expect(nullReport.catalogLoaded).toBe(false);
    expect(nullReport.readinessScore).toBe(0);
    expect(nullReport.releaseReady).toBe(false);
  });
});
