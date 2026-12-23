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
  OUTER_BODY_PRESETS,
  addOuterBody,
  duplicateOuterBody,
  stampOuterBodyPreset,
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

const SHIPPED = JSON.parse(
  readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/sky/outer_bodies.json"), "utf8"),
) as JsonValue;

/** The pack above with a summary that says what each table says. */
function makeSoundOuterBodiesDoc(): JsonValue {
  return healOuterBodiesPack(makeOuterBodiesDoc()).doc;
}

function defOf(doc: JsonValue, id: string): Record<string, JsonValue> {
  return (doc as { entries: Record<string, { def: Record<string, JsonValue> }> }).entries[id]!.def;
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

  it("finds what the server refuses in a broken pack, and the heal changes only that", () => {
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

    const codes = auditOuterBodiesPack(brokenDoc).findings.map((f) => f.code);
    for (const code of [
      "NON_POSITIVE_PERIOD",
      "NON_MONOTONIC_ELEMENTS",
      "MISSING_EPOCH_IC",
      "UNKNOWN_PARENT",
      "INVALID_CLUSTER_ZONE",
      "UNKNOWN_ORE_FAMILY",
    ]) {
      expect(codes).toContain(code);
    }

    const healed = healOuterBodiesPack(brokenDoc);
    // Nobody can say which body "planet_x" was meant to be, so the author mends it.
    expect(auditOuterBodiesPack(healed.doc).findings.filter((f) => f.severity === "error").map((f) => f.code)).toEqual([
      "UNKNOWN_PARENT",
    ]);
    expect(healed.afterReadiness.autoFixableCount).toBe(0);
    const cluster = defOf(healed.doc, "bad_cluster");
    expect(cluster.elements).toHaveLength(2);
    expect(cluster.epoch_ic).toBe(73794240000);
    expect(cluster.period_days).toBe(3600);
    expect(defOf(healed.doc, "orphan_moon").parent).toBe("planet_x");
    // The loader takes any zone, ore family or spectral class, so the heal leaves the author's words.
    expect(cluster.zone).toBe("outer_rim");
    expect(cluster.ore_families).toEqual(["unobtainium"]);
    expect(cluster.spectral_classes).toEqual(["x_type"]);
    expect(healOuterBodiesPack(healed.doc).totalChanges).toBe(0);

    // A moon of a moon goes to the planet of that moon.
    const nested = addOuterBody(SHIPPED, { id: "ganymede_moonlet", outerKind: "moon", parent: "ganymede" }).doc;
    expect(analyzeOuterBodiesReadiness(nested).autoFixableCount).toBe(1);
    expect(defOf(healOuterBodiesPack(nested).doc, "ganymede_moonlet").parent).toBe("jupiter");
  });

  it("names a parent that the server does not know", () => {
    // The server knows only Jupiter and Saturn outside the pack.
    const added = addOuterBody(SHIPPED, { id: "deimos", outerKind: "moon", parent: "mars" });
    expect(auditOuterBodiesPack(added.doc).findings.map((f) => f.code)).toEqual(["UNKNOWN_PARENT"]);
  });

  it("holds a body's summary to its elements table, as the server does", () => {
    expect(auditOuterBodiesPack(SHIPPED).findings).toEqual([]);
    for (const [field, value] of [
      ["orbit_au", 2.9],
      ["phase_deg_at_epoch", 296.377],
      ["period_days", 1720],
    ] as const) {
      const doc = structuredClone(SHIPPED);
      const shipped = defOf(doc, "ceres_halo")[field] as number;
      defOf(doc, "ceres_halo")[field] = value;
      expect(auditOuterBodiesPack(doc).findings.map((f) => f.code), field).toEqual(["ELEMENTS_DISAGREE"]);
      expect(analyzeOuterBodiesReadiness(doc).readyForRelease).toBe(false);
      const healed = healOuterBodiesPack(doc);
      expect(healed.totalChanges).toBe(1);
      expect(Math.abs((defOf(healed.doc, "ceres_halo")[field] as number) - shipped)).toBeLessThan(shipped * 0.005);
    }
  });

  it("keeps the summary and the table in step when a body is added, stamped, duplicated or edited", () => {
    const errors = (doc: JsonValue) => auditOuterBodiesPack(doc).findings.filter((f) => f.severity === "error");
    for (const outerKind of ["planet", "moon", "asteroid_cluster"]) {
      expect(errors(addOuterBody(SHIPPED, { outerKind }).doc), outerKind).toEqual([]);
    }
    for (const p of OUTER_BODY_PRESETS) {
      const stamped = stampOuterBodyPreset(SHIPPED, p.id);
      expect(errors(stamped.doc), p.id).toEqual([]);
      const edited = updateOuterBodyMetadata(stamped.doc, stamped.bodyId, {
        orbitAu: 4.25,
        periodDays: 3100,
        phaseDegAtEpoch: 200,
      });
      expect(errors(edited), p.id).toEqual([]);
      expect(defOf(edited, stamped.bodyId).elements).toEqual([
        [74152540800, 4.25, 0, 0, 0, 0, 200, 0.116129032],
      ]);
    }
    for (const id of Object.keys((SHIPPED as { entries: object }).entries)) {
      const copy = duplicateOuterBody(SHIPPED, id);
      expect(errors(copy.doc), id).toEqual([]);
      expect(defOf(copy.doc, copy.bodyId).elements).toHaveLength(1);
    }
  });

  it("leaves the orbit of a body with many rows to its table", () => {
    const edited = updateOuterBodyMetadata(SHIPPED, "ceres_halo", {
      orbitAu: 4,
      periodDays: 10,
      phaseDegAtEpoch: 1,
      recalcKeplerPeriod: true,
      radiusKm: 510,
    });
    const expected = structuredClone(SHIPPED);
    defOf(expected, "ceres_halo").radius_km = 510;
    expect(edited).toEqual(expected);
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

  it("has nothing to say about the shipped pack, and never adds a body to a pack", () => {
    const shippedReady = analyzeOuterBodiesReadiness(SHIPPED);
    expect(shippedReady.readinessScore).toBe(100);
    expect(shippedReady.readyForRelease).toBe(true);
    expect(shippedReady.autoFixableCount).toBe(0);
    expect(shippedReady.coveredOreFamilies).toEqual([
      "ice_ore",
      "carbon_ore",
      "metal_ore",
      "strategic_ore",
    ]);
    expect(shippedReady.coveredSpectralClasses).toEqual(["c_type", "s_type", "m_type"]);
    const healed = healOuterBodiesPack(SHIPPED);
    expect(healed.totalChanges).toBe(0);
    expect(healed.doc).toEqual(SHIPPED);

    // A pack that lacks ore families, zones and kinds gets advice and no change.
    const sound = makeSoundOuterBodiesDoc();
    const advice = analyzeOuterBodiesReadiness(sound);
    expect(advice.totalWarningCount).toBeGreaterThan(0);
    expect(advice.autoFixableCount).toBe(0);
    expect(healOuterBodiesPack(sound).doc).toEqual(sound);

    const emptyDoc: JsonValue = {
      manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
      entries: {},
    };
    expect(analyzeOuterBodiesReadiness(emptyDoc).findings.map((f) => f.code)).toEqual([
      "EMPTY_OUTER_BODIES_PACK",
    ]);
    expect(healOuterBodiesPack(emptyDoc).doc).toEqual(emptyDoc);
  });
});
