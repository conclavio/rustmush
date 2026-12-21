import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  alignPicketInterceptVector,
  analyzeEncounterSuiteReadiness,
  analyzePicketCast,
  analyzeProvingScenarios,
  analyzeRaidersDoc,
  auditEncounterCatalogMatrix,
  auditPicketCast,
  auditProvingScenarios,
  auditRaidersEncounter,
  detectEncounterSuiteKind,
  healEncounterSuite,
  mutateRaiderUnits,
  mutateScenarioSpawn,
  repairProvingScenarios,
  repairRaidersEncounter,
  updatePicketActor,
  updateRaiderParty,
} from "./encounter-studio";
import { detectComponentDocShape } from "./catalog-editor";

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

  it("solves moving-target relative intercept (CPA = 0 km), resolves cross-team/centerline spawn collisions, and repairs Schema 5 raider errors", () => {
    const validSha = "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e";
    const movingCross: JsonValue = {
      corvette: {
        commander: "C",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        doctrine: "picket",
        doctrine_sha256: validSha.toUpperCase(),
        pos_m: [0, 0, 0],
        vel_mmps: [0, 30000, 0], // perpendicular 30 m/s velocity!
      },
      raider: {
        commander: "R",
        hull_name: "Raider",
        unit: "tacsim.unit.raider_heavy",
        doctrine: "raider",
        doctrine_sha256: validSha,
        pos_m: [100000, 0, 0],
        vel_mmps: [15000, 0, 0],
      },
      drone: { doctrine: "drone", doctrine_sha256: validSha.toUpperCase() },
    };
    const aligned = alignPicketInterceptVector(movingCross);
    expect(aligned.fixedCount).toBe(3); // 2 uppercase digests + 1 velocity fix
    const picketAfter = analyzePicketCast(aligned.doc);
    expect(picketAfter.intercept?.closestApproachKm).toBe(0);
    expect(picketAfter.intercept?.closingSpeedMs).toBeGreaterThan(10);
    expect(auditPicketCast(aligned.doc).encounterScore).toBe(100);

    // Cross-team collision + centerline mirror collision + 6-per-side enforcement (B-127)
    const collidingScenarios: JsonValue = {
      format: 1,
      ground: "tacsim.arena.proving_ground",
      chassis: { I: "tacsim.unit.line_tank", II: "tacsim.unit.line_tank", III: "tacsim.unit.heavy_mk1" },
      scenarios: [
        { name: "overlap", mode: "skirmish", red: [[100, 97]], blue: [[100, 97]] },
        { name: "centerline", mode: "skirmish", red: [[128, 97]], blue: [] },
      ],
    };
    const scAuditBefore = auditProvingScenarios(collidingScenarios);
    expect(scAuditBefore.errorCount).toBe(3); // 1 cell collision + 2 non-6 deployment errors
    const repairedSc = repairProvingScenarios(collidingScenarios);
    expect(repairedSc.fixedCount).toBeGreaterThanOrEqual(2);
    const repScAfter = analyzeProvingScenarios(repairedSc.doc);
    expect(repScAfter.scenarios[0]!.red).toHaveLength(6);
    expect(repScAfter.scenarios[0]!.blue).toHaveLength(6);
    expect(repScAfter.scenarios[1]!.red).toHaveLength(6);
    expect(repScAfter.scenarios[1]!.blue).toHaveLength(6);
    expect(auditProvingScenarios(repairedSc.doc).encounterScore).toBe(100);

    // Picket cast stale doctrine_sha256 detection and resync (B-127)
    const doctrineSources = { picket: "fn think(v, c) { hold(); }\n" };
    const staleAudit = auditPicketCast(aligned.doc, null, doctrineSources);
    expect(staleAudit.findings.some((f) => f.code === "STALE_DOCTRINE_SHA256" && f.subject === "corvette")).toBe(true);
    const resyncedPicket = alignPicketInterceptVector(aligned.doc, doctrineSources);
    expect(resyncedPicket.fixedCount).toBeGreaterThanOrEqual(1);
    expect(auditPicketCast(resyncedPicket.doc, null, doctrineSources).encounterScore).toBe(100);

    // Schema 5 raider duplicate ID, unit resolve_permille overflow, bad director thresholds, bad schema
    const badRaiders: JsonValue = {
      schema: 4,
      raiders: [
        {
          id: "dup_id",
          label: "One",
          resolve_permille: 500,
          site: "ahuna_port",
          carrier: { unit: "tacsim.unit.dray", cell: [10, 10], ramp: [12, 10], heading_mdeg: -45000 },
          units: [{ unit: "tacsim.unit.line_tank", name: "U1", resolve_permille: 1400 }],
          director: { presence_flights: 0, ore_kg: -50, cooldown_ic_s: 43200, threat: 1 },
        },
        {
          id: "dup_id",
          label: "Two",
          resolve_permille: 500,
          site: "urvara_port",
          carrier: { unit: "tacsim.unit.dray", cell: [20, 10], ramp: [22, 10], heading_mdeg: 0 },
          units: [{ unit: "tacsim.unit.line_tank", name: "U2" }],
          director: { presence_flights: 2, ore_kg: 500, cooldown_ic_s: 43200, threat: 1 },
        },
      ],
    };
    const rAudit = auditRaidersEncounter(badRaiders);
    expect(rAudit.findings.some((f) => f.code === "INVALID_RAIDER_SCHEMA")).toBe(true);
    expect(rAudit.findings.some((f) => f.code === "DUPLICATE_RAIDER_ID")).toBe(true);
    expect(rAudit.findings.some((f) => f.code === "INVALID_RESOLVE")).toBe(true);
    expect(rAudit.findings.some((f) => f.code === "INVALID_DIRECTOR_THRESHOLD")).toBe(true);

    const rFixed = repairRaidersEncounter(badRaiders);
    expect(rFixed.fixedCount).toBeGreaterThanOrEqual(6);
    expect(auditRaidersEncounter(rFixed.doc).encounterScore).toBe(100);
  });

  it("audits and repairs proving scenario format, chassis tiers, duplicate/blank names, invalid modes, and interdictor intercept divergence", () => {
    const brokenSc: JsonValue = {
      format: 2,
      ground: "",
      chassis: { I: "tacsim.unit.line_tank", II: "" },
      scenarios: [
        { name: "", mode: "bogus", red: [[100, 97]], blue: [[150, 97]] },
        { name: "duel", mode: "skirmish", red: [[100, 97]], blue: [[150, 97]] },
        { name: "duel", mode: "hold", red: [], blue: [] },
      ],
    };
    const scAudit = auditProvingScenarios(brokenSc);
    expect(scAudit.findings.some((f) => f.code === "INVALID_SCENARIOS_FORMAT")).toBe(true);
    expect(scAudit.findings.some((f) => f.code === "MISSING_GROUND_ARENA")).toBe(true);
    expect(scAudit.findings.filter((f) => f.code === "MISSING_CHASSIS_TIER").length).toBe(2);
    expect(scAudit.findings.some((f) => f.code === "EMPTY_SCENARIO_NAME")).toBe(true);
    expect(scAudit.findings.some((f) => f.code === "DUPLICATE_SCENARIO_NAME")).toBe(true);
    expect(scAudit.findings.some((f) => f.code === "INVALID_SCENARIO_MODE")).toBe(true);

    const scRepaired = repairProvingScenarios(brokenSc);
    expect(scRepaired.fixedCount).toBeGreaterThanOrEqual(7);
    expect(auditProvingScenarios(scRepaired.doc).encounterScore).toBe(100);

    const validSha = "00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e";
    const divergingInterdictor: JsonValue = {
      corvette: {
        commander: "C",
        hull_name: "Corvette",
        unit: "tacsim.unit.corvette",
        doctrine: "picket",
        doctrine_sha256: validSha,
        pos_m: [0, 0, 0],
        vel_mmps: [0, 0, 0],
      },
      interdictor: {
        commander: "I",
        hull_name: "Interdictor",
        unit: "tacsim.unit.corvette",
        doctrine: "patrol",
        doctrine_sha256: validSha,
        pos_m: [18000, 0, 0],
        vel_mmps: [20000, 0, 0], // flying away!
      },
      drone: { doctrine: "drone", doctrine_sha256: validSha },
    };
    const pAudit = auditPicketCast(divergingInterdictor);
    expect(pAudit.findings.some((f) => f.code === "DIVERGING_INTERCEPT_VECTOR" && f.subject === "interdictor")).toBe(true);
    expect(pAudit.findings.some((f) => f.subject === "raider")).toBe(false);

    const aligned = alignPicketInterceptVector(divergingInterdictor);
    expect(aligned.fixedCount).toBe(1);
    expect(auditPicketCast(aligned.doc).encounterScore).toBe(100);

    // No-op repairs preserve original reference; zero-hull party with threat=1 does not self-contradict
    const cleanRaiders: JsonValue = {
      schema: 5,
      raiders: [
        {
          id: "empty_hulls",
          label: "Empty",
          resolve_permille: 500,
          carrier: { unit: "tacsim.unit.dray", cell: [10, 10], ramp: [12, 10], heading_mdeg: 0 },
          units: [],
          director: { presence_flights: 1, ore_kg: 100, cooldown_ic_s: 3600, threat: 1 },
        },
      ],
    };
    const rEdge = auditRaidersEncounter(cleanRaiders);
    expect(rEdge.findings.some((f) => f.code === "INVALID_UNIT_COUNT")).toBe(true);
    expect(rEdge.findings.some((f) => f.code === "THREAT_EXCEEDS_HULLS")).toBe(false);
    expect(repairRaidersEncounter(cleanRaiders).doc).toBe(cleanRaiders);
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

  it("synthesizes missing waves/scenarios/actors from empty stubs and stays idempotent on second run", () => {
    const emptyRaiders: JsonValue = { schema: 5, raiders: [] };
    const rHeal = healEncounterSuite(emptyRaiders, "raiders_table");
    expect(rHeal.changed).toBe(true);
    expect(rHeal.synthesizedItems).toBe(1);
    expect(rHeal.afterReadiness.readinessScore).toBe(100);
    expect(healEncounterSuite(rHeal.doc, "raiders_table").changed).toBe(false);

    const emptyProving: JsonValue = { format: 1, ground: "tacsim.arena.proving_ground", scenarios: [] };
    const pHeal = healEncounterSuite(emptyProving, "proving_scenarios");
    expect(pHeal.changed).toBe(true);
    expect(pHeal.synthesizedItems).toBe(2);
    expect(pHeal.afterReadiness.coveredModes).toEqual(["skirmish", "hold"]);
    expect(pHeal.afterReadiness.readinessScore).toBe(100);
    expect(healEncounterSuite(pHeal.doc, "proving_scenarios").changed).toBe(false);

    const emptyPicket: JsonValue = {};
    const kHeal = healEncounterSuite(emptyPicket, "picket_cast");
    expect(kHeal.changed).toBe(true);
    expect(kHeal.synthesizedItems).toBe(3);
    expect(kHeal.afterReadiness.readinessScore).toBe(100);
    expect(healEncounterSuite(kHeal.doc, "picket_cast").changed).toBe(false);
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
