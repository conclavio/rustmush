import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  buildPackDependencyDag,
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
});
