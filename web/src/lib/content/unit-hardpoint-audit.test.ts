import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeUnitHardpoints,
  analyzeUnitLoadoutReadiness,
  autoTuneUnitThermalSink,
  healUnitHardpointLoadout,
  syncUnitManifestRequires,
} from "./unit-hardpoint-audit";
import { powerRole } from "./unit-ship-editor";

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
          { id: "power", section: "hull", role: powerRole("tacsim.plant.vehicle_mk1") as { [key: string]: JsonValue } },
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

  it("heals duplicate ids, orphan sections, empty refs, the heat pair, and missing pins idempotently", () => {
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
    expect(res.thermalSinkTuned).toBe(true);

    // No plant, no sight and an unused pin are all legal, so the heal leaves them.
    const def = (res.doc as { entries: Record<string, { def: { components: Array<Record<string, unknown>> } }> })
      .entries["tacsim.unit.hauler_rig"]!.def;
    expect(def.components).toHaveLength(3);
    const pins = (res.doc as { manifest: { requires: Array<{ id: string }> } }).manifest.requires.map((r) => r.id);
    expect(pins[0]).toBe("tacsim.pack.missile_lr");
    expect(pins).toContain("tacsim.pack.laser_mk1");

    const after = analyzeUnitLoadoutReadiness(res.doc);
    expect(after.needsHealing).toBe(false);
    expect(after.audit.errorCount).toBe(0);

    const second = healUnitHardpointLoadout(res.doc);
    expect(second.healed).toBe(false);
    expect(second.doc).toBe(res.doc);
  });

  const rig = (def: Record<string, unknown>): JsonValue =>
    ({
      manifest: { id: "tacsim.pack.rig", version: 1, requires: [{ id: "tacsim.pack.plants", version: 1 }] },
      entries: {
        "tacsim.unit.rig": {
          kind: "unit",
          def: { label: "Rig", sections: [{ id: "hull", internals: 9, facets: [] }], ...def },
        },
      },
    }) as unknown as JsonValue;

  it("never lowers an authored heat sink, and adds none where nothing makes heat", () => {
    const gun = { id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } };
    const big = rig({ class: "hauler", heat_max: 1000, heat_dissipation_per_s: 30, components: [gun] });
    expect(autoTuneUnitThermalSink(big).updated).toBe(big);
    const cold = rig({ class: "armour", components: [] });
    expect(autoTuneUnitThermalSink(cold).updated).toBe(cold);
  });

  it("gives a power role its whole set of fields, with the plant of the unit's class", () => {
    const bare = (unitClass: string, plant: string) =>
      rig({ class: unitClass, components: [{ id: "power", section: "hull", role: { kind: "power", plant } }] });
    for (const [unitClass, want] of [
      ["hauler", "tacsim.plant.hauler_mk1"],
      ["walker", "tacsim.plant.walker_mk1"],
      ["drone", "tacsim.plant.light_mk1"],
      ["armour", "tacsim.plant.vehicle_mk1"],
    ] as const) {
      const doc = bare(unitClass, "");
      expect(analyzeUnitHardpoints(doc).findings.map((f) => f.code)).toContain("INCOMPLETE_POWER_ROLE");
      const healed = healUnitHardpointLoadout(doc).doc as {
        entries: Record<string, { def: { components: Array<{ role: unknown }> } }>;
      };
      expect(healed.entries["tacsim.unit.rig"]!.def.components[0]!.role).toEqual({
        kind: "power",
        capability: "tacsim.power",
        states: ["off", "starting", "online"],
        initial: "off",
        plant: want,
      });
    }
    // A named plant stays, and only its missing fields are filled.
    const named = healUnitHardpointLoadout(bare("hauler", "tacsim.plant.capital_mk1")).doc;
    expect(JSON.stringify(named)).toContain("tacsim.plant.capital_mk1");
    expect(analyzeUnitHardpoints(named).errorCount).toBe(0);
  });
});
