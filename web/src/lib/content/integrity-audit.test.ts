import { describe, expect, it } from "vitest";
import {
  evaluateProjectAudit,
  planLiveWorldDriftSync,
  reconcileStagedDriftVersions,
} from "./integrity-audit";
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

  it("plans live-world drift sync and reconciles staged version collisions idempotently while skipping retired packs", () => {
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
      {
        id: "tacsim.pack.retired_proto",
        repo_path: "units/retired_proto.json",
        family: "units",
        kind: "rules_definition",
        version: 1,
        entry_count: 1,
        latched_version: 1,
        retired: true,
      },
    ];

    const staged = [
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
      {
        id: "tacsim.pack.retired_proto",
        repoPath: "units/retired_proto.json",
        baselineDoc: null,
        currentDoc: { manifest: { id: "tacsim.pack.retired_proto", version: 2 }, entries: {} },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const audit = evaluateProjectAudit(catalog, staged);
    const plan = planLiveWorldDriftSync(audit, staged);
    expect(plan.stagedCollisionCount).toBe(1);
    expect(plan.retiredConflictCount).toBe(1);
    expect(plan.autoFixableCount).toBe(1);
    expect(plan.readyForPr).toBe(false);

    const rec1 = reconcileStagedDriftVersions(audit, staged);
    expect(rec1.reconciledCount).toBe(1);
    expect(rec1.updates[0]?.nextVersion).toBe(5);
    expect(rec1.updates[0]?.preserveHistorical).toBe(true);
    expect(rec1.skippedRetiredIds).toEqual(["tacsim.pack.retired_proto"]);
    expect(rec1.afterPlan.stagedCollisionCount).toBe(0);
    expect(rec1.afterPlan.syncedStagedCount).toBe(1);

    const nextStaged = staged.map((f) => {
      const u = rec1.updates.find((x) => x.id === f.id);
      return u ? { ...f, currentDoc: u.nextDoc, preserveHistorical: u.preserveHistorical } : f;
    });
    const rec2 = reconcileStagedDriftVersions(audit, nextStaged);
    expect(rec2.reconciledCount).toBe(0);
  });

  it("calls no collision when the staged pack is the text that a publish raised", () => {
    const drift = { pack_id: "tacsim.cast.ceres", repo_path: "cast/ceres.json", status: "version_drift" as const, shipped_version: 1, live_version: 2, detail: "" };
    const report = { drift: [drift] } as unknown as Parameters<typeof planLiveWorldDriftSync>[0];
    const at = (version: number) => {
      const staged = [{ id: drift.pack_id, repoPath: drift.repo_path, currentDoc: { manifest: { id: drift.pack_id, version }, entries: {} }, preserveHistorical: false }];
      return planLiveWorldDriftSync(report, staged);
    };
    expect(at(2)).toMatchObject({ stagedCollisionCount: 0, syncedStagedCount: 1, autoFixableCount: 0 });
    expect(at(2).items[0]!.actionHint).toContain("trying out");
    // The shipped version again, under a trial, is a collision as before.
    expect(at(1)).toMatchObject({ stagedCollisionCount: 1, syncedStagedCount: 0 });
  });

  it("53a B-162: leaves a standalone table without a manifest, and calls no collision", () => {
    const report = {
      ...evaluateProjectAudit(null),
      drift: [
        {
          pack_id: "market/goods.json",
          repo_path: "market/goods.json",
          status: "table_override" as const,
          shipped_version: 1,
          live_version: null,
          detail: "Standalone table carries a live studio override.",
        },
      ],
    };
    const staged = [
      { id: "market/goods.json", repoPath: "market/goods.json", currentDoc: { goods: [] }, preserveHistorical: false },
    ];
    const res = reconcileStagedDriftVersions(report, staged);
    expect(res.reconciledCount).toBe(0);
    expect(res.beforePlan.readyForPr).toBe(true);
    expect(res.beforePlan.items[0]).toMatchObject({ driftKind: "live_table_differs", autoFixable: false });
    expect(res.beforePlan.items[0]?.actionHint).toContain("differs from source");
    // Nor does a pack that has lost its manifest get an empty one.
    report.drift[0] = { ...report.drift[0]!, status: "version_drift" as never, live_version: 3 as never };
    expect(reconcileStagedDriftVersions(report, staged).reconciledCount).toBe(0);
  });
});
