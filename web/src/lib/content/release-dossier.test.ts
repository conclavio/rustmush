import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  buildWorkspaceReleaseDossier,
  compareReleaseDossiers,
  computeFnv1a32Hex,
  parseReleaseDossierManifest,
  RELEASE_DOSSIER_SCHEMA,
} from "./release-dossier";
import { ContentWorkspace, type StagedWorkspaceFile } from "./workspace-pr";

describe("release-dossier", () => {
  it("computes deterministic UTF-8 FNV-1a 32-bit hex digests", () => {
    expect(computeFnv1a32Hex("")).toBe("811c9dc5");
    expect(computeFnv1a32Hex("TacSim 2350 Content Studio — UTF-8 ok")).toBe("135d3bcb");
  });

  it("exports unified Audit Manifest JSON and Release Notes Markdown with checksums and historical snapshots", () => {
    const baseRegion = {
      manifest: { id: "region.vesta_ridge", kind: "atlas_region", version: 2, requires: [] },
      entries: {
        "region.vesta_ridge": {
          kind: "region",
          def: {
            name: "Vesta Ridge",
            kind: "surface",
            body: "vesta_ridge",
            extent: [[0, 0], [400, 400]],
            datum_m: 0,
            background: { surface: "regolith", mix: [], relief_cm: 0, relief_period_cm: 1000, seed: 2350 },
            ground_resolution_cm: 1000,
            theme: {
              name: "TacSim 2350",
              banned: ["warp", "hyperspace", "FTL", "teleport", "alien", "android", "gravity plating", "you see"],
              desc_length: "medium",
              pov_rules: "Present tense, no second person.",
            },
          },
        },
      },
    };
    const nextRegion = JSON.parse(JSON.stringify(baseRegion));
    nextRegion.manifest.version = 3;
    nextRegion.entries["region.vesta_ridge"].def.name = "Vesta High Ridge";

    const staged: StagedWorkspaceFile[] = [
      {
        id: "region.vesta_ridge",
        repoPath: "atlas/region.vesta_ridge.json",
        baselineDoc: baseRegion,
        currentDoc: nextRegion,
        checked: true,
        digest: "a".repeat(64),
        refusals: [],
        cascade: false,
        latchedVersion: 2,
        preserveHistorical: true,
      },
    ];

    const dossier = buildWorkspaceReleaseDossier(staged, null, {
      title: "feat(atlas): update Vesta High Ridge",
      branchSlug: "vesta-high-ridge",
    });

    expect(dossier.schema).toBe(RELEASE_DOSSIER_SCHEMA);
    expect(dossier.releaseScore).toBeGreaterThanOrEqual(90);
    expect(dossier.payloadFilesCount).toBe(2);
    expect(dossier.historicalSnapshotsCount).toBe(1);
    expect(dossier.blockerReasons).toHaveLength(0);
    expect(dossier.files.map((f) => f.path)).toEqual([
      "crates/tacsim/content/atlas/region.vesta_ridge-v2.json",
      "crates/tacsim/content/atlas/region.vesta_ridge.json",
    ]);

    const manifest = JSON.parse(dossier.auditManifestJson);
    expect(manifest.schema).toBe(RELEASE_DOSSIER_SCHEMA);
    expect(manifest.files).toHaveLength(2);
    expect(dossier.releaseNotesMarkdown).toContain("Payload Checksums (FNV-1a 32-bit)");
    expect(dossier.releaseNotesMarkdown).toContain(dossier.files[0]!.fnv1a32);
  });

  it("blocks release dossier when 31-domain errors or empty workspace exist", () => {
    const empty = buildWorkspaceReleaseDossier([], null);
    expect(empty.overallVerdict).toBe("blocked");
    expect(empty.blockerReasons[0]).toContain("No staged workspace files");

    const broken = buildWorkspaceReleaseDossier(
      [
        {
          id: "region.broken",
          repoPath: "atlas/region.broken.json",
          baselineDoc: null,
          currentDoc: { manifest: { id: "region.broken", kind: "atlas_region", version: 1, requires: [] }, entries: {} },
          checked: true,
          digest: "b".repeat(64),
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ],
      null,
    );
    expect(broken.overallVerdict).toBe("blocked");
    expect(broken.releaseScore).toBeLessThanOrEqual(74);
    expect(broken.blockerReasons.some((r) => r.includes("31-Domain Quality Gate"))).toBe(true);
  });

  it("parses exported auditManifestJson and diffs baseline vs healed candidate dossiers", () => {
    expect(parseReleaseDossierManifest("")).toBeNull();
    expect(parseReleaseDossierManifest("{not-json")).toBeNull();

    const brokenDossier = buildWorkspaceReleaseDossier(
      [
        {
          id: "region.broken",
          repoPath: "atlas/region.broken.json",
          baselineDoc: null,
          currentDoc: { manifest: { id: "region.broken", kind: "atlas_region", version: 1, requires: [] }, entries: {} },
          checked: true,
          digest: "b".repeat(64),
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ],
      null,
    );
    const cleanDossier = buildWorkspaceReleaseDossier(
      [
        {
          id: "region.broken",
          repoPath: "atlas/region.broken.json",
          baselineDoc: null,
          currentDoc: {
            manifest: { id: "region.broken", kind: "atlas_region", version: 1, requires: [] },
            entries: {
              "region.broken": {
                kind: "region",
                def: {
                  name: "Broken Basin",
                  kind: "surface",
                  body: "broken",
                  extent: [[0, 0], [400, 400]],
                  datum_m: 0,
                  background: { surface: "regolith", mix: [], relief_cm: 0, relief_period_cm: 1000, seed: 2350 },
                  ground_resolution_cm: 1000,
                  theme: {
                    name: "TacSim 2350",
                    banned: ["warp", "hyperspace", "FTL", "teleport", "alien", "android", "gravity plating", "you see"],
                    desc_length: "medium",
                    pov_rules: "Present tense, no second person.",
                  },
                },
              },
            },
          },
          checked: true,
          digest: "c".repeat(64),
          refusals: [],
          cascade: false,
          latchedVersion: null,
          preserveHistorical: false,
        },
      ],
      null,
      {
        preflight: { ok: true, base_branch: "main", base_sha: "abc", has_conflicts: false, has_errors: false, files: [], studio_branches: [] },
      },
    );

    const parsedBase = parseReleaseDossierManifest(brokenDossier.auditManifestJson);
    expect(parsedBase).not.toBeNull();
    const diff = compareReleaseDossiers(parsedBase!, cleanDossier);
    expect(diff.verdictTransition).toBe("promoted");
    expect(diff.revisionVerdict).toBe("improved");
    expect(diff.scoreDelta).toBeGreaterThan(0);
    expect(diff.resolvedBlockers.length).toBeGreaterThan(0);
    expect(diff.modifiedFilesCount).toBe(1);
    expect(diff.markdownChangelog).toContain("### Release Dossier Revision Diff (Improved)");

    // The copied manifest does not call content ready (Q-53-20). A baseline saved before that is still read.
    expect(cleanDossier.overallVerdict).toBe("ready");
    expect(JSON.parse(cleanDossier.auditManifestJson).verdict).toBe("clear");
    expect(cleanDossier.auditManifestJson).not.toMatch(/"ready"/i);
    const saved = cleanDossier.auditManifestJson.replace('"clear"', '"ready"');
    for (const text of [cleanDossier.auditManifestJson, saved]) {
      expect(compareReleaseDossiers(parseReleaseDossierManifest(text)!, cleanDossier).verdictTransition).toBe("unchanged");
    }

    const selfDiff = compareReleaseDossiers(cleanDossier, cleanDossier);
    expect(selfDiff.hasChanges).toBe(false);
    expect(selfDiff.revisionVerdict).toBe("neutral");
  });

  it("B-397: marks the kept copies as old snapshots, whatever the files are called", () => {
    const file = (repoPath: string, preserveHistorical: boolean): StagedWorkspaceFile => ({
      id: repoPath,
      repoPath,
      baselineDoc: { manifest: { id: repoPath, version: 1 }, entries: {} },
      currentDoc: { manifest: { id: repoPath, version: 2 }, entries: {} },
      checked: true,
      digest: null,
      refusals: [],
      cascade: false,
      latchedVersion: 1,
      preserveHistorical,
    });
    const snapshots = (f: StagedWorkspaceFile): string[] =>
      buildWorkspaceReleaseDossier([f]).files.filter((x) => x.isHistoricalSnapshot).map((x) => x.path);
    expect(snapshots(file("industry/recipes-v2.json", false))).toEqual([]);
    expect(snapshots(file("passengers/stickney.json", true))).toEqual(["crates/tacsim/content/passengers/stickney_v1.json"]);
  });

  it("B-418: small decimals have the checksum that Unity gives them", () => {
    const doc = JSON.parse('{"manifest":{"id":"p","version":1},"entries":{"n":[0.000062695,10.0,-1.5e-7,2e22]}}') as JsonValue;
    const ws = new ContentWorkspace();
    ws.stageEdit("p", "lane/p.json", null, doc);
    // The same document and figure are in `B418_SmallDecimalsHaveTheChecksumThatTheWebGivesThem`.
    expect(buildWorkspaceReleaseDossier(ws.list()).files[0]!.fnv1a32).toBe("d4148ca5");
  });
});
