import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addRaiderWaveFromPreset,
  analyzeEncounterSuiteReadiness,
  analyzePicketCast,
  analyzeProvingScenarios,
  analyzeRaiderCampaignCurve,
  analyzeRaidersDoc,
  auditEncounterCatalogMatrix,
  auditPicketCast,
  auditProvingScenarios,
  auditRaidersEncounter,
  detectEncounterSuiteKind,
  doctrineSourcesOf,
  duplicateRaiderParty,
  healEncounterSuite,
  mutateRaiderUnits,
  mutateScenarioSpawn,
  updatePicketActor,
  updateRaiderParty,
} from "./encounter-studio";
import { sha256HexUtf8 } from "./mind-envelope-studio";
import { detectComponentDocShape } from "./catalog-editor";

function shipped(rel: string): JsonValue {
  const full = path.resolve(process.cwd(), "../crates/tacsim/content", rel);
  return JSON.parse(readFileSync(full, "utf8")) as JsonValue;
}

/** `doc` with `value` put at a path of keys. */
function put(doc: JsonValue, at: Array<string | number>, value: JsonValue): JsonValue {
  const next = structuredClone(doc);
  let node = next as Record<string | number, JsonValue>;
  for (const key of at.slice(0, -1)) node = node[key] as Record<string | number, JsonValue>;
  node[at[at.length - 1]!] = value;
  return next;
}

const codes = (rep: { findings: Array<{ code: string }> }) => rep.findings.map((f) => f.code);

