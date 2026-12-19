import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeOuterBodiesPack,
  computeFlipBurnTransit,
  updateOuterBodyMetadata,
} from "./outer-bodies-studio";

function makeOuterBodiesDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
    entries: {
      ceres_halo: {
        kind: "body",
        def: {
          outer_kind: "asteroid_cluster",
          orbit_au: 2.86563,
          period_days: 1681.861,
          phase_deg_at_epoch: 0,
          radius_km: 500,
          surface_mg: 1,
          zone: "core",
          ore_families: ["ice_ore", "metal_ore"],
          spectral_classes: ["c_type", "s_type"],
          elements: [
            [73794240000, 2.767, 0.077, 10.53, 75.5, 82.0, 308.5, 0.214],
            [73809878400, 2.766, 0.077, 10.53, 75.5, 82.0, 347.4, 0.214],
          ],
        },
      },
      europa: {
        kind: "body",
        def: {
          outer_kind: "moon",
          parent: "jupiter",
          orbit_au: 0.00449,
          period_days: 3.554,
          phase_deg_at_epoch: 104.244,
          radius_km: 1561,
          surface_mg: 131,
          elements: [[73794240000, 0.00448, 0.0096, 2.05, 349.2, 205.3, 43.4, 101.3]],
        },
      },
      uranus: {
        kind: "body",
        def: {
          outer_kind: "planet",
          orbit_au: 20.025,
          period_days: 30705.9,
          phase_deg_at_epoch: 180,
          radius_km: 25362,
          surface_mg: 887,
          elements: [
            [73794240000, 20.025, 0.047, 0.77, 74.0, 96.9, 142.2, 0.0117],
            [73809878400, 20.025, 0.047, 0.77, 74.0, 96.9, 144.3, 0.0117],
          ],
        },
      },
    },
  };
}

describe("outer-bodies-studio", () => {
  it("analyzes planets, moons, clusters, and computes flip-burn transit & synodic windows", () => {
    const report = analyzeOuterBodiesPack(makeOuterBodiesDoc());
    expect(report.bodies).toHaveLength(3);
    expect(report.planetCount).toBe(1);
    expect(report.moonCount).toBe(1);
    expect(report.clusterCount).toBe(1);
    expect(report.warnings).toHaveLength(0);

    const ceres = report.bodies.find((b) => b.id === "ceres_halo")!;
    const uranus = report.bodies.find((b) => b.id === "uranus")!;
    const europa = report.bodies.find((b) => b.id === "europa")!;
    expect(europa.heliocentricAu).toBeCloseTo(5.2085, 3);
    expect(europa.isStaticElement).toBe(true);

    const transit = computeFlipBurnTransit(ceres, uranus, 0, 500);
    // Opposite sides at day 0 -> 2.866 + 20.025 = 22.891 AU
    expect(transit.distanceAu).toBeCloseTo(22.891, 2);
    expect(transit.durationDays).toBeGreaterThan(15);
    expect(transit.totalDeltaVKms).toBeGreaterThan(1000);
    expect(transit.synodicPeriodDays).toBeGreaterThan(1700);
  });

  it("updates asteroid cluster zone and ore_families without disturbing ephemeris elements", () => {
    const base = makeOuterBodiesDoc();
    const updated = updateOuterBodyMetadata(base, "ceres_halo", {
      zone: "frontier",
      oreFamilies: ["ice_ore", "metal_ore", "strategic_ore"],
    });
    const rep = analyzeOuterBodiesPack(updated);
    const ceres = rep.bodies.find((b) => b.id === "ceres_halo")!;
    expect(ceres.zone).toBe("frontier");
    expect(ceres.oreFamilies).toContain("strategic_ore");
    expect(ceres.elementCount).toBe(2);
    expect(rep.frontierClusterCount).toBe(1);
  });
});
