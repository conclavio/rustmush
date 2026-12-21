import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeWorkspaceBlastRadius,
  buildPackDependencyDag,
  formatPackDagSummary,
  formatReleaseWaveChecklist,
  healPackReleaseGraph,
  inspectPackNodeImpact,
  planPackReleaseWaves,
  syncStagedRequiresVersions,
} from "./pack-dependency-dag";

function makePack(
  id: string,
  version: number,
  requires: Array<{ id: string; version: number }> = [],
): JsonValue {
  return {
    manifest: { id, version, kind: "rules_definition", requires },
    entries: {},
  };
}

describe("pack-dependency-dag", () => {
  it("computes topological publish order, transitive blast radius, and version drift", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        currentDoc: makePack("tacsim.pack.line_tank", 5, [
          { id: "tacsim.pack.cannon_105", version: 1 },
          { id: "tacsim.pack.plants", version: 1 },
        ]),
      },
      {
        id: "tacsim.pack.cannon_105",
        repoPath: "weapons/cannon_105.json",
        currentDoc: makePack("tacsim.pack.cannon_105", 2, [
          { id: "tacsim.pack.he_105", version: 1 },
        ]),
      },
      {
        id: "tacsim.pack.he_105",
        repoPath: "ammunition/he_105.json",
        currentDoc: makePack("tacsim.pack.he_105", 1, []),
      },
    ];
    const catalog = [
      { id: "tacsim.pack.plants", repo_path: "plants/plants.json", version: 1 },
    ];

    const dag = buildPackDependencyDag(staged, catalog);
    expect(dag.cyclePackIds).toEqual([]);
    expect(dag.missingCount).toBe(0);
    expect(dag.driftCount).toBe(1);
    expect(dag.publishOrder).toEqual([
      "tacsim.pack.he_105",
      "tacsim.pack.cannon_105",
      "tacsim.pack.line_tank",
    ]);

    const ammoNode = dag.nodes.find((n) => n.id === "tacsim.pack.he_105")!;
    expect(ammoNode.transitiveBlastRadius).toEqual([
      "tacsim.pack.cannon_105",
      "tacsim.pack.line_tank",
    ]);

    const synced = syncStagedRequiresVersions(staged, catalog);
    expect(synced.syncedPins).toBe(1);
    expect(synced.updates).toHaveLength(1);
    expect(synced.updates[0]?.id).toBe("tacsim.pack.line_tank");

    const afterStaged = staged.map((f) => {
      const upd = synced.updates.find((u) => u.id === f.id);
      return upd ? { ...f, currentDoc: upd.nextDoc } : f;
    });
    const cleanDag = buildPackDependencyDag(afterStaged, catalog);
    expect(cleanDag.driftCount).toBe(0);
  });

  it("detects circular dependencies between staged packs", () => {
    const cyclic: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "pack.a",
        repoPath: "a.json",
        currentDoc: makePack("pack.a", 1, [{ id: "pack.b", version: 1 }]),
      },
      {
        id: "pack.b",
        repoPath: "b.json",
        currentDoc: makePack("pack.b", 1, [{ id: "pack.a", version: 1 }]),
      },
    ];
    const dag = buildPackDependencyDag(cyclic);
    expect(dag.cyclePackIds).toEqual(["pack.a", "pack.b"]);
    expect(dag.publishOrder).toEqual([]);
  });

  it("flags self-dependencies as cycles, detects duplicate requires without false cycles, and repairs both in one click", () => {
    const broken: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "pack.base",
        repoPath: "base.json",
        currentDoc: makePack("pack.base", 2, []),
      },
      {
        id: "pack.self",
        repoPath: "self.json",
        currentDoc: makePack("pack.self", 1, [
          { id: "pack.self", version: 1 },
          { id: "pack.base", version: 1 },
          { id: "pack.base", version: 2 },
        ]),
      },
    ];

    const dag = buildPackDependencyDag(broken);
    expect(dag.selfCycleCount).toBe(1);
    expect(dag.duplicateRequiresCount).toBe(1);
    expect(dag.cyclePackIds).toEqual(["pack.self"]);
    expect(dag.publishOrder).toEqual(["pack.base"]);
    expect(dag.nodes.find((n) => n.id === "pack.self")?.inCycle).toBe(true);
    expect(dag.edges.some((e) => e.status === "self_cycle")).toBe(true);

    // Sync strips self-requires, deduplicates duplicate entries, and updates drifted pins
    const synced = syncStagedRequiresVersions(broken);
    expect(synced.updates).toHaveLength(1);
    const repaired = broken.map((f) => {
      const u = synced.updates.find((x) => x.id === f.id);
      return u ? { ...f, currentDoc: u.nextDoc } : f;
    });
    const clean = buildPackDependencyDag(repaired);
    expect(clean.selfCycleCount).toBe(0);
    expect(clean.duplicateRequiresCount).toBe(0);
    expect(clean.driftCount).toBe(0);
    expect(clean.cyclePackIds).toEqual([]);
    expect(clean.publishOrder).toEqual(["pack.base", "pack.self"]);
  });

  it("excludes non-cycle downstream dependents from cyclePackIds and keeps self-cyclic roots at layer 0", () => {
    const graph: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      { id: "pack.a", repoPath: "a.json", currentDoc: makePack("pack.a", 1, [{ id: "pack.b", version: 1 }]) },
      { id: "pack.b", repoPath: "b.json", currentDoc: makePack("pack.b", 1, [{ id: "pack.a", version: 1 }]) },
      { id: "pack.c", repoPath: "c.json", currentDoc: makePack("pack.c", 1, [{ id: "pack.a", version: 1 }]) },
      { id: "pack.solo_self", repoPath: "s.json", currentDoc: makePack("pack.solo_self", 1, [{ id: "pack.solo_self", version: 1 }]) },
    ];
    const dag = buildPackDependencyDag(graph);
    expect(dag.cyclePackIds).toEqual(["pack.a", "pack.b", "pack.solo_self"]);
    expect(dag.nodes.find((n) => n.id === "pack.c")?.inCycle).toBe(false);
    expect(dag.publishOrder).toEqual([]);
    expect(dag.nodes.find((n) => n.id === "pack.solo_self")?.layer).toBe(0);
  });

  it("inspects transitive upstream/downstream impact for a pack and formats Markdown graph summaries", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        currentDoc: makePack("tacsim.pack.line_tank", 5, [
          { id: "tacsim.pack.cannon_105", version: 1 },
        ]),
      },
      {
        id: "tacsim.pack.cannon_105",
        repoPath: "weapons/cannon_105.json",
        currentDoc: makePack("tacsim.pack.cannon_105", 2, [
          { id: "tacsim.pack.he_105", version: 1 },
        ]),
      },
      {
        id: "tacsim.pack.he_105",
        repoPath: "ammunition/he_105.json",
        currentDoc: makePack("tacsim.pack.he_105", 1, []),
      },
    ];
    const dag = buildPackDependencyDag(staged);
    const cannonImpact = inspectPackNodeImpact(dag, "tacsim.pack.cannon_105")!;
    expect(cannonImpact.transitiveUpstream).toEqual(["tacsim.pack.he_105"]);
    expect(cannonImpact.transitiveDownstream).toEqual(["tacsim.pack.line_tank"]);
    expect(cannonImpact.highlightedNodeIds).toEqual([
      "tacsim.pack.cannon_105",
      "tacsim.pack.he_105",
      "tacsim.pack.line_tank",
    ]);
    expect(cannonImpact.outgoingEdges).toHaveLength(1);
    expect(cannonImpact.incomingEdges).toHaveLength(1);
    expect(inspectPackNodeImpact(dag, "nonexistent.pack")).toBeNull();

    const md = formatPackDagSummary(dag);
    expect(md).toContain("Pack Dependency Graph (3 packs, 2 requires)");
    expect(md).toContain("Safe publish order");
    expect(md).toContain("Flagged Dependency Pins");
    expect(md).toContain("tacsim.pack.line_tank");
  });

  it("plans parallel release waves, flags diamond conflicts and cycles, preserves missing when requested, and heals cleanly", () => {
    const staged: Array<{ id: string; repoPath: string; currentDoc: JsonValue }> = [
      { id: "pack.a", repoPath: "a.json", currentDoc: makePack("pack.a", 2, [{ id: "pack.ext", version: 1 }]) },
      { id: "pack.b", repoPath: "b.json", currentDoc: makePack("pack.b", 1, [{ id: "pack.ext", version: 2 }, { id: "pack.a", version: 2 }, { id: "pack.missing", version: 1 }]) },
      { id: "pack.c", repoPath: "c.json", currentDoc: makePack("pack.c", 1, [{ id: "pack.d", version: 1 }]) },
      { id: "pack.d", repoPath: "d.json", currentDoc: makePack("pack.d", 1, [{ id: "pack.c", version: 1 }]) },
    ];
    const catalog = [{ id: "pack.ext", repo_path: "ext.json", version: 3 }];

    const before = planPackReleaseWaves(staged, catalog);
    expect(before.diamondConflicts).toHaveLength(1);
    expect(before.diamondConflicts[0]?.targetPackId).toBe("pack.ext");
    expect(before.diamondConflicts[0]?.requiredVersions).toEqual([1, 2]);
    expect(before.cycleBackEdges).toEqual([{ fromPackId: "pack.d", toPackId: "pack.c" }]);
    expect(before.blockedPackIds).toEqual(["pack.c", "pack.d"]);
    expect(before.criticalPath).toEqual(["pack.a", "pack.b"]);

    const md = formatReleaseWaveChecklist(before);
    expect(md).toContain("Staged Release Wave Plan");
    expect(md).toContain("Diamond Version Conflicts");
    expect(md).toContain("Cycle Back-Edges to Break");

    const preserveMissing = healPackReleaseGraph(staged, catalog, false);
    expect(preserveMissing.missingPruned).toBe(0);
    expect(preserveMissing.cyclesBroken).toBe(1);

    const fullHeal = healPackReleaseGraph(staged, catalog, true);
    expect(fullHeal.healed).toBe(true);
    expect(fullHeal.missingPruned).toBe(1);
    expect(fullHeal.cyclesBroken).toBe(1);
    expect(fullHeal.pinsSynced).toBe(2);
    expect(fullHeal.scoreAfter).toBe(100);

    const afterStaged = staged.map((f) => {
      const upd = fullHeal.updates.find((u) => u.id === f.id);
      return upd ? { ...f, currentDoc: upd.nextDoc } : f;
    });
    const afterPlan = planPackReleaseWaves(afterStaged, catalog);
    expect(afterPlan.releaseReadinessScore).toBe(100);
    expect(afterPlan.releaseReadinessGrade).toBe("A");
    expect(afterPlan.blockedPackIds).toEqual([]);
    expect(afterPlan.diamondConflicts).toEqual([]);
    expect(afterPlan.needsHealing).toBe(false);
    expect(healPackReleaseGraph(afterStaged, catalog, true).healed).toBe(false);
  });

  it("scores transitive blast radius, cascade depth, and latched-pack exposure with PR Impact Matrix (PR 247)", () => {
    const staged = [
      { id: "pack.core", repoPath: "core.json", latchedVersion: 2, currentDoc: makePack("pack.core", 3, []) },
      {
        id: "pack.mid",
        repoPath: "mid.json",
        latchedVersion: 1,
        currentDoc: makePack("pack.mid", 2, [{ id: "pack.core", version: 2 }]),
      },
      {
        id: "pack.leaf",
        repoPath: "leaf.json",
        latchedVersion: null,
        currentDoc: makePack("pack.leaf", 1, [{ id: "pack.mid", version: 2 }]),
      },
    ];
    const report = analyzeWorkspaceBlastRadius(staged, [
      { id: "pack.core", repo_path: "core.json", version: 2, latched_version: 2 },
      { id: "pack.mid", repo_path: "mid.json", version: 1, latched_version: 1 },
    ]);
    expect(report.overallRiskTier).toBe("systemic");
    expect(report.highestRiskPackId).toBe("pack.core");
    expect(report.maxCascadeDepth).toBe(2);
    expect(report.latchedImpactedCount).toBe(2);
    expect(report.rows[0]?.driftedIncomingCount).toBe(1);
    expect(report.markdownMatrix).toContain("### Pack Blast-Radius Impact Matrix");

    const empty = analyzeWorkspaceBlastRadius([], []);
    expect(empty.overallRiskScore).toBe(0);
    expect(empty.overallRiskTier).toBe("isolated");
  });
});
