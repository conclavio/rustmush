import { describe, expect, it } from "vitest";
import type { StagedWorkspaceFile } from "./workspace-pr";
import { composeStructuredPrBody, evaluatePrReadiness } from "./pr-readiness";

function makeStaged(
  partial: Partial<StagedWorkspaceFile> &
    Pick<StagedWorkspaceFile, "id" | "repoPath" | "baselineDoc" | "currentDoc">,
): StagedWorkspaceFile {
  return {
    checked: true,
    digest: "abcdef0123456789",
    refusals: [],
    cascade: false,
    latchedVersion: null,
    preserveHistorical: false,
    ...partial,
  };
}

describe("pr-readiness", () => {
  it("classifies prose edits as low risk, code-bound/removal edits as high risk, and blocks on refusals", () => {
    const proseOnly = makeStaged({
      id: "tacsim.pack.line_tank",
      repoPath: "units/line_tank.json",
      baselineDoc: {
        manifest: { id: "tacsim.pack.line_tank", version: 4, requires: [] },
        entries: { "tacsim.unit.line_tank": { def: { note: "Old note" } } },
      },
      currentDoc: {
        manifest: { id: "tacsim.pack.line_tank", version: 4, requires: [] },
        entries: { "tacsim.unit.line_tank": { def: { note: "Updated prose note" } } },
      },
    });

    const cleanPreflight = {
      ok: true,
      base_branch: "main",
      base_sha: "abc1234",
      has_conflicts: false,
      has_errors: false,
      files: [],
      studio_branches: [],
    };

    const lowRep = evaluatePrReadiness([proseOnly], [], [], cleanPreflight);
    expect(lowRep.verdict).toBe("ready");
    expect(lowRep.highestRisk).toBe("low");
    expect(lowRep.score).toBe(100);

    const risky = makeStaged({
      id: "tacsim.cast.ceres_freeport",
      repoPath: "cast/ceres_freeport.json",
      baselineDoc: {
        manifest: { id: "tacsim.cast.ceres_freeport", version: 1, requires: [] },
        entries: { "npc.qureshi": { def: { room: "room.c05" } } },
      },
      currentDoc: {
        manifest: { id: "tacsim.cast.ceres_freeport", version: 2, requires: [] },
        entries: { "npc.qureshi": { def: { room: "room.c09" } } },
      },
      checked: false,
      refusals: ["Invalid room"],
    });

    const highRep = evaluatePrReadiness([risky], [], ["npc.qureshi"], null);
    expect(highRep.verdict).toBe("blocked");
    expect(highRep.highestRisk).toBe("high");
    expect(highRep.fileRisks[0]?.codeBoundTouched).toContain("npc.qureshi");

    const md = composeStructuredPrBody([risky], highRep);
    expect(md).toContain("## Content Studio Change Summary");
    expect(md).toContain("crates/tacsim/content/cast/ceres_freeport.json");
    expect(md).toContain("Automated Readiness Checklist");
  });

  it("enforces the 1 MiB per-file payload size budget gate while accepting 300 KiB corridor packs", () => {
    const cleanPreflight = {
      ok: true,
      base_branch: "main",
      base_sha: "abc1234",
      has_conflicts: false,
      has_errors: false,
      files: [],
      studio_branches: [],
    };

    const largeCorridor = makeStaged({
      id: "tacsim.lane.ceres_phobos",
      repoPath: "lane/ceres_phobos.json",
      baselineDoc: { note: "old" },
      currentDoc: { note: "x".repeat(300 * 1024) },
    });
    const okRep = evaluatePrReadiness([largeCorridor], [], [], cleanPreflight);
    expect(okRep.gates.find((g) => g.id === "payload")?.status).toBe("pass");
    expect(okRep.totalBytes).toBeGreaterThan(300 * 1024);

    const hugeFile = makeStaged({
      id: "tacsim.lane.oversized",
      repoPath: "lane/ceres_phobos.json",
      baselineDoc: { note: "old" },
      currentDoc: { note: "y".repeat(1024 * 1024 + 128) },
    });
    const blockedRep = evaluatePrReadiness([hugeFile], [], [], cleanPreflight);
    expect(blockedRep.verdict).toBe("blocked");
    expect(blockedRep.gates.find((g) => g.id === "payload")?.status).toBe("block");
  });
});
