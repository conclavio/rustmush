import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeAmmunition,
  analyzeBallisticsPowerPackReadiness,
  analyzeComputeCore,
  analyzePowerPlant,
  analyzeResolution,
  RESOLUTION_CURVE_PRESETS,
  buildResolutionPresetPatch,
  normalizeResolutionCurve,
  auditCatalogBallisticsPowerSuite,
  evaluateResolutionShot,
  healBallisticsPowerPack,
  isBallisticsPowerPackDoc,
  type BallisticsPowerCatalogPackInput,
} from "./ballistics-power-studio";
import { SHIPPED_GUNS } from "./shipped-guns";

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

  it("scores all 8 shipped resolution, ammunition, cores, and plants packs 100% Grade A and adds no stock entry to a small pack", () => {
    const relPaths = [
      "resolution.json",
      "ammunition/ap_30.json",
      "ammunition/ball_762.json",
      "ammunition/he_105.json",
      "ammunition/laser_charge.json",
      "ammunition/missile_round.json",
      "cores/cores.json",
      "plants/plants.json",
    ];
    for (const rel of relPaths) {
      const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", rel);
      const doc = JSON.parse(readFileSync(full, "utf8")) as JsonValue;
      const ready = analyzeBallisticsPowerPackReadiness(doc);
      expect(ready.readinessScore, rel).toBe(100);
      expect(ready.grade, rel).toBe("A");
      expect(ready.readyForRelease, rel).toBe(true);
      expect(ready.autoFixableCount, rel).toBe(0);
      expect(healBallisticsPowerPack(doc).changed, rel).toBe(false);
    }

    const emptyDoc: JsonValue = {
      manifest: { id: "tacsim.pack.empty_bp", version: 1, kind: "rules_definition" },
      entries: {},
    };
    expect(healBallisticsPowerPack(emptyDoc)).toMatchObject({ changed: false, doc: emptyDoc });

    // One new core is a sound pack: coverage of the classes is for the whole catalog to judge.
    const oneCore: JsonValue = {
      manifest: { id: "tacsim.pack.my_core", version: 1, kind: "rules_definition" },
      entries: { "mod.core.probe": { kind: "core", def: { label: "Probe core", class: "II" } } },
    };
    const one = analyzeBallisticsPowerPackReadiness(oneCore);
    expect(one.findings).toEqual([]);
    expect(one.missingCoreClasses).toEqual(["I", "III"]);
    expect(one.readyForRelease).toBe(true);
    expect(healBallisticsPowerPack(oneCore)).toMatchObject({ changed: false, doc: oneCore });
  });

  it("leaves every value the loader takes as it is", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.odd", version: 1, kind: "rules_definition" },
      entries: {
        "mod.resolution.odd": {
          kind: "resolution",
          def: {
            label: "Odd table",
            hit_curve: [[0, 0], [1000, 500]],
            error_terms: {
              shooter_speed: 10000,
              target_lateral_speed: 9000,
              gunnery: 0,
              sensor_condition: 7000,
              beam_attenuation: 2500,
            },
            p_min: 500,
            p_max: 500,
          },
        },
        "mod.ammunition.odd": {
          kind: "ammunition",
          def: { label: "Odd round", damage: 3, penetration_class: "tandem", count_per_load: 1 },
        },
        "mod.ammunition.weak_beam": {
          kind: "ammunition",
          def: { label: "Weak charge", damage: 3, penetration_class: "beam", count_per_load: 1 },
        },
        "mod.plant.small": {
          kind: "plant",
          def: { label: "Small plant", mass_kg: 20, states: ["online"] },
        },
      },
    };
    const report = analyzeBallisticsPowerPackReadiness(doc);
    expect(report.totalErrors).toBe(0);
    expect(report.autoFixableCount).toBe(0);
    expect(healBallisticsPowerPack(doc)).toMatchObject({ changed: false, doc });
  });

  it("keeps beam attenuation through a preset and a normalize, and clamps weights at the loader's limit", () => {
    const def = {
      label: "Beam table",
      hit_curve: [[0, 0], [1000, 500]],
      error_terms: {
        shooter_speed: 12000,
        target_lateral_speed: 9000,
        gunnery: 1000,
        sensor_condition: 500,
        beam_attenuation: 2500,
      },
      p_min: 10,
      p_max: 950,
    };
    expect(analyzeResolution(def).errorTerms.beamAttenuation).toBe(2500);
    expect(analyzeResolution({ ...def, error_terms: {} }).errorTerms.beamAttenuation).toBe(1000);
    const fixed = normalizeResolutionCurve(def);
    expect(fixed.fixedCount).toBe(1);
    expect(fixed.patch.error_terms).toEqual({ ...def.error_terms, shooter_speed: 10000 });
    for (const preset of RESOLUTION_CURVE_PRESETS) {
      const patch = buildResolutionPresetPatch(preset.id, def.error_terms);
      expect((patch.error_terms as Record<string, number>).beam_attenuation, preset.id).toBe(2500);
    }
  });

  it("audits all 13 shipped ground support and weapon packs at Grade A 100% and guards empty suites", () => {
    const shippedPaths = [
      "resolution.json",
      "ammunition/ap_30.json",
      "ammunition/ball_762.json",
      "ammunition/he_105.json",
      "ammunition/laser_charge.json",
      "ammunition/missile_round.json",
      "cores/cores.json",
      "plants/plants.json",
      "weapons/autocannon_30.json",
      "weapons/cannon_105.json",
      "weapons/laser_mk1.json",
      "weapons/mg_coax.json",
      "weapons/missile_lr.json",
    ];
    const inputs: BallisticsPowerCatalogPackInput[] = shippedPaths.map((rel) => {
      const full = path.resolve(process.cwd(), "..", "crates", "tacsim", "content", rel);
      return { packId: rel, doc: JSON.parse(readFileSync(full, "utf8")) as JsonValue };
    });

    expect(isBallisticsPowerPackDoc(inputs[0]?.doc)).toBe(true);
    expect(isBallisticsPowerPackDoc(inputs[8]?.doc)).toBe(false);
    expect(isBallisticsPowerPackDoc(null)).toBe(false);

    const report = auditCatalogBallisticsPowerSuite(inputs);
    expect(report.totalSupportPacks).toBe(8);
    expect(report.readyPackCount).toBe(8);
    expect(report.blockedPackCount).toBe(0);
    expect(report.resolutionCount).toBe(1);
    expect(report.ammunitionCount).toBe(5);
    expect(report.coreCount).toBe(6);
    expect(report.plantCount).toBe(6);
    expect(report.coveredPenetrationClasses).toEqual(["ap", "ball", "beam", "he", "shaped"]);
    expect(report.coveredCoreClasses).toEqual(["I", "II", "III"]);
    expect(report.hasGovernedCore).toBe(true);
    expect(report.hasUngovernedCore).toBe(true);
    expect(report.coveredPlantTiers).toHaveLength(6);
    expect(report.totalWeaponsChecked).toBe(5);
    expect(report.linkedWeaponAmmoCount).toBe(5);
    expect(report.unresolvedWeaponAmmoCount).toBe(0);
    expect(report.unusedAmmoIds).toEqual([]);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(0);
    expect(report.suiteScore).toBe(100);
    expect(report.grade).toBe("A");
    expect(report.markdownReport).toContain("## Multi-Pack Ground Ballistics, Ammunition, Core & Plant Support Matrix");

    const emptyReport = auditCatalogBallisticsPowerSuite([]);
    expect(emptyReport.totalSupportPacks).toBe(0);
    expect(emptyReport.suiteScore).toBe(0);
    expect(emptyReport.grade).toBe("F");
    expect(emptyReport.findings.map((f) => f.code)).toEqual(["EMPTY_SUPPORT_SUITE"]);
  });

  const content = (rel: string): BallisticsPowerCatalogPackInput => ({
    packId: rel,
    doc: JSON.parse(readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content", rel), "utf8")) as JsonValue,
  });

  it("finds the ammunition of a staged gun in the shipped packs", () => {
    const report = auditCatalogBallisticsPowerSuite([
      content("ammunition/he_105.json"),
      content("weapons/laser_mk1.json"),
    ]);
    expect(report.findings.filter((f) => f.severity === "error")).toEqual([]);
    expect(report.linkedWeaponAmmoCount).toBe(1);
    expect(report.unusedAmmoIds).toEqual([]);

    // With no ammunition pack staged, the gun is still checked.
    const withCores = auditCatalogBallisticsPowerSuite([content("cores/cores.json"), content("weapons/laser_mk1.json")]);
    expect(withCores.linkedWeaponAmmoCount).toBe(1);
  });

  it("calls an unknown ammunition an error only when every pack was read", () => {
    const gun = content("weapons/laser_mk1.json");
    const doc = JSON.parse(JSON.stringify(gun.doc)) as { entries: Record<string, { def: Record<string, unknown> }> };
    Object.values(doc.entries)[0]!.def.ammunition = "tacsim.ammunition.nowhere";
    const inputs = [content("cores/cores.json"), { packId: gun.packId, doc: doc as unknown as JsonValue }];
    const codes = (unread: boolean) =>
      auditCatalogBallisticsPowerSuite(inputs, { ...SHIPPED_GUNS, unread })
        .findings.filter((f) => f.severity === "error")
        .map((f) => f.code);
    expect(codes(false)).toEqual(["UNKNOWN_WEAPON_AMMO_REF"]);
    expect(codes(true)).toEqual([]);
  });
});
