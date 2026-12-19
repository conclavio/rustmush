import { describe, expect, it } from "vitest";
import {
  analyzeAmmunition,
  analyzeComputeCore,
  analyzePowerPlant,
  analyzeResolution,
  evaluateResolutionShot,
} from "./ballistics-power-studio";

describe("ballistics-power-studio", () => {
  it("evaluates direct-fire resolution hit curves with p_min/p_max clamps and monotonicity checks", () => {
    const res = analyzeResolution({
      label: "Stock direct-fire",
      hit_curve: [
        [0, 0],
        [250, 50],
        [500, 150],
        [1000, 350],
        [2000, 600],
        [16000, 980],
      ],
      error_terms: { shooter_speed: 1000, target_lateral_speed: 800, gunnery: 1000, sensor_condition: 500 },
      p_min: 10,
      p_max: 950,
    });
    expect(res.warnings).toEqual([]);

    // Stock tank 350 cm front at 1000 m vs 3 mrad cone -> 3.5 mrad, x = 1167 -> ~39.2%
    const shot1km = evaluateResolutionShot(res, 350, 1000, 3.0);
    expect(shot1km.angularSizeMrad).toBe(3.5);
    expect(shot1km.xRatio).toBe(1167);
    expect(shot1km.clampedPermille).toBeGreaterThan(380);
    expect(shot1km.clampedPermille).toBeLessThan(410);

    // Point-blank clamps at p_max (950)
    const pb = evaluateResolutionShot(res, 400, 50, 1.0);
    expect(pb.clampedPermille).toBe(950);
  });

  it("analyzes ammunition breach rounds, compute core capabilities, and power plant tiers", () => {
    const ammo = analyzeAmmunition({
      label: "105 mm HE",
      damage: 120,
      penetration_class: "he",
      count_per_load: 24,
    });
    expect(ammo.totalLoadDamage).toBe(2880);
    expect(ammo.benchmarks.find((b) => b.plateLabel === "Tank Front")?.roundsToBreach).toBe(4);
    expect(ammo.warnings).toEqual([]);

    const core = analyzeComputeCore({ label: "command core", class: "III", governed: false });
    expect(core.governed).toBe(false);
    expect(core.spec.opsPerThink).toBe(4500);
    expect(core.spec.memoryKeys).toBe(128);

    const plant = analyzePowerPlant({
      label: "hauler power plant",
      mass_kg: 30000,
      states: ["off", "starting", "online"],
    });
    expect(plant.massTons).toBe(30);
    expect(plant.sizeTier).toBe("Orbital Hauler");
    expect(plant.warnings).toEqual([]);
  });

  it("flags negative error_terms, out-of-range p_min/p_max & knots, and duplicate power plant states", () => {
    const badRes = analyzeResolution({
      label: "Out-of-bounds",
      p_min: -5,
      p_max: 1200,
      hit_curve: [
        [-10, 0],
        [1000, 500],
      ],
      error_terms: { shooter_speed: -20, target_lateral_speed: 800, gunnery: 1000, sensor_condition: 500 },
    });
    expect(badRes.warnings.some((w) => w.includes("p_min"))).toBe(true);
    expect(badRes.warnings.some((w) => w.includes("p_max"))).toBe(true);
    expect(badRes.warnings.some((w) => w.includes("knot #0"))).toBe(true);
    expect(badRes.warnings.some((w) => w.includes("shooterSpeed"))).toBe(true);

    const dupPlant = analyzePowerPlant({
      label: "Dup Plant",
      mass_kg: 500,
      states: ["off", "starting", "online", "online"],
    });
    expect(dupPlant.warnings.some((w) => w.includes("duplicate"))).toBe(true);
  });
});
