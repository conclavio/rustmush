import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { auditGroundWeaponDef } from "./ground-weapon-audit";
import {
  WEAPON_ROLE_PRESETS,
  analyzeWeaponThermalEnvelope,
  applyWeaponRolePreset,
  autoTuneWeaponThermalEnvelope,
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
      expect(def.ammunition).toBe("tacsim.ammo.apfsds_105");
      expect(def.delivery).toBe(preset.delivery);
      expect(def.cycle_ms).toBe(preset.cycleMs);
      expect(auditGroundWeaponDef(def as JsonValue).errorCount).toBe(0);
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
    expect(report.rightMaxRangeM).toBe(2000);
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

  it("simulates 60s discrete thermal duty-cycle, matches Doc 49 peers, and auto-tunes heat or cadence idempotently", () => {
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
    expect(beforeLaser.sustainedPullsPerMin).toBe(8);
    expect(beforeLaser.thermalDutyCyclePct).toBe(66.7);
    expect(beforeLaser.overheatLockoutsPerMin).toBe(4);
    expect(beforeLaser.peakHeat).toBe(60);
    expect(beforeLaser.thermalStatus).toBe("throttled");
    expect(beforeLaser.closestBenchmarkId).toBe("tacsim.weapon.laser_mk1");
    expect(beforeLaser.throughputRatioVsPeerPct).toBe(100);
    expect(beforeLaser.needsThermalTuning).toBe(true);

    const tunedHeat = autoTuneWeaponThermalEnvelope(laserPack, "tacsim.weapon.laser_exp", "preserve_cadence");
    expect(tunedHeat.tuned).toBe(true);
    expect(tunedHeat.nextHeatPerShot).toBe(10);
    expect(tunedHeat.nextCycleMs).toBe(5000);
    expect(tunedHeat.dutyCycleAfterPct).toBe(100);
    expect(autoTuneWeaponThermalEnvelope(tunedHeat.doc, "tacsim.weapon.laser_exp", "preserve_cadence").tuned).toBe(false);

    const tunedCycle = autoTuneWeaponThermalEnvelope(laserPack, "tacsim.weapon.laser_exp", "preserve_heat_per_shot");
    expect(tunedCycle.tuned).toBe(true);
    expect(tunedCycle.nextHeatPerShot).toBe(20);
    expect(tunedCycle.nextCycleMs).toBe(10000);
    expect(tunedCycle.dutyCycleAfterPct).toBe(100);

    // Single-pull lockout + CC.2 cycle floor violation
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
            heat_per_shot: 18,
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

    const fixedLock = autoTuneWeaponThermalEnvelope(lockoutPack, "tacsim.weapon.hot_ac", "preserve_cadence");
    expect(fixedLock.tuned).toBe(true);
    expect(fixedLock.nextCycleMs).toBe(5000);
    expect(fixedLock.nextHeatPerShot).toBe(2);
    expect(fixedLock.dutyCycleAfterPct).toBe(100);

    const fixedLockCycle = autoTuneWeaponThermalEnvelope(lockoutPack, "tacsim.weapon.hot_ac", "preserve_heat_per_shot");
    expect(fixedLockCycle.tuned).toBe(true);
    expect(fixedLockCycle.nextHeatPerShot).toBe(15);
    expect(fixedLockCycle.nextCycleMs).toBe(30000);
    expect(fixedLockCycle.dutyCycleAfterPct).toBe(100);
  });
});
