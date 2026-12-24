import { existsSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { syncStagedRequiresVersions } from "./pack-dependency-dag";
import {
  CONTENT_PR_PROGRAM,
  ContentWorkspace,
  buildPreflightPrFilesAsync,
  type PreflightContentPrResponse,
  type PreflightPrFile,
  type StagedWorkspaceFile,
} from "./workspace-pr";
import {
  analyzePrReleaseImpact,
  analyzeWorkspaceReleasePrep,
  buildWorkspacePrWaveStackExport,
  composeStructuredPrBody,
  evaluatePrReadiness,
  planWorkspacePrWaves,
  prepareWorkspaceForPr,
  suggestPrMetadata,
} from "./pr-readiness";
import { sha256HexUtf8 } from "./mind-envelope-studio";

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
        manifest: { id: "tacsim.pack.line_tank", version: 5, requires: [] },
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

  it("B-047: blocks on a pin that misses the version of a pack staged beside it", () => {
    const dep = (pin: number): StagedWorkspaceFile =>
      makeStaged({
        id: "tacsim.cast.dep",
        repoPath: "cast/dep.json",
        baselineDoc: { manifest: { id: "tacsim.cast.dep", version: 1, requires: [{ id: "tacsim.lane.up", version: 1 }] } },
        currentDoc: { manifest: { id: "tacsim.cast.dep", version: 2, requires: [{ id: "tacsim.lane.up", version: pin }] } },
      });
    const up = makeStaged({
      id: "tacsim.lane.up",
      repoPath: "lane/up.json",
      baselineDoc: { manifest: { id: "tacsim.lane.up", version: 1, requires: [] } },
      currentDoc: { manifest: { id: "tacsim.lane.up", version: 2, requires: [] } },
    });
    const gate = (files: StagedWorkspaceFile[]) =>
      evaluatePrReadiness(files, [], [], null).gates.find((g) => g.id === "dag")!;
    expect(gate([up, dep(1)]).status).toBe("block");
    expect(gate([up, dep(1)]).detail).toContain("tacsim.cast.dep pins tacsim.lane.up@1, staged is 2");
    expect(gate([up, dep(2)]).status).toBe("pass");

    // The pinned pack is not staged, so the pin must not be older than the repository's version of it.
    const alone = [{ id: "tacsim.lane.up", repo_path: "lane/up.json", version: 2 }];
    const old = evaluatePrReadiness([dep(1)], alone).gates.find((g) => g.id === "dag")!;
    expect(old.status).toBe("block");
    expect(old.detail).toContain("tacsim.cast.dep pins tacsim.lane.up@1, the repository has 2");
    expect(evaluatePrReadiness([dep(2)], alone).gates.find((g) => g.id === "dag")!.status).toBe("pass");
  });

  it("leaves a pin that the server's build does not know to the preflight, and never lowers it", () => {
    // A pull request with up@3 is merged, and the server is still the build with up@2. The author then
    // edits the pack that pins it, from the base branch's text.
    const pack = (version: number, note: string): JsonValue => ({
      manifest: { id: "tacsim.cast.dep", version, requires: [{ id: "tacsim.lane.up", version: 3 }] },
      entries: { note },
    });
    const ws = new ContentWorkspace();
    ws.stageEdit("tacsim.cast.dep", "cast/dep.json", null, pack(3, "edited"));
    ws.rebase("cast/dep.json", JSON.stringify(pack(2, "merged")));
    const staged = ws.list();
    const upText = { manifest: { id: "tacsim.lane.up", version: 3, requires: [] } };
    const up = makeStaged({ id: "tacsim.lane.up", repoPath: "lane/up.json", baselineDoc: upText, currentDoc: upText });
    const preflight = (ok: boolean): PreflightContentPrResponse => ({
      ok,
      base_branch: "main",
      base_sha: "abc",
      has_conflicts: false,
      has_errors: !ok,
      files: [],
      studio_branches: [],
    });
    const built = [{ id: "tacsim.lane.up", repo_path: "lane/up.json", version: 2 }];
    // A pack that only the running world has is listed at the world's version.
    const trial = [{ ...built[0]!, version: 3, live_only: true }];
    for (const catalog of [built, trial]) {
      const gate = (result: PreflightContentPrResponse | null) =>
        evaluatePrReadiness(staged, catalog, [], result).gates.find((g) => g.id === "dag")!;
      expect(gate(null).status).toBe("warn");
      expect(gate(null).detail).toContain("tacsim.cast.dep pins tacsim.lane.up@3");
      expect(gate(preflight(false)).status).toBe("warn");
      expect(gate(preflight(true)).status).toBe("pass");
      expect(syncStagedRequiresVersions(staged, catalog).updates).toEqual([]);
      expect(analyzeWorkspaceReleasePrep(staged, catalog).projectedDriftedPinCount).toBe(0);
      // The merged pack is still staged, and leaves because the base branch has the same text.
      const prep = prepareWorkspaceForPr([...staged, up], catalog);
      expect(prep.prunedIds).toEqual([up.id]);
      expect(prep.updatedDocs).toEqual([]);
    }
  });

  it("blocks a manifest whose digests are not those of the files staged beside it", () => {
    const script = "fn think(v, c) {}";
    const envelope = { schema: { sections: [] } };
    const manifest = (source: string, env: string) =>
      makeStaged({
        id: "minds/house/new.manifest.json",
        repoPath: "minds/house/new.manifest.json",
        baselineDoc: null,
        currentDoc: { source_sha256: source, envelope_sha256: env },
      });
    const files = [
      makeStaged({
        id: "minds/house/new.rhai",
        repoPath: "minds/house/new.rhai",
        baselineDoc: null,
        currentDoc: { kind: "mind_script", repo_path: "minds/house/new.rhai", source: script },
      }),
      makeStaged({
        id: "minds/house/new.envelope.json",
        repoPath: "minds/house/new.envelope.json",
        baselineDoc: null,
        currentDoc: envelope,
      }),
    ];
    const gate = (staged: StagedWorkspaceFile[]) =>
      evaluatePrReadiness(staged).gates.find((g) => g.id === "doctrine")!;
    // The pins are over the files that the pull request writes.
    const right = sha256HexUtf8(`${script}\n`);
    const rightEnvelope = sha256HexUtf8(`${JSON.stringify(envelope, null, 2)}\n`);
    expect(gate([...files, manifest(right, rightEnvelope)]).status).toBe("pass");
    const stale = gate([...files, manifest("0".repeat(64), rightEnvelope)]);
    expect(stale.status).toBe("block");
    expect(stale.detail).toContain(`needs source_sha256 ${right} for minds/house/new.rhai`);
    expect(gate([...files, manifest(right, "0".repeat(64))]).detail).toContain("needs envelope_sha256");
    expect(gate([manifest("0".repeat(64), "0".repeat(64))]).status).toBe("pass");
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

  it("accounts for historical snapshots, catches duplicate paths and invalid payloads, and suggests PR metadata", () => {
    const cleanPreflight = {
      ok: true,
      base_branch: "main",
      base_sha: "abc1234",
      has_conflicts: false,
      has_errors: false,
      files: [],
      studio_branches: [],
    };

    const withHist = makeStaged({
      id: "tacsim.world.ceres_freeport",
      repoPath: "world/ceres_freeport.json",
      baselineDoc: { manifest: { id: "tacsim.world.ceres_freeport", version: 2 }, entries: {} },
      currentDoc: { manifest: { id: "tacsim.world.ceres_freeport", version: 3 }, entries: {} },
      latchedVersion: 2,
      preserveHistorical: true,
    });
    const histRep = evaluatePrReadiness([withHist], [], [], cleanPreflight);
    expect(histRep.payloadFileCount).toBe(2);
    expect(histRep.historicalSnapshotCount).toBe(1);
    expect(histRep.verdict).toBe("ready");

    // 17 staged files * 2 (with historical snapshots) = 34 wire files > 32 cap
    const manyHist = Array.from({ length: 17 }, (_, i) =>
      makeStaged({
        id: `tacsim.pack.p${i}`,
        repoPath: `units/p${i}.json`,
        baselineDoc: { manifest: { id: `tacsim.pack.p${i}`, version: 1 }, entries: {} },
        currentDoc: { manifest: { id: `tacsim.pack.p${i}`, version: 2 }, entries: {} },
        latchedVersion: 1,
        preserveHistorical: true,
      }),
    );
    const overCap = evaluatePrReadiness(manyHist, [], [], cleanPreflight);
    expect(overCap.payloadFileCount).toBe(34);
    expect(overCap.gates.find((g) => g.id === "payload")?.status).toBe("block");

    // Duplicate output path blocked
    const dupA = makeStaged({
      id: "pack.a",
      repoPath: "units/dup.json",
      baselineDoc: null,
      currentDoc: { manifest: { id: "pack.a", version: 1 }, entries: {} },
    });
    const dupB = makeStaged({
      id: "pack.b",
      repoPath: "units/dup.json",
      baselineDoc: null,
      currentDoc: { manifest: { id: "pack.b", version: 1 }, entries: {} },
    });
    const dupRep = evaluatePrReadiness([dupA, dupB], [], [], cleanPreflight);
    expect(dupRep.duplicatePaths).toContain("crates/tacsim/content/units/dup.json");
    expect(dupRep.gates.find((g) => g.id === "payload")?.status).toBe("block");

    // Empty .rhai script blocked client-side before PR submission
    const emptyMind = makeStaged({
      id: "minds/empty.rhai",
      repoPath: "minds/empty.rhai",
      baselineDoc: null,
      currentDoc: { kind: "mind_script", repo_path: "minds/empty.rhai", source: "   " },
    });
    const badMindRep = evaluatePrReadiness([emptyMind], [], [], cleanPreflight);
    expect(badMindRep.invalidContentPaths.length).toBe(1);
    expect(badMindRep.gates.find((g) => g.id === "payload")?.status).toBe("block");

    // Smart PR metadata suggestions
    const singleAdd = suggestPrMetadata([dupA]);
    expect(singleAdd.title).toBe("feat(unit): add dup");
    expect(singleAdd.branchSlug).toBe("unit-dup-add");

    const multi = suggestPrMetadata([withHist, dupA]);
    expect(multi.title).toBe("feat(content): update ceres_freeport and 1 other file");
    expect(multi.branchSlug).toBe("ceres-freeport-station-unit");
  });

  it("blocks non-object manifests, zero manifest versions, and source+repo_path .rhai wrappers, and classifies atlas/neighborhood as station", () => {
    const cleanPreflight = {
      ok: true,
      base_branch: "main",
      base_sha: "abc1234",
      has_conflicts: false,
      has_errors: false,
      files: [],
      studio_branches: [],
    };
    const badManifest = makeStaged({
      id: "broken.manifest",
      repoPath: "units/broken.json",
      baselineDoc: null,
      currentDoc: { manifest: "not-an-object", entries: {} },
    });
    expect(evaluatePrReadiness([badManifest], [], [], cleanPreflight).verdict).toBe("blocked");

    const zeroVer = makeStaged({
      id: "zero.ver",
      repoPath: "units/zero.json",
      baselineDoc: null,
      currentDoc: { manifest: { id: "tacsim.pack.zero", version: 0 }, entries: {} },
    });
    expect(evaluatePrReadiness([zeroVer], [], [], cleanPreflight).verdict).toBe("blocked");

    const stealthWrapper = makeStaged({
      id: "minds/stealth.rhai",
      repoPath: "minds/stealth.rhai",
      baselineDoc: null,
      currentDoc: { repo_path: "minds/stealth.rhai", source: "" },
    });
    expect(evaluatePrReadiness([stealthWrapper], [], [], cleanPreflight).verdict).toBe("blocked");

    const stationEdit = makeStaged({
      id: "neighborhood.ceres_freeport",
      repoPath: "atlas/neighborhood.ceres_freeport.json",
      baselineDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 4 }, entries: {} },
      currentDoc: { manifest: { id: "neighborhood.ceres_freeport", version: 5 }, entries: {} },
    });
    const meta = suggestPrMetadata([stationEdit]);
    expect(meta.families).toEqual(["station"]);
    expect(meta.title).toBe("feat(station): update ceres_freeport");
    expect(meta.branchSlug).toBe("station-ceres-freeport-update");

    // Case-insensitive .RHAI extension still validates non-empty Rhai and classifies as high risk
    const upperRhai = makeStaged({
      id: "minds/CUSTOM.RHAI",
      repoPath: "minds/CUSTOM.RHAI",
      baselineDoc: null,
      currentDoc: { kind: "mind_script", repo_path: "minds/CUSTOM.RHAI", source: "   " },
    });
    const upperRep = evaluatePrReadiness([upperRhai], [], [], cleanPreflight);
    expect(upperRep.verdict).toBe("blocked");
    expect(upperRep.highestRisk).toBe("high");

    // B-67: any arbitrary JSON object on a .rhai path is blocked
    const anyJsonRhai = makeStaged({
      id: "minds/obj.rhai",
      repoPath: "minds/obj.rhai",
      baselineDoc: null,
      currentDoc: { arbitrary: 123 },
    });
    expect(evaluatePrReadiness([anyJsonRhai], [], [], cleanPreflight).verdict).toBe("blocked");

    // B-113: totalBytes counts JSON escaping overhead (e.g. quotes/newlines inside serialized body)
    const manyQuotes = makeStaged({
      id: "tacsim.pack.quotes",
      repoPath: "units/quotes.json",
      baselineDoc: { note: "old" },
      currentDoc: { note: '"'.repeat(4000) },
    });
    const qRep = evaluatePrReadiness([manyQuotes], [], [], cleanPreflight);
    expect(qRep.totalBytes).toBeGreaterThan(8000);

    // B-118: truncated semantic diff (> 60 changes) elevates file risk to high even for prose-only keys
    const baseEntries: Record<string, { note: string }> = {};
    const nextEntries: Record<string, { note: string }> = {};
    for (let i = 0; i < 75; i++) {
      baseEntries[`k${i}`] = { note: `old ${i}` };
      nextEntries[`k${i}`] = { note: `new ${i}` };
    }
    const bigProse = makeStaged({
      id: "tacsim.pack.bigprose",
      repoPath: "units/bigprose.json",
      baselineDoc: { entries: baseEntries },
      currentDoc: { entries: nextEntries },
    });
    const bigRep = evaluatePrReadiness([bigProse], [], [], cleanPreflight);
    expect(bigRep.highestRisk).toBe("high");
    expect(bigRep.fileRisks[0]?.reasons.some((r) => r.includes("truncated"))).toBe(true);

    // Unchanged staged files are surfaced in unchangedFileIds for one-click pruning
    const noopFile = makeStaged({
      id: "tacsim.pack.noop",
      repoPath: "units/noop.json",
      baselineDoc: { manifest: { id: "tacsim.pack.noop", version: 1 }, entries: {} },
      currentDoc: { manifest: { id: "tacsim.pack.noop", version: 1 }, entries: {} },
    });
    const noopRep = evaluatePrReadiness([noopFile], [], [], cleanPreflight);
    expect(noopRep.unchangedFileIds).toEqual(["tacsim.pack.noop"]);
    expect(noopRep.gates.find((g) => g.id === "diffs")?.status).toBe("warn");
  });

  it("blocks a changed text under the version that ships, and Prepare raises that version", () => {
    const pack = makeStaged({
      id: "tacsim.pack.unlatched",
      repoPath: "units/unlatched.json",
      baselineDoc: { manifest: { id: "tacsim.pack.unlatched", version: 3, requires: [] }, entries: { a: { note: "old" } } },
      currentDoc: { manifest: { id: "tacsim.pack.unlatched", version: 3, requires: [] }, entries: { a: { note: "new" } } },
    });
    // The goods table and the mining tools are pinned as well, and hold their version at the top.
    const goods = makeStaged({
      id: "market/goods.json",
      repoPath: "market/goods.json",
      baselineDoc: { version: 10, goods: [{ id: "ice", price: 4 }] },
      currentDoc: { version: 10, goods: [{ id: "ice", price: 5 }] },
    });
    // No pin holds this one, so its version may stay.
    const tariff = makeStaged({
      id: "market/workshop_tariff.json",
      repoPath: "market/workshop_tariff.json",
      baselineDoc: { version: 1, rate: 4 },
      currentDoc: { version: 1, rate: 5 },
    });
    const files = [pack, goods, tariff];
    const gateOf = (staged: StagedWorkspaceFile[]) =>
      evaluatePrReadiness(staged).gates.find((g) => g.id === "version");
    expect(gateOf(files)?.status).toBe("block");
    expect(gateOf(files)?.detail).toContain(
      "tacsim.pack.unlatched ships at version 3; market/goods.json ships at version 10.",
    );
    expect(gateOf([tariff])?.status).toBe("pass");
    // A text that did not change, and a new one, keep their version.
    expect(gateOf([{ ...goods, currentDoc: goods.baselineDoc! }, { ...pack, baselineDoc: null }])?.status).toBe("pass");

    const res = prepareWorkspaceForPr(files);
    expect(res.bumpedVersions).toEqual([
      { id: "market/goods.json", fromVersion: 10, toVersion: 11 },
      { id: "tacsim.pack.unlatched", fromVersion: 3, toVersion: 4 },
    ]);
    expect(res.updatedDocs[0]?.nextDoc).toEqual({ version: 11, goods: [{ id: "ice", price: 5 }] });
    expect(res.snapshotsEnabledIds).toEqual([]);
    expect(gateOf(res.files)?.status).toBe("pass");
    expect(prepareWorkspaceForPr(res.files).prepared).toBe(false);
  });

  it("prepares PR workspace by bumping latched versions, enabling snapshots, cascading requires pins, and staying idempotent", () => {
    const cleanFile = makeStaged({
      id: "tacsim.pack.unlatched",
      repoPath: "units/unlatched.json",
      baselineDoc: { manifest: { id: "tacsim.pack.unlatched", version: 1, requires: [] }, entries: { a: { note: "old" } } },
      currentDoc: { manifest: { id: "tacsim.pack.unlatched", version: 2, requires: [] }, entries: { a: { note: "new" } } },
    });
    const cleanPrep = analyzeWorkspaceReleasePrep([cleanFile], []);
    expect(cleanPrep.needsAutoPrep).toBe(false);
    expect(cleanPrep.prepScore).toBe(100);
    expect(prepareWorkspaceForPr([cleanFile], []).prepared).toBe(false);

    const basePack = makeStaged({
      id: "neighborhood.alpha",
      repoPath: "world/neighborhood.alpha.json",
      latchedVersion: 2,
      preserveHistorical: false,
      baselineDoc: { manifest: { id: "neighborhood.alpha", version: 2, requires: [] }, entries: { "room.r1": { def: { name: "A" } } } },
      currentDoc: { manifest: { id: "neighborhood.alpha", version: 2, requires: [] }, entries: { "room.r1": { def: { name: "B" } } } },
    });
    const childA = makeStaged({
      id: "tacsim.cast.alpha",
      repoPath: "cast/alpha.json",
      baselineDoc: { manifest: { id: "tacsim.cast.alpha", version: 1, requires: [{ id: "neighborhood.alpha", version: 2 }] }, entries: { n: { note: "1" } } },
      currentDoc: { manifest: { id: "tacsim.cast.alpha", version: 2, requires: [{ id: "neighborhood.alpha", version: 2 }] }, entries: { n: { note: "2" } } },
    });
    const childB = makeStaged({
      id: "tacsim.quests.alpha",
      repoPath: "quests/alpha.json",
      baselineDoc: { manifest: { id: "tacsim.quests.alpha", version: 1, requires: [{ id: "neighborhood.alpha", version: 2 }] }, entries: { q: { note: "1" } } },
      currentDoc: { manifest: { id: "tacsim.quests.alpha", version: 2, requires: [{ id: "neighborhood.alpha", version: 2 }] }, entries: { q: { note: "2" } } },
    });

    const res = prepareWorkspaceForPr([basePack, childA, childB], []);
    expect(res.prepared).toBe(true);
    expect(res.bumpedVersions).toEqual([{ id: "neighborhood.alpha", fromVersion: 2, toVersion: 3 }]);
    expect(res.snapshotsEnabledIds).toEqual(["neighborhood.alpha"]);
    expect(res.pinsSyncedCount).toBe(2);
    expect(res.pinsSyncedFileIds).toEqual(["tacsim.cast.alpha", "tacsim.quests.alpha"]);
    expect(res.scoreAfter).toBe(100);
    expect(prepareWorkspaceForPr(res.files, []).prepared).toBe(false);
  });

  it("splits multi-domain staged files into dependency-safe parallel + stacked PR waves while keeping Mind triads atomic", () => {
    const empty = planWorkspacePrWaves([]);
    expect(empty.totalWaves).toBe(0);
    expect(empty.planScore).toBe(0);
    expect(empty.findings[0]?.code).toBe("EMPTY_WORKSPACE");

    const reg = makeStaged({
      id: "region.vesta_ridge",
      repoPath: "atlas/region.vesta_ridge.json",
      baselineDoc: null,
      currentDoc: { manifest: { id: "region.vesta_ridge", version: 1, requires: [] }, entries: {} },
    });
    const hub = makeStaged({
      id: "neighborhood.vesta_ridge",
      repoPath: "atlas/neighborhood.vesta_ridge.json",
      baselineDoc: null,
      currentDoc: {
        manifest: { id: "neighborhood.vesta_ridge", version: 1, requires: [{ id: "region.vesta_ridge", version: 1 }] },
        entries: {},
      },
    });
    const mMan = makeStaged({
      id: "mind.a.manifest",
      repoPath: "minds/house/a.manifest.json",
      baselineDoc: null,
      currentDoc: { name: "A" },
    });
    const mEnv = makeStaged({
      id: "mind.a.envelope",
      repoPath: "minds/house/a.envelope.json",
      baselineDoc: null,
      currentDoc: { presets: {} },
    });
    const mScr = makeStaged({
      id: "mind.a.script",
      repoPath: "minds/house/a.rhai",
      baselineDoc: null,
      currentDoc: { source: "fn think(v, c) { hold(); }\n" },
    });

    const plan = planWorkspacePrWaves([hub, mScr, reg, mMan, mEnv], { maxFilesPerWave: 4 });
    expect(plan.totalFiles).toBe(5);
    expect(plan.totalWaves).toBe(3);
    expect(plan.independentWaveCount).toBe(2);
    expect(plan.stackedWaveCount).toBe(1);
    expect(plan.mindTriadGroupsKeptAtomic).toBe(1);
    expect(plan.planScore).toBe(100);
    expect(plan.waves[0]?.hasMindTriad).toBe(true);
    expect(plan.waves[0]?.fileCount).toBe(3);
    expect(plan.waves[2]?.baseBranch).toBe("content/wave-2-region");
    expect(plan.markdownPlan).toContain("## Dependency-Safe Multi-PR Workspace Wave Plan");
  });

  it("exports executable Bash, Windows PowerShell 5.1, and JSON stack manifest from multi-wave staged files (PR 272)", () => {
    const empty = buildWorkspacePrWaveStackExport([]);
    expect(empty.totalWaves).toBe(0);
    expect(empty.readyToExecute).toBe(false);
    expect(empty.findings.map((f) => f.code)).toEqual(["EMPTY_WAVE_STACK"]);

    const reg = makeStaged({
      id: "region.vesta_ridge",
      repoPath: "atlas/region.vesta_ridge.json",
      baselineDoc: null,
      currentDoc: { manifest: { id: "region.vesta_ridge", version: 1, requires: [] }, entries: {} },
    });
    const hub = makeStaged({
      id: "neighborhood.vesta_ridge",
      repoPath: "atlas/neighborhood.vesta_ridge.json",
      baselineDoc: null,
      currentDoc: {
        manifest: { id: "neighborhood.vesta_ridge", version: 1, requires: [{ id: "region.vesta_ridge", version: 1 }] },
        entries: {},
      },
    });

    const exp = buildWorkspacePrWaveStackExport([hub, reg], { maxFilesPerWave: 4, baseBranch: "main" });
    expect(exp.totalWaves).toBe(2);
    expect(exp.executableWaveCount).toBe(2);
    expect(exp.readyToExecute).toBe(true);
    expect(exp.exportScore).toBe(100);
    expect(exp.bashScript).toContain("git checkout -B 'content/wave-1-region' 'main'");
    expect(exp.bashScript).toContain("git checkout -B 'content/wave-2-station' 'content/wave-1-region'");
    expect(exp.bashScript).toContain("'crates/tacsim/content/atlas/region.vesta_ridge.json'");
    expect(exp.powershellScript).toContain("Start-Sleep -Seconds 3");
    expect(exp.powershellScript).toContain("if ($LASTEXITCODE -ne 0)");
    expect(exp.powershellScript).not.toContain("&&");
    expect(JSON.parse(exp.manifestJson).schema).toBe("tacsim.studio.pr_wave_stack.v1");

    // B-183: a clean checkout has none of the edits, so the script brings them itself.
    expect(exp.bashScript).toContain(
      `printf '%s' '{"schema":1,"files":[{"path":"crates/tacsim/content/atlas/region.vesta_ridge.json","content":`,
    );

    const unsigned = buildWorkspacePrWaveStackExport([{ ...reg, checked: false }]);
    expect(unsigned.readyToExecute).toBe(false);
    expect(unsigned.unsignedTotalCount).toBe(1);
    expect(unsigned.findings.map((f) => f.code)).toEqual(["UNSIGNED_WAVE_FILES"]);
    expect(unsigned.bashScript).toContain("# [blocked]");
  });

  it("B-183: puts every required wave under the one that needs them, and writes snapshots", async () => {
    const pack = (id: string, repoPath: string, requires: string[], more = {}): StagedWorkspaceFile =>
      makeStaged({
        id,
        repoPath,
        baselineDoc: null,
        currentDoc: { manifest: { id, version: 1, requires: requires.map((r) => ({ id: r, version: 1 })) }, entries: {} },
        ...more,
      });
    const old = { manifest: { id: "tacsim.cast.a", version: 1 }, entries: { n: { note: "It's dark, 5 °C" } } };
    const files = [
      pack("tacsim.arena.solo", "arenas/solo.json", []),
      pack("tacsim.cast.a", "cast/a.json", [], {
        baselineDoc: old,
        currentDoc: { ...old, manifest: { id: "tacsim.cast.a", version: 2 } },
        latchedVersion: 1,
        preserveHistorical: true,
      }),
      pack("region.b", "atlas/region.b.json", []),
      pack("tacsim.quests.c", "quests/c.json", ["tacsim.cast.a", "region.b"]),
    ];
    const plan = planWorkspacePrWaves(files);
    const quest = plan.waves.find((w) => w.fileIds.includes("tacsim.quests.c"))!;
    const under = new Set<string>();
    for (let w = quest; w; w = plan.waves.find((x) => x.suggestedBranch === w.baseBranch)!) {
      for (const id of w.fileIds) under.add(id);
    }
    expect([...under].sort()).toEqual(["region.b", "tacsim.cast.a", "tacsim.quests.c"]);
    expect(plan.waves.find((w) => w.fileIds.includes("tacsim.arena.solo"))!.baseBranch).toBe("main");
    expect([plan.independentWaveCount, plan.stackedWaveCount]).toEqual([2, 2]);

    const exp = buildWorkspacePrWaveStackExport(files, { author: "Mira \n O'Dell" });
    const snapshot = "crates/tacsim/content/cast/a-v1.json";
    expect(exp.steps.find((s) => s.fileIds.includes("tacsim.cast.a"))!.sourcePaths).toEqual([
      "crates/tacsim/content/cast/a.json",
      snapshot,
    ]);
    expect(exp.bashScript).toMatch(/git add -- [^\n]*'crates\/tacsim\/content\/cast\/a-v1\.json'/);
    expect(exp.bashScript).toContain("It'\"'\"'s dark");
    // Windows PowerShell reads such a script as ANSI text, and the author may have to edit the bundle in it.
    expect(exp.powershellScript).toContain(String.raw`It''s dark, 5 \u00b0C`);
    const bundles = [...exp.powershellScript.matchAll(/^\[IO\.File\]::WriteAllText\(\$bundle, '(\{[\x20-\x7e]+\})'\)$/gm)].map((m) => m[1]!.replace(/''/g, "'"));
    const written = bundles.flatMap((text) => (JSON.parse(text) as { files: PreflightPrFile[] }).files);
    expect(written.map((f) => f.path)).toEqual(exp.steps.flatMap((s) => s.sourcePaths));
    expect(written.find((f) => f.path === snapshot)!.content).toBe(`${JSON.stringify(old, null, 2)}\n`);

    // 53a, B-044 and B-045: the program compares each file with the checkout, and the script stops when it
    // refuses. No other line writes into the checkout.
    expect(written).toEqual(await buildPreflightPrFilesAsync(exp.steps.flatMap((s) => s.fileIds.map((id) => files.find((f) => f.id === id)!))));
    expect(written.find((f) => f.path.endsWith("cast/a.json"))!.baseline_sha256).toMatch(/^[0-9a-f]{64}$/);
    const bash = exp.bashScript.split("\n");
    const powershell = exp.powershellScript.split("\n");
    expect(bash).toContain("set -euo pipefail");
    exp.steps.forEach((step, wave) => {
      const at = bash.findIndex((line) => line.startsWith(`git checkout -B '${step.suggestedBranch}'`));
      const inBash = JSON.stringify(JSON.parse(bundles[wave]!)).replace(/'/g, "'\"'\"'");
      expect(bash[at + 1]).toBe(`printf '%s' '${inBash}' > "$bundle"`);
      expect(bash[at + 2]).toBe(`${CONTENT_PR_PROGRAM} apply "$bundle" .`);
      // The program moves the pins too, and each commit says who wrote it (Q-53-23).
      expect(bash[at + 3]).toMatch(/^git add -- .* 'crates\/tacsim\/content\/shipped\.json'$/);
      expect(bash[at + 4]).toContain(` -m 'Written in the Content Studio by: Mira O'"'"'Dell'`);
      const ps = powershell.findIndex((line) => line.startsWith(`git checkout -B '${step.suggestedBranch}'`));
      expect(powershell[ps + 2]).toBe(`${CONTENT_PR_PROGRAM} apply $bundle .; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }`);
      expect(powershell[ps + 3]).toMatch(/^git add -- .*, 'crates\/tacsim\/content\/shipped\.json';/);
      expect(powershell[ps + 4]).toContain(" -m 'Written in the Content Studio by: Mira O''Dell'");
    });
    // A wave that is refused stops the script with nothing pushed, so the script can be run again.
    for (const lines of [bash, powershell]) {
      const order = lines.flatMap((line) => /^(git commit|git push|gh pr create) /.exec(line)?.[1] ?? []);
      expect(order).toEqual([...exp.steps.map(() => "git commit"), ...exp.steps.flatMap(() => ["git push", "gh pr create"])]);
    }

    // A wave on a blocked one cannot run either.
    const blocked = buildWorkspacePrWaveStackExport(
      files.map((f) => (f.id === "region.b" ? { ...f, checked: false } : f)),
    );
    const bottom = blocked.steps.find((s) => s.fileIds.includes("region.b"))!;
    expect(blocked.steps.filter((s) => !s.executable).map((s) => s.waveIndex)).toContain(quest.waveIndex);
    expect(blocked.bashScript).toContain("which is blocked.");
    expect(blocked.bashScript).not.toContain(`git checkout -B '${bottom.suggestedBranch}'`);
    expect(blocked.bashScript).not.toContain(`git push -u 'origin' '${bottom.suggestedBranch}'`);
  });

  it("B-378: each test command that the notes recommend names a test that is there", () => {
    const file = (id: string, repoPath: string): StagedWorkspaceFile => ({
      id, repoPath, baselineDoc: null, currentDoc: { manifest: { id, version: 1 }, entries: {} }, checked: true, digest: "a", refusals: [],
      cascade: false, latchedVersion: null, preserveHistorical: false,
    });
    const { recommendedCommands } = analyzePrReleaseImpact([
      file("neighborhood.x", "atlas/neighborhood.x.json"),
      file("tacsim.pack.x", "units/x.json"),
      file("raiders", "field/raiders.json"),
      file("crates/mush-pixel/looks/x.json", "crates/mush-pixel/looks/x.json"),
      file("minds/x.rhai", "minds/x.rhai"),
    ]);
    expect(recommendedCommands.join("\n")).toMatch(/domain_world[^]*domain_economy[^]*domain_field[^]*definitions[^]*mush-pixel[^]*minds/);
    const crates = path.resolve(__dirname, "../../../../crates");
    for (const command of recommendedCommands) {
      const [, crate, target, module] = /-p (\S+)(?: --test (\S+)(?: (\S+))?)?$/.exec(command)!;
      expect(existsSync(path.join(crates, crate!, target ? `tests/${target}.rs` : "Cargo.toml")), command).toBe(true);
      if (crate === "tacsim" && module) expect(existsSync(path.join(crates, crate, "tests", target!, `${module}.rs`)), command).toBe(true);
    }
  });
});
