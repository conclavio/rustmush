import { describe, expect, it } from "vitest";
import { buildPrMarkdownSummary, computeSemanticDiff } from "./semantic-diff";
import type { StagedWorkspaceFile } from "./workspace-pr";

describe("semantic-diff", () => {
  it("computes structured semantic changes with numeric deltas and generates Markdown PR summaries", () => {
    const before = {
      manifest: { id: "tacsim.pack.line_tank", version: 1, digest: "a" },
      entries: {
        "tacsim.unit.line_tank": {
          kind: "unit",
          def: {
            label: "Line Tank",
            sections: [{ id: "hull", armor: 180 }],
          },
        },
      },
    };
    const after = {
      manifest: { id: "tacsim.pack.line_tank", version: 2, digest: "b" },
      entries: {
        "tacsim.unit.line_tank": {
          kind: "unit",
          def: {
            label: "Line Tank Mk2",
            sections: [{ id: "hull", armor: 220 }],
            notes: "Up-armored variant",
          },
        },
      },
    };

    const diff = computeSemanticDiff(before, after);
    expect(diff.addedCount).toBe(1);
    expect(diff.changedCount).toBeGreaterThanOrEqual(3);
    const armorChange = diff.changes.find((c) => c.path.endsWith(".armor"));
    expect(armorChange?.numericDelta).toBe(40);
    expect(armorChange?.summary).toContain("(+40)");

    const files: StagedWorkspaceFile[] = [
      {
        id: "tacsim.pack.line_tank",
        repoPath: "units/line_tank.json",
        baselineDoc: before,
        currentDoc: after,
        checked: true,
        digest: "abc123",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];
    const md = buildPrMarkdownSummary(files);
    expect(md).toContain("crates/tacsim/content/units/line_tank.json");
    expect(md).toContain("(+40)");
    expect(md).not.toContain("manifest.digest");

    // Non-finite numbers do not emit NaN numericDelta
    const nonFinite = computeSemanticDiff({ mass: 10 }, { mass: Number.NaN });
    expect(nonFinite.changes[0]?.numericDelta).toBeNull();
    expect(nonFinite.changes[0]?.summary).not.toContain("(+NaN)");
  });
});
