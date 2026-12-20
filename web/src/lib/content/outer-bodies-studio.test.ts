import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeOuterBodiesPack,
  analyzeOuterBodiesReadiness,
  auditOuterBodiesPack,
  bodyPositionAuAtDay,
  computeFlipBurnTransit,
  findOptimalTransitWindow,
  healOuterBodiesPack,
  indexBodiesById,
  repairOuterBodiesMetadata,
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
          epoch_ic: 74152540800,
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
          epoch_ic: 74152540800,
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
          epoch_ic: 74152540800,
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
  it("analyzes planets, moons, clusters, and computes flip-burn transit, Tsiolkovsky propellant & synodic windows", () => {
    const report = analyzeOuterBodiesPack(makeOuterBodiesDoc());
    expect(report.bodies).toHaveLength(3);
    expect(report.planetCount).toBe(1);
    expect(report.moonCount).toBe(1);
    expect(report.clusterCount).toBe(1);
    expect(report.warnings).toHaveLength(0);

    const byId = indexBodiesById(report.bodies);
    const ceres = byId.ceres_halo!;
    const uranus = byId.uranus!;
    const europa = byId.europa!;
    expect(europa.heliocentricAu).toBeCloseTo(5.2085, 3);
    expect(europa.isStaticElement).toBe(true);

    const transit = computeFlipBurnTransit(ceres, uranus, 0, 500, byId);
    // Opposite sides at day 0 -> 2.866 + 20.025 = 22.891 AU
    expect(transit.distanceAu).toBeCloseTo(22.891, 2);
    expect(transit.durationDays).toBeGreaterThan(15);
    expect(transit.totalDeltaVKms).toBeGreaterThan(1000);
    expect(transit.synodicPeriodDays).toBeGreaterThan(1700);
    expect(transit.propellantMassFractionPct).toBeGreaterThan(20);
    expect(transit.drayPropellantNeedT).toBeGreaterThan(80);
    expect(transit.exceedsDrayTankage).toBe(true);

    // At 100 mg economy cruise over 22.89 AU, loaded Dray fits inside its 80t tankage
    const econBurn = computeFlipBurnTransit(ceres, uranus, 0, 100, byId);
    expect(econBurn.exceedsDrayTankage).toBe(false);
    expect(econBurn.drayPropellantNeedT).toBeLessThan(80);

    // Optimal launch window over a synodic cycle finds conjunction and saves transit days
    const window = findOptimalTransitWindow(ceres, uranus, 0, 0, 500, byId);
    expect(window.minDistanceAu).toBeLessThan(18);
    expect(window.savingsDays).toBeGreaterThan(1.5);
  });

  it("computes parent-relative Jovian moon positions, separation, and Neptune-Triton coupling", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {
        europa: {
          kind: "body",
          def: {
            outer_kind: "moon",
            parent: "jupiter",
            orbit_au: 0.00449,
            period_days: 3.554,
            phase_deg_at_epoch: 104.244,
            epoch_ic: 74152540800,
            radius_km: 1561,
            surface_mg: 131,
            elements: [[73794240000, 0.00448, 0.0096, 2.05, 349.2, 205.3, 43.4, 101.3]],
          },
        },
        ganymede: {
          kind: "body",
          def: {
            outer_kind: "moon",
            parent: "jupiter",
            orbit_au: 0.007153,
            period_days: 7.155,
            phase_deg_at_epoch: 234.228,
            epoch_ic: 74152540800,
            radius_km: 2631,
            surface_mg: 143,
            elements: [[73794240000, 0.00715, 0.0015, 2.0, 335.1, 177.7, 81.2, 50.3]],
          },
        },
        neptune: {
          kind: "body",
          def: {
            outer_kind: "planet",
            orbit_au: 29.911617,
            period_days: 60418.865,
            phase_deg_at_epoch: 351.512,
            epoch_ic: 74152540800,
            radius_km: 24622,
            surface_mg: 1115,
            elements: [[73794240000, 29.91, 0.009, 1.77, 131.7, 273.2, 260.0, 0.006]],
          },
        },
        triton: {
          kind: "body",
          def: {
            outer_kind: "moon",
            parent: "neptune",
            orbit_au: 0.002371,
            period_days: 5.877,
            phase_deg_at_epoch: 12.818,
            epoch_ic: 74152540800,
            radius_km: 1353,
            surface_mg: 78,
            elements: [[73794240000, 0.00237, 0.0001, 156.8, 177.6, 220.4, 30.0, 61.2]],
          },
        },
      },
    };
    const report = analyzeOuterBodiesPack(doc);
    const byId = indexBodiesById(report.bodies);

    // At day +500, Europa and Ganymede stay within 0.012 AU of each other around Jupiter
    const localHop = computeFlipBurnTransit(byId.europa!, byId.ganymede!, 500, 500, byId);
    expect(localHop.sameParentSystem).toBe(true);
    expect(localHop.distanceAu).toBeLessThan(0.013);
    expect(localHop.durationDays).toBeLessThan(1.0);
    expect(localHop.synodicPeriodDays).toBeCloseTo(7.1, 0);

    // Triton stays anchored to Neptune's authored position in the same document
    const nepPos = bodyPositionAuAtDay(byId.neptune!, 250, byId);
    const triPos = bodyPositionAuAtDay(byId.triton!, 250, byId);
    expect(Math.hypot(triPos.xAu - nepPos.xAu, triPos.yAu - nepPos.yAu)).toBeCloseTo(0.002371, 5);
    const nepHop = computeFlipBurnTransit(byId.neptune!, byId.triton!, 250, 500, byId);
    expect(nepHop.sameParentSystem).toBe(true);
    expect(nepHop.synodicPeriodDays).toBeNull();
  });

  it("audits canonical Rust outer_bodies schema rules and repairs broken clusters, epochs, and periods in one click", () => {
    const cleanAudit = auditOuterBodiesPack(makeOuterBodiesDoc());
    expect(cleanAudit.errorCount).toBe(0);
    expect(cleanAudit.warningCount).toBe(0);
    expect(cleanAudit.healthScore).toBe(100);

    const brokenDoc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {
        bad_cluster: {
          kind: "body",
          def: {
            outer_kind: "asteroid_cluster",
            orbit_au: 4.0,
            period_days: 0,
            phase_deg_at_epoch: 12,
            radius_km: 0,
            surface_mg: 0,
            zone: "outer_rim",
            ore_families: ["unobtainium"],
            spectral_classes: ["x_type"],
            elements: [
              [73809878400, 4.0, 0.05, 5.0, 0, 0, 10, 0.1],
              [73794240000, 4.0, 0.05, 5.0, 0, 0, 5, 0.1],
              [73794240000, 4.0, 0.05, 5.0, 0, 0, 5, 0.1],
            ],
          },
        },
        orphan_moon: {
          kind: "body",
          def: {
            outer_kind: "moon",
            parent: "planet_x",
            orbit_au: 0.01,
            period_days: 4.5,
            phase_deg_at_epoch: 0,
            epoch_ic: 73794240000,
            radius_km: 1200,
            surface_mg: 90,
            elements: [[73794240000, 0.01, 0.0, 0.0, 0, 0, 0, 80]],
          },
        },
      },
    };

    const badAudit = auditOuterBodiesPack(brokenDoc);
    expect(badAudit.findings.some((f) => f.code === "NON_POSITIVE_PERIOD")).toBe(true);
    expect(badAudit.findings.some((f) => f.code === "NON_MONOTONIC_ELEMENTS")).toBe(true);
    expect(badAudit.findings.some((f) => f.code === "UNKNOWN_PARENT")).toBe(true);
    expect(badAudit.findings.some((f) => f.code === "INVALID_CLUSTER_ZONE")).toBe(true);
    expect(badAudit.findings.some((f) => f.code === "UNKNOWN_ORE_FAMILY")).toBe(true);

    const repaired = repairOuterBodiesMetadata(brokenDoc);
    expect(repaired.fixedCount).toBeGreaterThanOrEqual(7);
    expect(repaired.repairedPeriods).toBe(1);
    expect(repaired.normalizedZones).toBe(1);
    expect(repaired.seededOres).toBe(1);
    expect(repaired.seededSpectrals).toBe(1);
    expect(repaired.strippedUnknownTags).toBe(2);
    expect(repaired.fixedEpochs).toBeGreaterThanOrEqual(2);

    const postAudit = auditOuterBodiesPack(repaired.doc);
    // Only the unrepairable UNKNOWN_PARENT ('planet_x') remains
    expect(postAudit.findings.map((f) => f.code)).toEqual(["UNKNOWN_PARENT"]);
    const rep = analyzeOuterBodiesPack(repaired.doc);
    const fixedCluster = rep.bodies.find((b) => b.id === "bad_cluster")!;
    expect(fixedCluster.periodDays).toBeCloseTo(365.256 * Math.pow(4.0, 1.5), 1);
    expect(fixedCluster.zone).toBe("frontier");
    expect(fixedCluster.oreFamilies).toEqual(["ice_ore", "metal_ore"]);
    expect(fixedCluster.spectralClasses).toEqual(["c_type", "s_type"]);
    expect(fixedCluster.elementCount).toBe(2);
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

  it("resolves in-document parent orbit_au when classifying repaired asteroid cluster zones", () => {
    const customParentDoc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {
        planet_nine: {
          kind: "body",
          def: {
            outer_kind: "planet",
            orbit_au: 6.5,
            period_days: 6050,
            phase_deg_at_epoch: 0,
            epoch_ic: 73794240000,
            radius_km: 18000,
            surface_mg: 900,
            elements: [[73794240000, 6.5, 0.02, 1.0, 0, 0, 0, 0.05]],
          },
        },
        nine_ring: {
          kind: "body",
          def: {
            outer_kind: "asteroid_cluster",
            parent: "planet_nine",
            orbit_au: 0.02,
            period_days: 5.0,
            phase_deg_at_epoch: 0,
            epoch_ic: 73794240000,
            radius_km: 400,
            surface_mg: 1,
            elements: [[73794240000, 0.02, 0.01, 0.5, 0, 0, 0, 72.0]],
          },
        },
      },
    };
    const repaired = repairOuterBodiesMetadata(customParentDoc);
    const rep = analyzeOuterBodiesPack(repaired.doc);
    const ring = rep.bodies.find((b) => b.id === "nine_ring")!;
    expect(ring.zone).toBe("frontier");
    expect(auditOuterBodiesPack(repaired.doc).healthScore).toBe(100);
  });

  it("scores shipped outer_bodies.json 100% Grade A and heals empty or broken packs in 1 click", () => {
    const shippedPath = path.resolve(
      process.cwd(),
      "..",
      "crates",
      "tacsim",
      "content",
      "sky",
      "outer_bodies.json",
    );
    const shippedDoc = JSON.parse(readFileSync(shippedPath, "utf8")) as JsonValue;
    const shippedReady = analyzeOuterBodiesReadiness(shippedDoc);
    expect(shippedReady.readinessScore).toBe(100);
    expect(shippedReady.readinessGrade).toBe("A");
    expect(shippedReady.readyForRelease).toBe(true);
    expect(shippedReady.autoFixableCount).toBe(0);
    expect(shippedReady.coveredOreFamilies).toEqual([
      "ice_ore",
      "carbon_ore",
      "metal_ore",
      "strategic_ore",
    ]);
    expect(shippedReady.coveredSpectralClasses).toEqual(["c_type", "s_type", "m_type"]);
    expect(healOuterBodiesPack(shippedDoc).totalChanges).toBe(0);

    // Empty pack synthesizes all 4 canonical archetypes and reaches 100% Grade A
    const emptyDoc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {},
    };
    const emptyBefore = analyzeOuterBodiesReadiness(emptyDoc);
    expect(emptyBefore.totalErrorCount).toBe(1);
    expect(emptyBefore.findings.some((f) => f.code === "EMPTY_OUTER_BODIES_PACK")).toBe(true);

    const emptyHeal = healOuterBodiesPack(emptyDoc);
    expect(emptyHeal.synthesizedPresets).toBe(4);
    expect(emptyHeal.afterReadiness.readinessScore).toBe(100);
    expect(emptyHeal.afterReadiness.readinessGrade).toBe("A");
    expect(emptyHeal.afterReadiness.readyForRelease).toBe(true);
    expect(emptyHeal.afterReadiness.autoFixableCount).toBe(0);
    expect(healOuterBodiesPack(emptyHeal.doc).totalChanges).toBe(0);
  });
});
