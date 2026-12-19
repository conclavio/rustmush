import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeUnitHardpoints,
  autoTuneUnitThermalSink,
  syncUnitManifestRequires,
} from "./unit-hardpoint-audit";

const LASER_TANK_WITHOUT_SINK: JsonValue = {
  manifest: {
    id: "tacsim.pack.custom_laser",
    version: 1,
    kind: "rules_definition",
    requires: [{ id: "tacsim.pack.cannon_105", version: 1 }],
  },
  entries: {
    "tacsim.unit.custom_laser": {
      kind: "unit",
      def: {
        label: "Custom Laser Tank",
        class: "armour",
        sections: [{ id: "hull", internals: 200, facets: [] }, { id: "turret", internals: 150, facets: [] }],
        components: [
          { id: "main", section: "turret", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
          { id: "beam", section: "turret", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
          { id: "sight", section: "turret", role: { kind: "sensor", sensor: "tacsim.sensor.visual_mk1" } },
          { id: "power", section: "hull", role: { kind: "power", plant: "tacsim.plant.vehicle_mk1" } },
        ],
      },
    },
  },
};

describe("unit-hardpoint-audit", () => {
  it("flags missing thermal sink and manifest requires, then repairs both in one click", () => {
    const rep = analyzeUnitHardpoints(LASER_TANK_WITHOUT_SINK);
    expect(rep.weaponCount).toBe(2);
    expect(rep.totalHeatPerS).toBe(4);
    expect(rep.maxWeaponRangeM).toBe(3000);
    expect(rep.maxSightRangeM).toBe(600);
    expect(rep.findings.some((f) => f.code === "MISSING_THERMAL_SINK")).toBe(true);
    expect(rep.findings.some((f) => f.code === "MISSING_MANIFEST_REQUIRES")).toBe(true);
    expect(rep.missingRequires).toContain("tacsim.pack.laser_mk1");
    expect(rep.missingRequires).toContain("tacsim.pack.visual_mk1");
    expect(rep.missingRequires).toContain("tacsim.pack.plants");

    const { updated: synced, addedCount } = syncUnitManifestRequires(LASER_TANK_WITHOUT_SINK);
    expect(addedCount).toBe(3);

    const { updated: tuned, heatMax, dissipationPerS } = autoTuneUnitThermalSink(synced);
    expect(heatMax).toBe(60);
    expect(dissipationPerS).toBe(3);

    const clean = analyzeUnitHardpoints(tuned);
    expect(clean.errorCount).toBe(0);
    expect(clean.sustainableDutyPct).toBe(75);
    expect(clean.readinessScore).toBe(100);
  });
});
