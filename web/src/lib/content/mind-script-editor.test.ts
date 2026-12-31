import { describe, expect, it } from "vitest";
import {
  analyzeMindScript,
  auditMindCallGraph,
  buildMindStarterTemplate,
  pruneDeadMindFunctions,
} from "./mind-script-editor";

describe("mind-script-editor", () => {
  it("analyzes Rhai mind scripts for think entry, host APIs, trace tags, and Class I/II/III op headroom", () => {
    const src = buildMindStarterTemplate("escort");
    const analysis = analyzeMindScript(src);
    expect(analysis.hasThinkFn).toBe(true);
    expect(analysis.apiCalls).toContain("lock");
    expect(analysis.apiCalls).toContain("fire");
    expect(analysis.apiCalls).toContain("space_mount");
    expect(analysis.traceTags).toContain("escort_engage");
    expect(analysis.recommendedClass).toBe("I");
    expect(analysis.warnings).toEqual([]);
  });

  it("flags a host call with the wrong number of arguments, which the engine cannot find", () => {
    const res = analyzeMindScript(
      [
        "fn think(v, c) {",
        "    let foe = best_hostile(v);",
        "    fall_back_to_waypoint();",
        "    goto([1, 2]);",
        "    trace(\"a, b\");",
        "    lock(clamp(1, (2 + 3), 4));",
        "}",
      ].join("\n"),
    );
    expect(res.unknownCalls).toEqual([
      "best_hostile with 1 argument(s), it takes 9",
      "fall_back_to_waypoint with 0 argument(s), it takes 4",
    ]);
    expect(res.warnings).toHaveLength(1);
  });

  it("flags missing think function and unbounded loops", () => {
    const bad = "loop { let x = 1; }";
    const analysis = analyzeMindScript(bad);
    expect(analysis.hasThinkFn).toBe(false);
    expect(analysis.warnings.some((w) => w.includes("think"))).toBe(true);
    expect(analysis.warnings.some((w) => w.includes("loop"))).toBe(true);
  });

  it("extracts functions, memory keys, card params, and expanded ground/space APIs while ignoring comments", () => {
    const houseScript = [
      "// Mentions sleep(10) and eval(\"x\") only in comments",
      "fn march(view, goal) {",
      "    this.goal = goal;",
      "    this.blocked = false;",
      "    goto(goal);",
      "}",
      "fn think(view, card) {",
      "    if view.power != \"online\" { startup(); return; }",
      "    let r = ranges(view, card.get(\"band_permille\"), true);",
      "    let min_hp = card.withdraw_permille;",
      "    if health_permille(view) < min_hp { this.march(view, entry_cell(view)); return; }",
      "    arm(1, 2, card.get(\"fire_min_permille\"), 15, 0, 0, 400);",
      "}",
    ].join("\n");

    const analysis = analyzeMindScript(houseScript);
    expect(analysis.functions).toEqual(["march", "think"]);
    expect(analysis.memoryKeys).toEqual(["goal", "blocked"]);
    expect(analysis.cardParams).toEqual([
      "band_permille",
      "fire_min_permille",
      "withdraw_permille",
    ]);
    expect(analysis.apiCalls).toContain("goto");
    expect(analysis.apiCalls).toContain("startup");
    expect(analysis.apiCalls).toContain("ranges");
    expect(analysis.apiCalls).toContain("health_permille");
    expect(analysis.apiCalls).toContain("arm");
    expect(analysis.forbiddenSymbols).toEqual([]);
    expect(analysis.warnings).toEqual([]);
  });

  it("enforces D-UM-25/30 sandbox guardrails (forbidden symbols, >32 functions, >24-char memory keys)", () => {
    const fns = Array.from({ length: 33 }, (_, i) => `fn helper_${i}() { hold(); }`).join("\n");
    const badSandbox = [
      "import \"evil\" as e;",
      fns,
      "fn think(v, c) {",
      "    this.super_excessively_long_memory_key_name = 1;",
      "    sleep(100);",
      "    eval(\"1 + 1\");",
      "    hold();",
      "}",
    ].join("\n");

    const analysis = analyzeMindScript(badSandbox);
    expect(analysis.forbiddenSymbols).toContain("sleep");
    expect(analysis.forbiddenSymbols).toContain("eval");
    expect(analysis.forbiddenSymbols).toContain("import");
    expect(analysis.functions.length).toBe(34);
    expect(analysis.warnings.some((w) => w.includes("Sandbox-disabled"))).toBe(true);
    expect(analysis.warnings.some((w) => w.includes("32"))).toBe(true);
    expect(analysis.warnings.some((w) => w.includes("24 chars"))).toBe(true);
  });

  it("strips block comments, detects unclosed block comments, bracket memory/card ops, and Class I memory caps", () => {
    const withBlockComments = [
      "/* Multi-line block comment with sleep(5) and eval(\"bad\")",
      "   and fn phantom() {} that must be ignored */",
      "fn think(view, card) {",
      "    this[\"stance_key\"] = 1;",
      "    let lim = card[\"band_m\"];",
      "    let t = terrain_at([4, 5]);",
      "    let c = clamp(lim, 10, 500);",
      "    if t != () && c > 0 { hold(); }",
      "}",
    ].join("\n");

    const clean = analyzeMindScript(withBlockComments);
    expect(clean.functions).toEqual(["think"]);
    expect(clean.forbiddenSymbols).toEqual([]);
    expect(clean.memoryKeys).toContain("stance_key");
    expect(clean.cardParams).toContain("band_m");
    expect(clean.apiCalls).toContain("terrain_at");
    expect(clean.apiCalls).toContain("clamp");
    expect(clean.warnings).toEqual([]);

    const unclosed = analyzeMindScript("fn think(v, c) { hold(); } /* unclosed");
    expect(unclosed.warnings.some((w) => w.includes("Unclosed /*"))).toBe(true);

    // 35 memory keys exceeds Class I cap (32) so Class I fit must be false while Class II fits
    const manyKeys = Array.from({ length: 35 }, (_, i) => `    this.k_${i} = ${i};`).join("\n");
    const classII = analyzeMindScript(`fn think(v, c) {\n${manyKeys}\n    hold();\n}`);
    expect(classII.coreFits[0]?.fits).toBe(false);
    expect(classII.coreFits[1]?.fits).toBe(true);
    expect(classII.recommendedClass).toBe("II");
  });

  it("ignores equality checks on this.* and ignores keywords/forbidden symbols inside string literals", () => {
    const src = [
      "fn think(v, c) {",
      "    if this.mode == \"patrol\" && this[\"stance\"] == \"hold\" {",
      "        trace(\"fn fake() eval() sleep() for if loop { lock() }\");",
      "        hold();",
      "    }",
      "}",
    ].join("\n");
    const analysis = analyzeMindScript(src);
    expect(analysis.functions).toEqual(["think"]);
    expect(analysis.memoryKeys).toEqual([]);
    expect(analysis.forbiddenSymbols).toEqual([]);
    expect(analysis.loopCount).toBe(0);
    expect(analysis.branchCount).toBe(1);
    expect(analysis.apiCalls).toEqual(["hold", "trace"]);
    expect(analysis.traceTags).toEqual(["fn fake() eval() sleep() for if loop { lock() }"]);
    expect(analysis.warnings).toEqual([]);
  });

  it("audits call-graph reachability, dead functions, memory hygiene, recursion, and prunes dead helpers", () => {
    const dirtySrc = [
      "fn helper_live(v) {",
      "    return contact(v, 1);",
      "}",
      "",
      "fn dead_legacy_scan(v) {",
      "    let x = range_to(v, 0);",
      "    return x;",
      "}",
      "",
      "fn dead_helper_chain(v) {",
      "    return dead_legacy_scan(v);",
      "}",
      "",
      "fn think(v, c) {",
      "    this.last_target = 1;",
      "    let prev = this.last_target;",
      "    this.unused_debug = 42;",
      "    let ghost = this.never_set;",
      "    let foe = this.helper_live(v);",
      "    if foe != () && prev > 0 && ghost == () {",
      "        lock(foe.id);",
      "        fire(0, 1);",
      "    }",
      "    trace(\"ok\");",
      "}",
    ].join("\n");

    const before = auditMindCallGraph(dirtySrc);
    const pruned = pruneDeadMindFunctions(dirtySrc);
    const after = auditMindCallGraph(pruned.source);
    const second = pruneDeadMindFunctions(pruned.source);

    const recSrc = [
      "fn ping(n) { return pong(n); }",
      "fn pong(n) { return ping(n); }",
      "fn think(v, c) { ping(1); hold(); }",
    ].join("\n");
    const recAudit = auditMindCallGraph(recSrc);

    expect(before.deadFunctions).toEqual(["dead_legacy_scan", "dead_helper_chain"]);
    expect(before.reachableFunctions).toEqual(["think", "helper_live"]);
    expect(before.writeOnlyMemoryKeys).toEqual(["unused_debug"]);
    expect(before.uninitializedMemoryReads).toEqual(["never_set"]);
    expect(after.deadFunctions).toEqual([]);
    expect(second.prunedFunctions).toEqual([]);
    expect(recAudit.hasRecursion).toBe(true);
    expect(before.qualityScore).toBe(66);
    expect(pruned.bytesSaved).toBe(131);
    expect(after.qualityScore).toBe(86);
    expect(recAudit.maxCallDepth).toBe(2);
  });
});
