import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeProvingConduct,
  analyzeRelayService,
  auditProvingConduct,
  auditRelayServiceSla,
  repairProvingConduct,
  repairRelayServiceSla,
  toggleConductRoleCase,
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

function makeConductDoc(): JsonValue {
  return {
    format: 1,
    name: "safe_conduct.ground.v1",
    escort: "tacsim.unit.line_tank",
    carrier: "tacsim.unit.conduct_carrier",
    core: "tacsim.core.line",
    ground: "tacsim.arena.proving_ground",
    cargo: {
      compartment: "cargo",
      limits: { "si.mass_kg": 2000, "si.volume_l": 4000 },
      commodity: "metals",
      quantity: 1,
      grade: 50,
    },
    seeds: [2350, 2351],
    maximum_ms: 120000,
    cases: ["convoy", "escort_threat", "blocked_route"],
    escort_cases: ["convoy", "escort_threat"],
    transit_cases: ["convoy", "blocked_route"],
  };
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

  it("analyzes safe-conduct role coverage matrix and toggles role case assignment", () => {
    const rep = analyzeProvingConduct(makeConductDoc());
    expect(rep.escortCount).toBe(2);
    expect(rep.transitCount).toBe(2);
    expect(rep.warnings).toHaveLength(0);

    const toggled = toggleConductRoleCase(
      makeConductDoc(),
      "escort_cases",
      "blocked_route",
    );
    const rep2 = analyzeProvingConduct(toggled);
    expect(rep2.escortCount).toBe(3);
  });

  it("flags and writes back non-positive relay tariffs and invalid proving cargo quantity, grade, and negative seeds", () => {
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

    const badConduct: JsonValue = {
      format: 1,
      name: "safe_conduct.edge",
      escort: "tacsim.unit.line_tank",
      carrier: "tacsim.unit.conduct_carrier",
      cargo: {
        compartment: "cargo",
        accepts: ["stow.bulk"],
        limits: { "si.mass_kg": 2000, "si.volume_l": 4000 },
        commodity: "metals",
        quantity: 0,
        grade: 150,
      },
      seeds: [-5, 2350],
      maximum_ms: 120000,
      cases: ["convoy"],
      escort_cases: ["convoy"],
      transit_cases: ["convoy"],
    };
    const cAudit = auditProvingConduct(badConduct);
    expect(cAudit.findings.some((f) => f.code === "INVALID_CARGO_QTY")).toBe(true);
    expect(cAudit.findings.some((f) => f.code === "INVALID_CARGO_GRADE")).toBe(true);
    expect(cAudit.findings.some((f) => f.code === "EMPTY_OR_DUP_SEEDS")).toBe(true);

    const cRepaired = repairProvingConduct(badConduct);
    expect(cRepaired.fixedCount).toBeGreaterThanOrEqual(3);
    const cAfter = auditProvingConduct(cRepaired.doc);
    expect(cAfter.errorCount).toBe(0);
    expect(cAfter.warningCount).toBe(0);
    expect(cAfter.conductScore).toBe(100);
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
