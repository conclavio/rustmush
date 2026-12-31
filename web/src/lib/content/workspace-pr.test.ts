import { execFileSync } from "node:child_process";
import fs from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { syncStagedRequiresVersions } from "./pack-dependency-dag";
import { prepareWorkspaceForPr } from "./pr-readiness";
import type { PackSummary } from "./store";
import {
  ContentWorkspace,
  CONTENT_PR_PROGRAM,
  SHIPPED_PINS_PATH,
  buildOfflinePrBundle,
  buildPreflightPrFilesAsync,
  buildStagedPrFiles,
  computeSha256Hex,
  computeUnifiedDiff,
  formatBaselineForHash,
  formatStagedFileContent,
  fullRepoPath,
  parseAndVerifyOfflinePrBundle,
  sanitizePrFilePayloads,
  describePrResult,
  contentPrFilesSha256,
  readContentPrAnswer,
  verifyPrFilePayloads,
} from "./workspace-pr";

describe("Content Studio multi-file workspace & PR coordinator", () => {
  it("computes unified line diffs with accurate added/removed counts", () => {
    const before = '{\n  "name": "Arrivals",\n  "kind": "indoor"\n}\n';
    const after = '{\n  "name": "Port Watch Arrivals",\n  "kind": "indoor",\n  "access": "public"\n}\n';
    const diff = computeUnifiedDiff(before, after, "atlas/neighborhood.ceres_freeport.json");
    expect(diff.added).toBe(3);
    expect(diff.removed).toBe(2);
    expect(diff.lines.some((l) => l.kind === "del" && l.text.includes('"Arrivals"'))).toBe(true);
    expect(diff.lines.some((l) => l.kind === "add" && l.text.includes('"Port Watch Arrivals"'))).toBe(true);
    expect(diff.lines[0]?.text).toContain("crates/tacsim/content/atlas/neighborhood.ceres_freeport.json");
  });

  it("gives a diff that git applies (B-396)", () => {
    const dir = fs.mkdtempSync(path.join(tmpdir(), "studio-diff-"));
    const rel = "crates/tacsim/content/minds/m.rhai";
    const file = path.join(dir, rel);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    const text = (lines: string[]) => lines.map((l) => `${l}\n`).join("");
    const base = Array.from({ length: 12 }, (_, i) => (i % 4 === 3 ? "" : `line ${i}`));
    const put = (from: string[], at: number, line: string) => from.map((l, i) => (i === at ? line : l));
    const cases: Array<[string, string[], string[]]> = [
      ["a line in the middle", base, put(base, 6, "other")],
      ["two places", base, put(put(base, 2, "other"), 9, "again")],
      ["the first line", base, put(base, 0, "other")],
      ["the last line", base, base.slice(0, -1)],
      ["a line more", base, [...base.slice(0, 8), "new", ...base.slice(8)]],
      ["a new file", [], base],
    ];
    try {
      for (const [name, before, after] of cases) {
        fs.rmSync(file, { force: true });
        if (before.length > 0) fs.writeFileSync(file, text(before));
        const patch = computeUnifiedDiff(text(before), text(after), "minds/m.rhai").lines;
        const input = text(patch.map((l) => l.text));
        execFileSync("git", ["-c", "core.autocrlf=false", "apply", "-"], { cwd: dir, input, stdio: "pipe" });
        expect(fs.readFileSync(file, "utf8"), name).toBe(text(after));
      }
    } finally {
      fs.rmSync(dir, { recursive: true, force: true });
    }
  });

  it("tracks multi-file edits, cascade packs, historical snapshots, and offline PR bundle", () => {
    const ws = new ContentWorkspace();
    ws.stageEdit(
      "tacsim.lane.ceres_phobos",
      "lane/ceres_phobos.json",
      { manifest: { version: 55 } },
      { manifest: { version: 56 } },
      55,
    );
    ws.setPreserveHistorical("tacsim.lane.ceres_phobos", true);
    ws.markChecked(
      "tacsim.lane.ceres_phobos",
      "lane/ceres_phobos.json",
      { manifest: { version: 56 } },
      "abcdef0123456789",
      [],
      [
        {
          id: "tacsim.relay.luna_ceres",
          repo_path: "relays/luna_ceres.json",
          version: 47,
          digest: "1111222233334444",
          pack: { manifest: { version: 47 } },
        },
      ],
    );

    expect(ws.count).toBe(2);
    const files = ws.buildPrFiles();
    expect(files.map((f) => f.path)).toEqual([
      "crates/tacsim/content/lane/ceres_phobos.json",
      "crates/tacsim/content/lane/ceres_phobos-v55.json",
      "crates/tacsim/content/relays/luna_ceres.json",
    ]);
    expect(ws.buildDigestPinSummary()).toContain("lane/ceres_phobos.json [SIGNED]");
    expect(ws.buildDigestPinSummary()).toContain("relays/luna_ceres.json [SIGNED]");

    const bundle = buildOfflinePrBundle(files, {
      author: "Mira",
      branchSlug: "Ceres Trade Update",
      title: "feat(content): adjust ceres market",
      body: "Updated via Content Studio.",
      baseBranch: "main",
    });
    expect(JSON.parse(bundle.bundleJson)).toMatchObject({ branch: "content-studio/ceres-trade-update", base_branch: "main" });
    expect(fullRepoPath("crates/mush-pixel/looks/dray.json")).toBe("crates/mush-pixel/looks/dray.json");
  });

  it("53a B-044 & B-045: the offline bundle goes to the program that holds it to the checkout", async () => {
    const ws = new ContentWorkspace();
    ws.stageEdit("tacsim.pack.dray", "units/dray.json", { label: "Dray" }, { label: "Dray Mk2" }, 1);
    ws.setPreserveHistorical("tacsim.pack.dray", true);
    const files = await buildPreflightPrFilesAsync(ws.list());
    const { bundleJson, applyScript } = buildOfflinePrBundle(files, {
      author: "Mira Okonkwo-Vance", branchSlug: "x", title: "x", body: "", baseBranch: "main",
    });
    // Each with what it was edited from, so the program can refuse a stale one.
    const bundled = JSON.parse(bundleJson) as { author: string; files: typeof files };
    expect(bundled.files).toEqual(files);
    expect(bundled.files[0]!.baseline_sha256).toMatch(/^[0-9a-f]{64}$/);
    expect(bundled.author).toBe("Mira Okonkwo-Vance");

    const lines = applyScript.split("\n");
    // Windows PowerShell 5.1 would write the answer as UTF-16.
    expect(lines[0]).toContain("Git Bash or another POSIX shell");
    expect(lines.at(-1)).toBe(`${CONTENT_PR_PROGRAM} push content-studio-pr-bundle.json . > content-studio-answer.json`);

    const [, crate] = /-p (\S+) --$/.exec(CONTENT_PR_PROGRAM) ?? [];
    const repoFile = (at: string): string => fs.readFileSync(new URL(`../../../../${at}`, import.meta.url), "utf8");
    expect(repoFile(`crates/${crate}/src/main.rs`)).toContain('"push" => Some(Step::Push)');
    expect(repoFile(`crates/${crate}/src/pull_request.rs`)).toContain(`"${SHIPPED_PINS_PATH}"`);
    expect(repoFile("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimContentPrCoordinator.cs")).toContain(
      `"${CONTENT_PR_PROGRAM}"`,
    );
  });

  it("53a B-225: says that a branch was pushed when no pull request was opened", () => {
    const res = {
      ok: true, dry_run: false, branch: "content-studio/dray-1a2b3c4d", base_branch: "main", base_sha: "abc",
      commit_sha: "deadbeef1234", files_changed: ["a", "b"], diff: "", diff_truncated: false,
      pushed: true, pr_url: null, pr_error: "there is no `gh` command", next_command: "gh pr create",
    };
    expect(describePrResult(res)).toBe(
      "Pushed 2 file(s) to branch content-studio/dray-1a2b3c4d, but no pull request was opened: there is no `gh` command",
    );
    expect(describePrResult({ ...res, pushed: false, pr_error: null })).toContain("Committed 2 file(s)");
    expect(describePrResult({ ...res, pr_url: "https://example.test/1", pr_error: null })).toContain("Opened PR");
  });

  it("Q-53-23: reads an answer of content-pr, and only one about the files of the workspace", () => {
    const files = [{ path: "crates/tacsim/content/units/dray.json", content: "{}\n" }];
    // `an_answer_says_which_files_it_is_about` in crates/mush-content-pr holds the program to this hash.
    const files_sha256 = "65d084186999d3a2e2f50a1fca0bcbe536434063ce0d935b56077178977ff01c";
    expect(contentPrFilesSha256(files)).toBe(files_sha256);
    const read = (body: object) => readContentPrAnswer(JSON.stringify({ files_sha256, ...body }), files);
    expect(read({ ok: true, branch: "content-studio/x", dry_run: true })).toMatchObject({ kind: "pr", data: { branch: "content-studio/x" } });
    expect(read({ ok: true, studio_branches: [], files: [] }).kind).toBe("preflight");
    const drifted = [{ path: files[0]!.path, status: "upstream_drift" }];
    expect(read({ error: "Refused.", files: drifted })).toEqual({ kind: "refused", error: "Refused.", files: drifted });
    expect(read({ error: "Refused.", files_sha256: "0" })).toMatchObject({ kind: "unreadable", error: expect.stringContaining("other files") });
    for (const text of ["", "null", "[]", "{}"]) expect(readContentPrAnswer(text, files).kind).toBe("unreadable");
  });

  it("serializes raw Rhai source (not JSON wrapper) for .rhai mind scripts in PR payloads and diffs", () => {
    const ws = new ContentWorkspace();
    const beforeDoc = {
      kind: "mind_script",
      repo_path: "minds/kirkwood_picket.rhai",
      sha256: "aaa",
      source: "fn think(s) {\n  trace(\"v1\");\n}",
    };
    const afterDoc = {
      kind: "mind_script",
      repo_path: "minds/kirkwood_picket.rhai",
      sha256: "bbb",
      source: "fn think(s) {\n  trace(\"v2\");\n}",
    };
    ws.stageEdit("minds/kirkwood_picket.rhai", "minds/kirkwood_picket.rhai", beforeDoc, afterDoc);

    const files = buildStagedPrFiles(ws.list());
    expect(files).toHaveLength(1);
    expect(files[0]!.path).toBe("crates/tacsim/content/minds/kirkwood_picket.rhai");
    expect(files[0]!.content).toBe('fn think(s) {\n  trace("v2");\n}\n');
    expect(files[0]!.content).not.toContain('"mind_script"');

    const diff = computeUnifiedDiff(
      formatStagedFileContent("minds/kirkwood_picket.rhai", beforeDoc),
      formatStagedFileContent("minds/kirkwood_picket.rhai", afterDoc),
      "minds/kirkwood_picket.rhai",
    );
    expect(diff.added).toBe(1);
    expect(diff.removed).toBe(1);
    expect(diff.lines.some((l) => l.kind === "add" && l.text.includes('trace("v2")'))).toBe(true);
  });

  it("normalizes Windows/leading-slash repo paths, trims snapshot imports, and keeps shell metacharacters out of the command", () => {
    expect(fullRepoPath("\\units\\dray.json")).toBe("crates/tacsim/content/units/dray.json");
    expect(fullRepoPath("/crates/mush-pixel/looks/dray.json")).toBe(
      "crates/mush-pixel/looks/dray.json",
    );

    const ws = new ContentWorkspace();
    const imported = ws.importSnapshotJson(
      JSON.stringify({
        schema: 1,
        files: [
          {
            id: "  tacsim.pack.dray  ",
            repoPath: "  units/dray.json  ",
            currentDoc: { manifest: { version: 2 } },
            latchedVersion: "bad",
          },
        ],
      }),
    );
    expect(imported).toEqual({ ok: true, count: 1 });
    expect(ws.get("tacsim.pack.dray")?.repoPath).toBe("units/dray.json");
    expect(ws.get("tacsim.pack.dray")?.latchedVersion).toBeNull();

    const bundle = buildOfflinePrBundle(
      [{ path: "crates/tacsim/content/units/dray.json", content: "{}\n" }],
      {
        author: "Mira",
        branchSlug: "markdown-safe",
        title: "feat(content): update `dray`'s\n$50 cost",
        body: "## Summary\n- Updated `crates/tacsim/content/units/dray.json` ($100) 'quote'",
        baseBranch: "main",
      },
    );
    // What the author typed is in the set alone, so no shell reads it.
    expect(bundle.applyScript).not.toContain("dray");
    expect(JSON.parse(bundle.bundleJson).title).toContain("`dray`'s\n$50 cost");
  });

  it("B-69: preserves author staged edits and baselines when an upstream check cascades to a dependent pack", () => {
    const ws = new ContentWorkspace();
    const laneBase = { manifest: { id: "tacsim.lane.ceres_phobos", version: 55, requires: [] }, entries: {} };
    const laneEdit = { manifest: { id: "tacsim.lane.ceres_phobos", version: 56, requires: [] }, entries: {} };
    const relayBase = {
      manifest: {
        id: "tacsim.relay.luna_ceres",
        version: 46,
        requires: [{ id: "tacsim.lane.ceres_phobos", version: 55 }],
      },
      entries: { relay_note: "shipped" },
    };
    const relayAuthorEdit = {
      manifest: {
        id: "tacsim.relay.luna_ceres",
        version: 46,
        requires: [{ id: "tacsim.lane.ceres_phobos", version: 55 }],
      },
      entries: { relay_note: "author custom edit" },
    };

    ws.stageEdit("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", laneBase, laneEdit, 55);
    ws.stageEdit("tacsim.relay.luna_ceres", "relays/luna_ceres.json", relayBase, relayAuthorEdit, 46);

    ws.markChecked("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", laneEdit, "aaaa", [], [
      {
        id: "tacsim.relay.luna_ceres",
        repo_path: "relays/luna_ceres.json",
        version: 47,
        digest: "bbbb",
        pack: {
          manifest: {
            id: "tacsim.relay.luna_ceres",
            version: 47,
            requires: [{ id: "tacsim.lane.ceres_phobos", version: 56 }],
          },
          entries: { relay_note: "shipped" },
        },
        baseline: relayBase,
      },
      {
        id: "tacsim.cast.unstaged_dep",
        repo_path: "cast/unstaged_dep.json",
        version: 2,
        digest: "cccc",
        pack: { manifest: { id: "tacsim.cast.unstaged_dep", version: 2 }, entries: {} },
        baseline: { manifest: { id: "tacsim.cast.unstaged_dep", version: 1 }, entries: {} },
      },
    ]);

    const relay = ws.get("tacsim.relay.luna_ceres")!;
    expect((relay.currentDoc as { entries: { relay_note: string } }).entries.relay_note).toBe("author custom edit");
    const relayManifest = (relay.currentDoc as { manifest: { version: number; requires: Array<{ id: string; version: number }> } }).manifest;
    expect(relayManifest.version).toBe(47);
    expect(relayManifest.requires[0]?.version).toBe(56);
    expect(relay.baselineDoc).toEqual(relayBase);
    expect(relay.checked).toBe(false);
    expect(relay.cascade).toBe(false);

    // Pure unstaged cascade pack keeps server-supplied shipped baseline for preflight drift detection
    const unstaged = ws.get("tacsim.cast.unstaged_dep")!;
    expect(unstaged.cascade).toBe(true);
    expect(unstaged.baselineDoc).toEqual({ manifest: { id: "tacsim.cast.unstaged_dep", version: 1 }, entries: {} });
  });

  it("B-113 & B-147: sends baseline_sha256 in async preflight and round-trips Unity snapshots with baselinePrettyJson", async () => {
    const ws = new ContentWorkspace();
    const base = { b: 2, a: 1 };
    const next = { b: 3, a: 1 };
    ws.stageEdit("tacsim.pack.test", "units/test.json", base, next);

    const pfFiles = await buildPreflightPrFilesAsync(ws.list());
    expect(pfFiles).toHaveLength(1);
    const expectedSha = await computeSha256Hex(formatBaselineForHash("units/test.json", base));
    if (expectedSha) {
      expect(pfFiles[0]!.baseline_sha256).toBe(expectedSha);
      expect(pfFiles[0]!.baseline_content).toBeUndefined();
    }

    // Unity legacy snapshot with baselinePrettyJson restores baselineDoc losslessly on Web
    const unitySnap = JSON.stringify({
      schema: 1,
      kind: "rustmush_content_workspace_snapshot",
      files: [
        {
          id: "tacsim.pack.dray",
          repoPath: "units/dray.json",
          baselinePrettyJson: '{\n  "label": "Dray"\n}',
          currentDoc: { label: "Dray Mk2" },
          checked: true,
          digest: "deadbeef",
          cascade: false,
          latchedVersion: 3,
          preserveHistorical: true,
        },
      ],
    });
    const ws2 = new ContentWorkspace();
    expect(ws2.importSnapshotJson(unitySnap)).toEqual({ ok: true, count: 1 });
    expect(ws2.get("tacsim.pack.dray")?.baselineDoc).toEqual({ label: "Dray" });
    expect(ws2.get("tacsim.pack.dray")?.preserveHistorical).toBe(true);
  });

  it("B-044: hashes a baseline as the server does, whatever its keys and numbers", async () => {
    // `content_pr_takes_a_client_hash_of_whole_number_floats` in crates/mush-content-pr/tests holds the
    // program to this same document and hash.
    const doc = JSON.parse('{ "b": [10.0, -0.5, 0.0, 12, 0.000063129, -1.5e-7, 2e22], "a": { "9": 1.25, "10": "caf\u00e9" } }');
    const text = formatBaselineForHash("units/dray.json", doc);
    expect(text).toBe('{"a":{"10":"caf\u00e9","9":1.25},"b":[10,-0.5,0,12,0.000063129,-1.5e-7,2e+22]}');
    expect(await computeSha256Hex(text)).toBe(
      "deb4a117b88c55182e3feea84bee06212918918f5b3355ce2b0a1c89a74490d2",
    );
  });

  it("B-046: restores every workspace it exports, past the pull request's 32-file limit", () => {
    const ws = new ContentWorkspace();
    for (let i = 0; i < 40; i++) {
      ws.stageEdit(`tacsim.pack.p${i}`, `units/p${i}.json`, { n: i }, { n: i + 1 });
    }
    const restored = new ContentWorkspace();
    expect(restored.importSnapshotJson(ws.exportSnapshotJson())).toEqual({ ok: true, count: 40 });
    expect(restored.list()).toEqual(ws.list());
    // The limit still holds where it belongs.
    expect(verifyPrFilePayloads(restored.buildPrFiles()).readyToSubmit).toBe(false);
  });

  const packDoc = (id: string, version: number, requires: Array<[string, number]>, note = ""): JsonValue => ({
    manifest: {
      id,
      version,
      requires: requires.map(([req, v]) => ({ id: req, version: v })),
      digest: "0".repeat(64),
    },
    entries: { note },
  });
  const cascadeEntry = (pack: JsonValue, baseline: JsonValue, digest: string): JsonValue => {
    const id = (pack as { manifest: { id: string } }).manifest.id;
    return { id, repo_path: `cast/${id}.json`, version: 2, digest, pack, baseline };
  };
  const manifestIn = (ws: ContentWorkspace, id: string) =>
    (ws.get(id)!.currentDoc as { manifest: { version: number; requires: Array<{ id: string; version: number }> } })
      .manifest;

  it("B-047: keeps the pins that an earlier cascade raised when a second pack is checked", () => {
    const ws = new ContentWorkspace();
    const dep = packDoc("dep", 1, [["left", 1], ["right", 1]]);
    ws.stageEdit("left", "atlas/left.json", packDoc("left", 1, []), packDoc("left", 2, []));
    ws.stageEdit("right", "atlas/right.json", packDoc("right", 1, []), packDoc("right", 2, []));
    ws.markChecked("left", "atlas/left.json", packDoc("left", 2, []), "l", [], [
      cascadeEntry(packDoc("dep", 2, [["left", 2], ["right", 1]]), dep, "d1"),
    ]);
    // The server knows only the shipped text, so its second answer still has the old `left` pin.
    ws.markChecked("right", "atlas/right.json", packDoc("right", 2, []), "r", [], [
      cascadeEntry(packDoc("dep", 2, [["left", 1], ["right", 2]]), dep, "d2"),
    ]);
    expect(manifestIn(ws, "dep").requires).toEqual([
      { id: "left", version: 2 },
      { id: "right", version: 2 },
    ]);
    expect(manifestIn(ws, "dep").version).toBe(2);
    // No server has signed this text yet, so it must not look signed.
    expect(ws.get("dep")!.checked).toBe(false);
    // The check that follows signs it, and a repeat of an answer then changes nothing.
    ws.markChecked("dep", "cast/dep.json", ws.get("dep")!.currentDoc, "d3", [], []);
    ws.markChecked("left", "atlas/left.json", packDoc("left", 2, []), "l", [], [
      cascadeEntry(packDoc("dep", 2, [["left", 2], ["right", 1]]), dep, "d1"),
    ]);
    expect(ws.get("dep")).toMatchObject({ checked: true, digest: "d3" });
  });

  it("B-047: carries a raised version on to the staged packs that pin it", () => {
    const ws = new ContentWorkspace();
    const mid = packDoc("mid", 1, [["root", 1]]);
    const top = packDoc("top", 5, [["mid", 1]]);
    ws.stageEdit("root", "atlas/root.json", packDoc("root", 1, []), packDoc("root", 2, []));
    ws.stageEdit("top", "cast/top.json", top, packDoc("top", 5, [["mid", 1]], "author's text"));
    ws.markChecked("root", "atlas/root.json", packDoc("root", 2, []), "r", [], [
      cascadeEntry(packDoc("mid", 2, [["root", 2]]), mid, "m"),
    ]);
    expect(ws.get("mid")!.checked).toBe(true);
    expect(manifestIn(ws, "top")).toMatchObject({ version: 6, requires: [{ id: "mid", version: 2 }] });
    expect((ws.get("top")!.currentDoc as { entries: { note: string } }).entries.note).toBe("author's text");
    expect(ws.get("top")!.checked).toBe(false);
  });

  it("B-047: does not bring back a requirement that the author took out of a staged dependent", () => {
    const ws = new ContentWorkspace();
    const dep = packDoc("dep", 1, [["left", 1], ["right", 1]]);
    ws.stageEdit("dep", "cast/dep.json", dep, packDoc("dep", 2, [["right", 1]], "left is gone"));
    ws.stageEdit("left", "atlas/left.json", packDoc("left", 1, []), packDoc("left", 2, []));
    const before = JSON.stringify(ws.get("dep")!.currentDoc);
    ws.markChecked("left", "atlas/left.json", packDoc("left", 2, []), "l", [], [
      cascadeEntry(packDoc("dep", 2, [["left", 2], ["right", 1]]), dep, "d1"),
    ]);
    expect(JSON.stringify(ws.get("dep")!.currentDoc)).toBe(before);
  });

  it("releases the pins that a check raised when the checked pack leaves", () => {
    const ws = new ContentWorkspace();
    const follower = packDoc("follower", 1, [["root", 2]]);
    const edited = packDoc("edited", 5, [["root", 2]]);
    ws.stageEdit("root", "atlas/root.json", packDoc("root", 2, []), packDoc("root", 3, []));
    ws.stageEdit("edited", "cast/edited.json", edited, packDoc("edited", 5, [["root", 2]], "author's text"));
    ws.markChecked("root", "atlas/root.json", packDoc("root", 3, []), "r", [], [
      cascadeEntry(packDoc("follower", 2, [["root", 3]]), follower, "f"),
      cascadeEntry(packDoc("edited", 6, [["root", 3]]), edited, "e"),
    ]);
    ws.markChecked("edited", "cast/edited.json", ws.get("edited")!.currentDoc, "e2", [], []);
    expect(ws.list().map((f) => f.checked)).toEqual([true, true, true]);

    ws.revert("root");
    expect(ws.list().map((f) => f.id)).toEqual(["edited"]);
    expect(manifestIn(ws, "edited").requires).toEqual([{ id: "root", version: 2 }]);
    expect(ws.get("edited")!.checked).toBe(false);
    expect((ws.get("edited")!.currentDoc as { entries: { note: string } }).entries.note).toBe("author's text");
  });

  it("R1-09-07: takes the digest out of each pin whose version it writes", () => {
    const old = "a".repeat(64);
    const withDigests = (id: string, version: number, requires: Array<[string, number]>): JsonValue => {
      const doc = packDoc(id, version, requires) as { manifest: { requires: object[] } };
      doc.manifest.requires = doc.manifest.requires.map((pin) => ({ ...pin, digest: old }));
      return doc as unknown as JsonValue;
    };
    const ws = new ContentWorkspace();
    ws.stageEdit("root", "atlas/root.json", packDoc("root", 1, []), packDoc("root", 2, []));
    ws.stageEdit("mid", "cast/mid.json", withDigests("mid", 1, [["root", 1], ["other", 1]]), withDigests("mid", 2, [["root", 1], ["other", 1]]));
    ws.stageEdit("top", "cast/top.json", withDigests("top", 1, [["mid", 1]]), withDigests("top", 2, [["mid", 1]]));
    // The answer raises `mid`, and `top` must follow it.
    ws.markChecked("root", "atlas/root.json", packDoc("root", 2, []), "r", [], [
      cascadeEntry(packDoc("mid", 2, [["root", 2], ["other", 1]]), withDigests("mid", 1, [["root", 1], ["other", 1]]), "m"),
    ]);
    // A pin that stays keeps its digest.
    expect(manifestIn(ws, "mid").requires).toEqual([{ id: "root", version: 2 }, { id: "other", version: 1, digest: old }]);
    expect(manifestIn(ws, "top").requires).toEqual([{ id: "mid", version: 2 }]);

    ws.stageEdit("mid", "cast/mid.json", packDoc("mid", 1, []), withDigests("mid", 2, [["root", 2]]));
    ws.revert("root");
    expect(manifestIn(ws, "mid").requires).toEqual([{ id: "root", version: 1 }]);

    ws.stageEdit("mid", "cast/mid.json", packDoc("mid", 1, []), withDigests("mid", 2, [["root", 1]]));
    const held = [{ id: "root", repo_path: "atlas/root.json", version: 3 }];
    const prepared = prepareWorkspaceForPr([ws.get("mid")!], held as unknown as PackSummary[]);
    const synced = syncStagedRequiresVersions([ws.get("mid")!], held);
    for (const { nextDoc } of [...prepared.updatedDocs, ...synced.updates]) {
      expect((nextDoc as { manifest: object }).manifest).toMatchObject({ requires: [{ id: "root", version: 3 }] });
      expect(JSON.stringify(nextDoc)).not.toContain(old);
    }
    expect([prepared.updatedDocs.length, synced.updates.length]).toEqual([1, 1]);
  });

  it("B-044: names a kept copy after the text in it, and raises above the live version", () => {
    const ws = new ContentWorkspace();
    // Version 5 is in the repository, and version 6 was published live and never merged.
    ws.stageEdit("dep", "cast/dep.json", packDoc("dep", 5, [["left", 1]]), packDoc("dep", 6, [["left", 1]]), 6);
    ws.setPreserveHistorical("dep", true);
    expect(ws.buildPrFiles().map((f) => f.path)).toEqual([
      "crates/tacsim/content/cast/dep.json",
      "crates/tacsim/content/cast/dep-v5.json",
    ]);
    ws.stageEdit("left", "atlas/left.json", packDoc("left", 1, []), packDoc("left", 2, []));
    ws.markChecked("left", "atlas/left.json", packDoc("left", 2, []), "l", [], []);
    expect(manifestIn(ws, "dep")).toMatchObject({ version: 7, requires: [{ id: "left", version: 2 }] });
  });

  it("B-046: merges what another window saved, pack by pack", () => {
    const start = new ContentWorkspace();
    for (const id of ["mine", "theirs", "both", "dropped"]) start.stageEdit(id, `cast/${id}.json`, null, { n: 0 });
    const last = start.exportSnapshotJson();
    const [here, there] = [new ContentWorkspace(), new ContentWorkspace()];
    here.importSnapshotJson(last);
    there.importSnapshotJson(last);
    here.stageEdit("mine", "cast/mine.json", null, { n: 1 });
    here.stageEdit("both", "cast/both.json", null, { n: 1 });
    there.stageEdit("theirs", "cast/theirs.json", null, { n: 2 });
    there.stageEdit("both", "cast/both.json", null, { n: 2 });
    there.stageEdit("added", "cast/added.json", null, { n: 2 });
    there.setRawDraft("typed", "{ half");
    there.revert("dropped");
    const sent = here.revisionOf("theirs");

    const merged = here.mergeSaved(last, there.exportSnapshotJson())!;
    expect(merged.taken.sort()).toEqual(["added", "dropped", "theirs", "typed"]);
    const docs = Object.fromEntries(here.list().map((f) => [f.id, (f.currentDoc as { n: number }).n]));
    expect(docs).toEqual({ mine: 1, theirs: 2, both: 1, added: 2 });
    expect(here.rawDraftOf("typed")).toBe("{ half");
    expect(merged.aside.list().map((f) => [f.id, f.currentDoc])).toEqual([["both", { n: 2 }]]);
    // A check of the old text that is still on its way must not sign the text taken over.
    expect(here.revisionOf("theirs")).not.toBe(sent);
    expect(here.mergeSaved(last, "{ not a snapshot")).toBeNull();
  });

  it("B-046: takes neither the text nor the half-typed raw text of a pack that this window changed", () => {
    const base = new ContentWorkspace();
    base.stageEdit("a", "cast/a.json", null, { n: 0 });
    const last = base.exportSnapshotJson();
    const [edited, typed] = [new ContentWorkspace(), new ContentWorkspace()];
    for (const ws of [edited, typed]) ws.importSnapshotJson(last);
    edited.stageEdit("a", "cast/a.json", null, { n: 1 });
    typed.setRawDraft("a", "{ half");

    // The half-typed text would undo the edit once it parses, so each window keeps its own.
    const intoEdited = edited.mergeSaved(last, typed.exportSnapshotJson())!;
    expect(edited.rawDraftOf("a")).toBeUndefined();
    expect(intoEdited.aside.rawDraftOf("a")).toBe("{ half");
    const intoTyped = typed.mergeSaved(last, edited.exportSnapshotJson())!;
    expect(typed.get("a")!.currentDoc).toEqual({ n: 0 });
    expect(intoTyped.aside.get("a")!.currentDoc).toEqual({ n: 1 });
  });

  it("B-044: compares a staged file with what the base branch holds now, and keeps the author's text", () => {
    const ws = new ContentWorkspace();
    ws.stageEdit("a", "units/a.json", { n: 0 }, { n: 2 });
    ws.stageEdit("mind", "minds/m.rhai", { kind: "mind_script", source: "old" }, { kind: "mind_script", source: "new" });
    expect(ws.rebase("crates/tacsim/content/units/a.json", '{"n": 1}')).toBe("a");
    expect(ws.get("a")).toMatchObject({ baselineDoc: { n: 1 }, currentDoc: { n: 2 } });
    expect(ws.rebase(fullRepoPath("minds/m.rhai"), "merged")).toBe("mind");
    expect(ws.get("mind")).toMatchObject({ baselineDoc: { source: "merged" }, currentDoc: { source: "new" } });
    // The base branch has no such file any more, so the author's is a new one.
    expect(ws.rebase("crates/tacsim/content/units/a.json", null)).toBe("a");
    expect(ws.get("a")!.baselineDoc).toBeNull();
    expect(ws.rebase("crates/tacsim/content/units/a-v1.json", "{}")).toBeNull();
    expect(ws.rebase("crates/tacsim/content/units/a.json", "{ broken")).toBeNull();
  });

  it("B-048: drops a check's answer when the pack was edited after the check was sent", () => {
    const ws = new ContentWorkspace();
    ws.stageEdit("a", "units/a.json", { n: 0 }, { n: 1 });
    const sent = ws.revisionOf("a");
    ws.stageEdit("a", "units/a.json", { n: 0 }, { n: 2 });
    expect(ws.markChecked("a", "units/a.json", { n: 1 }, "old", [], [], sent)).toBe(false);
    expect(ws.get("a")).toMatchObject({ currentDoc: { n: 2 }, checked: false, digest: null });

    // A revert and a new edit do not bring an old count back.
    const again = ws.revisionOf("a");
    ws.revert("a");
    ws.stageEdit("a", "units/a.json", { n: 0 }, { n: 3 });
    expect(ws.markChecked("a", "units/a.json", { n: 2 }, "old", [], [], again)).toBe(false);
    expect(ws.markChecked("a", "units/a.json", { n: 3 }, "new", [], [], ws.revisionOf("a"))).toBe(true);
    expect(ws.get("a")).toMatchObject({ currentDoc: { n: 3 }, checked: true, digest: "new" });
  });

  it("keeps the file name of a design, which the server's guess would take from a shipped unit (B-163)", () => {
    const ws = new ContentWorkspace();
    const doc = { manifest: { id: "x", version: 1 }, entries: {} };
    for (const [id, repoPath] of [
      ["tacsim.pack.design.heavy_mk1", "units/design_heavy_mk1.json"],
      ["tacsim.pack.gate", "units/gate_new.json"],
    ] as const) {
      ws.stageEdit(id, repoPath, null, doc);
      ws.markChecked(id, `units/${id.split(".").pop()}.json`, doc, "d", [], []);
    }
    expect(ws.list().map((f) => f.repoPath)).toEqual(["units/design_heavy_mk1.json", "units/gate.json"]);
  });

  it("takes the signature away when a publish raised the version", () => {
    const ws = new ContentWorkspace();
    const doc = (version: number, digest: string): JsonValue => ({ manifest: { id: "a", version, digest }, entries: {} });
    ws.stageEdit("a", "atlas/a.json", doc(4, "0"), doc(4, "0"));
    ws.markChecked("a", "atlas/a.json", doc(4, "4"), "four", [], [], ws.revisionOf("a"));
    // The text that was checked is the text that is live.
    expect(ws.markPublished("a", doc(4, "4"), ws.revisionOf("a"))).toBe(true);
    expect(ws.get("a")).toMatchObject({ checked: true, digest: "four" });
    // The packs that pin version 4 must follow, and only a new check names them.
    expect(ws.markPublished("a", doc(5, "5"), ws.revisionOf("a"))).toBe(true);
    expect(ws.get("a")).toMatchObject({ currentDoc: doc(5, "5"), checked: false, digest: null });
  });

  it("verifies PR file payloads, detects security/syntax violations, sanitizes idempotently, and verifies offline PR bundles (PR 240)", () => {
    const signedDoc = JSON.stringify(
      { manifest: { id: "tacsim.pack.test", version: 1, digest: "a".repeat(64) }, entries: {} },
      null,
      2,
    ) + "\n";

    const unsafe = verifyPrFilePayloads([
      { path: "crates/tacsim/content/../evil.json", content: "{}\n" },
      { path: "outside/hack.json", content: "{}\n" },
      { path: "crates/tacsim/content/units/bad.json", content: "{ not json\n" },
    ]);
    expect(unsafe.readyToSubmit).toBe(false);
    expect(unsafe.findings.map((f) => f.code)).toEqual([
      "PATH_TRAVERSAL_OR_UNSAFE",
      "PATH_OUTSIDE_ALLOWLIST",
      "INVALID_JSON_SYNTAX",
    ]);

    const san1 = sanitizePrFilePayloads([
      { path: "/crates\\tacsim\\content\\minds\\a.rhai", content: "let x = 1;\r\n" },
      { path: "crates/tacsim/content/minds/a.rhai", content: "let x = 2;\r\nreturn x;" },
    ]);
    expect(san1.changed).toBe(true);
    expect(san1.files).toHaveLength(1);
    expect(san1.files[0]?.path).toBe("crates/tacsim/content/minds/a.rhai");
    expect(san1.afterReport.score).toBe(100);
    expect(sanitizePrFilePayloads(san1.files).changed).toBe(false);

    const bundle = buildOfflinePrBundle(
      [{ path: "crates/tacsim/content/units/test.json", content: signedDoc }],
      { author: "Mira", branchSlug: "test-edit", title: "Test", body: "Body", baseBranch: "main" },
    );
    const verified = parseAndVerifyOfflinePrBundle(bundle.bundleJson);
    expect(verified.ok).toBe(true);
    expect(verified.verification.score).toBe(100);
    expect(verified.verification.bundleFingerprintHex).toMatch(/^[0-9a-f]{8}$/);
  });
});
