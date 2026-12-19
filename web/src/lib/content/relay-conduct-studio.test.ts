import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeProvingConduct,
  analyzeRelayService,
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
});
