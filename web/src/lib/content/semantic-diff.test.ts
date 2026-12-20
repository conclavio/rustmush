import { describe, expect, it } from "vitest";
import {
  buildPrMarkdownSummary,
  classifyWorkspaceBreakingChanges,
  computeSemanticDiff,
  formatWorkspaceMigrationMarkdown,
} from "./semantic-diff";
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

  it("classifies breaking vs additive changes, detects all migration hazards, and formats reviewer checklist Markdown", () => {
    const staged: StagedWorkspaceFile[] = [
      {
        id: "tacsim.pack.alpha",
        repoPath: "units/alpha.json",
        baselineDoc: {
          manifest: {
            id: "tacsim.pack.alpha",
            version: 3,
            requires: [{ id: "tacsim.pack.cannon_105", version: 1 }],
          },
          entries: {
            "tacsim.unit.alpha": { kind: "unit", def: { armor: 400 } },
            "tacsim.unit.gone": { kind: "unit", def: { armor: 100 } },
          },
        },
        currentDoc: {
          manifest: {
            id: "tacsim.pack.alpha_renamed",
            version: 2,
            requires: [],
          },
          entries: {
            "tacsim.unit.alpha": { kind: "ship", def: { armor: 1000 } },
          },
        },
        checked: false,
        digest: null,
        refusals: [],
        cascade: false,
        latchedVersion: 3,
        preserveHistorical: false,
      },
      {
        id: "tacsim.pack.beta_bumped",
        repoPath: "units/beta.json",
        baselineDoc: {
          manifest: { id: "tacsim.pack.beta_bumped", version: 2, requires: [] },
          entries: { "tacsim.unit.beta": { kind: "unit", def: { armor: 300 } } },
        },
        currentDoc: {
          manifest: { id: "tacsim.pack.beta_bumped", version: 3, requires: [] },
          entries: { "tacsim.unit.beta": { kind: "unit", def: { armor: 315 } } },
        },
        checked: true,
        digest: "abc",
        refusals: [],
        cascade: false,
        latchedVersion: 2,
        preserveHistorical: false,
      },
    ];

    const rep = classifyWorkspaceBreakingChanges(staged);
    expect(rep.semverBump).toBe("major");
    expect(rep.riskTier).toBe("critical");
    expect(rep.safeForFastMerge).toBe(false);
    const codes = new Set(rep.hazards.map((h) => h.code));
    expect(codes.has("MANIFEST_ID_CHANGED")).toBe(true);
    expect(codes.has("VERSION_REGRESSION")).toBe(true);
    expect(codes.has("LATCHED_INPLACE_EDIT")).toBe(true);
    expect(codes.has("ENTRY_DELETED")).toBe(true);
    expect(codes.has("ENTRY_KIND_CHANGED")).toBe(true);
    expect(codes.has("REQUIREMENT_REMOVED")).toBe(true);
    expect(codes.has("LARGE_NUMERIC_SWING")).toBe(true);
    expect(codes.has("HISTORICAL_SNAPSHOT_UNPRESERVED")).toBe(true);
    expect(rep.reviewerChecklist.length).toBeGreaterThanOrEqual(7);

    const md = formatWorkspaceMigrationMarkdown(rep);
    expect(md).toContain("### Migration Risk & SemVer Assessment");
    expect(md).toContain("#### Reviewer Checklist");
    expect(md).toContain("- [ ]");

    // Clean small tuning patch is fast-merge safe Grade A 100%
    const cleanFiles: StagedWorkspaceFile[] = [
      {
        id: "tacsim.pack.safe",
        repoPath: "units/safe.json",
        baselineDoc: { manifest: { id: "tacsim.pack.safe", version: 1 }, entries: { u: { kind: "unit", def: { armor: 400 } } } },
        currentDoc: { manifest: { id: "tacsim.pack.safe", version: 1 }, entries: { u: { kind: "unit", def: { armor: 420 } } } },
        checked: true,
        digest: "xyz",
        refusals: [],
        cascade: false,
        latchedVersion: null,
        preserveHistorical: false,
      },
    ];
    const clean = classifyWorkspaceBreakingChanges(cleanFiles);
    expect(clean.semverBump).toBe("patch");
    expect(clean.riskTier).toBe("low");
    expect(clean.grade).toBe("A");
    expect(clean.safetyScore).toBe(100);
    expect(clean.safeForFastMerge).toBe(true);
  });
});
