import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeProvingConduct,
  analyzeRelayConductSuiteReadiness,
  analyzeRelayService,
  applyStandardConvoy,
  auditProvingConduct,
  auditRelayServiceSla,
  healRelayConductSuite,
  repairRelayServiceSla,
  updateRelayServiceField,
} from "./relay-conduct-studio";

function makeRelayServiceDoc(): JsonValue {
  return {
    policy: {
      version: 1,
      bytes_per_unit: 128,
      short_message_bytes: 1024,
      burst_units: 8,
      standard_delay_s: 60,
      deferred_min_s: 7200,
      window_period_s: 86400,
      window_start_s: 0,
      window_duration_s: 3600,
      aging_s: 300,
    },
    scandal_title: "The Exchange congestion board",
    scandal_summary: "Delayed standard traffic while capacity existed.",
    retail: { version: 1, standard_minor: 100, priority_minor: 500 },
    billing: {
      tariff: {
        version: 1,
        period_secs: 86400,
        standard_minor: 2500,
        priority_minor: 10000,
        sovereign_minor: 50000,
      },
      governments: [
        { port: "ceres_port", institution: "freeport_registry", government: "Ceres Freeport" },
      ],
    },
  };
}

function shipped(rel: string): JsonValue {
  return JSON.parse(readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content", rel), "utf8")) as JsonValue;
}

/** `doc` with `value` put at a path of keys. */
function put(doc: JsonValue, at: string[], value: JsonValue): JsonValue {
  const next = structuredClone(doc);
  let node = next as Record<string, JsonValue>;
  for (const key of at.slice(0, -1)) node = node[key] as Record<string, JsonValue>;
  node[at[at.length - 1]!] = value;
  return next;
}

describe("relay-conduct-studio", () => {
  it("computes relay message unit billing, burst fit, duty cycle, and catches inverted tariffs", () => {
    const rep = analyzeRelayService(makeRelayServiceDoc(), 1024);
    expect(rep.sampleUnits).toBe(8);
    expect(rep.sampleFitsBurst).toBe(true);
    expect(rep.sampleRetailStandardCr).toBe(8);
    expect(rep.sampleRetailPriorityCr).toBe(40);
    expect(rep.windowDutyCyclePct).toBeCloseTo(4.17, 1);
    expect(rep.warnings).toHaveLength(0);

    const inverted = updateRelayServiceField(
      makeRelayServiceDoc(),
      "retail",
      "priority_minor",
      50,
    );
    const badRep = analyzeRelayService(inverted, 2048);
    expect(badRep.sampleFitsBurst).toBe(false);
    expect(badRep.warnings.length).toBeGreaterThan(0);
  });

  // B-199: `Recipe::validate` takes these fields with one value each.
  it("knows the conduct fields that the server fixes, and heals each to its value", () => {
    const conduct = shipped("proving/conduct.json");
    expect(analyzeProvingConduct(conduct)).toMatchObject({ escortCount: 6, transitCount: 6, warnings: [] });
    const cases: Array<[at: string[], value: JsonValue, code: string]> = [
      [["format"], 2, "PINNED_CONDUCT_FIELD"],
      [["name"], "safe_conduct.other", "PINNED_CONDUCT_FIELD"],
      [["maximum_ms"], 180000, "PINNED_CONDUCT_FIELD"],
      [["seeds"], [2350, 2351, 2352, 2353, 2354, 2355], "PINNED_CONDUCT_FIELD"],
      [["roles"], ["Escort"], "PINNED_CONDUCT_FIELD"],
      [["cases"], ["convoy"], "PINNED_CONDUCT_FIELD"],
      [["escort_cases"], [], "PINNED_CONDUCT_FIELD"],
      [["transit_cases"], ["convoy"], "PINNED_CONDUCT_FIELD"],
      [["cargo", "quantity"], 0, "INVALID_CARGO_QTY"],
    ];
    for (const [at, value, code] of cases) {
      const broken = put(conduct, at, value);
      expect(auditProvingConduct(broken).findings.map((f) => f.code), at.join(".")).toEqual([code]);
      const before = analyzeRelayConductSuiteReadiness(broken, "proving_conduct");
      expect(before.readyForRelease, at.join(".")).toBe(false);
      expect(before.autoFixableCount, at.join(".")).toBe(1);
      expect(healRelayConductSuite(broken, "proving_conduct").doc, at.join(".")).toEqual(conduct);
    }
    expect(healRelayConductSuite(put(conduct, ["cargo", "quantity"], 1001), "proving_conduct").doc).toEqual(
      put(conduct, ["cargo", "quantity"], 1000),
    );
  });

  it("leaves the author's units, cargo, governments and schedule alone", () => {
    const conduct = put(put(shipped("proving/conduct.json"), ["escort"], "tacsim.unit.heavy_mk1"), ["cargo", "accepts"], [
      "stow.liquid",
    ]);
    expect(healRelayConductSuite(conduct, "proving_conduct").doc).toBe(conduct);
    expect(applyStandardConvoy(conduct)).toEqual(shipped("proving/conduct.json"));

    const relay = shipped("relays/service-v1.json");
    expect(healRelayConductSuite(relay, "relay_service").doc).toBe(relay);
    // The server takes a government twice and an early deferred class.
    const kept: Array<[at: string[], value: JsonValue]> = [
      [["billing", "governments"], [
        { port: "ghost_port", institution: "a", government: "A" },
        { port: "ghost_port", institution: "a", government: "A" },
      ]],
      [["policy", "deferred_min_s"], 30],
      // Refused, but only the author can write these.
      [["billing", "governments"], []],
      [["scandal_title"], " "],
    ];
    for (const [at, value] of kept) {
      const doc = put(relay, at, value);
      const rep = analyzeRelayConductSuiteReadiness(doc, "relay_service");
      expect(rep.findings.length, at.join(".")).toBeGreaterThan(0);
      expect(rep.autoFixableCount, at.join(".")).toBe(0);
      expect(healRelayConductSuite(doc, "relay_service").doc, at.join(".")).toBe(doc);
    }
  });

  it("finds no congestion in a long standard delay, which is one wait before sending (B-402)", () => {
    const shipped = JSON.parse(
      readFileSync(path.resolve(__dirname, "../../../../crates/tacsim/content/relays/service-v1.json"), "utf8"),
    ) as { policy: Record<string, number> };
    shipped.policy.standard_delay_s = 600;
    shipped.policy.window_duration_s = 60;
    const doc = shipped as unknown as JsonValue;
    const rep = analyzeRelayConductSuiteReadiness(doc, "relay_service");
    expect(rep.findings.map((f) => f.code)).not.toContain("RELAY_QUEUE_CONGESTED");
    expect(healRelayConductSuite(doc, "relay_service").doc).toBe(doc);
  });

  it("flags and writes back non-positive relay tariffs", () => {
    const badRelay: JsonValue = {
      policy: {
        bytes_per_unit: 128,
        short_message_bytes: 1024,
        burst_units: 8,
        standard_delay_s: -10,
        deferred_min_s: 7200,
        window_period_s: 86400,
        window_start_s: 0,
        window_duration_s: 3600,
      },
      retail: { standard_minor: -50, priority_minor: -10 },
      billing: {
        tariff: { standard_minor: 0, priority_minor: 0, sovereign_minor: 0 },
        governments: [],
      },
    };
    const rAudit = auditRelayServiceSla(badRelay);
    expect(rAudit.findings.filter((f) => f.code === "NON_POSITIVE_TARIFF").length).toBe(2);
    expect(rAudit.findings.some((f) => f.code === "INVERTED_DEFERRED_DELAY")).toBe(true);

    const rRepaired = repairRelayServiceSla(badRelay);
    expect(rRepaired.fixedCount).toBeGreaterThanOrEqual(5);
    const rAfter = auditRelayServiceSla(rRepaired.doc);
    expect(rAfter.errorCount).toBe(0);
    expect(rAfter.warningCount).toBe(0);
    expect(rAfter.slaScore).toBe(100);

  });

  it("clamps transmission window duration cleanly when window_period_s is under 60s and preserves clean docs", () => {
    const shortPeriod: JsonValue = {
      policy: {
        bytes_per_unit: 128,
        short_message_bytes: 1024,
        burst_units: 8,
        standard_delay_s: 10,
        deferred_min_s: 120,
        window_period_s: 30,
        window_start_s: 0,
        window_duration_s: 45,
      },
      retail: { standard_minor: 100, priority_minor: 500 },
      billing: { tariff: { standard_minor: 2500, priority_minor: 10000, sovereign_minor: 50000 }, governments: [] },
    };
    const fixed = repairRelayServiceSla(shortPeriod);
    expect(fixed.fixedCount).toBe(1);
    const after = auditRelayServiceSla(fixed.doc);
    expect(after.errorCount).toBe(0);
    expect(after.windowEndS).toBeLessThanOrEqual(30);
    expect(repairRelayServiceSla(fixed.doc).doc).toBe(fixed.doc);
  });

  it("enforces fixed 128/1024 unit bounds, burst >= 8, and strictly increasing tariffs (B-138)", () => {
    const invalid: JsonValue = {
      policy: {
        bytes_per_unit: 64,
        short_message_bytes: 512,
        burst_units: 4,
        standard_delay_s: 60,
        deferred_min_s: 7200,
        window_period_s: 86400,
        window_start_s: 0,
        window_duration_s: 3600,
      },
      retail: { standard_minor: 100, priority_minor: 100 },
      billing: { tariff: { standard_minor: 2500, priority_minor: 2500, sovereign_minor: 2500 }, governments: [] },
    };
    const audit = auditRelayServiceSla(invalid);
    expect(audit.findings.some((f) => f.code === "INVALID_UNIT_OR_BURST")).toBe(true);
    expect(audit.findings.some((f) => f.code === "INVERTED_RETAIL_TARIFF")).toBe(true);
    expect(audit.findings.some((f) => f.code === "INVERTED_BILLING_LADDER")).toBe(true);
    const rep = repairRelayServiceSla(invalid);
    expect(rep.fixedCount).toBeGreaterThanOrEqual(6);
    expect(auditRelayServiceSla(rep.doc).errorCount).toBe(0);
  });
});
