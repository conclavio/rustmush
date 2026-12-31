import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { auditGroundWeaponDef } from "./ground-weapon-audit";
import { layGunCatalog } from "./shipped-guns";
import {
  SHIPPED_WEAPON_BENCHMARKS,
  WEAPON_ROLE_PRESETS,
  analyzeWeaponThermalEnvelope,
  applyWeaponRolePreset,
  compareWeaponDefs,
  evaluateWeaponHitAtRange,
} from "./weapon-compare";

describe("weapon-compare presets and hit-curve comparison", () => {
  it("applies every weapon role preset cleanly while preserving id/label/ammunition and passing ground weapon audit", () => {
    const basePack: JsonValue = {
      manifest: { id: "tacsim.weapon.custom", kind: "rules", version: 1, requires: [], digest: "0".repeat(64) },
      entries: {
        "tacsim.weapon.custom": {
          kind: "weapon",
          def: {
            label: "Custom Prototype",
            ammunition: "tacsim.ammo.apfsds_105",
            delivery: "direct",
            cycle_ms: 10000,
            burst_rounds: 1,
            muzzle_speed_cms: 120000,
            heat_per_shot: 10,
            bands: [{ max_range_cm: 100000, dispersion_mrad: 4 }],
          },
        },
      },
    };

    for (const preset of WEAPON_ROLE_PRESETS) {
      const next = applyWeaponRolePreset(basePack, "tacsim.weapon.custom", preset.id) as {
        entries: Record<string, { def: Record<string, unknown> }>;
      };
      const def = next.entries["tacsim.weapon.custom"]!.def;
      expect(def.label).toBe("Custom Prototype");
      // A beam does not fire a shell, so the beam preset brings its own charge.
      expect(def.ammunition).toBe(
        preset.delivery === "beam" ? "tacsim.ammunition.laser_charge" : "tacsim.ammo.apfsds_105",
      );
      expect(def.delivery).toBe(preset.delivery);
      expect(def.cycle_ms).toBe(preset.cycleMs);
      expect(auditGroundWeaponDef(def as JsonValue).errorCount).toBe(0);
    }
  });

  it("adds no heat with a direct-fire preset, and takes a beam's charge out of a gun that fires shells", () => {
    const read = (file: string): JsonValue =>
      JSON.parse(
        fs.readFileSync(path.resolve(process.cwd(), "../crates/tacsim/content/weapons", file), "utf8"),
      ) as JsonValue;
    const defOf = (doc: JsonValue, id: string): Record<string, unknown> =>
      (doc as unknown as { entries: Record<string, { def: Record<string, unknown> }> }).entries[id]!.def;
    for (const preset of WEAPON_ROLE_PRESETS.filter((p) => p.delivery === "direct")) {
      const cannon = defOf(
        applyWeaponRolePreset(read("cannon_105.json"), "tacsim.weapon.cannon_105", preset.id),
        "tacsim.weapon.cannon_105",
      );
      expect(cannon.heat_per_shot, preset.id).toBe(0);
      expect(cannon.ammunition).toBe("tacsim.ammunition.he_105");
      const laser = defOf(
        applyWeaponRolePreset(read("laser_mk1.json"), "tacsim.weapon.laser_mk1", preset.id),
        "tacsim.weapon.laser_mk1",
      );
      expect(laser.ammunition, preset.id).toBe(preset.ammunition);
      expect(preset.ammunition).not.toBe("tacsim.ammunition.laser_charge");
    }
  });

  it("knows a new beam charge from the pack that declares it", () => {
    const gun = "tacsim.weapon.laser_mk2";
    const charge = "tacsim.ammunition.pulse_mk2";
    const laserPack = (delivery: string): JsonValue => ({
      entries: { [gun]: { kind: "weapon", def: { label: "Laser", ammunition: charge, delivery, bands: [] } } },
    });
    const ammoAfter = (doc: JsonValue, preset: string, guns?: ReturnType<typeof layGunCatalog>): unknown =>
      (applyWeaponRolePreset(doc, gun, preset, guns) as { entries: Record<string, { def: Record<string, unknown> }> })
        .entries[gun]!.def.ammunition;
    const guns = layGunCatalog([
      { entries: { [charge]: { kind: "ammunition", def: { penetration_class: "beam" } } } },
    ]);
    expect(ammoAfter(laserPack("beam"), "beam_laser", guns)).toBe(charge);
    expect(ammoAfter(laserPack("beam"), "tank_cannon", guns)).toBe("tacsim.ammunition.he_105");
    // The charge tells, and not the delivery that an earlier edit left behind.
    expect(ammoAfter(laserPack("direct"), "beam_laser", guns)).toBe(charge);
    // Nobody here has the charge's pack, so the gun's own delivery tells.
    expect(ammoAfter(laserPack("beam"), "beam_laser")).toBe(charge);
    expect(ammoAfter(laserPack("beam"), "tank_cannon")).toBe("tacsim.ammunition.he_105");
  });

  it("reads every benchmark from its shipped pack", () => {
    const dir = path.resolve(process.cwd(), "../crates/tacsim/content/weapons");
    const shipped = fs.readdirSync(dir).flatMap((file) =>
      Object.entries(
        (JSON.parse(fs.readFileSync(path.join(dir, file), "utf8")) as {
          entries: Record<string, { def: { label: string } }>;
        }).entries,
      ).map(([id, e]) => ({ id, label: e.def.label, def: e.def })),
    );
    expect(SHIPPED_WEAPON_BENCHMARKS).toEqual(shipped);
    for (const { id, label, def } of shipped) {
      const r = compareWeaponDefs(def as unknown as JsonValue, label, id);
      expect([r.leftMaxRangeM, r.leftRpm, r.leftHeatPerMin], id).toEqual([
        r.rightMaxRangeM,
        r.rightRpm,
        r.rightHeatPerMin,
      ]);
    }
  });

  it("compares active weapon against both shipped Doc 49 benchmarks and pack sibling weapons", () => {
    const railDef: JsonValue = {
      label: "Railgun Mk2",
      delivery: "direct",
      cycle_ms: 15000,
      burst_rounds: 1,
      muzzle_speed_cms: 240000,
      heat_per_shot: 28,
      bands: [
        { max_range_cm: 100000, dispersion_mrad: 1 },
        { max_range_cm: 320000, dispersion_mrad: 4 },
      ],
    };
    const report = compareWeaponDefs(railDef, "Railgun Mk2", "tacsim.weapon.cannon_105", null, 3.5);
    expect(report.leftMaxRangeM).toBe(3200);
    expect(report.rightMaxRangeM).toBe(3000);
    expect(report.samples).toHaveLength(8);
    expect(report.leftHit1000).toBeGreaterThanOrEqual(report.rightHit1000);
    expect(evaluateWeaponHitAtRange(railDef, 3500, 3.5).inRange).toBe(false);

    // Sibling weapon in same pack takes precedence over benchmark fallback
    const packDoc: JsonValue = {
      entries: {
        "weapon.sibling": {
          kind: "weapon",
          def: {
            label: "Short Carbine",
            delivery: "direct",
            cycle_ms: 5000,
            burst_rounds: 3,
            muzzle_speed_cms: 80000,
            heat_per_shot: 4,
            bands: [{ max_range_cm: 60000, dispersion_mrad: 10 }],
          },
        },
      },
    };
    const siblingReport = compareWeaponDefs(railDef, "Railgun Mk2", "weapon.sibling", packDoc, 3.5);
    expect(siblingReport.rightLabel).toBe("Short Carbine");
    expect(siblingReport.rightMaxRangeM).toBe(600);
    expect(siblingReport.rightHit1000).toBe(0);
  });

  it("simulates the thermal duty cycle on the units that mount the gun and matches the shipped peers", () => {
    const laserPack: JsonValue = {
      manifest: { id: "tacsim.pack.laser", version: 1 },
      entries: {
        "tacsim.weapon.laser_exp": {
          kind: "weapon",
          def: {
            label: "Experimental Pulse Laser",
            delivery: "beam",
            cycle_ms: 5000,
            burst_rounds: 1,
            muzzle_speed_cms: 0,
            heat_per_shot: 20,
            ammunition: "tacsim.ammunition.laser_charge",
            bands: [
              { max_range_cm: 120000, dispersion_mrad: 2 },
              { max_range_cm: 240000, dispersion_mrad: 4 },
            ],
          },
        },
      },
    };
    const laserDef = (laserPack as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.laser_exp"]!.def;
    const beforeLaser = analyzeWeaponThermalEnvelope(laserDef, 3.5);
    expect(beforeLaser.theoreticalPullsPerMin).toBe(12);
    // The two shipped ground units with heat hold 60 and cool 3 a second.
    expect(beforeLaser.heatCeiling).toBe(60);
    expect(beforeLaser.heatDissipationPerS).toBe(3);
    // The gun starts cold, so 9 pulls pass before the ceiling holds the tenth.
    expect(beforeLaser.sustainedPullsPerMin).toBe(11);
    expect(beforeLaser.thermalDutyCyclePct).toBe(91.7);
    expect(beforeLaser.overheatLockoutsPerMin).toBe(3);
    expect(beforeLaser.peakHeat).toBe(60);
    expect(beforeLaser.thermalStatus).toBe("throttled");
    expect(beforeLaser.closestBenchmarkId).toBe("tacsim.weapon.laser_mk1");
    // Lockout is what the shipped laser is meant to do, so it costs no points.
    expect(beforeLaser.balanceScore).toBeGreaterThanOrEqual(90);

    // 15 heat a pull every 5 s is what 3 a second carries away.
    const cooler = analyzeWeaponThermalEnvelope({
      ...(laserDef as Record<string, JsonValue>),
      heat_per_shot: 15,
    });
    expect(cooler.thermalDutyCyclePct).toBe(100);

    // The budget follows the unit that mounts the gun.
    const guns = layGunCatalog([
      {
        manifest: { id: "tacsim.pack.cold_tank", version: 1 },
        entries: {
          "tacsim.unit.cold_tank": {
            kind: "unit",
            def: {
              heat_max: 100,
              heat_dissipation_per_s: 4,
              components: [
                { id: "g", role: { kind: "weapon", weapon: "tacsim.weapon.laser_exp" } },
              ],
            },
          },
        },
      },
    ]);
    const mounted = analyzeWeaponThermalEnvelope(laserDef, 3.5, "tacsim.weapon.laser_exp", guns);
    expect([mounted.heatBudgetUnitId, mounted.heatCeiling, mounted.heatDissipationPerS]).toEqual([
      "tacsim.unit.cold_tank",
      100,
      4,
    ]);
    expect(mounted.thermalDutyCyclePct).toBe(100);

    // A single pull above the ceiling never fires. The burst does not multiply the heat.
    const lockoutPack: JsonValue = {
      manifest: { id: "tacsim.pack.hot_ac", version: 1 },
      entries: {
        "tacsim.weapon.hot_ac": {
          kind: "weapon",
          def: {
            label: "Overheated Autocannon",
            delivery: "direct",
            cycle_ms: 4000,
            burst_rounds: 4,
            muzzle_speed_cms: 110000,
            heat_per_shot: 61,
            ammunition: "tacsim.ammunition.ap_30",
            bands: [
              { max_range_cm: 80000, dispersion_mrad: 5 },
              { max_range_cm: 150000, dispersion_mrad: 10 },
            ],
          },
        },
      },
    };
    const lockDef = (lockoutPack as { entries: Record<string, { def: JsonValue }> }).entries["tacsim.weapon.hot_ac"]!.def;
    const beforeLock = analyzeWeaponThermalEnvelope(lockDef, 3.5);
    expect(beforeLock.singlePullLockout).toBe(true);
    expect(beforeLock.thermalStatus).toBe("lockout");
    expect(beforeLock.sustainedPullsPerMin).toBe(0);
    expect(beforeLock.thermalDutyCyclePct).toBe(0);
    expect(beforeLock.closestBenchmarkId).toBe("tacsim.weapon.autocannon_30");

    const burst = analyzeWeaponThermalEnvelope(
      { ...(lockDef as Record<string, JsonValue>), heat_per_shot: 18 },
      3.5,
    );
    expect(burst.heatPerPull).toBe(18);
    expect(burst.singlePullLockout).toBe(false);
  });
});