describe("encounter-studio (raiders, proving scenarios, picket cast)", () => {
  it("analyzes and mutates frontier raiders with ramp Chebyshev reach checks", () => {
    const doc = {
      schema: 5,
      brief: "Test raiders",
      raiders: [
        {
          id: "tacsim.raider.ahuna_skulks",
          label: "Skulk raiders",
          leader: "Varga Teodor",
          organization: "Skulk Syndicate",
          resolve_permille: 400,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", name: "Skulk Barge", cell: [28, -2], heading_mdeg: 90000, ramp: [31, -2] },
          units: [{ unit: "tacsim.unit.line_tank", name: "Skulk One", heading_mdeg: 90000 }],
          director: { presence_flights: 3, ore_kg: 1000, cooldown_ic_s: 43200, threat: 2 },
        },
      ],
    };
    expect(detectComponentDocShape(doc)).toBe("raiders_table");
    const rep = analyzeRaidersDoc(doc);
    expect(rep.parties[0]!.rampChebyshevDist).toBe(3);
    expect(rep.parties[0]!.rampValid).toBe(true);

    const badRamp = updateRaiderParty(doc, 0, { rampCell: [40, -2] });
    expect(analyzeRaidersDoc(badRamp).parties[0]!.rampValid).toBe(false);

    const added = mutateRaiderUnits(doc, 0, { type: "add", unit: "tacsim.unit.scout_mk1", name: "Skulk Two" });
    expect(analyzeRaidersDoc(added).parties[0]!.units.length).toBe(2);
  });

  it("analyzes proving scenarios engagement distance and spawn symmetry", () => {
    const doc = {
      format: 1,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: [
        { name: "duel", mode: "skirmish", red: [[100, 97]], blue: [[150, 97]] },
      ],
    };
    expect(detectComponentDocShape(doc)).toBe("proving_scenarios");
    const rep = analyzeProvingScenarios(doc);
    expect(rep.scenarios[0]!.engagementDistanceM).toBe(500);
    expect(rep.scenarios[0]!.symmetryDelta).toBe(0);

    const uneven = mutateScenarioSpawn(doc, 0, "red", { type: "add", cell: [101, 97] });
    const rep2 = analyzeProvingScenarios(uneven);
    expect(rep2.scenarios[0]!.red.length).toBe(2);
    // Flags both asymmetric counts AND non-6 deployment count per side (B-127)
    expect(rep2.warnings.length).toBe(2);
  });

  it("analyzes space picket cast orbital closest approach and validates 64-hex digests", () => {
    const doc = {
      corvette: {
        commander: "Customs Picket Commander",
        organization: "Republic Customs",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette",
        doctrine: "kirkwood_picket",
        doctrine_sha256: "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e",
        pos_m: [-6000, 400, 0],
        vel_mmps: [13800, 0, 0],
      },
      raider: {
        commander: "Kaelen Vane",
        organization: "Kirkwood Corsairs",
        hull_name: "Belt Raider",
        unit: "tacsim.unit.raider_heavy",
        overlay: "tacsim.unit.raider_heavy",
        doctrine: "belt_raider",
        doctrine_sha256: "47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4",
        pos_m: [120000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      interdictor: {
        commander: "Interdictor",
        organization: null,
        hull_name: "Interdictor",
        unit: "tacsim.unit.corvette",
        overlay: "tacsim.unit.corvette_interdictor",
        doctrine: "interdictor_patrol",
        doctrine_sha256: "dce6882f4a92a7f69aab1cee83a314e9bcbb458a46e43d94eb0d87d052256eda",
        pos_m: [18000, 0, 0],
        vel_mmps: [-20000, 0, 0],
      },
      drone: {
        doctrine: "drone_mining",
        doctrine_sha256: "f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04",
      },
    };
    expect(detectComponentDocShape(doc)).toBe("picket_cast");
    const rep = analyzePicketCast(doc);
    expect(rep.warnings).toEqual([]);
    expect(rep.intercept).not.toBeNull();
    expect(rep.intercept!.closingSpeedMs).toBeGreaterThan(30);
    expect(rep.intercept!.closestApproachKm).toBeLessThan(1);

    const bad = updatePicketActor(doc, "corvette", { doctrine_sha256: "bad" });
    expect(analyzePicketCast(bad).warnings.length).toBe(1);
    expect(rep.interdictorIntercept).not.toBeNull();
    expect(rep.interdictorIntercept!.closingSpeedMs).toBeGreaterThan(30);
  });

  // B-198: the server takes any schedule, so what is advice here is never rewritten.
  it("compares raiders only within one site, and heals none that the server takes", () => {
    const raiders = shipped("field/raiders.json");
    const added = addRaiderWaveFromPreset(raiders, "scout_probe", null).doc;
    expect(healEncounterSuite(added, "raiders_table").doc).toBe(added);

    // The Reavers are at another site, so the stronger Skulks do not stand above or below them.
    const strong = mutateRaiderUnits(raiders, 0, { type: "add", unit: "tacsim.unit.heavy_mk1", name: "Skulk Three" });
    const apart = put(strong, ["raiders", 0, "director", "presence_flights"], 1);
    expect(codes(analyzeRaiderCampaignCurve(apart))).toEqual([]);
    const together = put(apart, ["raiders", 1, "site"], "ahuna_port");
    expect(codes(analyzeRaiderCampaignCurve(together))).toEqual(["INVERTED_THREAT_GATE"]);
    const rep = analyzeEncounterSuiteReadiness(together, "raiders_table");
    expect(rep.autoFixableCount).toBe(0);
    expect(healEncounterSuite(together, "raiders_table").doc).toBe(together);
  });

  it("gives an added or duplicated raider an organization of its own, which the server requires", () => {
    const raiders = shipped("field/raiders.json");
    const orgs = (doc: JsonValue) => analyzeRaidersDoc(doc).parties.map((p) => p.organization);
    const twice = duplicateRaiderParty(duplicateRaiderParty(raiders, 0).doc, 0).doc;
    expect(orgs(twice)).toEqual(["Skulk Syndicate", "Skulk Syndicate 3", "Skulk Syndicate 2", "Reach Reavers"]);
    const stamped = addRaiderWaveFromPreset(addRaiderWaveFromPreset(raiders, "scout_probe").doc, "scout_probe").doc;
    expect(orgs(stamped).slice(2)).toEqual(["Belt Outriders", "Belt Outriders 2"]);

    const long = put(raiders, ["raiders", 0, "organization"], "É".repeat(20));
    const copied = orgs(duplicateRaiderParty(long, 0).doc)[1]!;
    expect(copied).toBe(`${"É".repeat(19)} 2`);
    expect(new TextEncoder().encode(copied).length).toBe(40);
  });

  it("audits and heals the raider fields that the server refuses, and leaves the author's choices", () => {
    const raiders = shipped("field/raiders.json");
    const cases: Array<[at: Array<string | number>, value: JsonValue, code: string, healed: JsonValue]> = [
      [["schema"], 4, "INVALID_RAIDER_SCHEMA", 5],
      [["raiders", 1, "id"], "tacsim.raider.ahuna_skulks", "DUPLICATE_RAIDER_ID", "tacsim.raider.ahuna_skulks_2"],
      [["raiders", 1, "organization"], "Skulk Syndicate", "DUPLICATE_RAIDER_ORGANIZATION", "Skulk Syndicate 2"],
      [["raiders", 0, "carrier", "ramp"], [40, -2], "RAMP_OUT_OF_REACH", [31, -2]],
      [["raiders", 0, "carrier", "heading_mdeg"], -90000, "INVALID_HEADING", 270000],
      [["raiders", 0, "units", 1, "heading_mdeg"], 360000, "INVALID_HEADING", 0],
      [["raiders", 0, "resolve_permille"], 1500, "INVALID_RESOLVE", 1000],
      [["raiders", 0, "units", 0, "resolve_permille"], -5, "INVALID_RESOLVE", 0],
      [["raiders", 0, "director", "threat"], 0, "INVALID_THREAT", 1],
      [["raiders", 0, "director", "cooldown_ic_s"], -1, "INVALID_COOLDOWN", 0],
      [["raiders", 0, "director", "ore_kg"], -1, "INVALID_DIRECTOR_THRESHOLD", 0],
    ];
    for (const [at, value, code, healed] of cases) {
      const broken = put(raiders, at, value);
      expect(codes(auditRaidersEncounter(broken)), at.join(".")).toEqual([code]);
      const result = healEncounterSuite(broken, "raiders_table");
      expect(result.totalActions, at.join(".")).toBe(1);
      expect(result.beforeReadiness.autoFixableCount, at.join(".")).toBe(1);
      expect(result.doc, at.join(".")).toEqual(put(raiders, at, healed));
    }

    // Taken by the server, or a choice that is the author's: advice or an error, never a rewrite.
    const kept: Array<[at: Array<string | number>, value: JsonValue, found: string[]]> = [
      [["raiders", 0, "director", "threat"], 9, ["THREAT_EXCEEDS_HULLS"]],
      [["raiders", 0, "director", "cooldown_ic_s"], 0, []],
      [["raiders", 0, "units"], [], ["INVALID_UNIT_COUNT", "THREAT_EXCEEDS_HULLS"]],
      [["raiders", 0, "leader"], " ", ["MISSING_RAIDER_NAME"]],
      [["raiders", 0, "organization"], "o".repeat(41), ["LONG_RAIDER_ORGANIZATION"]],
    ];
    for (const [at, value, found] of kept) {
      const doc = put(raiders, at, value);
      expect(codes(auditRaidersEncounter(doc)), at.join(".")).toEqual(found);
      expect(healEncounterSuite(doc, "raiders_table").doc, at.join(".")).toBe(doc);
    }

    // A raider that only staff run has no director, and gets none.
    const staffRun = structuredClone(raiders) as { raiders: Array<Record<string, JsonValue>> };
    delete staffRun.raiders[0]!.director;
    staffRun.raiders[0]!.units = [(staffRun.raiders[0]!.units as JsonValue[])[0]!];
    expect(codes(auditRaidersEncounter(staffRun as JsonValue))).toEqual([]);
    expect(healEncounterSuite(staffRun as JsonValue, "raiders_table").changed).toBe(false);
  });

  // B-197: `validate_scenarios_json` takes exactly duel, muster and hold.
  it("knows that the server fixes the proving scenarios, and never adds or renames one", () => {
    const scenarios = shipped("proving/scenarios.json");
    const list = (scenarios as { scenarios: JsonValue[] }).scenarios;
    const sets: JsonValue[][] = [[], list.slice(0, 2), [...list, list[0]!], [list[0]!, list[1]!, list[1]!]];
    for (const set of [...sets, (put(scenarios, ["scenarios", 1, "name"], "melee") as { scenarios: JsonValue[] }).scenarios]) {
      const doc = put(scenarios, ["scenarios"], set);
      expect(codes(auditProvingScenarios(doc))).toEqual(["INVALID_SCENARIO_SET"]);
      expect(analyzeEncounterSuiteReadiness(doc, "proving_scenarios").readyForRelease).toBe(false);
      expect(healEncounterSuite(doc, "proving_scenarios").doc).toBe(doc);
    }
    // No scenario of one mode is advice; a fourth scenario would be refused.
    const oneMode = put(scenarios, ["scenarios", 2, "mode"], "skirmish");
    expect(codes(analyzeEncounterSuiteReadiness(oneMode, "proving_scenarios"))).toEqual(["MISSING_HOLD_SCENARIO"]);
    expect(healEncounterSuite(oneMode, "proving_scenarios").doc).toBe(oneMode);
  });

  it("heals the proving fields that the server refuses, and moves no cell", () => {
    const scenarios = shipped("proving/scenarios.json");
    let broken = put(scenarios, ["format"], 2);
    broken = put(broken, ["ground"], "");
    broken = put(broken, ["chassis"], { I: "tacsim.unit.line_tank", II: "" });
    broken = put(broken, ["scenarios", 0, "mode"], "bogus");
    expect(codes(auditProvingScenarios(broken))).toEqual([
      "INVALID_SCENARIOS_FORMAT",
      "MISSING_GROUND_ARENA",
      "MISSING_CHASSIS_TIER",
      "MISSING_CHASSIS_TIER",
      "INVALID_SCENARIO_MODE",
    ]);
    // Nothing says which mode "bogus" was.
    expect(healEncounterSuite(broken, "proving_scenarios").doc).toEqual(put(scenarios, ["scenarios", 0, "mode"], "bogus"));

    // Two cells become six beside the last one; the empty side stays empty, for the server takes it.
    const short = put(scenarios, ["scenarios", 1, "red"], [[100, 97], [101, 97]]);
    const healed = healEncounterSuite(short, "proving_scenarios");
    expect(healed.totalActions).toBe(1);
    expect(healed.doc).toEqual(
      put(scenarios, ["scenarios", 1, "red"], [[100, 97], [101, 97], [101, 98], [101, 99], [101, 100], [101, 101]]),
    );
    // Two hulls on one cell, or a cell past 255, is for the author to move.
    const stacked = put(scenarios, ["scenarios", 0, "blue", 0], [104, 97]);
    expect(codes(auditProvingScenarios(stacked))).toEqual(["DUPLICATE_SPAWN_CELL"]);
    expect(healEncounterSuite(stacked, "proving_scenarios").doc).toBe(stacked);
  });

  // B-196: a pin is checked against the text, and says so when there is no text.
  it("checks a picket's pin against the doctrine's text, and takes the digest of a new doctrine", () => {
    const cast = shipped("space/picket_cast.json");
    const source = readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/minds/belt_raider.rhai"), "utf8");
    const sources = doctrineSourcesOf([
      { kind: "mind_script", repo_path: "minds/belt_raider.rhai", sha256: "", source },
      { kind: "mind_script", repo_path: "minds/new_tactic.rhai", sha256: "", source: "fn think(v, c) {}\n" },
      { kind: "other", source: "no" },
      null,
    ]);
    expect(Object.keys(sources)).toEqual(["belt_raider", "new_tactic"]);
    const states = (doc: JsonValue) => analyzePicketCast(doc, sources).actors.map((a) => a.digestState);
    expect(states(cast)).toEqual(["unchecked", "match", "unchecked"]);

    const known = updatePicketActor(cast, "raider", { doctrine: "new_tactic" }, sources);
    expect(states(known)).toEqual(["unchecked", "match", "unchecked"]);
    expect((known as { raider: { doctrine_sha256: string } }).raider.doctrine_sha256).toBe(
      sha256HexUtf8("fn think(v, c) {}\n"),
    );
    const unknown = updatePicketActor(cast, "raider", { doctrine: "drone_mining" }, sources);
    expect(states(unknown)).toEqual(["unchecked", "unchecked", "unchecked"]);

    // The script changed after the pin was written.
    const later = { ...sources, belt_raider: `${source}\n// later\n` };
    expect(codes(auditPicketCast(cast, null, later))).toEqual(["STALE_DOCTRINE_SHA256"]);
    const healed = healEncounterSuite(cast, "picket_cast", null, later);
    expect(healed.totalActions).toBe(1);
    expect(codes(auditPicketCast(healed.doc, null, later))).toEqual([]);

    // The digest is over the file that the pull request writes, whose last line ends.
    const typed = { ...sources, new_tactic: "fn think(v, c) {}", belt_raider: source.trimEnd().replace(/\n/g, "\r\n") };
    expect(states(known)).toEqual(analyzePicketCast(known, typed).actors.map((a) => a.digestState));
    expect(codes(auditPicketCast(cast, null, typed))).toEqual([]);
    expect(healEncounterSuite(cast, "picket_cast", null, typed).totalActions).toBe(0);
    expect(updatePicketActor(cast, "raider", { doctrine: "new_tactic" }, typed)).toEqual(known);

    const bad = put(cast, ["corvette", "doctrine_sha256"], "00DAD81833F56D4B97759E0B9081E9487FB03221CBCE1E74096488C6ECE9D77E");
    expect(codes(auditPicketCast(bad))).toEqual(["INVALID_DOCTRINE_SHA256"]);
    expect(healEncounterSuite(bad, "picket_cast").doc).toEqual(cast);
    const noHex = put(cast, ["corvette", "doctrine_sha256"], "bad");
    expect(healEncounterSuite(noHex, "picket_cast").doc).toBe(noHex);
  });

  it("gives advice on a picket that flies away, and leaves its course to the author", () => {
    const cast = put(shipped("space/picket_cast.json"), ["interdictor", "vel_mmps"], [90000, 0, 0]);
    expect(codes(auditPicketCast(cast))).toEqual(["DIVERGING_INTERCEPT_VECTOR"]);
    expect(healEncounterSuite(cast, "picket_cast").doc).toBe(cast);
  });

  it("verifies all three shipped TacSim encounter packs score 100% Grade A on unified suite readiness", () => {
    const contentRoot = path.resolve(process.cwd(), "../crates/tacsim/content");
    const cases: Array<{ rel: string; kind: "raiders_table" | "proving_scenarios" | "picket_cast" }> = [
      { rel: "field/raiders.json", kind: "raiders_table" },
      { rel: "proving/scenarios.json", kind: "proving_scenarios" },
      { rel: "space/picket_cast.json", kind: "picket_cast" },
    ];
    for (const c of cases) {
      const doc = JSON.parse(readFileSync(path.join(contentRoot, c.rel), "utf8")) as JsonValue;
      const rep = analyzeEncounterSuiteReadiness(doc, c.kind, null);
      expect(rep.totalErrors, `${c.rel} errors`).toBe(0);
      expect(rep.totalWarnings, `${c.rel} warnings`).toBe(0);
      expect(rep.readinessScore, `${c.rel} score`).toBe(100);
      expect(rep.grade, `${c.rel} grade`).toBe("A");
      expect(rep.readyForRelease, `${c.rel} ready`).toBe(true);
      expect(healEncounterSuite(doc, c.kind, null).changed, `${c.rel} no-op heal`).toBe(false);
    }
  });

  it("writes no raider, scenario or actor into an empty file", () => {
    const empty: Array<[JsonValue, "raiders_table" | "picket_cast"]> = [
      [{ schema: 5, raiders: [] }, "raiders_table"],
      [{}, "picket_cast"],
    ];
    for (const [doc, kind] of empty) {
      const healed = healEncounterSuite(doc, kind);
      expect(healed.changed).toBe(false);
      expect(healed.doc).toBe(doc);
      expect(healed.beforeReadiness.readyForRelease).toBe(false);
    }
  });

  it("audits all 3 real shipped TacSim encounter packs as a unified Encounter Portfolio Matrix", () => {
    const contentRoot = path.resolve(process.cwd(), "../crates/tacsim/content");
    const files = ["field/raiders.json", "proving/scenarios.json", "space/picket_cast.json"];
    const packs = files.map((rel) => ({
      packId: rel,
      doc: JSON.parse(readFileSync(path.join(contentRoot, rel), "utf8")) as JsonValue,
    }));

    expect(detectEncounterSuiteKind(packs[0]!.doc)).toBe("raiders_table");
    expect(detectEncounterSuiteKind(packs[1]!.doc)).toBe("proving_scenarios");
    expect(detectEncounterSuiteKind(packs[2]!.doc)).toBe("picket_cast");

    const portfolio = auditEncounterCatalogMatrix(packs, null);
    expect(portfolio.totalPacks).toBe(3);
    expect(portfolio.readyPackCount).toBe(3);
    expect(portfolio.blockedPackCount).toBe(0);
    expect(portfolio.coveredKinds).toEqual(["raiders_table", "proving_scenarios", "picket_cast"]);
    expect(portfolio.missingKinds).toEqual([]);
    expect(portfolio.totalRaiderParties).toBe(2);
    expect(portfolio.totalProvingScenarios).toBe(3);
    expect(portfolio.totalPicketActors).toBe(3);
    expect(portfolio.distinctUnitHulls).toEqual([
      "tacsim.unit.corvette",
      "tacsim.unit.dray",
      "tacsim.unit.heavy_mk1",
      "tacsim.unit.line_tank",
      "tacsim.unit.raider_heavy",
    ]);
    expect(portfolio.distinctSites).toEqual(["ahuna_port", "urvara_port"]);
    expect(portfolio.distinctProvingModes).toEqual(["hold", "skirmish"]);
    expect(portfolio.errorCount).toBe(0);
    expect(portfolio.markdownReport).toContain("## Frontier Encounter Portfolio & Escalation Diversity Matrix");
    expect(portfolio.markdownReport).toContain("field/raiders.json");
    expect(`${portfolio.summary}\n${portfolio.markdownReport}`).not.toMatch(/Grade|\bready\b/);
  });

  it("reports EMPTY_ENCOUNTER_PORTFOLIO Grade F (0%) when no encounter packs are supplied", () => {
    const empty = auditEncounterCatalogMatrix([{ packId: "other.json", doc: { hello: 1 } }], null);
    expect(empty.totalPacks).toBe(0);
    expect(empty.portfolioScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.errorCount).toBe(1);
    expect(empty.findings[0]?.code).toBe("EMPTY_ENCOUNTER_PORTFOLIO");
  });
});
