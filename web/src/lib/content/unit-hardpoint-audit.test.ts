import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeUnitHardpoints,
  analyzeUnitLoadoutReadiness,
  autoTuneUnitThermalSink,
  healUnitHardpointLoadout,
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

  it("flags duplicate component ids, empty refs, and prunes unused managed requires in one click", () => {
    const doc: JsonValue = {
      manifest: {
        id: "tacsim.pack.dup_rig",
        version: 1,
        kind: "rules_definition",
        requires: [
          { id: "tacsim.pack.cannon_105", version: 1 },
          { id: "tacsim.pack.missile_lr", version: 1 },
          { id: "tacsim.pack.custom_unmanaged", version: 1 },
        ],
      },
      entries: {
        "tacsim.unit.dup_rig": {
          kind: "unit",
          def: {
            label: "Dup Rig",
            class: "armour",
            sections: [{ id: "hull", internals: 200, facets: [] }],
            components: [
              { id: "slot_a", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } },
              { id: "slot_a", section: "hull", role: { kind: "sensor", sensor: "" } },
              { id: "ecm", section: "hull", role: { kind: "sensor", sensor: "tacsim.sensor.ecm_mk1" } },
              { id: "core", section: "hull", role: { kind: "core", core: "tacsim.core.line" } },
            ],
          },
        },
      },
    };

    const rep = analyzeUnitHardpoints(doc);
    expect(rep.hasEcm).toBe(true);
    expect(rep.hasCore).toBe(true);
    expect(rep.blindFireMarginM).toBe(3000);
    expect(rep.findings.some((f) => f.code === "DUPLICATE_COMPONENT_ID")).toBe(true);
    expect(rep.findings.some((f) => f.code === "EMPTY_COMPONENT_REF")).toBe(true);
    expect(rep.unusedRequires).toEqual(["tacsim.pack.missile_lr"]);

    const { updated, addedCount, removedCount } = syncUnitManifestRequires(doc);
    expect(addedCount).toBe(2);
    expect(removedCount).toBe(1);
    const post = analyzeUnitHardpoints(updated);
    expect(post.missingRequires).toEqual([]);
    expect(post.unusedRequires).toEqual([]);
    const reqs = ((updated as { manifest: { requires: Array<{ id: string }> } }).manifest.requires).map((r) => r.id);
    expect(reqs).toContain("tacsim.pack.custom_unmanaged");
    expect(reqs).not.toContain("tacsim.pack.missile_lr");
  });

  it("preserves doc reference on already-tuned or non-unit autoTuneUnitThermalSink", () => {
    const { updated: tuned } = autoTuneUnitThermalSink(LASER_TANK_WITHOUT_SINK);
    const second = autoTuneUnitThermalSink(tuned);
    expect(second.updated).toBe(tuned);

    const nonUnit: JsonValue = { manifest: { id: "tacsim.pack.empty", version: 1 }, entries: {} };
    expect(autoTuneUnitThermalSink(nonUnit).updated).toBe(nonUnit);
  });

  it("heals duplicate ids, orphan sections, empty refs, essentials, 100% thermal sink, and manifest requires idempotently", () => {
    const brokenShip: JsonValue = {
      manifest: {
        id: "tacsim.pack.hauler_rig",
        version: 1,
        kind: "rules_definition",
        requires: [{ id: "tacsim.pack.missile_lr", version: 1 }],
      },
      entries: {
        "tacsim.unit.hauler_rig": {
          kind: "unit",
          def: {
            label: "Hauler Rig",
            class: "hauler",
            sections: [{ id: "hull", internals: 300, facets: [] }],
            components: [
              { id: "pdc_1", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
              { id: "pdc_1", section: "missing_bay", role: { kind: "core", core: "" } },
              { id: "eccm", section: "hull", role: { kind: "sensor", sensor: "tacsim.sensor.eccm_mk1" } },
            ],
          },
        },
      },
    };

    const before = analyzeUnitLoadoutReadiness(brokenShip);
    expect(before.isShip).toBe(true);
    expect(before.ewProtectionTier).toBe("eccm_only");
    expect(before.needsHealing).toBe(true);

    const res = healUnitHardpointLoadout(brokenShip);
    expect(res.healed).toBe(true);
    expect(res.idsFixed).toBe(1);
    expect(res.sectionsRebound).toBe(1);
    expect(res.emptyRefsFixed).toBe(1);
    // Ships skip ground primary sight and only add missing power plant.
    expect(res.essentialsAdded).toBe(1);
    expect(res.thermalSinkTuned).toBe(true);
    expect(res.requiresRemoved).toBe(1);

    const after = analyzeUnitLoadoutReadiness(res.doc);
    expect(after.needsHealing).toBe(false);
    expect(after.loadoutReadinessScore).toBe(100);
    expect(after.loadoutReadinessGrade).toBe("A");
    expect(after.audit.sustainableDutyPct).toBe(100);

    const second = healUnitHardpointLoadout(res.doc);
    expect(second.healed).toBe(false);
    expect(second.doc).toBe(res.doc);
  });
});
