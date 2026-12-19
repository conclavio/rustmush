import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { auditGroundWeaponDef } from "./ground-weapon-audit";
import {
  WEAPON_ROLE_PRESETS,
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
});
